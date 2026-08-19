using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;
using SpatialRun = FastUISpatialRunData;

// DynamicSpatial的DrawOrder子系统。
// 负责Full/Local DrawOrder构建、RenderIndex到DrawIndex映射，以及局部Index Patch。

public sealed class FastUIDynamicDrawOrderSystem
{
	private static readonly ProfilerMarker UPLOAD_INDEX_MARKER = new("FastUI.Mesh.UploadIndexBuffer");
	private static readonly double TICK_TO_MS = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
	private readonly FastCanvas mOwnerCanvas;
	private readonly FastUIVertexStreamSystem mVertexStreams;
	private readonly FastUIBatchSystem mBatchSystem;
	private readonly FastUISpatialRunDataECSList mDynamicStrictRuns;
	private readonly FastUIIntDataECSList mDynamicMemberRenderIndices;
	private readonly FastUIIntDataECSList mDynamicNonMemberRenderIndices;
	private readonly FastUIIntDataECSList mDynamicRunBuildIndex;
	private FastUIDynamicRunOrderSystem mRunOrder;
	private FastUIIntDataECSList mDrawOrder;
	private FastUIIntDataECSList mDrawOrderBuild;
	private readonly FastUIIntDataECSList mDynamicIndexPatchDrawIndices;
	private readonly FastUIIntDataECSList mRenderToDrawIndex;
	// 每个DrawIndex对应保留Index区间的起始位置，最后一个元素保存总保留Index数量。
	// Prefix使用GeometryRange的容量而不是当前实际Quad数量；实际数量缩放只需重写本Draw，容量增长才局部移动后续Index。
	private readonly FastUIIntDataECSList mDrawIndexStarts;
	private readonly FastUIIntDataECSList mDynamicLocalDrawOrderBuild;
	private int mLastDynamicOrderPatchStart;
	private int mLastDynamicOrderPatchCount;
	private bool mDrawOrderReordered;
	private int mDrawOrderNonIdentityCount;
	public FastUIDynamicDrawOrderSystem(FastCanvas ownerCanvas, FastUIVertexStreamSystem vertexStreams, FastUIBatchSystem batchSystem,
		FastUISpatialRunDataECSList strictRuns, FastUIIntDataECSList memberRenderIndices,
		FastUIIntDataECSList nonMemberRenderIndices, FastUIIntDataECSList runBuildIndex)
	{
		mOwnerCanvas = ownerCanvas;
		mVertexStreams = vertexStreams;
		mBatchSystem = batchSystem;
		mDynamicStrictRuns = strictRuns;
		mDynamicMemberRenderIndices = memberRenderIndices;
		mDynamicNonMemberRenderIndices = nonMemberRenderIndices;
		mDynamicRunBuildIndex = runBuildIndex;
		mDrawOrder = new FastUIIntDataECSList(256);
		mDrawOrderBuild = new FastUIIntDataECSList(256);
		mDynamicIndexPatchDrawIndices = new FastUIIntDataECSList(256);
		mRenderToDrawIndex = new FastUIIntDataECSList(256);
		mDrawIndexStarts = new FastUIIntDataECSList(257);
		mDynamicLocalDrawOrderBuild = new FastUIIntDataECSList(256);
	}
	public void setRunOrderSystem(FastUIDynamicRunOrderSystem runOrder)
	{
		mRunOrder = runOrder;
	}
	public FastUIIntDataECSList getRenderToDrawIndex()
	{
		return mRenderToDrawIndex;
	}
	public FastUIIntDataECSList getDrawOrder()
	{
		return mDrawOrder;
	}
	public FastUIIntDataECSList getDynamicIndexPatchDrawIndices()
	{
		return mDynamicIndexPatchDrawIndices;
	}
	public bool isReordered()
	{
		return mDrawOrderReordered;
	}
	public int getLastPatchStart()
	{
		return mLastDynamicOrderPatchStart;
	}
	public int getLastPatchCount()
	{
		return mLastDynamicOrderPatchCount;
	}
	public void setLastPatch(int start, int count)
	{
		mLastDynamicOrderPatchStart = start;
		mLastDynamicOrderPatchCount = count;
	}
	public void clear()
	{
		mDrawOrder.Clear();
		mDrawOrderBuild.Clear();
		mDynamicIndexPatchDrawIndices.Clear();
		mDrawIndexStarts.Clear();
		mDynamicLocalDrawOrderBuild.Clear();
		mDrawOrderReordered = false;
		mDrawOrderNonIdentityCount = 0;
		mLastDynamicOrderPatchStart = 0;
		mLastDynamicOrderPatchCount = 0;
	}
	public void ensureCapacity(int count)
	{
		if (count <= mRenderToDrawIndex.Count)
		{
			return;
		}
		int capacity = Mathf.NextPowerOfTwo(Mathf.Max(count, 4));
		// RenderToDraw需要按RenderIndex直接寻址，因此把Count补到目标规模。
		// EasyECS会在Add时自行处理底层resize，FastUI不额外修改Capacity。
		mRenderToDrawIndex.EnsureCount(capacity);
	}
	public void dispose()
	{
		mDrawOrder.Dispose();
		mDrawOrderBuild.Dispose();
		mDynamicIndexPatchDrawIndices.Dispose();
		mRenderToDrawIndex.Dispose();
		mDrawIndexStarts.Dispose();
		mDynamicLocalDrawOrderBuild.Dispose();
		mRunOrder = null;
	}
	// Local RunOrder真正发生Permutation时，只修补受影响Draw区间的Index和RenderToDraw映射。
	// 可变几何下同一Draw位置的Index数量可能不同，因此Patch前先验证变化区间前后的总Index跨度不变。
	public void applyDynamicOrderIndexPatch(List<FastRawImage> renderElements, ref FastUIFrameStats stats)
	{
		if (!hasValidIndexLayout(renderElements))
		{
			rebuildAndUploadFullIndexBuffer(renderElements, true, ref stats);
			return;
		}
		int totalIndexCount = getTotalIndexCount();
		if (totalIndexCount > mVertexStreams.getGPUIndexCapacity())
		{
			rebuildAndUploadFullIndexBuffer(renderElements, true, ref stats);
			return;
		}
		int drawStart = Mathf.Clamp(mLastDynamicOrderPatchStart, 0, renderElements.Count);
		int drawCount = Mathf.Clamp(mLastDynamicOrderPatchCount, 0, renderElements.Count - drawStart);
		if (drawCount <= 0)
		{
			return;
		}
		int drawEnd = drawStart + drawCount;
		int indexStart = getIndexStartForDrawIndex(drawStart);
		int oldIndexEnd = getIndexStartForDrawIndex(drawEnd);
		int newPatchIndexCount = 0;
		for (int drawIndex = drawStart; drawIndex < drawEnd; ++drawIndex)
		{
			int renderIndex = getRenderIndexForDrawIndex(drawIndex);
			FastRawImage element = getElement(renderElements, renderIndex);
			newPatchIndexCount += getElementIndexCapacity(element);
		}
		if (indexStart + newPatchIndexCount != oldIndexEnd)
		{
			patchIndexCapacityRange(renderElements, drawStart, drawEnd, true, ref stats);
			stats.mDynamicBatchPatchedDrawCount += drawCount;
			++stats.mDynamicBatchIndexPatchCount;
			return;
		}
		long patchBuildTick = System.Diagnostics.Stopwatch.GetTimestamp();
		var prefixColumn = mDrawIndexStarts.getValueColumn();
		int writeIndex = indexStart;
		for (int drawIndex = drawStart; drawIndex < drawEnd; ++drawIndex)
		{
			prefixColumn[drawIndex] = writeIndex;
			int renderIndex = getRenderIndexForDrawIndex(drawIndex);
			FastRawImage element = getElement(renderElements, renderIndex);
			int indexCapacity = getElementIndexCapacity(element);
			writeIndexBlock(writeIndex, renderIndex, element, indexCapacity);
			writeIndex += indexCapacity;
		}
		prefixColumn[drawEnd] = writeIndex;
		stats.mIndexBuildCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - patchBuildTick) * TICK_TO_MS;
		if (newPatchIndexCount > 0)
		{
			long patchUploadTick = System.Diagnostics.Stopwatch.GetTimestamp();
			using (UPLOAD_INDEX_MARKER.Auto())
			{
				mVertexStreams.uploadIndexRangeDirect(indexStart, indexStart, newPatchIndexCount);
			}
			stats.mIndexUploadCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - patchUploadTick) * TICK_TO_MS;
			++stats.mIndexUploadCallCount;
			stats.mUploadedIndexCount += newPatchIndexCount;
		}
		stats.mDynamicBatchPatchedDrawCount += drawCount;
		++stats.mDynamicBatchIndexPatchCount;
		stats.mIndexRebuilt = true;
		mVertexStreams.setCurrentIndexCount(totalIndexCount);
	}
	public bool patchIndexRange(List<FastRawImage> renderElements, int renderStart, int renderCount, ref FastUIFrameStats stats)
	{
		if (renderCount <= 0 || renderElements.Count == 0)
		{
			return false;
		}
		if (mDrawOrderReordered)
		{
			return patchDynamicIndexRange(renderElements, renderStart, renderCount, ref stats);
		}
		if (!hasValidIndexLayout(renderElements))
		{
			rebuildAndUploadFullIndexBuffer(renderElements, false, ref stats);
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
			rebuildAndUploadFullIndexBuffer(renderElements, false, ref stats);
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
	// Local DrawOrder只展开受影响Run窗口，未发生Permutation时不会扫描成员或上传Index。
	public bool rebuildDrawOrderFromRunOrderLocal(int count, int drawPatchStart, int drawPatchEnd, ref FastUIFrameStats stats)
	{
		if (mDrawOrder.Count != count || drawPatchStart < 0 || drawPatchEnd < drawPatchStart || mRunOrder.getCount() == 0 ||
			mRunOrder.getPatchKeys().Count == 0)
		{
			mRunOrder.clearPatchMarks();
			return false;
		}
		int drawStart = Mathf.Clamp(drawPatchStart, 0, count - 1);
		int drawEnd = Mathf.Clamp(drawPatchEnd, drawStart, count - 1);
		int localCount = drawEnd - drawStart + 1;
		int selectedStartKey = -1;
		int patchKeyCount = mRunOrder.getPatchKeys().Count;
		var patchKeys = mRunOrder.getPatchKeys().getValueColumn();
		var patchMarked = mRunOrder.getPatchMarkedFlags().getValueColumn();
		var strictMemberStarts = mDynamicStrictRuns.getMemberStartColumn();
		var strictMemberCounts = mDynamicStrictRuns.getMemberCountColumn();
		for (int patchIndex = 0; patchIndex < patchKeyCount; ++patchIndex)
		{
			int candidateKey = patchKeys[patchIndex];
			if (!mRunOrder.isKeyPresent(candidateKey) || !patchMarked[candidateKey])
			{
				continue;
			}
			int prevKey = mRunOrder.getPreviousKey(candidateKey);
			if (prevKey >= 0 && patchMarked[prevKey])
			{
				continue;
			}
			int cursorKey = candidateKey;
			int accumulatedMemberCount = 0;
			int markedSeen = 0;
			int visited = 0;
			while (cursorKey >= 0 && accumulatedMemberCount < localCount)
			{
				int runIndex = findDynamicStrictRunByMemberStart(cursorKey);
				if (runIndex < 0)
				{
					break;
				}
				accumulatedMemberCount += strictMemberCounts[runIndex];
				if (patchMarked[cursorKey])
				{
					++markedSeen;
				}
				cursorKey = mRunOrder.getNext(cursorKey);
				if (++visited > FastUISpatialUtility.MAX_LOCAL_RUN_ORDER_RUN_COUNT)
				{
					break;
				}
			}
			if (accumulatedMemberCount == localCount && markedSeen == patchKeyCount)
			{
				selectedStartKey = candidateKey;
				break;
			}
		}
		if (selectedStartKey < 0)
		{
			mRunOrder.clearPatchMarks();
			return rebuildDrawOrderFromRunOrder(count, ref stats);
		}
		mDynamicLocalDrawOrderBuild.Clear();
		int runKey = selectedStartKey;
		int builtMemberCount = 0;
		int runVisitCount = 0;
		var memberRenderIndices = mDynamicMemberRenderIndices.getValueColumn();
		while (runKey >= 0 && builtMemberCount < localCount)
		{
			int runIndex = findDynamicStrictRunByMemberStart(runKey);
			if (runIndex < 0)
			{
				mDynamicLocalDrawOrderBuild.Clear();
				mRunOrder.clearPatchMarks();
				return rebuildDrawOrderFromRunOrder(count, ref stats);
			}
			int runMemberStart = strictMemberStarts[runIndex];
			int runMemberCount = strictMemberCounts[runIndex];
			if (builtMemberCount + runMemberCount > localCount)
			{
				mDynamicLocalDrawOrderBuild.Clear();
				mRunOrder.clearPatchMarks();
				return rebuildDrawOrderFromRunOrder(count, ref stats);
			}
			++stats.mDynamicBatchLocalDrawOrderRunCount;
			++stats.mDynamicBatchRunOrderListVisitCount;
			for (int memberOffset = 0; memberOffset < runMemberCount; ++memberOffset)
			{
				mDynamicLocalDrawOrderBuild.Add(new FastUIIntData { mValue = memberRenderIndices[runMemberStart + memberOffset] });
				++stats.mDynamicBatchLocalDrawOrderMemberCount;
			}
			builtMemberCount += runMemberCount;
			runKey = mRunOrder.getNext(runKey);
			if (++runVisitCount > FastUISpatialUtility.MAX_LOCAL_RUN_ORDER_RUN_COUNT)
			{
				mDynamicLocalDrawOrderBuild.Clear();
				mRunOrder.clearPatchMarks();
				return rebuildDrawOrderFromRunOrder(count, ref stats);
			}
		}
		if (builtMemberCount != localCount || mDynamicLocalDrawOrderBuild.Count != localCount)
		{
			mDynamicLocalDrawOrderBuild.Clear();
			mRunOrder.clearPatchMarks();
			return rebuildDrawOrderFromRunOrder(count, ref stats);
		}
		var drawOrderColumn = mDrawOrder.getValueColumn();
		var localDrawColumn = mDynamicLocalDrawOrderBuild.getValueColumn();
		int firstChangedLocal = -1;
		int lastChangedLocal = -1;
		for (int compareLocalIndex = 0; compareLocalIndex < localCount; ++compareLocalIndex)
		{
			int compareDrawIndex = drawStart + compareLocalIndex;
			if (drawOrderColumn[compareDrawIndex] == localDrawColumn[compareLocalIndex])
			{
				continue;
			}
			if (firstChangedLocal < 0)
			{
				firstChangedLocal = compareLocalIndex;
			}
			lastChangedLocal = compareLocalIndex;
		}
		if (firstChangedLocal < 0)
		{
			mDynamicLocalDrawOrderBuild.Clear();
			mRunOrder.clearPatchMarks();
			mLastDynamicOrderPatchStart = 0;
			mLastDynamicOrderPatchCount = 0;
			return false;
		}
		var renderToDrawColumn = mRenderToDrawIndex.getValueColumn();
		for (int applyLocalIndex = firstChangedLocal; applyLocalIndex <= lastChangedLocal; ++applyLocalIndex)
		{
			int applyDrawIndex = drawStart + applyLocalIndex;
			int oldRenderIndex = drawOrderColumn[applyDrawIndex];
			int newRenderIndex = localDrawColumn[applyLocalIndex];
			if (oldRenderIndex == newRenderIndex)
			{
				continue;
			}
			if (oldRenderIndex != applyDrawIndex)
			{
				--mDrawOrderNonIdentityCount;
			}
			if (newRenderIndex != applyDrawIndex)
			{
				++mDrawOrderNonIdentityCount;
			}
			drawOrderColumn[applyDrawIndex] = newRenderIndex;
			renderToDrawColumn[newRenderIndex] = applyDrawIndex;
		}
		mDrawOrderReordered = mDrawOrderNonIdentityCount > 0;
		mLastDynamicOrderPatchStart = drawStart + firstChangedLocal;
		mLastDynamicOrderPatchCount = lastChangedLocal - firstChangedLocal + 1;
		mDynamicLocalDrawOrderBuild.Clear();
		mRunOrder.clearPatchMarks();
		++stats.mDynamicBatchOrderChangedFrameCount;
		return true;
	}
	private int findDynamicStrictRunByMemberStart(int memberStart)
	{
		int low = 0;
		int high = mDynamicStrictRuns.Count - 1;
		var memberStarts = mDynamicStrictRuns.getMemberStartColumn();
		while (low <= high)
		{
			int middle = (low + high) >> 1;
			int currentStart = memberStarts[middle];
			if (memberStart < currentStart)
			{
				high = middle - 1;
			}
			else if (memberStart > currentStart)
			{
				low = middle + 1;
			}
			else
			{
				return middle;
			}
		}
		return -1;
	}
	public bool rebuildDrawOrderFromRunOrder(int count, ref FastUIFrameStats stats)
	{
		return rebuildDrawOrderFromRunOrderFusedPersistent(count, ref stats);
	}
	// Full DrawOrder使用持久Build Buffer，构建时同步比较Old/New和统计NonIdentity，避免额外全量扫描。
	private bool rebuildDrawOrderFromRunOrderFusedPersistent(int count, ref FastUIFrameStats stats)
	{
		mRunOrder.clearPatchMarks();
		prepareDrawOrderBuildBuffer(count);
		var strictMemberStarts = mDynamicStrictRuns.getMemberStartColumn();
		var strictMemberCounts = mDynamicStrictRuns.getMemberCountColumn();
		var memberRenderIndices = mDynamicMemberRenderIndices.getValueColumn();
		var nonMemberIndices = mDynamicNonMemberRenderIndices.getValueColumn();
		var buildColumn = mDrawOrderBuild.getValueColumn();
		bool hasOldDrawOrder = mDrawOrder.Count == count;
		var oldDrawOrderColumn = mDrawOrder.getValueColumn();
		int firstChanged = -1;
		int lastChanged = -1;
		int nonIdentityCount = 0;
		int writeIndex = 0;
		int runKey = mRunOrder.getHeadKey();
		int runVisitCount = 0;
		while (runKey >= 0 && runVisitCount < mRunOrder.getCount())
		{
			++stats.mDynamicBatchRunOrderListVisitCount;
			int runIndex = findDynamicStrictRunByMemberStart(runKey);
			if (runIndex < 0)
			{
				return false;
			}
			int runMemberStart = strictMemberStarts[runIndex];
			int runMemberCount = strictMemberCounts[runIndex];
			if (writeIndex + runMemberCount > count)
			{
				return false;
			}
			for (int memberOffset = 0; memberOffset < runMemberCount; ++memberOffset)
			{
				int newRenderIndex = memberRenderIndices[runMemberStart + memberOffset];
				buildColumn[writeIndex] = newRenderIndex;
				int oldRenderIndex = hasOldDrawOrder ? oldDrawOrderColumn[writeIndex] : writeIndex;
				if (oldRenderIndex != newRenderIndex)
				{
					if (firstChanged < 0)
					{
						firstChanged = writeIndex;
					}
					lastChanged = writeIndex;
				}
				if (newRenderIndex != writeIndex)
				{
					++nonIdentityCount;
				}
				++writeIndex;
				++stats.mDynamicBatchFullDrawOrderMemberCount;
			}
			runKey = mRunOrder.getNext(runKey);
			++runVisitCount;
		}
		if (runVisitCount != mRunOrder.getCount() || runKey >= 0)
		{
			return false;
		}
		for (int i = 0; i < mDynamicNonMemberRenderIndices.Count; ++i)
		{
			if (writeIndex >= count)
			{
				return false;
			}
			int newRenderIndex = nonMemberIndices[i];
			buildColumn[writeIndex] = newRenderIndex;
			int oldRenderIndex = hasOldDrawOrder ? oldDrawOrderColumn[writeIndex] : writeIndex;
			if (oldRenderIndex != newRenderIndex)
			{
				if (firstChanged < 0)
				{
					firstChanged = writeIndex;
				}
				lastChanged = writeIndex;
			}
			if (newRenderIndex != writeIndex)
			{
				++nonIdentityCount;
			}
			++writeIndex;
			++stats.mDynamicBatchFullDrawOrderMemberCount;
		}
		while (writeIndex < count)
		{
			int newRenderIndex = writeIndex;
			buildColumn[writeIndex] = newRenderIndex;
			int oldRenderIndex = hasOldDrawOrder ? oldDrawOrderColumn[writeIndex] : writeIndex;
			if (oldRenderIndex != newRenderIndex)
			{
				if (firstChanged < 0)
				{
					firstChanged = writeIndex;
				}
				lastChanged = writeIndex;
			}
			++writeIndex;
			++stats.mDynamicBatchFullDrawOrderMemberCount;
		}
		mDrawOrderNonIdentityCount = nonIdentityCount;
		mDrawOrderReordered = nonIdentityCount > 0;
		if (firstChanged < 0)
		{
			mLastDynamicOrderPatchStart = 0;
			mLastDynamicOrderPatchCount = 0;
			return false;
		}
		FastUIIntDataECSList previousDrawOrder = mDrawOrder;
		mDrawOrder = mDrawOrderBuild;
		mDrawOrderBuild = previousDrawOrder;
		mLastDynamicOrderPatchStart = firstChanged;
		mLastDynamicOrderPatchCount = lastChanged - firstChanged + 1;
		var committedDrawOrderColumn = mDrawOrder.getValueColumn();
		var renderToDrawColumn = mRenderToDrawIndex.getValueColumn();
		int mapStart = hasOldDrawOrder ? firstChanged : 0;
		int mapEnd = hasOldDrawOrder ? lastChanged + 1 : count;
		for (int rebuildMapDrawIndex = mapStart; rebuildMapDrawIndex < mapEnd; ++rebuildMapDrawIndex)
		{
			int renderIndex = committedDrawOrderColumn[rebuildMapDrawIndex];
			renderToDrawColumn[renderIndex] = rebuildMapDrawIndex;
		}
		++stats.mDynamicBatchOrderChangedFrameCount;
		return true;
	}
	// 只有元素数量变化时才调整Build Buffer Count，正常Full Spatial直接覆盖已有Column。
	private void prepareDrawOrderBuildBuffer(int count)
	{
		if (mDrawOrderBuild.Count == count)
		{
			return;
		}
		mDrawOrderBuild.Clear();
		mDrawOrderBuild.EnsureCount(count);
	}
	public int getRenderIndexForDrawIndex(int drawIndex)
	{
		if ((uint)drawIndex < (uint)mDrawOrder.Count)
		{
			return mDrawOrder[drawIndex].mValue;
		}
		return drawIndex;
	}
	public int getIndexStartForDrawIndex(int drawIndex)
	{
		if (mDrawIndexStarts.Count == 0)
		{
			return 0;
		}
		if (drawIndex <= 0)
		{
			return mDrawIndexStarts[0].mValue;
		}
		if (drawIndex >= mDrawIndexStarts.Count)
		{
			return mDrawIndexStarts[mDrawIndexStarts.Count - 1].mValue;
		}
		return mDrawIndexStarts[drawIndex].mValue;
	}
	public int getTotalIndexCount()
	{
		return mDrawIndexStarts.Count > 0 ? mDrawIndexStarts[mDrawIndexStarts.Count - 1].mValue : 0;
	}
	// Strict静态顺序新增一个RenderSlot时，先在Prefix中插入一个0容量槽位。
	// 后续局部Capacity Patch只需生成新增元素Index并平移后缀，不需要重建全部Index。
	public bool prepareStaticRenderSlotInsert(int renderIndex, int oldRenderCount)
	{
		if (mDrawOrderReordered || mDrawOrder.Count > 0 || oldRenderCount < 0 || mDrawIndexStarts.Count != oldRenderCount + 1)
		{
			return false;
		}
		int insertIndex = Mathf.Clamp(renderIndex, 0, oldRenderCount);
		int indexStart = getIndexStartForDrawIndex(insertIndex);
		mDrawIndexStarts.Insert(insertIndex + 1, new FastUIIntData { mValue = indexStart });
		return true;
	}
	public int calculateTotalIndexCapacity(List<FastRawImage> renderElements)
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
	// Full Index构建同时生成DrawIndex到保留IndexStart的前缀表。
	// 单Quad的VertexCapacity仍然是4，因此普通UI不会因为容量机制额外增加Index。
	public int writeFullIndexBuffer(List<FastRawImage> renderElements)
	{
		int count = renderElements != null ? renderElements.Count : 0;
		int totalIndexCount = calculateTotalIndexCapacity(renderElements);
		mVertexStreams.ensureCPUIndexCapacity(totalIndexCount);
		ensureIndexPrefixCount(count + 1);
		var prefixColumn = mDrawIndexStarts.getValueColumn();
		int drawOrderCount = mDrawOrder.Count;
		var drawOrderColumn = mDrawOrder.getValueColumn();
		int indexStart = 0;
		for (int drawIndex = 0; drawIndex < count; ++drawIndex)
		{
			prefixColumn[drawIndex] = indexStart;
			int renderIndex = (uint)drawIndex < (uint)drawOrderCount ? drawOrderColumn[drawIndex] : drawIndex;
			FastRawImage element = getElement(renderElements, renderIndex);
			int indexCapacity = getElementIndexCapacity(element);
			writeIndexBlock(indexStart, renderIndex, element, indexCapacity);
			indexStart += indexCapacity;
		}
		prefixColumn[count] = indexStart;
		return indexStart;
	}
	// Dynamic顺序下先把Render Dirty映射到DrawIndex；容量不变时只重写离散Draw，容量变化时扩大为一个连续Draw窗口做局部布局移动。
	public bool patchDynamicIndexRange(List<FastRawImage> renderElements, int renderStart, int renderCount, ref FastUIFrameStats stats)
	{
		if (!hasValidIndexLayout(renderElements))
		{
			rebuildAndUploadFullIndexBuffer(renderElements, false, ref stats);
			return true;
		}
		int start = Mathf.Clamp(renderStart, 0, renderElements.Count);
		int end = Mathf.Clamp(renderStart + renderCount, start, renderElements.Count);
		if (end <= start)
		{
			return false;
		}
		mDynamicIndexPatchDrawIndices.Clear();
		var renderToDrawColumn = mRenderToDrawIndex.getValueColumn();
		for (int renderIndex = start; renderIndex < end; ++renderIndex)
		{
			if ((uint)renderIndex >= (uint)mRenderToDrawIndex.Count)
			{
				continue;
			}
			mDynamicIndexPatchDrawIndices.Add(new FastUIIntData { mValue = renderToDrawColumn[renderIndex] });
		}
		if (mDynamicIndexPatchDrawIndices.Count == 0)
		{
			return false;
		}
		mDynamicIndexPatchDrawIndices.SortFast();
		var patchDrawColumn = mDynamicIndexPatchDrawIndices.getValueColumn();
		var drawOrderColumn = mDrawOrder.getValueColumn();
		bool capacityChanged = false;
		for (int i = 0; i < mDynamicIndexPatchDrawIndices.Count; ++i)
		{
			int drawIndex = patchDrawColumn[i];
			int renderIndex = (uint)drawIndex < (uint)mDrawOrder.Count ? drawOrderColumn[drawIndex] : drawIndex;
			FastRawImage element = getElement(renderElements, renderIndex);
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
			int drawEnd = patchDrawColumn[mDynamicIndexPatchDrawIndices.Count - 1] + 1;
			return patchIndexCapacityRange(renderElements, drawStart, drawEnd, true, ref stats);
		}
		int totalIndexCount = getTotalIndexCount();
		if (totalIndexCount > mVertexStreams.getGPUIndexCapacity())
		{
			rebuildAndUploadFullIndexBuffer(renderElements, false, ref stats);
			return true;
		}
		long buildTick = System.Diagnostics.Stopwatch.GetTimestamp();
		for (int i = 0; i < mDynamicIndexPatchDrawIndices.Count; ++i)
		{
			int drawIndex = patchDrawColumn[i];
			int renderIndex = (uint)drawIndex < (uint)mDrawOrder.Count ? drawOrderColumn[drawIndex] : drawIndex;
			FastRawImage element = getElement(renderElements, renderIndex);
			writeIndexBlock(getIndexStartForDrawIndex(drawIndex), renderIndex, element, getElementIndexCapacity(element));
		}
		stats.mIndexBuildCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - buildTick) * TICK_TO_MS;
		int rangeCount = 1;
		for (int i = 1; i < mDynamicIndexPatchDrawIndices.Count; ++i)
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
			for (int uploadRangeIndex = 1; uploadRangeIndex <= mDynamicIndexPatchDrawIndices.Count; ++uploadRangeIndex)
			{
				bool flush = uploadRangeIndex == mDynamicIndexPatchDrawIndices.Count || patchDrawColumn[uploadRangeIndex] != previous + 1;
				if (flush)
				{
					int indexStart = getIndexStartForDrawIndex(rangeStart);
					int indexCount = getIndexStartForDrawIndex(previous + 1) - indexStart;
					uploadIndexRange(indexStart, indexCount, ref stats);
					if (uploadRangeIndex < mDynamicIndexPatchDrawIndices.Count)
					{
						rangeStart = patchDrawColumn[uploadRangeIndex];
					}
				}
				if (uploadRangeIndex < mDynamicIndexPatchDrawIndices.Count)
				{
					previous = patchDrawColumn[uploadRangeIndex];
				}
			}
		}
		mVertexStreams.setCurrentIndexCount(totalIndexCount);
		return false;
	}
	// Index容量变化只移动受影响窗口之后的CPU Index，并对Prefix后缀做delta修正。
	// 如果GPU IndexBuffer扩容，Unity会丢弃旧内容，此时只需要重新上传已生成的整段CPU Index，不必重新生成所有元素索引。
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
	// 局部Index Patch必须保持O(1)布局校验。
	// Geometry拓扑变化由局部Index Capacity Patch维护Prefix，因此这里仍然只做Count与当前总保留Index数量的O(1)校验。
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
		// Prefix表只需要保证Count正确，底层容量增长交给EasyECS Add路径。
		mDrawIndexStarts.EnsureCount(count);
	}
	private void rebuildAndUploadFullIndexBuffer(List<FastRawImage> renderElements, bool dynamicFallback, ref FastUIFrameStats stats)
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
		if (dynamicFallback)
		{
			++stats.mDynamicBatchFullIndexRebuildCount;
		}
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
		var hiddenRaw = mBatchSystem.getIndexHiddenRenderRanges();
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
