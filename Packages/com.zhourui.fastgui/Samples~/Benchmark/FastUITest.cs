using Unity.Profiling;
using TMPro;
using UnityEngine;

// FastUI Benchmark主控制器。
// 负责测试状态机、Warmup/Sample调度和采样累计；场景Mutation与结果输出分别交给独立对象。

[DefaultExecutionOrder(1000)]
public class FastUITest : MonoBehaviour
{

	protected static readonly ProfilerMarker TEST_UPDATE_MARKER = new("FastUI.Test.StructureMutation");
	protected static readonly double TICK_TO_MS = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
	protected static readonly FastUIStructureTestMode[] TEST_CASES =
	{
		FastUIStructureTestMode.StaticSingleBatch,
		FastUIStructureTestMode.Move1,
		FastUIStructureTestMode.Color1,
		FastUIStructureTestMode.UV1,
		FastUIStructureTestMode.ToggleEnabled1,
		FastUIStructureTestMode.ToggleTexture1,
		FastUIStructureTestMode.ToggleTexture100Contiguous,
		FastUIStructureTestMode.SubMeshVisibilityFirstChanged1,
		FastUIStructureTestMode.SubMeshVisibilityMiddleChanged2,
		FastUIStructureTestMode.ToggleTexture100Sparse,
		FastUIStructureTestMode.ToggleMaterial1,
		FastUIStructureTestMode.ToggleActive1,
		FastUIStructureTestMode.ToggleActive100,
		FastUIStructureTestMode.ToggleGroupActive100,
		FastUIStructureTestMode.ToggleWindowActive10000,
		FastUIStructureTestMode.ToggleVisible1,
		FastUIStructureTestMode.ToggleCull1,
		FastUIStructureTestMode.ToggleGroupVisible100,
		FastUIStructureTestMode.ToggleWindowVisible10000,
		FastUIStructureTestMode.MoveGroup100,
		FastUIStructureTestMode.MoveWindow10000,
		FastUIStructureTestMode.RotateGroup100,
		FastUIStructureTestMode.RotateWindow10000,
		FastUIStructureTestMode.ScaleWindow10000,
		FastUIStructureTestMode.ChangeSibling1,
		FastUIStructureTestMode.DynamicCreateDestroy1,
		FastUIStructureTestMode.StaticMultiBatch,
		FastUIStructureTestMode.MoveLeaves1000MultiBatch,
		FastUIStructureTestMode.PositionDeltaMutationSplit1000,
		FastUIStructureTestMode.DuplicateDirty1x1000,
		FastUIStructureTestMode.DuplicateDirty10x100,
		FastUIStructureTestMode.DuplicateDirty100x10,
		FastUIStructureTestMode.DuplicateDirty1000x1,
		FastUIStructureTestMode.DynamicSpatialStaticInterval0,
		FastUIStructureTestMode.DynamicSpatialStaticInterval1,
		FastUIStructureTestMode.DynamicSpatialStaticInterval4,
		FastUIStructureTestMode.DynamicSpatialStaticInterval8,
		FastUIStructureTestMode.DynamicSpatialOverlapInterval8,
		FastUIStructureTestMode.DynamicSpatialHiddenFallbackInterval8,
		FastUIStructureTestMode.DynamicSpatialSteadyInterval4,
		FastUIStructureTestMode.DynamicSpatialMoveStableInterval4,
		FastUIStructureTestMode.DynamicSpatialRunOrderWindowInterval4,
		FastUIStructureTestMode.DynamicSpatialMoveCrossInterval1,
		FastUIStructureTestMode.DynamicSpatialMoveCrossMiddleInterval1,
		FastUIStructureTestMode.DynamicSpatialTexture1Interval4,
		FastUIStructureTestMode.DynamicSpatialMaterial1Interval4,
		FastUIStructureTestMode.DynamicSpatialStrictMergeLeftInterval4,
		FastUIStructureTestMode.DynamicSpatialStrictMergeRightInterval4,
		// 先跑Topology，让首次Simple->Sliced容量增长也在Warmup阶段真实经过Local Capacity Patch。
		FastUIStructureTestMode.FastImageTopologySimpleSliced,
		FastUIStructureTestMode.FastImageSimple,
		FastUIStructureTestMode.FastImageSliced,
		FastUIStructureTestMode.FastImageSlicedNoCenter,
		FastUIStructureTestMode.FastImageTiled,
		FastUIStructureTestMode.FastImageFilledHorizontal,
		FastUIStructureTestMode.FastImageFilledVertical,
		FastUIStructureTestMode.FastImageRadial90,
		FastUIStructureTestMode.FastImageRadial180,
		FastUIStructureTestMode.FastImageRadial360,
		FastUIStructureTestMode.FastImageFillAmountAnimation,
		FastUIStructureTestMode.FastClipRawInset,
		FastUIStructureTestMode.FastClipRawOutside,
		FastUIStructureTestMode.FastClipNested,
		FastUIStructureTestMode.FastClipMoveLeaf,
		FastUIStructureTestMode.FastClipFastImageSliced,
	};
	public Texture mTextureA;
	public Texture mTextureB;
	public Material mMaterialA;
	public Material mMaterialB;
	public TMP_FontAsset mTextBenchmarkFont;
	public int mGroupCount = 100;
	public int mItemsPerGroup = 100;
	public int mGroupColumnCount = 10;
	public int mItemColumnCount = 10;
	public Vector2 mItemSize = new(20.0f, 20.0f);
	public Vector2 mInterval = new(22.0f, 22.0f);
	public bool mAutoBenchmark = true;
	public float mStartDelay = 1.0f;
	public float mWarmupTime = 1.0f;
	public float mSampleTime = 2.0f;
	public float mMoveAmplitude = 8.0f;
	public string mCppCompilerConfigurationTag = "Master";
	protected FastCanvas mCanvas;
	protected RectTransform mWindow;
	protected FastUIVisibility mWindowVisibility;
	protected RectTransform[] mGroups;
	protected FastUIVisibility[] mGroupVisibility;
	protected FastRawImage[] mImages;
	protected Vector3[] mImageBasePositions;
	protected RectTransform[] mImageRects;
	protected Vector3[] mMutationOldPositions;
	protected FastUIBenchmarkResult[] mResults;
	protected GameObject mDynamicObject;
	protected int mTotalImageCount;
	protected FastUIBenchmarkPhase mPhase = FastUIBenchmarkPhase.Waiting;
	protected int mCaseIndex = -1;
	protected float mReadyTime;
	protected float mPhaseStartTime;
	protected bool mToggleState;
	protected double mLastMutationMS;
	protected double mLastRectWriteMS;
	protected double mLastNotifyMS;
	protected int mSampleFrameCount;
	protected double mMutationTotalMS;
	protected double mMutationMaxMS;
	protected double mCanvasTotalMS;
	protected double mCanvasMaxMS;
	protected double mVertexBuildTotalMS;
	protected double mVertexUploadTotalMS;
	protected double mPositionUploadTotalMS;
	protected double mColorUploadTotalMS;
	protected double mUVUploadTotalMS;
	protected double mIndexBuildTotalMS;
	protected double mIndexUploadTotalMS;
	protected double mBatchBuildTotalMS;
	protected double mBatchPatchRunsTotalMS;
	protected double mBatchDrawRunsTotalMS;
	protected double mBatchDescriptorTotalMS;
	protected double mBatchSubMeshApplyTotalMS;
	protected double mBatchMaterialApplyTotalMS;
	protected double mBatchTextureApplyTotalMS;
	protected double mBatchFusedDirectTotalMS;
	protected double mDynamicBatchTotalMS;
	protected long mDynamicBatchIntervalTotal;
	protected long mDynamicBatchActiveFrameTotal;
	protected long mDynamicBatchBuildTotal;
	protected long mDynamicBatchCandidateTotal;
	protected long mDynamicBatchOverlapCheckTotal;
	protected long mDynamicBatchReorderTotal;
	protected long mDynamicBatchMovedElementTotal;
	protected long mDynamicBatchOrderChangedFrameTotal;
	protected long mDynamicBatchFullIndexRebuildTotal;
	protected long mDynamicBatchDirtyRangeTotal;
	protected long mDynamicBatchBoundsUpdateTotal;
	protected long mDynamicBatchStrictElementScanTotal;
	protected long mDynamicBatchStrictRunRebuildTotal;
	protected long mDynamicBatchRunOrderBuildTotal;
	protected long mDynamicBatchLocalRunOrderRefreshTotal;
	protected long mDynamicBatchLocalRunOrderSourceRunTotal;
	protected long mDynamicBatchLocalRunOrderOrderRunTotal;
	protected long mDynamicBatchLocalRunOrderFallbackTotal;
	protected long mDynamicBatchLocalRunOrderDecisionChangeTotal;
	protected long mDynamicBatchLocalRunOrderEntryMoveTotal;
	protected long mDynamicBatchRunOrderListVisitTotal;
	protected long mDynamicBatchRunOrderReindexTotal;
	protected long mDynamicBatchLocalDrawOrderRunTotal;
	protected long mDynamicBatchLocalDrawOrderMemberTotal;
	protected long mDynamicBatchFullDrawOrderMemberTotal;
	protected long mDynamicBatchFullDrawOrderReuseTotal;
	protected long mDynamicBatchFullDrawOrderEquivalenceRunCheckTotal;
	protected long mDynamicBatchPatchedDrawTotal;
	protected long mDynamicBatchIndexPatchTotal;
	protected long mDynamicBatchFullSpatialRebuildTotal;
	protected long mDynamicBatchLocalStrictPatchTotal;
	protected long mDynamicBatchLocalStrictMemberScanTotal;
	protected long mDynamicBatchLocalStrictRunRemoveTotal;
	protected long mDynamicBatchLocalStrictRunAddTotal;
	protected long mDynamicBatchLocalStrictFallbackTotal;
	protected long mDynamicBatchLocalBatchPatchTotal;
	protected long mDynamicBatchLocalBatchPatchDrawTotal;
	protected long mDynamicBatchLocalBatchBoundaryRemoveTotal;
	protected long mDynamicBatchLocalBatchBoundaryAddTotal;
	protected long mDynamicBatchFullBatchRunRebuildTotal;
	protected long mDynamicBatchFullBatchRunReuseTotal;
	protected long mDynamicBatchFullBatchSourceRunTotal;
	protected long mDynamicBatchFullBatchElementScanTotal;
	protected double mRangeRebuildTotalMS;
	protected double mVisibilityBuildTotalMS;
	protected double mHierarchyResumeTotalMS;
	protected long mHierarchyResumeScanTotal;
	protected long mHierarchyResumeActiveChangedTotal;
	protected long mHierarchyResumeVertexChangedTotal;
	protected double mClipStructureTotalMS;
	protected long mClipStructureRefreshTotal;
	protected long mClipStructureScanTotal;
	protected double mMatrixFastTotalMS;
	protected long mMatrixFastElementTotal;
	protected long mBatchRebuildTotal;
	protected long mBatchDirtyRangeTotal;
	protected long mBatchExpandedRangeTotal;
	protected long mBatchScannedElementTotal;
	protected long mBatchBoundaryRebuildTotal;
	protected long mBatchLinearMergeRunTotal;
	protected long mBatchPreviousKeyScanTotal;
	protected long mBatchBoundarySearchTotal;
	protected long mBatchCursorAdvanceTotal;
	protected long mBatchBoundaryRefreshTotal;
	protected long mBatchCursorRefreshTotal;
	protected long mBatchAdaptiveEstimatedScanTotal;
	protected long mBatchDirectDrawFrameTotal;
	protected long mBatchHiddenDrawFrameTotal;
	protected long mBatchDirectDrawRunTotal;
	protected long mBatchFusedDirectFrameTotal;
	protected long mBatchFusedDirectRunTotal;
	protected long mLeafPositionDeltaFastElementTotal;
	protected long mLeafPositionDeltaParentResolveTotal;
	protected long mLeafPositionDeltaMatrixBuildTotal;
	protected long mLeafPositionDeltaQueueTotal;
	protected double mLeafPositionDeltaQueueApplyTotalMS;
	protected long mLeafPositionDeltaQueueCapacityTotal;
	protected long mLeafPositionDeltaQueueGrowTotal;
	protected long mPositionDeltaDirectFrameTotal;
	protected long mPositionDeltaPackedFrameTotal;
	protected long mPositionDeltaAdaptiveEstimatedTotal;
	protected long mPositionDeltaDirectElementTotal;
	protected long mPositionDeltaPackedElementTotal;
	protected long mPositionDirtyRangeEmitTotal;
	protected double mRectWriteTotalMS;
	protected double mNotifyTotalMS;
	protected long mFastPositionNotifyTotal;
	protected long mDirtySlotQueueAppendTotal;
	protected long mDirtySlotDuplicateSkipTotal;
	protected long mPositionDeltaDuplicateFastTotal;
	protected long mChangedSubMeshSlotTotal;
	protected long mSubMeshApplyCallTotal;
	protected long mSubMeshPartialApplyCallTotal;
	protected long mSubMeshBulkApplyCallTotal;
	protected long mSubMeshDescriptorApplyTotal;
	protected long mMaterialApplyCallTotal;
	protected long mPropertyBlockApplyCallTotal;
	protected long mRebuiltVertexTotal;
	protected long mUploadedVertexTotal;
	protected long mVertexUploadCallTotal;
	protected long mUploadedPositionTotal;
	protected long mUploadedColorTotal;
	protected long mUploadedUVTotal;
	protected long mUploadedIndexTotal;
	protected long mIndexUploadCallTotal;
	protected long mBatchCountTotal;
	protected int mBatchCountMax;
	protected int mSubMeshCapacityMax;
	protected long mRenderElementTotal;
	protected long mActiveElementTotal;
	protected long mRenderOrderSlotTotal;
	protected long mTombstoneTotal;
	protected long mHiddenRootTotal;
	protected long mHiddenRangeTotal;
	protected long mClipRootTotal;
	protected long mClippedElementTotal;
	protected long mClipAppliedElementTotal;
	protected long mClipApplyTotal;
	protected long mSlotCountTotal;
	protected int mSlotCapacityMax;
	protected int mIndexRebuildCount;
	protected int mBatchRebuildFrameCount;
	protected int mVisibilityRebuildFrameCount;
	protected int mVertexResizeCount;
	protected int mIndexResizeCount;

