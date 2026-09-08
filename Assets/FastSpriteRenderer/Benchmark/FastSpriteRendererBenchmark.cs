using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;
#if UNITY_EDITOR
using UnityEditor;
#endif
using Debug = UnityEngine.Debug;

// Comprehensive end-to-end runtime comparison between Unity SpriteRenderer and FastSpriteRenderer.
//
// Design goals:
// 1. Measure count scaling from 0/1 Sprite to 10k Sprites.
// 2. Cover flat and complex Transform hierarchies.
// 3. Cover batching pressure: SortingOrder / Texture / Material splits.
// 4. Cover object-level culling differences by changing the visible ratio.
// 5. Cover FullRect / tight mesh / Sliced / Tiled / mixed geometry.
// 6. Cover static, sparse mutation, full mutation, sorting and enable/disable churn.
// 7. Keep Fast and Native scenes structurally equivalent.
// 8. Use ABBA (Fast -> Native -> Native -> Fast) to reduce temporal/thermal bias.
// 9. Include MMO2D RealGame workloads: layered world, composite actors, buildings, frame animation, streaming and real spawn/destroy.
//
// Run in an otherwise empty Scene. Publication numbers should come from non-development Player builds.
public sealed class FastSpriteRendererBenchmark : MonoBehaviour
{
	public enum BenchmarkSuite
	{
		Smoke = 0,
		Core = 1,
		Full = 2,
		Custom = 3,
		RealGame = 4,
		All = 5,
		Quick = 6,
		ProductionScaling = 8,
	}

	public enum SceneProfile
	{
		FlatSameBatch,
		Grouped2Level,
		Grouped3Level,
		DeepGroupedHierarchy,
		MultiSortingOrder,
		MultiTexture,
		MultiMaterial,
		Visibility50Percent,
		Visibility10Percent,
		Visibility1Percent,
		FullOverlap,
		TightMesh,
		MixedDrawModes,
		MMO2DRealGame,
	}

	public enum BenchmarkCase
	{
		Static,
		MoveOne,
		Move10Percent,
		MoveAll,
		Rotate10Percent,
		RotateAll,
		Scale10Percent,
		ScaleAll,
		RootMoveAll,
		ParentMoveAll,
		ParentRotateAll,
		SpriteSwap10Percent,
		SpriteSwapAll,
		TextureSwap10Percent,
		TextureSwapAll,
		Color10Percent,
		ColorAll,
		FlipAll,
		SortingOrder10Percent,
		SortingOrderAll,
		MaterialSwap10Percent,
		MaterialSwapAll,
		EnableDisable1Percent,
		EnableDisable10Percent,
		EnableDisableAll,
		SlicedResize10Percent,
		SlicedResizeAll,
		TiledResize10Percent,
		TiledResizeAll,
		CameraMove,

		// Real-game MMO 2D integrated workloads.
		RealGameIdle,
		RealGameCameraScroll,
		RealGameMoveAndSort,
		RealGameAnimationStorm,
		RealGameDepthSortChurn,
		RealGamePoolChurn,
		RealGameSpawnDestroy,
		RealGameSceneStreaming,
		RealGameEverything,

		RealGameOrderBoundaryCross,
		RealGameOrderMultiCross,
		RealGameOrderGapInsert,
		RealGameOrderEqualTie,
		RealGameOrderPingPong,

		RealGameGameplayLoop,
	}

	private enum Target
	{
		Native,
		Fast,
	}

	private struct RealGameComposition
	{
		public int mSceneRendererCount;
		public int mBuildingCount;
		public int mBuildingParts;
		public int mActorCount;
		public int mActorParts;
		public int mEffectCount;
		public int mEffectParts;
	}

	private sealed class RealGameState
	{
		public RealGameComposition mComposition;
		public int mBuildingStart;
		public int mActorStart;
		public int mEffectStart;
		public Transform[] mNativeSceneChunks;
		public Transform[] mFastSceneChunks;
		public Transform[] mNativeBuildingRoots;
		public Transform[] mFastBuildingRoots;
		public Vector3[] mBuildingBasePositions;
		public Transform[] mNativeActorRoots;
		public Transform[] mFastActorRoots;
		public SortingGroup[] mNativeActorSortGroups;
		public FastSpriteSortGroup[] mFastActorSortGroups;
		public Vector3[] mActorBasePositions;
		public float[] mActorMotionPhaseX;
		public float[] mActorMotionPhaseY;
		public float[] mActorMotionOriginX;
		public float[] mActorMotionOriginY;
		public float[] mActorMotionSpeedX;
		public float[] mActorMotionSpeedY;
		public float[] mActorMotionRadiusX;
		public float[] mActorMotionRadiusY;
		public int[] mNativeActorDepthOrders;
		public int[] mFastActorDepthOrders;
		public Transform[] mNativeEffectRoots;
		public Transform[] mFastEffectRoots;
		public Vector3[] mEffectBasePositions;
		public readonly List<GameObject> mNativeTransientRoots = new();
		public readonly List<GameObject> mFastTransientRoots = new();
		public int mSpawnSerial;
	}

	private sealed class Scenario
	{
		public int mID;
		public SceneProfile mProfile;
		public int mCount;
		public int mVariantCount = 1;
		public FastSpriteSortMode mSortMode = FastSpriteSortMode.CameraDistance;
		public readonly List<BenchmarkCase> mCases = new();

		public float getVisibleFraction()
		{
			switch (mProfile)
			{
				case SceneProfile.Visibility50Percent: return 0.50f;
				case SceneProfile.Visibility10Percent: return 0.10f;
				case SceneProfile.Visibility1Percent: return 0.01f;
				default: return 1.0f;
			}
		}
	}

	private struct Result
	{
		public int mScenarioID;
		public int mSegment;
		public Target mTarget;
		public SceneProfile mProfile;
		public BenchmarkCase mCase;
		public FastSpriteSortMode mSortMode;
		public int mCount;
		public int mVariantCount;
		public float mVisibleFraction;
		public int mFrames;
		public double mWallMean;
		public double mWallMedian;
		public double mWallP95;
		public double mWallP99;
		public double mRenderProbeMedianMS;
		public double mMutationMean;
		public double mDrawCalls;
		public double mBatches;
		public double mSetPass;
		public double mVertices;
		public double mTriangles;
		public double mVBUpload;
		public double mIBUpload;
		public double mGCAlloc;
		public int mGCCollections0;
		public double mCPUFrame;
		public double mMainThread;
		public double mRenderThread;
		public double mGPUFrame;
		public int mFastBatchCount;
		public int mFastVertexCount;
		public int mFastIndexCount;
		public double mFastInternalVBUpload;
		public double mFastInternalIBUpload;
		public double mFastSystemTotalMS;
		public double mFastRendererScanMS;
		public double mFastMembershipMS;
		public double mFastBatchUpdateMS;
		public double mFastTopologyMS;
		public double mFastElementScanMS;
		public double mFastGeometryBuildMS;
		public double mFastVertexUploadMS;
		public double mFastSortIndexMS;
		public double mFastBoundsMS;
		public double mFastTransformChangedCount;
		public double mFastEasyECSBurstTransformCount;
		public double mFastEasyECSRuntimeInactiveGateCount;
		public double mFastRootTransformCheckedCount;
		public double mFastRootTransformChangedCount;
		public double mFastRootChildPropagatedCount;
		public double mFastRootMotionScannedElementCount;
		public double mFastRootMotionDirtyElementCount;
		public double mFastRootMotionQuadFastPathCount;
		public double mFastTransformTrackingAddCount;
		public double mFastTransformTrackingRemoveCount;
		public double mFastTransformTrackingFullRebuildCount;
		public double mFastSortGroupUpdateMS;
		public double mFastGPUDrivenActive;
		public double mFastGPUDrivenDirtyBuildMS;
		public double mFastGPUDrivenPlanBuildMS;
		public double mFastGPUDrivenUploadMS;
		public double mFastGPUDrivenCommandBuildMS;
		public double mFastGPUDrivenDrawCount;
		public double mFastGPUDrivenInstanceCount;
		public double mFastGPUDrivenDirtyRendererCount;
		public double mFastGPUDrivenHotWriteCount;
		public double mFastGPUDrivenSpriteAssetCommitCount;
		public double mFastGPUDrivenGeometryUploadBytes;
		public double mFastGPUDrivenInstanceUploadBytes;
		public double mFastGPUDrivenOrderUploadBytes;
		public double mFastGPUDrivenGeometryUploadCalls;
		public double mFastGPUDrivenInstanceUploadCalls;
		public double mFastGPUDrivenOrderUploadCalls;
		public double mFastGPUDrivenDirtyDensityChunkDispatchCount;
		public double mFastGPUDrivenLogicalBatchSkipCount;
		public double mFastMembershipCheckCount;
		public double mFastMembershipChangedCount;
		public double mFastSortingOrderFastTransferCount;
		public double mFastSortingOrderTransferGroupCount;
		public double mFastSortGroupDirtyCount;
		public double mFastSortGroupNoMoveCount;
		public double mFastSortGroupLocalRepairCount;
		public double mFastSortGroupAdjacentChunkMoveCount;
		public double mFastSortGroupGlobalRelocateCount;
		public double mFastSortGroupMovedSlots;
		public double mFastSortGroupBatchRepairLayerCount;
		public double mFastSortGroupBatchRepairNodeCount;
		public double mFastSortGroupParallelSortNodeCount;
		public double mFastSortGroupParallelSortRunCount;
		public double mFastSortGroupParallelSortDispatchCount;
		public double mFastTopologyRebuildCount;
		public double mFastDirtyElementCount;
		public double mFastUVOnlyElementCount;
		public double mFastUVColorOnlyElementCount;
		public double mFastVertexUploadCallCount;
		public double mFastIndexUploadCallCount;
		public double mFastOrderValidationChecks;
		public double mFastOrderValidationFailures;
	}

	private sealed class PairScene
	{
		public Scenario mScenario;
		public GameObject mNativeRoot;
		public SpriteRenderer[] mNative;
		public Transform[] mNativeMotionParents;
		public GameObject mFastRoot;
		public FastSpriteRenderer[] mFast;
		public Transform[] mFastMotionParents;
		public FastSpriteRenderSystem mFastSystem;
		public Vector3[] mLocalPositions;
		public Vector3 mCameraPosition;
		public Quaternion mCameraRotation;
		public float mCameraOrthographicSize;
		public RealGameState mRealGame;
	}

	[Header("Primary Sprites")]
	[Tooltip("SpriteA and SpriteB should normally be two sprites from the same atlas/texture and the same topology.")]
	public Sprite mSpriteA;
	public Sprite mSpriteB;
	[Tooltip("Optional. If empty, the benchmark generates a deterministic tight-mesh sprite pair.")]
	public Sprite mTightSpriteA;
	public Sprite mTightSpriteB;
	public Material mMaterial;

	[Header("Scene")]
	public Camera mCamera;
	public int mColumns = 100;
	public float mSpacing = 0.72f;
	[Min(1)] public int mGroupSize = 32;
	[Range(2, 12)] public int mDeepHierarchyDepth = 6;

	[Header("Suite")]
	[HideInInspector] public BenchmarkSuite mSuite = BenchmarkSuite.Quick;
	public int mWarmupFrames = 30;
	public int mSampleFrames = 120;
	public bool mUseSandwichOrder = true;
	public bool mDisableVSync = true;
	[Min(1)] public int mUnlockedTargetFrameRate = 1000;
	public bool mCollectFastInternalProfile = true;
	public bool mCollectGarbageBetweenScenarios = true;

	[Header("FastSprite Backend")]
	[Tooltip("Auto selects the fastest validated backend for the environment. Emulator defaults to Compat Mesh; supported devices default to GPU Indirect. Force GPU Direct to test procedural compatibility without indirect arguments.")]
	public FastSpriteBackendMode mFastBackendMode = FastSpriteBackendMode.Auto;

	[Header("Lean Quick Iteration (~1 min)")]
	[Tooltip("Play Mode forces the lean production-focused Quick suite. Use Full Regression manually for broad compatibility coverage.")]
	public bool mForceQuickIterationSuite = true;
	[Min(1)] public int mQuickWarmupFrames = 3;
	[Min(6)] public int mQuickSampleFrames = 15;
	[Range(60.0f, 160.0f)] public float mQuickMaxDurationSeconds = 150.0f;

	[Header("5 Minute Budget")]
	[Tooltip("Core uses the shorter frame counts below even if this component still has the old 30/120 serialized values.")]
	public bool mUseFiveMinuteCorePreset = true;
	[Min(1)] public int mCoreWarmupFrames = 4;
	[Min(10)] public int mCoreSampleFrames = 20;
	[Tooltip("Hard stop for measurement. 270 seconds leaves about 30 seconds for scene cleanup and report writing before five minutes.")]
	public bool mEnforceTotalTimeBudget = true;
	[Range(60.0f, 290.0f)] public float mMaxTotalDurationSeconds = 270.0f;

	[Header("Live Benchmark Overlay")]
	[Tooltip("Show current renderer plus the latest Fast/Native CPU comparison. Display FPS may remain refresh-rate capped and is not used as the primary performance score.")]
	public bool mShowLiveOverlay = true;
	[Range(18, 48)] public int mLiveOverlayFontSize = 28;
	[Tooltip("Minimum real-time interval between FastSpriteRenderer and SpriteRenderer target switches. Values below 2 seconds are clamped to 2 seconds.")]
	[Min(2.0f)] public float mMinRendererSwitchIntervalSeconds = 2.0f;

	[Header("Uncapped Render Probe")]
	[Tooltip("Diagnostic only: manually call Camera.Render into a small RenderTexture and time the CPU submission call. This is NOT end-to-end GPU frame time; the primary score is Main Thread median + 60Hz headroom.")]
	public bool mEnableUncappedRenderProbe = true;
	[Range(1, 5)] public int mUncappedRenderProbeSamples = 3;
	[Range(64, 512)] public int mUncappedRenderProbeSize = 256;

	[Header("Finished Overlay")]
	[Tooltip("Shown only after measurement has stopped.")]
	public bool mShowFinishedOverlay = true;
	[Range(20, 72)] public int mFinishedOverlayFontSize = 42;

	[Header("Custom Suite")]
	public int[] mCustomCounts = { 1, 100, 1000, 5000 };
	public SceneProfile[] mCustomProfiles = { SceneProfile.FlatSameBatch };
	public BenchmarkCase[] mCustomCases = { BenchmarkCase.Static, BenchmarkCase.MoveAll, BenchmarkCase.ColorAll };
	[Min(1)] public int mCustomVariantCount = 8;
	public FastSpriteSortMode mCustomSortMode = FastSpriteSortMode.CameraDistance;

	[Header("Real Game MMO 2D Suite")]
	[Tooltip("Stable Sprite renderer counts for the integrated real-game scenes. Each count contains scene tiles/props, buildings, composite actors/monsters and sequence-frame effects at the same time.")]
	public int[] mRealGameCounts = { 3000, 6000, 10000 };

	[Header("Production Scaling 10k-50k (Real Nodes)")]
	[Tooltip("After Lean Quick, automatically run the real GameObject + Transform + FastSpriteRenderer production path in both Editor Play Mode and Player builds. This is the authoritative comparison against SpriteRenderer.")]
	public bool mRunProductionScalingAfterQuick = true;
	[Min(1)] public int mProductionScalingWarmupFrames = 2;
	[Min(6)] public int mProductionScalingSampleFrames = 10;

	[Header("Visual FPS Stress Demo")]
	[Tooltip("After the automatic production benchmark, run a non-measurement Fast -> Native -> Fast gameplay demo sized to make the stable display FPS difference visible. This is for visual inspection only; publication numbers still come from the benchmark above.")]
	public bool mRunVisualFPSStressAfterProduction = true;
	[Tooltip("Use the measured 50k Fast/Native MainThread times to scale the demo toward a visibly sub-60 Native frame rate while keeping Fast near the 60 Hz CPU budget.")]
	public bool mAutoScaleVisualFPSStress = true;
	[Range(60000, 160000)] public int mVisualFPSStressFallbackCount = 112000;
	[Range(30.0f, 50.0f)] public float mVisualFPSStressTargetNativeMS = 40.0f;
	[Range(12.0f, 16.0f)] public float mVisualFPSStressMaxFastMS = 15.0f;
	[Range(1.0f, 4.0f)] public float mVisualFPSStressWarmupSeconds = 2.0f;
	[Range(6.0f, 14.0f)] public float mVisualFPSStressSecondsPerRenderer = 8.0f;

	[Range(4, 16)] public int mRealGameCharacterParts = 8;
	[Range(2, 8)] public int mRealGameBuildingParts = 4;
	[Range(1, 4)] public int mRealGameEffectParts = 2;
	[Range(4, 32)] public int mRealGameSceneChunkCount = 16;
	[Range(1, 16)] public int mRealGameTextureVariants = 4;
	[Range(1, 64)] public int mRealGameSpawnRootsPerFrame = 12;
	[Range(2, 12)] public int mRealGameDynamicParts = 6;
	[Range(8.0f, 40.0f)] public float mRealGameCameraOrthographicSize = 18.0f;
	[Range(0.4f, 2.0f)] public float mRealGameWorldSpacing = 0.8f;
	[Tooltip("RealGame uses shorter but still statistically useful sampling by default so the 3000/6000/10000 integrated scenes complete in a practical time.")]
	public bool mUseRealGamePreset = true;
	[Min(1)] public int mRealGameWarmupFrames = 6;
	[Min(10)] public int mRealGameSampleFrames = 30;

	private const int GENERATED_VARIANT_COUNT = 16;
	private const int BENCHMARK_NATIVE_LAYER = 31;
	private const int BENCHMARK_NATIVE_LAYER_MASK = unchecked((int)0x80000000);
	private readonly List<Result> mResults = new();
	private readonly FrameTiming[] mFrameTimings = new FrameTiming[1];
	private readonly List<Texture2D> mOwnedVariantTextures = new();
	private readonly List<Sprite> mOwnedVariantSprites = new();
	private readonly List<Material> mOwnedVariantMaterials = new();
	private readonly List<UnityEngine.Object> mOwnedExtraAssets = new();
	private Sprite[] mTextureVariantSprites;
	private Material[] mMaterialVariants;
	private Sprite[] mRealGameAnimationFrames;
	private ProfilerRecorder mDrawCalls;
	private ProfilerRecorder mBatches;
	private ProfilerRecorder mSetPass;
	private ProfilerRecorder mVertices;
	private ProfilerRecorder mTriangles;
	private ProfilerRecorder mVBUpload;
	private ProfilerRecorder mIBUpload;
	private ProfilerRecorder mGCAlloc;
	private bool mRecordersStarted;
	private bool mFrameTimingEnabled;
	private int mMutationStep;
	private Texture2D mOwnedTexture;
	private Sprite mOwnedSpriteA;
	private Sprite mOwnedSpriteB;
	private Material mOwnedMaterial;
	private Texture2D mOwnedTightTexture;
	private Sprite mOwnedTightSpriteA;
	private Sprite mOwnedTightSpriteB;
	private bool mBenchmarkRunning;
	private bool mBenchmarkFinished;
	private int mOrderValidationChecks;
	private int mOrderValidationFailures;
	private string mFirstOrderValidationError;
	private int mOrderValidationSegment = -1;
	private Target mOrderValidationTarget;
	private bool mStoppedByTimeBudget;
	private bool mStopRequested;
	private long mBenchmarkStartTimestamp;
	private long mBenchmarkDeadlineTimestamp;
	private double mBenchmarkElapsedSeconds;
	private int mCompletedScenarioCount;
	private int mTotalScenarioCount;
	private int mCompletedCaseCount;
	private int mTotalCaseCount;
	private string mLastReportPath;
	private GUIStyle mFinishedOverlayStyle;
	private GUIStyle mLiveOverlayStyle;
	private int mLiveFPS;
	private int mLiveFPSFrameCount;
	private float mLiveFPSAccumulatedTime;
	private readonly string[] mLivePreparingLabels = new string[1001];
	private readonly string[] mLiveFastLabels = new string[1001];
	private readonly string[] mLiveNativeLabels = new string[1001];
	private bool mHasLiveTarget;
	private Target mLiveTarget;
	private double mLastTargetSwitchRealtime;
	private bool mPendingScenarioGC;
	private bool mPreparingProductionScene;
	private int mPreparingProductionCount;
	private int mPreparingProductionActivated;
	private int mBenchmarkBaseCullingMask = -1;
	private bool mBenchmarkCameraMaskCaptured;
	private bool mProductionNativeLayerVisible;
#if UNITY_EDITOR
	private readonly Dictionary<int, int> mBenchmarkSceneViewBaseMasks = new();
#endif
	private FastSpriteRenderSystem mLiveFastSystem;
	private bool mHasLiveComparison;
	private string mLiveComparisonText = string.Empty;
	private BenchmarkCase mLiveBenchmarkCase;
	private int mLiveActorCount;
	private int mLiveDepthSortChanges;
	private int mVisualSimulationStep;
	private bool mVisualFPSStressActive;
	private int mVisualFPSStressResolvedCount;
	private string mVisualFPSStressPhase = string.Empty;
	private double mVisualFPSStressPhaseStart;
	private double mVisualFPSStressPhaseEnd;
	private double mVisualFPSStressFastMeasuredFPS;
	private double mVisualFPSStressNativeMeasuredFPS;

	private void Awake()
	{
		for (int i = 0; i < mLiveFastLabels.Length; ++i)
		{
			string fps = i.ToString(CultureInfo.InvariantCulture);
			mLivePreparingLabels[i] = "FPS: " + fps + "\nRenderer: Preparing";
			mLiveFastLabels[i] = "FPS: " + fps + "\nRenderer: FastSpriteRenderer";
			mLiveNativeLabels[i] = "FPS: " + fps + "\nRenderer: SpriteRenderer";
		}
	}

	private void Update()
	{
#if UNITY_EDITOR
		if (mBenchmarkRunning && (mPreparingProductionScene || mLiveFastSystem != null))
		{
			syncProductionSceneViewNativeLayerVisibility();
		}
#endif
		if (!mShowLiveOverlay)
		{
			return;
		}
		float delta = Time.unscaledDeltaTime;
		if (delta <= 0.0f)
		{
			return;
		}

		++mLiveFPSFrameCount;
		mLiveFPSAccumulatedTime += delta;
		if (mLiveFPSAccumulatedTime < 0.25f)
		{
			return;
		}

		mLiveFPS = Mathf.Clamp(Mathf.RoundToInt(mLiveFPSFrameCount / mLiveFPSAccumulatedTime), 0, 1000);
		mLiveFPSFrameCount = 0;
		mLiveFPSAccumulatedTime = 0.0f;
	}

	private void OnGUI()
	{
		if (Event.current.type != EventType.Repaint)
		{
			return;
		}

		if (mShowLiveOverlay && mBenchmarkRunning)
		{
			if (mLiveOverlayStyle == null)
			{
				mLiveOverlayStyle = new GUIStyle(GUI.skin.box)
				{
					alignment = TextAnchor.MiddleLeft,
					fontSize = Mathf.Max(18, mLiveOverlayFontSize),
					fontStyle = FontStyle.Bold,
				};
				mLiveOverlayStyle.padding = new RectOffset(18, 18, 10, 10);
			}

			int fpsIndex = Mathf.Clamp(mLiveFPS, 0, 1000);
			if (mPreparingProductionScene)
			{
				float preparationProgress = mPreparingProductionCount > 0 ? mPreparingProductionActivated / (float)mPreparingProductionCount : 0.0f;
				string preparingText = "FPS: " + fpsIndex.ToString(CultureInfo.InvariantCulture) +
					"\nRenderer: Preparing real FastSpriteRenderer/SpriteRenderer nodes" +
					"\nNodes: " + mPreparingProductionActivated.ToString(CultureInfo.InvariantCulture) + "/" + mPreparingProductionCount.ToString(CultureInfo.InvariantCulture) +
					"  (" + Mathf.RoundToInt(preparationProgress * 100.0f).ToString(CultureInfo.InvariantCulture) + "%)";
				GUI.Box(new Rect(0.0f, 0.0f, Screen.width, Screen.height), preparingText, mLiveOverlayStyle);
			}
			else
			{
				float width = Mathf.Min(720.0f, Screen.width - 24.0f);
				float height = mVisualFPSStressActive ? 286.0f : (mLiveActorCount > 0 ? 178.0f : 122.0f);
				Rect rect = new(12.0f, 12.0f, width, height);
				string overlayText;
				if (!mHasLiveTarget)
				{
					overlayText = mLivePreparingLabels[fpsIndex];
				}
				else if (mLiveTarget == Target.Fast)
				{
					string backend = mLiveFastSystem != null ? mLiveFastSystem.getBackendDisplayName() : "Unknown";
					overlayText = mLiveFastLabels[fpsIndex] + "\nBackend: " + backend;
				}
				else
				{
					overlayText = mLiveNativeLabels[fpsIndex];
				}
				if (mLiveActorCount > 0)
				{
					overlayText += "\nCase: " + mLiveBenchmarkCase +
						"\nActors: " + mLiveActorCount.ToString(CultureInfo.InvariantCulture) +
						" | Motion: deterministic random-path | Y-sort changes: " + mLiveDepthSortChanges.ToString(CultureInfo.InvariantCulture);
				}
				if (mVisualFPSStressActive)
				{
					double now = Time.realtimeSinceStartupAsDouble;
					double remaining = Math.Max(0.0, mVisualFPSStressPhaseEnd - now);
					double frameMS = mLiveFPS > 0 ? 1000.0 / mLiveFPS : 0.0;
					overlayText = "VISUAL FPS STRESS  (stable display-FPS demo, not benchmark score)\n" + overlayText +
						"\nNodes: " + mVisualFPSStressResolvedCount.ToString(CultureInfo.InvariantCulture) +
						" | Phase: " + mVisualFPSStressPhase +
						" | Remaining: " + remaining.ToString("F1", CultureInfo.InvariantCulture) + "s" +
						"\nRolling display FPS: " + mLiveFPS.ToString(CultureInfo.InvariantCulture) +
						"  (~" + frameMS.ToString("F1", CultureInfo.InvariantCulture) + " ms/frame)" +
						"\nStable measured: FAST " + (mVisualFPSStressFastMeasuredFPS > 0.0 ? mVisualFPSStressFastMeasuredFPS.ToString("F1", CultureInfo.InvariantCulture) : "--") +
						" FPS | NATIVE " + (mVisualFPSStressNativeMeasuredFPS > 0.0 ? mVisualFPSStressNativeMeasuredFPS.ToString("F1", CultureInfo.InvariantCulture) : "--") + " FPS" +
						"\nWarmup excluded. Motion uses a realtime 60 Hz simulation clock.";
				}
				GUI.Box(rect, overlayText, mLiveOverlayStyle);
				if (!mVisualFPSStressActive && mHasLiveComparison && !string.IsNullOrEmpty(mLiveComparisonText))
				{
					float compareHeight = Mathf.Min(286.0f, Mathf.Max(160.0f, Screen.height - (mLiveActorCount > 0 ? 214.0f : 158.0f)));
					float compareY = mLiveActorCount > 0 ? 202.0f : 146.0f;
					Rect compareRect = new(12.0f, compareY, width, compareHeight);
					GUI.Box(compareRect, mLiveComparisonText, mLiveOverlayStyle);
				}
			}
		}

		if (!mShowFinishedOverlay || !mBenchmarkFinished || mBenchmarkRunning)
		{
			return;
		}

		if (mFinishedOverlayStyle == null)
		{
			mFinishedOverlayStyle = new GUIStyle(GUI.skin.box)
			{
				alignment = TextAnchor.MiddleCenter,
				fontSize = Mathf.Max(20, mFinishedOverlayFontSize),
				fontStyle = FontStyle.Bold,
				wordWrap = true,
			};
		}

		float finishedWidth = Mathf.Min(760.0f, Screen.width - 40.0f);
		float finishedHeight = Mathf.Min(mHasLiveComparison ? 520.0f : 260.0f, Screen.height - 40.0f);
		Rect finishedRect = new((Screen.width - finishedWidth) * 0.5f, (Screen.height - finishedHeight) * 0.5f, finishedWidth, finishedHeight);
		string reason = mStoppedByTimeBudget ? "\n已达到测试时间上限" : string.Empty;
		string progress = "\n完成场景: " + mCompletedScenarioCount + "/" + mTotalScenarioCount +
			"    完成用例: " + mCompletedCaseCount + "/" + mTotalCaseCount;
		string elapsed = "\n总耗时: " + mBenchmarkElapsedSeconds.ToString("F1", CultureInfo.InvariantCulture) + " 秒";
		GUI.Box(finishedRect, "测试结束" + reason + progress + elapsed + (mHasLiveComparison ? "\n\n" + mLiveComparisonText : string.Empty), mFinishedOverlayStyle);
	}

	private static bool isRealGameProfile(SceneProfile profile)
	{
		return profile == SceneProfile.MMO2DRealGame;
	}

