using System;
using System.Collections;
using System.Diagnostics;
using System.Text;
using TMPro;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.UI;
using Debug = UnityEngine.Debug;

// FastUI vs UGUI真实背包场景对比Benchmark V1。
// 该脚本故意放在FastUI.asmdef之外，避免为了Benchmark让FastUI生产程序集反向依赖UGUI。
// CPU V1：业务Mutation + FastCanvas CPU / Canvas.ForceUpdateCanvases CPU。
// Render V2：CPU V1结束后隔离FastGUI/UGUI，使用ProfilerRecorder统计DrawCall/Batch/SetPass/Triangles/Vertices/VB/IB Upload；
// 正式构建自动启用Frame Timing Stats，并对GPU Frame Time执行Prime + A/B稳定性验证。
// Render Diagnosis：所有正式采样结束后一次性读取FastGUI/UGUI现有Mesh与Batch结构，不进入任何Benchmark采样区间。
[DefaultExecutionOrder(1000)]
public class FastUIUGUIInventoryBenchmark : MonoBehaviour
{
	public enum InventoryCase
	{
		SingleItemRefresh,
		VisiblePageRefresh,
		FullInventoryRebind,
		QuantityTextRefresh,
		IconTextureRefresh,
		ContentScroll,
		SelectionDetailRefresh,
		FilterToggle,
		WindowSetActive,
		MixedUse,
	}
	protected enum BenchmarkTarget
	{
		FastUI,
		UGUI,
	}
	protected enum BenchmarkPhase
	{
		Waiting,
		Warmup,
		Sampling,
		Complete,
	}
	protected class FastItemView
	{
		public RectTransform mRoot;
		public FastUIVisibility mVisibility;
		public FastRawImage mBackground;
		public FastRawImage mIcon;
		public FastRawImage mQualityFrame;
		public FastRawImage mBindIcon;
		public FastRawImage mLockIcon;
		public FastRawImage mSelected;
		public FastText mCountText;
		public FastText mLevelText;
	}
	protected class UGUIItemView
	{
		public RectTransform mRoot;
		public RawImage mBackground;
		public RawImage mIcon;
		public RawImage mQualityFrame;
		public RawImage mBindIcon;
		public RawImage mLockIcon;
		public RawImage mSelected;
		public TextMeshProUGUI mCountText;
		public TextMeshProUGUI mLevelText;
	}
	protected struct SegmentResult
	{
		public int mFrames;
		public double mMutationMS;
		public double mFrameworkMS;
		public double mFastBatchCount;
		public double mFastRebuiltVertices;
		public double mFastPositionDeltaElements;
		public double mFastPositionDeltaVertices;
		public double mFastClipRoots;
		public double mFastStencilReaders;
		public double mFastSOABuildMS;
		public double mFastSOABuildCount;
		public double mFastSOALaneRefreshMS;
		public double mFastSOALaneRefreshCount;
		public double mFastSOADirtyLaneCount;
		public double getMutationAverage() { return mFrames > 0 ? mMutationMS / mFrames : 0.0; }
		public double getFrameworkAverage() { return mFrames > 0 ? mFrameworkMS / mFrames : 0.0; }
		public double getScopedAverage() { return getMutationAverage() + getFrameworkAverage(); }
		public double getFastBatchAverage() { return mFrames > 0 ? mFastBatchCount / mFrames : 0.0; }
		public double getFastRebuiltVertexAverage() { return mFrames > 0 ? mFastRebuiltVertices / mFrames : 0.0; }
		public double getFastPositionDeltaElementAverage() { return mFrames > 0 ? mFastPositionDeltaElements / mFrames : 0.0; }
		public double getFastPositionDeltaVertexAverage() { return mFrames > 0 ? mFastPositionDeltaVertices / mFrames : 0.0; }
		public double getFastClipRootAverage() { return mFrames > 0 ? mFastClipRoots / mFrames : 0.0; }
		public double getFastStencilReaderAverage() { return mFrames > 0 ? mFastStencilReaders / mFrames : 0.0; }
		public double getFastSOABuildAverage() { return mFrames > 0 ? mFastSOABuildMS / mFrames : 0.0; }
		public double getFastSOABuildCountAverage() { return mFrames > 0 ? mFastSOABuildCount / mFrames : 0.0; }
		public double getFastSOALaneRefreshAverage() { return mFrames > 0 ? mFastSOALaneRefreshMS / mFrames : 0.0; }
		public double getFastSOALaneRefreshCountAverage() { return mFrames > 0 ? mFastSOALaneRefreshCount / mFrames : 0.0; }
		public double getFastSOADirtyLaneAverage() { return mFrames > 0 ? mFastSOADirtyLaneCount / mFrames : 0.0; }
	}
	protected struct RenderSampleResult
	{
		public int mFrames;
		public double mDrawCalls;
		public double mBatches;
		public double mSetPassCalls;
		public double mTriangles;
		public double mVertices;
		public double mVertexUploadBytes;
		public double mIndexUploadBytes;
		public double mGPUFrameMS;
		public int mGPUTimingFrames;
		public double getDrawCallsAverage() { return mFrames > 0 ? mDrawCalls / mFrames : 0.0; }
		public double getBatchesAverage() { return mFrames > 0 ? mBatches / mFrames : 0.0; }
		public double getSetPassAverage() { return mFrames > 0 ? mSetPassCalls / mFrames : 0.0; }
		public double getTrianglesAverage() { return mFrames > 0 ? mTriangles / mFrames : 0.0; }
		public double getVerticesAverage() { return mFrames > 0 ? mVertices / mFrames : 0.0; }
		public double getVertexUploadBytesAverage() { return mFrames > 0 ? mVertexUploadBytes / mFrames : 0.0; }
		public double getIndexUploadBytesAverage() { return mFrames > 0 ? mIndexUploadBytes / mFrames : 0.0; }
		public double getGPUFrameAverage() { return mGPUTimingFrames > 0 ? mGPUFrameMS / mGPUTimingFrames : -1.0; }
	}
	protected struct ComparisonResult
	{
		public double mFastScopedMS;
		public double mUGUIScopedMS;
		public double mFastSpread;
		public double mUGUISpread;
		public bool mStable;
	}
	protected static readonly InventoryCase[] TEST_CASES =
	{
		InventoryCase.SingleItemRefresh,
		InventoryCase.VisiblePageRefresh,
		InventoryCase.FullInventoryRebind,
		InventoryCase.QuantityTextRefresh,
		InventoryCase.IconTextureRefresh,
		InventoryCase.ContentScroll,
		InventoryCase.SelectionDetailRefresh,
		InventoryCase.FilterToggle,
		InventoryCase.WindowSetActive,
		InventoryCase.MixedUse,
	};
	protected static readonly BenchmarkTarget[] SANDWICH_ORDER =
	{
		BenchmarkTarget.FastUI,
		BenchmarkTarget.UGUI,
		BenchmarkTarget.UGUI,
		BenchmarkTarget.FastUI,
	};
	protected static readonly double TICK_TO_MS = 1000.0 / Stopwatch.Frequency;
	public Texture mTextureA;
	public Texture mTextureB;
	public Material mImageMaterial;
	public TMP_FontAsset mFont;
	public int mItemCount = 300;
	public int mColumnCount = 10;
	public int mVisibleRefreshCount = 60;
	public int mBatchRefreshCount = 100;
	public Vector2 mItemSize = new(72.0f, 72.0f);
	public Vector2 mItemInterval = new(76.0f, 76.0f);
	public Vector2 mViewportSize = new(800.0f, 900.0f);
	public Vector2 mWindowSize = new(1180.0f, 1080.0f);
	public float mScrollStep = 13.0f;
	public float mStartDelay = 1.0f;
	public float mWarmupTime = 0.25f;
	public float mSampleTime = 0.75f;
	public bool mAutoBenchmark = true;
	public bool mFastEnableSOA = true;
	public bool mFastEnableSuggestedSOA = true;
	public bool mRunNestedSOAValidation = true;
	public bool mRunRenderValidation = true;
	public bool mRunRenderDiagnosis = true;
	public int mRenderWarmupFrames = 30;
	public int mRenderSampleFrames = 120;
	public int mGPUPrimeFrames = 8;
	public string mCppCompilerConfigurationTag = "Master";
	protected GameObject mFastRoot;
	protected FastCanvas mFastCanvas;
	protected RectTransform mFastContent;
	protected FastSOARenderGroup mFastSOAGroup;
	protected FastSOARenderGroup mFastCurrencySOAGroup;
	protected FastSOARenderGroup mFastTabsSOAGroup;
	protected FastClipRect mFastViewportClip;
	protected GameObject mNestedSOAValidationRoot;
	protected FastCanvas mNestedSOAValidationCanvas;
	protected FastSOARenderGroup mNestedSOAValidationOuterGroup;
	protected FastSOARenderGroup[] mNestedSOAValidationInnerGroups;
	protected FastRawImage[] mNestedSOAValidationA;
	protected FastRawImage[] mNestedSOAValidationB;
	protected FastRawImage[] mNestedSOAValidationC;
	protected bool mNestedSOAValidationComplete;
	protected bool mNestedSOAValidationValid = true;
	protected FastItemView[] mFastItems;
	protected FastRawImage mFastDetailIcon;
	protected FastText mFastDetailName;
	protected FastText mFastDetailDescription;
	protected GameObject mUGUIRoot;
	protected Canvas mUGUICanvas;
	protected RectTransform mUGUIContent;
	protected UGUIItemView[] mUGUIItems;
	protected RawImage mUGUIDetailIcon;
	protected TextMeshProUGUI mUGUIDetailName;
	protected TextMeshProUGUI mUGUIDetailDescription;
	protected string[] mNumberStrings;
	protected string[] mItemNames;
	protected string[] mItemDescriptions;
	protected BenchmarkPhase mPhase = BenchmarkPhase.Waiting;
	protected int mCaseIndex = -1;
	protected int mSegmentIndex;
	protected int mMutationStep;
	protected int mFastSelectedIndex = -1;
	protected int mUGUISelectedIndex = -1;
	protected float mReadyTime;
	protected float mPhaseStartTime;
	protected double mLastMutationMS;
	protected double mLastUGUIForceMS;
	protected SegmentResult mCurrentSegment;
	protected SegmentResult[] mSegmentResults = new SegmentResult[4];
	protected ComparisonResult[] mComparisonResults;
	protected int mFastRectCount;
	protected int mFastRenderElementCount;
	protected int mFastTextCount;
	protected int mFastHierarchyDepth;
	protected int mUGUIRectCount;
	protected int mUGUIGraphicCount;
	protected int mUGUIRawImageCount;
	protected int mUGUITextCount;
	protected int mUGUICanvasRendererCount;
	protected int mUGUIHierarchyDepth;
	protected ProfilerRecorder mDrawCallsRecorder;
	protected ProfilerRecorder mBatchesRecorder;
	protected ProfilerRecorder mSetPassRecorder;
	protected ProfilerRecorder mTrianglesRecorder;
	protected ProfilerRecorder mVerticesRecorder;
	protected ProfilerRecorder mVertexUploadBytesRecorder;
	protected ProfilerRecorder mIndexUploadBytesRecorder;
	protected bool mRenderRecordersStarted;
	protected readonly FrameTiming[] mFrameTimings = new FrameTiming[1];
	protected bool mFrameTimingEnabled;
	protected void Start()
	{
		QualitySettings.vSyncCount = 0;
		Application.targetFrameRate = -1;
		mItemCount = Mathf.Clamp(mItemCount, 1, 2000);
		mColumnCount = Mathf.Clamp(mColumnCount, 1, mItemCount);
		mVisibleRefreshCount = Mathf.Clamp(mVisibleRefreshCount, 1, mItemCount);
		mBatchRefreshCount = Mathf.Clamp(mBatchRefreshCount, 1, mItemCount);
		if (mTextureA == null || mFont == null)
		{
			Debug.LogError("[FastUI vs UGUI Inventory V1] 必须设置TextureA和TMP_FontAsset.");
			mAutoBenchmark = false;
			return;
		}
		if (TMP_Settings.instance == null)
		{
			Debug.LogError("[FastUI vs UGUI Inventory V1] TMP Settings不存在，Benchmark终止。请先导入TextMesh Pro Essential Resources.");
			mAutoBenchmark = false;
			return;
		}
		if (mTextureB == null)
		{
			mTextureB = mTextureA;
		}
		prepareStrings();
		mFastItems = new FastItemView[mItemCount];
		mUGUIItems = new UGUIItemView[mItemCount];
		mComparisonResults = new ComparisonResult[TEST_CASES.Length];
		createFastInventory();
		createUGUIInventory();
		if (mRunNestedSOAValidation)
		{
			createNestedSOAValidation();
		}
		else
		{
			mNestedSOAValidationComplete = true;
		}
		collectHierarchyStats();
		resetBothToBaseline();
		Canvas.ForceUpdateCanvases();
		logEnvironment();
		if (!validateFastClipStencil() || !validateBenchmarkEnvironment())
		{
			mAutoBenchmark = false;
			return;
		}
		mReadyTime = Time.realtimeSinceStartup + Mathf.Max(mStartDelay, 0.0f);
	}
	protected void Update()
	{
		mLastMutationMS = 0.0;
		mLastUGUIForceMS = 0.0;
		if (!mAutoBenchmark || mPhase == BenchmarkPhase.Waiting || mPhase == BenchmarkPhase.Complete || mCaseIndex < 0)
		{
			return;
		}
		BenchmarkTarget target = SANDWICH_ORDER[mSegmentIndex];
		long mutationStart = Stopwatch.GetTimestamp();
		executeMutation(TEST_CASES[mCaseIndex], target);
		mLastMutationMS = (Stopwatch.GetTimestamp() - mutationStart) * TICK_TO_MS;
		if (target == BenchmarkTarget.UGUI)
		{
			long forceStart = Stopwatch.GetTimestamp();
			Canvas.ForceUpdateCanvases();
			mLastUGUIForceMS = (Stopwatch.GetTimestamp() - forceStart) * TICK_TO_MS;
		}
		++mMutationStep;
	}
	protected void LateUpdate()
	{
		if (!mAutoBenchmark || mPhase == BenchmarkPhase.Complete)
		{
			return;
		}
		float now = Time.realtimeSinceStartup;
		if (mPhase == BenchmarkPhase.Waiting)
		{
			if (!mNestedSOAValidationComplete)
			{
				if (!tryCompleteNestedSOAValidation())
				{
					return;
				}
				if (!mNestedSOAValidationValid)
				{
					mAutoBenchmark = false;
					return;
				}
			}
			if (now < mReadyTime || mFastCanvas == null || mFastCanvas.getRenderElementCount() <= 0 || mFastCanvas.getBatchCount() <= 0)
			{
				return;
			}
			if (!validateFastSOA() || !validateFastSuggestedSOABatchResult() || !validateFastClipStencilRenderOrder())
			{
				mAutoBenchmark = false;
				return;
			}
			beginCase(0);
			return;
		}
		if (mPhase == BenchmarkPhase.Warmup)
		{
			if (now - mPhaseStartTime >= Mathf.Max(mWarmupTime, 0.0f))
			{
				beginSampling();
			}
			return;
		}
		accumulateSampleFrame(SANDWICH_ORDER[mSegmentIndex]);
		if (now - mPhaseStartTime < Mathf.Max(mSampleTime, 0.1f))
		{
			return;
		}
		finishSegment();
	}
	public void restartBenchmark()
	{
		if (!Application.isPlaying || mFastItems == null || mUGUIItems == null)
		{
			return;
		}
		mAutoBenchmark = true;
		mPhase = BenchmarkPhase.Waiting;
		mCaseIndex = -1;
		mSegmentIndex = 0;
		mReadyTime = Time.realtimeSinceStartup + Mathf.Max(mStartDelay, 0.0f);
		resetBothToBaseline();
		Canvas.ForceUpdateCanvases();
		Debug.Log("[FastUI vs UGUI Inventory V1] 重新开始Benchmark.");
	}
	protected void beginCase(int caseIndex)
	{
		mCaseIndex = caseIndex;
		mSegmentIndex = 0;
		for (int i = 0; i < mSegmentResults.Length; ++i)
		{
			mSegmentResults[i] = default;
		}
		beginSegment();
	}
	protected void beginSegment()
	{
		resetBothToBaseline();
		Canvas.ForceUpdateCanvases();
		mMutationStep = 0;
		mCurrentSegment = default;
		mPhase = BenchmarkPhase.Warmup;
		mPhaseStartTime = Time.realtimeSinceStartup;
		Debug.Log("[FastUI vs UGUI Inventory V1] 开始:" + getCaseName(TEST_CASES[mCaseIndex]) + " | Segment:" +
			(mSegmentIndex + 1) + "/4 | Target:" + SANDWICH_ORDER[mSegmentIndex] + " | Warmup:" + mWarmupTime.ToString("F2") + "s");
	}
	protected void beginSampling()
	{
		mCurrentSegment = default;
		mMutationStep = 0;
		mPhase = BenchmarkPhase.Sampling;
		mPhaseStartTime = Time.realtimeSinceStartup;
	}
	protected void accumulateSampleFrame(BenchmarkTarget target)
	{
		++mCurrentSegment.mFrames;
		mCurrentSegment.mMutationMS += mLastMutationMS;
		if (target == BenchmarkTarget.UGUI)
		{
			mCurrentSegment.mFrameworkMS += mLastUGUIForceMS;
			return;
		}
		if (mFastRoot == null || !mFastRoot.activeInHierarchy || mFastCanvas == null)
		{
			return;
		}
		FastUIFrameStats stats = mFastCanvas.getLastFrameStats();
		if (stats.mFrame != Time.frameCount)
		{
			return;
		}
		mCurrentSegment.mFrameworkMS += stats.mCPUTimeMS;
		mCurrentSegment.mFastBatchCount += stats.mBatchCount;
		mCurrentSegment.mFastRebuiltVertices += stats.mRebuiltVertexCount;
		mCurrentSegment.mFastPositionDeltaElements += stats.mPositionFastPathElementCount;
		mCurrentSegment.mFastPositionDeltaVertices += stats.mPositionFastPathVertexCount;
		mCurrentSegment.mFastClipRoots += stats.mClipRootCount;
		mCurrentSegment.mFastStencilReaders += stats.mClippedElementCount;
		mCurrentSegment.mFastSOABuildMS += stats.mSOABuildCPUTimeMS;
		mCurrentSegment.mFastSOABuildCount += stats.mSOABuildCount;
		mCurrentSegment.mFastSOALaneRefreshMS += stats.mSOALaneRefreshCPUTimeMS;
		mCurrentSegment.mFastSOALaneRefreshCount += stats.mSOALaneRefreshCount;
		mCurrentSegment.mFastSOADirtyLaneCount += stats.mSOADirtyLaneCount;
	}
	protected void finishSegment()
	{
		mSegmentResults[mSegmentIndex] = mCurrentSegment;
		++mSegmentIndex;
		if (mSegmentIndex < SANDWICH_ORDER.Length)
		{
			beginSegment();
			return;
		}
		reportCurrentCase();
		int nextCase = mCaseIndex + 1;
		if (nextCase < TEST_CASES.Length)
		{
			beginCase(nextCase);
			return;
		}
		finishAll();
	}
	protected void reportCurrentCase()
	{
		SegmentResult fastA = mSegmentResults[0];
		SegmentResult uguiA = mSegmentResults[1];
		SegmentResult uguiB = mSegmentResults[2];
		SegmentResult fastB = mSegmentResults[3];
		double fastMutation = average(fastA.getMutationAverage(), fastB.getMutationAverage());
		double fastFramework = average(fastA.getFrameworkAverage(), fastB.getFrameworkAverage());
		double fastScoped = fastMutation + fastFramework;
		double uguiMutation = average(uguiA.getMutationAverage(), uguiB.getMutationAverage());
		double uguiFramework = average(uguiA.getFrameworkAverage(), uguiB.getFrameworkAverage());
		double uguiScoped = uguiMutation + uguiFramework;
		double fastSpread = getSpreadPercent(fastA.getScopedAverage(), fastB.getScopedAverage());
		double uguiSpread = getSpreadPercent(uguiA.getScopedAverage(), uguiB.getScopedAverage());
		bool stable = fastSpread <= 20.0 && uguiSpread <= 20.0;
		double ratio = fastScoped > 0.000001 ? uguiScoped / fastScoped : 0.0;
		double fastBatch = average(fastA.getFastBatchAverage(), fastB.getFastBatchAverage());
		double fastVerts = average(fastA.getFastRebuiltVertexAverage(), fastB.getFastRebuiltVertexAverage());
		double fastPositionElements = average(fastA.getFastPositionDeltaElementAverage(), fastB.getFastPositionDeltaElementAverage());
		double fastPositionVertices = average(fastA.getFastPositionDeltaVertexAverage(), fastB.getFastPositionDeltaVertexAverage());
		double fastClipRoots = average(fastA.getFastClipRootAverage(), fastB.getFastClipRootAverage());
		double fastStencilReaders = average(fastA.getFastStencilReaderAverage(), fastB.getFastStencilReaderAverage());
		double fastSOABuildMS = average(fastA.getFastSOABuildAverage(), fastB.getFastSOABuildAverage());
		double fastSOABuildCount = average(fastA.getFastSOABuildCountAverage(), fastB.getFastSOABuildCountAverage());
		double fastSOALaneRefreshMS = average(fastA.getFastSOALaneRefreshAverage(), fastB.getFastSOALaneRefreshAverage());
		double fastSOALaneRefreshCount = average(fastA.getFastSOALaneRefreshCountAverage(), fastB.getFastSOALaneRefreshCountAverage());
		double fastSOADirtyLaneCount = average(fastA.getFastSOADirtyLaneAverage(), fastB.getFastSOADirtyLaneAverage());
		mComparisonResults[mCaseIndex] = new ComparisonResult
		{
			mFastScopedMS = fastScoped,
			mUGUIScopedMS = uguiScoped,
			mFastSpread = fastSpread,
			mUGUISpread = uguiSpread,
			mStable = stable,
		};
		Debug.Log("[FastUI vs UGUI Inventory V1] " + getCaseName(TEST_CASES[mCaseIndex]) +
			" | FastUI:" + fastScoped.ToString("F4") + " ms(Mutation:" + fastMutation.ToString("F4") + "/Canvas:" + fastFramework.ToString("F4") + ")" +
			" | UGUI:" + uguiScoped.ToString("F4") + " ms(Mutation:" + uguiMutation.ToString("F4") + "/ForceUpdate:" + uguiFramework.ToString("F4") + ")" +
			" | UGUI/FastUI:" + ratio.ToString("F2") + "x" +
			" | Spread F/U:" + fastSpread.ToString("F1") + "%/" + uguiSpread.ToString("F1") + "%" +
			" | Stable:" + stable +
			" | FastBatch:" + fastBatch.ToString("F1") + " | FastRebuildVerts:" + fastVerts.ToString("F1") +
			" | FastPosDelta:E" + fastPositionElements.ToString("F1") + "/V" + fastPositionVertices.ToString("F1") +
			" | SOA:Build" + fastSOABuildCount.ToString("F2") + "/CPU" + fastSOABuildMS.ToString("F4") + "ms" +
			" Lane" + fastSOALaneRefreshCount.ToString("F2") + "/Dirty" + fastSOADirtyLaneCount.ToString("F2") + "/CPU" + fastSOALaneRefreshMS.ToString("F4") + "ms" +
			" | Stencil:R" + fastClipRoots.ToString("F1") + "/Reader" + fastStencilReaders.ToString("F1"));
	}
	protected void finishAll()
	{
		mPhase = BenchmarkPhase.Complete;
		resetBothToBaseline();
		Canvas.ForceUpdateCanvases();
		int stableCount = 0;
		int fastClearlyLower = 0;
		int uguiClearlyLower = 0;
		int closeCount = 0;
		for (int i = 0; i < mComparisonResults.Length; ++i)
		{
			ComparisonResult result = mComparisonResults[i];
			if (!result.mStable)
			{
				continue;
			}
			++stableCount;
			if (result.mFastScopedMS <= 0.0 || result.mUGUIScopedMS <= 0.0)
			{
				continue;
			}
			double delta = (result.mUGUIScopedMS - result.mFastScopedMS) / result.mFastScopedMS;
			if (delta >= 0.10)
			{
				++fastClearlyLower;
			}
			else if (delta <= -0.10)
			{
				++uguiClearlyLower;
			}
			else
			{
				++closeCount;
			}
		}
		Debug.Log("================ FastUI vs UGUI Real-World Inventory Benchmark V1 Complete =================\n" +
			"StableCases:" + stableCount + "/" + TEST_CASES.Length +
			" | FastUI ScopedCPU Lower>=10%:" + fastClearlyLower +
			" | UGUI ScopedCPU Lower>=10%:" + uguiClearlyLower +
			" | Within10%:" + closeCount + "\n" +
			"注意:CPU V1范围仍为业务Mutation + FastCanvas CPU / Canvas.ForceUpdateCanvases；Render V1在后续独立阶段统计渲染侧指标.");
		if (mRunRenderValidation)
		{
			StartCoroutine(runRenderValidation());
		}
	}
	protected IEnumerator runRenderValidation()
	{
		mRenderWarmupFrames = Mathf.Max(mRenderWarmupFrames, 1);
		mRenderSampleFrames = Mathf.Max(mRenderSampleFrames, 10);
		mGPUPrimeFrames = Mathf.Max(mGPUPrimeFrames, 2);
		mFrameTimingEnabled = FrameTimingManager.IsFeatureEnabled();
		startRenderRecorders();
		Debug.Log("================ FastUI vs UGUI Render Validation V2 =================\n" +
			"Scope:每个Segment只启用一个Inventory Root | WarmupFrames:" + mRenderWarmupFrames + " | SampleFrames:" + mRenderSampleFrames +
			" | GPUPrimeFrames:" + mGPUPrimeFrames + " | FastSOA:" + mFastEnableSOA + " | SuggestedSOA:" + mFastEnableSuggestedSOA +
			" | FrameTimingStats:" + mFrameTimingEnabled);
		if (!mFrameTimingEnabled)
		{
			Debug.LogError("[FastUI vs UGUI Render V2] Frame Timing Stats未启用，GPU数据将不可用。当前版本普通Build/Build And Run会自动启用；若仍为False，请检查Editor构建日志中的FastGUI Benchmark Build预处理输出.");
		}
		yield return runRenderCase("静态背包", false);
		yield return runRenderCase("持续滚动", true);
		stopRenderRecorders();
		mFrameTimingEnabled = false;
		if (mRunRenderDiagnosis)
		{
			yield return runRenderDiagnosis();
		}
		resetBothToBaseline();
		Canvas.ForceUpdateCanvases();
		Debug.Log("================ FastUI vs UGUI Render Validation V2 Complete =================");
	}
	protected IEnumerator runRenderCase(string caseName, bool scroll)
	{
		RenderSampleResult[] results = new RenderSampleResult[4];
		for (int segment = 0; segment < SANDWICH_ORDER.Length; ++segment)
		{
			BenchmarkTarget target = SANDWICH_ORDER[segment];
			prepareRenderValidationTarget(target);
			mMutationStep = 0;
			for (int i = 0; i < mRenderWarmupFrames; ++i)
			{
				if (scroll)
				{
					scrollContent(target);
					++mMutationStep;
				}
				yield return new WaitForEndOfFrame();
			}
			if (mFrameTimingEnabled)
			{
				for (int i = 0; i < mGPUPrimeFrames; ++i)
				{
					if (scroll)
					{
						scrollContent(target);
						++mMutationStep;
					}
					FrameTimingManager.CaptureFrameTimings();
					yield return new WaitForEndOfFrame();
				}
			}
			RenderSampleResult result = default;
			for (int i = 0; i < mRenderSampleFrames; ++i)
			{
				if (scroll)
				{
					scrollContent(target);
					++mMutationStep;
				}
				if (mFrameTimingEnabled)
				{
					FrameTimingManager.CaptureFrameTimings();
				}
				yield return new WaitForEndOfFrame();
				accumulateRenderSample(ref result);
			}
			results[segment] = result;
		}
		reportRenderCase(caseName, results[0], results[1], results[2], results[3]);
	}
	protected IEnumerator runRenderDiagnosis()
	{
		Debug.Log("================ FastUI vs UGUI Render Diagnosis V1 =================");
		prepareRenderDiagnosisTarget(BenchmarkTarget.FastUI, false);
		yield return new WaitForEndOfFrame();
		logFastRenderDiagnosis("静态背包");
		prepareRenderDiagnosisTarget(BenchmarkTarget.UGUI, false);
		yield return new WaitForEndOfFrame();
		logUGUIRenderDiagnosis("静态背包");
		prepareRenderDiagnosisTarget(BenchmarkTarget.FastUI, true);
		yield return new WaitForEndOfFrame();
		logFastRenderDiagnosis("中段滚动");
		prepareRenderDiagnosisTarget(BenchmarkTarget.UGUI, true);
		yield return new WaitForEndOfFrame();
		logUGUIRenderDiagnosis("中段滚动");
		Debug.Log("================ FastUI vs UGUI Render Diagnosis V1 Complete =================");
	}
	protected void prepareRenderDiagnosisTarget(BenchmarkTarget target, bool scrolled)
	{
		prepareRenderValidationTarget(target);
		if (!scrolled)
		{
			return;
		}
		float maxScroll = getMaxScroll();
		mMutationStep = maxScroll > 0.0f ? Mathf.Max(1, Mathf.RoundToInt(maxScroll * 0.5f / Mathf.Max(mScrollStep, 0.0001f))) : 0;
		scrollContent(target);
		Canvas.ForceUpdateCanvases();
	}
	protected void logFastRenderDiagnosis(string caseName)
	{
		if (mFastCanvas == null)
		{
			return;
		}
		FastUIMeshRenderer renderer = mFastCanvas.getMeshRenderer();
		if (renderer == null)
		{
			return;
		}
		int renderSlotCount = mFastCanvas.getRenderOrderSlotCount();
		FastRawImage[] byRenderIndex = buildFastRenderIndexMap(renderSlotCount);
		int liveVertices = 0;
		int vertexCapacity = 0;
		int visibleVertices = 0;
		int hiddenVertices = 0;
		int imageVertices = 0;
		int textVertices = 0;
		int stencilVertices = 0;
		int liveIndices = 0;
		int indexCapacity = 0;
		int nonDegenerateIndices = 0;
		int hiddenDegenerateIndices = 0;
		int capacityDegenerateIndices = 0;
		int hiddenElementCount = 0;
		int visibleElementCount = 0;
		for (int renderIndex = 0; renderIndex < byRenderIndex.Length; ++renderIndex)
		{
			FastRawImage element = byRenderIndex[renderIndex];
			if (element == null || element.getCanvas() != mFastCanvas || element.getVertexSlot() < 0)
			{
				continue;
			}
			int slot = element.getVertexSlot();
			int vertexCount = renderer.getGeometryVertexCount(slot);
			int elementVertexCapacity = renderer.getGeometryVertexCapacity(slot);
			int indexCount = renderer.getGeometryIndexCount(slot);
			int elementIndexCapacity = renderer.getGeometryIndexCapacity(slot);
			bool hidden = !element.isRenderActive() || !element.getVisible() || element.isCulled() || renderer.isIndexHiddenRenderIndex(renderIndex);
			liveVertices += vertexCount;
			vertexCapacity += elementVertexCapacity;
			liveIndices += indexCount;
			indexCapacity += elementIndexCapacity;
			if (hidden)
			{
				hiddenVertices += vertexCount;
				hiddenDegenerateIndices += elementIndexCapacity;
				++hiddenElementCount;
			}
			else
			{
				visibleVertices += vertexCount;
				nonDegenerateIndices += indexCount;
				capacityDegenerateIndices += Mathf.Max(elementIndexCapacity - indexCount, 0);
				++visibleElementCount;
			}
			if (element is FastClipStencilGraphic)
			{
				stencilVertices += vertexCount;
			}
			else if (element is FastText)
			{
				textVertices += vertexCount;
			}
			else
			{
				imageVertices += vertexCount;
			}
		}
		int drawOrderIndexCount = renderer.getCurrentIndexCount();
		int degenerateIndices = hiddenDegenerateIndices + capacityDegenerateIndices;
		Debug.Log("[FastUI Render Diagnosis] " + caseName +
			" | MeshVertexCount=" + renderer.getMeshVertexCount() +
			" | VertexSpan=" + renderer.getVertexSpan() +
			" | LiveVertices=" + renderer.getLiveVertexCount() +
			" | ElementLiveVertices=" + liveVertices +
			" | ElementVertexCapacity=" + vertexCapacity +
			" | Visible/HiddenVertices=" + visibleVertices + "/" + hiddenVertices +
			" | Image/Text/StencilVertices=" + imageVertices + "/" + textVertices + "/" + stencilVertices +
			" | Visible/HiddenElements=" + visibleElementCount + "/" + hiddenElementCount +
			" | LiveIndices=" + liveIndices +
			" | IndexCapacity=" + indexCapacity +
			" | DrawOrderIndices=" + drawOrderIndexCount +
			" | GPUIndexCapacity=" + renderer.getGPUIndexCapacity() +
			" | NonDegenerateIndices=" + nonDegenerateIndices +
			" | DegenerateIndices=" + degenerateIndices +
			"(Hidden=" + hiddenDegenerateIndices + ",Capacity=" + capacityDegenerateIndices + ")" +
			" | LogicalTriangles=" + (nonDegenerateIndices / 3) +
			" | SubmittedIndexTriangles=" + (drawOrderIndexCount / 3));
		logFastBatchDiagnosis(caseName, renderer, byRenderIndex, renderSlotCount);
	}
	protected FastRawImage[] buildFastRenderIndexMap(int renderSlotCount)
	{
		FastRawImage[] result = new FastRawImage[Mathf.Max(renderSlotCount, 0)];
		FastRawImage[] elements = mFastRoot.GetComponentsInChildren<FastRawImage>(true);
		for (int i = 0; i < elements.Length; ++i)
		{
			FastRawImage element = elements[i];
			if (element == null || element.getCanvas() != mFastCanvas)
			{
				continue;
			}
			int renderIndex = element.getRenderOrderIndex();
			if ((uint)renderIndex < (uint)result.Length)
			{
				result[renderIndex] = element;
			}
		}
		return result;
	}
	protected void logFastBatchDiagnosis(string caseName, FastUIMeshRenderer renderer, FastRawImage[] byRenderIndex, int renderSlotCount)
	{
		int batchRunCount = renderer.getBatchRunCount();
		int drawRunCount = renderer.getEffectiveDrawRunCount(renderSlotCount);
		int soaRunCount = 0;
		int normalRunCount = 0;
		int stencilRunCount = 0;
		int mixedRunCount = 0;
		int materialBreakCount = 0;
		int textureBreakCount = 0;
		Material previousMaterial = null;
		Texture previousTexture = null;
		StringBuilder builder = new();
		builder.Append("[FastUI Batch Diagnosis] ").Append(caseName)
			.Append(" | BatchRuns=").Append(batchRunCount)
			.Append(" | DrawRuns=").Append(drawRunCount)
			.Append(" | FastBatch=").Append(renderer.getBatchCount())
			.Append(" | HiddenRanges=").Append(renderer.getHiddenRenderRangeCount())
			.Append(" | IndexHiddenRanges=").Append(renderer.getIndexHiddenRenderRangeCount())
			.Append(" | SOABatchKeyGroups=").Append(mFastCanvas.getSOABatchKeyGroupCount());
		for (int runIndex = 0; runIndex < drawRunCount; ++runIndex)
		{
			int drawStart = renderer.getEffectiveDrawRunStart(runIndex, renderSlotCount);
			int drawEnd = renderer.getEffectiveDrawRunEnd(runIndex, renderSlotCount);
			Material material = renderer.getEffectiveDrawRunMaterial(runIndex, renderSlotCount);
			Texture texture = renderer.getEffectiveDrawRunTexture(runIndex, renderSlotCount);
			if (runIndex > 0)
			{
				if (material != previousMaterial)
				{
					++materialBreakCount;
				}
				else if (texture != previousTexture)
				{
					++textureBreakCount;
				}
			}
			previousMaterial = material;
			previousTexture = texture;
			int laneState = int.MinValue;
			bool hasSOA = false;
			bool hasNormal = false;
			bool hasStencil = false;
			int elementCount = 0;
			int hiddenElementCount = 0;
			int vertexCount = 0;
			int logicalIndexCount = 0;
			FastRawImage first = null;
			FastRawImage last = null;
			for (int drawIndex = drawStart; drawIndex < drawEnd; ++drawIndex)
			{
				int renderIndex = renderer.getRenderIndexForDrawIndex(drawIndex);
				if ((uint)renderIndex >= (uint)byRenderIndex.Length)
				{
					continue;
				}
				FastRawImage element = byRenderIndex[renderIndex];
				if (element == null)
				{
					continue;
				}
				if (first == null)
				{
					first = element;
				}
				last = element;
				++elementCount;
				int slot = element.getVertexSlot();
				if (slot >= 0)
				{
					vertexCount += renderer.getGeometryVertexCount(slot);
					logicalIndexCount += renderer.getGeometryIndexCount(slot);
				}
				if (!element.isRenderActive() || !element.getVisible() || element.isCulled() || renderer.isIndexHiddenRenderIndex(renderIndex))
				{
					++hiddenElementCount;
				}
				FastUIMaskMaterialMode mode = element.getMaskState().mMode;
				if (mode == FastUIMaskMaterialMode.Writer || mode == FastUIMaskMaterialMode.Pop)
				{
					hasStencil = true;
				}
				int lane = mFastCanvas.getSOALaneIndexForRenderIndex(renderIndex);
				if (lane >= 0)
				{
					hasSOA = true;
					if (laneState == int.MinValue)
					{
						laneState = lane;
					}
					else if (laneState != lane)
					{
						laneState = -2;
					}
				}
				else
				{
					hasNormal = true;
				}
			}
			string source;
			if (hasStencil && !hasSOA && !hasNormal)
			{
				source = "Stencil";
				++stencilRunCount;
			}
			else if (hasSOA && !hasNormal && !hasStencil && laneState >= 0)
			{
				source = "SOA-Lane" + laneState;
				++soaRunCount;
			}
			else if (!hasSOA && !hasStencil)
			{
				source = "Normal";
				++normalRunCount;
			}
			else
			{
				source = "Mixed";
				++mixedRunCount;
			}
			builder.Append("\n  #").Append(runIndex)
				.Append(" Draw[").Append(drawStart).Append(',').Append(drawEnd).Append(')')
				.Append(" Source=").Append(source)
				.Append(" Elements=").Append(elementCount)
				.Append(" Hidden=").Append(hiddenElementCount)
				.Append(" Vertices=").Append(vertexCount)
				.Append(" LogicalIndices=").Append(logicalIndexCount)
				.Append(" Material=").Append(getObjectDiagnosticName(material))
				.Append(" Texture=").Append(getObjectDiagnosticName(texture))
				.Append(" First=").Append(getFastElementPath(first))
				.Append(" Last=").Append(getFastElementPath(last));
		}
		builder.Append("\n  Summary: SOA=").Append(soaRunCount)
			.Append(" Normal=").Append(normalRunCount)
			.Append(" Stencil=").Append(stencilRunCount)
			.Append(" Mixed=").Append(mixedRunCount)
			.Append(" MaterialBreak=").Append(materialBreakCount)
			.Append(" TextureBreak=").Append(textureBreakCount)
			.Append(" VisibilitySplitExtra=").Append(Mathf.Max(drawRunCount - batchRunCount, 0));
		Debug.Log(builder.ToString());
	}
	protected void logUGUIRenderDiagnosis(string caseName)
	{
		if (mUGUIRoot == null)
		{
			return;
		}
		CanvasRenderer[] renderers = mUGUIRoot.GetComponentsInChildren<CanvasRenderer>(true);
		int totalVertices = 0;
		int renderedVertices = 0;
		int culledVertices = 0;
		long totalIndices = 0;
		long renderedIndices = 0;
		long culledIndices = 0;
		int renderedRendererCount = 0;
		int culledRendererCount = 0;
		int rawImageVertices = 0;
		int textVertices = 0;
		for (int i = 0; i < renderers.Length; ++i)
		{
			CanvasRenderer canvasRenderer = renderers[i];
			if (canvasRenderer == null)
			{
				continue;
			}
			Mesh mesh = canvasRenderer.GetMesh();
			int vertexCount = mesh != null ? mesh.vertexCount : 0;
			long indexCount = 0;
			if (mesh != null)
			{
				for (int subMesh = 0; subMesh < mesh.subMeshCount; ++subMesh)
				{
					indexCount += (long)mesh.GetIndexCount(subMesh);
				}
			}
			bool culled = canvasRenderer.cull || !canvasRenderer.gameObject.activeInHierarchy;
			totalVertices += vertexCount;
			totalIndices += indexCount;
			if (culled)
			{
				culledVertices += vertexCount;
				culledIndices += indexCount;
				++culledRendererCount;
			}
			else
			{
				renderedVertices += vertexCount;
				renderedIndices += indexCount;
				++renderedRendererCount;
			}
			if (canvasRenderer.GetComponent<TextMeshProUGUI>() != null)
			{
				textVertices += vertexCount;
			}
			else if (canvasRenderer.GetComponent<RawImage>() != null)
			{
				rawImageVertices += vertexCount;
			}
		}
		Debug.Log("[UGUI Render Diagnosis] " + caseName +
			" | CanvasRenderers=" + renderers.Length +
			" | Rendered/Culled=" + renderedRendererCount + "/" + culledRendererCount +
			" | MeshVertices Total/Rendered/Culled=" + totalVertices + "/" + renderedVertices + "/" + culledVertices +
			" | MeshIndices Total/Rendered/Culled=" + totalIndices + "/" + renderedIndices + "/" + culledIndices +
			" | RawImage/TextVertices=" + rawImageVertices + "/" + textVertices +
			" | RenderedLogicalTriangles=" + (renderedIndices / 3));
	}
	protected string getFastElementPath(FastRawImage element)
	{
		if (element == null)
		{
			return "None";
		}
		return getRelativePath(element.transform, mFastRoot != null ? mFastRoot.transform : null);
	}
	protected string getRelativePath(Transform node, Transform root)
	{
		if (node == null)
		{
			return "None";
		}
		StringBuilder builder = new();
		Transform current = node;
		while (current != null && current != root)
		{
			if (builder.Length > 0)
			{
				builder.Insert(0, '/');
			}
			builder.Insert(0, current.name);
			current = current.parent;
		}
		return builder.Length > 0 ? builder.ToString() : node.name;
	}
	protected string getObjectDiagnosticName(UnityEngine.Object obj)
	{
		return obj != null ? obj.name + "(" + obj.GetInstanceID() + ")" : "None";
	}
	protected void prepareRenderValidationTarget(BenchmarkTarget target)
	{
		resetBothToBaseline();
		mFastRoot.SetActive(target == BenchmarkTarget.FastUI);
		mUGUIRoot.SetActive(target == BenchmarkTarget.UGUI);
		Canvas.ForceUpdateCanvases();
	}
	protected void startRenderRecorders()
	{
		stopRenderRecorders();
		mDrawCallsRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count");
		mBatchesRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Total Batches Count");
		mSetPassRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Render, "SetPass Calls Count");
		mTrianglesRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count");
		mVerticesRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Vertices Count");
		mVertexUploadBytesRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Vertex Buffer Upload In Frame Bytes");
		mIndexUploadBytesRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Index Buffer Upload In Frame Bytes");
		mRenderRecordersStarted = true;
	}
	protected void stopRenderRecorders()
	{
		if (!mRenderRecordersStarted)
		{
			return;
		}
		mDrawCallsRecorder.Dispose();
		mBatchesRecorder.Dispose();
		mSetPassRecorder.Dispose();
		mTrianglesRecorder.Dispose();
		mVerticesRecorder.Dispose();
		mVertexUploadBytesRecorder.Dispose();
		mIndexUploadBytesRecorder.Dispose();
		mRenderRecordersStarted = false;
	}
	protected void accumulateRenderSample(ref RenderSampleResult result)
	{
		++result.mFrames;
		if (mDrawCallsRecorder.Valid) result.mDrawCalls += mDrawCallsRecorder.LastValue;
		if (mBatchesRecorder.Valid) result.mBatches += mBatchesRecorder.LastValue;
		if (mSetPassRecorder.Valid) result.mSetPassCalls += mSetPassRecorder.LastValue;
		if (mTrianglesRecorder.Valid) result.mTriangles += mTrianglesRecorder.LastValue;
		if (mVerticesRecorder.Valid) result.mVertices += mVerticesRecorder.LastValue;
		if (mVertexUploadBytesRecorder.Valid) result.mVertexUploadBytes += mVertexUploadBytesRecorder.LastValue;
		if (mIndexUploadBytesRecorder.Valid) result.mIndexUploadBytes += mIndexUploadBytesRecorder.LastValue;
		if (!mFrameTimingEnabled || FrameTimingManager.GetLatestTimings(1, mFrameTimings) == 0)
		{
			return;
		}
		double gpuMS = mFrameTimings[0].gpuFrameTime;
		if (gpuMS > 0.0)
		{
			result.mGPUFrameMS += gpuMS;
			++result.mGPUTimingFrames;
		}
	}
	protected void reportRenderCase(string caseName, RenderSampleResult fastA, RenderSampleResult uguiA, RenderSampleResult uguiB,
		RenderSampleResult fastB)
	{
		double fastDraw = average(fastA.getDrawCallsAverage(), fastB.getDrawCallsAverage());
		double uguiDraw = average(uguiA.getDrawCallsAverage(), uguiB.getDrawCallsAverage());
		double fastBatch = average(fastA.getBatchesAverage(), fastB.getBatchesAverage());
		double uguiBatch = average(uguiA.getBatchesAverage(), uguiB.getBatchesAverage());
		double fastSetPass = average(fastA.getSetPassAverage(), fastB.getSetPassAverage());
		double uguiSetPass = average(uguiA.getSetPassAverage(), uguiB.getSetPassAverage());
		double fastTriangles = average(fastA.getTrianglesAverage(), fastB.getTrianglesAverage());
		double uguiTriangles = average(uguiA.getTrianglesAverage(), uguiB.getTrianglesAverage());
		double fastVertices = average(fastA.getVerticesAverage(), fastB.getVerticesAverage());
		double uguiVertices = average(uguiA.getVerticesAverage(), uguiB.getVerticesAverage());
		double fastVB = average(fastA.getVertexUploadBytesAverage(), fastB.getVertexUploadBytesAverage());
		double uguiVB = average(uguiA.getVertexUploadBytesAverage(), uguiB.getVertexUploadBytesAverage());
		double fastIB = average(fastA.getIndexUploadBytesAverage(), fastB.getIndexUploadBytesAverage());
		double uguiIB = average(uguiA.getIndexUploadBytesAverage(), uguiB.getIndexUploadBytesAverage());
		double fastGPUA = fastA.getGPUFrameAverage();
		double fastGPUB = fastB.getGPUFrameAverage();
		double uguiGPUA = uguiA.getGPUFrameAverage();
		double uguiGPUB = uguiB.getGPUFrameAverage();
		double fastGPU = averageAvailable(fastGPUA, fastGPUB);
		double uguiGPU = averageAvailable(uguiGPUA, uguiGPUB);
		bool gpuComplete = fastGPUA >= 0.0 && fastGPUB >= 0.0 && uguiGPUA >= 0.0 && uguiGPUB >= 0.0;
		double fastGPUSpread = gpuComplete ? getSpreadPercent(fastGPUA, fastGPUB) : -1.0;
		double uguiGPUSpread = gpuComplete ? getSpreadPercent(uguiGPUA, uguiGPUB) : -1.0;
		bool gpuStable = gpuComplete && fastGPUSpread <= 20.0 && uguiGPUSpread <= 20.0;
		double gpuRatio = fastGPU > 0.000001 && uguiGPU >= 0.0 ? uguiGPU / fastGPU : -1.0;
		int fastGPUFrames = fastA.mGPUTimingFrames + fastB.mGPUTimingFrames;
		int uguiGPUFrames = uguiA.mGPUTimingFrames + uguiB.mGPUTimingFrames;
		Debug.Log("[FastUI vs UGUI Render V2] " + caseName +
			" | DrawCalls F/U:" + fastDraw.ToString("F1") + "/" + uguiDraw.ToString("F1") +
			" | Batches F/U:" + fastBatch.ToString("F1") + "/" + uguiBatch.ToString("F1") +
			" | SetPass F/U:" + fastSetPass.ToString("F1") + "/" + uguiSetPass.ToString("F1") +
			" | Triangles F/U:" + fastTriangles.ToString("F1") + "/" + uguiTriangles.ToString("F1") +
			" | Vertices F/U:" + fastVertices.ToString("F1") + "/" + uguiVertices.ToString("F1") +
			" | VBUpload F/U:" + fastVB.ToString("F0") + "/" + uguiVB.ToString("F0") + " B" +
			" | IBUpload F/U:" + fastIB.ToString("F0") + "/" + uguiIB.ToString("F0") + " B" +
			" | GPU F/U:" + formatOptionalMS(fastGPU) + "/" + formatOptionalMS(uguiGPU) +
			" | GPU U/F:" + formatOptionalRatio(gpuRatio) +
			" | GPUFrames F/U:" + fastGPUFrames + "/" + uguiGPUFrames +
			" | GPUSpread F/U:" + formatOptionalPercent(fastGPUSpread) + "/" + formatOptionalPercent(uguiGPUSpread) +
			" | GPUStable:" + (gpuComplete ? gpuStable.ToString() : "Unavailable"));
	}
	protected bool validateFastSOA()
	{
		if (!mFastEnableSOA)
		{
			Debug.Log("[FastUI vs UGUI Inventory V1] FastSOA:Enabled=False | Valid=True");
			return true;
		}
		int expectedGroupCount = mFastEnableSuggestedSOA ? 3 : 1;
		int expectedRecordCount = mFastEnableSuggestedSOA ? mItemCount + 9 : mItemCount;
		int expectedLaneCount = mFastEnableSuggestedSOA ? 12 : 8;
		int expectedElementCount = mFastEnableSuggestedSOA ? mItemCount * 8 + 18 : mItemCount * 8;
		int expectedBatchKeyGroupCount = mFastEnableSuggestedSOA ? 13 : 9;
		bool groupsValid = mFastSOAGroup != null && mFastSOAGroup.getLastBuildValid();
		if (mFastEnableSuggestedSOA)
		{
			groupsValid &= mFastCurrencySOAGroup != null && mFastCurrencySOAGroup.getLastBuildValid() &&
				mFastTabsSOAGroup != null && mFastTabsSOAGroup.getLastBuildValid();
		}
		bool valid = groupsValid &&
			mFastCanvas.getSOAGroupCount() == expectedGroupCount &&
			mFastCanvas.getSOAConvertedGroupCount() == expectedGroupCount &&
			mFastCanvas.getSOARootGroupCount() == expectedGroupCount &&
			mFastCanvas.getSOANestedGroupCount() == 0 &&
			mFastCanvas.getSOAInvalidGroupCount() == 0 &&
			mFastCanvas.getSOARecordCount() == expectedRecordCount &&
			mFastCanvas.getSOAProjectedElementCount() == expectedElementCount &&
			mFastCanvas.getSOALaneCount() == expectedLaneCount &&
			mFastCanvas.getSOABatchKeyGroupCount() == expectedBatchKeyGroupCount &&
			mFastCanvas.isSOADrawOrderActive();
		Debug.Log("[FastUI vs UGUI Inventory V1] FastSOA:Enabled=True | SuggestedSOA=" + mFastEnableSuggestedSOA +
			" | Groups=" + mFastCanvas.getSOAGroupCount() + " | Root=" + mFastCanvas.getSOARootGroupCount() +
			" | Nested=" + mFastCanvas.getSOANestedGroupCount() + " | Converted=" + mFastCanvas.getSOAConvertedGroupCount() +
			" | Invalid=" + mFastCanvas.getSOAInvalidGroupCount() + " | Records=" + mFastCanvas.getSOARecordCount() +
			" | Lanes=" + mFastCanvas.getSOALaneCount() + " | Elements=" + mFastCanvas.getSOAProjectedElementCount() +
			" | BatchKeyGroups=" + mFastCanvas.getSOABatchKeyGroupCount() +
			" | Reordered=" + mFastCanvas.isSOADrawOrderActive() + " | Valid=" + valid);
		if (!valid)
		{
			Debug.LogError("[FastUI vs UGUI Inventory V1] Fixed-Structure SOA构建无效，停止Benchmark。" +
				" ContentError=" + (mFastSOAGroup != null ? mFastSOAGroup.getLastBuildError() : "null") +
				" | CurrencyError=" + (mFastCurrencySOAGroup != null ? mFastCurrencySOAGroup.getLastBuildError() : "null") +
				" | TabsError=" + (mFastTabsSOAGroup != null ? mFastTabsSOAGroup.getLastBuildError() : "null"));
		}
		return valid;
	}
	protected bool validateFastSuggestedSOABatchResult()
	{
		if (!mFastEnableSOA || !mFastEnableSuggestedSOA)
		{
			Debug.Log("[FastUI vs UGUI Inventory V1] SuggestedSOABatch:Enabled=False | Valid=True");
			return true;
		}
		int batchCount = mFastCanvas.getBatchCount();
		bool valid = batchCount == 16;
		Debug.Log("[FastUI vs UGUI Inventory V1] SuggestedSOABatch:Enabled=True | FastBatch=" + batchCount +
			" | Baseline=30 | Expected=16 | Reduced=" + (30 - batchCount) + " | Valid=" + valid);
		if (!valid)
		{
			Debug.LogError("[FastUI vs UGUI Inventory V1] Advisor建议SOA应用后Batch数量不符合预期,Expected=16,Actual=" + batchCount);
		}
		return valid;
	}
	protected bool validateFastClipStencilRenderOrder()
	{
		FastClipStencilGraphic writer = mFastViewportClip?.getWriterGraphic();
		FastClipStencilGraphic pop = mFastViewportClip?.getPopGraphic();
		if (writer == null || pop == null)
		{
			Debug.LogError("[FastUI vs UGUI Inventory V1] Stencil RenderOrder校验失败:Writer/Pop为空.");
			return false;
		}
		FastUIMeshRenderer renderer = mFastCanvas.getMeshRenderer();
		int writerRenderOrder = writer.getRenderOrderIndex();
		int popRenderOrder = pop.getRenderOrderIndex();
		int writerOrder = renderer.getDrawIndexForRenderIndex(writerRenderOrder);
		int popOrder = renderer.getDrawIndexForRenderIndex(popRenderOrder);
		if (writerOrder < 0 || popOrder <= writerOrder)
		{
			Debug.LogError("[FastUI vs UGUI Inventory V1] Stencil DrawOrder校验失败:Writer=" + writerOrder + ",Pop=" + popOrder);
			return false;
		}
		FastRawImage[] elements = mFastViewportClip.GetComponentsInChildren<FastRawImage>(true);
		int checkedCount = 0;
		for (int i = 0; i < elements.Length; ++i)
		{
			FastRawImage element = elements[i];
			if (element == null || element == writer || element == pop || element.getCanvas() != mFastCanvas)
			{
				continue;
			}
			int renderOrder = element.getRenderOrderIndex();
			if (renderOrder < 0)
			{
				continue;
			}
			int order = renderer.getDrawIndexForRenderIndex(renderOrder);
			++checkedCount;
			if (order <= writerOrder || order >= popOrder)
			{
				Debug.LogError("[FastUI vs UGUI Inventory V1] Stencil RenderOrder校验失败:节点=" + element.name + ",Order=" + order +
					",Writer=" + writerOrder + ",Pop=" + popOrder);
				return false;
			}
		}
		Debug.Log("[FastUI vs UGUI Inventory V1] FastClipStencilDrawOrder:Writer=" + writerOrder + " | Pop=" + popOrder +
			" | DescendantsChecked=" + checkedCount + " | SOAActive=" + mFastCanvas.isSOADrawOrderActive() +
			" | Reordered=" + renderer.isDrawOrderReordered() + " | Valid=True");
		return true;
	}
	protected double averageAvailable(double first, double second)
	{
		if (first < 0.0) return second;
		if (second < 0.0) return first;
		return average(first, second);
	}
	protected string formatOptionalMS(double value) { return value >= 0.0 ? value.ToString("F3") + "ms" : "Unavailable"; }
	protected string formatOptionalRatio(double value) { return value >= 0.0 ? value.ToString("F2") + "x" : "Unavailable"; }
	protected string formatOptionalPercent(double value) { return value >= 0.0 ? value.ToString("F1") + "%" : "Unavailable"; }
	protected void executeMutation(InventoryCase testCase, BenchmarkTarget target)
	{
		switch (testCase)
		{
			case InventoryCase.SingleItemRefresh: refreshRange(target, getWrappedIndex(mMutationStep * 17), 1, true, true, true); break;
			case InventoryCase.VisiblePageRefresh: refreshRange(target, getRangeStart(mMutationStep * 13, mVisibleRefreshCount), mVisibleRefreshCount, true, true, true); break;
			case InventoryCase.FullInventoryRebind: refreshRange(target, 0, mItemCount, true, true, true); break;
			case InventoryCase.QuantityTextRefresh: refreshRange(target, getRangeStart(mMutationStep * 7, mBatchRefreshCount), mBatchRefreshCount, false, true, false); break;
			case InventoryCase.IconTextureRefresh: refreshRange(target, getRangeStart(mMutationStep * 11, mBatchRefreshCount), mBatchRefreshCount, true, false, false); break;
			case InventoryCase.ContentScroll: scrollContent(target); break;
			case InventoryCase.SelectionDetailRefresh: refreshSelectionAndDetail(target); break;
			case InventoryCase.FilterToggle: toggleFilterItems(target); break;
			case InventoryCase.WindowSetActive: toggleWindowActive(target); break;
			case InventoryCase.MixedUse: executeMixedUse(target); break;
		}
	}
	protected void refreshRange(BenchmarkTarget target, int start, int count, bool texture, bool text, bool state)
	{
		int end = Mathf.Min(start + count, mItemCount);
		for (int i = start; i < end; ++i)
		{
			int variant = mMutationStep + i;
			if (target == BenchmarkTarget.FastUI)
			{
				refreshFastItem(mFastItems[i], i, variant, texture, text, state);
			}
			else
			{
				refreshUGUIItem(mUGUIItems[i], i, variant, texture, text, state);
			}
		}
	}
	protected void refreshFastItem(FastItemView item, int index, int variant, bool texture, bool text, bool state)
	{
		if (texture)
		{
			item.mIcon.setTexture((variant & 1) == 0 ? mTextureA : mTextureB);
		}
		if (text)
		{
			item.mCountText.setText(mNumberStrings[(variant * 37 + index * 11) % mNumberStrings.Length]);
			item.mLevelText.setText(mNumberStrings[(variant + index) % 100]);
		}
		if (state)
		{
			item.mQualityFrame.setColor(getQualityColor(index + variant));
			item.mLockIcon.setVisible((variant & 3) == 0);
			item.mBindIcon.setVisible((variant & 7) <= 1);
		}
	}
	protected void refreshUGUIItem(UGUIItemView item, int index, int variant, bool texture, bool text, bool state)
	{
		if (texture)
		{
			item.mIcon.texture = (variant & 1) == 0 ? mTextureA : mTextureB;
		}
		if (text)
		{
			item.mCountText.text = mNumberStrings[(variant * 37 + index * 11) % mNumberStrings.Length];
			item.mLevelText.text = mNumberStrings[(variant + index) % 100];
		}
		if (state)
		{
			item.mQualityFrame.color = getQualityColor(index + variant);
			item.mLockIcon.enabled = (variant & 3) == 0;
			item.mBindIcon.enabled = (variant & 7) <= 1;
		}
	}
	protected void scrollContent(BenchmarkTarget target)
	{
		float maxScroll = getMaxScroll();
		float distance = maxScroll <= 0.0f ? 0.0f : (mMutationStep * mScrollStep) % (maxScroll * 2.0f);
		float y = distance <= maxScroll ? distance : maxScroll * 2.0f - distance;
		if (target == BenchmarkTarget.FastUI)
		{
			Vector3 oldPosition = mFastContent.localPosition;
			Vector3 newPosition = new(oldPosition.x, y, oldPosition.z);
			if (oldPosition == newPosition)
			{
				return;
			}
			mFastContent.localPosition = newPosition;
			mFastCanvas.notifyTransformPositionChanged(mFastContent, oldPosition, newPosition);
		}
		else
		{
			Vector3 position = mUGUIContent.localPosition;
			position.y = y;
			mUGUIContent.localPosition = position;
		}
	}
	protected void refreshSelectionAndDetail(BenchmarkTarget target)
	{
		int index = getWrappedIndex(mMutationStep * 19);
		if (target == BenchmarkTarget.FastUI)
		{
			if (mFastSelectedIndex >= 0 && mFastSelectedIndex != index)
			{
				mFastItems[mFastSelectedIndex].mSelected.setVisible(false);
			}
			mFastItems[index].mSelected.setVisible(true);
			mFastSelectedIndex = index;
			mFastDetailIcon.setTexture((mMutationStep & 1) == 0 ? mTextureA : mTextureB);
			mFastDetailName.setText(mItemNames[index]);
			mFastDetailDescription.setText(mItemDescriptions[index]);
		}
		else
		{
			if (mUGUISelectedIndex >= 0 && mUGUISelectedIndex != index)
			{
				mUGUIItems[mUGUISelectedIndex].mSelected.enabled = false;
			}
			mUGUIItems[index].mSelected.enabled = true;
			mUGUISelectedIndex = index;
			mUGUIDetailIcon.texture = (mMutationStep & 1) == 0 ? mTextureA : mTextureB;
			mUGUIDetailName.text = mItemNames[index];
			mUGUIDetailDescription.text = mItemDescriptions[index];
		}
	}
	protected void toggleFilterItems(BenchmarkTarget target)
	{
		int count = Mathf.Min(mBatchRefreshCount, mItemCount);
		int start = getRangeStart(0, count);
		bool visible = (mMutationStep & 1) == 0;
		for (int i = start; i < start + count; ++i)
		{
			if (target == BenchmarkTarget.FastUI)
			{
				mFastItems[i].mVisibility.setVisible(visible);
			}
			else
			{
				mUGUIItems[i].mRoot.gameObject.SetActive(visible);
			}
		}
	}
	protected void toggleWindowActive(BenchmarkTarget target)
	{
		bool active = (mMutationStep & 1) == 0;
		if (target == BenchmarkTarget.FastUI)
		{
			mFastRoot.SetActive(active);
		}
		else
		{
			mUGUIRoot.SetActive(active);
		}
	}
	protected void executeMixedUse(BenchmarkTarget target)
	{
		scrollContent(target);
		refreshRange(target, getRangeStart(mMutationStep * 5, 20), Mathf.Min(20, mItemCount), false, true, false);
		refreshRange(target, getRangeStart(mMutationStep * 23, 4), Mathf.Min(4, mItemCount), true, false, true);
		refreshSelectionAndDetail(target);
	}
	protected void resetBothToBaseline()
	{
		resetFastBaseline();
		resetUGUIBaseline();
	}
	protected void resetFastBaseline()
	{
		if (mFastRoot == null)
		{
			return;
		}
		mFastRoot.SetActive(true);
		if (mFastContent.localPosition != Vector3.zero)
		{
			Vector3 oldPosition = mFastContent.localPosition;
			mFastContent.localPosition = Vector3.zero;
			mFastCanvas.notifyTransformPositionChanged(mFastContent, oldPosition, Vector3.zero);
		}
		for (int i = 0; i < mFastItems.Length; ++i)
		{
			FastItemView item = mFastItems[i];
			item.mVisibility.setVisible(true);
			item.mIcon.setTexture((i & 1) == 0 ? mTextureA : mTextureB);
			item.mQualityFrame.setColor(getQualityColor(i));
			item.mBindIcon.setVisible((i & 7) == 0);
			item.mLockIcon.setVisible((i & 15) == 0);
			item.mSelected.setVisible(false);
			item.mCountText.setText(mNumberStrings[(i * 7) % mNumberStrings.Length]);
			item.mLevelText.setText(mNumberStrings[(i % 99) + 1]);
		}
		mFastSelectedIndex = -1;
		mFastDetailIcon.setTexture(mTextureA);
		mFastDetailName.setText(mItemNames[0]);
		mFastDetailDescription.setText(mItemDescriptions[0]);
	}
	protected void resetUGUIBaseline()
	{
		if (mUGUIRoot == null)
		{
			return;
		}
		mUGUIRoot.SetActive(true);
		mUGUIContent.localPosition = Vector3.zero;
		for (int i = 0; i < mUGUIItems.Length; ++i)
		{
			UGUIItemView item = mUGUIItems[i];
			item.mRoot.gameObject.SetActive(true);
			item.mIcon.texture = (i & 1) == 0 ? mTextureA : mTextureB;
			item.mQualityFrame.color = getQualityColor(i);
			item.mBindIcon.enabled = (i & 7) == 0;
			item.mLockIcon.enabled = (i & 15) == 0;
			item.mSelected.enabled = false;
			item.mCountText.text = mNumberStrings[(i * 7) % mNumberStrings.Length];
			item.mLevelText.text = mNumberStrings[(i % 99) + 1];
		}
		mUGUISelectedIndex = -1;
		mUGUIDetailIcon.texture = mTextureA;
		mUGUIDetailName.text = mItemNames[0];
		mUGUIDetailDescription.text = mItemDescriptions[0];
	}
	protected void createNestedSOAValidation()
	{
		mNestedSOAValidationRoot = new GameObject("FastUI_NestedSOA_Validation", typeof(RectTransform));
		RectTransform rootRect = mNestedSOAValidationRoot.GetComponent<RectTransform>();
		rootRect.SetParent(transform, false);
		setupRect(rootRect, new Vector2(400.0f, 400.0f), new Vector3(10000.0f, 10000.0f, 0.0f));
		mNestedSOAValidationCanvas = mNestedSOAValidationRoot.AddComponent<FastCanvas>();
		if (mImageMaterial != null)
		{
			mNestedSOAValidationCanvas.setDefaultMaterial(mImageMaterial);
		}
		RectTransform outer = createRect("OuterSOA", rootRect, new Vector2(360.0f, 360.0f), Vector3.zero);
		mNestedSOAValidationOuterGroup = outer.gameObject.AddComponent<FastSOARenderGroup>();
		mNestedSOAValidationInnerGroups = new FastSOARenderGroup[3];
		mNestedSOAValidationA = new FastRawImage[3];
		mNestedSOAValidationB = new FastRawImage[6];
		mNestedSOAValidationC = new FastRawImage[6];
		for (int recordIndex = 0; recordIndex < 3; ++recordIndex)
		{
			RectTransform record = createRect("Record_" + recordIndex, outer, new Vector2(100.0f, 100.0f), Vector3.zero);
			mNestedSOAValidationA[recordIndex] = createFastRawImage("A", record, new Vector2(10.0f, 10.0f), Vector3.zero, mTextureA, Color.white);
			RectTransform inner = createRect("InnerSOA", record, new Vector2(80.0f, 80.0f), Vector3.zero);
			mNestedSOAValidationInnerGroups[recordIndex] = inner.gameObject.AddComponent<FastSOARenderGroup>();
			for (int subIndex = 0; subIndex < 2; ++subIndex)
			{
				RectTransform subRecord = createRect("Sub_" + subIndex, inner, new Vector2(30.0f, 30.0f), Vector3.zero);
				int flatIndex = recordIndex * 2 + subIndex;
				mNestedSOAValidationB[flatIndex] = createFastRawImage("B", subRecord, new Vector2(8.0f, 8.0f), Vector3.zero, mTextureA, Color.white);
				mNestedSOAValidationC[flatIndex] = createFastRawImage("C", subRecord, new Vector2(8.0f, 8.0f), Vector3.zero, mTextureA, Color.white);
			}
		}
	}
	protected bool tryCompleteNestedSOAValidation()
	{
		if (mNestedSOAValidationCanvas == null || mNestedSOAValidationOuterGroup == null)
		{
			mNestedSOAValidationComplete = true;
			mNestedSOAValidationValid = false;
			Debug.LogError("[FastUI Nested SOA Validation] 初始化失败.");
			return true;
		}
		int groupCount = mNestedSOAValidationCanvas.getSOAGroupCount();
		int converted = mNestedSOAValidationCanvas.getSOAConvertedGroupCount();
		int invalid = mNestedSOAValidationCanvas.getSOAInvalidGroupCount();
		if (groupCount < 4 || converted == 0 && invalid == 0)
		{
			return false;
		}
		FastUIMeshRenderer renderer = mNestedSOAValidationCanvas.getMeshRenderer();
		bool valid = groupCount == 4 && converted == 4 && invalid == 0 &&
			mNestedSOAValidationCanvas.getSOARootGroupCount() == 1 &&
			mNestedSOAValidationCanvas.getSOANestedGroupCount() == 3 &&
			mNestedSOAValidationCanvas.getSOAMaxNestedDepth() == 1 &&
			mNestedSOAValidationCanvas.getSOARecordCount() == 9 &&
			mNestedSOAValidationCanvas.getSOALaneCount() == 3 &&
			mNestedSOAValidationCanvas.getSOAProjectedElementCount() == 15 &&
			mNestedSOAValidationCanvas.getSOABatchKeyGroupCount() == 3 &&
			mNestedSOAValidationCanvas.isSOADrawOrderActive() && renderer != null &&
			validateNestedSOALane(mNestedSOAValidationA, 0) &&
			validateNestedSOALane(mNestedSOAValidationB, 1) &&
			validateNestedSOALane(mNestedSOAValidationC, 2) &&
			validateNestedSOADrawOrder(renderer);
		for (int i = 0; i < mNestedSOAValidationInnerGroups.Length; ++i)
		{
			valid &= mNestedSOAValidationInnerGroups[i] != null && mNestedSOAValidationInnerGroups[i].getLastBuildValid();
		}
		valid &= mNestedSOAValidationOuterGroup.getLastBuildValid();
		Debug.Log("[FastUI Nested SOA Validation] Groups=" + groupCount +
			" | Root=" + mNestedSOAValidationCanvas.getSOARootGroupCount() +
			" | Nested=" + mNestedSOAValidationCanvas.getSOANestedGroupCount() +
			" | MaxDepth=" + mNestedSOAValidationCanvas.getSOAMaxNestedDepth() +
			" | Converted=" + converted + " | Invalid=" + invalid +
			" | Records=" + mNestedSOAValidationCanvas.getSOARecordCount() +
			" | Lanes=" + mNestedSOAValidationCanvas.getSOALaneCount() +
			" | Elements=" + mNestedSOAValidationCanvas.getSOAProjectedElementCount() +
			" | BatchKeyGroups=" + mNestedSOAValidationCanvas.getSOABatchKeyGroupCount() +
			" | Reordered=" + mNestedSOAValidationCanvas.isSOADrawOrderActive() +
			" | Valid=" + valid);
		if (!valid)
		{
			Debug.LogError("[FastUI Nested SOA Validation] Nested SOA完全展开校验失败,OuterError=" +
				mNestedSOAValidationOuterGroup.getLastBuildError());
		}
		mNestedSOAValidationValid = valid;
		mNestedSOAValidationComplete = true;
		mNestedSOAValidationRoot.SetActive(false);
		Destroy(mNestedSOAValidationRoot);
		mNestedSOAValidationRoot = null;
		return true;
	}
	protected bool validateNestedSOALane(FastRawImage[] elements, int expectedLane)
	{
		if (elements == null)
		{
			return false;
		}
		for (int i = 0; i < elements.Length; ++i)
		{
			FastRawImage element = elements[i];
			if (element == null || mNestedSOAValidationCanvas.getSOALaneIndexForRenderIndex(element.getRenderOrderIndex()) != expectedLane)
			{
				return false;
			}
		}
		return true;
	}
	protected bool validateNestedSOADrawOrder(FastUIMeshRenderer renderer)
	{
		int drawIndex = 0;
		for (int i = 0; i < mNestedSOAValidationA.Length; ++i)
		{
			if (renderer.getRenderIndexForDrawIndex(drawIndex++) != mNestedSOAValidationA[i].getRenderOrderIndex())
			{
				return false;
			}
		}
		for (int i = 0; i < mNestedSOAValidationB.Length; ++i)
		{
			if (renderer.getRenderIndexForDrawIndex(drawIndex++) != mNestedSOAValidationB[i].getRenderOrderIndex())
			{
				return false;
			}
		}
		for (int i = 0; i < mNestedSOAValidationC.Length; ++i)
		{
			if (renderer.getRenderIndexForDrawIndex(drawIndex++) != mNestedSOAValidationC[i].getRenderOrderIndex())
			{
				return false;
			}
		}
		return drawIndex == 15;
	}
	protected void createFastInventory()
	{
		mFastRoot = new GameObject("FastUI_Inventory", typeof(RectTransform));
		RectTransform rootRect = mFastRoot.GetComponent<RectTransform>();
		rootRect.SetParent(transform, false);
		setupRect(rootRect, mWindowSize, new Vector3(-650.0f, 0.0f, 0.0f));
		mFastCanvas = mFastRoot.AddComponent<FastCanvas>();
		if (mImageMaterial != null)
		{
			mFastCanvas.setDefaultMaterial(mImageMaterial);
		}
		mFastCanvas.setSortingLayer("Default");
		mFastCanvas.setSortingOrder(0);
		createFastRawImage("WindowBackground", rootRect, mWindowSize, Vector3.zero, mTextureA, new Color(0.10f, 0.11f, 0.14f, 1.0f));
		createFastHeader(rootRect);
		createFastTabs(rootRect);
		RectTransform viewport = createRect("Viewport", rootRect, mViewportSize, new Vector3(-150.0f, -40.0f, 0.0f));
		mFastViewportClip = viewport.gameObject.AddComponent<FastClipRect>();
		float contentHeight = getContentHeight();
		mFastContent = createRect("Content", viewport, new Vector2(mViewportSize.x, contentHeight), Vector3.zero);
		if (mFastEnableSOA)
		{
			mFastSOAGroup = mFastContent.gameObject.AddComponent<FastSOARenderGroup>();
		}
		for (int i = 0; i < mItemCount; ++i)
		{
			mFastItems[i] = createFastItem(mFastContent, i);
		}
		createFastDetailPanel(rootRect);
	}
	protected void createUGUIInventory()
	{
		mUGUIRoot = new GameObject("UGUI_Inventory", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
		RectTransform rootRect = mUGUIRoot.GetComponent<RectTransform>();
		rootRect.SetParent(transform, false);
		mUGUICanvas = mUGUIRoot.GetComponent<Canvas>();
		mUGUICanvas.renderMode = RenderMode.ScreenSpaceOverlay;
		mUGUICanvas.sortingOrder = 100;
		CanvasScaler scaler = mUGUIRoot.GetComponent<CanvasScaler>();
		scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
		RectTransform window = createRect("Window", rootRect, mWindowSize, new Vector3(650.0f, 0.0f, 0.0f));
		createUGUIRawImage("WindowBackground", window, mWindowSize, Vector3.zero, mTextureA, new Color(0.10f, 0.11f, 0.14f, 1.0f));
		createUGUIHeader(window);
		createUGUITabs(window);
		RectTransform viewport = createRect("Viewport", window, mViewportSize, new Vector3(-150.0f, -40.0f, 0.0f));
		viewport.gameObject.AddComponent<RectMask2D>();
		float contentHeight = getContentHeight();
		mUGUIContent = createRect("Content", viewport, new Vector2(mViewportSize.x, contentHeight), Vector3.zero);
		for (int i = 0; i < mItemCount; ++i)
		{
			mUGUIItems[i] = createUGUIItem(mUGUIContent, i);
		}
		createUGUIDetailPanel(window);
	}
	protected FastItemView createFastItem(RectTransform parent, int index)
	{
		Vector3 itemPosition = getItemPosition(index);
		RectTransform root = createRect("Item_" + index, parent, mItemSize, itemPosition);
		FastUIVisibility visibility = root.gameObject.AddComponent<FastUIVisibility>();
		FastRawImage background = createFastRawImage("Background", root, mItemSize, Vector3.zero, mTextureA, new Color(0.16f, 0.17f, 0.20f, 1.0f));
		RectTransform content = createRect("ContentLayer", root, mItemSize, Vector3.zero);
		FastRawImage icon = createFastRawImage("Icon", content, new Vector2(54.0f, 54.0f), new Vector3(0.0f, 4.0f, 0.0f), (index & 1) == 0 ? mTextureA : mTextureB, Color.white);
		FastRawImage quality = createFastRawImage("QualityFrame", content, new Vector2(62.0f, 62.0f), new Vector3(0.0f, 4.0f, 0.0f), mTextureA, getQualityColor(index));
		RectTransform state = createRect("StateLayer", content, mItemSize, Vector3.zero);
		FastRawImage bind = createFastRawImage("Bind", state, new Vector2(15.0f, 15.0f), new Vector3(-24.0f, 24.0f, 0.0f), mTextureB, new Color(0.4f, 0.8f, 1.0f, 1.0f));
		FastRawImage lockIcon = createFastRawImage("Lock", state, new Vector2(15.0f, 15.0f), new Vector3(24.0f, 24.0f, 0.0f), mTextureB, new Color(1.0f, 0.65f, 0.2f, 1.0f));
		RectTransform textLayer = createRect("TextLayer", content, mItemSize, Vector3.zero);
		FastText count = createFastText("Count", textLayer, new Vector2(42.0f, 18.0f), new Vector3(15.0f, -25.0f, 0.0f), "0", 15.0f, FastUITextHorizontalAlignment.Right);
		FastText level = createFastText("Level", textLayer, new Vector2(30.0f, 18.0f), new Vector3(-20.0f, -25.0f, 0.0f), "1", 14.0f, FastUITextHorizontalAlignment.Left);
		FastRawImage selected = createFastRawImage("Selected", root, new Vector2(68.0f, 68.0f), Vector3.zero, mTextureA, new Color(1.0f, 0.85f, 0.2f, 0.32f));
		selected.setVisible(false);
		return new FastItemView
		{
			mRoot = root,
			mVisibility = visibility,
			mBackground = background,
			mIcon = icon,
			mQualityFrame = quality,
			mBindIcon = bind,
			mLockIcon = lockIcon,
			mSelected = selected,
			mCountText = count,
			mLevelText = level,
		};
	}
	protected UGUIItemView createUGUIItem(RectTransform parent, int index)
	{
		Vector3 itemPosition = getItemPosition(index);
		RectTransform root = createRect("Item_" + index, parent, mItemSize, itemPosition);
		RawImage background = createUGUIRawImage("Background", root, mItemSize, Vector3.zero, mTextureA, new Color(0.16f, 0.17f, 0.20f, 1.0f));
		RectTransform content = createRect("ContentLayer", root, mItemSize, Vector3.zero);
		RawImage icon = createUGUIRawImage("Icon", content, new Vector2(54.0f, 54.0f), new Vector3(0.0f, 4.0f, 0.0f), (index & 1) == 0 ? mTextureA : mTextureB, Color.white);
		RawImage quality = createUGUIRawImage("QualityFrame", content, new Vector2(62.0f, 62.0f), new Vector3(0.0f, 4.0f, 0.0f), mTextureA, getQualityColor(index));
		RectTransform state = createRect("StateLayer", content, mItemSize, Vector3.zero);
		RawImage bind = createUGUIRawImage("Bind", state, new Vector2(15.0f, 15.0f), new Vector3(-24.0f, 24.0f, 0.0f), mTextureB, new Color(0.4f, 0.8f, 1.0f, 1.0f));
		RawImage lockIcon = createUGUIRawImage("Lock", state, new Vector2(15.0f, 15.0f), new Vector3(24.0f, 24.0f, 0.0f), mTextureB, new Color(1.0f, 0.65f, 0.2f, 1.0f));
		RectTransform textLayer = createRect("TextLayer", content, mItemSize, Vector3.zero);
		TextMeshProUGUI count = createUGUIText("Count", textLayer, new Vector2(42.0f, 18.0f), new Vector3(15.0f, -25.0f, 0.0f), "0", 15.0f, TextAlignmentOptions.Right);
		TextMeshProUGUI level = createUGUIText("Level", textLayer, new Vector2(30.0f, 18.0f), new Vector3(-20.0f, -25.0f, 0.0f), "1", 14.0f, TextAlignmentOptions.Left);
		RawImage selected = createUGUIRawImage("Selected", root, new Vector2(68.0f, 68.0f), Vector3.zero, mTextureA, new Color(1.0f, 0.85f, 0.2f, 0.32f));
		selected.enabled = false;
		return new UGUIItemView
		{
			mRoot = root,
			mBackground = background,
			mIcon = icon,
			mQualityFrame = quality,
			mBindIcon = bind,
			mLockIcon = lockIcon,
			mSelected = selected,
			mCountText = count,
			mLevelText = level,
		};
	}
	protected void createFastHeader(RectTransform window)
	{
		RectTransform header = createRect("Header", window, new Vector2(1080.0f, 90.0f), new Vector3(0.0f, 470.0f, 0.0f));
		createFastRawImage("HeaderBG", header, new Vector2(1080.0f, 90.0f), Vector3.zero, mTextureA, new Color(0.12f, 0.13f, 0.17f, 1.0f));
		createFastText("Title", header, new Vector2(260.0f, 52.0f), new Vector3(-380.0f, 0.0f, 0.0f), "背包", 30.0f, FastUITextHorizontalAlignment.Left);
		RectTransform currencies = createRect("Currencies", header, new Vector2(570.0f, 54.0f), new Vector3(380.0f, 0.0f, 0.0f));
		if (mFastEnableSOA && mFastEnableSuggestedSOA)
		{
			mFastCurrencySOAGroup = currencies.gameObject.AddComponent<FastSOARenderGroup>();
		}
		for (int i = 0; i < 3; ++i)
		{
			float localX = -190.0f + i * 190.0f;
			RectTransform record = createRect("Currency_" + i, currencies, new Vector2(180.0f, 54.0f), new Vector3(localX, 0.0f, 0.0f));
			createFastRawImage("Icon", record, new Vector2(32.0f, 32.0f), new Vector3(-54.0f, 0.0f, 0.0f), mTextureB, Color.white);
			createFastText("Text", record, new Vector2(120.0f, 36.0f), new Vector3(21.0f, 0.0f, 0.0f),
				mNumberStrings[1000 + i * 357], 20.0f, FastUITextHorizontalAlignment.Left);
		}
	}
	protected void createUGUIHeader(RectTransform window)
	{
		RectTransform header = createRect("Header", window, new Vector2(1080.0f, 90.0f), new Vector3(0.0f, 470.0f, 0.0f));
		createUGUIRawImage("HeaderBG", header, new Vector2(1080.0f, 90.0f), Vector3.zero, mTextureA, new Color(0.12f, 0.13f, 0.17f, 1.0f));
		createUGUIText("Title", header, new Vector2(260.0f, 52.0f), new Vector3(-380.0f, 0.0f, 0.0f), "背包", 30.0f, TextAlignmentOptions.Left);
		RectTransform currencies = createRect("Currencies", header, new Vector2(570.0f, 54.0f), new Vector3(380.0f, 0.0f, 0.0f));
		for (int i = 0; i < 3; ++i)
		{
			float localX = -190.0f + i * 190.0f;
			RectTransform record = createRect("Currency_" + i, currencies, new Vector2(180.0f, 54.0f), new Vector3(localX, 0.0f, 0.0f));
			createUGUIRawImage("Icon", record, new Vector2(32.0f, 32.0f), new Vector3(-54.0f, 0.0f, 0.0f), mTextureB, Color.white);
			createUGUIText("Text", record, new Vector2(120.0f, 36.0f), new Vector3(21.0f, 0.0f, 0.0f),
				mNumberStrings[1000 + i * 357], 20.0f, TextAlignmentOptions.Left);
		}
	}
	protected void createFastTabs(RectTransform window)
	{
		RectTransform tabs = createRect("Tabs", window, new Vector2(800.0f, 54.0f), new Vector3(-150.0f, 405.0f, 0.0f));
		if (mFastEnableSOA && mFastEnableSuggestedSOA)
		{
			mFastTabsSOAGroup = tabs.gameObject.AddComponent<FastSOARenderGroup>();
		}
		for (int i = 0; i < 6; ++i)
		{
			RectTransform tab = createRect("Tab_" + i, tabs, new Vector2(124.0f, 48.0f), new Vector3(-330.0f + i * 132.0f, 0.0f, 0.0f));
			createFastRawImage("BG", tab, new Vector2(124.0f, 48.0f), Vector3.zero, mTextureA, i == 0 ? new Color(0.35f, 0.42f, 0.62f, 1.0f) : new Color(0.18f, 0.20f, 0.26f, 1.0f));
			createFastText("Text", tab, new Vector2(100.0f, 32.0f), Vector3.zero, "分类" + (i + 1), 18.0f, FastUITextHorizontalAlignment.Center);
		}
	}
	protected void createUGUITabs(RectTransform window)
	{
		RectTransform tabs = createRect("Tabs", window, new Vector2(800.0f, 54.0f), new Vector3(-150.0f, 405.0f, 0.0f));
		for (int i = 0; i < 6; ++i)
		{
			RectTransform tab = createRect("Tab_" + i, tabs, new Vector2(124.0f, 48.0f), new Vector3(-330.0f + i * 132.0f, 0.0f, 0.0f));
			createUGUIRawImage("BG", tab, new Vector2(124.0f, 48.0f), Vector3.zero, mTextureA, i == 0 ? new Color(0.35f, 0.42f, 0.62f, 1.0f) : new Color(0.18f, 0.20f, 0.26f, 1.0f));
			createUGUIText("Text", tab, new Vector2(100.0f, 32.0f), Vector3.zero, "分类" + (i + 1), 18.0f, TextAlignmentOptions.Center);
		}
	}
	protected void createFastDetailPanel(RectTransform window)
	{
		RectTransform detail = createRect("Detail", window, new Vector2(300.0f, 900.0f), new Vector3(425.0f, -40.0f, 0.0f));
		createFastRawImage("BG", detail, new Vector2(300.0f, 900.0f), Vector3.zero, mTextureA, new Color(0.13f, 0.14f, 0.18f, 1.0f));
		mFastDetailIcon = createFastRawImage("Icon", detail, new Vector2(120.0f, 120.0f), new Vector3(0.0f, 320.0f, 0.0f), mTextureA, Color.white);
		mFastDetailName = createFastText("Name", detail, new Vector2(250.0f, 46.0f), new Vector3(0.0f, 230.0f, 0.0f), mItemNames[0], 24.0f, FastUITextHorizontalAlignment.Center);
		mFastDetailDescription = createFastText("Description", detail, new Vector2(250.0f, 260.0f), new Vector3(0.0f, 70.0f, 0.0f), mItemDescriptions[0], 17.0f, FastUITextHorizontalAlignment.Left);
		mFastDetailDescription.setVerticalAlignment(FastUITextVerticalAlignment.Top);
		mFastDetailDescription.setWordWrap(true);
		for (int i = 0; i < 6; ++i)
		{
			createFastText("Property_" + i, detail, new Vector2(240.0f, 28.0f), new Vector3(0.0f, -120.0f - i * 34.0f, 0.0f), "属性" + (i + 1) + "  +" + (20 + i * 7), 16.0f, FastUITextHorizontalAlignment.Left);
		}
	}
	protected void createUGUIDetailPanel(RectTransform window)
	{
		RectTransform detail = createRect("Detail", window, new Vector2(300.0f, 900.0f), new Vector3(425.0f, -40.0f, 0.0f));
		createUGUIRawImage("BG", detail, new Vector2(300.0f, 900.0f), Vector3.zero, mTextureA, new Color(0.13f, 0.14f, 0.18f, 1.0f));
		mUGUIDetailIcon = createUGUIRawImage("Icon", detail, new Vector2(120.0f, 120.0f), new Vector3(0.0f, 320.0f, 0.0f), mTextureA, Color.white);
		mUGUIDetailName = createUGUIText("Name", detail, new Vector2(250.0f, 46.0f), new Vector3(0.0f, 230.0f, 0.0f), mItemNames[0], 24.0f, TextAlignmentOptions.Center);
		mUGUIDetailDescription = createUGUIText("Description", detail, new Vector2(250.0f, 260.0f), new Vector3(0.0f, 70.0f, 0.0f), mItemDescriptions[0], 17.0f, TextAlignmentOptions.TopLeft);
		for (int i = 0; i < 6; ++i)
		{
			createUGUIText("Property_" + i, detail, new Vector2(240.0f, 28.0f), new Vector3(0.0f, -120.0f - i * 34.0f, 0.0f), "属性" + (i + 1) + "  +" + (20 + i * 7), 16.0f, TextAlignmentOptions.Left);
		}
	}
	protected FastRawImage createFastRawImage(string name, RectTransform parent, Vector2 size, Vector3 position, Texture texture, Color color)
	{
		RectTransform rect = createRect(name, parent, size, position);
		FastRawImage image = rect.gameObject.AddComponent<FastRawImage>();
		image.setTexture(texture);
		image.setColor(color);
		return image;
	}
	protected FastText createFastText(string name, RectTransform parent, Vector2 size, Vector3 position, string text, float fontSize, FastUITextHorizontalAlignment alignment)
	{
		RectTransform rect = createRect(name, parent, size, position);
		FastText label = rect.gameObject.AddComponent<FastText>();
		label.setFont(mFont);
		label.setFontSize(fontSize);
		label.setText(text);
		label.setWordWrap(false);
		label.setHorizontalAlignment(alignment);
		label.setVerticalAlignment(FastUITextVerticalAlignment.Middle);
		return label;
	}
	protected RawImage createUGUIRawImage(string name, RectTransform parent, Vector2 size, Vector3 position, Texture texture, Color color)
	{
		RectTransform rect = createRect(name, parent, size, position);
		RawImage image = rect.gameObject.AddComponent<RawImage>();
		image.texture = texture;
		image.color = color;
		image.raycastTarget = false;
		if (mImageMaterial != null)
		{
			image.material = mImageMaterial;
		}
		return image;
	}
	protected TextMeshProUGUI createUGUIText(string name, RectTransform parent, Vector2 size, Vector3 position, string text, float fontSize, TextAlignmentOptions alignment)
	{
		RectTransform rect = createRect(name, parent, size, position);
		TextMeshProUGUI label = rect.gameObject.AddComponent<TextMeshProUGUI>();
		label.font = mFont;
		label.fontSize = fontSize;
		label.text = text;
		label.alignment = alignment;
		label.raycastTarget = false;
		label.richText = true;
		label.overflowMode = TextOverflowModes.Overflow;
		return label;
	}
	protected RectTransform createRect(string name, Transform parent, Vector2 size, Vector3 position)
	{
		GameObject gameObject = new(name, typeof(RectTransform));
		RectTransform rect = gameObject.GetComponent<RectTransform>();
		rect.SetParent(parent, false);
		setupRect(rect, size, position);
		return rect;
	}
	protected void setupRect(RectTransform rect, Vector2 size, Vector3 position)
	{
		rect.anchorMin = new Vector2(0.5f, 0.5f);
		rect.anchorMax = new Vector2(0.5f, 0.5f);
		rect.pivot = new Vector2(0.5f, 0.5f);
		rect.sizeDelta = size;
		rect.localPosition = position;
		rect.localScale = Vector3.one;
		rect.localRotation = Quaternion.identity;
	}
	protected void prepareStrings()
	{
		mNumberStrings = new string[10000];
		for (int i = 0; i < mNumberStrings.Length; ++i)
		{
			mNumberStrings[i] = i.ToString();
		}
		mItemNames = new string[mItemCount];
		mItemDescriptions = new string[mItemCount];
		for (int i = 0; i < mItemCount; ++i)
		{
			mItemNames[i] = "道具 " + (i + 1);
			mItemDescriptions[i] = "这是背包真实场景Benchmark中的道具描述。包含多行中文文字、属性信息与使用说明，用于同时覆盖图片、文字、裁剪和复杂层级。ID:" + (i + 1);
		}
	}
	protected void collectHierarchyStats()
	{
		mFastRectCount = mFastRoot.GetComponentsInChildren<RectTransform>(true).Length;
		mFastRenderElementCount = mFastRoot.GetComponentsInChildren<FastRawImage>(true).Length;
		mFastTextCount = mFastRoot.GetComponentsInChildren<FastText>(true).Length;
		mFastHierarchyDepth = getMaxHierarchyDepth(mFastRoot.transform);
		mUGUIRectCount = mUGUIRoot.GetComponentsInChildren<RectTransform>(true).Length;
		mUGUIGraphicCount = mUGUIRoot.GetComponentsInChildren<Graphic>(true).Length;
		mUGUIRawImageCount = mUGUIRoot.GetComponentsInChildren<RawImage>(true).Length;
		mUGUITextCount = mUGUIRoot.GetComponentsInChildren<TextMeshProUGUI>(true).Length;
		mUGUICanvasRendererCount = mUGUIRoot.GetComponentsInChildren<CanvasRenderer>(true).Length;
		mUGUIHierarchyDepth = getMaxHierarchyDepth(mUGUIRoot.transform);
	}
	protected int getMaxHierarchyDepth(Transform root)
	{
		int maxDepth = 0;
		collectMaxDepth(root, 0, ref maxDepth);
		return maxDepth;
	}
	protected void collectMaxDepth(Transform transformNode, int depth, ref int maxDepth)
	{
		if (depth > maxDepth)
		{
			maxDepth = depth;
		}
		for (int i = 0; i < transformNode.childCount; ++i)
		{
			collectMaxDepth(transformNode.GetChild(i), depth + 1, ref maxDepth);
		}
	}
	protected void logEnvironment()
	{
		FastUIMeshRenderer renderer = mFastCanvas != null ? mFastCanvas.getMeshRenderer() : null;
		bool unsafeBackend = renderer != null && isAllRuntimeStructUnsafe(renderer);
		Debug.Log("================ FastUI vs UGUI Real-World Inventory Benchmark V1 =================\n" +
			"Runtime:" + Application.unityVersion + " | Platform:" + Application.platform + " | Editor:" + Application.isEditor + " | VSync:" + QualitySettings.vSyncCount +
			" | TargetFPS:" + Application.targetFrameRate + " | ScriptingBackend:" + getScriptingBackendName() + " | DevelopmentBuild:" + Debug.isDebugBuild +
			" | CppConfiguration:" + getCppConfigurationName() + "\n" +
			"EasyECS:Unsafe=" + unsafeBackend + (renderer != null ? " | Position=" + renderer.getPositionBackendName() + " | Range=" + renderer.getRangeBackendName() +
			" | TransformNode=" + mFastCanvas.getTransformNodeBackendName() : "") + "\n" +
			"Inventory:Items=" + mItemCount + " | Columns=" + mColumnCount + " | VisualElements/Item=8 | Text/Item=2 | Mask=FastClipRect(Stencil)/RectMask2D | Layout=ManualSamePositions" +
			" | FastSOA=" + mFastEnableSOA + " | SuggestedSOA=" + mFastEnableSuggestedSOA + " | SOAMode=FixedStructure\n" +
			"FastUI:Rects=" + mFastRectCount + " | RenderElements=" + mFastRenderElementCount + " | Text=" + mFastTextCount + " | HierarchyDepth=" + mFastHierarchyDepth + "\n" +
			"UGUI:Rects=" + mUGUIRectCount + " | Graphics=" + mUGUIGraphicCount + " | RawImage=" + mUGUIRawImageCount + " | TMP=" + mUGUITextCount +
			" | CanvasRenderer=" + mUGUICanvasRendererCount + " | HierarchyDepth=" + mUGUIHierarchyDepth + "\n" +
			"Sequence:FastUI-A -> UGUI-A -> UGUI-B -> FastUI-B | StabilitySpread<=20%\n" +
			"V1 Scope:FastUI=Mutation+FastCanvas CPU; UGUI=Mutation+Canvas.ForceUpdateCanvases. Native Canvas.BuildBatch/RenderThread/GPU不在本轮统计范围.");
	}
	protected bool validateFastClipStencil()
	{
		if (mFastViewportClip == null || mFastCanvas == null)
		{
			Debug.LogError("[FastUI vs UGUI Inventory V1] FastClipRect Stencil初始化失败:Viewport或FastCanvas为空.");
			return false;
		}
		mFastViewportClip.refreshStencilStates();
		FastClipStencilGraphic writer = mFastViewportClip.getWriterGraphic();
		FastClipStencilGraphic pop = mFastViewportClip.getPopGraphic();
		FastUIMaskState writerState = writer != null ? writer.getMaskState() : default;
		FastUIMaskState popState = pop != null ? pop.getMaskState() : default;
		Material defaultMaterial = mFastCanvas.getDefaultMaterial();
		bool valid = writer != null && pop != null && writerState.mMode == FastUIMaskMaterialMode.Writer &&
			popState.mMode == FastUIMaskMaterialMode.Pop && FastUIMaskMaterialCache.isMaterialSupported(defaultMaterial);
		Debug.Log("[FastUI vs UGUI Inventory V1] FastClipStencil:Writer=" + (writer != null) + " | Pop=" + (pop != null) +
			" | WriterRef=" + writerState.mStencilRef + " | PopRef=" + popState.mStencilRef + " | MaterialSupported=" +
			FastUIMaskMaterialCache.isMaterialSupported(defaultMaterial) + " | Valid=" + valid);
		if (!valid)
		{
			Debug.LogError("[FastUI vs UGUI Inventory V1] FastClipRect Stencil环境无效，停止Benchmark.");
		}
		return valid;
	}
	protected bool validateBenchmarkEnvironment()
	{
		if (Application.isEditor)
		{
			Debug.Log("[FastUI vs UGUI Inventory V1] BenchmarkEnvironment:EditorReference | FormalPlayer=False");
			return true;
		}
		FastUIMeshRenderer renderer = mFastCanvas != null ? mFastCanvas.getMeshRenderer() : null;
		bool il2Cpp = isIL2CPP();
		bool unsafeBackend = renderer != null && isAllRuntimeStructUnsafe(renderer);
		bool masterBuildTag = isFormalMasterBuild();
		bool developmentOff = !Debug.isDebugBuild;
		bool valid = il2Cpp && unsafeBackend && developmentOff;
		Debug.Log("[FastUI vs UGUI Inventory V1] BenchmarkEnvironment:Player | IL2CPP:" + il2Cpp + " | EasyECSUnsafe:" + unsafeBackend +
			" | DevelopmentBuildOff:" + developmentOff + " | FormalMasterBuildTag:" + masterBuildTag + " | Valid:" + valid);
		if (!valid)
		{
			Debug.LogError("[FastUI vs UGUI Inventory V1] Benchmark环境无效，停止自动Benchmark。Player测试要求IL2CPP + EasyECS Unsafe + DevelopmentBuild关闭。C++ Configuration=Master由Editor构建配置保证，Runtime不再依赖人为Define阻断测试.");
		}
		return valid;
	}
	protected bool isAllRuntimeStructUnsafe(FastUIMeshRenderer renderer)
	{
		return renderer.isPositionUnsafeBackend() &&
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
			mFastCanvas.isTransformNodeUnsafeBackend();
	}
	protected void OnDestroy() { stopRenderRecorders(); }
	protected string getScriptingBackendName()
	{
#if ENABLE_IL2CPP
		return "IL2CPP";
#elif ENABLE_MONO
		return "Mono";
#else
		return "Unknown";
#endif
	}
	protected bool isIL2CPP()
	{
#if ENABLE_IL2CPP
		return true;
#else
		return false;
#endif
	}
	protected bool isFormalMasterBuild()
	{
#if FASTGUI_FORMAL_BENCHMARK_MASTER
		return true;
#else
		return false;
#endif
	}
	protected string getCppConfigurationName()
	{
#if FASTGUI_FORMAL_BENCHMARK_MASTER
		return "Master(FormalBuild)";
#else
		return string.IsNullOrEmpty(mCppCompilerConfigurationTag) ? "Unknown(Unverified)" : mCppCompilerConfigurationTag + "(UnverifiedTag)";
#endif
	}
	protected Vector3 getItemPosition(int index)
	{
		int x = index % mColumnCount;
		int y = index / mColumnCount;
		float totalWidth = (mColumnCount - 1) * mItemInterval.x;
		float startX = -totalWidth * 0.5f;
		float startY = getContentHeight() * 0.5f - mItemSize.y * 0.5f;
		return new Vector3(startX + x * mItemInterval.x, startY - y * mItemInterval.y, 0.0f);
	}
	protected float getContentHeight()
	{
		int rowCount = Mathf.CeilToInt((float)mItemCount / mColumnCount);
		return Mathf.Max(mViewportSize.y, rowCount * mItemInterval.y + 24.0f);
	}
	protected float getMaxScroll() { return Mathf.Max(0.0f, getContentHeight() - mViewportSize.y); }
	protected int getWrappedIndex(int value)
	{
		if (mItemCount <= 0)
		{
			return 0;
		}
		value %= mItemCount;
		return value < 0 ? value + mItemCount : value;
	}
	protected int getRangeStart(int value, int count)
	{
		count = Mathf.Clamp(count, 1, mItemCount);
		int maxStart = Mathf.Max(mItemCount - count, 0);
		if (maxStart <= 0)
		{
			return 0;
		}
		value %= maxStart + 1;
		return value < 0 ? value + maxStart + 1 : value;
	}
	protected Color getQualityColor(int value)
	{
		switch (Mathf.Abs(value) & 3)
		{
			case 0: return new Color(0.65f, 0.65f, 0.68f, 1.0f);
			case 1: return new Color(0.30f, 0.78f, 0.42f, 1.0f);
			case 2: return new Color(0.32f, 0.52f, 0.95f, 1.0f);
			default: return new Color(0.78f, 0.38f, 0.92f, 1.0f);
		}
	}
	protected string getCaseName(InventoryCase testCase)
	{
		switch (testCase)
		{
			case InventoryCase.SingleItemRefresh: return "单个道具完整刷新";
			case InventoryCase.VisiblePageRefresh: return "可见区批量" + mVisibleRefreshCount + "道具混合刷新";
			case InventoryCase.FullInventoryRebind: return "整理背包" + mItemCount + "道具全量重绑";
			case InventoryCase.QuantityTextRefresh: return mBatchRefreshCount + "数量文字变化";
			case InventoryCase.IconTextureRefresh: return mBatchRefreshCount + "图标Texture变化";
			case InventoryCase.ContentScroll: return "背包Content持续滚动+裁剪";
			case InventoryCase.SelectionDetailRefresh: return "选中道具+详情面板刷新";
			case InventoryCase.FilterToggle: return "筛选显隐" + mBatchRefreshCount + "个Item(FastVisibility vs SetActive)";
			case InventoryCase.WindowSetActive: return "整窗口SetActive";
			case InventoryCase.MixedUse: return "真实混合操作:滚动+20数量+4图标状态+详情";
			default: return testCase.ToString();
		}
	}
	protected double average(double a, double b) { return (a + b) * 0.5; }
	protected double getSpreadPercent(double a, double b)
	{
		double avg = average(a, b);
		return avg > 0.000001 ? Math.Abs(a - b) / avg * 100.0 : 0.0;
	}
}
