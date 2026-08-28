﻿using EasyECS;
using System.Collections.Generic;
using UnityEngine;

// 历史Stable Capacity布局仅用于保持既有Benchmark/兼容路径的统计口径。
// 生产默认Compact Index在主文件中实现；这里单独保留无逐元素Layout分支的Stable热点路径，
// 避免V140将两种模式合并后给旧Stable路径带来额外CPU开销。
public sealed partial class FastUIDrawOrderSystem
{
	private bool patchDrawOrderRangesStable(List<FastUIRenderElement> renderElements, Int_ECSList sourceOrder, FastUIRangeData_ECSList drawRanges, ref FastUIFrameStats stats)
		{
			int renderCount = renderElements != null ? renderElements.Count : 0;
			if (sourceOrder == null || sourceOrder.Count != renderCount || drawRanges == null || drawRanges.Count == 0 || !hasValidIndexLayout(renderElements))
			{
				return false;
			}
			ensureExplicitDrawOrder(renderCount);
			var source = sourceOrder.getValueColumn();
			var drawOrder = mDrawOrder.getValueColumn();
			var renderToDraw = mRenderToDrawIndex.getValueColumn();
			var prefix = mDrawIndexStarts.getValueColumn();
			var rangeStarts = drawRanges.getStartColumn();
			var rangeEnds = drawRanges.getEndColumn();
			long buildElapsedTicks = 0;
			for (int rangeIndex = 0; rangeIndex < drawRanges.Count; ++rangeIndex)
			{
				int start = Mathf.Clamp(rangeStarts[rangeIndex], 0, renderCount);
				int end = Mathf.Clamp(rangeEnds[rangeIndex], start, renderCount);
				if (end <= start)
				{
					continue;
				}
				long rangeBuildTick = System.Diagnostics.Stopwatch.GetTimestamp();
				int oldRegionStart = prefix[start];
				int oldRegionEnd = prefix[end];
				int newRegionCapacity = 0;
				for (int drawIndex = start; drawIndex < end; ++drawIndex)
				{
					newRegionCapacity += getElementIndexCapacity(getElement(renderElements, source[drawIndex]));
				}
				if (newRegionCapacity != oldRegionEnd - oldRegionStart)
				{
					return false;
				}
				for (int drawIndex = start; drawIndex < end; ++drawIndex)
				{
					int renderIndex = source[drawIndex];
					drawOrder[drawIndex] = renderIndex;
					renderToDraw[renderIndex] = drawIndex;
				}
				int writeIndex = oldRegionStart;
				for (int drawIndex = start; drawIndex < end; ++drawIndex)
				{
					prefix[drawIndex] = writeIndex;
					int renderIndex = drawOrder[drawIndex];
					FastUIRenderElement element = getElement(renderElements, renderIndex);
					int indexCapacity = getElementIndexCapacity(element);
					writeIndex += indexCapacity;
				}
				prefix[end] = writeIndex;
				for (int drawIndex = start; drawIndex < end; ++drawIndex)
				{
					int renderIndex = drawOrder[drawIndex];
					FastUIRenderElement element = getElement(renderElements, renderIndex);
					writeIndexBlock(prefix[drawIndex], renderIndex, element, prefix[drawIndex + 1] - prefix[drawIndex]);
				}
				buildElapsedTicks += System.Diagnostics.Stopwatch.GetTimestamp() - rangeBuildTick;
				uploadIndexRange(oldRegionStart, oldRegionEnd - oldRegionStart, ref stats);
			}
			stats.mIndexBuildCPUTimeMS += buildElapsedTicks * TICK_TO_MS;
			mDrawOrderReordered = true;
			mVertexStreams.setCurrentIndexCount(getTotalIndexCount());
			return true;
		}
	private bool patchIndexRangesStable(List<FastUIRenderElement> renderElements, FastUIRangeData_ECSList renderRanges, bool checkIndexCapacity, ref FastUIFrameStats stats)
		{
			if (renderRanges == null || renderRanges.Count <= 0 || renderElements == null || renderElements.Count == 0)
			{
				return false;
			}
			if (!mDrawOrderReordered)
			{
				bool changed = false;
				var starts = renderRanges.getStartColumn();
				var ends = renderRanges.getEndColumn();
				for (int i = 0; i < renderRanges.Count; ++i)
				{
					changed |= patchIndexRangeStable(renderElements, starts[i], ends[i] - starts[i], ref stats);
				}
				return changed;
			}
			if (!hasValidIndexLayout(renderElements))
			{
				rebuildAndUploadFullIndexBuffer(renderElements, ref stats);
				return true;
			}
			long totalStart = System.Diagnostics.Stopwatch.GetTimestamp();
			double indexBuildBefore = stats.mIndexBuildCPUTimeMS;
			double indexUploadBefore = stats.mIndexUploadCPUTimeMS;
			int drawCount = renderElements.Count;
			ensureIndexPatchGenerationCount(drawCount);
			advanceIndexPatchGeneration();
			mIndexPatchDrawIndices.Clear();
			var generationColumn = mIndexPatchDrawGenerations.getValueColumn();
			var rangeStarts = renderRanges.getStartColumn();
			var rangeEnds = renderRanges.getEndColumn();
			stats.mReorderedIndexBatchInputRangeCount += renderRanges.Count;
			int rawDrawIndexCount = 0;
			int minDrawIndex = drawCount;
			int maxDrawIndex = -1;
			for (int rangeIndex = 0; rangeIndex < renderRanges.Count; ++rangeIndex)
			{
				int start = Mathf.Clamp(rangeStarts[rangeIndex], 0, drawCount);
				int end = Mathf.Clamp(rangeEnds[rangeIndex], start, drawCount);
				rawDrawIndexCount += end - start;
				for (int renderIndex = start; renderIndex < end; ++renderIndex)
				{
					int drawIndex = getDrawIndexForRenderIndex(renderIndex);
					if (generationColumn[drawIndex] == mIndexPatchDrawGeneration)
					{
						continue;
					}
					generationColumn[drawIndex] = mIndexPatchDrawGeneration;
					mIndexPatchDrawIndices.Add(drawIndex);
					if (drawIndex < minDrawIndex)
					{
						minDrawIndex = drawIndex;
					}
					if (drawIndex > maxDrawIndex)
					{
						maxDrawIndex = drawIndex;
					}
				}
			}
			int uniqueCount = mIndexPatchDrawIndices.Count;
			stats.mReorderedIndexBatchDrawIndexCount += rawDrawIndexCount;
			stats.mReorderedIndexBatchUniqueDrawIndexCount += uniqueCount;
			if (uniqueCount <= 0)
			{
				double totalMS = (System.Diagnostics.Stopwatch.GetTimestamp() - totalStart) * TICK_TO_MS;
				stats.mReorderedIndexBatchCPUTimeMS += totalMS;
				stats.mReorderedIndexBatchOverheadCPUTimeMS += totalMS;
				return false;
			}
			bool capacityChanged = false;
			var touchedDrawIndices = mIndexPatchDrawIndices.getValueColumn();
			if (checkIndexCapacity)
			{
				stats.mReorderedIndexCapacityCheckElementCount += uniqueCount;
				for (int i = 0; i < uniqueCount; ++i)
				{
					int drawIndex = touchedDrawIndices[i];
					FastUIRenderElement element = getElement(renderElements, getRenderIndexForDrawIndex(drawIndex));
					int oldCapacity = getIndexStartForDrawIndex(drawIndex + 1) - getIndexStartForDrawIndex(drawIndex);
					if (oldCapacity != getElementIndexCapacity(element))
					{
						capacityChanged = true;
						break;
					}
				}
			}
			else
			{
				stats.mReorderedIndexCapacityCheckSkipElementCount += uniqueCount;
			}
			if (capacityChanged)
			{
				bool changed = patchIndexCapacityRangeStable(renderElements, minDrawIndex, maxDrawIndex + 1, true, ref stats);
				double totalMS = (System.Diagnostics.Stopwatch.GetTimestamp() - totalStart) * TICK_TO_MS;
				stats.mReorderedIndexBatchCPUTimeMS += totalMS;
				stats.mReorderedIndexBatchOverheadCPUTimeMS += Mathf.Max(0.0f, (float)(totalMS -
					(stats.mIndexBuildCPUTimeMS - indexBuildBefore) - (stats.mIndexUploadCPUTimeMS - indexUploadBefore)));
				return changed;
			}
			int totalIndexCount = getTotalIndexCount();
			if (totalIndexCount > mVertexStreams.getGPUIndexCapacity())
			{
				rebuildAndUploadFullIndexBuffer(renderElements, ref stats);
				double totalMS = (System.Diagnostics.Stopwatch.GetTimestamp() - totalStart) * TICK_TO_MS;
				stats.mReorderedIndexBatchCPUTimeMS += totalMS;
				stats.mReorderedIndexBatchOverheadCPUTimeMS += Mathf.Max(0.0f, (float)(totalMS -
					(stats.mIndexBuildCPUTimeMS - indexBuildBefore) - (stats.mIndexUploadCPUTimeMS - indexUploadBefore)));
				return true;
			}
			// 超过20%的DrawIndex被修改时，线性扫描整个DrawOrder比排序大量离散索引更稳定。
			// 小集合继续Sort unique touched indices，避免为几十/几百个节点扫描完整Canvas。
			bool denseScan = uniqueCount * 5 >= drawCount;
			if (denseScan)
			{
				++stats.mReorderedIndexBatchDenseScanCount;
			}
			else
			{
				++stats.mReorderedIndexBatchSparseSortCount;
				mIndexPatchDrawIndices.SortFast();
				touchedDrawIndices = mIndexPatchDrawIndices.getValueColumn();
			}
			long buildStart = System.Diagnostics.Stopwatch.GetTimestamp();
			if (denseScan)
			{
				if (!mDenseIndexDirectWriteEnabled || !writeDenseStableIndexBlocksDirect(renderElements, drawCount))
				{
					for (int drawIndex = 0; drawIndex < drawCount; ++drawIndex)
					{
						if (generationColumn[drawIndex] != mIndexPatchDrawGeneration)
						{
							continue;
						}
						int renderIndex = getRenderIndexForDrawIndex(drawIndex);
						FastUIRenderElement element = getElement(renderElements, renderIndex);
						writeIndexBlock(getIndexStartForDrawIndex(drawIndex), renderIndex, element, getElementIndexCapacity(element));
					}
				}
			}
			else
			{
				for (int i = 0; i < uniqueCount; ++i)
				{
					int drawIndex = touchedDrawIndices[i];
					int renderIndex = getRenderIndexForDrawIndex(drawIndex);
					FastUIRenderElement element = getElement(renderElements, renderIndex);
					writeIndexBlock(getIndexStartForDrawIndex(drawIndex), renderIndex, element, getElementIndexCapacity(element));
				}
			}
			stats.mIndexBuildCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - buildStart) * TICK_TO_MS;
			int uploadRangeCount = 0;
			if (denseScan)
			{
				bool inRange = false;
				for (int drawIndex = 0; drawIndex < drawCount; ++drawIndex)
				{
					bool touched = generationColumn[drawIndex] == mIndexPatchDrawGeneration;
					if (touched && !inRange)
					{
						++uploadRangeCount;
						inRange = true;
					}
					else if (!touched)
					{
						inRange = false;
					}
				}
			}
			else
			{
				uploadRangeCount = 1;
				for (int i = 1; i < uniqueCount; ++i)
				{
					if (touchedDrawIndices[i] != touchedDrawIndices[i - 1] + 1)
					{
						++uploadRangeCount;
					}
				}
			}
			stats.mReorderedIndexBatchUploadRangeCount += uploadRangeCount;
			if (uploadRangeCount > FastUIMeshUtility.MAX_PARTIAL_UPLOAD_RANGE)
			{
				uploadIndexRange(0, totalIndexCount, ref stats);
			}
			else if (denseScan)
			{
				int rangeStart = -1;
				for (int drawIndex = 0; drawIndex <= drawCount; ++drawIndex)
				{
					bool touched = drawIndex < drawCount && generationColumn[drawIndex] == mIndexPatchDrawGeneration;
					if (touched && rangeStart < 0)
					{
						rangeStart = drawIndex;
					}
					if (!touched && rangeStart >= 0)
					{
						int indexStart = getIndexStartForDrawIndex(rangeStart);
						int indexCount = getIndexStartForDrawIndex(drawIndex) - indexStart;
						uploadIndexRange(indexStart, indexCount, ref stats);
						rangeStart = -1;
					}
				}
			}
			else
			{
				int rangeStart = touchedDrawIndices[0];
				int previous = rangeStart;
				for (int i = 1; i <= uniqueCount; ++i)
				{
					bool flush = i == uniqueCount || touchedDrawIndices[i] != previous + 1;
					if (flush)
					{
						int indexStart = getIndexStartForDrawIndex(rangeStart);
						int indexCount = getIndexStartForDrawIndex(previous + 1) - indexStart;
						uploadIndexRange(indexStart, indexCount, ref stats);
						if (i < uniqueCount)
						{
							rangeStart = touchedDrawIndices[i];
						}
					}
					if (i < uniqueCount)
					{
						previous = touchedDrawIndices[i];
					}
				}
			}
			mVertexStreams.setCurrentIndexCount(totalIndexCount);
			double elapsedMS = (System.Diagnostics.Stopwatch.GetTimestamp() - totalStart) * TICK_TO_MS;
			double nestedBuildMS = stats.mIndexBuildCPUTimeMS - indexBuildBefore;
			double nestedUploadMS = stats.mIndexUploadCPUTimeMS - indexUploadBefore;
			stats.mReorderedIndexBatchCPUTimeMS += elapsedMS;
			stats.mReorderedIndexBatchOverheadCPUTimeMS += Mathf.Max(0.0f, (float)(elapsedMS - nestedBuildMS - nestedUploadMS));
			return false;
		}
	private bool patchIndexRangeStable(List<FastUIRenderElement> renderElements, int renderStart, int renderCount, ref FastUIFrameStats stats)
		{
			if (renderCount <= 0 || renderElements == null || renderElements.Count == 0)
			{
				return false;
			}
			if (mDrawOrderReordered)
			{
				return patchReorderedIndexRangeStable(renderElements, renderStart, renderCount, ref stats);
			}
			if (!hasValidIndexLayout(renderElements))
			{
				rebuildAndUploadFullIndexBuffer(renderElements, ref stats);
				return true;
			}
			int start = Mathf.Clamp(renderStart, 0, renderElements.Count);
			int end = Mathf.Clamp(renderStart + renderCount, start, renderElements.Count);
			if (end <= start)
			{
				return false;
			}
			bool capacityChanged = false;
			for (int drawIndex = start; drawIndex < end; ++drawIndex)
			{
				int oldCapacity = getIndexStartForDrawIndex(drawIndex + 1) - getIndexStartForDrawIndex(drawIndex);
				if (oldCapacity != getElementIndexCapacity(renderElements[drawIndex]))
				{
					capacityChanged = true;
					break;
				}
			}
			if (capacityChanged)
			{
				return patchIndexCapacityRangeStable(renderElements, start, end, false, ref stats);
			}
			int totalIndexCount = getTotalIndexCount();
			if (totalIndexCount > mVertexStreams.getGPUIndexCapacity())
			{
				rebuildAndUploadFullIndexBuffer(renderElements, ref stats);
				return true;
			}
			long buildStart = System.Diagnostics.Stopwatch.GetTimestamp();
			for (int drawIndex = start; drawIndex < end; ++drawIndex)
			{
				FastUIRenderElement element = renderElements[drawIndex];
				int indexCapacity = getElementIndexCapacity(element);
				writeIndexBlock(getIndexStartForDrawIndex(drawIndex), drawIndex, element, indexCapacity);
			}
			stats.mIndexBuildCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - buildStart) * TICK_TO_MS;
			int indexStart = getIndexStartForDrawIndex(start);
			int indexCount = getIndexStartForDrawIndex(end) - indexStart;
			uploadIndexRange(indexStart, indexCount, ref stats);
			mVertexStreams.setCurrentIndexCount(totalIndexCount);
			return false;
		}
	private bool patchReorderedIndexRangeStable(List<FastUIRenderElement> renderElements, int renderStart, int renderCount, ref FastUIFrameStats stats)
		{
			if (!hasValidIndexLayout(renderElements))
			{
				rebuildAndUploadFullIndexBuffer(renderElements, ref stats);
				return true;
			}
			int start = Mathf.Clamp(renderStart, 0, renderElements.Count);
			int end = Mathf.Clamp(renderStart + renderCount, start, renderElements.Count);
			if (end <= start)
			{
				return false;
			}
			mIndexPatchDrawIndices.Clear();
			for (int renderIndex = start; renderIndex < end; ++renderIndex)
			{
				mIndexPatchDrawIndices.Add(getDrawIndexForRenderIndex(renderIndex));
			}
			mIndexPatchDrawIndices.SortFast();
			var patchDrawColumn = mIndexPatchDrawIndices.getValueColumn();
			bool capacityChanged = false;
			for (int i = 0; i < mIndexPatchDrawIndices.Count; ++i)
			{
				int drawIndex = patchDrawColumn[i];
				FastUIRenderElement element = getElement(renderElements, getRenderIndexForDrawIndex(drawIndex));
				int oldCapacity = getIndexStartForDrawIndex(drawIndex + 1) - getIndexStartForDrawIndex(drawIndex);
				if (oldCapacity != getElementIndexCapacity(element))
				{
					capacityChanged = true;
					break;
				}
			}
			if (capacityChanged)
			{
				int drawStart = patchDrawColumn[0];
				int drawEnd = patchDrawColumn[mIndexPatchDrawIndices.Count - 1] + 1;
				return patchIndexCapacityRangeStable(renderElements, drawStart, drawEnd, true, ref stats);
			}
			int totalIndexCount = getTotalIndexCount();
			if (totalIndexCount > mVertexStreams.getGPUIndexCapacity())
			{
				rebuildAndUploadFullIndexBuffer(renderElements, ref stats);
				return true;
			}
			long buildTick = System.Diagnostics.Stopwatch.GetTimestamp();
			for (int i = 0; i < mIndexPatchDrawIndices.Count; ++i)
			{
				int drawIndex = patchDrawColumn[i];
				int renderIndex = getRenderIndexForDrawIndex(drawIndex);
				FastUIRenderElement element = getElement(renderElements, renderIndex);
				writeIndexBlock(getIndexStartForDrawIndex(drawIndex), renderIndex, element, getElementIndexCapacity(element));
			}
			stats.mIndexBuildCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - buildTick) * TICK_TO_MS;
			int rangeCount = 1;
			for (int i = 1; i < mIndexPatchDrawIndices.Count; ++i)
			{
				if (patchDrawColumn[i] != patchDrawColumn[i - 1] + 1)
				{
					++rangeCount;
				}
			}
			if (rangeCount > FastUIMeshUtility.MAX_PARTIAL_UPLOAD_RANGE)
			{
				uploadIndexRange(0, totalIndexCount, ref stats);
			}
			else
			{
				int rangeStart = patchDrawColumn[0];
				int previous = rangeStart;
				for (int uploadRangeIndex = 1; uploadRangeIndex <= mIndexPatchDrawIndices.Count; ++uploadRangeIndex)
				{
					bool flush = uploadRangeIndex == mIndexPatchDrawIndices.Count || patchDrawColumn[uploadRangeIndex] != previous + 1;
					if (flush)
					{
						int indexStart = getIndexStartForDrawIndex(rangeStart);
						int indexCount = getIndexStartForDrawIndex(previous + 1) - indexStart;
						uploadIndexRange(indexStart, indexCount, ref stats);
						if (uploadRangeIndex < mIndexPatchDrawIndices.Count)
						{
							rangeStart = patchDrawColumn[uploadRangeIndex];
						}
					}
					if (uploadRangeIndex < mIndexPatchDrawIndices.Count)
					{
						previous = patchDrawColumn[uploadRangeIndex];
					}
				}
			}
			mVertexStreams.setCurrentIndexCount(totalIndexCount);
			return false;
		}
	private bool patchIndexCapacityRangeStable(List<FastUIRenderElement> renderElements, int drawStart, int drawEnd, bool useDrawOrder, ref FastUIFrameStats stats)
		{
			drawStart = Mathf.Clamp(drawStart, 0, renderElements.Count);
			drawEnd = Mathf.Clamp(drawEnd, drawStart, renderElements.Count);
			if (drawEnd <= drawStart)
			{
				return false;
			}
			int oldTotal = getTotalIndexCount();
			int oldRegionStart = getIndexStartForDrawIndex(drawStart);
			int oldRegionEnd = getIndexStartForDrawIndex(drawEnd);
			int newRegionCapacity = 0;
			for (int drawIndex = drawStart; drawIndex < drawEnd; ++drawIndex)
			{
				int renderIndex = useDrawOrder ? getRenderIndexForDrawIndex(drawIndex) : drawIndex;
				newRegionCapacity += getElementIndexCapacity(getElement(renderElements, renderIndex));
			}
			int delta = newRegionCapacity - (oldRegionEnd - oldRegionStart);
			int newTotal = oldTotal + delta;
			mVertexStreams.ensureCPUIndexCapacity(newTotal);
			int oldGPUCapacity = mVertexStreams.getGPUIndexCapacity();
			mVertexStreams.ensureGPUIndexCapacity(newTotal, ref stats);
			long buildTick = System.Diagnostics.Stopwatch.GetTimestamp();
			var indices = mVertexStreams.getIndexECS().getValueColumn();
			if (delta > 0)
			{
				for (int source = oldTotal - 1; source >= oldRegionEnd; --source)
				{
					indices[source + delta] = indices[source];
				}
			}
			else if (delta < 0)
			{
				for (int source = oldRegionEnd; source < oldTotal; ++source)
				{
					indices[source + delta] = indices[source];
				}
			}
			var prefixColumn = mDrawIndexStarts.getValueColumn();
			int writeIndex = oldRegionStart;
			for (int drawIndex = drawStart; drawIndex < drawEnd; ++drawIndex)
			{
				prefixColumn[drawIndex] = writeIndex;
				int renderIndex = useDrawOrder ? getRenderIndexForDrawIndex(drawIndex) : drawIndex;
				FastUIRenderElement element = getElement(renderElements, renderIndex);
				int indexCapacity = getElementIndexCapacity(element);
				writeIndexBlock(writeIndex, renderIndex, element, indexCapacity);
				writeIndex += indexCapacity;
			}
			prefixColumn[drawEnd] = writeIndex;
			if (delta != 0)
			{
				for (int drawIndex = drawEnd + 1; drawIndex < mDrawIndexStarts.Count; ++drawIndex)
				{
					prefixColumn[drawIndex] += delta;
				}
			}
			stats.mIndexBuildCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - buildTick) * TICK_TO_MS;
			bool gpuResized = mVertexStreams.getGPUIndexCapacity() != oldGPUCapacity;
			if (gpuResized)
			{
				uploadIndexRange(0, newTotal, ref stats);
			}
			else if (delta != 0)
			{
				uploadIndexRange(oldRegionStart, newTotal - oldRegionStart, ref stats);
			}
			else
			{
				uploadIndexRange(oldRegionStart, newRegionCapacity, ref stats);
			}
			mVertexStreams.setCurrentIndexCount(newTotal);
			return true;
		}}
