using System;
using System.Diagnostics;
using UnityEngine;

public static class FastUICanvasLookupBenchmark
{
	private const int SAMPLE_COUNT = 9;
	private const int INNER_REPEAT = 8;
	private static readonly double TICK_TO_MS = 1000.0 / Stopwatch.Frequency;
	private static long mSink;
	public static void run(Action<string> log, FastCanvas canvas, bool fastRegression = false)
	{
		log ??= _ => { };
		if (canvas == null)
		{
			log("[V125 CanvasLookup Benchmark] Skipped=True | Reason=CanvasNull");
			return;
		}
		FastUIRenderElement[] elements = canvas.GetComponentsInChildren<FastUIRenderElement>(true);
		if (elements == null || elements.Length == 0)
		{
			log("[V125 CanvasLookup Benchmark] Skipped=True | Reason=NoGraphic");
			return;
		}
		Transform[] searchStarts = new Transform[elements.Length];
		int count = 0;
		for (int i = 0; i < elements.Length; ++i)
		{
			FastUIRenderElement element = elements[i];
			if (element == null)
			{
				continue;
			}
			Transform parent = element.transform.parent;
			if (parent != null)
			{
				searchStarts[count++] = parent;
			}
		}
		if (count == 0)
		{
			log("[V125 CanvasLookup Benchmark] Skipped=True | Reason=NoSearchStart");
			return;
		}
		Transform canvasTransform = canvas.transform;
		warmup(searchStarts, count, canvas, canvasTransform);
		int sampleCount = fastRegression ? 2 : SAMPLE_COUNT;
		double nativeMS = medianMeasure(() => scanNative(searchStarts, count, canvas), sampleCount);
		double manualTryGetMS = medianMeasure(() => scanManualTryGet(searchStarts, count, canvas), sampleCount);
		double isChildOfMS = medianMeasure(() => scanSingleCanvasIsChildOf(searchStarts, count, canvasTransform), sampleCount);
		double manualParentMS = medianMeasure(() => scanSingleCanvasManualParent(searchStarts, count, canvasTransform), sampleCount);
		log("[V125 CanvasLookup Benchmark] Graphics=" + count + " | Repeat=" + INNER_REPEAT + " | Samples=" + sampleCount +
			" | NativeGetComponentInParent=" + nativeMS.ToString("F4") + "ms" +
			" | ManualTryGetParentChain=" + manualTryGetMS.ToString("F4") + "ms" +
			" | SingleCanvasIsChildOf=" + isChildOfMS.ToString("F4") + "ms" +
			" | SingleCanvasManualParent=" + manualParentMS.ToString("F4") + "ms" +
			" | Fastest=" + fastest(nativeMS, manualTryGetMS, isChildOfMS, manualParentMS) + " | Sink=" + mSink);
	}
	private static void warmup(Transform[] searchStarts, int count, FastCanvas canvas, Transform canvasTransform)
	{
		scanNative(searchStarts, count, canvas);
		scanManualTryGet(searchStarts, count, canvas);
		scanSingleCanvasIsChildOf(searchStarts, count, canvasTransform);
		scanSingleCanvasManualParent(searchStarts, count, canvasTransform);
	}
	private static double medianMeasure(Action action, int sampleCount)
	{
		double[] samples = new double[sampleCount];
		for (int sample = 0; sample < sampleCount; ++sample)
		{
			long start = Stopwatch.GetTimestamp();
			for (int repeat = 0; repeat < INNER_REPEAT; ++repeat)
			{
				action();
			}
			samples[sample] = (Stopwatch.GetTimestamp() - start) * TICK_TO_MS;
		}
		Array.Sort(samples);
		return samples[sampleCount >> 1];
	}
	private static void scanNative(Transform[] searchStarts, int count, FastCanvas expected)
	{
		long hit = 0;
		for (int i = 0; i < count; ++i)
		{
			FastCanvas found = searchStarts[i].GetComponentInParent<FastCanvas>(true);
			if (found == expected)
			{
				++hit;
			}
		}
		mSink += hit;
	}
	private static void scanManualTryGet(Transform[] searchStarts, int count, FastCanvas expected)
	{
		long hit = 0;
		for (int i = 0; i < count; ++i)
		{
			Transform current = searchStarts[i];
			FastCanvas found = null;
			while (current != null)
			{
				if (current.TryGetComponent(out FastCanvas currentCanvas))
				{
					found = currentCanvas;
					break;
				}
				current = current.parent;
			}
			if (found == expected)
			{
				++hit;
			}
		}
		mSink += hit;
	}
	private static void scanSingleCanvasIsChildOf(Transform[] searchStarts, int count, Transform canvasTransform)
	{
		long hit = 0;
		for (int i = 0; i < count; ++i)
		{
			Transform current = searchStarts[i];
			if (current == canvasTransform || current.IsChildOf(canvasTransform))
			{
				++hit;
			}
		}
		mSink += hit;
	}
	private static void scanSingleCanvasManualParent(Transform[] searchStarts, int count, Transform canvasTransform)
	{
		long hit = 0;
		for (int i = 0; i < count; ++i)
		{
			Transform current = searchStarts[i];
			while (current != null && current != canvasTransform)
			{
				current = current.parent;
			}
			if (current == canvasTransform)
			{
				++hit;
			}
		}
		mSink += hit;
	}
	private static string fastest(double nativeMS, double manualTryGetMS, double isChildOfMS, double manualParentMS)
	{
		double best = nativeMS;
		string name = "NativeGetComponentInParent";
		if (manualTryGetMS < best) { best = manualTryGetMS; name = "ManualTryGetParentChain"; }
		if (isChildOfMS < best) { best = isChildOfMS; name = "SingleCanvasIsChildOf"; }
		if (manualParentMS < best) { name = "SingleCanvasManualParent"; }
		return name;
	}
}
