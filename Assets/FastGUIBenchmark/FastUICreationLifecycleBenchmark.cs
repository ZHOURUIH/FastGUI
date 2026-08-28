using System;
using System.Collections;
using System.Diagnostics;
using TMPro;
using UnityEngine;

public static class FastUICreationLifecycleBenchmark
{
	private const int RAW_COUNT = 4000;
	private const int TEXT_COUNT = 1000;
	private const int RECT_SETUP_DIAGNOSTIC_COUNT = 2000;
	private static readonly double TICK_TO_MS = 1000.0 / Stopwatch.Frequency;
	private static double mRawCanvasActivateMS;
	private static double mTextCanvasActivateMS;
	public static IEnumerator run(Action<object> log, Transform host, Texture texture, TMP_FontAsset font)
	{
		log ??= _ => { };
		if (host == null)
		{
			log("[V125 CreationLifecycle] Skipped=True | Reason=HostNull");
			yield break;
		}
		log("[V125 CreationLifecycle] Begin | RawCount=" + RAW_COUNT + " | TextCount=" + TEXT_COUNT + " | ParentContext=SameHost");
		yield return measureRawActiveAdd(log, host);
		yield return measureRawSplit(log, host, texture, true);
		yield return measureRawSplit(log, host, texture, false);
		yield return measureTextActiveAdd(log, host);
		yield return measureTextSplit(log, host, font, true);
		yield return measureTextSplit(log, host, font, false);
		yield return measureRectTransformSetupBreakdown(log, host);
		log("[V125 CreationLifecycle] Complete");
	}
	private static IEnumerator measureRawActiveAdd(Action<object> log, Transform host)
	{
		GameObject root = createRoot("V125_RawActiveAdd", host, true, out FastCanvas canvas);
		RectTransform rootRect = (RectTransform)root.transform;
		GameObject[] objects = new GameObject[RAW_COUNT];
		long start = Stopwatch.GetTimestamp();
		for (int i = 0; i < RAW_COUNT; ++i)
		{
			GameObject gameObject = new("Raw", typeof(RectTransform));
			RectTransform rect = gameObject.GetComponent<RectTransform>();
			rect.SetParent(rootRect, false);
			setupRect(rect, new Vector2(64.0f, 64.0f), Vector3.zero);
			objects[i] = gameObject;
		}
		double createRectMS = elapsedMS(start);
		start = Stopwatch.GetTimestamp();
		for (int i = 0; i < RAW_COUNT; ++i)
		{
			objects[i].AddComponent<FastRawImage>();
		}
		double addMS = elapsedMS(start);
		log("[V125 CreationLifecycle Raw ActiveAdd] Count=" + RAW_COUNT + " | CreateRectActive=" + createRectMS.ToString("F4") + "ms | CreateRectPerElement=" + perElementUS(createRectMS, RAW_COUNT).ToString("F3") + "us | AddComponentAwakeEnableRegister=" + addMS.ToString("F4") + "ms | AddPerElement=" + perElementUS(addMS, RAW_COUNT).ToString("F3") + "us | Registered=" + (canvas != null ? canvas.getRenderElementCount() : 0));
		UnityEngine.Object.Destroy(root);
		yield return null;
	}
	private static IEnumerator measureRawSplit(Action<object> log, Transform host, Texture texture, bool withCanvas)
	{
		GameObject root = createRoot(withCanvas ? "V125_RawSplitCanvas" : "V125_RawSplitPlain", host, withCanvas, out FastCanvas canvas);
		RectTransform rootRect = (RectTransform)root.transform;
		GameObject[] objects = new GameObject[RAW_COUNT];
		RectTransform[] rects = new RectTransform[RAW_COUNT];
		FastRawImage[] images = new FastRawImage[RAW_COUNT];
		long start = Stopwatch.GetTimestamp();
		for (int i = 0; i < RAW_COUNT; ++i)
		{
			GameObject gameObject = new("Raw", typeof(RectTransform));
			objects[i] = gameObject;
			rects[i] = gameObject.GetComponent<RectTransform>();
		}
		double constructMS = elapsedMS(start);
		start = Stopwatch.GetTimestamp();
		for (int i = 0; i < RAW_COUNT; ++i)
		{
			objects[i].SetActive(false);
		}
		double deactivateMS = elapsedMS(start);
		start = Stopwatch.GetTimestamp();
		for (int i = 0; i < RAW_COUNT; ++i)
		{
			rects[i].SetParent(rootRect, false);
			setupRect(rects[i], new Vector2(64.0f, 64.0f), Vector3.zero);
		}
		double parentSetupMS = elapsedMS(start);
		start = Stopwatch.GetTimestamp();
		for (int i = 0; i < RAW_COUNT; ++i)
		{
			images[i] = objects[i].AddComponent<FastRawImage>();
		}
		double inactiveAddMS = elapsedMS(start);
		int registeredBeforeActivate = canvas != null ? canvas.getRenderElementCount() : 0;
		start = Stopwatch.GetTimestamp();
		for (int i = 0; i < RAW_COUNT; ++i)
		{
			objects[i].SetActive(true);
		}
		double activateMS = elapsedMS(start);
		if (withCanvas)
		{
			mRawCanvasActivateMS = activateMS;
		}
		int registeredAfterActivate = canvas != null ? canvas.getRenderElementCount() : 0;
		start = Stopwatch.GetTimestamp();
		for (int i = 0; i < RAW_COUNT; ++i)
		{
			images[i].setTexture(texture);
			images[i].setColor(Color.white);
		}
		double configureMS = elapsedMS(start);
		string mode = withCanvas ? "Canvas" : "NoCanvas";
		log("[V125 CreationLifecycle Raw Split] Mode=" + mode + " | Count=" + RAW_COUNT + " | ConstructRect=" + constructMS.ToString("F4") + "ms(" + perElementUS(constructMS, RAW_COUNT).ToString("F3") + "us) | Deactivate=" + deactivateMS.ToString("F4") + "ms | ParentSetup=" + parentSetupMS.ToString("F4") + "ms(" + perElementUS(parentSetupMS, RAW_COUNT).ToString("F3") + "us) | AddInactive=" + inactiveAddMS.ToString("F4") + "ms(" + perElementUS(inactiveAddMS, RAW_COUNT).ToString("F3") + "us) | Activate=" + activateMS.ToString("F4") + "ms(" + perElementUS(activateMS, RAW_COUNT).ToString("F3") + "us) | Configure=" + configureMS.ToString("F4") + "ms(" + perElementUS(configureMS, RAW_COUNT).ToString("F3") + "us) | Registered=" + registeredBeforeActivate + "->" + registeredAfterActivate);
		if (!withCanvas)
		{
			double bindRegisterDelta = mRawCanvasActivateMS - activateMS;
			log("[V125 CreationLifecycle Raw CanvasBindEstimate] CanvasActivate=" + mRawCanvasActivateMS.ToString("F4") + "ms | NoCanvasActivate=" + activateMS.ToString("F4") + "ms | Delta=" + bindRegisterDelta.ToString("F4") + "ms | PerElement=" + perElementUS(bindRegisterDelta, RAW_COUNT).ToString("F3") + "us");
		}
		UnityEngine.Object.Destroy(root);
		yield return null;
	}
	private static IEnumerator measureTextActiveAdd(Action<object> log, Transform host)
	{
		GameObject root = createRoot("V125_TextActiveAdd", host, true, out FastCanvas canvas);
		RectTransform rootRect = (RectTransform)root.transform;
		GameObject[] objects = new GameObject[TEXT_COUNT];
		for (int i = 0; i < TEXT_COUNT; ++i)
		{
			GameObject gameObject = new("Text", typeof(RectTransform));
			RectTransform rect = gameObject.GetComponent<RectTransform>();
			rect.SetParent(rootRect, false);
			setupRect(rect, new Vector2(80.0f, 24.0f), Vector3.zero);
			objects[i] = gameObject;
		}
		long start = Stopwatch.GetTimestamp();
		for (int i = 0; i < TEXT_COUNT; ++i)
		{
			objects[i].AddComponent<FastText>();
		}
		double addMS = elapsedMS(start);
		log("[V125 CreationLifecycle Text ActiveAdd] Count=" + TEXT_COUNT + " | AddComponentAwakeEnableRegister=" + addMS.ToString("F4") + "ms | PerElement=" + perElementUS(addMS, TEXT_COUNT).ToString("F3") + "us | Registered=" + (canvas != null ? canvas.getRenderElementCount() : 0));
		UnityEngine.Object.Destroy(root);
		yield return null;
	}
	private static IEnumerator measureTextSplit(Action<object> log, Transform host, TMP_FontAsset font, bool withCanvas)
	{
		GameObject root = createRoot(withCanvas ? "V125_TextSplitCanvas" : "V125_TextSplitPlain", host, withCanvas, out FastCanvas canvas);
		RectTransform rootRect = (RectTransform)root.transform;
		GameObject[] objects = new GameObject[TEXT_COUNT];
		RectTransform[] rects = new RectTransform[TEXT_COUNT];
		FastText[] texts = new FastText[TEXT_COUNT];
		long start = Stopwatch.GetTimestamp();
		for (int i = 0; i < TEXT_COUNT; ++i)
		{
			GameObject gameObject = new("Text", typeof(RectTransform));
			objects[i] = gameObject;
			rects[i] = gameObject.GetComponent<RectTransform>();
		}
		double constructMS = elapsedMS(start);
		start = Stopwatch.GetTimestamp();
		for (int i = 0; i < TEXT_COUNT; ++i)
		{
			objects[i].SetActive(false);
		}
		double deactivateMS = elapsedMS(start);
		start = Stopwatch.GetTimestamp();
		for (int i = 0; i < TEXT_COUNT; ++i)
		{
			rects[i].SetParent(rootRect, false);
			setupRect(rects[i], new Vector2(80.0f, 24.0f), Vector3.zero);
		}
		double parentSetupMS = elapsedMS(start);
		start = Stopwatch.GetTimestamp();
		for (int i = 0; i < TEXT_COUNT; ++i)
		{
			texts[i] = objects[i].AddComponent<FastText>();
		}
		double inactiveAddMS = elapsedMS(start);
		int registeredBeforeActivate = canvas != null ? canvas.getRenderElementCount() : 0;
		start = Stopwatch.GetTimestamp();
		for (int i = 0; i < TEXT_COUNT; ++i)
		{
			objects[i].SetActive(true);
		}
		double activateMS = elapsedMS(start);
		if (withCanvas)
		{
			mTextCanvasActivateMS = activateMS;
		}
		int registeredAfterActivate = canvas != null ? canvas.getRenderElementCount() : 0;
		start = Stopwatch.GetTimestamp();
		for (int i = 0; i < TEXT_COUNT; ++i)
		{
			FastText text = texts[i];
			text.setFont(font);
			text.setFontSize(16.0f);
			text.setText("123");
			text.setWordWrap(false);
			text.setHorizontalAlignment(FastUITextHorizontalAlignment.Left);
			text.setVerticalAlignment(FastUITextVerticalAlignment.Middle);
		}
		double configureMS = elapsedMS(start);
		string mode = withCanvas ? "Canvas" : "NoCanvas";
		log("[V125 CreationLifecycle Text Split] Mode=" + mode + " | Count=" + TEXT_COUNT + " | ConstructRect=" + constructMS.ToString("F4") + "ms(" + perElementUS(constructMS, TEXT_COUNT).ToString("F3") + "us) | Deactivate=" + deactivateMS.ToString("F4") + "ms | ParentSetup=" + parentSetupMS.ToString("F4") + "ms(" + perElementUS(parentSetupMS, TEXT_COUNT).ToString("F3") + "us) | AddInactive=" + inactiveAddMS.ToString("F4") + "ms(" + perElementUS(inactiveAddMS, TEXT_COUNT).ToString("F3") + "us) | Activate=" + activateMS.ToString("F4") + "ms(" + perElementUS(activateMS, TEXT_COUNT).ToString("F3") + "us) | Configure=" + configureMS.ToString("F4") + "ms(" + perElementUS(configureMS, TEXT_COUNT).ToString("F3") + "us) | Registered=" + registeredBeforeActivate + "->" + registeredAfterActivate);
		if (!withCanvas)
		{
			double bindRegisterDelta = mTextCanvasActivateMS - activateMS;
			log("[V125 CreationLifecycle Text CanvasBindEstimate] CanvasActivate=" + mTextCanvasActivateMS.ToString("F4") + "ms | NoCanvasActivate=" + activateMS.ToString("F4") + "ms | Delta=" + bindRegisterDelta.ToString("F4") + "ms | PerElement=" + perElementUS(bindRegisterDelta, TEXT_COUNT).ToString("F3") + "us");
		}
		UnityEngine.Object.Destroy(root);
		yield return null;
	}
	private static IEnumerator measureRectTransformSetupBreakdown(Action<object> log, Transform host)
	{
		GameObject root = createRoot("V250_RectTransformSetupBreakdown", host, false, out _);
		RectTransform rootRect = (RectTransform)root.transform;
		GameObject[] objects = new GameObject[RECT_SETUP_DIAGNOSTIC_COUNT];
		RectTransform[] rects = new RectTransform[RECT_SETUP_DIAGNOSTIC_COUNT];
		long start = Stopwatch.GetTimestamp();
		for (int i = 0; i < RECT_SETUP_DIAGNOSTIC_COUNT; ++i)
		{
			GameObject gameObject = new("Rect", typeof(RectTransform));
			objects[i] = gameObject;
			rects[i] = (RectTransform)gameObject.transform;
		}
		double constructMS = elapsedMS(start);
		start = Stopwatch.GetTimestamp();
		for (int i = 0; i < RECT_SETUP_DIAGNOSTIC_COUNT; ++i)
		{
			objects[i].SetActive(false);
		}
		double deactivateMS = elapsedMS(start);
		start = Stopwatch.GetTimestamp();
		for (int i = 0; i < RECT_SETUP_DIAGNOSTIC_COUNT; ++i)
		{
			rects[i].SetParent(rootRect, false);
		}
		double setParentMS = elapsedMS(start);
		Vector2 center = new(0.5f, 0.5f);
		start = Stopwatch.GetTimestamp();
		for (int i = 0; i < RECT_SETUP_DIAGNOSTIC_COUNT; ++i)
		{
			RectTransform rect = rects[i];
			rect.anchorMin = center;
			rect.anchorMax = center;
			rect.pivot = center;
		}
		double anchorPivotMS = elapsedMS(start);
		Vector2 size = new(64.0f, 64.0f);
		start = Stopwatch.GetTimestamp();
		for (int i = 0; i < RECT_SETUP_DIAGNOSTIC_COUNT; ++i)
		{
			RectTransform rect = rects[i];
			rect.sizeDelta = size;
			rect.localPosition = Vector3.zero;
		}
		double sizePositionMS = elapsedMS(start);
		start = Stopwatch.GetTimestamp();
		for (int i = 0; i < RECT_SETUP_DIAGNOSTIC_COUNT; ++i)
		{
			RectTransform rect = rects[i];
			rect.localScale = Vector3.one;
			rect.localRotation = Quaternion.identity;
		}
		double scaleRotationMS = elapsedMS(start);
		double setupMS = setParentMS + anchorPivotMS + sizePositionMS + scaleRotationMS;
		log("[V252 Create Weakness RectTransform Setup Breakdown] DiagnosticOnly=True | Count=" + RECT_SETUP_DIAGNOSTIC_COUNT +
			" | Construct=" + constructMS.ToString("F4") + "ms(" + perElementUS(constructMS, RECT_SETUP_DIAGNOSTIC_COUNT).ToString("F3") + "us)" +
			" | Deactivate=" + deactivateMS.ToString("F4") + "ms" +
			" | SetParent=" + setParentMS.ToString("F4") + "ms(" + perElementUS(setParentMS, RECT_SETUP_DIAGNOSTIC_COUNT).ToString("F3") + "us)" +
			" | AnchorPivot=" + anchorPivotMS.ToString("F4") + "ms(" + perElementUS(anchorPivotMS, RECT_SETUP_DIAGNOSTIC_COUNT).ToString("F3") + "us)" +
			" | SizePosition=" + sizePositionMS.ToString("F4") + "ms(" + perElementUS(sizePositionMS, RECT_SETUP_DIAGNOSTIC_COUNT).ToString("F3") + "us)" +
			" | ScaleRotation=" + scaleRotationMS.ToString("F4") + "ms(" + perElementUS(scaleRotationMS, RECT_SETUP_DIAGNOSTIC_COUNT).ToString("F3") + "us)" +
			" | SetupTotal=" + setupMS.ToString("F4") + "ms(" + perElementUS(setupMS, RECT_SETUP_DIAGNOSTIC_COUNT).ToString("F3") + "us)" +
			" | ParentContext=InactiveElementsSameHost | ProductionAlgorithm=Unchanged");
		UnityEngine.Object.Destroy(root);
		yield return null;
	}
	private static GameObject createRoot(string name, Transform host, bool withCanvas, out FastCanvas canvas)
	{
		GameObject root = new(name, typeof(RectTransform));
		RectTransform rect = root.GetComponent<RectTransform>();
		// Canvas/NoCanvas必须处于完全相同的父层级，否则SetParent成本会混入“挂到Benchmark Host/场景根”的结构差异。
		rect.SetParent(host, false);
		setupRect(rect, new Vector2(64.0f, 64.0f), new Vector3(30000.0f, 30000.0f, 0.0f));
		canvas = withCanvas ? root.AddComponent<FastCanvas>() : null;
		return root;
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
	private static double elapsedMS(long start) { return (Stopwatch.GetTimestamp() - start) * TICK_TO_MS; }
	private static double perElementUS(double ms, int count) { return count > 0 ? ms * 1000.0 / count : 0.0; }
}
