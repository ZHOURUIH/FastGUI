using System;
using System.Diagnostics;
using EasyECS;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore;

[ECS]
public struct FastGUIStorageBenchmarkLineData
{
	public int mStart;
	public int mEnd;
	public float mWidth;
}
[ECS]
public struct FastGUIStorageBenchmarkRunData
{
	public TMP_FontAsset mFont;
	public int mAtlasIndex;
	public int mGlyphStart;
	public int mGlyphCount;
	public Material mMaterial;
	public Texture mTexture;
	public float mPadding;
}
[ECS]
public struct FastGUIStorageBenchmarkGlyphData
{
	public TMP_Character mCharacter;
	public TMP_FontAsset mFont;
	public int mAtlasIndex;
	public int mLineIndex;
	public float mPenX;
	public float mGlyphScale;
	public Color32 mRichColor;
}
public static class FastUITextStorageLayoutBenchmark
{
	private const int SHORT_COUNT = 8;
	private const int RUN_COUNT = 4;
	private const int SHORT_OWNER_COUNT = 4000;
	private const int SHORT_OPERATION_REPEAT = 24;
	private const int LONG_OWNER_COUNT = 800;
	private const int LONG_OWNER_LENGTH = 64;
	private const int LONG_SCAN_COUNT = 65536;
	private const int LONG_SCAN_REPEAT = 12;
	private const int WARMUP_COUNT = 2;
	private const int SAMPLE_COUNT = 7;
	private static int mWarmupCount = WARMUP_COUNT;
	private static int mSampleCount = SAMPLE_COUNT;
	private static bool mFastRegression;
	private static readonly double TICK_TO_MS = 1000.0 / Stopwatch.Frequency;
	private static double mSink;
	private static ECSLineStorage[] mShortECSCreateResult;
	private static ECSRunStorage[] mRunECSCreateResult;
	private static ECSGlyphStorage[] mLongECSCreateResult;
	private sealed class ParallelLineStorage
	{
		public readonly int[] mStart = new int[SHORT_COUNT];
		public readonly int[] mEnd = new int[SHORT_COUNT];
		public readonly float[] mWidth = new float[SHORT_COUNT];
	}
	private struct LineValue
	{
		public int mStart;
		public int mEnd;
		public float mWidth;
	}
	private sealed class AoSLineStorage
	{
		public readonly LineValue[] mLines = new LineValue[SHORT_COUNT];
	}
	private sealed class FirstInlineLazyLineStorage
	{
		private LineValue mFirst;
		private LineValue[] mExtra;
		public void set(int index, int start, int end, float width)
		{
			LineValue value = new() { mStart = start, mEnd = end, mWidth = width };
			if (index == 0) { mFirst = value; return; }
			mExtra ??= new LineValue[SHORT_COUNT - 1];
			mExtra[index - 1] = value;
		}
		public void get(int index, out int start, out int end, out float width)
		{
			LineValue value = index == 0 ? mFirst : mExtra[index - 1];
			start = value.mStart; end = value.mEnd; width = value.mWidth;
		}
		public float getWidth(int index) { return index == 0 ? mFirst.mWidth : mExtra[index - 1].mWidth; }
		public void setWidth(int index, float width) { if (index == 0) { mFirst.mWidth = width; return; } mExtra[index - 1].mWidth = width; }
	}
	private sealed class InlineSOALineStorage
	{
		private int mStart0; private int mStart1; private int mStart2; private int mStart3; private int mStart4; private int mStart5; private int mStart6; private int mStart7;
		private int mEnd0; private int mEnd1; private int mEnd2; private int mEnd3; private int mEnd4; private int mEnd5; private int mEnd6; private int mEnd7;
		private float mWidth0; private float mWidth1; private float mWidth2; private float mWidth3; private float mWidth4; private float mWidth5; private float mWidth6; private float mWidth7;
		public void set(int index, int start, int end, float width)
		{
			switch (index)
			{
				case 0: mStart0 = start; mEnd0 = end; mWidth0 = width; return; case 1: mStart1 = start; mEnd1 = end; mWidth1 = width; return;
				case 2: mStart2 = start; mEnd2 = end; mWidth2 = width; return; case 3: mStart3 = start; mEnd3 = end; mWidth3 = width; return;
				case 4: mStart4 = start; mEnd4 = end; mWidth4 = width; return; case 5: mStart5 = start; mEnd5 = end; mWidth5 = width; return;
				case 6: mStart6 = start; mEnd6 = end; mWidth6 = width; return; case 7: mStart7 = start; mEnd7 = end; mWidth7 = width; return;
			}
		}
		public void get(int index, out int start, out int end, out float width)
		{
			switch (index)
			{
				case 0: start = mStart0; end = mEnd0; width = mWidth0; return; case 1: start = mStart1; end = mEnd1; width = mWidth1; return;
				case 2: start = mStart2; end = mEnd2; width = mWidth2; return; case 3: start = mStart3; end = mEnd3; width = mWidth3; return;
				case 4: start = mStart4; end = mEnd4; width = mWidth4; return; case 5: start = mStart5; end = mEnd5; width = mWidth5; return;
				case 6: start = mStart6; end = mEnd6; width = mWidth6; return; case 7: start = mStart7; end = mEnd7; width = mWidth7; return;
			}
			start = 0; end = 0; width = 0.0f;
		}
		public float getWidth(int index)
		{
			switch (index)
			{
				case 0: return mWidth0; case 1: return mWidth1; case 2: return mWidth2; case 3: return mWidth3;
				case 4: return mWidth4; case 5: return mWidth5; case 6: return mWidth6; case 7: return mWidth7; default: return 0.0f;
			}
		}
		public void setWidth(int index, float width)
		{
			switch (index)
			{
				case 0: mWidth0 = width; return; case 1: mWidth1 = width; return; case 2: mWidth2 = width; return; case 3: mWidth3 = width; return;
				case 4: mWidth4 = width; return; case 5: mWidth5 = width; return; case 6: mWidth6 = width; return; case 7: mWidth7 = width; return;
			}
		}
	}
	private sealed class ECSLineStorage : IDisposable
	{
		public readonly FastGUIStorageBenchmarkLineData_ECSList mLines = new(SHORT_COUNT);
		public ECSLineStorage(int count)
		{
			for (int i = 0; i < count; ++i) mLines.Add(default);
		}
		public void Dispose() { mLines.Dispose(); }
	}
	private struct RunValue
	{
		public TMP_FontAsset mFont;
		public int mAtlasIndex;
		public int mGlyphStart;
		public int mGlyphCount;
		public Material mMaterial;
		public Texture mTexture;
		public float mPadding;
	}
	private sealed class ParallelRunStorage
	{
		public readonly TMP_FontAsset[] mFont = new TMP_FontAsset[RUN_COUNT];
		public readonly int[] mAtlasIndex = new int[RUN_COUNT];
		public readonly int[] mGlyphStart = new int[RUN_COUNT];
		public readonly int[] mGlyphCount = new int[RUN_COUNT];
		public readonly Material[] mMaterial = new Material[RUN_COUNT];
		public readonly Texture[] mTexture = new Texture[RUN_COUNT];
		public readonly float[] mPadding = new float[RUN_COUNT];
	}
	private sealed class AoSRunStorage
	{
		public readonly RunValue[] mValues = new RunValue[RUN_COUNT];
	}
	private sealed class FirstInlineLazyRunStorage
	{
		private RunValue mFirst;
		private RunValue[] mExtra;
		public void set(int index, RunValue value) { if (index == 0) { mFirst = value; return; } mExtra ??= new RunValue[RUN_COUNT - 1]; mExtra[index - 1] = value; }
		public RunValue get(int index) { return index == 0 ? mFirst : mExtra[index - 1]; }
	}
	private sealed class InlineSOARunStorage
	{
		private TMP_FontAsset mFont0; private TMP_FontAsset mFont1; private TMP_FontAsset mFont2; private TMP_FontAsset mFont3;
		private int mAtlas0; private int mAtlas1; private int mAtlas2; private int mAtlas3;
		private int mStart0; private int mStart1; private int mStart2; private int mStart3;
		private int mCount0; private int mCount1; private int mCount2; private int mCount3;
		private Material mMaterial0; private Material mMaterial1; private Material mMaterial2; private Material mMaterial3;
		private Texture mTexture0; private Texture mTexture1; private Texture mTexture2; private Texture mTexture3;
		private float mPadding0; private float mPadding1; private float mPadding2; private float mPadding3;
		public void set(int index, RunValue value)
		{
			switch (index)
			{
				case 0: mFont0 = value.mFont; mAtlas0 = value.mAtlasIndex; mStart0 = value.mGlyphStart; mCount0 = value.mGlyphCount; mMaterial0 = value.mMaterial; mTexture0 = value.mTexture; mPadding0 = value.mPadding; return;
				case 1: mFont1 = value.mFont; mAtlas1 = value.mAtlasIndex; mStart1 = value.mGlyphStart; mCount1 = value.mGlyphCount; mMaterial1 = value.mMaterial; mTexture1 = value.mTexture; mPadding1 = value.mPadding; return;
				case 2: mFont2 = value.mFont; mAtlas2 = value.mAtlasIndex; mStart2 = value.mGlyphStart; mCount2 = value.mGlyphCount; mMaterial2 = value.mMaterial; mTexture2 = value.mTexture; mPadding2 = value.mPadding; return;
				case 3: mFont3 = value.mFont; mAtlas3 = value.mAtlasIndex; mStart3 = value.mGlyphStart; mCount3 = value.mGlyphCount; mMaterial3 = value.mMaterial; mTexture3 = value.mTexture; mPadding3 = value.mPadding; return;
			}
		}
		public RunValue get(int index)
		{
			switch (index)
			{
				case 0: return new RunValue { mFont = mFont0, mAtlasIndex = mAtlas0, mGlyphStart = mStart0, mGlyphCount = mCount0, mMaterial = mMaterial0, mTexture = mTexture0, mPadding = mPadding0 };
				case 1: return new RunValue { mFont = mFont1, mAtlasIndex = mAtlas1, mGlyphStart = mStart1, mGlyphCount = mCount1, mMaterial = mMaterial1, mTexture = mTexture1, mPadding = mPadding1 };
				case 2: return new RunValue { mFont = mFont2, mAtlasIndex = mAtlas2, mGlyphStart = mStart2, mGlyphCount = mCount2, mMaterial = mMaterial2, mTexture = mTexture2, mPadding = mPadding2 };
				case 3: return new RunValue { mFont = mFont3, mAtlasIndex = mAtlas3, mGlyphStart = mStart3, mGlyphCount = mCount3, mMaterial = mMaterial3, mTexture = mTexture3, mPadding = mPadding3 };
				default: return default;
			}
		}
	}
	private sealed class ECSRunStorage : IDisposable
	{
		public readonly FastGUIStorageBenchmarkRunData_ECSList mValues = new(RUN_COUNT);
		public ECSRunStorage(int count) { for (int i = 0; i < count; ++i) mValues.Add(default); }
		public void Dispose() { mValues.Dispose(); }
	}
	private struct GlyphValue
	{
		public TMP_Character mCharacter;
		public TMP_FontAsset mFont;
		public int mAtlasIndex;
		public int mLineIndex;
		public float mPenX;
		public float mGlyphScale;
		public Color32 mColor;
	}
	private sealed class ParallelGlyphStorage
	{
		public readonly TMP_Character[] mCharacter;
		public readonly TMP_FontAsset[] mFont;
		public readonly int[] mAtlasIndex;
		public readonly int[] mLineIndex;
		public readonly float[] mPenX;
		public readonly float[] mGlyphScale;
		public readonly Color32[] mColor;
		public ParallelGlyphStorage(int count)
		{
			mCharacter = new TMP_Character[count]; mFont = new TMP_FontAsset[count]; mAtlasIndex = new int[count]; mLineIndex = new int[count];
			mPenX = new float[count]; mGlyphScale = new float[count]; mColor = new Color32[count];
		}
	}
	private sealed class AoSGlyphStorage
	{
		public readonly GlyphValue[] mValues;
		public AoSGlyphStorage(int count) { mValues = new GlyphValue[count]; }
	}
	private sealed class ECSGlyphStorage : IDisposable
	{
		public readonly FastGUIStorageBenchmarkGlyphData_ECSList mValues;
		public ECSGlyphStorage(int count)
		{
			mValues = new FastGUIStorageBenchmarkGlyphData_ECSList(count);
			for (int i = 0; i < count; ++i) mValues.Add(default);
		}
		public void Dispose() { mValues.Dispose(); }
	}
	public static void run(Action<object> log, TMP_FontAsset font, bool fastRegression = false)
	{
		if (log == null) return;
		mFastRegression = fastRegression;
		mWarmupCount = fastRegression ? 1 : WARMUP_COUNT;
		mSampleCount = fastRegression ? 2 : SAMPLE_COUNT;
		if (mFastRegression) collectGC();
		log("[V125 Storage Benchmark] Begin | ShortCount=" + SHORT_COUNT + " | ShortOwners=" + SHORT_OWNER_COUNT + " | LongOwnerLength=" + LONG_OWNER_LENGTH + " | LongScan=" + LONG_SCAN_COUNT + " | ECSBackend=" + FastGUIStorageBenchmarkLineData_ECSList.BackendName + " | Samples=" + mSampleCount + " | Warmup=" + mWarmupCount + " | GCPPolicy=" + (mFastRegression ? "OncePerBenchmark" : "PerCreateSample"));
		double parallelCreate = measureCreate(createParallelShort, null);
		double aosCreate = measureCreate(createAoSShort, null);
		double hybridCreate = measureCreate(createHybridShort, null);
		double inlineCreate = measureCreate(createInlineShort, null);
		double ecsCreate = measureCreate(createECSShort, cleanupShortECSCreate);
		log("[V125 Storage Short OwnerCreate] ParallelArrays=" + parallelCreate.ToString("F4") + "ms | AoSArray=" + aosCreate.ToString("F4") + "ms | FirstInlineLazy=" + hybridCreate.ToString("F4") + "ms | InlineSOA8=" + inlineCreate.ToString("F4") + "ms | ECSList=" + ecsCreate.ToString("F4") + "ms");
		double parallelReady1 = measureCreate(createParallelShortReady1, null);
		double aosReady1 = measureCreate(createAoSShortReady1, null);
		double hybridReady1 = measureCreate(createHybridShortReady1, null);
		double inlineReady1 = measureCreate(createInlineShortReady1, null);
		double ecsReady1 = measureCreate(createECSShortReady1, cleanupShortECSCreate);
		log("[V125 Storage Short Ready1] ParallelArrays=" + parallelReady1.ToString("F4") + "ms | AoSArray=" + aosReady1.ToString("F4") + "ms | FirstInlineLazy=" + hybridReady1.ToString("F4") + "ms | InlineSOA8=" + inlineReady1.ToString("F4") + "ms | ECSList=" + ecsReady1.ToString("F4") + "ms");
		double parallelReady = measureCreate(createParallelShortReady8, null);
		double aosReady = measureCreate(createAoSShortReady8, null);
		double hybridReady = measureCreate(createHybridShortReady8, null);
		double inlineReady = measureCreate(createInlineShortReady8, null);
		double ecsReady = measureCreate(createECSShortReady8, cleanupShortECSCreate);
		log("[V125 Storage Short Ready8] ParallelArrays=" + parallelReady.ToString("F4") + "ms | AoSArray=" + aosReady.ToString("F4") + "ms | FirstInlineLazy=" + hybridReady.ToString("F4") + "ms | InlineSOA8=" + inlineReady.ToString("F4") + "ms | ECSList=" + ecsReady.ToString("F4") + "ms");
		ParallelLineStorage[] parallelLines = createParallelLineOwners();
		AoSLineStorage[] aosLines = createAoSLineOwners();
		FirstInlineLazyLineStorage[] hybridLines = createHybridLineOwners(SHORT_COUNT);
		InlineSOALineStorage[] inlineLines = createInlineLineOwners();
		ECSLineStorage[] ecsLines = createECSLineOwners(SHORT_COUNT);
		double parallelFull = measure(() => fullRWParallel(parallelLines));
		double aosFull = measure(() => fullRWAoS(aosLines));
		double hybridFull = measure(() => fullRWHybrid(hybridLines));
		double inlineFull = measure(() => fullRWInline(inlineLines));
		double ecsFull = measure(() => fullRWECS(ecsLines));
		log("[V125 Storage Short FullRW] ParallelArrays=" + parallelFull.ToString("F4") + "ms | AoSArray=" + aosFull.ToString("F4") + "ms | FirstInlineLazy=" + hybridFull.ToString("F4") + "ms | InlineSOA8=" + inlineFull.ToString("F4") + "ms | ECSDirect=" + ecsFull.ToString("F4") + "ms");
		double parallelField = measure(() => widthRWParallel(parallelLines));
		double aosField = measure(() => widthRWAoS(aosLines));
		double hybridField = measure(() => widthRWHybrid(hybridLines));
		double inlineField = measure(() => widthRWInline(inlineLines));
		double ecsField = measure(() => widthRWECS(ecsLines));
		log("[V125 Storage Short WidthRW] ParallelArrays=" + parallelField.ToString("F4") + "ms | AoSArray=" + aosField.ToString("F4") + "ms | FirstInlineLazy=" + hybridField.ToString("F4") + "ms | InlineSOA8=" + inlineField.ToString("F4") + "ms | ECSDirect=" + ecsField.ToString("F4") + "ms");
		disposeECSLines(ecsLines);
		double runParallelCreate = measureCreate(createParallelRun, null);
		double runAoSCreate = measureCreate(createAoSRun, null);
		double runHybridCreate = measureCreate(createHybridRun, null);
		double runInlineCreate = measureCreate(createInlineRun, null);
		double runECSCreate = measureCreate(createECSRun, cleanupRunECSCreate);
		log("[V125 Storage Run OwnerCreate] ParallelArrays=" + runParallelCreate.ToString("F4") + "ms | AoSArray=" + runAoSCreate.ToString("F4") + "ms | FirstInlineLazy=" + runHybridCreate.ToString("F4") + "ms | InlineSOA4=" + runInlineCreate.ToString("F4") + "ms | ECSList=" + runECSCreate.ToString("F4") + "ms");
		double runParallelReady1 = measureCreate(() => createParallelRunReady1(font), null);
		double runAoSReady1 = measureCreate(() => createAoSRunReady1(font), null);
		double runHybridReady1 = measureCreate(() => createHybridRunReady1(font), null);
		double runInlineReady1 = measureCreate(() => createInlineRunReady1(font), null);
		double runECSReady1 = measureCreate(() => createECSRunReady1(font), cleanupRunECSCreate);
		log("[V125 Storage Run Ready1] ParallelArrays=" + runParallelReady1.ToString("F4") + "ms | AoSArray=" + runAoSReady1.ToString("F4") + "ms | FirstInlineLazy=" + runHybridReady1.ToString("F4") + "ms | InlineSOA4=" + runInlineReady1.ToString("F4") + "ms | ECSList=" + runECSReady1.ToString("F4") + "ms");
		double runParallelReady = measureCreate(() => createParallelRunReady(font), null);
		double runAoSReady = measureCreate(() => createAoSRunReady(font), null);
		double runHybridReady = measureCreate(() => createHybridRunReady(font), null);
		double runInlineReady = measureCreate(() => createInlineRunReady(font), null);
		double runECSReady = measureCreate(() => createECSRunReady(font), cleanupRunECSCreate);
		log("[V125 Storage Run Ready4] ParallelArrays=" + runParallelReady.ToString("F4") + "ms | AoSArray=" + runAoSReady.ToString("F4") + "ms | FirstInlineLazy=" + runHybridReady.ToString("F4") + "ms | InlineSOA4=" + runInlineReady.ToString("F4") + "ms | ECSList=" + runECSReady.ToString("F4") + "ms");
		ParallelRunStorage[] parallelRuns = createParallelRunOwners(); prepareParallelRuns(parallelRuns, font);
		AoSRunStorage[] aosRuns = createAoSRunOwners(); prepareAoSRuns(aosRuns, font);
		FirstInlineLazyRunStorage[] hybridRuns = createHybridRunOwners(RUN_COUNT, font);
		InlineSOARunStorage[] inlineRuns = createInlineRunOwners(); prepareInlineRuns(inlineRuns, font);
		ECSRunStorage[] ecsRuns = createECSRunOwners(RUN_COUNT); prepareECSRuns(ecsRuns, font, RUN_COUNT);
		double runParallelRW = measure(() => fullRWParallelRun(parallelRuns, font));
		double runAoSRW = measure(() => fullRWAoSRun(aosRuns, font));
		double runHybridRW = measure(() => fullRWHybridRun(hybridRuns, font));
		double runInlineRW = measure(() => fullRWInlineRun(inlineRuns, font));
		double runECSRW = measure(() => fullRWECSRun(ecsRuns, font));
		log("[V125 Storage Run FullRW] ParallelArrays=" + runParallelRW.ToString("F4") + "ms | AoSArray=" + runAoSRW.ToString("F4") + "ms | FirstInlineLazy=" + runHybridRW.ToString("F4") + "ms | InlineSOA4=" + runInlineRW.ToString("F4") + "ms | ECSDirect=" + runECSRW.ToString("F4") + "ms");
		disposeECSRuns(ecsRuns);
		TMP_Character character = font != null && font.characterTable != null && font.characterTable.Count > 0 ? font.characterTable[0] : null;
		double longParallelCreate = measureCreate(() => createParallelLong(character, font), null);
		double longAoSCreate = measureCreate(() => createAoSLong(character, font), null);
		double longECSCreate = measureCreate(() => createECSLong(character, font), cleanupLongECSCreate);
		log("[V125 Storage Long Create64] ParallelArrays=" + longParallelCreate.ToString("F4") + "ms | AoSArray=" + longAoSCreate.ToString("F4") + "ms | ECSList=" + longECSCreate.ToString("F4") + "ms | Owners=" + LONG_OWNER_COUNT);
		ParallelGlyphStorage parallelGlyph = createParallelGlyphStorage(LONG_SCAN_COUNT, character, font);
		AoSGlyphStorage aosGlyph = createAoSGlyphStorage(LONG_SCAN_COUNT, character, font);
		ECSGlyphStorage ecsGlyph = createECSGlyphStorage(LONG_SCAN_COUNT, character, font);
		double longParallelScan = measure(() => scanParallelGlyph(parallelGlyph));
		double longAoSScan = measure(() => scanAoSGlyph(aosGlyph));
		double longECSIndexerScan = measure(() => scanECSGlyphIndexer(ecsGlyph));
		double longECSDirectScan = measure(() => scanECSGlyphDirect(ecsGlyph));
		log("[V125 Storage Long Scan] ParallelArrays=" + longParallelScan.ToString("F4") + "ms | AoSArray=" + longAoSScan.ToString("F4") + "ms | ECSIndexer=" + longECSIndexerScan.ToString("F4") + "ms | ECSDirect=" + longECSDirectScan.ToString("F4") + "ms | Entries=" + LONG_SCAN_COUNT);
		ecsGlyph.Dispose();
		log("[V125 Storage Recommendation] ShortOwnerCreate=" + fastest5(parallelCreate, aosCreate, hybridCreate, inlineCreate, ecsCreate, "ParallelArrays", "AoSArray", "FirstInlineLazy", "InlineSOA8", "ECSList") +
			" | ShortReady1=" + fastest5(parallelReady1, aosReady1, hybridReady1, inlineReady1, ecsReady1, "ParallelArrays", "AoSArray", "FirstInlineLazy", "InlineSOA8", "ECSList") +
			" | ShortReady8=" + fastest5(parallelReady, aosReady, hybridReady, inlineReady, ecsReady, "ParallelArrays", "AoSArray", "FirstInlineLazy", "InlineSOA8", "ECSList") +
			" | ShortFullRW=" + fastest5(parallelFull, aosFull, hybridFull, inlineFull, ecsFull, "ParallelArrays", "AoSArray", "FirstInlineLazy", "InlineSOA8", "ECSDirect") +
			" | ShortWidthRW=" + fastest5(parallelField, aosField, hybridField, inlineField, ecsField, "ParallelArrays", "AoSArray", "FirstInlineLazy", "InlineSOA8", "ECSDirect") +
			" | RunOwnerCreate=" + fastest5(runParallelCreate, runAoSCreate, runHybridCreate, runInlineCreate, runECSCreate, "ParallelArrays", "AoSArray", "FirstInlineLazy", "InlineSOA4", "ECSList") +
			" | RunReady1=" + fastest5(runParallelReady1, runAoSReady1, runHybridReady1, runInlineReady1, runECSReady1, "ParallelArrays", "AoSArray", "FirstInlineLazy", "InlineSOA4", "ECSList") +
			" | RunReady4=" + fastest5(runParallelReady, runAoSReady, runHybridReady, runInlineReady, runECSReady, "ParallelArrays", "AoSArray", "FirstInlineLazy", "InlineSOA4", "ECSList") +
			" | RunFullRW=" + fastest5(runParallelRW, runAoSRW, runHybridRW, runInlineRW, runECSRW, "ParallelArrays", "AoSArray", "FirstInlineLazy", "InlineSOA4", "ECSDirect") +
			" | LongCreate=" + fastest3(longParallelCreate, longAoSCreate, longECSCreate, "ParallelArrays", "AoSArray", "ECSList") +
			" | LongScan=" + fastest4(longParallelScan, longAoSScan, longECSIndexerScan, longECSDirectScan, "ParallelArrays", "AoSArray", "ECSIndexer", "ECSDirect"));
		log("[V125 Storage Benchmark] Complete | Sink=" + mSink.ToString("F1"));
	}
	private static double measure(Action action)
	{
		for (int i = 0; i < mWarmupCount; ++i) action();
		double[] values = new double[mSampleCount];
		for (int i = 0; i < mSampleCount; ++i)
		{
			long start = Stopwatch.GetTimestamp();
			action();
			values[i] = (Stopwatch.GetTimestamp() - start) * TICK_TO_MS;
		}
		Array.Sort(values);
		return values[values.Length >> 1];
	}
	private static double measureCreate(Action action, Action cleanup)
	{
		for (int i = 0; i < mWarmupCount; ++i) { action(); cleanup?.Invoke(); }
		double[] values = new double[mSampleCount];
		for (int i = 0; i < mSampleCount; ++i)
		{
			if (!mFastRegression) collectGC();
			long start = Stopwatch.GetTimestamp();
			action();
			values[i] = (Stopwatch.GetTimestamp() - start) * TICK_TO_MS;
			cleanup?.Invoke();
		}
		Array.Sort(values);
		return values[values.Length >> 1];
	}
	private static void collectGC()
	{
		GC.Collect();
		GC.WaitForPendingFinalizers();
		GC.Collect();
	}
	private static void createParallelShort() { ParallelLineStorage[] v = createParallelLineOwners(); mSink += v.Length; }
	private static void createAoSShort() { AoSLineStorage[] v = createAoSLineOwners(); mSink += v.Length; }
	private static void createHybridShort() { FirstInlineLazyLineStorage[] v = createHybridLineOwners(0); mSink += v.Length; }
	private static void createInlineShort() { InlineSOALineStorage[] v = createInlineLineOwners(); mSink += v.Length; }
	private static void createParallelShortReady1() { ParallelLineStorage[] v = createParallelLineOwners(); prepareParallel(v, 1); mSink += v.Length; }
	private static void createAoSShortReady1() { AoSLineStorage[] v = createAoSLineOwners(); prepareAoS(v, 1); mSink += v.Length; }
	private static void createHybridShortReady1() { FirstInlineLazyLineStorage[] v = createHybridLineOwners(1); mSink += v.Length; }
	private static void createInlineShortReady1() { InlineSOALineStorage[] v = createInlineLineOwners(); prepareInline(v, 1); mSink += v.Length; }
	private static void createECSShortReady1() { mShortECSCreateResult = createECSLineOwners(1); prepareECS(mShortECSCreateResult, 1); mSink += mShortECSCreateResult.Length; }
	private static void createParallelShortReady8() { ParallelLineStorage[] v = createParallelLineOwners(); prepareParallel(v); mSink += v.Length; }
	private static void createAoSShortReady8() { AoSLineStorage[] v = createAoSLineOwners(); prepareAoS(v); mSink += v.Length; }
	private static void createHybridShortReady8() { FirstInlineLazyLineStorage[] v = createHybridLineOwners(SHORT_COUNT); mSink += v.Length; }
	private static void createInlineShortReady8() { InlineSOALineStorage[] v = createInlineLineOwners(); prepareInline(v); mSink += v.Length; }
	private static void createECSShort() { mShortECSCreateResult = createECSLineOwners(0); mSink += mShortECSCreateResult.Length; }
	private static void createECSShortReady8() { mShortECSCreateResult = createECSLineOwners(SHORT_COUNT); prepareECS(mShortECSCreateResult, SHORT_COUNT); mSink += mShortECSCreateResult.Length; }
	private static void cleanupShortECSCreate() { if (mShortECSCreateResult == null) return; disposeECSLines(mShortECSCreateResult); mShortECSCreateResult = null; }
	private static ParallelLineStorage[] createParallelLineOwners() { ParallelLineStorage[] v = new ParallelLineStorage[SHORT_OWNER_COUNT]; for (int i = 0; i < v.Length; ++i) v[i] = new ParallelLineStorage(); return v; }
	private static AoSLineStorage[] createAoSLineOwners() { AoSLineStorage[] v = new AoSLineStorage[SHORT_OWNER_COUNT]; for (int i = 0; i < v.Length; ++i) v[i] = new AoSLineStorage(); return v; }
	private static FirstInlineLazyLineStorage[] createHybridLineOwners(int readyCount) { FirstInlineLazyLineStorage[] v = new FirstInlineLazyLineStorage[SHORT_OWNER_COUNT]; for (int i = 0; i < v.Length; ++i) { v[i] = new FirstInlineLazyLineStorage(); for (int n = 0; n < readyCount; ++n) v[i].set(n, n, n + 1, n + 0.5f); } return v; }
	private static InlineSOALineStorage[] createInlineLineOwners() { InlineSOALineStorage[] v = new InlineSOALineStorage[SHORT_OWNER_COUNT]; for (int i = 0; i < v.Length; ++i) v[i] = new InlineSOALineStorage(); return v; }
	private static void prepareParallel(ParallelLineStorage[] values, int count = SHORT_COUNT) { for (int o = 0; o < values.Length; ++o) for (int i = 0; i < count; ++i) { values[o].mStart[i] = i; values[o].mEnd[i] = i + 1; values[o].mWidth[i] = i + 0.5f; } }
	private static void prepareAoS(AoSLineStorage[] values, int count = SHORT_COUNT) { for (int o = 0; o < values.Length; ++o) for (int i = 0; i < count; ++i) values[o].mLines[i] = new LineValue { mStart = i, mEnd = i + 1, mWidth = i + 0.5f }; }
	private static void prepareInline(InlineSOALineStorage[] values, int count = SHORT_COUNT) { for (int o = 0; o < values.Length; ++o) for (int i = 0; i < count; ++i) values[o].set(i, i, i + 1, i + 0.5f); }
	private static void prepareECS(ECSLineStorage[] values, int count = SHORT_COUNT) { for (int o = 0; o < values.Length; ++o) { var start = values[o].mLines.getStartColumn(); var end = values[o].mLines.getEndColumn(); var width = values[o].mLines.getWidthColumn(); for (int i = 0; i < count; ++i) { start[i] = i; end[i] = i + 1; width[i] = i + 0.5f; } } }
	private static ECSLineStorage[] createECSLineOwners(int count) { ECSLineStorage[] v = new ECSLineStorage[SHORT_OWNER_COUNT]; for (int i = 0; i < v.Length; ++i) v[i] = new ECSLineStorage(count); return v; }
	private static void disposeECSLines(ECSLineStorage[] values) { for (int i = 0; i < values.Length; ++i) values[i]?.Dispose(); }
	private static void fullRWParallel(ParallelLineStorage[] values)
	{
		double sum = 0.0; for (int o = 0; o < values.Length; ++o) for (int r = 0; r < SHORT_OPERATION_REPEAT; ++r) for (int i = 0; i < SHORT_COUNT; ++i) { values[o].mStart[i] = i + r; values[o].mEnd[i] = i + r + 1; values[o].mWidth[i] = i + r + 0.5f; sum += values[o].mStart[i] + values[o].mEnd[i] + values[o].mWidth[i]; } mSink += sum;
	}
	private static void fullRWAoS(AoSLineStorage[] values)
	{
		double sum = 0.0; for (int o = 0; o < values.Length; ++o) for (int r = 0; r < SHORT_OPERATION_REPEAT; ++r) for (int i = 0; i < SHORT_COUNT; ++i) { LineValue line = values[o].mLines[i]; line.mStart = i + r; line.mEnd = i + r + 1; line.mWidth = i + r + 0.5f; values[o].mLines[i] = line; sum += line.mStart + line.mEnd + line.mWidth; } mSink += sum;
	}
	private static void fullRWHybrid(FirstInlineLazyLineStorage[] values)
	{
		double sum = 0.0; for (int o = 0; o < values.Length; ++o) for (int r = 0; r < SHORT_OPERATION_REPEAT; ++r) for (int i = 0; i < SHORT_COUNT; ++i) { values[o].set(i, i + r, i + r + 1, i + r + 0.5f); values[o].get(i, out int start, out int end, out float width); sum += start + end + width; } mSink += sum;
	}
	private static void fullRWInline(InlineSOALineStorage[] values)
	{
		double sum = 0.0; for (int o = 0; o < values.Length; ++o) for (int r = 0; r < SHORT_OPERATION_REPEAT; ++r) for (int i = 0; i < SHORT_COUNT; ++i) { values[o].set(i, i + r, i + r + 1, i + r + 0.5f); values[o].get(i, out int start, out int end, out float width); sum += start + end + width; } mSink += sum;
	}
	private static void fullRWECS(ECSLineStorage[] values)
	{
		double sum = 0.0; for (int o = 0; o < values.Length; ++o) { var start = values[o].mLines.getStartColumn(); var end = values[o].mLines.getEndColumn(); var width = values[o].mLines.getWidthColumn(); for (int r = 0; r < SHORT_OPERATION_REPEAT; ++r) for (int i = 0; i < SHORT_COUNT; ++i) { start[i] = i + r; end[i] = i + r + 1; width[i] = i + r + 0.5f; sum += start[i] + end[i] + width[i]; } } mSink += sum;
	}
	private static void widthRWParallel(ParallelLineStorage[] values) { double sum = 0.0; for (int o = 0; o < values.Length; ++o) for (int r = 0; r < SHORT_OPERATION_REPEAT; ++r) for (int i = 0; i < SHORT_COUNT; ++i) { values[o].mWidth[i] += 1.0f; sum += values[o].mWidth[i]; } mSink += sum; }
	private static void widthRWAoS(AoSLineStorage[] values) { double sum = 0.0; for (int o = 0; o < values.Length; ++o) for (int r = 0; r < SHORT_OPERATION_REPEAT; ++r) for (int i = 0; i < SHORT_COUNT; ++i) { LineValue line = values[o].mLines[i]; line.mWidth += 1.0f; values[o].mLines[i] = line; sum += line.mWidth; } mSink += sum; }
	private static void widthRWHybrid(FirstInlineLazyLineStorage[] values) { double sum = 0.0; for (int o = 0; o < values.Length; ++o) for (int r = 0; r < SHORT_OPERATION_REPEAT; ++r) for (int i = 0; i < SHORT_COUNT; ++i) { float width = values[o].getWidth(i) + 1.0f; values[o].setWidth(i, width); sum += width; } mSink += sum; }
	private static void widthRWInline(InlineSOALineStorage[] values) { double sum = 0.0; for (int o = 0; o < values.Length; ++o) for (int r = 0; r < SHORT_OPERATION_REPEAT; ++r) for (int i = 0; i < SHORT_COUNT; ++i) { float width = values[o].getWidth(i) + 1.0f; values[o].setWidth(i, width); sum += width; } mSink += sum; }
	private static void widthRWECS(ECSLineStorage[] values) { double sum = 0.0; for (int o = 0; o < values.Length; ++o) { var width = values[o].mLines.getWidthColumn(); for (int r = 0; r < SHORT_OPERATION_REPEAT; ++r) for (int i = 0; i < SHORT_COUNT; ++i) { width[i] += 1.0f; sum += width[i]; } } mSink += sum; }
	private static RunValue makeRunValue(int index, int repeat, TMP_FontAsset font)
	{
		return new RunValue { mFont = font, mAtlasIndex = index & 3, mGlyphStart = index * 4 + repeat, mGlyphCount = index + 1, mMaterial = font != null ? font.material : null, mTexture = font != null ? font.atlasTexture : null, mPadding = index + repeat * 0.01f };
	}
	private static void createParallelRun() { ParallelRunStorage[] v = createParallelRunOwners(); mSink += v.Length; }
	private static void createAoSRun() { AoSRunStorage[] v = createAoSRunOwners(); mSink += v.Length; }
	private static void createHybridRun() { FirstInlineLazyRunStorage[] v = createHybridRunOwners(0, null); mSink += v.Length; }
	private static void createInlineRun() { InlineSOARunStorage[] v = createInlineRunOwners(); mSink += v.Length; }
	private static void createECSRun() { mRunECSCreateResult = createECSRunOwners(0); mSink += mRunECSCreateResult.Length; }
	private static void createParallelRunReady1(TMP_FontAsset font) { ParallelRunStorage[] v = createParallelRunOwners(); prepareParallelRuns(v, font, 1); mSink += v.Length; }
	private static void createAoSRunReady1(TMP_FontAsset font) { AoSRunStorage[] v = createAoSRunOwners(); prepareAoSRuns(v, font, 1); mSink += v.Length; }
	private static void createHybridRunReady1(TMP_FontAsset font) { FirstInlineLazyRunStorage[] v = createHybridRunOwners(1, font); mSink += v.Length; }
	private static void createInlineRunReady1(TMP_FontAsset font) { InlineSOARunStorage[] v = createInlineRunOwners(); prepareInlineRuns(v, font, 1); mSink += v.Length; }
	private static void createECSRunReady1(TMP_FontAsset font) { mRunECSCreateResult = createECSRunOwners(1); prepareECSRuns(mRunECSCreateResult, font, 1); mSink += mRunECSCreateResult.Length; }
	private static void cleanupRunECSCreate() { if (mRunECSCreateResult == null) return; disposeECSRuns(mRunECSCreateResult); mRunECSCreateResult = null; }
	private static void createParallelRunReady(TMP_FontAsset font) { ParallelRunStorage[] v = createParallelRunOwners(); prepareParallelRuns(v, font); mSink += v.Length; }
	private static void createAoSRunReady(TMP_FontAsset font) { AoSRunStorage[] v = createAoSRunOwners(); prepareAoSRuns(v, font); mSink += v.Length; }
	private static void createHybridRunReady(TMP_FontAsset font) { FirstInlineLazyRunStorage[] v = createHybridRunOwners(RUN_COUNT, font); mSink += v.Length; }
	private static void createInlineRunReady(TMP_FontAsset font) { InlineSOARunStorage[] v = createInlineRunOwners(); prepareInlineRuns(v, font); mSink += v.Length; }
	private static void createECSRunReady(TMP_FontAsset font) { mRunECSCreateResult = createECSRunOwners(RUN_COUNT); prepareECSRuns(mRunECSCreateResult, font, RUN_COUNT); mSink += mRunECSCreateResult.Length; }
	private static ParallelRunStorage[] createParallelRunOwners() { ParallelRunStorage[] v = new ParallelRunStorage[SHORT_OWNER_COUNT]; for (int i = 0; i < v.Length; ++i) v[i] = new ParallelRunStorage(); return v; }
	private static AoSRunStorage[] createAoSRunOwners() { AoSRunStorage[] v = new AoSRunStorage[SHORT_OWNER_COUNT]; for (int i = 0; i < v.Length; ++i) v[i] = new AoSRunStorage(); return v; }
	private static FirstInlineLazyRunStorage[] createHybridRunOwners(int readyCount, TMP_FontAsset font) { FirstInlineLazyRunStorage[] v = new FirstInlineLazyRunStorage[SHORT_OWNER_COUNT]; for (int o = 0; o < v.Length; ++o) { v[o] = new FirstInlineLazyRunStorage(); for (int i = 0; i < readyCount; ++i) v[o].set(i, makeRunValue(i, 0, font)); } return v; }
	private static InlineSOARunStorage[] createInlineRunOwners() { InlineSOARunStorage[] v = new InlineSOARunStorage[SHORT_OWNER_COUNT]; for (int i = 0; i < v.Length; ++i) v[i] = new InlineSOARunStorage(); return v; }
	private static ECSRunStorage[] createECSRunOwners(int count) { ECSRunStorage[] v = new ECSRunStorage[SHORT_OWNER_COUNT]; for (int i = 0; i < v.Length; ++i) v[i] = new ECSRunStorage(count); return v; }
	private static void disposeECSRuns(ECSRunStorage[] values) { for (int i = 0; i < values.Length; ++i) values[i]?.Dispose(); }
	private static void prepareParallelRuns(ParallelRunStorage[] values, TMP_FontAsset font, int count = RUN_COUNT) { for (int o = 0; o < values.Length; ++o) for (int i = 0; i < count; ++i) { RunValue v = makeRunValue(i, 0, font); values[o].mFont[i] = v.mFont; values[o].mAtlasIndex[i] = v.mAtlasIndex; values[o].mGlyphStart[i] = v.mGlyphStart; values[o].mGlyphCount[i] = v.mGlyphCount; values[o].mMaterial[i] = v.mMaterial; values[o].mTexture[i] = v.mTexture; values[o].mPadding[i] = v.mPadding; } }
	private static void prepareAoSRuns(AoSRunStorage[] values, TMP_FontAsset font, int count = RUN_COUNT) { for (int o = 0; o < values.Length; ++o) for (int i = 0; i < count; ++i) values[o].mValues[i] = makeRunValue(i, 0, font); }
	private static void prepareInlineRuns(InlineSOARunStorage[] values, TMP_FontAsset font, int count = RUN_COUNT) { for (int o = 0; o < values.Length; ++o) for (int i = 0; i < count; ++i) values[o].set(i, makeRunValue(i, 0, font)); }
	private static void prepareECSRuns(ECSRunStorage[] values, TMP_FontAsset font, int readyCount = RUN_COUNT) { for (int o = 0; o < values.Length; ++o) { var f = values[o].mValues.getFontColumn(); var atlas = values[o].mValues.getAtlasIndexColumn(); var start = values[o].mValues.getGlyphStartColumn(); var count = values[o].mValues.getGlyphCountColumn(); var material = values[o].mValues.getMaterialColumn(); var texture = values[o].mValues.getTextureColumn(); var padding = values[o].mValues.getPaddingColumn(); for (int i = 0; i < readyCount; ++i) { RunValue v = makeRunValue(i, 0, font); f[i] = v.mFont; atlas[i] = v.mAtlasIndex; start[i] = v.mGlyphStart; count[i] = v.mGlyphCount; material[i] = v.mMaterial; texture[i] = v.mTexture; padding[i] = v.mPadding; } } }
	private static void fullRWParallelRun(ParallelRunStorage[] values, TMP_FontAsset font) { double sum = 0.0; for (int o = 0; o < values.Length; ++o) for (int r = 0; r < SHORT_OPERATION_REPEAT; ++r) for (int i = 0; i < RUN_COUNT; ++i) { RunValue v = makeRunValue(i, r, font); values[o].mFont[i] = v.mFont; values[o].mAtlasIndex[i] = v.mAtlasIndex; values[o].mGlyphStart[i] = v.mGlyphStart; values[o].mGlyphCount[i] = v.mGlyphCount; values[o].mMaterial[i] = v.mMaterial; values[o].mTexture[i] = v.mTexture; values[o].mPadding[i] = v.mPadding; sum += values[o].mGlyphStart[i] + values[o].mGlyphCount[i] + values[o].mPadding[i] + (values[o].mFont[i] != null ? 1 : 0) + (values[o].mMaterial[i] != null ? 1 : 0) + (values[o].mTexture[i] != null ? 1 : 0); } mSink += sum; }
	private static void fullRWAoSRun(AoSRunStorage[] values, TMP_FontAsset font) { double sum = 0.0; for (int o = 0; o < values.Length; ++o) for (int r = 0; r < SHORT_OPERATION_REPEAT; ++r) for (int i = 0; i < RUN_COUNT; ++i) { RunValue v = makeRunValue(i, r, font); values[o].mValues[i] = v; RunValue read = values[o].mValues[i]; sum += read.mGlyphStart + read.mGlyphCount + read.mPadding + (read.mFont != null ? 1 : 0) + (read.mMaterial != null ? 1 : 0) + (read.mTexture != null ? 1 : 0); } mSink += sum; }
	private static void fullRWHybridRun(FirstInlineLazyRunStorage[] values, TMP_FontAsset font) { double sum = 0.0; for (int o = 0; o < values.Length; ++o) for (int r = 0; r < SHORT_OPERATION_REPEAT; ++r) for (int i = 0; i < RUN_COUNT; ++i) { RunValue v = makeRunValue(i, r, font); values[o].set(i, v); RunValue read = values[o].get(i); sum += read.mGlyphStart + read.mGlyphCount + read.mPadding + (read.mFont != null ? 1 : 0) + (read.mMaterial != null ? 1 : 0) + (read.mTexture != null ? 1 : 0); } mSink += sum; }
	private static void fullRWInlineRun(InlineSOARunStorage[] values, TMP_FontAsset font) { double sum = 0.0; for (int o = 0; o < values.Length; ++o) for (int r = 0; r < SHORT_OPERATION_REPEAT; ++r) for (int i = 0; i < RUN_COUNT; ++i) { RunValue v = makeRunValue(i, r, font); values[o].set(i, v); RunValue read = values[o].get(i); sum += read.mGlyphStart + read.mGlyphCount + read.mPadding + (read.mFont != null ? 1 : 0) + (read.mMaterial != null ? 1 : 0) + (read.mTexture != null ? 1 : 0); } mSink += sum; }
	private static void fullRWECSRun(ECSRunStorage[] values, TMP_FontAsset font) { double sum = 0.0; for (int o = 0; o < values.Length; ++o) { var f = values[o].mValues.getFontColumn(); var atlas = values[o].mValues.getAtlasIndexColumn(); var start = values[o].mValues.getGlyphStartColumn(); var count = values[o].mValues.getGlyphCountColumn(); var material = values[o].mValues.getMaterialColumn(); var texture = values[o].mValues.getTextureColumn(); var padding = values[o].mValues.getPaddingColumn(); for (int r = 0; r < SHORT_OPERATION_REPEAT; ++r) for (int i = 0; i < RUN_COUNT; ++i) { RunValue v = makeRunValue(i, r, font); f[i] = v.mFont; atlas[i] = v.mAtlasIndex; start[i] = v.mGlyphStart; count[i] = v.mGlyphCount; material[i] = v.mMaterial; texture[i] = v.mTexture; padding[i] = v.mPadding; sum += start[i] + count[i] + padding[i] + (f[i] != null ? 1 : 0) + (material[i] != null ? 1 : 0) + (texture[i] != null ? 1 : 0); } } mSink += sum; }
	private static void createParallelLong(TMP_Character character, TMP_FontAsset font) { ParallelGlyphStorage[] v = new ParallelGlyphStorage[LONG_OWNER_COUNT]; for (int i = 0; i < v.Length; ++i) v[i] = createParallelGlyphStorage(LONG_OWNER_LENGTH, character, font); mSink += v.Length; }
	private static void createAoSLong(TMP_Character character, TMP_FontAsset font) { AoSGlyphStorage[] v = new AoSGlyphStorage[LONG_OWNER_COUNT]; for (int i = 0; i < v.Length; ++i) v[i] = createAoSGlyphStorage(LONG_OWNER_LENGTH, character, font); mSink += v.Length; }
	private static void createECSLong(TMP_Character character, TMP_FontAsset font) { mLongECSCreateResult = new ECSGlyphStorage[LONG_OWNER_COUNT]; for (int i = 0; i < mLongECSCreateResult.Length; ++i) mLongECSCreateResult[i] = createECSGlyphStorage(LONG_OWNER_LENGTH, character, font); mSink += mLongECSCreateResult.Length; }
	private static void cleanupLongECSCreate() { if (mLongECSCreateResult == null) return; for (int i = 0; i < mLongECSCreateResult.Length; ++i) mLongECSCreateResult[i]?.Dispose(); mLongECSCreateResult = null; }
	private static ParallelGlyphStorage createParallelGlyphStorage(int count, TMP_Character character, TMP_FontAsset font)
	{
		ParallelGlyphStorage v = new(count); for (int i = 0; i < count; ++i) { v.mCharacter[i] = character; v.mFont[i] = font; v.mAtlasIndex[i] = i & 3; v.mLineIndex[i] = i & 7; v.mPenX[i] = i; v.mGlyphScale[i] = 1.0f; v.mColor[i] = new Color32(255, 255, 255, 255); } return v;
	}
	private static AoSGlyphStorage createAoSGlyphStorage(int count, TMP_Character character, TMP_FontAsset font)
	{
		AoSGlyphStorage v = new(count); for (int i = 0; i < count; ++i) v.mValues[i] = new GlyphValue { mCharacter = character, mFont = font, mAtlasIndex = i & 3, mLineIndex = i & 7, mPenX = i, mGlyphScale = 1.0f, mColor = new Color32(255, 255, 255, 255) }; return v;
	}
	private static ECSGlyphStorage createECSGlyphStorage(int count, TMP_Character character, TMP_FontAsset font)
	{
		ECSGlyphStorage v = new(count); var c = v.mValues.getCharacterColumn(); var f = v.mValues.getFontColumn(); var atlas = v.mValues.getAtlasIndexColumn(); var line = v.mValues.getLineIndexColumn(); var pen = v.mValues.getPenXColumn(); var scale = v.mValues.getGlyphScaleColumn(); var color = v.mValues.getRichColorColumn();
		for (int i = 0; i < count; ++i) { c[i] = character; f[i] = font; atlas[i] = i & 3; line[i] = i & 7; pen[i] = i; scale[i] = 1.0f; color[i] = new Color32(255, 255, 255, 255); } return v;
	}
	private static void scanParallelGlyph(ParallelGlyphStorage v) { double sum = 0.0; for (int r = 0; r < LONG_SCAN_REPEAT; ++r) for (int i = 0; i < LONG_SCAN_COUNT; ++i) { v.mPenX[i] += v.mGlyphScale[i]; sum += v.mPenX[i] + v.mLineIndex[i] + v.mAtlasIndex[i] + v.mColor[i].r + (v.mFont[i] != null ? 1 : 0) + (v.mCharacter[i] != null ? 1 : 0); } mSink += sum; }
	private static void scanAoSGlyph(AoSGlyphStorage v) { double sum = 0.0; for (int r = 0; r < LONG_SCAN_REPEAT; ++r) for (int i = 0; i < LONG_SCAN_COUNT; ++i) { GlyphValue value = v.mValues[i]; value.mPenX += value.mGlyphScale; v.mValues[i] = value; sum += value.mPenX + value.mLineIndex + value.mAtlasIndex + value.mColor.r + (value.mFont != null ? 1 : 0) + (value.mCharacter != null ? 1 : 0); } mSink += sum; }
	private static void scanECSGlyphIndexer(ECSGlyphStorage v) { double sum = 0.0; for (int r = 0; r < LONG_SCAN_REPEAT; ++r) for (int i = 0; i < LONG_SCAN_COUNT; ++i) { FastGUIStorageBenchmarkGlyphData value = v.mValues.Get(i); value.mPenX += value.mGlyphScale; v.mValues.Set(i, value); sum += value.mPenX + value.mLineIndex + value.mAtlasIndex + value.mRichColor.r + (value.mFont != null ? 1 : 0) + (value.mCharacter != null ? 1 : 0); } mSink += sum; }
	private static void scanECSGlyphDirect(ECSGlyphStorage v) { double sum = 0.0; var character = v.mValues.getCharacterColumn(); var font = v.mValues.getFontColumn(); var atlas = v.mValues.getAtlasIndexColumn(); var line = v.mValues.getLineIndexColumn(); var pen = v.mValues.getPenXColumn(); var scale = v.mValues.getGlyphScaleColumn(); var color = v.mValues.getRichColorColumn(); for (int r = 0; r < LONG_SCAN_REPEAT; ++r) for (int i = 0; i < LONG_SCAN_COUNT; ++i) { pen[i] += scale[i]; sum += pen[i] + line[i] + atlas[i] + color[i].r + (font[i] != null ? 1 : 0) + (character[i] != null ? 1 : 0); } mSink += sum; }
	private static string fastest5(double a, double b, double c, double d, double e, string an, string bn, string cn, string dn, string en) { double min = Math.Min(Math.Min(a, b), Math.Min(c, Math.Min(d, e))); if (min == a) return an; if (min == b) return bn; if (min == c) return cn; if (min == d) return dn; return en; }
	private static string fastest3(double a, double b, double c, string an, string bn, string cn) { if (a <= b && a <= c) return an; return b <= c ? bn : cn; }
	private static string fastest4(double a, double b, double c, double d, string an, string bn, string cn, string dn) { double min = Math.Min(Math.Min(a, b), Math.Min(c, d)); if (min == a) return an; if (min == b) return bn; if (min == c) return cn; return dn; }
}
