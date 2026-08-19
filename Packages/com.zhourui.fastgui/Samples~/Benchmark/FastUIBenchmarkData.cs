using UnityEngine;

// FastUI Benchmark使用的测试模式、阶段和采样结果数据。
// 这里只定义数据，不放测试流程逻辑。

public enum FastUIStructureTestMode
{
	StaticSingleBatch,
	Move1,
	Color1,
	UV1,
	ToggleEnabled1,
	ToggleTexture1,
	ToggleTexture100Contiguous,
	SubMeshVisibilityFirstChanged1,
	SubMeshVisibilityMiddleChanged2,
	ToggleTexture100Sparse,
	ToggleMaterial1,
	ToggleActive1,
	ToggleActive100,
	ToggleGroupActive100,
	ToggleWindowActive10000,
	ToggleVisible1,
	ToggleCull1,
	ToggleGroupVisible100,
	ToggleWindowVisible10000,
	MoveGroup100,
	MoveWindow10000,
	RotateGroup100,
	RotateWindow10000,
	ScaleWindow10000,
	ChangeSibling1,
	DynamicCreateDestroy1,
	StaticMultiBatch,
	MoveLeaves1000MultiBatch,
	PositionDeltaMutationSplit1000,
	DuplicateDirty1x1000,
	DuplicateDirty10x100,
	DuplicateDirty100x10,
	DuplicateDirty1000x1,
	FastImageSimple,
	FastImageSliced,
	FastImageSlicedNoCenter,
	FastImageTiled,
	FastImageFilledHorizontal,
	FastImageFilledVertical,
	FastImageRadial90,
	FastImageRadial180,
	FastImageRadial360,
	FastImageFillAmountAnimation,
	FastImageTopologySimpleSliced,
	FastClipRawInset,
	FastClipRawOutside,
	FastClipNested,
	FastClipMoveLeaf,
	FastClipFastImageSliced,
	DynamicSpatialStaticInterval0,
	DynamicSpatialStaticInterval1,
	DynamicSpatialStaticInterval4,
	DynamicSpatialStaticInterval8,
	DynamicSpatialOverlapInterval8,
	DynamicSpatialHiddenFallbackInterval8,
	DynamicSpatialSteadyInterval4,
	DynamicSpatialMoveStableInterval4,
	DynamicSpatialRunOrderWindowInterval4,
	DynamicSpatialMoveCrossInterval1,
	DynamicSpatialMoveCrossMiddleInterval1,
	DynamicSpatialTexture1Interval4,
	DynamicSpatialMaterial1Interval4,
	DynamicSpatialStrictMergeLeftInterval4,
	DynamicSpatialStrictMergeRightInterval4,
}
public enum FastUIBenchmarkPhase
	{
		Waiting,
		Warmup,
		Sampling,
		Complete,
	}
