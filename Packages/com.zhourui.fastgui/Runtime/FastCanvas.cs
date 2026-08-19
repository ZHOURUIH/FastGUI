using System;
using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;
using RenderRange = FastUIRangeData;

// FastUI的顶层Canvas调度器。
// 负责接收元素Dirty通知、维护RenderOrder，并按固定阶段驱动Visibility、DynamicSpatial、Batch和Mesh上传。
// 具体子职责通过独立System组合持有，Canvas本身保留一帧更新的核心编排。

[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform))]
public class FastCanvas : MonoBehaviour
{
	// Canvas主循环Profiler。各子阶段继续使用独立Marker，便于区分Dirty消费、Position FastPath和Range重建。
	protected static readonly ProfilerMarker LATE_UPDATE_MARKER = new("FastUI.Canvas.LateUpdate");
	protected static readonly ProfilerMarker BUILD_VERTICES_MARKER = new("FastUI.Canvas.BuildDirtyVertexStreams");
	protected static readonly ProfilerMarker POSITION_FAST_PATH_MARKER = new("FastUI.Canvas.PositionFastPath");
	protected static readonly ProfilerMarker BUILD_LEAF_POSITION_DELTA_QUEUE_MARKER = new("FastUI.Canvas.BuildLeafPositionDeltaQueue");
	protected static readonly ProfilerMarker MATRIX_FAST_PATH_MARKER = new("FastUI.Canvas.MatrixFastPath");
	protected static readonly ProfilerMarker REBUILD_TRANSFORM_RANGE_MARKER = new("FastUI.Canvas.RebuildTransformRanges");
	protected static readonly ProfilerMarker HIERARCHY_RESUME_MARKER = new("FastUI.Canvas.HierarchyResume");
	protected static readonly ProfilerMarker CLIP_STRUCTURE_MARKER = new("FastUI.Canvas.ClipStructure");
	protected static readonly double TICK_TO_MS = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
	// 可序列化的运行参数。这里的阈值只决定路径选择，不改变FastUI的数据结构语义。
	[SerializeField] protected Material mDefaultMaterial;
	[SerializeField] protected string mSortingLayerName = "Default";
	[SerializeField] protected int mSortingOrder;
	[SerializeField] protected int mVisibilityIndexThreshold = 16;
	[SerializeField] protected int mPositionDeltaPackedQueueMinCount = 768;
	[SerializeField] protected int mDynamicBatchMaxInterval;
	// RenderOrder主序列。删除元素使用Tombstone保持Slot稳定，避免大范围移动后续元素。
	protected readonly List<FastRawImage> mRenderElements = new();
	protected FastUIIntDataECSList mDirtyVertexSlots;
	protected FastRawImage[] mVertexSlotElements = Array.Empty<FastRawImage>();
	protected readonly FastUIGeometryBuilder mGeometryBuilder = new();
	protected FastUIPositionDeltaDataECSList mLeafPositionDeltaECS;
	protected int mLeafPositionDeltaStorageCount;
	protected int mPendingLeafPositionDeltaCount;
	protected FastUIRangeDataECSList mIndexDirtyRanges;
	protected FastUIRangeDataECSList mBatchDirtyRanges;
	protected FastUIRangeDataECSList mDynamicBatchSpatialDirtyRanges;
	protected FastUIRangeDataECSList mMergedRenderRanges;
	// 从Canvas中拆出的独立状态职责。每个System只拥有自己的数据，Canvas负责一帧执行顺序。
	protected FastUITransformRangeSystem mTransformRanges;
	protected FastUIHierarchyOrderComparer mHierarchyComparer;
	protected FastUIVisibilitySystem mVisibility;
	protected FastUIClipSystem mClipSystem;
	protected Transform mRenderRoot;
	protected FastUIMeshRenderer mMeshRenderer;
	protected Material mRuntimeDefaultMaterial;
	protected FastUIFrameStats mLastFrameStats;
	protected int mPendingTransformNotifyCallCount;
	protected int mPendingFastPositionNotifyCallCount;
	protected int mPendingDirtySlotQueueAppendCount;
	protected int mPendingDirtySlotDuplicateSkipCount;
	protected int mPendingPositionDeltaDuplicateFastCount;
	protected int mPendingTransformRangeLookupCount;
	protected int mPendingTransformRangeAffectedElementCount;
	protected int mPendingPositionFastPathElementCount;
	protected int mPendingPositionFastPathVertexCount;
	protected int mPendingMatrixFastPathElementCount;
	protected int mPendingMatrixFastPathVertexCount;
	protected double mPendingPositionFastPathCPUTimeMS;
	protected double mPendingMatrixFastPathCPUTimeMS;
	protected double mPendingTransformRangeRebuildCPUTimeMS;
	protected int mPendingTransformRangeNodeCount;
	protected int mActiveRenderElementCount;
	protected int mLiveRenderElementCount;
	protected int mTombstoneCount;
	protected int mFastTextElementCount;
	protected bool mFullDrawStructureDirty = true;
	protected bool mDynamicBatchSpatialDirty;
	protected bool mHierarchySuspended;
	protected bool mHierarchyResumePending;
	protected bool mInitialized;
	protected bool mECSCollectionsInitialized;
	protected bool mDestroying;
#if UNITY_EDITOR
	protected bool mDomainUnloadHookRegistered;
#endif
	protected void Awake()
	{
		ensureInit();
	}
	protected void OnEnable()
	{
		ensureInit();
		mRenderRoot.gameObject.SetActive(true);
		if (mHierarchySuspended)
		{
			mHierarchySuspended = false;
			mHierarchyResumePending = true;
		}
	}
	protected void OnDisable()
	{
		if (!mDestroying && !gameObject.activeInHierarchy)
		{
			mHierarchySuspended = true;
		}
		if (mRenderRoot != null)
		{
			mRenderRoot.gameObject.SetActive(false);
		}
	}
	// 每帧只做流程编排：消费Dirty -> 同步Buffer容量 -> Visibility -> DrawStructure -> 上传/统计收尾。
	// 子系统内部不反向驱动Canvas，避免职责之间形成隐式循环。
	protected void LateUpdate()
	{
		using (LATE_UPDATE_MARKER.Auto())
		{
			long startTick = System.Diagnostics.Stopwatch.GetTimestamp();
			FastUIFrameStats stats = createFrameStats();
			resetPendingStats();
			syncHierarchyResume(ref stats);
			refreshFrameClipStructure(ref stats);
			processDirtyElements(ref stats);
			mMeshRenderer.syncVertexBufferCapacity(ref stats);
			bool visibilityDrawChanged = refreshFrameVisibility(ref stats);
			refreshFrameDrawStructure(visibilityDrawChanged, ref stats);
			finalizeFrameStats(startTick, ref stats);
		}
	}
	public void setDefaultMaterial(Material material)
	{
		ensureECSCollections();
		if (mDefaultMaterial == material)
		{
			return;
		}
		mDefaultMaterial = material;
		addBatchDirtyRange(0, mRenderElements.Count);
	}
	public Material getDefaultMaterial()
	{
		ensureInit();
		return mDefaultMaterial != null ? mDefaultMaterial : mRuntimeDefaultMaterial;
	}


