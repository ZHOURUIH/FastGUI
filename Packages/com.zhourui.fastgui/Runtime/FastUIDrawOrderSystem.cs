using EasyECS;
using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;

// Logical RenderOrder与最终GPU DrawOrder之间的映射。
// Normal模式保持Identity；SOA模式只在结构构建时提交一个稳定Permutation。
// 普通Position/Color/UV更新仍然按稳定RenderIndex通知，再由这里映射到DrawIndex。
public sealed class FastUIDrawOrderSystem
{
	private static readonly ProfilerMarker UPLOAD_INDEX_MARKER = new("FastUI.Mesh.UploadIndexBuffer");
	private static readonly double TICK_TO_MS = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
	private readonly FastCanvas mOwnerCanvas;
	private readonly FastUIVertexStreamSystem mVertexStreams;
	private readonly FastUIBatchSystem mBatchSystem;
	private readonly Int_ECSList mDrawOrder;
	private readonly Int_ECSList mRenderToDrawIndex;
	private readonly Int_ECSList mDrawIndexStarts;
	private readonly Int_ECSList mIndexPatchDrawIndices;
	private readonly Int_ECSList mIndexPatchDrawGenerations;
	private int mIndexPatchDrawGeneration = 1;
	private bool mDrawOrderReordered;
	// Compact Index是默认关闭的实验模式。稳定生产路径保留固定Index Capacity与局部Patch，用于避免频繁重建；Compact只用于A/B验证CPU/GPU权衡。
	private bool mCompactIndexMode;
	public FastUIDrawOrderSystem(FastCanvas ownerCanvas, FastUIVertexStreamSystem vertexStreams, FastUIBatchSystem batchSystem)
	{
		mOwnerCanvas = ownerCanvas;
		mVertexStreams = vertexStreams;
		mBatchSystem = batchSystem;
		mDrawOrder = new Int_ECSList(256);
		mRenderToDrawIndex = new Int_ECSList(256);
		mDrawIndexStarts = new Int_ECSList(257);
		mIndexPatchDrawIndices = new Int_ECSList(256);
		mIndexPatchDrawGenerations = new Int_ECSList(256);
	}
	public bool isReordered() { return mDrawOrderReordered; }
	public bool getCompactIndexMode() { return mCompactIndexMode; }
	public bool setCompactIndexMode(bool compact)
	{
		if (mCompactIndexMode == compact)
		{
			return false;
		}
		mCompactIndexMode = compact;
		mDrawIndexStarts.Clear();
		return true;
	}
	public int getRenderIndexForDrawIndex(int drawIndex)
	{
		if (mDrawOrderReordered && (uint)drawIndex < (uint)mDrawOrder.Count)
		{
			return mDrawOrder[drawIndex];
		}
		return drawIndex;
	}
	public int getDrawIndexForRenderIndex(int renderIndex)
	{
		if (mDrawOrderReordered && (uint)renderIndex < (uint)mRenderToDrawIndex.Count)
		{
			return mRenderToDrawIndex[renderIndex];
		}
		return renderIndex;
	}
	public int getIndexStartForDrawIndex(int drawIndex)
	{
		if (mDrawIndexStarts.Count == 0)
		{
			return 0;
		}
		if (drawIndex <= 0)
		{
			return mDrawIndexStarts[0];
		}
		if (drawIndex >= mDrawIndexStarts.Count)
		{
			return mDrawIndexStarts[mDrawIndexStarts.Count - 1];
		}
		return mDrawIndexStarts[drawIndex];
	}
	public int getTotalIndexCount() { return mDrawIndexStarts.Count > 0 ? mDrawIndexStarts[mDrawIndexStarts.Count - 1] : 0; }
	public void setDrawOrder(Int_ECSList sourceOrder, int count)
	{
		mDrawOrderReordered = false;
		if (sourceOrder == null || sourceOrder.Count != count)
		{
			mDrawOrder.Clear();
			mRenderToDrawIndex.Clear();
			return;
		}
		var source = sourceOrder.getValueColumn();
		for (int i = 0; i < count; ++i)
		{
			if (source[i] != i)
			{
				mDrawOrderReordered = true;
				break;
			}
		}
		if (!mDrawOrderReordered)
		{
			mDrawOrder.Clear();
			mRenderToDrawIndex.Clear();
			return;
		}
		mDrawOrder.Clear();
		mDrawOrder.EnsureCount(count);
		mRenderToDrawIndex.Clear();
		mRenderToDrawIndex.EnsureCount(count);
		var drawOrder = mDrawOrder.getValueColumn();
		var renderToDraw = mRenderToDrawIndex.getValueColumn();
		for (int drawIndex = 0; drawIndex < count; ++drawIndex)
		{
			int renderIndex = source[drawIndex];
			drawOrder[drawIndex] = renderIndex;
			renderToDraw[renderIndex] = drawIndex;
		}
	}
	// SOA Lane只会在固定Draw区间内重排同一组RenderElement，因此无需升级为Full DrawStructure。
	// 先验证Lane重排前后的Index容量总和一致，再只改该Draw区间的Permutation、Index Prefix和Index数据。
	public bool patchDrawOrderRanges(List<FastUIRenderElement> renderElements, Int_ECSList sourceOrder, FastUIRangeData_ECSList drawRanges, ref FastUIFrameStats stats)
	{
		int renderCount = renderElements != null ? renderElements.Count : 0;
		if (sourceOrder == null || sourceOrder.Count != renderCount || drawRanges == null || drawRanges.Count == 0 || !hasValidIndexLayout(renderElements))
		{
			return false;
		}
		if (mCompactIndexMode)
		{
			setDrawOrder(sourceOrder, renderCount);
			rebuildAndUploadFullIndexBuffer(renderElements, ref stats);
			return true;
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
	// Canvas的Batch Dirty仍以Logical RenderIndex记录；SOA启用后在提交前一次性转换成DrawIndex连续区间。
	public void convertRenderRangesToDrawRanges(FastUIRangeData_ECSList sourceRanges, FastUIRangeData_ECSList targetRanges, int renderCount)
	{
		targetRanges.Clear();
		if (sourceRanges == null || sourceRanges.Count == 0 || renderCount <= 0)
		{
			return;
		}
		if (!mDrawOrderReordered)
		{
			var starts = sourceRanges.getStartColumn();
			var ends = sourceRanges.getEndColumn();
			for (int i = 0; i < sourceRanges.Count; ++i)
			{
				int start = Mathf.Clamp(starts[i], 0, renderCount);
				int end = Mathf.Clamp(ends[i], start, renderCount);
				if (end > start)
				{
					targetRanges.Add(new FastUIRangeData(start, end));
				}
			}
			FastUIRangeUtility.merge(targetRanges);
			return;
		}
		mIndexPatchDrawIndices.Clear();
		var sourceStarts = sourceRanges.getStartColumn();
		var sourceEnds = sourceRanges.getEndColumn();
		for (int rangeIndex = 0; rangeIndex < sourceRanges.Count; ++rangeIndex)
		{
			int start = Mathf.Clamp(sourceStarts[rangeIndex], 0, renderCount);
			int end = Mathf.Clamp(sourceEnds[rangeIndex], start, renderCount);
			for (int renderIndex = start; renderIndex < end; ++renderIndex)
			{
				mIndexPatchDrawIndices.Add(getDrawIndexForRenderIndex(renderIndex));
			}
		}
		if (mIndexPatchDrawIndices.Count == 0)
		{
			return;
		}
		mIndexPatchDrawIndices.SortFast();
		var drawIndices = mIndexPatchDrawIndices.getValueColumn();
		int rangeStart = drawIndices[0];
		int previous = rangeStart;
		for (int i = 1; i < mIndexPatchDrawIndices.Count; ++i)
		{
			int current = drawIndices[i];
			if (current == previous)
			{
				continue;
			}
			if (current != previous + 1)
			{
				targetRanges.Add(new FastUIRangeData(rangeStart, previous + 1));
				rangeStart = current;
			}
			previous = current;
		}
		targetRanges.Add(new FastUIRangeData(rangeStart, previous + 1));
	}
	public bool prepareStaticRenderSlotInsert(int renderIndex, int oldRenderCount)
	{
		if (mCompactIndexMode)
		{
			return false;
		}
		if (mDrawOrderReordered || mDrawOrder.Count > 0 || oldRenderCount < 0 || mDrawIndexStarts.Count != oldRenderCount + 1)
		{
			return false;
		}
		int insertIndex = Mathf.Clamp(renderIndex, 0, oldRenderCount);
		int indexStart = getIndexStartForDrawIndex(insertIndex);
		mDrawIndexStarts.Insert(insertIndex + 1, indexStart);
		return true;
	}
	public int writeFullIndexBuffer(List<FastUIRenderElement> renderElements)
	{
		return mCompactIndexMode ? writeCompactFullIndexBuffer(renderElements) : writeStableFullIndexBuffer(renderElements);
	}
	private int writeStableFullIndexBuffer(List<FastUIRenderElement> renderElements)
	{
		int count = renderElements != null ? renderElements.Count : 0;
		int totalIndexCount = calculateTotalIndexCapacity(renderElements);
		mVertexStreams.ensureCPUIndexCapacity(totalIndexCount);
		ensureIndexPrefixCount(count + 1);
		var prefixColumn = mDrawIndexStarts.getValueColumn();
		int indexStart = 0;
		for (int drawIndex = 0; drawIndex < count; ++drawIndex)
		{
			prefixColumn[drawIndex] = indexStart;
			int renderIndex = getRenderIndexForDrawIndex(drawIndex);
			FastUIRenderElement element = getElement(renderElements, renderIndex);
			int indexCapacity = getElementIndexCapacity(element);
			writeIndexBlock(indexStart, renderIndex, element, indexCapacity);
			indexStart += indexCapacity;
		}
		prefixColumn[count] = indexStart;
		return indexStart;
	}
	private int writeCompactFullIndexBuffer(List<FastUIRenderElement> renderElements)
	{
		int count = renderElements != null ? renderElements.Count : 0;
		int maxIndexCount = calculateTotalIndexCapacity(renderElements);
		mVertexStreams.ensureCPUIndexCapacity(maxIndexCount);
		ensureIndexPrefixCount(count + 1);
		var prefixColumn = mDrawIndexStarts.getValueColumn();
		int indexStart = 0;
		for (int drawIndex = 0; drawIndex < count; ++drawIndex)
		{
			prefixColumn[drawIndex] = indexStart;
			int renderIndex = getRenderIndexForDrawIndex(drawIndex);
			FastUIRenderElement element = getElement(renderElements, renderIndex);
			int indexCount = getCompactElementIndexCount(renderIndex, element);
			if (indexCount > 0)
			{
				writeCompactIndexBlock(indexStart, element, indexCount);
				indexStart += indexCount;
			}
		}
		prefixColumn[count] = indexStart;
		return indexStart;
	}
	private void ensureIndexPatchGenerationCount(int count)
	{
		mIndexPatchDrawGenerations.EnsureCount(count);
	}
	private void advanceIndexPatchGeneration()
	{
		if (mIndexPatchDrawGeneration < int.MaxValue)
		{
			++mIndexPatchDrawGeneration;
			return;
		}
		var generationColumn = mIndexPatchDrawGenerations.getValueColumn();
		for (int i = 0; i < mIndexPatchDrawGenerations.Count; ++i)
		{
			generationColumn[i] = 0;
		}
		mIndexPatchDrawGeneration = 1;
	}
	public bool patchIndexRanges(List<FastUIRenderElement> renderElements, FastUIRangeData_ECSList renderRanges, bool checkIndexCapacity, ref FastUIFrameStats stats)
	{
		if (renderRanges == null || renderRanges.Count <= 0 || renderElements == null || renderElements.Count == 0)
		{
			return false;
		}
		if (mCompactIndexMode)
		{
			rebuildAndUploadFullIndexBuffer(renderElements, ref stats);
			return true;
		}
		if (!mDrawOrderReordered)
		{
			bool changed = false;
			var starts = renderRanges.getStartColumn();
			var ends = renderRanges.getEndColumn();
			for (int i = 0; i < renderRanges.Count; ++i)
			{
				changed |= patchIndexRange(renderElements, starts[i], ends[i] - starts[i], ref stats);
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
			bool changed = patchIndexCapacityRange(renderElements, minDrawIndex, maxDrawIndex + 1, true, ref stats);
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

	public bool patchIndexRange(List<FastUIRenderElement> renderElements, int renderStart, int renderCount, ref FastUIFrameStats stats)
	{
		if (renderCount <= 0 || renderElements == null || renderElements.Count == 0)
		{
			return false;
		}
		if (mCompactIndexMode)
		{
			rebuildAndUploadFullIndexBuffer(renderElements, ref stats);
			return true;
		}
		if (mDrawOrderReordered)
		{
			return patchReorderedIndexRange(renderElements, renderStart, renderCount, ref stats);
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
			return patchIndexCapacityRange(renderElements, start, end, false, ref stats);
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
	public void dispose()
	{
		mDrawOrder.Dispose();
		mRenderToDrawIndex.Dispose();
		mDrawIndexStarts.Dispose();
		mIndexPatchDrawIndices.Dispose();
		mIndexPatchDrawGenerations.Dispose();
	}
	private void ensureExplicitDrawOrder(int count)
	{
		if (mDrawOrderReordered && mDrawOrder.Count == count && mRenderToDrawIndex.Count == count)
		{
			return;
		}
		mDrawOrder.Clear();
		mDrawOrder.EnsureCount(count);
		mRenderToDrawIndex.Clear();
		mRenderToDrawIndex.EnsureCount(count);
		var drawOrder = mDrawOrder.getValueColumn();
		var renderToDraw = mRenderToDrawIndex.getValueColumn();
		for (int i = 0; i < count; ++i)
		{
			drawOrder[i] = i;
			renderToDraw[i] = i;
		}
		mDrawOrderReordered = true;
	}
	private int calculateTotalIndexCapacity(List<FastUIRenderElement> renderElements)
	{
		if (renderElements == null)
		{
			return 0;
		}
		int total = 0;
		for (int renderIndex = 0; renderIndex < renderElements.Count; ++renderIndex)
		{
			total += getElementIndexCapacity(renderElements[renderIndex]);
		}
		return total;
	}
	private bool patchReorderedIndexRange(List<FastUIRenderElement> renderElements, int renderStart, int renderCount, ref FastUIFrameStats stats)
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
			return patchIndexCapacityRange(renderElements, drawStart, drawEnd, true, ref stats);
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
	private bool patchIndexCapacityRange(List<FastUIRenderElement> renderElements, int drawStart, int drawEnd, bool useDrawOrder, ref FastUIFrameStats stats)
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
	}
	private void uploadIndexRange(int indexStart, int indexCount, ref FastUIFrameStats stats)
	{
		if (indexCount <= 0)
		{
			return;
		}
		long uploadTick = System.Diagnostics.Stopwatch.GetTimestamp();
		using (UPLOAD_INDEX_MARKER.Auto())
		{
			mVertexStreams.uploadIndexRangeDirect(indexStart, indexStart, indexCount, ref stats);
		}
		stats.mIndexUploadCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - uploadTick) * TICK_TO_MS;
		++stats.mIndexUploadCallCount;
		stats.mUploadedIndexCount += indexCount;
	}
	private bool hasValidIndexLayout(List<FastUIRenderElement> renderElements)
	{
		if (renderElements == null || mDrawIndexStarts.Count != renderElements.Count + 1)
		{
			return false;
		}
		return getTotalIndexCount() == mVertexStreams.getCurrentIndexCount();
	}
	private void ensureIndexPrefixCount(int count)
	{
		if (mDrawIndexStarts.Count == count)
		{
			return;
		}
		mDrawIndexStarts.Clear();
		mDrawIndexStarts.EnsureCount(count);
	}
	public void rebuildAndUploadFullIndexBuffer(List<FastUIRenderElement> renderElements, ref FastUIFrameStats stats)
	{
		long buildStart = System.Diagnostics.Stopwatch.GetTimestamp();
		int totalIndexCount = writeFullIndexBuffer(renderElements);
		stats.mIndexBuildCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - buildStart) * TICK_TO_MS;
		mVertexStreams.ensureGPUIndexCapacity(Mathf.Max(totalIndexCount, 1), ref stats);
		long uploadStart = System.Diagnostics.Stopwatch.GetTimestamp();
		using (UPLOAD_INDEX_MARKER.Auto())
		{
			if (totalIndexCount > 0)
			{
				mVertexStreams.uploadIndexRangeDirect(0, 0, totalIndexCount, ref stats);
			}
		}
		stats.mIndexUploadCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - uploadStart) * TICK_TO_MS;
		if (totalIndexCount > 0)
		{
			++stats.mIndexUploadCallCount;
			stats.mUploadedIndexCount += totalIndexCount;
		}
		mVertexStreams.setCurrentIndexCount(totalIndexCount);
		stats.mIndexRebuilt = true;
	}
	private FastUIRenderElement getElement(List<FastUIRenderElement> renderElements, int renderIndex)
	{
		return renderElements != null && renderIndex >= 0 && renderIndex < renderElements.Count ? renderElements[renderIndex] : null;
	}
	private int getElementIndexCount(FastUIRenderElement element)
	{
		if (element == null || element.getCanvas() != mOwnerCanvas || element.getVertexSlot() < 0)
		{
			return 0;
		}
		return mVertexStreams.getGeometryIndexCount(element.getVertexSlot());
	}
	private int getElementIndexCapacity(FastUIRenderElement element)
	{
		if (element == null || element.getCanvas() != mOwnerCanvas || element.getVertexSlot() < 0)
		{
			return 0;
		}
		return mVertexStreams.getGeometryIndexCapacity(element.getVertexSlot());
	}
	private int getCompactElementIndexCount(int renderIndex, FastUIRenderElement element)
	{
		if (element == null || !mBatchSystem.isElementIndexDrawable(renderIndex))
		{
			return 0;
		}
		return getElementIndexCount(element);
	}
	private void writeCompactIndexBlock(int indexStart, FastUIRenderElement element, int indexCount)
	{
		int vertexStart = mVertexStreams.getGeometryVertexStart(element.getVertexSlot());
		int quadCount = indexCount / 6;
		var indices = mVertexStreams.getIndexECS().getValueColumn();
		for (int quadIndex = 0; quadIndex < quadCount; ++quadIndex)
		{
			int quadVertexStart = vertexStart + quadIndex * 4;
			int quadIndexStart = indexStart + quadIndex * 6;
			indices[quadIndexStart + 0] = quadVertexStart + 0;
			indices[quadIndexStart + 1] = quadVertexStart + 1;
			indices[quadIndexStart + 2] = quadVertexStart + 2;
			indices[quadIndexStart + 3] = quadVertexStart + 0;
			indices[quadIndexStart + 4] = quadVertexStart + 2;
			indices[quadIndexStart + 5] = quadVertexStart + 3;
		}
	}
	private void writeIndexBlock(int indexStart, int sourceRenderIndex, FastUIRenderElement element, int indexCapacity)
	{
		if (indexCapacity <= 0 || element == null)
		{
			return;
		}
		int indexCount = getElementIndexCount(element);
		int vertexStart = mVertexStreams.getGeometryVertexStart(element.getVertexSlot());
		if (!mBatchSystem.isElementIndexDrawable(sourceRenderIndex))
		{
			writeDegenerateIndexBlock(indexStart, indexCapacity, Mathf.Max(vertexStart, 0));
			return;
		}
		int quadCount = mVertexStreams.getGeometryVertexCount(element.getVertexSlot()) / 4;
		var indices = mVertexStreams.getIndexECS().getValueColumn();
		for (int quadIndex = 0; quadIndex < quadCount; ++quadIndex)
		{
			int quadVertexStart = vertexStart + quadIndex * 4;
			int quadIndexStart = indexStart + quadIndex * 6;
			indices[quadIndexStart + 0] = quadVertexStart + 0;
			indices[quadIndexStart + 1] = quadVertexStart + 1;
			indices[quadIndexStart + 2] = quadVertexStart + 2;
			indices[quadIndexStart + 3] = quadVertexStart + 0;
			indices[quadIndexStart + 4] = quadVertexStart + 2;
			indices[quadIndexStart + 5] = quadVertexStart + 3;
		}
		if (indexCount < indexCapacity)
		{
			writeDegenerateIndexBlock(indexStart + indexCount, indexCapacity - indexCount, Mathf.Max(vertexStart, 0));
		}
	}
	private void writeDegenerateIndexBlock(int indexStart, int indexCount, int vertex)
	{
		var indices = mVertexStreams.getIndexECS().getValueColumn();
		for (int i = 0; i < indexCount; ++i)
		{
			indices[indexStart + i] = vertex;
		}
	}
}