	private int getEffectiveWarmupFrames(Scenario scenario)
	{
		if (mSuite == BenchmarkSuite.ProductionScaling)
		{
			return Mathf.Max(1, mProductionScalingWarmupFrames);
		}
		if (mSuite == BenchmarkSuite.Quick)
		{
			bool realGame = scenario != null && isRealGameProfile(scenario.mProfile);
			return realGame ? Mathf.Max(1, Mathf.Min(3, mQuickWarmupFrames)) : Mathf.Max(1, Mathf.Min(2, mQuickWarmupFrames));
		}
		if (scenario != null && isRealGameProfile(scenario.mProfile) && mUseRealGamePreset)
		{
			return Mathf.Max(1, mRealGameWarmupFrames);
		}
		// Forced-All uses the short Core preset for every microbenchmark scenario so every case is reached.
		if (mUseFiveMinuteCorePreset)
		{
			return Mathf.Max(1, Mathf.Min(mWarmupFrames, mCoreWarmupFrames));
		}
		return Mathf.Max(1, mWarmupFrames);
	}

	private int getEffectiveSampleFrames(Scenario scenario)
	{
		if (mSuite == BenchmarkSuite.ProductionScaling)
		{
			return Mathf.Max(6, mProductionScalingSampleFrames);
		}
		if (mSuite == BenchmarkSuite.Quick)
		{
			bool realGame = scenario != null && isRealGameProfile(scenario.mProfile);
			return realGame ? Mathf.Max(10, Mathf.Min(15, mQuickSampleFrames)) : Mathf.Max(6, Mathf.Min(10, mQuickSampleFrames));
		}
		if (scenario != null && isRealGameProfile(scenario.mProfile) && mUseRealGamePreset)
		{
			return Mathf.Max(10, mRealGameSampleFrames);
		}
		// Forced-All uses the short Core preset for every microbenchmark scenario so every case is reached.
		if (mUseFiveMinuteCorePreset)
		{
			return Mathf.Max(10, Mathf.Min(mSampleFrames, mCoreSampleFrames));
		}
		return Mathf.Max(10, mSampleFrames);
	}

	private bool isTimeBudgetExpired()
	{
		// Quick has a hard cap even if an older scene serialized mEnforceTotalTimeBudget=false.
		if (mSuite == BenchmarkSuite.Quick)
		{
			return Stopwatch.GetTimestamp() >= mBenchmarkDeadlineTimestamp;
		}
		// Full regression remains exhaustive, matching the historical All behavior.
		if (mSuite == BenchmarkSuite.All)
		{
			return false;
		}
		return mEnforceTotalTimeBudget && Stopwatch.GetTimestamp() >= mBenchmarkDeadlineTimestamp;
	}

	private double getBenchmarkElapsedSeconds()
	{
		if (mBenchmarkStartTimestamp <= 0)
		{
			return 0.0;
		}
		return (Stopwatch.GetTimestamp() - mBenchmarkStartTimestamp) / (double)Stopwatch.Frequency;
	}

	private IEnumerator Start()
	{
		bool chainProductionScaling = mRunProductionScalingAfterQuick && mForceQuickIterationSuite;
		if (mForceQuickIterationSuite)
		{
			mSuite = BenchmarkSuite.Quick;
		}
		yield return runAll();
		if (chainProductionScaling)
		{
			mSuite = BenchmarkSuite.ProductionScaling;
			yield return runAll();
			if (mRunVisualFPSStressAfterProduction)
			{
				yield return runVisualFPSStressDemo();
			}
		}
	}

	private void OnDestroy()
	{
#if UNITY_EDITOR
		restoreBenchmarkSceneViewCullingMasks();
#endif
	}

	[ContextMenu("Run Benchmark (Lean Quick)")]
	public void runFromContextMenu()
	{
		if (Application.isPlaying)
		{
			mSuite = BenchmarkSuite.Quick;
			StartCoroutine(runAll());
		}
		else
		{
			Debug.LogWarning("FastSpriteRendererBenchmark must run in Play Mode.");
		}
	}

	[ContextMenu("Run Benchmark (Production Scaling 10k/30k/50k, Real Nodes)")]
	public void runProductionScalingFromContextMenu()
	{
		if (Application.isPlaying)
		{
			mSuite = BenchmarkSuite.ProductionScaling;
			StartCoroutine(runAll());
		}
		else
		{
			Debug.LogWarning("FastSpriteRendererBenchmark must run in Play Mode.");
		}
	}

	[ContextMenu("Run Visual FPS Stress Demo (Fast -> Native -> Fast)")]
	public void runVisualFPSStressFromContextMenu()
	{
		if (Application.isPlaying)
		{
			StartCoroutine(runVisualFPSStressDemo());
		}
		else
		{
			Debug.LogWarning("FastSpriteRendererBenchmark must run in Play Mode.");
		}
	}

	[ContextMenu("Run Benchmark (Full Regression)")]
	public void runFullRegressionFromContextMenu()
	{
		if (Application.isPlaying)
		{
			mSuite = BenchmarkSuite.All;
			StartCoroutine(runAll());
		}
		else
		{
			Debug.LogWarning("FastSpriteRendererBenchmark must run in Play Mode.");
		}
	}

	public IEnumerator runAll()
	{
		if (mBenchmarkRunning)
		{
			yield break;
		}

		Application.SetStackTraceLogType(LogType.Log, StackTraceLogType.None);

		mResults.Clear();
		mOrderValidationChecks = 0;
		mOrderValidationFailures = 0;
		mFirstOrderValidationError = null;
		mBenchmarkRunning = true;
		mBenchmarkFinished = false;
		mStoppedByTimeBudget = false;
		mStopRequested = false;
		mCompletedScenarioCount = 0;
		mCompletedCaseCount = 0;
		mLastReportPath = null;
		mHasLiveTarget = false;
		mLiveFastSystem = null;
		mHasLiveComparison = false;
		mLiveComparisonText = string.Empty;
		mLiveActorCount = 0;
		mLiveDepthSortChanges = 0;
		mVisualSimulationStep = 0;
		mLiveFPS = 0;
		mLiveFPSFrameCount = 0;
		mLiveFPSAccumulatedTime = 0.0f;
		mPendingScenarioGC = false;
		mPreparingProductionScene = false;
		mPreparingProductionCount = 0;
		mPreparingProductionActivated = 0;
		Camera benchmarkCamera = getCamera();
		mBenchmarkCameraMaskCaptured = benchmarkCamera != null;
		mBenchmarkBaseCullingMask = benchmarkCamera != null ? benchmarkCamera.cullingMask : -1;
		mBenchmarkStartTimestamp = Stopwatch.GetTimestamp();
		double configuredBudget = mSuite == BenchmarkSuite.Quick ? Math.Min(150.0, mQuickMaxDurationSeconds) : mMaxTotalDurationSeconds;
		double budgetSeconds = Math.Max(60.0, Math.Min(290.0, configuredBudget));
		mBenchmarkDeadlineTimestamp = mBenchmarkStartTimestamp + (long)(budgetSeconds * Stopwatch.Frequency);

		prepareAssets();
		List<Scenario> plan = buildPlan();
		mTotalScenarioCount = plan.Count;
		mTotalCaseCount = 0;
		for (int i = 0; i < plan.Count; ++i)
		{
			mTotalCaseCount += plan[i].mCases.Count;
		}

		int microWarmupFrames = getEffectiveWarmupFrames(null);
		int microSampleFrames = getEffectiveSampleFrames(null);
		Scenario realGameProbe = new() { mProfile = SceneProfile.MMO2DRealGame };
		int realGameWarmupFrames = getEffectiveWarmupFrames(realGameProbe);
		int realGameSampleFrames = getEffectiveSampleFrames(realGameProbe);
		Debug.Log("[FastSprite Benchmark] Suite=" + mSuite + " | Scenarios=" + plan.Count + " | Cases=" + mTotalCaseCount +
			" | ABBA=" + mUseSandwichOrder +
			" | Micro=" + microWarmupFrames + "/" + microSampleFrames +
			" | RealGame=" + realGameWarmupFrames + "/" + realGameSampleFrames +
			" | Budget=" + budgetSeconds.ToString("F0", CultureInfo.InvariantCulture) + "s" +
			" | LiveOverlay=" + mShowLiveOverlay +
			" | CompareMetric=MainThreadMedian/60HzHeadroom/RenderSubmitCPU/P95/Mutation/DrawCalls" +
			" | GameplayMotion=DeterministicPseudoRandom/Visible/RealtimeYSort" +
			" | MinRendererSwitch=" + Mathf.Max(2.0f, mMinRendererSwitchIntervalSeconds).ToString("F2", CultureInfo.InvariantCulture) + "s" +
			" | GPUDriven=true | BackendMode=" + mFastBackendMode +
			" | Emulator=" + FastSpriteRenderSystem.isAndroidEmulatorEnvironment() +
			" | GPURoot=" + getGPUGroupDiagnostic());

		int oldVSync = QualitySettings.vSyncCount;
		int oldTargetFrameRate = Application.targetFrameRate;
		if (mDisableVSync)
		{
			QualitySettings.vSyncCount = 0;
			Application.targetFrameRate = Mathf.Max(1, mUnlockedTargetFrameRate);
		}

		startRecorders();
		try
		{
			for (int scenarioIndex = 0; scenarioIndex < plan.Count && !mStopRequested; ++scenarioIndex)
			{
				if (isTimeBudgetExpired())
				{
					mStoppedByTimeBudget = true;
					mStopRequested = true;
					break;
				}

				Scenario scenario = plan[scenarioIndex];
				bool productionRealNodes = scenario.mProfile == SceneProfile.MMO2DRealGame;
				if (productionRealNodes)
				{
					mPreparingProductionScene = true;
					mPreparingProductionCount = Mathf.Max(0, scenario.mCount * 2);
					mPreparingProductionActivated = 0;
					setProductionNativeLayerVisible(false);
					yield return null;
				}

				PairScene scene = createPairScene(scenario);
				try
				{
					if (productionRealNodes)
					{
						yield return prepareProductionSceneSinglePass(scene);
					}
					for (int caseIndex = 0; caseIndex < scenario.mCases.Count && !mStopRequested; ++caseIndex)
					{
						if (isTimeBudgetExpired())
						{
							mStoppedByTimeBudget = true;
							mStopRequested = true;
							break;
						}

						BenchmarkCase benchmarkCase = scenario.mCases[caseIndex];
						Target[] order = mUseSandwichOrder
							? new[] { Target.Fast, Target.Native, Target.Native, Target.Fast }
							: new[] { Target.Fast, Target.Native };

						bool completedCase = true;
						for (int segment = 0; segment < order.Length; ++segment)
						{
							if (isTimeBudgetExpired())
							{
								mStoppedByTimeBudget = true;
								mStopRequested = true;
								completedCase = false;
								break;
							}
							yield return runSegment(scene, order[segment], benchmarkCase, segment);
							if (mStopRequested)
							{
								completedCase = false;
								break;
							}
						}

						if (completedCase)
						{
							++mCompletedCaseCount;
							logCaseSummary(scenario, benchmarkCase);
						}
					}
					if (!mStopRequested && scenarioIndex + 1 < plan.Count)
					{
						yield return waitForRendererSwitchWindow(scene, Target.Fast, mLiveBenchmarkCase);
					}
				}
				finally
				{
					disposePairScene(scene);
				}

				if (!mStopRequested)
				{
					++mCompletedScenarioCount;
				}
				if (mCollectGarbageBetweenScenarios && !mStopRequested)
				{
					mPendingScenarioGC = true;
				}
			}
		}
		finally
		{
			stopRecorders();
			if (mPendingScenarioGC)
			{
				GC.Collect();
				mPendingScenarioGC = false;
			}
			QualitySettings.vSyncCount = oldVSync;
			Application.targetFrameRate = oldTargetFrameRate;
			Camera restoreCamera = getCamera();
			if (restoreCamera != null && mBenchmarkCameraMaskCaptured)
			{
				restoreCamera.cullingMask = mBenchmarkBaseCullingMask;
			}
#if UNITY_EDITOR
			restoreBenchmarkSceneViewCullingMasks();
#endif
			mPreparingProductionScene = false;
			disposeOwnedAssets();
		}

		mBenchmarkElapsedSeconds = getBenchmarkElapsedSeconds();
		string report = buildReport();
		string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
		string suiteTag = mSuite.ToString();
		string path = Path.Combine(Application.persistentDataPath, "FastSpriteRendererBenchmark_V36RC1_" + suiteTag + "_" + timestamp + ".csv");
		File.WriteAllText(path, report, Encoding.UTF8);
		mBenchmarkElapsedSeconds = getBenchmarkElapsedSeconds();
		string metaPath = Path.Combine(Application.persistentDataPath, "FastSpriteRendererBenchmark_V36RC1_" + suiteTag + "_" + timestamp + "_meta.txt");
		File.WriteAllText(metaPath, buildMetadata(plan), Encoding.UTF8);
		mBenchmarkElapsedSeconds = getBenchmarkElapsedSeconds();
		mLastReportPath = path;
		Debug.Log("[FastSprite Benchmark] Output=" + path + " | Meta=" + metaPath);
		Debug.Log("[FastSprite Benchmark] Finished | Elapsed=" +
			mBenchmarkElapsedSeconds.ToString("F1", CultureInfo.InvariantCulture) + "s | Cases=" + mCompletedCaseCount + "/" + mTotalCaseCount +
			" | OrderCheck=" + mOrderValidationChecks + "/" + mOrderValidationFailures +
			(mStoppedByTimeBudget ? " | TimeBudgetReached=True" : string.Empty));

		mBenchmarkRunning = false;
		mBenchmarkFinished = true;
	}

	private int resolveVisualFPSStressCount()
	{
		int fallback = Mathf.Clamp(mVisualFPSStressFallbackCount, 60000, 160000);
		if (!mAutoScaleVisualFPSStress || mResults.Count == 0)
		{
			return fallback;
		}

		int highestCount = 0;
		double nativeMainSum = 0.0;
		double fastMainSum = 0.0;
		int nativeSamples = 0;
		int fastSamples = 0;
		for (int i = 0; i < mResults.Count; ++i)
		{
			Result result = mResults[i];
			if (result.mProfile != SceneProfile.MMO2DRealGame || result.mCase != BenchmarkCase.RealGameGameplayLoop)
			{
				continue;
			}
			if (result.mCount < highestCount || result.mMainThread <= 0.0)
			{
				continue;
			}
			if (result.mCount > highestCount)
			{
				highestCount = result.mCount;
				nativeMainSum = 0.0;
				fastMainSum = 0.0;
				nativeSamples = 0;
				fastSamples = 0;
			}
			if (result.mTarget == Target.Native)
			{
				nativeMainSum += result.mMainThread;
				++nativeSamples;
			}
			else if (result.mTarget == Target.Fast)
			{
				fastMainSum += result.mMainThread;
				++fastSamples;
			}
		}
		if (highestCount <= 0 || nativeSamples <= 0)
		{
			return fallback;
		}

		double nativeMainMS = nativeMainSum / nativeSamples;
		if (nativeMainMS <= 0.01)
		{
			return fallback;
		}
		double scale = mVisualFPSStressTargetNativeMS / nativeMainMS;
		if (fastSamples > 0)
		{
			double fastMainMS = fastMainSum / fastSamples;
			if (fastMainMS > 0.01)
			{
				double fastSafeScale = mVisualFPSStressMaxFastMS / fastMainMS;
				scale = Math.Min(scale, fastSafeScale);
			}
		}
		scale = Mathf.Clamp((float)scale, 1.25f, 3.0f);
		int resolved = Mathf.RoundToInt((float)(highestCount * scale / 1000.0)) * 1000;
		return Mathf.Clamp(resolved, 60000, 160000);
	}

	private void resetVisualFPSCounter()
	{
		mLiveFPSFrameCount = 0;
		mLiveFPSAccumulatedTime = 0.0f;
		mLiveFPS = 0;
	}

	private void applyRealGameVisualPreviewAtStep(PairScene scene, Target target, BenchmarkCase benchmarkCase, int step)
	{
		if (scene == null || scene.mRealGame == null)
		{
			return;
		}
		int measuredStep = mMutationStep;
		mMutationStep = Mathf.Max(1, step);
		mLiveDepthSortChanges = 0;
		switch (benchmarkCase)
		{
			case BenchmarkCase.RealGameMoveAndSort:
			case BenchmarkCase.RealGameDepthSortChurn:
			case BenchmarkCase.RealGameGameplayLoop:
			case BenchmarkCase.RealGameEverything:
				moveRealGameActors(scene, target, mMutationStep, benchmarkCase == BenchmarkCase.RealGameDepthSortChurn ? 1.15f : 1.0f);
				updateRealGameDepthSorting(scene, target, 1.0f, benchmarkCase == BenchmarkCase.RealGameDepthSortChurn);
				animateRealGameEffects(scene, target);
				if (benchmarkCase == BenchmarkCase.RealGameGameplayLoop || benchmarkCase == BenchmarkCase.RealGameEverything)
				{
					animateRealGameActorsVisualStable(scene, target);
				}
				break;
			case BenchmarkCase.RealGameAnimationStorm:
				animateRealGameEffects(scene, target);
				animateRealGameActors(scene, target, true);
				flashRealGameActors(scene, target, 0.25f);
				break;
			case BenchmarkCase.RealGamePoolChurn:
				applyRealGamePoolChurn(scene, target);
				animateRealGameEffects(scene, target);
				break;
		}
		mMutationStep = measuredStep;
	}

	private IEnumerator runVisualFPSStressDemo()
	{
		if (mBenchmarkRunning)
		{
			yield break;
		}

		int stressCount = resolveVisualFPSStressCount();
		mVisualFPSStressResolvedCount = stressCount;
		mVisualFPSStressActive = true;
		mBenchmarkRunning = true;
		mBenchmarkFinished = false;
		mStoppedByTimeBudget = false;
		mStopRequested = false;
		mHasLiveTarget = false;
		resetVisualFPSCounter();
		mLiveDepthSortChanges = 0;
		mVisualSimulationStep = 0;
		mVisualFPSStressFastMeasuredFPS = 0.0;
		mVisualFPSStressNativeMeasuredFPS = 0.0;
		mLiveBenchmarkCase = BenchmarkCase.RealGameGameplayLoop;

		int oldVSync = QualitySettings.vSyncCount;
		int oldTargetFrameRate = Application.targetFrameRate;
		Camera benchmarkCamera = getCamera();
		int oldMask = benchmarkCamera != null ? benchmarkCamera.cullingMask : -1;
		mBenchmarkBaseCullingMask = oldMask;
		mBenchmarkCameraMaskCaptured = benchmarkCamera != null;

		Scenario scenario = new()
		{
			mID = 39000 + stressCount,
			mProfile = SceneProfile.MMO2DRealGame,
			mCount = stressCount,
			mVariantCount = Mathf.Max(1, mRealGameTextureVariants),
			mSortMode = FastSpriteSortMode.CameraDistance,
		};
		scenario.mCases.Add(BenchmarkCase.RealGameGameplayLoop);

		PairScene scene = null;
		prepareAssets();
		try
		{
			QualitySettings.vSyncCount = 0;
			Application.targetFrameRate = Mathf.Max(1, mUnlockedTargetFrameRate);

			mPreparingProductionScene = true;
			mPreparingProductionCount = stressCount * 2;
			mPreparingProductionActivated = 0;
			setProductionNativeLayerVisible(false);
			yield return null;

			scene = createPairScene(scenario);
			yield return prepareProductionSceneSinglePass(scene);
			mLiveActorCount = scene.mRealGame != null ? scene.mRealGame.mComposition.mActorCount : 0;

			Debug.Log("[FastSprite VisualFPS] Start | Nodes=" + stressCount +
				" | TargetNativeMS=" + mVisualFPSStressTargetNativeMS.ToString("F1", CultureInfo.InvariantCulture) +
				" | MaxFastMS=" + mVisualFPSStressMaxFastMS.ToString("F1", CultureInfo.InvariantCulture) +
				" | WarmupSeconds=" + mVisualFPSStressWarmupSeconds.ToString("F1", CultureInfo.InvariantCulture) +
				" | MeasureSeconds=" + mVisualFPSStressSecondsPerRenderer.ToString("F1", CultureInfo.InvariantCulture) +
				" | Sequence=Fast/Native/Fast | Gameplay=Move+Staggered10HzActorAnimation+RealtimeYSort/NoColorFlash | SimulationClock=Realtime60Hz");

			Target[] sequence = { Target.Fast, Target.Native, Target.Fast };
			for (int phase = 0; phase < sequence.Length; ++phase)
			{
				Target target = sequence[phase];
				prepareTarget(scene, target);
				prepareRealGameCaseBaseline(scene, target);
				mHasLiveTarget = true;
				mLiveTarget = target;
				mLiveFastSystem = scene.mFastSystem;
				mVisualSimulationStep = 0;

				double simulationStart = Time.realtimeSinceStartupAsDouble;
				double warmupSeconds = Math.Max(1.0, mVisualFPSStressWarmupSeconds);
				mVisualFPSStressPhase = (target == Target.Fast ? "FAST" : "NATIVE") + " WARMUP";
				mVisualFPSStressPhaseStart = simulationStart;
				mVisualFPSStressPhaseEnd = simulationStart + warmupSeconds;
				while (Time.realtimeSinceStartupAsDouble < mVisualFPSStressPhaseEnd)
				{
					double now = Time.realtimeSinceStartupAsDouble;
					int logicalStep = Mathf.Max(1, (int)((now - simulationStart) * 60.0) + 1);
					applyRealGameVisualPreviewAtStep(scene, target, BenchmarkCase.RealGameGameplayLoop, logicalStep);
					yield return null;
				}

				// One clean frame boundary after warmup, then reset the rolling overlay FPS.
				yield return null;
				resetVisualFPSCounter();
				double measureStart = Time.realtimeSinceStartupAsDouble;
				double measureSeconds = Math.Max(6.0, mVisualFPSStressSecondsPerRenderer);
				mVisualFPSStressPhase = (target == Target.Fast ? "FAST" : "NATIVE") + " MEASURE";
				mVisualFPSStressPhaseStart = measureStart;
				mVisualFPSStressPhaseEnd = measureStart + measureSeconds;

				int phaseFrames = 0;
				while (Time.realtimeSinceStartupAsDouble < mVisualFPSStressPhaseEnd)
				{
					double now = Time.realtimeSinceStartupAsDouble;
					int logicalStep = Mathf.Max(1, (int)((now - simulationStart) * 60.0) + 1);
					applyRealGameVisualPreviewAtStep(scene, target, BenchmarkCase.RealGameGameplayLoop, logicalStep);
					++phaseFrames;
					yield return null;
				}

				double elapsed = Math.Max(0.0001, Time.realtimeSinceStartupAsDouble - measureStart);
				double avgFPS = phaseFrames / elapsed;
				double avgFrameMS = avgFPS > 0.0 ? 1000.0 / avgFPS : 0.0;
				if (target == Target.Native)
				{
					mVisualFPSStressNativeMeasuredFPS = avgFPS;
				}
				else
				{
					mVisualFPSStressFastMeasuredFPS = avgFPS;
				}
				Debug.Log("[FastSprite VisualFPS] StableTarget=" + target +
					" | Nodes=" + stressCount +
					" | StableFPS=" + avgFPS.ToString("F1", CultureInfo.InvariantCulture) +
					" | StableFrameMS=" + avgFrameMS.ToString("F2", CultureInfo.InvariantCulture) +
					" | Frames=" + phaseFrames.ToString(CultureInfo.InvariantCulture) +
					" | MeasureElapsed=" + elapsed.ToString("F2", CultureInfo.InvariantCulture) + "s" +
					" | YSortChanges(last)=" + mLiveDepthSortChanges.ToString(CultureInfo.InvariantCulture));
			}
		}
		finally
		{
			if (scene != null)
			{
				disposePairScene(scene);
			}
			QualitySettings.vSyncCount = oldVSync;
			Application.targetFrameRate = oldTargetFrameRate;
			Camera restoreCamera = getCamera();
			if (restoreCamera != null && mBenchmarkCameraMaskCaptured)
			{
				restoreCamera.cullingMask = oldMask;
			}
#if UNITY_EDITOR
			restoreBenchmarkSceneViewCullingMasks();
#endif
			mPreparingProductionScene = false;
			mVisualFPSStressActive = false;
			mVisualFPSStressPhase = string.Empty;
			mLiveActorCount = 0;
			mLiveDepthSortChanges = 0;
			disposeOwnedAssets();
			mBenchmarkRunning = false;
			mBenchmarkFinished = true;
		}

		Debug.Log("[FastSprite VisualFPS] Finished | Nodes=" + stressCount +
			" | StableFastFPS=" + mVisualFPSStressFastMeasuredFPS.ToString("F1", CultureInfo.InvariantCulture) +
			" | StableNativeFPS=" + mVisualFPSStressNativeMeasuredFPS.ToString("F1", CultureInfo.InvariantCulture) +
			" | Sequence=Fast/Native/Fast");
	}

