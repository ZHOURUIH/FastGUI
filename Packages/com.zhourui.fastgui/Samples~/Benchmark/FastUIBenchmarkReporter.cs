using System.Text;
using TMPro;
using UnityEngine;

// Benchmark结果输出与正确性验证器。
// 负责生成生产路径回归日志、DynamicSpatial断言和V72 Cached oldPosition生产契约验证结果。

public sealed class FastUIBenchmarkReporter
{
	private readonly FastUIBenchmarkResult[] mResults;
	private readonly FastCanvas mCanvas;
	private readonly RectTransform mWindow;
	private readonly string mCppCompilerConfigurationTag;
	private readonly TMP_FontAsset mTextBenchmarkFont;
	private readonly bool mCachedPositionFastAPIValidation;
	private readonly bool mCachedPositionExternalNotifyValidation;
	public FastUIBenchmarkReporter(FastUIBenchmarkResult[] results, FastCanvas canvas, RectTransform window, string cppCompilerConfigurationTag, TMP_FontAsset textBenchmarkFont, bool cachedPositionFastAPIValidation, bool cachedPositionExternalNotifyValidation)
	{
		mResults = results;
		mCanvas = canvas;
		mWindow = window;
		mCppCompilerConfigurationTag = cppCompilerConfigurationTag;
		mTextBenchmarkFont = textBenchmarkFont;
		mCachedPositionFastAPIValidation = cachedPositionFastAPIValidation;
		mCachedPositionExternalNotifyValidation = cachedPositionExternalNotifyValidation;
	}
	// 汇总全部Case并生成最终文本。这里也输出冻结策略和运行环境，方便跨版本对比。
	public void writeReport()
	{
		StringBuilder builder = new();
		builder.AppendLine("================ FastUI V72 Production Freeze + Cached OldPosition Accepted Benchmark Complete ==================");
		builder.AppendLine("Runtime:" + Application.unityVersion + " | Platform:" + Application.platform + " | Editor:" + Application.isEditor +
			" | VSync:" +
			QualitySettings.vSyncCount + " | TargetFPS:" + Application.targetFrameRate + " | ScriptingBackend:" + getScriptingBackendName() +
			" | CppConfigurationTag:" + getCppCompilerConfigurationTag() + " | Architecture:" + getArchitectureName() + " | DevelopmentBuild:" +
			Debug.isDebugBuild);
		FastUIMeshRenderer renderer = mCanvas.getMeshRenderer();
		builder.AppendLine("EasyECS Position Backend:" + renderer.getPositionBackendName() + " | Reason:" + renderer.getPositionBackendReason() +
			" | Unsafe:" + renderer.isPositionUnsafeBackend());
		builder.AppendLine("WindowRenderBoundary:" + (mCanvas != null && mCanvas.transform == mWindow) + " | WindowCanvasElements:" +
			(mCanvas != null ? mCanvas.getRenderElementCount() : 0));
		builder.AppendLine("Scope:FastUIStandalone | RawImage/Image/FastClip/FastText/FastInputField/InputAdapter/MultiAtlasFallback/FastMask/EasyECSBurst/CanvasHierarchySuspend/FastClipZeroRoot/StaticStructuralIndexPatch/DynamicSpatialFullBatchRunReuse/DynamicSpatialLocalStrictRunAccumulator:Frozen | Current:ProductionFrozen");
		builder.AppendLine("FastText:TMP_FontAsset+GeneratedMaterial | MultiAtlas:RunElements | Fallback:FontAssetTable | Renderer:FastUI | TextMeshProUGUI:Unused");
		builder.AppendLine("FastInputField:FastText(TMP)+FastClip | Caret/Selection:FastUIGeometry | Input:RegisteredAdapterOrDefaultRect | TMP_InputFieldComponent:Unused");
		builder.AppendLine("FastMask:StencilBits+SubtreePop | MaterialPropertyStorage:Float | RectMask:FastClip | DefaultImageMaskShader:UGUI Canvas Default | DefaultMaskMaterial:Canvas.GetDefaultCanvasMaterial | NestedDepthMax:8");
		builder.AppendLine("EasyECSContainer:RemoveRange/InsertRange=BuiltIn | EnsureCount=FastUIOnly | SortProduction=DirectColumnSortFast | SortCandidate=SortByValue/SortByStart");
		builder.AppendLine("EasyECSBurst:Version=1.3.0 | Available:" + FastUIBurstPositionJobs.isAvailable() +
			" | PositionPolicy:AdaptiveDirectOrBurst | ZeroCopy:BurstView | OffsetMin:" + FastUIBurstPositionJobs.OFFSET_MIN_SLOT_COUNT +
			" | TransformMin:" + FastUIBurstPositionJobs.TRANSFORM_MIN_SLOT_COUNT + " | DeltaMin:" + FastUIBurstPositionJobs.DELTA_QUEUE_MIN_COUNT +
			" | OffsetBatch:" + FastUIBurstPositionJobs.OFFSET_INNER_LOOP_BATCH_COUNT + " | TransformBatch:" +
			FastUIBurstPositionJobs.TRANSFORM_INNER_LOOP_BATCH_COUNT + " | DeltaBatch:" + FastUIBurstPositionJobs.DELTA_INNER_LOOP_BATCH_COUNT);
		builder.AppendLine("CanvasHierarchySuspend:Enabled | Canvas整体失活=>保留RenderActive | Resume=>Single RenderOrder Scan | ChangedOnly=>Index Patch | Inactive期间RectTransform变化=>Resume校验");
		builder.AppendLine("FastClipStructure:ZeroRootFastPath | ClipRoot=0且Clipped=0=>Hierarchy结构变化不触发Clip全量扫描 | 有Clip=>保持完整成员校验");
		builder.AppendLine("StaticStructurePatch:MaxInterval=0 | Insert=>Prefix ZeroCapacity Insert+Local Capacity Patch | Remove=>Tombstone Local Capacity Patch | DynamicSpatial=>Full Fallback");
		builder.AppendLine("DynamicFullBatchRunReuse:Frozen | Full Spatial已生成StrictRun+RunOrder=>BatchRun按Run直接构建 | No DrawElement Rescan | InvalidState=>Full Scan Fallback");
		builder.AppendLine("DynamicRunRangeDrawReuse:Frozen | Full前仅快照旧RunOrder MemberRange | StrictScan不访问旧Draw映射 | Full后按Range流式比较展开顺序");
			builder.AppendLine("StableRunOrderCommitReuse:Frozen | Full RunOrder Build未变化=>No Commit/No Reindex | Changed=>ActiveRun Clear+Commit | CorruptedChain=>Full Clear Fallback");
		builder.AppendLine("DynamicStrictRunAccumulator:Full Scan内局部SpatialRun聚合 | 每个Run只写回一次ECS | 原槽位覆盖前直接比较 | Same=>Skip Full RunOrder | No Extra Persistent Cache");
		builder.AppendLine("AdaptiveThreshold:Range>=" + renderer.getAdaptiveCursorMinRangeCount() + " OR EstimatedScan>=" +
			renderer.getAdaptiveCursorMinEstimatedScanCount());
		builder.AppendLine("PositionDeltaAdaptiveThreshold:Count>=" + mCanvas.getPositionDeltaPackedQueueMinCount() + " => PackedQueue,否则Direct");
		builder.AppendLine("CachedOldPosition:Production | V71Accepted=True | ExistingCacheOnly=True | NoNewCache/State=True | RectTransformGetterRemovedFromSetLocalPosition=True");
		builder.AppendLine(
			"LeafPositionDeltaFastPath:Enabled | FastNotifyDirtySlot:Enabled | DuplicatePositionDeltaFastPath:Enabled | " +
			"DirtyElementQueue:VertexSlotIndex | PositionDeltaDirectApply:Enabled | PositionDeltaPackedQueue:Enabled | " +
			"PositionDirtyRangeCoalesce:Enabled"
		);
		builder.AppendLine(
			"BatchBuildSplitProfiler:Enabled | " +
			"Split:PatchRuns/BuildDrawRuns/Descriptor/FusedDirect/SubMeshApply/MaterialApply/TextureApply/Other | " +
			"BatchRefreshAlgorithm:Unchanged"
		);
		builder.AppendLine("NoHiddenDirectDescriptor:Enabled | HiddenRenderRange=0=>BatchRun Direct | HiddenRenderRange>0=>DrawRun Clip");
		builder.AppendLine("DrawDescriptor:NoHidden=>DirectBatchRun | HiddenRange=>DrawRun Clip");
		builder.AppendLine(
			"FusedDirectBatchApply:Production | NoHidden DirectBatchRun直接融合Descriptor/Material/Texture准备"
		);
		builder.AppendLine(
			"DynamicSpatialBatch:UserOptional | MaxInterval=0=>Strict | MaxInterval>0=>Local Reorder | " +
			"Safety:AABB NoOverlap | HiddenRenderRange=>Strict Fallback | StableVertexSlot:Unchanged"
		);
		builder.AppendLine(
			"DynamicSpatialIncremental:CachedBounds | Position/Geometry=>DirtyRange BoundsUpdate | " +
			"StableRunOrder=>NoDrawOrderBuild/NoIndex | OrderChanged=>Local DrawIndex + Local BatchRun Patch"
		);
		builder.AppendLine(
			"DynamicDrawOrderLocalBatchPatch:Enabled | PatchDraw=>局部Boundary替换 | Scan=PatchDraw+后续首个BatchMember | " +
			"Position Reorder不再Full BatchRun"
		);
		builder.AppendLine(
			"DynamicBatchKeyLocalStrictRunPatch:Enabled | Small BatchKey Dirty=>局部StrictRun Split/Merge | " +
			"FragmentBounds=>Conservative Reuse | Large Dirty=>Full Spatial Fallback"
		);
		builder.AppendLine(
			"IncrementalDynamicRunOrder:Enabled | RunOrderKey=StrictRun.MemberStart | StableLinkedRunOrder=Enabled | " +
			"OrderIndexCache=Disabled | ExactCrossedDependencyCache=Enabled | PropagationDependencyCache=Enabled | " +
			"Dirty=>DependencyDriven Local Reevaluation | StructureSplitMerge=>InPlacePermutationPreserve when safe | " +
			"EntryNoMove=>No List Mutation | LocalFail=>Full RunOrder"
		);
		builder.AppendLine(
			"LocalDrawOrderPatch:Enabled | Local RunOrder只展开受影响Order窗口Member | 无实际Permutation=>0 DrawMember Scan | " +
			"RunAccess统计Visit/Reindex防止隐藏全扫"
		);
		builder.AppendLine(
			"PropagationDecisionCache:Enabled | DirectSingleDirty=>Reuse Structure+CrossedBounds | " +
			"Propagation/MultiDirty=>Reuse ExactCrossedRunKeys+Recompute CurrentBounds | " +
			"AnyRunOrderMove=>Disable Further Cache Reuse"
		);
		builder.AppendLine(
			"SubMeshApply:V65Frozen | LayoutReset=>Bulk | Changed=1=>Partial | Changed>=2=>Bulk | CapacityIgnored | V66CapacityAwareRollback=True"
		);
		builder.AppendLine(
			"SubMeshRegression:ProductionPath | Runtime cases validate ChangedSlot/Partial/Bulk/API counts"
		);
		builder.AppendLine("EasyECS PositionDelta Backend:" + renderer.getPositionDeltaBackendName() + " | Reason:" +
			renderer.getPositionDeltaBackendReason() + " | Unsafe:" + renderer.isPositionDeltaUnsafeBackend());
		builder.AppendLine("EasyECS DynamicRunDecision Backend:" + renderer.getDynamicRunDecisionBackendName() + " | Reason:" +
			renderer.getDynamicRunDecisionBackendReason() + " | Unsafe:" + renderer.isDynamicRunDecisionUnsafeBackend());
		builder.AppendLine("EasyECS Int Backend:" + renderer.getIntBackendName() + " | Reason:" + renderer.getIntBackendReason() + " | Unsafe:" +
			renderer.isIntUnsafeBackend());
		builder.AppendLine("EasyECS Bool Backend:" + renderer.getBoolBackendName() + " | Reason:" + renderer.getBoolBackendReason() + " | Unsafe:" +
			renderer.isBoolUnsafeBackend());
		builder.AppendLine("EasyECS Range Backend:" + renderer.getRangeBackendName() + " | Reason:" + renderer.getRangeBackendReason() + " | Unsafe:" +
			renderer.isRangeUnsafeBackend());
		builder.AppendLine("EasyECS Color Backend:" + renderer.getColorBackendName() + " | Reason:" + renderer.getColorBackendReason() + " | Unsafe:" +
			renderer.isColorUnsafeBackend());
		builder.AppendLine("EasyECS UV Backend:" + renderer.getUVBackendName() + " | Reason:" + renderer.getUVBackendReason() + " | Unsafe:" +
			renderer.isUVUnsafeBackend());
		builder.AppendLine("EasyECS GeometryRange Backend:" + renderer.getGeometryRangeBackendName() + " | Reason:" +
			renderer.getGeometryRangeBackendReason() + " | Unsafe:" + renderer.isGeometryRangeUnsafeBackend());
		builder.AppendLine("EasyECS BatchRun Backend:" + renderer.getBatchRunBackendName() + " | Reason:" + renderer.getBatchRunBackendReason() +
			" | Unsafe:" + renderer.isBatchRunUnsafeBackend());
		builder.AppendLine("EasyECS SpatialRun Backend:" + renderer.getSpatialRunBackendName() + " | Reason:" + renderer.getSpatialRunBackendReason() +
			" | Unsafe:" + renderer.isSpatialRunUnsafeBackend());
		builder.AppendLine("EasyECS DrawRun Backend:" + renderer.getDrawRunBackendName() + " | Reason:" + renderer.getDrawRunBackendReason() +
			" | Unsafe:" +
			renderer.isDrawRunUnsafeBackend());
		builder.AppendLine("EasyECS SubMeshDescriptor Backend:" + renderer.getSubMeshDescriptorBackendName() + " | Reason:" +
			renderer.getSubMeshDescriptorBackendReason() + " | Unsafe:" + renderer.isSubMeshDescriptorUnsafeBackend());
		builder.AppendLine("EasyECS TransformNode Backend:" + mCanvas.getTransformNodeBackendName() + " | Reason:" +
			mCanvas.getTransformNodeBackendReason() +
			" | Unsafe:" + mCanvas.isTransformNodeUnsafeBackend());
		builder.AppendLine(
			"RuntimeStructStorage:EasyECS | HotAccess:DirectColumn | ResizeStrategy:PreallocateAndReuse | " +
			"UnitySubMeshBoundary:ECSColumn->FastUINativeArrayBridge->NativeArrayView"
		);
		builder.AppendLine(
			"FastImage:VariableGeometry | Types=Simple/Sliced/Tiled/Filled | Shader=MaterialDefined | " +
			"GeometryExpansion=Enabled | IndexLayoutValidation=O(1) | IndexCapacity=GeometryVertexCapacity | LocalTopologyPatch=Enabled"
		);
		builder.AppendLine(
			"FastUIUnsafeBoundary:RendererUnsafeKeyword=0 | PositionDeltaQueue=DirectColumnSafeCallSite | " +
			"NativeArrayUnsafeUtility=FastUINativeArrayBridgeOnly | ZeroCopyMeshUpload=Enabled"
		);
		builder.AppendLine(
			"EasyECSAccessPolicy:SingleElementMutation=Ref | HotLoop=DirectColumn | BatchRunIndexer=GeneratedRef | " +
			"StructCopyWriteback=Removed"
		);
		builder.AppendLine(
			"HotLoopAccessAudit:RangeTraversal=DirectColumn | DrawOrderCompareApply=DirectColumn | " +
			"DynamicIndexPatch=DirectColumn | HiddenRangeClip=DirectColumn | StructuralMutation=>ReacquireColumn"
		);
		builder.AppendLine(
			"FullDrawOrderPipeline:FusedPersistent | PersistentBuildCount=ElementCountStable | DirectWrite=Enabled | " +
			"FusedCompareAndNonIdentity=Enabled | RenderToDraw=ChangedRangeWhenOldOrderValid"
		);
		for (int i = 0; i < mResults.Length; ++i)
		{
			builder.AppendLine(formatResult(mResults[i]));
		}
		builder.AppendLine("================ V50 Production Scenario Compare =================================================");
		appendCompare(builder, FastUIStructureTestMode.ToggleTexture1, FastUIStructureTestMode.ToggleActive1, "Texture1(局部Batch) vs Active1(只改6 Index)");
		appendCompare(
			builder,
			FastUIStructureTestMode.ToggleTexture100Contiguous,
			FastUIStructureTestMode.ToggleTexture100Sparse,
			"连续100换Texture vs 离散100换Texture"
		);
		appendCompare(builder, FastUIStructureTestMode.StaticSingleBatch, FastUIStructureTestMode.StaticMultiBatch, "静态1 Batch vs 静态100 Batch");
		appendCompare(
			builder,
			FastUIStructureTestMode.ToggleWindowActive10000,
			FastUIStructureTestMode.ToggleWindowVisible10000,
			"Window SetActive10000 vs Window setVisible10000"
		);
		builder.AppendLine("================ V56 Canvas Hierarchy Suspend Validation ================================================");
		appendCanvasHierarchySuspendValidation(builder);
		builder.AppendLine("================ V57 FastClip ZeroRoot Structure Validation =============================================");
		appendFastClipZeroRootStructureValidation(builder);
		builder.AppendLine("================ V58 Static Structural Index Patch Validation ===========================================");
		appendStaticStructuralIndexPatchValidation(builder);
		appendCompare(
			builder,
			FastUIStructureTestMode.MoveGroup100,
			FastUIStructureTestMode.MoveWindow10000,
			"Position Range Group100 vs RenderBoundary Window10000"
		);
		appendCompare(
			builder,
			FastUIStructureTestMode.RotateGroup100,
			FastUIStructureTestMode.RotateWindow10000,
			"Matrix Rotate Group100 vs RenderBoundary Window10000"
		);
		FastUIBenchmarkResult split = getResult(FastUIStructureTestMode.PositionDeltaMutationSplit1000);
		builder.AppendLine("[V50 FastNotify Mutation Split] 1000节点 | Mutation:" + split.mMutationAvgMS.ToString("F4") + " ms | RectWrite:" +
			split.mRectWriteAvgMS.ToString("F4") + " ms | Notify:" + split.mNotifyAvgMS.ToString("F4") + " ms | Other:" +
			System.Math.Max(0.0, split.mMutationAvgMS - split.mRectWriteAvgMS - split.mNotifyAvgMS).ToString("F4") + " ms | FastNotify:" +
			split.mFastPositionNotifyAvg.ToString("F1") + " | DirtySlotAppend:" + split.mDirtySlotQueueAppendAvg.ToString("F1") + " | DuplicateSkip:" +
			split.mDirtySlotDuplicateSkipAvg.ToString("F1") + " | DuplicateFast:" + split.mPositionDeltaDuplicateFastAvg.ToString("F1"));
		builder.AppendLine("================ V72 Cached Position Production Contract Validation =====================================");
		appendCachedPositionProductionValidation(builder);
		builder.AppendLine("================ V50 Duplicate Dirty Coalescing =========================================================");
		appendDuplicateDirtyCompare(builder, FastUIStructureTestMode.DuplicateDirty1x1000, 1, 1000);
		appendDuplicateDirtyCompare(builder, FastUIStructureTestMode.DuplicateDirty10x100, 10, 100);
		appendDuplicateDirtyCompare(builder, FastUIStructureTestMode.DuplicateDirty100x10, 100, 10);
		appendDuplicateDirtyCompare(builder, FastUIStructureTestMode.DuplicateDirty1000x1, 1000, 1);
		builder.AppendLine("================ V50 BatchBuild Split =====================================================================");
		appendBatchBuildSplit(builder, FastUIStructureTestMode.ToggleTexture1, "Texture1");
		appendBatchBuildSplit(builder, FastUIStructureTestMode.ToggleMaterial1, "Material1");
		appendBatchBuildSplit(builder, FastUIStructureTestMode.ToggleTexture100Contiguous, "连续100 Texture");
		appendBatchBuildSplit(builder, FastUIStructureTestMode.ToggleTexture100Sparse, "离散100 Texture");
		builder.AppendLine("================ V50 SubMesh Adaptive Validation =========================================================");
		appendSubMeshAdaptiveValidation(builder, FastUIStructureTestMode.SubMeshVisibilityFirstChanged1, "Visibility FirstGroup Changed1");
		appendSubMeshAdaptiveValidation(builder, FastUIStructureTestMode.SubMeshVisibilityMiddleChanged2, "Visibility MiddleGroup Changed2");
		appendSubMeshAdaptiveValidation(builder, FastUIStructureTestMode.ToggleTexture1, "Texture1");
		appendSubMeshAdaptiveValidation(builder, FastUIStructureTestMode.ToggleMaterial1, "Material1");
		appendSubMeshAdaptiveValidation(builder, FastUIStructureTestMode.ToggleTexture100Contiguous, "连续100 Texture");
		appendSubMeshAdaptiveValidation(builder, FastUIStructureTestMode.ToggleTexture100Sparse, "离散100 Texture");
		appendSubMeshProductionAssertions(builder);
		builder.AppendLine("================ V50 NoHidden DirectDescriptor Validation =================================================");
		appendDirectDescriptorValidation(builder, FastUIStructureTestMode.ToggleTexture1, "Texture1");
		appendDirectDescriptorValidation(builder, FastUIStructureTestMode.ToggleTexture100Contiguous, "连续100 Texture");
		appendDirectDescriptorValidation(builder, FastUIStructureTestMode.ToggleTexture100Sparse, "离散100 Texture");
		appendDirectDescriptorValidation(builder, FastUIStructureTestMode.ToggleGroupVisible100, "Group setVisible100");
		appendDirectDescriptorValidation(builder, FastUIStructureTestMode.ToggleWindowVisible10000, "Window setVisible10000");
		builder.AppendLine("================ V50 FastImage VariableGeometry Validation =============================================");
		appendFastImageValidation(builder, FastUIStructureTestMode.FastImageSimple, "Simple", 4, false);
		appendFastImageValidation(builder, FastUIStructureTestMode.FastImageSliced, "Sliced", 36, false);
		appendFastImageValidation(builder, FastUIStructureTestMode.FastImageSlicedNoCenter, "SlicedNoCenter", 32, false);
		appendFastImageValidation(builder, FastUIStructureTestMode.FastImageTiled, "Tiled", 100, false);
		appendFastImageValidation(builder, FastUIStructureTestMode.FastImageFilledHorizontal, "FilledHorizontal", 4, false);
		appendFastImageValidation(builder, FastUIStructureTestMode.FastImageFilledVertical, "FilledVertical", 4, false);
		appendFastImageValidation(builder, FastUIStructureTestMode.FastImageRadial90, "Radial90", 8, false);
		appendFastImageValidation(builder, FastUIStructureTestMode.FastImageRadial180, "Radial180", 12, false);
		appendFastImageValidation(builder, FastUIStructureTestMode.FastImageRadial360, "Radial360", 20, false);
		appendFastImageValidation(builder, FastUIStructureTestMode.FastImageFillAmountAnimation, "FillAmountAnimation", 20, false);
		appendFastImageValidation(builder, FastUIStructureTestMode.FastImageTopologySimpleSliced, "SimpleSlicedLocalTopology", -1, true);
		appendFastImageAssertions(builder);
		builder.AppendLine("================ V50 FastClip Validation ====================================================================");
		appendFastClipValidation(builder, FastUIStructureTestMode.FastClipRawInset, "RawInset", 4, 1, 1, false);
		appendFastClipValidation(builder, FastUIStructureTestMode.FastClipRawOutside, "RawOutside", 0, 1, 1, false);
		appendFastClipValidation(builder, FastUIStructureTestMode.FastClipNested, "Nested", 4, 2, -1, false);
		appendFastClipValidation(builder, FastUIStructureTestMode.FastClipMoveLeaf, "MoveLeaf", 4, 1, -1, true);
		appendFastClipValidation(builder, FastUIStructureTestMode.FastClipFastImageSliced, "FastImageSliced", 36, 1, 1, false);
		appendFastClipAssertions(builder);
		builder.AppendLine("================ V50 Dynamic DrawOrder Local Batch Patch Validation =====================================================");
		appendDynamicSpatialValidation(builder, FastUIStructureTestMode.DynamicSpatialStaticInterval0, "静态交错100 Interval0");
		appendDynamicSpatialValidation(builder, FastUIStructureTestMode.DynamicSpatialStaticInterval1, "静态交错100 Interval1");
		appendDynamicSpatialValidation(builder, FastUIStructureTestMode.DynamicSpatialStaticInterval4, "静态交错100 Interval4");
		appendDynamicSpatialValidation(builder, FastUIStructureTestMode.DynamicSpatialStaticInterval8, "静态交错100 Interval8");
		appendDynamicSpatialValidation(builder, FastUIStructureTestMode.DynamicSpatialOverlapInterval8, "重叠交错100 Interval8");
		appendDynamicSpatialValidation(builder, FastUIStructureTestMode.DynamicSpatialHiddenFallbackInterval8, "HiddenRange回退Strict Interval8");
		appendDynamicSpatialValidation(builder, FastUIStructureTestMode.DynamicSpatialSteadyInterval4, "静态稳态无Dirty Interval4");
		appendDynamicSpatialValidation(builder, FastUIStructureTestMode.DynamicSpatialMoveStableInterval4, "移动但DrawOrder稳定 Interval4");
		appendDynamicSpatialValidation(builder, FastUIStructureTestMode.DynamicSpatialRunOrderWindowInterval4, "碎片区Local RunOrder窗口 Interval4");
		appendDynamicSpatialValidation(builder, FastUIStructureTestMode.DynamicSpatialMoveCrossInterval1, "移动跨Overlap边界 Interval1");
		appendDynamicSpatialValidation(builder, FastUIStructureTestMode.DynamicSpatialMoveCrossMiddleInterval1, "中部移动跨Overlap边界 Interval1");
		appendDynamicSpatialValidation(builder, FastUIStructureTestMode.DynamicSpatialTexture1Interval4, "单Texture 大Run Split/BothMerge Interval4");
		appendDynamicSpatialValidation(builder, FastUIStructureTestMode.DynamicSpatialMaterial1Interval4, "单Material 大Run Split/BothMerge Interval4");
		appendDynamicSpatialValidation(builder, FastUIStructureTestMode.DynamicSpatialStrictMergeLeftInterval4, "BatchKey Local StrictRun 左Merge Interval4");
		appendDynamicSpatialValidation(builder, FastUIStructureTestMode.DynamicSpatialStrictMergeRightInterval4, "BatchKey Local StrictRun 右Merge Interval4");
		appendDynamicSpatialAssertions(builder);
		appendDynamicRunRangeDrawOrderEquivalenceValidation(builder);
		builder.Append(FastUITextBenchmark.run(mTextBenchmarkFont));
		builder.Append(FastUIInputFieldBenchmark.run(mCanvas, mTextBenchmarkFont));
		builder.Append(FastUIInputFieldInputAdapterBenchmark.run(mCanvas, mTextBenchmarkFont));
		builder.Append(FastUITextMultiAtlasFallbackBenchmark.run(mCanvas, mTextBenchmarkFont));
		builder.Append(FastUIMaskBenchmark.run(mCanvas));
		builder.Append(FastUIECSContainerCleanupBenchmark.run());
		builder.Append(FastUIBurstPositionBenchmark.run());
		builder.Append("========================================================================================");
		string resultText = builder.ToString();
		Debug.Log(resultText);
		saveBenchmarkResult(resultText);
	}
	private void saveBenchmarkResult(string resultText)
	{
		string fileName = "FastUI_V72_Production_Freeze_Benchmark.txt";
		try
		{
			string persistentPath = System.IO.Path.Combine(Application.persistentDataPath, fileName);
			System.IO.File.WriteAllText(persistentPath, resultText);
			Debug.Log("[FastUI V72 Production Freeze Benchmark] persistentDataPath结果已保存:" + persistentPath);
		}
		catch (System.Exception e)
		{
			Debug.LogError("[FastUI V72 Production Freeze Benchmark] persistentDataPath保存失败:" + e.Message);
		}
		if (Application.isEditor)
		{
			return;
		}
		try
		{
			string playerDir = System.IO.Path.GetDirectoryName(Application.dataPath);
			if (string.IsNullOrEmpty(playerDir))
			{
				return;
			}
			string playerPath = System.IO.Path.Combine(playerDir, fileName);
			System.IO.File.WriteAllText(playerPath, resultText);
			Debug.Log("[FastUI V72 Production Freeze Benchmark] EXE同目录结果已保存:" + playerPath);
		}
		catch (System.Exception e)
		{
			Debug.LogWarning("[FastUI V72 Production Freeze Benchmark] EXE同目录保存失败,仍可使用persistentDataPath结果:" + e.Message);
		}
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
	// SubMesh阈值回归必须同时验证Changed1/2/3，防止Unity版本变化后旧阈值失效。
	private FastUIBenchmarkResult getResult(FastUIStructureTestMode mode)
	{
		for (int i = 0; i < mResults.Length; ++i)
		{
			if (mResults[i].mMode == mode)
			{
				return mResults[i];
			}
		}
		return default;
	}
	public string formatResult(FastUIBenchmarkResult result)
	{
		double total = result.mMutationAvgMS + result.mCanvasAvgMS;
		return "[FastUI V50 FastClip Benchmark] " + FastUIBenchmarkModeUtility.getModeName(result.mMode) +
			" | Frames:" + result.mFrameCount +
			" | Mutation:" + result.mMutationAvgMS.ToString("F4") + " ms Max:" + result.mMutationMaxMS.ToString("F4") +
			" | Canvas:" + result.mCanvasAvgMS.ToString("F4") + " ms Max:" + result.mCanvasMaxMS.ToString("F4") +
			" | Total:" + total.ToString("F4") + " ms" +
			" | VBuild:" + result.mVertexBuildAvgMS.ToString("F4") +
			" | VUpload:" + result.mVertexUploadAvgMS.ToString("F4") + "(P:" + result.mPositionUploadAvgMS.ToString("F4") + "/C:" +
				result.mColorUploadAvgMS.ToString("F4") + "/U:" + result.mUVUploadAvgMS.ToString("F4") + ")" +
			" | IBuild:" + result.mIndexBuildAvgMS.ToString("F4") +
			" | IUpload:" + result.mIndexUploadAvgMS.ToString("F4") +
			" | BatchBuild:" + result.mBatchBuildAvgMS.ToString("F4") +
			" Split:P" + result.mBatchPatchRunsAvgMS.ToString("F4") + "/D" + result.mBatchDrawRunsAvgMS.ToString("F4") + "/Desc" +
				result.mBatchDescriptorAvgMS.ToString("F4") + "/Fused" + result.mBatchFusedDirectAvgMS.ToString("F4") + "/Sub" +
				result.mBatchSubMeshApplyAvgMS.ToString("F4") + "/Mat" + result.mBatchMaterialApplyAvgMS.ToString("F4") + "/Tex" +
				result.mBatchTextureApplyAvgMS.ToString("F4") + "/Other" + getBatchSplitOtherMS(result).ToString("F4") +
			" | Range:" + result.mRangeRebuildAvgMS.ToString("F4") +
			" | VisBuild:" + result.mVisibilityBuildAvgMS.ToString("F4") +
			" | Resume:" + result.mHierarchyResumeAvgMS.ToString("F4") + "(Scan:" + result.mHierarchyResumeScanAvg.ToString("F1") + "/Active:" +
				result.mHierarchyResumeActiveChangedAvg.ToString("F1") + "/Vertex:" + result.mHierarchyResumeVertexChangedAvg.ToString("F1") + ")" +
			" | ClipStruct:" + result.mClipStructureAvgMS.ToString("F4") + "(R:" + result.mClipStructureRefreshAvg.ToString("F2") + "/Scan:" +
				result.mClipStructureScanAvg.ToString("F1") + ")" +
			" | MatrixFast:" + result.mMatrixFastAvgMS.ToString("F4") + "(" + result.mMatrixFastElementAvg.ToString("F1") + ")" +
			" | DrawRebuild:I" + result.mIndexRebuildCount + "/B" + result.mBatchRebuildFrameCount + "/V" + result.mVisibilityRebuildFrameCount +
			" | Batch:" + result.mBatchAvg.ToString("F1") + " Max:" + result.mBatchMax + " SubCap:" + result.mSubMeshCapacityMax + " Runs:" +
				result.mBatchRebuildAvg.ToString("F1") + " DrawPath:D" + result.mBatchDirectDrawFrameAvg.ToString("F2") + "/H" +
				result.mBatchHiddenDrawFrameAvg.ToString("F2") + "/R" + result.mBatchDirectDrawRunAvg.ToString("F1") + " DirectPrep:F" +
				result.mBatchFusedDirectFrameAvg.ToString("F2") + "/R" +
				result.mBatchFusedDirectRunAvg.ToString("F1") +
			" Spatial:I" + result.mDynamicBatchIntervalAvg.ToString("F1") + "/CPU" + result.mDynamicBatchAvgMS.ToString("F4") + "/A" +
				result.mDynamicBatchActiveFrameAvg.ToString("F2") + "/Build" + result.mDynamicBatchBuildAvg.ToString("F2") + "/Cand" +
				result.mDynamicBatchCandidateAvg.ToString("F1") + "/Check" + result.mDynamicBatchOverlapCheckAvg.ToString("F1") + "/Reorder" +
				result.mDynamicBatchReorderAvg.ToString("F1") + "/Cross" + result.mDynamicBatchMovedElementAvg.ToString("F1") + "/Changed" +
				result.mDynamicBatchOrderChangedFrameAvg.ToString("F2") + "/DR" + result.mDynamicBatchDirtyRangeAvg.ToString("F1") + "/Bounds" +
				result.mDynamicBatchBoundsUpdateAvg.ToString("F1") + "/StrictScan" + result.mDynamicBatchStrictElementScanAvg.ToString("F1") + "/StrictRun" +
				result.mDynamicBatchStrictRunRebuildAvg.ToString("F2") + "/RunOrder" + result.mDynamicBatchRunOrderBuildAvg.ToString("F2") + "/LocalRO" +
				result.mDynamicBatchLocalRunOrderRefreshAvg.ToString("F2") + "/ROSrc" + result.mDynamicBatchLocalRunOrderSourceRunAvg.ToString("F1") + "/ROOrd" +
				result.mDynamicBatchLocalRunOrderOrderRunAvg.ToString("F1") + "/RODecision" + result.mDynamicBatchLocalRunOrderDecisionChangeAvg.ToString("F2") +
				"/ROMove" + result.mDynamicBatchLocalRunOrderEntryMoveAvg.ToString("F2") + "/ROVisit" + result.mDynamicBatchRunOrderListVisitAvg.ToString("F1") +
				"/ROReidx" + result.mDynamicBatchRunOrderReindexAvg.ToString("F1") + "/LDrawR" + result.mDynamicBatchLocalDrawOrderRunAvg.ToString("F1") +
				"/LDrawM" + result.mDynamicBatchLocalDrawOrderMemberAvg.ToString("F1") + "/FDrawM" + result.mDynamicBatchFullDrawOrderMemberAvg.ToString("F1") +
				"/FDrawReuse" + result.mDynamicBatchFullDrawOrderReuseAvg.ToString("F2") + "/RangeRuns" + result.mDynamicBatchFullDrawOrderEquivalenceRunCheckAvg.ToString("F1") + "/ROFallback" + result.mDynamicBatchLocalRunOrderFallbackAvg.ToString("F2") + "/PatchDraw" + result.mDynamicBatchPatchedDrawAvg.ToString("F1") +
				"/IndexPatch" + result.mDynamicBatchIndexPatchAvg.ToString("F2") + "/FullS" + result.mDynamicBatchFullSpatialRebuildAvg.ToString("F2") +
					"/LocalS" +
				result.mDynamicBatchLocalStrictPatchAvg.ToString("F2") + "/SScan" + result.mDynamicBatchLocalStrictMemberScanAvg.ToString("F1") + "/SRem" +
				result.mDynamicBatchLocalStrictRunRemoveAvg.ToString("F1") + "/SAdd" + result.mDynamicBatchLocalStrictRunAddAvg.ToString("F1") + "/SFallback" +
				result.mDynamicBatchLocalStrictFallbackAvg.ToString("F2") + "/LocalB" + result.mDynamicBatchLocalBatchPatchAvg.ToString("F2") + "/BScan" +
				result.mDynamicBatchLocalBatchPatchDrawAvg.ToString("F1") + "/BRem" + result.mDynamicBatchLocalBatchBoundaryRemoveAvg.ToString("F1") + "/BAdd" +
				result.mDynamicBatchLocalBatchBoundaryAddAvg.ToString("F1") + "/FullB" + result.mDynamicBatchFullBatchRunRebuildAvg.ToString("F2") + "/FullI" +
				result.mDynamicBatchFullIndexRebuildAvg.ToString("F2") +
			" Patch:R" + result.mBatchDirtyRangeAvg.ToString("F1") + "/E" + result.mBatchExpandedRangeAvg.ToString("F1") + "/Scan" +
				result.mBatchScannedElementAvg.ToString("F1") + "/New" + result.mBatchBoundaryRebuildAvg.ToString("F1") + "/Merge" +
				result.mBatchLinearMergeRunAvg.ToString("F1") +
			" Ops:Prev" + result.mBatchPreviousKeyScanAvg.ToString("F1") + "/Search" + result.mBatchBoundarySearchAvg.ToString("F1") + "/Cursor" +
				result.mBatchCursorAdvanceAvg.ToString("F1") +
			" Use:B" + result.mBatchBoundaryRefreshAvg.ToString("F2") + "/C" + result.mBatchCursorRefreshAvg.ToString("F2") + "/Est" +
				result.mBatchAdaptiveEstimatedScanAvg.ToString("F1") +
			" LeafPos:E" + result.mLeafPositionDeltaFastElementAvg.ToString("F1") + "/Parent" + result.mLeafPositionDeltaParentResolveAvg.ToString("F1") +
				"/Matrix" + result.mLeafPositionDeltaMatrixBuildAvg.ToString("F1") +
			" PosUse:D" + result.mPositionDeltaDirectFrameAvg.ToString("F2") + "/P" + result.mPositionDeltaPackedFrameAvg.ToString("F2") + "/Est" +
				result.mPositionDeltaAdaptiveEstimatedAvg.ToString("F1") + "/DE" + result.mPositionDeltaDirectElementAvg.ToString("F1") + "/PE" +
				result.mPositionDeltaPackedElementAvg.ToString("F1") +
			" Queue:E" + result.mLeafPositionDeltaQueueAvg.ToString("F1") + "/Apply" + result.mLeafPositionDeltaQueueApplyAvgMS.ToString("F4") + "/Cap" +
				result.mLeafPositionDeltaQueueCapacityAvg.ToString("F1") + "/Grow" + result.mLeafPositionDeltaQueueGrowAvg.ToString("F2") + " PosRanges:" +
				result.mPositionDirtyRangeEmitAvg.ToString("F1") +
			" MutSplit:R" + result.mRectWriteAvgMS.ToString("F4") + "/N" + result.mNotifyAvgMS.ToString("F4") +
			" NotifyFast:F" + result.mFastPositionNotifyAvg.ToString("F1") + "/Q" + result.mDirtySlotQueueAppendAvg.ToString("F1") + "/Skip" +
				result.mDirtySlotDuplicateSkipAvg.ToString("F1") + "/Dup" + result.mPositionDeltaDuplicateFastAvg.ToString("F1") +
			" Apply:S" + result.mSubMeshApplyCallAvg.ToString("F2") + "(Changed:" + result.mChangedSubMeshSlotAvg.ToString("F1") + "/Part:" +
				result.mSubMeshPartialApplyCallAvg.ToString("F2") + "/Bulk:" + result.mSubMeshBulkApplyCallAvg.ToString("F2") + "/Desc:" +
				result.mSubMeshDescriptorApplyAvg.ToString("F1") + ")/M" + result.mMaterialApplyCallAvg.ToString("F2") + "/P" +
				result.mPropertyBlockApplyCallAvg.ToString("F2") +
			" | Elements:" + result.mRenderElementAvg.ToString("F1") + " Active:" + result.mActiveElementAvg.ToString("F1") +
			" | OrderSlots:" + result.mRenderOrderSlotAvg.ToString("F1") + " Tomb:" + result.mTombstoneAvg.ToString("F1") +
			" | Hidden:R" + result.mHiddenRootAvg.ToString("F1") + "/Range" + result.mHiddenRangeAvg.ToString("F1") +
			" | Clip:R" + result.mClipRootAvg.ToString("F1") + "/E" + result.mClippedElementAvg.ToString("F1") + "/Apply" +
				result.mClipAppliedElementAvg.ToString("F1") + "/Rect" + result.mClipApplyAvg.ToString("F1") +
			" | Slots:" + result.mSlotCountAvg.ToString("F1") + "/" + result.mSlotCapacityMax +
			" | RebuildVerts:" + result.mRebuiltVertexAvg.ToString("F1") +
			" | StreamUpload:P" + result.mUploadedPositionAvg.ToString("F1") + "/C" + result.mUploadedColorAvg.ToString("F1") + "/U" +
				result.mUploadedUVAvg.ToString("F1") + " Calls:" + result.mVertexUploadCallAvg.ToString("F2") +
			" | UploadIndices:" + result.mUploadedIndexAvg.ToString("F1") + " Calls:" + result.mIndexUploadCallAvg.ToString("F2") +
			" | Resize:V" + result.mVertexResizeCount + "/I" + result.mIndexResizeCount;
	}
	private void appendCanvasHierarchySuspendValidation(StringBuilder builder)
	{
		FastUIBenchmarkResult window = getResult(FastUIStructureTestMode.ToggleWindowActive10000);
		FastUIBenchmarkResult group = getResult(FastUIStructureTestMode.ToggleGroupActive100);
		bool windowFastPath = window.mHierarchyResumeScanAvg > 0.5;
		bool unchangedActivePreserved = window.mHierarchyResumeActiveChangedAvg < 0.1;
		bool noIndexRewrite = window.mUploadedIndexAvg < 0.5 && window.mIndexUploadCallAvg < 0.1;
		bool groupUnchanged = group.mHierarchyResumeScanAvg < 0.1;
		builder.AppendLine("[V56 Hierarchy Suspend] Window10000 | Mutation:" + window.mMutationAvgMS.ToString("F4") + " ms | Canvas:" +
			window.mCanvasAvgMS.ToString("F4") + " ms | Resume:" + window.mHierarchyResumeAvgMS.ToString("F4") + " ms | Scan:" +
			window.mHierarchyResumeScanAvg.ToString("F1") + " | ActiveChanged:" + window.mHierarchyResumeActiveChangedAvg.ToString("F1") +
			" | VertexChanged:" + window.mHierarchyResumeVertexChangedAvg.ToString("F1") + " | UploadIndices:" + window.mUploadedIndexAvg.ToString("F1") +
			" | FastPath:" + windowFastPath + " | PreserveActive:" + unchangedActivePreserved + " | NoIndexRewrite:" + noIndexRewrite +
			" | GroupBypass:" + groupUnchanged);
	}
	private void appendFastClipZeroRootStructureValidation(StringBuilder builder)
	{
		FastUIBenchmarkResult sibling = getResult(FastUIStructureTestMode.ChangeSibling1);
		FastUIBenchmarkResult createDestroy = getResult(FastUIStructureTestMode.DynamicCreateDestroy1);
		bool siblingZeroRoot = sibling.mClipRootAvg < 0.1 && sibling.mClippedElementAvg < 0.1;
		bool createZeroRoot = createDestroy.mClipRootAvg < 0.1 && createDestroy.mClippedElementAvg < 0.1;
		bool siblingNoRefresh = sibling.mClipStructureRefreshAvg < 0.1 && sibling.mClipStructureScanAvg < 0.1;
		bool createNoRefresh = createDestroy.mClipStructureRefreshAvg < 0.1 && createDestroy.mClipStructureScanAvg < 0.1;
		bool clipFunction =
			isFastClipCaseValid(FastUIStructureTestMode.FastClipRawInset, 4, 1, 1, false) &&
			isFastClipCaseValid(FastUIStructureTestMode.FastClipRawOutside, 0, 1, 1, false) &&
			isFastClipCaseValid(FastUIStructureTestMode.FastClipNested, 4, 2, -1, false) &&
			isFastClipCaseValid(FastUIStructureTestMode.FastClipMoveLeaf, 4, 1, -1, true) &&
			isFastClipCaseValid(FastUIStructureTestMode.FastClipFastImageSliced, 36, 1, 1, false);
		builder.AppendLine("[V57 Clip ZeroRoot] Sibling1 | Total:" + (sibling.mMutationAvgMS + sibling.mCanvasAvgMS).ToString("F4") +
			" ms | ClipStruct:" + sibling.mClipStructureAvgMS.ToString("F4") + " ms | Refresh:" + sibling.mClipStructureRefreshAvg.ToString("F2") +
			" | Scan:" + sibling.mClipStructureScanAvg.ToString("F1") + " | ZeroRoot:" + siblingZeroRoot + " | NoRefresh:" + siblingNoRefresh);
		builder.AppendLine("[V57 Clip ZeroRoot] CreateDestroy1 | Total:" + (createDestroy.mMutationAvgMS + createDestroy.mCanvasAvgMS).ToString("F4") +
			" ms | ClipStruct:" + createDestroy.mClipStructureAvgMS.ToString("F4") + " ms | Refresh:" + createDestroy.mClipStructureRefreshAvg.ToString("F2") +
			" | Scan:" + createDestroy.mClipStructureScanAvg.ToString("F1") + " | ZeroRoot:" + createZeroRoot + " | NoRefresh:" + createNoRefresh);
		builder.AppendLine("[V57 Clip ZeroRoot Assert] SiblingNoScan:" + (siblingZeroRoot && siblingNoRefresh) + " | CreateDestroyNoScan:" +
			(createZeroRoot && createNoRefresh) + " | FastClipFunctional:" + clipFunction + " | Pass:" +
			(siblingZeroRoot && siblingNoRefresh && createZeroRoot && createNoRefresh && clipFunction));
	}
	private void appendStaticStructuralIndexPatchValidation(StringBuilder builder)
	{
		FastUIBenchmarkResult createDestroy = getResult(FastUIStructureTestMode.DynamicCreateDestroy1);
		bool noFullIndex = createDestroy.mIndexRebuildCount == 0;
		bool structureStable = createDestroy.mRenderElementAvg > 10000.0 && createDestroy.mRenderOrderSlotAvg >= createDestroy.mRenderElementAvg &&
			createDestroy.mTombstoneAvg > 0.0;
		bool localVertex = createDestroy.mRebuiltVertexAvg <= 4.1 && createDestroy.mUploadedPositionAvg <= 4.1 && createDestroy.mUploadedColorAvg <= 4.1 &&
			createDestroy.mUploadedUVAvg <= 4.1;
		builder.AppendLine("[V58 Static Structure] CreateDestroy1 | Total:" + (createDestroy.mMutationAvgMS + createDestroy.mCanvasAvgMS).ToString("F4") +
			" ms | IBuild:" + createDestroy.mIndexBuildAvgMS.ToString("F4") + " ms | IUpload:" + createDestroy.mIndexUploadAvgMS.ToString("F4") +
			" ms | FullIndexFrames:" + createDestroy.mIndexRebuildCount + " | UploadIndices:" + createDestroy.mUploadedIndexAvg.ToString("F1") +
			" | RenderElements:" + createDestroy.mRenderElementAvg.ToString("F1") + " | RenderSlots:" + createDestroy.mRenderOrderSlotAvg.ToString("F1") +
			" | Tomb:" + createDestroy.mTombstoneAvg.ToString("F1") + " | RebuildVerts:" + createDestroy.mRebuiltVertexAvg.ToString("F1"));
		builder.AppendLine("[V58 Static Structure Assert] NoFullIndex:" + noFullIndex + " | StableTombstone:" + structureStable +
			" | LocalVertex:" + localVertex + " | Pass:" + (noFullIndex && structureStable && localVertex));
	}
	private double getBatchSplitOtherMS(FastUIBenchmarkResult result)
	{
		double split = result.mBatchPatchRunsAvgMS + result.mBatchDrawRunsAvgMS + result.mBatchDescriptorAvgMS + result.mBatchSubMeshApplyAvgMS +
			result.mBatchMaterialApplyAvgMS + result.mBatchTextureApplyAvgMS + result.mBatchFusedDirectAvgMS;
		return System.Math.Max(0.0, result.mBatchBuildAvgMS - split);
	}
	private void appendBatchBuildSplit(StringBuilder builder, FastUIStructureTestMode mode, string title)
	{
		FastUIBenchmarkResult result = getResult(mode);
		double batch = result.mBatchBuildAvgMS;
		double other = getBatchSplitOtherMS(result);
		builder.AppendLine("[V50 BatchBuild Split] " + title + " | Batch:" + batch.ToString("F4") + " ms | Patch:" +
			result.mBatchPatchRunsAvgMS.ToString("F4") + " | Draw:" + result.mBatchDrawRunsAvgMS.ToString("F4") + " | Desc:" +
			result.mBatchDescriptorAvgMS.ToString("F4") + " | Fused:" + result.mBatchFusedDirectAvgMS.ToString("F4") + " | Sub:" +
			result.mBatchSubMeshApplyAvgMS.ToString("F4") + " | Mat:" + result.mBatchMaterialApplyAvgMS.ToString("F4") + " | Tex:" +
			result.mBatchTextureApplyAvgMS.ToString("F4") + " | Other:" + other.ToString("F4") + " | ApplyCalls:S" +
				result.mSubMeshApplyCallAvg.ToString("F2") +
			"/M" + result.mMaterialApplyCallAvg.ToString("F2") + "/P" + result.mPropertyBlockApplyCallAvg.ToString("F2"));
	}
	private void appendSubMeshAdaptiveValidation(StringBuilder builder, FastUIStructureTestMode mode, string title)
	{
		FastUIBenchmarkResult result = getResult(mode);
		string path = result.mSubMeshPartialApplyCallAvg > 0.0 ? "Partial" : result.mSubMeshBulkApplyCallAvg > 0.0 ? "Bulk" : "None";
		builder.AppendLine("[V50 SubMesh Adaptive] " + title + " | Cap:" + result.mSubMeshCapacityMax + " | Changed:" +
			result.mChangedSubMeshSlotAvg.ToString("F1") + " | Path:" + path + " | Calls:S" + result.mSubMeshApplyCallAvg.ToString("F2") + "/Part" +
			result.mSubMeshPartialApplyCallAvg.ToString("F2") + "/Bulk" + result.mSubMeshBulkApplyCallAvg.ToString("F2") + " | AppliedDesc:" +
			result.mSubMeshDescriptorApplyAvg.ToString("F1") + " | Sub:" + result.mBatchSubMeshApplyAvgMS.ToString("F4") + " ms | Batch:" +
			result.mBatchBuildAvgMS.ToString("F4") + " ms");
	}
	// 只验证当前正式阈值，不再维护Bulk/Partial两套强制实验Case。
	private void appendSubMeshProductionAssertions(StringBuilder builder)
	{
		FastUIBenchmarkResult changed1 = getResult(FastUIStructureTestMode.SubMeshVisibilityFirstChanged1);
		FastUIBenchmarkResult changed2 = getResult(FastUIStructureTestMode.SubMeshVisibilityMiddleChanged2);
		bool changed1Partial = changed1.mChangedSubMeshSlotAvg > 0.5 && changed1.mChangedSubMeshSlotAvg < 1.5 &&
			changed1.mSubMeshPartialApplyCallAvg > 0.5 && changed1.mSubMeshBulkApplyCallAvg < 0.1;
		bool changed2Bulk = changed2.mChangedSubMeshSlotAvg > 1.5 && changed2.mChangedSubMeshSlotAvg < 2.5 &&
			changed2.mSubMeshPartialApplyCallAvg < 0.1 && changed2.mSubMeshBulkApplyCallAvg > 0.5;
		builder.AppendLine("[V50 SubMesh Production Assert] Changed1Partial:" + changed1Partial + " | Changed2Bulk:" + changed2Bulk);
	}
	private void appendDirectDescriptorValidation(StringBuilder builder, FastUIStructureTestMode mode, string title)
	{
		FastUIBenchmarkResult result = getResult(mode);
		string path;
		if (result.mBatchHiddenDrawFrameAvg > 0.0)
		{
			path = result.mBatchDirectDrawFrameAvg > 0.0 ? "Mixed" : "HiddenDrawRun";
		}
		else
		{
			path = result.mBatchDirectDrawFrameAvg > 0.0 ? "DirectBatchRun" : "None";
		}
		builder.AppendLine("[V50 DirectDescriptor] " + title + " | Path:" + path + " | DirectFrame:" + result.mBatchDirectDrawFrameAvg.ToString("F2") +
			" | HiddenFrame:" + result.mBatchHiddenDrawFrameAvg.ToString("F2") + " | DirectRuns:" + result.mBatchDirectDrawRunAvg.ToString("F1") +
			" | HiddenRange:" + result.mHiddenRangeAvg.ToString("F1") + " | Draw:" + result.mBatchDrawRunsAvgMS.ToString("F4") + " ms | Desc:" +
			result.mBatchDescriptorAvgMS.ToString("F4") + " ms | Batch:" + result.mBatchBuildAvgMS.ToString("F4") + " ms");
	}
	// 输出Dynamic每个Case的关键计数，便于区分真实性能变化和测试场景构造错误。
	private void appendFastImageValidation(
		StringBuilder builder,
		FastUIStructureTestMode mode,
		string label,
		int expectedVertexCount,
		bool expectLocalTopologyPatch)
	{
		FastUIBenchmarkResult result = getResult(mode);
		bool vertexPass = expectedVertexCount < 0 || System.Math.Abs(result.mRebuiltVertexAvg - expectedVertexCount) <= 0.25;
		bool topologyPass = result.mIndexRebuildCount == 0;
		if (expectLocalTopologyPatch)
		{
			topologyPass &= result.mUploadedIndexAvg > 0.0 && result.mUploadedIndexAvg <= 512.0;
		}
		builder.AppendLine(
			"[V50 FastImage] " + label +
			" | RebuildVerts:" + result.mRebuiltVertexAvg.ToString("F1") +
			" | Expected:" + (expectedVertexCount >= 0 ? expectedVertexCount.ToString() : "Variable") +
			" | IndexRebuild:" + result.mIndexRebuildCount +
			" | IndexUpload:" + result.mUploadedIndexAvg.ToString("F1") +
			" | VertexPass:" + vertexPass +
			" | TopologyPass:" + topologyPass +
			" | Total:" + (result.mMutationAvgMS + result.mCanvasAvgMS).ToString("F4") + " ms"
		);
	}
	private void appendFastImageAssertions(StringBuilder builder)
	{
		bool simple = isFastImageStableCaseValid(FastUIStructureTestMode.FastImageSimple, 4);
		bool sliced = isFastImageStableCaseValid(FastUIStructureTestMode.FastImageSliced, 36);
		bool slicedNoCenter = isFastImageStableCaseValid(FastUIStructureTestMode.FastImageSlicedNoCenter, 32);
		bool tiled = isFastImageStableCaseValid(FastUIStructureTestMode.FastImageTiled, 100);
		bool horizontal = isFastImageStableCaseValid(FastUIStructureTestMode.FastImageFilledHorizontal, 4);
		bool vertical = isFastImageStableCaseValid(FastUIStructureTestMode.FastImageFilledVertical, 4);
		bool radial90 = isFastImageStableCaseValid(FastUIStructureTestMode.FastImageRadial90, 8);
		bool radial180 = isFastImageStableCaseValid(FastUIStructureTestMode.FastImageRadial180, 12);
		bool radial360 = isFastImageStableCaseValid(FastUIStructureTestMode.FastImageRadial360, 20);
		bool animation = isFastImageStableCaseValid(FastUIStructureTestMode.FastImageFillAmountAnimation, 20);
		FastUIBenchmarkResult topology = getResult(FastUIStructureTestMode.FastImageTopologySimpleSliced);
		bool localTopologyPatch = topology.mIndexRebuildCount == 0 && topology.mUploadedIndexAvg > 0.0 && topology.mUploadedIndexAvg <= 512.0;
		builder.AppendLine(
			"[V50 FastImage Assert] Simple:" + simple +
			" | Sliced:" + sliced +
			" | SlicedNoCenter:" + slicedNoCenter +
			" | Tiled:" + tiled +
			" | Horizontal:" + horizontal +
			" | Vertical:" + vertical +
			" | Radial90:" + radial90 +
			" | Radial180:" + radial180 +
			" | Radial360:" + radial360 +
			" | FillAnimation:" + animation +
			" | LocalTopologyPatch:" + localTopologyPatch
		);
	}
	private bool isFastImageStableCaseValid(FastUIStructureTestMode mode, int expectedVertexCount)
	{
		FastUIBenchmarkResult result = getResult(mode);
		return System.Math.Abs(result.mRebuiltVertexAvg - expectedVertexCount) <= 0.25 && result.mIndexRebuildCount == 0;
	}
	private void appendFastClipValidation(StringBuilder builder, FastUIStructureTestMode mode, string label, int expectedVertexCount, int expectedClipRoots,
		int expectedClippedElements, bool expectNoPositionDeltaFastPath)
	{
		FastUIBenchmarkResult result = getResult(mode);
		bool vertexPass = expectedVertexCount < 0 ? result.mRebuiltVertexAvg > 0.0 : System.Math.Abs(result.mRebuiltVertexAvg - expectedVertexCount) <= 0.25;
		bool rootPass = System.Math.Abs(result.mClipRootAvg - expectedClipRoots) <= 0.25;
		bool memberPass = expectedClippedElements < 0 ? result.mClippedElementAvg > 1.0 :
			System.Math.Abs(result.mClippedElementAvg - expectedClippedElements) <= 0.25;
		bool applyPass = result.mClipAppliedElementAvg >= 0.9 && result.mClipApplyAvg >= 0.9;
		bool indexPass = result.mIndexRebuildCount == 0;
		bool positionPass = !expectNoPositionDeltaFastPath || (result.mPositionDeltaDirectElementAvg <= 0.01 && result.mPositionDeltaPackedElementAvg <= 0.01);
		builder.AppendLine(
			"[V50 FastClip] " + label +
			" | RebuildVerts:" + result.mRebuiltVertexAvg.ToString("F1") +
			" | Roots:" + result.mClipRootAvg.ToString("F1") +
			" | Clipped:" + result.mClippedElementAvg.ToString("F1") +
			" | Apply:E" + result.mClipAppliedElementAvg.ToString("F1") + "/R" + result.mClipApplyAvg.ToString("F1") +
			" | IndexRebuild:" + result.mIndexRebuildCount +
			" | IndexUpload:" + result.mUploadedIndexAvg.ToString("F1") +
			" | Pass:V" + vertexPass + "/Root" + rootPass + "/Member" + memberPass + "/Apply" + applyPass + "/Index" + indexPass +
			"/Pos" + positionPass +
			" | Total:" + (result.mMutationAvgMS + result.mCanvasAvgMS).ToString("F4") + " ms"
		);
	}
	private void appendFastClipAssertions(StringBuilder builder)
	{
		bool rawInset = isFastClipCaseValid(FastUIStructureTestMode.FastClipRawInset, 4, 1, 1, false);
		bool rawOutside = isFastClipCaseValid(FastUIStructureTestMode.FastClipRawOutside, 0, 1, 1, false);
		bool nested = isFastClipCaseValid(FastUIStructureTestMode.FastClipNested, 4, 2, -1, false);
		bool moveLeaf = isFastClipCaseValid(FastUIStructureTestMode.FastClipMoveLeaf, 4, 1, -1, true);
		bool fastImage = isFastClipCaseValid(FastUIStructureTestMode.FastClipFastImageSliced, 36, 1, 1, false);
		builder.AppendLine(
			"[V50 FastClip Assert] RawInset:" + rawInset +
			" | RawOutside:" + rawOutside +
			" | Nested:" + nested +
			" | MoveLeaf:" + moveLeaf +
			" | FastImageSliced:" + fastImage
		);
	}
	private bool isFastClipCaseValid(FastUIStructureTestMode mode, int expectedVertexCount, int expectedClipRoots, int expectedClippedElements,
		bool expectNoPositionDeltaFastPath)
	{
		FastUIBenchmarkResult result = getResult(mode);
		bool vertexPass = expectedVertexCount < 0 ? result.mRebuiltVertexAvg > 0.0 : System.Math.Abs(result.mRebuiltVertexAvg - expectedVertexCount) <= 0.25;
		bool positionPass = !expectNoPositionDeltaFastPath || (result.mPositionDeltaDirectElementAvg <= 0.01 && result.mPositionDeltaPackedElementAvg <= 0.01);
		bool memberPass = expectedClippedElements < 0 ? result.mClippedElementAvg > 1.0 :
			System.Math.Abs(result.mClippedElementAvg - expectedClippedElements) <= 0.25;
		return vertexPass && System.Math.Abs(result.mClipRootAvg - expectedClipRoots) <= 0.25 && memberPass &&
			result.mClipAppliedElementAvg >= 0.9 && result.mClipApplyAvg >= 0.9 && result.mIndexRebuildCount == 0 && positionPass;
	}
	private void appendDynamicSpatialValidation(StringBuilder builder, FastUIStructureTestMode mode, string title)
	{
		FastUIBenchmarkResult result = getResult(mode);
		builder.AppendLine("[V50 Dynamic Spatial] " + title +
			" | Interval:" + result.mDynamicBatchIntervalAvg.ToString("F1") +
			" | Batch:" + result.mBatchAvg.ToString("F1") + " Max:" + result.mBatchMax +
			" | SpatialCPU:" + result.mDynamicBatchAvgMS.ToString("F4") + " ms" +
			" | Active:" + result.mDynamicBatchActiveFrameAvg.ToString("F2") +
			" | Build:" + result.mDynamicBatchBuildAvg.ToString("F2") +
			" | Candidate:" + result.mDynamicBatchCandidateAvg.ToString("F1") +
			" | Check:" + result.mDynamicBatchOverlapCheckAvg.ToString("F1") +
			" | Reorder:" + result.mDynamicBatchReorderAvg.ToString("F1") +
			" | Crossed:" + result.mDynamicBatchMovedElementAvg.ToString("F1") +
			" | OrderChanged:" + result.mDynamicBatchOrderChangedFrameAvg.ToString("F2") +
			" | DirtyRange:" + result.mDynamicBatchDirtyRangeAvg.ToString("F2") +
			" | Bounds:" + result.mDynamicBatchBoundsUpdateAvg.ToString("F1") +
			" | StrictScan:" + result.mDynamicBatchStrictElementScanAvg.ToString("F1") +
			" | StrictRun:" + result.mDynamicBatchStrictRunRebuildAvg.ToString("F2") +
			" | RunOrder:" + result.mDynamicBatchRunOrderBuildAvg.ToString("F2") +
			" | LocalRunOrder:" + result.mDynamicBatchLocalRunOrderRefreshAvg.ToString("F2") +
			" | RunWindow:Src" + result.mDynamicBatchLocalRunOrderSourceRunAvg.ToString("F1") + "/Order" +
				result.mDynamicBatchLocalRunOrderOrderRunAvg.ToString("F1") +
			" | RunDecision:" + result.mDynamicBatchLocalRunOrderDecisionChangeAvg.ToString("F2") +
			" | RunMove:" + result.mDynamicBatchLocalRunOrderEntryMoveAvg.ToString("F2") +
			" | RunAccess:Visit" + result.mDynamicBatchRunOrderListVisitAvg.ToString("F1") + "/Reindex" +
				result.mDynamicBatchRunOrderReindexAvg.ToString("F1") +
			" | LocalDraw:R" + result.mDynamicBatchLocalDrawOrderRunAvg.ToString("F1") + "/M" + result.mDynamicBatchLocalDrawOrderMemberAvg.ToString("F1") +
				"/FullM" + result.mDynamicBatchFullDrawOrderMemberAvg.ToString("F1") + "/Reuse" +
				result.mDynamicBatchFullDrawOrderReuseAvg.ToString("F2") + "/RangeRuns" + result.mDynamicBatchFullDrawOrderEquivalenceRunCheckAvg.ToString("F1") +
			" | RunFallback:" + result.mDynamicBatchLocalRunOrderFallbackAvg.ToString("F2") +
			" | PatchDraw:" + result.mDynamicBatchPatchedDrawAvg.ToString("F1") +
			" | IndexPatch:" + result.mDynamicBatchIndexPatchAvg.ToString("F2") +
			" | FullSpatial:" + result.mDynamicBatchFullSpatialRebuildAvg.ToString("F2") +
			" | LocalStrict:" + result.mDynamicBatchLocalStrictPatchAvg.ToString("F2") +
			" | StrictMember:" + result.mDynamicBatchLocalStrictMemberScanAvg.ToString("F1") +
			" | StrictRun:-" + result.mDynamicBatchLocalStrictRunRemoveAvg.ToString("F1") + "/+" + result.mDynamicBatchLocalStrictRunAddAvg.ToString("F1") +
			" | StrictFallback:" + result.mDynamicBatchLocalStrictFallbackAvg.ToString("F2") +
			" | LocalBatch:" + result.mDynamicBatchLocalBatchPatchAvg.ToString("F2") +
			" | BatchScan:" + result.mDynamicBatchLocalBatchPatchDrawAvg.ToString("F1") +
			" | Boundary:-" + result.mDynamicBatchLocalBatchBoundaryRemoveAvg.ToString("F1") + "/+" +
				result.mDynamicBatchLocalBatchBoundaryAddAvg.ToString("F1") +
			" | FullBatch:" + result.mDynamicBatchFullBatchRunRebuildAvg.ToString("F2") +
			" Reuse:" + result.mDynamicBatchFullBatchRunReuseAvg.ToString("F2") + "/Runs" +
				result.mDynamicBatchFullBatchSourceRunAvg.ToString("F1") + "/Scan" + result.mDynamicBatchFullBatchElementScanAvg.ToString("F1") +
			" | FullIndex:" + result.mDynamicBatchFullIndexRebuildAvg.ToString("F2") +
			" | IndexUpload:" + result.mUploadedIndexAvg.ToString("F1") + " Calls:" + result.mIndexUploadCallAvg.ToString("F2") +
			" | TotalCPU:" + (result.mMutationAvgMS + result.mCanvasAvgMS).ToString("F4") + " ms");
	}
	private bool isDynamicRunRangeDrawOrderEquivalencePass(FastUIBenchmarkResult result)
	{
		return result.mDynamicBatchBuildAvg > 0.5 && result.mDynamicBatchStrictRunRebuildAvg > 0.5 &&
			result.mDynamicBatchRunOrderBuildAvg < 0.1 && result.mDynamicBatchFullDrawOrderReuseAvg > 0.5 &&
			result.mDynamicBatchFullDrawOrderEquivalenceRunCheckAvg > 0.0 && result.mDynamicBatchFullDrawOrderEquivalenceRunCheckAvg < result.mRenderElementAvg &&
			result.mDynamicBatchRunOrderReindexAvg < 0.1 && result.mDynamicBatchFullDrawOrderMemberAvg < 0.1 &&
			result.mDynamicBatchFullBatchRunReuseAvg > 0.5 && result.mDynamicBatchFullBatchElementScanAvg < 0.1;
	}
	private float getV65SpatialBaseline(FastUIStructureTestMode mode)
	{
		switch (mode)
		{
			case FastUIStructureTestMode.DynamicSpatialStaticInterval1: return 0.3193f;
			case FastUIStructureTestMode.DynamicSpatialStaticInterval4: return 0.3162f;
			case FastUIStructureTestMode.DynamicSpatialStaticInterval8: return 0.3163f;
		}
		return 0.0f;
	}
	private void appendDynamicRunRangeDrawOrderEquivalenceCase(StringBuilder builder, FastUIStructureTestMode mode, string title)
	{
		FastUIBenchmarkResult result = getResult(mode);
		bool pathPass = isDynamicRunRangeDrawOrderEquivalencePass(result);
		float baseline = getV65SpatialBaseline(mode);
		double changePercent = baseline > 0.0f ? (result.mDynamicBatchAvgMS / baseline - 1.0) * 100.0 : 0.0;
		builder.AppendLine("[V72 V65-Frozen StrictRun] " + title + " | Total:" + (result.mMutationAvgMS + result.mCanvasAvgMS).ToString("F4") +
			" ms | SpatialCPU:" + result.mDynamicBatchAvgMS.ToString("F4") + " ms | VsV65:" +
			(changePercent >= 0.0f ? "+" : "") + changePercent.ToString("F1") + "% | StrictScan:" +
			result.mDynamicBatchStrictElementScanAvg.ToString("F1") + " | StrictRun:" +
			result.mDynamicBatchStrictRunRebuildAvg.ToString("F2") + " | RunOrder:" +
			result.mDynamicBatchRunOrderBuildAvg.ToString("F2") + " | RunReindex:" +
			result.mDynamicBatchRunOrderReindexAvg.ToString("F1") + " | FullDrawMembers:" +
			result.mDynamicBatchFullDrawOrderMemberAvg.ToString("F1") + " | DrawReuse:" +
			result.mDynamicBatchFullDrawOrderReuseAvg.ToString("F2") + " | RangeRuns:" +
			result.mDynamicBatchFullDrawOrderEquivalenceRunCheckAvg.ToString("F1") + " | BatchRunReuse:" +
			result.mDynamicBatchFullBatchRunReuseAvg.ToString("F2") + " | PathPass:" + pathPass);
	}
	private void appendDynamicRunRangeDrawOrderEquivalenceValidation(StringBuilder builder)
	{
		builder.AppendLine("================ V72 V65 Dynamic Spatial Frozen Regression Validation =============================");
		appendDynamicRunRangeDrawOrderEquivalenceCase(builder, FastUIStructureTestMode.DynamicSpatialStaticInterval1, "Interval1");
		appendDynamicRunRangeDrawOrderEquivalenceCase(builder, FastUIStructureTestMode.DynamicSpatialStaticInterval4, "Interval4");
		appendDynamicRunRangeDrawOrderEquivalenceCase(builder, FastUIStructureTestMode.DynamicSpatialStaticInterval8, "Interval8");
		FastUIBenchmarkResult result1 = getResult(FastUIStructureTestMode.DynamicSpatialStaticInterval1);
		FastUIBenchmarkResult result4 = getResult(FastUIStructureTestMode.DynamicSpatialStaticInterval4);
		FastUIBenchmarkResult result8 = getResult(FastUIStructureTestMode.DynamicSpatialStaticInterval8);
		bool interval1 = isDynamicRunRangeDrawOrderEquivalencePass(result1);
		bool interval4 = isDynamicRunRangeDrawOrderEquivalencePass(result4);
		bool interval8 = isDynamicRunRangeDrawOrderEquivalencePass(result8);
		float v65Average = (0.3193f + 0.3162f + 0.3163f) / 3.0f;
		double currentAverage = (result1.mDynamicBatchAvgMS + result4.mDynamicBatchAvgMS + result8.mDynamicBatchAvgMS) / 3.0;
		bool interval1Performance = result1.mDynamicBatchAvgMS <= 0.3193f;
		bool interval4Performance = result4.mDynamicBatchAvgMS <= 0.3162f;
		bool interval8Performance = result8.mDynamicBatchAvgMS <= 0.3163f;
		bool performancePass = interval1Performance && interval4Performance && interval8Performance && currentAverage <= v65Average;
		bool pass = interval1 && interval4 && interval8 && performancePass;
		builder.AppendLine("[V72 V65-Frozen StrictRun Assert] Interval1:" + interval1 + " | Interval4:" + interval4 +
			" | Interval8:" + interval8 + " | CaseNoRegression:" + interval1Performance + "/" + interval4Performance + "/" +
			interval8Performance + " | V65BaselineAvg:" + v65Average.ToString("F4") + " ms | CurrentAvg:" +
			currentAverage.ToString("F4") + " ms | PerformancePass:" + performancePass + " | Pass:" + pass);
		if (!pass)
		{
			Debug.LogError("[FastUI V72 V65-Frozen Dynamic Spatial Benchmark] 路径断言失败或SpatialCPU相比V65正式基线退化.");
		}
	}
	// 正确性断言优先于性能数据；任一核心断言失败时该轮Dynamic Benchmark不能作为性能结论。
	private void appendDynamicSpatialAssertions(StringBuilder builder)
	{
		FastUIBenchmarkResult strict = getResult(FastUIStructureTestMode.DynamicSpatialStaticInterval0);
		FastUIBenchmarkResult interval1 = getResult(FastUIStructureTestMode.DynamicSpatialStaticInterval1);
		FastUIBenchmarkResult interval4 = getResult(FastUIStructureTestMode.DynamicSpatialStaticInterval4);
		FastUIBenchmarkResult interval8 = getResult(FastUIStructureTestMode.DynamicSpatialStaticInterval8);
		FastUIBenchmarkResult overlap = getResult(FastUIStructureTestMode.DynamicSpatialOverlapInterval8);
		FastUIBenchmarkResult hiddenFallback = getResult(FastUIStructureTestMode.DynamicSpatialHiddenFallbackInterval8);
		FastUIBenchmarkResult steady = getResult(FastUIStructureTestMode.DynamicSpatialSteadyInterval4);
		FastUIBenchmarkResult stableMove = getResult(FastUIStructureTestMode.DynamicSpatialMoveStableInterval4);
		FastUIBenchmarkResult localRunWindow = getResult(FastUIStructureTestMode.DynamicSpatialRunOrderWindowInterval4);
		FastUIBenchmarkResult crossMove = getResult(FastUIStructureTestMode.DynamicSpatialMoveCrossInterval1);
		FastUIBenchmarkResult crossMoveMiddle = getResult(FastUIStructureTestMode.DynamicSpatialMoveCrossMiddleInterval1);
		FastUIBenchmarkResult texture1 = getResult(FastUIStructureTestMode.DynamicSpatialTexture1Interval4);
		FastUIBenchmarkResult material1 = getResult(FastUIStructureTestMode.DynamicSpatialMaterial1Interval4);
		FastUIBenchmarkResult strictMergeLeft = getResult(FastUIStructureTestMode.DynamicSpatialStrictMergeLeftInterval4);
		FastUIBenchmarkResult strictMergeRight = getResult(FastUIStructureTestMode.DynamicSpatialStrictMergeRightInterval4);
		bool intervalDisabled = strict.mDynamicBatchBuildAvg <= 0.001 && strict.mDynamicBatchReorderAvg <= 0.001;
		bool batchDescending = interval1.mBatchAvg < strict.mBatchAvg && interval4.mBatchAvg < interval1.mBatchAvg &&
			interval8.mBatchAvg < interval4.mBatchAvg;
		bool overlapBlocked = overlap.mDynamicBatchReorderAvg <= 0.01 && overlap.mBatchAvg >= strict.mBatchAvg - 0.5;
		bool hiddenFallbackStrict = hiddenFallback.mHiddenRangeAvg > 0.5 && hiddenFallback.mDynamicBatchActiveFrameAvg < 0.1 &&
			hiddenFallback.mDynamicBatchReorderAvg < 0.1;
		bool steadyNoSpatialWork = steady.mDynamicBatchBuildAvg < 0.1 && steady.mDynamicBatchBoundsUpdateAvg < 0.1 &&
			steady.mDynamicBatchStrictElementScanAvg < 0.1 && steady.mDynamicBatchIndexPatchAvg < 0.1;
		bool stableMoveIncremental = stableMove.mDynamicBatchBuildAvg > 0.5 && stableMove.mDynamicBatchDirtyRangeAvg > 0.5 &&
			stableMove.mDynamicBatchBoundsUpdateAvg <= 2.0 && stableMove.mDynamicBatchStrictElementScanAvg < 0.1 &&
			stableMove.mDynamicBatchFullSpatialRebuildAvg < 0.1 && stableMove.mDynamicBatchOrderChangedFrameAvg < 0.1 &&
			stableMove.mDynamicBatchIndexPatchAvg < 0.1 && stableMove.mDynamicBatchFullIndexRebuildAvg < 0.1;
		bool crossMoveLocalIndexPatch = crossMove.mDynamicBatchOrderChangedFrameAvg > 0.5 && crossMove.mDynamicBatchIndexPatchAvg > 0.5 &&
			crossMove.mDynamicBatchFullIndexRebuildAvg < 0.1 && crossMove.mDynamicBatchPatchedDrawAvg <= 10.0 && crossMove.mUploadedIndexAvg <= 60.0;
		bool crossMoveLocalBatchPatch = crossMove.mDynamicBatchLocalBatchPatchAvg > 0.5 && crossMove.mDynamicBatchLocalBatchPatchDrawAvg <= 8.0 &&
			crossMove.mDynamicBatchFullBatchRunRebuildAvg < 0.1 && crossMove.mBatchMax >= 4 && crossMove.mBatchAvg > 3.0;
		bool middleLocalBatchPatch = crossMoveMiddle.mDynamicBatchOrderChangedFrameAvg > 0.5 && crossMoveMiddle.mDynamicBatchIndexPatchAvg > 0.5 &&
			crossMoveMiddle.mDynamicBatchLocalBatchPatchAvg > 0.5 && crossMoveMiddle.mDynamicBatchLocalBatchPatchDrawAvg <= 8.0 &&
			crossMoveMiddle.mDynamicBatchFullBatchRunRebuildAvg < 0.1 && crossMoveMiddle.mUploadedIndexAvg <= 60.0 &&
			crossMoveMiddle.mBatchMax >= 5 && crossMoveMiddle.mBatchAvg > 4.0;
		bool batchKeyLocalStrictPatch = texture1.mDynamicBatchLocalStrictPatchAvg > 0.5 && texture1.mDynamicBatchLocalStrictMemberScanAvg <= 2.0 &&
			texture1.mDynamicBatchStrictElementScanAvg < 0.1 && texture1.mDynamicBatchBoundsUpdateAvg < 0.1 &&
				texture1.mDynamicBatchFullSpatialRebuildAvg < 0.1 &&
			texture1.mDynamicBatchFullBatchRunRebuildAvg < 0.1 && texture1.mDynamicBatchLocalStrictFallbackAvg < 0.1 &&
				texture1.mDynamicBatchLocalBatchPatchAvg > 0.5;
		bool materialKeyLocalStrictPatch = material1.mDynamicBatchLocalStrictPatchAvg > 0.5 && material1.mDynamicBatchLocalStrictMemberScanAvg <= 2.0 &&
			material1.mDynamicBatchStrictElementScanAvg < 0.1 && material1.mDynamicBatchBoundsUpdateAvg < 0.1 &&
				material1.mDynamicBatchFullSpatialRebuildAvg < 0.1 &&
			material1.mDynamicBatchFullBatchRunRebuildAvg < 0.1 && material1.mDynamicBatchLocalStrictFallbackAvg < 0.1 &&
				material1.mDynamicBatchLocalBatchPatchAvg > 0.5;
		bool strictLeftMergeLocal = strictMergeLeft.mDynamicBatchLocalStrictPatchAvg > 0.5 &&
			strictMergeLeft.mDynamicBatchLocalStrictMemberScanAvg <= 2.0 &&
			strictMergeLeft.mDynamicBatchFullSpatialRebuildAvg < 0.1 && strictMergeLeft.mDynamicBatchFullBatchRunRebuildAvg < 0.1 &&
				strictMergeLeft.mDynamicBatchLocalStrictFallbackAvg < 0.1;
		bool strictRightMergeLocal = strictMergeRight.mDynamicBatchLocalStrictPatchAvg > 0.5 &&
			strictMergeRight.mDynamicBatchLocalStrictMemberScanAvg <= 2.0 &&
			strictMergeRight.mDynamicBatchFullSpatialRebuildAvg < 0.1 && strictMergeRight.mDynamicBatchFullBatchRunRebuildAvg < 0.1 &&
				strictMergeRight.mDynamicBatchLocalStrictFallbackAvg < 0.1;
		bool positionLocalRunOrder = stableMove.mDynamicBatchLocalRunOrderRefreshAvg > 0.5 && stableMove.mDynamicBatchRunOrderBuildAvg < 0.1 &&
			stableMove.mDynamicBatchLocalRunOrderSourceRunAvg <= 8.0 && stableMove.mDynamicBatchLocalRunOrderFallbackAvg < 0.1 &&
				stableMove.mDynamicBatchFullDrawOrderMemberAvg < 0.1 &&
			stableMove.mDynamicBatchRunOrderListVisitAvg <= 12.0 && stableMove.mDynamicBatchRunOrderReindexAvg < 0.1;
		bool batchKeyLocalRunOrder = texture1.mDynamicBatchLocalRunOrderRefreshAvg > 0.5 && texture1.mDynamicBatchRunOrderBuildAvg < 0.1 &&
			texture1.mDynamicBatchLocalRunOrderSourceRunAvg <= 8.0 && texture1.mDynamicBatchLocalRunOrderOrderRunAvg <= 20.0 &&
				texture1.mDynamicBatchLocalRunOrderFallbackAvg < 0.1 &&
			texture1.mDynamicBatchCandidateAvg <= 8.0 && texture1.mDynamicBatchOverlapCheckAvg <= 8.0 && texture1.mDynamicBatchFullDrawOrderMemberAvg < 0.1 &&
			texture1.mDynamicBatchRunOrderListVisitAvg <= 24.0 && texture1.mDynamicBatchRunOrderReindexAvg < 0.1;
		bool materialKeyLocalRunOrder = material1.mDynamicBatchLocalRunOrderRefreshAvg > 0.5 && material1.mDynamicBatchRunOrderBuildAvg < 0.1 &&
			material1.mDynamicBatchLocalRunOrderSourceRunAvg <= 8.0 && material1.mDynamicBatchLocalRunOrderFallbackAvg < 0.1 &&
				material1.mDynamicBatchFullDrawOrderMemberAvg < 0.1 &&
			material1.mDynamicBatchRunOrderListVisitAvg <= 24.0 && material1.mDynamicBatchRunOrderReindexAvg < 0.1;
		bool fragmentedLocalRunOrder = localRunWindow.mDynamicBatchLocalRunOrderRefreshAvg > 0.5 && localRunWindow.mDynamicBatchRunOrderBuildAvg < 0.1 &&
			localRunWindow.mDynamicBatchLocalRunOrderSourceRunAvg <= 16.0 && localRunWindow.mDynamicBatchLocalRunOrderOrderRunAvg <= 16.0 &&
				localRunWindow.mDynamicBatchLocalRunOrderFallbackAvg < 0.1 &&
			localRunWindow.mDynamicBatchCandidateAvg <= 12.0 && localRunWindow.mDynamicBatchOverlapCheckAvg <= 16.0 &&
				localRunWindow.mDynamicBatchFullDrawOrderMemberAvg < 0.1 &&
			localRunWindow.mDynamicBatchRunOrderListVisitAvg <= 8.0 && localRunWindow.mDynamicBatchRunOrderReindexAvg < 0.1;
		bool localDrawOrderPatch = crossMove.mDynamicBatchFullDrawOrderMemberAvg < 0.1 && crossMove.mDynamicBatchLocalDrawOrderMemberAvg <= 16.0 &&
			crossMoveMiddle.mDynamicBatchFullDrawOrderMemberAvg < 0.1 && crossMoveMiddle.mDynamicBatchLocalDrawOrderMemberAvg <= 16.0 &&
			texture1.mDynamicBatchFullDrawOrderMemberAvg < 0.1 && material1.mDynamicBatchFullDrawOrderMemberAvg < 0.1;
		bool fullBatchRunReuse = interval1.mDynamicBatchFullBatchRunReuseAvg > 0.5 && interval4.mDynamicBatchFullBatchRunReuseAvg > 0.5 &&
			interval8.mDynamicBatchFullBatchRunReuseAvg > 0.5 && interval1.mDynamicBatchFullBatchElementScanAvg < 0.1 &&
			interval4.mDynamicBatchFullBatchElementScanAvg < 0.1 && interval8.mDynamicBatchFullBatchElementScanAvg < 0.1 &&
			interval1.mDynamicBatchFullBatchSourceRunAvg > 0.0 && interval1.mDynamicBatchFullBatchSourceRunAvg < interval1.mRenderElementAvg;
		bool runRangeDrawOrderEquivalence = isDynamicRunRangeDrawOrderEquivalencePass(interval1) && isDynamicRunRangeDrawOrderEquivalencePass(interval4) &&
			isDynamicRunRangeDrawOrderEquivalencePass(interval8);
		builder.AppendLine("[V50 Dynamic Spatial Assert] Interval0Disabled:" + intervalDisabled +
			" | BatchDescending:" + batchDescending +
			" | OverlapBlocked:" + overlapBlocked +
			" | HiddenFallbackStrict:" + hiddenFallbackStrict +
			" | SteadyNoSpatialWork:" + steadyNoSpatialWork +
			" | StableMoveIncremental:" + stableMoveIncremental +
			" | CrossMoveLocalIndexPatch:" + crossMoveLocalIndexPatch +
			" | CrossMoveLocalBatchPatch:" + crossMoveLocalBatchPatch +
			" | MiddleLocalBatchPatch:" + middleLocalBatchPatch +
			" | BatchKeyLocalStrictPatch:" + batchKeyLocalStrictPatch +
			" | MaterialKeyLocalStrictPatch:" + materialKeyLocalStrictPatch +
			" | StrictLeftMergeLocal:" + strictLeftMergeLocal +
			" | StrictRightMergeLocal:" + strictRightMergeLocal +
			" | PositionLocalRunOrder:" + positionLocalRunOrder +
			" | BatchKeyLocalRunOrder:" + batchKeyLocalRunOrder +
			" | MaterialKeyLocalRunOrder:" + materialKeyLocalRunOrder +
			" | FragmentedLocalRunOrder:" + fragmentedLocalRunOrder +
			" | LocalDrawOrderPatch:" + localDrawOrderPatch +
			" | FullBatchRunReuse:" + fullBatchRunReuse +
			" | RunRangeDrawOrderEquivalence:" + runRangeDrawOrderEquivalence);
		if (!intervalDisabled)
		{
			Debug.LogError("[FastUI V50 FastClip Benchmark] Dynamic Spatial验证失败:Interval0没有保持完全关闭.");
		}
		if (!batchDescending)
		{
			Debug.LogError("[FastUI V50 FastClip Benchmark] Dynamic Spatial验证失败:Interval提高后Batch没有按预期下降.");
		}
		if (!overlapBlocked)
		{
			Debug.LogError("[FastUI V50 FastClip Benchmark] Dynamic Spatial验证失败:AABB重叠节点发生了不安全重排.");
		}
		if (!hiddenFallbackStrict)
		{
			Debug.LogError("[FastUI V50 FastClip Benchmark] Dynamic Spatial验证失败:HiddenRenderRange存在时没有回退Strict RenderOrder.");
		}
		if (!steadyNoSpatialWork)
		{
			Debug.LogError("[FastUI V50 FastClip Benchmark] Dynamic Spatial验证失败:无Dirty稳态仍执行Spatial工作.");
		}
		if (!stableMoveIncremental)
		{
			Debug.LogError("[FastUI V50 FastClip Benchmark] Dynamic Spatial验证失败:单节点稳定移动没有保持Cached Bounds增量路径.");
		}
		if (!crossMoveLocalIndexPatch)
		{
			Debug.LogError("[FastUI V50 FastClip Benchmark] Dynamic Spatial验证失败:Overlap关系变化后没有使用局部DrawIndex Patch.");
		}
		if (!crossMoveLocalBatchPatch)
		{
			Debug.LogError("[FastUI V50 FastClip Benchmark] Dynamic Spatial验证失败:DrawOrder变化后仍然执行Full BatchRun重建.");
		}
		if (!middleLocalBatchPatch)
		{
			Debug.LogError("[FastUI V50 FastClip Benchmark] Dynamic Spatial验证失败:Canvas中部DrawOrder变化没有保持局部BatchRun Patch.");
		}
		if (!batchKeyLocalStrictPatch)
		{
			Debug.LogError(
				"[FastUI V50 FastClip Benchmark] Dynamic Spatial验证失败:" +
				"单Texture BatchKey变化仍触发Full StrictRun/Full Batch或扫描大Run.");
		}
		if (!materialKeyLocalStrictPatch)
		{
			Debug.LogError(
				"[FastUI V50 FastClip Benchmark] Dynamic Spatial验证失败:" +
				"单Material BatchKey变化仍触发Full StrictRun/Full Batch或扫描大Run.");
		}
		if (!strictLeftMergeLocal)
		{
			Debug.LogError("[FastUI V50 FastClip Benchmark] Dynamic Spatial验证失败:StrictRun左Merge没有保持局部Patch.");
		}
		if (!strictRightMergeLocal)
		{
			Debug.LogError("[FastUI V50 FastClip Benchmark] Dynamic Spatial验证失败:StrictRun右Merge没有保持局部Patch.");
		}
		if (!positionLocalRunOrder)
		{
			Debug.LogError("[FastUI V50 FastClip Benchmark] Dynamic Spatial验证失败:Position Dirty仍执行Full RunOrder或Local窗口过大.");
		}
		if (!batchKeyLocalRunOrder)
		{
			Debug.LogError("[FastUI V50 FastClip Benchmark] Dynamic Spatial验证失败:单Texture BatchKey变化仍重算全部RunOrder.");
		}
		if (!materialKeyLocalRunOrder)
		{
			Debug.LogError("[FastUI V50 FastClip Benchmark] Dynamic Spatial验证失败:单Material BatchKey变化仍重算全部RunOrder.");
		}
		if (!fragmentedLocalRunOrder)
		{
			Debug.LogError(
				"[FastUI V50 FastClip Benchmark] Dynamic Spatial验证失败:" +
				"碎片区Position Dirty没有保持Local RunOrder增量刷新或局部传播过大.");
		}
		if (!localDrawOrderPatch)
		{
			Debug.LogError(
				"[FastUI V50 FastClip Benchmark] Dynamic Spatial验证失败:" +
				"Local RunOrder变化后仍扫描Full DrawOrder或局部Draw窗口过大.");
		}
		if (!fullBatchRunReuse)
		{
			Debug.LogError("[FastUI V59 Dynamic Spatial Benchmark] Full Spatial后BatchRun仍扫描全部DrawElement或未复用StrictRun/RunOrder.");
		}
		if (!runRangeDrawOrderEquivalence)
		{
			Debug.LogError("[FastUI V65 Dynamic Spatial Benchmark] StrictRun稳定场景未复用RunOrder、DrawOrder或BatchRun.");
		}
	}
	private void appendCachedPositionProductionValidation(StringBuilder builder)
	{
		bool pass = mCachedPositionFastAPIValidation && mCachedPositionExternalNotifyValidation;
		builder.AppendLine("[V72 CachedPosition Contract Assert] FastUIAPI:" + mCachedPositionFastAPIValidation +
			" | ExternalRectTransformWithNotify:" + mCachedPositionExternalNotifyValidation + " | Pass:" + pass);
		if (!pass)
		{
			Debug.LogError("[FastUI V72 Production Freeze] Cached position生产契约验证失败.");
		}
	}
	private void appendDuplicateDirtyCompare(StringBuilder builder, FastUIStructureTestMode mode, int uniqueNodes, int writesPerNode)
	{
		FastUIBenchmarkResult result = getResult(mode);
		int totalWrites = uniqueNodes * writesPerNode;
		builder.AppendLine("[V50 Duplicate Dirty] " + uniqueNodes + "节点x" + writesPerNode + "次=" + totalWrites + "次写入 | Mutation:" +
			result.mMutationAvgMS.ToString("F4") + " ms | Canvas:" + result.mCanvasAvgMS.ToString("F4") + " ms | VBuild:" +
			result.mVertexBuildAvgMS.ToString("F4") + " ms | FastNotify:" + result.mFastPositionNotifyAvg.ToString("F1") + " | DirtySlotAppend:" +
			result.mDirtySlotQueueAppendAvg.ToString("F1") + " | DuplicateSkip:" + result.mDirtySlotDuplicateSkipAvg.ToString("F1") + " | DuplicateFast:" +
			result.mPositionDeltaDuplicateFastAvg.ToString("F1") + " | LeafBuild:" + result.mLeafPositionDeltaFastElementAvg.ToString("F1") +
			" | RebuildVerts:" + result.mRebuiltVertexAvg.ToString("F1"));
	}
	private void appendCompare(StringBuilder builder, FastUIStructureTestMode a, FastUIStructureTestMode b, string title)
	{
		FastUIBenchmarkResult resultA = getResult(a);
		FastUIBenchmarkResult resultB = getResult(b);
		double totalA = resultA.mMutationAvgMS + resultA.mCanvasAvgMS;
		double totalB = resultB.mMutationAvgMS + resultB.mCanvasAvgMS;
		double ratio = totalA > 0.0 ? totalB / totalA : 0.0;
		builder.AppendLine("[V50 Production Compare] " + title + " | A:" + totalA.ToString("F4") + " ms | B:" + totalB.ToString("F4") +
			" ms | B/A:" + ratio.ToString("F2") + "x");
	}
}