public struct FastUIBenchmarkResult
	{
		public FastUIStructureTestMode mMode;
		public int mFrameCount;
		public double mMutationAvgMS;
		public double mMutationMaxMS;
		public double mCanvasAvgMS;
		public double mCanvasMaxMS;
		public double mVertexBuildAvgMS;
		public double mVertexUploadAvgMS;
		public double mPositionUploadAvgMS;
		public double mColorUploadAvgMS;
		public double mUVUploadAvgMS;
		public double mIndexBuildAvgMS;
		public double mIndexUploadAvgMS;
		public double mBatchBuildAvgMS;
		public double mBatchPatchRunsAvgMS;
		public double mBatchDrawRunsAvgMS;
		public double mBatchDescriptorAvgMS;
		public double mBatchSubMeshApplyAvgMS;
		public double mBatchMaterialApplyAvgMS;
		public double mBatchTextureApplyAvgMS;
		public double mBatchFusedDirectAvgMS;
		public double mDynamicBatchAvgMS;
		public double mDynamicBatchIntervalAvg;
		public double mDynamicBatchActiveFrameAvg;
		public double mDynamicBatchBuildAvg;
		public double mDynamicBatchCandidateAvg;
		public double mDynamicBatchOverlapCheckAvg;
		public double mDynamicBatchReorderAvg;
		public double mDynamicBatchMovedElementAvg;
		public double mDynamicBatchOrderChangedFrameAvg;
		public double mDynamicBatchFullIndexRebuildAvg;
		public double mDynamicBatchDirtyRangeAvg;
		public double mDynamicBatchBoundsUpdateAvg;
		public double mDynamicBatchStrictElementScanAvg;
		public double mDynamicBatchStrictRunRebuildAvg;
		public double mDynamicBatchRunOrderBuildAvg;
		public double mDynamicBatchLocalRunOrderRefreshAvg;
		public double mDynamicBatchLocalRunOrderSourceRunAvg;
		public double mDynamicBatchLocalRunOrderOrderRunAvg;
		public double mDynamicBatchLocalRunOrderFallbackAvg;
		public double mDynamicBatchLocalRunOrderDecisionChangeAvg;
		public double mDynamicBatchLocalRunOrderEntryMoveAvg;
		public double mDynamicBatchRunOrderListVisitAvg;
		public double mDynamicBatchRunOrderReindexAvg;
		public double mDynamicBatchLocalDrawOrderRunAvg;
		public double mDynamicBatchLocalDrawOrderMemberAvg;
		public double mDynamicBatchFullDrawOrderMemberAvg;
		public double mDynamicBatchFullDrawOrderReuseAvg;
		public double mDynamicBatchFullDrawOrderEquivalenceRunCheckAvg;
		public double mDynamicBatchPatchedDrawAvg;
		public double mDynamicBatchIndexPatchAvg;
		public double mDynamicBatchFullSpatialRebuildAvg;
		public double mDynamicBatchLocalStrictPatchAvg;
		public double mDynamicBatchLocalStrictMemberScanAvg;
		public double mDynamicBatchLocalStrictRunRemoveAvg;
		public double mDynamicBatchLocalStrictRunAddAvg;
		public double mDynamicBatchLocalStrictFallbackAvg;
		public double mDynamicBatchLocalBatchPatchAvg;
		public double mDynamicBatchLocalBatchPatchDrawAvg;
		public double mDynamicBatchLocalBatchBoundaryRemoveAvg;
		public double mDynamicBatchLocalBatchBoundaryAddAvg;
		public double mDynamicBatchFullBatchRunRebuildAvg;
		public double mDynamicBatchFullBatchRunReuseAvg;
		public double mDynamicBatchFullBatchSourceRunAvg;
		public double mDynamicBatchFullBatchElementScanAvg;
		public double mRangeRebuildAvgMS;
		public double mVisibilityBuildAvgMS;
		public double mHierarchyResumeAvgMS;
		public double mHierarchyResumeScanAvg;
		public double mHierarchyResumeActiveChangedAvg;
		public double mHierarchyResumeVertexChangedAvg;
		public double mClipStructureAvgMS;
		public double mClipStructureRefreshAvg;
		public double mClipStructureScanAvg;
		public double mMatrixFastAvgMS;
		public double mMatrixFastElementAvg;
		public double mBatchRebuildAvg;
		public double mBatchDirtyRangeAvg;
		public double mBatchExpandedRangeAvg;
		public double mBatchScannedElementAvg;
		public double mBatchBoundaryRebuildAvg;
		public double mBatchLinearMergeRunAvg;
		public double mBatchPreviousKeyScanAvg;
		public double mBatchBoundarySearchAvg;
		public double mBatchCursorAdvanceAvg;
		public double mBatchBoundaryRefreshAvg;
		public double mBatchCursorRefreshAvg;
		public double mBatchAdaptiveEstimatedScanAvg;
		public double mBatchDirectDrawFrameAvg;
		public double mBatchHiddenDrawFrameAvg;
		public double mBatchDirectDrawRunAvg;
		public double mBatchFusedDirectFrameAvg;
		public double mBatchFusedDirectRunAvg;
		public double mLeafPositionDeltaFastElementAvg;
		public double mLeafPositionDeltaParentResolveAvg;
		public double mLeafPositionDeltaMatrixBuildAvg;
		public double mLeafPositionDeltaQueueAvg;
		public double mLeafPositionDeltaQueueApplyAvgMS;
		public double mLeafPositionDeltaQueueCapacityAvg;
		public double mLeafPositionDeltaQueueGrowAvg;
		public double mPositionDeltaDirectFrameAvg;
		public double mPositionDeltaPackedFrameAvg;
		public double mPositionDeltaAdaptiveEstimatedAvg;
		public double mPositionDeltaDirectElementAvg;
		public double mPositionDeltaPackedElementAvg;
		public double mPositionDirtyRangeEmitAvg;
		public double mRectWriteAvgMS;
		public double mNotifyAvgMS;
		public double mFastPositionNotifyAvg;
		public double mDirtySlotQueueAppendAvg;
		public double mDirtySlotDuplicateSkipAvg;
		public double mPositionDeltaDuplicateFastAvg;
		public double mChangedSubMeshSlotAvg;
		public double mSubMeshApplyCallAvg;
		public double mSubMeshPartialApplyCallAvg;
		public double mSubMeshBulkApplyCallAvg;
		public double mSubMeshDescriptorApplyAvg;
		public double mMaterialApplyCallAvg;
		public double mPropertyBlockApplyCallAvg;
		public double mRebuiltVertexAvg;
		public double mUploadedVertexAvg;
		public double mVertexUploadCallAvg;
		public double mUploadedPositionAvg;
		public double mUploadedColorAvg;
		public double mUploadedUVAvg;
		public double mUploadedIndexAvg;
		public double mIndexUploadCallAvg;
		public double mBatchAvg;
		public int mBatchMax;
		public int mSubMeshCapacityMax;
		public double mRenderElementAvg;
		public double mActiveElementAvg;
		public double mRenderOrderSlotAvg;
		public double mTombstoneAvg;
		public double mHiddenRootAvg;
		public double mHiddenRangeAvg;
		public double mClipRootAvg;
		public double mClippedElementAvg;
		public double mClipAppliedElementAvg;
		public double mClipApplyAvg;
		public double mSlotCountAvg;
		public int mSlotCapacityMax;
		public int mIndexRebuildCount;
		public int mBatchRebuildFrameCount;
		public int mVisibilityRebuildFrameCount;
		public int mVertexResizeCount;
		public int mIndexResizeCount;
	}