	private double measureUncappedRenderProbe(PairScene scene, Target target)
	{
		if (!mEnableUncappedRenderProbe || GraphicsSettings.currentRenderPipeline != null)
		{
			return -1.0;
		}
		Camera camera = getCamera();
		if (camera == null)
		{
			return -1.0;
		}
		if (target == Target.Fast && scene != null && scene.mFastSystem != null)
		{
			scene.mFastSystem.flushNow();
		}

		bool restartRecorders = mRecordersStarted;
		if (restartRecorders)
		{
			stopRecorders();
		}
		int size = Mathf.Clamp(mUncappedRenderProbeSize, 64, 512);
		int samples = Mathf.Clamp(mUncappedRenderProbeSamples, 1, 5);
		RenderTexture probe = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGB32);
		RenderTexture oldTarget = camera.targetTexture;
		double[] timings = new double[samples];
		try
		{
			camera.targetTexture = probe;
			// One unmeasured render removes first-use RT/camera setup from the result.
			camera.Render();
			for (int i = 0; i < samples; ++i)
			{
				long start = Stopwatch.GetTimestamp();
				camera.Render();
				timings[i] = elapsedMS(start);
			}
		}
		finally
		{
			camera.targetTexture = oldTarget;
			RenderTexture.ReleaseTemporary(probe);
			if (restartRecorders)
			{
				startRecorders();
			}
		}
		Array.Sort(timings);
		return percentileSorted(timings, 0.50);
	}

	private IEnumerator runSegment(PairScene scene, Target target, BenchmarkCase benchmarkCase, int segment)
	{
		mOrderValidationSegment = segment;
		mOrderValidationTarget = target;
		mLiveBenchmarkCase = benchmarkCase;
		mLiveActorCount = scene.mRealGame != null ? scene.mRealGame.mComposition.mActorCount : 0;
		mLiveDepthSortChanges = 0;
		yield return prepareTargetWithVisualPacing(scene, target, benchmarkCase);
		prepareCaseBaseline(scene, target, benchmarkCase);
		if (mPendingScenarioGC)
		{
			yield return null;
			GC.Collect();
			mPendingScenarioGC = false;
		}
		mMutationStep = 0;
		int orderValidationChecks = 0;
		int orderValidationFailures = 0;

		for (int i = 0; i < getEffectiveWarmupFrames(scene.mScenario); ++i)
		{
			if (isTimeBudgetExpired())
			{
				mStoppedByTimeBudget = true;
				mStopRequested = true;
				yield break;
			}
			applyMutation(scene, target, benchmarkCase);
			yield return null;
			if (target == Target.Fast && isOrderCorrectnessCase(benchmarkCase))
			{
				validateFastPhysicalOrder(scene, benchmarkCase, false, ref orderValidationChecks, ref orderValidationFailures);
			}
		}

		int sampleFrames = getEffectiveSampleFrames(scene.mScenario);
		double[] wall = new double[sampleFrames];
		double mutationMS = 0.0;
		double drawCalls = 0.0;
		double batches = 0.0;
		double setPass = 0.0;
		double vertices = 0.0;
		double triangles = 0.0;
		double vbUpload = 0.0;
		double ibUpload = 0.0;
		double gcAlloc = 0.0;
		double[] cpuFrameSamples = new double[sampleFrames];
		double[] mainThreadSamples = new double[sampleFrames];
		double[] renderThreadSamples = new double[sampleFrames];
		double[] gpuFrameSamples = new double[sampleFrames];
		int cpuTimingFrames = 0;
		int gpuTimingFrames = 0;
		double fastInternalVB = 0.0;
		double fastInternalIB = 0.0;
		double fastSystemTotalMS = 0.0;
		double fastRendererScanMS = 0.0;
		double fastMembershipMS = 0.0;
		double fastBatchUpdateMS = 0.0;
		double fastTopologyMS = 0.0;
		double fastElementScanMS = 0.0;
		double fastGeometryBuildMS = 0.0;
		double fastVertexUploadMS = 0.0;
		double fastSortIndexMS = 0.0;
		double fastBoundsMS = 0.0;
		double fastTransformChangedCount = 0.0;
		double fastEasyECSBurstTransformCount = 0.0;
		double fastEasyECSRuntimeInactiveGateCount = 0.0;
		double fastRootTransformCheckedCount = 0.0;
		double fastRootTransformChangedCount = 0.0;
		double fastRootChildPropagatedCount = 0.0;
		double fastRootMotionScannedElementCount = 0.0;
		double fastRootMotionDirtyElementCount = 0.0;
		double fastRootMotionQuadFastPathCount = 0.0;
		double fastTransformTrackingAddCount = 0.0;
		double fastTransformTrackingRemoveCount = 0.0;
		double fastTransformTrackingFullRebuildCount = 0.0;
		double fastSortGroupUpdateMS = 0.0;
		double fastGPUDrivenActive = 0.0;
		double fastGPUDrivenDirtyBuildMS = 0.0;
		double fastGPUDrivenPlanBuildMS = 0.0;
		double fastGPUDrivenUploadMS = 0.0;
		double fastGPUDrivenCommandBuildMS = 0.0;
		double fastGPUDrivenDrawCount = 0.0;
		double fastGPUDrivenInstanceCount = 0.0;
		double fastGPUDrivenDirtyRendererCount = 0.0;
		double fastGPUDrivenHotWriteCount = 0.0;
		double fastGPUDrivenSpriteAssetCommitCount = 0.0;
		double fastGPUDrivenGeometryUploadBytes = 0.0;
		double fastGPUDrivenInstanceUploadBytes = 0.0;
		double fastGPUDrivenOrderUploadBytes = 0.0;
		double fastGPUDrivenGeometryUploadCalls = 0.0;
		double fastGPUDrivenInstanceUploadCalls = 0.0;
		double fastGPUDrivenOrderUploadCalls = 0.0;
		double fastGPUDrivenDirtyDensityChunkDispatchCount = 0.0;
		double fastGPUDrivenLogicalBatchSkipCount = 0.0;
		double fastMembershipCheckCount = 0.0;
		double fastMembershipChangedCount = 0.0;
		double fastSortingOrderFastTransferCount = 0.0;
		double fastSortingOrderTransferGroupCount = 0.0;
		double fastSortGroupDirtyCount = 0.0;
		double fastSortGroupNoMoveCount = 0.0;
		double fastSortGroupLocalRepairCount = 0.0;
		double fastSortGroupAdjacentChunkMoveCount = 0.0;
		double fastSortGroupGlobalRelocateCount = 0.0;
		double fastSortGroupMovedSlots = 0.0;
		double fastSortGroupBatchRepairLayerCount = 0.0;
		double fastSortGroupBatchRepairNodeCount = 0.0;
		double fastSortGroupParallelSortNodeCount = 0.0;
		double fastSortGroupParallelSortRunCount = 0.0;
		double fastSortGroupParallelSortDispatchCount = 0.0;
		double fastTopologyRebuildCount = 0.0;
		double fastDirtyElementCount = 0.0;
		double fastUVOnlyElementCount = 0.0;
		double fastUVColorOnlyElementCount = 0.0;
		double fastVertexUploadCallCount = 0.0;
		double fastIndexUploadCallCount = 0.0;
		int gc0Start = GC.CollectionCount(0);
		int actualSampleFrames = 0;

		for (int frame = 0; frame < sampleFrames; ++frame)
		{
			if (isTimeBudgetExpired())
			{
				mStoppedByTimeBudget = true;
				mStopRequested = true;
				break;
			}
			long frameStart = Stopwatch.GetTimestamp();
			long mutationStart = Stopwatch.GetTimestamp();
			applyMutation(scene, target, benchmarkCase);
			mutationMS += elapsedMS(mutationStart);

			FrameTimingManager.CaptureFrameTimings();
			yield return null;

			wall[frame] = elapsedMS(frameStart);
			++actualSampleFrames;
			if (target == Target.Fast && isOrderCorrectnessCase(benchmarkCase))
			{
				validateFastPhysicalOrder(scene, benchmarkCase, true, ref orderValidationChecks, ref orderValidationFailures);
			}
			if (mDrawCalls.Valid)
			{
				drawCalls += mDrawCalls.LastValue;
			}
			if (mBatches.Valid)
			{
				batches += mBatches.LastValue;
			}
			if (mSetPass.Valid)
			{
				setPass += mSetPass.LastValue;
			}
			if (mVertices.Valid)
			{
				vertices += mVertices.LastValue;
			}
			if (mTriangles.Valid)
			{
				triangles += mTriangles.LastValue;
			}
			if (mVBUpload.Valid)
			{
				vbUpload += mVBUpload.LastValue;
			}
			if (mIBUpload.Valid)
			{
				ibUpload += mIBUpload.LastValue;
			}
			if (mGCAlloc.Valid)
			{
				gcAlloc += mGCAlloc.LastValue;
			}

			if (mFrameTimingEnabled && FrameTimingManager.GetLatestTimings(1, mFrameTimings) > 0)
			{
				FrameTiming timing = mFrameTimings[0];
				if (timing.cpuFrameTime > 0.0 && timing.cpuFrameTime < 1000.0 && cpuTimingFrames < sampleFrames)
				{
					cpuFrameSamples[cpuTimingFrames] = timing.cpuFrameTime;
					mainThreadSamples[cpuTimingFrames] = timing.cpuMainThreadFrameTime;
					renderThreadSamples[cpuTimingFrames] = timing.cpuRenderThreadFrameTime;
					++cpuTimingFrames;
				}
				if (timing.gpuFrameTime > 0.0 && timing.gpuFrameTime < 1000.0 && gpuTimingFrames < sampleFrames)
				{
					gpuFrameSamples[gpuTimingFrames++] = timing.gpuFrameTime;
				}
			}

			if (target == Target.Fast && scene.mFastSystem != null)
			{
				fastInternalVB += scene.mFastSystem.getVertexUploadBytes();
				fastInternalIB += scene.mFastSystem.getIndexUploadBytes();
				if (mCollectFastInternalProfile)
				{
					FastSpriteFrameProfile profile = scene.mFastSystem.getLastProfile();
					fastSystemTotalMS += profile.mTotalMS;
					fastRendererScanMS += profile.mRendererScanMS;
					fastMembershipMS += profile.mMembershipMS;
					fastBatchUpdateMS += profile.mBatchUpdateMS;
					fastTopologyMS += profile.mTopologyMS;
					fastElementScanMS += profile.mElementScanMS;
					fastGeometryBuildMS += profile.mGeometryBuildMS;
					fastVertexUploadMS += profile.mVertexUploadMS;
					fastSortIndexMS += profile.mSortIndexMS;
					fastBoundsMS += profile.mBoundsMS;
					fastTransformChangedCount += profile.mTransformChangedCount;
					fastEasyECSBurstTransformCount += profile.mEasyECSBurstTransformCount;
					fastEasyECSRuntimeInactiveGateCount += profile.mEasyECSRuntimeInactiveGateCount;
					fastRootTransformCheckedCount += profile.mRootTransformCheckedCount;
					fastRootTransformChangedCount += profile.mRootTransformChangedCount;
					fastRootChildPropagatedCount += profile.mRootChildPropagatedCount;
					fastRootMotionScannedElementCount += profile.mRootMotionScannedElementCount;
					fastRootMotionDirtyElementCount += profile.mRootMotionDirtyElementCount;
					fastRootMotionQuadFastPathCount += profile.mRootMotionQuadFastPathCount;
					fastTransformTrackingAddCount += profile.mTransformTrackingAddCount;
					fastTransformTrackingRemoveCount += profile.mTransformTrackingRemoveCount;
					fastTransformTrackingFullRebuildCount += profile.mTransformTrackingFullRebuildCount;
					fastSortGroupUpdateMS += profile.mSortGroupUpdateMS;
					fastGPUDrivenActive += profile.mGPUDrivenActive;
					fastGPUDrivenDirtyBuildMS += profile.mGPUDrivenDirtyBuildMS;
					fastGPUDrivenPlanBuildMS += profile.mGPUDrivenPlanBuildMS;
					fastGPUDrivenUploadMS += profile.mGPUDrivenUploadMS;
					fastGPUDrivenCommandBuildMS += profile.mGPUDrivenCommandBuildMS;
					fastGPUDrivenDrawCount += profile.mGPUDrivenDrawCount;
					fastGPUDrivenInstanceCount += profile.mGPUDrivenInstanceCount;
					fastGPUDrivenDirtyRendererCount += profile.mGPUDrivenDirtyRendererCount;
					fastGPUDrivenHotWriteCount += profile.mGPUDrivenHotWriteCount;
					fastGPUDrivenSpriteAssetCommitCount += profile.mGPUDrivenSpriteAssetCommitCount;
					fastGPUDrivenGeometryUploadBytes += profile.mGPUDrivenGeometryUploadBytes;
					fastGPUDrivenInstanceUploadBytes += profile.mGPUDrivenInstanceUploadBytes;
					fastGPUDrivenOrderUploadBytes += profile.mGPUDrivenOrderUploadBytes;
					fastGPUDrivenGeometryUploadCalls += profile.mGPUDrivenGeometryUploadCalls;
					fastGPUDrivenInstanceUploadCalls += profile.mGPUDrivenInstanceUploadCalls;
					fastGPUDrivenOrderUploadCalls += profile.mGPUDrivenOrderUploadCalls;
					fastGPUDrivenDirtyDensityChunkDispatchCount += profile.mGPUDrivenDirtyDensityChunkDispatchCount;
					fastGPUDrivenLogicalBatchSkipCount += profile.mGPUDrivenLogicalBatchSkipCount;
					fastMembershipCheckCount += profile.mMembershipCheckCount;
					fastMembershipChangedCount += profile.mMembershipChangedCount;
					fastSortingOrderFastTransferCount += profile.mSortingOrderFastTransferCount;
					fastSortingOrderTransferGroupCount += profile.mSortingOrderTransferGroupCount;
					fastSortGroupDirtyCount += profile.mSortGroupDirtyCount;
					fastSortGroupNoMoveCount += profile.mSortGroupNoMoveCount;
					fastSortGroupLocalRepairCount += profile.mSortGroupLocalRepairCount;
					fastSortGroupAdjacentChunkMoveCount += profile.mSortGroupAdjacentChunkMoveCount;
					fastSortGroupGlobalRelocateCount += profile.mSortGroupGlobalRelocateCount;
					fastSortGroupMovedSlots += profile.mSortGroupMovedSlots;
					fastSortGroupBatchRepairLayerCount += profile.mSortGroupBatchRepairLayerCount;
					fastSortGroupBatchRepairNodeCount += profile.mSortGroupBatchRepairNodeCount;
					fastSortGroupParallelSortNodeCount += profile.mSortGroupParallelSortNodeCount;
					fastSortGroupParallelSortRunCount += profile.mSortGroupParallelSortRunCount;
					fastSortGroupParallelSortDispatchCount += profile.mSortGroupParallelSortDispatchCount;
					fastTopologyRebuildCount += profile.mTopologyRebuildCount;
					fastDirtyElementCount += profile.mDirtyElementCount;
					fastUVOnlyElementCount += profile.mUVOnlyElementCount;
					fastUVColorOnlyElementCount += profile.mUVColorOnlyElementCount;
					fastVertexUploadCallCount += profile.mVertexUploadCallCount;
					fastIndexUploadCallCount += profile.mIndexUploadCallCount;
				}
			}
		}

		if (target == Target.Fast &&
			(benchmarkCase == BenchmarkCase.RealGameMoveAndSort || benchmarkCase == BenchmarkCase.RealGameDepthSortChurn ||
			 benchmarkCase == BenchmarkCase.RealGamePoolChurn || benchmarkCase == BenchmarkCase.RealGameEverything ||
			 benchmarkCase == BenchmarkCase.RealGameGameplayLoop) &&
			actualSampleFrames > 0)
		{
			validateFastPhysicalOrder(scene, benchmarkCase, true, ref orderValidationChecks, ref orderValidationFailures);
		}

		// A time-budget stop can happen in the middle of a segment. Discard that partial segment
		// instead of mixing an incomplete Fast/Native sample into the final comparison.
		if (mStopRequested || actualSampleFrames <= 0)
		{
			yield break;
		}
		double renderProbeMedianMS = measureUncappedRenderProbe(scene, target);
		double[] measuredWall;
		if (actualSampleFrames == wall.Length)
		{
			measuredWall = wall;
		}
		else
		{
			measuredWall = new double[actualSampleFrames];
			Array.Copy(wall, measuredWall, actualSampleFrames);
		}
		Array.Sort(measuredWall);
		double mean = 0.0;
		for (int i = 0; i < measuredWall.Length; ++i)
		{
			mean += measuredWall[i];
		}
		mean /= measuredWall.Length;

		Scenario scenario = scene.mScenario;
		mResults.Add(new Result
		{
			mScenarioID = scenario.mID,
			mSegment = segment,
			mTarget = target,
			mProfile = scenario.mProfile,
			mCase = benchmarkCase,
			mSortMode = scenario.mSortMode,
			mCount = scenario.mCount,
			mVariantCount = scenario.mVariantCount,
			mVisibleFraction = scenario.getVisibleFraction(),
			mFrames = actualSampleFrames,
			mWallMean = mean,
			mWallMedian = percentileSorted(measuredWall, 0.50),
			mWallP95 = percentileSorted(measuredWall, 0.95),
			mWallP99 = percentileSorted(measuredWall, 0.99),
				mRenderProbeMedianMS = renderProbeMedianMS,
			mMutationMean = mutationMS / actualSampleFrames,
			mDrawCalls = drawCalls / actualSampleFrames,
			mBatches = batches / actualSampleFrames,
			mSetPass = setPass / actualSampleFrames,
			mVertices = vertices / actualSampleFrames,
			mTriangles = triangles / actualSampleFrames,
			mVBUpload = vbUpload / actualSampleFrames,
			mIBUpload = ibUpload / actualSampleFrames,
			mGCAlloc = gcAlloc / actualSampleFrames,
			mGCCollections0 = GC.CollectionCount(0) - gc0Start,
			mCPUFrame = percentilePrefix(cpuFrameSamples, cpuTimingFrames, 0.50),
			mMainThread = percentilePrefix(mainThreadSamples, cpuTimingFrames, 0.50),
			mRenderThread = percentilePrefix(renderThreadSamples, cpuTimingFrames, 0.50),
			mGPUFrame = percentilePrefix(gpuFrameSamples, gpuTimingFrames, 0.50),
			mFastBatchCount = target == Target.Fast && scene.mFastSystem != null ? scene.mFastSystem.getBatchCount() : 0,
			mFastVertexCount = target == Target.Fast && scene.mFastSystem != null ? scene.mFastSystem.getVertexCount() : 0,
			mFastIndexCount = target == Target.Fast && scene.mFastSystem != null ? scene.mFastSystem.getIndexCount() : 0,
			mFastInternalVBUpload = target == Target.Fast ? fastInternalVB / actualSampleFrames : 0.0,
			mFastInternalIBUpload = target == Target.Fast ? fastInternalIB / actualSampleFrames : 0.0,
			mFastSystemTotalMS = target == Target.Fast ? fastSystemTotalMS / actualSampleFrames : 0.0,
			mFastRendererScanMS = target == Target.Fast ? fastRendererScanMS / actualSampleFrames : 0.0,
			mFastMembershipMS = target == Target.Fast ? fastMembershipMS / actualSampleFrames : 0.0,
			mFastBatchUpdateMS = target == Target.Fast ? fastBatchUpdateMS / actualSampleFrames : 0.0,
			mFastTopologyMS = target == Target.Fast ? fastTopologyMS / actualSampleFrames : 0.0,
			mFastElementScanMS = target == Target.Fast ? fastElementScanMS / actualSampleFrames : 0.0,
			mFastGeometryBuildMS = target == Target.Fast ? fastGeometryBuildMS / actualSampleFrames : 0.0,
			mFastVertexUploadMS = target == Target.Fast ? fastVertexUploadMS / actualSampleFrames : 0.0,
			mFastSortIndexMS = target == Target.Fast ? fastSortIndexMS / actualSampleFrames : 0.0,
			mFastBoundsMS = target == Target.Fast ? fastBoundsMS / actualSampleFrames : 0.0,
			mFastTransformChangedCount = target == Target.Fast ? fastTransformChangedCount / actualSampleFrames : 0.0,
			mFastEasyECSBurstTransformCount = target == Target.Fast ? fastEasyECSBurstTransformCount / actualSampleFrames : 0.0,
			mFastEasyECSRuntimeInactiveGateCount = target == Target.Fast ? fastEasyECSRuntimeInactiveGateCount / actualSampleFrames : 0.0,
			mFastRootTransformCheckedCount = target == Target.Fast ? fastRootTransformCheckedCount / actualSampleFrames : 0.0,
			mFastRootTransformChangedCount = target == Target.Fast ? fastRootTransformChangedCount / actualSampleFrames : 0.0,
			mFastRootChildPropagatedCount = target == Target.Fast ? fastRootChildPropagatedCount / actualSampleFrames : 0.0,
			mFastRootMotionScannedElementCount = target == Target.Fast ? fastRootMotionScannedElementCount / actualSampleFrames : 0.0,
			mFastRootMotionDirtyElementCount = target == Target.Fast ? fastRootMotionDirtyElementCount / actualSampleFrames : 0.0,
			mFastRootMotionQuadFastPathCount = target == Target.Fast ? fastRootMotionQuadFastPathCount / actualSampleFrames : 0.0,
			mFastTransformTrackingAddCount = target == Target.Fast ? fastTransformTrackingAddCount / actualSampleFrames : 0.0,
			mFastTransformTrackingRemoveCount = target == Target.Fast ? fastTransformTrackingRemoveCount / actualSampleFrames : 0.0,
			mFastTransformTrackingFullRebuildCount = target == Target.Fast ? fastTransformTrackingFullRebuildCount / actualSampleFrames : 0.0,
			mFastSortGroupUpdateMS = target == Target.Fast ? fastSortGroupUpdateMS / actualSampleFrames : 0.0,
			mFastGPUDrivenActive = target == Target.Fast ? fastGPUDrivenActive / actualSampleFrames : 0.0,
			mFastGPUDrivenDirtyBuildMS = target == Target.Fast ? fastGPUDrivenDirtyBuildMS / actualSampleFrames : 0.0,
			mFastGPUDrivenPlanBuildMS = target == Target.Fast ? fastGPUDrivenPlanBuildMS / actualSampleFrames : 0.0,
			mFastGPUDrivenUploadMS = target == Target.Fast ? fastGPUDrivenUploadMS / actualSampleFrames : 0.0,
			mFastGPUDrivenCommandBuildMS = target == Target.Fast ? fastGPUDrivenCommandBuildMS / actualSampleFrames : 0.0,
			mFastGPUDrivenDrawCount = target == Target.Fast ? fastGPUDrivenDrawCount / actualSampleFrames : 0.0,
			mFastGPUDrivenInstanceCount = target == Target.Fast ? fastGPUDrivenInstanceCount / actualSampleFrames : 0.0,
			mFastGPUDrivenDirtyRendererCount = target == Target.Fast ? fastGPUDrivenDirtyRendererCount / actualSampleFrames : 0.0,
			mFastGPUDrivenHotWriteCount = target == Target.Fast ? fastGPUDrivenHotWriteCount / actualSampleFrames : 0.0,
			mFastGPUDrivenSpriteAssetCommitCount = target == Target.Fast ? fastGPUDrivenSpriteAssetCommitCount / actualSampleFrames : 0.0,
			mFastGPUDrivenGeometryUploadBytes = target == Target.Fast ? fastGPUDrivenGeometryUploadBytes / actualSampleFrames : 0.0,
			mFastGPUDrivenInstanceUploadBytes = target == Target.Fast ? fastGPUDrivenInstanceUploadBytes / actualSampleFrames : 0.0,
			mFastGPUDrivenOrderUploadBytes = target == Target.Fast ? fastGPUDrivenOrderUploadBytes / actualSampleFrames : 0.0,
			mFastGPUDrivenGeometryUploadCalls = target == Target.Fast ? fastGPUDrivenGeometryUploadCalls / actualSampleFrames : 0.0,
			mFastGPUDrivenInstanceUploadCalls = target == Target.Fast ? fastGPUDrivenInstanceUploadCalls / actualSampleFrames : 0.0,
			mFastGPUDrivenOrderUploadCalls = target == Target.Fast ? fastGPUDrivenOrderUploadCalls / actualSampleFrames : 0.0,
			mFastGPUDrivenDirtyDensityChunkDispatchCount = target == Target.Fast ? fastGPUDrivenDirtyDensityChunkDispatchCount / actualSampleFrames : 0.0,
			mFastGPUDrivenLogicalBatchSkipCount = target == Target.Fast ? fastGPUDrivenLogicalBatchSkipCount / actualSampleFrames : 0.0,
			mFastMembershipCheckCount = target == Target.Fast ? fastMembershipCheckCount / actualSampleFrames : 0.0,
			mFastMembershipChangedCount = target == Target.Fast ? fastMembershipChangedCount / actualSampleFrames : 0.0,
			mFastSortingOrderFastTransferCount = target == Target.Fast ? fastSortingOrderFastTransferCount / actualSampleFrames : 0.0,
			mFastSortingOrderTransferGroupCount = target == Target.Fast ? fastSortingOrderTransferGroupCount / actualSampleFrames : 0.0,
			mFastSortGroupDirtyCount = target == Target.Fast ? fastSortGroupDirtyCount / actualSampleFrames : 0.0,
			mFastSortGroupNoMoveCount = target == Target.Fast ? fastSortGroupNoMoveCount / actualSampleFrames : 0.0,
			mFastSortGroupLocalRepairCount = target == Target.Fast ? fastSortGroupLocalRepairCount / actualSampleFrames : 0.0,
			mFastSortGroupAdjacentChunkMoveCount = target == Target.Fast ? fastSortGroupAdjacentChunkMoveCount / actualSampleFrames : 0.0,
			mFastSortGroupGlobalRelocateCount = target == Target.Fast ? fastSortGroupGlobalRelocateCount / actualSampleFrames : 0.0,
			mFastSortGroupMovedSlots = target == Target.Fast ? fastSortGroupMovedSlots / actualSampleFrames : 0.0,
			mFastSortGroupBatchRepairLayerCount = target == Target.Fast ? fastSortGroupBatchRepairLayerCount / actualSampleFrames : 0.0,
			mFastSortGroupBatchRepairNodeCount = target == Target.Fast ? fastSortGroupBatchRepairNodeCount / actualSampleFrames : 0.0,
			mFastSortGroupParallelSortNodeCount = target == Target.Fast ? fastSortGroupParallelSortNodeCount / actualSampleFrames : 0.0,
			mFastSortGroupParallelSortRunCount = target == Target.Fast ? fastSortGroupParallelSortRunCount / actualSampleFrames : 0.0,
			mFastSortGroupParallelSortDispatchCount = target == Target.Fast ? fastSortGroupParallelSortDispatchCount / actualSampleFrames : 0.0,
			mFastTopologyRebuildCount = target == Target.Fast ? fastTopologyRebuildCount / actualSampleFrames : 0.0,
			mFastDirtyElementCount = target == Target.Fast ? fastDirtyElementCount / actualSampleFrames : 0.0,
			mFastUVOnlyElementCount = target == Target.Fast ? fastUVOnlyElementCount / actualSampleFrames : 0.0,
			mFastUVColorOnlyElementCount = target == Target.Fast ? fastUVColorOnlyElementCount / actualSampleFrames : 0.0,
			mFastVertexUploadCallCount = target == Target.Fast ? fastVertexUploadCallCount / actualSampleFrames : 0.0,
			mFastIndexUploadCallCount = target == Target.Fast ? fastIndexUploadCallCount / actualSampleFrames : 0.0,
			mFastOrderValidationChecks = target == Target.Fast ? orderValidationChecks : 0.0,
			mFastOrderValidationFailures = target == Target.Fast ? orderValidationFailures : 0.0,
		});
	}

	private List<Scenario> buildPlan()
	{
		List<Scenario> plan = new();
		if (mSuite == BenchmarkSuite.Quick)
		{
			addQuickRealGameScenarios(plan);
			return plan;
		}
		if (mSuite == BenchmarkSuite.ProductionScaling)
		{
			addProductionScalingScenarios(plan);
			return plan;
		}
		if (mSuite == BenchmarkSuite.Custom)
		{
			int id = 1;
			for (int p = 0; p < mCustomProfiles.Length; ++p)
			{
				for (int c = 0; c < mCustomCounts.Length; ++c)
				{
					Scenario scenario = new()
					{
						mID = id++,
						mProfile = mCustomProfiles[p],
						mCount = Mathf.Max(0, mCustomCounts[c]),
						mVariantCount = Mathf.Max(1, mCustomVariantCount),
						mSortMode = mCustomSortMode,
					};
					for (int i = 0; i < mCustomCases.Length; ++i)
					{
						addCaseIfValid(scenario, mCustomCases[i]);
					}
					if (scenario.mCases.Count > 0)
					{
						plan.Add(scenario);
					}
				}
			}
			return plan;
		}

		if (mSuite == BenchmarkSuite.Smoke)
		{
			addScenario(plan, SceneProfile.FlatSameBatch, 1, 1, FastSpriteSortMode.CameraDistance,
				BenchmarkCase.Static, BenchmarkCase.MoveAll, BenchmarkCase.ColorAll, BenchmarkCase.SpriteSwapAll);
			addScenario(plan, SceneProfile.FlatSameBatch, 1000, 1, FastSpriteSortMode.CameraDistance,
				BenchmarkCase.Static, BenchmarkCase.Move10Percent, BenchmarkCase.MoveAll, BenchmarkCase.ColorAll, BenchmarkCase.SpriteSwapAll);
			addScenario(plan, SceneProfile.Grouped3Level, 1000, 1, FastSpriteSortMode.CameraDistance,
				BenchmarkCase.Static, BenchmarkCase.ParentMoveAll);
			addScenario(plan, SceneProfile.MultiSortingOrder, 1000, 8, FastSpriteSortMode.CameraDistance,
				BenchmarkCase.Static, BenchmarkCase.SortingOrder10Percent);
			addScenario(plan, SceneProfile.Visibility10Percent, 5000, 1, FastSpriteSortMode.CameraDistance,
				BenchmarkCase.Static);
			return plan;
		}

		if (mSuite == BenchmarkSuite.RealGame)
		{
			addRealGameScenarios(plan);
			return plan;
		}

		// Core: enough coverage for every optimization iteration without exploding runtime.
		int[] coreCounts = { 0, 1, 10, 100, 1000, 5000, 10000 };
		for (int i = 0; i < coreCounts.Length; ++i)
		{
			addScenario(plan, SceneProfile.FlatSameBatch, coreCounts[i], 1, FastSpriteSortMode.CameraDistance,
				BenchmarkCase.Static,
				BenchmarkCase.Move10Percent,
				BenchmarkCase.MoveAll,
				BenchmarkCase.SpriteSwap10Percent,
				BenchmarkCase.ColorAll);
		}
		addScenario(plan, SceneProfile.Grouped3Level, 3000, 1, FastSpriteSortMode.CameraDistance,
			BenchmarkCase.Static, BenchmarkCase.MoveAll, BenchmarkCase.ParentMoveAll, BenchmarkCase.ParentRotateAll, BenchmarkCase.RootMoveAll);
		addScenario(plan, SceneProfile.MultiSortingOrder, 5000, 8, FastSpriteSortMode.CameraDistance,
			BenchmarkCase.Static, BenchmarkCase.MoveAll, BenchmarkCase.SortingOrder10Percent);
		addScenario(plan, SceneProfile.MultiSortingOrder, 5000, 32, FastSpriteSortMode.CameraDistance,
			BenchmarkCase.Static, BenchmarkCase.SortingOrder10Percent);
		addScenario(plan, SceneProfile.MultiTexture, 5000, 4, FastSpriteSortMode.CameraDistance,
			BenchmarkCase.Static, BenchmarkCase.MoveAll, BenchmarkCase.TextureSwap10Percent);
		addScenario(plan, SceneProfile.MultiMaterial, 5000, 4, FastSpriteSortMode.CameraDistance,
			BenchmarkCase.Static, BenchmarkCase.MoveAll, BenchmarkCase.MaterialSwap10Percent);
		addScenario(plan, SceneProfile.Visibility50Percent, 10000, 1, FastSpriteSortMode.CameraDistance,
			BenchmarkCase.Static, BenchmarkCase.Move10Percent);
		addScenario(plan, SceneProfile.Visibility10Percent, 10000, 1, FastSpriteSortMode.CameraDistance,
			BenchmarkCase.Static, BenchmarkCase.Move10Percent);
		addScenario(plan, SceneProfile.Visibility1Percent, 10000, 1, FastSpriteSortMode.CameraDistance,
			BenchmarkCase.Static);
		addScenario(plan, SceneProfile.TightMesh, 3000, 1, FastSpriteSortMode.CameraDistance,
			BenchmarkCase.Static, BenchmarkCase.MoveAll, BenchmarkCase.SpriteSwapAll);
		addScenario(plan, SceneProfile.MixedDrawModes, 1000, 1, FastSpriteSortMode.CameraDistance,
			BenchmarkCase.Static, BenchmarkCase.MoveAll, BenchmarkCase.ColorAll);
		addScenario(plan, SceneProfile.FlatSameBatch, 1000, 1, FastSpriteSortMode.CameraDistance,
			BenchmarkCase.SlicedResizeAll, BenchmarkCase.TiledResizeAll,
			BenchmarkCase.EnableDisable10Percent, BenchmarkCase.SortingOrder10Percent, BenchmarkCase.MaterialSwap10Percent);
		addScenario(plan, SceneProfile.FullOverlap, 3000, 1, FastSpriteSortMode.CameraDistance,
			BenchmarkCase.Static);

		if (mSuite == BenchmarkSuite.Core)
		{
			return plan;
		}

		// Full adds boundary counts, hierarchy depth, batch scaling, churn, sorting modes and geometry stress.
		int[] extraCounts = { 500, 3000 };
		for (int i = 0; i < extraCounts.Length; ++i)
		{
			addScenario(plan, SceneProfile.FlatSameBatch, extraCounts[i], 1, FastSpriteSortMode.CameraDistance,
				BenchmarkCase.Static,
				BenchmarkCase.MoveOne,
				BenchmarkCase.Move10Percent,
				BenchmarkCase.MoveAll,
				BenchmarkCase.Rotate10Percent,
				BenchmarkCase.RotateAll,
				BenchmarkCase.Scale10Percent,
				BenchmarkCase.ScaleAll,
				BenchmarkCase.SpriteSwapAll,
				BenchmarkCase.Color10Percent,
				BenchmarkCase.FlipAll);
		}

		addScenario(plan, SceneProfile.Grouped2Level, 3000, 1, FastSpriteSortMode.CameraDistance,
			BenchmarkCase.Static, BenchmarkCase.MoveAll, BenchmarkCase.ParentMoveAll, BenchmarkCase.ParentRotateAll, BenchmarkCase.RootMoveAll);
		addScenario(plan, SceneProfile.DeepGroupedHierarchy, 3000, 1, FastSpriteSortMode.CameraDistance,
			BenchmarkCase.Static, BenchmarkCase.MoveAll, BenchmarkCase.ParentMoveAll, BenchmarkCase.ParentRotateAll, BenchmarkCase.RootMoveAll);

		int[] batchVariants = { 2, 4, 16, 64 };
		for (int i = 0; i < batchVariants.Length; ++i)
		{
			addScenario(plan, SceneProfile.MultiSortingOrder, 5000, batchVariants[i], FastSpriteSortMode.CameraDistance,
				BenchmarkCase.Static, BenchmarkCase.Move10Percent, BenchmarkCase.MoveAll, BenchmarkCase.SortingOrder10Percent, BenchmarkCase.SortingOrderAll);
		}
		int[] resourceVariants = { 2, 8, 16 };
		for (int i = 0; i < resourceVariants.Length; ++i)
		{
			addScenario(plan, SceneProfile.MultiTexture, 5000, resourceVariants[i], FastSpriteSortMode.CameraDistance,
				BenchmarkCase.Static, BenchmarkCase.MoveAll, BenchmarkCase.TextureSwap10Percent, BenchmarkCase.TextureSwapAll);
			addScenario(plan, SceneProfile.MultiMaterial, 5000, resourceVariants[i], FastSpriteSortMode.CameraDistance,
				BenchmarkCase.Static, BenchmarkCase.MoveAll, BenchmarkCase.MaterialSwap10Percent, BenchmarkCase.MaterialSwapAll);
		}

		addScenario(plan, SceneProfile.FlatSameBatch, 1000, 1, FastSpriteSortMode.CameraDistance,
			BenchmarkCase.EnableDisable1Percent,
			BenchmarkCase.EnableDisable10Percent,
			BenchmarkCase.EnableDisableAll,
			BenchmarkCase.SortingOrderAll,
			BenchmarkCase.MaterialSwapAll,
			BenchmarkCase.TextureSwapAll,
			BenchmarkCase.SlicedResize10Percent,
			BenchmarkCase.SlicedResizeAll,
			BenchmarkCase.TiledResize10Percent,
			BenchmarkCase.TiledResizeAll);
		addScenario(plan, SceneProfile.FlatSameBatch, 5000, 1, FastSpriteSortMode.CameraDistance,
			BenchmarkCase.EnableDisable1Percent, BenchmarkCase.EnableDisable10Percent,
			BenchmarkCase.SortingOrder10Percent, BenchmarkCase.MaterialSwap10Percent, BenchmarkCase.TextureSwap10Percent);

		addScenario(plan, SceneProfile.TightMesh, 1, 1, FastSpriteSortMode.CameraDistance,
			BenchmarkCase.Static, BenchmarkCase.MoveAll, BenchmarkCase.SpriteSwapAll);
		addScenario(plan, SceneProfile.TightMesh, 5000, 1, FastSpriteSortMode.CameraDistance,
			BenchmarkCase.Static, BenchmarkCase.Move10Percent, BenchmarkCase.MoveAll, BenchmarkCase.SpriteSwapAll, BenchmarkCase.ColorAll);
		addScenario(plan, SceneProfile.MixedDrawModes, 3000, 1, FastSpriteSortMode.CameraDistance,
			BenchmarkCase.Static, BenchmarkCase.Move10Percent, BenchmarkCase.MoveAll, BenchmarkCase.ColorAll);
		addScenario(plan, SceneProfile.FullOverlap, 1000, 1, FastSpriteSortMode.CameraDistance, BenchmarkCase.Static);
		addScenario(plan, SceneProfile.FullOverlap, 5000, 1, FastSpriteSortMode.CameraDistance, BenchmarkCase.Static);

		addScenario(plan, SceneProfile.FlatSameBatch, 5000, 1, FastSpriteSortMode.Registration,
			BenchmarkCase.Static, BenchmarkCase.Move10Percent, BenchmarkCase.MoveAll);
		addScenario(plan, SceneProfile.FlatSameBatch, 5000, 1, FastSpriteSortMode.YAxis,
			BenchmarkCase.Static, BenchmarkCase.Move10Percent, BenchmarkCase.MoveAll);
		addScenario(plan, SceneProfile.FlatSameBatch, 5000, 1, FastSpriteSortMode.CameraDistance,
			BenchmarkCase.CameraMove);

		if (mSuite == BenchmarkSuite.All)
		{
			addRealGameScenarios(plan);
		}

		return plan;
	}

	private void addQuickRealGameScenarios(List<Scenario> plan)
	{
		addScenario(plan, SceneProfile.FlatSameBatch, 1000, 1, FastSpriteSortMode.CameraDistance,
			BenchmarkCase.Static,
			BenchmarkCase.Move10Percent,
			BenchmarkCase.SpriteSwap10Percent,
			BenchmarkCase.SortingOrder10Percent,
			BenchmarkCase.TiledResize10Percent);

		// Keep three small targeted physical-order checks. Boundary + gap insertion +
		// ping-pong cover the failure modes that previously caught real ordering bugs;
		// MultiCross and EqualTie stay in Full Regression.
		addScenario(plan, SceneProfile.MMO2DRealGame, 1000, Mathf.Clamp(mRealGameTextureVariants, 1, GENERATED_VARIANT_COUNT), FastSpriteSortMode.CameraDistance,
			BenchmarkCase.RealGameOrderBoundaryCross,
			BenchmarkCase.RealGameOrderGapInsert,
			BenchmarkCase.RealGameOrderPingPong);

		// One medium integrated scene is enough for Quick. ProductionScaling immediately
		// follows in Editor and Player and owns the 10k/30k/50k pressure measurements.
		addScenario(plan, SceneProfile.MMO2DRealGame, 6000, Mathf.Clamp(mRealGameTextureVariants, 1, GENERATED_VARIANT_COUNT), FastSpriteSortMode.CameraDistance,
			BenchmarkCase.RealGameGameplayLoop,
			BenchmarkCase.RealGameIdle,
			BenchmarkCase.RealGameMoveAndSort,
			BenchmarkCase.RealGameAnimationStorm,
			BenchmarkCase.RealGameDepthSortChurn,
			BenchmarkCase.RealGamePoolChurn);
	}

	private void addProductionScalingScenarios(List<Scenario> plan)
	{
		int[] counts = { 10000, 30000, 50000 };
		for (int i = 0; i < counts.Length; ++i)
		{
			int count = counts[i];
			addScenario(plan, SceneProfile.MMO2DRealGame, count, Mathf.Clamp(mRealGameTextureVariants, 1, GENERATED_VARIANT_COUNT), FastSpriteSortMode.CameraDistance,
				BenchmarkCase.RealGameGameplayLoop,
				BenchmarkCase.RealGameIdle,
				BenchmarkCase.RealGameMoveAndSort,
				BenchmarkCase.RealGameAnimationStorm,
				BenchmarkCase.RealGameDepthSortChurn,
				BenchmarkCase.RealGamePoolChurn);
		}
	}

	private void addRealGameScenarios(List<Scenario> plan)
	{
		int[] counts = mRealGameCounts != null && mRealGameCounts.Length > 0 ? mRealGameCounts : new[] { 3000, 6000, 10000 };
		for (int i = 0; i < counts.Length; ++i)
		{
			int count = Mathf.Max(256, counts[i]);
			addScenario(plan, SceneProfile.MMO2DRealGame, count, Mathf.Clamp(mRealGameTextureVariants, 1, GENERATED_VARIANT_COUNT), FastSpriteSortMode.CameraDistance,
				BenchmarkCase.RealGameIdle,
				BenchmarkCase.RealGameCameraScroll,
				BenchmarkCase.RealGameMoveAndSort,
				BenchmarkCase.RealGameAnimationStorm,
				BenchmarkCase.RealGameDepthSortChurn,
				BenchmarkCase.RealGamePoolChurn,
				BenchmarkCase.RealGameSpawnDestroy,
				BenchmarkCase.RealGameSceneStreaming,
				BenchmarkCase.RealGameEverything,
				BenchmarkCase.RealGameGameplayLoop);
		}
	}

	private static bool isRealGameCase(BenchmarkCase benchmarkCase)
	{
		int value = (int)benchmarkCase;
		return (value >= (int)BenchmarkCase.RealGameIdle && value <= (int)BenchmarkCase.RealGameOrderPingPong) ||
			benchmarkCase == BenchmarkCase.RealGameGameplayLoop;
	}

	private static bool isOrderCorrectnessCase(BenchmarkCase benchmarkCase)
	{
		int value = (int)benchmarkCase;
		return value >= (int)BenchmarkCase.RealGameOrderBoundaryCross && value <= (int)BenchmarkCase.RealGameOrderPingPong;
	}

	private void addScenario(List<Scenario> plan, SceneProfile profile, int count, int variantCount, FastSpriteSortMode sortMode, params BenchmarkCase[] cases)
	{
		// Merge identical scene configurations so expensive GameObject creation is paid once.
		for (int i = 0; i < plan.Count; ++i)
		{
			Scenario existing = plan[i];
			if (existing.mProfile == profile && existing.mCount == count && existing.mVariantCount == variantCount && existing.mSortMode == sortMode)
			{
				for (int c = 0; c < cases.Length; ++c)
				{
					addCaseIfValid(existing, cases[c]);
				}
				return;
			}
		}

		Scenario scenario = new()
		{
			mID = plan.Count + 1,
			mProfile = profile,
			mCount = Mathf.Max(0, count),
			mVariantCount = Mathf.Max(1, variantCount),
			mSortMode = sortMode,
		};
		for (int i = 0; i < cases.Length; ++i)
		{
			addCaseIfValid(scenario, cases[i]);
		}
		if (scenario.mCases.Count > 0)
		{
			plan.Add(scenario);
		}
	}

	private static void addCaseIfValid(Scenario scenario, BenchmarkCase benchmarkCase)
	{
		bool realProfile = isRealGameProfile(scenario.mProfile);
		bool realCase = isRealGameCase(benchmarkCase);
		if (realProfile != realCase)
		{
			return;
		}

		if (scenario.mCount == 0 && benchmarkCase != BenchmarkCase.Static && benchmarkCase != BenchmarkCase.CameraMove)
		{
			return;
		}
		if ((benchmarkCase == BenchmarkCase.ParentMoveAll || benchmarkCase == BenchmarkCase.ParentRotateAll) &&
			scenario.mProfile != SceneProfile.Grouped2Level &&
			scenario.mProfile != SceneProfile.Grouped3Level &&
			scenario.mProfile != SceneProfile.DeepGroupedHierarchy)
		{
			return;
		}
		if (!scenario.mCases.Contains(benchmarkCase))
		{
			scenario.mCases.Add(benchmarkCase);
		}
	}

	private PairScene createPairScene(Scenario scenario)
	{
		if (isRealGameProfile(scenario.mProfile))
		{
			PairScene realScene = createRealGamePairScene(scenario);
			validateProductionNodeModel(realScene);
			return realScene;
		}

		PairScene scene = new()
		{
			mScenario = scenario,
			mNative = new SpriteRenderer[scenario.mCount],
			mFast = new FastSpriteRenderer[scenario.mCount],
			mLocalPositions = new Vector3[scenario.mCount],
		};

		scene.mNativeRoot = new GameObject("SpriteRenderer_Benchmark_Native_" + scenario.mID);
		scene.mNativeRoot.SetActive(false);
		scene.mFastRoot = new GameObject("SpriteRenderer_Benchmark_Fast_" + scenario.mID);
		scene.mFastRoot.SetActive(false);

		GameObject systemGO = new("FastSpriteRenderSystem_Benchmark_" + scenario.mID);
		scene.mFastSystem = systemGO.AddComponent<FastSpriteRenderSystem>();
		scene.mFastSystem.setBackendMode(mFastBackendMode);
		scene.mFastSystem.setGPUDrivenProceduralEnabled(true);
		scene.mFastSystem.setSortMode(scenario.mSortMode);
		scene.mFastSystem.setSortCamera(getCamera());
		scene.mFastSystem.setProfileStatsEnabled(mCollectFastInternalProfile);

		Transform[] nativeParents = buildHierarchy(scene.mNativeRoot.transform, scenario, "N");
		Transform[] fastParents = buildHierarchy(scene.mFastRoot.transform, scenario, "F");
		scene.mNativeMotionParents = nativeParents;
		scene.mFastMotionParents = fastParents;

		int visibleCount = getVisibleCount(scenario);
		for (int i = 0; i < scenario.mCount; ++i)
		{
			Vector3 localPosition = profilePosition(scenario, i, visibleCount);
			scene.mLocalPositions[i] = localPosition;
			Transform nativeParent = chooseParent(scene.mNativeRoot.transform, nativeParents, i);
			Transform fastParent = chooseParent(scene.mFastRoot.transform, fastParents, i);

			GameObject nativeGO = new("Native_" + i);
			nativeGO.transform.SetParent(nativeParent, false);
			nativeGO.transform.localPosition = localPosition;
			SpriteRenderer nativeRenderer = nativeGO.AddComponent<SpriteRenderer>();
			applyNativeProfileBaseline(nativeRenderer, scenario, i);
			scene.mNative[i] = nativeRenderer;

			GameObject fastGO = new("Fast_" + i);
			fastGO.transform.SetParent(fastParent, false);
			fastGO.transform.localPosition = localPosition;
			FastSpriteRenderer fastRenderer = fastGO.AddComponent<FastSpriteRenderer>();
			applyFastProfileBaseline(fastRenderer, scenario, i);
			scene.mFast[i] = fastRenderer;
		}

		fitCameraForScenario(scenario, visibleCount);
		Camera camera = getCamera();
		if (camera != null)
		{
			scene.mCameraPosition = camera.transform.position;
			scene.mCameraRotation = camera.transform.rotation;
			scene.mCameraOrthographicSize = camera.orthographicSize;
		}
		return scene;
	}

	private static void validateProductionNodeModel(PairScene scene)
	{
		if (scene == null || scene.mScenario == null || scene.mScenario.mProfile != SceneProfile.MMO2DRealGame)
		{
			return;
		}
		int expected = scene.mScenario.mCount;
		if (scene.mFast == null || scene.mFast.Length != expected || scene.mFastRoot == null)
		{
			throw new InvalidOperationException("Production FastSpriteRenderer array/root mismatch. Expected=" + expected);
		}
		for (int i = 0; i < expected; ++i)
		{
			FastSpriteRenderer renderer = scene.mFast[i];
			if (ReferenceEquals(renderer, null) || ReferenceEquals(renderer.gameObject, null) || ReferenceEquals(renderer.transform, null))
			{
				throw new InvalidOperationException("Production FastSpriteRenderer node missing at index " + i);
			}
		}
		// Avoid GetComponentsInChildren(true) here: at 50k it allocates/traverses the entire
		// hierarchy during setup. The array above already contains one real MonoBehaviour per
		// renderer; sample the hierarchy relationship without a second 50k native traversal.
		if (expected > 0)
		{
			int middle = expected >> 1;
			if (!scene.mFast[0].transform.IsChildOf(scene.mFastRoot.transform) ||
				!scene.mFast[middle].transform.IsChildOf(scene.mFastRoot.transform) ||
				!scene.mFast[expected - 1].transform.IsChildOf(scene.mFastRoot.transform))
			{
				throw new InvalidOperationException("Production FastSpriteRenderer hierarchy mismatch.");
			}
		}
		Debug.Log("[FastSprite Benchmark] ProductionNodeCheck PASS | RealFastNodes=" + expected + " | APIModel=Component/Transform/GameObject");
	}

	private RealGameComposition getRealGameComposition(int totalRendererCount)
	{
		int total = Mathf.Max(64, totalRendererCount);
		RealGameComposition composition = new()
		{
			mActorParts = Mathf.Clamp(mRealGameCharacterParts, 4, 16),
			mBuildingParts = Mathf.Clamp(mRealGameBuildingParts, 2, 8),
			mEffectParts = Mathf.Clamp(mRealGameEffectParts, 1, 4),
		};

		composition.mActorCount = Mathf.Max(1, total / 30);
		composition.mBuildingCount = Mathf.Max(1, total / 80);
		composition.mEffectCount = Mathf.Max(1, total / 50);

		int nonScene = composition.mActorCount * composition.mActorParts +
			composition.mBuildingCount * composition.mBuildingParts +
			composition.mEffectCount * composition.mEffectParts;
		int maxNonScene = Mathf.Max(1, Mathf.FloorToInt(total * 0.55f));
		while (nonScene > maxNonScene && composition.mActorCount > 1)
		{
			--composition.mActorCount;
			nonScene -= composition.mActorParts;
		}
		while (nonScene > maxNonScene && composition.mBuildingCount > 1)
		{
			--composition.mBuildingCount;
			nonScene -= composition.mBuildingParts;
		}
		while (nonScene > maxNonScene && composition.mEffectCount > 1)
		{
			--composition.mEffectCount;
			nonScene -= composition.mEffectParts;
		}
		composition.mSceneRendererCount = Mathf.Max(0, total - nonScene);
		return composition;
	}

	private PairScene createRealGamePairScene(Scenario scenario)
	{
		RealGameComposition composition = getRealGameComposition(scenario.mCount);
		PairScene scene = new()
		{
			mScenario = scenario,
			mNative = new SpriteRenderer[scenario.mCount],
			mFast = new FastSpriteRenderer[scenario.mCount],
			mLocalPositions = new Vector3[scenario.mCount],
			mRealGame = new RealGameState
			{
				mComposition = composition,
				mBuildingStart = composition.mSceneRendererCount,
				mActorStart = composition.mSceneRendererCount + composition.mBuildingCount * composition.mBuildingParts,
				mEffectStart = composition.mSceneRendererCount + composition.mBuildingCount * composition.mBuildingParts + composition.mActorCount * composition.mActorParts,
			},
		};

		scene.mNativeRoot = new GameObject("RealGame_Native_" + scenario.mID);
		scene.mNativeRoot.SetActive(false);
		scene.mFastRoot = new GameObject("RealGame_Fast_" + scenario.mID);
		scene.mFastRoot.SetActive(false);

		GameObject systemGO = new("FastSpriteRenderSystem_RealGame_" + scenario.mID);
		scene.mFastSystem = systemGO.AddComponent<FastSpriteRenderSystem>();
		scene.mFastSystem.setBackendMode(mFastBackendMode);
		scene.mFastSystem.setGPUDrivenProceduralEnabled(true);
		scene.mFastSystem.setSortMode(scenario.mSortMode);
		scene.mFastSystem.setSortCamera(getCamera());
		scene.mFastSystem.setProfileStatsEnabled(mCollectFastInternalProfile);

		RealGameState state = scene.mRealGame;
		int chunkCount = Mathf.Clamp(mRealGameSceneChunkCount, 4, 32);
		state.mNativeSceneChunks = new Transform[chunkCount];
		state.mFastSceneChunks = new Transform[chunkCount];
		Transform nativeSceneRoot = createChild(scene.mNativeRoot.transform, "N_World");
		Transform fastSceneRoot = createChild(scene.mFastRoot.transform, "F_World");
		for (int chunk = 0; chunk < chunkCount; ++chunk)
		{
			state.mNativeSceneChunks[chunk] = createChild(nativeSceneRoot, "N_Chunk_" + chunk);
			state.mFastSceneChunks[chunk] = createChild(fastSceneRoot, "F_Chunk_" + chunk);
		}

		state.mNativeBuildingRoots = new Transform[composition.mBuildingCount];
		state.mFastBuildingRoots = new Transform[composition.mBuildingCount];
		state.mBuildingBasePositions = new Vector3[composition.mBuildingCount];
		Transform nativeBuildingRoot = createChild(scene.mNativeRoot.transform, "N_Buildings");
		Transform fastBuildingRoot = createChild(scene.mFastRoot.transform, "F_Buildings");

		state.mNativeActorRoots = new Transform[composition.mActorCount];
		state.mFastActorRoots = new Transform[composition.mActorCount];
		state.mNativeActorSortGroups = new SortingGroup[composition.mActorCount];
		state.mFastActorSortGroups = new FastSpriteSortGroup[composition.mActorCount];
		state.mActorBasePositions = new Vector3[composition.mActorCount];
		state.mActorMotionPhaseX = new float[composition.mActorCount];
		state.mActorMotionPhaseY = new float[composition.mActorCount];
		state.mActorMotionOriginX = new float[composition.mActorCount];
		state.mActorMotionOriginY = new float[composition.mActorCount];
		state.mActorMotionSpeedX = new float[composition.mActorCount];
		state.mActorMotionSpeedY = new float[composition.mActorCount];
		state.mActorMotionRadiusX = new float[composition.mActorCount];
		state.mActorMotionRadiusY = new float[composition.mActorCount];
		state.mNativeActorDepthOrders = new int[composition.mActorCount];
		state.mFastActorDepthOrders = new int[composition.mActorCount];
		Transform nativeActorRoot = createChild(scene.mNativeRoot.transform, "N_Actors");
		Transform fastActorRoot = createChild(scene.mFastRoot.transform, "F_Actors");

		state.mNativeEffectRoots = new Transform[composition.mEffectCount];
		state.mFastEffectRoots = new Transform[composition.mEffectCount];
		state.mEffectBasePositions = new Vector3[composition.mEffectCount];
		Transform nativeEffectRoot = createChild(scene.mNativeRoot.transform, "N_Effects");
		Transform fastEffectRoot = createChild(scene.mFastRoot.transform, "F_Effects");

		int rendererIndex = 0;
		for (int i = 0; i < composition.mSceneRendererCount; ++i, ++rendererIndex)
		{
			Vector3 position = realGameWorldPosition(i, composition.mSceneRendererCount);
			int chunk = Mathf.Min(chunkCount - 1, (int)((long)i * chunkCount / Mathf.Max(1, composition.mSceneRendererCount)));
			createRealGameRendererPair(scene, rendererIndex, state.mNativeSceneChunks[chunk], state.mFastSceneChunks[chunk], position, FastSpriteTransformTrackingMode.Static);
		}

		for (int building = 0; building < composition.mBuildingCount; ++building)
		{
			Vector3 basePosition = realGameBuildingPosition(building);
			state.mBuildingBasePositions[building] = basePosition;
			Transform nativeRoot = createChild(nativeBuildingRoot, "N_B_" + building);
			Transform fastRoot = createChild(fastBuildingRoot, "F_B_" + building);
			nativeRoot.localPosition = basePosition;
			fastRoot.localPosition = basePosition;
			state.mNativeBuildingRoots[building] = nativeRoot;
			state.mFastBuildingRoots[building] = fastRoot;
			for (int part = 0; part < composition.mBuildingParts; ++part, ++rendererIndex)
			{
				createRealGameRendererPair(scene, rendererIndex, nativeRoot, fastRoot, realGameBuildingPartOffset(part), FastSpriteTransformTrackingMode.Static);
			}
		}

		for (int actor = 0; actor < composition.mActorCount; ++actor)
		{
			Vector3 basePosition = realGameActorPosition(actor);
			state.mActorBasePositions[actor] = basePosition;
			state.mActorMotionPhaseX[actor] = realGameHash01(actor * 17 + 11);
			state.mActorMotionPhaseY[actor] = realGameHash01(actor * 29 + 23);
			state.mActorMotionOriginX[actor] = realGameTriangleWave(state.mActorMotionPhaseX[actor]);
			state.mActorMotionOriginY[actor] = realGameTriangleWave(state.mActorMotionPhaseY[actor]);
			state.mActorMotionSpeedX[actor] = 0.0045f + realGameHash01(actor * 43 + 7) * 0.0065f;
			state.mActorMotionSpeedY[actor] = 0.0035f + realGameHash01(actor * 59 + 31) * 0.0055f;
			state.mActorMotionRadiusX[actor] = 0.85f + realGameHash01(actor * 71 + 37) * 1.45f;
			state.mActorMotionRadiusY[actor] = 0.60f + realGameHash01(actor * 83 + 41) * 1.15f;
			Transform nativeRoot = createChild(nativeActorRoot, actor == 0 ? "N_Player" : "N_Monster_" + actor);
			Transform fastRoot = createChild(fastActorRoot, actor == 0 ? "F_Player" : "F_Monster_" + actor);
			nativeRoot.localPosition = basePosition;
			fastRoot.localPosition = basePosition;
			state.mNativeActorRoots[actor] = nativeRoot;
			state.mFastActorRoots[actor] = fastRoot;
			SortingGroup nativeSortGroup = nativeRoot.gameObject.AddComponent<SortingGroup>();
			FastSpriteSortGroup fastSortGroup = fastRoot.gameObject.AddComponent<FastSpriteSortGroup>();
			fastSortGroup.setTransformTrackingMode(FastSpriteGroupTransformTrackingMode.RootOnly);
			int initialDepthOrder = Mathf.RoundToInt(-basePosition.y * 8.0f);
			nativeSortGroup.sortingLayerID = 0;
			nativeSortGroup.sortingOrder = initialDepthOrder;
			fastSortGroup.setSortingLayerID(0);
			fastSortGroup.setSortingOrder(initialDepthOrder);
			state.mNativeActorSortGroups[actor] = nativeSortGroup;
			state.mFastActorSortGroups[actor] = fastSortGroup;
			state.mNativeActorDepthOrders[actor] = initialDepthOrder;
			state.mFastActorDepthOrders[actor] = initialDepthOrder;
			for (int part = 0; part < composition.mActorParts; ++part, ++rendererIndex)
			{
				createRealGameRendererPair(scene, rendererIndex, nativeRoot, fastRoot, realGameActorPartOffset(part), FastSpriteTransformTrackingMode.Auto);
			}
		}

		for (int effect = 0; effect < composition.mEffectCount; ++effect)
		{
			Vector3 basePosition = realGameEffectPosition(effect);
			state.mEffectBasePositions[effect] = basePosition;
			Transform nativeRoot = createChild(nativeEffectRoot, "N_FX_" + effect);
			Transform fastRoot = createChild(fastEffectRoot, "F_FX_" + effect);
			nativeRoot.localPosition = basePosition;
			fastRoot.localPosition = basePosition;
			state.mNativeEffectRoots[effect] = nativeRoot;
			state.mFastEffectRoots[effect] = fastRoot;
			for (int part = 0; part < composition.mEffectParts; ++part, ++rendererIndex)
			{
				createRealGameRendererPair(scene, rendererIndex, nativeRoot, fastRoot, realGameEffectPartOffset(part), FastSpriteTransformTrackingMode.Auto);
			}
		}

		if (rendererIndex != scenario.mCount)
		{
			Debug.LogError("RealGame renderer composition mismatch. Expected=" + scenario.mCount + " Actual=" + rendererIndex);
		}

		fitCameraForScenario(scenario, scenario.mCount);
		Camera camera = getCamera();
		if (camera != null)
		{
			scene.mCameraPosition = camera.transform.position;
			scene.mCameraRotation = camera.transform.rotation;
			scene.mCameraOrthographicSize = camera.orthographicSize;
		}
		return scene;
	}

	private void createRealGameRendererPair(PairScene scene, int index, Transform nativeParent, Transform fastParent, Vector3 localPosition, FastSpriteTransformTrackingMode trackingMode)
	{
		scene.mLocalPositions[index] = localPosition;

		GameObject nativeGO = new("N_R_" + index);
		nativeGO.layer = BENCHMARK_NATIVE_LAYER;
		nativeGO.SetActive(false);
		nativeGO.transform.SetParent(nativeParent, false);
		nativeGO.transform.localPosition = localPosition;
		SpriteRenderer nativeRenderer = nativeGO.AddComponent<SpriteRenderer>();
		scene.mNative[index] = nativeRenderer;
		applyNativeRealGameBaseline(scene, nativeRenderer, index);

		GameObject fastGO = new("F_R_" + index);
		fastGO.SetActive(false);
		fastGO.transform.SetParent(fastParent, false);
		fastGO.transform.localPosition = localPosition;
		FastSpriteRenderer fastRenderer = fastGO.AddComponent<FastSpriteRenderer>();
		fastRenderer.setTransformTrackingMode(trackingMode);
		scene.mFast[index] = fastRenderer;
		applyFastRealGameBaseline(scene, fastRenderer, index);
	}

	private Vector3 realGameWorldPosition(int index, int count)
	{
		int columns = Mathf.Max(32, Mathf.CeilToInt(Mathf.Sqrt(Mathf.Max(1, count) * 1.35f)));
		int rows = Mathf.Max(1, Mathf.CeilToInt(count / (float)columns));
		float x = ((index % columns) - (columns - 1) * 0.5f) * mRealGameWorldSpacing;
		float y = ((index / columns) - (rows - 1) * 0.5f) * -mRealGameWorldSpacing;
		return new Vector3(x, y, 0.0f);
	}

	private Vector3 realGameBuildingPosition(int index)
	{
		int columns = 18;
		float x = ((index % columns) - columns * 0.5f) * 2.6f;
		float y = ((index / columns) - 4.0f) * -2.1f;
		return new Vector3(x, y, -y * 0.002f);
	}

	private static Vector3 realGameBuildingPartOffset(int part)
	{
		return new Vector3(((part & 1) == 0 ? -0.28f : 0.28f), (part / 2) * 0.48f, part * -0.0001f);
	}

	private Vector3 realGameActorPosition(int index)
	{
		float x = (((index * 37) % 61) - 30) * 0.55f;
		float y = (((index * 53) % 41) - 20) * 0.42f;
		return new Vector3(x, y, -y * 0.002f);
	}

	private static Vector3 realGameActorPartOffset(int part)
	{
		float x = ((part % 3) - 1) * 0.075f;
		float y = (part / 3) * 0.09f;
		return new Vector3(x, y, part * -0.00005f);
	}

	private Vector3 realGameEffectPosition(int index)
	{
		float x = (((index * 29) % 67) - 33) * 0.48f;
		float y = (((index * 43) % 47) - 23) * 0.36f;
		return new Vector3(x, y, -y * 0.002f - 0.02f);
	}

	private static Vector3 realGameEffectPartOffset(int part)
	{
		return new Vector3(part * 0.04f, part * 0.025f, part * -0.00005f);
	}

	private int getRealGameCategory(PairScene scene, int index, out int entity, out int part)
	{
		RealGameState state = scene.mRealGame;
		RealGameComposition c = state.mComposition;
		if (index < state.mBuildingStart)
		{
			entity = index;
			part = 0;
			return 0;
		}
		if (index < state.mActorStart)
		{
			int local = index - state.mBuildingStart;
			entity = local / c.mBuildingParts;
			part = local % c.mBuildingParts;
			return 1;
		}
		if (index < state.mEffectStart)
		{
			int local = index - state.mActorStart;
			entity = local / c.mActorParts;
			part = local % c.mActorParts;
			return 2;
		}
		int effectLocal = index - state.mEffectStart;
		entity = effectLocal / c.mEffectParts;
		part = effectLocal % c.mEffectParts;
		return 3;
	}

	private Sprite getRealGameBaseSprite(PairScene scene, int index)
	{
		int category = getRealGameCategory(scene, index, out int entity, out int part);
		if (category == 0)
		{
			if (entity % 23 == 0 && mTightSpriteA != null)
			{
				return (entity & 1) == 0 ? mTightSpriteA : mTightSpriteB;
			}
			int variants = Mathf.Min(Mathf.Max(1, scene.mScenario.mVariantCount), mTextureVariantSprites.Length);
			return mTextureVariantSprites[(entity / 7 + entity % 3) % variants];
		}
		if (category == 1)
		{
			int variants = Mathf.Min(Mathf.Max(1, scene.mScenario.mVariantCount), mTextureVariantSprites.Length);
			return mTextureVariantSprites[(entity + part) % variants];
		}
		if (category == 2)
		{
			return ((entity + part) & 1) == 0 ? mSpriteA : mSpriteB;
		}
		if (mRealGameAnimationFrames != null && mRealGameAnimationFrames.Length > 0)
		{
			return mRealGameAnimationFrames[(entity + part * 2) % mRealGameAnimationFrames.Length];
		}
		return mSpriteA;
	}

	private SpriteDrawMode getRealGameBaseDrawMode(PairScene scene, int index)
	{
		int category = getRealGameCategory(scene, index, out int entity, out int part);
		if (category != 1 || part != scene.mRealGame.mComposition.mBuildingParts - 1)
		{
			return SpriteDrawMode.Simple;
		}
		if (entity % 11 == 0)
		{
			return SpriteDrawMode.Tiled;
		}
		if (entity % 5 == 0)
		{
			return SpriteDrawMode.Sliced;
		}
		return SpriteDrawMode.Simple;
	}

	private Vector2 getRealGameDrawSize(Sprite sprite, SpriteDrawMode drawMode)
	{
		Vector2 native = sprite != null ? sprite.bounds.size : Vector2.one;
		float scale = drawMode == SpriteDrawMode.Tiled ? 2.4f : 1.7f;
		return new Vector2(Mathf.Max(native.x * scale, 0.1f), Mathf.Max(native.y * scale, 0.1f));
	}

	private int getRealGameBaseSortingOrder(PairScene scene, int index)
	{
		int category = getRealGameCategory(scene, index, out int entity, out int part);
		switch (category)
		{
			case 0: return -400 + ((entity / 256) % 3) * 10;
			case 1: return -100 + part;
			case 2: return part;
			default: return 100 + part;
		}
	}

	private void applyNativeRealGameBaseline(PairScene scene, SpriteRenderer renderer, int index)
	{
		renderer.sprite = getRealGameBaseSprite(scene, index);
		renderer.color = Color.white;
		renderer.flipX = false;
		renderer.flipY = false;
		renderer.sharedMaterial = getBenchmarkMaterial();
		renderer.sortingLayerID = 0;
		renderer.sortingOrder = getRealGameBaseSortingOrder(scene, index);
		SpriteDrawMode drawMode = getRealGameBaseDrawMode(scene, index);
		renderer.drawMode = drawMode;
		if (drawMode != SpriteDrawMode.Simple)
		{
			renderer.size = getRealGameDrawSize(renderer.sprite, drawMode);
		}
	}

	private void applyFastRealGameBaseline(PairScene scene, FastSpriteRenderer renderer, int index)
	{
		renderer.setSprite(getRealGameBaseSprite(scene, index));
		renderer.setColor(Color.white);
		renderer.setFlipX(false);
		renderer.setFlipY(false);
		renderer.setMaterial(getBenchmarkMaterial());
		renderer.setSortingLayerID(0);
		renderer.setSortingOrder(getRealGameBaseSortingOrder(scene, index));
		SpriteDrawMode drawMode = getRealGameBaseDrawMode(scene, index);
		renderer.setDrawMode(drawMode);
		if (drawMode != SpriteDrawMode.Simple)
		{
			renderer.setSize(getRealGameDrawSize(renderer.getSprite(), drawMode));
		}
	}

	private Transform[] buildHierarchy(Transform root, Scenario scenario, string prefix)
	{
		if (scenario.mProfile != SceneProfile.Grouped2Level &&
			scenario.mProfile != SceneProfile.Grouped3Level &&
			scenario.mProfile != SceneProfile.DeepGroupedHierarchy)
		{
			return Array.Empty<Transform>();
		}

		int groupSize = Mathf.Max(1, mGroupSize);
		int groupCount = Mathf.CeilToInt(scenario.mCount / (float)groupSize);
		Transform[] leaves = new Transform[groupCount];
		for (int group = 0; group < groupCount; ++group)
		{
			Transform parent = root;
			if (scenario.mProfile == SceneProfile.Grouped2Level)
			{
				parent = createChild(parent, prefix + "_Group_" + group);
			}
			else if (scenario.mProfile == SceneProfile.Grouped3Level)
			{
				int section = group / 8;
				Transform sectionTransform = findOrCreateDirectChild(root, prefix + "_Section_" + section);
				parent = createChild(sectionTransform, prefix + "_Group_" + group);
			}
			else
			{
				for (int depth = 0; depth < Mathf.Max(2, mDeepHierarchyDepth); ++depth)
				{
					parent = createChild(parent, prefix + "_G" + group + "_D" + depth);
				}
			}
			leaves[group] = parent;
		}
		return leaves;
	}

	private static Transform createChild(Transform parent, string name)
	{
		GameObject go = new(name);
		go.transform.SetParent(parent, false);
		return go.transform;
	}

	private static Transform findOrCreateDirectChild(Transform parent, string name)
	{
		Transform existing = parent.Find(name);
		return existing != null ? existing : createChild(parent, name);
	}

	private Transform chooseParent(Transform root, Transform[] parents, int index)
	{
		if (parents == null || parents.Length == 0)
		{
			return root;
		}
		int group = Mathf.Clamp(index / Mathf.Max(1, mGroupSize), 0, parents.Length - 1);
		return parents[group];
	}

	private bool isProductionRealNodeScene(PairScene scene)
	{
		return scene != null && scene.mScenario != null && scene.mScenario.mProfile == SceneProfile.MMO2DRealGame;
	}

	private void setProductionNativeLayerVisible(bool visible)
	{
		mProductionNativeLayerVisible = visible;
		Camera camera = getCamera();
		if (camera != null)
		{
			int baseMask = mBenchmarkCameraMaskCaptured ? mBenchmarkBaseCullingMask : camera.cullingMask;
			camera.cullingMask = visible ? (baseMask | BENCHMARK_NATIVE_LAYER_MASK) : (baseMask & ~BENCHMARK_NATIVE_LAYER_MASK);
		}
#if UNITY_EDITOR
		syncProductionSceneViewNativeLayerVisibility();
#endif
	}