	protected FastUIBenchmarkCaseExecutor mCaseExecutor;
	protected FastUIBenchmarkReporter mReporter;
	protected bool mCachedPositionFastAPIValidation;
	protected bool mCachedPositionExternalNotifyValidation;

	// 创建固定Benchmark场景并记录运行环境，之后由Update/LateUpdate状态机逐Case执行。
	protected void Start()
	{
		QualitySettings.vSyncCount = 0;
		Application.targetFrameRate = -1;
		mGroupCount = Mathf.Max(mGroupCount, 1);
		mItemsPerGroup = Mathf.Max(mItemsPerGroup, 1);
		mGroupColumnCount = Mathf.Max(mGroupColumnCount, 1);
		mItemColumnCount = Mathf.Max(mItemColumnCount, 1);
		mTotalImageCount = mGroupCount * mItemsPerGroup;
		mGroups = new RectTransform[mGroupCount];
		mGroupVisibility = new FastUIVisibility[mGroupCount];
		mImages = new FastRawImage[mTotalImageCount];
		mImageBasePositions = new Vector3[mTotalImageCount];
		mImageRects = new RectTransform[mTotalImageCount];
		mMutationOldPositions = new Vector3[mTotalImageCount];
		mResults = new FastUIBenchmarkResult[TEST_CASES.Length];
		createHierarchy();
		validateCachedPositionProductionContract();
		mCaseExecutor = new FastUIBenchmarkCaseExecutor(mCanvas, mWindow, mWindowVisibility, mGroups, mGroupVisibility, mImages, mImageBasePositions,
			mImageRects, mMutationOldPositions, mTextureA, mTextureB, mMaterialA, mMaterialB, mGroupCount, mItemsPerGroup, mItemColumnCount,
			mItemSize, mInterval, mMoveAmplitude);
		mReporter = new FastUIBenchmarkReporter(mResults, mCanvas, mWindow, mCppCompilerConfigurationTag, mTextBenchmarkFont,
			mCachedPositionFastAPIValidation, mCachedPositionExternalNotifyValidation);
		mReadyTime = Time.realtimeSinceStartup + Mathf.Max(mStartDelay, 0.0f);
		if (mAutoBenchmark)
		{
			Debug.Log("[FastUI V50 FastClip Benchmark] 已创建" + mTotalImageCount + "个FastRawImage,开始运行正式生产路径回归测试.");
			Debug.Log("[FastUI V50 FastClip Benchmark] Runtime:" + Application.unityVersion + " | Platform:" + Application.platform +
				" | Editor:" + Application.isEditor + " | VSync:" + QualitySettings.vSyncCount + " | TargetFPS:" + Application.targetFrameRate +
				" | ScriptingBackend:" + getScriptingBackendName() + " | CppConfigurationTag:" + getCppCompilerConfigurationTag() + " | Architecture:" +
				getArchitectureName() + " | DevelopmentBuild:" + Debug.isDebugBuild + " | WindowRenderBoundary:" +
				(mCanvas != null && mCanvas.transform == mWindow));
			FastUIMeshRenderer renderer = mCanvas.getMeshRenderer();
			Debug.Log("[FastUI V50 FastClip Benchmark] EasyECS Position Backend:" + renderer.getPositionBackendName() + " | Reason:" +
				renderer.getPositionBackendReason() + " | Unsafe:" + renderer.isPositionUnsafeBackend());
			Debug.Log(
				"[FastUI V50 FastClip Benchmark] EasyECS PositionDelta Backend:" +
				renderer.getPositionDeltaBackendName() + " | Reason:" + renderer.getPositionDeltaBackendReason() +
				" | Unsafe:" + renderer.isPositionDeltaUnsafeBackend()
			);
			Debug.Log("[FastUI V50 FastClip Benchmark] EasyECS DynamicRunDecision Backend:" + renderer.getDynamicRunDecisionBackendName() +
				" | Reason:" + renderer.getDynamicRunDecisionBackendReason() + " | Unsafe:" + renderer.isDynamicRunDecisionUnsafeBackend());
			Debug.Log("[FastUI V50 FastClip Benchmark] EasyECS Int/Bool/Range:" + renderer.getIntBackendName() + "/" +
				renderer.getBoolBackendName() + "/" + renderer.getRangeBackendName() + " | Unsafe:" + renderer.isIntUnsafeBackend() + "/" +
				renderer.isBoolUnsafeBackend() + "/" + renderer.isRangeUnsafeBackend());
			Debug.Log(
				"[FastUI V50 FastClip Benchmark] EasyECS Color/UV/GeometryRange:" +
				renderer.getColorBackendName() + "/" + renderer.getUVBackendName() + "/" + renderer.getGeometryRangeBackendName() +
				" | Unsafe:" + renderer.isColorUnsafeBackend() + "/" + renderer.isUVUnsafeBackend() + "/" +
				renderer.isGeometryRangeUnsafeBackend()
			);
			Debug.Log("[FastUI V50 FastClip Benchmark] EasyECS BatchRun/SpatialRun/DrawRun/SubMeshDescriptor:" +
				renderer.getBatchRunBackendName() + "/" + renderer.getSpatialRunBackendName() + "/" + renderer.getDrawRunBackendName() + "/" +
				renderer.getSubMeshDescriptorBackendName() + " | Unsafe:" + renderer.isBatchRunUnsafeBackend() + "/" + renderer.isSpatialRunUnsafeBackend() +
					"/" +
				renderer.isDrawRunUnsafeBackend() + "/" + renderer.isSubMeshDescriptorUnsafeBackend());
			Debug.Log(
				"[FastUI V50 FastClip Benchmark] EasyECS TransformNode Backend:" +
				mCanvas.getTransformNodeBackendName() + " | Reason:" + mCanvas.getTransformNodeBackendReason() +
				" | Unsafe:" + mCanvas.isTransformNodeUnsafeBackend()
			);
			Debug.Log("[FastUI V50 FastClip Benchmark] PositionDelta Adaptive阈值:Count>=" + mCanvas.getPositionDeltaPackedQueueMinCount() +
				"使用PackedQueue,否则Direct.");
			Debug.Log(
				"[FastUI V50 FastClip Benchmark] Unsafe边界:FastUIMeshRenderer调用侧0个unsafe方法," +
				"PositionDelta Queue使用EasyECS Direct Column;NativeArray零拷贝转换集中在FastUINativeArrayBridge."
			);
			bool allRuntimeStructUnsafe =
				renderer.isPositionUnsafeBackend() &&
				renderer.isPositionDeltaUnsafeBackend() &&
				renderer.isDynamicRunDecisionUnsafeBackend() &&
				renderer.isIntUnsafeBackend() &&
				renderer.isBoolUnsafeBackend() &&
				renderer.isRangeUnsafeBackend() &&
				renderer.isColorUnsafeBackend() &&
				renderer.isUVUnsafeBackend() &&
				renderer.isGeometryRangeUnsafeBackend() &&
				renderer.isBatchRunUnsafeBackend() &&
				renderer.isSpatialRunUnsafeBackend() &&
				renderer.isDrawRunUnsafeBackend() &&
				renderer.isSubMeshDescriptorUnsafeBackend() &&
				mCanvas.isTransformNodeUnsafeBackend();
			if (!allRuntimeStructUnsafe)
			{
				Debug.LogError(
					"[FastUI V50 FastClip Benchmark] Runtime struct ECS存在非Unsafe Backend,停止自动Benchmark." +
					"请确认FastUI.asmdef的Allow Unsafe Code已开启并使用EasyECS 1.1.0."
				);
				mAutoBenchmark = false;
			}
		}
	}
	protected void createHierarchy()
	{
		GameObject windowObject = new("FastUIWindow", typeof(RectTransform));
		mWindow = windowObject.GetComponent<RectTransform>();
		mWindow.SetParent(transform, false);
		mCanvas = windowObject.AddComponent<FastCanvas>();
		mCanvas.setDefaultMaterial(mMaterialA);
		mCanvas.setSortingLayer("Default");
		mCanvas.setSortingOrder(0);
		mWindowVisibility = windowObject.AddComponent<FastUIVisibility>();
		mWindow.anchorMin = new Vector2(0.5f, 0.5f);
		mWindow.anchorMax = new Vector2(0.5f, 0.5f);
		mWindow.pivot = new Vector2(0.5f, 0.5f);
		mWindow.localPosition = Vector3.zero;
		int itemRowCount = Mathf.CeilToInt((float)mItemsPerGroup / mItemColumnCount);
		float groupWidth = mItemColumnCount * mInterval.x;
		float groupHeight = itemRowCount * mInterval.y;
		int fastImageIndex = mTotalImageCount >> 1;
		for (int groupIndex = 0; groupIndex < mGroupCount; ++groupIndex)
		{
			GameObject groupObject = new("Group_" + groupIndex, typeof(RectTransform));
			RectTransform group = groupObject.GetComponent<RectTransform>();
			group.SetParent(mWindow, false);
			group.anchorMin = new Vector2(0.5f, 0.5f);
			group.anchorMax = new Vector2(0.5f, 0.5f);
			group.pivot = new Vector2(0.5f, 0.5f);
			int groupX = groupIndex % mGroupColumnCount;
			int groupY = groupIndex / mGroupColumnCount;
			group.localPosition = new Vector3(groupX * groupWidth, -groupY * groupHeight, 0.0f);
			mGroups[groupIndex] = group;
			mGroupVisibility[groupIndex] = groupObject.AddComponent<FastUIVisibility>();
			for (int itemIndex = 0; itemIndex < mItemsPerGroup; ++itemIndex)
			{
				int imageIndex = groupIndex * mItemsPerGroup + itemIndex;
				GameObject itemObject = new("FastRawImage_" + imageIndex, typeof(RectTransform));
				RectTransform rect = itemObject.GetComponent<RectTransform>();
				rect.SetParent(group, false);
				rect.anchorMin = new Vector2(0.5f, 0.5f);
				rect.anchorMax = new Vector2(0.5f, 0.5f);
				rect.pivot = new Vector2(0.5f, 0.5f);
				rect.sizeDelta = mItemSize;
				int itemX = itemIndex % mItemColumnCount;
				int itemY = itemIndex / mItemColumnCount;
				Vector3 itemPosition = new(itemX * mInterval.x, -itemY * mInterval.y, 0.0f);
				rect.localPosition = itemPosition;
				// 中部元素使用FastImage子类。普通Case下它仍是Simple固定Quad，不改变旧基线；专项拓扑Case可以真实覆盖后半段Index搬移。
				FastRawImage image = imageIndex == fastImageIndex ? itemObject.AddComponent<FastImage>() : itemObject.AddComponent<FastRawImage>();
				image.setTexture(mTextureA);
				mImages[imageIndex] = image;
				mImageRects[imageIndex] = rect;
				mImageBasePositions[imageIndex] = itemPosition;
			}
		}
	}
	// V72生产冻结回归：FastUI API负责同步现有位置缓存；外部直接修改RectTransform时必须显式notifyPositionChanged。
	protected void validateCachedPositionProductionContract()
	{
		FastRawImage image = mImages[0];
		RectTransform rect = mImageRects[0];
		Vector3 originalPosition = rect.localPosition;
		image.setLocalPosition(originalPosition + new Vector3(3.25f, -1.75f, 0.0f));
		mCachedPositionFastAPIValidation = validateImagePositionVertices(image, rect);
		Vector3 externalOldPosition = rect.localPosition;
		rect.localPosition = externalOldPosition + new Vector3(-2.5f, 4.0f, 0.0f);
		image.notifyPositionChanged(externalOldPosition);
		mCachedPositionExternalNotifyValidation = validateImagePositionVertices(image, rect);
		image.setLocalPosition(originalPosition);
	}
	protected bool validateImagePositionVertices(FastRawImage image, RectTransform rect)
	{
		Matrix4x4 canvasWorldToLocal = mWindow.worldToLocalMatrix;
		image.getPositionVertices(canvasWorldToLocal, out Vector3 bottomLeft, out Vector3 topLeft, out Vector3 topRight, out Vector3 bottomRight);
		Vector3[] worldCorners = new Vector3[4];
		rect.GetWorldCorners(worldCorners);
		return isPositionEqual(bottomLeft, canvasWorldToLocal.MultiplyPoint3x4(worldCorners[0])) &&
			isPositionEqual(topLeft, canvasWorldToLocal.MultiplyPoint3x4(worldCorners[1])) &&
			isPositionEqual(topRight, canvasWorldToLocal.MultiplyPoint3x4(worldCorners[2])) &&
			isPositionEqual(bottomRight, canvasWorldToLocal.MultiplyPoint3x4(worldCorners[3]));
	}
	protected bool isPositionEqual(Vector3 a, Vector3 b)
	{
		return (a - b).sqrMagnitude <= 0.0001f;
	}
	protected void OnDestroy()
	{
		mCaseExecutor?.dispose();
	}
	protected void Update()
	{
		mLastMutationMS = 0.0;
		mCaseExecutor?.resetFrameTimings();
		if (!mAutoBenchmark || mPhase == FastUIBenchmarkPhase.Waiting || mPhase == FastUIBenchmarkPhase.Complete || mCaseIndex < 0)
		{
			return;
		}
		using (TEST_UPDATE_MARKER.Auto())
		{
			long startTick = System.Diagnostics.Stopwatch.GetTimestamp();
			mCaseExecutor.execute(TEST_CASES[mCaseIndex]);
			mLastMutationMS = (System.Diagnostics.Stopwatch.GetTimestamp() - startTick) * TICK_TO_MS;
			mLastRectWriteMS = mCaseExecutor.getLastRectWriteMS();
			mLastNotifyMS = mCaseExecutor.getLastNotifyMS();
		}
	}
	protected void LateUpdate()
	{
		if (!mAutoBenchmark || mPhase == FastUIBenchmarkPhase.Complete)
		{
			return;
		}
		float now = Time.realtimeSinceStartup;
		if (mPhase == FastUIBenchmarkPhase.Waiting)
		{
			if (now < mReadyTime || mCanvas.getRenderElementCount() != mTotalImageCount || mCanvas.getBatchCount() == 0)
			{
				return;
			}
			beginCase(0);
			return;
		}
		if (mPhase == FastUIBenchmarkPhase.Warmup)
		{
			if (now - mPhaseStartTime >= Mathf.Max(mWarmupTime, 0.0f))
			{
				beginSampling();
			}
			return;
		}
		FastUIFrameStats stats = mCanvas.getLastFrameStats();
		accumulateFrame(stats);
		if (now - mPhaseStartTime >= Mathf.Max(mSampleTime, 0.1f))
		{
			finishCurrentCase();
			int nextCase = mCaseIndex + 1;
			if (nextCase < TEST_CASES.Length)
			{
				beginCase(nextCase);
			}
			else
			{
				finishAll();
			}
		}
	}
	public void restartBenchmark()
	{
		if (!Application.isPlaying || mImages == null)
		{
			return;
		}
		mAutoBenchmark = true;
		mPhase = FastUIBenchmarkPhase.Waiting;
		mCaseIndex = -1;
		mReadyTime = Time.realtimeSinceStartup + Mathf.Max(mStartDelay, 0.0f);
		mCaseExecutor.resetState();
		Debug.Log("[FastUI V50 FastClip Benchmark] 重新开始自动测试");
	}
	// 每个Case先恢复Baseline，并仅配置仍属于测试维度的Dynamic Spatial间隔，再进入Warmup。
	// 已冻结的生产算法不再提供Benchmark强制切换入口，避免历史A/B代码继续污染主流程。
	protected void beginCase(int caseIndex)
	{
		mCaseIndex = caseIndex;
		FastUIStructureTestMode mode = TEST_CASES[mCaseIndex];
		FastUIBenchmarkModeUtility.configureDynamicBatchInterval(mCanvas, mode);
		mCaseExecutor.resetState();
		mCaseExecutor.setupCaseBaseline(mode);
		mToggleState = false;
		mPhase = FastUIBenchmarkPhase.Warmup;
		mPhaseStartTime = Time.realtimeSinceStartup;
		Debug.Log(
			"[FastUI V50 FastClip Benchmark] 开始:" +
			FastUIBenchmarkModeUtility.getModeName(mode) +
			",预热" + mWarmupTime.ToString("F1") + "秒");
	}
	// Warmup完成后清空累计值，只统计正式Sample帧。
	protected void beginSampling()
	{
		clearSample();
		mPhase = FastUIBenchmarkPhase.Sampling;
		mPhaseStartTime = Time.realtimeSinceStartup;
		Debug.Log(
			"[FastUI V50 FastClip Benchmark] 采样:" +
			FastUIBenchmarkModeUtility.getModeName(TEST_CASES[mCaseIndex]) +
			",采样" + mSampleTime.ToString("F1") + "秒");
	}
	protected void clearSample()
	{
		mSampleFrameCount = 0;
		mMutationTotalMS = 0.0;
		mMutationMaxMS = 0.0;
		mCanvasTotalMS = 0.0;
		mCanvasMaxMS = 0.0;
		mVertexBuildTotalMS = 0.0;
		mVertexUploadTotalMS = 0.0;
		mPositionUploadTotalMS = 0.0;
		mColorUploadTotalMS = 0.0;
		mUVUploadTotalMS = 0.0;
		mIndexBuildTotalMS = 0.0;
		mIndexUploadTotalMS = 0.0;
		mBatchBuildTotalMS = 0.0;
		mBatchPatchRunsTotalMS = 0.0;
		mBatchDrawRunsTotalMS = 0.0;
		mBatchDescriptorTotalMS = 0.0;
		mBatchSubMeshApplyTotalMS = 0.0;
		mBatchMaterialApplyTotalMS = 0.0;
		mBatchTextureApplyTotalMS = 0.0;
		mBatchFusedDirectTotalMS = 0.0;
		mDynamicBatchTotalMS = 0.0;
		mDynamicBatchIntervalTotal = 0;
		mDynamicBatchActiveFrameTotal = 0;
		mDynamicBatchBuildTotal = 0;
		mDynamicBatchCandidateTotal = 0;
		mDynamicBatchOverlapCheckTotal = 0;
		mDynamicBatchReorderTotal = 0;
		mDynamicBatchMovedElementTotal = 0;
		mDynamicBatchOrderChangedFrameTotal = 0;
		mDynamicBatchFullIndexRebuildTotal = 0;
		mDynamicBatchDirtyRangeTotal = 0;
		mDynamicBatchBoundsUpdateTotal = 0;
		mDynamicBatchStrictElementScanTotal = 0;
		mDynamicBatchStrictRunRebuildTotal = 0;
		mDynamicBatchRunOrderBuildTotal = 0;
		mDynamicBatchLocalRunOrderRefreshTotal = 0;
		mDynamicBatchLocalRunOrderSourceRunTotal = 0;
		mDynamicBatchLocalRunOrderOrderRunTotal = 0;
		mDynamicBatchLocalRunOrderFallbackTotal = 0;
		mDynamicBatchLocalRunOrderDecisionChangeTotal = 0;
		mDynamicBatchLocalRunOrderEntryMoveTotal = 0;
		mDynamicBatchRunOrderListVisitTotal = 0;
		mDynamicBatchRunOrderReindexTotal = 0;
		mDynamicBatchLocalDrawOrderRunTotal = 0;
		mDynamicBatchLocalDrawOrderMemberTotal = 0;
		mDynamicBatchFullDrawOrderMemberTotal = 0;
		mDynamicBatchFullDrawOrderReuseTotal = 0;
		mDynamicBatchFullDrawOrderEquivalenceRunCheckTotal = 0;
		mDynamicBatchPatchedDrawTotal = 0;
		mDynamicBatchIndexPatchTotal = 0;
		mDynamicBatchFullSpatialRebuildTotal = 0;
		mDynamicBatchLocalStrictPatchTotal = 0;
		mDynamicBatchLocalStrictMemberScanTotal = 0;
		mDynamicBatchLocalStrictRunRemoveTotal = 0;
		mDynamicBatchLocalStrictRunAddTotal = 0;
		mDynamicBatchLocalStrictFallbackTotal = 0;
		mDynamicBatchLocalBatchPatchTotal = 0;
		mDynamicBatchLocalBatchPatchDrawTotal = 0;
		mDynamicBatchLocalBatchBoundaryRemoveTotal = 0;
		mDynamicBatchLocalBatchBoundaryAddTotal = 0;
		mDynamicBatchFullBatchRunRebuildTotal = 0;
		mDynamicBatchFullBatchRunReuseTotal = 0;
		mDynamicBatchFullBatchSourceRunTotal = 0;
		mDynamicBatchFullBatchElementScanTotal = 0;
		mRangeRebuildTotalMS = 0.0;
		mVisibilityBuildTotalMS = 0.0;
		mHierarchyResumeTotalMS = 0.0;
		mHierarchyResumeScanTotal = 0;
		mHierarchyResumeActiveChangedTotal = 0;
		mHierarchyResumeVertexChangedTotal = 0;
		mClipStructureTotalMS = 0.0;
		mClipStructureRefreshTotal = 0;
		mClipStructureScanTotal = 0;
		mMatrixFastTotalMS = 0.0;
		mMatrixFastElementTotal = 0;
		mBatchRebuildTotal = 0;
		mBatchDirtyRangeTotal = 0;
		mBatchExpandedRangeTotal = 0;
		mBatchScannedElementTotal = 0;
		mBatchBoundaryRebuildTotal = 0;
		mBatchLinearMergeRunTotal = 0;
		mBatchPreviousKeyScanTotal = 0;
		mBatchBoundarySearchTotal = 0;
		mBatchCursorAdvanceTotal = 0;
		mBatchBoundaryRefreshTotal = 0;
		mBatchCursorRefreshTotal = 0;
		mBatchAdaptiveEstimatedScanTotal = 0;
		mBatchDirectDrawFrameTotal = 0;
		mBatchHiddenDrawFrameTotal = 0;
		mBatchDirectDrawRunTotal = 0;
		mBatchFusedDirectFrameTotal = 0;
		mBatchFusedDirectRunTotal = 0;
		mLeafPositionDeltaFastElementTotal = 0;
		mLeafPositionDeltaParentResolveTotal = 0;
		mLeafPositionDeltaMatrixBuildTotal = 0;
		mLeafPositionDeltaQueueTotal = 0;
		mLeafPositionDeltaQueueApplyTotalMS = 0.0;
		mLeafPositionDeltaQueueCapacityTotal = 0;
		mLeafPositionDeltaQueueGrowTotal = 0;
		mPositionDeltaDirectFrameTotal = 0;
		mPositionDeltaPackedFrameTotal = 0;
		mPositionDeltaAdaptiveEstimatedTotal = 0;
		mPositionDeltaDirectElementTotal = 0;
		mPositionDeltaPackedElementTotal = 0;
		mPositionDirtyRangeEmitTotal = 0;
		mRectWriteTotalMS = 0.0;
		mNotifyTotalMS = 0.0;
		mFastPositionNotifyTotal = 0;
		mDirtySlotQueueAppendTotal = 0;
		mDirtySlotDuplicateSkipTotal = 0;
		mPositionDeltaDuplicateFastTotal = 0;
		mChangedSubMeshSlotTotal = 0;
		mSubMeshApplyCallTotal = 0;
		mSubMeshPartialApplyCallTotal = 0;
		mSubMeshBulkApplyCallTotal = 0;
		mSubMeshDescriptorApplyTotal = 0;
		mMaterialApplyCallTotal = 0;
		mPropertyBlockApplyCallTotal = 0;
		mRebuiltVertexTotal = 0;
		mUploadedVertexTotal = 0;
		mVertexUploadCallTotal = 0;
		mUploadedPositionTotal = 0;
		mUploadedColorTotal = 0;
		mUploadedUVTotal = 0;
		mUploadedIndexTotal = 0;
		mIndexUploadCallTotal = 0;
		mBatchCountTotal = 0;
		mBatchCountMax = 0;
		mSubMeshCapacityMax = 0;
		mRenderElementTotal = 0;
		mActiveElementTotal = 0;
		mRenderOrderSlotTotal = 0;
		mTombstoneTotal = 0;
		mHiddenRootTotal = 0;
		mHiddenRangeTotal = 0;
		mClipRootTotal = 0;
		mClippedElementTotal = 0;
		mClipAppliedElementTotal = 0;
		mClipApplyTotal = 0;
		mSlotCountTotal = 0;
		mSlotCapacityMax = 0;
		mIndexRebuildCount = 0;
		mBatchRebuildFrameCount = 0;
		mVisibilityRebuildFrameCount = 0;
		mVertexResizeCount = 0;
		mIndexResizeCount = 0;
	}
	// 累加Canvas/Renderer提供的分项统计，Benchmark自身不在热路径额外扫描运行时容器。
	protected void accumulateFrame(FastUIFrameStats stats)
	{
		++mSampleFrameCount;
		mMutationTotalMS += mLastMutationMS;
		mMutationMaxMS = System.Math.Max(mMutationMaxMS, mLastMutationMS);
		mCanvasTotalMS += stats.mCPUTimeMS;
		mCanvasMaxMS = System.Math.Max(mCanvasMaxMS, stats.mCPUTimeMS);
		mVertexBuildTotalMS += stats.mBuildVertexCPUTimeMS;
		mVertexUploadTotalMS += stats.mUploadCPUTimeMS;
		mPositionUploadTotalMS += stats.mPositionUploadCPUTimeMS;
		mColorUploadTotalMS += stats.mColorUploadCPUTimeMS;
		mUVUploadTotalMS += stats.mUVUploadCPUTimeMS;
		mIndexBuildTotalMS += stats.mIndexBuildCPUTimeMS;
		mIndexUploadTotalMS += stats.mIndexUploadCPUTimeMS;
		mBatchBuildTotalMS += stats.mBatchBuildCPUTimeMS;
		mBatchPatchRunsTotalMS += stats.mBatchPatchRunsCPUTimeMS;
		mBatchDrawRunsTotalMS += stats.mBatchDrawRunsCPUTimeMS;
		mBatchDescriptorTotalMS += stats.mBatchDescriptorCPUTimeMS;
		mBatchSubMeshApplyTotalMS += stats.mBatchSubMeshApplyCPUTimeMS;
		mBatchMaterialApplyTotalMS += stats.mBatchMaterialApplyCPUTimeMS;
		mBatchTextureApplyTotalMS += stats.mBatchTextureApplyCPUTimeMS;
		mBatchFusedDirectTotalMS += stats.mBatchFusedDirectCPUTimeMS;
		mDynamicBatchTotalMS += stats.mDynamicBatchCPUTimeMS;
		mDynamicBatchIntervalTotal += stats.mDynamicBatchInterval;
		mDynamicBatchActiveFrameTotal += stats.mDynamicBatchActiveFrameCount;
		mDynamicBatchBuildTotal += stats.mDynamicBatchBuildCount;
		mDynamicBatchCandidateTotal += stats.mDynamicBatchCandidateCount;
		mDynamicBatchOverlapCheckTotal += stats.mDynamicBatchOverlapCheckCount;
		mDynamicBatchReorderTotal += stats.mDynamicBatchReorderCount;
		mDynamicBatchMovedElementTotal += stats.mDynamicBatchMovedElementCount;
		mDynamicBatchOrderChangedFrameTotal += stats.mDynamicBatchOrderChangedFrameCount;
		mDynamicBatchFullIndexRebuildTotal += stats.mDynamicBatchFullIndexRebuildCount;
		mDynamicBatchDirtyRangeTotal += stats.mDynamicBatchDirtyRangeCount;
		mDynamicBatchBoundsUpdateTotal += stats.mDynamicBatchBoundsUpdateCount;
		mDynamicBatchStrictElementScanTotal += stats.mDynamicBatchStrictElementScanCount;
		mDynamicBatchStrictRunRebuildTotal += stats.mDynamicBatchStrictRunRebuildCount;
		mDynamicBatchRunOrderBuildTotal += stats.mDynamicBatchRunOrderBuildCount;
		mDynamicBatchLocalRunOrderRefreshTotal += stats.mDynamicBatchLocalRunOrderRefreshCount;
		mDynamicBatchLocalRunOrderSourceRunTotal += stats.mDynamicBatchLocalRunOrderSourceRunCount;
		mDynamicBatchLocalRunOrderOrderRunTotal += stats.mDynamicBatchLocalRunOrderOrderRunCount;
		mDynamicBatchLocalRunOrderFallbackTotal += stats.mDynamicBatchLocalRunOrderFallbackCount;
		mDynamicBatchLocalRunOrderDecisionChangeTotal += stats.mDynamicBatchLocalRunOrderDecisionChangeCount;
		mDynamicBatchLocalRunOrderEntryMoveTotal += stats.mDynamicBatchLocalRunOrderEntryMoveCount;
		mDynamicBatchRunOrderListVisitTotal += stats.mDynamicBatchRunOrderListVisitCount;
		mDynamicBatchRunOrderReindexTotal += stats.mDynamicBatchRunOrderReindexCount;
		mDynamicBatchLocalDrawOrderRunTotal += stats.mDynamicBatchLocalDrawOrderRunCount;
		mDynamicBatchLocalDrawOrderMemberTotal += stats.mDynamicBatchLocalDrawOrderMemberCount;
		mDynamicBatchFullDrawOrderMemberTotal += stats.mDynamicBatchFullDrawOrderMemberCount;
		mDynamicBatchFullDrawOrderReuseTotal += stats.mDynamicBatchFullDrawOrderReuseCount;
		mDynamicBatchFullDrawOrderEquivalenceRunCheckTotal += stats.mDynamicBatchFullDrawOrderEquivalenceRunCheckCount;
		mDynamicBatchPatchedDrawTotal += stats.mDynamicBatchPatchedDrawCount;
		mDynamicBatchIndexPatchTotal += stats.mDynamicBatchIndexPatchCount;
		mDynamicBatchFullSpatialRebuildTotal += stats.mDynamicBatchFullSpatialRebuildCount;
		mDynamicBatchLocalStrictPatchTotal += stats.mDynamicBatchLocalStrictPatchCount;
		mDynamicBatchLocalStrictMemberScanTotal += stats.mDynamicBatchLocalStrictMemberScanCount;
		mDynamicBatchLocalStrictRunRemoveTotal += stats.mDynamicBatchLocalStrictRunRemoveCount;
		mDynamicBatchLocalStrictRunAddTotal += stats.mDynamicBatchLocalStrictRunAddCount;
		mDynamicBatchLocalStrictFallbackTotal += stats.mDynamicBatchLocalStrictFallbackCount;
		mDynamicBatchLocalBatchPatchTotal += stats.mDynamicBatchLocalBatchPatchCount;
		mDynamicBatchLocalBatchPatchDrawTotal += stats.mDynamicBatchLocalBatchPatchDrawCount;
		mDynamicBatchLocalBatchBoundaryRemoveTotal += stats.mDynamicBatchLocalBatchBoundaryRemoveCount;
		mDynamicBatchLocalBatchBoundaryAddTotal += stats.mDynamicBatchLocalBatchBoundaryAddCount;
		mDynamicBatchFullBatchRunRebuildTotal += stats.mDynamicBatchFullBatchRunRebuildCount;
		mDynamicBatchFullBatchRunReuseTotal += stats.mDynamicBatchFullBatchRunReuseCount;
		mDynamicBatchFullBatchSourceRunTotal += stats.mDynamicBatchFullBatchSourceRunCount;
		mDynamicBatchFullBatchElementScanTotal += stats.mDynamicBatchFullBatchElementScanCount;
		mRangeRebuildTotalMS += stats.mTransformRangeRebuildCPUTimeMS;
		mVisibilityBuildTotalMS += stats.mVisibilityBuildCPUTimeMS;
		mHierarchyResumeTotalMS += stats.mHierarchyResumeCPUTimeMS;
		mHierarchyResumeScanTotal += stats.mHierarchyResumeScanCount;
		mHierarchyResumeActiveChangedTotal += stats.mHierarchyResumeActiveChangedCount;
		mHierarchyResumeVertexChangedTotal += stats.mHierarchyResumeVertexChangedCount;
		mClipStructureTotalMS += stats.mClipStructureCPUTimeMS;
		mClipStructureRefreshTotal += stats.mClipStructureRefreshCount;
		mClipStructureScanTotal += stats.mClipStructureScanCount;
		mMatrixFastTotalMS += stats.mMatrixFastPathCPUTimeMS;
		mMatrixFastElementTotal += stats.mMatrixFastPathElementCount;
		mBatchRebuildTotal += stats.mBatchRebuildCount;
		mBatchDirtyRangeTotal += stats.mBatchDirtyRangeCount;
		mBatchExpandedRangeTotal += stats.mBatchExpandedRangeCount;
		mBatchScannedElementTotal += stats.mBatchScannedElementCount;
		mBatchBoundaryRebuildTotal += stats.mBatchBoundaryRebuildCount;
		mBatchLinearMergeRunTotal += stats.mBatchLinearMergeRunCount;
		mBatchPreviousKeyScanTotal += stats.mBatchPreviousKeyScanCount;
		mBatchBoundarySearchTotal += stats.mBatchBoundarySearchCount;
		mBatchCursorAdvanceTotal += stats.mBatchCursorAdvanceCount;
		mBatchBoundaryRefreshTotal += stats.mBatchBoundaryRefreshCount;
		mBatchCursorRefreshTotal += stats.mBatchCursorRefreshCount;
		mBatchAdaptiveEstimatedScanTotal += stats.mBatchAdaptiveEstimatedScanCount;
		mBatchDirectDrawFrameTotal += stats.mBatchDirectDrawFrameCount;
		mBatchHiddenDrawFrameTotal += stats.mBatchHiddenDrawFrameCount;
		mBatchDirectDrawRunTotal += stats.mBatchDirectDrawRunCount;
		mBatchFusedDirectFrameTotal += stats.mBatchFusedDirectFrameCount;
		mBatchFusedDirectRunTotal += stats.mBatchFusedDirectRunCount;
		mLeafPositionDeltaFastElementTotal += stats.mLeafPositionDeltaFastElementCount;
		mLeafPositionDeltaParentResolveTotal += stats.mLeafPositionDeltaParentResolveCount;
		mLeafPositionDeltaMatrixBuildTotal += stats.mLeafPositionDeltaMatrixBuildCount;
		mLeafPositionDeltaQueueTotal += stats.mLeafPositionDeltaQueueCount;
		mLeafPositionDeltaQueueApplyTotalMS += stats.mLeafPositionDeltaQueueApplyCPUTimeMS;
		mLeafPositionDeltaQueueCapacityTotal += stats.mLeafPositionDeltaQueueCapacity;
		mLeafPositionDeltaQueueGrowTotal += stats.mLeafPositionDeltaQueueGrowCount;
		mPositionDeltaDirectFrameTotal += stats.mPositionDeltaDirectFrameCount;
		mPositionDeltaPackedFrameTotal += stats.mPositionDeltaPackedFrameCount;
		mPositionDeltaAdaptiveEstimatedTotal += stats.mPositionDeltaAdaptiveEstimatedCount;
		mPositionDeltaDirectElementTotal += stats.mPositionDeltaDirectElementCount;
		mPositionDeltaPackedElementTotal += stats.mPositionDeltaPackedElementCount;
		mPositionDirtyRangeEmitTotal += stats.mPositionDirtyRangeEmitCount;
		mRectWriteTotalMS += mLastRectWriteMS;
		mNotifyTotalMS += mLastNotifyMS;
		mFastPositionNotifyTotal += stats.mFastPositionNotifyCallCount;
		mDirtySlotQueueAppendTotal += stats.mDirtySlotQueueAppendCount;
		mDirtySlotDuplicateSkipTotal += stats.mDirtySlotDuplicateSkipCount;
		mPositionDeltaDuplicateFastTotal += stats.mPositionDeltaDuplicateFastCount;
		mChangedSubMeshSlotTotal += stats.mChangedSubMeshSlotCount;
		mSubMeshApplyCallTotal += stats.mSubMeshApplyCallCount;
		mSubMeshPartialApplyCallTotal += stats.mSubMeshPartialApplyCallCount;
		mSubMeshBulkApplyCallTotal += stats.mSubMeshBulkApplyCallCount;
		mSubMeshDescriptorApplyTotal += stats.mSubMeshDescriptorApplyCount;
		mMaterialApplyCallTotal += stats.mMaterialApplyCallCount;
		mPropertyBlockApplyCallTotal += stats.mPropertyBlockApplyCallCount;
		mRebuiltVertexTotal += stats.mRebuiltVertexCount;
		mUploadedVertexTotal += stats.mUploadedVertexCount;
		mVertexUploadCallTotal += stats.mUploadCallCount;
		mUploadedPositionTotal += stats.mUploadedPositionCount;
		mUploadedColorTotal += stats.mUploadedColorCount;
		mUploadedUVTotal += stats.mUploadedUVCount;
		mUploadedIndexTotal += stats.mUploadedIndexCount;
		mIndexUploadCallTotal += stats.mIndexUploadCallCount;
		mBatchCountTotal += stats.mBatchCount;
		mBatchCountMax = Mathf.Max(mBatchCountMax, stats.mBatchCount);
		mSubMeshCapacityMax = Mathf.Max(mSubMeshCapacityMax, stats.mSubMeshCapacity);
		mRenderElementTotal += stats.mRenderElementCount;
		mActiveElementTotal += stats.mActiveRenderElementCount;
		mRenderOrderSlotTotal += stats.mRenderOrderSlotCount;
		mTombstoneTotal += stats.mTombstoneCount;
		mHiddenRootTotal += stats.mHiddenRootCount;
		mHiddenRangeTotal += stats.mHiddenRangeCount;
		mClipRootTotal += stats.mClipRootCount;
		mClippedElementTotal += stats.mClippedElementCount;
		mClipAppliedElementTotal += stats.mClipAppliedElementCount;
		mClipApplyTotal += stats.mClipApplyCount;
		mSlotCountTotal += stats.mVertexSlotCount;
		mSlotCapacityMax = Mathf.Max(mSlotCapacityMax, stats.mVertexSlotCapacity);
		if (stats.mIndexRebuilt)
		{
			++mIndexRebuildCount;
		}
		if (stats.mBatchRebuilt)
		{
			++mBatchRebuildFrameCount;
		}
		if (stats.mVisibilityRebuilt)
		{
			++mVisibilityRebuildFrameCount;
		}
		if (stats.mVertexBufferResized)
		{
			++mVertexResizeCount;
		}
		if (stats.mIndexBufferResized)
		{
			++mIndexResizeCount;
		}
	}
	// 当前Case结束后固化平均值和最大值，交给Reporter统一输出。
	protected void finishCurrentCase()
	{
		int frameCount = Mathf.Max(mSampleFrameCount, 1);
		FastUIBenchmarkResult result = new()
		{
			mMode = TEST_CASES[mCaseIndex],
			mFrameCount = mSampleFrameCount,
			mMutationAvgMS = mMutationTotalMS / frameCount,
			mMutationMaxMS = mMutationMaxMS,
			mCanvasAvgMS = mCanvasTotalMS / frameCount,
			mCanvasMaxMS = mCanvasMaxMS,
			mVertexBuildAvgMS = mVertexBuildTotalMS / frameCount,
			mVertexUploadAvgMS = mVertexUploadTotalMS / frameCount,
			mPositionUploadAvgMS = mPositionUploadTotalMS / frameCount,
			mColorUploadAvgMS = mColorUploadTotalMS / frameCount,
			mUVUploadAvgMS = mUVUploadTotalMS / frameCount,
			mIndexBuildAvgMS = mIndexBuildTotalMS / frameCount,
			mIndexUploadAvgMS = mIndexUploadTotalMS / frameCount,
			mBatchBuildAvgMS = mBatchBuildTotalMS / frameCount,
			mBatchPatchRunsAvgMS = mBatchPatchRunsTotalMS / frameCount,
			mBatchDrawRunsAvgMS = mBatchDrawRunsTotalMS / frameCount,
			mBatchDescriptorAvgMS = mBatchDescriptorTotalMS / frameCount,
			mBatchSubMeshApplyAvgMS = mBatchSubMeshApplyTotalMS / frameCount,
			mBatchMaterialApplyAvgMS = mBatchMaterialApplyTotalMS / frameCount,
			mBatchTextureApplyAvgMS = mBatchTextureApplyTotalMS / frameCount,
			mBatchFusedDirectAvgMS = mBatchFusedDirectTotalMS / frameCount,
			mDynamicBatchAvgMS = mDynamicBatchTotalMS / frameCount,
			mDynamicBatchIntervalAvg = (double)mDynamicBatchIntervalTotal / frameCount,
			mDynamicBatchActiveFrameAvg = (double)mDynamicBatchActiveFrameTotal / frameCount,
			mDynamicBatchBuildAvg = (double)mDynamicBatchBuildTotal / frameCount,
			mDynamicBatchCandidateAvg = (double)mDynamicBatchCandidateTotal / frameCount,
			mDynamicBatchOverlapCheckAvg = (double)mDynamicBatchOverlapCheckTotal / frameCount,
			mDynamicBatchReorderAvg = (double)mDynamicBatchReorderTotal / frameCount,
			mDynamicBatchMovedElementAvg = (double)mDynamicBatchMovedElementTotal / frameCount,
			mDynamicBatchOrderChangedFrameAvg = (double)mDynamicBatchOrderChangedFrameTotal / frameCount,
			mDynamicBatchFullIndexRebuildAvg = (double)mDynamicBatchFullIndexRebuildTotal / frameCount,
			mDynamicBatchDirtyRangeAvg = (double)mDynamicBatchDirtyRangeTotal / frameCount,
			mDynamicBatchBoundsUpdateAvg = (double)mDynamicBatchBoundsUpdateTotal / frameCount,
			mDynamicBatchStrictElementScanAvg = (double)mDynamicBatchStrictElementScanTotal / frameCount,
			mDynamicBatchStrictRunRebuildAvg = (double)mDynamicBatchStrictRunRebuildTotal / frameCount,
			mDynamicBatchRunOrderBuildAvg = (double)mDynamicBatchRunOrderBuildTotal / frameCount,
			mDynamicBatchLocalRunOrderRefreshAvg = (double)mDynamicBatchLocalRunOrderRefreshTotal / frameCount,
			mDynamicBatchLocalRunOrderSourceRunAvg = (double)mDynamicBatchLocalRunOrderSourceRunTotal / frameCount,
			mDynamicBatchLocalRunOrderOrderRunAvg = (double)mDynamicBatchLocalRunOrderOrderRunTotal / frameCount,
			mDynamicBatchLocalRunOrderFallbackAvg = (double)mDynamicBatchLocalRunOrderFallbackTotal / frameCount,
			mDynamicBatchLocalRunOrderDecisionChangeAvg = (double)mDynamicBatchLocalRunOrderDecisionChangeTotal / frameCount,
			mDynamicBatchLocalRunOrderEntryMoveAvg = (double)mDynamicBatchLocalRunOrderEntryMoveTotal / frameCount,
			mDynamicBatchRunOrderListVisitAvg = (double)mDynamicBatchRunOrderListVisitTotal / frameCount,
			mDynamicBatchRunOrderReindexAvg = (double)mDynamicBatchRunOrderReindexTotal / frameCount,
			mDynamicBatchLocalDrawOrderRunAvg = (double)mDynamicBatchLocalDrawOrderRunTotal / frameCount,
			mDynamicBatchLocalDrawOrderMemberAvg = (double)mDynamicBatchLocalDrawOrderMemberTotal / frameCount,
			mDynamicBatchFullDrawOrderMemberAvg = (double)mDynamicBatchFullDrawOrderMemberTotal / frameCount,
			mDynamicBatchFullDrawOrderReuseAvg = (double)mDynamicBatchFullDrawOrderReuseTotal / frameCount,
			mDynamicBatchFullDrawOrderEquivalenceRunCheckAvg = (double)mDynamicBatchFullDrawOrderEquivalenceRunCheckTotal / frameCount,
			mDynamicBatchPatchedDrawAvg = (double)mDynamicBatchPatchedDrawTotal / frameCount,
			mDynamicBatchIndexPatchAvg = (double)mDynamicBatchIndexPatchTotal / frameCount,
			mDynamicBatchFullSpatialRebuildAvg = (double)mDynamicBatchFullSpatialRebuildTotal / frameCount,
			mDynamicBatchLocalStrictPatchAvg = (double)mDynamicBatchLocalStrictPatchTotal / frameCount,
			mDynamicBatchLocalStrictMemberScanAvg = (double)mDynamicBatchLocalStrictMemberScanTotal / frameCount,
			mDynamicBatchLocalStrictRunRemoveAvg = (double)mDynamicBatchLocalStrictRunRemoveTotal / frameCount,
			mDynamicBatchLocalStrictRunAddAvg = (double)mDynamicBatchLocalStrictRunAddTotal / frameCount,
			mDynamicBatchLocalStrictFallbackAvg = (double)mDynamicBatchLocalStrictFallbackTotal / frameCount,
			mDynamicBatchLocalBatchPatchAvg = (double)mDynamicBatchLocalBatchPatchTotal / frameCount,
			mDynamicBatchLocalBatchPatchDrawAvg = (double)mDynamicBatchLocalBatchPatchDrawTotal / frameCount,
			mDynamicBatchLocalBatchBoundaryRemoveAvg = (double)mDynamicBatchLocalBatchBoundaryRemoveTotal / frameCount,
			mDynamicBatchLocalBatchBoundaryAddAvg = (double)mDynamicBatchLocalBatchBoundaryAddTotal / frameCount,
			mDynamicBatchFullBatchRunRebuildAvg = (double)mDynamicBatchFullBatchRunRebuildTotal / frameCount,
			mDynamicBatchFullBatchRunReuseAvg = (double)mDynamicBatchFullBatchRunReuseTotal / frameCount,
			mDynamicBatchFullBatchSourceRunAvg = (double)mDynamicBatchFullBatchSourceRunTotal / frameCount,
			mDynamicBatchFullBatchElementScanAvg = (double)mDynamicBatchFullBatchElementScanTotal / frameCount,
			mRangeRebuildAvgMS = mRangeRebuildTotalMS / frameCount,
			mVisibilityBuildAvgMS = mVisibilityBuildTotalMS / frameCount,
			mHierarchyResumeAvgMS = mHierarchyResumeTotalMS / frameCount,
			mHierarchyResumeScanAvg = (double)mHierarchyResumeScanTotal / frameCount,
			mHierarchyResumeActiveChangedAvg = (double)mHierarchyResumeActiveChangedTotal / frameCount,
			mHierarchyResumeVertexChangedAvg = (double)mHierarchyResumeVertexChangedTotal / frameCount,
			mClipStructureAvgMS = mClipStructureTotalMS / frameCount,
			mClipStructureRefreshAvg = (double)mClipStructureRefreshTotal / frameCount,
			mClipStructureScanAvg = (double)mClipStructureScanTotal / frameCount,
			mMatrixFastAvgMS = mMatrixFastTotalMS / frameCount,
			mMatrixFastElementAvg = (double)mMatrixFastElementTotal / frameCount,
			mBatchRebuildAvg = (double)mBatchRebuildTotal / frameCount,
			mBatchDirtyRangeAvg = (double)mBatchDirtyRangeTotal / frameCount,
			mBatchExpandedRangeAvg = (double)mBatchExpandedRangeTotal / frameCount,
			mBatchScannedElementAvg = (double)mBatchScannedElementTotal / frameCount,
			mBatchBoundaryRebuildAvg = (double)mBatchBoundaryRebuildTotal / frameCount,
			mBatchLinearMergeRunAvg = (double)mBatchLinearMergeRunTotal / frameCount,
			mBatchPreviousKeyScanAvg = (double)mBatchPreviousKeyScanTotal / frameCount,
			mBatchBoundarySearchAvg = (double)mBatchBoundarySearchTotal / frameCount,
			mBatchCursorAdvanceAvg = (double)mBatchCursorAdvanceTotal / frameCount,
			mBatchBoundaryRefreshAvg = (double)mBatchBoundaryRefreshTotal / frameCount,
			mBatchCursorRefreshAvg = (double)mBatchCursorRefreshTotal / frameCount,
			mBatchAdaptiveEstimatedScanAvg = (double)mBatchAdaptiveEstimatedScanTotal / frameCount,
			mBatchDirectDrawFrameAvg = (double)mBatchDirectDrawFrameTotal / frameCount,
			mBatchHiddenDrawFrameAvg = (double)mBatchHiddenDrawFrameTotal / frameCount,
			mBatchDirectDrawRunAvg = (double)mBatchDirectDrawRunTotal / frameCount,
			mBatchFusedDirectFrameAvg = (double)mBatchFusedDirectFrameTotal / frameCount,
			mBatchFusedDirectRunAvg = (double)mBatchFusedDirectRunTotal / frameCount,
			mLeafPositionDeltaFastElementAvg = (double)mLeafPositionDeltaFastElementTotal / frameCount,
			mLeafPositionDeltaParentResolveAvg = (double)mLeafPositionDeltaParentResolveTotal / frameCount,
			mLeafPositionDeltaMatrixBuildAvg = (double)mLeafPositionDeltaMatrixBuildTotal / frameCount,
			mLeafPositionDeltaQueueAvg = (double)mLeafPositionDeltaQueueTotal / frameCount,
			mLeafPositionDeltaQueueApplyAvgMS = mLeafPositionDeltaQueueApplyTotalMS / frameCount,
			mLeafPositionDeltaQueueCapacityAvg = (double)mLeafPositionDeltaQueueCapacityTotal / frameCount,
			mLeafPositionDeltaQueueGrowAvg = (double)mLeafPositionDeltaQueueGrowTotal / frameCount,
			mPositionDeltaDirectFrameAvg = (double)mPositionDeltaDirectFrameTotal / frameCount,
			mPositionDeltaPackedFrameAvg = (double)mPositionDeltaPackedFrameTotal / frameCount,
			mPositionDeltaAdaptiveEstimatedAvg = (double)mPositionDeltaAdaptiveEstimatedTotal / frameCount,
			mPositionDeltaDirectElementAvg = (double)mPositionDeltaDirectElementTotal / frameCount,
			mPositionDeltaPackedElementAvg = (double)mPositionDeltaPackedElementTotal / frameCount,
			mPositionDirtyRangeEmitAvg = (double)mPositionDirtyRangeEmitTotal / frameCount,
			mRectWriteAvgMS = mRectWriteTotalMS / frameCount,
			mNotifyAvgMS = mNotifyTotalMS / frameCount,
			mFastPositionNotifyAvg = (double)mFastPositionNotifyTotal / frameCount,
			mDirtySlotQueueAppendAvg = (double)mDirtySlotQueueAppendTotal / frameCount,
			mDirtySlotDuplicateSkipAvg = (double)mDirtySlotDuplicateSkipTotal / frameCount,
			mPositionDeltaDuplicateFastAvg = (double)mPositionDeltaDuplicateFastTotal / frameCount,
			mChangedSubMeshSlotAvg = (double)mChangedSubMeshSlotTotal / frameCount,
			mSubMeshApplyCallAvg = (double)mSubMeshApplyCallTotal / frameCount,
			mSubMeshPartialApplyCallAvg = (double)mSubMeshPartialApplyCallTotal / frameCount,
			mSubMeshBulkApplyCallAvg = (double)mSubMeshBulkApplyCallTotal / frameCount,
			mSubMeshDescriptorApplyAvg = (double)mSubMeshDescriptorApplyTotal / frameCount,
			mMaterialApplyCallAvg = (double)mMaterialApplyCallTotal / frameCount,
			mPropertyBlockApplyCallAvg = (double)mPropertyBlockApplyCallTotal / frameCount,
			mRebuiltVertexAvg = (double)mRebuiltVertexTotal / frameCount,
			mUploadedVertexAvg = (double)mUploadedVertexTotal / frameCount,
			mVertexUploadCallAvg = (double)mVertexUploadCallTotal / frameCount,
			mUploadedPositionAvg = (double)mUploadedPositionTotal / frameCount,
			mUploadedColorAvg = (double)mUploadedColorTotal / frameCount,
			mUploadedUVAvg = (double)mUploadedUVTotal / frameCount,
			mUploadedIndexAvg = (double)mUploadedIndexTotal / frameCount,
			mIndexUploadCallAvg = (double)mIndexUploadCallTotal / frameCount,
			mBatchAvg = (double)mBatchCountTotal / frameCount,
			mBatchMax = mBatchCountMax,
			mSubMeshCapacityMax = mSubMeshCapacityMax,
			mRenderElementAvg = (double)mRenderElementTotal / frameCount,
			mActiveElementAvg = (double)mActiveElementTotal / frameCount,
			mRenderOrderSlotAvg = (double)mRenderOrderSlotTotal / frameCount,
			mTombstoneAvg = (double)mTombstoneTotal / frameCount,
			mHiddenRootAvg = (double)mHiddenRootTotal / frameCount,
			mHiddenRangeAvg = (double)mHiddenRangeTotal / frameCount,
			mClipRootAvg = (double)mClipRootTotal / frameCount,
			mClippedElementAvg = (double)mClippedElementTotal / frameCount,
			mClipAppliedElementAvg = (double)mClipAppliedElementTotal / frameCount,
			mClipApplyAvg = (double)mClipApplyTotal / frameCount,
			mSlotCountAvg = (double)mSlotCountTotal / frameCount,
			mSlotCapacityMax = mSlotCapacityMax,
			mIndexRebuildCount = mIndexRebuildCount,
			mBatchRebuildFrameCount = mBatchRebuildFrameCount,
			mVisibilityRebuildFrameCount = mVisibilityRebuildFrameCount,
			mVertexResizeCount = mVertexResizeCount,
			mIndexResizeCount = mIndexResizeCount,
		};
		mResults[mCaseIndex] = result;
		Debug.Log(mReporter.formatResult(result));
	}
	protected void finishAll()
	{
		mPhase = FastUIBenchmarkPhase.Complete;
		mCanvas.setDynamicBatchMaxInterval(0);
		mCaseExecutor.resetState();
		mReporter.writeReport();
	}
	private string getScriptingBackendName()
	{
#if ENABLE_IL2CPP
		return "IL2CPP";
#elif ENABLE_MONO
		return "Mono";
#else
		return "Unknown";
#endif
	}
	private string getArchitectureName()
	{
		return System.IntPtr.Size == 8 ? "64-bit" : "32-bit";
	}
	private string getCppCompilerConfigurationTag()
	{
		return string.IsNullOrEmpty(mCppCompilerConfigurationTag) ? "Unknown(UserTag)" : mCppCompilerConfigurationTag + "(UserTag)";
	}
}
