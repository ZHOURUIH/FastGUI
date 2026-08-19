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
	private bool mDrawOrderReordered;
	public FastUIDrawOrderSystem(FastCanvas ownerCanvas, FastUIVertexStreamSystem vertexStreams, FastUIBatchSystem batchSystem)
	{
		mOwnerCanvas = ownerCanvas;
		mVertexStreams = vertexStreams;
		mBatchSystem = batchSystem;
		mDrawOrder = new Int_ECSList(256);
		mRenderToDrawIndex = new Int_ECSList(256);
		mDrawIndexStarts = new Int_ECSList(257);
		mIndexPatchDrawIndices = new Int_ECSList(256);
	}
	public bool isReordered() { return mDrawOrderReordered; }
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
	public bool prepareStaticRenderSlotInsert(int renderIndex, int oldRenderCount)
	{
		if (mDrawOrderReordered || mDrawOrder.Count > 0 || oldRenderCount < 0 || mDrawIndexStarts.Count != oldRenderCount + 1)
		{
			return false;
		}
		int insertIndex = Mathf.Clamp(renderIndex, 0, oldRenderCount);
		int indexStart = getIndexStartForDrawIndex(insertIndex);
		mDrawIndexStarts.Insert(insertIndex + 1, indexStart);
		return true;
	}
	public int writeFullIndexBuffer(List<FastRawImage> renderElements)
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
			FastRawImage element = getElement(renderElements, renderIndex);
			int indexCapacity = getElementIndexCapacity(element);
			writeIndexBlock(indexStart, renderIndex, element, indexCapacity);
			indexStart += indexCapacity;
		}
		prefixColumn[count] = indexStart;
		return indexStart;
	}
	public bool patchIndexRange(List<FastRawImage> renderElements, int renderStart, int renderCount, ref FastUIFrameStats stats)
	{
		if (renderCount <= 0 || renderElements == null || renderElements.Count == 0)
		{
			return false;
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
			FastRawImage element = renderElements[drawIndex];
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
	}
	private int calculateTotalIndexCapacity(List<FastRawImage> renderElements)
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
	private bool patchReorderedIndexRange(List<FastRawImage> renderElements, int renderStart, int renderCount, ref FastUIFrameStats stats)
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
			FastRawImage element = getElement(renderElements, getRenderIndexForDrawIndex(drawIndex));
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
			FastRawImage element = getElement(renderElements, renderIndex);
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
	private bool patchIndexCapacityRange(List<FastRawImage> renderElements, int drawStart, int drawEnd, bool useDrawOrder, ref FastUIFrameStats stats)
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
			FastRawImage element = getElement(renderElements, renderIndex);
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
			mVertexStreams.uploadIndexRangeDirect(indexStart, indexStart, indexCount);
		}
		stats.mIndexUploadCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - uploadTick) * TICK_TO_MS;
		++stats.mIndexUploadCallCount;
		stats.mUploadedIndexCount += indexCount;
	}
	private bool hasValidIndexLayout(List<FastRawImage> renderElements)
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
	private void rebuildAndUploadFullIndexBuffer(List<FastRawImage> renderElements, ref FastUIFrameStats stats)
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
				mVertexStreams.uploadIndexRangeDirect(0, 0, totalIndexCount);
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
	private FastRawImage getElement(List<FastRawImage> renderElements, int renderIndex)
	{
		return renderElements != null && renderIndex >= 0 && renderIndex < renderElements.Count ? renderElements[renderIndex] : null;
	}
	private int getElementIndexCount(FastRawImage element)
	{
		if (element == null || element.getCanvas() != mOwnerCanvas || element.getVertexSlot() < 0)
		{
			return 0;
		}
		return mVertexStreams.getGeometryIndexCount(element.getVertexSlot());
	}
	private int getElementIndexCapacity(FastRawImage element)
	{
		if (element == null || element.getCanvas() != mOwnerCanvas || element.getVertexSlot() < 0)
		{
			return 0;
		}
		return mVertexStreams.getGeometryIndexCapacity(element.getVertexSlot());
	}
	private void writeIndexBlock(int indexStart, int sourceRenderIndex, FastRawImage element, int indexCapacity)
	{
		if (indexCapacity <= 0 || element == null)
		{
			return;
		}
		int indexCount = getElementIndexCount(element);
		int vertexStart = mVertexStreams.getGeometryVertexStart(element.getVertexSlot());
		if (!element.isRenderActive() || !element.getVisible() || element.isCulled() || isIndexHidden(sourceRenderIndex))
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
	private bool isIndexHidden(int renderIndex)
	{
		int low = 0;
		int high = mBatchSystem.getIndexHiddenRenderRanges().Count - 1;
		FastUIRangeData_ECSList hiddenRaw = mBatchSystem.getIndexHiddenRenderRanges();
		var starts = hiddenRaw.getStartColumn();
		var ends = hiddenRaw.getEndColumn();
		while (low <= high)
		{
			int mid = (low + high) >> 1;
			if (renderIndex < starts[mid])
			{
				high = mid - 1;
			}
			else if (renderIndex >= ends[mid])
			{
				low = mid + 1;
			}
			else
			{
				return true;
			}
		}
		return false;
	}
}