	public void refreshRendererSetting()
	{
		ensureInit();
		mRenderRoot.gameObject.layer = gameObject.layer;
		mMeshRenderer.refreshRendererSetting(mSortingLayerName, mSortingOrder, gameObject.layer);
	}
	public void setSortingLayer(string layerName)
	{
		ensureInit();
		if (mSortingLayerName == layerName)
		{
			return;
		}
		mSortingLayerName = layerName;
		refreshRendererSetting();
	}
	public void setSortingOrder(int sortingOrder)
	{
		ensureInit();
		if (mSortingOrder == sortingOrder)
		{
			return;
		}
		mSortingOrder = sortingOrder;
		refreshRendererSetting();
	}
	public string getSortingLayer()
	{
		return mSortingLayerName;
	}
	public int getSortingOrder()
	{
		return mSortingOrder;
	}
	public int getRenderElementCount()
	{
		return mLiveRenderElementCount;
	}
	public int getRenderOrderSlotCount()
	{
		return mRenderElements.Count;
	}
	public int getTombstoneCount()
	{
		return mTombstoneCount;
	}
	public string getTransformNodeBackendName()
	{
		return FastUITransformNodeECSList.BackendName;
	}
	public string getTransformNodeBackendReason()
	{
		return FastUITransformNodeECSList.BackendReason;
	}
	public bool isTransformNodeUnsafeBackend()
	{
		return FastUITransformNodeECSList.IsUnsafeBackend;
	}
	public int getBatchCount()
	{
		return mMeshRenderer != null ? mMeshRenderer.getBatchCount() : 0;
	}
	public FastUIFrameStats getLastFrameStats()
	{
		return mLastFrameStats;
	}
	public int getVisibilityIndexThreshold()
	{
		return mVisibilityIndexThreshold;
	}
	public FastUIMeshRenderer getMeshRenderer()
	{
		ensureInit();
		return mMeshRenderer;
	}
	public void setPositionDeltaPackedQueueMinCount(int count)
	{
		mPositionDeltaPackedQueueMinCount = Mathf.Max(count, 1);
	}
	public int getPositionDeltaPackedQueueMinCount()
	{
		return Mathf.Max(mPositionDeltaPackedQueueMinCount, 1);
	}
	public void setDynamicBatchMaxInterval(int interval)
	{
		interval = Mathf.Max(interval, 0);
		if (mDynamicBatchMaxInterval == interval)
		{
			return;
		}
		mDynamicBatchMaxInterval = interval;
		ensureInit();
		mMeshRenderer.setDynamicBatchMaxInterval(interval);
		mDynamicBatchSpatialDirty = false;
		mDynamicBatchSpatialDirtyRanges.Clear();
		mFullDrawStructureDirty = true;
		mIndexDirtyRanges.Clear();
		mBatchDirtyRanges.Clear();
	}
	public int getDynamicBatchMaxInterval()
	{
		return Mathf.Max(mDynamicBatchMaxInterval, 0);
	}
	public bool isRenderBoundaryRoot(Transform root)
	{
		return root != null && root == transform;
	}
	public void copyRenderSettingsFrom(FastCanvas source, int sortingOrderOffset = 0)
	{
		if (source == null || source == this)
		{
			return;
		}
		setDefaultMaterial(source.mDefaultMaterial);
		setSortingLayer(source.getSortingLayer());
		setSortingOrder(source.getSortingOrder() + sortingOrderOffset);
		setDynamicBatchMaxInterval(source.getDynamicBatchMaxInterval());
	}
	// Canvas层级发生变化后重新绑定后代FastRawImage，保证元素仍然归属于正确的RenderBoundary。
	public void refreshDescendantBindings()
	{
		ensureInit();
		FastRawImage[] images = GetComponentsInChildren<FastRawImage>(true);
		List<FastCanvas> previousCanvases = new();
		for (int i = 0; i < images.Length; ++i)
		{
			FastRawImage image = images[i];
			if (image == null)
			{
				continue;
			}
			FastCanvas previous = image.getCanvas();
			if (previous != null && previous != this && !previousCanvases.Contains(previous))
			{
				previousCanvases.Add(previous);
			}
			image.refreshCanvas();
		}
		FastUIVisibility[] visibilityList = GetComponentsInChildren<FastUIVisibility>(true);
		for (int i = 0; i < visibilityList.Length; ++i)
		{
			if (visibilityList[i] != null)
			{
				visibilityList[i].refreshCanvas();
			}
		}
		FastClipRect[] clipList = GetComponentsInChildren<FastClipRect>(true);
		for (int i = 0; i < clipList.Length; ++i)
		{
			if (clipList[i] != null)
			{
				clipList[i].refreshCanvas();
			}
		}
		for (int i = 0; i < previousCanvases.Count; ++i)
		{
			previousCanvases[i].compactRenderOrderTombstones();
		}
	}
	// Tombstone达到条件后才压缩RenderOrder，避免频繁删除导致后续元素整体移动。
	public void compactRenderOrderTombstones()
	{
		if (mTombstoneCount <= 0 || mRenderElements.Count == 0)
		{
			return;
		}
		int writeIndex = 0;
		for (int readIndex = 0; readIndex < mRenderElements.Count; ++readIndex)
		{
			FastRawImage element = mRenderElements[readIndex];
			if (element == null)
			{
				continue;
			}
			if (writeIndex != readIndex)
			{
				mRenderElements[writeIndex] = element;
			}
			++writeIndex;
		}
		if (writeIndex < mRenderElements.Count)
		{
			mRenderElements.RemoveRange(writeIndex, mRenderElements.Count - writeIndex);
		}
		mTombstoneCount = 0;
		updateRenderOrderIndices(0, mRenderElements.Count);
		mTransformRanges?.markDirty();
		mFullDrawStructureDirty = true;
		mIndexDirtyRanges.Clear();
		mBatchDirtyRanges.Clear();
		markVisibilityStructureChanged();
		mClipSystem?.markStructureDirty();
	}
	protected void ensureVertexSlotElementCapacity(int requiredCount)
	{
		if (requiredCount <= mVertexSlotElements.Length)
		{
			return;
		}
		int newCount = Mathf.NextPowerOfTwo(Mathf.Max(requiredCount, 4));
		Array.Resize(ref mVertexSlotElements, newCount);
	}
	public void markBatchStructureDirty()
	{
		addBatchDirtyRange(0, mRenderElements.Count);
	}
	public void notifyHierarchyChanged()
	{
		markStructureDirty();
	}
	protected void resetPendingStats()
	{
		mPendingTransformNotifyCallCount = 0;
		mPendingFastPositionNotifyCallCount = 0;
		mPendingDirtySlotQueueAppendCount = 0;
		mPendingDirtySlotDuplicateSkipCount = 0;
		mPendingPositionDeltaDuplicateFastCount = 0;
		mPendingTransformRangeLookupCount = 0;
		mPendingTransformRangeAffectedElementCount = 0;
		mPendingPositionFastPathElementCount = 0;
		mPendingPositionFastPathVertexCount = 0;
		mPendingMatrixFastPathElementCount = 0;
		mPendingMatrixFastPathVertexCount = 0;
		mPendingPositionFastPathCPUTimeMS = 0.0;
		mPendingMatrixFastPathCPUTimeMS = 0.0;
		mPendingTransformRangeRebuildCPUTimeMS = 0.0;
		mPendingTransformRangeNodeCount = 0;
	}
	protected void disposeLeafPositionDeltaECS()
	{
		if (mLeafPositionDeltaECS == null)
		{
			return;
		}
		mLeafPositionDeltaECS.Dispose();
		mLeafPositionDeltaECS = null;
		mLeafPositionDeltaStorageCount = 0;
	}
	protected void registerDomainUnloadHook()
	{
#if UNITY_EDITOR
		if (mDomainUnloadHookRegistered)
		{
			return;
		}
		AppDomain.CurrentDomain.DomainUnload += onDomainUnload;
		mDomainUnloadHookRegistered = true;
#endif
	}
	protected void unregisterDomainUnloadHook()
	{
#if UNITY_EDITOR
		if (!mDomainUnloadHookRegistered)
		{
			return;
		}
		AppDomain.CurrentDomain.DomainUnload -= onDomainUnload;
		mDomainUnloadHookRegistered = false;
#endif
	}
#if UNITY_EDITOR
	protected void onDomainUnload(object sender, EventArgs e)
	{
		disposeLeafPositionDeltaECS();
		disposeECSCollections();
	}
#endif

