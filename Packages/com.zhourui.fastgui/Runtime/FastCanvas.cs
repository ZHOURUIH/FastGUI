using EasyECS;
using System;
using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif
// FastUI的顶层Canvas调度器。
// 负责接收元素Dirty通知、维护Logical RenderOrder，并按固定阶段驱动Visibility、SOA DrawOrder、Batch和Mesh上传。
// 具体子职责通过独立System组合持有，Canvas本身保留一帧更新的核心编排。

[ExecuteAlways]
[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform))]
[DefaultExecutionOrder(32000)]
public class FastCanvas : MonoBehaviour
{
	protected sealed class BulkPositionSlotPlan
	{
		public readonly FastUIRangeData_ECSList mSlotRanges = new(64);
		public readonly FastUIRangeData_ECSList mComplementSlotRanges = new(16);
		public int mRenderStart;
		public int mRenderCount;
		public int mElementCount;
		public int mVertexCount;
		public int mComplementVertexCount;
		public void reset(int renderStart, int renderCount)
		{
			mSlotRanges.Clear();
			mComplementSlotRanges.Clear();
			mRenderStart = renderStart;
			mRenderCount = renderCount;
			mElementCount = 0;
			mVertexCount = 0;
			mComplementVertexCount = 0;
		}
		public void dispose()
		{
			mSlotRanges.Dispose();
			mComplementSlotRanges.Dispose();
		}
	}
	// Canvas主循环Profiler。各子阶段继续使用独立Marker，便于区分Dirty消费、Position FastPath和Range重建。
	protected static readonly ProfilerMarker LATE_UPDATE_MARKER = new("FastUI.Canvas.LateUpdate");
	protected static readonly ProfilerMarker BUILD_VERTICES_MARKER = new("FastUI.Canvas.BuildDirtyVertexStreams");
	protected static readonly ProfilerMarker POSITION_FAST_PATH_MARKER = new("FastUI.Canvas.PositionFastPath");
	protected static readonly ProfilerMarker POSITION_BATCH_MARKER = new("FastUI.Canvas.TransformPositionBatch");
	protected static readonly ProfilerMarker BUILD_LEAF_POSITION_DELTA_QUEUE_MARKER = new("FastUI.Canvas.BuildLeafPositionDeltaQueue");
	protected static readonly ProfilerMarker MATRIX_FAST_PATH_MARKER = new("FastUI.Canvas.MatrixFastPath");
	protected static readonly ProfilerMarker REBUILD_TRANSFORM_RANGE_MARKER = new("FastUI.Canvas.RebuildTransformRanges");
	protected static readonly ProfilerMarker HIERARCHY_RESUME_MARKER = new("FastUI.Canvas.HierarchyResume");
	protected static readonly ProfilerMarker CLIP_STRUCTURE_MARKER = new("FastUI.Canvas.ClipStructure");
	protected static readonly ProfilerMarker DEFERRED_STRUCTURE_FLUSH_MARKER = new("FastUI.Canvas.DeferredStructureFlush");
	protected static readonly double TICK_TO_MS = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
	protected const int BULK_POSITION_SLOT_CACHE_MIN_RENDER_COUNT = 16;
	protected const int VERTEX_DIRTY_FLAGS_MASK = 0xFF;
	protected const int VERTEX_DIRTY_QUEUED_BIT = 1 << 8;
	protected const int TEXT_DIRTY_QUEUED_BIT = 1 << 9;
	protected const int TEXT_BATCH_PREPARED_BIT = 1 << 0;
	protected const int TEXT_BATCH_INDEX_COUNT_CHANGED_BIT = 1 << 1;
	protected const int TEXT_BATCH_VERTEX_RANGE_CHANGED_BIT = 1 << 2;
	protected const int TEXT_BATCH_INDEX_CAPACITY_CHANGED_BIT = 1 << 3;
	protected const int TEXT_BATCH_INDEX_CHANGE_MASK = TEXT_BATCH_INDEX_COUNT_CHANGED_BIT | TEXT_BATCH_VERTEX_RANGE_CHANGED_BIT | TEXT_BATCH_INDEX_CAPACITY_CHANGED_BIT;
	protected const int DELTA_TRANSFORM_DIRECT = 0;
	protected const int DELTA_TRANSFORM_MATRIX = 1;
	// 可序列化的运行参数。这里的阈值只决定路径选择，不改变FastUI的数据结构语义。
	[SerializeField] protected Material mDefaultMaterial;
	[SerializeField] protected string mSortingLayerName = "Default";
	[SerializeField] protected int mSortingOrder;
	[SerializeField] protected int mVisibilityIndexThreshold = 16;
	[SerializeField] protected int mPositionDeltaPackedQueueMinCount = 768;
	[SerializeField] protected int mSimpleTextCanvasBatchMinCount = 16;
	[SerializeField] protected bool mBulkPositionDirtyEnvelopeEnabled = true;
	[SerializeField] protected bool mBulkPositionSlotCacheEnabled = true;
	// 大型子树纯平移时，如果受影响顶点远多于补集顶点，直接移动内部RenderRoot并只反向补偿少量未移动节点。
	// 业务仍然只修改正常RectTransform；该优化完全由Canvas根据TransformRange自动选择。
	// 默认关闭是为了保持任意自定义Shader的Mesh Object-Space坐标语义；确认材质不依赖该语义后可按Canvas开启。
	[SerializeField] protected bool mRenderOriginShiftEnabled = false;
	[SerializeField] protected int mRenderOriginShiftMinSavedVertexCount = 4096;
	// 高频整窗口显隐优先使用setVisible(bool)，避免GameObject.SetActive触发整棵UI的MonoBehaviour生命周期回调。
	[SerializeField] protected bool mRenderVisible = true;
	// RenderOrder主序列。删除元素使用Tombstone保持Slot稳定，避免大范围移动后续元素。
	protected readonly FastUIRenderRegistry mRenderRegistry = new();
	protected readonly List<FastUIRenderElement> mDeferredHierarchyElements = new(256);
	protected Int_ECSList mDirtyVertexSlots;
	// 只记录本帧真正发生Geometry/Transform Dirty的FastText Slot。
	// Text Batch直接消费这个ECS，避免再次扫描全部Dirty Element。
	protected Int_ECSList mDirtyTextVertexSlots;
	// managed对象只负责语义入口和几何重建，不进入Burst/ECS纯数据热结构。
		// Dirty/Delta/Color/UV以及LocalDelta->CanvasDelta变换缓存按稳定VertexSlot驻留EasyECS。
	protected FastUIVertexSlotRuntimeData_ECSList mVertexSlotRuntimeECS;
	protected readonly FastUIGeometryBuilder mGeometryBuilder = new();
	protected FastUITextBatchWorkData_ECSList mSimpleTextBatchWorkECS;
	// 跨帧Persistent Glyph缓存。FastText Layout直接写入此ECS，Canvas Batch只引用Range。
	protected FastUITextSimpleGlyphData_ECSList mPersistentTextGlyphECS;
	protected FastUIPositionDeltaData_ECSList mLeafPositionDeltaECS;
	protected FastUITransformPositionBatchData_ECSList mTransformPositionBatchECS;
	protected int mTransformPositionBatchDepth;
	protected int mPendingTransformPositionBatchInputCount;
	protected int mPendingTransformPositionBatchMergedCount;
	protected int mPendingTransformPositionBatchRangeCount;
	protected int mPendingTransformPositionBatchElementCount;
	protected double mPendingTransformPositionBatchCPUTimeMS;
	protected int mPendingPersistentTextGlyphCacheReuseCount;
	protected int mPendingPersistentTextGlyphCacheGrowCount;
	protected bool mInitialStoragePrewarmDone;
	protected int mLeafPositionDeltaStorageCount;
	protected int mPendingLeafPositionDeltaCount;
	protected FastUIRangeData_ECSList mIndexDirtyRanges;
	protected FastUIRangeData_ECSList mBatchDirtyRanges;
	// Batch通知保持Logical RenderIndex；真正提交前统一转换为当前DrawOrder区间，并与SOA Dirty Lane合并。
	protected FastUIRangeData_ECSList mBatchDrawDirtyRanges;
	protected FastUIRangeData_ECSList mMergedRenderRanges;
	protected readonly Dictionary<Transform, BulkPositionSlotPlan> mBulkPositionSlotPlans = new();
	// 从Canvas中拆出的独立状态职责。每个System只拥有自己的数据，Canvas负责一帧执行顺序。
	protected FastUITransformRangeSystem mTransformRanges;
	protected FastUIHierarchyOrderComparer mHierarchyComparer;
	protected FastUIVisibilitySystem mVisibility;
	protected FastUIClipSystem mClipSystem;
	protected FastUISOARenderSystem mSOARenderSystem;
	protected Transform mRenderRoot;
	// Mesh CPU顶点始终存储在RenderRoot局部空间。RenderRoot发生自动Origin Shift后，
	// 新重建的Geometry会减去该偏移，保证GPU最终位置仍然等价于Canvas空间语义。
	protected Vector3 mRenderOriginOffset;
	protected FastUIMeshRenderer mMeshRenderer;
	protected Material mRuntimeDefaultMaterial;
	protected FastUIFrameStats mLastFrameStats;
	protected int mPendingTransformNotifyCallCount;
	protected int mPendingFastPositionNotifyCallCount;
	protected int mPendingDirtySlotQueueAppendCount;
	protected int mPendingDirtySlotDuplicateSkipCount;
	protected int mPendingPositionDeltaDuplicateFastCount;
	protected int mPendingPositionDeltaSuppressedByFullDirtyCount;
	protected int mPendingGeometryDirtyDuplicateSkipCount;
	protected int mPendingTransformRangeLookupCount;
	protected int mPendingTransformRangeAffectedElementCount;
	protected int mPendingPositionFastPathElementCount;
	protected int mPendingPositionFastPathVertexCount;
	protected int mPendingBulkPositionSlotCacheHitCount;
	protected int mPendingBulkPositionSlotCacheMissCount;
	protected int mPendingBulkPositionSlotCacheRangeCount;
	protected int mPendingRenderOriginShiftCount;
	protected int mPendingRenderOriginShiftAffectedVertexCount;
	protected int mPendingRenderOriginShiftCompensationVertexCount;
	protected int mPendingRenderOriginShiftSavedVertexCount;
	protected int mPendingMatrixFastPathElementCount;
	protected int mPendingMatrixFastPathVertexCount;
	protected int mPendingRenderStateActivePatchCount;
	protected int mPendingRenderStateVisiblePatchCount;
	protected int mPendingRenderStateCullPatchCount;
	protected double mPendingPositionFastPathCPUTimeMS;
	protected double mPendingMatrixFastPathCPUTimeMS;
	protected double mPendingTransformRangeRebuildCPUTimeMS;
	protected int mPendingTransformRangeNodeCount;
	protected int mActiveRenderElementCount;
	protected int mLiveRenderElementCount;
	protected int mTombstoneCount;
	protected int mTMPVertexLayoutElementCount;
	// CloneData批量克隆期间仍然逐元素立即注册，保证Awake/OnEnable之后VertexSlot立刻有效；
	// 但容量只预留一次、TMP布局只按真实Text计数、Structure Dirty只在整批结束时提交一次。
	protected int mCloneRegistrationBatchDepth;
	protected bool mCloneRegistrationStructureDirty;
	// Register/Unregister/Hierarchy变化默认只记录源状态，真正的派生结构统一在帧末Flush。
	// 普通业务无需显式Begin/End；显式Scope只用于“跨多帧构建大窗口”时阻止中途Flush。
	protected int mDeferredStructureScopeDepth;
	protected bool mDeferredStructureDirty;
	protected bool mDeferredStructureTransformAllDirty;
	protected bool mFlushingDeferredStructure;
	protected int mPendingDeferredStructureRegisterCount;
	protected int mPendingDeferredStructureUnregisterCount;
	protected int mPendingDeferredStructureMutationSkipCount;
	protected int mInitialRegisterFastPathCount;
	protected int mInitialDeltaTransformSyncDeferredCount;
	protected int mInitialMaskHierarchyRefreshDeferredCount;
	protected double mLastDeferredStructureFlushCPUTimeMS;
	protected int mLastDeferredStructureFlushElementCount;
	protected double mLastDeferredHierarchyCollectCPUTimeMS;
	protected double mLastDeferredRenderOrderCPUTimeMS;
	protected double mLastDeferredRuntimeSyncCPUTimeMS;
	protected double mLastDeferredTransformRangeCPUTimeMS;
	protected double mLastDeferredTransformDirtyCPUTimeMS;
	// 仅Geometry真正改变Index Capacity时才允许DrawOrder逐元素比较Prefix容量。
	protected bool mIndexCapacityDirty;
	protected bool mFullDrawStructureDirty = true;
	protected bool mHierarchySuspended;
	protected bool mHierarchyResumePending;
	protected bool mInitialized;
	protected bool mECSCollectionsInitialized;
	protected bool mDestroying;
	protected int mInitialHierarchyStorageReserveCount;
	protected int mInitialHierarchyTextReserveCount;
	protected double mInitialHierarchyStorageReserveCPUTimeMS;
#if UNITY_EDITOR
	protected bool mDomainUnloadHookRegistered;
	protected bool mEditorGPUBufferValidationPending;
	protected bool mEditorPreviewRefreshQueued;
	protected bool mEditorPreviewRefreshing;
	protected bool mEditorSceneViewHookRegistered;
#endif
	protected void Awake()
	{
		// Prefab/场景已有Hierarchy在Canvas Awake时已经存在；动态空Canvas则不要为了预热额外扫描。
		bool hasExistingHierarchy = transform.childCount > 0;
		ensureInit();
		if (hasExistingHierarchy)
		{
			prewarmExistingHierarchyRegistrationStorage();
		}
	}
	protected void OnEnable()
	{
		ensureInit();
		mRenderRoot.gameObject.SetActive(true);
		mMeshRenderer.setRenderVisible(mRenderVisible);
#if UNITY_EDITOR
		mEditorGPUBufferValidationPending = true;
		if (!Application.isPlaying)
		{
			registerEditorSceneViewHook();
			queueEditorPreviewRefresh();
		}
#endif
		if (mHierarchySuspended)
		{
			mHierarchySuspended = false;
			mHierarchyResumePending = true;
		}
	}
	protected void OnDisable()
	{
#if UNITY_EDITOR
		unregisterEditorSceneViewHook();
		mMeshRenderer?.restoreDefaultCullingBounds();
#endif
		if (!mDestroying && !gameObject.activeInHierarchy)
		{
			mHierarchySuspended = true;
		}
		if (mRenderRoot != null)
		{
			mRenderRoot.gameObject.SetActive(false);
		}
	}
#if UNITY_EDITOR
	protected void OnValidate()
	{
		if (!Application.isPlaying)
		{
			queueEditorPreviewRefresh();
		}
	}
	protected void OnTransformChildrenChanged()
	{
		if (!Application.isPlaying && !mEditorPreviewRefreshing)
		{
			queueEditorPreviewRefresh();
		}
	}
	protected void registerEditorSceneViewHook()
	{
		if (Application.isPlaying || mEditorSceneViewHookRegistered)
		{
			return;
		}
		SceneView.duringSceneGui += onEditorSceneViewGUI;
		mEditorSceneViewHookRegistered = true;
	}
	protected void unregisterEditorSceneViewHook()
	{
		if (!mEditorSceneViewHookRegistered)
		{
			return;
		}
		SceneView.duringSceneGui -= onEditorSceneViewGUI;
		mEditorSceneViewHookRegistered = false;
	}
	protected void onEditorSceneViewGUI(SceneView sceneView)
	{
		if (Application.isPlaying || mDestroying || !isActiveAndEnabled || sceneView == null || sceneView.camera == null)
		{
			return;
		}
		ensureInit();
		mMeshRenderer?.updateEditorPreviewCullingBounds(sceneView.camera);
	}
	protected void queueEditorPreviewRefresh()
	{
		if (Application.isPlaying || mDestroying || mEditorPreviewRefreshQueued)
		{
			return;
		}
		mEditorPreviewRefreshQueued = true;
		EditorApplication.delayCall += refreshEditorPreviewDelayed;
	}
	protected void refreshEditorPreviewDelayed()
	{
		mEditorPreviewRefreshQueued = false;
		if (this == null || Application.isPlaying || mDestroying || !isActiveAndEnabled || mEditorPreviewRefreshing)
		{
			return;
		}
		mEditorPreviewRefreshing = true;
		try
		{
			ensureInit();
			refreshDescendantBindings();
			scheduleDeferredStructure(true);
			runFrameUpdate();
			SceneView sceneView = SceneView.lastActiveSceneView;
			if (sceneView != null && sceneView.camera != null)
			{
				mMeshRenderer?.updateEditorPreviewCullingBounds(sceneView.camera);
			}
			SceneView.RepaintAll();
		}
		finally
		{
			mEditorPreviewRefreshing = false;
		}
	}
#endif
	// 每帧只做流程编排：消费Dirty -> 同步Buffer容量 -> Visibility -> DrawStructure -> 上传/统计收尾。
	// 子系统内部不反向驱动Canvas，避免职责之间形成隐式循环。
	protected void LateUpdate()
	{
		runFrameUpdate();
	}
	// 立即执行与LateUpdate完全相同的完整FastCanvas流水线。
	// 主要用于Prefab加载、同步创建窗口、编辑器工具等需要“现在就得到最终可渲染状态”的场景。
	// 普通业务仍然什么都不用调用，默认由本帧LateUpdate统一Flush。
	public FastUIFrameStats flushFrameNow()
	{
		ensureInit();
		runFrameUpdate();
		return mLastFrameStats;
	}
	protected void runFrameUpdate()
	{
		using (LATE_UPDATE_MARKER.Auto())
		{
			long startTick = System.Diagnostics.Stopwatch.GetTimestamp();
			// CloneUtility批量Instantiate期间如果业务主动flushFrameNow，先提交当前已创建Graphic，保证本次Flush看到完整Registry状态。
			FastUICloneUtility.flushPendingRegistration(this);
			FastUIFrameStats stats = createFrameStats();
			resetPendingStats();
			if (!mRenderVisible)
			{
				stats.mCanvasVisibilitySkipCount = 1;
				stats.mBatchCount = mMeshRenderer.getBatchCount();
				stats.mSubMeshCapacity = mMeshRenderer.getSubMeshCapacity();
				stats.mCPUTimeMS = (System.Diagnostics.Stopwatch.GetTimestamp() - startTick) * TICK_TO_MS;
				mLastFrameStats = stats;
				return;
			}
			flushDeferredStructure(ref stats);
			syncHierarchyResume(ref stats);
			refreshFrameClipStructure(ref stats);
			prewarmInitialStorage(ref stats);
			long stageStart = System.Diagnostics.Stopwatch.GetTimestamp();
			processDirtyElements(ref stats);
			stats.mDirtyProcessStageCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - stageStart) * TICK_TO_MS;
			bool clipWindowChanged = refreshFrameClipCull();
#if UNITY_EDITOR
			if (mEditorGPUBufferValidationPending)
			{
				mEditorGPUBufferValidationPending = false;
				if (mMeshRenderer.validateEditorGPUBufferState())
				{
					mFullDrawStructureDirty = true;
				}
			}
#endif
			stageStart = System.Diagnostics.Stopwatch.GetTimestamp();
			mMeshRenderer.syncVertexBufferCapacity(ref stats);
			stats.mVertexCapacityStageCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - stageStart) * TICK_TO_MS;
			stageStart = System.Diagnostics.Stopwatch.GetTimestamp();
			bool visibilityDrawChanged = refreshFrameVisibility(ref stats);
			stats.mVisibilityStageCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - stageStart) * TICK_TO_MS;
			stageStart = System.Diagnostics.Stopwatch.GetTimestamp();
			refreshFrameDrawStructure(visibilityDrawChanged, clipWindowChanged, ref stats);
			stats.mDrawStructureStageCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - stageStart) * TICK_TO_MS;
			finalizeFrameStats(startTick, ref stats);
		}
	}
	// 首次Flush时一次性Reserve最终大概率会使用的ECS Storage，避免首帧边写边触发多轮EasyECS扩容/拷贝。
	// 这里只按每个RenderElement最低4顶点预热，复杂Text/自定义Geometry仍可按原路径继续增长，不改变几何语义。
	protected void prewarmInitialStorage(ref FastUIFrameStats stats)
	{
		if (mInitialStoragePrewarmDone || mMeshRenderer == null || mRenderRegistry == null || mRenderRegistry.Count <= 0)
		{
			return;
		}
		mInitialStoragePrewarmDone = true;
		long start = System.Diagnostics.Stopwatch.GetTimestamp();
		int renderCount = mRenderRegistry.Count;
		int minimumVertexCount = (int)Math.Min((long)renderCount * 4L, 1L << 30);
		stats.mInitialVertexStorageCapacity = mMeshRenderer.prewarmInitialCPUVertexStorage(minimumVertexCount);
		if (mPersistentTextGlyphECS != null && mDirtyTextVertexSlots != null && mDirtyTextVertexSlots.Count > 0)
		{
			int textCount = mDirtyTextVertexSlots.Count;
			int minimumGlyphCapacity = (int)Math.Min((long)textCount * 4L, 1L << 30);
			if (mPersistentTextGlyphECS.Capacity < minimumGlyphCapacity)
			{
				mPersistentTextGlyphECS.EnsureCapacity(minimumGlyphCapacity);
			}
			stats.mInitialPersistentGlyphReserveCapacity = mPersistentTextGlyphECS.Capacity;
			if (mSimpleTextBatchWorkECS != null && mSimpleTextBatchWorkECS.Capacity < textCount)
			{
				mSimpleTextBatchWorkECS.EnsureCapacity(textCount);
			}
			stats.mInitialTextBatchWorkReserveCapacity = mSimpleTextBatchWorkECS != null ? mSimpleTextBatchWorkECS.Capacity : 0;
		}
		stats.mInitialStoragePrewarmCPUTimeMS = (System.Diagnostics.Stopwatch.GetTimestamp() - start) * TICK_TO_MS;
	}
	public void setDefaultMaterial(Material material)
	{
		ensureECSCollections();
		if (mDefaultMaterial == material)
		{
			return;
		}
		mDefaultMaterial = material;
		// DefaultMaterial是全Canvas派生BatchKey。Mutation阶段只改源状态，帧末Full DrawStructure统一读取最终值。
		mFullDrawStructureDirty = true;
	}
	public Material getDefaultMaterial()
	{
		ensureInit();
		return mDefaultMaterial != null ? mDefaultMaterial : mRuntimeDefaultMaterial;
	}
	// 默认Register本身已经是Deferred。这个Scope只在跨多帧创建大型窗口时使用，
	// 防止每个创建帧都提前Flush一次完整Hierarchy。
	public void beginDeferredStructureScope(int expectedAdditionalElements = 0)
	{
		ensureInit();
		if (mDeferredStructureScopeDepth++ > 0)
		{
			return;
		}
		if (expectedAdditionalElements <= 0)
		{
			return;
		}
		List<FastUIRenderElement> elements = mRenderRegistry.getElements();
		int required = elements.Count + expectedAdditionalElements;
		if (elements.Capacity < required)
		{
			elements.Capacity = Mathf.NextPowerOfTwo(Mathf.Max(required, 4));
		}
	}
	public void endDeferredStructureScope()
	{
		if (mDeferredStructureScopeDepth <= 0)
		{
			return;
		}
		--mDeferredStructureScopeDepth;
	}
	// 仅提供给确实需要“本帧中途立即读取最终RenderOrder/Range”的特殊工具。
	// 正常业务不要调用；FastCanvas会在LateUpdate统一Flush。
	public void flushDeferredChangesNow()
	{
		if (mDeferredStructureScopeDepth > 0 || !mDeferredStructureDirty)
		{
			return;
		}
		FastUIFrameStats stats = default;
		flushDeferredStructure(ref stats);
	}
	public bool hasDeferredStructureChanges() { return mDeferredStructureDirty; }
	public double getLastDeferredStructureFlushCPUTimeMS() { return mLastDeferredStructureFlushCPUTimeMS; }
	public int getLastDeferredStructureFlushElementCount() { return mLastDeferredStructureFlushElementCount; }
	public int getInitialRegisterFastPathCount() { return mInitialRegisterFastPathCount; }
	public int getInitialDeltaTransformSyncDeferredCount() { return mInitialDeltaTransformSyncDeferredCount; }
	public int getInitialMaskHierarchyRefreshDeferredCount() { return mInitialMaskHierarchyRefreshDeferredCount; }
	public int getInitialHierarchyStorageReserveCount() { return mInitialHierarchyStorageReserveCount; }
	public int getInitialHierarchyTextReserveCount() { return mInitialHierarchyTextReserveCount; }
	public double getInitialHierarchyStorageReserveCPUTimeMS() { return mInitialHierarchyStorageReserveCPUTimeMS; }
	public double getLastDeferredHierarchyCollectCPUTimeMS() { return mLastDeferredHierarchyCollectCPUTimeMS; }
	public double getLastDeferredRenderOrderCPUTimeMS() { return mLastDeferredRenderOrderCPUTimeMS; }
	public double getLastDeferredRuntimeSyncCPUTimeMS() { return mLastDeferredRuntimeSyncCPUTimeMS; }
	public double getLastDeferredTransformRangeCPUTimeMS() { return mLastDeferredTransformRangeCPUTimeMS; }
	public double getLastDeferredTransformDirtyCPUTimeMS() { return mLastDeferredTransformDirtyCPUTimeMS; }
	// 已有Prefab/场景Hierarchy可以在任何Graphic注册前知道大致最终规模。这里只Reserve Capacity，不增加Count、不注册元素，
	// 因此不会把创建工作隐藏到别的阶段，也不会改变动态AddComponent路径。
	protected void prewarmExistingHierarchyRegistrationStorage()
	{
		long startTick = System.Diagnostics.Stopwatch.GetTimestamp();
		// Unity把一个Transform根及全部后代保存在同一Hierarchy数据结构中，hierarchyCount可直接给出当前规模。
		// 复用首帧DeferredStructure本来就会使用的List，并一次性预留容量，避免Awake额外new临时List和多次List扩容。
		if (transform.root == transform)
		{
			int hierarchyCount = transform.hierarchyCount;
			if (mDeferredHierarchyElements.Capacity < hierarchyCount)
			{
				mDeferredHierarchyElements.Capacity = hierarchyCount;
			}
		}
		mDeferredHierarchyElements.Clear();
		GetComponentsInChildren(true, mDeferredHierarchyElements);
		int graphicCount = mDeferredHierarchyElements.Count;
		if (graphicCount <= 0)
		{
			mDeferredHierarchyElements.Clear();
			mInitialHierarchyStorageReserveCPUTimeMS = (System.Diagnostics.Stopwatch.GetTimestamp() - startTick) * TICK_TO_MS;
			return;
		}
		int textCount = 0;
		for (int i = 0; i < graphicCount; ++i)
		{
			if (mDeferredHierarchyElements[i] is FastText)
			{
				++textCount;
			}
		}
		mRenderRegistry.ensureCapacity(graphicCount);
		mVertexSlotRuntimeECS.EnsureCapacity(graphicCount);
		mDirtyVertexSlots.EnsureCapacity(graphicCount);
		mMeshRenderer.prewarmInitialVertexSlotStorage(graphicCount);
		if (textCount > 0)
		{
			mDirtyTextVertexSlots.EnsureCapacity(textCount);
			mSimpleTextBatchWorkECS.EnsureCapacity(textCount);
		}
		mInitialHierarchyStorageReserveCount = graphicCount;
		mInitialHierarchyTextReserveCount = textCount;
		// 不让Reserve阶段长期持有额外组件引用；Capacity保留给后续DeferredStructure首次收集直接复用。
		mDeferredHierarchyElements.Clear();
		mInitialHierarchyStorageReserveCPUTimeMS = (System.Diagnostics.Stopwatch.GetTimestamp() - startTick) * TICK_TO_MS;
	}
	protected void scheduleDeferredStructure(bool transformAllDirty)
	{
		mDeferredStructureDirty = true;
		mDeferredStructureTransformAllDirty |= transformAllDirty;
		mFullDrawStructureDirty = true;
		markTransformRangesDirty();
	}
	protected bool shouldSkipDerivedMutationForDeferredStructure()
	{
		if (!mDeferredStructureDirty || mFlushingDeferredStructure)
		{
			return false;
		}
		++mPendingDeferredStructureMutationSkipCount;
		return true;
	}
	protected int compareDeferredRenderElementOrder(FastUIRenderElement first, FastUIRenderElement second)
	{
		if (first == second)
		{
			return 0;
		}
		if (first == null)
		{
			return 1;
		}
		if (second == null)
		{
			return -1;
		}
		return mHierarchyComparer.compare(first.transform, second.transform);
	}
	protected void flushDeferredStructure(ref FastUIFrameStats stats)
	{
		if (!mDeferredStructureDirty || mDeferredStructureScopeDepth > 0 || mFlushingDeferredStructure)
		{
			return;
		}
		long totalStartTick = System.Diagnostics.Stopwatch.GetTimestamp();
		double hierarchyCollectMS = 0.0;
		double renderOrderMS = 0.0;
		double runtimeSyncMS = 0.0;
		double transformRangeMS = 0.0;
		double transformDirtyMS = 0.0;
		using (DEFERRED_STRUCTURE_FLUSH_MARKER.Auto())
		{
			mFlushingDeferredStructure = true;
			try
			{
				long stageStart = System.Diagnostics.Stopwatch.GetTimestamp();
				mDeferredHierarchyElements.Clear();
				GetComponentsInChildren<FastUIRenderElement>(true, mDeferredHierarchyElements);
				List<FastUIRenderElement> elements = mRenderRegistry.getElements();
				elements.Clear();
				FastUIVirtualRawImageGroup lastVirtualOrderOwner = null;
				for (int i = 0; i < mDeferredHierarchyElements.Count; ++i)
				{
					FastUIRenderElement element = mDeferredHierarchyElements[i];
					if (element == null || element.getCanvas() != this || element.getVertexSlot() < 0)
					{
						continue;
					}
					FastUIVirtualRawImageGroup virtualOrderOwner = element.getVirtualizedOrderOwner();
					if (virtualOrderOwner != null)
					{
						// GetComponentsInChildren会把挂在父节点上的VirtualGroup提前返回。
						// 同一虚拟化实例的所有RenderElement在DFS结果中仍然连续，因此第一次遇到该OrderOwner时
						// 直接按Bake前保存的顺序整段写入，后续原始收集项跳过即可，避免全Canvas排序。
						if (virtualOrderOwner == lastVirtualOrderOwner)
						{
							continue;
						}
						lastVirtualOrderOwner = virtualOrderOwner;
						int orderedCount = virtualOrderOwner.getOrderedRenderElementCount();
						for (int orderedIndex = 0; orderedIndex < orderedCount; ++orderedIndex)
						{
							FastUIRenderElement orderedElement = virtualOrderOwner.getOrderedRenderElement(orderedIndex);
							if (orderedElement != null && orderedElement.getCanvas() == this && orderedElement.getVertexSlot() >= 0)
							{
								elements.Add(orderedElement);
							}
						}
						continue;
					}
					lastVirtualOrderOwner = null;
					elements.Add(element);
				}
				mTombstoneCount = 0;
				mLiveRenderElementCount = elements.Count;
				hierarchyCollectMS = (System.Diagnostics.Stopwatch.GetTimestamp() - stageStart) * TICK_TO_MS;

				stageStart = System.Diagnostics.Stopwatch.GetTimestamp();
				int count = elements.Count;
				updateRenderOrderIndices(0, count);
				for (int i = 0; i < count; ++i)
				{
					FastUIRenderElement element = elements[i];
					element?.setCanvasRenderRange(i, 1);
				}
				renderOrderMS = (System.Diagnostics.Stopwatch.GetTimestamp() - stageStart) * TICK_TO_MS;

				stageStart = System.Diagnostics.Stopwatch.GetTimestamp();
				int activeCount = 0;
				if (mDeferredStructureTransformAllDirty)
				{
					Matrix4x4 canvasWorldToLocal = transform.worldToLocalMatrix;
					for (int i = 0; i < count; ++i)
					{
						FastUIRenderElement element = elements[i];
						if (element == null)
						{
							continue;
						}
						element.refreshTransformCacheFromHierarchyChange();
						int slot = element.getVertexSlot();
						if (slot >= 0)
						{
							syncVertexSlotRuntimeMetadata(slot, element);
							syncVertexSlotDeltaTransform(slot, element, canvasWorldToLocal);
						}
						if (element.isRenderActive())
						{
							++activeCount;
						}
					}
				}
				else
				{
					for (int i = 0; i < count; ++i)
					{
						FastUIRenderElement element = elements[i];
						if (element != null && element.isRenderActive())
						{
							++activeCount;
						}
					}
				}
				mActiveRenderElementCount = activeCount;
				runtimeSyncMS = (System.Diagnostics.Stopwatch.GetTimestamp() - stageStart) * TICK_TO_MS;

				mIndexDirtyRanges.Clear();
				mBatchDirtyRanges.Clear();
				mBatchDrawDirtyRanges.Clear();
				mDeferredStructureDirty = false;

				stageStart = System.Diagnostics.Stopwatch.GetTimestamp();
				markTransformRangesDirty();
				ensureTransformRanges();
				transformRangeMS = (System.Diagnostics.Stopwatch.GetTimestamp() - stageStart) * TICK_TO_MS;

				stageStart = System.Diagnostics.Stopwatch.GetTimestamp();
				if (mDeferredStructureTransformAllDirty)
				{
					for (int i = 0; i < count; ++i)
					{
						FastUIRenderElement element = elements[i];
						if (element != null)
						{
							markElementDirty(element, FastUIDirtyFlags.Transform);
						}
					}
				}
				transformDirtyMS = (System.Diagnostics.Stopwatch.GetTimestamp() - stageStart) * TICK_TO_MS;
				mDeferredStructureTransformAllDirty = false;

				mVisibility?.markStructureChanged();
				mClipSystem?.markStructureDirty();
				mFullDrawStructureDirty = true;
				mIndexCapacityDirty = false;
				stats.mDeferredStructureFlushCount += 1;
				stats.mDeferredStructureFlushElementCount += count;
				stats.mDeferredStructureRegisterCount += mPendingDeferredStructureRegisterCount;
				stats.mDeferredStructureUnregisterCount += mPendingDeferredStructureUnregisterCount;
				stats.mDeferredStructureMutationSkipCount += mPendingDeferredStructureMutationSkipCount;
				mPendingDeferredStructureRegisterCount = 0;
				mPendingDeferredStructureUnregisterCount = 0;
				mPendingDeferredStructureMutationSkipCount = 0;
			}
			finally
			{
				mFlushingDeferredStructure = false;
			}
		}
		double elapsedMS = (System.Diagnostics.Stopwatch.GetTimestamp() - totalStartTick) * TICK_TO_MS;
		stats.mDeferredStructureFlushCPUTimeMS += elapsedMS;
		stats.mDeferredHierarchyCollectCPUTimeMS += hierarchyCollectMS;
		stats.mDeferredRenderOrderCPUTimeMS += renderOrderMS;
		stats.mDeferredRuntimeSyncCPUTimeMS += runtimeSyncMS;
		stats.mDeferredTransformRangeCPUTimeMS += transformRangeMS;
		stats.mDeferredTransformDirtyCPUTimeMS += transformDirtyMS;
		mLastDeferredStructureFlushCPUTimeMS = elapsedMS;
		mLastDeferredStructureFlushElementCount = mRenderRegistry.Count;
		mLastDeferredHierarchyCollectCPUTimeMS = hierarchyCollectMS;
		mLastDeferredRenderOrderCPUTimeMS = renderOrderMS;
		mLastDeferredRuntimeSyncCPUTimeMS = runtimeSyncMS;
		mLastDeferredTransformRangeCPUTimeMS = transformRangeMS;
		mLastDeferredTransformDirtyCPUTimeMS = transformDirtyMS;
	}

	// 整个FastCanvas的高性能显隐。只控制FastGUI渲染提交，不改变GameObject.activeSelf。
	// 隐藏期间Dirty继续累积；恢复显示后在同一LateUpdate阶段统一消费。
	public bool getVisible() { return mRenderVisible; }
	public void setVisible(bool visible)
	{
		ensureInit();
		if (mRenderVisible == visible)
		{
			return;
		}
		mRenderVisible = visible;
		mMeshRenderer.setRenderVisible(visible && isActiveAndEnabled);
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
	public string getSortingLayer() { return mSortingLayerName; }
	public int getSortingOrder() { return mSortingOrder; }
	public int getRenderElementCount() { return mLiveRenderElementCount; }
	public int getTextElementCount() { return mTMPVertexLayoutElementCount; }
	public int getRenderOrderSlotCount() { return mRenderRegistry.Count; }
	public int getTombstoneCount() { return mTombstoneCount; }
	public string getTransformNodeBackendName() { return FastUITransformNode_ECSList.BackendName; }
	public string getTransformNodeBackendReason() { return FastUITransformNode_ECSList.BackendReason; }
	public bool isTransformNodeUnsafeBackend() { return FastUITransformNode_ECSList.IsUnsafeBackend; }
	public int getBatchCount() { return mMeshRenderer != null ? mMeshRenderer.getBatchCount() : 0; }
	public FastUIFrameStats getLastFrameStats() { return mLastFrameStats; }
	public int getVisibilityIndexThreshold() { return mVisibilityIndexThreshold; }
	public FastUIMeshRenderer getMeshRenderer()
	{
		ensureInit();
		return mMeshRenderer;
	}
	public bool getCompactIndexMode()
	{
		ensureInit();
		return mMeshRenderer.getCompactIndexMode();
	}
	public void setCompactIndexMode(bool compact)
	{
		ensureInit();
		if (!mMeshRenderer.setCompactIndexMode(compact))
		{
			return;
		}
		// Compact/Stable切换属于低频结构切换。除Index Prefix外，同时恢复TMP Geometry/UV和Texture绑定，
		// 避免实验模式结束后留下与Stable结构不一致的文字渲染状态。
		mClipSystem?.markCullAllDirty();
		forceTMPTextRenderRefresh();
	}
	// 强制恢复Canvas中所有TMP文字的最终GPU输入状态。
	// 该接口只用于低频结构切换、Benchmark结束恢复等Correctness路径，不进入正常帧热点。
	public void forceTMPTextRenderRefresh()
	{
		ensureInit();
		if (mTMPVertexLayoutElementCount > 0)
		{
			mMeshRenderer.setTMPVertexLayoutEnabled(true);
		}
		mMeshRenderer.forceBatchTextureRebind();
		for (int i = 0; i < mRenderRegistry.Count; ++i)
		{
			FastUIRenderElement element = mRenderRegistry[i];
			if (element == null || !mRenderRegistry.requiresTMPVertexLayout(element))
			{
				continue;
			}
			markElementDirty(element, FastUIDirtyFlags.Geometry | FastUIDirtyFlags.UV);
		}
		mFullDrawStructureDirty = true;
	}
	public void setPositionDeltaPackedQueueMinCount(int count) { mPositionDeltaPackedQueueMinCount = Mathf.Max(count, 1); }
	public int getPositionDeltaPackedQueueMinCount() { return Mathf.Max(mPositionDeltaPackedQueueMinCount, 1); }
	public void setRenderOriginShiftEnabled(bool enabled) { mRenderOriginShiftEnabled = enabled; }
	public bool getRenderOriginShiftEnabled() { return mRenderOriginShiftEnabled; }
	public void setRenderOriginShiftMinSavedVertexCount(int count) { mRenderOriginShiftMinSavedVertexCount = Mathf.Max(count, 1); }
	public int getRenderOriginShiftMinSavedVertexCount() { return Mathf.Max(mRenderOriginShiftMinSavedVertexCount, 1); }
	public Vector3 getRenderOriginOffset() { return mRenderOriginOffset; }
	public void setBulkPositionDirtyEnvelopeEnabled(bool enabled) { mBulkPositionDirtyEnvelopeEnabled = enabled; }
	public bool isBulkPositionDirtyEnvelopeEnabled() { return mBulkPositionDirtyEnvelopeEnabled; }
	public void setBulkPositionSlotCacheEnabled(bool enabled)
	{
		if (mBulkPositionSlotCacheEnabled == enabled)
		{
			return;
		}
		mBulkPositionSlotCacheEnabled = enabled;
		clearBulkPositionSlotPlans();
	}
	public bool isBulkPositionSlotCacheEnabled() { return mBulkPositionSlotCacheEnabled; }
	public void setDirtyUploadMode(FastUIDirtyUploadMode mode) { ensureInit(); mMeshRenderer.setDirtyUploadMode(mode); }
	public FastUIDirtyUploadMode getDirtyUploadMode() { ensureInit(); return mMeshRenderer.getDirtyUploadMode(); }
	public void setUploadCallPenaltyBytes(int bytes) { ensureInit(); mMeshRenderer.setUploadCallPenaltyBytes(bytes); }
	public int getUploadCallPenaltyBytes() { ensureInit(); return mMeshRenderer.getUploadCallPenaltyBytes(); }
	public int getSOAGroupCount() { return mSOARenderSystem != null ? mSOARenderSystem.getGroupCount() : 0; }
	public int getSOAConvertedGroupCount() { return mSOARenderSystem != null ? mSOARenderSystem.getConvertedGroupCount() : 0; }
	public int getSOARootGroupCount() { return mSOARenderSystem != null ? mSOARenderSystem.getRootGroupCount() : 0; }
	public int getSOANestedGroupCount() { return mSOARenderSystem != null ? mSOARenderSystem.getNestedGroupCount() : 0; }
	public int getSOAMaxNestedDepth() { return mSOARenderSystem != null ? mSOARenderSystem.getMaxNestedDepth() : 0; }
	public int getSOAInvalidGroupCount() { return mSOARenderSystem != null ? mSOARenderSystem.getInvalidGroupCount() : 0; }
	public int getSOAAdjacentMergeClusterCount() { return mSOARenderSystem != null ? mSOARenderSystem.getAdjacentMergeClusterCount() : 0; }
	public int getSOAAdjacentMergedGroupCount() { return mSOARenderSystem != null ? mSOARenderSystem.getAdjacentMergedGroupCount() : 0; }
	public int getSOARecordCount() { return mSOARenderSystem != null ? mSOARenderSystem.getRecordCount() : 0; }
	public int getSOALaneCount() { return mSOARenderSystem != null ? mSOARenderSystem.getLaneCount() : 0; }
	public int getSOAProjectedElementCount() { return mSOARenderSystem != null ? mSOARenderSystem.getProjectedElementCount() : 0; }
	public int getSOABatchKeyGroupCount() { return mSOARenderSystem != null ? mSOARenderSystem.getBatchKeyGroupCount() : 0; }
	public int getSOALaneIndexForRenderIndex(int renderIndex)
	{
		return mSOARenderSystem != null ? mSOARenderSystem.getLaneIndexForRenderIndex(renderIndex) : -1;
	}
	public bool isSOADrawOrderActive() { return mSOARenderSystem != null && mSOARenderSystem.isDrawOrderReordered(); }
	public bool isRenderBoundaryRoot(Transform root) { return root != null && root == transform; }
	public void copyRenderSettingsFrom(FastCanvas source, int sortingOrderOffset = 0)
	{
		if (source == null || source == this)
		{
			return;
		}
		setDefaultMaterial(source.mDefaultMaterial);
		setSortingLayer(source.getSortingLayer());
		setSortingOrder(source.getSortingOrder() + sortingOrderOffset);
	}
	// Canvas层级发生变化后重新绑定后代RenderElement，保证元素仍然归属于正确的RenderBoundary。
	public void refreshDescendantBindings()
	{
		ensureInit();
		FastUIRenderElement[] elements = GetComponentsInChildren<FastUIRenderElement>(true);
		List<FastCanvas> previousCanvases = new();
		for (int i = 0; i < elements.Length; ++i)
		{
			FastUIRenderElement element = elements[i];
			if (element == null)
			{
				continue;
			}
			FastCanvas previous = element.getCanvas();
			if (previous != null && previous != this && !previousCanvases.Contains(previous))
			{
				previousCanvases.Add(previous);
			}
			element.refreshCanvas();
		}
		FastUIVisibility[] visibilityList = GetComponentsInChildren<FastUIVisibility>(true);
		for (int i = 0; i < visibilityList.Length; ++i)
		{
			if (visibilityList[i] != null)
			{
				visibilityList[i].refreshCanvas();
			}
		}
		FastRectMask2D[] clipList = GetComponentsInChildren<FastRectMask2D>(true);
		for (int i = 0; i < clipList.Length; ++i)
		{
			if (clipList[i] != null)
			{
				clipList[i].refreshCanvas();
			}
		}
		FastSOARenderGroup[] soaGroups = GetComponentsInChildren<FastSOARenderGroup>(true);
		for (int i = 0; i < soaGroups.Length; ++i)
		{
			soaGroups[i]?.refreshCanvas();
		}
		for (int i = 0; i < previousCanvases.Count; ++i)
		{
			previousCanvases[i].compactRenderOrderTombstones();
		}
	}
	// Tombstone达到条件后才压缩RenderOrder，避免频繁删除导致后续元素整体移动。
	public void compactRenderOrderTombstones()
	{
		if (mTombstoneCount <= 0 || mRenderRegistry.Count == 0)
		{
			return;
		}
		int writeIndex = 0;
		for (int readIndex = 0; readIndex < mRenderRegistry.Count; ++readIndex)
		{
			FastUIRenderElement element = mRenderRegistry[readIndex];
			if (element == null)
			{
				continue;
			}
			if (writeIndex != readIndex)
			{
				mRenderRegistry[writeIndex] = element;
			}
			++writeIndex;
		}
		if (writeIndex < mRenderRegistry.Count)
		{
			mRenderRegistry.RemoveRange(writeIndex, mRenderRegistry.Count - writeIndex);
		}
		mTombstoneCount = 0;
		updateRenderOrderIndices(0, mRenderRegistry.Count);
		markTransformRangesDirty();
		mFullDrawStructureDirty = true;
		mIndexDirtyRanges.Clear();
		mBatchDirtyRanges.Clear();
		markVisibilityStructureChanged();
		mClipSystem?.markStructureDirty();
	}
	protected void ensureVertexSlotRuntimeCapacity(int requiredCount)
	{
		if (requiredCount <= 0)
		{
			return;
		}
		mRenderRegistry.ensureVertexSlotCapacity(requiredCount);
		while (mVertexSlotRuntimeECS.Count < requiredCount)
		{
			mVertexSlotRuntimeECS.Add(default);
		}
	}
	protected void ensurePersistentTextGlyphStorageCount(int required)
	{
		if (mPersistentTextGlyphECS == null || required <= mPersistentTextGlyphECS.Count)
		{
			return;
		}
		if (mPersistentTextGlyphECS.Capacity < required)
		{
			mPersistentTextGlyphECS.EnsureCapacity(required);
		}
		while (mPersistentTextGlyphECS.Count < required)
		{
			mPersistentTextGlyphECS.Add(default);
		}
	}
	public bool tryAcquirePersistentTextGlyphRange(FastText element, int required,
		out FastUITextSimpleGlyphData_ECSList glyphData, out int glyphStart)
	{
		glyphData = null;
		glyphStart = 0;
		if (element == null || element.getCanvas() != this || mPersistentTextGlyphECS == null)
		{
			return false;
		}
		int slot = element.getVertexSlot();
		if (slot < 0 || slot >= mVertexSlotRuntimeECS.Count)
		{
			return false;
		}
		int safeRequired = Mathf.Max(required, 1);
		var startColumn = mVertexSlotRuntimeECS.getPersistentTextGlyphStartColumn();
		var capacityColumn = mVertexSlotRuntimeECS.getPersistentTextGlyphCapacityColumn();
		int capacity = capacityColumn[slot];
		if (capacity < safeRequired)
		{
			int newCapacity = Mathf.NextPowerOfTwo(Mathf.Max(safeRequired, 4));
			glyphStart = mPersistentTextGlyphECS.Count;
			ensurePersistentTextGlyphStorageCount(glyphStart + newCapacity);
			startColumn[slot] = glyphStart;
			capacityColumn[slot] = newCapacity;
			++mPendingPersistentTextGlyphCacheGrowCount;
		}
		else
		{
			glyphStart = startColumn[slot];
			++mPendingPersistentTextGlyphCacheReuseCount;
		}
		glyphData = mPersistentTextGlyphECS;
		return true;
	}
	public void setPersistentTextGlyphCount(FastText element, int glyphCount)
	{
		if (element == null || element.getCanvas() != this)
		{
			return;
		}
		int slot = element.getVertexSlot();
		if (slot < 0 || slot >= mVertexSlotRuntimeECS.Count)
		{
			return;
		}
		mVertexSlotRuntimeECS.getPersistentTextGlyphCountColumn()[slot] = Mathf.Max(glyphCount, 0);
	}
	public int getPersistentTextGlyphCapacity(FastText element)
	{
		if (element == null || element.getCanvas() != this)
		{
			return 0;
		}
		int slot = element.getVertexSlot();
		if (slot < 0 || slot >= mVertexSlotRuntimeECS.Count)
		{
			return 0;
		}
		return Mathf.Max(mVertexSlotRuntimeECS.getPersistentTextGlyphCapacityColumn()[slot], 0);
	}
	public bool tryGetPersistentTextGlyphRange(FastText element, out FastUITextSimpleGlyphData_ECSList glyphData,
		out int glyphStart, out int glyphCount)
	{
		glyphData = null;
		glyphStart = 0;
		glyphCount = 0;
		if (element == null || element.getCanvas() != this || mPersistentTextGlyphECS == null)
		{
			return false;
		}
		int slot = element.getVertexSlot();
		if (slot < 0 || slot >= mVertexSlotRuntimeECS.Count)
		{
			return false;
		}
		int capacity = mVertexSlotRuntimeECS.getPersistentTextGlyphCapacityColumn()[slot];
		if (capacity <= 0)
		{
			return false;
		}
		glyphStart = mVertexSlotRuntimeECS.getPersistentTextGlyphStartColumn()[slot];
		glyphCount = mVertexSlotRuntimeECS.getPersistentTextGlyphCountColumn()[slot];
		glyphData = mPersistentTextGlyphECS;
		return true;
	}
	public void syncTextLayoutRuntimeMetadata(FastText element)
	{
		if (element == null || element.getCanvas() != this)
		{
			return;
		}
		int slot = element.getVertexSlot();
		if (slot < 0 || slot >= mVertexSlotRuntimeECS.Count)
		{
			return;
		}
		int richColor = element.geometryControlsVertexColor() ? 1 : 0;
		mVertexSlotRuntimeECS.getRequiresGeometryRebuildForColorColumn()[slot] = richColor;
		mVertexSlotRuntimeECS.getGeometryControlsVertexColorColumn()[slot] = richColor;
	}
	protected void syncVertexSlotRuntimeMetadata(int slot, FastUIRenderElement element)
	{
		if (slot < 0 || slot >= mVertexSlotRuntimeECS.Count || element == null)
		{
			return;
		}
		mVertexSlotRuntimeECS.getRequiresGeometryRebuildForColorColumn()[slot] = element.requiresGeometryRebuildForColor() ? 1 : 0;
		mVertexSlotRuntimeECS.getGeometryControlsVertexColorColumn()[slot] = element.geometryControlsVertexColor() ? 1 : 0;
	}
	protected void syncVertexSlotDeltaTransform(int slot, FastUIRenderElement element, Matrix4x4 canvasWorldToLocal)
	{
		if (slot < 0 || slot >= mVertexSlotRuntimeECS.Count || element == null)
		{
			return;
		}
		Transform parent = element.getRectTransform().parent;
		var modeColumn = mVertexSlotRuntimeECS.getDeltaTransformModeColumn();
		var row0Column = mVertexSlotRuntimeECS.getDeltaRow0Column();
		var row1Column = mVertexSlotRuntimeECS.getDeltaRow1Column();
		var row2Column = mVertexSlotRuntimeECS.getDeltaRow2Column();
		if (parent == transform || (parent != null && parent.parent == transform && parent.localRotation == Quaternion.identity && parent.localScale == Vector3.one))
		{
			modeColumn[slot] = DELTA_TRANSFORM_DIRECT;
			row0Column[slot] = Vector3.right;
			row1Column[slot] = Vector3.up;
			row2Column[slot] = Vector3.forward;
			return;
		}
		Matrix4x4 parentToCanvas = parent == null ? canvasWorldToLocal : canvasWorldToLocal * parent.localToWorldMatrix;
		modeColumn[slot] = DELTA_TRANSFORM_MATRIX;
		row0Column[slot] = new Vector3(parentToCanvas.m00, parentToCanvas.m01, parentToCanvas.m02);
		row1Column[slot] = new Vector3(parentToCanvas.m10, parentToCanvas.m11, parentToCanvas.m12);
		row2Column[slot] = new Vector3(parentToCanvas.m20, parentToCanvas.m21, parentToCanvas.m22);
	}
	protected static Vector3 transformLocalDeltaFromECS(int mode, Vector3 row0, Vector3 row1, Vector3 row2, Vector3 localDelta)
	{
		if (mode == DELTA_TRANSFORM_DIRECT)
		{
			return localDelta;
		}
		return new Vector3(row0.x * localDelta.x + row0.y * localDelta.y + row0.z * localDelta.z, row1.x * localDelta.x + row1.y * localDelta.y + row1.z * localDelta.z, row2.x * localDelta.x + row2.y * localDelta.y + row2.z * localDelta.z);
	}
	public void markBatchStructureDirty()
	{
		mFullDrawStructureDirty = true;
	}
	public void notifyHierarchyChanged()
	{
		scheduleDeferredStructure(true);
	}
	protected void resetPendingStats()
	{
		mPendingTransformNotifyCallCount = 0;
		mPendingFastPositionNotifyCallCount = 0;
		mPendingDirtySlotQueueAppendCount = 0;
		mPendingDirtySlotDuplicateSkipCount = 0;
		mPendingPositionDeltaDuplicateFastCount = 0;
		mPendingPositionDeltaSuppressedByFullDirtyCount = 0;
		mPendingGeometryDirtyDuplicateSkipCount = 0;
		mPendingTransformRangeLookupCount = 0;
		mPendingTransformRangeAffectedElementCount = 0;
		mPendingTransformPositionBatchInputCount = 0;
		mPendingTransformPositionBatchMergedCount = 0;
		mPendingTransformPositionBatchRangeCount = 0;
		mPendingTransformPositionBatchElementCount = 0;
		mPendingTransformPositionBatchCPUTimeMS = 0.0;
		mPendingPositionFastPathElementCount = 0;
		mPendingPositionFastPathVertexCount = 0;
		mPendingBulkPositionSlotCacheHitCount = 0;
		mPendingBulkPositionSlotCacheMissCount = 0;
		mPendingBulkPositionSlotCacheRangeCount = 0;
		mPendingRenderOriginShiftCount = 0;
		mPendingRenderOriginShiftAffectedVertexCount = 0;
		mPendingRenderOriginShiftCompensationVertexCount = 0;
		mPendingRenderOriginShiftSavedVertexCount = 0;
		mPendingMatrixFastPathElementCount = 0;
		mPendingMatrixFastPathVertexCount = 0;
		mPendingRenderStateActivePatchCount = 0;
		mPendingRenderStateVisiblePatchCount = 0;
		mPendingRenderStateCullPatchCount = 0;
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
			for (int i = 0; i < mRenderRegistry.Count; ++i)
			{
				FastUIRenderElement element = mRenderRegistry[i];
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
					++mPendingRenderStateActivePatchCount;
					mMeshRenderer.patchBatchElementActiveState(i, active);
					addIndexDirtyRange(i, 1);
				}
				if (vertexChanged)
				{
					++vertexChangedCount;
				}
			}
		}
		mActiveRenderElementCount = activeCount;
		if (mClipSystem != null)
		{
			stats.mClipHierarchyResumeCount += mClipSystem.syncHierarchyResume(this, out int clipDirtyCount);
			stats.mClipHierarchyResumeDirtyCount += clipDirtyCount;
		}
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
			mPositionDeltaSuppressedByFullDirtyCount = mPendingPositionDeltaSuppressedByFullDirtyCount,
			mGeometryDirtyDuplicateSkipCount = mPendingGeometryDirtyDuplicateSkipCount,
			mTransformRangeLookupCount = mPendingTransformRangeLookupCount,
			mTransformRangeAffectedElementCount = mPendingTransformRangeAffectedElementCount,
			mTransformPositionBatchInputCount = mPendingTransformPositionBatchInputCount,
			mTransformPositionBatchMergedCount = mPendingTransformPositionBatchMergedCount,
			mTransformPositionBatchRangeCount = mPendingTransformPositionBatchRangeCount,
			mTransformPositionBatchElementCount = mPendingTransformPositionBatchElementCount,
			mTransformPositionBatchCPUTimeMS = mPendingTransformPositionBatchCPUTimeMS,
			mPositionFastPathElementCount = mPendingPositionFastPathElementCount,
			mPositionFastPathVertexCount = mPendingPositionFastPathVertexCount,
			mPositionFastPathCPUTimeMS = mPendingPositionFastPathCPUTimeMS,
			mBulkPositionSlotCacheHitCount = mPendingBulkPositionSlotCacheHitCount,
			mBulkPositionSlotCacheMissCount = mPendingBulkPositionSlotCacheMissCount,
			mBulkPositionSlotCacheRangeCount = mPendingBulkPositionSlotCacheRangeCount,
			mRenderOriginShiftCount = mPendingRenderOriginShiftCount,
			mRenderOriginShiftAffectedVertexCount = mPendingRenderOriginShiftAffectedVertexCount,
			mRenderOriginShiftCompensationVertexCount = mPendingRenderOriginShiftCompensationVertexCount,
			mRenderOriginShiftSavedVertexCount = mPendingRenderOriginShiftSavedVertexCount,
			mMatrixFastPathElementCount = mPendingMatrixFastPathElementCount,
			mMatrixFastPathVertexCount = mPendingMatrixFastPathVertexCount,
			mRenderStateActivePatchCount = mPendingRenderStateActivePatchCount,
			mRenderStateVisiblePatchCount = mPendingRenderStateVisiblePatchCount,
			mRenderStateCullPatchCount = mPendingRenderStateCullPatchCount,
			mMatrixFastPathCPUTimeMS = mPendingMatrixFastPathCPUTimeMS,
			mTransformRangeRebuildCPUTimeMS = mPendingTransformRangeRebuildCPUTimeMS,
			mTransformRangeNodeCount = mPendingTransformRangeNodeCount,
			mRenderElementCount = mLiveRenderElementCount,
			mActiveRenderElementCount = mActiveRenderElementCount,
			mRenderOrderSlotCount = mRenderRegistry.Count,
			mTombstoneCount = mTombstoneCount,
			mHiddenRootCount = mVisibility != null ? mVisibility.getHiddenRootCount() : 0,
			mHiddenRangeCount = mVisibility != null ? mVisibility.getHiddenRangeCount() : 0,
			mClipRootCount = mClipSystem != null ? mClipSystem.getClipRootCount() : 0,
			mClippedElementCount = mClipSystem != null ? mClipSystem.getClippedElementCount() : 0,
			mSOAGroupCount = mSOARenderSystem != null ? mSOARenderSystem.getGroupCount() : 0,
			mSOAConvertedGroupCount = mSOARenderSystem != null ? mSOARenderSystem.getConvertedGroupCount() : 0,
			mSOAInvalidGroupCount = mSOARenderSystem != null ? mSOARenderSystem.getInvalidGroupCount() : 0,
			mSOARecordCount = mSOARenderSystem != null ? mSOARenderSystem.getRecordCount() : 0,
			mSOALaneCount = mSOARenderSystem != null ? mSOARenderSystem.getLaneCount() : 0,
			mSOAProjectedElementCount = mSOARenderSystem != null ? mSOARenderSystem.getProjectedElementCount() : 0,
			mSOABatchKeyGroupCount = mSOARenderSystem != null ? mSOARenderSystem.getBatchKeyGroupCount() : 0,
			mSOADrawOrderReordered = mSOARenderSystem != null && mSOARenderSystem.isDrawOrderReordered(),
		};
	}
	// SOA DrawOrder下Hierarchy HiddenRange不再对应连续DrawRange，因此统一退化为Index Hidden。
	// 这样Visibility仍按Logical RenderOrder维护，DrawOrder只负责RenderIndex->DrawIndex映射。
	protected bool refreshFrameVisibility(ref FastUIFrameStats stats)
	{
		if (mVisibility == null || !mVisibility.isDirty())
		{
			return false;
		}
		if (mVisibility.resolveEmptyDirtyState(ref stats))
		{
			return false;
		}
		bool forceIndexMode = mSOARenderSystem != null && mSOARenderSystem.getGroupCount() > 0;
		bool visibilityDrawChanged = rebuildVisibilityRanges(forceIndexMode, ref stats);
		long applyStart = System.Diagnostics.Stopwatch.GetTimestamp();
		stats.mIndexHiddenFastMapMarkCount += mMeshRenderer.setHiddenRenderRanges(mVisibility.getDrawHiddenRanges(), mVisibility.getIndexHiddenRanges());
		stats.mIndexHiddenFastMapWordWriteCount += mMeshRenderer.getIndexHiddenWordWriteCount();
		stats.mVisibilityStateApplyCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - applyStart) * TICK_TO_MS;
		return visibilityDrawChanged;
	}
	// Full只用于Hierarchy/SOA结构变化。运行期BatchKey变化只处理Dirty Lane，不再把Lane局部重排升级为全量Index/Batch重建。
	protected void refreshFrameDrawStructure(bool visibilityDrawChanged, bool clipWindowChanged, ref FastUIFrameStats stats)
	{
		Material defaultMaterial = getDefaultMaterial();
		if (defaultMaterial == null)
		{
			return;
		}
		if (mFullDrawStructureDirty)
		{
			ensureTransformRanges();
			// 首次可视Flush直接生成最终SOA DrawOrder。
			// Identity DrawOrder会先制造大量Batch，并扩大Unity SubMesh/Material历史提交槽，因此首次可视Flush直接生成最终SOA DrawOrder。
			mMeshRenderer.rebuildBatchElementStates(mRenderRegistry.getElements(), defaultMaterial);
			FastUIBatchElementData_ECSList fullBatchElementStates = mMeshRenderer.getBatchElementStates();
			mSOARenderSystem.buildDrawOrder(mRenderRegistry.getElements(), mTransformRanges, fullBatchElementStates, ref stats);
			mMeshRenderer.rebuildFullDrawStructure(mRenderRegistry.getElements(), defaultMaterial, mSOARenderSystem.getDrawOrder(), ref stats);
			mFullDrawStructureDirty = false;
			mIndexCapacityDirty = false;
			mIndexDirtyRanges.Clear();
			mBatchDirtyRanges.Clear();
			mBatchDrawDirtyRanges.Clear();
			return;
		}
		bool soaLaneDirty = mSOARenderSystem != null && mSOARenderSystem.hasDirtyLanes();
		FastUIBatchElementData_ECSList batchElementStates = mMeshRenderer.getBatchElementStates();
		bool soaOrderChanged = soaLaneDirty && mSOARenderSystem.refreshDirtyLanes(batchElementStates, ref stats);
		// Geometry容量变化必须先按旧DrawOrder修补Prefix；之后Lane只是在同一Draw区间内重排同一组元素，区间总Index容量保持不变。
		bool indexLayoutChanged = patchMergedIndexRanges(ref stats);
		if (soaOrderChanged && !mMeshRenderer.patchDrawOrderRanges(
			mRenderRegistry.getElements(),
			mSOARenderSystem.getDrawOrder(),
			mSOARenderSystem.getChangedLaneDrawRanges(),
			ref stats))
		{
			// 只有Index布局失效等异常情况才回退Full，正常BatchKey变化不再进入这里。
			mMeshRenderer.rebuildFullDrawStructure(mRenderRegistry.getElements(), defaultMaterial, mSOARenderSystem.getDrawOrder(), ref stats);
			mIndexDirtyRanges.Clear();
			mBatchDirtyRanges.Clear();
			mBatchDrawDirtyRanges.Clear();
			return;
		}
		refreshMergedBatchRanges(defaultMaterial, visibilityDrawChanged, indexLayoutChanged, soaLaneDirty, clipWindowChanged, ref stats);
	}
	protected bool patchMergedIndexRanges(ref FastUIFrameStats stats)
	{
		if (mIndexDirtyRanges.Count <= 0)
		{
			return false;
		}
		if (mMeshRenderer.isDrawOrderReordered())
		{
			bool changed = mMeshRenderer.patchIndexRanges(mRenderRegistry.getElements(), mIndexDirtyRanges, mIndexCapacityDirty, ref stats);
			mIndexDirtyRanges.Clear();
			mIndexCapacityDirty = false;
			return changed;
		}
		int rangeCount = buildMergedRenderRanges(mIndexDirtyRanges);
		var rangeStarts = mMergedRenderRanges.getStartColumn();
		var rangeEnds = mMergedRenderRanges.getEndColumn();
		bool indexLayoutChanged = false;
		for (int i = 0; i < rangeCount; ++i)
		{
			indexLayoutChanged |= mMeshRenderer.patchIndexRange(mRenderRegistry.getElements(), rangeStarts[i], rangeEnds[i] - rangeStarts[i], ref stats);
		}
		mIndexDirtyRanges.Clear();
		mIndexCapacityDirty = false;
		return indexLayoutChanged;
	}
	protected void refreshMergedBatchRanges(Material defaultMaterial, bool visibilityDrawChanged, bool indexLayoutChanged, bool soaLaneDirty,
		bool clipWindowChanged, ref FastUIFrameStats stats)
	{
		mMeshRenderer.convertRenderRangesToDrawRanges(mBatchDirtyRanges, mBatchDrawDirtyRanges, mRenderRegistry.Count);
		if (soaLaneDirty)
		{
			FastUIRangeData_ECSList soaRanges = mSOARenderSystem.getDirtyLaneDrawRanges();
			var soaStarts = soaRanges.getStartColumn();
			var soaEnds = soaRanges.getEndColumn();
			for (int i = 0; i < soaRanges.Count; ++i)
			{
				mBatchDrawDirtyRanges.Add(new FastUIRangeData(soaStarts[i], soaEnds[i]));
			}
		}
		FastUIRangeUtility.merge(mBatchDrawDirtyRanges);
		int rangeCount = mBatchDrawDirtyRanges.Count;
		if (rangeCount > 0)
		{
			mMeshRenderer.beginBatchRefresh();
			var rangeStarts = mBatchDrawDirtyRanges.getStartColumn();
			var rangeEnds = mBatchDrawDirtyRanges.getEndColumn();
			for (int i = 0; i < rangeCount; ++i)
			{
				mMeshRenderer.appendBatchRefreshRange(rangeStarts[i], rangeEnds[i] - rangeStarts[i]);
			}
			mMeshRenderer.finishBatchRefresh(mRenderRegistry.getElements(), defaultMaterial, ref stats);
		}
		else if (visibilityDrawChanged)
		{
			mMeshRenderer.refreshVisibility(defaultMaterial, mRenderRegistry.Count, ref stats);
		}
		else if (indexLayoutChanged || clipWindowChanged)
		{
			// V149 Clip窗口只改SubMesh Descriptor边界，不改Index Buffer；因此复用Descriptor Refresh即可。
			mMeshRenderer.refreshIndexLayoutDescriptors(defaultMaterial, mRenderRegistry.Count, ref stats);
		}
		if (indexLayoutChanged && rangeCount > 0 && mMeshRenderer.getCompactIndexMode())
		{
			// Compact模式的实际IndexCount变化会移动后续所有Prefix；即使本帧同时存在局部BatchKey变化，也必须刷新全部SubMesh Index区间。
			mMeshRenderer.refreshIndexLayoutDescriptors(defaultMaterial, mRenderRegistry.Count, ref stats);
		}
		mBatchDirtyRanges.Clear();
		mBatchDrawDirtyRanges.Clear();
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
		stats.mSimpleTextPersistentCacheReuseCount += mPendingPersistentTextGlyphCacheReuseCount;
		stats.mSimpleTextPersistentCacheGrowCount += mPendingPersistentTextGlyphCacheGrowCount;
		stats.mSimpleTextPersistentGlyphStorageCount = mPersistentTextGlyphECS != null ? mPersistentTextGlyphECS.Count : 0;
		mPendingPersistentTextGlyphCacheReuseCount = 0;
		mPendingPersistentTextGlyphCacheGrowCount = 0;
		stats.mCPUTimeMS = (System.Diagnostics.Stopwatch.GetTimestamp() - startTick) * TICK_TO_MS;
		mLastFrameStats = stats;
	}
	protected void queueInitialElementAllVertexDirty(int slot, bool textElement)
	{
		var dirtyStateColumn = mVertexSlotRuntimeECS.getDirtyStateColumn();
		int state = (int)FastUIDirtyFlags.AllVertex | VERTEX_DIRTY_QUEUED_BIT;
		// 初次注册的FastText已经携带最终序列化文本，但不会像运行期setText那样经过markTextElementGeometryDirty。
		// 必须在这里直接加入Text Dirty队列，否则Clone/Prefab首次Flush会绕过Canvas Text Batch，逐Text走GeometryBuilder。
		if (textElement)
		{
			state |= TEXT_DIRTY_QUEUED_BIT;
			mDirtyTextVertexSlots.Add(slot);
		}
		dirtyStateColumn[slot] = state;
		mDirtyVertexSlots.Add(slot);
		++mPendingDirtySlotQueueAppendCount;
	}
	// 初次创建且Canvas存在RectMask时，不需要每个Graphic各自向上扫描Mask层级。
	// ClipSystem首次Structure Refresh已经使用Transform深度缓存一次性计算所有Reader/Writer状态。
	public bool tryDeferInitialGraphicMaskRefresh()
	{
		if (mClipSystem == null || mClipSystem.getClipRootCount() <= 0)
		{
			return false;
		}
		mClipSystem.markStructureDirty();
		++mInitialMaskHierarchyRefreshDeferredCount;
		return true;
	}
	private static int saturatedAdd(int a, int b)
	{
		long value = (long)Mathf.Max(a, 0) + Mathf.Max(b, 0);
		return value >= int.MaxValue ? int.MaxValue : (int)value;
	}
	public double beginCloneRegistrationBatch(int additionalRenderElementCount, int additionalTextCount, int renderElementCapacity = 0, int textCapacity = 0)
	{
		long startTick = System.Diagnostics.Stopwatch.GetTimestamp();
		ensureInit();
		++mCloneRegistrationBatchDepth;
		if (mCloneRegistrationBatchDepth > 1)
		{
			return (System.Diagnostics.Stopwatch.GetTimestamp() - startTick) * TICK_TO_MS;
		}
		int minimumRenderCapacity = saturatedAdd(mRenderRegistry.Count, Mathf.Max(additionalRenderElementCount, 0));
		int targetRenderCapacity = renderElementCapacity < 0 ? -1 : Mathf.Max(renderElementCapacity > 0 ? renderElementCapacity : minimumRenderCapacity, minimumRenderCapacity);
		if (targetRenderCapacity >= 0)
		{
			mRenderRegistry.ensureCapacity(targetRenderCapacity);
			mVertexSlotRuntimeECS.EnsureCapacity(targetRenderCapacity);
			mDirtyVertexSlots.EnsureCapacity(Mathf.Max(mDirtyVertexSlots.Count, targetRenderCapacity));
			mMeshRenderer.prewarmInitialVertexSlotStorage(targetRenderCapacity);
		}
		int minimumTextCapacity = saturatedAdd(mTMPVertexLayoutElementCount, Mathf.Max(additionalTextCount, 0));
		int targetTextCapacity = textCapacity < 0 ? -1 : Mathf.Max(textCapacity > 0 ? textCapacity : minimumTextCapacity, minimumTextCapacity);
		if (targetTextCapacity >= 0 && targetTextCapacity > 0)
		{
			mDirtyTextVertexSlots.EnsureCapacity(Mathf.Max(mDirtyTextVertexSlots.Count, targetTextCapacity));
			mSimpleTextBatchWorkECS.EnsureCapacity(targetTextCapacity);
		}
		// Clone期间Graphic先只绑定Canvas并进入CloneUtility待提交队列，批量Instantiate结束后一次性写入Registry/ECS。
		// 如果业务在某个OnEnable里主动Flush，runFrameUpdate会先提交当前队列，后续Clone继续进入新的批次。
		scheduleDeferredStructure(false);
		return (System.Diagnostics.Stopwatch.GetTimestamp() - startTick) * TICK_TO_MS;
	}
	public void endCloneRegistrationBatch()
	{
		if (mCloneRegistrationBatchDepth <= 0)
		{
			return;
		}
		--mCloneRegistrationBatchDepth;
		if (mCloneRegistrationBatchDepth > 0)
		{
			return;
		}
		if (mCloneRegistrationStructureDirty)
		{
			mCloneRegistrationStructureDirty = false;
			if (!mDeferredStructureDirty)
			{
				scheduleDeferredStructure(false);
			}
		}
		if (mClipSystem != null && mClipSystem.getClipRootCount() > 0)
		{
			mClipSystem.markStructureDirty();
		}
	}
	public void registerClone(FastUIRenderElement element)
	{
		if (element == null || element.getVertexSlot() >= 0)
		{
			return;
		}
		if (mCloneRegistrationBatchDepth <= 0)
		{
			register(element);
			return;
		}
		if (element is FastText)
		{
			if (mTMPVertexLayoutElementCount == 0)
			{
				mMeshRenderer.setTMPVertexLayoutEnabled(true);
			}
			++mTMPVertexLayoutElementCount;
		}
		int slot = mMeshRenderer.allocateVertexSlot();
		element.setVertexSlot(slot);
		ensureVertexSlotRuntimeCapacity(slot + 1);
		var slotDirtyStateColumn = mVertexSlotRuntimeECS.getDirtyStateColumn();
		var slotPendingDeltaColumn = mVertexSlotRuntimeECS.getPendingLocalPositionDeltaColumn();
		var slotColorColumn = mVertexSlotRuntimeECS.getColorColumn();
		var slotUVRectColumn = mVertexSlotRuntimeECS.getUVRectColumn();
		mRenderRegistry.setVertexSlotOwner(slot, element);
		slotDirtyStateColumn[slot] = 0;
		slotPendingDeltaColumn[slot] = Vector3.zero;
		slotColorColumn[slot] = (Color32)element.getColor();
		slotUVRectColumn[slot] = element.tryGetSimpleUVRect(out Rect initialUVRect) ? initialUVRect : default;
		mVertexSlotRuntimeECS.getPersistentTextGlyphCountColumn()[slot] = 0;
		if (element is FastText registeredText)
		{
			registeredText.notifyPersistentGlyphCacheAvailable();
		}
		syncVertexSlotRuntimeMetadata(slot, element);
		++mInitialDeltaTransformSyncDeferredCount;
		int provisionalIndex = mRenderRegistry.Count;
		mRenderRegistry.Add(element);
		element.setRenderOrderIndex(provisionalIndex);
		element.setCanvasRenderRange(provisionalIndex, 1);
		++mLiveRenderElementCount;
		if (element.isRenderActive())
		{
			++mActiveRenderElementCount;
		}
		queueInitialElementAllVertexDirty(slot, element is FastText);
		++mInitialRegisterFastPathCount;
		++mPendingDeferredStructureRegisterCount;
		mCloneRegistrationStructureDirty = true;
		if (!mDeferredStructureDirty)
		{
			scheduleDeferredStructure(false);
		}
	}
	// FastUICloneUtility批量Instantiate专用：两遍处理一次拿齐ECS Column，并把Structure Dirty合并为一次。
	// 第一遍分配稳定VertexSlot并原地压紧有效Graphic；第二遍连续写Registry/ECS，避免每个OnEnable重复Ensure/Column获取/调度。
	public int registerCloneBatch(FastUIRenderElement[] elements, int count)
	{
		if (elements == null || count <= 0)
		{
			return 0;
		}
		ensureInit();
		count = Mathf.Min(count, elements.Length);
		if (mCloneRegistrationBatchDepth <= 0)
		{
			int fallbackCount = 0;
			for (int i = 0; i < count; ++i)
			{
				FastUIRenderElement element = elements[i];
				if (element == null)
				{
					continue;
				}
				element.clearCloneRegistrationPending();
				if (element.getCanvas() != this || element.getVertexSlot() >= 0)
				{
					continue;
				}
				register(element);
				if (element.getVertexSlot() >= 0)
				{
					if (!element.getVisible())
					{
						setVisibilityRootVisible(element.getRectTransform(), false);
					}
					++fallbackCount;
				}
			}
			return fallbackCount;
		}
		int validCount = 0;
		int textCount = 0;
		int maxSlot = -1;
		for (int i = 0; i < count; ++i)
		{
			FastUIRenderElement element = elements[i];
			if (element == null)
			{
				continue;
			}
			element.clearCloneRegistrationPending();
			if (element.getCanvas() != this || element.getVertexSlot() >= 0)
			{
				continue;
			}
			int slot = mMeshRenderer.allocateVertexSlot();
			element.setVertexSlot(slot);
			maxSlot = Mathf.Max(maxSlot, slot);
			if (element is FastText)
			{
				++textCount;
			}
			elements[validCount++] = element;
		}
		if (validCount <= 0)
		{
			return 0;
		}
		ensureVertexSlotRuntimeCapacity(maxSlot + 1);
		mRenderRegistry.ensureCapacity(saturatedAdd(mRenderRegistry.Count, validCount));
		if (textCount > 0)
		{
			if (mTMPVertexLayoutElementCount == 0)
			{
				mMeshRenderer.setTMPVertexLayoutEnabled(true);
			}
			mTMPVertexLayoutElementCount += textCount;
		}
		var slotDirtyStateColumn = mVertexSlotRuntimeECS.getDirtyStateColumn();
		var slotPendingDeltaColumn = mVertexSlotRuntimeECS.getPendingLocalPositionDeltaColumn();
		var slotColorColumn = mVertexSlotRuntimeECS.getColorColumn();
		var slotUVRectColumn = mVertexSlotRuntimeECS.getUVRectColumn();
		var slotPersistentGlyphCountColumn = mVertexSlotRuntimeECS.getPersistentTextGlyphCountColumn();
		var slotRequiresGeometryColorColumn = mVertexSlotRuntimeECS.getRequiresGeometryRebuildForColorColumn();
		var slotGeometryControlsColorColumn = mVertexSlotRuntimeECS.getGeometryControlsVertexColorColumn();
		for (int i = 0; i < validCount; ++i)
		{
			FastUIRenderElement element = elements[i];
			int slot = element.getVertexSlot();
			mRenderRegistry.setVertexSlotOwner(slot, element);
			slotDirtyStateColumn[slot] = 0;
			slotPendingDeltaColumn[slot] = Vector3.zero;
			slotColorColumn[slot] = (Color32)element.getColor();
			slotUVRectColumn[slot] = element.tryGetSimpleUVRect(out Rect initialUVRect) ? initialUVRect : default;
			slotPersistentGlyphCountColumn[slot] = 0;
			slotRequiresGeometryColorColumn[slot] = element.requiresGeometryRebuildForColor() ? 1 : 0;
			slotGeometryControlsColorColumn[slot] = element.geometryControlsVertexColor() ? 1 : 0;
			if (element is FastText registeredText)
			{
				registeredText.notifyPersistentGlyphCacheAvailable();
			}
			++mInitialDeltaTransformSyncDeferredCount;
			int provisionalIndex = mRenderRegistry.Count;
			mRenderRegistry.Add(element);
			element.setRenderOrderIndex(provisionalIndex);
			element.setCanvasRenderRange(provisionalIndex, 1);
			++mLiveRenderElementCount;
			if (element.isRenderActive())
			{
				++mActiveRenderElementCount;
			}
			int initialDirtyState = (int)FastUIDirtyFlags.AllVertex | VERTEX_DIRTY_QUEUED_BIT;
			if (element is FastText)
			{
				initialDirtyState |= TEXT_DIRTY_QUEUED_BIT;
				mDirtyTextVertexSlots.Add(slot);
			}
			slotDirtyStateColumn[slot] = initialDirtyState;
			mDirtyVertexSlots.Add(slot);
			++mPendingDirtySlotQueueAppendCount;
			if (!element.getVisible())
			{
				setVisibilityRootVisible(element.getRectTransform(), false);
			}
		}
		mInitialRegisterFastPathCount += validCount;
		mPendingDeferredStructureRegisterCount += validCount;
		mCloneRegistrationStructureDirty = true;
		if (!mDeferredStructureDirty)
		{
			scheduleDeferredStructure(false);
		}
		return validCount;
	}
	// Register只做必须立即有效的源数据：VertexSlot、Owner、最终组件状态和O(1) Registry Append。
	// Hierarchy/TransformRange/SOA/Batch/Index/Visibility全部延迟到本帧统一Flush。
	public void register(FastUIRenderElement element)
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
		if (mRenderRegistry.requiresTMPVertexLayout(element))
		{
			++mTMPVertexLayoutElementCount;
			mMeshRenderer.setTMPVertexLayoutEnabled(true);
		}
		int slot = mMeshRenderer.allocateVertexSlot();
		element.setVertexSlot(slot);
		ensureVertexSlotRuntimeCapacity(slot + 1);
		var slotDirtyStateColumn = mVertexSlotRuntimeECS.getDirtyStateColumn();
		var slotPendingDeltaColumn = mVertexSlotRuntimeECS.getPendingLocalPositionDeltaColumn();
		var slotColorColumn = mVertexSlotRuntimeECS.getColorColumn();
		var slotUVRectColumn = mVertexSlotRuntimeECS.getUVRectColumn();
		mRenderRegistry.setVertexSlotOwner(slot, element);
		slotDirtyStateColumn[slot] = 0;
		slotPendingDeltaColumn[slot] = Vector3.zero;
		slotColorColumn[slot] = (Color32)element.getColor();
		slotUVRectColumn[slot] = element.tryGetSimpleUVRect(out Rect initialUVRect) ? initialUVRect : default;
		mVertexSlotRuntimeECS.getPersistentTextGlyphCountColumn()[slot] = 0;
		if (element is FastText registeredText)
		{
			registeredText.notifyPersistentGlyphCacheAvailable();
		}
		// ensureInit/registerCanvas已经缓存当前RectTransform并确定DirectChild状态。
		// 初次AllVertex包含Transform，第一次Geometry Rebuild会自然调用syncVertexSlotDeltaTransform，
		// 因此这里不再为每个新元素重复读取localToWorld/worldToLocal矩阵。
		syncVertexSlotRuntimeMetadata(slot, element);
		++mInitialDeltaTransformSyncDeferredCount;
		int provisionalIndex = mRenderRegistry.Count;
		mRenderRegistry.Add(element);
		element.setRenderOrderIndex(provisionalIndex);
		element.setCanvasRenderRange(provisionalIndex, 1);
		++mLiveRenderElementCount;
		if (element.isRenderActive())
		{
			++mActiveRenderElementCount;
		}
		// 上面已经一次性写入Color/UV/Metadata，初次AllVertex直接入队，避免markElementDirty再次做同一批virtual状态读取。
		queueInitialElementAllVertexDirty(slot, element is FastText);
		++mInitialRegisterFastPathCount;
		++mPendingDeferredStructureRegisterCount;
		scheduleDeferredStructure(false);
	}

	// 注销元素优先留下Tombstone，真正压缩由独立策略延后执行。
	public void unregister(FastUIRenderElement element)
	{
		if (mDestroying || element == null)
		{
			return;
		}
		int slot = element.getVertexSlot();
		if (slot < 0)
		{
			return;
		}
		int index = element.getRenderOrderIndex();
		if (index < 0 || index >= mRenderRegistry.Count || mRenderRegistry[index] != element)
		{
			index = mRenderRegistry.IndexOf(element);
		}
		if (element.isRenderActive())
		{
			mActiveRenderElementCount = Mathf.Max(0, mActiveRenderElementCount - 1);
		}
		if (index >= 0)
		{
			mRenderRegistry[index] = null;
			++mTombstoneCount;
		}
		mLiveRenderElementCount = Mathf.Max(0, mLiveRenderElementCount - 1);
		if (slot < mVertexSlotRuntimeECS.Count)
		{
			mRenderRegistry.clearVertexSlotOwner(slot, element);
			mVertexSlotRuntimeECS.getDirtyStateColumn()[slot] = 0;
			mVertexSlotRuntimeECS.getPendingLocalPositionDeltaColumn()[slot] = Vector3.zero;
			mVertexSlotRuntimeECS.getColorColumn()[slot] = default;
			mVertexSlotRuntimeECS.getUVRectColumn()[slot] = default;
			mVertexSlotRuntimeECS.getDeltaTransformModeColumn()[slot] = DELTA_TRANSFORM_DIRECT;
			mVertexSlotRuntimeECS.getDeltaRow0Column()[slot] = Vector3.right;
			mVertexSlotRuntimeECS.getDeltaRow1Column()[slot] = Vector3.up;
			mVertexSlotRuntimeECS.getDeltaRow2Column()[slot] = Vector3.forward;
			mVertexSlotRuntimeECS.getRequiresGeometryRebuildForColorColumn()[slot] = 0;
			mVertexSlotRuntimeECS.getGeometryControlsVertexColorColumn()[slot] = 0;
			mVertexSlotRuntimeECS.getTextBatchResultFlagsColumn()[slot] = 0;
			mVertexSlotRuntimeECS.getPersistentTextGlyphCountColumn()[slot] = 0;
		}
		mMeshRenderer.releaseVertexSlot(slot);
		if (mRenderRegistry.requiresTMPVertexLayout(element))
		{
			mTMPVertexLayoutElementCount = Mathf.Max(0, mTMPVertexLayoutElementCount - 1);
			if (mTMPVertexLayoutElementCount == 0)
			{
				mMeshRenderer.setTMPVertexLayoutEnabled(false);
			}
		}
		element.setVertexSlot(-1);
		element.setRenderOrderIndex(-1);
		element.setCanvasRenderRange(-1, 1);
		++mPendingDeferredStructureUnregisterCount;
		scheduleDeferredStructure(false);
	}
	public void notifyElementActiveChanged(FastUIRenderElement element, bool oldActive, bool newActive)
	{
		if (element == null || element.getCanvas() != this || element.getVertexSlot() < 0 || oldActive == newActive)
		{
			return;
		}
		if (shouldSkipDerivedMutationForDeferredStructure())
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
		++mPendingRenderStateActivePatchCount;
		mMeshRenderer.patchBatchElementActiveState(renderIndex, newActive);
		addIndexDirtyRange(renderIndex, 1);
	}
	public void notifyElementVisibleChanged(FastUIRenderElement element, bool oldVisible, bool newVisible)
	{
		if (element == null || element.getCanvas() != this || element.getVertexSlot() < 0 || oldVisible == newVisible)
		{
			return;
		}
		if (shouldSkipDerivedMutationForDeferredStructure())
		{
			return;
		}
		int renderIndex = element.getRenderOrderIndex();
		if (renderIndex >= 0)
		{
			++mPendingRenderStateVisiblePatchCount;
			mMeshRenderer.patchBatchElementVisibleState(renderIndex, newVisible);
		}
		ensureTransformRanges();
		int renderStart = element.getCanvasRenderStart();
		int renderCount = element.getCanvasRenderCount();
		if (renderStart < 0 || renderCount <= 1)
		{
			mVisibility?.removeRoot(element.getRectTransform());
			if (renderIndex >= 0)
			{
				addIndexDirtyRange(renderIndex, 1);
			}
			return;
		}
		mVisibility?.setElementVisibleRoot(element.getRectTransform(), newVisible);
	}
	public void notifyElementCullChanged(FastUIRenderElement element)
	{
		if (element == null || element.getCanvas() != this || element.getVertexSlot() < 0)
		{
			return;
		}
		if (shouldSkipDerivedMutationForDeferredStructure())
		{
			return;
		}
		int renderIndex = element.getRenderOrderIndex();
		if (renderIndex >= 0)
		{
			++mPendingRenderStateCullPatchCount;
			mMeshRenderer.patchBatchElementCullState(renderIndex, element.isCulled());
			addIndexDirtyRange(renderIndex, 1);
		}
	}
	// RawImage Texture只改BatchKey的Texture列，避免重新查询Material/Member/RenderState。
	public void notifyElementTextureChanged(FastUIRenderElement element)
	{
		if (element == null || element.getCanvas() != this || element.getVertexSlot() < 0)
		{
			return;
		}
		if (shouldSkipDerivedMutationForDeferredStructure())
		{
			return;
		}
		int renderIndex = element.getRenderOrderIndex();
		if (renderIndex < 0)
		{
			return;
		}
		mMeshRenderer.syncBatchElementTextureState(renderIndex, element.getRenderTexture());
		if (mSOARenderSystem != null && mSOARenderSystem.markBatchKeyDirty(renderIndex))
		{
			return;
		}
		addBatchDirtyRange(renderIndex, 1);
	}
	public void notifyElementBatchChanged(FastUIRenderElement element)
	{
		if (element == null || element.getCanvas() != this || element.getVertexSlot() < 0)
		{
			return;
		}
		if (shouldSkipDerivedMutationForDeferredStructure())
		{
			return;
		}
		int renderIndex = element.getRenderOrderIndex();
		if (renderIndex < 0)
		{
			return;
		}
		Material defaultMaterial = mDefaultMaterial != null ? mDefaultMaterial : mRuntimeDefaultMaterial;
		if (defaultMaterial != null)
		{
			mMeshRenderer.syncBatchElementState(renderIndex, element, defaultMaterial);
		}
		// 已成功转换的SOA元素直接O(1)定位Lane，不再扫描Group/Record，也不升级为Full SOA Build。
		if (mSOARenderSystem != null && mSOARenderSystem.markBatchKeyDirty(renderIndex))
		{
			return;
		}
		addBatchDirtyRange(renderIndex, 1);
	}
	public void notifyStencilBarrierChanged()
	{
		if (hasSOARenderGroups())
		{
			mFullDrawStructureDirty = true;
		}
	}
	public void notifyElementHierarchyOrderChanged(FastUIRenderElement element)
	{
		if (element == null || element.getCanvas() != this || element.getVertexSlot() < 0)
		{
			return;
		}
		scheduleDeferredStructure(false);
	}

	public void notifyTransformHierarchyOrderChanged(Transform root)
	{
		if (root == null || root == transform)
		{
			return;
		}
		scheduleDeferredStructure(false);
	}

	// FastText Layout属性变化走专用入口：不在Mutation阶段同步触发Layout，也不让通用Dirty队列做运行时类型判断。
	public void markTextElementGeometryDirty(FastText element)
	{
		if (element == null || element.getCanvas() != this)
		{
			return;
		}
		int slot = element.getVertexSlot();
		if (slot < 0)
		{
			return;
		}
		queueElementDirtySlot(element, slot, FastUIDirtyFlags.Geometry, true);
	}
	public void markElementDirty(FastUIRenderElement element, FastUIDirtyFlags flags)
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
		if ((flags & FastUIDirtyFlags.Color) != 0)
		{
			mVertexSlotRuntimeECS.getColorColumn()[slot] = (Color32)element.getColor();
		}
		if ((flags & FastUIDirtyFlags.AnyUV) != 0)
		{
			if (element.tryGetSimpleUVRect(out Rect uvRect))
			{
				mVertexSlotRuntimeECS.getUVRectColumn()[slot] = uvRect;
			}
			else
			{
				flags = (flags & ~FastUIDirtyFlags.AnyUV) | FastUIDirtyFlags.Geometry;
			}
		}
		// RuntimeMetadata只会随Geometry语义变化；单纯Color变化不会改变requiresGeometryRebuildForColor/geometryControlsVertexColor。
		// FastText RichColor状态也由Text/Layout Geometry变化驱动，因此Color热路径不再重复两个virtual查询。
		if ((flags & FastUIDirtyFlags.Geometry) != 0)
		{
			syncVertexSlotRuntimeMetadata(slot, element);
		}
		if ((flags & (FastUIDirtyFlags.Transform | FastUIDirtyFlags.Geometry)) != 0)
		{
			mClipSystem?.markGeometryDirty(element.getRenderOrderIndex());
		}
		queueElementDirtySlot(element, slot, flags);
	}
	protected void queueElementDirtySlot(FastUIRenderElement element, int slot, FastUIDirtyFlags flags, bool queueTextGeometry = false)
	{
		var dirtyStateColumn = mVertexSlotRuntimeECS.getDirtyStateColumn();
		int state = dirtyStateColumn[slot];
		FastUIDirtyFlags oldFlags = (FastUIDirtyFlags)(state & VERTEX_DIRTY_FLAGS_MASK);
		if ((flags & FastUIDirtyFlags.PositionDelta) != 0 && (oldFlags & FastUIDirtyFlags.PositionDelta) == 0)
		{
			++mPendingLeafPositionDeltaCount;
		}
		if ((flags & FastUIDirtyFlags.Geometry) != 0 && (oldFlags & FastUIDirtyFlags.Geometry) == 0)
		{
			element.notifyAttachedMaskGeometryChanged();
		}
		state |= (int)flags;
		if (queueTextGeometry && (state & TEXT_DIRTY_QUEUED_BIT) == 0)
		{
			state |= TEXT_DIRTY_QUEUED_BIT;
			mDirtyTextVertexSlots.Add(slot);
		}
		if ((state & VERTEX_DIRTY_QUEUED_BIT) != 0)
		{
			dirtyStateColumn[slot] = state;
			++mPendingDirtySlotDuplicateSkipCount;
			return;
		}
		dirtyStateColumn[slot] = state | VERTEX_DIRTY_QUEUED_BIT;
		mDirtyVertexSlots.Add(slot);
		++mPendingDirtySlotQueueAppendCount;
	}
	protected void queueLeafPositionDeltaFast(int slot, Vector3 localDelta)
	{
		var dirtyStateColumn = mVertexSlotRuntimeECS.getDirtyStateColumn();
		int state = dirtyStateColumn[slot];
		FastUIDirtyFlags oldFlags = (FastUIDirtyFlags)(state & VERTEX_DIRTY_FLAGS_MASK);
		if ((oldFlags & FastUIDirtyFlags.PositionDelta) == 0)
		{
			++mPendingLeafPositionDeltaCount;
		}
		mVertexSlotRuntimeECS.getPendingLocalPositionDeltaColumn()[slot] += localDelta;
		state |= (int)FastUIDirtyFlags.PositionDelta;
		if ((state & VERTEX_DIRTY_QUEUED_BIT) != 0)
		{
			dirtyStateColumn[slot] = state;
			++mPendingDirtySlotDuplicateSkipCount;
			return;
		}
		dirtyStateColumn[slot] = state | VERTEX_DIRTY_QUEUED_BIT;
		mDirtyVertexSlots.Add(slot);
		++mPendingDirtySlotQueueAppendCount;
	}
	public void notifyElementPositionChanged(FastUIRenderElement element, Vector3 oldLocalPosition, Vector3 newLocalPosition)
	{
		if (element == null || element.getCanvas() != this || oldLocalPosition == newLocalPosition)
		{
			return;
		}
		if (mDeferredStructureDirty && !mFlushingDeferredStructure)
		{
			mDeferredStructureTransformAllDirty = true;
			++mPendingDeferredStructureMutationSkipCount;
			return;
		}
		int slot = element.getVertexSlot();
		if (slot < 0)
		{
			return;
		}
		notifyElementPositionDeltaFast(element, slot, element.getCanvasRenderCount(), newLocalPosition - oldLocalPosition);
	}
	public void notifyElementPositionDeltaFast(FastUIRenderElement element, int vertexSlot, int cachedRenderCount, Vector3 localDelta)
	{
		if (element == null || vertexSlot < 0 || localDelta == Vector3.zero)
		{
			return;
		}
		if (mDeferredStructureDirty && !mFlushingDeferredStructure)
		{
			mDeferredStructureTransformAllDirty = true;
			++mPendingDeferredStructureMutationSkipCount;
			return;
		}
		++mPendingTransformNotifyCallCount;
		++mPendingFastPositionNotifyCallCount;
		mClipSystem?.markGeometryDirty(element.getRenderOrderIndex());
		int dirtyState = mVertexSlotRuntimeECS.getDirtyStateColumn()[vertexSlot];
		FastUIDirtyFlags queuedFlags = (FastUIDirtyFlags)(dirtyState & VERTEX_DIRTY_FLAGS_MASK);
		if ((dirtyState & VERTEX_DIRTY_QUEUED_BIT) != 0 &&
			(queuedFlags & (FastUIDirtyFlags.Transform | FastUIDirtyFlags.Geometry)) != 0)
		{
			++mPendingDirtySlotDuplicateSkipCount;
			++mPendingPositionDeltaSuppressedByFullDirtyCount;
			return;
		}
		if ((dirtyState & VERTEX_DIRTY_QUEUED_BIT) != 0 && (queuedFlags & FastUIDirtyFlags.PositionDelta) != 0 &&
			(queuedFlags & (FastUIDirtyFlags.Transform | FastUIDirtyFlags.Geometry)) == 0)
		{
			mVertexSlotRuntimeECS.getPendingLocalPositionDeltaColumn()[vertexSlot] += localDelta;
			++mPendingDirtySlotDuplicateSkipCount;
			++mPendingPositionDeltaDuplicateFastCount;
			return;
		}
		if (!mTransformRanges.isDirty() && cachedRenderCount == 1)
		{
			++mPendingTransformRangeAffectedElementCount;
			queueLeafPositionDeltaFast(vertexSlot, localDelta);
			return;
		}
		ensureTransformRanges();
		int renderStart = element.getCanvasRenderStart();
		int renderCount = element.getCanvasRenderCount();
		if (renderStart < 0 || renderCount <= 0)
		{
			queueElementDirtySlot(element, vertexSlot, FastUIDirtyFlags.Transform);
			return;
		}
		mPendingTransformRangeAffectedElementCount += renderCount;
		if (renderCount == 1)
		{
			queueLeafPositionDeltaFast(vertexSlot, localDelta);
			return;
		}
		applyPositionDelta(element.getRectTransform(), renderStart, renderCount, localDelta, false);
	}
	public void notifyElementTransformDirty(FastUIRenderElement element)
	{
		if (element == null || element.getCanvas() != this || element.getVertexSlot() < 0)
		{
			return;
		}
		if (mDeferredStructureDirty && !mFlushingDeferredStructure)
		{
			mDeferredStructureTransformAllDirty = true;
			++mPendingDeferredStructureMutationSkipCount;
			return;
		}
		++mPendingTransformNotifyCallCount;
		ensureTransformRanges();
		int renderStart = element.getCanvasRenderStart();
		int renderCount = element.getCanvasRenderCount();
		if (renderStart < 0 || renderCount <= 0)
		{
			markElementDirty(element, FastUIDirtyFlags.Transform);
			return;
		}
		mPendingTransformRangeAffectedElementCount += renderCount;
		markRenderRangeDirty(renderStart, renderCount, FastUIDirtyFlags.Transform);
	}
	// 只更新当前RenderElement自身Geometry。
	// 适用于Rect尺寸变化但不存在可渲染子节点的叶节点，避免为单个Quad重复构建Transform Range并传播Transform Dirty。
	// DeferredStructure期间仍退回完整Geometry+Transform路径，保证Hierarchy尚未稳定时的正确性。
	public void notifyElementOwnGeometryDirty(FastUIRenderElement element)
	{
		if (element == null || element.getCanvas() != this || element.getVertexSlot() < 0)
		{
			return;
		}
		if (mDeferredStructureDirty && !mFlushingDeferredStructure)
		{
			markElementDirty(element, FastUIDirtyFlags.Geometry | FastUIDirtyFlags.Transform);
			mDeferredStructureTransformAllDirty = true;
			++mPendingDeferredStructureMutationSkipCount;
			return;
		}
		markElementDirty(element, FastUIDirtyFlags.Geometry);
	}
	public void notifyElementGeometryDirty(FastUIRenderElement element)
	{
		if (element == null || element.getCanvas() != this || element.getVertexSlot() < 0)
		{
			return;
		}
		if (mDeferredStructureDirty && !mFlushingDeferredStructure)
		{
			markElementDirty(element, FastUIDirtyFlags.Geometry | FastUIDirtyFlags.Transform);
			mDeferredStructureTransformAllDirty = true;
			++mPendingDeferredStructureMutationSkipCount;
			return;
		}
		int vertexSlot = element.getVertexSlot();
		int dirtyState = mVertexSlotRuntimeECS.getDirtyStateColumn()[vertexSlot];
		if ((dirtyState & VERTEX_DIRTY_QUEUED_BIT) != 0 &&
			(((FastUIDirtyFlags)(dirtyState & VERTEX_DIRTY_FLAGS_MASK)) & FastUIDirtyFlags.Geometry) != 0)
		{
			++mPendingDirtySlotDuplicateSkipCount;
			++mPendingGeometryDirtyDuplicateSkipCount;
			return;
		}
		++mPendingTransformNotifyCallCount;
		ensureTransformRanges();
		int renderStart = element.getCanvasRenderStart();
		int renderCount = element.getCanvasRenderCount();
		if (renderStart < 0 || renderCount <= 0)
		{
			markElementDirty(element, FastUIDirtyFlags.Geometry | FastUIDirtyFlags.Transform);
			return;
		}
		mPendingTransformRangeAffectedElementCount += renderCount;
		markElementDirty(element, FastUIDirtyFlags.Geometry | FastUIDirtyFlags.Transform);
		int renderEnd = Mathf.Min(renderStart + renderCount, mRenderRegistry.Count);
		for (int i = renderStart; i < renderEnd; ++i)
		{
			FastUIRenderElement child = mRenderRegistry[i];
			if (child != element)
			{
				markElementDirty(child, FastUIDirtyFlags.Transform);
			}
		}
	}
	// 同一业务循环批量移动多个UI Root时使用。
	// begin/end之间的Root Position通知只解析Transform Range并写入EasyECS；
	// 相邻Range且Canvas Delta相同会直接合并，end时用一个连续Position FastPath统一应用。
	public void beginTransformPositionBatch()
	{
		ensureECSCollections();
		if (mTransformPositionBatchDepth++ == 0)
		{
			mTransformPositionBatchECS.Clear();
		}
	}
	public void endTransformPositionBatch()
	{
		if (mTransformPositionBatchDepth <= 0)
		{
			return;
		}
		--mTransformPositionBatchDepth;
		if (mTransformPositionBatchDepth == 0)
		{
			flushTransformPositionBatch();
		}
	}
	protected void queueTransformPositionBatch(int renderStart, int renderCount, Vector3 canvasDelta)
	{
		if (renderCount <= 0 || canvasDelta == Vector3.zero)
		{
			return;
		}
		++mPendingTransformPositionBatchInputCount;
		int count = mTransformPositionBatchECS.Count;
		if (count > 0)
		{
			int last = count - 1;
			var startColumn = mTransformPositionBatchECS.getRenderStartColumn();
			var countColumn = mTransformPositionBatchECS.getRenderCountColumn();
			var deltaColumn = mTransformPositionBatchECS.getCanvasDeltaColumn();
			if (startColumn[last] + countColumn[last] == renderStart && deltaColumn[last] == canvasDelta)
			{
				countColumn[last] += renderCount;
				++mPendingTransformPositionBatchMergedCount;
				return;
			}
		}
		mTransformPositionBatchECS.Add(new FastUITransformPositionBatchData(renderStart, renderCount, canvasDelta));
	}
	protected void flushTransformPositionBatch()
	{
		if (mTransformPositionBatchECS == null || mTransformPositionBatchECS.Count == 0)
		{
			return;
		}
		long startTick = System.Diagnostics.Stopwatch.GetTimestamp();
		using (POSITION_BATCH_MARKER.Auto())
		{
			var startColumn = mTransformPositionBatchECS.getRenderStartColumn();
			var countColumn = mTransformPositionBatchECS.getRenderCountColumn();
			var deltaColumn = mTransformPositionBatchECS.getCanvasDeltaColumn();
			int count = mTransformPositionBatchECS.Count;
			mPendingTransformPositionBatchRangeCount += count;
			for (int i = 0; i < count; ++i)
			{
				int renderStart = startColumn[i];
				int renderCount = countColumn[i];
				Vector3 canvasDelta = deltaColumn[i];
				int changedVertexCount = offsetRenderRange(renderStart, renderCount, canvasDelta, out int fastElementCount);
				mClipSystem?.markTranslatedRange(renderStart, renderCount, canvasDelta);
				mPendingTransformPositionBatchElementCount += renderCount;
				mPendingPositionFastPathElementCount += fastElementCount;
				mPendingPositionFastPathVertexCount += changedVertexCount;
			}
		}
		double elapsed = (System.Diagnostics.Stopwatch.GetTimestamp() - startTick) * TICK_TO_MS;
		mPendingTransformPositionBatchCPUTimeMS += elapsed;
		mPendingPositionFastPathCPUTimeMS += elapsed;
		mTransformPositionBatchECS.Clear();
	}
	public void notifyTransformPositionChanged(RectTransform root, Vector3 oldLocalPosition)
	{
		if (mDeferredStructureDirty && !mFlushingDeferredStructure)
		{
			mDeferredStructureTransformAllDirty = true;
			++mPendingDeferredStructureMutationSkipCount;
			return;
		}
		if (root != null)
		{
			notifyTransformPositionChanged(root, oldLocalPosition, root.localPosition);
		}
	}
	public void notifyTransformPositionChanged(RectTransform root, Vector3 oldLocalPosition, Vector3 newLocalPosition)
	{
		if (mDeferredStructureDirty && !mFlushingDeferredStructure)
		{
			mDeferredStructureTransformAllDirty = true;
			++mPendingDeferredStructureMutationSkipCount;
			return;
		}
		if (root == null || root == transform || oldLocalPosition == newLocalPosition)
		{
			return;
		}
		if (root.TryGetComponent(out FastUIRenderElement rootElement) && rootElement.getCanvas() == this)
		{
			rootElement.refreshPositionCacheFromExternalChange();
			notifyElementPositionChanged(rootElement, oldLocalPosition, newLocalPosition);
			return;
		}
		++mPendingTransformNotifyCallCount;
		if (!tryGetTransformRange(root, out int renderStart, out int renderCount) || renderCount <= 0)
		{
			return;
		}
		Vector3 localDelta = newLocalPosition - oldLocalPosition;
		if (mTransformPositionBatchDepth > 0)
		{
			Vector3 canvasDelta = convertLocalPositionDeltaToCanvas(root, localDelta);
			queueTransformPositionBatch(renderStart, renderCount, canvasDelta);
			mPendingTransformRangeAffectedElementCount += renderCount;
			return;
		}
		applyPositionDelta(root, renderStart, renderCount, localDelta);
	}
	public void notifyElementTransformMatrixChanged(FastUIRenderElement element, Matrix4x4 oldLocalToWorld, Matrix4x4 newLocalToWorld)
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
		if (root.TryGetComponent(out FastUIRenderElement rootElement) && rootElement.getCanvas() == this)
		{
			rootElement.refreshTransformCacheFromExternalChange();
			notifyElementTransformMatrixChanged(rootElement, oldLocalToWorld, root.localToWorldMatrix);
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
		mPendingTransformRangeAffectedElementCount += renderCount;
		markRenderRangeDirty(renderStart, renderCount, FastUIDirtyFlags.Transform);
	}
	// Text Batch入口只消费已收集的Text Dirty Slot。
	// Dirty入口已经把FastText Slot单独收集到EasyECS，这里不再二次扫描全部Dirty Slot。
	// 当数量达到阈值时，复杂Text语义只做一次Prepare，随后统一交给纯数据Vertex Batch。
	protected void prepareSimpleTextCanvasBatch(Matrix4x4 canvasWorldToLocal, FastUIRenderElement[] slotElements, ref FastUIFrameStats stats)
	{
		if (mSimpleTextBatchWorkECS == null || mPersistentTextGlyphECS == null || mDirtyTextVertexSlots == null)
		{
			return;
		}
		int count = mDirtyTextVertexSlots.Count;
		stats.mSimpleTextBatchQueuedCount += count;
		if (count < Mathf.Max(mSimpleTextCanvasBatchMinCount, 1))
		{
			return;
		}
		if (mSimpleTextBatchWorkECS.Capacity < count)
		{
			mSimpleTextBatchWorkECS.EnsureCapacity(count);
		}
		mSimpleTextBatchWorkECS.Clear();
		var dirtyTextSlotColumn = mDirtyTextVertexSlots.getValueColumn();
		var dirtyStateColumn = mVertexSlotRuntimeECS.getDirtyStateColumn();
		var slotColorColumn = mVertexSlotRuntimeECS.getColorColumn();
		var textBatchResultColumn = mVertexSlotRuntimeECS.getTextBatchResultFlagsColumn();
		long prepareStart = System.Diagnostics.Stopwatch.GetTimestamp();
		for (int i = 0; i < count; ++i)
		{
			int slot = dirtyTextSlotColumn[i];
			if (slot < 0 || slot >= mVertexSlotRuntimeECS.Count)
			{
				++stats.mSimpleTextBatchRejectedCount;
				continue;
			}
			FastUIDirtyFlags flags = (FastUIDirtyFlags)(dirtyStateColumn[slot] & VERTEX_DIRTY_FLAGS_MASK);
			if ((flags & (FastUIDirtyFlags.Transform | FastUIDirtyFlags.Geometry)) == 0)
			{
				++stats.mSimpleTextBatchRejectedCount;
				continue;
			}
			FastUIRenderElement element = slotElements != null && slot < slotElements.Length ? slotElements[slot] : null;
			FastText fastText = element as FastText;
			if (fastText == null)
			{
				++stats.mSimpleTextBatchRejectedCount;
				continue;
			}
			if (!fastText.tryAppendSimplePrimaryBatchGeometry(mSimpleTextBatchWorkECS, mMeshRenderer, slot,
				slotColorColumn[slot], flags, canvasWorldToLocal, out FastUIGeometryUpdateResult result, out int glyphCount,
				out bool writeUV, out bool writeColor))
			{
				++stats.mSimpleTextBatchRejectedCount;
				continue;
			}
			int resultFlags = TEXT_BATCH_PREPARED_BIT;
			if (result.mIndexCountChanged)
			{
				resultFlags |= TEXT_BATCH_INDEX_COUNT_CHANGED_BIT;
			}
			if (result.mVertexRangeChanged)
			{
				resultFlags |= TEXT_BATCH_VERTEX_RANGE_CHANGED_BIT;
			}
			if (result.mIndexCapacityChanged)
			{
				resultFlags |= TEXT_BATCH_INDEX_CAPACITY_CHANGED_BIT;
				mIndexCapacityDirty = true;
			}
			textBatchResultColumn[slot] = resultFlags;
			++stats.mSimpleTextECSFastPathElementCount;
			stats.mSimpleTextECSFastPathGlyphCount += glyphCount;
			++stats.mSimpleTextBatchWorkCount;
			stats.mSimpleTextBatchGlyphCount += glyphCount;
			stats.mRebuiltPositionCount += result.mVertexCount;
			if (writeUV)
			{
				stats.mRebuiltUVCount += result.mVertexCount;
			}
			if (writeColor)
			{
				stats.mRebuiltColorCount += result.mVertexCount;
			}
		}
		stats.mSimpleTextBatchPrepareCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - prepareStart) * TICK_TO_MS;
		if (mSimpleTextBatchWorkECS.Count <= 0)
		{
			return;
		}
		++stats.mSimpleTextBatchFrameCount;
		long applyStart = System.Diagnostics.Stopwatch.GetTimestamp();
		mMeshRenderer.rebuildSimpleTMPTextBatch(mSimpleTextBatchWorkECS, mPersistentTextGlyphECS, mSimpleTextBatchWorkECS.Count);
		stats.mSimpleTextBatchApplyCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - applyStart) * TICK_TO_MS;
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
		FastUIRenderElement[] slotElements = mRenderRegistry.getVertexSlotOwners();
		var dirtyStateColumn = mVertexSlotRuntimeECS.getDirtyStateColumn();
		var pendingLocalDeltaColumn = mVertexSlotRuntimeECS.getPendingLocalPositionDeltaColumn();
		var slotColorColumn = mVertexSlotRuntimeECS.getColorColumn();
		var slotUVRectColumn = mVertexSlotRuntimeECS.getUVRectColumn();
		var deltaTransformModeColumn = mVertexSlotRuntimeECS.getDeltaTransformModeColumn();
		var deltaRow0Column = mVertexSlotRuntimeECS.getDeltaRow0Column();
		var deltaRow1Column = mVertexSlotRuntimeECS.getDeltaRow1Column();
		var deltaRow2Column = mVertexSlotRuntimeECS.getDeltaRow2Column();
		var requiresColorGeometryColumn = mVertexSlotRuntimeECS.getRequiresGeometryRebuildForColorColumn();
		var textBatchResultColumn = mVertexSlotRuntimeECS.getTextBatchResultFlagsColumn();
		var geometryVertexCountColumn = mMeshRenderer.getGeometryRangeECS().getVertexCountColumn();
		if (mPendingLeafPositionDeltaCount > 0)
		{
			++stats.mPositionDeltaPackedFrameCount;
			stats.mPositionDeltaAdaptiveEstimatedCount = mPendingLeafPositionDeltaCount;
		}
		Matrix4x4 canvasWorldToLocal = getGeometryWorldToLocalMatrix();
		int positionDirtyRangeStartSlot = -1;
		int positionDirtyRangeLastSlot = -2;
		ensureLeafPositionDeltaQueueCapacity(Mathf.Max(mPendingLeafPositionDeltaCount, 1), ref stats);
		var deltaSlotColumn = mLeafPositionDeltaECS.getVertexSlotColumn();
		var deltaColumn = mLeafPositionDeltaECS.getDeltaColumn();
		int deltaCount = 0;
		long buildStart = System.Diagnostics.Stopwatch.GetTimestamp();
		using (BUILD_VERTICES_MARKER.Auto())
		{
			prepareSimpleTextCanvasBatch(canvasWorldToLocal, slotElements, ref stats);
			using (BUILD_LEAF_POSITION_DELTA_QUEUE_MARKER.Auto())
			{
				for (int i = 0; i < count; ++i)
				{
					int slot = dirtyVertexSlotColumn[i];
					if (slot < 0 || slot >= mVertexSlotRuntimeECS.Count)
					{
						continue;
					}
					FastUIRenderElement element = slotElements != null && slot < slotElements.Length ? slotElements[slot] : null;
					if (element == null)
					{
						dirtyStateColumn[slot] = 0;
						pendingLocalDeltaColumn[slot] = Vector3.zero;
						textBatchResultColumn[slot] = 0;
						continue;
					}
					FastUIDirtyFlags flags = (FastUIDirtyFlags)(dirtyStateColumn[slot] & VERTEX_DIRTY_FLAGS_MASK);
					if (flags == FastUIDirtyFlags.None)
					{
						dirtyStateColumn[slot] = 0;
						pendingLocalDeltaColumn[slot] = Vector3.zero;
						textBatchResultColumn[slot] = 0;
						continue;
					}
					bool fullPositionDirty = (flags & (FastUIDirtyFlags.Transform | FastUIDirtyFlags.Geometry)) != 0;
					bool positionDeltaDirty = !fullPositionDirty && (flags & FastUIDirtyFlags.PositionDelta) != 0;
					bool positionUpdated = false;
					bool colorDirty = (flags & FastUIDirtyFlags.Color) != 0;
					bool uvDirty = (flags & FastUIDirtyFlags.AnyUV) != 0;
					bool uv0OnlyDirty = (flags & FastUIDirtyFlags.UV0Only) != 0 && (flags & FastUIDirtyFlags.UV) == 0;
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
						int textBatchResult = textBatchResultColumn[slot];
						if ((textBatchResult & TEXT_BATCH_PREPARED_BIT) != 0)
						{
							appendPositionDirtySlot(slot, ref positionDirtyRangeStartSlot, ref positionDirtyRangeLastSlot, ref stats);
							if ((textBatchResult & TEXT_BATCH_INDEX_CHANGE_MASK) != 0)
							{
								addIndexDirtyRange(element.getRenderOrderIndex(), 1);
							}
						}
						else
						{
							FastUIGeometryUpdateResult geometryResult = rebuildElementGeometry(element, slot, canvasWorldToLocal, flags, ref stats);
							appendPositionDirtySlot(slot, ref positionDirtyRangeStartSlot, ref positionDirtyRangeLastSlot, ref stats);
							// 实际Quad数量变化只标记当前Draw的Index。
							// 如果VertexCapacity也增长，DrawOrder会局部移动后续Index并修正Prefix，不再升级为FullDrawStructureDirty。
							if (geometryResult.mIndexCapacityChanged)
							{
								mIndexCapacityDirty = true;
							}
							if (geometryResult.mIndexCountChanged || geometryResult.mVertexRangeChanged || geometryResult.mIndexCapacityChanged)
							{
								addIndexDirtyRange(element.getRenderOrderIndex(), 1);
							}
						}
						positionUpdated = true;
					}
					else if (positionDeltaDirty)
					{
						Vector3 localDelta = pendingLocalDeltaColumn[slot];
						if (localDelta != Vector3.zero)
						{
							Vector3 canvasDelta = transformLocalDeltaFromECS(deltaTransformModeColumn[slot], deltaRow0Column[slot], deltaRow1Column[slot], deltaRow2Column[slot], localDelta);
							deltaSlotColumn[deltaCount] = slot;
							deltaColumn[deltaCount] = canvasDelta;
							++deltaCount;
							++stats.mPositionDeltaPackedElementCount;
							appendPositionDirtySlot(slot, ref positionDirtyRangeStartSlot, ref positionDirtyRangeLastSlot, ref stats);
							++stats.mLeafPositionDeltaFastElementCount;
							stats.mRebuiltPositionCount += geometryVertexCountColumn[slot];
							positionUpdated = true;
						}
					}
					if (colorDirty && !fullPositionDirty)
					{
						if (requiresColorGeometryColumn[slot] != 0)
						{
							rebuildElementColorGeometry(element, slot, canvasWorldToLocal, ref stats);
						}
						else
						{
							mMeshRenderer.setColorSlot(slot, slotColorColumn[slot]);
							mMeshRenderer.markColorSlotDirty(slot);
							stats.mRebuiltColorCount += geometryVertexCountColumn[slot];
						}
					}
					if (uvDirty && !fullPositionDirty)
					{
						mMeshRenderer.setUVSlot(slot, slotUVRectColumn[slot]);
						if (uv0OnlyDirty)
						{
							mMeshRenderer.markUV0SlotDirty(slot);
							++stats.mUV0OnlyDirtyElementCount;
						}
						else
						{
							mMeshRenderer.markUVSlotDirty(slot);
						}
						stats.mRebuiltUVCount += geometryVertexCountColumn[slot];
					}
					++stats.mDirtyElementCount;
					if (positionUpdated || colorDirty || uvDirty)
					{
						stats.mRebuiltVertexCount += geometryVertexCountColumn[slot];
					}
					dirtyStateColumn[slot] = 0;
					pendingLocalDeltaColumn[slot] = Vector3.zero;
					textBatchResultColumn[slot] = 0;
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
		mDirtyTextVertexSlots.Clear();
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
		FastUIRenderElement[] slotElements = mRenderRegistry.getVertexSlotOwners();
		var dirtyStateColumn = mVertexSlotRuntimeECS.getDirtyStateColumn();
		var pendingLocalDeltaColumn = mVertexSlotRuntimeECS.getPendingLocalPositionDeltaColumn();
		var slotColorColumn = mVertexSlotRuntimeECS.getColorColumn();
		var slotUVRectColumn = mVertexSlotRuntimeECS.getUVRectColumn();
		var deltaTransformModeColumn = mVertexSlotRuntimeECS.getDeltaTransformModeColumn();
		var deltaRow0Column = mVertexSlotRuntimeECS.getDeltaRow0Column();
		var deltaRow1Column = mVertexSlotRuntimeECS.getDeltaRow1Column();
		var deltaRow2Column = mVertexSlotRuntimeECS.getDeltaRow2Column();
		var requiresColorGeometryColumn = mVertexSlotRuntimeECS.getRequiresGeometryRebuildForColorColumn();
		var textBatchResultColumn = mVertexSlotRuntimeECS.getTextBatchResultFlagsColumn();
		var geometryVertexCountColumn = mMeshRenderer.getGeometryRangeECS().getVertexCountColumn();
		if (mPendingLeafPositionDeltaCount > 0)
		{
			++stats.mPositionDeltaDirectFrameCount;
			stats.mPositionDeltaAdaptiveEstimatedCount = mPendingLeafPositionDeltaCount;
		}
		Matrix4x4 canvasWorldToLocal = getGeometryWorldToLocalMatrix();
		int positionDirtyRangeStartSlot = -1;
		int positionDirtyRangeLastSlot = -2;
		long buildStart = System.Diagnostics.Stopwatch.GetTimestamp();
		using (BUILD_VERTICES_MARKER.Auto())
		{
			prepareSimpleTextCanvasBatch(canvasWorldToLocal, slotElements, ref stats);
			using (BUILD_LEAF_POSITION_DELTA_QUEUE_MARKER.Auto())
			{
				for (int i = 0; i < count; ++i)
				{
					int slot = dirtyVertexSlotColumn[i];
					if (slot < 0 || slot >= mVertexSlotRuntimeECS.Count)
					{
						continue;
					}
					FastUIRenderElement element = slotElements != null && slot < slotElements.Length ? slotElements[slot] : null;
					if (element == null)
					{
						dirtyStateColumn[slot] = 0;
						pendingLocalDeltaColumn[slot] = Vector3.zero;
						textBatchResultColumn[slot] = 0;
						continue;
					}
					FastUIDirtyFlags flags = (FastUIDirtyFlags)(dirtyStateColumn[slot] & VERTEX_DIRTY_FLAGS_MASK);
					if (flags == FastUIDirtyFlags.None)
					{
						dirtyStateColumn[slot] = 0;
						pendingLocalDeltaColumn[slot] = Vector3.zero;
						textBatchResultColumn[slot] = 0;
						continue;
					}
					bool fullPositionDirty = (flags & (FastUIDirtyFlags.Transform | FastUIDirtyFlags.Geometry)) != 0;
					bool positionDeltaDirty = !fullPositionDirty && (flags & FastUIDirtyFlags.PositionDelta) != 0;
					bool positionUpdated = false;
					bool colorDirty = (flags & FastUIDirtyFlags.Color) != 0;
					bool uvDirty = (flags & FastUIDirtyFlags.AnyUV) != 0;
					bool uv0OnlyDirty = (flags & FastUIDirtyFlags.UV0Only) != 0 && (flags & FastUIDirtyFlags.UV) == 0;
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
						int textBatchResult = textBatchResultColumn[slot];
						if ((textBatchResult & TEXT_BATCH_PREPARED_BIT) != 0)
						{
							appendPositionDirtySlot(slot, ref positionDirtyRangeStartSlot, ref positionDirtyRangeLastSlot, ref stats);
							if ((textBatchResult & TEXT_BATCH_INDEX_CHANGE_MASK) != 0)
							{
								addIndexDirtyRange(element.getRenderOrderIndex(), 1);
							}
						}
						else
						{
							FastUIGeometryUpdateResult geometryResult = rebuildElementGeometry(element, slot, canvasWorldToLocal, flags, ref stats);
							appendPositionDirtySlot(slot, ref positionDirtyRangeStartSlot, ref positionDirtyRangeLastSlot, ref stats);
							// 实际Quad数量变化只标记当前Draw的Index。
							// 如果VertexCapacity也增长，DrawOrder会局部移动后续Index并修正Prefix，不再升级为FullDrawStructureDirty。
							if (geometryResult.mIndexCapacityChanged)
							{
								mIndexCapacityDirty = true;
							}
							if (geometryResult.mIndexCountChanged || geometryResult.mVertexRangeChanged || geometryResult.mIndexCapacityChanged)
							{
								addIndexDirtyRange(element.getRenderOrderIndex(), 1);
							}
						}
						positionUpdated = true;
					}
					else if (positionDeltaDirty)
					{
						Vector3 localDelta = pendingLocalDeltaColumn[slot];
						if (localDelta != Vector3.zero)
						{
							Vector3 canvasDelta = transformLocalDeltaFromECS(deltaTransformModeColumn[slot], deltaRow0Column[slot], deltaRow1Column[slot], deltaRow2Column[slot], localDelta);
							mMeshRenderer.offsetPositionSlotRange(slot, 1, canvasDelta);
							++stats.mPositionDeltaDirectElementCount;
							appendPositionDirtySlot(slot, ref positionDirtyRangeStartSlot, ref positionDirtyRangeLastSlot, ref stats);
							++stats.mLeafPositionDeltaFastElementCount;
							stats.mRebuiltPositionCount += geometryVertexCountColumn[slot];
							positionUpdated = true;
						}
					}
					if (colorDirty && !fullPositionDirty)
					{
						if (requiresColorGeometryColumn[slot] != 0)
						{
							rebuildElementColorGeometry(element, slot, canvasWorldToLocal, ref stats);
						}
						else
						{
							mMeshRenderer.setColorSlot(slot, slotColorColumn[slot]);
							mMeshRenderer.markColorSlotDirty(slot);
							stats.mRebuiltColorCount += geometryVertexCountColumn[slot];
						}
					}
					if (uvDirty && !fullPositionDirty)
					{
						mMeshRenderer.setUVSlot(slot, slotUVRectColumn[slot]);
						if (uv0OnlyDirty)
						{
							mMeshRenderer.markUV0SlotDirty(slot);
							++stats.mUV0OnlyDirtyElementCount;
						}
						else
						{
							mMeshRenderer.markUVSlotDirty(slot);
						}
						stats.mRebuiltUVCount += geometryVertexCountColumn[slot];
					}
					++stats.mDirtyElementCount;
					if (positionUpdated || colorDirty || uvDirty)
					{
						stats.mRebuiltVertexCount += geometryVertexCountColumn[slot];
					}
					dirtyStateColumn[slot] = 0;
					pendingLocalDeltaColumn[slot] = Vector3.zero;
					textBatchResultColumn[slot] = 0;
				}
			}
			stats.mLeafPositionDeltaQueueCapacity = mLeafPositionDeltaStorageCount;
			flushPositionDirtySlotRange(ref positionDirtyRangeStartSlot, ref positionDirtyRangeLastSlot, ref stats);
		}
		stats.mBuildVertexCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - buildStart) * TICK_TO_MS;
		mDirtyVertexSlots.Clear();
		mDirtyTextVertexSlots.Clear();
		mPendingLeafPositionDeltaCount = 0;
	}
	// Geometry/Transform Dirty统一从组件重新生成完整几何。
	// Range搬迁时Color也必须重新上传；Quad数量变化会由上层升级为Full Index布局重建。
	protected FastUIGeometryUpdateResult rebuildElementGeometry(
		FastUIRenderElement element,
		int slot,
		Matrix4x4 canvasWorldToLocal,
		FastUIDirtyFlags flags,
		ref FastUIFrameStats stats)
	{
		if ((flags & FastUIDirtyFlags.Transform) != 0)
		{
			syncVertexSlotDeltaTransform(slot, element, canvasWorldToLocal);
		}
		int previousSimpleTextActiveVertexCount = element is FastText ? mMeshRenderer.getSimpleTextActiveVertexCount(slot) : 0;
		if (element is FastText fastText &&
			fastText.tryRebuildSimplePrimaryGeometryDirect(mMeshRenderer, slot, canvasWorldToLocal, mVertexSlotRuntimeECS.getColorColumn()[slot],
				out FastUIGeometryUpdateResult textResult, out int textGlyphCount))
		{
			int textVertexCount = textResult.mVertexCount;
			mMeshRenderer.markUVSlotDirty(slot);
			stats.mRebuiltPositionCount += textVertexCount;
			stats.mRebuiltUVCount += textVertexCount;
			++stats.mSimpleTextECSFastPathElementCount;
			stats.mSimpleTextECSFastPathGlyphCount += textGlyphCount;
			// Stable Glyph Slot增长到此前未使用的Slot时需要初始化Color；同GlyphCount换字符仍不重复上传Color Stream。
			if ((flags & FastUIDirtyFlags.Color) != 0 || textGlyphCount * 4 > previousSimpleTextActiveVertexCount ||
				textResult.mVertexRangeChanged || textResult.mIndexCountChanged || textResult.mIndexCapacityChanged)
			{
				mMeshRenderer.markColorSlotDirty(slot);
				stats.mRebuiltColorCount += textVertexCount;
			}
			return textResult;
		}
		int currentVertexCount = mMeshRenderer.getGeometryVertexCount(slot);
		if ((currentVertexCount == 0 || currentVertexCount == 4) &&
			(flags & (FastUIDirtyFlags.Transform | FastUIDirtyFlags.Geometry)) != 0 &&
			element.tryGetSimpleQuadPositionGeometry(canvasWorldToLocal, out Vector3 bottomLeft, out Vector3 topLeft, out Vector3 topRight, out Vector3 bottomRight))
		{
			FastUIGeometryUpdateResult quadResult = mMeshRenderer.rebuildSimpleQuadPositionSlot(slot, bottomLeft, topLeft, topRight, bottomRight);
			stats.mRebuiltPositionCount += 4;
			++stats.mSimpleQuadGeometryFastPathElementCount;
			bool rangeChanged = quadResult.mVertexRangeChanged || quadResult.mIndexCountChanged || quadResult.mIndexCapacityChanged;
			if ((flags & FastUIDirtyFlags.Color) != 0 || rangeChanged)
			{
				mMeshRenderer.setColorSlot(slot, mVertexSlotRuntimeECS.getColorColumn()[slot]);
				mMeshRenderer.markColorSlotDirty(slot);
				stats.mRebuiltColorCount += 4;
			}
			if (((flags & FastUIDirtyFlags.AnyUV) != 0 || rangeChanged) && element.tryGetSimpleUVRect(out Rect simpleUVRect))
			{
				mMeshRenderer.setUVSlot(slot, simpleUVRect);
				bool uv0OnlyDirty = !rangeChanged && (flags & FastUIDirtyFlags.UV0Only) != 0 && (flags & FastUIDirtyFlags.UV) == 0;
				if (uv0OnlyDirty)
				{
					mMeshRenderer.markUV0SlotDirty(slot);
					++stats.mUV0OnlyDirtyElementCount;
				}
				else
				{
					mMeshRenderer.markUVSlotDirty(slot);
				}
				stats.mRebuiltUVCount += 4;
			}
			return quadResult;
		}
		element.buildGeometry(mGeometryBuilder, canvasWorldToLocal);
		FastUIGeometryUpdateResult result = mMeshRenderer.rebuildGeometrySlot(slot, mGeometryBuilder, mVertexSlotRuntimeECS.getColorColumn()[slot]);
		int vertexCount = result.mVertexCount;
		stats.mRebuiltPositionCount += vertexCount;
		bool transformRebuildsGeometryUV = (flags & FastUIDirtyFlags.Transform) != 0 && element.requiresGeometryRebuildForMatrixTransform();
		if ((flags & (FastUIDirtyFlags.Geometry | FastUIDirtyFlags.AnyUV)) != 0 || result.mVertexRangeChanged || transformRebuildsGeometryUV)
		{
			mMeshRenderer.markUVSlotDirty(slot);
			stats.mRebuiltUVCount += vertexCount;
		}
		bool geometryColorChanged = mVertexSlotRuntimeECS.getGeometryControlsVertexColorColumn()[slot] != 0 && (flags & FastUIDirtyFlags.Geometry) != 0;
		if ((flags & FastUIDirtyFlags.Color) != 0 || result.mVertexRangeChanged || result.mIndexCountChanged || geometryColorChanged)
		{
			mMeshRenderer.markColorSlotDirty(slot);
			stats.mRebuiltColorCount += vertexCount;
		}
		return result;
	}
	protected void rebuildElementColorGeometry(FastUIRenderElement element, int slot, Matrix4x4 canvasWorldToLocal, ref FastUIFrameStats stats)
	{
		int oldVertexStart = mMeshRenderer.getGeometryVertexStart(slot);
		int oldVertexCount = mMeshRenderer.getGeometryVertexCount(slot);
		element.buildGeometry(mGeometryBuilder, canvasWorldToLocal);
		FastUIGeometryUpdateResult result = mMeshRenderer.rebuildGeometrySlot(slot, mGeometryBuilder, mVertexSlotRuntimeECS.getColorColumn()[slot]);
		mMeshRenderer.markColorSlotDirty(slot);
		stats.mRebuiltColorCount += result.mVertexCount;
		if (result.mIndexCapacityChanged)
		{
			mIndexCapacityDirty = true;
		}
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
			mLeafPositionDeltaECS = new FastUIPositionDeltaData_ECSList(targetCount);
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
	protected Matrix4x4 getGeometryWorldToLocalMatrix()
	{
		Matrix4x4 matrix = transform.worldToLocalMatrix;
		if (mRenderOriginOffset != Vector3.zero)
		{
			matrix.m03 -= mRenderOriginOffset.x;
			matrix.m13 -= mRenderOriginOffset.y;
			matrix.m23 -= mRenderOriginOffset.z;
		}
		return matrix;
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
		int renderEnd = Mathf.Min(renderStart + renderCount, mRenderRegistry.Count);
		for (int i = Mathf.Max(renderStart, 0); i < renderEnd; ++i)
		{
			markElementDirty(mRenderRegistry[i], flags);
		}
	}
	protected void applyPositionDelta(Transform root, int renderStart, int renderCount, Vector3 localDelta, bool addAffectedCount = true)
	{
		long startTick = System.Diagnostics.Stopwatch.GetTimestamp();
		int fastElementCount;
		int changedVertexCount;
		using (POSITION_FAST_PATH_MARKER.Auto())
		{
			Vector3 canvasDelta = convertLocalPositionDeltaToCanvas(root, localDelta);
			if (mBulkPositionSlotCacheEnabled && renderCount >= BULK_POSITION_SLOT_CACHE_MIN_RENDER_COUNT)
			{
				BulkPositionSlotPlan capturePlan;
				if (!tryApplyBulkPositionSlotPlan(root, renderStart, renderCount, canvasDelta, out fastElementCount, out changedVertexCount, out capturePlan))
				{
					changedVertexCount = offsetRenderRange(renderStart, renderCount, canvasDelta, out fastElementCount, capturePlan);
					if (capturePlan != null)
					{
						capturePlan.mElementCount = fastElementCount;
						capturePlan.mVertexCount = changedVertexCount;
						buildBulkPositionComplementPlan(capturePlan);
					}
				}
			}
			else
			{
				changedVertexCount = offsetRenderRange(renderStart, renderCount, canvasDelta, out fastElementCount);
			}
			mPendingPositionFastPathVertexCount += changedVertexCount;
			mClipSystem?.markTranslatedRange(renderStart, renderCount, canvasDelta);
		}
		mPendingPositionFastPathCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - startTick) * TICK_TO_MS;
		if (addAffectedCount)
		{
			mPendingTransformRangeAffectedElementCount += renderCount;
		}
		mPendingPositionFastPathElementCount += fastElementCount;
	}
	protected bool tryApplyBulkPositionSlotPlan(Transform root, int renderStart, int renderCount, Vector3 canvasDelta, out int elementCount, out int vertexCount, out BulkPositionSlotPlan capturePlan)
	{
		elementCount = 0;
		vertexCount = 0;
		capturePlan = null;
		if (root == null || canvasDelta == Vector3.zero || mMeshRenderer == null)
		{
			return false;
		}
		if (!mBulkPositionSlotPlans.TryGetValue(root, out BulkPositionSlotPlan plan))
		{
			plan = new BulkPositionSlotPlan();
			mBulkPositionSlotPlans.Add(root, plan);
		}
		if (plan.mRenderStart != renderStart || plan.mRenderCount != renderCount || plan.mSlotRanges.Count == 0)
		{
			plan.reset(renderStart, renderCount);
			capturePlan = plan;
			++mPendingBulkPositionSlotCacheMissCount;
			return false;
		}
		++mPendingBulkPositionSlotCacheHitCount;
		mPendingBulkPositionSlotCacheRangeCount += plan.mSlotRanges.Count;
		elementCount = plan.mElementCount;
		if (tryApplyRenderOriginShift(plan, canvasDelta, out vertexCount))
		{
			return true;
		}
		vertexCount = mMeshRenderer.offsetPositionSlotRanges(plan.mSlotRanges, plan.mSlotRanges.Count, canvasDelta, out int dirtyVertexStart, out int dirtyVertexEnd);
		if (mBulkPositionDirtyEnvelopeEnabled && dirtyVertexEnd > dirtyVertexStart)
		{
			mMeshRenderer.markPositionVertexRangeDirty(dirtyVertexStart, dirtyVertexEnd - dirtyVertexStart);
		}
		else
		{
			var starts = plan.mSlotRanges.getStartColumn();
			var ends = plan.mSlotRanges.getEndColumn();
			for (int i = 0; i < plan.mSlotRanges.Count; ++i)
			{
				mMeshRenderer.markPositionSlotRangeDirty(starts[i], ends[i] - starts[i]);
			}
		}
		return true;
	}
	protected void buildBulkPositionComplementPlan(BulkPositionSlotPlan plan)
	{
		if (plan == null || mMeshRenderer == null)
		{
			return;
		}
		plan.mComplementSlotRanges.Clear();
		plan.mComplementVertexCount = 0;
		FastUIRenderElement[] owners = mRenderRegistry.getVertexSlotOwners();
		int slotSpan = mMeshRenderer.getSlotSpan();
		int affectedStart = Mathf.Max(plan.mRenderStart, 0);
		int affectedEnd = Mathf.Min(plan.mRenderStart + plan.mRenderCount, mRenderRegistry.Count);
		int rangeStart = -1;
		int lastSlot = -2;
		for (int slot = 0; slot < slotSpan; ++slot)
		{
			int vertexCount = mMeshRenderer.getGeometryVertexCount(slot);
			if (vertexCount <= 0)
			{
				continue;
			}
			FastUIRenderElement owner = owners != null && slot < owners.Length ? owners[slot] : null;
			int renderIndex = owner != null ? owner.getRenderOrderIndex() : -1;
			bool affected = owner != null && owner.getCanvas() == this && renderIndex >= affectedStart && renderIndex < affectedEnd;
			if (affected)
			{
				continue;
			}
			plan.mComplementVertexCount += vertexCount;
			if (rangeStart < 0)
			{
				rangeStart = slot;
				lastSlot = slot;
				continue;
			}
			if (slot == lastSlot + 1)
			{
				lastSlot = slot;
				continue;
			}
			plan.mComplementSlotRanges.Add(new FastUIRangeData(rangeStart, lastSlot + 1));
			rangeStart = slot;
			lastSlot = slot;
		}
		if (rangeStart >= 0)
		{
			plan.mComplementSlotRanges.Add(new FastUIRangeData(rangeStart, lastSlot + 1));
		}
	}
	protected bool tryApplyRenderOriginShift(BulkPositionSlotPlan plan, Vector3 canvasDelta, out int compensationVertexCount)
	{
		compensationVertexCount = 0;
		if (!mRenderOriginShiftEnabled || plan == null || canvasDelta == Vector3.zero || mRenderRoot == null || mMeshRenderer == null)
		{
			return false;
		}
		int affectedVertexCount = plan.mVertexCount;
		int complementVertexCount = plan.mComplementVertexCount;
		int savedVertexCount = affectedVertexCount - complementVertexCount;
		if (affectedVertexCount <= complementVertexCount || savedVertexCount < Mathf.Max(mRenderOriginShiftMinSavedVertexCount, 1))
		{
			return false;
		}
		mRenderOriginOffset += canvasDelta;
		mRenderRoot.localPosition = mRenderOriginOffset;
		if (plan.mComplementSlotRanges.Count > 0)
		{
			compensationVertexCount = mMeshRenderer.offsetPositionSlotRanges(plan.mComplementSlotRanges, plan.mComplementSlotRanges.Count, -canvasDelta, out _, out _);
			var starts = plan.mComplementSlotRanges.getStartColumn();
			var ends = plan.mComplementSlotRanges.getEndColumn();
			for (int i = 0; i < plan.mComplementSlotRanges.Count; ++i)
			{
				mMeshRenderer.markPositionSlotRangeDirty(starts[i], ends[i] - starts[i]);
			}
		}
		++mPendingRenderOriginShiftCount;
		mPendingRenderOriginShiftAffectedVertexCount += affectedVertexCount;
		mPendingRenderOriginShiftCompensationVertexCount += compensationVertexCount;
		mPendingRenderOriginShiftSavedVertexCount += Mathf.Max(affectedVertexCount - compensationVertexCount, 0);
		return true;
	}
	protected int offsetRenderRange(int renderStart, int renderCount, Vector3 canvasDelta, out int fastElementCount, BulkPositionSlotPlan capturePlan = null)
	{
		int renderEnd = Mathf.Min(renderStart + renderCount, mRenderRegistry.Count);
		int start = Mathf.Max(renderStart, 0);
		int rangeStartSlot = -1;
		int lastSlot = -2;
		int vertexCount = 0;
		int dirtyVertexStart = int.MaxValue;
		int dirtyVertexEnd = -1;
		bool useBulkEnvelope = mBulkPositionDirtyEnvelopeEnabled;
		fastElementCount = 0;
		for (int i = start; i < renderEnd; ++i)
		{
			FastUIRenderElement element = mRenderRegistry[i];
			if (element == null || element.getCanvas() != this)
			{
				continue;
			}
			int slot = element.getVertexSlot();
			if (slot < 0)
			{
				continue;
			}
			++fastElementCount;
			int geometryVertexCount = mMeshRenderer.getGeometryVertexCount(slot);
			vertexCount += geometryVertexCount;
			if (useBulkEnvelope && geometryVertexCount > 0)
			{
				int geometryVertexStart = mMeshRenderer.getGeometryVertexStart(slot);
				if (geometryVertexStart >= 0)
				{
					dirtyVertexStart = Mathf.Min(dirtyVertexStart, geometryVertexStart);
					dirtyVertexEnd = Mathf.Max(dirtyVertexEnd, geometryVertexStart + geometryVertexCount);
				}
			}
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
			flushOffsetSlotRange(rangeStartSlot, lastSlot, canvasDelta, !useBulkEnvelope, capturePlan);
			rangeStartSlot = slot;
			lastSlot = slot;
		}
		if (rangeStartSlot >= 0)
		{
			flushOffsetSlotRange(rangeStartSlot, lastSlot, canvasDelta, !useBulkEnvelope, capturePlan);
		}
		if (useBulkEnvelope && dirtyVertexEnd > dirtyVertexStart)
		{
			mMeshRenderer.markPositionVertexRangeDirty(dirtyVertexStart, dirtyVertexEnd - dirtyVertexStart);
		}
		return vertexCount;
	}
	protected void flushOffsetSlotRange(int startSlot, int endSlot, Vector3 canvasDelta, bool markDirty, BulkPositionSlotPlan capturePlan = null)
	{
		int slotCount = endSlot - startSlot + 1;
		if (slotCount <= 0)
		{
			return;
		}
		capturePlan?.mSlotRanges.Add(new FastUIRangeData(startSlot, endSlot + 1));
		mMeshRenderer.offsetPositionSlotRange(startSlot, slotCount, canvasDelta);
		if (markDirty)
		{
			mMeshRenderer.markPositionSlotRangeDirty(startSlot, slotCount);
		}
	}
	protected void applyMatrixDelta(int renderStart, int renderCount, Matrix4x4 oldLocalToWorld, Matrix4x4 newLocalToWorld)
	{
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
			if (mRenderOriginOffset != Vector3.zero)
			{
				deltaMatrix = Matrix4x4.Translate(-mRenderOriginOffset) * deltaMatrix * Matrix4x4.Translate(mRenderOriginOffset);
			}
			mPendingMatrixFastPathVertexCount += transformRenderRange(renderStart, renderCount, deltaMatrix, canvasWorldToLocal, out fastElementCount);
			mClipSystem?.markGeometryRangeDirty(renderStart, renderCount);
		}
		mPendingMatrixFastPathCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - startTick) * TICK_TO_MS;
		mPendingMatrixFastPathElementCount += fastElementCount;
	}
	protected int transformRenderRange(int renderStart, int renderCount, Matrix4x4 deltaMatrix, Matrix4x4 canvasWorldToLocal, out int fastElementCount)
	{
		int renderEnd = Mathf.Min(renderStart + renderCount, mRenderRegistry.Count);
		int start = Mathf.Max(renderStart, 0);
		int rangeStartSlot = -1;
		int lastSlot = -2;
		int vertexCount = 0;
		fastElementCount = 0;
		for (int i = start; i < renderEnd; ++i)
		{
			FastUIRenderElement element = mRenderRegistry[i];
			if (element == null || element.getCanvas() != this)
			{
				continue;
			}
			int slot = element.getVertexSlot();
			if (slot < 0)
			{
				continue;
			}
			syncVertexSlotDeltaTransform(slot, element, canvasWorldToLocal);
			if (element.requiresGeometryRebuildForMatrixTransform())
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
	protected bool reorderElementSubtree(FastUIRenderElement element, out int affectedStart, out int affectedCount)
	{
		if (element.transform.childCount == 0)
		{
			int oldIndex = element.getRenderOrderIndex();
			if (oldIndex < 0 || oldIndex >= mRenderRegistry.Count || mRenderRegistry[oldIndex] != element)
			{
				oldIndex = mRenderRegistry.IndexOf(element);
			}
			if (oldIndex < 0)
			{
				affectedStart = 0;
				affectedCount = 0;
				return false;
			}
			mRenderRegistry.RemoveAt(oldIndex);
			int newIndex = findInsertIndex(element.transform);
			mRenderRegistry.Insert(newIndex, element);
			affectedStart = Mathf.Min(oldIndex, newIndex);
			affectedCount = Mathf.Abs(newIndex - oldIndex) + 1;
			updateRenderOrderIndices(affectedStart, affectedCount);
			return affectedCount > 0;
		}
		ensureTransformRanges();
		int start = element.getCanvasRenderStart();
		int count = element.getCanvasRenderCount();
		if (start < 0 || count <= 0 || start + count > mRenderRegistry.Count)
		{
			int index = element.getRenderOrderIndex();
			if (index < 0)
			{
				index = mRenderRegistry.IndexOf(element);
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
		if (count <= 0 || start < 0 || start + count > mRenderRegistry.Count)
		{
			affectedStart = 0;
			affectedCount = 0;
			return false;
		}
		List<FastUIRenderElement> block = new(count);
		for (int i = 0; i < count; ++i)
		{
			block.Add(mRenderRegistry[start + i]);
		}
		mRenderRegistry.RemoveRange(start, count);
		int insertIndex = findInsertIndex(root);
		mRenderRegistry.InsertRange(insertIndex, block);
		affectedStart = Mathf.Min(start, insertIndex);
		int affectedEnd = Mathf.Max(start + count, insertIndex + count);
		affectedCount = affectedEnd - affectedStart;
		updateRenderOrderIndices(affectedStart, affectedCount);
		return affectedCount > 0;
	}
	protected int prepareRenderSlotForInsert(int desiredIndex, out int affectedStart, out int affectedCount, out bool renderSlotAdded)
	{
		int oldCount = mRenderRegistry.Count;
		int desired = Mathf.Clamp(desiredIndex, 0, oldCount);
		renderSlotAdded = false;
		if (desired < oldCount && mRenderRegistry[desired] == null)
		{
			mTombstoneCount = Mathf.Max(0, mTombstoneCount - 1);
			affectedStart = desired;
			affectedCount = 1;
			return desired;
		}
		if (desired > 0 && mRenderRegistry[desired - 1] == null)
		{
			mTombstoneCount = Mathf.Max(0, mTombstoneCount - 1);
			affectedStart = desired - 1;
			affectedCount = 1;
			return desired - 1;
		}
		int holeIndex = -1;
		for (int i = desired; i < oldCount; ++i)
		{
			if (mRenderRegistry[i] == null)
			{
				holeIndex = i;
				break;
			}
		}
		if (holeIndex >= 0)
		{
			for (int i = holeIndex; i > desired; --i)
			{
				mRenderRegistry[i] = mRenderRegistry[i - 1];
				if (mRenderRegistry[i] != null)
				{
					mRenderRegistry[i].setRenderOrderIndex(i);
				}
			}
			mRenderRegistry[desired] = null;
			mTombstoneCount = Mathf.Max(0, mTombstoneCount - 1);
			affectedStart = desired;
			affectedCount = holeIndex - desired + 1;
			return desired;
		}
		mRenderRegistry.Add(null);
		renderSlotAdded = true;
		for (int i = oldCount; i > desired; --i)
		{
			mRenderRegistry[i] = mRenderRegistry[i - 1];
			if (mRenderRegistry[i] != null)
			{
				mRenderRegistry[i].setRenderOrderIndex(i);
			}
		}
		mRenderRegistry[desired] = null;
		affectedStart = desired;
		affectedCount = oldCount - desired + 1;
		return desired;
	}
	protected void updateRenderOrderIndices(int start, int count)
	{
		int end = Mathf.Min(start + count, mRenderRegistry.Count);
		for (int i = Mathf.Max(start, 0); i < end; ++i)
		{
			FastUIRenderElement element = mRenderRegistry[i];
			if (element != null)
			{
				element.setRenderOrderIndex(i);
			}
		}
	}
	// 根据真实Hierarchy顺序查找插入位置，比较逻辑集中在FastUIHierarchyOrderComparer。
	protected int findInsertIndex(Transform target)
	{
		int count = mRenderRegistry.Count;
		if (target == null || count == 0)
		{
			return count;
		}
		int lastIndex = count - 1;
		while (lastIndex >= 0 && mRenderRegistry[lastIndex] == null)
		{
			--lastIndex;
		}
		if (lastIndex < 0)
		{
			return 0;
		}
		FastUIRenderElement lastElement = mRenderRegistry[lastIndex];
		if (mHierarchyComparer.compare(target, lastElement.transform) > 0)
		{
			return lastIndex + 1;
		}
		int firstIndex = 0;
		while (firstIndex < count && mRenderRegistry[firstIndex] == null)
		{
			++firstIndex;
		}
		if (firstIndex >= count)
		{
			return 0;
		}
		FastUIRenderElement firstElement = mRenderRegistry[firstIndex];
		if (mHierarchyComparer.compare(target, firstElement.transform) <= 0)
		{
			return firstIndex;
		}
		for (int i = firstIndex + 1; i <= lastIndex; ++i)
		{
			FastUIRenderElement other = mRenderRegistry[i];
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
		FastUIRangeUtility.addRange(mIndexDirtyRanges, start, count, mRenderRegistry.Count);
	}
	protected void addBatchDirtyRange(int start, int count)
	{
		FastUIRangeUtility.addRange(mBatchDirtyRanges, start, count, mRenderRegistry.Count);
	}
	protected int buildMergedRenderRanges(FastUIRangeData_ECSList source)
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
	protected void markTransformRangesDirty()
	{
		mTransformRanges?.markDirty();
		clearBulkPositionSlotPlans();
	}
	protected void clearBulkPositionSlotPlans()
	{
		foreach (KeyValuePair<Transform, BulkPositionSlotPlan> pair in mBulkPositionSlotPlans)
		{
			pair.Value?.dispose();
		}
		mBulkPositionSlotPlans.Clear();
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
			mTransformRanges.rebuild(mRenderRegistry.getElements(), this, transform);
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
	// FastUIVisibility/FastUIRenderElement已经绑定到当前Canvas，运行期显隐不重复扫描父链校验Canvas归属。
	public void setVisibilityRootVisible(RectTransform root, bool visible)
	{
		ensureECSCollections();
		mVisibility.setManagedVisible(root, visible);
	}
	public void removeVisibilityRoot(Transform root)
	{
		if (mDestroying || root == null)
		{
			return;
		}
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
	protected bool rebuildVisibilityRanges(bool forceIndexMode, ref FastUIFrameStats stats)
	{
		ensureTransformRanges();
		return mVisibility.rebuild(this, transform, mRenderRegistry.getElements(), mTransformRanges, mIndexDirtyRanges, forceIndexMode, mVisibilityIndexThreshold, ref stats);
	}
	protected bool hasSOARenderGroups() { return mSOARenderSystem != null && mSOARenderSystem.getGroupCount() > 0; }
	public void registerSOARenderGroup(FastSOARenderGroup group)
	{
		if (mDestroying || group == null)
		{
			return;
		}
		ensureECSCollections();
		int oldCount = mSOARenderSystem.getGroupCount();
		mSOARenderSystem.register(group);
		if (mSOARenderSystem.getGroupCount() != oldCount)
		{
			markSOAStructureDirty();
		}
	}
	public void unregisterSOARenderGroup(FastSOARenderGroup group)
	{
		if (mDestroying || group == null || mSOARenderSystem == null)
		{
			return;
		}
		int oldCount = mSOARenderSystem.getGroupCount();
		mSOARenderSystem.unregister(group);
		if (mSOARenderSystem.getGroupCount() != oldCount)
		{
			markSOAStructureDirty();
		}
	}
	public void markSOAStructureDirty()
	{
		if (mDestroying)
		{
			return;
		}
		mFullDrawStructureDirty = true;
		markTransformRangesDirty();
		mVisibility?.markStructureChanged();
	}
	public bool tryGetTransformRenderRange(Transform root, out int renderStart, out int renderCount)
	{
		if (root == null)
		{
			renderStart = -1;
			renderCount = 0;
			return false;
		}
		ensureTransformRanges();
		return mTransformRanges.tryGetRange(root, out renderStart, out renderCount);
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
	public int getClipHierarchyNodeCount()
	{
		ensureECSCollections();
		return mClipSystem.getLastHierarchyNodeCount();
	}
	public int getClipCullOutsideCount() { return mClipSystem != null ? mClipSystem.getClipCullOutsideCount() : 0; }
	public void markClipCullBoundsDirty() { mClipSystem?.markClipBoundsDirty(); }
	public void patchClipCullState(int renderIndex, bool outside)
	{
		if (renderIndex < 0 || mMeshRenderer == null)
		{
			return;
		}
		mMeshRenderer.patchBatchElementClipCullState(renderIndex, outside);
	}
	public bool tryGetClipCullGeometryBounds(FastUIRenderElement element, out FastUISpatialBoundsData bounds)
	{
		bounds = default;
		if (element == null || element.getCanvas() != this || mMeshRenderer == null)
		{
			return false;
		}
		int slot = element.getVertexSlot();
		if (slot < 0)
		{
			return false;
		}
		if (element is FastText)
		{
			int activeVertexCount = mMeshRenderer.getSimpleTextActiveVertexCount(slot);
			if (activeVertexCount > 0)
			{
				return mMeshRenderer.tryGetGeometryBounds(slot, activeVertexCount, out bounds);
			}
		}
		return mMeshRenderer.tryGetGeometryBounds(slot, out bounds);
	}
	public void registerRectMask(FastRectMask2D clip)
	{
		if (mDestroying || clip == null)
		{
			return;
		}
		ensureECSCollections();
		mClipSystem.register(clip);
	}
	public void unregisterRectMask(FastRectMask2D clip)
	{
		if (mDestroying || clip == null)
		{
			return;
		}
		ensureECSCollections();
		mClipSystem.unregister(clip);
	}
	public void markClipStructureDirty() { mClipSystem?.markStructureDirty(); }
	protected bool refreshFrameClipCull()
	{
		if (mClipSystem == null || mMeshRenderer == null || !mMeshRenderer.getCompactIndexMode())
		{
			return false;
		}
		ensureTransformRanges();
		return mClipSystem.refreshCull(mRenderRegistry.getElements(), this, mTransformRanges, true, mFullDrawStructureDirty);
	}
	protected void refreshFrameClipStructure(ref FastUIFrameStats stats)
	{
		if (mClipSystem == null || !mClipSystem.isStructureDirty())
		{
			return;
		}
		// Clip直接复用TransformRange的DFS Node/ParentIndex，避免再次解析整棵Transform层级。
		ensureTransformRanges();
		long startTick = System.Diagnostics.Stopwatch.GetTimestamp();
		int scanCount;
		using (CLIP_STRUCTURE_MARKER.Auto())
		{
			scanCount = mClipSystem.refreshStructure(mRenderRegistry.getElements(), this, mTransformRanges, mFullDrawStructureDirty);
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
		scheduleDeferredStructure(true);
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
			mDirtyVertexSlots = new Int_ECSList(256);
			mDirtyTextVertexSlots = new Int_ECSList(128);
			mVertexSlotRuntimeECS = new FastUIVertexSlotRuntimeData_ECSList(256);
			mSimpleTextBatchWorkECS = new FastUITextBatchWorkData_ECSList(128);
			mPersistentTextGlyphECS = new FastUITextSimpleGlyphData_ECSList(2048);
			mTransformPositionBatchECS = new FastUITransformPositionBatchData_ECSList(128);
			mTransformRanges = new FastUITransformRangeSystem(256);
			mHierarchyComparer = new FastUIHierarchyOrderComparer(transform);
			mIndexDirtyRanges = new FastUIRangeData_ECSList(64);
			mBatchDirtyRanges = new FastUIRangeData_ECSList(64);
			mBatchDrawDirtyRanges = new FastUIRangeData_ECSList(64);
			mMergedRenderRanges = new FastUIRangeData_ECSList(64);
			mVisibility = new FastUIVisibilitySystem(64);
			mClipSystem = new FastUIClipSystem();
			mSOARenderSystem = new FastUISOARenderSystem(this);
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
		clearBulkPositionSlotPlans();
		mDirtyVertexSlots?.Dispose();
		mDirtyVertexSlots = null;
		mDirtyTextVertexSlots?.Dispose();
		mDirtyTextVertexSlots = null;
		mVertexSlotRuntimeECS?.Dispose();
		mVertexSlotRuntimeECS = null;
		mSimpleTextBatchWorkECS?.Dispose();
		mSimpleTextBatchWorkECS = null;
		mPersistentTextGlyphECS?.Dispose();
		mPersistentTextGlyphECS = null;
		mTransformPositionBatchECS?.Dispose();
		mTransformPositionBatchECS = null;
		mTransformPositionBatchDepth = 0;
		mRenderRegistry.clearVertexSlotOwners();
		mTransformRanges?.dispose();
		mTransformRanges = null;
		mHierarchyComparer = null;
		mIndexDirtyRanges?.Dispose();
		mIndexDirtyRanges = null;
		mBatchDirtyRanges?.Dispose();
		mBatchDirtyRanges = null;
		mBatchDrawDirtyRanges?.Dispose();
		mBatchDrawDirtyRanges = null;
		mMergedRenderRanges?.Dispose();
		mMergedRenderRanges = null;
		mVisibility?.dispose();
		mVisibility = null;
		mClipSystem?.dispose();
		mClipSystem = null;
		mSOARenderSystem?.dispose();
		mSOARenderSystem = null;
		mInitialStoragePrewarmDone = false;
		mECSCollectionsInitialized = false;
	}
	protected void OnDestroy()
	{
#if UNITY_EDITOR
		unregisterEditorSceneViewHook();
		if (mEditorPreviewRefreshQueued)
		{
			EditorApplication.delayCall -= refreshEditorPreviewDelayed;
			mEditorPreviewRefreshQueued = false;
		}
#endif
		mDestroying = true;
		mHierarchySuspended = false;
		mHierarchyResumePending = false;
#if UNITY_EDITOR
		mEditorGPUBufferValidationPending = false;
#endif
		unregisterDomainUnloadHook();
		for (int i = 0; i < mRenderRegistry.Count; ++i)
		{
			FastUIRenderElement element = mRenderRegistry[i];
			if (element != null && element.getCanvas() == this)
			{
				element.setVertexSlot(-1);
				element.setRenderOrderIndex(-1);
				element.setCanvasRenderRange(-1, 1);
			}
		}
		mRenderRegistry.Clear();
		disposeECSCollections();
		mTMPVertexLayoutElementCount = 0;
		disposeLeafPositionDeltaECS();
		mPendingLeafPositionDeltaCount = 0;
		mMeshRenderer?.destroyRenderer();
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
		// 已初始化后直接返回，避免每个Element注册/状态查询都重复进入ensureECSCollections。
		if (mInitialized)
		{
			return;
		}
		ensureECSCollections();
		GameObject rootObject = new("FastUIRenderRoot");
		rootObject.hideFlags = HideFlags.HideAndDontSave;
		rootObject.layer = gameObject.layer;
		mRenderRoot = rootObject.transform;
		mRenderRoot.SetParent(transform, false);
		mRenderOriginOffset = Vector3.zero;
		mRenderRoot.localPosition = Vector3.zero;
		mRenderRoot.localRotation = Quaternion.identity;
		mRenderRoot.localScale = Vector3.one;
		mMeshRenderer = rootObject.AddComponent<FastUIMeshRenderer>();
		mMeshRenderer.init(this);
		mMeshRenderer.setRenderVisible(mRenderVisible && isActiveAndEnabled);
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
