using System;
using System.Collections;
using System.Diagnostics;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public static class FastUIItemCloneBenchmark
{
	private const int CLONE_COUNT = 2000;
	private const int FAST_REGRESSION_CLONE_COUNT = 750;
	private const int SAMPLE_COUNT = 3;
	private const int ANATOMY_CLONE_COUNT = 1000;
	private const int FAST_REGRESSION_ANATOMY_CLONE_COUNT = 350;
	private const int ANATOMY_SAMPLE_COUNT = 3;
	private static int sCloneCount = CLONE_COUNT;
	private static int sAnatomyCloneCount = ANATOMY_CLONE_COUNT;
	private static readonly double TICK_TO_MS = 1000.0 / Stopwatch.Frequency;
	private struct CloneSample
	{
		public double mCloneMS;
		public double mFlushMS;
		public double mTotalReadyMS;
		public FastUIFrameStats mFlushStats;
		public ulong mVertexHash;
		public int mLogicalVertexCount;
		public bool mVertexHashValid;
		public bool mValid;
	}
	private struct DataCloneSample
	{
		public double mCloneMS;
		public double mFlushMS;
		public double mTotalReadyMS;
		public double mBulkRegisterMS;
		public int mBulkRegisterCount;
		public int mBulkRegisterFlushCount;
		public FastUIFrameStats mFlushStats;
		public ulong mVertexHash;
		public int mLogicalVertexCount;
		public bool mVertexHashValid;
		public bool mValid;
	}
	private struct RuntimeQuadSample
	{
		public double mFlushMS;
		public FastUIFrameStats mFlushStats;
		public ulong mVertexHash;
		public int mLogicalVertexCount;
		public bool mVertexHashValid;
	}
	private struct RuntimeTextCachedStateSample
	{
		public double mMutationMS;
		public double mFlushMS;
		public FastUIFrameStats mFlushStats;
		public ulong mVertexHash;
		public int mLogicalVertexCount;
		public int mMutationTextCount;
		public bool mVertexHashValid;
	}
	private struct ActiveHierarchyCloneSample
	{
		public double mCloneMS;
		public double mActivateMS;
		public double mFlushMS;
		public int mRegisteredBeforeActivate;
		public int mRegisteredAfterActivate;
		public bool mValid;
	}
	public static IEnumerator run(Action<object> log, Transform host, Texture textureA, Texture textureB, TMP_FontAsset font, Material imageMaterial, bool fastRegression = false)
	{
		log ??= _ => { };
		if (host == null || font == null)
		{
			log("[V125 ItemClone] Skipped=True | Reason=" + (host == null ? "HostNull" : "FontNull"));
			yield break;
		}
		sCloneCount = fastRegression ? FAST_REGRESSION_CLONE_COUNT : CLONE_COUNT;
		sAnatomyCloneCount = fastRegression ? FAST_REGRESSION_ANATOMY_CLONE_COUNT : ANATOMY_CLONE_COUNT;
		int sampleCount = fastRegression ? 1 : SAMPLE_COUNT;
		int anatomySampleCount = fastRegression ? 1 : ANATOMY_SAMPLE_COUNT;
		log("[V125 ItemClone] Begin | CloneCount=" + sCloneCount + " | FullCloneCount=" + CLONE_COUNT + " | AnatomyCloneCount=" + sAnatomyCloneCount + " | FullAnatomyCloneCount=" + ANATOMY_CLONE_COUNT + " | Samples=" + sampleCount + " | Baseline=Object.Instantiate | FastPath=CloneData+DeferredBulkRegister | NodeCache=False | Profile=" + (fastRegression ? "FastRegressionReducedIntensity" : "FullRegression"));
		yield return validateTemplateShape(log, textureA, textureB, font, imageMaterial);
		double baselineFastClone = 0.0;
		double baselineFastTotal = 0.0;
		double baselineUGUIClone = 0.0;
		double baselineUGUITotal = 0.0;
		double utilityClone = 0.0;
		double utilityFlush = 0.0;
		double utilityTotal = 0.0;
		double uguiTotal = 0.0;
		long stageStart = Stopwatch.GetTimestamp();
		yield return runSyncLoop(log, host, textureA, textureB, font, imageMaterial, sampleCount, fastRegression, (fastCloneMS, fastTotalMS, uguiCloneMS, uguiTotalMS) => { baselineFastClone = fastCloneMS; baselineFastTotal = fastTotalMS; baselineUGUIClone = uguiCloneMS; baselineUGUITotal = uguiTotalMS; });
		log("[V252 ItemClone Stage] Mode=SyncBaseline | Wall=" + elapsedMS(stageStart).ToString("F2") + "ms");
		stageStart = Stopwatch.GetTimestamp();
		yield return runCloneData(log, host, textureA, textureB, font, imageMaterial, sampleCount, fastRegression, baselineFastClone, baselineFastTotal, baselineUGUIClone, baselineUGUITotal, (cloneMS, flushMS, totalMS, currentUGUITotal) => { utilityClone = cloneMS; utilityFlush = flushMS; utilityTotal = totalMS; uguiTotal = currentUGUITotal; });
		log("[V252 ItemClone Stage] Mode=FastUtility | Wall=" + elapsedMS(stageStart).ToString("F2") + "ms | UGUIReuse=" + fastRegression);
		stageStart = Stopwatch.GetTimestamp();
		yield return runCloneCallbackBreakdownDiagnostic(log, host, textureA, textureB, font, imageMaterial);
		log("[V252 ItemClone Stage] Mode=CloneCallbackBreakdown | Wall=" + elapsedMS(stageStart).ToString("F2") + "ms | FormalBenchmark=False | NoPooling=True | NoVirtualization=True");
		stageStart = Stopwatch.GetTimestamp();
		yield return runParentSOACloneData(log, host, textureA, textureB, font, imageMaterial, sampleCount, fastRegression, utilityClone, utilityFlush, utilityTotal, uguiTotal);
		log("[V252 ItemClone Stage] Mode=ParentSOA | Wall=" + elapsedMS(stageStart).ToString("F2") + "ms");
		stageStart = Stopwatch.GetTimestamp();
		yield return runTransformRangeOpenCompareABDiagnostic(log, host, textureA, textureB, font, imageMaterial);
		log("[V252 ItemClone Stage] Mode=TransformRangeOpenCompareAB | Wall=" + elapsedMS(stageStart).ToString("F2") + "ms | FormalBenchmark=False | Profile=" + (fastRegression ? "FastRegressionReducedIntensity" : "FullRegression"));
		stageStart = Stopwatch.GetTimestamp();
		yield return runTransformRangeBuildBreakdownDiagnostic(log, host, textureA, textureB, font, imageMaterial);
		log("[V252 ItemClone Stage] Mode=TransformRangeBuildBreakdown | Wall=" + elapsedMS(stageStart).ToString("F2") + "ms | FormalBenchmark=False | DetailTiming=True");
		stageStart = Stopwatch.GetTimestamp();
		yield return runInitialSimpleQuadABDiagnostic(log, host, textureA, textureB, font, imageMaterial);
		log("[V252 ItemClone Stage] Mode=QuadBatchAB | Wall=" + elapsedMS(stageStart).ToString("F2") + "ms | FormalBenchmark=False");
		stageStart = Stopwatch.GetTimestamp();
		yield return runRuntimeSimpleQuadABDiagnostic(log, host, textureA, textureB, font, imageMaterial);
		log("[V252 ItemClone Stage] Mode=RuntimeQuadBatchAB | Wall=" + elapsedMS(stageStart).ToString("F2") + "ms | FormalBenchmark=False");
		stageStart = Stopwatch.GetTimestamp();
		yield return runTextPrepareBreakdownDiagnostic(log, host, textureA, textureB, font, imageMaterial);
		log("[V252 ItemClone Stage] Mode=TextPrepareBreakdown | Wall=" + elapsedMS(stageStart).ToString("F2") + "ms | FormalBenchmark=False | Profile=" + (fastRegression ? "FastRegressionReducedIntensity" : "FullRegression"));
		stageStart = Stopwatch.GetTimestamp();
		yield return runInstantiateAnatomy(log, textureA, textureB, font, anatomySampleCount);
		log("[V252 ItemClone Stage] Mode=InstantiateAnatomy | Wall=" + elapsedMS(stageStart).ToString("F2") + "ms | Samples=" + anatomySampleCount + " | Profile=" + (fastRegression ? "FastRegressionReducedIntensity" : "FullRegression"));
		stageStart = Stopwatch.GetTimestamp();
		yield return runActiveHierarchyCloneBreakdown(log, host, textureA, textureB, font, imageMaterial);
		log("[V252 ItemClone Stage] Mode=ActiveHierarchyCloneBreakdown | Wall=" + elapsedMS(stageStart).ToString("F2") + "ms | FormalBenchmark=False | Profile=" + (fastRegression ? "FastRegressionReducedIntensity" : "FullRegression"));
		stageStart = Stopwatch.GetTimestamp();
		yield return runBatchStateBreakdownDiagnostic(log, host, textureA, textureB, font, imageMaterial);
		log("[V252 ItemClone Stage] Mode=BatchStateBreakdown | Wall=" + elapsedMS(stageStart).ToString("F2") + "ms | FormalBenchmark=False | Profile=" + (fastRegression ? "FastRegressionReducedIntensity" : "FullRegression"));
		log("[V125 ItemClone] Complete");
	}

	private static IEnumerator runCloneCallbackBreakdownDiagnostic(Action<object> log, Transform host, Texture textureA, Texture textureB, TMP_FontAsset font, Material imageMaterial)
	{
		GameObject canvasRoot = createFastCanvasRoot(host, imageMaterial, out FastCanvas canvas, out RectTransform content);
		GameObject templateHost = createInactiveTemplateHost("V250_CloneCallbackTemplateHost");
		RectTransform template = createFastItemTemplate((RectTransform)templateHost.transform, textureA, textureB, font);
		template.gameObject.SetActive(true);
		canvas.flushFrameNow();
		collectGC();
		FastUICloneUtility.resetCloneCallbackProfile();
		FastUICloneUtility.setCloneCallbackProfilingEnabled(true);
		long start = Stopwatch.GetTimestamp();
		FastUICloneUtility.instantiate(template.gameObject, content, sAnatomyCloneCount);
		double cloneMS = elapsedMS(start);
		FastUICloneUtility.setCloneCallbackProfilingEnabled(false);
		FastUICloneCallbackProfile profile = FastUICloneUtility.getCloneCallbackProfile();
		double bulkRegisterMS = FastUICloneUtility.getLastBulkRegisterCPUTimeMS();
		start = Stopwatch.GetTimestamp();
		FastUIFrameStats flushStats = canvas.flushFrameNow();
		double flushMS = elapsedMS(start);
		bool valid = validateFastResultFast(content, canvas.getRenderElementCount(), sAnatomyCloneCount);
		double measuredCallback = profile.getMeasuredCallbackCPUTimeMS();
		double measuredFastGUI = profile.mTemplateDataCPUTimeMS + profile.mBeginSessionCPUTimeMS + measuredCallback + profile.mRegistryOrderValidationCPUTimeMS + bulkRegisterMS;
		double estimatedStructural = Math.Max(0.0, cloneMS - measuredFastGUI);
		log("[V252 Clone Remaining Cost Breakdown] DiagnosticOnly=True | Count=" + sAnatomyCloneCount +
			" | CloneInstrumented=" + cloneMS.ToString("F4") + "ms | ValidationExpectedCount=" + sAnatomyCloneCount + " | DoNotCompareAbsoluteToFormal=True" +
			" | TemplateData=" + profile.mTemplateDataCPUTimeMS.ToString("F4") + "ms | BeginSession=" + profile.mBeginSessionCPUTimeMS.ToString("F4") + "ms" +
			" | Graphic=Calls" + profile.mGraphicBindCalls + "/Success" + profile.mGraphicBindSuccess + "/Total" + profile.getGraphicTotalCPUTimeMS().ToString("F4") + "ms" +
			"(Rect=" + profile.mGraphicRectCPUTimeMS.ToString("F4") + "/IsChildOf=" + profile.mGraphicChildCheckCPUTimeMS.ToString("F4") + "/BindCanvas=" + profile.mGraphicCanvasBindCPUTimeMS.ToString("F4") + "/Pending=" + profile.mGraphicPendingCPUTimeMS.ToString("F4") + ")" +
			" | Visibility=Calls" + profile.mVisibilityBindCalls + "/Success" + profile.mVisibilityBindSuccess + "/Total" + profile.getVisibilityTotalCPUTimeMS().ToString("F4") + "ms" +
			"(Rect=" + profile.mVisibilityRectCPUTimeMS.ToString("F4") + "/IsChildOf=" + profile.mVisibilityChildCheckCPUTimeMS.ToString("F4") + "/BindCanvas=" + profile.mVisibilityCanvasBindCPUTimeMS.ToString("F4") + ")" +
			" | TextCloneData=Calls" + profile.mTextCloneDataCalls + "/Success" + profile.mTextCloneDataSuccess + "/Total" + profile.getTextTotalCPUTimeMS().ToString("F4") + "ms" +
			"(Lookup=" + profile.mTextLookupCPUTimeMS.ToString("F4") + "/Apply=" + profile.mTextApplyCPUTimeMS.ToString("F4") + ")" +
			" | RegistryOrderValidation=" + profile.mRegistryOrderValidationCPUTimeMS.ToString("F4") + "ms | BulkRegister=" + bulkRegisterMS.ToString("F4") + "ms" +
			" | MeasuredFastGUI=" + measuredFastGUI.ToString("F4") + "ms | EstimatedUnityStructuralPlusUninstrumented=" + estimatedStructural.ToString("F4") + "ms" +
			" | Flush=" + flushMS.ToString("F4") + "ms | FlushHierarchy=" + flushStats.mDeferredHierarchyCollectCPUTimeMS.ToString("F4") + "ms | FlushRange=" + flushStats.mDeferredTransformRangeCPUTimeMS.ToString("F4") + "ms" +
			" | NoPooling=True | NoVirtualization=True | StandardGameObjectRectTransform=True | Valid=" + valid);
		UnityEngine.Object.Destroy(canvasRoot);
		UnityEngine.Object.Destroy(templateHost);
		yield return null;
	}

	private static IEnumerator runActiveHierarchyCloneBreakdown(Action<object> log, Transform host, Texture textureA, Texture textureB, TMP_FontAsset font, Material imageMaterial)
	{
		ActiveHierarchyCloneSample activeA = default;
		ActiveHierarchyCloneSample inactiveA = default;
		ActiveHierarchyCloneSample inactiveB = default;
		ActiveHierarchyCloneSample activeB = default;
		yield return measureActiveHierarchyCloneSample(host, textureA, textureB, font, imageMaterial, true, value => activeA = value);
		yield return measureActiveHierarchyCloneSample(host, textureA, textureB, font, imageMaterial, false, value => inactiveA = value);
		yield return measureActiveHierarchyCloneSample(host, textureA, textureB, font, imageMaterial, false, value => inactiveB = value);
		yield return measureActiveHierarchyCloneSample(host, textureA, textureB, font, imageMaterial, true, value => activeB = value);
		double activeClone = (activeA.mCloneMS + activeB.mCloneMS) * 0.5;
		double activeFlush = (activeA.mFlushMS + activeB.mFlushMS) * 0.5;
		double inactiveClone = (inactiveA.mCloneMS + inactiveB.mCloneMS) * 0.5;
		double inactiveActivate = (inactiveA.mActivateMS + inactiveB.mActivateMS) * 0.5;
		double inactiveFlush = (inactiveA.mFlushMS + inactiveB.mFlushMS) * 0.5;
		double activeHierarchyExtra = activeClone - inactiveClone;
		double inactiveReady = inactiveClone + inactiveActivate;
		bool valid = activeA.mValid && activeB.mValid && inactiveA.mValid && inactiveB.mValid;
		log("[V252 Create Weakness Active Hierarchy Clone] DiagnosticOnly=True | Order=Active-Inactive-Inactive-Active | Count=" + sAnatomyCloneCount +
			" | ActiveClone=" + activeClone.ToString("F4") + "ms(" + anatomyPerItemUS(activeClone).ToString("F3") + "us/item)" +
			" | InactiveStructureClone=" + inactiveClone.ToString("F4") + "ms(" + anatomyPerItemUS(inactiveClone).ToString("F3") + "us/item)" +
			" | ActiveHierarchyExtra=" + activeHierarchyExtra.ToString("F4") + "ms(" + anatomyPerItemUS(activeHierarchyExtra).ToString("F3") + "us/item)" +
			" | ActivateAll=" + inactiveActivate.ToString("F4") + "ms(" + anatomyPerItemUS(inactiveActivate).ToString("F3") + "us/item)" +
			" | InactiveClonePlusActivate=" + inactiveReady.ToString("F4") + "ms" +
			" | FlushActive/Inactive=" + activeFlush.ToString("F4") + "/" + inactiveFlush.ToString("F4") + "ms" +
			" | RegisteredActive=" + activeA.mRegisteredAfterActivate + "/" + activeB.mRegisteredAfterActivate +
			" | RegisteredInactive=" + inactiveA.mRegisteredBeforeActivate + "->" + inactiveA.mRegisteredAfterActivate + "/" + inactiveB.mRegisteredBeforeActivate + "->" + inactiveB.mRegisteredAfterActivate +
			" | Valid=" + valid + " | Purpose=SeparateStructuralInstantiateFromAwakeEnableRegister | ProductionAlgorithm=Unchanged");
	}
	private static IEnumerator measureActiveHierarchyCloneSample(Transform host, Texture textureA, Texture textureB, TMP_FontAsset font, Material imageMaterial, bool targetActive, Action<ActiveHierarchyCloneSample> completed)
	{
		GameObject canvasRoot = createFastCanvasRoot(host, imageMaterial, out FastCanvas canvas, out RectTransform content);
		RectTransform target = createRect(targetActive ? "V250_ActiveCloneTarget" : "V250_InactiveCloneTarget", content, new Vector2(4096.0f, 4096.0f), Vector3.zero);
		target.gameObject.SetActive(targetActive);
		GameObject templateHost = createInactiveTemplateHost("V250_ActiveHierarchyTemplateHost");
		RectTransform template = createFastItemTemplate((RectTransform)templateHost.transform, textureA, textureB, font);
		template.gameObject.SetActive(true);
		canvas.flushFrameNow();
		collectGC();
		long start = Stopwatch.GetTimestamp();
		for (int i = 0; i < sAnatomyCloneCount; ++i)
		{
			UnityEngine.Object.Instantiate(template.gameObject, target, false);
		}
		double cloneMS = elapsedMS(start);
		int registeredBeforeActivate = canvas.getRenderElementCount();
		double activateMS = 0.0;
		if (!targetActive)
		{
			start = Stopwatch.GetTimestamp();
			target.gameObject.SetActive(true);
			activateMS = elapsedMS(start);
		}
		int registeredAfterActivate = canvas.getRenderElementCount();
		start = Stopwatch.GetTimestamp();
		canvas.flushFrameNow();
		double flushMS = elapsedMS(start);
		int expectedRenderElements = sAnatomyCloneCount * 8;
		bool valid = target.childCount == sAnatomyCloneCount && registeredAfterActivate == expectedRenderElements;
		completed?.Invoke(new ActiveHierarchyCloneSample { mCloneMS = cloneMS, mActivateMS = activateMS, mFlushMS = flushMS, mRegisteredBeforeActivate = registeredBeforeActivate, mRegisteredAfterActivate = registeredAfterActivate, mValid = valid });
		UnityEngine.Object.Destroy(canvasRoot);
		UnityEngine.Object.Destroy(templateHost);
		yield return null;
	}
	private static IEnumerator runBatchStateBreakdownDiagnostic(Action<object> log, Transform host, Texture textureA, Texture textureB, TMP_FontAsset font, Material imageMaterial)
	{
		yield return runBatchStateBreakdownCase(log, host, textureA, textureB, font, imageMaterial, false);
		yield return runBatchStateBreakdownCase(log, host, textureA, textureB, font, imageMaterial, true);
	}
	private static IEnumerator runBatchStateBreakdownCase(Action<object> log, Transform host, Texture textureA, Texture textureB, TMP_FontAsset font, Material imageMaterial, bool stencilMasked)
	{
		string context = stencilMasked ? "ColdClone2000.StencilMasked" : "ColdClone2000.Unmasked";
		GameObject canvasRoot = createFastCanvasRoot(host, imageMaterial, out FastCanvas canvas, out RectTransform content);
		if (stencilMasked)
		{
			content.gameObject.AddComponent<FastRectMask2D>();
		}
		GameObject templateHost = createInactiveTemplateHost("V197_BatchStateBreakdownTemplateHost_" + (stencilMasked ? "Masked" : "Unmasked"));
		RectTransform template = createFastItemTemplate((RectTransform)templateHost.transform, textureA, textureB, font);
		template.gameObject.SetActive(true);
		canvas.flushFrameNow();
		collectGC();
		for (int i = 0; i < sCloneCount; ++i)
		{
			UnityEngine.Object.Instantiate(template.gameObject, content, false);
		}
		if (stencilMasked)
		{
			FastMaskUtility.refreshSubtree(content);
		}
		FastUIBatchStateProfile profile = canvas.profileBatchElementStatePhases();
		double stateTotal = profile.mActiveCPUTimeMS + profile.mVisibleCPUTimeMS + profile.mCullCPUTimeMS + profile.mClipCPUTimeMS;
		double accounted = profile.mClearEnsureCPUTimeMS + profile.mMemberCPUTimeMS + profile.mMaterialCPUTimeMS + profile.mTextureCPUTimeMS + profile.mStateClearCPUTimeMS + stateTotal + profile.mNonMemberClearCPUTimeMS;
		double residual = Math.Max(0.0, profile.mSplitTotalCPUTimeMS - accounted);
		bool valid = profile.mElementCount == canvas.getRenderElementCount() && profile.mMemberCount == profile.mElementCount && (!stencilMasked || profile.mMaskedMaterialCount > 0);
		log("[V252 Batch State Breakdown] Context=" + context + " | Elements=" + profile.mElementCount + "/Member" + profile.mMemberCount + "/Text" + profile.mTextMaterialCount + "/Masked" + profile.mMaskedMaterialCount +
			" | SplitTotal=" + profile.mSplitTotalCPUTimeMS.ToString("F4") + "ms | Phase=ClearEnsure" + profile.mClearEnsureCPUTimeMS.ToString("F4") +
			"/Member" + profile.mMemberCPUTimeMS.ToString("F4") + "/Material" + profile.mMaterialCPUTimeMS.ToString("F4") + "(NonText" + profile.mMaterialNonTextCPUTimeMS.ToString("F4") + "/Text" + profile.mMaterialTextCPUTimeMS.ToString("F4") + ")/Texture" + profile.mTextureCPUTimeMS.ToString("F4") +
			"/StateClear" + profile.mStateClearCPUTimeMS.ToString("F4") + "/Active" + profile.mActiveCPUTimeMS.ToString("F4") + "/Visible" + profile.mVisibleCPUTimeMS.ToString("F4") +
			"/Cull" + profile.mCullCPUTimeMS.ToString("F4") + "/Clip" + profile.mClipCPUTimeMS.ToString("F4") + "/NonMemberClear" + profile.mNonMemberClearCPUTimeMS.ToString("F4") +
			"/Residual" + residual.ToString("F4") + " | StateTotal=" + stateTotal.ToString("F4") + "ms | WarmReplay=" + profile.mReplayCPUTimeMS.ToString("F4") + "ms | ProductionAlgorithm=Unchanged | Valid=" + valid);
		UnityEngine.Object.Destroy(canvasRoot);
		UnityEngine.Object.Destroy(templateHost);
		yield return null;
	}
	private static IEnumerator runInstantiateAnatomy(Action<object> log, Texture textureA, Texture textureB, TMP_FontAsset font, int sampleCount)
	{
		GameObject templateHost = createInactiveTemplateHost("V125_InstantiateAnatomyTemplates");
		GameObject[] templates =
		{
			createRect("Root1", templateHost.transform, new Vector2(78.0f, 78.0f), Vector3.zero).gameObject,
			createFlatRectTemplate((RectTransform)templateHost.transform).gameObject,
			createRectOnlyItemTemplate((RectTransform)templateHost.transform).gameObject,
			createComponentAnatomyTemplate((RectTransform)templateHost.transform, "ShapeImages6", true, false, false).gameObject,
			createComponentAnatomyTemplate((RectTransform)templateHost.transform, "ShapeTexts2", false, true, false).gameObject,
			createComponentAnatomyTemplate((RectTransform)templateHost.transform, "ShapeGraphics8", true, true, false).gameObject,
			createComponentAnatomyTemplate((RectTransform)templateHost.transform, "ShapeVisibility1", false, false, true).gameObject,
			createComponentAnatomyTemplate((RectTransform)templateHost.transform, "ShapeComponents9", true, true, true).gameObject,
			createFastItemTemplate((RectTransform)templateHost.transform, textureA, textureB, font).gameObject,
		};
		double[][] samples = new double[templates.Length][];
		for (int i = 0; i < samples.Length; ++i)
		{
			samples[i] = new double[sampleCount];
		}
		int[,] order =
		{
			{ 0, 1, 2, 3, 4, 5, 6, 7, 8 },
			{ 8, 7, 6, 5, 4, 3, 2, 1, 0 },
			{ 2, 5, 8, 1, 4, 7, 0, 3, 6 },
		};
		log("[V125 InstantiateAnatomy] Begin | CloneCount=" + sAnatomyCloneCount + " | Samples=" + sampleCount +
			" | Variants=Root1,Flat12,Shape12,Images6,Texts2,Graphics8,Visibility1,Components9,FullConfigured" +
			" | TargetParentActiveInHierarchy=False | Purpose=StructuralObjectAndComponentCloneCost");
		for (int round = 0; round < sampleCount; ++round)
		{
			for (int step = 0; step < templates.Length; ++step)
			{
				int variant = order[round, step];
				yield return measureStructuralInstantiateSample(templates[variant], value => samples[variant][round] = value);
			}
		}
		double rootMS = median(samples[0]);
		double flatMS = median(samples[1]);
		double shapeMS = median(samples[2]);
		double imagesMS = median(samples[3]);
		double textsMS = median(samples[4]);
		double graphicsMS = median(samples[5]);
		double visibilityMS = median(samples[6]);
		double componentsMS = median(samples[7]);
		double fullMS = median(samples[8]);
		log("[V125 InstantiateAnatomy Result] Root1=" + formatAnatomyMS(rootMS) +
			" | FlatRect12=" + formatAnatomyMS(flatMS) +
			" | ShapeRect12=" + formatAnatomyMS(shapeMS) +
			" | ShapeImages6=" + formatAnatomyMS(imagesMS) +
			" | ShapeTexts2=" + formatAnatomyMS(textsMS) +
			" | ShapeGraphics8=" + formatAnatomyMS(graphicsMS) +
			" | ShapeVisibility1=" + formatAnatomyMS(visibilityMS) +
			" | ShapeComponents9=" + formatAnatomyMS(componentsMS) +
			" | FullFast12=" + formatAnatomyMS(fullMS) +
			" | NodeCountDelta=" + (shapeMS - rootMS).ToString("F4") + "ms" +
			" | HierarchyDepthDelta=" + (shapeMS - flatMS).ToString("F4") + "ms" +
			" | Images6Delta=" + (imagesMS - shapeMS).ToString("F4") + "ms" +
			" | Texts2Delta=" + (textsMS - shapeMS).ToString("F4") + "ms" +
			" | Graphics8Delta=" + (graphicsMS - shapeMS).ToString("F4") + "ms" +
			" | Visibility1Delta=" + (visibilityMS - shapeMS).ToString("F4") + "ms" +
			" | Components9Delta=" + (componentsMS - shapeMS).ToString("F4") + "ms" +
			" | ConfiguredPayloadDelta=" + (fullMS - componentsMS).ToString("F4") + "ms" +
			" | FullToRoot1Potential=" + (fullMS - rootMS).ToString("F4") + "ms");
		UnityEngine.Object.Destroy(templateHost);
		yield return null;
	}
	private static string formatAnatomyMS(double ms) { return ms.ToString("F4") + "ms(" + anatomyPerItemUS(ms).ToString("F3") + "us/item)"; }
	private static IEnumerator measureStructuralInstantiateSample(GameObject template, Action<double> completed)
	{
		GameObject targetHost = createInactiveTemplateHost("V125_InstantiateAnatomyTarget");
		collectGC();
		long start = Stopwatch.GetTimestamp();
		for (int i = 0; i < sAnatomyCloneCount; ++i)
		{
			UnityEngine.Object.Instantiate(template, targetHost.transform, false);
		}
		completed?.Invoke(elapsedMS(start));
		UnityEngine.Object.Destroy(targetHost);
		yield return null;
	}
	private static RectTransform createFlatRectTemplate(RectTransform parent)
	{
		RectTransform root = createRect("Flat12", parent, new Vector2(78.0f, 78.0f), Vector3.zero);
		for (int i = 1; i < 12; ++i)
		{
			createRect("Node" + i, root, new Vector2(32.0f, 32.0f), Vector3.zero);
		}
		return root;
	}
	private static RectTransform createRectOnlyItemTemplate(RectTransform parent)
	{
		RectTransform root = createRect("Shape12", parent, new Vector2(78.0f, 78.0f), Vector3.zero);
		createRect("Background", root, new Vector2(78.0f, 78.0f), Vector3.zero);
		RectTransform content = createRect("ContentLayer", root, new Vector2(78.0f, 78.0f), Vector3.zero);
		createRect("Icon", content, new Vector2(54.0f, 54.0f), new Vector3(0.0f, 4.0f, 0.0f));
		createRect("QualityFrame", content, new Vector2(62.0f, 62.0f), new Vector3(0.0f, 4.0f, 0.0f));
		RectTransform state = createRect("StateLayer", content, new Vector2(78.0f, 78.0f), Vector3.zero);
		createRect("Bind", state, new Vector2(15.0f, 15.0f), new Vector3(-24.0f, 24.0f, 0.0f));
		createRect("Lock", state, new Vector2(15.0f, 15.0f), new Vector3(24.0f, 24.0f, 0.0f));
		RectTransform textLayer = createRect("TextLayer", content, new Vector2(78.0f, 78.0f), Vector3.zero);
		createRect("Count", textLayer, new Vector2(42.0f, 18.0f), new Vector3(15.0f, -25.0f, 0.0f));
		createRect("Level", textLayer, new Vector2(30.0f, 18.0f), new Vector3(-20.0f, -25.0f, 0.0f));
		createRect("Selected", root, new Vector2(68.0f, 68.0f), Vector3.zero);
		return root;
	}
	private static RectTransform createComponentAnatomyTemplate(RectTransform parent, string name, bool addImages, bool addTexts, bool addVisibility)
	{
		RectTransform root = createRectOnlyItemTemplate(parent);
		root.name = name;
		if (addVisibility)
		{
			root.gameObject.AddComponent<FastUIVisibility>();
		}
		if (addImages)
		{
			addAnatomyComponent<FastRawImage>(root, "Background");
			addAnatomyComponent<FastRawImage>(root, "ContentLayer/Icon");
			addAnatomyComponent<FastRawImage>(root, "ContentLayer/QualityFrame");
			addAnatomyComponent<FastRawImage>(root, "ContentLayer/StateLayer/Bind");
			addAnatomyComponent<FastRawImage>(root, "ContentLayer/StateLayer/Lock");
			addAnatomyComponent<FastRawImage>(root, "Selected");
		}
		if (addTexts)
		{
			addAnatomyComponent<FastText>(root, "ContentLayer/TextLayer/Count");
			addAnatomyComponent<FastText>(root, "ContentLayer/TextLayer/Level");
		}
		return root;
	}
	private static void addAnatomyComponent<T>(RectTransform root, string path) where T : Component
	{
		Transform target = root.Find(path);
		if (target != null)
		{
			target.gameObject.AddComponent<T>();
		}
	}
	private static IEnumerator validateTemplateShape(Action<object> log, Texture textureA, Texture textureB, TMP_FontAsset font, Material imageMaterial)
	{
		GameObject fastHost = createInactiveTemplateHost("V125_FastTemplateShape");
		GameObject uguiHost = createInactiveTemplateHost("V125_UGUITemplateShape");
		RectTransform fastTemplate = createFastItemTemplate((RectTransform)fastHost.transform, textureA, textureB, font);
		RectTransform uguiTemplate = createUGUIItemTemplate((RectTransform)uguiHost.transform, textureA, textureB, font, imageMaterial);
		int fastRects = fastTemplate.GetComponentsInChildren<RectTransform>(true).Length;
		int uguiRects = uguiTemplate.GetComponentsInChildren<RectTransform>(true).Length;
		int fastImages = fastTemplate.GetComponentsInChildren<FastRawImage>(true).Length;
		int uguiImages = uguiTemplate.GetComponentsInChildren<RawImage>(true).Length;
		int fastTexts = fastTemplate.GetComponentsInChildren<FastText>(true).Length;
		int uguiTexts = uguiTemplate.GetComponentsInChildren<TextMeshProUGUI>(true).Length;
		int fastVisibility = fastTemplate.GetComponentsInChildren<FastUIVisibility>(true).Length;
		int fastGraphics = fastTemplate.GetComponentsInChildren<FastUIRenderElement>(true).Length;
		bool valid = fastRects == uguiRects && fastImages == uguiImages && fastTexts == uguiTexts && fastRects == 12 && fastImages == 6 && fastTexts == 2 && fastVisibility == 1 && fastGraphics == 8;
		log("[V125 ItemClone Shape] Fast Rects=" + fastRects + "/Images=" + fastImages + "/Texts=" + fastTexts + "/Visibility=" + fastVisibility + "/Render=" + fastGraphics + " | UGUI Rects=" + uguiRects + "/Images=" + uguiImages + "/Texts=" + uguiTexts + " | PublicAPI=Template+Parent+Count | Valid=" + valid);
		UnityEngine.Object.Destroy(fastHost);
		UnityEngine.Object.Destroy(uguiHost);
		yield return null;
	}
	private static IEnumerator runSyncLoop(Action<object> log, Transform host, Texture textureA, Texture textureB, TMP_FontAsset font, Material imageMaterial, int sampleCount, bool fastRegression, Action<double, double, double, double> completed)
	{
		CloneSample[] fastSamples = new CloneSample[sampleCount];
		CloneSample[] uguiSamples = new CloneSample[sampleCount];
		for (int sample = 0; sample < sampleCount; ++sample)
		{
			if ((sample & 1) == 0)
			{
				yield return measureFastBaseline(host, textureA, textureB, font, imageMaterial, !fastRegression, value => fastSamples[sample] = value);
				yield return measureUGUI(host, textureA, textureB, font, imageMaterial, !fastRegression, value => uguiSamples[sample] = value);
			}
			else
			{
				yield return measureUGUI(host, textureA, textureB, font, imageMaterial, !fastRegression, value => uguiSamples[sample] = value);
				yield return measureFastBaseline(host, textureA, textureB, font, imageMaterial, !fastRegression, value => fastSamples[sample] = value);
			}
		}
		double fastClone = median(fastSamples, value => value.mCloneMS);
		double uguiClone = median(uguiSamples, value => value.mCloneMS);
		double fastFlush = median(fastSamples, value => value.mFlushMS);
		double uguiFlush = median(uguiSamples, value => value.mFlushMS);
		double fastTotal = median(fastSamples, value => value.mTotalReadyMS);
		double uguiTotal = median(uguiSamples, value => value.mTotalReadyMS);
		log("[V125 ItemClone SyncBaseline Clone2000] Fast=" + fastClone.ToString("F4") + "ms(" + perItemUS(fastClone).ToString("F3") + "us/item) | UGUI=" + uguiClone.ToString("F4") + "ms(" + perItemUS(uguiClone).ToString("F3") + "us/item) | UGUI/Fast=" + ratio(uguiClone, fastClone).ToString("F2") + "x");
		log("[V125 ItemClone SyncBaseline FirstFullFlush] Fast=" + fastFlush.ToString("F4") + "ms | UGUI=" + uguiFlush.ToString("F4") + "ms | UGUI/Fast=" + ratio(uguiFlush, fastFlush).ToString("F2") + "x");
		log("[V125 ItemClone SyncBaseline TotalReady] Fast=" + fastTotal.ToString("F4") + "ms | UGUI=" + uguiTotal.ToString("F4") + "ms | UGUI/Fast=" + ratio(uguiTotal, fastTotal).ToString("F2") + "x | FastValid=" + allValid(fastSamples) + " | UGUIValid=" + allValid(uguiSamples));
		log("[V125 ItemClone SyncBaseline Distribution] FastCloneShare=" + ratio(fastClone, fastTotal).ToString("P1") + " | FastFlushShare=" + ratio(fastFlush, fastTotal).ToString("P1") + " | UGUICloneShare=" + ratio(uguiClone, uguiTotal).ToString("P1") + " | UGUIFlushShare=" + ratio(uguiFlush, uguiTotal).ToString("P1"));
		CloneSample medianFlushSample = getMedianFlushSample(fastSamples);
		logFlushBreakdown(log, "SyncBaseline", medianFlushSample.mFlushMS, medianFlushSample.mFlushStats);
		completed?.Invoke(fastClone, fastTotal, uguiClone, uguiTotal);
	}
	private static IEnumerator runCloneData(Action<object> log, Transform host, Texture textureA, Texture textureB, TMP_FontAsset font, Material imageMaterial, int sampleCount, bool fastRegression,
		double baselineFastClone, double baselineFastTotal, double baselineUGUIClone, double baselineUGUITotal, Action<double, double, double, double> completed)
	{
		DataCloneSample[] fastSamples = new DataCloneSample[sampleCount];
		CloneSample[] uguiSamples = fastRegression ? null : new CloneSample[sampleCount];
		for (int sample = 0; sample < sampleCount; ++sample)
		{
			if (fastRegression)
			{
				yield return measureFastCloneData(host, textureA, textureB, font, imageMaterial, false, value => fastSamples[sample] = value);
				continue;
			}
			if ((sample & 1) == 0)
			{
				yield return measureFastCloneData(host, textureA, textureB, font, imageMaterial, true, value => fastSamples[sample] = value);
				yield return measureUGUI(host, textureA, textureB, font, imageMaterial, true, value => uguiSamples[sample] = value);
			}
			else
			{
				yield return measureUGUI(host, textureA, textureB, font, imageMaterial, true, value => uguiSamples[sample] = value);
				yield return measureFastCloneData(host, textureA, textureB, font, imageMaterial, true, value => fastSamples[sample] = value);
			}
		}
		double clone = medianData(fastSamples, value => value.mCloneMS);
		double flush = medianData(fastSamples, value => value.mFlushMS);
		double total = medianData(fastSamples, value => value.mTotalReadyMS);
		double uguiClone = fastRegression ? baselineUGUIClone : median(uguiSamples, value => value.mCloneMS);
		double uguiTotal = fastRegression ? baselineUGUITotal : median(uguiSamples, value => value.mTotalReadyMS);
		double bulkRegisterMS = medianData(fastSamples, value => value.mBulkRegisterMS);
		int bulkRegisterCount = medianDataInt(fastSamples, value => value.mBulkRegisterCount);
		int bulkRegisterFlushCount = medianDataInt(fastSamples, value => value.mBulkRegisterFlushCount);
		log("[V125 ItemClone FastUtility Clone2000] Fast=" + clone.ToString("F4") + "ms(" + perItemUS(clone).ToString("F3") + "us/item) | BaselineFast=" + baselineFastClone.ToString("F4") + "ms/Improvement=" + percentImprovement(baselineFastClone, clone).ToString("F1") + "% | UGUI=" + uguiClone.ToString("F4") + "ms | UGUI/Fast=" + ratio(uguiClone, clone).ToString("F2") + "x | UGUIReuse=" + fastRegression);
		log("[V125 ItemClone FastUtility BulkRegister] Elements=" + bulkRegisterCount + " | Flushes=" + bulkRegisterFlushCount + " | CPU=" + bulkRegisterMS.ToString("F4") + "ms | ShareOfClone=" + ratio(bulkRegisterMS, clone).ToString("P1") + " | CloneWithoutBulkRegister=" + Math.Max(0.0, clone - bulkRegisterMS).ToString("F4") + "ms");
		log("[V125 ItemClone FastUtility FirstFullFlush] Fast=" + flush.ToString("F4") + "ms");
		log("[V125 ItemClone FastUtility TotalReady] Fast=" + total.ToString("F4") + "ms | BaselineFast=" + baselineFastTotal.ToString("F4") + "ms/Improvement=" + percentImprovement(baselineFastTotal, total).ToString("F1") + "% | UGUI=" + uguiTotal.ToString("F4") + "ms | UGUI/Fast=" + ratio(uguiTotal, total).ToString("F2") + "x | FastValid=" + allDataValid(fastSamples) + " | UGUIValid=" + (fastRegression || allValid(uguiSamples)));
		DataCloneSample medianFlushSample = getMedianFlushSample(fastSamples);
		logFlushBreakdown(log, "FastUtility", medianFlushSample.mFlushMS, medianFlushSample.mFlushStats);
		completed?.Invoke(clone, flush, total, uguiTotal);
	}
	private static IEnumerator runParentSOACloneData(Action<object> log, Transform host, Texture textureA, Texture textureB, TMP_FontAsset font, Material imageMaterial, int sampleCount, bool fastRegression,
		double utilityClone, double utilityFlush, double utilityTotal, double uguiTotal)
	{
		DataCloneSample[] samples = new DataCloneSample[sampleCount];
		for (int sample = 0; sample < sampleCount; ++sample)
		{
			yield return measureFastParentSOACloneData(host, textureA, textureB, font, imageMaterial, !fastRegression, value => samples[sample] = value);
		}
		double clone = medianData(samples, value => value.mCloneMS);
		double flush = medianData(samples, value => value.mFlushMS);
		double total = medianData(samples, value => value.mTotalReadyMS);
		double bulkRegisterMS = medianData(samples, value => value.mBulkRegisterMS);
		int bulkRegisterCount = medianDataInt(samples, value => value.mBulkRegisterCount);
		int bulkRegisterFlushCount = medianDataInt(samples, value => value.mBulkRegisterFlushCount);
		DataCloneSample medianFlushSample = getMedianFlushSample(samples);
		FastUIFrameStats stats = medianFlushSample.mFlushStats;
		bool valid = allDataValid(samples);
		log("[V125 ItemClone ParentSOA Clone2000] Fast=" + clone.ToString("F4") + "ms(" + perItemUS(clone).ToString("F3") + "us/item) | FastUtility=" + utilityClone.ToString("F4") + "ms | Delta=" + (clone - utilityClone).ToString("F4") + "ms | BulkRegister=" + bulkRegisterCount + "/" + bulkRegisterFlushCount + "/" + bulkRegisterMS.ToString("F4") + "ms");
		log("[V125 ItemClone ParentSOA FirstFullFlush] Fast=" + flush.ToString("F4") + "ms | FastUtility=" + utilityFlush.ToString("F4") + "ms | Improvement=" + percentImprovement(utilityFlush, flush).ToString("F1") + "% | Speedup=" + ratio(utilityFlush, flush).ToString("F2") + "x | Batch=" + stats.mBatchCount + " | SOAConverted=" + stats.mSOAConvertedGroupCount + " | Records=" + stats.mSOARecordCount + " | Lanes=" + stats.mSOALaneCount);
		log("[V125 ItemClone ParentSOA TotalReady] Fast=" + total.ToString("F4") + "ms | FastUtility=" + utilityTotal.ToString("F4") + "ms/Improvement=" + percentImprovement(utilityTotal, total).ToString("F1") + "% | UGUI=" + uguiTotal.ToString("F4") + "ms | UGUI/Fast=" + ratio(uguiTotal, total).ToString("F2") + "x | FastValid=" + valid);
		logFlushBreakdown(log, "ParentSOA", medianFlushSample.mFlushMS, stats);
	}
	private static IEnumerator runTransformRangeOpenCompareABDiagnostic(Action<object> log, Transform host, Texture textureA, Texture textureB, TMP_FontAsset font, Material imageMaterial)
	{
		CloneSample legacyA = default;
		CloneSample instanceIDA = default;
		CloneSample instanceIDB = default;
		CloneSample legacyB = default;
		yield return measureTransformRangeOpenCompareSample(host, textureA, textureB, font, imageMaterial, false, value => legacyA = value);
		yield return measureTransformRangeOpenCompareSample(host, textureA, textureB, font, imageMaterial, true, value => instanceIDA = value);
		yield return measureTransformRangeOpenCompareSample(host, textureA, textureB, font, imageMaterial, true, value => instanceIDB = value);
		yield return measureTransformRangeOpenCompareSample(host, textureA, textureB, font, imageMaterial, false, value => legacyB = value);
		double legacyRange = (legacyA.mFlushStats.mDeferredTransformRangeCPUTimeMS + legacyB.mFlushStats.mDeferredTransformRangeCPUTimeMS) * 0.5;
		double instanceIDRange = (instanceIDA.mFlushStats.mDeferredTransformRangeCPUTimeMS + instanceIDB.mFlushStats.mDeferredTransformRangeCPUTimeMS) * 0.5;
		double legacyBuild = (legacyA.mFlushStats.mTransformRangeBuildCPUTimeMS + legacyB.mFlushStats.mTransformRangeBuildCPUTimeMS) * 0.5;
		double instanceIDBuild = (instanceIDA.mFlushStats.mTransformRangeBuildCPUTimeMS + instanceIDB.mFlushStats.mTransformRangeBuildCPUTimeMS) * 0.5;
		double legacyFlush = (legacyA.mFlushMS + legacyB.mFlushMS) * 0.5;
		double instanceIDFlush = (instanceIDA.mFlushMS + instanceIDB.mFlushMS) * 0.5;
		bool countsMatch = transformRangeCountsMatch(legacyA.mFlushStats, legacyB.mFlushStats) && transformRangeCountsMatch(legacyA.mFlushStats, instanceIDA.mFlushStats) && transformRangeCountsMatch(legacyA.mFlushStats, instanceIDB.mFlushStats);
		bool hashesValid = legacyA.mVertexHashValid && legacyB.mVertexHashValid && instanceIDA.mVertexHashValid && instanceIDB.mVertexHashValid;
		bool hashMatch = hashesValid && legacyA.mVertexHash == legacyB.mVertexHash && legacyA.mVertexHash == instanceIDA.mVertexHash && legacyA.mVertexHash == instanceIDB.mVertexHash;
		bool vertexCountMatch = legacyA.mLogicalVertexCount == legacyB.mLogicalVertexCount && legacyA.mLogicalVertexCount == instanceIDA.mLogicalVertexCount && legacyA.mLogicalVertexCount == instanceIDB.mLogicalVertexCount;
		bool valid = legacyA.mValid && legacyB.mValid && instanceIDA.mValid && instanceIDB.mValid && countsMatch && hashMatch && vertexCountMatch;
		log("[V252 Transform Range Open Compare A/B] FormalBenchmark=False | Order=Legacy-InstanceID-InstanceID-Legacy" +
			" | Flush=" + legacyFlush.ToString("F4") + "->" + instanceIDFlush.ToString("F4") + "ms/Improve=" + percentImprovement(legacyFlush, instanceIDFlush).ToString("F1") + "%" +
			" | Range=" + legacyRange.ToString("F4") + "->" + instanceIDRange.ToString("F4") + "ms/Improve=" + percentImprovement(legacyRange, instanceIDRange).ToString("F1") + "%" +
			" | Build=" + legacyBuild.ToString("F4") + "->" + instanceIDBuild.ToString("F4") + "ms/Improve=" + percentImprovement(legacyBuild, instanceIDBuild).ToString("F1") + "%" +
			" | Reserve=" + ((legacyA.mFlushStats.mTransformRangeReserveCPUTimeMS + legacyB.mFlushStats.mTransformRangeReserveCPUTimeMS) * 0.5).ToString("F4") + "->" + ((instanceIDA.mFlushStats.mTransformRangeReserveCPUTimeMS + instanceIDB.mFlushStats.mTransformRangeReserveCPUTimeMS) * 0.5).ToString("F4") + "ms" +
			" | Apply=" + ((legacyA.mFlushStats.mTransformRangeApplyCPUTimeMS + legacyB.mFlushStats.mTransformRangeApplyCPUTimeMS) * 0.5).ToString("F4") + "->" + ((instanceIDA.mFlushStats.mTransformRangeApplyCPUTimeMS + instanceIDB.mFlushStats.mTransformRangeApplyCPUTimeMS) * 0.5).ToString("F4") + "ms" +
			" | Count=ParentStep" + instanceIDA.mFlushStats.mTransformRangeResolveParentStepCount + "/OpenCompare" + instanceIDA.mFlushStats.mTransformRangeOpenDepthCompareCount + "/NodeAdd" + instanceIDA.mFlushStats.mTransformRangeNodeAddCount + "/MaxDepth" + instanceIDA.mFlushStats.mTransformRangeMaxOpenDepth + "/Match" + countsMatch +
			" | VertexHash=" + (hashesValid ? (hashMatch ? "Match" : "Mismatch") : "Invalid") + "/0x" + instanceIDA.mVertexHash.ToString("X16") + " | LogicalVertices=" + instanceIDA.mLogicalVertexCount + " | Valid=" + valid);
	}
	private static IEnumerator runTransformRangeBuildBreakdownDiagnostic(Action<object> log, Transform host, Texture textureA, Texture textureB, TMP_FontAsset font, Material imageMaterial)
	{
		bool previousCompare = FastUITransformRangeSystem.isInstanceIDOpenCompareEnabled();
		bool previousDetail = FastUITransformRangeSystem.isDetailedBuildBreakdownEnabled();
		FastUITransformRangeSystem.setInstanceIDOpenCompareEnabled(true);
		FastUITransformRangeSystem.setDetailedBuildBreakdownEnabled(true);
		CloneSample sample = default;
		yield return measureFastBaseline(host, textureA, textureB, font, imageMaterial, false, value => sample = value, false, true, true, false);
		FastUITransformRangeSystem.setDetailedBuildBreakdownEnabled(previousDetail);
		FastUITransformRangeSystem.setInstanceIDOpenCompareEnabled(previousCompare);
		FastUIFrameStats stats = sample.mFlushStats;
		double pathOther = Math.Max(0.0, stats.mTransformRangeDetailPathAddCPUTimeMS - stats.mTransformRangeDetailNodeMapAddCPUTimeMS - stats.mTransformRangeDetailNodeECSAddCPUTimeMS - stats.mTransformRangeDetailOpenStackAddCPUTimeMS);
		double known = stats.mTransformRangeDetailResolveCPUTimeMS + stats.mTransformRangeDetailCloseCPUTimeMS + stats.mTransformRangeDetailPathAddCPUTimeMS + stats.mTransformRangeDetailElementMapCPUTimeMS;
		double residual = Math.Max(0.0, stats.mTransformRangeBuildCPUTimeMS - known);
		log("[V252 Transform Range Build Breakdown] FormalBenchmark=False | DetailTiming=True | AbsoluteDoNotCompareToFormal=True | Build=" + stats.mTransformRangeBuildCPUTimeMS.ToString("F4") + "ms" +
			" | Resolve=" + stats.mTransformRangeDetailResolveCPUTimeMS.ToString("F4") + "ms" +
			" | Close=" + stats.mTransformRangeDetailCloseCPUTimeMS.ToString("F4") + "ms" +
			" | PathAdd=" + stats.mTransformRangeDetailPathAddCPUTimeMS.ToString("F4") + "ms(NodeMap=" + stats.mTransformRangeDetailNodeMapAddCPUTimeMS.ToString("F4") + "/NodeECS=" + stats.mTransformRangeDetailNodeECSAddCPUTimeMS.ToString("F4") + "/OpenStack=" + stats.mTransformRangeDetailOpenStackAddCPUTimeMS.ToString("F4") + "/Other=" + pathOther.ToString("F4") + ")" +
			" | ElementMap=" + stats.mTransformRangeDetailElementMapCPUTimeMS.ToString("F4") + "ms | Residual=" + residual.ToString("F4") + "ms" +
			" | Count=ParentStep" + stats.mTransformRangeResolveParentStepCount + "/OpenCompare" + stats.mTransformRangeOpenDepthCompareCount + "/NodeAdd" + stats.mTransformRangeNodeAddCount + "/NodeClose" + stats.mTransformRangeCloseNodeCount + "/ElementMap" + stats.mTransformRangeElementMapCount + "/MaxDepth" + stats.mTransformRangeMaxOpenDepth +
			" | VertexHash=" + (sample.mVertexHashValid ? "0x" + sample.mVertexHash.ToString("X16") : "Invalid") + "/LogicalVertices=" + sample.mLogicalVertexCount + " | Valid=" + sample.mValid);
	}
	private static IEnumerator measureTransformRangeOpenCompareSample(Transform host, Texture textureA, Texture textureB, TMP_FontAsset font, Material imageMaterial, bool instanceIDEnabled, Action<CloneSample> completed)
	{
		bool previous = FastUITransformRangeSystem.isInstanceIDOpenCompareEnabled();
		FastUITransformRangeSystem.setInstanceIDOpenCompareEnabled(instanceIDEnabled);
		CloneSample sample = default;
		yield return measureFastBaseline(host, textureA, textureB, font, imageMaterial, false, value => sample = value, false, true, true, false);
		FastUITransformRangeSystem.setInstanceIDOpenCompareEnabled(previous);
		completed?.Invoke(sample);
	}
	private static bool transformRangeCountsMatch(FastUIFrameStats a, FastUIFrameStats b)
	{
		return a.mTransformRangeResolveParentStepCount == b.mTransformRangeResolveParentStepCount && a.mTransformRangeOpenDepthCompareCount == b.mTransformRangeOpenDepthCompareCount && a.mTransformRangeNodeAddCount == b.mTransformRangeNodeAddCount && a.mTransformRangeCloseNodeCount == b.mTransformRangeCloseNodeCount && a.mTransformRangeElementMapCount == b.mTransformRangeElementMapCount && a.mTransformRangeMaxOpenDepth == b.mTransformRangeMaxOpenDepth;
	}
	private static IEnumerator runInitialSimpleQuadABDiagnostic(Action<object> log, Transform host, Texture textureA, Texture textureB, TMP_FontAsset font, Material imageMaterial)
	{
		DataCloneSample legacyA = default;
		DataCloneSample batchA = default;
		DataCloneSample batchB = default;
		DataCloneSample legacyB = default;
		// A-B-B-A抵消同一轮设备温度、Glyph/Allocator缓存和测试顺序偏差。四个样本全部开启相同Dirty计时。
		yield return measureFastCloneData(host, textureA, textureB, font, imageMaterial, false, value => legacyA = value, true, false, true);
		yield return measureFastCloneData(host, textureA, textureB, font, imageMaterial, false, value => batchA = value, true, true, true);
		yield return measureFastCloneData(host, textureA, textureB, font, imageMaterial, false, value => batchB = value, true, true, true);
		yield return measureFastCloneData(host, textureA, textureB, font, imageMaterial, false, value => legacyB = value, true, false, true);
		double legacyFlush = (legacyA.mFlushMS + legacyB.mFlushMS) * 0.5;
		double batchFlush = (batchA.mFlushMS + batchB.mFlushMS) * 0.5;
		double legacyDirty = (legacyA.mFlushStats.mDirtyProcessStageCPUTimeMS + legacyB.mFlushStats.mDirtyProcessStageCPUTimeMS) * 0.5;
		double batchDirty = (batchA.mFlushStats.mDirtyProcessStageCPUTimeMS + batchB.mFlushStats.mDirtyProcessStageCPUTimeMS) * 0.5;
		double legacyQuad = (legacyA.mFlushStats.mDirtySimpleQuadGeometryCPUTimeMS + legacyB.mFlushStats.mDirtySimpleQuadGeometryCPUTimeMS) * 0.5;
		double batchQuad = (batchA.mFlushStats.mDirtySimpleQuadGeometryCPUTimeMS + batchB.mFlushStats.mDirtySimpleQuadGeometryCPUTimeMS) * 0.5;
		bool hashesValid = legacyA.mVertexHashValid && legacyB.mVertexHashValid && batchA.mVertexHashValid && batchB.mVertexHashValid;
		bool hashMatch = hashesValid && legacyA.mVertexHash == legacyB.mVertexHash && legacyA.mVertexHash == batchA.mVertexHash && legacyA.mVertexHash == batchB.mVertexHash;
		bool vertexCountMatch = legacyA.mLogicalVertexCount == legacyB.mLogicalVertexCount && legacyA.mLogicalVertexCount == batchA.mLogicalVertexCount && legacyA.mLogicalVertexCount == batchB.mLogicalVertexCount;
		double legacyResidual = (getDirtyBuildResidual(legacyA.mFlushStats) + getDirtyBuildResidual(legacyB.mFlushStats)) * 0.5;
		double batchResidual = (getDirtyBuildResidual(batchA.mFlushStats) + getDirtyBuildResidual(batchB.mFlushStats)) * 0.5;
		double batchPartition = (batchA.mFlushStats.mInitialSimpleQuadPartitionCPUTimeMS + batchB.mFlushStats.mInitialSimpleQuadPartitionCPUTimeMS) * 0.5;
		bool partitionValid = batchA.mFlushStats.mInitialSimpleQuadPartitionScanCount == sCloneCount * 8 && batchB.mFlushStats.mInitialSimpleQuadPartitionScanCount == sCloneCount * 8 &&
			batchA.mFlushStats.mInitialSimpleQuadRemainingDirtyCount == sCloneCount * 2 && batchB.mFlushStats.mInitialSimpleQuadRemainingDirtyCount == sCloneCount * 2;
		bool valid = legacyA.mValid && legacyB.mValid && batchA.mValid && batchB.mValid && hashMatch && vertexCountMatch && partitionValid;
		log("[V252 Initial Quad Batch A/B] FormalBenchmark=False | Order=Legacy-Batch-Batch-Legacy" +
			" | Flush=" + legacyFlush.ToString("F4") + "->" + batchFlush.ToString("F4") + "ms/Improve=" + percentImprovement(legacyFlush, batchFlush).ToString("F1") + "%" +
			" | Dirty=" + legacyDirty.ToString("F4") + "->" + batchDirty.ToString("F4") + "ms/Improve=" + percentImprovement(legacyDirty, batchDirty).ToString("F1") + "%" +
			" | Quad=" + legacyQuad.ToString("F4") + "->" + batchQuad.ToString("F4") + "ms/Improve=" + percentImprovement(legacyQuad, batchQuad).ToString("F1") + "%" +
			" | Residual=" + legacyResidual.ToString("F4") + "->" + batchResidual.ToString("F4") + "ms" +
			" | Partition=" + batchPartition.ToString("F4") + "ms/Scan=" + batchA.mFlushStats.mInitialSimpleQuadPartitionScanCount + "/Remain=" + batchA.mFlushStats.mInitialSimpleQuadRemainingDirtyCount + "/Valid=" + partitionValid +
			" | BatchBuilt=" + batchA.mFlushStats.mInitialSimpleQuadBatchElementCount + "/" + batchB.mFlushStats.mInitialSimpleQuadBatchElementCount +
			" | LegacyBuilt=" + legacyA.mFlushStats.mInitialSimpleQuadBatchElementCount + "/" + legacyB.mFlushStats.mInitialSimpleQuadBatchElementCount +
			" | VertexHash=" + (hashesValid ? (hashMatch ? "Match" : "Mismatch") : "Invalid") + "/0x" + batchA.mVertexHash.ToString("X16") +
			" | LogicalVertices=" + batchA.mLogicalVertexCount + " | Valid=" + valid);
		logDirtyStageBreakdown(log, "QuadBatchAB.LegacyA", legacyA.mFlushStats);
		logDirtyStageBreakdown(log, "QuadBatchAB.BatchA", batchA.mFlushStats);
		logDirtyStageBreakdown(log, "QuadBatchAB.BatchB", batchB.mFlushStats);
		logDirtyStageBreakdown(log, "QuadBatchAB.LegacyB", legacyB.mFlushStats);
	}
	private static IEnumerator runRuntimeSimpleQuadABDiagnostic(Action<object> log, Transform host, Texture textureA, Texture textureB, TMP_FontAsset font, Material imageMaterial)
	{
		GameObject canvasRoot = createFastCanvasRoot(host, imageMaterial, out FastCanvas canvas, out RectTransform content);
		GameObject templateHost = createInactiveTemplateHost("V197_RuntimeQuadBatchTemplateHost");
		RectTransform template = createFastItemTemplate((RectTransform)templateHost.transform, textureA, textureB, font);
		template.gameObject.SetActive(true);
		canvas.flushFrameNow();
		FastUICloneUtility.instantiate(template.gameObject, content, sCloneCount);
		canvas.flushFrameNow();
		FastUIRenderElement[] elements = content.GetComponentsInChildren<FastUIRenderElement>(true);
		bool previousBreakdown = canvas.isDirtyStageBreakdownEnabled();
		bool previousRuntimeBatch = canvas.isRuntimeSimpleQuadBatchEnabled();
		bool previousRuntimeQuadCachedState = canvas.isRuntimeSimpleQuadCachedLocalStateEnabled();
		bool previousRuntimeQuadParentTransformReuse = canvas.isRuntimeSimpleQuadParentTransformReuseEnabled();
		bool previousRuntimeQuadDirectCachedGeometry = canvas.isRuntimeSimpleQuadDirectCachedGeometryEnabled();
		canvas.setRuntimeSimpleQuadDirectCachedGeometryEnabled(false);
		canvas.setRuntimeSimpleQuadParentTransformReuseEnabled(false);
		canvas.setDirtyStageBreakdownEnabled(true);
		RuntimeQuadSample legacyA = measureRuntimeSimpleQuadGeometrySample(canvas, elements, false, false);
		RuntimeQuadSample batchA = measureRuntimeSimpleQuadGeometrySample(canvas, elements, true, false);
		RuntimeQuadSample batchB = measureRuntimeSimpleQuadGeometrySample(canvas, elements, true, false);
		RuntimeQuadSample legacyB = measureRuntimeSimpleQuadGeometrySample(canvas, elements, false, false);
		double legacyFlush = (legacyA.mFlushMS + legacyB.mFlushMS) * 0.5;
		double batchFlush = (batchA.mFlushMS + batchB.mFlushMS) * 0.5;
		double legacyDirty = (legacyA.mFlushStats.mDirtyProcessStageCPUTimeMS + legacyB.mFlushStats.mDirtyProcessStageCPUTimeMS) * 0.5;
		double batchDirty = (batchA.mFlushStats.mDirtyProcessStageCPUTimeMS + batchB.mFlushStats.mDirtyProcessStageCPUTimeMS) * 0.5;
		double legacyQuad = (legacyA.mFlushStats.mDirtySimpleQuadGeometryCPUTimeMS + legacyB.mFlushStats.mDirtySimpleQuadGeometryCPUTimeMS) * 0.5;
		double batchQuad = (batchA.mFlushStats.mDirtySimpleQuadGeometryCPUTimeMS + batchB.mFlushStats.mDirtySimpleQuadGeometryCPUTimeMS) * 0.5;
		double batchCPU = (batchA.mFlushStats.mRuntimeSimpleQuadBatchCPUTimeMS + batchB.mFlushStats.mRuntimeSimpleQuadBatchCPUTimeMS) * 0.5;
		double partitionCPU = (batchA.mFlushStats.mRuntimeSimpleQuadPartitionCPUTimeMS + batchB.mFlushStats.mRuntimeSimpleQuadPartitionCPUTimeMS) * 0.5;
		bool hashesValid = legacyA.mVertexHashValid && legacyB.mVertexHashValid && batchA.mVertexHashValid && batchB.mVertexHashValid;
		bool hashMatch = hashesValid && legacyA.mVertexHash == legacyB.mVertexHash && legacyA.mVertexHash == batchA.mVertexHash && legacyA.mVertexHash == batchB.mVertexHash;
		bool vertexCountMatch = legacyA.mLogicalVertexCount == legacyB.mLogicalVertexCount && legacyA.mLogicalVertexCount == batchA.mLogicalVertexCount && legacyA.mLogicalVertexCount == batchB.mLogicalVertexCount;
		int expectedQuadCount = sCloneCount * 6;
		bool batchCountValid = batchA.mFlushStats.mRuntimeSimpleQuadBatchElementCount == expectedQuadCount && batchB.mFlushStats.mRuntimeSimpleQuadBatchElementCount == expectedQuadCount &&
			legacyA.mFlushStats.mRuntimeSimpleQuadBatchElementCount == 0 && legacyB.mFlushStats.mRuntimeSimpleQuadBatchElementCount == 0 &&
			batchA.mFlushStats.mRuntimeSimpleQuadBatchFallbackCount == 0 && batchB.mFlushStats.mRuntimeSimpleQuadBatchFallbackCount == 0;
		bool valid = hashMatch && vertexCountMatch && batchCountValid;
		log("[V252 Runtime Quad Batch A/B] FormalBenchmark=False | Order=Legacy-Batch-Batch-Legacy" +
			" | Flush=" + legacyFlush.ToString("F4") + "->" + batchFlush.ToString("F4") + "ms/Improve=" + percentImprovement(legacyFlush, batchFlush).ToString("F1") + "%" +
			" | Dirty=" + legacyDirty.ToString("F4") + "->" + batchDirty.ToString("F4") + "ms/Improve=" + percentImprovement(legacyDirty, batchDirty).ToString("F1") + "%" +
			" | Quad=" + legacyQuad.ToString("F4") + "->" + batchQuad.ToString("F4") + "ms/Improve=" + percentImprovement(legacyQuad, batchQuad).ToString("F1") + "%" +
			" | BatchCPU=" + batchCPU.ToString("F4") + "ms | Partition=" + partitionCPU.ToString("F4") + "ms" +
			" | Built=" + batchA.mFlushStats.mRuntimeSimpleQuadBatchElementCount + "/" + batchB.mFlushStats.mRuntimeSimpleQuadBatchElementCount +
			" | Remain=" + batchA.mFlushStats.mRuntimeSimpleQuadRemainingDirtyCount + "/" + batchB.mFlushStats.mRuntimeSimpleQuadRemainingDirtyCount +
			" | Fallback=" + batchA.mFlushStats.mRuntimeSimpleQuadBatchFallbackCount + "/" + batchB.mFlushStats.mRuntimeSimpleQuadBatchFallbackCount +
			" | VertexHash=" + (hashesValid ? (hashMatch ? "Match" : "Mismatch") : "Invalid") + "/0x" + batchA.mVertexHash.ToString("X16") +
			" | LogicalVertices=" + batchA.mLogicalVertexCount + " | Valid=" + valid);
		logDirtyStageBreakdown(log, "RuntimeQuadAB.LegacyA", legacyA.mFlushStats);
		logDirtyStageBreakdown(log, "RuntimeQuadAB.BatchA", batchA.mFlushStats);
		logDirtyStageBreakdown(log, "RuntimeQuadAB.BatchB", batchB.mFlushStats);
		logDirtyStageBreakdown(log, "RuntimeQuadAB.LegacyB", legacyB.mFlushStats);
		prepareRuntimeSimpleQuadCachedStateValidation(elements);
		RuntimeQuadSample quadStateLegacyA = measureRuntimeSimpleQuadGeometrySample(canvas, elements, true, false);
		prepareRuntimeSimpleQuadCachedStateValidation(elements);
		RuntimeQuadSample quadStateCachedA = measureRuntimeSimpleQuadGeometrySample(canvas, elements, true, true);
		prepareRuntimeSimpleQuadCachedStateValidation(elements);
		RuntimeQuadSample quadStateCachedB = measureRuntimeSimpleQuadGeometrySample(canvas, elements, true, true);
		prepareRuntimeSimpleQuadCachedStateValidation(elements);
		RuntimeQuadSample quadStateLegacyB = measureRuntimeSimpleQuadGeometrySample(canvas, elements, true, false);
		logRuntimeSimpleQuadCachedStateAB(log, quadStateLegacyA, quadStateCachedA, quadStateCachedB, quadStateLegacyB, sCloneCount * 6);
		canvas.setRuntimeSimpleQuadCachedLocalStateEnabled(true);
		canvas.setDirtyStageBreakdownEnabled(false);
		RuntimeQuadSample parentLegacyA = measureRuntimeSimpleQuadParentTransformReuseSample(canvas, elements, false);
		RuntimeQuadSample parentReuseA = measureRuntimeSimpleQuadParentTransformReuseSample(canvas, elements, true);
		RuntimeQuadSample parentReuseB = measureRuntimeSimpleQuadParentTransformReuseSample(canvas, elements, true);
		RuntimeQuadSample parentLegacyB = measureRuntimeSimpleQuadParentTransformReuseSample(canvas, elements, false);
		logRuntimeSimpleQuadParentTransformReuseAB(log, parentLegacyA, parentReuseA, parentReuseB, parentLegacyB, sCloneCount * 6);
		canvas.setRuntimeSimpleQuadParentTransformReuseEnabled(true);
		RuntimeQuadSample geometryDispatchLegacyA = measureRuntimeSimpleQuadDirectCachedGeometrySample(canvas, elements, false);
		RuntimeQuadSample geometryDispatchDirectA = measureRuntimeSimpleQuadDirectCachedGeometrySample(canvas, elements, true);
		RuntimeQuadSample geometryDispatchDirectB = measureRuntimeSimpleQuadDirectCachedGeometrySample(canvas, elements, true);
		RuntimeQuadSample geometryDispatchLegacyB = measureRuntimeSimpleQuadDirectCachedGeometrySample(canvas, elements, false);
		logRuntimeSimpleQuadDirectCachedGeometryAB(log, geometryDispatchLegacyA, geometryDispatchDirectA, geometryDispatchDirectB, geometryDispatchLegacyB, sCloneCount * 6);
		canvas.setDirtyStageBreakdownEnabled(true);
		canvas.setRuntimeSimpleQuadDirectCachedGeometryEnabled(previousRuntimeQuadDirectCachedGeometry);
		canvas.setRuntimeSimpleQuadParentTransformReuseEnabled(previousRuntimeQuadParentTransformReuse);
		canvas.setRuntimeSimpleQuadCachedLocalStateEnabled(previousRuntimeQuadCachedState);
		canvas.setRuntimeSimpleQuadBatchEnabled(previousRuntimeBatch);
		canvas.setDirtyStageBreakdownEnabled(previousBreakdown);
		FastText[] texts = content.GetComponentsInChildren<FastText>(true);
		bool previousTextCachedState = canvas.isRuntimeSimpleTextCachedLocalStateBatchEnabled();
		bool previousTextCachedRect = canvas.isRuntimeSimpleTextCachedRectAlignmentEnabled();
		bool previousTextCachedMatrix = canvas.isRuntimeSimpleTextCachedGeometryMatrixEnabled();
		bool previousTextAxisAlignedApply = canvas.isRuntimeSimpleTextAxisAlignedApplyEnabled();
		// 旧Text A/B保持历史GeneralAffine Apply语义，V204只在自己的A/B中切换新FastPath。
		canvas.setRuntimeSimpleTextAxisAlignedApplyEnabled(false);
		RuntimeTextCachedStateSample textLegacyA = measureRuntimeTextCachedStateSample(canvas, texts, false, false);
		RuntimeTextCachedStateSample textBatchA = measureRuntimeTextCachedStateSample(canvas, texts, true, false);
		RuntimeTextCachedStateSample textBatchB = measureRuntimeTextCachedStateSample(canvas, texts, true, false);
		RuntimeTextCachedStateSample textLegacyB = measureRuntimeTextCachedStateSample(canvas, texts, false, false);
		logRuntimeTextCachedStateAB(log, textLegacyA, textBatchA, textBatchB, textLegacyB, texts.Length);
		RuntimeTextCachedStateSample rectLegacyA = measureRuntimeTextCachedStateSample(canvas, texts, true, false);
		RuntimeTextCachedStateSample rectBatchA = measureRuntimeTextCachedStateSample(canvas, texts, true, true);
		RuntimeTextCachedStateSample rectBatchB = measureRuntimeTextCachedStateSample(canvas, texts, true, true);
		RuntimeTextCachedStateSample rectLegacyB = measureRuntimeTextCachedStateSample(canvas, texts, true, false);
		logRuntimeTextCachedRectAB(log, rectLegacyA, rectBatchA, rectBatchB, rectLegacyB, texts.Length);
		RuntimeTextCachedStateSample matrixLegacyA = measureRuntimeTextCachedMatrixSample(canvas, texts, false);
		RuntimeTextCachedStateSample matrixBatchA = measureRuntimeTextCachedMatrixSample(canvas, texts, true);
		RuntimeTextCachedStateSample matrixBatchB = measureRuntimeTextCachedMatrixSample(canvas, texts, true);
		RuntimeTextCachedStateSample matrixLegacyB = measureRuntimeTextCachedMatrixSample(canvas, texts, false);
		logRuntimeTextCachedMatrixAB(log, matrixLegacyA, matrixBatchA, matrixBatchB, matrixLegacyB, texts.Length);
		bool previousNumberMetricCache = FastText.isSimpleNumberMetricCacheEnabled();
		RuntimeTextCachedStateSample numberMetricLegacyA = measureRuntimeTextNumberMetricCacheSample(canvas, texts, false);
		RuntimeTextCachedStateSample numberMetricCachedA = measureRuntimeTextNumberMetricCacheSample(canvas, texts, true);
		RuntimeTextCachedStateSample numberMetricCachedB = measureRuntimeTextNumberMetricCacheSample(canvas, texts, true);
		RuntimeTextCachedStateSample numberMetricLegacyB = measureRuntimeTextNumberMetricCacheSample(canvas, texts, false);
		logRuntimeTextNumberMetricCacheAB(log, numberMetricLegacyA, numberMetricCachedA, numberMetricCachedB, numberMetricLegacyB, texts.Length);
		FastText.setSimpleNumberMetricCacheEnabled(previousNumberMetricCache);
		RuntimeTextCachedStateSample axisGeneralA = measureRuntimeTextAxisAlignedApplySample(canvas, texts, false);
		RuntimeTextCachedStateSample axisFastA = measureRuntimeTextAxisAlignedApplySample(canvas, texts, true);
		RuntimeTextCachedStateSample axisFastB = measureRuntimeTextAxisAlignedApplySample(canvas, texts, true);
		RuntimeTextCachedStateSample axisGeneralB = measureRuntimeTextAxisAlignedApplySample(canvas, texts, false);
		logRuntimeTextAxisAlignedApplyAB(log, axisGeneralA, axisFastA, axisFastB, axisGeneralB, texts.Length);
		canvas.setRuntimeSimpleTextAxisAlignedApplyEnabled(previousTextAxisAlignedApply);
		canvas.setRuntimeSimpleTextCachedLocalStateBatchEnabled(previousTextCachedState);
		canvas.setRuntimeSimpleTextCachedRectAlignmentEnabled(previousTextCachedRect);
		canvas.setRuntimeSimpleTextCachedGeometryMatrixEnabled(previousTextCachedMatrix);
		UnityEngine.Object.Destroy(canvasRoot);
		UnityEngine.Object.Destroy(templateHost);
		yield return null;
	}
	private static RuntimeTextCachedStateSample measureRuntimeTextCachedStateSample(FastCanvas canvas, FastText[] texts, bool cachedStateEnabled, bool cachedRectEnabled)
	{
		canvas.setRuntimeSimpleTextCachedLocalStateBatchEnabled(cachedStateEnabled);
		canvas.setRuntimeSimpleTextCachedRectAlignmentEnabled(cachedRectEnabled);
		canvas.setRuntimeSimpleTextCachedGeometryMatrixEnabled(false);
		for (int i = 0; i < texts.Length; ++i)
		{
			FastText text = texts[i];
			if (text == null || text.getCanvas() != canvas || text.getVertexSlot() < 0) { continue; }
			RectTransform rect = text.getRectTransform();
			Vector3 position = rect.localPosition;
			text.setLocalPosition(position + new Vector3(0.25f, 0.0f, 0.0f));
			text.setLocalPosition(position);
			text.setText("77");
			text.setText("99");
		}
		long start = Stopwatch.GetTimestamp();
		FastUIFrameStats stats = canvas.flushFrameNow();
		double flushMS = elapsedMS(start);
		bool hashValid = tryCaptureLogicalVertexHash(canvas, out ulong hash, out int logicalVertexCount);
		return new RuntimeTextCachedStateSample { mFlushMS = flushMS, mFlushStats = stats, mVertexHash = hash, mLogicalVertexCount = logicalVertexCount, mVertexHashValid = hashValid };
	}
	private static RuntimeTextCachedStateSample measureRuntimeTextCachedMatrixSample(FastCanvas canvas, FastText[] texts, bool cachedMatrixEnabled)
	{
		canvas.setRuntimeSimpleTextCachedLocalStateBatchEnabled(true);
		canvas.setRuntimeSimpleTextCachedRectAlignmentEnabled(true);
		canvas.setRuntimeSimpleTextCachedGeometryMatrixEnabled(cachedMatrixEnabled);
		for (int i = 0; i < texts.Length; ++i)
		{
			FastText text = texts[i];
			if (text == null || text.getCanvas() != canvas || text.getVertexSlot() < 0) { continue; }
			text.setText("77");
			text.setText("99");
		}
		long start = Stopwatch.GetTimestamp();
		FastUIFrameStats stats = canvas.flushFrameNow();
		double flushMS = elapsedMS(start);
		bool hashValid = tryCaptureLogicalVertexHash(canvas, out ulong hash, out int logicalVertexCount);
		return new RuntimeTextCachedStateSample { mFlushMS = flushMS, mFlushStats = stats, mVertexHash = hash, mLogicalVertexCount = logicalVertexCount, mVertexHashValid = hashValid };
	}
	private static RuntimeTextCachedStateSample measureRuntimeTextAxisAlignedApplySample(FastCanvas canvas, FastText[] texts, bool axisAlignedEnabled)
	{
		canvas.setRuntimeSimpleTextCachedLocalStateBatchEnabled(true);
		canvas.setRuntimeSimpleTextCachedRectAlignmentEnabled(true);
		canvas.setRuntimeSimpleTextCachedGeometryMatrixEnabled(true);
		canvas.setRuntimeSimpleTextAxisAlignedApplyEnabled(axisAlignedEnabled);
		for (int i = 0; i < texts.Length; ++i)
		{
			FastText text = texts[i];
			if (text == null || text.getCanvas() != canvas || text.getVertexSlot() < 0) { continue; }
			text.setText("77");
			text.setText("99");
		}
		long start = Stopwatch.GetTimestamp();
		FastUIFrameStats stats = canvas.flushFrameNow();
		double flushMS = elapsedMS(start);
		bool hashValid = tryCaptureLogicalVertexHash(canvas, out ulong hash, out int logicalVertexCount);
		return new RuntimeTextCachedStateSample { mFlushMS = flushMS, mFlushStats = stats, mVertexHash = hash, mLogicalVertexCount = logicalVertexCount, mVertexHashValid = hashValid };
	}
	private static RuntimeTextCachedStateSample measureRuntimeTextNumberMetricCacheSample(FastCanvas canvas, FastText[] texts, bool metricCacheEnabled)
	{
		FastText.setSimpleNumberMetricCacheEnabled(metricCacheEnabled);
		canvas.setRuntimeSimpleTextCachedLocalStateBatchEnabled(true);
		canvas.setRuntimeSimpleTextCachedRectAlignmentEnabled(true);
		canvas.setRuntimeSimpleTextCachedGeometryMatrixEnabled(true);
		int textCount = 0;
		long mutationStart = Stopwatch.GetTimestamp();
		for (int i = 0; i < texts.Length; ++i)
		{
			FastText text = texts[i];
			if (text == null || text.getCanvas() != canvas || text.getVertexSlot() < 0) { continue; }
			text.setText("77");
			text.setText("99");
			++textCount;
		}
		double mutationMS = elapsedMS(mutationStart);
		long start = Stopwatch.GetTimestamp();
		FastUIFrameStats stats = canvas.flushFrameNow();
		double flushMS = elapsedMS(start);
		bool hashValid = tryCaptureLogicalVertexHash(canvas, out ulong hash, out int logicalVertexCount);
		return new RuntimeTextCachedStateSample { mMutationMS = mutationMS, mFlushMS = flushMS, mFlushStats = stats, mVertexHash = hash, mLogicalVertexCount = logicalVertexCount, mMutationTextCount = textCount, mVertexHashValid = hashValid };
	}
	private static void logRuntimeTextAxisAlignedApplyAB(Action<object> log, RuntimeTextCachedStateSample generalA, RuntimeTextCachedStateSample fastA, RuntimeTextCachedStateSample fastB, RuntimeTextCachedStateSample generalB, int expectedTextCount)
	{
		double generalFlush = (generalA.mFlushMS + generalB.mFlushMS) * 0.5;
		double fastFlush = (fastA.mFlushMS + fastB.mFlushMS) * 0.5;
		double generalDirty = (generalA.mFlushStats.mDirtyProcessStageCPUTimeMS + generalB.mFlushStats.mDirtyProcessStageCPUTimeMS) * 0.5;
		double fastDirty = (fastA.mFlushStats.mDirtyProcessStageCPUTimeMS + fastB.mFlushStats.mDirtyProcessStageCPUTimeMS) * 0.5;
		double generalApply = (generalA.mFlushStats.mSimpleTextBatchApplyCPUTimeMS + generalB.mFlushStats.mSimpleTextBatchApplyCPUTimeMS) * 0.5;
		double fastApply = (fastA.mFlushStats.mSimpleTextBatchApplyCPUTimeMS + fastB.mFlushStats.mSimpleTextBatchApplyCPUTimeMS) * 0.5;
		double fastWork = (fastA.mFlushStats.mSimpleTextBatchAxisAlignedWorkCount + fastB.mFlushStats.mSimpleTextBatchAxisAlignedWorkCount) * 0.5;
		double fastGlyph = (fastA.mFlushStats.mSimpleTextBatchAxisAlignedGlyphCount + fastB.mFlushStats.mSimpleTextBatchAxisAlignedGlyphCount) * 0.5;
		bool hashesValid = generalA.mVertexHashValid && generalB.mVertexHashValid && fastA.mVertexHashValid && fastB.mVertexHashValid;
		bool hashMatch = hashesValid && generalA.mVertexHash == generalB.mVertexHash && generalA.mVertexHash == fastA.mVertexHash && generalA.mVertexHash == fastB.mVertexHash;
		bool vertexCountMatch = generalA.mLogicalVertexCount == generalB.mLogicalVertexCount && generalA.mLogicalVertexCount == fastA.mLogicalVertexCount && generalA.mLogicalVertexCount == fastB.mLogicalVertexCount;
		bool countValid = generalA.mFlushStats.mSimpleTextBatchWorkCount == expectedTextCount && generalB.mFlushStats.mSimpleTextBatchWorkCount == expectedTextCount && fastA.mFlushStats.mSimpleTextBatchWorkCount == expectedTextCount && fastB.mFlushStats.mSimpleTextBatchWorkCount == expectedTextCount;
		bool fastPathValid = generalA.mFlushStats.mSimpleTextBatchAxisAlignedWorkCount == 0 && generalB.mFlushStats.mSimpleTextBatchAxisAlignedWorkCount == 0 && fastA.mFlushStats.mSimpleTextBatchAxisAlignedWorkCount > 0 && fastB.mFlushStats.mSimpleTextBatchAxisAlignedWorkCount > 0 && fastA.mFlushStats.mSimpleTextBatchAxisAlignedWorkCount <= expectedTextCount && fastB.mFlushStats.mSimpleTextBatchAxisAlignedWorkCount <= expectedTextCount;
		bool valid = hashMatch && vertexCountMatch && countValid && fastPathValid;
		double hitRate = expectedTextCount > 0 ? fastWork * 100.0 / expectedTextCount : 0.0;
		log("[V252 Runtime Text Axis Aligned Apply A/B] FormalBenchmark=False | Order=GeneralAffine-AxisAlignedFast-AxisAlignedFast-GeneralAffine" +
			" | Flush=" + generalFlush.ToString("F4") + "->" + fastFlush.ToString("F4") + "ms/Improve=" + percentImprovement(generalFlush, fastFlush).ToString("F1") + "%" +
			" | Dirty=" + generalDirty.ToString("F4") + "->" + fastDirty.ToString("F4") + "ms/Improve=" + percentImprovement(generalDirty, fastDirty).ToString("F1") + "%" +
			" | Apply=" + generalApply.ToString("F4") + "->" + fastApply.ToString("F4") + "ms/Improve=" + percentImprovement(generalApply, fastApply).ToString("F1") + "%" +
			" | AxisWork=" + fastWork.ToString("F1") + "/" + expectedTextCount + "/Hit=" + hitRate.ToString("F1") + "%/Glyph=" + fastGlyph.ToString("F1") + "/FastPathValid=" + fastPathValid +
			" | CountValid=" + countValid + " | VertexHash=" + (hashesValid ? (hashMatch ? "Match" : "Mismatch") : "Invalid") + "/0x" + fastA.mVertexHash.ToString("X16") +
			" | LogicalVertices=" + fastA.mLogicalVertexCount + " | Valid=" + valid);
	}
	private static void logRuntimeTextNumberMetricCacheAB(Action<object> log, RuntimeTextCachedStateSample legacyA, RuntimeTextCachedStateSample cachedA, RuntimeTextCachedStateSample cachedB, RuntimeTextCachedStateSample legacyB, int expectedTextCount)
	{
		double legacyMutation = (legacyA.mMutationMS + legacyB.mMutationMS) * 0.5;
		double cachedMutation = (cachedA.mMutationMS + cachedB.mMutationMS) * 0.5;
		double legacyFlush = (legacyA.mFlushMS + legacyB.mFlushMS) * 0.5;
		double cachedFlush = (cachedA.mFlushMS + cachedB.mFlushMS) * 0.5;
		double legacyDirty = (legacyA.mFlushStats.mDirtyProcessStageCPUTimeMS + legacyB.mFlushStats.mDirtyProcessStageCPUTimeMS) * 0.5;
		double cachedDirty = (cachedA.mFlushStats.mDirtyProcessStageCPUTimeMS + cachedB.mFlushStats.mDirtyProcessStageCPUTimeMS) * 0.5;
		double legacyUVOnly = (legacyA.mFlushStats.mSimpleNumberUVOnlyElementCount + legacyB.mFlushStats.mSimpleNumberUVOnlyElementCount) * 0.5;
		double cachedUVOnly = (cachedA.mFlushStats.mSimpleNumberUVOnlyElementCount + cachedB.mFlushStats.mSimpleNumberUVOnlyElementCount) * 0.5;
		bool hashesValid = legacyA.mVertexHashValid && legacyB.mVertexHashValid && cachedA.mVertexHashValid && cachedB.mVertexHashValid;
		bool hashMatch = hashesValid && legacyA.mVertexHash == legacyB.mVertexHash && legacyA.mVertexHash == cachedA.mVertexHash && legacyA.mVertexHash == cachedB.mVertexHash;
		bool vertexCountMatch = legacyA.mLogicalVertexCount == legacyB.mLogicalVertexCount && legacyA.mLogicalVertexCount == cachedA.mLogicalVertexCount && legacyA.mLogicalVertexCount == cachedB.mLogicalVertexCount;
		bool countValid = legacyA.mMutationTextCount == expectedTextCount && legacyB.mMutationTextCount == expectedTextCount && cachedA.mMutationTextCount == expectedTextCount && cachedB.mMutationTextCount == expectedTextCount;
		bool uvSemanticsMatch = Math.Abs(legacyUVOnly - cachedUVOnly) <= 0.001;
		bool valid = hashMatch && vertexCountMatch && countValid && uvSemanticsMatch;
		log("[V252 Runtime Text Number Metric Cache A/B] FormalBenchmark=False | Order=LegacyMetric-CachedMetric-CachedMetric-LegacyMetric" +
			" | Mutation=" + legacyMutation.ToString("F4") + "->" + cachedMutation.ToString("F4") + "ms/Improve=" + percentImprovement(legacyMutation, cachedMutation).ToString("F1") + "%" +
			" | Flush=" + legacyFlush.ToString("F4") + "->" + cachedFlush.ToString("F4") + "ms" +
			" | Dirty=" + legacyDirty.ToString("F4") + "->" + cachedDirty.ToString("F4") + "ms" +
			" | UVOnly=" + legacyUVOnly.ToString("F1") + "->" + cachedUVOnly.ToString("F1") + "/SemanticsMatch=" + uvSemanticsMatch +
			" | Text=" + expectedTextCount + "/CountValid=" + countValid +
			" | VertexHash=" + (hashesValid ? (hashMatch ? "Match" : "Mismatch") : "Invalid") + "/0x" + cachedA.mVertexHash.ToString("X16") +
			" | LogicalVertices=" + cachedA.mLogicalVertexCount + " | Valid=" + valid);
	}
	private static void logRuntimeTextCachedStateAB(Action<object> log, RuntimeTextCachedStateSample legacyA, RuntimeTextCachedStateSample batchA, RuntimeTextCachedStateSample batchB, RuntimeTextCachedStateSample legacyB, int expectedTextCount)
	{
		double legacyFlush = (legacyA.mFlushMS + legacyB.mFlushMS) * 0.5;
		double batchFlush = (batchA.mFlushMS + batchB.mFlushMS) * 0.5;
		double legacyDirty = (legacyA.mFlushStats.mDirtyProcessStageCPUTimeMS + legacyB.mFlushStats.mDirtyProcessStageCPUTimeMS) * 0.5;
		double batchDirty = (batchA.mFlushStats.mDirtyProcessStageCPUTimeMS + batchB.mFlushStats.mDirtyProcessStageCPUTimeMS) * 0.5;
		double legacyPrepare = (legacyA.mFlushStats.mSimpleTextBatchPrepareCPUTimeMS + legacyB.mFlushStats.mSimpleTextBatchPrepareCPUTimeMS) * 0.5;
		double batchPrepare = (batchA.mFlushStats.mSimpleTextBatchPrepareCPUTimeMS + batchB.mFlushStats.mSimpleTextBatchPrepareCPUTimeMS) * 0.5;
		bool hashesValid = legacyA.mVertexHashValid && legacyB.mVertexHashValid && batchA.mVertexHashValid && batchB.mVertexHashValid;
		bool hashMatch = hashesValid && legacyA.mVertexHash == legacyB.mVertexHash && legacyA.mVertexHash == batchA.mVertexHash && legacyA.mVertexHash == batchB.mVertexHash;
		bool vertexCountMatch = legacyA.mLogicalVertexCount == legacyB.mLogicalVertexCount && legacyA.mLogicalVertexCount == batchA.mLogicalVertexCount && legacyA.mLogicalVertexCount == batchB.mLogicalVertexCount;
		bool countValid = batchA.mFlushStats.mSimpleTextBatchWorkCount == expectedTextCount && batchB.mFlushStats.mSimpleTextBatchWorkCount == expectedTextCount && legacyA.mFlushStats.mSimpleTextBatchWorkCount == expectedTextCount && legacyB.mFlushStats.mSimpleTextBatchWorkCount == expectedTextCount;
		bool valid = hashMatch && vertexCountMatch && countValid;
		log("[V252 Runtime Text Cached State A/B] FormalBenchmark=False | Order=Legacy-Cached-Cached-Legacy" +
			" | Flush=" + legacyFlush.ToString("F4") + "->" + batchFlush.ToString("F4") + "ms/Improve=" + percentImprovement(legacyFlush, batchFlush).ToString("F1") + "%" +
			" | Dirty=" + legacyDirty.ToString("F4") + "->" + batchDirty.ToString("F4") + "ms/Improve=" + percentImprovement(legacyDirty, batchDirty).ToString("F1") + "%" +
			" | Prepare=" + legacyPrepare.ToString("F4") + "->" + batchPrepare.ToString("F4") + "ms/Improve=" + percentImprovement(legacyPrepare, batchPrepare).ToString("F1") + "%" +
			" | Text=" + expectedTextCount + "/CountValid=" + countValid +
			" | VertexHash=" + (hashesValid ? (hashMatch ? "Match" : "Mismatch") : "Invalid") + "/0x" + batchA.mVertexHash.ToString("X16") +
			" | LogicalVertices=" + batchA.mLogicalVertexCount + " | Valid=" + valid);
		logDirtyStageBreakdown(log, "RuntimeTextCachedAB.LegacyA", legacyA.mFlushStats);
		logDirtyStageBreakdown(log, "RuntimeTextCachedAB.CachedA", batchA.mFlushStats);
		logDirtyStageBreakdown(log, "RuntimeTextCachedAB.CachedB", batchB.mFlushStats);
		logDirtyStageBreakdown(log, "RuntimeTextCachedAB.LegacyB", legacyB.mFlushStats);
	}
	private static void logRuntimeTextCachedRectAB(Action<object> log, RuntimeTextCachedStateSample legacyA, RuntimeTextCachedStateSample batchA, RuntimeTextCachedStateSample batchB, RuntimeTextCachedStateSample legacyB, int expectedTextCount)
	{
		double legacyFlush = (legacyA.mFlushMS + legacyB.mFlushMS) * 0.5;
		double batchFlush = (batchA.mFlushMS + batchB.mFlushMS) * 0.5;
		double legacyDirty = (legacyA.mFlushStats.mDirtyProcessStageCPUTimeMS + legacyB.mFlushStats.mDirtyProcessStageCPUTimeMS) * 0.5;
		double batchDirty = (batchA.mFlushStats.mDirtyProcessStageCPUTimeMS + batchB.mFlushStats.mDirtyProcessStageCPUTimeMS) * 0.5;
		double legacyPrepare = (legacyA.mFlushStats.mSimpleTextBatchPrepareCPUTimeMS + legacyB.mFlushStats.mSimpleTextBatchPrepareCPUTimeMS) * 0.5;
		double batchPrepare = (batchA.mFlushStats.mSimpleTextBatchPrepareCPUTimeMS + batchB.mFlushStats.mSimpleTextBatchPrepareCPUTimeMS) * 0.5;
		bool hashesValid = legacyA.mVertexHashValid && legacyB.mVertexHashValid && batchA.mVertexHashValid && batchB.mVertexHashValid;
		bool hashMatch = hashesValid && legacyA.mVertexHash == legacyB.mVertexHash && legacyA.mVertexHash == batchA.mVertexHash && legacyA.mVertexHash == batchB.mVertexHash;
		bool vertexCountMatch = legacyA.mLogicalVertexCount == legacyB.mLogicalVertexCount && legacyA.mLogicalVertexCount == batchA.mLogicalVertexCount && legacyA.mLogicalVertexCount == batchB.mLogicalVertexCount;
		bool countValid = batchA.mFlushStats.mSimpleTextBatchWorkCount == expectedTextCount && batchB.mFlushStats.mSimpleTextBatchWorkCount == expectedTextCount && legacyA.mFlushStats.mSimpleTextBatchWorkCount == expectedTextCount && legacyB.mFlushStats.mSimpleTextBatchWorkCount == expectedTextCount;
		bool valid = hashMatch && vertexCountMatch && countValid;
		log("[V252 Runtime Text Cached Rect A/B] FormalBenchmark=False | Order=RectRead-CachedRect-CachedRect-RectRead" +
			" | Flush=" + legacyFlush.ToString("F4") + "->" + batchFlush.ToString("F4") + "ms/Improve=" + percentImprovement(legacyFlush, batchFlush).ToString("F1") + "%" +
			" | Dirty=" + legacyDirty.ToString("F4") + "->" + batchDirty.ToString("F4") + "ms/Improve=" + percentImprovement(legacyDirty, batchDirty).ToString("F1") + "%" +
			" | Prepare=" + legacyPrepare.ToString("F4") + "->" + batchPrepare.ToString("F4") + "ms/Improve=" + percentImprovement(legacyPrepare, batchPrepare).ToString("F1") + "%" +
			" | Text=" + expectedTextCount + "/CountValid=" + countValid +
			" | VertexHash=" + (hashesValid ? (hashMatch ? "Match" : "Mismatch") : "Invalid") + "/0x" + batchA.mVertexHash.ToString("X16") +
			" | LogicalVertices=" + batchA.mLogicalVertexCount + " | Valid=" + valid);
	}
	private static void logRuntimeTextCachedMatrixAB(Action<object> log, RuntimeTextCachedStateSample legacyA, RuntimeTextCachedStateSample batchA, RuntimeTextCachedStateSample batchB, RuntimeTextCachedStateSample legacyB, int expectedTextCount)
	{
		double legacyFlush = (legacyA.mFlushMS + legacyB.mFlushMS) * 0.5;
		double batchFlush = (batchA.mFlushMS + batchB.mFlushMS) * 0.5;
		double legacyDirty = (legacyA.mFlushStats.mDirtyProcessStageCPUTimeMS + legacyB.mFlushStats.mDirtyProcessStageCPUTimeMS) * 0.5;
		double batchDirty = (batchA.mFlushStats.mDirtyProcessStageCPUTimeMS + batchB.mFlushStats.mDirtyProcessStageCPUTimeMS) * 0.5;
		double legacyPrepare = (legacyA.mFlushStats.mSimpleTextBatchPrepareCPUTimeMS + legacyB.mFlushStats.mSimpleTextBatchPrepareCPUTimeMS) * 0.5;
		double batchPrepare = (batchA.mFlushStats.mSimpleTextBatchPrepareCPUTimeMS + batchB.mFlushStats.mSimpleTextBatchPrepareCPUTimeMS) * 0.5;
		bool hashesValid = legacyA.mVertexHashValid && legacyB.mVertexHashValid && batchA.mVertexHashValid && batchB.mVertexHashValid;
		bool hashMatch = hashesValid && legacyA.mVertexHash == legacyB.mVertexHash && legacyA.mVertexHash == batchA.mVertexHash && legacyA.mVertexHash == batchB.mVertexHash;
		bool vertexCountMatch = legacyA.mLogicalVertexCount == legacyB.mLogicalVertexCount && legacyA.mLogicalVertexCount == batchA.mLogicalVertexCount && legacyA.mLogicalVertexCount == batchB.mLogicalVertexCount;
		bool countValid = batchA.mFlushStats.mSimpleTextBatchWorkCount == expectedTextCount && batchB.mFlushStats.mSimpleTextBatchWorkCount == expectedTextCount && legacyA.mFlushStats.mSimpleTextBatchWorkCount == expectedTextCount && legacyB.mFlushStats.mSimpleTextBatchWorkCount == expectedTextCount;
		bool valid = hashMatch && vertexCountMatch && countValid;
		log("[V252 Runtime Text Cached Matrix A/B] FormalBenchmark=False | Order=MatrixRead-CachedMatrix-CachedMatrix-MatrixRead" +
			" | Flush=" + legacyFlush.ToString("F4") + "->" + batchFlush.ToString("F4") + "ms/Improve=" + percentImprovement(legacyFlush, batchFlush).ToString("F1") + "%" +
			" | Dirty=" + legacyDirty.ToString("F4") + "->" + batchDirty.ToString("F4") + "ms/Improve=" + percentImprovement(legacyDirty, batchDirty).ToString("F1") + "%" +
			" | Prepare=" + legacyPrepare.ToString("F4") + "->" + batchPrepare.ToString("F4") + "ms/Improve=" + percentImprovement(legacyPrepare, batchPrepare).ToString("F1") + "%" +
			" | Text=" + expectedTextCount + "/CountValid=" + countValid +
			" | VertexHash=" + (hashesValid ? (hashMatch ? "Match" : "Mismatch") : "Invalid") + "/0x" + batchA.mVertexHash.ToString("X16") +
			" | LogicalVertices=" + batchA.mLogicalVertexCount + " | Valid=" + valid);
	}
	private static void prepareRuntimeSimpleQuadCachedStateValidation(FastUIRenderElement[] elements)
	{
		for (int i = 0; i < elements.Length; ++i)
		{
			FastUIRenderElement element = elements[i];
			bool eligible = element.getCanvasRenderCount() == 1 && (element is FastRawImage || element is FastImage image && image.getType() == FastUIImageType.Simple && !image.getPreserveAspect());
			if (!eligible) { continue; }
			Vector2 size = element.getSize();
			element.setSize(size + new Vector2(1.0f, 1.0f));
			element.setSize(size);
		}
	}
	private static void logRuntimeSimpleQuadCachedStateAB(Action<object> log, RuntimeQuadSample legacyA, RuntimeQuadSample cachedA, RuntimeQuadSample cachedB, RuntimeQuadSample legacyB, int expectedQuadCount)
	{
		double legacyFlush = (legacyA.mFlushMS + legacyB.mFlushMS) * 0.5;
		double cachedFlush = (cachedA.mFlushMS + cachedB.mFlushMS) * 0.5;
		double legacyDirty = (legacyA.mFlushStats.mDirtyProcessStageCPUTimeMS + legacyB.mFlushStats.mDirtyProcessStageCPUTimeMS) * 0.5;
		double cachedDirty = (cachedA.mFlushStats.mDirtyProcessStageCPUTimeMS + cachedB.mFlushStats.mDirtyProcessStageCPUTimeMS) * 0.5;
		double legacyQuad = (legacyA.mFlushStats.mDirtySimpleQuadGeometryCPUTimeMS + legacyB.mFlushStats.mDirtySimpleQuadGeometryCPUTimeMS) * 0.5;
		double cachedQuad = (cachedA.mFlushStats.mDirtySimpleQuadGeometryCPUTimeMS + cachedB.mFlushStats.mDirtySimpleQuadGeometryCPUTimeMS) * 0.5;
		double legacyBatchCPU = (legacyA.mFlushStats.mRuntimeSimpleQuadBatchCPUTimeMS + legacyB.mFlushStats.mRuntimeSimpleQuadBatchCPUTimeMS) * 0.5;
		double cachedBatchCPU = (cachedA.mFlushStats.mRuntimeSimpleQuadBatchCPUTimeMS + cachedB.mFlushStats.mRuntimeSimpleQuadBatchCPUTimeMS) * 0.5;
		bool hashesValid = legacyA.mVertexHashValid && legacyB.mVertexHashValid && cachedA.mVertexHashValid && cachedB.mVertexHashValid;
		bool hashMatch = hashesValid && legacyA.mVertexHash == legacyB.mVertexHash && legacyA.mVertexHash == cachedA.mVertexHash && legacyA.mVertexHash == cachedB.mVertexHash;
		bool vertexCountMatch = legacyA.mLogicalVertexCount == legacyB.mLogicalVertexCount && legacyA.mLogicalVertexCount == cachedA.mLogicalVertexCount && legacyA.mLogicalVertexCount == cachedB.mLogicalVertexCount;
		bool countValid = legacyA.mFlushStats.mRuntimeSimpleQuadBatchElementCount == expectedQuadCount && legacyB.mFlushStats.mRuntimeSimpleQuadBatchElementCount == expectedQuadCount &&
			cachedA.mFlushStats.mRuntimeSimpleQuadBatchElementCount == expectedQuadCount && cachedB.mFlushStats.mRuntimeSimpleQuadBatchElementCount == expectedQuadCount &&
			legacyA.mFlushStats.mRuntimeSimpleQuadBatchFallbackCount == 0 && legacyB.mFlushStats.mRuntimeSimpleQuadBatchFallbackCount == 0 &&
			cachedA.mFlushStats.mRuntimeSimpleQuadBatchFallbackCount == 0 && cachedB.mFlushStats.mRuntimeSimpleQuadBatchFallbackCount == 0;
		bool valid = hashMatch && vertexCountMatch && countValid;
		log("[V252 Runtime Quad Cached State A/B] FormalBenchmark=False | Order=RefreshState-CachedState-CachedState-RefreshState" +
			" | Flush=" + legacyFlush.ToString("F4") + "->" + cachedFlush.ToString("F4") + "ms/Improve=" + percentImprovement(legacyFlush, cachedFlush).ToString("F1") + "%" +
			" | Dirty=" + legacyDirty.ToString("F4") + "->" + cachedDirty.ToString("F4") + "ms/Improve=" + percentImprovement(legacyDirty, cachedDirty).ToString("F1") + "%" +
			" | Quad=" + legacyQuad.ToString("F4") + "->" + cachedQuad.ToString("F4") + "ms/Improve=" + percentImprovement(legacyQuad, cachedQuad).ToString("F1") + "%" +
			" | BatchCPU=" + legacyBatchCPU.ToString("F4") + "->" + cachedBatchCPU.ToString("F4") + "ms" +
			" | Built=" + cachedA.mFlushStats.mRuntimeSimpleQuadBatchElementCount + "/" + cachedB.mFlushStats.mRuntimeSimpleQuadBatchElementCount +
			" | Fallback=" + cachedA.mFlushStats.mRuntimeSimpleQuadBatchFallbackCount + "/" + cachedB.mFlushStats.mRuntimeSimpleQuadBatchFallbackCount +
			" | CountValid=" + countValid +
			" | VertexHash=" + (hashesValid ? (hashMatch ? "Match" : "Mismatch") : "Invalid") + "/0x" + cachedA.mVertexHash.ToString("X16") +
			" | LogicalVertices=" + cachedA.mLogicalVertexCount + " | Valid=" + valid);
	}
	private static RuntimeQuadSample measureRuntimeSimpleQuadParentTransformReuseSample(FastCanvas canvas, FastUIRenderElement[] elements, bool parentTransformReuseEnabled)
	{
		canvas.setRuntimeSimpleQuadBatchEnabled(true);
		canvas.setRuntimeSimpleQuadCachedLocalStateEnabled(true);
		canvas.setRuntimeSimpleQuadParentTransformReuseEnabled(parentTransformReuseEnabled);
		for (int i = 0; i < elements.Length; ++i)
		{
			FastUIRenderElement element = elements[i];
			if (element == null || element.getCanvas() != canvas || element.getVertexSlot() < 0) { continue; }
			bool eligible = element.getCanvasRenderCount() == 1 && (element is FastRawImage || element is FastImage image && image.getType() == FastUIImageType.Simple && !image.getPreserveAspect());
			if (eligible) { canvas.markElementDirty(element, FastUIDirtyFlags.Transform | FastUIDirtyFlags.Geometry); }
		}
		long start = Stopwatch.GetTimestamp();
		FastUIFrameStats stats = canvas.flushFrameNow();
		double flushMS = elapsedMS(start);
		bool hashValid = tryCaptureLogicalVertexHash(canvas, out ulong hash, out int logicalVertexCount);
		return new RuntimeQuadSample { mFlushMS = flushMS, mFlushStats = stats, mVertexHash = hash, mLogicalVertexCount = logicalVertexCount, mVertexHashValid = hashValid };
	}
	private static void logRuntimeSimpleQuadParentTransformReuseAB(Action<object> log, RuntimeQuadSample legacyA, RuntimeQuadSample reuseA, RuntimeQuadSample reuseB, RuntimeQuadSample legacyB, int expectedQuadCount)
	{
		double legacyFlush = (legacyA.mFlushMS + legacyB.mFlushMS) * 0.5;
		double reuseFlush = (reuseA.mFlushMS + reuseB.mFlushMS) * 0.5;
		double legacyDirty = (legacyA.mFlushStats.mDirtyProcessStageCPUTimeMS + legacyB.mFlushStats.mDirtyProcessStageCPUTimeMS) * 0.5;
		double reuseDirty = (reuseA.mFlushStats.mDirtyProcessStageCPUTimeMS + reuseB.mFlushStats.mDirtyProcessStageCPUTimeMS) * 0.5;
		double legacyBatch = (legacyA.mFlushStats.mRuntimeSimpleQuadBatchCPUTimeMS + legacyB.mFlushStats.mRuntimeSimpleQuadBatchCPUTimeMS) * 0.5;
		double reuseBatch = (reuseA.mFlushStats.mRuntimeSimpleQuadBatchCPUTimeMS + reuseB.mFlushStats.mRuntimeSimpleQuadBatchCPUTimeMS) * 0.5;
		bool hashesValid = legacyA.mVertexHashValid && legacyB.mVertexHashValid && reuseA.mVertexHashValid && reuseB.mVertexHashValid;
		bool hashMatch = hashesValid && legacyA.mVertexHash == legacyB.mVertexHash && legacyA.mVertexHash == reuseA.mVertexHash && legacyA.mVertexHash == reuseB.mVertexHash;
		bool vertexCountMatch = legacyA.mLogicalVertexCount == legacyB.mLogicalVertexCount && legacyA.mLogicalVertexCount == reuseA.mLogicalVertexCount && legacyA.mLogicalVertexCount == reuseB.mLogicalVertexCount;
		bool countValid = legacyA.mFlushStats.mRuntimeSimpleQuadBatchElementCount == expectedQuadCount && legacyB.mFlushStats.mRuntimeSimpleQuadBatchElementCount == expectedQuadCount &&
			reuseA.mFlushStats.mRuntimeSimpleQuadBatchElementCount == expectedQuadCount && reuseB.mFlushStats.mRuntimeSimpleQuadBatchElementCount == expectedQuadCount &&
			legacyA.mFlushStats.mRuntimeSimpleQuadBatchFallbackCount == 0 && legacyB.mFlushStats.mRuntimeSimpleQuadBatchFallbackCount == 0 &&
			reuseA.mFlushStats.mRuntimeSimpleQuadBatchFallbackCount == 0 && reuseB.mFlushStats.mRuntimeSimpleQuadBatchFallbackCount == 0;
		bool valid = hashMatch && vertexCountMatch && countValid;
		log("[V252 Runtime Quad Parent Transform Reuse A/B] FormalBenchmark=False | Order=Legacy-Reuse-Reuse-Legacy" +
			" | Flush=" + legacyFlush.ToString("F4") + "->" + reuseFlush.ToString("F4") + "ms/Improve=" + percentImprovement(legacyFlush, reuseFlush).ToString("F1") + "%" +
			" | Dirty=" + legacyDirty.ToString("F4") + "->" + reuseDirty.ToString("F4") + "ms/Improve=" + percentImprovement(legacyDirty, reuseDirty).ToString("F1") + "%" +
			" | BatchCPU=" + legacyBatch.ToString("F4") + "->" + reuseBatch.ToString("F4") + "ms/Improve=" + percentImprovement(legacyBatch, reuseBatch).ToString("F1") + "%" +
			" | Built=" + reuseA.mFlushStats.mRuntimeSimpleQuadBatchElementCount + "/" + reuseB.mFlushStats.mRuntimeSimpleQuadBatchElementCount +
			" | Fallback=" + reuseA.mFlushStats.mRuntimeSimpleQuadBatchFallbackCount + "/" + reuseB.mFlushStats.mRuntimeSimpleQuadBatchFallbackCount +
			" | CountValid=" + countValid +
			" | VertexHash=" + (hashesValid ? (hashMatch ? "Match" : "Mismatch") : "Invalid") + "/0x" + reuseA.mVertexHash.ToString("X16") +
			" | LogicalVertices=" + reuseA.mLogicalVertexCount + " | Valid=" + valid);
	}
	private static RuntimeQuadSample measureRuntimeSimpleQuadDirectCachedGeometrySample(FastCanvas canvas, FastUIRenderElement[] elements, bool directCachedGeometryEnabled)
	{
		canvas.setRuntimeSimpleQuadBatchEnabled(true);
		canvas.setRuntimeSimpleQuadCachedLocalStateEnabled(true);
		canvas.setRuntimeSimpleQuadParentTransformReuseEnabled(true);
		canvas.setRuntimeSimpleQuadDirectCachedGeometryEnabled(directCachedGeometryEnabled);
		for (int i = 0; i < elements.Length; ++i)
		{
			FastUIRenderElement element = elements[i];
			if (element == null || element.getCanvas() != canvas || element.getVertexSlot() < 0) { continue; }
			bool eligible = element.getCanvasRenderCount() == 1 && (element is FastRawImage || element is FastImage image && image.getType() == FastUIImageType.Simple && !image.getPreserveAspect());
			if (eligible) { canvas.markElementDirty(element, FastUIDirtyFlags.Geometry); }
		}
		long start = Stopwatch.GetTimestamp();
		FastUIFrameStats stats = canvas.flushFrameNow();
		double flushMS = elapsedMS(start);
		bool hashValid = tryCaptureLogicalVertexHash(canvas, out ulong hash, out int logicalVertexCount);
		return new RuntimeQuadSample { mFlushMS = flushMS, mFlushStats = stats, mVertexHash = hash, mLogicalVertexCount = logicalVertexCount, mVertexHashValid = hashValid };
	}
	private static void logRuntimeSimpleQuadDirectCachedGeometryAB(Action<object> log, RuntimeQuadSample legacyA, RuntimeQuadSample directA, RuntimeQuadSample directB, RuntimeQuadSample legacyB, int expectedQuadCount)
	{
		double legacyFlush = (legacyA.mFlushMS + legacyB.mFlushMS) * 0.5;
		double directFlush = (directA.mFlushMS + directB.mFlushMS) * 0.5;
		double legacyDirty = (legacyA.mFlushStats.mDirtyProcessStageCPUTimeMS + legacyB.mFlushStats.mDirtyProcessStageCPUTimeMS) * 0.5;
		double directDirty = (directA.mFlushStats.mDirtyProcessStageCPUTimeMS + directB.mFlushStats.mDirtyProcessStageCPUTimeMS) * 0.5;
		double legacyBatch = (legacyA.mFlushStats.mRuntimeSimpleQuadBatchCPUTimeMS + legacyB.mFlushStats.mRuntimeSimpleQuadBatchCPUTimeMS) * 0.5;
		double directBatch = (directA.mFlushStats.mRuntimeSimpleQuadBatchCPUTimeMS + directB.mFlushStats.mRuntimeSimpleQuadBatchCPUTimeMS) * 0.5;
		bool hashesValid = legacyA.mVertexHashValid && legacyB.mVertexHashValid && directA.mVertexHashValid && directB.mVertexHashValid;
		bool hashMatch = hashesValid && legacyA.mVertexHash == legacyB.mVertexHash && legacyA.mVertexHash == directA.mVertexHash && legacyA.mVertexHash == directB.mVertexHash;
		bool vertexCountMatch = legacyA.mLogicalVertexCount == legacyB.mLogicalVertexCount && legacyA.mLogicalVertexCount == directA.mLogicalVertexCount && legacyA.mLogicalVertexCount == directB.mLogicalVertexCount;
		bool countValid = legacyA.mFlushStats.mRuntimeSimpleQuadBatchElementCount == expectedQuadCount && legacyB.mFlushStats.mRuntimeSimpleQuadBatchElementCount == expectedQuadCount &&
			directA.mFlushStats.mRuntimeSimpleQuadBatchElementCount == expectedQuadCount && directB.mFlushStats.mRuntimeSimpleQuadBatchElementCount == expectedQuadCount &&
			legacyA.mFlushStats.mRuntimeSimpleQuadBatchFallbackCount == 0 && legacyB.mFlushStats.mRuntimeSimpleQuadBatchFallbackCount == 0 &&
			directA.mFlushStats.mRuntimeSimpleQuadBatchFallbackCount == 0 && directB.mFlushStats.mRuntimeSimpleQuadBatchFallbackCount == 0;
		bool valid = hashMatch && vertexCountMatch && countValid;
		log("[V252 Runtime Quad Direct Cached Geometry A/B] FormalBenchmark=False | Order=Legacy-Direct-Direct-Legacy" +
			" | Flush=" + legacyFlush.ToString("F4") + "->" + directFlush.ToString("F4") + "ms/Improve=" + percentImprovement(legacyFlush, directFlush).ToString("F1") + "%" +
			" | Dirty=" + legacyDirty.ToString("F4") + "->" + directDirty.ToString("F4") + "ms/Improve=" + percentImprovement(legacyDirty, directDirty).ToString("F1") + "%" +
			" | BatchCPU=" + legacyBatch.ToString("F4") + "->" + directBatch.ToString("F4") + "ms/Improve=" + percentImprovement(legacyBatch, directBatch).ToString("F1") + "%" +
			" | Built=" + directA.mFlushStats.mRuntimeSimpleQuadBatchElementCount + "/" + directB.mFlushStats.mRuntimeSimpleQuadBatchElementCount +
			" | Fallback=" + directA.mFlushStats.mRuntimeSimpleQuadBatchFallbackCount + "/" + directB.mFlushStats.mRuntimeSimpleQuadBatchFallbackCount +
			" | CountValid=" + countValid +
			" | VertexHash=" + (hashesValid ? (hashMatch ? "Match" : "Mismatch") : "Invalid") + "/0x" + directA.mVertexHash.ToString("X16") +
			" | LogicalVertices=" + directA.mLogicalVertexCount + " | Valid=" + valid);
	}
	private static RuntimeQuadSample measureRuntimeSimpleQuadGeometrySample(FastCanvas canvas, FastUIRenderElement[] elements, bool runtimeBatchEnabled, bool cachedLocalStateEnabled)
	{
		canvas.setRuntimeSimpleQuadBatchEnabled(runtimeBatchEnabled);
		canvas.setRuntimeSimpleQuadCachedLocalStateEnabled(cachedLocalStateEnabled);
		for (int i = 0; i < elements.Length; ++i)
		{
			FastUIRenderElement element = elements[i];
			if (element == null || element.getCanvas() != canvas || element.getVertexSlot() < 0) { continue; }
			if (element is FastText text) { canvas.markTextElementGeometryDirty(text); }
			else { canvas.markElementDirty(element, FastUIDirtyFlags.Geometry); }
		}
		long start = Stopwatch.GetTimestamp();
		FastUIFrameStats stats = canvas.flushFrameNow();
		double flushMS = elapsedMS(start);
		bool hashValid = tryCaptureLogicalVertexHash(canvas, out ulong hash, out int logicalVertexCount);
		return new RuntimeQuadSample { mFlushMS = flushMS, mFlushStats = stats, mVertexHash = hash, mLogicalVertexCount = logicalVertexCount, mVertexHashValid = hashValid };
	}
	private static string formatTextRangeBatchPhase(FastUIFrameStats stats)
	{
		return "Scan" + stats.mInitialSimpleTextRangeBatchCandidateScanCPUTimeMS.ToString("F4") +
			"/Validate" + stats.mInitialSimpleTextRangeBatchValidateCPUTimeMS.ToString("F4") +
			"/Arena" + stats.mInitialSimpleTextRangeBatchArenaCPUTimeMS.ToString("F4") +
			"/VertexEnsure" + stats.mInitialSimpleTextRangeBatchVertexEnsureCPUTimeMS.ToString("F4") +
			"/StateEnsure" + stats.mInitialSimpleTextRangeBatchStateEnsureCPUTimeMS.ToString("F4") +
			"/Assign" + stats.mInitialSimpleTextRangeBatchAssignCPUTimeMS.ToString("F4");
	}
	private static double getDirtyBuildResidual(FastUIFrameStats stats)
	{
		double known = stats.mInitialSimpleQuadPartitionCPUTimeMS + stats.mRuntimeSimpleQuadPartitionCPUTimeMS + stats.mInitialSimpleTextRangeBatchCPUTimeMS + stats.mSimpleTextBatchPrepareCPUTimeMS + stats.mSimpleTextBatchApplyCPUTimeMS + stats.mDirtyGeometryCPUTimeMS +
			stats.mDirtyColorOnlyCPUTimeMS + stats.mDirtyUVOnlyCPUTimeMS + stats.mDirtyPositionDeltaCPUTimeMS +
			stats.mLeafPositionDeltaQueueApplyCPUTimeMS + stats.mDirtyRangeFinalizeCPUTimeMS;
		return Math.Max(0.0, stats.mBuildVertexCPUTimeMS - known);
	}
	private static void logDirtyStageBreakdown(Action<object> log, string context, FastUIFrameStats stats)
	{
		double residual = getDirtyBuildResidual(stats);
		double processOverhead = Math.Max(0.0, stats.mDirtyProcessStageCPUTimeMS - stats.mBuildVertexCPUTimeMS);
		log("[V252 Dirty Stage Breakdown] Context=" + context +
			" | Process=" + stats.mDirtyProcessStageCPUTimeMS.ToString("F4") + "ms" +
			" | Build=" + stats.mBuildVertexCPUTimeMS.ToString("F4") + "ms" +
			" | Elements=Initial" + stats.mInitialDirtyElementCount + "/Runtime" + stats.mRuntimeDirtyElementCount +
			" | TextBatch=" + (stats.mSimpleTextBatchPrepareCPUTimeMS + stats.mSimpleTextBatchApplyCPUTimeMS).ToString("F4") +
			"ms(P=" + stats.mSimpleTextBatchPrepareCPUTimeMS.ToString("F4") + "/A=" + stats.mSimpleTextBatchApplyCPUTimeMS.ToString("F4") +
			"/Init=" + stats.mInitialDirtyTextBatchElementCount + "/Run=" + stats.mRuntimeDirtyTextBatchElementCount + ")" +
			" | Geometry=" + stats.mDirtyGeometryCPUTimeMS.ToString("F4") +
			"ms(Quad=" + stats.mDirtySimpleQuadGeometryCPUTimeMS.ToString("F4") + "#" + stats.mSimpleQuadGeometryFastPathElementCount +
			"/QuadBatch=" + stats.mInitialSimpleQuadBatchCPUTimeMS.ToString("F4") + "ms#" + stats.mInitialSimpleQuadBatchElementCount + "/F" + stats.mInitialSimpleQuadBatchFrameCount + "/Fallback" + stats.mInitialSimpleQuadBatchFallbackCount +
			"/TextDirect=" + stats.mDirtySimpleTextDirectGeometryCPUTimeMS.ToString("F4") + "#" + stats.mSimpleTextDirectGeometryElementCount +
			"/Generic=" + stats.mDirtyGenericGeometryCPUTimeMS.ToString("F4") + "#" + stats.mGenericGeometryElementCount +
			"/Init=" + stats.mInitialDirtyGeometryElementCount + "/Run=" + stats.mRuntimeDirtyGeometryElementCount + ")" +
			" | Incremental=Color" + stats.mDirtyColorOnlyCPUTimeMS.ToString("F4") +
			"/UV" + stats.mDirtyUVOnlyCPUTimeMS.ToString("F4") + "/Delta" + stats.mDirtyPositionDeltaCPUTimeMS.ToString("F4") +
			" | Partition=" + stats.mInitialSimpleQuadPartitionCPUTimeMS.ToString("F4") + "ms(Scan=" + stats.mInitialSimpleQuadPartitionScanCount + "/Remain=" + stats.mInitialSimpleQuadRemainingDirtyCount + ")" +
			" | RuntimeQuadBatch=F" + stats.mRuntimeSimpleQuadBatchFrameCount + "/Candidate" + stats.mRuntimeSimpleQuadBatchCandidateCount + "/Built" + stats.mRuntimeSimpleQuadBatchElementCount + "/V" + stats.mRuntimeSimpleQuadBatchVertexCount + "/Fallback" + stats.mRuntimeSimpleQuadBatchFallbackCount + "/CPU" + stats.mRuntimeSimpleQuadBatchCPUTimeMS.ToString("F4") + "ms/Partition" + stats.mRuntimeSimpleQuadPartitionCPUTimeMS.ToString("F4") + "ms/Scan" + stats.mRuntimeSimpleQuadPartitionScanCount + "/Remain" + stats.mRuntimeSimpleQuadRemainingDirtyCount +
			" | TextRangeBatch=" + stats.mInitialSimpleTextRangeBatchCPUTimeMS.ToString("F4") + "ms(F" + stats.mInitialSimpleTextRangeBatchFrameCount + "/Scan" + stats.mInitialSimpleTextRangeBatchScanCount + "/Candidate" + stats.mInitialSimpleTextRangeBatchCandidateCount + "/Built" + stats.mInitialSimpleTextRangeBatchElementCount + "/VCap" + stats.mInitialSimpleTextRangeBatchVertexCapacity + "/Fallback" + stats.mInitialSimpleTextRangeBatchFallbackCount + "/Phase=" + formatTextRangeBatchPhase(stats) + ")" +
			" | RangeFinalize=" + stats.mDirtyRangeFinalizeCPUTimeMS.ToString("F4") +
			" | QueueApply=" + stats.mLeafPositionDeltaQueueApplyCPUTimeMS.ToString("F4") +
			" | BuildResidual=" + residual.ToString("F4") +
			" | ProcessOverhead=" + processOverhead.ToString("F4"));
		logTextPrepareBreakdown(log, context, stats);
	}
	private static void logTextPrepareBreakdown(Action<object> log, string context, FastUIFrameStats stats)
	{
		FastUITextPrepareBreakdown detail = stats.mSimpleTextPrepareBreakdown;
		if (detail.mAttemptCount <= 0)
		{
			return;
		}
		double topKnown = stats.mSimpleTextPrepareStateResolveCPUTimeMS + detail.mLocalStateCPUTimeMS + detail.mLayoutCPUTimeMS +
			detail.mPersistentRangeCPUTimeMS + detail.mSlotPrepareCPUTimeMS + detail.mAlignmentCPUTimeMS + detail.mMatrixCPUTimeMS + detail.mWorkAppendCPUTimeMS;
		double topOther = Math.Max(0.0, stats.mSimpleTextBatchPrepareCPUTimeMS - topKnown);
		double layoutKnown = detail.mLayoutResetCPUTimeMS + detail.mSimpleEligibilityCPUTimeMS + detail.mSimpleMetricsCPUTimeMS +
			detail.mGlyphCacheAcquireCPUTimeMS + detail.mGlyphColumnResolveCPUTimeMS + detail.mGlyphBuildCPUTimeMS + detail.mLayoutFinalizeCPUTimeMS +
			detail.mGenericLayoutCPUTimeMS + detail.mMetadataSyncCPUTimeMS;
		double layoutOther = Math.Max(0.0, detail.mLayoutCPUTimeMS - layoutKnown);
		double perAttemptUS = stats.mSimpleTextBatchPrepareCPUTimeMS * 1000.0 / Math.Max(detail.mAttemptCount, 1);
		log("[V252 Text Prepare Breakdown] Context=" + context +
			" | Prepare=" + stats.mSimpleTextBatchPrepareCPUTimeMS.ToString("F4") + "ms/Attempt=" + detail.mAttemptCount + "/Work=" + stats.mSimpleTextBatchWorkCount + "/Rejected=" + stats.mSimpleTextBatchRejectedCount + "/PerAttempt=" + perAttemptUS.ToString("F3") + "us" +
			" | Top=StateResolve" + stats.mSimpleTextPrepareStateResolveCPUTimeMS.ToString("F4") +
			"/LocalState" + detail.mLocalStateCPUTimeMS.ToString("F4") +
			"/Layout" + detail.mLayoutCPUTimeMS.ToString("F4") +
			"/Range" + detail.mPersistentRangeCPUTimeMS.ToString("F4") +
			"/Slot" + detail.mSlotPrepareCPUTimeMS.ToString("F4") +
			"/Align" + detail.mAlignmentCPUTimeMS.ToString("F4") +
			"/Matrix" + detail.mMatrixCPUTimeMS.ToString("F4") +
			"/WorkAppend" + detail.mWorkAppendCPUTimeMS.ToString("F4") +
			"/Other" + topOther.ToString("F4") +
			" | Layout=Rebuild" + detail.mLayoutRebuildCount + "/Reuse" + detail.mLayoutReuseCount + "/Simple" + detail.mSimpleLayoutCount + "/Generic" + detail.mGenericLayoutCount +
			" | LayoutDetail=Reset" + detail.mLayoutResetCPUTimeMS.ToString("F4") +
			"/Eligibility" + detail.mSimpleEligibilityCPUTimeMS.ToString("F4") +
			"/Metrics" + detail.mSimpleMetricsCPUTimeMS.ToString("F4") +
			"/CacheAcquire" + detail.mGlyphCacheAcquireCPUTimeMS.ToString("F4") +
			"/Columns" + detail.mGlyphColumnResolveCPUTimeMS.ToString("F4") +
			"/GlyphBuild" + detail.mGlyphBuildCPUTimeMS.ToString("F4") +
			"/Finalize" + detail.mLayoutFinalizeCPUTimeMS.ToString("F4") +
			"/Generic" + detail.mGenericLayoutCPUTimeMS.ToString("F4") +
			"/Metadata" + detail.mMetadataSyncCPUTimeMS.ToString("F4") +
			"/Other" + layoutOther.ToString("F4") +
			" | Cache=Reuse" + stats.mSimpleTextPersistentCacheReuseCount + "/Grow" + stats.mSimpleTextPersistentCacheGrowCount + "/Storage" + stats.mSimpleTextPersistentGlyphStorageCount);
	}
	private static IEnumerator runTextPrepareBreakdownDiagnostic(Action<object> log, Transform host, Texture textureA, Texture textureB, TMP_FontAsset font, Material imageMaterial)
	{
		CloneSample legacy = default;
		CloneSample batch = default;
		// V197复用V184已有的两次Fresh样本，不增加Benchmark时长：RangeBatch两边都开启，只切换Initial Vertex Prewarm估算方式。
		yield return measureFastBaseline(host, textureA, textureB, font, imageMaterial, false, value => legacy = value, true, true, true, false);
		yield return measureFastBaseline(host, textureA, textureB, font, imageMaterial, false, value => batch = value, true, true, true, true);
		logTextPrepareBreakdown(log, "TextPrepare.FreshInstantiate.LegacyPrewarm", legacy.mFlushStats);
		logTextPrepareBreakdown(log, "TextPrepare.FreshInstantiate.TextAwarePrewarm", batch.mFlushStats);
		bool hashValid = legacy.mVertexHashValid && batch.mVertexHashValid;
		bool hashMatch = hashValid && legacy.mVertexHash == batch.mVertexHash && legacy.mLogicalVertexCount == batch.mLogicalVertexCount;
		bool valid = legacy.mValid && batch.mValid && hashValid && hashMatch &&
			legacy.mFlushStats.mInitialSimpleTextRangeBatchElementCount > 0 && batch.mFlushStats.mInitialSimpleTextRangeBatchElementCount > 0 &&
			legacy.mFlushStats.mInitialVertexStorageTextExtraEstimate == 0 && batch.mFlushStats.mInitialVertexStorageTextExtraEstimate > 0;
		log("[V252 Text-Aware Vertex Prewarm A/B] Order=LegacyEstimate-TextAwareEstimate | Flush=" + legacy.mFlushMS.ToString("F4") + "->" + batch.mFlushMS.ToString("F4") + "ms" +
			" | Prewarm=" + legacy.mFlushStats.mInitialStoragePrewarmCPUTimeMS.ToString("F4") + "->" + batch.mFlushStats.mInitialStoragePrewarmCPUTimeMS.ToString("F4") + "ms" +
			"/VertexCap=" + legacy.mFlushStats.mInitialVertexStorageCapacity + "->" + batch.mFlushStats.mInitialVertexStorageCapacity +
			"/Estimate=" + batch.mFlushStats.mInitialVertexStorageBaseEstimate + "+" + batch.mFlushStats.mInitialVertexStorageTextExtraEstimate + "/Hint" + batch.mFlushStats.mInitialVertexStorageTextHintCount +
			" | Prepare=" + legacy.mFlushStats.mSimpleTextBatchPrepareCPUTimeMS.ToString("F4") + "->" + batch.mFlushStats.mSimpleTextBatchPrepareCPUTimeMS.ToString("F4") + "ms" +
			" | RangeCPU=" + legacy.mFlushStats.mInitialSimpleTextRangeBatchCPUTimeMS.ToString("F4") + "->" + batch.mFlushStats.mInitialSimpleTextRangeBatchCPUTimeMS.ToString("F4") + "ms" +
			"/PrewarmPlusRange=" + (legacy.mFlushStats.mInitialStoragePrewarmCPUTimeMS + legacy.mFlushStats.mInitialSimpleTextRangeBatchCPUTimeMS).ToString("F4") + "->" + (batch.mFlushStats.mInitialStoragePrewarmCPUTimeMS + batch.mFlushStats.mInitialSimpleTextRangeBatchCPUTimeMS).ToString("F4") + "ms" +
			" | RangePhaseLegacy=" + formatTextRangeBatchPhase(legacy.mFlushStats) + " | RangePhaseTextAware=" + formatTextRangeBatchPhase(batch.mFlushStats) +
			" | RangeBatch=F" + batch.mFlushStats.mInitialSimpleTextRangeBatchFrameCount + "/Scan" + batch.mFlushStats.mInitialSimpleTextRangeBatchScanCount +
			"/Candidate" + batch.mFlushStats.mInitialSimpleTextRangeBatchCandidateCount + "/Built" + batch.mFlushStats.mInitialSimpleTextRangeBatchElementCount +
			"/VCap" + batch.mFlushStats.mInitialSimpleTextRangeBatchVertexCapacity + "/Fallback" + batch.mFlushStats.mInitialSimpleTextRangeBatchFallbackCount +
			"/CPU" + batch.mFlushStats.mInitialSimpleTextRangeBatchCPUTimeMS.ToString("F4") + "ms" +
			" | Slot=" + legacy.mFlushStats.mSimpleTextPrepareBreakdown.mSlotPrepareCPUTimeMS.ToString("F4") + "->" + batch.mFlushStats.mSimpleTextPrepareBreakdown.mSlotPrepareCPUTimeMS.ToString("F4") + "ms" +
			" | VertexHash=" + (hashValid ? (hashMatch ? "Match" : "Mismatch") : "Invalid") + "/0x" + batch.mVertexHash.ToString("X16") +
			" | LogicalVertices=" + batch.mLogicalVertexCount + " | Valid=" + valid);
		FastUIFrameStats runtimeStats = default;
		yield return measureFastRuntimeTextMutation(host, textureA, textureB, font, imageMaterial, value => runtimeStats = value);
		logTextPrepareBreakdown(log, "TextPrepare.RuntimeMutation", runtimeStats);
	}
	private static IEnumerator measureFastRuntimeTextMutation(Transform host, Texture textureA, Texture textureB, TMP_FontAsset font, Material imageMaterial, Action<FastUIFrameStats> completed)
	{
		GameObject canvasRoot = createFastCanvasRoot(host, imageMaterial, out FastCanvas canvas, out RectTransform content);
		GameObject templateHost = createInactiveTemplateHost("V197_FastRuntimeTextTemplateHost");
		RectTransform template = createFastItemTemplate((RectTransform)templateHost.transform, textureA, textureB, font);
		template.gameObject.SetActive(true);
		canvas.flushFrameNow();
		FastUICloneUtility.instantiate(template.gameObject, content, sCloneCount);
		canvas.flushFrameNow();
		FastText[] texts = content.GetComponentsInChildren<FastText>(true);
		canvas.setDirtyStageBreakdownEnabled(true);
		for (int i = 0; i < texts.Length; ++i)
		{
			texts[i].setText((i & 1) == 0 ? "99" : "88");
		}
		FastUIFrameStats stats = canvas.flushFrameNow();
		completed?.Invoke(stats);
		UnityEngine.Object.Destroy(canvasRoot);
		UnityEngine.Object.Destroy(templateHost);
		yield return null;
	}
	private static IEnumerator measureFastBaseline(Transform host, Texture textureA, Texture textureB, TMP_FontAsset font, Material imageMaterial, bool deepValidate, Action<CloneSample> completed, bool dirtyBreakdown = false, bool initialSimpleTextRangeBatchEnabled = true, bool captureVertexHash = false, bool initialSimpleTextAwareVertexPrewarmEnabled = true)
	{
		GameObject canvasRoot = createFastCanvasRoot(host, imageMaterial, out FastCanvas canvas, out RectTransform content);
		canvas.setDirtyStageBreakdownEnabled(dirtyBreakdown);
		canvas.setInitialSimpleTextRangeBatchEnabled(initialSimpleTextRangeBatchEnabled);
		canvas.setInitialSimpleTextAwareVertexPrewarmEnabled(initialSimpleTextAwareVertexPrewarmEnabled);
		GameObject templateHost = createInactiveTemplateHost("V125_FastSyncTemplateHost");
		RectTransform template = createFastItemTemplate((RectTransform)templateHost.transform, textureA, textureB, font);
		template.gameObject.SetActive(true);
		canvas.flushFrameNow();
		collectGC();
		long start = Stopwatch.GetTimestamp();
		for (int i = 0; i < sCloneCount; ++i)
		{
			UnityEngine.Object.Instantiate(template.gameObject, content, false);
		}
		double cloneMS = elapsedMS(start);
		start = Stopwatch.GetTimestamp();
		FastUIFrameStats flushStats = canvas.flushFrameNow();
		double flushMS = elapsedMS(start);
		bool valid = deepValidate ? validateFastResult(content, canvas.getRenderElementCount()) : validateFastResultFast(content, canvas.getRenderElementCount());
		ulong vertexHash = 0UL;
		int logicalVertexCount = 0;
		bool vertexHashValid = !captureVertexHash || tryCaptureLogicalVertexHash(canvas, out vertexHash, out logicalVertexCount);
		completed?.Invoke(new CloneSample { mCloneMS = cloneMS, mFlushMS = flushMS, mTotalReadyMS = cloneMS + flushMS, mFlushStats = flushStats,
			mVertexHash = vertexHash, mLogicalVertexCount = logicalVertexCount, mVertexHashValid = vertexHashValid, mValid = valid && vertexHashValid });
		UnityEngine.Object.Destroy(canvasRoot);
		UnityEngine.Object.Destroy(templateHost);
		yield return null;
	}
	private static IEnumerator measureFastCloneData(Transform host, Texture textureA, Texture textureB, TMP_FontAsset font, Material imageMaterial, bool deepValidate, Action<DataCloneSample> completed, bool dirtyBreakdown = false, bool initialSimpleQuadBatchEnabled = true, bool captureVertexHash = false)
	{
		GameObject canvasRoot = createFastCanvasRoot(host, imageMaterial, out FastCanvas canvas, out RectTransform content);
		canvas.setDirtyStageBreakdownEnabled(dirtyBreakdown);
		canvas.setInitialSimpleQuadBatchEnabled(initialSimpleQuadBatchEnabled);
		GameObject templateHost = createInactiveTemplateHost("V125_FastUtilityTemplateHost");
		RectTransform template = createFastItemTemplate((RectTransform)templateHost.transform, textureA, textureB, font);
		template.gameObject.SetActive(true);
		canvas.flushFrameNow();
		collectGC();
		long start = Stopwatch.GetTimestamp();
		FastUICloneUtility.instantiate(template.gameObject, content, sCloneCount);
		double cloneMS = elapsedMS(start);
		double bulkRegisterMS = FastUICloneUtility.getLastBulkRegisterCPUTimeMS();
		int bulkRegisterCount = FastUICloneUtility.getLastBulkRegisterCount();
		int bulkRegisterFlushCount = FastUICloneUtility.getLastBulkRegisterFlushCount();
		start = Stopwatch.GetTimestamp();
		FastUIFrameStats flushStats = canvas.flushFrameNow();
		double flushMS = elapsedMS(start);
		bool valid = deepValidate ? validateFastResult(content, canvas.getRenderElementCount()) : validateFastResultFast(content, canvas.getRenderElementCount());
		ulong vertexHash = 0UL;
		int logicalVertexCount = 0;
		bool vertexHashValid = !captureVertexHash || tryCaptureLogicalVertexHash(canvas, out vertexHash, out logicalVertexCount);
		completed?.Invoke(new DataCloneSample { mCloneMS = cloneMS, mFlushMS = flushMS, mTotalReadyMS = cloneMS + flushMS, mBulkRegisterMS = bulkRegisterMS, mBulkRegisterCount = bulkRegisterCount, mBulkRegisterFlushCount = bulkRegisterFlushCount, mFlushStats = flushStats, mVertexHash = vertexHash, mLogicalVertexCount = logicalVertexCount, mVertexHashValid = vertexHashValid, mValid = valid && vertexHashValid });
		UnityEngine.Object.Destroy(canvasRoot);
		UnityEngine.Object.Destroy(templateHost);
		yield return null;
	}
	private static IEnumerator measureFastParentSOACloneData(Transform host, Texture textureA, Texture textureB, TMP_FontAsset font, Material imageMaterial, bool deepValidate, Action<DataCloneSample> completed)
	{
		GameObject canvasRoot = createFastCanvasRoot(host, imageMaterial, out FastCanvas canvas, out RectTransform content);
		FastSOARenderGroup group = content.gameObject.AddComponent<FastSOARenderGroup>();
		GameObject templateHost = createInactiveTemplateHost("V125_FastParentSOACloneTemplateHost");
		RectTransform template = createFastItemTemplate((RectTransform)templateHost.transform, textureA, textureB, font);
		template.gameObject.SetActive(true);
		canvas.flushFrameNow();
		collectGC();
		long start = Stopwatch.GetTimestamp();
		FastUICloneUtility.instantiate(template.gameObject, content, sCloneCount);
		double cloneMS = elapsedMS(start);
		double bulkRegisterMS = FastUICloneUtility.getLastBulkRegisterCPUTimeMS();
		int bulkRegisterCount = FastUICloneUtility.getLastBulkRegisterCount();
		int bulkRegisterFlushCount = FastUICloneUtility.getLastBulkRegisterFlushCount();
		start = Stopwatch.GetTimestamp();
		FastUIFrameStats flushStats = canvas.flushFrameNow();
		double flushMS = elapsedMS(start);
		bool valid = (deepValidate ? validateFastResult(content, canvas.getRenderElementCount()) : validateFastResultFast(content, canvas.getRenderElementCount())) && group != null && group.getLastBuildValid() && flushStats.mSOAConvertedGroupCount >= 1 && flushStats.mSOARecordCount >= sCloneCount && flushStats.mBatchCount <= 4;
		completed?.Invoke(new DataCloneSample { mCloneMS = cloneMS, mFlushMS = flushMS, mTotalReadyMS = cloneMS + flushMS, mBulkRegisterMS = bulkRegisterMS, mBulkRegisterCount = bulkRegisterCount, mBulkRegisterFlushCount = bulkRegisterFlushCount, mFlushStats = flushStats, mValid = valid });
		UnityEngine.Object.Destroy(canvasRoot);
		UnityEngine.Object.Destroy(templateHost);
		yield return null;
	}
	private static IEnumerator measureUGUI(Transform host, Texture textureA, Texture textureB, TMP_FontAsset font, Material imageMaterial, bool deepValidate, Action<CloneSample> completed)
	{
		GameObject canvasRoot = createUGUICanvasRoot(host, out RectTransform content);
		GameObject templateHost = createInactiveTemplateHost("V125_UGUICloneTemplateHost");
		RectTransform template = createUGUIItemTemplate((RectTransform)templateHost.transform, textureA, textureB, font, imageMaterial);
		template.gameObject.SetActive(true);
		Canvas.ForceUpdateCanvases();
		collectGC();
		long start = Stopwatch.GetTimestamp();
		for (int i = 0; i < sCloneCount; ++i)
		{
			UnityEngine.Object.Instantiate(template.gameObject, content, false);
		}
		double cloneMS = elapsedMS(start);
		start = Stopwatch.GetTimestamp();
		Canvas.ForceUpdateCanvases();
		double flushMS = elapsedMS(start);
		bool valid = deepValidate ? validateUGUIResult(content) : validateUGUIResultFast(content);
		completed?.Invoke(new CloneSample { mCloneMS = cloneMS, mFlushMS = flushMS, mTotalReadyMS = cloneMS + flushMS, mValid = valid });
		UnityEngine.Object.Destroy(canvasRoot);
		UnityEngine.Object.Destroy(templateHost);
		yield return null;
	}
	private static ulong mixVertexHash(ulong hash, int value)
	{
		unchecked { return (hash ^ (uint)value) * 1099511628211UL; }
	}
	private static ulong mixVertexHash(ulong hash, float value) { return mixVertexHash(hash, value.GetHashCode()); }
	public static bool tryCaptureLogicalVertexHash(FastCanvas canvas, out ulong hash, out int logicalVertexCount)
	{
		hash = 1469598103934665603UL;
		logicalVertexCount = 0;
		if (canvas == null) { return false; }
		FastUIMeshRenderer renderer = canvas.getMeshRenderer();
		if (renderer == null) { return false; }
		var ranges = renderer.getGeometryRangeECS();
		var positions = renderer.getPositionECS();
		var colors = renderer.getColorECS();
		var uvs = renderer.getUVECS();
		if (ranges == null || positions == null || colors == null || uvs == null) { return false; }
		var starts = ranges.getVertexStartColumn();
		var counts = ranges.getVertexCountColumn();
		var positionColumn = positions.getPositionColumn();
		var colorColumn = colors.getColorColumn();
		var uvColumn = uvs.getUVColumn();
		bool tmpLayout = renderer.isTMPVertexLayoutEnabled();
		int slotSpan = Mathf.Min(renderer.getSlotSpan(), ranges.Count);
		for (int slot = 0; slot < slotSpan; ++slot)
		{
			int start = starts[slot];
			int count = counts[slot];
			if (start < 0 || count <= 0) { continue; }
			if (start > int.MaxValue - count || start + count > positions.Count || start + count > colors.Count || start + count > uvs.Count) { return false; }
			hash = mixVertexHash(hash, slot);
			hash = mixVertexHash(hash, count);
			logicalVertexCount += count;
			for (int i = 0; i < count; ++i)
			{
				int vertex = start + i;
				Vector3 position = positionColumn[vertex];
				Color32 color = colorColumn[vertex];
				Vector2 uv = uvColumn[vertex];
				hash = mixVertexHash(hash, position.x); hash = mixVertexHash(hash, position.y); hash = mixVertexHash(hash, position.z);
				hash = mixVertexHash(hash, color.r); hash = mixVertexHash(hash, color.g); hash = mixVertexHash(hash, color.b); hash = mixVertexHash(hash, color.a);
				hash = mixVertexHash(hash, uv.x); hash = mixVertexHash(hash, uv.y);
			}
		}
		if (tmpLayout)
		{
			var tmpUV0ECS = renderer.getTMPUV0ECS();
			var tmpUV2ECS = renderer.getTMPUV2ECS();
			if (tmpUV0ECS == null || tmpUV2ECS == null) { return false; }
			var tmpUV0Column = tmpUV0ECS.getUVColumn();
			var tmpUV2Column = tmpUV2ECS.getUVColumn();
			for (int slot = 0; slot < slotSpan; ++slot)
			{
				int start = starts[slot];
				int count = counts[slot];
				if (start < 0 || count <= 0) { continue; }
				if (start > int.MaxValue - count || start + count > tmpUV0ECS.Count || start + count > tmpUV2ECS.Count) { return false; }
				for (int i = 0; i < count; ++i)
				{
					int vertex = start + i;
					Vector4 uv0 = tmpUV0Column[vertex];
					Vector2 uv2 = tmpUV2Column[vertex];
					hash = mixVertexHash(hash, uv0.x); hash = mixVertexHash(hash, uv0.y); hash = mixVertexHash(hash, uv0.z); hash = mixVertexHash(hash, uv0.w);
					hash = mixVertexHash(hash, uv2.x); hash = mixVertexHash(hash, uv2.y);
				}
			}
		}
		return logicalVertexCount > 0;
	}
	private static bool validateFastResultFast(RectTransform content, int registered)
	{
		return validateFastResultFast(content, registered, sCloneCount);
	}
	private static bool validateFastResultFast(RectTransform content, int registered, int expectedCount)
	{
		return content != null && expectedCount > 0 && content.childCount == expectedCount && registered == expectedCount * 8 && validateCloneEndpoint(content, 0) && validateCloneEndpoint(content, expectedCount - 1);
	}
	private static bool validateUGUIResultFast(RectTransform content)
	{
		return content != null && content.childCount == sCloneCount && validateCloneEndpoint(content, 0) && validateCloneEndpoint(content, sCloneCount - 1);
	}
	private static bool validateCloneEndpoint(RectTransform content, int index)
	{
		if (content == null || index < 0 || index >= content.childCount) return false;
		Transform item = content.GetChild(index);
		return item != null && item.Find("Background") != null && item.Find("ContentLayer/Icon") != null && item.Find("ContentLayer/QualityFrame") != null &&
			item.Find("ContentLayer/StateLayer/Bind") != null && item.Find("ContentLayer/StateLayer/Lock") != null && item.Find("ContentLayer/TextLayer/Count") != null &&
			item.Find("ContentLayer/TextLayer/Level") != null && item.Find("Selected") != null;
	}
	private static bool validateFastResult(RectTransform content, int registered)
	{
		int fastImages = content.GetComponentsInChildren<FastRawImage>(true).Length;
		int fastTexts = content.GetComponentsInChildren<FastText>(true).Length;
		int fastRects = content.GetComponentsInChildren<RectTransform>(true).Length - 1;
		return fastImages == sCloneCount * 6 && fastTexts == sCloneCount * 2 && fastRects == sCloneCount * 12 && registered == sCloneCount * 8;
	}
	private static bool validateUGUIResult(RectTransform content)
	{
		int uguiImages = content.GetComponentsInChildren<RawImage>(true).Length;
		int uguiTexts = content.GetComponentsInChildren<TextMeshProUGUI>(true).Length;
		int uguiRects = content.GetComponentsInChildren<RectTransform>(true).Length - 1;
		return uguiImages == sCloneCount * 6 && uguiTexts == sCloneCount * 2 && uguiRects == sCloneCount * 12;
	}
	private static double median(CloneSample[] values, Func<CloneSample, double> selector)
	{
		double[] data = new double[values.Length];
		for (int i = 0; i < values.Length; ++i) { data[i] = selector(values[i]); }
		Array.Sort(data);
		return data[data.Length >> 1];
	}
	private static double median(double[] values)
	{
		double[] data = (double[])values.Clone();
		Array.Sort(data);
		return data[data.Length >> 1];
	}
	private static double medianData(DataCloneSample[] values, Func<DataCloneSample, double> selector)
	{
		double[] data = new double[values.Length];
		for (int i = 0; i < values.Length; ++i) { data[i] = selector(values[i]); }
		Array.Sort(data);
		return data[data.Length >> 1];
	}
	private static int medianDataInt(DataCloneSample[] values, Func<DataCloneSample, int> selector)
	{
		int[] data = new int[values.Length];
		for (int i = 0; i < values.Length; ++i) { data[i] = selector(values[i]); }
		Array.Sort(data);
		return data[data.Length >> 1];
	}
	private static bool allValid(CloneSample[] values)
	{
		for (int i = 0; i < values.Length; ++i) { if (!values[i].mValid) { return false; } }
		return true;
	}
	private static bool allDataValid(DataCloneSample[] values)
	{
		for (int i = 0; i < values.Length; ++i) { if (!values[i].mValid) { return false; } }
		return true;
	}
	private static CloneSample getMedianFlushSample(CloneSample[] values)
	{
		double target = median(values, value => value.mFlushMS);
		for (int i = 0; i < values.Length; ++i)
		{
			if (values[i].mFlushMS == target)
			{
				return values[i];
			}
		}
		return values.Length > 0 ? values[0] : default;
	}
	private static DataCloneSample getMedianFlushSample(DataCloneSample[] values)
	{
		double target = medianData(values, value => value.mFlushMS);
		for (int i = 0; i < values.Length; ++i)
		{
			if (values[i].mFlushMS == target)
			{
				return values[i];
			}
		}
		return values.Length > 0 ? values[0] : default;
	}
	private static void logFlushBreakdown(Action<object> log, string mode, double flushMS, FastUIFrameStats stats)
	{
		log("[V125 ItemClone Flush Breakdown] Mode=" + mode + " | Flush=" + flushMS.ToString("F4") + "ms | CanvasCPU=" + stats.mCPUTimeMS.ToString("F4") + "ms | Deferred=" + stats.mDeferredStructureFlushCPUTimeMS.ToString("F4") + "ms(H=" + stats.mDeferredHierarchyCollectCPUTimeMS.ToString("F4") + "/Order=" + stats.mDeferredRenderOrderCPUTimeMS.ToString("F4") + "/Range=" + stats.mDeferredTransformRangeCPUTimeMS.ToString("F4") + "/RegistryReuse=" + stats.mDeferredHierarchyRegistryReuseCount + ") | TransformRangePhase=Clear" + stats.mTransformRangeClearCPUTimeMS.ToString("F4") + "/Reserve" + stats.mTransformRangeReserveCPUTimeMS.ToString("F4") + "/Build" + stats.mTransformRangeBuildCPUTimeMS.ToString("F4") + "/FinalClose" + stats.mTransformRangeFinalCloseCPUTimeMS.ToString("F4") + "/Apply" + stats.mTransformRangeApplyCPUTimeMS.ToString("F4") + " | TransformRangeCount=ParentStep" + stats.mTransformRangeResolveParentStepCount + "/OpenCompare" + stats.mTransformRangeOpenDepthCompareCount + "/NodeAdd" + stats.mTransformRangeNodeAddCount + "/NodeClose" + stats.mTransformRangeCloseNodeCount + "/ElementMap" + stats.mTransformRangeElementMapCount + "/MaxDepth" + stats.mTransformRangeMaxOpenDepth + "/ReserveTarget" + stats.mTransformRangeNodeReserveTarget + "/NodeCap" + stats.mTransformRangeNodeListCapacity + "/MapCap" + stats.mTransformRangeNodeMapCapacity + "/HierarchyHint" + stats.mTransformRangeHierarchyCapacityHintCount + " | Dirty=" + stats.mDirtyProcessStageCPUTimeMS.ToString("F4") + "ms | DirtyDetail=E" + stats.mDirtyElementCount + "/T" + stats.mTransformDirtyElementCount + "/G" + stats.mGeometryDirtyElementCount + "/C" + stats.mColorDirtyElementCount + "/UV" + stats.mUVDirtyElementCount + "/QuadFast" + stats.mSimpleQuadGeometryFastPathElementCount + "/Rebuilt" + stats.mRebuiltVertexCount + " | Prewarm=" + stats.mInitialStoragePrewarmCPUTimeMS.ToString("F4") + "ms(VertexCap=" + stats.mInitialVertexStorageCapacity + "/Estimate=" + stats.mInitialVertexStorageBaseEstimate + "+" + stats.mInitialVertexStorageTextExtraEstimate + "/Hint" + stats.mInitialVertexStorageTextHintCount + ") | QuadBatch=F" + stats.mInitialSimpleQuadBatchFrameCount + "/Candidate" + stats.mInitialSimpleQuadBatchCandidateCount + "/Built" + stats.mInitialSimpleQuadBatchElementCount + "/V" + stats.mInitialSimpleQuadBatchVertexCount + "/Fallback" + stats.mInitialSimpleQuadBatchFallbackCount + "/CPU" + stats.mInitialSimpleQuadBatchCPUTimeMS.ToString("F4") + "ms/Partition" + stats.mInitialSimpleQuadPartitionCPUTimeMS.ToString("F4") + "ms/Scan" + stats.mInitialSimpleQuadPartitionScanCount + "/Remain" + stats.mInitialSimpleQuadRemainingDirtyCount + " | TextRangeBatch=F" + stats.mInitialSimpleTextRangeBatchFrameCount + "/Scan" + stats.mInitialSimpleTextRangeBatchScanCount + "/Candidate" + stats.mInitialSimpleTextRangeBatchCandidateCount + "/Built" + stats.mInitialSimpleTextRangeBatchElementCount + "/VCap" + stats.mInitialSimpleTextRangeBatchVertexCapacity + "/Fallback" + stats.mInitialSimpleTextRangeBatchFallbackCount + "/CPU" + stats.mInitialSimpleTextRangeBatchCPUTimeMS.ToString("F4") + "ms/Phase=" + formatTextRangeBatchPhase(stats) + " | TextBatch=Q" + stats.mSimpleTextBatchQueuedCount + "/W" + stats.mSimpleTextBatchWorkCount + "/R" + stats.mSimpleTextBatchRejectedCount + "/G" + stats.mSimpleTextBatchGlyphCount + "/P" + stats.mSimpleTextBatchPrepareCPUTimeMS.ToString("F4") + "/A" + stats.mSimpleTextBatchApplyCPUTimeMS.ToString("F4") + "ms | Visibility=" + stats.mVisibilityStageCPUTimeMS.ToString("F4") + "ms | Draw=" + stats.mDrawStructureStageCPUTimeMS.ToString("F4") + "ms(IndexBuild=" + stats.mIndexBuildCPUTimeMS.ToString("F4") + "/IndexUpload=" + stats.mIndexUploadCPUTimeMS.ToString("F4") + "/BatchRunBuild=" + stats.mBatchPatchRunsCPUTimeMS.ToString("F4") + "/BatchApply=" + stats.mBatchBuildCPUTimeMS.ToString("F4") + ") | SOA=" + stats.mSOABuildCPUTimeMS.ToString("F4") + "ms | Batch=" + stats.mBatchCount + " | BatchApply=" + stats.mBatchBuildCPUTimeMS.ToString("F4") + "ms(Fused=" + stats.mBatchFusedDirectCPUTimeMS.ToString("F4") + "/SubMesh=" + stats.mBatchSubMeshApplyCPUTimeMS.ToString("F4") + "/Material=" + stats.mBatchMaterialApplyCPUTimeMS.ToString("F4") + "/Texture=" + stats.mBatchTextureApplyCPUTimeMS.ToString("F4") + ") | SubMeshDescriptors=" + stats.mSubMeshDescriptorApplyCount + " | PropertyBlocks=" + stats.mPropertyBlockApplyCallCount + " | MaterialCalls=" + stats.mMaterialApplyCallCount);
		double fullDrawIndexKnownMS = stats.mFullDrawIndexPrepareCPUTimeMS + (stats.mFullDrawCompactIndexModeCount > 0 ? 0.0 : stats.mIndexUploadCPUTimeMS);
		double fullDrawMeshKnownMS = stats.mFullDrawMeshPrepareCPUTimeMS + stats.mFullDrawSetOrderCPUTimeMS + stats.mIndexBuildCPUTimeMS + stats.mBatchPatchRunsCPUTimeMS + fullDrawIndexKnownMS + stats.mBatchBuildCPUTimeMS + stats.mFullDrawMeshFinalizeCPUTimeMS;
		double fullDrawMeshResidualMS = System.Math.Max(0.0, stats.mFullDrawMeshCPUTimeMS - fullDrawMeshKnownMS);
		double fullDrawCanvasResidualMS = System.Math.Max(0.0, stats.mFullDrawTotalCPUTimeMS - stats.mFullDrawBatchStateCPUTimeMS - stats.mFullDrawSOACallCPUTimeMS - stats.mFullDrawMeshCPUTimeMS - stats.mFullDrawCleanupCPUTimeMS);
		double fullDrawStageResidualMS = System.Math.Max(0.0, stats.mDrawStructureStageCPUTimeMS - stats.mFullDrawTotalCPUTimeMS);
		log("[V252 Draw Full Breakdown] Context=ItemClone." + mode + " | Total=" + stats.mFullDrawTotalCPUTimeMS.ToString("F4") + "ms | Canvas=BatchState" + stats.mFullDrawBatchStateCPUTimeMS.ToString("F4") + "/SOACall" + stats.mFullDrawSOACallCPUTimeMS.ToString("F4") + "/Mesh" + stats.mFullDrawMeshCPUTimeMS.ToString("F4") + "/Cleanup" + stats.mFullDrawCleanupCPUTimeMS.ToString("F4") + " | Mesh=Prepare" + stats.mFullDrawMeshPrepareCPUTimeMS.ToString("F4") + "/SetOrder" + stats.mFullDrawSetOrderCPUTimeMS.ToString("F4") + "/IndexBuild" + stats.mIndexBuildCPUTimeMS.ToString("F4") + "/BatchRun" + stats.mBatchPatchRunsCPUTimeMS.ToString("F4") + "/IndexPrepare" + stats.mFullDrawIndexPrepareCPUTimeMS.ToString("F4") + "/IndexUpload" + stats.mIndexUploadCPUTimeMS.ToString("F4") + "/Compact" + stats.mFullDrawCompactIndexModeCount + "/BatchApply" + stats.mBatchBuildCPUTimeMS.ToString("F4") + "/Finalize" + stats.mFullDrawMeshFinalizeCPUTimeMS.ToString("F4") + "/Residual" + fullDrawMeshResidualMS.ToString("F4") + " | CanvasResidual=" + fullDrawCanvasResidualMS.ToString("F4") + " | StageResidual=" + fullDrawStageResidualMS.ToString("F4") + " | DiagnosticOnly=True");
	}
	private static double percentImprovement(double baseline, double current) { return baseline > 0.0 ? (baseline - current) / baseline * 100.0 : 0.0; }
	private static GameObject createFastCanvasRoot(Transform host, Material imageMaterial, out FastCanvas canvas, out RectTransform content)
	{
		GameObject root = new("V125_FastCloneCanvas", typeof(RectTransform));
		RectTransform rootRect = (RectTransform)root.transform;
		rootRect.SetParent(host, false);
		setupRect(rootRect, new Vector2(4096.0f, 4096.0f), new Vector3(40000.0f, 40000.0f, 0.0f));
		canvas = root.AddComponent<FastCanvas>();
		if (imageMaterial != null)
		{
			canvas.setDefaultMaterial(imageMaterial);
		}
		content = createRect("Content", rootRect, new Vector2(4096.0f, 4096.0f), Vector3.zero);
		return root;
	}
	private static GameObject createUGUICanvasRoot(Transform host, out RectTransform content)
	{
		GameObject root = new("V125_UGUICloneCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
		RectTransform rootRect = (RectTransform)root.transform;
		rootRect.SetParent(host, false);
		setupRect(rootRect, new Vector2(4096.0f, 4096.0f), new Vector3(40000.0f, 40000.0f, 0.0f));
		Canvas canvas = root.GetComponent<Canvas>();
		canvas.renderMode = RenderMode.ScreenSpaceOverlay;
		CanvasScaler scaler = root.GetComponent<CanvasScaler>();
		scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
		content = createRect("Content", rootRect, new Vector2(4096.0f, 4096.0f), Vector3.zero);
		return root;
	}
	private static GameObject createInactiveTemplateHost(string name)
	{
		GameObject root = new(name, typeof(RectTransform));
		root.SetActive(false);
		setupRect((RectTransform)root.transform, new Vector2(100.0f, 100.0f), Vector3.zero);
		return root;
	}
	private static RectTransform createFastItemTemplate(RectTransform parent, Texture textureA, Texture textureB, TMP_FontAsset font)
	{
		RectTransform root = createRect("ItemTemplate", parent, new Vector2(78.0f, 78.0f), Vector3.zero);
		root.gameObject.AddComponent<FastUIVisibility>();
		createFastRawImage("Background", root, new Vector2(78.0f, 78.0f), Vector3.zero, textureA, new Color(0.16f, 0.17f, 0.20f, 1.0f));
		RectTransform content = createRect("ContentLayer", root, new Vector2(78.0f, 78.0f), Vector3.zero);
		createFastRawImage("Icon", content, new Vector2(54.0f, 54.0f), new Vector3(0.0f, 4.0f, 0.0f), textureA, Color.white);
		createFastRawImage("QualityFrame", content, new Vector2(62.0f, 62.0f), new Vector3(0.0f, 4.0f, 0.0f), textureA, new Color(0.45f, 0.75f, 1.0f, 1.0f));
		RectTransform state = createRect("StateLayer", content, new Vector2(78.0f, 78.0f), Vector3.zero);
		createFastRawImage("Bind", state, new Vector2(15.0f, 15.0f), new Vector3(-24.0f, 24.0f, 0.0f), textureB, new Color(0.4f, 0.8f, 1.0f, 1.0f));
		createFastRawImage("Lock", state, new Vector2(15.0f, 15.0f), new Vector3(24.0f, 24.0f, 0.0f), textureB, new Color(1.0f, 0.65f, 0.2f, 1.0f));
		RectTransform textLayer = createRect("TextLayer", content, new Vector2(78.0f, 78.0f), Vector3.zero);
		createFastText("Count", textLayer, new Vector2(42.0f, 18.0f), new Vector3(15.0f, -25.0f, 0.0f), "0", 15.0f, FastUITextHorizontalAlignment.Right, font);
		createFastText("Level", textLayer, new Vector2(30.0f, 18.0f), new Vector3(-20.0f, -25.0f, 0.0f), "1", 14.0f, FastUITextHorizontalAlignment.Left, font);
		FastRawImage selected = createFastRawImage("Selected", root, new Vector2(68.0f, 68.0f), Vector3.zero, textureA, new Color(1.0f, 0.85f, 0.2f, 0.32f));
		selected.setVisible(false);
		return root;
	}
	private static RectTransform createUGUIItemTemplate(RectTransform parent, Texture textureA, Texture textureB, TMP_FontAsset font, Material imageMaterial)
	{
		RectTransform root = createRect("ItemTemplate", parent, new Vector2(78.0f, 78.0f), Vector3.zero);
		createUGUIRawImage("Background", root, new Vector2(78.0f, 78.0f), Vector3.zero, textureA, new Color(0.16f, 0.17f, 0.20f, 1.0f), imageMaterial);
		RectTransform content = createRect("ContentLayer", root, new Vector2(78.0f, 78.0f), Vector3.zero);
		createUGUIRawImage("Icon", content, new Vector2(54.0f, 54.0f), new Vector3(0.0f, 4.0f, 0.0f), textureA, Color.white, imageMaterial);
		createUGUIRawImage("QualityFrame", content, new Vector2(62.0f, 62.0f), new Vector3(0.0f, 4.0f, 0.0f), textureA, new Color(0.45f, 0.75f, 1.0f, 1.0f), imageMaterial);
		RectTransform state = createRect("StateLayer", content, new Vector2(78.0f, 78.0f), Vector3.zero);
		createUGUIRawImage("Bind", state, new Vector2(15.0f, 15.0f), new Vector3(-24.0f, 24.0f, 0.0f), textureB, new Color(0.4f, 0.8f, 1.0f, 1.0f), imageMaterial);
		createUGUIRawImage("Lock", state, new Vector2(15.0f, 15.0f), new Vector3(24.0f, 24.0f, 0.0f), textureB, new Color(1.0f, 0.65f, 0.2f, 1.0f), imageMaterial);
		RectTransform textLayer = createRect("TextLayer", content, new Vector2(78.0f, 78.0f), Vector3.zero);
		createUGUIText("Count", textLayer, new Vector2(42.0f, 18.0f), new Vector3(15.0f, -25.0f, 0.0f), "0", 15.0f, TextAlignmentOptions.Right, font);
		createUGUIText("Level", textLayer, new Vector2(30.0f, 18.0f), new Vector3(-20.0f, -25.0f, 0.0f), "1", 14.0f, TextAlignmentOptions.Left, font);
		RawImage selected = createUGUIRawImage("Selected", root, new Vector2(68.0f, 68.0f), Vector3.zero, textureA, new Color(1.0f, 0.85f, 0.2f, 0.32f), imageMaterial);
		selected.enabled = false;
		return root;
	}
	private static FastRawImage createFastRawImage(string name, RectTransform parent, Vector2 size, Vector3 position, Texture texture, Color color)
	{
		RectTransform rect = createRect(name, parent, size, position);
		FastRawImage image = rect.gameObject.AddComponent<FastRawImage>();
		image.setTexture(texture);
		image.setColor(color);
		return image;
	}
	private static FastText createFastText(string name, RectTransform parent, Vector2 size, Vector3 position, string text, float fontSize, FastUITextHorizontalAlignment alignment, TMP_FontAsset font)
	{
		RectTransform rect = createRect(name, parent, size, position);
		FastText label = rect.gameObject.AddComponent<FastText>();
		label.setFont(font);
		label.setFontSize(fontSize);
		label.setText(text);
		label.setWordWrap(false);
		label.setHorizontalAlignment(alignment);
		label.setVerticalAlignment(FastUITextVerticalAlignment.Middle);
		return label;
	}
	private static RawImage createUGUIRawImage(string name, RectTransform parent, Vector2 size, Vector3 position, Texture texture, Color color, Material imageMaterial)
	{
		RectTransform rect = createRect(name, parent, size, position);
		RawImage image = rect.gameObject.AddComponent<RawImage>();
		image.texture = texture;
		image.color = color;
		image.raycastTarget = false;
		if (imageMaterial != null)
		{
			image.material = imageMaterial;
		}
		return image;
	}
	private static TextMeshProUGUI createUGUIText(string name, RectTransform parent, Vector2 size, Vector3 position, string text, float fontSize, TextAlignmentOptions alignment, TMP_FontAsset font)
	{
		RectTransform rect = createRect(name, parent, size, position);
		TextMeshProUGUI label = rect.gameObject.AddComponent<TextMeshProUGUI>();
		label.font = font;
		label.fontSize = fontSize;
		label.text = text;
		label.alignment = alignment;
		label.raycastTarget = false;
		label.richText = true;
		label.overflowMode = TextOverflowModes.Overflow;
		return label;
	}
	private static RectTransform createRect(string name, Transform parent, Vector2 size, Vector3 position)
	{
		GameObject gameObject = new(name, typeof(RectTransform));
		RectTransform rect = (RectTransform)gameObject.transform;
		rect.SetParent(parent, false);
		setupRect(rect, size, position);
		return rect;
	}
	private static void setupRect(RectTransform rect, Vector2 size, Vector3 position)
	{
		rect.anchorMin = new Vector2(0.5f, 0.5f);
		rect.anchorMax = new Vector2(0.5f, 0.5f);
		rect.pivot = new Vector2(0.5f, 0.5f);
		rect.sizeDelta = size;
		rect.localPosition = position;
		rect.localScale = Vector3.one;
		rect.localRotation = Quaternion.identity;
	}
	private static void collectGC()
	{
		GC.Collect();
		GC.WaitForPendingFinalizers();
		GC.Collect();
	}
	private static double elapsedMS(long start) { return (Stopwatch.GetTimestamp() - start) * TICK_TO_MS; }
	private static double perItemUS(double ms) { return ms * 1000.0 / sCloneCount; }
	private static double anatomyPerItemUS(double ms) { return ms * 1000.0 / sAnatomyCloneCount; }
	private static double ratio(double numerator, double denominator) { return denominator > 0.0 ? numerator / denominator : 0.0; }
}