#if UNITY_EDITOR
	private void syncProductionSceneViewNativeLayerVisibility()
	{
		if (!Application.isPlaying)
		{
			return;
		}
		foreach (SceneView sceneView in SceneView.sceneViews)
		{
			if (sceneView == null)
			{
				continue;
			}
			Camera sceneCamera = sceneView.camera;
			if (sceneCamera == null)
			{
				continue;
			}
			int cameraID = FastUnityObjectIDUtility.getLegacyIntID(sceneCamera);
			if (!mBenchmarkSceneViewBaseMasks.TryGetValue(cameraID, out int baseMask))
			{
				baseMask = sceneCamera.cullingMask;
				mBenchmarkSceneViewBaseMasks.Add(cameraID, baseMask);
			}
			sceneCamera.cullingMask = mProductionNativeLayerVisible
				? baseMask | BENCHMARK_NATIVE_LAYER_MASK
				: baseMask & ~BENCHMARK_NATIVE_LAYER_MASK;
		}
	}

	private void restoreBenchmarkSceneViewCullingMasks()
	{
		if (mBenchmarkSceneViewBaseMasks.Count == 0)
		{
			return;
		}
		foreach (SceneView sceneView in SceneView.sceneViews)
		{
			if (sceneView == null)
			{
				continue;
			}
			Camera sceneCamera = sceneView.camera;
			if (sceneCamera == null)
			{
				continue;
			}
			if (mBenchmarkSceneViewBaseMasks.TryGetValue(FastUnityObjectIDUtility.getLegacyIntID(sceneCamera), out int baseMask))
			{
				sceneCamera.cullingMask = baseMask;
			}
		}
		mBenchmarkSceneViewBaseMasks.Clear();
	}