	// Canvas所在层级整体SetActive(false)时不逐元素修改RenderActive。重新激活后统一扫描一次，
	// 只修正停用期间真实发生变化的节点，同时保留对停用期间直接修改RectTransform的兼容检查。
	protected void syncHierarchyResume(ref FastUIFrameStats stats)
	{
		if (!mHierarchyResumePending)
		{
			return;
		}
		mHierarchyResumePending = false;
		long startTick = System.Diagnostics.Stopwatch.GetTimestamp();
		int activeCount = 0;
		int scanCount = 0;
		int activeChangedCount = 0;
		int vertexChangedCount = 0;
		using (HIERARCHY_RESUME_MARKER.Auto())
		{
			for (int i = 0; i < mRenderElements.Count; ++i)
			{
				FastRawImage element = mRenderElements[i];
				if (element == null)
				{
					continue;
				}
				++scanCount;
				bool active = element.syncAfterCanvasHierarchyResume(out bool activeChanged, out bool vertexChanged);
				if (active)
				{
					++activeCount;
				}
				if (activeChanged)
				{
					++activeChangedCount;
					addIndexDirtyRange(i, 1);
				}
				if (vertexChanged)
				{
					++vertexChangedCount;
				}
			}
		}
		mActiveRenderElementCount = activeCount;
		stats.mHierarchyResumeCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - startTick) * TICK_TO_MS;
		stats.mHierarchyResumeScanCount += scanCount;
		stats.mHierarchyResumeActiveChangedCount += activeChangedCount;
		stats.mHierarchyResumeVertexChangedCount += vertexChangedCount;
	}
	// 创建本帧统计快照，同时把各子系统上一阶段的计数归零。
	protected FastUIFrameStats createFrameStats()
	{
		return new FastUIFrameStats
		{
			mFrame = Time.frameCount,
			mTransformNotifyCallCount = mPendingTransformNotifyCallCount,
			mFastPositionNotifyCallCount = mPendingFastPositionNotifyCallCount,
			mDirtySlotQueueAppendCount = mPendingDirtySlotQueueAppendCount,
			mDirtySlotDuplicateSkipCount = mPendingDirtySlotDuplicateSkipCount,
			mPositionDeltaDuplicateFastCount = mPendingPositionDeltaDuplicateFastCount,
			mTransformRangeLookupCount = mPendingTransformRangeLookupCount,
			mTransformRangeAffectedElementCount = mPendingTransformRangeAffectedElementCount,
			mPositionFastPathElementCount = mPendingPositionFastPathElementCount,
			mPositionFastPathVertexCount = mPendingPositionFastPathVertexCount,
			mPositionFastPathCPUTimeMS = mPendingPositionFastPathCPUTimeMS,
			mMatrixFastPathElementCount = mPendingMatrixFastPathElementCount,
			mMatrixFastPathVertexCount = mPendingMatrixFastPathVertexCount,
			mMatrixFastPathCPUTimeMS = mPendingMatrixFastPathCPUTimeMS,
			mTransformRangeRebuildCPUTimeMS = mPendingTransformRangeRebuildCPUTimeMS,
			mTransformRangeNodeCount = mPendingTransformRangeNodeCount,
			mRenderElementCount = mLiveRenderElementCount,
			mActiveRenderElementCount = mActiveRenderElementCount,
			mRenderOrderSlotCount = mRenderElements.Count,
			mTombstoneCount = mTombstoneCount,
			mHiddenRootCount = mVisibility != null ? mVisibility.getHiddenRootCount() : 0,
			mHiddenRangeCount = mVisibility != null ? mVisibility.getHiddenRangeCount() : 0,
			mClipRootCount = mClipSystem != null ? mClipSystem.getClipRootCount() : 0,
			mClippedElementCount = mClipSystem != null ? mClipSystem.getClippedElementCount() : 0,
			mDynamicBatchInterval = Mathf.Max(mDynamicBatchMaxInterval, 0),
		};
	}
	// Visibility先于DrawStructure执行，因为HiddenRange变化会直接决定Index和Batch是否需要重建。
	protected bool refreshFrameVisibility(ref FastUIFrameStats stats)
	{
		if (mVisibility == null || !mVisibility.isDirty())
		{
			return false;
		}
		bool visibilityDrawChanged = rebuildVisibilityRanges(ref stats);
		mMeshRenderer.setHiddenRenderRanges(mVisibility.getDrawHiddenRanges(), mVisibility.getIndexHiddenRanges());
		if (visibilityDrawChanged && mDynamicBatchMaxInterval > 0)
		{
			mFullDrawStructureDirty = true;
			mIndexDirtyRanges.Clear();
			mBatchDirtyRanges.Clear();
		}
		return visibilityDrawChanged;
	}
	// 根据FullDirty、DynamicSpatialDirty和局部Range决定本帧使用Full还是Incremental结构更新。
	protected void refreshFrameDrawStructure(bool visibilityDrawChanged, ref FastUIFrameStats stats)
	{
		Material defaultMaterial = getDefaultMaterial();
		if (defaultMaterial == null)
		{
			clearDynamicSpatialDirtyState();
			return;
		}
		mMeshRenderer.beginDynamicSpatialRefresh();
		appendMergedDynamicSpatialRanges();
		if (mFullDrawStructureDirty)
		{
			mMeshRenderer.rebuildFullDrawStructure(mRenderElements, defaultMaterial, ref stats);
			mFullDrawStructureDirty = false;
			mIndexDirtyRanges.Clear();
			mBatchDirtyRanges.Clear();
			clearDynamicSpatialDirtyState();
			return;
		}
		if (mDynamicBatchSpatialDirty && mMeshRenderer.isDynamicSpatialBatchActive())
		{
			mMeshRenderer.refreshDynamicSpatialOrder(mRenderElements, defaultMaterial, ref stats);
		}
		bool indexLayoutChanged = patchMergedIndexRanges(ref stats);
		refreshMergedBatchRanges(defaultMaterial, visibilityDrawChanged, indexLayoutChanged, ref stats);
		clearDynamicSpatialDirtyState();
	}
	protected void appendMergedDynamicSpatialRanges()
	{
		int rangeCount = buildMergedRenderRanges(mDynamicBatchSpatialDirtyRanges);
		var rangeStarts = mMergedRenderRanges.getStartColumn();
		var rangeEnds = mMergedRenderRanges.getEndColumn();
		for (int i = 0; i < rangeCount; ++i)
		{
			mMeshRenderer.appendDynamicSpatialRefreshRange(rangeStarts[i], rangeEnds[i] - rangeStarts[i]);
		}
	}
	protected bool patchMergedIndexRanges(ref FastUIFrameStats stats)
	{
		int rangeCount = buildMergedRenderRanges(mIndexDirtyRanges);
		var rangeStarts = mMergedRenderRanges.getStartColumn();
		var rangeEnds = mMergedRenderRanges.getEndColumn();
		bool indexLayoutChanged = false;
		for (int i = 0; i < rangeCount; ++i)
		{
			indexLayoutChanged |= mMeshRenderer.patchIndexRange(mRenderElements, rangeStarts[i], rangeEnds[i] - rangeStarts[i], ref stats);
		}
		mIndexDirtyRanges.Clear();
		return indexLayoutChanged;
	}
	protected void refreshMergedBatchRanges(Material defaultMaterial, bool visibilityDrawChanged, bool indexLayoutChanged, ref FastUIFrameStats stats)
	{
		int rangeCount = buildMergedRenderRanges(mBatchDirtyRanges);
		if (rangeCount > 0)
		{
			mMeshRenderer.beginBatchRefresh();
			var rangeStarts = mMergedRenderRanges.getStartColumn();
			var rangeEnds = mMergedRenderRanges.getEndColumn();
			for (int i = 0; i < rangeCount; ++i)
			{
				mMeshRenderer.appendBatchRefreshRange(rangeStarts[i], rangeEnds[i] - rangeStarts[i]);
			}
			mMeshRenderer.finishBatchRefresh(mRenderElements, defaultMaterial, ref stats);
		}
		else if (visibilityDrawChanged)
		{
			mMeshRenderer.refreshVisibility(defaultMaterial, mRenderElements.Count, ref stats);
		}
		else if (indexLayoutChanged)
		{
			mMeshRenderer.refreshIndexLayoutDescriptors(defaultMaterial, mRenderElements.Count, ref stats);
		}
		mBatchDirtyRanges.Clear();
	}
	protected void clearDynamicSpatialDirtyState()
	{
		mDynamicBatchSpatialDirty = false;
		mDynamicBatchSpatialDirtyRanges.Clear();
	}
	protected void finalizeFrameStats(long startTick, ref FastUIFrameStats stats)
	{
		stats.mHiddenRootCount = mVisibility != null ? mVisibility.getHiddenRootCount() : 0;
		stats.mHiddenRangeCount = mVisibility != null ? mVisibility.getHiddenRangeCount() : 0;
		stats.mClipRootCount = mClipSystem != null ? mClipSystem.getClipRootCount() : 0;
		stats.mClippedElementCount = mClipSystem != null ? mClipSystem.getClippedElementCount() : 0;
		mMeshRenderer.setActiveElementCount(mActiveRenderElementCount);
		if (!stats.mBatchRebuilt)
		{
			stats.mBatchCount = mMeshRenderer.getBatchCount();
			stats.mSubMeshCapacity = mMeshRenderer.getSubMeshCapacity();
		}
		stats.mActiveRenderElementCount = mActiveRenderElementCount;
		mMeshRenderer.uploadDirtyVertexStreams(ref stats);
		stats.mUploadCallCount = stats.mPositionUploadCallCount + stats.mColorUploadCallCount + stats.mUVUploadCallCount;
		stats.mUploadedVertexCount = stats.mUploadedPositionCount + stats.mUploadedColorCount + stats.mUploadedUVCount;
		stats.mVertexSlotCount = mMeshRenderer.getAllocatedSlotCount();
		stats.mVertexSlotCapacity = mMeshRenderer.getVertexSlotCapacity();
		stats.mSubMeshCapacity = mMeshRenderer.getSubMeshCapacity();
		stats.mCPUTimeMS = (System.Diagnostics.Stopwatch.GetTimestamp() - startTick) * TICK_TO_MS;
		mLastFrameStats = stats;
	}
	// 注册元素时分配稳定VertexSlot并插入Hierarchy对应的RenderOrder位置。
	public void register(FastRawImage element)
	{
		if (element == null || element.getCanvas() != this)
		{
			return;
		}
		ensureInit();
		if (element.getVertexSlot() >= 0)
		{
			return;
		}
		if (element is FastText)
		{
			++mFastTextElementCount;
			mMeshRenderer.setTMPVertexLayoutEnabled(true);
		}
		int slot = mMeshRenderer.allocateVertexSlot();
		element.setVertexSlot(slot);
		ensureVertexSlotElementCapacity(slot + 1);
		mVertexSlotElements[slot] = element;
		element.refreshTransformCacheFromHierarchyChange();
		int desiredIndex = findInsertIndex(element.transform);
		int oldRenderSlotCount = mRenderElements.Count;
		int insertIndex = prepareRenderSlotForInsert(desiredIndex, out int affectedStart, out int affectedCount, out bool renderSlotAdded);
		bool staticStructurePatch = mDynamicBatchMaxInterval <= 0;
		if (staticStructurePatch && renderSlotAdded)
		{
			if (insertIndex < oldRenderSlotCount)
			{
				mMeshRenderer.shiftBatchRunRenderIndices(insertIndex, 1);
			}
			staticStructurePatch = mMeshRenderer.prepareStaticRenderSlotInsert(insertIndex, oldRenderSlotCount);
		}
		mRenderElements[insertIndex] = element;
		element.setRenderOrderIndex(insertIndex);
		element.setCanvasRenderRange(insertIndex, 1);
		++mLiveRenderElementCount;
		if (element.isRenderActive())
		{
			++mActiveRenderElementCount;
		}
		markElementDirty(element, FastUIDirtyFlags.AllVertex);
		if (staticStructurePatch && renderSlotAdded)
		{
			addIndexDirtyRange(insertIndex, 1);
			addBatchDirtyRange(insertIndex, 1);
		}
		else
		{
			addIndexDirtyRange(affectedStart, affectedCount);
			addBatchDirtyRange(affectedStart, affectedCount);
		}
		mTransformRanges?.markDirty();
		if (mDynamicBatchMaxInterval > 0 || (renderSlotAdded && !staticStructurePatch))
		{
			mFullDrawStructureDirty = true;
			mDynamicBatchSpatialDirty = false;
		}
		markVisibilityStructureChanged();
		mClipSystem?.markStructureDirty();
	}
	// 注销元素优先留下Tombstone，真正压缩由独立策略延后执行。
	public void unregister(FastRawImage element)
	{
		if (element == null)
		{
			return;
		}
		int slot = element.getVertexSlot();
		if (slot < 0)
		{
			return;
		}
		int index = element.getRenderOrderIndex();
		if (index < 0 || index >= mRenderElements.Count || mRenderElements[index] != element)
		{
			index = mRenderElements.IndexOf(element);
		}
		if (element.isRenderActive())
		{
			mActiveRenderElementCount = Mathf.Max(0, mActiveRenderElementCount - 1);
		}
		if (index >= 0)
		{
			mRenderElements[index] = null;
			++mTombstoneCount;
			addIndexDirtyRange(index, 1);
			addBatchDirtyRange(index, 1);
		}
		mLiveRenderElementCount = Mathf.Max(0, mLiveRenderElementCount - 1);
		if (slot < mVertexSlotElements.Length && mVertexSlotElements[slot] == element)
		{
			mVertexSlotElements[slot] = null;
		}
		mMeshRenderer.releaseVertexSlot(slot);
		if (element is FastText)
		{
			mFastTextElementCount = Mathf.Max(0, mFastTextElementCount - 1);
			if (mFastTextElementCount == 0)
			{
				mMeshRenderer.setTMPVertexLayoutEnabled(false);
			}
		}
		element.setVertexSlot(-1);
		element.setRenderOrderIndex(-1);
		element.setCanvasRenderRange(-1, 1);
		element.clearVertexDirtyState();
		mTransformRanges?.markDirty();
		if (mDynamicBatchMaxInterval > 0)
		{
			mFullDrawStructureDirty = true;
			mDynamicBatchSpatialDirty = false;
		}
		markVisibilityStructureChanged();
		mClipSystem?.markStructureDirty();
	}
	public void notifyElementActiveChanged(FastRawImage element, bool oldActive, bool newActive)
	{
		if (element == null || element.getCanvas() != this || element.getVertexSlot() < 0 || oldActive == newActive)
		{
			return;
		}
		mActiveRenderElementCount += newActive ? 1 : -1;
		mActiveRenderElementCount = Mathf.Clamp(mActiveRenderElementCount, 0, mLiveRenderElementCount);
		int renderIndex = element.getRenderOrderIndex();
		if (renderIndex < 0)
		{
			return;
		}
		addIndexDirtyRange(renderIndex, 1);
	}
	public void notifyElementVisibleChanged(FastRawImage element, bool oldVisible, bool newVisible)
	{
		if (element == null || element.getCanvas() != this || element.getVertexSlot() < 0 || oldVisible == newVisible)
		{
			return;
		}
		ensureTransformRanges();
		int renderStart = element.getCanvasRenderStart();
		int renderCount = element.getCanvasRenderCount();
		if (renderStart < 0 || renderCount <= 1)
		{
			mVisibility?.removeRoot(element.getRectTransform());
			int renderIndex = element.getRenderOrderIndex();
			if (renderIndex >= 0)
			{
				addIndexDirtyRange(renderIndex, 1);
			}
			return;
		}
		mVisibility?.setElementVisibleRoot(element.getRectTransform(), newVisible);
	}
	public void notifyElementCullChanged(FastRawImage element)
	{
		if (element == null || element.getCanvas() != this || element.getVertexSlot() < 0)
		{
			return;
		}
		int renderIndex = element.getRenderOrderIndex();
		if (renderIndex >= 0)
		{
			addIndexDirtyRange(renderIndex, 1);
		}
	}
	public void notifyElementBatchChanged(FastRawImage element)
	{
		if (element == null || element.getCanvas() != this || element.getVertexSlot() < 0)
		{
			return;
		}
		int renderIndex = element.getRenderOrderIndex();
		if (renderIndex >= 0)
		{
			addBatchDirtyRange(renderIndex, 1);
		}
	}
	public void notifyElementHierarchyOrderChanged(FastRawImage element)
	{
		if (element == null || element.getCanvas() != this || element.getVertexSlot() < 0)
		{
			return;
		}
		if (!reorderElementSubtree(element, out int affectedStart, out int affectedCount))
		{
			return;
		}
		mTransformRanges?.markDirty();
		if (mDynamicBatchMaxInterval > 0)
		{
			mFullDrawStructureDirty = true;
			mDynamicBatchSpatialDirty = false;
		}
		markVisibilityStructureChanged();
		mClipSystem?.markStructureDirty();
		addIndexDirtyRange(affectedStart, affectedCount);
		addBatchDirtyRange(affectedStart, affectedCount);
	}
	public void notifyTransformHierarchyOrderChanged(Transform root)
	{
		if (root == null || root == transform)
		{
			return;
		}
		ensureTransformRanges();
		if (!mTransformRanges.tryGetNodeIndex(root, out int nodeIndex))
		{
			return;
		}
		FastUITransformNodeRef node = mTransformRanges.getNode(nodeIndex);
		if (node.mRenderCount <= 0)
		{
			return;
		}
		if (!reorderRenderBlock(node.mRenderStart, node.mRenderCount, root, out int affectedStart, out int affectedCount))
		{
			return;
		}
		mTransformRanges?.markDirty();
		if (mDynamicBatchMaxInterval > 0)
		{
			mFullDrawStructureDirty = true;
			mDynamicBatchSpatialDirty = false;
		}
		markVisibilityStructureChanged();
		mClipSystem?.markStructureDirty();
		addIndexDirtyRange(affectedStart, affectedCount);
		addBatchDirtyRange(affectedStart, affectedCount);
	}
	public void markElementDirty(FastRawImage element, FastUIDirtyFlags flags)
	{
		if (element == null || flags == FastUIDirtyFlags.None || element.getCanvas() != this)
		{
			return;
		}
		int slot = element.getVertexSlot();
		if (slot < 0)
		{
			return;
		}
		// Image类型、FillAmount、Sliced/Tiled等都可能在RectTransform不变时改变真实几何边界。
		// Geometry Dirty因此也必须进入Dynamic Spatial脏区，否则排序系统会继续使用旧Bounds。
		if ((flags & FastUIDirtyFlags.Geometry) != 0)
		{
			markDynamicBatchSpatialDirty(element.getRenderOrderIndex(), 1);
		}
		queueElementDirtySlot(element, slot, flags);
	}
	protected void queueElementDirtySlot(FastRawImage element, int slot, FastUIDirtyFlags flags)
	{
		FastUIDirtyFlags oldFlags = element.getVertexDirtyFlags();
		if ((flags & FastUIDirtyFlags.PositionDelta) != 0 && (oldFlags & FastUIDirtyFlags.PositionDelta) == 0)
		{
			++mPendingLeafPositionDeltaCount;
		}
		element.addVertexDirtyFlags(flags);
		if (element.isVertexDirtyQueued())
		{
			++mPendingDirtySlotDuplicateSkipCount;
			return;
		}
		element.setVertexDirtyQueued(true);
		mDirtyVertexSlots.Add(new FastUIIntData { mValue = slot });
		++mPendingDirtySlotQueueAppendCount;
	}
	protected void queueLeafPositionDeltaFast(FastRawImage element, int slot, Vector3 localDelta)
	{
		bool queued = element.queuePositionDeltaDirtyFast(localDelta, out bool firstPositionDelta);
		if (firstPositionDelta)
		{
			++mPendingLeafPositionDeltaCount;
		}
		if (!queued)
		{
			++mPendingDirtySlotDuplicateSkipCount;
			return;
		}
		mDirtyVertexSlots.Add(new FastUIIntData { mValue = slot });
		++mPendingDirtySlotQueueAppendCount;
	}
	public void notifyElementPositionChanged(FastRawImage element, Vector3 oldLocalPosition, Vector3 newLocalPosition)
	{
		if (element == null || element.getCanvas() != this || oldLocalPosition == newLocalPosition)
		{
			return;
		}
		int slot = element.getVertexSlot();
		if (slot < 0)
		{
			return;
		}
		notifyElementPositionDeltaFast(element, slot, element.getCanvasRenderCount(), newLocalPosition - oldLocalPosition);
	}
	public void notifyElementPositionDeltaFast(FastRawImage element, int vertexSlot, int cachedRenderCount, Vector3 localDelta)
	{
		if (element == null || vertexSlot < 0 || localDelta == Vector3.zero)
		{
			return;
		}
		++mPendingTransformNotifyCallCount;
		++mPendingFastPositionNotifyCallCount;
		if (element.hasActiveClip())
		{
			markDynamicBatchSpatialDirty(element.getRenderOrderIndex(), 1);
			++mPendingTransformRangeAffectedElementCount;
			markElementDirty(element, FastUIDirtyFlags.Transform);
			return;
		}
		if (element.tryAccumulateQueuedPositionDeltaFast(localDelta))
		{
			++mPendingDirtySlotDuplicateSkipCount;
			++mPendingPositionDeltaDuplicateFastCount;
			return;
		}
		if (!mTransformRanges.isDirty() && cachedRenderCount == 1)
		{
			markDynamicBatchSpatialDirty(element.getRenderOrderIndex(), 1);
			++mPendingTransformRangeAffectedElementCount;
			queueLeafPositionDeltaFast(element, vertexSlot, localDelta);
			return;
		}
		ensureTransformRanges();
		int renderStart = element.getCanvasRenderStart();
		int renderCount = element.getCanvasRenderCount();
		if (renderStart < 0 || renderCount <= 0)
		{
			markDynamicBatchSpatialDirty(element.getRenderOrderIndex(), 1);
			queueElementDirtySlot(element, vertexSlot, FastUIDirtyFlags.Transform);
			return;
		}
		mPendingTransformRangeAffectedElementCount += renderCount;
		if (renderCount == 1)
		{
			markDynamicBatchSpatialDirty(renderStart, 1);
			queueLeafPositionDeltaFast(element, vertexSlot, localDelta);
			return;
		}
		applyPositionDelta(element.getRectTransform(), renderStart, renderCount, localDelta, false);
	}
	public void notifyElementTransformDirty(FastRawImage element)
	{
		if (element == null || element.getCanvas() != this || element.getVertexSlot() < 0)
		{
			return;
		}
		++mPendingTransformNotifyCallCount;
		ensureTransformRanges();
		int renderStart = element.getCanvasRenderStart();
		int renderCount = element.getCanvasRenderCount();
		if (renderStart < 0 || renderCount <= 0)
		{
			markDynamicBatchSpatialDirty(element.getRenderOrderIndex(), 1);
			markElementDirty(element, FastUIDirtyFlags.Transform);
			return;
		}
		markDynamicBatchSpatialDirty(renderStart, renderCount);
		mPendingTransformRangeAffectedElementCount += renderCount;
		markRenderRangeDirty(renderStart, renderCount, FastUIDirtyFlags.Transform);
	}
	public void notifyElementGeometryDirty(FastRawImage element)
	{
		if (element == null || element.getCanvas() != this || element.getVertexSlot() < 0)
		{
			return;
		}
		++mPendingTransformNotifyCallCount;
		ensureTransformRanges();
		int renderStart = element.getCanvasRenderStart();
		int renderCount = element.getCanvasRenderCount();
		if (renderStart < 0 || renderCount <= 0)
		{
			markDynamicBatchSpatialDirty(element.getRenderOrderIndex(), 1);
			markElementDirty(element, FastUIDirtyFlags.Geometry | FastUIDirtyFlags.Transform);
			return;
		}
		markDynamicBatchSpatialDirty(renderStart, renderCount);
		mPendingTransformRangeAffectedElementCount += renderCount;
		markElementDirty(element, FastUIDirtyFlags.Geometry | FastUIDirtyFlags.Transform);
		int renderEnd = Mathf.Min(renderStart + renderCount, mRenderElements.Count);
		for (int i = renderStart; i < renderEnd; ++i)
		{
			FastRawImage child = mRenderElements[i];
			if (child != element)
			{
				markElementDirty(child, FastUIDirtyFlags.Transform);
			}
		}
	}
	public void notifyTransformPositionChanged(RectTransform root, Vector3 oldLocalPosition)
	{
		if (root != null)
		{
			notifyTransformPositionChanged(root, oldLocalPosition, root.localPosition);
		}
	}
	public void notifyTransformPositionChanged(RectTransform root, Vector3 oldLocalPosition, Vector3 newLocalPosition)
	{
		if (root == null || root == transform || oldLocalPosition == newLocalPosition)
		{
			return;
		}
		if (root.TryGetComponent(out FastRawImage rootImage) && rootImage.getCanvas() == this)
		{
			rootImage.refreshPositionCacheFromExternalChange();
			notifyElementPositionChanged(rootImage, oldLocalPosition, newLocalPosition);
			return;
		}
		++mPendingTransformNotifyCallCount;
		if (!tryGetTransformRange(root, out int renderStart, out int renderCount) || renderCount <= 0)
		{
			return;
		}
		applyPositionDelta(root, renderStart, renderCount, newLocalPosition - oldLocalPosition);
	}
	public void notifyElementTransformMatrixChanged(FastRawImage element, Matrix4x4 oldLocalToWorld, Matrix4x4 newLocalToWorld)
	{
		if (element == null || element.getCanvas() != this || element.getVertexSlot() < 0)
		{
			return;
		}
		++mPendingTransformNotifyCallCount;
		ensureTransformRanges();
		int renderStart = element.getCanvasRenderStart();
		int renderCount = element.getCanvasRenderCount();
		if (renderStart < 0 || renderCount <= 1)
		{
			markDynamicBatchSpatialDirty(element.getRenderOrderIndex(), 1);
			markElementDirty(element, FastUIDirtyFlags.Transform);
			return;
		}
		mPendingTransformRangeAffectedElementCount += renderCount;
		applyMatrixDelta(renderStart, renderCount, oldLocalToWorld, newLocalToWorld);
	}
	public void notifyTransformMatrixChanged(RectTransform root, Matrix4x4 oldLocalToWorld)
	{
		if (root == null || root == transform)
		{
			return;
		}
		if (root.TryGetComponent(out FastRawImage rootImage) && rootImage.getCanvas() == this)
		{
			rootImage.refreshTransformCacheFromExternalChange();
			notifyElementTransformMatrixChanged(rootImage, oldLocalToWorld, root.localToWorldMatrix);
			return;
		}
		++mPendingTransformNotifyCallCount;
		if (!tryGetTransformRange(root, out int renderStart, out int renderCount) || renderCount <= 0)
		{
			return;
		}
		mPendingTransformRangeAffectedElementCount += renderCount;
		applyMatrixDelta(renderStart, renderCount, oldLocalToWorld, root.localToWorldMatrix);
	}
	public void notifyTransformDirty(Transform root)
	{
		if (root == null || root == transform)
		{
			return;
		}
		++mPendingTransformNotifyCallCount;
		if (!tryGetTransformRange(root, out int renderStart, out int renderCount) || renderCount <= 0)
		{
			return;
		}
		markDynamicBatchSpatialDirty(renderStart, renderCount);
		mPendingTransformRangeAffectedElementCount += renderCount;
		markRenderRangeDirty(renderStart, renderCount, FastUIDirtyFlags.Transform);
	}
	// 统一消费Dirty Slot。Position FastPath、PackedQueue和普通Stream更新都从这里分流。
	protected void processDirtyElements(ref FastUIFrameStats stats)
	{
		if (mDirtyVertexSlots.Count <= 0)
		{
			return;
		}
		// 生产路径固定使用阈值自动选择：大批量纯平移进入PackedQueue，小规模更新走Direct。
		if (mPendingLeafPositionDeltaCount >= Mathf.Max(mPositionDeltaPackedQueueMinCount, 1))
		{
			processDirtyElementsPacked(ref stats);
		}
		else
		{
			processDirtyElementsDirect(ref stats);
		}
	}
	// PackedQueue只在批量纯平移足够多时启用，小规模更新继续走Direct以避免固定开销。
	protected void processDirtyElementsPacked(ref FastUIFrameStats stats)
	{
		int count = mDirtyVertexSlots.Count;
		if (count <= 0)
		{
			return;
		}
		var dirtyVertexSlotColumn = mDirtyVertexSlots.getValueColumn();
		if (mPendingLeafPositionDeltaCount > 0)
		{
			++stats.mPositionDeltaPackedFrameCount;
			stats.mPositionDeltaAdaptiveEstimatedCount = mPendingLeafPositionDeltaCount;
		}
		Matrix4x4 canvasWorldToLocal = transform.worldToLocalMatrix;
		Transform cachedDeltaParent = null;
		Matrix4x4 cachedParentToCanvas = Matrix4x4.identity;
		bool cachedParentDeltaIsCanvasLocal = false;
		int positionDirtyRangeStartSlot = -1;
		int positionDirtyRangeLastSlot = -2;
		ensureLeafPositionDeltaQueueCapacity(Mathf.Max(mPendingLeafPositionDeltaCount, 1), ref stats);
		var deltaSlotColumn = mLeafPositionDeltaECS.getVertexSlotColumn();
		var deltaColumn = mLeafPositionDeltaECS.getDeltaColumn();
		int deltaCount = 0;
		long buildStart = System.Diagnostics.Stopwatch.GetTimestamp();
		using (BUILD_VERTICES_MARKER.Auto())
		{
			using (BUILD_LEAF_POSITION_DELTA_QUEUE_MARKER.Auto())
			{
				for (int i = 0; i < count; ++i)
				{
					int slot = dirtyVertexSlotColumn[i];
					FastRawImage element = slot >= 0 && slot < mVertexSlotElements.Length ? mVertexSlotElements[slot] : null;
					if (element == null)
					{
						continue;
					}
					FastUIDirtyFlags flags = element.getVertexDirtyFlags();
					if (flags == FastUIDirtyFlags.None)
					{
						element.clearVertexDirtyState();
						continue;
					}
					bool clipGeometryDirty = element.hasActiveClip() && (flags & (FastUIDirtyFlags.PositionDelta | FastUIDirtyFlags.UV)) != 0;
					bool fullPositionDirty = (flags & (FastUIDirtyFlags.Transform | FastUIDirtyFlags.Geometry)) != 0 || clipGeometryDirty;
					bool positionDeltaDirty = !fullPositionDirty && (flags & FastUIDirtyFlags.PositionDelta) != 0;
					bool positionUpdated = false;
					bool colorDirty = (flags & FastUIDirtyFlags.Color) != 0;
					bool uvDirty = (flags & FastUIDirtyFlags.UV) != 0;
					if ((flags & FastUIDirtyFlags.Transform) != 0)
					{
						++stats.mTransformDirtyElementCount;
					}
					if ((flags & FastUIDirtyFlags.Geometry) != 0)
					{
						++stats.mGeometryDirtyElementCount;
					}
					if (colorDirty)
					{
						++stats.mColorDirtyElementCount;
					}
					if (uvDirty)
					{
						++stats.mUVDirtyElementCount;
					}
					if (fullPositionDirty)
					{
						FastUIGeometryUpdateResult geometryResult = rebuildElementGeometry(element, slot, canvasWorldToLocal, flags, ref stats);
						appendPositionDirtySlot(slot, ref positionDirtyRangeStartSlot, ref positionDirtyRangeLastSlot, ref stats);
						// 实际Quad数量变化只标记当前Draw的Index。
						// 如果VertexCapacity也增长，DrawOrder会局部移动后续Index并修正Prefix，不再升级为FullDrawStructureDirty。
						if (geometryResult.mIndexCountChanged || geometryResult.mVertexRangeChanged || geometryResult.mIndexCapacityChanged)
						{
							addIndexDirtyRange(element.getRenderOrderIndex(), 1);
						}
						positionUpdated = true;
					}
					else if (positionDeltaDirty)
					{
						Vector3 localDelta = element.getPendingLocalPositionDelta();
						if (localDelta != Vector3.zero)
						{
							RectTransform rectTransform = element.getRectTransform();
							Transform parent = rectTransform.parent;
							Vector3 canvasDelta;
							if (parent == transform)
							{
								canvasDelta = localDelta;
							}
							else if (parent == null)
							{
								canvasDelta = multiplyVector(canvasWorldToLocal, localDelta);
								++stats.mLeafPositionDeltaMatrixBuildCount;
							}
							else
							{
								if (parent != cachedDeltaParent)
								{
									cachedDeltaParent = parent;
									++stats.mLeafPositionDeltaParentResolveCount;
									cachedParentDeltaIsCanvasLocal = parent.parent == transform && parent.localRotation == Quaternion.identity &&
										parent.localScale == Vector3.one;
									if (!cachedParentDeltaIsCanvasLocal)
									{
										cachedParentToCanvas = canvasWorldToLocal * parent.localToWorldMatrix;
										++stats.mLeafPositionDeltaMatrixBuildCount;
									}
								}
								canvasDelta = cachedParentDeltaIsCanvasLocal ? localDelta : multiplyVector(cachedParentToCanvas, localDelta);
							}
							deltaSlotColumn[deltaCount] = slot;
							deltaColumn[deltaCount] = canvasDelta;
							++deltaCount;
							++stats.mPositionDeltaPackedElementCount;
							appendPositionDirtySlot(slot, ref positionDirtyRangeStartSlot, ref positionDirtyRangeLastSlot, ref stats);
							++stats.mLeafPositionDeltaFastElementCount;
							stats.mRebuiltPositionCount += mMeshRenderer.getGeometryVertexCount(slot);
							positionUpdated = true;
						}
					}
					if (colorDirty && !fullPositionDirty)
					{
						if (element.requiresGeometryRebuildForColor())
						{
							rebuildElementColorGeometry(element, slot, canvasWorldToLocal, ref stats);
						}
						else
						{
							mMeshRenderer.setColorSlot(slot, (Color32)element.getColor());
							mMeshRenderer.markColorSlotDirty(slot);
							stats.mRebuiltColorCount += mMeshRenderer.getGeometryVertexCount(slot);
						}
					}
					if (uvDirty && !fullPositionDirty)
					{
						mMeshRenderer.setUVSlot(slot, element.getUVRect());
						mMeshRenderer.markUVSlotDirty(slot);
						stats.mRebuiltUVCount += mMeshRenderer.getGeometryVertexCount(slot);
					}
					++stats.mDirtyElementCount;
					if (positionUpdated || colorDirty || uvDirty)
					{
						stats.mRebuiltVertexCount += mMeshRenderer.getGeometryVertexCount(slot);
					}
					element.clearVertexDirtyState();
				}
			}
			if (deltaCount > 0)
			{
				long queueApplyStart = System.Diagnostics.Stopwatch.GetTimestamp();
				mMeshRenderer.applyPositionDeltaQueue(mLeafPositionDeltaECS, deltaCount);
				stats.mLeafPositionDeltaQueueApplyCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - queueApplyStart) * TICK_TO_MS;
				stats.mLeafPositionDeltaQueueCount += deltaCount;
			}
			stats.mLeafPositionDeltaQueueCapacity = mLeafPositionDeltaStorageCount;
			flushPositionDirtySlotRange(ref positionDirtyRangeStartSlot, ref positionDirtyRangeLastSlot, ref stats);
		}
		stats.mBuildVertexCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - buildStart) * TICK_TO_MS;
		mDirtyVertexSlots.Clear();
		mPendingLeafPositionDeltaCount = 0;
	}
	protected void processDirtyElementsDirect(ref FastUIFrameStats stats)
	{
		int count = mDirtyVertexSlots.Count;
		if (count <= 0)
		{
			return;
		}
		var dirtyVertexSlotColumn = mDirtyVertexSlots.getValueColumn();
		if (mPendingLeafPositionDeltaCount > 0)
		{
			++stats.mPositionDeltaDirectFrameCount;
			stats.mPositionDeltaAdaptiveEstimatedCount = mPendingLeafPositionDeltaCount;
		}
		Matrix4x4 canvasWorldToLocal = transform.worldToLocalMatrix;
		Transform cachedDeltaParent = null;
		Matrix4x4 cachedParentToCanvas = Matrix4x4.identity;
		bool cachedParentDeltaIsCanvasLocal = false;
		int positionDirtyRangeStartSlot = -1;
		int positionDirtyRangeLastSlot = -2;
		long buildStart = System.Diagnostics.Stopwatch.GetTimestamp();
		using (BUILD_VERTICES_MARKER.Auto())
		{
			using (BUILD_LEAF_POSITION_DELTA_QUEUE_MARKER.Auto())
			{
				for (int i = 0; i < count; ++i)
				{
					int slot = dirtyVertexSlotColumn[i];
					FastRawImage element = slot >= 0 && slot < mVertexSlotElements.Length ? mVertexSlotElements[slot] : null;
					if (element == null)
					{
						continue;
					}
					FastUIDirtyFlags flags = element.getVertexDirtyFlags();
					if (flags == FastUIDirtyFlags.None)
					{
						element.clearVertexDirtyState();
						continue;
					}
					bool clipGeometryDirty = element.hasActiveClip() && (flags & (FastUIDirtyFlags.PositionDelta | FastUIDirtyFlags.UV)) != 0;
					bool fullPositionDirty = (flags & (FastUIDirtyFlags.Transform | FastUIDirtyFlags.Geometry)) != 0 || clipGeometryDirty;
					bool positionDeltaDirty = !fullPositionDirty && (flags & FastUIDirtyFlags.PositionDelta) != 0;
					bool positionUpdated = false;
					bool colorDirty = (flags & FastUIDirtyFlags.Color) != 0;
					bool uvDirty = (flags & FastUIDirtyFlags.UV) != 0;
					if ((flags & FastUIDirtyFlags.Transform) != 0)
					{
						++stats.mTransformDirtyElementCount;
					}
					if ((flags & FastUIDirtyFlags.Geometry) != 0)
					{
						++stats.mGeometryDirtyElementCount;
					}
					if (colorDirty)
					{
						++stats.mColorDirtyElementCount;
					}
					if (uvDirty)
					{
						++stats.mUVDirtyElementCount;
					}
					if (fullPositionDirty)
					{
						FastUIGeometryUpdateResult geometryResult = rebuildElementGeometry(element, slot, canvasWorldToLocal, flags, ref stats);
						appendPositionDirtySlot(slot, ref positionDirtyRangeStartSlot, ref positionDirtyRangeLastSlot, ref stats);
						// 实际Quad数量变化只标记当前Draw的Index。
						// 如果VertexCapacity也增长，DrawOrder会局部移动后续Index并修正Prefix，不再升级为FullDrawStructureDirty。
						if (geometryResult.mIndexCountChanged || geometryResult.mVertexRangeChanged || geometryResult.mIndexCapacityChanged)
						{
							addIndexDirtyRange(element.getRenderOrderIndex(), 1);
						}
						positionUpdated = true;
					}
					else if (positionDeltaDirty)
					{
						Vector3 localDelta = element.getPendingLocalPositionDelta();
						if (localDelta != Vector3.zero)
						{
							RectTransform rectTransform = element.getRectTransform();
							Transform parent = rectTransform.parent;
							Vector3 canvasDelta;
							if (parent == transform)
							{
								canvasDelta = localDelta;
							}
							else if (parent == null)
							{
								canvasDelta = multiplyVector(canvasWorldToLocal, localDelta);
								++stats.mLeafPositionDeltaMatrixBuildCount;
							}
							else
							{
								if (parent != cachedDeltaParent)
								{
									cachedDeltaParent = parent;
									++stats.mLeafPositionDeltaParentResolveCount;
									cachedParentDeltaIsCanvasLocal = parent.parent == transform && parent.localRotation == Quaternion.identity &&
										parent.localScale == Vector3.one;
									if (!cachedParentDeltaIsCanvasLocal)
									{
										cachedParentToCanvas = canvasWorldToLocal * parent.localToWorldMatrix;
										++stats.mLeafPositionDeltaMatrixBuildCount;
									}
								}
								canvasDelta = cachedParentDeltaIsCanvasLocal ? localDelta : multiplyVector(cachedParentToCanvas, localDelta);
							}
							mMeshRenderer.offsetPositionSlotRange(slot, 1, canvasDelta);
							++stats.mPositionDeltaDirectElementCount;
							appendPositionDirtySlot(slot, ref positionDirtyRangeStartSlot, ref positionDirtyRangeLastSlot, ref stats);
							++stats.mLeafPositionDeltaFastElementCount;
							stats.mRebuiltPositionCount += mMeshRenderer.getGeometryVertexCount(slot);
							positionUpdated = true;
						}
					}
					if (colorDirty && !fullPositionDirty)
					{
						if (element.requiresGeometryRebuildForColor())
						{
							rebuildElementColorGeometry(element, slot, canvasWorldToLocal, ref stats);
						}
						else
						{
							mMeshRenderer.setColorSlot(slot, (Color32)element.getColor());
							mMeshRenderer.markColorSlotDirty(slot);
							stats.mRebuiltColorCount += mMeshRenderer.getGeometryVertexCount(slot);
						}
					}
					if (uvDirty && !fullPositionDirty)
					{
						mMeshRenderer.setUVSlot(slot, element.getUVRect());
						mMeshRenderer.markUVSlotDirty(slot);
						stats.mRebuiltUVCount += mMeshRenderer.getGeometryVertexCount(slot);
					}
					++stats.mDirtyElementCount;
					if (positionUpdated || colorDirty || uvDirty)
					{
						stats.mRebuiltVertexCount += mMeshRenderer.getGeometryVertexCount(slot);
					}
					element.clearVertexDirtyState();
				}
			}
			stats.mLeafPositionDeltaQueueCapacity = mLeafPositionDeltaStorageCount;
			flushPositionDirtySlotRange(ref positionDirtyRangeStartSlot, ref positionDirtyRangeLastSlot, ref stats);
		}
		stats.mBuildVertexCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - buildStart) * TICK_TO_MS;
		mDirtyVertexSlots.Clear();
		mPendingLeafPositionDeltaCount = 0;
	}
	// Geometry/Transform Dirty统一从组件重新生成完整几何。
	// Range搬迁时Color也必须重新上传；Quad数量变化会由上层升级为Full Index布局重建。
	protected FastUIGeometryUpdateResult rebuildElementGeometry(
		FastRawImage element,
		int slot,
		Matrix4x4 canvasWorldToLocal,
		FastUIDirtyFlags flags,
		ref FastUIFrameStats stats)
	{
		element.buildGeometry(mGeometryBuilder, canvasWorldToLocal);
		if (element.hasActiveClip())
		{
			int clipApplyCount = mClipSystem != null ? mClipSystem.applyClip(element, mGeometryBuilder, this) : 0;
			if (clipApplyCount > 0)
			{
				++stats.mClipAppliedElementCount;
				stats.mClipApplyCount += clipApplyCount;
			}
		}
		FastUIGeometryUpdateResult result = mMeshRenderer.rebuildGeometrySlot(slot, mGeometryBuilder, (Color32)element.getColor());
		int vertexCount = result.mVertexCount;
		mMeshRenderer.markPositionSlotDirty(slot);
		stats.mRebuiltPositionCount += vertexCount;
		if ((flags & (FastUIDirtyFlags.Geometry | FastUIDirtyFlags.UV)) != 0 || result.mVertexRangeChanged)
		{
			mMeshRenderer.markUVSlotDirty(slot);
			stats.mRebuiltUVCount += vertexCount;
		}
		bool geometryColorChanged = element.geometryControlsVertexColor() && (flags & FastUIDirtyFlags.Geometry) != 0;
		if ((flags & FastUIDirtyFlags.Color) != 0 || result.mVertexRangeChanged || result.mIndexCountChanged || geometryColorChanged)
		{
			mMeshRenderer.markColorSlotDirty(slot);
			stats.mRebuiltColorCount += vertexCount;
		}
		return result;
	}
	protected void rebuildElementColorGeometry(FastRawImage element, int slot, Matrix4x4 canvasWorldToLocal, ref FastUIFrameStats stats)
	{
		int oldVertexStart = mMeshRenderer.getGeometryVertexStart(slot);
		int oldVertexCount = mMeshRenderer.getGeometryVertexCount(slot);
		element.buildGeometry(mGeometryBuilder, canvasWorldToLocal);
		if (element.hasActiveClip())
		{
			int clipApplyCount = mClipSystem != null ? mClipSystem.applyClip(element, mGeometryBuilder, this) : 0;
			if (clipApplyCount > 0)
			{
				++stats.mClipAppliedElementCount;
				stats.mClipApplyCount += clipApplyCount;
			}
		}
		FastUIGeometryUpdateResult result = mMeshRenderer.rebuildGeometrySlot(slot, mGeometryBuilder, (Color32)element.getColor());
		mMeshRenderer.markColorSlotDirty(slot);
		stats.mRebuiltColorCount += result.mVertexCount;
		if (result.mVertexRangeChanged || result.mIndexCountChanged || result.mIndexCapacityChanged || oldVertexStart != result.mVertexStart ||
			oldVertexCount != result.mVertexCount)
		{
			mMeshRenderer.markPositionSlotDirty(slot);
			mMeshRenderer.markUVSlotDirty(slot);
			stats.mRebuiltPositionCount += result.mVertexCount;
			stats.mRebuiltUVCount += result.mVertexCount;
			addIndexDirtyRange(element.getRenderOrderIndex(), 1);
		}
	}
	protected void ensureLeafPositionDeltaQueueCapacity(int requiredCount, ref FastUIFrameStats stats)
	{
		if (requiredCount <= 0)
		{
			return;
		}
		int targetCount = Mathf.NextPowerOfTwo(Mathf.Max(requiredCount, 4));
		if (mLeafPositionDeltaECS == null)
		{
			mLeafPositionDeltaECS = new FastUIPositionDeltaDataECSList(targetCount);
		}
		if (mLeafPositionDeltaStorageCount >= requiredCount)
		{
			return;
		}
		while (mLeafPositionDeltaStorageCount < targetCount)
		{
			mLeafPositionDeltaECS.Add(new FastUIPositionDeltaData
			{
				mVertexSlot = 0,
				mDelta = Vector3.zero,
			});
			++mLeafPositionDeltaStorageCount;
		}
		++stats.mLeafPositionDeltaQueueGrowCount;
	}
	protected void appendPositionDirtySlot(int slot, ref int rangeStartSlot, ref int rangeLastSlot, ref FastUIFrameStats stats)
	{
		if (rangeStartSlot < 0)
		{
			rangeStartSlot = slot;
			rangeLastSlot = slot;
			return;
		}
		if (slot == rangeLastSlot + 1)
		{
			rangeLastSlot = slot;
			return;
		}
		flushPositionDirtySlotRange(ref rangeStartSlot, ref rangeLastSlot, ref stats);
		rangeStartSlot = slot;
		rangeLastSlot = slot;
	}
	protected void flushPositionDirtySlotRange(ref int rangeStartSlot, ref int rangeLastSlot, ref FastUIFrameStats stats)
	{
		if (rangeStartSlot < 0)
		{
			return;
		}
		mMeshRenderer.markPositionSlotRangeDirty(rangeStartSlot, rangeLastSlot - rangeStartSlot + 1);
		++stats.mPositionDirtyRangeEmitCount;
		rangeStartSlot = -1;
		rangeLastSlot = -2;
	}
	protected Vector3 multiplyVector(Matrix4x4 matrix, Vector3 vector)
	{
		return new Vector3(
			matrix.m00 * vector.x + matrix.m01 * vector.y + matrix.m02 * vector.z,
			matrix.m10 * vector.x + matrix.m11 * vector.y + matrix.m12 * vector.z,
			matrix.m20 * vector.x + matrix.m21 * vector.y + matrix.m22 * vector.z);
	}
	protected void markRenderRangeDirty(int renderStart, int renderCount, FastUIDirtyFlags flags)
	{
		int renderEnd = Mathf.Min(renderStart + renderCount, mRenderElements.Count);
		for (int i = Mathf.Max(renderStart, 0); i < renderEnd; ++i)
		{
			markElementDirty(mRenderElements[i], flags);
		}
	}
	protected void applyPositionDelta(Transform root, int renderStart, int renderCount, Vector3 localDelta, bool addAffectedCount = true)
	{
		markDynamicBatchSpatialDirty(renderStart, renderCount);
		long startTick = System.Diagnostics.Stopwatch.GetTimestamp();
		int fastElementCount;
		using (POSITION_FAST_PATH_MARKER.Auto())
		{
			Vector3 canvasDelta = convertLocalPositionDeltaToCanvas(root, localDelta);
			mPendingPositionFastPathVertexCount += offsetRenderRange(renderStart, renderCount, canvasDelta, out fastElementCount);
		}
		mPendingPositionFastPathCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - startTick) * TICK_TO_MS;
		if (addAffectedCount)
		{
			mPendingTransformRangeAffectedElementCount += renderCount;
		}
		mPendingPositionFastPathElementCount += fastElementCount;
	}
	protected int offsetRenderRange(int renderStart, int renderCount, Vector3 canvasDelta, out int fastElementCount)
	{
		int renderEnd = Mathf.Min(renderStart + renderCount, mRenderElements.Count);
		int start = Mathf.Max(renderStart, 0);
		int rangeStartSlot = -1;
		int lastSlot = -2;
		int vertexCount = 0;
		fastElementCount = 0;
		for (int i = start; i < renderEnd; ++i)
		{
			FastRawImage element = mRenderElements[i];
			if (element == null || element.getCanvas() != this)
			{
				continue;
			}
			int slot = element.getVertexSlot();
			if (slot < 0)
			{
				continue;
			}
			if (element.hasActiveClip())
			{
				if (rangeStartSlot >= 0)
				{
					flushOffsetSlotRange(rangeStartSlot, lastSlot, canvasDelta);
					rangeStartSlot = -1;
					lastSlot = -2;
				}
				markElementDirty(element, FastUIDirtyFlags.Transform);
				continue;
			}
			++fastElementCount;
			vertexCount += mMeshRenderer.getGeometryVertexCount(slot);
			if (rangeStartSlot < 0)
			{
				rangeStartSlot = slot;
				lastSlot = slot;
				continue;
			}
			if (slot == lastSlot + 1)
			{
				lastSlot = slot;
				continue;
			}
			flushOffsetSlotRange(rangeStartSlot, lastSlot, canvasDelta);
			rangeStartSlot = slot;
			lastSlot = slot;
		}
		if (rangeStartSlot >= 0)
		{
			flushOffsetSlotRange(rangeStartSlot, lastSlot, canvasDelta);
		}
		return vertexCount;
	}
	protected void flushOffsetSlotRange(int startSlot, int endSlot, Vector3 canvasDelta)
	{
		int slotCount = endSlot - startSlot + 1;
		if (slotCount <= 0)
		{
			return;
		}
		mMeshRenderer.offsetPositionSlotRange(startSlot, slotCount, canvasDelta);
		mMeshRenderer.markPositionSlotRangeDirty(startSlot, slotCount);
	}
	protected void applyMatrixDelta(int renderStart, int renderCount, Matrix4x4 oldLocalToWorld, Matrix4x4 newLocalToWorld)
	{
		markDynamicBatchSpatialDirty(renderStart, renderCount);
		if (Mathf.Abs(oldLocalToWorld.determinant) <= 0.0000001f)
		{
			markRenderRangeDirty(renderStart, renderCount, FastUIDirtyFlags.Transform);
			return;
		}
		long startTick = System.Diagnostics.Stopwatch.GetTimestamp();
		int fastElementCount;
		using (MATRIX_FAST_PATH_MARKER.Auto())
		{
			Matrix4x4 canvasWorldToLocal = transform.worldToLocalMatrix;
			Matrix4x4 canvasLocalToWorld = transform.localToWorldMatrix;
			Matrix4x4 deltaMatrix = canvasWorldToLocal * newLocalToWorld * oldLocalToWorld.inverse * canvasLocalToWorld;
			mPendingMatrixFastPathVertexCount += transformRenderRange(renderStart, renderCount, deltaMatrix, out fastElementCount);
		}
		mPendingMatrixFastPathCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - startTick) * TICK_TO_MS;
		mPendingMatrixFastPathElementCount += fastElementCount;
	}
	protected int transformRenderRange(int renderStart, int renderCount, Matrix4x4 deltaMatrix, out int fastElementCount)
	{
		int renderEnd = Mathf.Min(renderStart + renderCount, mRenderElements.Count);
		int start = Mathf.Max(renderStart, 0);
		int rangeStartSlot = -1;
		int lastSlot = -2;
		int vertexCount = 0;
		fastElementCount = 0;
		for (int i = start; i < renderEnd; ++i)
		{
			FastRawImage element = mRenderElements[i];
			if (element == null || element.getCanvas() != this)
			{
				continue;
			}
			int slot = element.getVertexSlot();
			if (slot < 0)
			{
				continue;
			}
			if (element.hasActiveClip() || element.requiresGeometryRebuildForMatrixTransform())
			{
				if (rangeStartSlot >= 0)
				{
					flushTransformSlotRange(rangeStartSlot, lastSlot, deltaMatrix);
					rangeStartSlot = -1;
					lastSlot = -2;
				}
				markElementDirty(element, FastUIDirtyFlags.Transform);
				continue;
			}
			++fastElementCount;
			vertexCount += mMeshRenderer.getGeometryVertexCount(slot);
			if (rangeStartSlot < 0)
			{
				rangeStartSlot = slot;
				lastSlot = slot;
				continue;
			}
			if (slot == lastSlot + 1)
			{
				lastSlot = slot;
				continue;
			}
			flushTransformSlotRange(rangeStartSlot, lastSlot, deltaMatrix);
			rangeStartSlot = slot;
			lastSlot = slot;
		}
		if (rangeStartSlot >= 0)
		{
			flushTransformSlotRange(rangeStartSlot, lastSlot, deltaMatrix);
		}
		return vertexCount;
	}
	protected void flushTransformSlotRange(int startSlot, int endSlot, Matrix4x4 deltaMatrix)
	{
		int slotCount = endSlot - startSlot + 1;
		if (slotCount <= 0)
		{
			return;
		}
		mMeshRenderer.transformPositionSlotRange(startSlot, slotCount, deltaMatrix);
		mMeshRenderer.markPositionSlotRangeDirty(startSlot, slotCount);
	}
	protected Vector3 convertLocalPositionDeltaToCanvas(Transform root, Vector3 localDelta)
	{
		Transform parent = root.parent;
		if (parent == transform)
		{
			return localDelta;
		}
		if (parent == null)
		{
			return transform.worldToLocalMatrix.MultiplyVector(localDelta);
		}
		Matrix4x4 parentToCanvas = transform.worldToLocalMatrix * parent.localToWorldMatrix;
		return parentToCanvas.MultiplyVector(localDelta);
	}
	// Sibling或Hierarchy变化只移动受影响子树对应的连续RenderBlock，不重建全部RenderOrder。
	protected bool reorderElementSubtree(FastRawImage element, out int affectedStart, out int affectedCount)
	{
		if (element.transform.childCount == 0)
		{
			int oldIndex = element.getRenderOrderIndex();
			if (oldIndex < 0 || oldIndex >= mRenderElements.Count || mRenderElements[oldIndex] != element)
			{
				oldIndex = mRenderElements.IndexOf(element);
			}
			if (oldIndex < 0)
			{
				affectedStart = 0;
				affectedCount = 0;
				return false;
			}
			mRenderElements.RemoveAt(oldIndex);
			int newIndex = findInsertIndex(element.transform);
			mRenderElements.Insert(newIndex, element);
			affectedStart = Mathf.Min(oldIndex, newIndex);
			affectedCount = Mathf.Abs(newIndex - oldIndex) + 1;
			updateRenderOrderIndices(affectedStart, affectedCount);
			return affectedCount > 0;
		}
		ensureTransformRanges();
		int start = element.getCanvasRenderStart();
		int count = element.getCanvasRenderCount();
		if (start < 0 || count <= 0 || start + count > mRenderElements.Count)
		{
			int index = element.getRenderOrderIndex();
			if (index < 0)
			{
				index = mRenderElements.IndexOf(element);
			}
			if (index < 0)
			{
				affectedStart = 0;
				affectedCount = 0;
				return false;
			}
			start = index;
			count = 1;
		}
		return reorderRenderBlock(start, count, element.transform, out affectedStart, out affectedCount);
	}
	protected bool reorderRenderBlock(int start, int count, Transform root, out int affectedStart, out int affectedCount)
	{
		if (count <= 0 || start < 0 || start + count > mRenderElements.Count)
		{
			affectedStart = 0;
			affectedCount = 0;
			return false;
		}
		List<FastRawImage> block = new(count);
		for (int i = 0; i < count; ++i)
		{
			block.Add(mRenderElements[start + i]);
		}
		mRenderElements.RemoveRange(start, count);
		int insertIndex = findInsertIndex(root);
		mRenderElements.InsertRange(insertIndex, block);
		affectedStart = Mathf.Min(start, insertIndex);
		int affectedEnd = Mathf.Max(start + count, insertIndex + count);
		affectedCount = affectedEnd - affectedStart;
		updateRenderOrderIndices(affectedStart, affectedCount);
		return affectedCount > 0;
	}
	protected int prepareRenderSlotForInsert(int desiredIndex, out int affectedStart, out int affectedCount, out bool renderSlotAdded)
	{
		int oldCount = mRenderElements.Count;
		int desired = Mathf.Clamp(desiredIndex, 0, oldCount);
		renderSlotAdded = false;
		if (desired < oldCount && mRenderElements[desired] == null)
		{
			mTombstoneCount = Mathf.Max(0, mTombstoneCount - 1);
			affectedStart = desired;
			affectedCount = 1;
			return desired;
		}
		if (desired > 0 && mRenderElements[desired - 1] == null)
		{
			mTombstoneCount = Mathf.Max(0, mTombstoneCount - 1);
			affectedStart = desired - 1;
			affectedCount = 1;
			return desired - 1;
		}
		int holeIndex = -1;
		for (int i = desired; i < oldCount; ++i)
		{
			if (mRenderElements[i] == null)
			{
				holeIndex = i;
				break;
			}
		}
		if (holeIndex >= 0)
		{
			for (int i = holeIndex; i > desired; --i)
			{
				mRenderElements[i] = mRenderElements[i - 1];
				if (mRenderElements[i] != null)
				{
					mRenderElements[i].setRenderOrderIndex(i);
				}
			}
			mRenderElements[desired] = null;
			mTombstoneCount = Mathf.Max(0, mTombstoneCount - 1);
			affectedStart = desired;
			affectedCount = holeIndex - desired + 1;
			return desired;
		}
		mRenderElements.Add(null);
		renderSlotAdded = true;
		for (int i = oldCount; i > desired; --i)
		{
			mRenderElements[i] = mRenderElements[i - 1];
			if (mRenderElements[i] != null)
			{
				mRenderElements[i].setRenderOrderIndex(i);
			}
		}
		mRenderElements[desired] = null;
		affectedStart = desired;
		affectedCount = oldCount - desired + 1;
		return desired;
	}
	protected void updateRenderOrderIndices(int start, int count)
	{
		int end = Mathf.Min(start + count, mRenderElements.Count);
		for (int i = Mathf.Max(start, 0); i < end; ++i)
		{
			FastRawImage element = mRenderElements[i];
			if (element != null)
			{
				element.setRenderOrderIndex(i);
			}
		}
	}
	// 根据真实Hierarchy顺序查找插入位置，比较逻辑集中在FastUIHierarchyOrderComparer。
	protected int findInsertIndex(Transform target)
	{
		int count = mRenderElements.Count;
		if (target == null || count == 0)
		{
			return count;
		}
		int lastIndex = count - 1;
		while (lastIndex >= 0 && mRenderElements[lastIndex] == null)
		{
			--lastIndex;
		}
		if (lastIndex < 0)
		{
			return 0;
		}
		FastRawImage lastElement = mRenderElements[lastIndex];
		if (mHierarchyComparer.compare(target, lastElement.transform) > 0)
		{
			return lastIndex + 1;
		}
		int firstIndex = 0;
		while (firstIndex < count && mRenderElements[firstIndex] == null)
		{
			++firstIndex;
		}
		if (firstIndex >= count)
		{
			return 0;
		}
		FastRawImage firstElement = mRenderElements[firstIndex];
		if (mHierarchyComparer.compare(target, firstElement.transform) <= 0)
		{
			return firstIndex;
		}
		for (int i = firstIndex + 1; i <= lastIndex; ++i)
		{
			FastRawImage other = mRenderElements[i];
			if (other == null)
			{
				continue;
			}
			if (mHierarchyComparer.compare(target, other.transform) <= 0)
			{
				return i;
			}
		}
		return lastIndex + 1;
	}
	protected void addIndexDirtyRange(int start, int count)
	{
		FastUIRangeUtility.addRange(mIndexDirtyRanges, start, count, mRenderElements.Count);
	}
	protected void addBatchDirtyRange(int start, int count)
	{
		FastUIRangeUtility.addRange(mBatchDirtyRanges, start, count, mRenderElements.Count);
	}
	protected int buildMergedRenderRanges(FastUIRangeDataECSList source)
	{
		mMergedRenderRanges.Clear();
		int count = source.Count;
		if (count == 0)
		{
			return 0;
		}
		var sourceStarts = source.getStartColumn();
		var sourceEnds = source.getEndColumn();
		for (int i = 0; i < count; ++i)
		{
			mMergedRenderRanges.Add(new FastUIRangeData(sourceStarts[i], sourceEnds[i]));
		}
		if (count > 1)
		{
			mMergedRenderRanges.SortFast();
		}
		var starts = mMergedRenderRanges.getStartColumn();
		var ends = mMergedRenderRanges.getEndColumn();
		int writeIndex = 0;
		for (int readIndex = 1; readIndex < count; ++readIndex)
		{
			if (starts[readIndex] <= ends[writeIndex])
			{
				if (ends[readIndex] > ends[writeIndex])
				{
					ends[writeIndex] = ends[readIndex];
				}
				continue;
			}
			++writeIndex;
			starts[writeIndex] = starts[readIndex];
			ends[writeIndex] = ends[readIndex];
		}
		int mergedCount = writeIndex + 1;
		if (mMergedRenderRanges.Count > mergedCount)
		{
			mMergedRenderRanges.RemoveRange(mergedCount, mMergedRenderRanges.Count - mergedCount);
		}
		return mergedCount;
	}
	protected void markDynamicBatchSpatialDirty(int renderStart, int renderCount)
	{
		if (mDynamicBatchMaxInterval <= 0 || renderCount <= 0)
		{
			return;
		}
		int start = Mathf.Max(renderStart, 0);
		int end = Mathf.Min(renderStart + renderCount, mRenderElements.Count);
		if (end <= start)
		{
			return;
		}
		mDynamicBatchSpatialDirty = true;
		FastUIRangeUtility.addRange(mDynamicBatchSpatialDirtyRanges, start, end - start, mRenderElements.Count);
	}
	protected bool tryGetTransformRange(Transform root, out int renderStart, out int renderCount)
	{
		++mPendingTransformRangeLookupCount;
		ensureTransformRanges();
		return mTransformRanges.tryGetRange(root, out renderStart, out renderCount);
	}
	protected void ensureTransformRanges()
	{
		ensureECSCollections();
		if (!mTransformRanges.isDirty())
		{
			return;
		}
		long startTick = System.Diagnostics.Stopwatch.GetTimestamp();
		using (REBUILD_TRANSFORM_RANGE_MARKER.Auto())
		{
			mTransformRanges.rebuild(mRenderElements, this, transform);
		}
		mPendingTransformRangeRebuildCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - startTick) * TICK_TO_MS;
		mPendingTransformRangeNodeCount = mTransformRanges.getCount();
	}
	public int getTransformNodeCount()
	{
		ensureTransformRanges();
		return mTransformRanges.getCount();
	}
	public int getHiddenRootCount()
	{
		ensureECSCollections();
		return mVisibility.getHiddenRootCount();
	}
	public int getHiddenRangeCount()
	{
		ensureECSCollections();
		return mVisibility.getHiddenRangeCount();
	}
	public bool getVisible(Transform root)
	{
		ensureECSCollections();
		return mVisibility.getVisible(root, this);
	}
	public void setVisible(Transform root, bool visible)
	{
		ensureECSCollections();
		mVisibility.setVisible(root, visible, this, transform);
	}
	public void removeVisibilityRoot(Transform root)
	{
		ensureECSCollections();
		mVisibility.removeRoot(root);
	}
	public void clearVisibility()
	{
		ensureECSCollections();
		mVisibility.clear();
	}
	protected void markVisibilityStructureChanged()
	{
		mVisibility?.markStructureChanged();
	}
	protected bool rebuildVisibilityRanges(ref FastUIFrameStats stats)
	{
		ensureTransformRanges();
		return mVisibility.rebuild(this, transform, mRenderElements, mTransformRanges, mIndexDirtyRanges, mVisibilityIndexThreshold, ref stats);
	}
	public int getClipRootCount()
	{
		ensureECSCollections();
		return mClipSystem.getClipRootCount();
	}
	public int getClippedElementCount()
	{
		ensureECSCollections();
		return mClipSystem.getClippedElementCount();
	}
	public void registerClipRect(FastClipRect clip)
	{
		if (mDestroying || clip == null)
		{
			return;
		}
		ensureECSCollections();
		mClipSystem.register(clip);
	}
	public void unregisterClipRect(FastClipRect clip)
	{
		if (mDestroying || clip == null)
		{
			return;
		}
		ensureECSCollections();
		mClipSystem.unregister(clip);
	}
	public void notifyClipRectChanged(FastClipRect clip)
	{
		if (mDestroying || clip == null || clip.getCanvas() != this || !clip.isActiveAndEnabled)
		{
			return;
		}
		ensureECSCollections();
		ensureTransformRanges();
		if (!mTransformRanges.tryGetRange(clip.getRectTransform(), out int renderStart, out int renderCount) || renderCount <= 0)
		{
			return;
		}
		markDynamicBatchSpatialDirty(renderStart, renderCount);
		markRenderRangeDirty(renderStart, renderCount, FastUIDirtyFlags.Geometry);
	}
	protected void refreshFrameClipStructure(ref FastUIFrameStats stats)
	{
		if (mClipSystem == null || !mClipSystem.isStructureDirty())
		{
			return;
		}
		long startTick = System.Diagnostics.Stopwatch.GetTimestamp();
		int scanCount;
		using (CLIP_STRUCTURE_MARKER.Auto())
		{
			scanCount = mClipSystem.refreshStructure(mRenderElements, this);
		}
		stats.mClipStructureCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - startTick) * TICK_TO_MS;
		++stats.mClipStructureRefreshCount;
		stats.mClipStructureScanCount += scanCount;
	}
	public void setVisibilityIndexThreshold(int count)
	{
		count = Mathf.Max(count, 0);
		if (mVisibilityIndexThreshold == count)
		{
			return;
		}
		mVisibilityIndexThreshold = count;
		mVisibility?.markStructureChanged();
	}
	public void markStructureDirty()
	{
		mFullDrawStructureDirty = true;
		mTransformRanges?.markDirty();
		mVisibility?.markStructureChanged();
		mClipSystem?.markStructureDirty();
		mDynamicBatchSpatialDirty = true;
		if (mDynamicBatchSpatialDirtyRanges != null)
		{
			mDynamicBatchSpatialDirtyRanges.Clear();
		}
	}
	// ECS容器延迟初始化，避免MonoBehaviour字段初始化阶段创建依赖Unity生命周期的资源。
	protected void ensureECSCollections()
	{
		if (mECSCollectionsInitialized)
		{
			return;
		}
		try
		{
			mDirtyVertexSlots = new FastUIIntDataECSList(256);
			mTransformRanges = new FastUITransformRangeSystem(256);
			mHierarchyComparer = new FastUIHierarchyOrderComparer(transform);
			mIndexDirtyRanges = new FastUIRangeDataECSList(64);
			mBatchDirtyRanges = new FastUIRangeDataECSList(64);
			mDynamicBatchSpatialDirtyRanges = new FastUIRangeDataECSList(64);
			mMergedRenderRanges = new FastUIRangeDataECSList(64);
			mVisibility = new FastUIVisibilitySystem(64);
			mClipSystem = new FastUIClipSystem();
			mECSCollectionsInitialized = true;
			registerDomainUnloadHook();
		}
		catch
		{
			disposeECSCollections();
			throw;
		}
	}
	protected void disposeECSCollections()
	{
		if (mDirtyVertexSlots != null)
		{
			mDirtyVertexSlots.Dispose();
			mDirtyVertexSlots = null;
		}
		if (mTransformRanges != null)
		{
			mTransformRanges.dispose();
			mTransformRanges = null;
		}
		mHierarchyComparer = null;
		if (mIndexDirtyRanges != null)
		{
			mIndexDirtyRanges.Dispose();
			mIndexDirtyRanges = null;
		}
		if (mBatchDirtyRanges != null)
		{
			mBatchDirtyRanges.Dispose();
			mBatchDirtyRanges = null;
		}
		if (mDynamicBatchSpatialDirtyRanges != null)
		{
			mDynamicBatchSpatialDirtyRanges.Dispose();
			mDynamicBatchSpatialDirtyRanges = null;
		}
		if (mMergedRenderRanges != null)
		{
			mMergedRenderRanges.Dispose();
			mMergedRenderRanges = null;
		}
		if (mVisibility != null)
		{
			mVisibility.dispose();
			mVisibility = null;
		}
		if (mClipSystem != null)
		{
			mClipSystem.clear();
			mClipSystem = null;
		}
		mECSCollectionsInitialized = false;
	}
	protected void OnDestroy()
	{
		mDestroying = true;
		mHierarchySuspended = false;
		mHierarchyResumePending = false;
		unregisterDomainUnloadHook();
		for (int i = 0; i < mRenderElements.Count; ++i)
		{
			FastRawImage element = mRenderElements[i];
			if (element != null && element.getCanvas() == this)
			{
				element.setVertexSlot(-1);
				element.setRenderOrderIndex(-1);
				element.setCanvasRenderRange(-1, 1);
				element.clearVertexDirtyState();
			}
		}
		mRenderElements.Clear();
		disposeECSCollections();
		mVertexSlotElements = Array.Empty<FastRawImage>();
		mFastTextElementCount = 0;
		disposeLeafPositionDeltaECS();
		mPendingLeafPositionDeltaCount = 0;
		if (mMeshRenderer != null)
		{
			mMeshRenderer.destroyRenderer();
		}
		if (mRuntimeDefaultMaterial != null)
		{
			if (Application.isPlaying)
			{
				Destroy(mRuntimeDefaultMaterial);
			}
			else
			{
				DestroyImmediate(mRuntimeDefaultMaterial);
			}
			mRuntimeDefaultMaterial = null;
		}
		if (mRenderRoot != null)
		{
			GameObject rootObject = mRenderRoot.gameObject;
			mRenderRoot = null;
			if (Application.isPlaying)
			{
				Destroy(rootObject);
			}
			else
			{
				DestroyImmediate(rootObject);
			}
		}
		mMeshRenderer = null;
		mInitialized = false;
	}
	// Canvas初始化只执行一次，同时创建内部RenderRoot、Renderer和各独立状态System。
	protected void ensureInit()
	{
		ensureECSCollections();
		if (mInitialized)
		{
			return;
		}
		GameObject rootObject = new("FastUIRenderRoot");
		rootObject.hideFlags = HideFlags.HideAndDontSave;
		rootObject.layer = gameObject.layer;
		mRenderRoot = rootObject.transform;
		mRenderRoot.SetParent(transform, false);
		mRenderRoot.localPosition = Vector3.zero;
		mRenderRoot.localRotation = Quaternion.identity;
		mRenderRoot.localScale = Vector3.one;
		mMeshRenderer = rootObject.AddComponent<FastUIMeshRenderer>();
		mMeshRenderer.init(this);
		mMeshRenderer.setDynamicBatchMaxInterval(Mathf.Max(mDynamicBatchMaxInterval, 0));
		if (mDefaultMaterial == null)
		{
			Shader shader = Shader.Find("Sprites/Default");
			if (shader != null)
			{
				mRuntimeDefaultMaterial = new Material(shader)
				{
					name = "FastUI_Default_Runtime",
					hideFlags = HideFlags.HideAndDontSave,
				};
			}
			else
			{
				Debug.LogError("FastCanvas找不到Unity内置Shader:Sprites/Default");
			}
		}

		mInitialized = true;
		refreshRendererSetting();
	}
}
