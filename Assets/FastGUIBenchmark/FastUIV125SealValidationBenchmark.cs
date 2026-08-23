using System;
using System.Collections;
using System.Diagnostics;
using TMPro;
using UnityEngine;

public static class FastUIV125SealValidationBenchmark
{
	private const int CLONE_COUNT = 2000;
	private const int SAMPLE_COUNT = 3;
	private const int AUTO_INDEX_SMALL_COUNT = 2000;
	private const int AUTO_INDEX_EXPAND_COUNT = 256;
	private static readonly double TICK_TO_MS = 1000.0 / Stopwatch.Frequency;
	private struct CloneSample
	{
		public double mCloneMS;
		public double mFlushMS;
		public double mTotalMS;
		public double mBulkRegisterMS;
		public bool mValid;
		public FastUIVirtualizationStats mStats;
	}
	public static IEnumerator run(Action<object> log, Transform host, Texture textureA, Texture textureB, TMP_FontAsset font, Material imageMaterial)
	{
		log ??= _ => { };
		if (host == null || font == null)
		{
			log("[V125.1 SealValidation] Skipped=True | Reason=" + (host == null ? "HostNull" : "FontNull"));
			yield break;
		}
		log("[V125.1 SealValidation] Begin | Scope=VirtualStaticVisual+AutoIndexTransition | OldBenchmarksUntouched=True");
		yield return runVirtualization(log, host, textureA, textureB, font, imageMaterial);
		yield return runAutoIndexTransition(log, host, textureA, textureB, font, imageMaterial);
		log("[V125.1 SealValidation] Complete");
	}
	private static IEnumerator runVirtualization(Action<object> log, Transform host, Texture textureA, Texture textureB, TMP_FontAsset font, Material imageMaterial)
	{
		CloneSample[] normalSamples = new CloneSample[SAMPLE_COUNT];
		CloneSample[] virtualSamples = new CloneSample[SAMPLE_COUNT];
		log("[V125.1 Virtualization] Begin | CloneCount=" + CLONE_COUNT + " | Samples=" + SAMPLE_COUNT + " | SeparateBenchmark=True");
		for (int i = 0; i < SAMPLE_COUNT; ++i)
		{
			yield return measureClone(host, textureA, textureB, font, imageMaterial, false, value => normalSamples[i] = value);
			yield return measureClone(host, textureA, textureB, font, imageMaterial, true, value => virtualSamples[i] = value);
		}
		double normalClone = median(normalSamples, value => value.mCloneMS);
		double normalFlush = median(normalSamples, value => value.mFlushMS);
		double normalTotal = median(normalSamples, value => value.mTotalMS);
		double virtualClone = median(virtualSamples, value => value.mCloneMS);
		double virtualFlush = median(virtualSamples, value => value.mFlushMS);
		double virtualTotal = median(virtualSamples, value => value.mTotalMS);
		double virtualBulk = median(virtualSamples, value => value.mBulkRegisterMS);
		FastUIVirtualizationStats stats = virtualSamples[0].mStats;
		bool valid = allValid(normalSamples) && allValid(virtualSamples) && stats.mEnabled && stats.mSourceRectCount == 12 && stats.mRuntimeRectCount == 8 && stats.mVirtualizedNodeCount == 4 && stats.mVirtualGroupCount == 3 && stats.mVirtualQuadCount == 4 && stats.mRejectedMarkerCount == 0;
		log("[V125.1 Virtualization Shape] " + stats + " | RetainedAccessNodes=Icon,Count,Level,Selected | StaticVirtualNodes=Background,QualityFrame,Bind,Lock");
		log("[V125.1 Virtualization Clone2000] Normal=" + normalClone.ToString("F4") + "ms | Virtual=" + virtualClone.ToString("F4") + "ms | Improvement=" + improvement(normalClone, virtualClone).ToString("F1") + "% | VirtualBulkRegister=" + virtualBulk.ToString("F4") + "ms");
		log("[V125.1 Virtualization FirstFullFlush] Normal=" + normalFlush.ToString("F4") + "ms | Virtual=" + virtualFlush.ToString("F4") + "ms | Improvement=" + improvement(normalFlush, virtualFlush).ToString("F1") + "%");
		log("[V125.1 Virtualization TotalReady] Normal=" + normalTotal.ToString("F4") + "ms | Virtual=" + virtualTotal.ToString("F4") + "ms | Improvement=" + improvement(normalTotal, virtualTotal).ToString("F1") + "% | Valid=" + valid);
	}
	private static IEnumerator measureClone(Transform host, Texture textureA, Texture textureB, TMP_FontAsset font, Material imageMaterial, bool virtualized, Action<CloneSample> completed)
	{
		GameObject canvasRoot = createFastCanvasRoot(host, imageMaterial, virtualized ? "V1251_VirtualCloneCanvas" : "V1251_NormalCloneCanvas", out FastCanvas canvas, out RectTransform content);
		GameObject templateHost = createInactiveTemplateHost(virtualized ? "V1251_VirtualTemplateHost" : "V1251_NormalTemplateHost");
		RectTransform template = virtualized ? createVirtualizableFastItemTemplate((RectTransform)templateHost.transform, textureA, textureB, font) : createFastItemTemplate((RectTransform)templateHost.transform, textureA, textureB, font);
		canvas.flushFrameNow();
		collectGC();
		long start = Stopwatch.GetTimestamp();
		FastUICloneUtility.instantiate(template.gameObject, content, CLONE_COUNT);
		double cloneMS = elapsedMS(start);
		double bulkMS = FastUICloneUtility.getLastBulkRegisterCPUTimeMS();
		start = Stopwatch.GetTimestamp();
		canvas.flushFrameNow();
		double flushMS = elapsedMS(start);
		FastUIVirtualizationStats stats = FastUICloneUtility.getLastVirtualizationStats();
		bool valid = virtualized ? validateVirtualResult(content, canvas.getRenderElementCount(), stats) : validateNormalResult(content, canvas.getRenderElementCount());
		completed?.Invoke(new CloneSample { mCloneMS = cloneMS, mFlushMS = flushMS, mTotalMS = cloneMS + flushMS, mBulkRegisterMS = bulkMS, mValid = valid, mStats = stats });
		UnityEngine.Object.Destroy(canvasRoot);
		UnityEngine.Object.Destroy(templateHost);
		yield return null;
	}
	private static IEnumerator runAutoIndexTransition(Action<object> log, Transform host, Texture textureA, Texture textureB, TMP_FontAsset font, Material imageMaterial)
	{
		log("[V125.1 AutoIndex] Begin | SmallItems=" + AUTO_INDEX_SMALL_COUNT + " | ExpandItems=" + AUTO_INDEX_EXPAND_COUNT + " | Require=UInt16Patch->UInt32Upgrade->UInt32Patch");
		GameObject canvasRoot = createFastCanvasRoot(host, imageMaterial, "V1251_AutoIndexCanvas", out FastCanvas canvas, out RectTransform content);
		GameObject templateHost = createInactiveTemplateHost("V1251_AutoIndexTemplateHost");
		RectTransform template = createVirtualizableFastItemTemplate((RectTransform)templateHost.transform, textureA, textureB, font);
		FastUIVirtualizationStats virtualStats = FastUICloneUtility.prepareTemplate(template.gameObject);
		FastUICloneUtility.instantiate(template.gameObject, content, AUTO_INDEX_SMALL_COUNT);
		canvas.flushFrameNow();
		FastUIMeshRenderer renderer = canvas.getMeshRenderer();
		FastRawImage selected = findFirstSelected(content);
		selected?.setVisible(true);
		canvas.flushFrameNow();
		string smallFormat = renderer != null ? renderer.getGPUIndexFormat().ToString() : "None";
		int smallStride = renderer != null ? renderer.getGPUIndexStride() : 0;
		int smallVertexSpan = renderer != null ? renderer.getVertexSpan() : 0;
		string smallDirect = renderer != null ? renderer.getDirectGPUIndexStatus() : "RendererNull";
		bool smallPatch = containsDirectWrite(smallDirect, "16");
		log("[V125.1 AutoIndex Small] VertexSpan=" + smallVertexSpan + " | Format=" + smallFormat + "/" + smallStride + "B | DirectPatch=" + smallPatch + " | Status=" + smallDirect);
		FastUICloneUtility.instantiate(template.gameObject, content, AUTO_INDEX_EXPAND_COUNT);
		canvas.flushFrameNow();
		selected?.setVisible(false);
		canvas.flushFrameNow();
		string expandedFormat = renderer != null ? renderer.getGPUIndexFormat().ToString() : "None";
		int expandedStride = renderer != null ? renderer.getGPUIndexStride() : 0;
		int expandedVertexSpan = renderer != null ? renderer.getVertexSpan() : 0;
		string expandedDirect = renderer != null ? renderer.getDirectGPUIndexStatus() : "RendererNull";
		bool expandedPatch = containsDirectWrite(expandedDirect, "32");
		bool valid = virtualStats.mEnabled && selected != null && smallVertexSpan > 0 && smallVertexSpan <= ushort.MaxValue && smallFormat == "UInt16" && smallStride == sizeof(ushort) && smallPatch && smallDirect.Contains("/Fallback=0/") && expandedVertexSpan > ushort.MaxValue && expandedFormat == "UInt32" && expandedStride == sizeof(int) && expandedPatch && expandedDirect.Contains("/Fallback=0/") && expandedDirect.Contains("/FormatUpgrades=1");
		log("[V125.1 AutoIndex Expanded] TotalItems=" + (AUTO_INDEX_SMALL_COUNT + AUTO_INDEX_EXPAND_COUNT) + " | VertexSpan=" + expandedVertexSpan + " | Format=" + expandedFormat + "/" + expandedStride + "B | DirectPatch=" + expandedPatch + " | Status=" + expandedDirect);
		log("[V125.1 AutoIndex Result] UInt16Direct=" + smallPatch + " | UpgradeToUInt32=" + (expandedFormat == "UInt32" && expandedDirect.Contains("/FormatUpgrades=1")) + " | UInt32Direct=" + expandedPatch + " | Fallback0=" + (smallDirect.Contains("/Fallback=0/") && expandedDirect.Contains("/Fallback=0/")) + " | Valid=" + valid);
		UnityEngine.Object.Destroy(canvasRoot);
		UnityEngine.Object.Destroy(templateHost);
		yield return null;
	}
	private static bool containsDirectWrite(string status, string bits)
	{
		return status != null && (status.Contains("/LastWrite=SetData" + bits + "/") || status.Contains("/LastWrite=LockBufferForWrite" + bits + "/"));
	}
	private static FastRawImage findFirstSelected(RectTransform content)
	{
		if (content == null || content.childCount <= 0)
		{
			return null;
		}
		Transform selected = content.GetChild(0).Find("Selected");
		return selected != null ? selected.GetComponent<FastRawImage>() : null;
	}
	private static bool validateNormalResult(RectTransform content, int registered)
	{
		return content.GetComponentsInChildren<FastRawImage>(true).Length == CLONE_COUNT * 6 && content.GetComponentsInChildren<FastText>(true).Length == CLONE_COUNT * 2 && content.GetComponentsInChildren<RectTransform>(true).Length - 1 == CLONE_COUNT * 12 && registered == CLONE_COUNT * 8;
	}
	private static bool validateVirtualResult(RectTransform content, int registered, FastUIVirtualizationStats stats)
	{
		int expectedRealImages = 6 - stats.mVirtualizedNodeCount;
		int expectedRender = expectedRealImages + stats.mVirtualGroupCount + 2;
		return stats.mEnabled && content.GetComponentsInChildren<FastRawImage>(true).Length == CLONE_COUNT * expectedRealImages && content.GetComponentsInChildren<FastUIVirtualRawImageGroup>(true).Length == CLONE_COUNT * stats.mVirtualGroupCount && content.GetComponentsInChildren<FastText>(true).Length == CLONE_COUNT * 2 && content.GetComponentsInChildren<RectTransform>(true).Length - 1 == CLONE_COUNT * stats.mRuntimeRectCount && registered == CLONE_COUNT * expectedRender && validateVirtualRenderOrder(content);
	}
	private static bool validateVirtualRenderOrder(RectTransform content)
	{
		if (content == null || content.childCount <= 0)
		{
			return false;
		}
		Transform item = content.GetChild(0);
		Transform contentLayer = item.Find("ContentLayer");
		Transform stateLayer = item.Find("ContentLayer/StateLayer");
		Transform countNode = item.Find("ContentLayer/TextLayer/Count");
		Transform levelNode = item.Find("ContentLayer/TextLayer/Level");
		Transform selectedNode = item.Find("Selected");
		if (contentLayer == null || stateLayer == null || countNode == null || levelNode == null || selectedNode == null)
		{
			return false;
		}
		FastUIVirtualRawImageGroup background = item.GetComponent<FastUIVirtualRawImageGroup>();
		FastRawImage icon = contentLayer.Find("Icon")?.GetComponent<FastRawImage>();
		FastUIVirtualRawImageGroup quality = contentLayer.GetComponent<FastUIVirtualRawImageGroup>();
		FastUIVirtualRawImageGroup state = stateLayer.GetComponent<FastUIVirtualRawImageGroup>();
		FastText count = countNode.GetComponent<FastText>();
		FastText level = levelNode.GetComponent<FastText>();
		FastRawImage selected = selectedNode.GetComponent<FastRawImage>();
		return background != null && icon != null && quality != null && state != null && count != null && level != null && selected != null && background.getRenderOrderIndex() < icon.getRenderOrderIndex() && icon.getRenderOrderIndex() < quality.getRenderOrderIndex() && quality.getRenderOrderIndex() < state.getRenderOrderIndex() && state.getRenderOrderIndex() < count.getRenderOrderIndex() && count.getRenderOrderIndex() < level.getRenderOrderIndex() && level.getRenderOrderIndex() < selected.getRenderOrderIndex();
	}
	private static GameObject createFastCanvasRoot(Transform host, Material imageMaterial, string name, out FastCanvas canvas, out RectTransform content)
	{
		GameObject root = new(name, typeof(RectTransform));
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
	private static RectTransform createVirtualizableFastItemTemplate(RectTransform parent, Texture textureA, Texture textureB, TMP_FontAsset font)
	{
		RectTransform source = createFastItemTemplate(parent, textureA, textureB, font);
		markVirtualStaticRawImage(source, "Background");
		markVirtualStaticRawImage(source, "ContentLayer/QualityFrame");
		markVirtualStaticRawImage(source, "ContentLayer/StateLayer/Bind");
		markVirtualStaticRawImage(source, "ContentLayer/StateLayer/Lock");
		RectTransform baked = createBakedVirtualFastItemTemplate(parent, textureA, textureB, font);
		baked.gameObject.name = "ItemTemplate.FastGUIBaked";
		FastUIVirtualizationSource virtualizationSource = source.gameObject.AddComponent<FastUIVirtualizationSource>();
		virtualizationSource.configureBakedTemplate(baked.gameObject, new FastUIVirtualizationStats(true, 12, 8, 4, 3, 4, 0));
		return source;
	}
	private static RectTransform createBakedVirtualFastItemTemplate(RectTransform parent, Texture textureA, Texture textureB, TMP_FontAsset font)
	{
		RectTransform root = createRect("ItemTemplate.FastGUIBaked", parent, new Vector2(78.0f, 78.0f), Vector3.zero);
		root.gameObject.AddComponent<FastUIVisibility>();
		FastUIVirtualRawImageGroup background = addVirtualGroup(root, textureA, 0, createVirtualQuad(new Vector2(78.0f, 78.0f), Vector3.zero, new Color(0.16f, 0.17f, 0.20f, 1.0f)));
		RectTransform content = createRect("ContentLayer", root, new Vector2(78.0f, 78.0f), Vector3.zero);
		FastRawImage icon = createFastRawImage("Icon", content, new Vector2(54.0f, 54.0f), new Vector3(0.0f, 4.0f, 0.0f), textureA, Color.white);
		FastUIVirtualRawImageGroup quality = addVirtualGroup(content, textureA, 2, createVirtualQuad(new Vector2(62.0f, 62.0f), new Vector3(0.0f, 4.0f, 0.0f), new Color(0.45f, 0.75f, 1.0f, 1.0f)));
		RectTransform state = createRect("StateLayer", content, new Vector2(78.0f, 78.0f), Vector3.zero);
		FastUIVirtualRawImageGroup stateGroup = addVirtualGroup(state, textureB, 3, createVirtualQuad(new Vector2(15.0f, 15.0f), new Vector3(-24.0f, 24.0f, 0.0f), new Color(0.4f, 0.8f, 1.0f, 1.0f)), createVirtualQuad(new Vector2(15.0f, 15.0f), new Vector3(24.0f, 24.0f, 0.0f), new Color(1.0f, 0.65f, 0.2f, 1.0f)));
		RectTransform textLayer = createRect("TextLayer", content, new Vector2(78.0f, 78.0f), Vector3.zero);
		FastText count = createFastText("Count", textLayer, new Vector2(42.0f, 18.0f), new Vector3(15.0f, -25.0f, 0.0f), "0", 15.0f, FastUITextHorizontalAlignment.Right, font);
		FastText level = createFastText("Level", textLayer, new Vector2(30.0f, 18.0f), new Vector3(-20.0f, -25.0f, 0.0f), "1", 14.0f, FastUITextHorizontalAlignment.Left, font);
		FastRawImage selected = createFastRawImage("Selected", root, new Vector2(68.0f, 68.0f), Vector3.zero, textureA, new Color(1.0f, 0.85f, 0.2f, 0.32f));
		selected.setVisible(false);
		FastUIRenderElement[] ordered = { background, icon, quality, stateGroup, count, level, selected };
		background.configureOrderOwner(ordered);
		for (int i = 0; i < ordered.Length; ++i)
		{
			ordered[i].setVirtualizedOrderOwner(background);
		}
		return root;
	}
	private static FastUIVirtualRawImageGroup addVirtualGroup(RectTransform parent, Texture texture, int sourceOrder, params FastUIVirtualRawImageQuad[] quads)
	{
		FastUIVirtualRawImageGroup group = parent.gameObject.AddComponent<FastUIVirtualRawImageGroup>();
		group.configure(texture, null, quads, sourceOrder);
		return group;
	}
	private static FastUIVirtualRawImageQuad createVirtualQuad(Vector2 size, Vector3 position, Color color)
	{
		Vector3 half = new(size.x * 0.5f, size.y * 0.5f, 0.0f);
		return new FastUIVirtualRawImageQuad { mBottomLeft = position + new Vector3(-half.x, -half.y, 0.0f), mTopLeft = position + new Vector3(-half.x, half.y, 0.0f), mTopRight = position + new Vector3(half.x, half.y, 0.0f), mBottomRight = position + new Vector3(half.x, -half.y, 0.0f), mUVRect = new Rect(0.0f, 0.0f, 1.0f, 1.0f), mColor = color };
	}
	private static void markVirtualStaticRawImage(RectTransform root, string path)
	{
		Transform target = root != null ? root.Find(path) : null;
		if (target != null && target.GetComponent<FastRawImage>() != null && target.GetComponent<FastUIVirtualizeStaticRawImage>() == null)
		{
			target.gameObject.AddComponent<FastUIVirtualizeStaticRawImage>();
		}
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
	private static double median(CloneSample[] samples, Func<CloneSample, double> selector)
	{
		double[] values = new double[samples.Length];
		for (int i = 0; i < samples.Length; ++i)
		{
			values[i] = selector(samples[i]);
		}
		Array.Sort(values);
		return values[values.Length >> 1];
	}
	private static bool allValid(CloneSample[] samples)
	{
		for (int i = 0; i < samples.Length; ++i)
		{
			if (!samples[i].mValid)
			{
				return false;
			}
		}
		return true;
	}
	private static double improvement(double baseline, double current) { return baseline > 0.0 ? (baseline - current) / baseline * 100.0 : 0.0; }
	private static void collectGC() { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
	private static double elapsedMS(long start) { return (Stopwatch.GetTimestamp() - start) * TICK_TO_MS; }
}
