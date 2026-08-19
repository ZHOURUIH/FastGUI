using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;
using SpatialBounds = FastUISpatialBoundsData;
using SpatialRun = FastUISpatialRunData;
using BatchRun = FastUIBatchRunData;

// FastUI动态空间排序主子系统。
// 负责Bounds、StrictRun、Full/Incremental Spatial更新，并协调RunOrder和DrawOrder两个子系统。
// 当局部更新无法安全完成时由这里统一回退到Full Spatial。

public sealed class FastUIDynamicSpatialSystem
{
	private const int ADAPTIVE_CURSOR_MIN_RANGE_COUNT = 16;
	private const int ADAPTIVE_CURSOR_MIN_ESTIMATED_SCAN_COUNT = 64;
	private static readonly ProfilerMarker BUILD_DRAW_STRUCTURE_MARKER = new("FastUI.Mesh.BuildDrawStructure");
	private static readonly ProfilerMarker DYNAMIC_SPATIAL_BATCH_MARKER = new("FastUI.Mesh.DynamicSpatialBatch");
	private static readonly ProfilerMarker UPLOAD_INDEX_MARKER = new("FastUI.Mesh.UploadIndexBuffer");
	private static readonly ProfilerMarker BUILD_BATCH_RANGE_MARKER = new("FastUI.Mesh.BuildBatchRange");
	private static readonly double TICK_TO_MS = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
	private readonly FastCanvas mOwnerCanvas;
	private readonly FastUIVertexStreamSystem mVertexStreams;
	private readonly FastUIBatchSystem mBatchSystem;
	private readonly FastUIRangeDataECSList mPendingDynamicSpatialRanges;
	private readonly FastUIIntDataECSList mDynamicRunBuildIndex;
	private readonly FastUIIntDataECSList mDynamicRenderToMemberIndex;
	private readonly FastUIBoolDataECSList mDynamicRunDirty;
	private readonly FastUIBoolDataECSList mDynamicRunBoundsRebuild;
	private readonly FastUIIntDataECSList mDynamicDirtyRunIndices;
	private readonly FastUIIntDataECSList mDynamicMemberRenderIndices;
	private readonly FastUIIntDataECSList mDynamicNonMemberRenderIndices;
	private readonly FastUISpatialRunDataECSList mDynamicStrictRuns;
	private readonly FastUIRangeDataECSList mDynamicPreviousDrawMemberRanges;
	private readonly FastUISpatialBoundsDataECSList mDynamicBounds;
	private readonly FastUIBoolDataECSList mDynamicBoundsValid;
	private readonly FastUIBoolDataECSList mDynamicBoundsCached;
	private readonly FastUIDynamicDrawOrderSystem mDrawOrder;
	private readonly FastUIDynamicRunOrderSystem mRunOrder;
	private int mDynamicBatchMaxInterval;
	private int mDynamicPreviousMemberCount;
	private int mDynamicPreviousNonMemberCount;
	private bool mDynamicPreviousDrawMemberRangesValid;
	public FastUIDynamicSpatialSystem(FastCanvas ownerCanvas, FastUIVertexStreamSystem vertexStreams, FastUIBatchSystem batchSystem)
	{
		mOwnerCanvas = ownerCanvas;
		mVertexStreams = vertexStreams;
		mBatchSystem = batchSystem;
		mPendingDynamicSpatialRanges = new FastUIRangeDataECSList(64);
		mDynamicRunBuildIndex = new FastUIIntDataECSList(256);
		mDynamicRenderToMemberIndex = new FastUIIntDataECSList(256);
		mDynamicRunDirty = new FastUIBoolDataECSList(256);
		mDynamicRunBoundsRebuild = new FastUIBoolDataECSList(256);
		mDynamicDirtyRunIndices = new FastUIIntDataECSList(64);
		mDynamicMemberRenderIndices = new FastUIIntDataECSList(256);
		mDynamicNonMemberRenderIndices = new FastUIIntDataECSList(256);
		mDynamicStrictRuns = new FastUISpatialRunDataECSList(64);
		mDynamicPreviousDrawMemberRanges = new FastUIRangeDataECSList(64);
		mDynamicBounds = new FastUISpatialBoundsDataECSList(256);
		mDynamicBoundsValid = new FastUIBoolDataECSList(256);
		mDynamicBoundsCached = new FastUIBoolDataECSList(256);
		mDrawOrder = new FastUIDynamicDrawOrderSystem(ownerCanvas, vertexStreams, batchSystem, mDynamicStrictRuns, mDynamicMemberRenderIndices,
			mDynamicNonMemberRenderIndices, mDynamicRunBuildIndex);
		mRunOrder = new FastUIDynamicRunOrderSystem(mDynamicStrictRuns, mDynamicMemberRenderIndices, mDynamicRunBuildIndex, mDynamicBounds, mDynamicBoundsValid);
		mDrawOrder.setRunOrderSystem(mRunOrder);
		mRunOrder.setDrawOrderSystem(mDrawOrder);
		mBatchSystem.setDrawOrderSystem(mDrawOrder);
	}
	public bool isDrawOrderReordered()
	{
		return mDrawOrder.isReordered();
	}
	public FastUIIntDataECSList getRenderToDrawIndex()
	{
		return mDrawOrder.getRenderToDrawIndex();
	}
	public int getRenderIndexForDrawIndex(int drawIndex)
	{
		return mDrawOrder.getRenderIndexForDrawIndex(drawIndex);
	}
	public bool patchIndexRange(List<FastRawImage> renderElements, int renderStart, int renderCount, ref FastUIFrameStats stats)
	{
		return mDrawOrder.patchIndexRange(renderElements, renderStart, renderCount, ref stats);
	}
	public void dispose()
	{
		mBatchSystem.setDrawOrderSystem(null);
		mDrawOrder.dispose();
		mRunOrder.dispose();
		mPendingDynamicSpatialRanges.Dispose();
		mDynamicRunBuildIndex.Dispose();
		mDynamicRenderToMemberIndex.Dispose();
		mDynamicRunDirty.Dispose();
		mDynamicRunBoundsRebuild.Dispose();
		mDynamicDirtyRunIndices.Dispose();
		mDynamicMemberRenderIndices.Dispose();
		mDynamicNonMemberRenderIndices.Dispose();
		mDynamicStrictRuns.Dispose();
		mDynamicPreviousDrawMemberRanges.Dispose();
		mDynamicBounds.Dispose();
		mDynamicBoundsValid.Dispose();
		mDynamicBoundsCached.Dispose();
	}
	private void ensureCapacity(int count)
	{
		if (count <= mDynamicRenderToMemberIndex.Count)
		{
			return;
		}
		int capacity = Mathf.NextPowerOfTwo(Mathf.Max(count, 4));
		// 需要随机索引访问的表补齐Count，容量不足时由EasyECS Add自动触发resize。
		mDynamicRunBuildIndex.EnsureCount(capacity);
		mDynamicRenderToMemberIndex.EnsureCount(capacity, -1);
		mDynamicRunDirty.EnsureCount(capacity);
		mDynamicRunBoundsRebuild.EnsureCount(capacity);
		mDynamicBounds.EnsureCount(capacity);
		mDynamicBoundsValid.EnsureCount(capacity);
		mDynamicBoundsCached.EnsureCount(capacity);
		mDrawOrder.ensureCapacity(capacity);
		mRunOrder.ensureCapacity(capacity);
	}
	public void setDynamicBatchMaxInterval(int interval)
	{
		mDynamicBatchMaxInterval = Mathf.Max(interval, 0);
		mRunOrder.setMaxInterval(mDynamicBatchMaxInterval);
	}
	public int getDynamicBatchMaxInterval()
	{
		return mDynamicBatchMaxInterval;
	}
	public bool isDynamicSpatialBatchActive()
	{
		return mDynamicBatchMaxInterval > 0 && mBatchSystem.getHiddenRenderRanges().Count == 0;
	}
	public bool prepareStaticRenderSlotInsert(int renderIndex, int oldRenderCount)
	{
		return mDynamicBatchMaxInterval <= 0 && mDrawOrder.prepareStaticRenderSlotInsert(renderIndex, oldRenderCount);
	}
	public void beginDynamicSpatialRefresh()
	{
		mPendingDynamicSpatialRanges.Clear();
	}
	public void appendDynamicSpatialRefreshRange(int renderStart, int renderCount)
	{
		if (renderCount <= 0)
		{
			return;
		}
		int start = Mathf.Max(renderStart, 0);
		int end = Mathf.Max(renderStart + renderCount, start);
		if (end <= start)
		{
			return;
		}
		if (mPendingDynamicSpatialRanges.Count > 0)
		{
			FastUIRangeDataRef last = mPendingDynamicSpatialRanges[mPendingDynamicSpatialRanges.Count - 1];
			if (start <= last.mEnd)
			{
				if (end > last.mEnd)
				{
					last.mEnd = end;
				}
				return;
			}
		}
		mPendingDynamicSpatialRanges.Add(new FastUIRangeData(start, end));
	}
	// Full Spatial重建StrictRun、RunOrder和DrawOrder。该路径是增量更新无法保证正确性时的最终兜底。
	public void rebuildFullDrawStructure(List<FastRawImage> renderElements, Material defaultMaterial, ref FastUIFrameStats stats)
	{
		using (BUILD_DRAW_STRUCTURE_MARKER.Auto())
		{
			mBatchSystem.getPendingRefreshRanges().Clear();
			mBatchSystem.getExpandedRefreshRanges().Clear();
			mBatchSystem.getMergeBuffer().Clear();
			mPendingDynamicSpatialRanges.Clear();
			buildDynamicDrawOrder(renderElements, defaultMaterial, true, ref stats);
			int elementCount = renderElements.Count;
			long buildStart = System.Diagnostics.Stopwatch.GetTimestamp();
			// writeFullIndexBuffer内部会先统计可变几何总Index并预留CPU Buffer，不在这里重复全量扫描。
			int indexCount = mDrawOrder.writeFullIndexBuffer(renderElements);
			rebuildFullBatchRuns(renderElements, defaultMaterial, ref stats);
			stats.mIndexBuildCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - buildStart) * TICK_TO_MS;
			mVertexStreams.ensureGPUIndexCapacity(Mathf.Max(indexCount, 1), ref stats);
			long uploadStart = System.Diagnostics.Stopwatch.GetTimestamp();
			using (UPLOAD_INDEX_MARKER.Auto())
			{
				if (indexCount > 0)
				{
					mVertexStreams.uploadIndexRangeDirect(0, 0, indexCount);
				}
			}
			stats.mIndexUploadCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - uploadStart) * TICK_TO_MS;
			if (indexCount > 0)
			{
				++stats.mIndexUploadCallCount;
				stats.mUploadedIndexCount += indexCount;
			}
			mVertexStreams.setCurrentIndexCount(indexCount);
			stats.mIndexRebuilt = true;
			if (mDynamicBatchMaxInterval > 0)
			{
				++stats.mDynamicBatchFullIndexRebuildCount;
			}
			long batchStart = System.Diagnostics.Stopwatch.GetTimestamp();
			mBatchSystem.applyBatchRuns(defaultMaterial, elementCount, ref stats, true);
			stats.mBatchBuildCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - batchStart) * TICK_TO_MS;
			stats.mBatchRebuilt = true;
		}
	}
	private void rebuildFullBatchRuns(List<FastRawImage> renderElements, Material defaultMaterial, ref FastUIFrameStats stats)
	{
		bool dynamicRequested = mDynamicBatchMaxInterval > 0;
		if (dynamicRequested)
		{
			++stats.mDynamicBatchFullBatchRunRebuildCount;
		}
		if (dynamicRequested && renderElements != null && isDynamicSpatialBatchActive() && mDynamicStrictRuns.Count > 0 &&
			mBatchSystem.rebuildBatchRunsFromDynamicRunOrder(mDynamicStrictRuns, mRunOrder, renderElements.Count, out int sourceRunCount))
		{
			++stats.mDynamicBatchFullBatchRunReuseCount;
			stats.mDynamicBatchFullBatchSourceRunCount += sourceRunCount;
			return;
		}
		mBatchSystem.rebuildBatchRunsFull(renderElements, defaultMaterial);
		if (dynamicRequested)
		{
			stats.mDynamicBatchFullBatchElementScanCount += renderElements != null ? renderElements.Count : 0;
		}
	}
	public bool refreshDynamicSpatialOrder(List<FastRawImage> renderElements, Material defaultMaterial, ref FastUIFrameStats stats)
	{
		if (!isDynamicSpatialBatchActive() || renderElements == null)
		{
			mPendingDynamicSpatialRanges.Clear();
			return false;
		}
		if (mDynamicStrictRuns.Count == 0)
		{
			bool fallbackChanged = buildDynamicDrawOrder(renderElements, defaultMaterial, false, ref stats);
			mPendingDynamicSpatialRanges.Clear();
			if (!fallbackChanged)
			{
				return false;
			}
			mDrawOrder.applyDynamicOrderIndexPatch(renderElements, ref stats);
			long fallbackBatchTick = System.Diagnostics.Stopwatch.GetTimestamp();
			rebuildFullBatchRuns(renderElements, defaultMaterial, ref stats);
			mBatchSystem.applyBatchRuns(defaultMaterial, renderElements.Count, ref stats, true);
			stats.mBatchBuildCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - fallbackBatchTick) * TICK_TO_MS;
			stats.mBatchRebuilt = true;
			return true;
		}
		long spatialStartTick = System.Diagnostics.Stopwatch.GetTimestamp();
		++stats.mDynamicBatchBuildCount;
		++stats.mDynamicBatchActiveFrameCount;
		bool orderChanged = false;
		using (DYNAMIC_SPATIAL_BATCH_MARKER.Auto())
		{
			bool boundsUpdated = refreshDynamicBounds(renderElements, ref stats);
			mPendingDynamicSpatialRanges.Clear();
			if (boundsUpdated)
			{
				bool runOrderTouched = false;
				int localOrderPatchStart = -1;
				int localOrderPatchEnd = -1;
				bool localRunOrderValid = getDynamicDirtyRunRange(out int dirtyRunStart, out int dirtyRunEnd) &&
					mRunOrder.tryBuildDynamicRunOrderLocal(
						dirtyRunStart,
						dirtyRunEnd,
						false,
						out runOrderTouched,
						out localOrderPatchStart,
						out localOrderPatchEnd,
						ref stats
					);
				if (!localRunOrderValid)
				{
					++stats.mDynamicBatchLocalRunOrderFallbackCount;
					bool fullRunOrderChanged = mRunOrder.buildDynamicRunOrder(ref stats);
					if (fullRunOrderChanged)
					{
						orderChanged = mDrawOrder.rebuildDrawOrderFromRunOrder(renderElements.Count, ref stats);
					}
				}
				else if (runOrderTouched)
				{
					orderChanged = mDrawOrder.rebuildDrawOrderFromRunOrderLocal(renderElements.Count, localOrderPatchStart, localOrderPatchEnd, ref stats);
				}
			}
		}
		stats.mDynamicBatchCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - spatialStartTick) * TICK_TO_MS;
		if (!orderChanged)
		{
			return false;
		}
		mDrawOrder.applyDynamicOrderIndexPatch(renderElements, ref stats);
		long batchApplyTick = System.Diagnostics.Stopwatch.GetTimestamp();
		long localBatchPatchTick = System.Diagnostics.Stopwatch.GetTimestamp();
		rebuildBatchRunsDynamicOrderPatch(renderElements, defaultMaterial, ref stats);
		stats.mBatchPatchRunsCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - localBatchPatchTick) * TICK_TO_MS;
		mBatchSystem.applyBatchRuns(defaultMaterial, renderElements.Count, ref stats, true);
		stats.mBatchBuildCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - batchApplyTick) * TICK_TO_MS;
		stats.mBatchRebuilt = true;
		return true;
	}
	// 根据StrictRun和AABB安全条件生成允许局部重排的动态顺序。
	private bool buildDynamicDrawOrder(List<FastRawImage> renderElements, Material defaultMaterial, bool refreshAllBounds, ref FastUIFrameStats stats)
	{
		int count = renderElements != null ? renderElements.Count : 0;
		bool dynamicRequested = mDynamicBatchMaxInterval > 0;
		mDrawOrder.setLastPatch(0, 0);
		if (!dynamicRequested)
		{
			bool changedToStrict = mDrawOrder.isReordered();
			clearDynamicSpatialState();
			if (changedToStrict)
			{
				mDrawOrder.setLastPatch(0, count);
				++stats.mDynamicBatchOrderChangedFrameCount;
			}
			return changedToStrict;
		}
		long spatialStartTick = System.Diagnostics.Stopwatch.GetTimestamp();
		++stats.mDynamicBatchBuildCount;
		bool dynamicActive = mBatchSystem.getHiddenRenderRanges().Count == 0;
		if (!dynamicActive)
		{
			bool changedToStrict = mDrawOrder.isReordered();
			clearDynamicSpatialState();
			if (changedToStrict)
			{
				mDrawOrder.setLastPatch(0, count);
				++stats.mDynamicBatchOrderChangedFrameCount;
			}
			stats.mDynamicBatchCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - spatialStartTick) * TICK_TO_MS;
			return changedToStrict;
		}
		ensureCapacity(count);
		++stats.mDynamicBatchActiveFrameCount;
		++stats.mDynamicBatchFullSpatialRebuildCount;
		using (DYNAMIC_SPATIAL_BATCH_MARKER.Auto())
		{
			bool canReuseDrawOrder = !refreshAllBounds && captureCurrentDrawMemberRangesForReuse(count);
			bool canReuseRunOrder = !refreshAllBounds && mRunOrder.getCount() == mDynamicStrictRuns.Count;
			bool strictRunsUnchanged = rebuildDynamicStrictRuns(renderElements, defaultMaterial, refreshAllBounds, canReuseRunOrder, ref stats);
			if (!strictRunsUnchanged)
			{
				mRunOrder.buildDynamicRunOrder(ref stats);
			}
			bool drawOrderReusable = canReuseDrawOrder && isCurrentDrawOrderEquivalentToPreviousRanges(count, ref stats);
			if (drawOrderReusable)
			{
				++stats.mDynamicBatchFullDrawOrderReuseCount;
			}
			else
			{
				mDrawOrder.rebuildDrawOrderFromRunOrder(count, ref stats);
			}
		}
		stats.mDynamicBatchCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - spatialStartTick) * TICK_TO_MS;
		return mDrawOrder.getLastPatchCount() > 0;
	}
	private bool buildDynamicDrawOrder(List<FastRawImage> renderElements, Material defaultMaterial, ref FastUIFrameStats stats)
	{
		return buildDynamicDrawOrder(renderElements, defaultMaterial, false, ref stats);
	}
	private void clearDynamicSpatialState()
	{
		mDrawOrder.clear();
		mDynamicMemberRenderIndices.Clear();
		mDynamicNonMemberRenderIndices.Clear();
		mDynamicStrictRuns.Clear();
		mDynamicPreviousDrawMemberRanges.Clear();
		mDynamicPreviousMemberCount = 0;
		mDynamicPreviousNonMemberCount = 0;
		mDynamicPreviousDrawMemberRangesValid = false;
		mRunOrder.clear();
		mDynamicDirtyRunIndices.Clear();
		mPendingDynamicSpatialRanges.Clear();
	}
	// StrictRun按BatchKey连续分段，是后续空间重排和局部Split/Merge的基本单位。
	// Full StrictRun保持单次Element Scan；同一BatchKey的Run先在局部struct中聚合，最后每个Run只写回一次ECS。
	// 写回旧槽位前直接比较旧值；全部Run一致时复用现有RunOrder。没有额外持久缓存，也没有额外同步状态。
	private bool rebuildDynamicStrictRuns(
		List<FastRawImage> renderElements,
		Material defaultMaterial,
		bool refreshAllBounds,
		bool comparePreviousRuns,
		ref FastUIFrameStats stats
	)
	{
		int count = renderElements.Count;
		int previousRunCount = mDynamicStrictRuns.Count;
		int newRunCount = 0;
		bool strictRunsUnchanged = comparePreviousRuns;
		mDynamicMemberRenderIndices.Clear();
		mDynamicNonMemberRenderIndices.Clear();
		mDynamicDirtyRunIndices.Clear();
		var renderToMember = mDynamicRenderToMemberIndex.getValueColumn();
		for (int i = 0; i < count; ++i)
		{
			renderToMember[i] = -1;
		}
		var boundsCached = mDynamicBoundsCached.getValueColumn();
		var boundsValidColumn = mDynamicBoundsValid.getValueColumn();
		var minXColumn = mDynamicBounds.getMinXColumn();
		var minYColumn = mDynamicBounds.getMinYColumn();
		var maxXColumn = mDynamicBounds.getMaxXColumn();
		var maxYColumn = mDynamicBounds.getMaxYColumn();
		var centerZColumn = mDynamicBounds.getCenterZColumn();
		bool hasCurrentRun = false;
		Material currentMaterial = null;
		Texture currentTexture = null;
		SpatialRun currentRun = default;
		++stats.mDynamicBatchStrictRunRebuildCount;
		stats.mDynamicBatchStrictElementScanCount += count;
		for (int renderIndex = 0; renderIndex < count; ++renderIndex)
		{
			FastRawImage element = renderElements[renderIndex];
			if (!mBatchSystem.isElementBatchMember(element))
			{
				boundsCached[renderIndex] = false;
				boundsValidColumn[renderIndex] = false;
				mDynamicNonMemberRenderIndices.Add(new FastUIIntData { mValue = renderIndex });
				continue;
			}
			if (refreshAllBounds || !boundsCached[renderIndex])
			{
				boundsCached[renderIndex] = true;
				bool boundsValid = mVertexStreams.tryGetGeometryBounds(element.getVertexSlot(), out FastUISpatialBoundsData bounds);
				if (boundsValid)
				{
					minXColumn[renderIndex] = bounds.mMinX;
					minYColumn[renderIndex] = bounds.mMinY;
					maxXColumn[renderIndex] = bounds.mMaxX;
					maxYColumn[renderIndex] = bounds.mMaxY;
					centerZColumn[renderIndex] = bounds.mCenterZ;
				}
				boundsValidColumn[renderIndex] = boundsValid;
				++stats.mDynamicBatchBoundsUpdateCount;
			}
			Material material = element.getRenderMaterial(defaultMaterial);
			Texture texture = element.getRenderTexture();
			int memberIndex = mDynamicMemberRenderIndices.Count;
			mDynamicMemberRenderIndices.Add(new FastUIIntData { mValue = renderIndex });
			bool memberBoundsValid = boundsValidColumn[renderIndex];
			SpatialBounds memberBounds = memberBoundsValid ? new SpatialBounds(
				minXColumn[renderIndex],
				minYColumn[renderIndex],
				maxXColumn[renderIndex],
				maxYColumn[renderIndex],
				centerZColumn[renderIndex]
			) : default;
			if (!hasCurrentRun || currentMaterial != material || currentTexture != texture)
			{
				if (hasCurrentRun)
				{
					strictRunsUnchanged &= writeDynamicStrictRun(newRunCount++, previousRunCount, currentRun);
				}
				currentRun = new SpatialRun(memberIndex, material, texture, memberBounds, memberBoundsValid);
				currentMaterial = material;
				currentTexture = texture;
				hasCurrentRun = true;
			}
			else
			{
				++currentRun.mMemberCount;
				if (!currentRun.mBoundsValid || !memberBoundsValid || Mathf.Abs(currentRun.mCenterZ - memberBounds.mCenterZ) > 0.0001f)
				{
					currentRun.mBoundsValid = false;
				}
				else
				{
					currentRun.mMinX = Mathf.Min(currentRun.mMinX, memberBounds.mMinX);
					currentRun.mMinY = Mathf.Min(currentRun.mMinY, memberBounds.mMinY);
					currentRun.mMaxX = Mathf.Max(currentRun.mMaxX, memberBounds.mMaxX);
					currentRun.mMaxY = Mathf.Max(currentRun.mMaxY, memberBounds.mMaxY);
				}
			}
			renderToMember[renderIndex] = memberIndex;
		}
		if (hasCurrentRun)
		{
			strictRunsUnchanged &= writeDynamicStrictRun(newRunCount++, previousRunCount, currentRun);
		}
		if (newRunCount < previousRunCount)
		{
			mDynamicStrictRuns.RemoveRange(newRunCount, previousRunCount - newRunCount);
			strictRunsUnchanged = false;
		}
		return strictRunsUnchanged && newRunCount == previousRunCount;
	}
	private bool writeDynamicStrictRun(int runIndex, int previousRunCount, SpatialRun run)
	{
		if (runIndex >= previousRunCount)
		{
			mDynamicStrictRuns.Add(run);
			return false;
		}
		FastUISpatialRunDataRef oldRun = mDynamicStrictRuns[runIndex];
		bool unchanged = oldRun.mMemberStart == run.mMemberStart && oldRun.mMemberCount == run.mMemberCount &&
			oldRun.mMaterial == run.mMaterial && oldRun.mTexture == run.mTexture && oldRun.mBoundsValid == run.mBoundsValid &&
			oldRun.mMinX == run.mMinX && oldRun.mMinY == run.mMinY && oldRun.mMaxX == run.mMaxX &&
			oldRun.mMaxY == run.mMaxY && oldRun.mCenterZ == run.mCenterZ;
		if (unchanged)
		{
			return true;
		}
		oldRun.mMemberStart = run.mMemberStart;
		oldRun.mMemberCount = run.mMemberCount;
		oldRun.mMaterial = run.mMaterial;
		oldRun.mTexture = run.mTexture;
		oldRun.mMinX = run.mMinX;
		oldRun.mMinY = run.mMinY;
		oldRun.mMaxX = run.mMaxX;
		oldRun.mMaxY = run.mMaxY;
		oldRun.mCenterZ = run.mCenterZ;
		oldRun.mBoundsValid = run.mBoundsValid;
		return false;
	}
	// Full Spatial覆盖StrictRun之前，只快照旧RunOrder展开后的Member Range。
	// Range数量等于重排后的连续段数量，通常远小于Element数量；不访问旧RenderToDraw，也不展开Member。
	private bool captureCurrentDrawMemberRangesForReuse(int count)
	{
		mDynamicPreviousDrawMemberRanges.Clear();
		mDynamicPreviousMemberCount = mDynamicMemberRenderIndices.Count;
		mDynamicPreviousNonMemberCount = mDynamicNonMemberRenderIndices.Count;
		mDynamicPreviousDrawMemberRangesValid = false;
		if (mDrawOrder.getDrawOrder().Count != count || mDrawOrder.getRenderToDrawIndex().Count < count ||
			mDynamicPreviousMemberCount + mDynamicPreviousNonMemberCount != count)
		{
			return false;
		}
		int runCount = mRunOrder.getCount();
		if (mDynamicPreviousMemberCount == 0)
		{
			mDynamicPreviousDrawMemberRangesValid = runCount == 0 && mDynamicStrictRuns.Count == 0;
			return mDynamicPreviousDrawMemberRangesValid;
		}
		if (runCount <= 0 || runCount != mDynamicStrictRuns.Count)
		{
			return false;
		}
		var memberStarts = mDynamicStrictRuns.getMemberStartColumn();
		var memberCounts = mDynamicStrictRuns.getMemberCountColumn();
		int coveredMemberCount = 0;
		int runKey = mRunOrder.getHeadKey();
		int runVisitCount = 0;
		while (runKey >= 0 && runVisitCount < runCount)
		{
			int runIndex = findDynamicStrictRunByMemberStart(runKey);
			if (runIndex < 0)
			{
				return false;
			}
			int memberStart = memberStarts[runIndex];
			int memberCount = memberCounts[runIndex];
			if (memberStart < 0 || memberCount <= 0 || memberStart + memberCount > mDynamicPreviousMemberCount)
			{
				return false;
			}
			appendPreviousDrawMemberRange(memberStart, memberStart + memberCount);
			coveredMemberCount += memberCount;
			runKey = mRunOrder.getNext(runKey);
			++runVisitCount;
		}
		mDynamicPreviousDrawMemberRangesValid = runVisitCount == runCount && runKey < 0 && coveredMemberCount == mDynamicPreviousMemberCount;
		return mDynamicPreviousDrawMemberRangesValid;
	}
	private void appendPreviousDrawMemberRange(int start, int end)
	{
		if (end <= start)
		{
			return;
		}
		int rangeCount = mDynamicPreviousDrawMemberRanges.Count;
		if (rangeCount > 0)
		{
			FastUIRangeDataRef last = mDynamicPreviousDrawMemberRanges[rangeCount - 1];
			if (last.mEnd == start)
			{
				last.mEnd = end;
				return;
			}
		}
		mDynamicPreviousDrawMemberRanges.Add(new FastUIRangeData(start, end));
	}
	// 新旧StrictRun允许Split/Merge边界不同，只比较RunOrder展开后的Member索引序列。
	// 非结构Full路径不会改变Batch Member集合，因此Member索引序列等价即可证明最终Render DrawOrder等价。
	private bool isCurrentDrawOrderEquivalentToPreviousRanges(int count, ref FastUIFrameStats stats)
	{
		if (!mDynamicPreviousDrawMemberRangesValid || mDrawOrder.getDrawOrder().Count != count ||
			mDynamicMemberRenderIndices.Count != mDynamicPreviousMemberCount || mDynamicNonMemberRenderIndices.Count != mDynamicPreviousNonMemberCount ||
			mDynamicMemberRenderIndices.Count + mDynamicNonMemberRenderIndices.Count != count)
		{
			return false;
		}
		int memberCount = mDynamicMemberRenderIndices.Count;
		int runCount = mRunOrder.getCount();
		if (memberCount == 0)
		{
			return runCount == 0 && mDynamicStrictRuns.Count == 0 && mDynamicPreviousDrawMemberRanges.Count == 0;
		}
		if (runCount <= 0 || runCount != mDynamicStrictRuns.Count || mDynamicPreviousDrawMemberRanges.Count == 0)
		{
			return false;
		}
		var oldRangeStarts = mDynamicPreviousDrawMemberRanges.getStartColumn();
		var oldRangeEnds = mDynamicPreviousDrawMemberRanges.getEndColumn();
		var memberStarts = mDynamicStrictRuns.getMemberStartColumn();
		var memberCounts = mDynamicStrictRuns.getMemberCountColumn();
		int oldRangeCount = mDynamicPreviousDrawMemberRanges.Count;
		int oldRangeIndex = 0;
		int oldMemberIndex = oldRangeStarts[0];
		int oldRangeEnd = oldRangeEnds[0];
		int comparedMemberCount = 0;
		int runKey = mRunOrder.getHeadKey();
		int runVisitCount = 0;
		while (runKey >= 0 && runVisitCount < runCount)
		{
			int runIndex = findDynamicStrictRunByMemberStart(runKey);
			if (runIndex < 0)
			{
				return false;
			}
			++stats.mDynamicBatchFullDrawOrderEquivalenceRunCheckCount;
			int newMemberIndex = memberStarts[runIndex];
			int newRunEnd = newMemberIndex + memberCounts[runIndex];
			if (newMemberIndex < 0 || newRunEnd > memberCount || newRunEnd <= newMemberIndex)
			{
				return false;
			}
			while (newMemberIndex < newRunEnd)
			{
				while (oldRangeIndex < oldRangeCount && oldMemberIndex >= oldRangeEnd)
				{
					++oldRangeIndex;
					if (oldRangeIndex < oldRangeCount)
					{
						oldMemberIndex = oldRangeStarts[oldRangeIndex];
						oldRangeEnd = oldRangeEnds[oldRangeIndex];
					}
				}
				if (oldRangeIndex >= oldRangeCount || oldMemberIndex != newMemberIndex)
				{
					return false;
				}
				int step = Mathf.Min(newRunEnd - newMemberIndex, oldRangeEnd - oldMemberIndex);
				if (step <= 0)
				{
					return false;
				}
				newMemberIndex += step;
				oldMemberIndex += step;
				comparedMemberCount += step;
			}
			runKey = mRunOrder.getNext(runKey);
			++runVisitCount;
		}
		while (oldRangeIndex < oldRangeCount && oldMemberIndex >= oldRangeEnd)
		{
			++oldRangeIndex;
			if (oldRangeIndex < oldRangeCount)
			{
				oldMemberIndex = oldRangeStarts[oldRangeIndex];
				oldRangeEnd = oldRangeEnds[oldRangeIndex];
			}
		}
		return runVisitCount == runCount && runKey < 0 && oldRangeIndex == oldRangeCount && comparedMemberCount == memberCount;
	}
	// 只有Dirty范围足够小且结构信息完整时才允许局部StrictRun修补，否则直接回退Full。
	private bool canUseDynamicLocalStrictPatch(List<FastRawImage> renderElements)
	{
		if (renderElements == null || mDynamicStrictRuns.Count == 0 || mDynamicMemberRenderIndices.Count == 0 || mBatchSystem.getPendingRefreshRanges().Count == 0)
		{
			return false;
		}
		int rangeCount = mBatchSystem.getPendingRefreshRanges().Count;
		if (rangeCount >= ADAPTIVE_CURSOR_MIN_RANGE_COUNT)
		{
			return false;
		}
		var rangeRaw = mBatchSystem.getPendingRefreshRanges();
		var starts = rangeRaw.getStartColumn();
		var ends = rangeRaw.getEndColumn();
		int estimatedDirtyCount = 0;
		for (int i = 0; i < rangeCount; ++i)
		{
			estimatedDirtyCount += Mathf.Max(ends[i] - starts[i], 0);
			if (estimatedDirtyCount >= ADAPTIVE_CURSOR_MIN_ESTIMATED_SCAN_COUNT)
			{
				return false;
			}
		}
		return true;
	}
	// BatchKey变化通过局部Split/Merge修补StrictRun，避免每次Texture/Material变化都全量扫描。
	private bool patchDynamicStrictRunsForBatchRanges(
		List<FastRawImage> renderElements,
		Material defaultMaterial,
		out bool structureChanged,
		out int dirtyRunStart,
		out int dirtyRunEnd,
		ref FastUIFrameStats stats
	)
	{
		structureChanged = false;
		dirtyRunStart = -1;
		dirtyRunEnd = -1;

		int dirtyMemberStart = int.MaxValue;
		int dirtyMemberEnd = -1;
		++stats.mDynamicBatchLocalStrictPatchCount;
		// 先只定位真正BatchKey发生变化的Member。这样可以在StrictRun被修改前保存旧RunOrder局部窗口。
		var pendingRangeRaw = mBatchSystem.getPendingRefreshRanges();
		var pendingStarts = pendingRangeRaw.getStartColumn();
		var pendingEnds = pendingRangeRaw.getEndColumn();
		var renderToMemberColumn = mDynamicRenderToMemberIndex.getValueColumn();
		var strictMaterials = mDynamicStrictRuns.getMaterialColumn();
		var strictTextures = mDynamicStrictRuns.getTextureColumn();
		for (int rangeIndex = 0; rangeIndex < mBatchSystem.getPendingRefreshRanges().Count; ++rangeIndex)
		{
			int renderStart = Mathf.Clamp(pendingStarts[rangeIndex], 0, renderElements.Count);
			int renderEnd = Mathf.Clamp(pendingEnds[rangeIndex], renderStart, renderElements.Count);
			for (int renderIndex = renderStart; renderIndex < renderEnd; ++renderIndex)
			{
				if ((uint)renderIndex >= (uint)mDynamicRenderToMemberIndex.Count)
				{
					return false;
				}
				FastRawImage element = renderElements[renderIndex];
				bool member = mBatchSystem.isElementBatchMember(element);
				int memberIndex = renderToMemberColumn[renderIndex];
				if (member != (memberIndex >= 0))
				{
					return false;
				}
				if (!member)
				{
					continue;
				}
				++stats.mDynamicBatchLocalStrictMemberScanCount;
				int runIndex = findDynamicStrictRunByMemberIndex(memberIndex);
				if (runIndex < 0)
				{
					return false;
				}
				Material newMaterial = element.getRenderMaterial(defaultMaterial);
				Texture newTexture = element.getRenderTexture();
				if (strictMaterials[runIndex] == newMaterial && strictTextures[runIndex] == newTexture)
				{
					continue;
				}
				if (memberIndex < dirtyMemberStart)
				{
					dirtyMemberStart = memberIndex;
				}
				if (memberIndex > dirtyMemberEnd)
				{
					dirtyMemberEnd = memberIndex;
				}
			}
		}
		if (dirtyMemberEnd < dirtyMemberStart)
		{
			return true;
		}
		if (!mRunOrder.prepareDynamicRunOrderStructureMutation(dirtyMemberStart, dirtyMemberEnd, ref stats))
		{
			return false;
		}
		// 第二遍只执行真正的局部Split/Merge。MemberIndex本身稳定,所以前面的StrictRun结构变化不会让后续Member定位失效。
		for (int rangeIndex = 0; rangeIndex < mBatchSystem.getPendingRefreshRanges().Count; ++rangeIndex)
		{
			int renderStart = Mathf.Clamp(pendingStarts[rangeIndex], 0, renderElements.Count);
			int renderEnd = Mathf.Clamp(pendingEnds[rangeIndex], renderStart, renderElements.Count);
			for (int renderIndex = renderStart; renderIndex < renderEnd; ++renderIndex)
			{
				int memberIndex = renderToMemberColumn[renderIndex];
				if (memberIndex < dirtyMemberStart || memberIndex > dirtyMemberEnd)
				{
					continue;
				}
				FastRawImage element = renderElements[renderIndex];
				if (!mBatchSystem.isElementBatchMember(element))
				{
					continue;
				}
				if (!tryPatchDynamicStrictRunMemberKey(renderIndex, memberIndex, element, defaultMaterial, out bool memberChanged, ref stats))
				{
					return false;
				}
				structureChanged |= memberChanged;
			}
		}
		if (!structureChanged)
		{

			return true;
		}
		dirtyRunStart = findDynamicStrictRunByMemberIndex(dirtyMemberStart);
		dirtyRunEnd = findDynamicStrictRunByMemberIndex(dirtyMemberEnd);
		if (dirtyRunStart < 0 || dirtyRunEnd < dirtyRunStart)
		{

			return false;
		}
		return true;
	}
	private bool tryPatchDynamicStrictRunMemberKey(
		int renderIndex,
		int memberIndex,
		FastRawImage element,
		Material defaultMaterial,
		out bool changed,
		ref FastUIFrameStats stats
	)
	{
		changed = false;
		int runIndex = findDynamicStrictRunByMemberIndex(memberIndex);
		if (runIndex < 0)
		{
			return false;
		}
		SpatialRun sourceRun = mDynamicStrictRuns.Get(runIndex);
		Material newMaterial = element.getRenderMaterial(defaultMaterial);
		Texture newTexture = element.getRenderTexture();
		if (sourceRun.mMaterial == newMaterial && sourceRun.mTexture == newTexture)
		{
			return true;
		}
		int leftCount = memberIndex - sourceRun.mMemberStart;
		int rightCount = sourceRun.mMemberCount - leftCount - 1;
		mDynamicStrictRuns.RemoveAt(runIndex);
		++stats.mDynamicBatchLocalStrictRunRemoveCount;
		int insertIndex = runIndex;
		if (leftCount > 0)
		{
			mDynamicStrictRuns.Insert(insertIndex++, createSpatialRunFragment(sourceRun, sourceRun.mMemberStart, leftCount));
			++stats.mDynamicBatchLocalStrictRunAddCount;
		}
		SpatialBounds memberBounds = mDynamicBoundsValid[renderIndex].mValue ? FastUISpatialUtility.getBounds(mDynamicBounds, renderIndex) : default;
		SpatialRun changedRun = new(memberIndex, newMaterial, newTexture, memberBounds, mDynamicBoundsValid[renderIndex].mValue);
		mDynamicStrictRuns.Insert(insertIndex, changedRun);
		++stats.mDynamicBatchLocalStrictRunAddCount;
		int changedRunIndex = insertIndex;
		if (rightCount > 0)
		{
			mDynamicStrictRuns.Insert(insertIndex + 1, createSpatialRunFragment(sourceRun, memberIndex + 1, rightCount));
			++stats.mDynamicBatchLocalStrictRunAddCount;
		}
		changedRunIndex = mergeDynamicStrictRunWithPrevious(changedRunIndex, ref stats);
		mergeDynamicStrictRunWithNext(changedRunIndex, ref stats);
		changed = true;
		return true;
	}
	private SpatialRun createSpatialRunFragment(SpatialRun sourceRun, int memberStart, int memberCount)
	{
		SpatialBounds sourceBounds = new(sourceRun.mMinX, sourceRun.mMinY, sourceRun.mMaxX, sourceRun.mMaxY, sourceRun.mCenterZ);
		SpatialRun fragment = new(memberStart, sourceRun.mMaterial, sourceRun.mTexture, sourceBounds, sourceRun.mBoundsValid);
		fragment.mMemberCount = memberCount;
		return fragment;
	}
	private int mergeDynamicStrictRunWithPrevious(int runIndex, ref FastUIFrameStats stats)
	{
		if (runIndex <= 0 || runIndex >= mDynamicStrictRuns.Count)
		{
			return runIndex;
		}
		SpatialRun previous = mDynamicStrictRuns.Get(runIndex - 1);
		SpatialRun current = mDynamicStrictRuns.Get(runIndex);
		if (previous.mMaterial != current.mMaterial || previous.mTexture != current.mTexture)
		{
			return runIndex;
		}
		mDynamicStrictRuns.Set(runIndex - 1, mergeDynamicStrictRuns(previous, current));
		mDynamicStrictRuns.RemoveAt(runIndex);
		++stats.mDynamicBatchLocalStrictRunRemoveCount;
		return runIndex - 1;
	}
	private void mergeDynamicStrictRunWithNext(int runIndex, ref FastUIFrameStats stats)
	{
		if (runIndex < 0 || runIndex + 1 >= mDynamicStrictRuns.Count)
		{
			return;
		}
		SpatialRun current = mDynamicStrictRuns.Get(runIndex);
		SpatialRun next = mDynamicStrictRuns.Get(runIndex + 1);
		if (current.mMaterial != next.mMaterial || current.mTexture != next.mTexture)
		{
			return;
		}
		mDynamicStrictRuns.Set(runIndex, mergeDynamicStrictRuns(current, next));
		mDynamicStrictRuns.RemoveAt(runIndex + 1);
		++stats.mDynamicBatchLocalStrictRunRemoveCount;
	}
	private SpatialRun mergeDynamicStrictRuns(SpatialRun first, SpatialRun second)
	{
		SpatialRun merged = first;
		merged.mMemberCount += second.mMemberCount;
		if (!merged.mBoundsValid || !second.mBoundsValid || Mathf.Abs(merged.mCenterZ - second.mCenterZ) > 0.0001f)
		{
			merged.mBoundsValid = false;
			return merged;
		}
		merged.mMinX = Mathf.Min(merged.mMinX, second.mMinX);
		merged.mMinY = Mathf.Min(merged.mMinY, second.mMinY);
		merged.mMaxX = Mathf.Max(merged.mMaxX, second.mMaxX);
		merged.mMaxY = Mathf.Max(merged.mMaxY, second.mMaxY);
		return merged;
	}
	private int findDynamicStrictRunByMemberIndex(int memberIndex)
	{
		int low = 0;
		int high = mDynamicStrictRuns.Count - 1;
		var memberStarts = mDynamicStrictRuns.getMemberStartColumn();
		var memberCounts = mDynamicStrictRuns.getMemberCountColumn();
		while (low <= high)
		{
			int mid = (low + high) >> 1;
			int start = memberStarts[mid];
			if (memberIndex < start)
			{
				high = mid - 1;
			}
			else if (memberIndex >= start + memberCounts[mid])
			{
				low = mid + 1;
			}
			else
			{
				return mid;
			}
		}
		return -1;
	}
	private int findDynamicStrictRunByMemberStart(int memberStart)
	{
		int low = 0;
		int high = mDynamicStrictRuns.Count - 1;
		var memberStarts = mDynamicStrictRuns.getMemberStartColumn();
		while (low <= high)
		{
			int mid = (low + high) >> 1;
			int currentStart = memberStarts[mid];
			if (memberStart < currentStart)
			{
				high = mid - 1;
			}
			else if (memberStart > currentStart)
			{
				low = mid + 1;
			}
			else
			{
				return mid;
			}
		}
		return -1;
	}
	private bool getDynamicDirtyRunRange(out int runStart, out int runEnd)
	{
		runStart = int.MaxValue;
		runEnd = -1;
		int count = mDynamicDirtyRunIndices.Count;
		var dirtyIndices = mDynamicDirtyRunIndices.getValueColumn();
		for (int i = 0; i < count; ++i)
		{
			int runIndex = dirtyIndices[i];
			if ((uint)runIndex >= (uint)mDynamicStrictRuns.Count)
			{
				continue;
			}
			if (runIndex < runStart)
			{
				runStart = runIndex;
			}
			if (runIndex > runEnd)
			{
				runEnd = runIndex;
			}
		}
		return runEnd >= runStart;
	}
	private void updateDynamicBoundsFromPosition(int renderIndex, FastRawImage element, ref FastUIFrameStats stats)
	{
		var cachedColumn = mDynamicBoundsCached.getValueColumn();
		var validColumn = mDynamicBoundsValid.getValueColumn();
		cachedColumn[renderIndex] = true;
		bool boundsValid = mVertexStreams.tryGetGeometryBounds(element.getVertexSlot(), out FastUISpatialBoundsData bounds);
		if (boundsValid)
		{
			mDynamicBounds.getMinXColumn()[renderIndex] = bounds.mMinX;
			mDynamicBounds.getMinYColumn()[renderIndex] = bounds.mMinY;
			mDynamicBounds.getMaxXColumn()[renderIndex] = bounds.mMaxX;
			mDynamicBounds.getMaxYColumn()[renderIndex] = bounds.mMaxY;
			mDynamicBounds.getCenterZColumn()[renderIndex] = bounds.mCenterZ;
		}
		validColumn[renderIndex] = boundsValid;
		++stats.mDynamicBatchBoundsUpdateCount;
	}

	private void markDynamicRunDirty(int runIndex)
	{
		if ((uint)runIndex >= (uint)mDynamicStrictRuns.Count || mDynamicRunDirty[runIndex].mValue)
		{
			return;
		}
		mDynamicRunDirty[runIndex].mValue = true;
		mDynamicDirtyRunIndices.Add(new FastUIIntData { mValue = runIndex });
	}
	private bool updateDynamicRunBoundsAfterElementChange(int runIndex, SpatialBounds oldBounds, bool oldValid, SpatialBounds newBounds, bool newValid)
	{
		if ((uint)runIndex >= (uint)mDynamicStrictRuns.Count)
		{
			return false;
		}
		FastUISpatialRunDataRef run = mDynamicStrictRuns[runIndex];
		if (run.mMemberCount <= 1)
		{
			run.mMinX = newBounds.mMinX;
			run.mMinY = newBounds.mMinY;
			run.mMaxX = newBounds.mMaxX;
			run.mMaxY = newBounds.mMaxY;
			run.mCenterZ = newBounds.mCenterZ;
			run.mBoundsValid = newValid;
			return false;
		}
		if (!run.mBoundsValid)
		{
			if (!newValid)
			{
				return false;
			}
			return true;
		}
		if (!newValid)
		{
			run.mBoundsValid = false;
			return false;
		}
		if (!oldValid || Mathf.Abs(run.mCenterZ - newBounds.mCenterZ) > 0.0001f)
		{
			return true;
		}
		const float edgeEpsilon = 0.0001f;
		bool touchedMinX = Mathf.Abs(oldBounds.mMinX - run.mMinX) <= edgeEpsilon;
		bool touchedMinY = Mathf.Abs(oldBounds.mMinY - run.mMinY) <= edgeEpsilon;
		bool touchedMaxX = Mathf.Abs(oldBounds.mMaxX - run.mMaxX) <= edgeEpsilon;
		bool touchedMaxY = Mathf.Abs(oldBounds.mMaxY - run.mMaxY) <= edgeEpsilon;
		bool mayShrink = (touchedMinX && newBounds.mMinX > oldBounds.mMinX + edgeEpsilon) ||
			(touchedMinY && newBounds.mMinY > oldBounds.mMinY + edgeEpsilon) ||
			(touchedMaxX && newBounds.mMaxX < oldBounds.mMaxX - edgeEpsilon) ||
			(touchedMaxY && newBounds.mMaxY < oldBounds.mMaxY - edgeEpsilon);
		if (mayShrink)
		{
			return true;
		}
		run.mMinX = Mathf.Min(run.mMinX, newBounds.mMinX);
		run.mMinY = Mathf.Min(run.mMinY, newBounds.mMinY);
		run.mMaxX = Mathf.Max(run.mMaxX, newBounds.mMaxX);
		run.mMaxY = Mathf.Max(run.mMaxY, newBounds.mMaxY);
		return false;
	}
	// 重建单个StrictRun的聚合AABB，空间比较只使用Run级Bounds而不是逐成员反复检查。
	private void rebuildDynamicStrictRunBounds(int runIndex, ref FastUIFrameStats stats)
	{
		if ((uint)runIndex >= (uint)mDynamicStrictRuns.Count)
		{
			return;
		}
		FastUISpatialRunDataRef run = mDynamicStrictRuns[runIndex];
		int runMemberStart = run.mMemberStart;
		int runMemberCount = run.mMemberCount;
		stats.mDynamicBatchStrictElementScanCount += runMemberCount;
		var memberRenderIndices = mDynamicMemberRenderIndices.getValueColumn();
		var boundsValidColumn = mDynamicBoundsValid.getValueColumn();
		var minXColumn = mDynamicBounds.getMinXColumn();
		var minYColumn = mDynamicBounds.getMinYColumn();
		var maxXColumn = mDynamicBounds.getMaxXColumn();
		var maxYColumn = mDynamicBounds.getMaxYColumn();
		var centerZColumn = mDynamicBounds.getCenterZColumn();
		bool boundsValid = true;
		SpatialBounds unionBounds = default;
		bool hasBounds = false;
		for (int memberOffset = 0; memberOffset < runMemberCount; ++memberOffset)
		{
			int memberIndex = runMemberStart + memberOffset;
			if ((uint)memberIndex >= (uint)mDynamicMemberRenderIndices.Count)
			{
				boundsValid = false;
				break;
			}
			int renderIndex = memberRenderIndices[memberIndex];
			if (!boundsValidColumn[renderIndex])
			{
				boundsValid = false;
				break;
			}
			SpatialBounds bounds = new SpatialBounds(
				minXColumn[renderIndex],
				minYColumn[renderIndex],
				maxXColumn[renderIndex],
				maxYColumn[renderIndex],
				centerZColumn[renderIndex]
			);
			if (!hasBounds)
			{
				unionBounds = bounds;
				hasBounds = true;
				continue;
			}
			if (Mathf.Abs(unionBounds.mCenterZ - bounds.mCenterZ) > 0.0001f)
			{
				boundsValid = false;
				break;
			}
			unionBounds.mMinX = Mathf.Min(unionBounds.mMinX, bounds.mMinX);
			unionBounds.mMinY = Mathf.Min(unionBounds.mMinY, bounds.mMinY);
			unionBounds.mMaxX = Mathf.Max(unionBounds.mMaxX, bounds.mMaxX);
			unionBounds.mMaxY = Mathf.Max(unionBounds.mMaxY, bounds.mMaxY);
		}
		run.mMinX = unionBounds.mMinX;
		run.mMinY = unionBounds.mMinY;
		run.mMaxX = unionBounds.mMaxX;
		run.mMaxY = unionBounds.mMaxY;
		run.mCenterZ = unionBounds.mCenterZ;
		run.mBoundsValid = boundsValid && hasBounds;
	}
	// Position/Geometry变化优先更新Dirty Run Bounds，不触碰未受影响Run。
	private bool refreshDynamicBounds(List<FastRawImage> renderElements, ref FastUIFrameStats stats)
	{
		if (mPendingDynamicSpatialRanges.Count == 0 || mDynamicStrictRuns.Count == 0)
		{
			return false;
		}
		mDynamicDirtyRunIndices.Clear();
		bool anyUpdated = false;
		var spatialRangeStarts = mPendingDynamicSpatialRanges.getStartColumn();
		var spatialRangeEnds = mPendingDynamicSpatialRanges.getEndColumn();
		for (int rangeIndex = 0; rangeIndex < mPendingDynamicSpatialRanges.Count; ++rangeIndex)
		{
			int start = Mathf.Clamp(spatialRangeStarts[rangeIndex], 0, renderElements.Count);
			int end = Mathf.Clamp(spatialRangeEnds[rangeIndex], start, renderElements.Count);
			if (end <= start)
			{
				continue;
			}
			++stats.mDynamicBatchDirtyRangeCount;
			for (int renderIndex = start; renderIndex < end; ++renderIndex)
			{
				if ((uint)renderIndex >= (uint)mDynamicRenderToMemberIndex.Count)
				{
					continue;
				}
				int memberIndex = mDynamicRenderToMemberIndex[renderIndex].mValue;
				if (memberIndex < 0)
				{
					continue;
				}
				int runIndex = findDynamicStrictRunByMemberIndex(memberIndex);
				if (runIndex < 0)
				{
					continue;
				}
				FastRawImage element = renderElements[renderIndex];
				if (!mBatchSystem.isElementBatchMember(element))
				{
					continue;
				}
				SpatialBounds oldBounds = FastUISpatialUtility.getBounds(mDynamicBounds, renderIndex);
				bool oldValid = mDynamicBoundsValid[renderIndex].mValue;
				updateDynamicBoundsFromPosition(renderIndex, element, ref stats);
				SpatialBounds newBounds = FastUISpatialUtility.getBounds(mDynamicBounds, renderIndex);
				bool newValid = mDynamicBoundsValid[renderIndex].mValue;
				markDynamicRunDirty(runIndex);
				if (updateDynamicRunBoundsAfterElementChange(runIndex, oldBounds, oldValid, newBounds, newValid))
				{
					mDynamicRunBoundsRebuild[runIndex].mValue = true;
				}
				anyUpdated = true;
			}
		}
		// 对可能收缩/从Invalid恢复的Run统一做一次Union重算。
		for (int dirtyIndex = 0; dirtyIndex < mDynamicDirtyRunIndices.Count; ++dirtyIndex)
		{
			int runIndex = mDynamicDirtyRunIndices[dirtyIndex].mValue;
			if (mDynamicRunBoundsRebuild[runIndex].mValue)
			{
				rebuildDynamicStrictRunBounds(runIndex, ref stats);
			}
			mDynamicRunBoundsRebuild[runIndex].mValue = false;
			mDynamicRunDirty[runIndex].mValue = false;
		}
		return anyUpdated;
	}
	public void finishBatchRefresh(List<FastRawImage> renderElements, Material defaultMaterial, ref FastUIFrameStats stats)
	{
		long batchStart = System.Diagnostics.Stopwatch.GetTimestamp();
		if (isDynamicSpatialBatchActive())
		{
			stats.mBatchDirtyRangeCount += mBatchSystem.getPendingRefreshRanges().Count;
			if (mPendingDynamicSpatialRanges.Count > 0 && mDynamicStrictRuns.Count > 0)
			{
				long boundsRefreshTick = System.Diagnostics.Stopwatch.GetTimestamp();
				refreshDynamicBounds(renderElements, ref stats);
				stats.mDynamicBatchCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - boundsRefreshTick) * TICK_TO_MS;
			}
			mPendingDynamicSpatialRanges.Clear();
			mDrawOrder.setLastPatch(0, 0);
			if (!canUseDynamicLocalStrictPatch(renderElements))
			{
				bool fullOrderChanged = buildDynamicDrawOrder(renderElements, defaultMaterial, false, ref stats);
				if (fullOrderChanged)
				{
					mDrawOrder.applyDynamicOrderIndexPatch(renderElements, ref stats);
				}
				long fullDynamicBatchTick = System.Diagnostics.Stopwatch.GetTimestamp();
				rebuildFullBatchRuns(renderElements, defaultMaterial, ref stats);
				stats.mBatchPatchRunsCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - fullDynamicBatchTick) * TICK_TO_MS;
				mBatchSystem.applyBatchRuns(defaultMaterial, renderElements.Count, ref stats, true);
				stats.mBatchBuildCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - batchStart) * TICK_TO_MS;
				stats.mBatchRebuilt = true;
				mBatchSystem.getPendingRefreshRanges().Clear();
				return;
			}
			long localSpatialTick = System.Diagnostics.Stopwatch.GetTimestamp();
			++stats.mDynamicBatchBuildCount;
			++stats.mDynamicBatchActiveFrameCount;
			bool localStrictValid;
			bool strictStructureChanged;
			bool localOrderChanged = false;
			using (DYNAMIC_SPATIAL_BATCH_MARKER.Auto())
			{
				localStrictValid = patchDynamicStrictRunsForBatchRanges(
					renderElements,
					defaultMaterial,
					out strictStructureChanged,
					out int dirtyRunStart,
					out int dirtyRunEnd,
					ref stats
				);
				if (localStrictValid && strictStructureChanged)
				{
					bool runOrderTouched = false;
					int localOrderPatchStart = -1;
					int localOrderPatchEnd = -1;
					bool localRunOrderValid = mRunOrder.tryBuildDynamicRunOrderLocal(
						dirtyRunStart,
						dirtyRunEnd,
						true,
						out runOrderTouched,
						out localOrderPatchStart,
						out localOrderPatchEnd,
						ref stats
					);
					if (!localRunOrderValid)
					{
						++stats.mDynamicBatchLocalRunOrderFallbackCount;
						bool fullRunOrderChanged = mRunOrder.buildDynamicRunOrder(ref stats);
						if (fullRunOrderChanged)
						{
							localOrderChanged = mDrawOrder.rebuildDrawOrderFromRunOrder(renderElements.Count, ref stats);
						}
					}
					else if (runOrderTouched)
					{
						localOrderChanged = mDrawOrder.rebuildDrawOrderFromRunOrderLocal(renderElements.Count, localOrderPatchStart, localOrderPatchEnd, ref stats);
					}
				}
			}
			stats.mDynamicBatchCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - localSpatialTick) * TICK_TO_MS;
			if (!localStrictValid)
			{
				++stats.mDynamicBatchLocalStrictFallbackCount;
				bool fallbackOrderChanged = buildDynamicDrawOrder(renderElements, defaultMaterial, false, ref stats);
				if (fallbackOrderChanged)
				{
					mDrawOrder.applyDynamicOrderIndexPatch(renderElements, ref stats);
				}
				long fallbackBatchTick = System.Diagnostics.Stopwatch.GetTimestamp();
				rebuildFullBatchRuns(renderElements, defaultMaterial, ref stats);
				stats.mBatchPatchRunsCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - fallbackBatchTick) * TICK_TO_MS;
			}
			else
			{
				if (localOrderChanged)
				{
					mDrawOrder.applyDynamicOrderIndexPatch(renderElements, ref stats);
				}
				long localBatchTick = System.Diagnostics.Stopwatch.GetTimestamp();
				rebuildBatchRunsDynamicBatchKeyAndOrderPatch(renderElements, defaultMaterial, localOrderChanged, ref stats);
				stats.mBatchPatchRunsCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - localBatchTick) * TICK_TO_MS;
			}
			mBatchSystem.applyBatchRuns(defaultMaterial, renderElements.Count, ref stats, true);
			stats.mBatchBuildCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - batchStart) * TICK_TO_MS;
			stats.mBatchRebuilt = true;
			mBatchSystem.getPendingRefreshRanges().Clear();
			return;
		}
		long strictBatchPatchTick = batchStart;
		using (BUILD_BATCH_RANGE_MARKER.Auto())
		{
			FastUIBatchRefreshMode actualMode = mBatchSystem.resolveBatchRefreshMode(ref stats);
			if (actualMode == FastUIBatchRefreshMode.CursorLinearMerge)
			{
				++stats.mBatchCursorRefreshCount;
				mBatchSystem.rebuildBatchRunsCursorLinear(renderElements, defaultMaterial, ref stats);
			}
			else
			{
				++stats.mBatchBoundaryRefreshCount;
				mBatchSystem.rebuildBatchRunsIncremental(renderElements, defaultMaterial, ref stats);
			}
		}
		stats.mBatchPatchRunsCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - strictBatchPatchTick) * TICK_TO_MS;
		mBatchSystem.applyBatchRuns(defaultMaterial, renderElements.Count, ref stats, true);
		stats.mBatchBuildCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - batchStart) * TICK_TO_MS;
		stats.mBatchRebuilt = true;
		mBatchSystem.getPendingRefreshRanges().Clear();
	}
	private void rebuildBatchRunsDynamicOrderPatch(List<FastRawImage> renderElements, Material defaultMaterial, ref FastUIFrameStats stats)
	{
		rebuildBatchRunsDynamicDrawRange(renderElements, defaultMaterial, mDrawOrder.getLastPatchStart(), mDrawOrder.getLastPatchCount(), ref stats);
	}
	private void rebuildBatchRunsDynamicBatchKeyAndOrderPatch(
		List<FastRawImage> renderElements,
		Material defaultMaterial,
		bool includeOrderPatch,
		ref FastUIFrameStats stats
	)
	{
		mDrawOrder.getDynamicIndexPatchDrawIndices().Clear();
		int drawCount = renderElements != null ? renderElements.Count : 0;
		if (includeOrderPatch)
		{
			int orderStart = Mathf.Clamp(mDrawOrder.getLastPatchStart(), 0, drawCount);
			int orderEnd = Mathf.Clamp(orderStart + mDrawOrder.getLastPatchCount(), orderStart, drawCount);
			for (int drawIndex = orderStart; drawIndex < orderEnd; ++drawIndex)
			{
				mDrawOrder.getDynamicIndexPatchDrawIndices().Add(new FastUIIntData { mValue = drawIndex });
			}
		}
		var pendingRaw = mBatchSystem.getPendingRefreshRanges();
		var pendingStarts = pendingRaw.getStartColumn();
		var pendingEnds = pendingRaw.getEndColumn();
		var renderToDrawColumn = mDrawOrder.getRenderToDrawIndex().getValueColumn();
		for (int rangeIndex = 0; rangeIndex < mBatchSystem.getPendingRefreshRanges().Count; ++rangeIndex)
		{
			int renderStart = Mathf.Clamp(pendingStarts[rangeIndex], 0, drawCount);
			int renderEnd = Mathf.Clamp(pendingEnds[rangeIndex], renderStart, drawCount);
			for (int renderIndex = renderStart; renderIndex < renderEnd; ++renderIndex)
			{
				if ((uint)renderIndex >= (uint)mDrawOrder.getRenderToDrawIndex().Count)
				{
					continue;
				}
				int drawIndex = renderToDrawColumn[renderIndex];
				if ((uint)drawIndex < (uint)drawCount)
				{
					mDrawOrder.getDynamicIndexPatchDrawIndices().Add(new FastUIIntData { mValue = drawIndex });
				}
			}
		}
		if (mDrawOrder.getDynamicIndexPatchDrawIndices().Count == 0)
		{
			return;
		}
		mDrawOrder.getDynamicIndexPatchDrawIndices().SortFast();
		var patchDrawColumn = mDrawOrder.getDynamicIndexPatchDrawIndices().getValueColumn();
		int uniqueWrite = 1;
		for (int i = 1; i < mDrawOrder.getDynamicIndexPatchDrawIndices().Count; ++i)
		{
			int value = patchDrawColumn[i];
			if (value == patchDrawColumn[uniqueWrite - 1])
			{
				continue;
			}
			patchDrawColumn[uniqueWrite++] = value;
		}
		if (uniqueWrite < mDrawOrder.getDynamicIndexPatchDrawIndices().Count)
		{
			mDrawOrder.getDynamicIndexPatchDrawIndices().RemoveRange(uniqueWrite, mDrawOrder.getDynamicIndexPatchDrawIndices().Count - uniqueWrite);
			patchDrawColumn = mDrawOrder.getDynamicIndexPatchDrawIndices().getValueColumn();
		}
		int rangeStart = patchDrawColumn[0];
		int previous = rangeStart;
		for (int uploadRangeIndex = 1; uploadRangeIndex <= mDrawOrder.getDynamicIndexPatchDrawIndices().Count; ++uploadRangeIndex)
		{
			bool flush = uploadRangeIndex == mDrawOrder.getDynamicIndexPatchDrawIndices().Count || patchDrawColumn[uploadRangeIndex] != previous + 1;
			if (flush)
			{
				rebuildBatchRunsDynamicDrawRange(renderElements, defaultMaterial, rangeStart, previous - rangeStart + 1, ref stats);
				if (uploadRangeIndex < mDrawOrder.getDynamicIndexPatchDrawIndices().Count)
				{
					rangeStart = patchDrawColumn[uploadRangeIndex];
				}
			}
			if (uploadRangeIndex < mDrawOrder.getDynamicIndexPatchDrawIndices().Count)
			{
				previous = patchDrawColumn[uploadRangeIndex];
			}
		}
		mDrawOrder.getDynamicIndexPatchDrawIndices().Clear();
	}
	private void rebuildBatchRunsDynamicDrawRange(
		List<FastRawImage> renderElements,
		Material defaultMaterial,
		int drawStart,
		int drawRangeCount,
		ref FastUIFrameStats stats
	)
	{
		int drawCount = renderElements != null ? renderElements.Count : 0;
		int changedDrawStart = Mathf.Clamp(drawStart, 0, drawCount);
		int changedDrawEnd = Mathf.Clamp(changedDrawStart + drawRangeCount, changedDrawStart, drawCount);
		if (changedDrawEnd <= changedDrawStart)
		{
			return;
		}
		if (mBatchSystem.getBatchRuns().Count == 0)
		{
			rebuildFullBatchRuns(renderElements, defaultMaterial, ref stats);
			return;
		}
		using (BUILD_BATCH_RANGE_MARKER.Auto())
		{
			++stats.mDynamicBatchLocalBatchPatchCount;
			int nextMemberDrawIndex = findNextDynamicBatchMemberDrawIndex(renderElements, changedDrawEnd, ref stats);
			int removeDrawEnd = nextMemberDrawIndex >= 0 ? nextMemberDrawIndex + 1 : changedDrawEnd;
			int removeBoundaryStart = findBatchRunLowerBound(changedDrawStart);
			int removeBoundaryEnd = findBatchRunLowerBound(removeDrawEnd);
			int removedBoundaryCount = Mathf.Max(removeBoundaryEnd - removeBoundaryStart, 0);
			stats.mDynamicBatchLocalBatchBoundaryRemoveCount += removedBoundaryCount;
			bool hasPrevious = removeBoundaryStart > 0;
			Material previousMaterial = hasPrevious ? mBatchSystem.getBatchRuns()[removeBoundaryStart - 1].mMaterial : null;
			Texture previousTexture = hasPrevious ? mBatchSystem.getBatchRuns()[removeBoundaryStart - 1].mTexture : null;
			mBatchSystem.getMergeBuffer().Clear();
			for (int drawIndex = changedDrawStart; drawIndex < changedDrawEnd; ++drawIndex)
			{
				++stats.mDynamicBatchLocalBatchPatchDrawCount;
				int renderIndex = mDrawOrder.getRenderIndexForDrawIndex(drawIndex);
				FastRawImage element = renderIndex >= 0 && renderIndex < drawCount ? renderElements[renderIndex] : null;
				if (!mBatchSystem.isElementBatchMember(element))
				{
					continue;
				}
				Material material = element.getRenderMaterial(defaultMaterial);
				Texture texture = element.getRenderTexture();
				if (!hasPrevious || previousMaterial != material || previousTexture != texture)
				{
					mBatchSystem.getMergeBuffer().Add(new BatchRun(drawIndex, material, texture));
					++stats.mDynamicBatchLocalBatchBoundaryAddCount;
				}
				hasPrevious = true;
				previousMaterial = material;
				previousTexture = texture;
			}
			if (nextMemberDrawIndex >= 0)
			{
				int nextRenderIndex = mDrawOrder.getRenderIndexForDrawIndex(nextMemberDrawIndex);
				FastRawImage nextElement = nextRenderIndex >= 0 && nextRenderIndex < drawCount ? renderElements[nextRenderIndex] : null;
				if (mBatchSystem.isElementBatchMember(nextElement))
				{
					Material nextMaterial = nextElement.getRenderMaterial(defaultMaterial);
					Texture nextTexture = nextElement.getRenderTexture();
					if (!hasPrevious || previousMaterial != nextMaterial || previousTexture != nextTexture)
					{
						mBatchSystem.getMergeBuffer().Add(new BatchRun(nextMemberDrawIndex, nextMaterial, nextTexture));
						++stats.mDynamicBatchLocalBatchBoundaryAddCount;
					}
				}
			}
			if (removedBoundaryCount > 0)
			{
				mBatchSystem.getBatchRuns().RemoveRange(removeBoundaryStart, removedBoundaryCount);
			}
			if (mBatchSystem.getMergeBuffer().Count > 0)
			{
				mBatchSystem.getBatchRuns().InsertRange(removeBoundaryStart, mBatchSystem.getMergeBuffer());
			}
			mBatchSystem.getMergeBuffer().Clear();
		}
	}
	private int findNextDynamicBatchMemberDrawIndex(List<FastRawImage> renderElements, int drawStart, ref FastUIFrameStats stats)
	{
		int drawCount = renderElements != null ? renderElements.Count : 0;
		for (int drawIndex = Mathf.Max(drawStart, 0); drawIndex < drawCount; ++drawIndex)
		{
			++stats.mDynamicBatchLocalBatchPatchDrawCount;
			int renderIndex = mDrawOrder.getRenderIndexForDrawIndex(drawIndex);
			FastRawImage element = renderIndex >= 0 && renderIndex < drawCount ? renderElements[renderIndex] : null;
			if (mBatchSystem.isElementBatchMember(element))
			{
				return drawIndex;
			}
		}
		return -1;
	}
	private int findBatchRunLowerBound(int drawIndex)
	{
		int low = 0;
		int high = mBatchSystem.getBatchRuns().Count;
		while (low < high)
		{
			int mid = (low + high) >> 1;
			if (mBatchSystem.getBatchRuns()[mid].mRenderStart < drawIndex)
			{
				low = mid + 1;
			}
			else
			{
				high = mid;
			}
		}
		return low;
	}
}