#endif

	private IEnumerator prepareProductionSceneSinglePass(PairScene scene)
	{
		if (!isProductionRealNodeScene(scene))
		{
			yield break;
		}
		long setupStart = Stopwatch.GetTimestamp();
		mPreparingProductionScene = true;
		mPreparingProductionCount = Mathf.Max(0, scene.mScenario.mCount * 2);
		mPreparingProductionActivated = 0;
		mHasLiveTarget = false;
		setProductionNativeLayerVisible(false);

		if (mPendingScenarioGC)
		{
			mPendingScenarioGC = false;
		}

		long reserveStart = Stopwatch.GetTimestamp();
		if (scene.mFastSystem != null)
		{
			scene.mFastSystem.setUpdatePaused(true);
			scene.mFastSystem.reserveRendererRegistrationCapacity(scene.mScenario.mCount);
		}
		double reserveMS = (Stopwatch.GetTimestamp() - reserveStart) * 1000.0 / Stopwatch.Frequency;

		// Child renderer GameObjects were created activeSelf=false. Keep both real roots
		// active for the lifetime of the scenario, then register every real node in one pass.
		scene.mNativeRoot.SetActive(true);
		scene.mFastRoot.SetActive(true);

		int count = scene.mScenario.mCount;
		long activationStart = Stopwatch.GetTimestamp();
		for (int index = 0; index < count; ++index)
		{
			SpriteRenderer nativeRenderer = scene.mNative[index];
			FastSpriteRenderer fastRenderer = scene.mFast[index];
			if (!ReferenceEquals(nativeRenderer, null))
			{
				nativeRenderer.gameObject.SetActive(true);
			}
			if (!ReferenceEquals(fastRenderer, null))
			{
				fastRenderer.gameObject.SetActive(true);
			}
		}
		double activationCPUms = (Stopwatch.GetTimestamp() - activationStart) * 1000.0 / Stopwatch.Frequency;
		mPreparingProductionActivated = mPreparingProductionCount;

		long flushStart = Stopwatch.GetTimestamp();
		if (scene.mFastSystem != null)
		{
			scene.mFastSystem.setUpdatePaused(false);
			scene.mFastSystem.flushNow();
		}
		double flushMS = (Stopwatch.GetTimestamp() - flushStart) * 1000.0 / Stopwatch.Frequency;
		setProductionNativeLayerVisible(false);
		mHasLiveTarget = true;
		mLiveTarget = Target.Fast;
		mLiveFastSystem = scene.mFastSystem;
		mLastTargetSwitchRealtime = Time.realtimeSinceStartupAsDouble;
		mPreparingProductionScene = false;
		double setupSeconds = (Stopwatch.GetTimestamp() - setupStart) / (double)Stopwatch.Frequency;
		Debug.Log("[FastSprite Benchmark] ProductionSceneReady | Count=" + count +
			" | Setup=" + setupSeconds.ToString("F2", CultureInfo.InvariantCulture) + "s" +
			" | ActivationCPU=" + activationCPUms.ToString("F2", CultureInfo.InvariantCulture) + "ms" +
			" | Reserve=" + reserveMS.ToString("F2", CultureInfo.InvariantCulture) + "ms" +
			" | Flush=" + flushMS.ToString("F2", CultureInfo.InvariantCulture) + "ms" +
			" | Backend=" + (scene.mFastSystem != null ? scene.mFastSystem.getBackendDisplayName() : "None") +
			" | BackendReason=" + (scene.mFastSystem != null ? scene.mFastSystem.getBackendReason() : "None") +
			" | ActivationMode=SinglePass | YieldFrames=0 | BulkRootSwitch=False | ForcedGC=False");
		// Scene preparation is harness overhead and must not consume the measurement deadline.
		mBenchmarkDeadlineTimestamp += Stopwatch.GetTimestamp() - setupStart;
		yield break;
	}

	private IEnumerator waitForRendererSwitchWindow(PairScene scene, Target nextTarget, BenchmarkCase benchmarkCase)
	{
		if (!mHasLiveTarget || mLiveTarget == nextTarget)
		{
			yield break;
		}

		double minInterval = Math.Max(2.0, mMinRendererSwitchIntervalSeconds);
		double remaining = minInterval - (Time.realtimeSinceStartupAsDouble - mLastTargetSwitchRealtime);
		if (remaining <= 0.0)
		{
			yield break;
		}

		long waitStart = Stopwatch.GetTimestamp();
		double deadline = Time.realtimeSinceStartupAsDouble + remaining;
		while (Time.realtimeSinceStartupAsDouble < deadline)
		{
			if (scene.mRealGame != null)
			{
				applyRealGameVisualPreview(scene, mLiveTarget, benchmarkCase);
			}
			yield return null;
		}

		mBenchmarkDeadlineTimestamp += Stopwatch.GetTimestamp() - waitStart;
	}

	private IEnumerator prepareTargetWithVisualPacing(PairScene scene, Target target, BenchmarkCase benchmarkCase)
	{
		yield return waitForRendererSwitchWindow(scene, target, benchmarkCase);

		prepareTarget(scene, target);
		if (target == Target.Fast)
		{
			mLiveFastSystem = scene.mFastSystem;
		}
		if (!mHasLiveTarget || mLiveTarget != target)
		{
			mHasLiveTarget = true;
			mLiveTarget = target;
			mLastTargetSwitchRealtime = Time.realtimeSinceStartupAsDouble;
		}
	}

	private void prepareTarget(PairScene scene, Target target)
	{
		if (isProductionRealNodeScene(scene))
		{
			// Both real-node hierarchies stay active after incremental registration. Switching
			// thousands of GameObjects with Root.SetActive caused multi-second/minute stalls.
			// Native visibility is a camera-layer switch; Fast visibility is the system render gate.
			if (target == Target.Native)
			{
				if (scene.mFastSystem != null)
				{
					scene.mFastSystem.enabled = false;
				}
				setProductionNativeLayerVisible(true);
			}
			else
			{
				setProductionNativeLayerVisible(false);
				if (scene.mFastSystem != null)
				{
					if (!scene.mFastSystem.enabled)
					{
						scene.mFastSystem.enabled = true;
					}
					scene.mFastSystem.flushNow();
				}
			}
			return;
		}

		// Important fairness detail: the Fast system must not run during Native segments.
		if (target == Target.Native)
		{
			scene.mFastRoot.SetActive(false);
			if (scene.mFastSystem != null)
			{
				scene.mFastSystem.enabled = false;
			}
			scene.mNativeRoot.SetActive(true);
		}
		else
		{
			scene.mNativeRoot.SetActive(false);
			if (scene.mFastSystem != null)
			{
				scene.mFastSystem.enabled = true;
			}
			scene.mFastRoot.SetActive(true);
			if (scene.mFastSystem != null)
			{
				scene.mFastSystem.flushNow();
			}
		}
	}

	private void prepareCaseBaseline(PairScene scene, Target target, BenchmarkCase benchmarkCase)
	{
		if (scene.mRealGame != null)
		{
			prepareRealGameCaseBaseline(scene, target);
			return;
		}

		resetCamera(scene);
		resetRootAndParents(scene, target);

		if (target == Target.Native)
		{
			for (int i = 0; i < scene.mNative.Length; ++i)
			{
				SpriteRenderer renderer = scene.mNative[i];
				renderer.enabled = true;
				renderer.transform.localPosition = scene.mLocalPositions[i];
				renderer.transform.localRotation = Quaternion.identity;
				renderer.transform.localScale = Vector3.one;
				applyNativeProfileBaseline(renderer, scene.mScenario, i);
				applyNativeCaseBaseline(renderer, benchmarkCase);
			}
			return;
		}

		for (int i = 0; i < scene.mFast.Length; ++i)
		{
			FastSpriteRenderer renderer = scene.mFast[i];
			renderer.enabled = true;
			renderer.transform.localPosition = scene.mLocalPositions[i];
			renderer.transform.localRotation = Quaternion.identity;
			renderer.transform.localScale = Vector3.one;
			applyFastProfileBaseline(renderer, scene.mScenario, i);
			applyFastCaseBaseline(renderer, benchmarkCase);
		}
		if (scene.mFastSystem != null)
		{
			scene.mFastSystem.flushNow();
		}
	}

	private void prepareRealGameCaseBaseline(PairScene scene, Target target)
	{
		resetCamera(scene);
		clearRealGameTransient(scene, Target.Native);
		clearRealGameTransient(scene, Target.Fast);

		RealGameState state = scene.mRealGame;
		state.mSpawnSerial = 0;
		for (int chunk = 0; chunk < state.mNativeSceneChunks.Length; ++chunk)
		{
			state.mNativeSceneChunks[chunk].gameObject.SetActive(true);
			state.mFastSceneChunks[chunk].gameObject.SetActive(true);
		}
		for (int i = 0; i < state.mNativeBuildingRoots.Length; ++i)
		{
			state.mNativeBuildingRoots[i].localPosition = state.mBuildingBasePositions[i];
			state.mFastBuildingRoots[i].localPosition = state.mBuildingBasePositions[i];
			state.mNativeBuildingRoots[i].localRotation = Quaternion.identity;
			state.mFastBuildingRoots[i].localRotation = Quaternion.identity;
		}
		for (int i = 0; i < state.mNativeActorRoots.Length; ++i)
		{
			state.mNativeActorRoots[i].localPosition = state.mActorBasePositions[i];
			state.mFastActorRoots[i].localPosition = state.mActorBasePositions[i];
			state.mNativeActorRoots[i].localRotation = Quaternion.identity;
			state.mFastActorRoots[i].localRotation = Quaternion.identity;
			state.mNativeActorRoots[i].localScale = Vector3.one;
			state.mFastActorRoots[i].localScale = Vector3.one;
			int initialDepthOrder = Mathf.RoundToInt(-state.mActorBasePositions[i].y * 8.0f);
			state.mNativeActorSortGroups[i].sortingLayerID = 0;
			state.mNativeActorSortGroups[i].sortingOrder = initialDepthOrder;
			state.mFastActorSortGroups[i].setSortingLayerID(0);
			state.mFastActorSortGroups[i].setSortingOrder(initialDepthOrder);
			state.mNativeActorDepthOrders[i] = initialDepthOrder;
			state.mFastActorDepthOrders[i] = initialDepthOrder;
		}
		for (int i = 0; i < state.mNativeEffectRoots.Length; ++i)
		{
			state.mNativeEffectRoots[i].localPosition = state.mEffectBasePositions[i];
			state.mFastEffectRoots[i].localPosition = state.mEffectBasePositions[i];
			state.mNativeEffectRoots[i].localRotation = Quaternion.identity;
			state.mFastEffectRoots[i].localRotation = Quaternion.identity;
			state.mNativeEffectRoots[i].localScale = Vector3.one;
			state.mFastEffectRoots[i].localScale = Vector3.one;
		}

		if (target == Target.Native)
		{
			for (int i = 0; i < scene.mNative.Length; ++i)
			{
				SpriteRenderer renderer = scene.mNative[i];
				renderer.enabled = true;
				renderer.transform.localPosition = scene.mLocalPositions[i];
				renderer.transform.localRotation = Quaternion.identity;
				renderer.transform.localScale = Vector3.one;
				applyNativeRealGameBaseline(scene, renderer, i);
			}
		}
		else
		{
			for (int i = 0; i < scene.mFast.Length; ++i)
			{
				FastSpriteRenderer renderer = scene.mFast[i];
				renderer.enabled = true;
				renderer.transform.localPosition = scene.mLocalPositions[i];
				renderer.transform.localRotation = Quaternion.identity;
				renderer.transform.localScale = Vector3.one;
				applyFastRealGameBaseline(scene, renderer, i);
			}
			if (scene.mFastSystem != null)
			{
				scene.mFastSystem.flushNow();
			}
		}
	}

	private void clearRealGameTransient(PairScene scene, Target target)
	{
		List<GameObject> roots = target == Target.Native ? scene.mRealGame.mNativeTransientRoots : scene.mRealGame.mFastTransientRoots;
		for (int i = 0; i < roots.Count; ++i)
		{
			if (roots[i] == null)
			{
				continue;
			}
			roots[i].SetActive(false);
			Destroy(roots[i]);
		}
		roots.Clear();
	}

	private void resetCamera(PairScene scene)
	{
		Camera camera = getCamera();
		if (camera == null)
		{
			return;
		}
		camera.transform.position = scene.mCameraPosition;
		camera.transform.rotation = scene.mCameraRotation;
		if (camera.orthographic)
		{
			camera.orthographicSize = scene.mCameraOrthographicSize;
		}
	}

	private static void resetRootAndParents(PairScene scene, Target target)
	{
		GameObject root = target == Target.Native ? scene.mNativeRoot : scene.mFastRoot;
		if (root != null)
		{
			root.transform.localPosition = Vector3.zero;
			root.transform.localRotation = Quaternion.identity;
			root.transform.localScale = Vector3.one;
		}
		Transform[] parents = target == Target.Native ? scene.mNativeMotionParents : scene.mFastMotionParents;
		if (parents == null)
		{
			return;
		}
		for (int i = 0; i < parents.Length; ++i)
		{
			if (parents[i] == null)
			{
				continue;
			}
			parents[i].localPosition = Vector3.zero;
			parents[i].localRotation = Quaternion.identity;
			parents[i].localScale = Vector3.one;
		}
	}

	private void applyNativeProfileBaseline(SpriteRenderer renderer, Scenario scenario, int index)
	{
		renderer.sprite = getBaseSprite(scenario, index);
		renderer.color = Color.white;
		renderer.flipX = false;
		renderer.flipY = false;
		renderer.sharedMaterial = getBaseMaterial(scenario, index);
		renderer.sortingLayerID = 0;
		renderer.sortingOrder = getBaseSortingOrder(scenario, index);
		renderer.drawMode = getBaseDrawMode(scenario, index);
		applyDrawModeSize(renderer, scenario, index);
	}

	private void applyFastProfileBaseline(FastSpriteRenderer renderer, Scenario scenario, int index)
	{
		renderer.setSprite(getBaseSprite(scenario, index));
		renderer.setColor(Color.white);
		renderer.setFlipX(false);
		renderer.setFlipY(false);
		renderer.setMaterial(getBaseMaterial(scenario, index));
		renderer.setSortingLayerID(0);
		renderer.setSortingOrder(getBaseSortingOrder(scenario, index));
		renderer.setDrawMode(getBaseDrawMode(scenario, index));
		applyDrawModeSize(renderer, scenario, index);
	}

	private void applyNativeCaseBaseline(SpriteRenderer renderer, BenchmarkCase benchmarkCase)
	{
		if (benchmarkCase == BenchmarkCase.SlicedResize10Percent || benchmarkCase == BenchmarkCase.SlicedResizeAll)
		{
			renderer.drawMode = SpriteDrawMode.Sliced;
			renderer.size = getResizeBaseSize(renderer.sprite);
		}
		else if (benchmarkCase == BenchmarkCase.TiledResize10Percent || benchmarkCase == BenchmarkCase.TiledResizeAll)
		{
			renderer.drawMode = SpriteDrawMode.Tiled;
			renderer.tileMode = SpriteTileMode.Continuous;
			renderer.size = getResizeBaseSize(renderer.sprite);
		}
	}

	private void applyFastCaseBaseline(FastSpriteRenderer renderer, BenchmarkCase benchmarkCase)
	{
		if (benchmarkCase == BenchmarkCase.SlicedResize10Percent || benchmarkCase == BenchmarkCase.SlicedResizeAll)
		{
			renderer.setDrawMode(SpriteDrawMode.Sliced);
			renderer.setSize(getResizeBaseSize(renderer.getSprite()));
		}
		else if (benchmarkCase == BenchmarkCase.TiledResize10Percent || benchmarkCase == BenchmarkCase.TiledResizeAll)
		{
			renderer.setDrawMode(SpriteDrawMode.Tiled);
			renderer.setTileMode(SpriteTileMode.Continuous);
			renderer.setSize(getResizeBaseSize(renderer.getSprite()));
		}
	}

	private void applyDrawModeSize(SpriteRenderer renderer, Scenario scenario, int index)
	{
		if (renderer.drawMode == SpriteDrawMode.Simple)
		{
			return;
		}
		renderer.size = getMixedSize(renderer.sprite, renderer.drawMode, index);
		if (renderer.drawMode == SpriteDrawMode.Tiled)
		{
			renderer.tileMode = SpriteTileMode.Continuous;
		}
	}

	private void applyDrawModeSize(FastSpriteRenderer renderer, Scenario scenario, int index)
	{
		if (renderer.getDrawMode() == SpriteDrawMode.Simple)
		{
			return;
		}
		renderer.setSize(getMixedSize(renderer.getSprite(), renderer.getDrawMode(), index));
		if (renderer.getDrawMode() == SpriteDrawMode.Tiled)
		{
			renderer.setTileMode(SpriteTileMode.Continuous);
		}
	}

	private static Vector2 getResizeBaseSize(Sprite sprite)
	{
		Vector2 nativeSize = sprite != null ? sprite.bounds.size : Vector2.one;
		return new Vector2(Mathf.Max(nativeSize.x * 1.6f, 0.1f), Mathf.Max(nativeSize.y * 1.6f, 0.1f));
	}

	private static Vector2 getMixedSize(Sprite sprite, SpriteDrawMode mode, int index)
	{
		Vector2 nativeSize = sprite != null ? sprite.bounds.size : Vector2.one;
		float scale = mode == SpriteDrawMode.Tiled ? 2.4f + (index % 3) * 0.35f : 1.8f;
		return new Vector2(Mathf.Max(nativeSize.x * scale, 0.1f), Mathf.Max(nativeSize.y * scale, 0.1f));
	}

	private Sprite getBaseSprite(Scenario scenario, int index)
	{
		if (scenario.mProfile == SceneProfile.TightMesh)
		{
			return mTightSpriteA != null ? mTightSpriteA : mSpriteA;
		}
		if (scenario.mProfile == SceneProfile.MultiTexture)
		{
			int variant = index % Mathf.Min(scenario.mVariantCount, mTextureVariantSprites.Length);
			return mTextureVariantSprites[variant];
		}
		return mSpriteA;
	}

	private Material getBaseMaterial(Scenario scenario, int index)
	{
		if (scenario.mProfile == SceneProfile.MultiMaterial)
		{
			int variant = index % Mathf.Min(scenario.mVariantCount, mMaterialVariants.Length);
			return mMaterialVariants[variant];
		}
		return mMaterialVariants[0];
	}

	private static int getBaseSortingOrder(Scenario scenario, int index)
	{
		return scenario.mProfile == SceneProfile.MultiSortingOrder ? index % Mathf.Max(1, scenario.mVariantCount) : 0;
	}

	private static SpriteDrawMode getBaseDrawMode(Scenario scenario, int index)
	{
		if (scenario.mProfile != SceneProfile.MixedDrawModes)
		{
			return SpriteDrawMode.Simple;
		}
		int mod = index % 10;
		if (mod < 7)
		{
			return SpriteDrawMode.Simple;
		}
		if (mod < 9)
		{
			return SpriteDrawMode.Sliced;
		}
		return SpriteDrawMode.Tiled;
	}

	private void applyMutation(PairScene scene, Target target, BenchmarkCase benchmarkCase)
	{
		bool alternate = (mMutationStep++ & 1) != 0;
		int count = scene.mScenario.mCount;
		if (scene.mRealGame != null)
		{
			applyRealGameMutation(scene, target, benchmarkCase, alternate);
			return;
		}
		if (benchmarkCase == BenchmarkCase.Static)
		{
			return;
		}
		if (benchmarkCase == BenchmarkCase.CameraMove)
		{
			Camera camera = getCamera();
			if (camera != null)
			{
				Vector3 p = scene.mCameraPosition;
				p.x += alternate ? 0.02f : -0.02f;
				camera.transform.position = p;
			}
			return;
		}
		if (benchmarkCase == BenchmarkCase.RootMoveAll)
		{
			Transform root = target == Target.Native ? scene.mNativeRoot.transform : scene.mFastRoot.transform;
			root.localPosition = alternate ? new Vector3(0.02f, -0.01f, 0.0f) : Vector3.zero;
			return;
		}
		if (benchmarkCase == BenchmarkCase.ParentMoveAll || benchmarkCase == BenchmarkCase.ParentRotateAll)
		{
			Transform[] parents = target == Target.Native ? scene.mNativeMotionParents : scene.mFastMotionParents;
			for (int i = 0; i < parents.Length; ++i)
			{
				if (benchmarkCase == BenchmarkCase.ParentMoveAll)
				{
					parents[i].localPosition = alternate ? new Vector3(0.02f, -0.01f, 0.0f) : Vector3.zero;
				}
				else
				{
					parents[i].localRotation = alternate ? Quaternion.Euler(0.0f, 0.0f, 1.5f) : Quaternion.identity;
				}
			}
			return;
		}

		int changed = getChangedCount(benchmarkCase, count);
		if (target == Target.Native)
		{
			for (int i = 0; i < changed; ++i)
			{
				int index = sparseIndex(i, count, changed);
				applyNativeMutation(scene, scene.mNative[index], index, benchmarkCase, alternate);
			}
			return;
		}

		for (int i = 0; i < changed; ++i)
		{
			int index = sparseIndex(i, count, changed);
			applyFastMutation(scene, scene.mFast[index], index, benchmarkCase, alternate);
		}
	}

	private void applyRealGameMutation(PairScene scene, Target target, BenchmarkCase benchmarkCase, bool alternate)
	{
		switch (benchmarkCase)
		{
			case BenchmarkCase.RealGameIdle:
				return;
			case BenchmarkCase.RealGameCameraScroll:
				moveRealGameCamera(scene, 1.0f);
				return;
			case BenchmarkCase.RealGameMoveAndSort:
				moveRealGameActors(scene, target, mMutationStep, 1.0f);
				updateRealGameDepthSorting(scene, target, 1.0f, false);
				animateRealGameEffects(scene, target);
				return;
			case BenchmarkCase.RealGameAnimationStorm:
				animateRealGameEffects(scene, target);
				animateRealGameActors(scene, target, true);
				flashRealGameActors(scene, target, 0.25f);
				return;
			case BenchmarkCase.RealGameDepthSortChurn:
				moveRealGameActors(scene, target, mMutationStep, 1.15f);
				updateRealGameDepthSorting(scene, target, 1.0f, true);
				animateRealGameEffects(scene, target);
				return;
			case BenchmarkCase.RealGamePoolChurn:
				applyRealGamePoolChurn(scene, target);
				animateRealGameEffects(scene, target);
				return;
			case BenchmarkCase.RealGameSpawnDestroy:
				spawnDestroyRealGameObjects(scene, target, Mathf.Max(1, mRealGameSpawnRootsPerFrame));
				return;
			case BenchmarkCase.RealGameSceneStreaming:
				moveRealGameCamera(scene, 1.4f);
				streamRealGameSceneChunks(scene, target, false);
				return;
			case BenchmarkCase.RealGameEverything:
				moveRealGameCamera(scene, 1.1f);
				moveRealGameActors(scene, target, mMutationStep, 1.0f);
				animateRealGameActors(scene, target, false);
				animateRealGameEffects(scene, target);
				flashRealGameActors(scene, target, 0.10f);
				updateRealGameDepthSorting(scene, target, 1.0f, false);
				applyRealGamePoolChurn(scene, target);
				streamRealGameSceneChunks(scene, target, true);
				spawnDestroyRealGameObjects(scene, target, Mathf.Max(1, mRealGameSpawnRootsPerFrame / 2));
				return;
			case BenchmarkCase.RealGameGameplayLoop:
				// Normal moment-to-moment 2D MMO loop: visible heterogeneous movement,
				// continuous Y-depth ordering, character animation and effects together.
				moveRealGameActors(scene, target, mMutationStep, 1.0f);
				updateRealGameDepthSorting(scene, target, 1.0f, false);
				animateRealGameActors(scene, target, false);
				animateRealGameEffects(scene, target);
				flashRealGameActors(scene, target, 0.08f);
				return;
			case BenchmarkCase.RealGameOrderBoundaryCross:
			case BenchmarkCase.RealGameOrderMultiCross:
			case BenchmarkCase.RealGameOrderGapInsert:
			case BenchmarkCase.RealGameOrderEqualTie:
			case BenchmarkCase.RealGameOrderPingPong:
				applyRealGameOrderCorrectnessMutation(scene, target, benchmarkCase, alternate);
				return;
		}
	}

	private void moveRealGameCamera(PairScene scene, float distanceScale)
	{
		Camera camera = getCamera();
		if (camera == null)
		{
			return;
		}
		int phase = mMutationStep % 120;
		float normalized = phase < 60 ? phase / 59.0f : (119 - phase) / 59.0f;
		float x = (normalized * 2.0f - 1.0f) * 6.0f * distanceScale;
		float y = ((mMutationStep / 15) % 3 - 1) * 1.5f * distanceScale;
		camera.transform.position = scene.mCameraPosition + new Vector3(x, y, 0.0f);
	}

	private static float realGameHash01(int value)
	{
		unchecked
		{
			uint x = (uint)value + 0x9E3779B9u;
			x ^= x >> 16;
			x *= 0x7FEB352Du;
			x ^= x >> 15;
			x *= 0x846CA68Bu;
			x ^= x >> 16;
			return (x & 0x00FFFFFFu) * (1.0f / 16777215.0f);
		}
	}

	private static float realGameTriangleWave(float value)
	{
		value -= Mathf.Floor(value);
		return 1.0f - 4.0f * Mathf.Abs(value - 0.5f);
	}

	private void moveRealGameActors(PairScene scene, Target target, int step, float scale)
	{
		RealGameState state = scene.mRealGame;
		Transform[] actors = target == Target.Native ? state.mNativeActorRoots : state.mFastActorRoots;
		for (int actor = 0; actor < actors.Length; ++actor)
		{
			// Deterministic pseudo-random motion parameters are unique per actor, but the
			// Fast and Native segments receive the exact same trajectory. Triangle paths
			// avoid expensive Random/Sin/Cos work in the benchmark driver.
			float waveX = (realGameTriangleWave(state.mActorMotionPhaseX[actor] + step * state.mActorMotionSpeedX[actor]) - state.mActorMotionOriginX[actor]) * 0.5f;
			float waveY = (realGameTriangleWave(state.mActorMotionPhaseY[actor] + step * state.mActorMotionSpeedY[actor]) - state.mActorMotionOriginY[actor]) * 0.5f;
			Vector3 p = state.mActorBasePositions[actor];
			p.x += waveX * state.mActorMotionRadiusX[actor] * scale;
			p.y += waveY * state.mActorMotionRadiusY[actor] * scale;
			p.z = -p.y * 0.002f;
			actors[actor].localPosition = p;
		}
	}

	private void applyRealGameVisualPreview(PairScene scene, Target target, BenchmarkCase benchmarkCase)
	{
		if (scene == null || scene.mRealGame == null)
		{
			return;
		}
		int step = ++mVisualSimulationStep;
		int measuredStep = mMutationStep;
		mMutationStep = step;
		mLiveDepthSortChanges = 0;
		switch (benchmarkCase)
		{
			case BenchmarkCase.RealGameMoveAndSort:
			case BenchmarkCase.RealGameDepthSortChurn:
			case BenchmarkCase.RealGameGameplayLoop:
			case BenchmarkCase.RealGameEverything:
				moveRealGameActors(scene, target, step, benchmarkCase == BenchmarkCase.RealGameDepthSortChurn ? 1.15f : 1.0f);
				updateRealGameDepthSorting(scene, target, 1.0f, benchmarkCase == BenchmarkCase.RealGameDepthSortChurn);
				animateRealGameEffects(scene, target);
				if (benchmarkCase == BenchmarkCase.RealGameGameplayLoop || benchmarkCase == BenchmarkCase.RealGameEverything)
				{
					animateRealGameActors(scene, target, false);
					flashRealGameActors(scene, target, 0.08f);
				}
				break;
			case BenchmarkCase.RealGameAnimationStorm:
				animateRealGameEffects(scene, target);
				animateRealGameActors(scene, target, true);
				flashRealGameActors(scene, target, 0.25f);
				break;
			case BenchmarkCase.RealGamePoolChurn:
				applyRealGamePoolChurn(scene, target);
				animateRealGameEffects(scene, target);
				break;
		}
		mMutationStep = measuredStep;
	}

	private void animateRealGameEffects(PairScene scene, Target target)
	{
		if (mRealGameAnimationFrames == null || mRealGameAnimationFrames.Length == 0)
		{
			return;
		}
		RealGameState state = scene.mRealGame;
		RealGameComposition c = state.mComposition;
		for (int effect = 0; effect < c.mEffectCount; ++effect)
		{
			for (int part = 0; part < c.mEffectParts; ++part)
			{
				int index = state.mEffectStart + effect * c.mEffectParts + part;
				int frameIndex = (mMutationStep + effect + part * 2) % mRealGameAnimationFrames.Length;
				Sprite frame = mRealGameAnimationFrames[frameIndex];
				if (target == Target.Native)
				{
					scene.mNative[index].sprite = frame;
				}
				else
				{
					scene.mFast[index].setSprite(frame);
				}
			}
		}
	}

	private void animateRealGameActors(PairScene scene, Target target, bool animateAllParts)
	{
		RealGameState state = scene.mRealGame;
		RealGameComposition c = state.mComposition;
		int partCount = animateAllParts ? c.mActorParts : Mathf.Min(2, c.mActorParts);
		for (int actor = 0; actor < c.mActorCount; ++actor)
		{
			for (int part = 0; part < partCount; ++part)
			{
				int index = state.mActorStart + actor * c.mActorParts + part;
				bool useA = ((mMutationStep + actor + part) & 1) == 0;
				Sprite frame = useA ? mSpriteA : mSpriteB;
				if (target == Target.Native)
				{
					scene.mNative[index].sprite = frame;
				}
				else
				{
					scene.mFast[index].setSprite(frame);
				}
			}
		}
	}

	private void animateRealGameActorsVisualStable(PairScene scene, Target target)
	{
		RealGameState state = scene.mRealGame;
		RealGameComposition c = state.mComposition;
		const int visualAnimationStepFrames = 6; // 60 Hz simulation / 6 = 10 Hz animation.
		int group = mMutationStep % visualAnimationStepFrames;
		int animationTick = mMutationStep / visualAnimationStepFrames;
		int partCount = Mathf.Min(2, c.mActorParts);
		for (int actor = group; actor < c.mActorCount; actor += visualAnimationStepFrames)
		{
			for (int part = 0; part < partCount; ++part)
			{
				int index = state.mActorStart + actor * c.mActorParts + part;
				bool useA = ((animationTick + actor + part) & 1) == 0;
				Sprite frame = useA ? mSpriteA : mSpriteB;
				if (target == Target.Native)
				{
					scene.mNative[index].sprite = frame;
				}
				else
				{
					scene.mFast[index].setSprite(frame);
				}
			}
		}
	}

	private void flashRealGameActors(PairScene scene, Target target, float fraction)
	{
		RealGameState state = scene.mRealGame;
		RealGameComposition c = state.mComposition;
		int changedActors = Mathf.Clamp(Mathf.CeilToInt(c.mActorCount * fraction), 1, c.mActorCount);
		Color32 color = (mMutationStep & 1) == 0 ? new Color32(255, 220, 210, 255) : new Color32(255, 255, 255, 255);
		for (int i = 0; i < changedActors; ++i)
		{
			int actor = sparseIndex(i, c.mActorCount, changedActors);
			for (int part = 0; part < c.mActorParts; ++part)
			{
				int index = state.mActorStart + actor * c.mActorParts + part;
				if (target == Target.Native)
				{
					scene.mNative[index].color = color;
				}
				else
				{
					scene.mFast[index].setColor(color);
				}
			}
		}
	}

	private void applyRealGameOrderCorrectnessMutation(PairScene scene, Target target, BenchmarkCase benchmarkCase, bool alternate)
	{
		RealGameState state = scene.mRealGame;
		int actorCount = state.mComposition.mActorCount;
		for (int actor = 0; actor < actorCount; ++actor)
		{
			int baseOrder = Mathf.RoundToInt(-state.mActorBasePositions[actor].y * 8.0f);
			int order;
			switch (benchmarkCase)
			{
				case BenchmarkCase.RealGameOrderBoundaryCross:
				{
					int band = (actor % 7) - 3;
					order = baseOrder + (alternate ? band * 18 : -band * 18);
					break;
				}
				case BenchmarkCase.RealGameOrderMultiCross:
					order = ((actor * 29 + mMutationStep * 17) % 181) - 90;
					break;
				case BenchmarkCase.RealGameOrderGapInsert:
				{
					int lane = actor % 3;
					order = baseOrder * 3 + lane * 3;
					if ((actor + mMutationStep) % 11 == 0)
					{
						order = alternate ? -100 : 100;
					}
					break;
				}
				case BenchmarkCase.RealGameOrderEqualTie:
					order = ((actor / 8) % 7) * 2 - 6;
					break;
				default:
				{
					int shift = ((actor % 5) - 2) * 64;
					order = baseOrder + (alternate ? shift : -shift);
					break;
				}
			}

			if (target == Target.Native)
			{
				state.mNativeActorSortGroups[actor].sortingOrder = order;
			}
			else
			{
				state.mFastActorSortGroups[actor].setSortingOrder(order);
			}
		}
	}

	private void validateFastPhysicalOrder(PairScene scene, BenchmarkCase benchmarkCase, bool countInResult, ref int checks, ref int failures)
	{
		if (scene == null || scene.mFastSystem == null)
		{
			return;
		}
		bool valid = scene.mFastSystem.validatePhysicalOrderForBenchmark(out string error);
		if (valid && (benchmarkCase == BenchmarkCase.RealGamePoolChurn || benchmarkCase == BenchmarkCase.RealGameEverything))
		{
			valid = scene.mFastSystem.validatePhysicalActiveReservationsForBenchmark(out error);
		}
		if (valid && (benchmarkCase == BenchmarkCase.RealGameMoveAndSort || benchmarkCase == BenchmarkCase.RealGameDepthSortChurn ||
			benchmarkCase == BenchmarkCase.RealGamePoolChurn || benchmarkCase == BenchmarkCase.RealGameEverything ||
			benchmarkCase == BenchmarkCase.RealGameGameplayLoop))
		{
			valid = scene.mFastSystem.validateTrackedTransformsForBenchmark(out error);
		}
		++mOrderValidationChecks;
		if (countInResult)
		{
			++checks;
		}
		if (valid)
		{
			return;
		}

		++mOrderValidationFailures;
		if (countInResult)
		{
			++failures;
		}
		string message = "Case=" + benchmarkCase + " | Segment=" + mOrderValidationSegment + "(" + mOrderValidationTarget + ")" +
			" | Step=" + mMutationStep + " | " + error;
		if (string.IsNullOrEmpty(mFirstOrderValidationError))
		{
			mFirstOrderValidationError = message;
		}
		if (mOrderValidationFailures <= 8)
		{
			Debug.LogError("[FastSprite OrderCheck] FAIL | " + message);
		}
	}

	private void updateRealGameDepthSorting(PairScene scene, Target target, float fraction, bool stressJitter)
	{
		RealGameState state = scene.mRealGame;
		RealGameComposition c = state.mComposition;
		int changedActors = Mathf.Clamp(Mathf.CeilToInt(c.mActorCount * fraction), 1, c.mActorCount);
		int changedOrders = 0;
		Transform[] actorRoots = target == Target.Native ? state.mNativeActorRoots : state.mFastActorRoots;
		int[] cachedOrders = target == Target.Native ? state.mNativeActorDepthOrders : state.mFastActorDepthOrders;
		for (int i = 0; i < changedActors; ++i)
		{
			int actor = sparseIndex(i, c.mActorCount, changedActors);
			float y = actorRoots[actor].localPosition.y;
			int depthBucket = Mathf.RoundToInt(-y * 8.0f);
			if (stressJitter && (actor + mMutationStep) % 3 == 0)
			{
				depthBucket += (mMutationStep & 1) == 0 ? 1 : -1;
			}
			if (cachedOrders[actor] == depthBucket)
			{
				continue;
			}
			cachedOrders[actor] = depthBucket;
			++changedOrders;
			if (target == Target.Native)
			{
				state.mNativeActorSortGroups[actor].sortingOrder = depthBucket;
			}
			else
			{
				state.mFastActorSortGroups[actor].setSortingOrder(depthBucket);
			}
		}
		mLiveDepthSortChanges = changedOrders;
	}

	private void applyRealGamePoolChurn(PairScene scene, Target target)
	{
		RealGameState state = scene.mRealGame;
		RealGameComposition c = state.mComposition;
		for (int actor = 0; actor < c.mActorCount; ++actor)
		{
			bool enabled = ((actor + mMutationStep) % 10) != 0;
			for (int part = 0; part < c.mActorParts; ++part)
			{
				int index = state.mActorStart + actor * c.mActorParts + part;
				if (target == Target.Native)
				{
					if (scene.mNative[index].enabled != enabled)
					{
						scene.mNative[index].enabled = enabled;
					}
				}
				else if (scene.mFast[index].enabled != enabled)
				{
					scene.mFast[index].enabled = enabled;
				}
			}
		}
		for (int effect = 0; effect < c.mEffectCount; ++effect)
		{
			bool enabled = ((effect + mMutationStep * 3) % 8) != 0;
			for (int part = 0; part < c.mEffectParts; ++part)
			{
				int index = state.mEffectStart + effect * c.mEffectParts + part;
				if (target == Target.Native)
				{
					if (scene.mNative[index].enabled != enabled)
					{
						scene.mNative[index].enabled = enabled;
					}
				}
				else if (scene.mFast[index].enabled != enabled)
				{
					scene.mFast[index].enabled = enabled;
				}
			}
		}
	}

	private void streamRealGameSceneChunks(PairScene scene, Target target, bool mild)
	{
		Transform[] chunks = target == Target.Native ? scene.mRealGame.mNativeSceneChunks : scene.mRealGame.mFastSceneChunks;
		for (int chunk = 0; chunk < chunks.Length; ++chunk)
		{
			bool active = mild ? ((chunk + mMutationStep / 3) % 8 != 0) : ((chunk + mMutationStep / 2) % 4 != 0);
			if (chunks[chunk].gameObject.activeSelf != active)
			{
				chunks[chunk].gameObject.SetActive(active);
			}
		}
	}

	private void spawnDestroyRealGameObjects(PairScene scene, Target target, int spawnRootCount)
	{
		List<GameObject> roots = target == Target.Native ? scene.mRealGame.mNativeTransientRoots : scene.mRealGame.mFastTransientRoots;
		for (int i = 0; i < roots.Count; ++i)
		{
			if (roots[i] == null)
			{
				continue;
			}
			roots[i].SetActive(false);
			Destroy(roots[i]);
		}
		roots.Clear();

		Transform parent = target == Target.Native ? scene.mNativeRoot.transform : scene.mFastRoot.transform;
		int parts = Mathf.Clamp(mRealGameDynamicParts, 2, 12);
		for (int rootIndex = 0; rootIndex < spawnRootCount; ++rootIndex)
		{
			int serial = scene.mRealGame.mSpawnSerial++;
			GameObject root = new((target == Target.Native ? "N_Dyn_" : "F_Dyn_") + serial);
			if (target == Target.Native)
			{
				root.layer = BENCHMARK_NATIVE_LAYER;
			}
			root.transform.SetParent(parent, false);
			float x = (((serial * 17) % 41) - 20) * 0.45f;
			float y = (((serial * 31) % 29) - 14) * 0.35f;
			root.transform.localPosition = new Vector3(x, y, -y * 0.002f - 0.01f);
			roots.Add(root);
			for (int part = 0; part < parts; ++part)
			{
				GameObject child = new((target == Target.Native ? "N_DR_" : "F_DR_") + part);
				child.transform.SetParent(root.transform, false);
				child.transform.localPosition = realGameActorPartOffset(part);
				Sprite sprite = ((serial + part) & 1) == 0 ? mSpriteA : mSpriteB;
				int sortingOrder = 20 + part;
				if (target == Target.Native)
				{
					child.layer = BENCHMARK_NATIVE_LAYER;
					SpriteRenderer renderer = child.AddComponent<SpriteRenderer>();
					renderer.sprite = sprite;
					renderer.sharedMaterial = getBenchmarkMaterial();
					renderer.sortingOrder = sortingOrder;
				}
				else
				{
					FastSpriteRenderer renderer = child.AddComponent<FastSpriteRenderer>();
					renderer.setSprite(sprite);
					renderer.setMaterial(getBenchmarkMaterial());
					renderer.setSortingOrder(sortingOrder);
				}
			}
		}
	}

	private static int getChangedCount(BenchmarkCase benchmarkCase, int count)
	{
		if (count <= 0)
		{
			return 0;
		}
		switch (benchmarkCase)
		{
			case BenchmarkCase.MoveOne:
				return 1;
			case BenchmarkCase.EnableDisable1Percent:
				return Mathf.Max(1, Mathf.CeilToInt(count * 0.01f));
			case BenchmarkCase.Move10Percent:
			case BenchmarkCase.Rotate10Percent:
			case BenchmarkCase.Scale10Percent:
			case BenchmarkCase.SpriteSwap10Percent:
			case BenchmarkCase.TextureSwap10Percent:
			case BenchmarkCase.Color10Percent:
			case BenchmarkCase.SortingOrder10Percent:
			case BenchmarkCase.MaterialSwap10Percent:
			case BenchmarkCase.EnableDisable10Percent:
			case BenchmarkCase.SlicedResize10Percent:
			case BenchmarkCase.TiledResize10Percent:
				return Mathf.Max(1, Mathf.CeilToInt(count * 0.10f));
			default:
				return count;
		}
	}

	private void applyNativeMutation(PairScene scene, SpriteRenderer renderer, int index, BenchmarkCase benchmarkCase, bool alternate)
	{
		switch (benchmarkCase)
		{
			case BenchmarkCase.MoveOne:
			case BenchmarkCase.Move10Percent:
			case BenchmarkCase.MoveAll:
			{
				Vector3 p = scene.mLocalPositions[index];
				p.x += alternate ? 0.015f : -0.015f;
				renderer.transform.localPosition = p;
				break;
			}
			case BenchmarkCase.Rotate10Percent:
			case BenchmarkCase.RotateAll:
				renderer.transform.localRotation = alternate ? Quaternion.Euler(0.0f, 0.0f, 3.0f) : Quaternion.identity;
				break;
			case BenchmarkCase.Scale10Percent:
			case BenchmarkCase.ScaleAll:
				renderer.transform.localScale = alternate ? new Vector3(1.03f, 0.97f, 1.0f) : Vector3.one;
				break;
			case BenchmarkCase.SpriteSwap10Percent:
			case BenchmarkCase.SpriteSwapAll:
				renderer.sprite = alternate ? getSwapSprite(scene.mScenario) : getBaseSprite(scene.mScenario, index);
				break;
			case BenchmarkCase.TextureSwap10Percent:
			case BenchmarkCase.TextureSwapAll:
				renderer.sprite = alternate ? getOtherTextureSprite(scene.mScenario, index) : getBaseSprite(scene.mScenario, index);
				break;
			case BenchmarkCase.Color10Percent:
			case BenchmarkCase.ColorAll:
				renderer.color = alternate ? new Color32(220, 240, 255, 255) : new Color32(255, 255, 255, 255);
				break;
			case BenchmarkCase.FlipAll:
				renderer.flipX = alternate;
				break;
			case BenchmarkCase.SortingOrder10Percent:
			case BenchmarkCase.SortingOrderAll:
				renderer.sortingOrder = alternate ? getBaseSortingOrder(scene.mScenario, index) + 1000 : getBaseSortingOrder(scene.mScenario, index);
				break;
			case BenchmarkCase.MaterialSwap10Percent:
			case BenchmarkCase.MaterialSwapAll:
				renderer.sharedMaterial = alternate ? getOtherMaterial(scene.mScenario, index) : getBaseMaterial(scene.mScenario, index);
				break;
			case BenchmarkCase.EnableDisable1Percent:
			case BenchmarkCase.EnableDisable10Percent:
			case BenchmarkCase.EnableDisableAll:
				renderer.enabled = !alternate;
				break;
			case BenchmarkCase.SlicedResize10Percent:
			case BenchmarkCase.SlicedResizeAll:
			case BenchmarkCase.TiledResize10Percent:
			case BenchmarkCase.TiledResizeAll:
			{
				Vector2 native = renderer.sprite != null ? renderer.sprite.bounds.size : Vector2.one;
				float scale = alternate ? 2.2f : 1.6f;
				renderer.size = new Vector2(Mathf.Max(native.x * scale, 0.1f), Mathf.Max(native.y * scale, 0.1f));
				break;
			}
		}
	}

	private void applyFastMutation(PairScene scene, FastSpriteRenderer renderer, int index, BenchmarkCase benchmarkCase, bool alternate)
	{
		switch (benchmarkCase)
		{
			case BenchmarkCase.MoveOne:
			case BenchmarkCase.Move10Percent:
			case BenchmarkCase.MoveAll:
			{
				Vector3 p = scene.mLocalPositions[index];
				p.x += alternate ? 0.015f : -0.015f;
				renderer.transform.localPosition = p;
				break;
			}
			case BenchmarkCase.Rotate10Percent:
			case BenchmarkCase.RotateAll:
				renderer.transform.localRotation = alternate ? Quaternion.Euler(0.0f, 0.0f, 3.0f) : Quaternion.identity;
				break;
			case BenchmarkCase.Scale10Percent:
			case BenchmarkCase.ScaleAll:
				renderer.transform.localScale = alternate ? new Vector3(1.03f, 0.97f, 1.0f) : Vector3.one;
				break;
			case BenchmarkCase.SpriteSwap10Percent:
			case BenchmarkCase.SpriteSwapAll:
				renderer.setSprite(alternate ? getSwapSprite(scene.mScenario) : getBaseSprite(scene.mScenario, index));
				break;
			case BenchmarkCase.TextureSwap10Percent:
			case BenchmarkCase.TextureSwapAll:
				renderer.setSprite(alternate ? getOtherTextureSprite(scene.mScenario, index) : getBaseSprite(scene.mScenario, index));
				break;
			case BenchmarkCase.Color10Percent:
			case BenchmarkCase.ColorAll:
				renderer.setColor(alternate ? new Color32(220, 240, 255, 255) : new Color32(255, 255, 255, 255));
				break;
			case BenchmarkCase.FlipAll:
				renderer.setFlipX(alternate);
				break;
			case BenchmarkCase.SortingOrder10Percent:
			case BenchmarkCase.SortingOrderAll:
				renderer.setSortingOrder(alternate ? getBaseSortingOrder(scene.mScenario, index) + 1000 : getBaseSortingOrder(scene.mScenario, index));
				break;
			case BenchmarkCase.MaterialSwap10Percent:
			case BenchmarkCase.MaterialSwapAll:
				renderer.setMaterial(alternate ? getOtherMaterial(scene.mScenario, index) : getBaseMaterial(scene.mScenario, index));
				break;
			case BenchmarkCase.EnableDisable1Percent:
			case BenchmarkCase.EnableDisable10Percent:
			case BenchmarkCase.EnableDisableAll:
				renderer.enabled = !alternate;
				break;
			case BenchmarkCase.SlicedResize10Percent:
			case BenchmarkCase.SlicedResizeAll:
			case BenchmarkCase.TiledResize10Percent:
			case BenchmarkCase.TiledResizeAll:
			{
				Sprite sprite = renderer.getSprite();
				Vector2 native = sprite != null ? sprite.bounds.size : Vector2.one;
				float scale = alternate ? 2.2f : 1.6f;
				renderer.setSize(new Vector2(Mathf.Max(native.x * scale, 0.1f), Mathf.Max(native.y * scale, 0.1f)));
				break;
			}
		}
	}

	private Sprite getSwapSprite(Scenario scenario)
	{
		if (scenario.mProfile == SceneProfile.TightMesh)
		{
			return mTightSpriteB != null ? mTightSpriteB : mSpriteB;
		}
		return mSpriteB;
	}

	private Sprite getOtherTextureSprite(Scenario scenario, int index)
	{
		int variantCount = Mathf.Min(Mathf.Max(2, scenario.mVariantCount), mTextureVariantSprites.Length);
		int baseVariant = scenario.mProfile == SceneProfile.MultiTexture ? index % variantCount : 0;
		return mTextureVariantSprites[(baseVariant + 1) % variantCount];
	}

	private Material getOtherMaterial(Scenario scenario, int index)
	{
		int variantCount = Mathf.Min(Mathf.Max(2, scenario.mVariantCount), mMaterialVariants.Length);
		int baseVariant = scenario.mProfile == SceneProfile.MultiMaterial ? index % variantCount : 0;
		return mMaterialVariants[(baseVariant + 1) % variantCount];
	}

	private Vector3 profilePosition(Scenario scenario, int index, int visibleCount)
	{
		if (scenario.mProfile == SceneProfile.FullOverlap)
		{
			return new Vector3((index % 7) * 0.002f, -(index % 11) * 0.002f, (index % 3) * 0.0001f);
		}
		if (scenario.getVisibleFraction() < 0.999f && index >= visibleCount)
		{
			Vector3 p = gridPosition(index - visibleCount, Mathf.Max(1, scenario.mCount - visibleCount));
			p.x += 10000.0f;
			p.y += (index & 1) == 0 ? 10000.0f : -10000.0f;
			return p;
		}
		return gridPosition(index, Mathf.Max(1, visibleCount));
	}

	private static int getVisibleCount(Scenario scenario)
	{
		if (scenario.mCount <= 0)
		{
			return 0;
		}
		return Mathf.Clamp(Mathf.CeilToInt(scenario.mCount * scenario.getVisibleFraction()), 1, scenario.mCount);
	}

	private void fitCameraForScenario(Scenario scenario, int visibleCount)
	{
		Camera camera = getCamera();
		if (camera == null || !camera.orthographic)
		{
			return;
		}
		if (isRealGameProfile(scenario.mProfile))
		{
			camera.orthographicSize = Mathf.Max(4.0f, mRealGameCameraOrthographicSize);
			camera.transform.position = new Vector3(0.0f, 0.0f, -10.0f);
			camera.transform.rotation = Quaternion.identity;
			return;
		}
		if (scenario.mProfile == SceneProfile.FullOverlap)
		{
			camera.orthographicSize = 2.0f;
			camera.transform.position = new Vector3(0.0f, 0.0f, -10.0f);
			camera.transform.rotation = Quaternion.identity;
			return;
		}
		fitCameraToGrid(Mathf.Max(1, visibleCount));
	}

	private static bool isValidTiming(double value)
	{
		return value > 0.0001 && value < 1000.0 && !double.IsNaN(value) && !double.IsInfinity(value);
	}

	private static string formatCPUFPS(double ms)
	{
		return isValidTiming(ms) ? (1000.0 / ms).ToString("F0", CultureInfo.InvariantCulture) : "n/a";
	}

	private static string formatBudget60(double ms)
	{
		return isValidTiming(ms) ? (ms / (1000.0 / 60.0) * 100.0).ToString("F0", CultureInfo.InvariantCulture) + "%" : "n/a";
	}

	private static string formatHeadroom60(double ms)
	{
		if (!isValidTiming(ms))
		{
			return "n/a";
		}
		double headroom = 1000.0 / 60.0 - ms;
		return (headroom >= 0.0 ? "+" : string.Empty) + headroom.ToString("F2", CultureInfo.InvariantCulture) +
			" ms" + (headroom < 0.0 ? " OVER" : " free");
	}

	private void updateLiveComparison(Scenario scenario, BenchmarkCase benchmarkCase, List<Result> fast, List<Result> native)
	{
		double fastMain = average(fast, r => r.mMainThread);
		double nativeMain = average(native, r => r.mMainThread);
		double fastCPU = average(fast, r => r.mCPUFrame);
		double nativeCPU = average(native, r => r.mCPUFrame);
		double fastP95 = average(fast, r => r.mWallP95);
		double nativeP95 = average(native, r => r.mWallP95);
		double fastRenderProbe = average(fast, r => r.mRenderProbeMedianMS);
		double nativeRenderProbe = average(native, r => r.mRenderProbeMedianMS);
		double fastMutation = average(fast, r => r.mMutationMean);
		double nativeMutation = average(native, r => r.mMutationMean);
		double fastDraw = average(fast, r => r.mDrawCalls);
		double nativeDraw = average(native, r => r.mDrawCalls);
		double fastSystem = average(fast, r => r.mFastSystemTotalMS);
		bool mainValid = isValidTiming(fastMain) && isValidTiming(nativeMain);
		double cpuRatio = mainValid && fastMain > 0.0 ? nativeMain / fastMain : 0.0;

		mLiveComparisonText =
			"LAST FAST/NATIVE COMPARISON\n" +
			"Case: " + benchmarkCase + "   Nodes: " + scenario.mCount.ToString(CultureInfo.InvariantCulture) + "\n" +
			(mainValid
				? "MAIN CPU MEDIAN: Fast " + format(fastMain) + " ms (" + formatCPUFPS(fastMain) + " fps*)  |  Native " + format(nativeMain) + " ms (" + formatCPUFPS(nativeMain) + " fps*)  |  " + cpuRatio.ToString("F2", CultureInfo.InvariantCulture) + "x\n" +
				  "60Hz headroom: Fast " + formatHeadroom60(fastMain) + "  |  Native " + formatHeadroom60(nativeMain) + "\n" +
				  "60Hz budget: Fast " + formatBudget60(fastMain) + "  |  Native " + formatBudget60(nativeMain) + "\n"
				: "Main CPU: unavailable from FrameTiming on this device\n") +
			"Render submit CPU (diagnostic): Fast " + (isValidTiming(fastRenderProbe) ? format(fastRenderProbe) + " ms" : "n/a") + "  |  Native " + (isValidTiming(nativeRenderProbe) ? format(nativeRenderProbe) + " ms" : "n/a") +
				(isValidTiming(fastRenderProbe) && isValidTiming(nativeRenderProbe) && fastRenderProbe > 0.0 ? "  |  " + (nativeRenderProbe / fastRenderProbe).ToString("F2", CultureInfo.InvariantCulture) + "x" : string.Empty) + " [CPU submit only]\n" +
			"CPU Frame median: Fast " + (isValidTiming(fastCPU) ? format(fastCPU) + " ms" : "n/a") + "  |  Native " + (isValidTiming(nativeCPU) ? format(nativeCPU) + " ms" : "n/a") + "\n" +
			"Wall P95: Fast " + format(fastP95) + " ms  |  Native " + format(nativeP95) + " ms  [may be 60Hz capped]\n" +
			"Mutation: Fast " + format(fastMutation) + " ms  |  Native " + format(nativeMutation) + " ms\n" +
			"FastSystem: " + format(fastSystem) + " ms  |  DrawCalls Fast/Native: " + format(fastDraw) + "/" + format(nativeDraw) + "\n" +
			"* theoretical CPU throughput, not display refresh FPS";
		mHasLiveComparison = true;
	}

	private void logCaseSummary(Scenario scenario, BenchmarkCase benchmarkCase)
	{
		List<Result> fast = getResults(Target.Fast, scenario.mID, benchmarkCase);
		List<Result> native = getResults(Target.Native, scenario.mID, benchmarkCase);
		if (fast.Count == 0 || native.Count == 0)
		{
			return;
		}
		double fastMedian = average(fast, r => r.mWallMedian);
		double nativeMedian = average(native, r => r.mWallMedian);
		double ratio = fastMedian > 0.0 ? nativeMedian / fastMedian : 0.0;
		updateLiveComparison(scenario, benchmarkCase, fast, native);
		double fastMain = average(fast, r => r.mMainThread);
		double nativeMain = average(native, r => r.mMainThread);
		double mainRatio = isValidTiming(fastMain) && isValidTiming(nativeMain) && fastMain > 0.0 ? nativeMain / fastMain : 0.0;
		Debug.Log("[FastSprite Compare] Scenario=" + scenario.mID + " | Profile=" + scenario.mProfile +
			" | Count=" + scenario.mCount + " | Case=" + benchmarkCase +
			" | WallMedian Fast/Native=" + format(fastMedian) + "/" + format(nativeMedian) + "ms" +
			" | WallP95 Fast/Native=" + format(average(fast, r => r.mWallP95)) + "/" + format(average(native, r => r.mWallP95)) + "ms" +
			" | MainCPU Fast/Native=" + (isValidTiming(fastMain) ? format(fastMain) : "n/a") + "/" + (isValidTiming(nativeMain) ? format(nativeMain) : "n/a") + "ms" +
			" | MainCPU Native/Fast=" + (mainRatio > 0.0 ? mainRatio.ToString("F2", CultureInfo.InvariantCulture) + "x" : "n/a") +
			" | CPUFPS* Fast/Native=" + formatCPUFPS(fastMain) + "/" + formatCPUFPS(nativeMain) +
			" | 60HzBudget Fast/Native=" + formatBudget60(fastMain) + "/" + formatBudget60(nativeMain) +
			" | 60HzHeadroom Fast/Native=" + formatHeadroom60(fastMain) + "/" + formatHeadroom60(nativeMain) +
			" | RenderSubmitCPU Fast/Native=" + format(average(fast, r => r.mRenderProbeMedianMS)) + "/" + format(average(native, r => r.mRenderProbeMedianMS)) + "ms" +
			" | RenderSubmitCPU Native/Fast=" + (isValidTiming(average(fast, r => r.mRenderProbeMedianMS)) && isValidTiming(average(native, r => r.mRenderProbeMedianMS)) && average(fast, r => r.mRenderProbeMedianMS) > 0.0 ? (average(native, r => r.mRenderProbeMedianMS) / average(fast, r => r.mRenderProbeMedianMS)).ToString("F2", CultureInfo.InvariantCulture) + "x" : "n/a") +
			" | Mutation Fast/Native=" + format(average(fast, r => r.mMutationMean)) + "/" + format(average(native, r => r.mMutationMean)) + "ms" +
			" | Native/Fast=" + ratio.ToString("F2", CultureInfo.InvariantCulture) + "x" +
			" | DrawCalls Fast/Native=" + format(average(fast, r => r.mDrawCalls)) + "/" + format(average(native, r => r.mDrawCalls)) +
			" | FastBatch=" + average(fast, r => r.mFastBatchCount).ToString("F1", CultureInfo.InvariantCulture) +
			" | ECSXform=" + average(fast, r => r.mFastEasyECSBurstTransformCount).ToString("F1", CultureInfo.InvariantCulture) +
			" | ECSActiveGate=" + average(fast, r => r.mFastEasyECSRuntimeInactiveGateCount).ToString("F1", CultureInfo.InvariantCulture) +
			" | RootTrack=" + average(fast, r => r.mFastRootTransformCheckedCount).ToString("F1", CultureInfo.InvariantCulture) + "/" +
				average(fast, r => r.mFastRootTransformChangedCount).ToString("F1", CultureInfo.InvariantCulture) + "/" +
				average(fast, r => r.mFastRootChildPropagatedCount).ToString("F1", CultureInfo.InvariantCulture) + "/" +
				average(fast, r => r.mFastTransformTrackingAddCount).ToString("F1", CultureInfo.InvariantCulture) + "/" +
				average(fast, r => r.mFastTransformTrackingRemoveCount).ToString("F1", CultureInfo.InvariantCulture) + "/" +
				average(fast, r => r.mFastTransformTrackingFullRebuildCount).ToString("F1", CultureInfo.InvariantCulture) +
			" | RootGeo=" + average(fast, r => r.mFastRootMotionScannedElementCount).ToString("F1", CultureInfo.InvariantCulture) + "/" +
			average(fast, r => r.mFastRootMotionDirtyElementCount).ToString("F1", CultureInfo.InvariantCulture) +
			" | RootQuad=" + average(fast, r => r.mFastRootMotionQuadFastPathCount).ToString("F1", CultureInfo.InvariantCulture) +
			" | GPUDrv=" + average(fast, r => r.mFastGPUDrivenActive).ToString("F2", CultureInfo.InvariantCulture) + "/" +
				average(fast, r => r.mFastGPUDrivenDrawCount).ToString("F1", CultureInfo.InvariantCulture) + "/" +
				average(fast, r => r.mFastGPUDrivenInstanceCount).ToString("F1", CultureInfo.InvariantCulture) +
			" | GPUDrvMS=" + format(average(fast, r => r.mFastGPUDrivenDirtyBuildMS)) + "/" +
				format(average(fast, r => r.mFastGPUDrivenPlanBuildMS)) + "/" +
				format(average(fast, r => r.mFastGPUDrivenUploadMS)) + "/" +
				format(average(fast, r => r.mFastGPUDrivenCommandBuildMS)) + "ms" +
			" | GPUDrvKB=" + (average(fast, r => r.mFastGPUDrivenGeometryUploadBytes) / 1024.0).ToString("F1", CultureInfo.InvariantCulture) + "/" +
				(average(fast, r => r.mFastGPUDrivenInstanceUploadBytes) / 1024.0).ToString("F1", CultureInfo.InvariantCulture) + "/" +
				(average(fast, r => r.mFastGPUDrivenOrderUploadBytes) / 1024.0).ToString("F1", CultureInfo.InvariantCulture) +
			" | GPUDrvCalls=" + average(fast, r => r.mFastGPUDrivenGeometryUploadCalls).ToString("F1", CultureInfo.InvariantCulture) + "/" +
				average(fast, r => r.mFastGPUDrivenInstanceUploadCalls).ToString("F1", CultureInfo.InvariantCulture) + "/" +
				average(fast, r => r.mFastGPUDrivenOrderUploadCalls).ToString("F1", CultureInfo.InvariantCulture) +
			" | GPUDrvDirty=" + average(fast, r => r.mFastGPUDrivenDirtyRendererCount).ToString("F1", CultureInfo.InvariantCulture) +
			" | GPUHot=" + average(fast, r => r.mFastGPUDrivenHotWriteCount).ToString("F1", CultureInfo.InvariantCulture) +
			" | GPUSprite=" + average(fast, r => r.mFastGPUDrivenSpriteAssetCommitCount).ToString("F1", CultureInfo.InvariantCulture) +
			" | GPUChunkDispatch=" + average(fast, r => r.mFastGPUDrivenDirtyDensityChunkDispatchCount).ToString("F2", CultureInfo.InvariantCulture) +
			" | GPUDrvAuth=" + average(fast, r => r.mFastGPUDrivenLogicalBatchSkipCount).ToString("F1", CultureInfo.InvariantCulture) +
			" | OrderCheck=" + average(fast, r => r.mFastOrderValidationChecks).ToString("F1", CultureInfo.InvariantCulture) + "/" +
				average(fast, r => r.mFastOrderValidationFailures).ToString("F1", CultureInfo.InvariantCulture) +
			" | OrderXfer=" + average(fast, r => r.mFastSortingOrderFastTransferCount).ToString("F1", CultureInfo.InvariantCulture) +
			" | OrderGroup=" + average(fast, r => r.mFastSortingOrderTransferGroupCount).ToString("F1", CultureInfo.InvariantCulture) +
			" | SGSort=" + average(fast, r => r.mFastSortGroupUpdateMS).ToString("F4", CultureInfo.InvariantCulture) + "ms" +
			" | SGDirty=" + average(fast, r => r.mFastSortGroupDirtyCount).ToString("F1", CultureInfo.InvariantCulture) +
			" | SGRepair=" + average(fast, r => r.mFastSortGroupLocalRepairCount).ToString("F1", CultureInfo.InvariantCulture) +
			" | SGAdj=" + average(fast, r => r.mFastSortGroupAdjacentChunkMoveCount).ToString("F1", CultureInfo.InvariantCulture) +
			" | SGGlobal=" + average(fast, r => r.mFastSortGroupGlobalRelocateCount).ToString("F1", CultureInfo.InvariantCulture) +
			" | SGMoved=" + average(fast, r => r.mFastSortGroupMovedSlots).ToString("F1", CultureInfo.InvariantCulture) +
			" | SGBatch=" + average(fast, r => r.mFastSortGroupBatchRepairLayerCount).ToString("F1", CultureInfo.InvariantCulture) + "/" +
				average(fast, r => r.mFastSortGroupBatchRepairNodeCount).ToString("F1", CultureInfo.InvariantCulture) +
			" | SGBurst=" + average(fast, r => r.mFastSortGroupParallelSortNodeCount).ToString("F1", CultureInfo.InvariantCulture) + "/" +
				average(fast, r => r.mFastSortGroupParallelSortRunCount).ToString("F1", CultureInfo.InvariantCulture) + "/" +
				average(fast, r => r.mFastSortGroupParallelSortDispatchCount).ToString("F2", CultureInfo.InvariantCulture) +
			" | CompatN=" + average(fast, r => r.mFastTopologyRebuildCount).ToString("F1", CultureInfo.InvariantCulture) + "/" +
				average(fast, r => r.mFastDirtyElementCount).ToString("F1", CultureInfo.InvariantCulture) + "/" +
				average(fast, r => r.mFastUVOnlyElementCount).ToString("F1", CultureInfo.InvariantCulture) + "/" +
				average(fast, r => r.mFastUVColorOnlyElementCount).ToString("F1", CultureInfo.InvariantCulture) + "/" +
				average(fast, r => r.mFastVertexUploadCallCount).ToString("F1", CultureInfo.InvariantCulture) + "/" +
				average(fast, r => r.mFastIndexUploadCallCount).ToString("F1", CultureInfo.InvariantCulture) +
			" | FastSystem=" + format(average(fast, r => r.mFastSystemTotalMS)) + "ms" +
			" [Scan=" + format(average(fast, r => r.mFastRendererScanMS)) +
			", Membership=" + format(average(fast, r => r.mFastMembershipMS)) +
			", Topology=" + format(average(fast, r => r.mFastTopologyMS)) +
			", Geometry=" + format(average(fast, r => r.mFastGeometryBuildMS)) +
			", Upload=" + format(average(fast, r => r.mFastVertexUploadMS)) +
			", Sort=" + format(average(fast, r => r.mFastSortIndexMS)) +
			", Bounds=" + format(average(fast, r => r.mFastBoundsMS)) + "]");

		// Keep a compact hot-path line for logcat.
		Debug.Log("[FastSprite Hot] Scenario=" + scenario.mID + " | Count=" + scenario.mCount + " | Case=" + benchmarkCase +
			" | FastSystem=" + format(average(fast, r => r.mFastSystemTotalMS)) +
			" | Scan=" + format(average(fast, r => r.mFastRendererScanMS)) +
			" | Membership=" + format(average(fast, r => r.mFastMembershipMS)) +
			" | Batch=" + format(average(fast, r => r.mFastBatchUpdateMS)) +
			" | SGSort=" + format(average(fast, r => r.mFastSortGroupUpdateMS)) +
			" | GPUDrvMS=" + format(average(fast, r => r.mFastGPUDrivenDirtyBuildMS)) + "/" +
				format(average(fast, r => r.mFastGPUDrivenPlanBuildMS)) + "/" +
				format(average(fast, r => r.mFastGPUDrivenUploadMS)) + "/" +
				format(average(fast, r => r.mFastGPUDrivenCommandBuildMS)) +
			" | GPUDrvKB=" + (average(fast, r => r.mFastGPUDrivenGeometryUploadBytes) / 1024.0).ToString("F1", CultureInfo.InvariantCulture) + "/" +
				(average(fast, r => r.mFastGPUDrivenInstanceUploadBytes) / 1024.0).ToString("F1", CultureInfo.InvariantCulture) + "/" +
				(average(fast, r => r.mFastGPUDrivenOrderUploadBytes) / 1024.0).ToString("F1", CultureInfo.InvariantCulture) +
			" | GPUDrvCalls=" + average(fast, r => r.mFastGPUDrivenGeometryUploadCalls).ToString("F1", CultureInfo.InvariantCulture) + "/" +
				average(fast, r => r.mFastGPUDrivenInstanceUploadCalls).ToString("F1", CultureInfo.InvariantCulture) + "/" +
				average(fast, r => r.mFastGPUDrivenOrderUploadCalls).ToString("F1", CultureInfo.InvariantCulture) +
			" | GPUDrvDirty=" + average(fast, r => r.mFastGPUDrivenDirtyRendererCount).ToString("F1", CultureInfo.InvariantCulture) +
			" | GPUHot=" + average(fast, r => r.mFastGPUDrivenHotWriteCount).ToString("F1", CultureInfo.InvariantCulture) +
			" | GPUSprite=" + average(fast, r => r.mFastGPUDrivenSpriteAssetCommitCount).ToString("F1", CultureInfo.InvariantCulture) +
			" | GPUChunkDispatch=" + average(fast, r => r.mFastGPUDrivenDirtyDensityChunkDispatchCount).ToString("F2", CultureInfo.InvariantCulture) +
			" | OrderCheck=" + average(fast, r => r.mFastOrderValidationChecks).ToString("F1", CultureInfo.InvariantCulture) + "/" +
				average(fast, r => r.mFastOrderValidationFailures).ToString("F1", CultureInfo.InvariantCulture));
	}

	private string buildReport()
	{
		StringBuilder builder = new(131072);
		builder.AppendLine("ScenarioID,Segment,Target,Profile,Case,SortMode,Count,VariantCount,VisiblePercent,Frames,WallMeanMS,WallMedianMS,WallP95MS,WallP99MS,UncappedRenderProbeMedianMS,MutationMeanMS,DrawCalls,Batches,SetPass,Vertices,Triangles,VBUploadBytes,IBUploadBytes,GCAllocBytes,GCCollectionsGen0,CPUFrameMS,MainThreadMS,RenderThreadMS,GPUFrameMS,FastBatchCount,FastVertexCount,FastIndexCount,FastInternalVBUploadBytes,FastInternalIBUploadBytes,FastSystemTotalMS,FastRendererScanMS,FastMembershipMS,FastBatchUpdateMS,FastTopologyMS,FastElementScanMS,FastGeometryBuildMS,FastVertexUploadMS,FastSortIndexMS,FastBoundsMS,FastTransformChangedCount,FastEasyECSBurstTransformCount,FastEasyECSRuntimeInactiveGateCount,FastRootTransformCheckedCount,FastRootTransformChangedCount,FastRootChildPropagatedCount,FastRootMotionScannedElementCount,FastRootMotionDirtyElementCount,FastRootMotionQuadFastPathCount,FastTransformTrackingAddCount,FastTransformTrackingRemoveCount,FastTransformTrackingFullRebuildCount,FastSortGroupUpdateMS,FastGPUDrivenActive,FastGPUDrivenDirtyBuildMS,FastGPUDrivenPlanBuildMS,FastGPUDrivenUploadMS,FastGPUDrivenCommandBuildMS,FastGPUDrivenDrawCount,FastGPUDrivenInstanceCount,FastGPUDrivenDirtyRendererCount,FastGPUDrivenHotWriteCount,FastGPUDrivenGeometryUploadBytes,FastGPUDrivenInstanceUploadBytes,FastGPUDrivenOrderUploadBytes,FastGPUDrivenGeometryUploadCalls,FastGPUDrivenInstanceUploadCalls,FastGPUDrivenOrderUploadCalls,FastGPUDrivenDirtyDensityChunkDispatchCount,FastGPUDrivenLogicalBatchSkipCount,FastMembershipCheckCount,FastMembershipChangedCount,FastSortingOrderFastTransferCount,FastSortingOrderTransferGroupCount,FastSortGroupDirtyCount,FastSortGroupNoMoveCount,FastSortGroupLocalRepairCount,FastSortGroupAdjacentChunkMoveCount,FastSortGroupGlobalRelocateCount,FastSortGroupMovedSlots,FastTopologyRebuildCount,FastDirtyElementCount,FastUVOnlyElementCount,FastUVColorOnlyElementCount,FastVertexUploadCallCount,FastIndexUploadCallCount,FastOrderValidationChecks,FastOrderValidationFailures");
		for (int i = 0; i < mResults.Count; ++i)
		{
			Result r = mResults[i];
			builder.Append(r.mScenarioID).Append(',')
				.Append(r.mSegment).Append(',')
				.Append(r.mTarget).Append(',')
				.Append(r.mProfile).Append(',')
				.Append(r.mCase).Append(',')
				.Append(r.mSortMode).Append(',')
				.Append(r.mCount).Append(',')
				.Append(r.mVariantCount).Append(',')
				.Append(format(r.mVisibleFraction * 100.0)).Append(',')
				.Append(r.mFrames).Append(',')
				.Append(format(r.mWallMean)).Append(',')
				.Append(format(r.mWallMedian)).Append(',')
				.Append(format(r.mWallP95)).Append(',')
				.Append(format(r.mWallP99)).Append(',')
				.Append(format(r.mRenderProbeMedianMS)).Append(',')
				.Append(format(r.mMutationMean)).Append(',')
				.Append(format(r.mDrawCalls)).Append(',')
				.Append(format(r.mBatches)).Append(',')
				.Append(format(r.mSetPass)).Append(',')
				.Append(format(r.mVertices)).Append(',')
				.Append(format(r.mTriangles)).Append(',')
				.Append(format(r.mVBUpload)).Append(',')
				.Append(format(r.mIBUpload)).Append(',')
				.Append(format(r.mGCAlloc)).Append(',')
				.Append(r.mGCCollections0).Append(',')
				.Append(format(r.mCPUFrame)).Append(',')
				.Append(format(r.mMainThread)).Append(',')
				.Append(format(r.mRenderThread)).Append(',')
				.Append(format(r.mGPUFrame)).Append(',')
				.Append(r.mFastBatchCount).Append(',')
				.Append(r.mFastVertexCount).Append(',')
				.Append(r.mFastIndexCount).Append(',')
				.Append(format(r.mFastInternalVBUpload)).Append(',')
				.Append(format(r.mFastInternalIBUpload)).Append(',')
				.Append(format(r.mFastSystemTotalMS)).Append(',')
				.Append(format(r.mFastRendererScanMS)).Append(',')
				.Append(format(r.mFastMembershipMS)).Append(',')
				.Append(format(r.mFastBatchUpdateMS)).Append(',')
				.Append(format(r.mFastTopologyMS)).Append(',')
				.Append(format(r.mFastElementScanMS)).Append(',')
				.Append(format(r.mFastGeometryBuildMS)).Append(',')
				.Append(format(r.mFastVertexUploadMS)).Append(',')
				.Append(format(r.mFastSortIndexMS)).Append(',')
				.Append(format(r.mFastBoundsMS)).Append(',')
				.Append(format(r.mFastTransformChangedCount)).Append(',')
				.Append(format(r.mFastEasyECSBurstTransformCount)).Append(',')
				.Append(format(r.mFastEasyECSRuntimeInactiveGateCount)).Append(',')
				.Append(format(r.mFastRootTransformCheckedCount)).Append(',')
				.Append(format(r.mFastRootTransformChangedCount)).Append(',')
				.Append(format(r.mFastRootChildPropagatedCount)).Append(',')
				.Append(format(r.mFastRootMotionScannedElementCount)).Append(',')
				.Append(format(r.mFastRootMotionDirtyElementCount)).Append(',')
				.Append(format(r.mFastRootMotionQuadFastPathCount)).Append(',')
				.Append(format(r.mFastTransformTrackingAddCount)).Append(',')
				.Append(format(r.mFastTransformTrackingRemoveCount)).Append(',')
				.Append(format(r.mFastTransformTrackingFullRebuildCount)).Append(',')
				.Append(format(r.mFastSortGroupUpdateMS)).Append(',')
				.Append(format(r.mFastGPUDrivenActive)).Append(',')
				.Append(format(r.mFastGPUDrivenDirtyBuildMS)).Append(',')
				.Append(format(r.mFastGPUDrivenPlanBuildMS)).Append(',')
				.Append(format(r.mFastGPUDrivenUploadMS)).Append(',')
				.Append(format(r.mFastGPUDrivenCommandBuildMS)).Append(',')
				.Append(format(r.mFastGPUDrivenDrawCount)).Append(',')
				.Append(format(r.mFastGPUDrivenInstanceCount)).Append(',')
				.Append(format(r.mFastGPUDrivenDirtyRendererCount)).Append(',')
				.Append(format(r.mFastGPUDrivenHotWriteCount)).Append(',')
				.Append(format(r.mFastGPUDrivenGeometryUploadBytes)).Append(',')
				.Append(format(r.mFastGPUDrivenInstanceUploadBytes)).Append(',')
				.Append(format(r.mFastGPUDrivenOrderUploadBytes)).Append(',')
				.Append(format(r.mFastGPUDrivenGeometryUploadCalls)).Append(',')
				.Append(format(r.mFastGPUDrivenInstanceUploadCalls)).Append(',')
				.Append(format(r.mFastGPUDrivenOrderUploadCalls)).Append(',')
				.Append(format(r.mFastGPUDrivenDirtyDensityChunkDispatchCount)).Append(',')
				.Append(format(r.mFastGPUDrivenLogicalBatchSkipCount)).Append(',')
				.Append(format(r.mFastMembershipCheckCount)).Append(',')
				.Append(format(r.mFastMembershipChangedCount)).Append(',')
				.Append(format(r.mFastSortingOrderFastTransferCount)).Append(',')
				.Append(format(r.mFastSortingOrderTransferGroupCount)).Append(',')
				.Append(format(r.mFastSortGroupDirtyCount)).Append(',')
				.Append(format(r.mFastSortGroupNoMoveCount)).Append(',')
				.Append(format(r.mFastSortGroupLocalRepairCount)).Append(',')
				.Append(format(r.mFastSortGroupAdjacentChunkMoveCount)).Append(',')
				.Append(format(r.mFastSortGroupGlobalRelocateCount)).Append(',')
				.Append(format(r.mFastSortGroupMovedSlots)).Append(',')
				.Append(format(r.mFastTopologyRebuildCount)).Append(',')
				.Append(format(r.mFastDirtyElementCount)).Append(',')
				.Append(format(r.mFastUVOnlyElementCount)).Append(',')
				.Append(format(r.mFastUVColorOnlyElementCount)).Append(',')
				.Append(format(r.mFastVertexUploadCallCount)).Append(',')
				.Append(format(r.mFastIndexUploadCallCount)).Append(',')
				.Append(format(r.mFastOrderValidationChecks)).Append(',')
				.Append(format(r.mFastOrderValidationFailures))
				.AppendLine();
		}
		return builder.ToString();
	}

	private static string getGPUGroupDiagnostic()
	{
		Shader shader = Resources.Load<Shader>("FastSpriteGPUDriven");
		return (shader != null && shader.isSupported ? "Supported" : "Unsupported") +
			"/SL" + SystemInfo.graphicsShaderLevel +
			"/Compute" + (SystemInfo.supportsComputeShaders ? "1" : "0") +
			"/CPUFallback";
	}

	private string buildMetadata(List<Scenario> plan)
	{
		StringBuilder builder = new(8192);
		builder.AppendLine("FastSpriteRenderer Benchmark Release");
		builder.AppendLine("Timestamp=" + DateTime.Now.ToString("O", CultureInfo.InvariantCulture));
		builder.AppendLine("Suite=" + mSuite);
		builder.AppendLine("Unity=" + Application.unityVersion);
		builder.AppendLine("Platform=" + Application.platform);
		builder.AppendLine("IsEditor=" + Application.isEditor);
		builder.AppendLine("GraphicsAPI=" + SystemInfo.graphicsDeviceType);
		builder.AppendLine("GraphicsDevice=" + SystemInfo.graphicsDeviceName);
		builder.AppendLine("GraphicsVendor=" + SystemInfo.graphicsDeviceVendor);
		builder.AppendLine("GraphicsMemoryMB=" + SystemInfo.graphicsMemorySize);
		builder.AppendLine("CPU=" + SystemInfo.processorType);
		builder.AppendLine("CPUCount=" + SystemInfo.processorCount);
		builder.AppendLine("SystemMemoryMB=" + SystemInfo.systemMemorySize);
		builder.AppendLine("Resolution=" + Screen.width + "x" + Screen.height);
		builder.AppendLine("RenderPipeline=" + (GraphicsSettings.currentRenderPipeline != null ? GraphicsSettings.currentRenderPipeline.GetType().FullName : "BuiltIn"));
		builder.AppendLine("ConfiguredWarmupFrames=" + mWarmupFrames);
		builder.AppendLine("ConfiguredSampleFrames=" + mSampleFrames);
		builder.AppendLine("QuickWarmupFrames=" + mQuickWarmupFrames);
		builder.AppendLine("QuickSampleFrames=" + mQuickSampleFrames);
		builder.AppendLine("QuickMaxDurationSeconds=" + mQuickMaxDurationSeconds.ToString("F1", CultureInfo.InvariantCulture));
		builder.AppendLine("ExecutionMode=" + mSuite);
		builder.AppendLine("DefaultIterationPlan=LeanQuick(14 cases)+ProductionScaling(18 cases,10k/30k/50k)+StableVisualFPS(Fast/Native/Fast) in Editor+Player;50k=Mandatory;FullRegression=Manual");
		builder.AppendLine("PhaseOrder=Membership>ECSXform");
		builder.AppendLine("GPUDrivenProcedural=Release; BackendPolicy=AdaptiveMultiBackend; Requested=" + mFastBackendMode + "; Emulator=" + FastSpriteRenderSystem.isAndroidEmulatorEnvironment());
		builder.AppendLine("OrderOracle=AuthoritativeGPUOrderVsLogicalSourceOrder");
		builder.AppendLine("OrderValidationChecks=" + mOrderValidationChecks);
		builder.AppendLine("OrderValidationFailures=" + mOrderValidationFailures);
		builder.AppendLine("FirstOrderValidationError=" + (string.IsNullOrEmpty(mFirstOrderValidationError) ? "None" : mFirstOrderValidationError));
		builder.AppendLine("SortingOrderTransferAggregation=SourceBatch+TargetOrder;DestinationLookupOncePerGroup");
		builder.AppendLine("EffectiveMicroWarmupFrames=" + getEffectiveWarmupFrames(null));
		builder.AppendLine("EffectiveMicroSampleFrames=" + getEffectiveSampleFrames(null));
		Scenario metadataRealGameProbe = new() { mProfile = SceneProfile.MMO2DRealGame };
		builder.AppendLine("EffectiveRealGameWarmupFrames=" + getEffectiveWarmupFrames(metadataRealGameProbe));
		builder.AppendLine("EffectiveRealGameSampleFrames=" + getEffectiveSampleFrames(metadataRealGameProbe));
		builder.AppendLine("FiveMinuteCorePreset=" + mUseFiveMinuteCorePreset);
		builder.AppendLine("TimeBudgetEnabled=" + mEnforceTotalTimeBudget);
		builder.AppendLine("TimeBudgetSeconds=" + mMaxTotalDurationSeconds.ToString("F1", CultureInfo.InvariantCulture));
		builder.AppendLine("StoppedByTimeBudget=" + mStoppedByTimeBudget);
		builder.AppendLine("ElapsedSeconds=" + mBenchmarkElapsedSeconds.ToString("F3", CultureInfo.InvariantCulture));
		builder.AppendLine("CompletedCases=" + mCompletedCaseCount + "/" + mTotalCaseCount);
		builder.AppendLine("ABBA=" + mUseSandwichOrder);
		builder.AppendLine("LiveOverlay=" + mShowLiveOverlay);
		builder.AppendLine("DisplayFPSNote=Android emulator or host presentation may remain capped at 60Hz even with vSync disabled; primary score is MainThread median plus 60Hz headroom.");
		builder.AppendLine("CompatAnimationPatch=SameGeometrySimpleQuad->UVOnly/UVColorOnly; identical local positions/topology skip world-position, bounds and topology work even when the same frame also changes tint.");
		builder.AppendLine("RenderSubmitCPUProbe=" + mEnableUncappedRenderProbe + "; Samples=" + mUncappedRenderProbeSamples + "; Size=" + mUncappedRenderProbeSize + "; BuiltInPipelineOnly=True");
		builder.AppendLine("LiveOverlayFields=DisplayFPS(non-authoritative);CurrentRenderer;CurrentCase;ActorCount;DeterministicRandomMotion;YSortChanges;LastCaseMainThreadMedian;TheoreticalCPUFPS;60HzHeadroom;RenderSubmitCPU(diagnostic);CPUFrameMedian;WallP95;Mutation;FastSystem;DrawCalls");
		builder.AppendLine("MinRendererSwitchIntervalSeconds=" + Mathf.Max(2.0f, mMinRendererSwitchIntervalSeconds).ToString("F2", CultureInfo.InvariantCulture));
		builder.AppendLine("BlackFrameAvoidance=HoldPreviousTargetUntilSwitch;NoEmptyYieldBetweenScenarios;DeferredScenarioGC");
		builder.AppendLine("OverlayMeasurementNote=Live IMGUI overlay is intentionally present for both Fast and Native segments; absolute player draw-call counters include its shared overhead.");
		builder.AppendLine("VSyncDisabledByBenchmark=" + mDisableVSync);
		builder.AppendLine("UnlockedTargetFrameRate=" + mUnlockedTargetFrameRate);
		builder.AppendLine("FastInternalProfileEnabled=" + mCollectFastInternalProfile);
		builder.AppendLine("WallClockSource=StopwatchAcrossYield");
		builder.AppendLine("RealGamePresetEnabled=" + mUseRealGamePreset);
		builder.AppendLine("RealGameWarmupFrames=" + mRealGameWarmupFrames);
		builder.AppendLine("RealGameSampleFrames=" + mRealGameSampleFrames);
		builder.AppendLine("RealGameCharacterParts=" + mRealGameCharacterParts);
		builder.AppendLine("RealGameBuildingParts=" + mRealGameBuildingParts);
		builder.AppendLine("RealGameEffectParts=" + mRealGameEffectParts);
		builder.AppendLine("RealGameSceneChunks=" + mRealGameSceneChunkCount);
		builder.AppendLine("RealGameTextureVariants=" + mRealGameTextureVariants);
		builder.AppendLine("RealGameSpawnRootsPerFrame=" + mRealGameSpawnRootsPerFrame);
		builder.AppendLine("RealGameDynamicParts=" + mRealGameDynamicParts);
		builder.AppendLine("RealGameCameraOrthographicSize=" + mRealGameCameraOrthographicSize.ToString("F2", CultureInfo.InvariantCulture));
		builder.AppendLine("RealGameWorldSpacing=" + mRealGameWorldSpacing.ToString("F2", CultureInfo.InvariantCulture));
		builder.AppendLine("RealGameVisibilityMode=NaturalSpatialCameraCulling; VisiblePercent CSV remains 100 because objects are not teleported offscreen by a fixed ratio");
		builder.AppendLine("GroupSize=" + mGroupSize);
		builder.AppendLine("DeepHierarchyDepth=" + mDeepHierarchyDepth);
		builder.AppendLine("ScenarioCount=" + plan.Count);
		builder.AppendLine();
		for (int i = 0; i < plan.Count; ++i)
		{
			Scenario s = plan[i];
			builder.Append("Scenario ").Append(s.mID)
				.Append(": Profile=").Append(s.mProfile)
				.Append(", Count=").Append(s.mCount)
				.Append(", Variants=").Append(s.mVariantCount)
				.Append(", Visible=").Append((s.getVisibleFraction() * 100.0f).ToString("F1", CultureInfo.InvariantCulture)).Append('%')
				.Append(", Sort=").Append(s.mSortMode);
			if (isRealGameProfile(s.mProfile))
			{
				RealGameComposition c = getRealGameComposition(s.mCount);
				builder.Append(", RealSceneSprites=").Append(c.mSceneRendererCount)
					.Append(", Buildings=").Append(c.mBuildingCount).Append('x').Append(c.mBuildingParts)
					.Append(", Actors=").Append(c.mActorCount).Append('x').Append(c.mActorParts)
					.Append(", Effects=").Append(c.mEffectCount).Append('x').Append(c.mEffectParts);
			}
			builder.Append(", Cases=");
			for (int c = 0; c < s.mCases.Count; ++c)
			{
				if (c > 0)
				{
					builder.Append('|');
				}
				builder.Append(s.mCases[c]);
			}
			builder.AppendLine();
		}
		return builder.ToString();
	}

	private List<Result> getResults(Target target, int scenarioID, BenchmarkCase benchmarkCase)
	{
		List<Result> result = new();
		for (int i = 0; i < mResults.Count; ++i)
		{
			Result item = mResults[i];
			if (item.mTarget == target && item.mScenarioID == scenarioID && item.mCase == benchmarkCase)
			{
				result.Add(item);
			}
		}
		return result;
	}

	private static double average(List<Result> values, Func<Result, double> selector)
	{
		if (values.Count == 0)
		{
			return 0.0;
		}
		double total = 0.0;
		for (int i = 0; i < values.Count; ++i)
		{
			total += selector(values[i]);
		}
		return total / values.Count;
	}

	private void prepareAssets()
	{
		if (mSpriteA == null || mSpriteB == null)
		{
			createRuntimeAtlas();
		}
		if (mMaterial == null)
		{
			Shader shader = Shader.Find("Sprites/Default");
			if (shader != null)
			{
				mOwnedMaterial = new Material(shader) { name = "FastSpriteBenchmarkMaterial" };
				mMaterial = mOwnedMaterial;
			}
		}
		if (mSpriteA != null && mSpriteB != null && mSpriteA.texture != mSpriteB.texture)
		{
			Debug.LogWarning("SpriteA/SpriteB are on different textures. Same-atlas SpriteSwap cases will also become batch-migration cases. Prefer same-texture SpriteA/SpriteB.");
		}
		if (mTightSpriteA == null || mTightSpriteB == null)
		{
			createRuntimeTightSprites();
		}
		createTextureVariants();
		createMaterialVariants();
		createRealGameAnimationFrames();
	}

	private void createRealGameAnimationFrames()
	{
		if (mRealGameAnimationFrames != null && mRealGameAnimationFrames.Length > 0)
		{
			return;
		}
		const int frameCount = 8;
		const int frameSize = 64;
		Texture2D texture = new(frameSize * frameCount, frameSize, TextureFormat.RGBA32, false)
		{
			name = "FastSpriteBenchmark_RealGameFXAtlas",
			filterMode = FilterMode.Point,
			wrapMode = TextureWrapMode.Clamp,
		};
		Color32[] pixels = new Color32[texture.width * texture.height];
		for (int frame = 0; frame < frameCount; ++frame)
		{
			Color32 baseColor = new((byte)(80 + frame * 20), (byte)(210 - frame * 12), (byte)(120 + frame * 15), 255);
			for (int y = 0; y < frameSize; ++y)
			{
				for (int x = 0; x < frameSize; ++x)
				{
					float dx = x - 31.5f;
					float dy = y - 31.5f;
					float radius = 10.0f + frame * 2.5f;
					bool visible = dx * dx + dy * dy <= radius * radius;
					pixels[y * texture.width + frame * frameSize + x] = visible ? baseColor : new Color32(0, 0, 0, 0);
				}
			}
		}
		texture.SetPixels32(pixels);
		texture.Apply(false, false);
		mRealGameAnimationFrames = new Sprite[frameCount];
		for (int frame = 0; frame < frameCount; ++frame)
		{
			Sprite sprite = Sprite.Create(texture, new Rect(frame * frameSize, 0, frameSize, frameSize), new Vector2(0.5f, 0.5f), 100.0f, 0, SpriteMeshType.FullRect);
			sprite.name = "FastSpriteBenchmark_RealGameFX_" + frame;
			mRealGameAnimationFrames[frame] = sprite;
			mOwnedExtraAssets.Add(sprite);
		}
		mOwnedExtraAssets.Add(texture);
	}

	private void createTextureVariants()
	{
		mTextureVariantSprites = new Sprite[GENERATED_VARIANT_COUNT];
		mTextureVariantSprites[0] = mSpriteA;
		for (int i = 1; i < GENERATED_VARIANT_COUNT; ++i)
		{
			Texture2D texture = new(64, 64, TextureFormat.RGBA32, false)
			{
				name = "FastSpriteBenchmark_TextureVariant_" + i,
				filterMode = FilterMode.Point,
				wrapMode = TextureWrapMode.Clamp,
			};
			Color32 color = new((byte)(40 + (i * 37) % 200), (byte)(50 + (i * 67) % 190), (byte)(60 + (i * 97) % 180), 255);
			Color32[] pixels = new Color32[64 * 64];
			for (int p = 0; p < pixels.Length; ++p)
			{
				pixels[p] = color;
			}
			texture.SetPixels32(pixels);
			texture.Apply(false, false);
			Sprite sprite = Sprite.Create(texture, new Rect(0, 0, 64, 64), new Vector2(0.5f, 0.5f), 100.0f, 0, SpriteMeshType.FullRect, new Vector4(8, 8, 8, 8));
			sprite.name = "FastSpriteBenchmark_TextureVariantSprite_" + i;
			mOwnedVariantTextures.Add(texture);
			mOwnedVariantSprites.Add(sprite);
			mTextureVariantSprites[i] = sprite;
		}
	}

	private void createMaterialVariants()
	{
		mMaterialVariants = new Material[GENERATED_VARIANT_COUNT];
		mMaterialVariants[0] = mMaterial;
		for (int i = 1; i < GENERATED_VARIANT_COUNT; ++i)
		{
			Material material = mMaterial != null ? new Material(mMaterial) : null;
			if (material != null)
			{
				material.name = "FastSpriteBenchmark_MaterialVariant_" + i;
				mOwnedVariantMaterials.Add(material);
			}
			mMaterialVariants[i] = material;
		}
	}

	private void createRuntimeAtlas()
	{
		const int width = 128;
		const int height = 64;
		mOwnedTexture = new Texture2D(width, height, TextureFormat.RGBA32, false)
		{
			name = "FastSpriteBenchmarkAtlas",
			filterMode = FilterMode.Point,
			wrapMode = TextureWrapMode.Clamp,
		};
		Color32[] pixels = new Color32[width * height];
		for (int y = 0; y < height; ++y)
		{
			for (int x = 0; x < width; ++x)
			{
				bool right = x >= 64;
				pixels[y * width + x] = right ? new Color32(255, 170, 70, 255) : new Color32(70, 180, 255, 255);
			}
		}
		mOwnedTexture.SetPixels32(pixels);
		mOwnedTexture.Apply(false, false);
		Vector4 border = new(8.0f, 8.0f, 8.0f, 8.0f);
		mOwnedSpriteA = Sprite.Create(mOwnedTexture, new Rect(0, 0, 64, 64), new Vector2(0.5f, 0.5f), 100.0f, 0, SpriteMeshType.FullRect, border);
		mOwnedSpriteB = Sprite.Create(mOwnedTexture, new Rect(64, 0, 64, 64), new Vector2(0.5f, 0.5f), 100.0f, 0, SpriteMeshType.FullRect, border);
		mOwnedSpriteA.name = "FastSpriteBenchmarkA";
		mOwnedSpriteB.name = "FastSpriteBenchmarkB";
		mSpriteA = mOwnedSpriteA;
		mSpriteB = mOwnedSpriteB;
	}

	private void createRuntimeTightSprites()
	{
		mOwnedTightTexture = new Texture2D(128, 64, TextureFormat.RGBA32, false)
		{
			name = "FastSpriteBenchmarkTightAtlas",
			filterMode = FilterMode.Point,
			wrapMode = TextureWrapMode.Clamp,
		};
		Color32[] pixels = new Color32[128 * 64];
		for (int y = 0; y < 64; ++y)
		{
			for (int x = 0; x < 128; ++x)
			{
				int localX = x % 64;
				float dx = localX - 31.5f;
				float dy = y - 31.5f;
				bool inside = dx * dx + dy * dy < 31.0f * 31.0f;
				pixels[y * 128 + x] = inside ? (x < 64 ? new Color32(120, 255, 150, 255) : new Color32(255, 120, 180, 255)) : new Color32(0, 0, 0, 0);
			}
		}
		mOwnedTightTexture.SetPixels32(pixels);
		mOwnedTightTexture.Apply(false, false);
		mOwnedTightSpriteA = Sprite.Create(mOwnedTightTexture, new Rect(0, 0, 64, 64), new Vector2(0.5f, 0.5f), 100.0f, 0, SpriteMeshType.FullRect);
		mOwnedTightSpriteB = Sprite.Create(mOwnedTightTexture, new Rect(64, 0, 64, 64), new Vector2(0.5f, 0.5f), 100.0f, 0, SpriteMeshType.FullRect);
		// OverrideGeometry expects Sprite.rect-space pixel coordinates, not local/world units.
		// Keep every point strictly inside the 64x64 rect because Unity 6 rejects vertices
		// that land on/outside the upper edge on some versions/backends.
		Vector2[] vertices =
		{
			new(1.0f, 32.0f), new(9.0f, 55.0f), new(32.0f, 63.0f), new(55.0f, 55.0f),
			new(63.0f, 32.0f), new(55.0f, 9.0f), new(32.0f, 1.0f), new(9.0f, 9.0f),
		};
		ushort[] triangles =
		{
			0, 1, 7, 1, 2, 7, 2, 6, 7, 2, 3, 6, 3, 5, 6, 3, 4, 5,
		};
		mOwnedTightSpriteA.OverrideGeometry(vertices, triangles);
		mOwnedTightSpriteB.OverrideGeometry(vertices, triangles);
		mOwnedTightSpriteA.name = "FastSpriteBenchmarkTightA";
		mOwnedTightSpriteB.name = "FastSpriteBenchmarkTightB";
		mTightSpriteA = mOwnedTightSpriteA;
		mTightSpriteB = mOwnedTightSpriteB;
	}

	private Material getBenchmarkMaterial()
	{
		return mMaterial;
	}

	private Camera getCamera()
	{
		if (mCamera != null)
		{
			return mCamera;
		}
		mCamera = Camera.main;
		return mCamera;
	}

	private void fitCameraToGrid(int count)
	{
		Camera camera = getCamera();
		if (camera == null || !camera.orthographic)
		{
			return;
		}
		int safeCount = Mathf.Max(1, count);
		int columns = Mathf.Max(1, Mathf.Min(mColumns, safeCount));
		int rows = Mathf.CeilToInt(safeCount / (float)columns);
		float width = Mathf.Max(columns - 1, 1) * mSpacing + 2.0f;
		float height = Mathf.Max(rows - 1, 1) * mSpacing + 2.0f;
		float aspect = Mathf.Max(camera.aspect, 0.1f);
		camera.orthographicSize = Mathf.Max(height * 0.5f, width * 0.5f / aspect);
		camera.transform.position = new Vector3((columns - 1) * mSpacing * 0.5f, -(rows - 1) * mSpacing * 0.5f, -10.0f);
		camera.transform.rotation = Quaternion.identity;
	}

	private Vector3 gridPosition(int index, int count)
	{
		int safeCount = Mathf.Max(1, count);
		int columns = Mathf.Max(1, Mathf.Min(mColumns, safeCount));
		return new Vector3((index % columns) * mSpacing, -(index / columns) * mSpacing, 0.0f);
	}

	private static int sparseIndex(int i, int total, int changed)
	{
		if (total <= 0)
		{
			return 0;
		}
		if (changed >= total)
		{
			return i;
		}
		int step = Mathf.Max(total / changed, 1);
		return Mathf.Min(i * step, total - 1);
	}

	private void startRecorders()
	{
		stopRecorders();
		mDrawCalls = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count");
		mBatches = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Total Batches Count");
		mSetPass = ProfilerRecorder.StartNew(ProfilerCategory.Render, "SetPass Calls Count");
		mVertices = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Vertices Count");
		mTriangles = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count");
		mVBUpload = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Vertex Buffer Upload In Frame Bytes");
		mIBUpload = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Index Buffer Upload In Frame Bytes");
		mGCAlloc = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");
		mRecordersStarted = true;
		mFrameTimingEnabled = FrameTimingManager.IsFeatureEnabled();
	}

	private void stopRecorders()
	{
		if (!mRecordersStarted)
		{
			return;
		}
		mDrawCalls.Dispose();
		mBatches.Dispose();
		mSetPass.Dispose();
		mVertices.Dispose();
		mTriangles.Dispose();
		mVBUpload.Dispose();
		mIBUpload.Dispose();
		mGCAlloc.Dispose();
		mRecordersStarted = false;
	}

	private void disposePairScene(PairScene scene)
	{
		if (scene == null)
		{
			return;
		}
		if (scene.mNativeRoot != null)
		{
			Destroy(scene.mNativeRoot);
		}
		if (scene.mFastRoot != null)
		{
			Destroy(scene.mFastRoot);
		}
		if (scene.mFastSystem != null)
		{
			Destroy(scene.mFastSystem.gameObject);
		}
	}

	private void disposeOwnedAssets()
	{
		for (int i = 0; i < mOwnedVariantSprites.Count; ++i)
		{
			if (mOwnedVariantSprites[i] != null)
			{
				Destroy(mOwnedVariantSprites[i]);
			}
		}
		for (int i = 0; i < mOwnedVariantTextures.Count; ++i)
		{
			if (mOwnedVariantTextures[i] != null)
			{
				Destroy(mOwnedVariantTextures[i]);
			}
		}
		for (int i = 0; i < mOwnedVariantMaterials.Count; ++i)
		{
			if (mOwnedVariantMaterials[i] != null)
			{
				Destroy(mOwnedVariantMaterials[i]);
			}
		}
		for (int i = 0; i < mOwnedExtraAssets.Count; ++i)
		{
			if (mOwnedExtraAssets[i] != null)
			{
				Destroy(mOwnedExtraAssets[i]);
			}
		}
		mOwnedVariantSprites.Clear();
		mOwnedVariantTextures.Clear();
		mOwnedVariantMaterials.Clear();
		mOwnedExtraAssets.Clear();

		if (mOwnedTightSpriteA != null)
		{
			Destroy(mOwnedTightSpriteA);
		}
		if (mOwnedTightSpriteB != null)
		{
			Destroy(mOwnedTightSpriteB);
		}
		if (mOwnedTightTexture != null)
		{
			Destroy(mOwnedTightTexture);
		}
		if (mOwnedSpriteA != null)
		{
			Destroy(mOwnedSpriteA);
		}
		if (mOwnedSpriteB != null)
		{
			Destroy(mOwnedSpriteB);
		}
		if (mOwnedTexture != null)
		{
			Destroy(mOwnedTexture);
		}
		if (mOwnedMaterial != null)
		{
			Destroy(mOwnedMaterial);
		}

		if (mSpriteA == mOwnedSpriteA)
		{
			mSpriteA = null;
		}
		if (mSpriteB == mOwnedSpriteB)
		{
			mSpriteB = null;
		}
		if (mTightSpriteA == mOwnedTightSpriteA)
		{
			mTightSpriteA = null;
		}
		if (mTightSpriteB == mOwnedTightSpriteB)
		{
			mTightSpriteB = null;
		}
		if (mMaterial == mOwnedMaterial)
		{
			mMaterial = null;
		}
		mOwnedSpriteA = null;
		mOwnedSpriteB = null;
		mOwnedTexture = null;
		mOwnedMaterial = null;
		mOwnedTightSpriteA = null;
		mOwnedTightSpriteB = null;
		mOwnedTightTexture = null;
		mTextureVariantSprites = null;
		mMaterialVariants = null;
		mRealGameAnimationFrames = null;
	}

	private static double elapsedMS(long start)
	{
		return (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
	}

	private static double percentilePrefix(double[] values, int count, double p)
	{
		if (values == null || count <= 0)
		{
			return -1.0;
		}
		count = Mathf.Min(count, values.Length);
		Array.Sort(values, 0, count);
		int index = Mathf.Clamp(Mathf.CeilToInt((float)(count * p)) - 1, 0, count - 1);
		return values[index];
	}

	private static double percentileSorted(double[] sorted, double p)
	{
		if (sorted == null || sorted.Length == 0)
		{
			return 0.0;
		}
		int index = Mathf.Clamp(Mathf.CeilToInt((float)(sorted.Length * p)) - 1, 0, sorted.Length - 1);
		return sorted[index];
	}

	private static string format(double value)
	{
		return value.ToString("F4", CultureInfo.InvariantCulture);
	}
}
