using System;
using System.Collections;
using System.Diagnostics;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public static class FastUIItemCloneBenchmark
{
	private const int CLONE_COUNT = 2000;
	private const int SAMPLE_COUNT = 3;
	private const int ANATOMY_CLONE_COUNT = 1000;
	private const int ANATOMY_SAMPLE_COUNT = 3;
	private static readonly double TICK_TO_MS = 1000.0 / Stopwatch.Frequency;
	private struct CloneSample
	{
		public double mCloneMS;
		public double mFlushMS;
		public double mTotalReadyMS;
		public FastUIFrameStats mFlushStats;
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
		public bool mValid;
	}
	public static IEnumerator run(Action<object> log, Transform host, Texture textureA, Texture textureB, TMP_FontAsset font, Material imageMaterial)
	{
		log ??= _ => { };
		if (host == null || font == null)
		{
			log("[V125 ItemClone] Skipped=True | Reason=" + (host == null ? "HostNull" : "FontNull"));
			yield break;
		}
		log("[V125 ItemClone] Begin | CloneCount=" + CLONE_COUNT + " | Samples=" + SAMPLE_COUNT + " | Baseline=Object.Instantiate | FastPath=CloneData+DeferredBulkRegister | NodeCache=False");
		yield return validateTemplateShape(log, textureA, textureB, font, imageMaterial);
		double baselineFastClone = 0.0;
		double baselineFastTotal = 0.0;
		double utilityClone = 0.0;
		double utilityFlush = 0.0;
		double utilityTotal = 0.0;
		double uguiTotal = 0.0;
		yield return runSyncLoop(log, host, textureA, textureB, font, imageMaterial, (cloneMS, totalMS) => { baselineFastClone = cloneMS; baselineFastTotal = totalMS; });
		yield return runCloneData(log, host, textureA, textureB, font, imageMaterial, baselineFastClone, baselineFastTotal, (cloneMS, flushMS, totalMS, currentUGUITotal) => { utilityClone = cloneMS; utilityFlush = flushMS; utilityTotal = totalMS; uguiTotal = currentUGUITotal; });
		yield return runParentSOACloneData(log, host, textureA, textureB, font, imageMaterial, utilityClone, utilityFlush, utilityTotal, uguiTotal);
		yield return runInstantiateAnatomy(log, textureA, textureB, font);
		log("[V125 ItemClone] Complete");
	}

	private static IEnumerator runInstantiateAnatomy(Action<object> log, Texture textureA, Texture textureB, TMP_FontAsset font)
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
			samples[i] = new double[ANATOMY_SAMPLE_COUNT];
		}
		int[,] order =
		{
			{ 0, 1, 2, 3, 4, 5, 6, 7, 8 },
			{ 8, 7, 6, 5, 4, 3, 2, 1, 0 },
			{ 2, 5, 8, 1, 4, 7, 0, 3, 6 },
		};
		log("[V125 InstantiateAnatomy] Begin | CloneCount=" + ANATOMY_CLONE_COUNT + " | Samples=" + ANATOMY_SAMPLE_COUNT +
			" | Variants=Root1,Flat12,Shape12,Images6,Texts2,Graphics8,Visibility1,Components9,FullConfigured" +
			" | TargetParentActiveInHierarchy=False | Purpose=StructuralObjectAndComponentCloneCost");
		for (int round = 0; round < ANATOMY_SAMPLE_COUNT; ++round)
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
		for (int i = 0; i < ANATOMY_CLONE_COUNT; ++i)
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
	private static IEnumerator runSyncLoop(Action<object> log, Transform host, Texture textureA, Texture textureB, TMP_FontAsset font, Material imageMaterial, Action<double, double> completed)
	{
		CloneSample[] fastSamples = new CloneSample[SAMPLE_COUNT];
		CloneSample[] uguiSamples = new CloneSample[SAMPLE_COUNT];
		for (int sample = 0; sample < SAMPLE_COUNT; ++sample)
		{
			if ((sample & 1) == 0)
			{
				yield return measureFastBaseline(host, textureA, textureB, font, imageMaterial, value => fastSamples[sample] = value);
				yield return measureUGUI(host, textureA, textureB, font, imageMaterial, value => uguiSamples[sample] = value);
			}
			else
			{
				yield return measureUGUI(host, textureA, textureB, font, imageMaterial, value => uguiSamples[sample] = value);
				yield return measureFastBaseline(host, textureA, textureB, font, imageMaterial, value => fastSamples[sample] = value);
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
		completed?.Invoke(fastClone, fastTotal);
	}
	private static IEnumerator runCloneData(Action<object> log, Transform host, Texture textureA, Texture textureB, TMP_FontAsset font, Material imageMaterial,
		double baselineFastClone, double baselineFastTotal, Action<double, double, double, double> completed)
	{
		DataCloneSample[] fastSamples = new DataCloneSample[SAMPLE_COUNT];
		CloneSample[] uguiSamples = new CloneSample[SAMPLE_COUNT];
		for (int sample = 0; sample < SAMPLE_COUNT; ++sample)
		{
			if ((sample & 1) == 0)
			{
				yield return measureFastCloneData(host, textureA, textureB, font, imageMaterial, value => fastSamples[sample] = value);
				yield return measureUGUI(host, textureA, textureB, font, imageMaterial, value => uguiSamples[sample] = value);
			}
			else
			{
				yield return measureUGUI(host, textureA, textureB, font, imageMaterial, value => uguiSamples[sample] = value);
				yield return measureFastCloneData(host, textureA, textureB, font, imageMaterial, value => fastSamples[sample] = value);
			}
		}
		double clone = medianData(fastSamples, value => value.mCloneMS);
		double flush = medianData(fastSamples, value => value.mFlushMS);
		double total = medianData(fastSamples, value => value.mTotalReadyMS);
		double uguiClone = median(uguiSamples, value => value.mCloneMS);
		double uguiTotal = median(uguiSamples, value => value.mTotalReadyMS);
		double bulkRegisterMS = medianData(fastSamples, value => value.mBulkRegisterMS);
		int bulkRegisterCount = medianDataInt(fastSamples, value => value.mBulkRegisterCount);
		int bulkRegisterFlushCount = medianDataInt(fastSamples, value => value.mBulkRegisterFlushCount);
		log("[V125 ItemClone FastUtility Clone2000] Fast=" + clone.ToString("F4") + "ms(" + perItemUS(clone).ToString("F3") + "us/item) | BaselineFast=" + baselineFastClone.ToString("F4") + "ms/Improvement=" + percentImprovement(baselineFastClone, clone).ToString("F1") + "% | UGUI=" + uguiClone.ToString("F4") + "ms | UGUI/Fast=" + ratio(uguiClone, clone).ToString("F2") + "x");
		log("[V125 ItemClone FastUtility BulkRegister] Elements=" + bulkRegisterCount + " | Flushes=" + bulkRegisterFlushCount + " | CPU=" + bulkRegisterMS.ToString("F4") + "ms | ShareOfClone=" + ratio(bulkRegisterMS, clone).ToString("P1") + " | CloneWithoutBulkRegister=" + Math.Max(0.0, clone - bulkRegisterMS).ToString("F4") + "ms");
		log("[V125 ItemClone FastUtility FirstFullFlush] Fast=" + flush.ToString("F4") + "ms");
		log("[V125 ItemClone FastUtility TotalReady] Fast=" + total.ToString("F4") + "ms | BaselineFast=" + baselineFastTotal.ToString("F4") + "ms/Improvement=" + percentImprovement(baselineFastTotal, total).ToString("F1") + "% | UGUI=" + uguiTotal.ToString("F4") + "ms | UGUI/Fast=" + ratio(uguiTotal, total).ToString("F2") + "x | FastValid=" + allDataValid(fastSamples) + " | UGUIValid=" + allValid(uguiSamples));
		DataCloneSample medianFlushSample = getMedianFlushSample(fastSamples);
		logFlushBreakdown(log, "FastUtility", medianFlushSample.mFlushMS, medianFlushSample.mFlushStats);
		completed?.Invoke(clone, flush, total, uguiTotal);
	}
	private static IEnumerator runParentSOACloneData(Action<object> log, Transform host, Texture textureA, Texture textureB, TMP_FontAsset font, Material imageMaterial,
		double utilityClone, double utilityFlush, double utilityTotal, double uguiTotal)
	{
		DataCloneSample[] samples = new DataCloneSample[SAMPLE_COUNT];
		for (int sample = 0; sample < SAMPLE_COUNT; ++sample)
		{
			yield return measureFastParentSOACloneData(host, textureA, textureB, font, imageMaterial, value => samples[sample] = value);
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
	private static IEnumerator measureFastBaseline(Transform host, Texture textureA, Texture textureB, TMP_FontAsset font, Material imageMaterial, Action<CloneSample> completed)
	{
		GameObject canvasRoot = createFastCanvasRoot(host, imageMaterial, out FastCanvas canvas, out RectTransform content);
		GameObject templateHost = createInactiveTemplateHost("V125_FastSyncTemplateHost");
		RectTransform template = createFastItemTemplate((RectTransform)templateHost.transform, textureA, textureB, font);
		template.gameObject.SetActive(true);
		canvas.flushFrameNow();
		collectGC();
		long start = Stopwatch.GetTimestamp();
		for (int i = 0; i < CLONE_COUNT; ++i)
		{
			UnityEngine.Object.Instantiate(template.gameObject, content, false);
		}
		double cloneMS = elapsedMS(start);
		start = Stopwatch.GetTimestamp();
		FastUIFrameStats flushStats = canvas.flushFrameNow();
		double flushMS = elapsedMS(start);
		bool valid = validateFastResult(content, canvas.getRenderElementCount());
		completed?.Invoke(new CloneSample { mCloneMS = cloneMS, mFlushMS = flushMS, mTotalReadyMS = cloneMS + flushMS, mFlushStats = flushStats, mValid = valid });
		UnityEngine.Object.Destroy(canvasRoot);
		UnityEngine.Object.Destroy(templateHost);
		yield return null;
	}
	private static IEnumerator measureFastCloneData(Transform host, Texture textureA, Texture textureB, TMP_FontAsset font, Material imageMaterial, Action<DataCloneSample> completed)
	{
		GameObject canvasRoot = createFastCanvasRoot(host, imageMaterial, out FastCanvas canvas, out RectTransform content);
		GameObject templateHost = createInactiveTemplateHost("V125_FastUtilityTemplateHost");
		RectTransform template = createFastItemTemplate((RectTransform)templateHost.transform, textureA, textureB, font);
		template.gameObject.SetActive(true);
		canvas.flushFrameNow();
		collectGC();
		long start = Stopwatch.GetTimestamp();
		FastUICloneUtility.instantiate(template.gameObject, content, CLONE_COUNT);
		double cloneMS = elapsedMS(start);
		double bulkRegisterMS = FastUICloneUtility.getLastBulkRegisterCPUTimeMS();
		int bulkRegisterCount = FastUICloneUtility.getLastBulkRegisterCount();
		int bulkRegisterFlushCount = FastUICloneUtility.getLastBulkRegisterFlushCount();
		start = Stopwatch.GetTimestamp();
		FastUIFrameStats flushStats = canvas.flushFrameNow();
		double flushMS = elapsedMS(start);
		bool valid = validateFastResult(content, canvas.getRenderElementCount());
		completed?.Invoke(new DataCloneSample { mCloneMS = cloneMS, mFlushMS = flushMS, mTotalReadyMS = cloneMS + flushMS, mBulkRegisterMS = bulkRegisterMS, mBulkRegisterCount = bulkRegisterCount, mBulkRegisterFlushCount = bulkRegisterFlushCount, mFlushStats = flushStats, mValid = valid });
		UnityEngine.Object.Destroy(canvasRoot);
		UnityEngine.Object.Destroy(templateHost);
		yield return null;
	}
	private static IEnumerator measureFastParentSOACloneData(Transform host, Texture textureA, Texture textureB, TMP_FontAsset font, Material imageMaterial, Action<DataCloneSample> completed)
	{
		GameObject canvasRoot = createFastCanvasRoot(host, imageMaterial, out FastCanvas canvas, out RectTransform content);
		FastSOARenderGroup group = content.gameObject.AddComponent<FastSOARenderGroup>();
		GameObject templateHost = createInactiveTemplateHost("V125_FastParentSOACloneTemplateHost");
		RectTransform template = createFastItemTemplate((RectTransform)templateHost.transform, textureA, textureB, font);
		template.gameObject.SetActive(true);
		canvas.flushFrameNow();
		collectGC();
		long start = Stopwatch.GetTimestamp();
		FastUICloneUtility.instantiate(template.gameObject, content, CLONE_COUNT);
		double cloneMS = elapsedMS(start);
		double bulkRegisterMS = FastUICloneUtility.getLastBulkRegisterCPUTimeMS();
		int bulkRegisterCount = FastUICloneUtility.getLastBulkRegisterCount();
		int bulkRegisterFlushCount = FastUICloneUtility.getLastBulkRegisterFlushCount();
		start = Stopwatch.GetTimestamp();
		FastUIFrameStats flushStats = canvas.flushFrameNow();
		double flushMS = elapsedMS(start);
		bool valid = validateFastResult(content, canvas.getRenderElementCount()) && group != null && group.getLastBuildValid() && flushStats.mSOAConvertedGroupCount >= 1 && flushStats.mSOARecordCount >= CLONE_COUNT && flushStats.mBatchCount <= 4;
		completed?.Invoke(new DataCloneSample { mCloneMS = cloneMS, mFlushMS = flushMS, mTotalReadyMS = cloneMS + flushMS, mBulkRegisterMS = bulkRegisterMS, mBulkRegisterCount = bulkRegisterCount, mBulkRegisterFlushCount = bulkRegisterFlushCount, mFlushStats = flushStats, mValid = valid });
		UnityEngine.Object.Destroy(canvasRoot);
		UnityEngine.Object.Destroy(templateHost);
		yield return null;
	}
	private static IEnumerator measureUGUI(Transform host, Texture textureA, Texture textureB, TMP_FontAsset font, Material imageMaterial, Action<CloneSample> completed)
	{
		GameObject canvasRoot = createUGUICanvasRoot(host, out RectTransform content);
		GameObject templateHost = createInactiveTemplateHost("V125_UGUICloneTemplateHost");
		RectTransform template = createUGUIItemTemplate((RectTransform)templateHost.transform, textureA, textureB, font, imageMaterial);
		template.gameObject.SetActive(true);
		Canvas.ForceUpdateCanvases();
		collectGC();
		long start = Stopwatch.GetTimestamp();
		for (int i = 0; i < CLONE_COUNT; ++i)
		{
			UnityEngine.Object.Instantiate(template.gameObject, content, false);
		}
		double cloneMS = elapsedMS(start);
		start = Stopwatch.GetTimestamp();
		Canvas.ForceUpdateCanvases();
		double flushMS = elapsedMS(start);
		bool valid = validateUGUIResult(content);
		completed?.Invoke(new CloneSample { mCloneMS = cloneMS, mFlushMS = flushMS, mTotalReadyMS = cloneMS + flushMS, mValid = valid });
		UnityEngine.Object.Destroy(canvasRoot);
		UnityEngine.Object.Destroy(templateHost);
		yield return null;
	}
	private static bool validateFastResult(RectTransform content, int registered)
	{
		int fastImages = content.GetComponentsInChildren<FastRawImage>(true).Length;
		int fastTexts = content.GetComponentsInChildren<FastText>(true).Length;
		int fastRects = content.GetComponentsInChildren<RectTransform>(true).Length - 1;
		return fastImages == CLONE_COUNT * 6 && fastTexts == CLONE_COUNT * 2 && fastRects == CLONE_COUNT * 12 && registered == CLONE_COUNT * 8;
	}
	private static bool validateUGUIResult(RectTransform content)
	{
		int uguiImages = content.GetComponentsInChildren<RawImage>(true).Length;
		int uguiTexts = content.GetComponentsInChildren<TextMeshProUGUI>(true).Length;
		int uguiRects = content.GetComponentsInChildren<RectTransform>(true).Length - 1;
		return uguiImages == CLONE_COUNT * 6 && uguiTexts == CLONE_COUNT * 2 && uguiRects == CLONE_COUNT * 12;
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
		log("[V125 ItemClone Flush Breakdown] Mode=" + mode + " | Flush=" + flushMS.ToString("F4") + "ms | CanvasCPU=" + stats.mCPUTimeMS.ToString("F4") + "ms | Deferred=" + stats.mDeferredStructureFlushCPUTimeMS.ToString("F4") + "ms(H=" + stats.mDeferredHierarchyCollectCPUTimeMS.ToString("F4") + "/Order=" + stats.mDeferredRenderOrderCPUTimeMS.ToString("F4") + "/Range=" + stats.mDeferredTransformRangeCPUTimeMS.ToString("F4") + ") | Dirty=" + stats.mDirtyProcessStageCPUTimeMS.ToString("F4") + "ms | DirtyDetail=E" + stats.mDirtyElementCount + "/T" + stats.mTransformDirtyElementCount + "/G" + stats.mGeometryDirtyElementCount + "/C" + stats.mColorDirtyElementCount + "/UV" + stats.mUVDirtyElementCount + "/QuadFast" + stats.mSimpleQuadGeometryFastPathElementCount + "/Rebuilt" + stats.mRebuiltVertexCount + " | TextBatch=Q" + stats.mSimpleTextBatchQueuedCount + "/W" + stats.mSimpleTextBatchWorkCount + "/R" + stats.mSimpleTextBatchRejectedCount + "/G" + stats.mSimpleTextBatchGlyphCount + "/P" + stats.mSimpleTextBatchPrepareCPUTimeMS.ToString("F4") + "/A" + stats.mSimpleTextBatchApplyCPUTimeMS.ToString("F4") + "ms | Visibility=" + stats.mVisibilityStageCPUTimeMS.ToString("F4") + "ms | Draw=" + stats.mDrawStructureStageCPUTimeMS.ToString("F4") + "ms | SOA=" + stats.mSOABuildCPUTimeMS.ToString("F4") + "ms | Batch=" + stats.mBatchCount + " | BatchApply=" + stats.mBatchBuildCPUTimeMS.ToString("F4") + "ms(Fused=" + stats.mBatchFusedDirectCPUTimeMS.ToString("F4") + "/SubMesh=" + stats.mBatchSubMeshApplyCPUTimeMS.ToString("F4") + "/Material=" + stats.mBatchMaterialApplyCPUTimeMS.ToString("F4") + "/Texture=" + stats.mBatchTextureApplyCPUTimeMS.ToString("F4") + ") | SubMeshDescriptors=" + stats.mSubMeshDescriptorApplyCount + " | PropertyBlocks=" + stats.mPropertyBlockApplyCallCount + " | MaterialCalls=" + stats.mMaterialApplyCallCount);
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
	private static double perItemUS(double ms) { return ms * 1000.0 / CLONE_COUNT; }
	private static double anatomyPerItemUS(double ms) { return ms * 1000.0 / ANATOMY_CLONE_COUNT; }
	private static double ratio(double numerator, double denominator) { return denominator > 0.0 ? numerator / denominator : 0.0; }
}
