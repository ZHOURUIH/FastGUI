using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;
using Debug = UnityEngine.Debug;

/// <summary>
/// Runtime benchmark for System.Collections.Generic.Dictionary<TKey,TValue>
/// vs FastDictionary<TKey,TValue>.
///
/// Usage:
/// 1. Put FastDictionary.cs and this file in the project.
/// 2. Add this component to an empty GameObject.
/// 3. Enter Play Mode, or use the component context menu "Run Dictionary Benchmark".
/// 4. Read the Console report. If SaveReport is enabled, a txt report is also
///    written under Application.persistentDataPath.
///
/// Important:
/// - Use a Development Build on the real target device for final numbers.
/// - Editor results are useful for relative iteration/API comparisons, but are
///   not authoritative for player memory/GC.
/// - This benchmark deliberately measures setup separately from the operation
///   under test, so pre-sized dictionary tests do not include constructor arrays.
/// </summary>
public sealed class FastDictionaryBenchmark : MonoBehaviour
{
	private const string BENCHMARK_REVISION = "V23";

	// QUICK is the default because Player/Android iteration speed matters more than
	// squeezing the last 1-2% of statistical stability out of every exploratory run.
	// FULL preserves the old V16 workload when an exhaustive confirmation is needed.
	private const int QUICK_SAMPLE_COUNT = 3;
	private const int QUICK_ITERATION_LOOPS = 3;
	private const int QUICK_VIEW_PROBE_COUNT = 1024;
	private const int QUICK_VIEW_ACCESS_LOOPS = 250000;
	private const int QUICK_RETAINED_MEMORY_COPIES = 2;
	private const int QUICK_COLLISION_COUNT = 1500;
	private const int QUICK_REPEAT_TARGET_OPERATIONS = 300000;
	private const int FULL_REPEAT_TARGET_OPERATIONS = 1000000;
	private const int QUICK_STRING_PAIRED_TARGET_OPERATIONS = 150000;
	private const int FULL_STRING_PAIRED_TARGET_OPERATIONS = 500000;
	private const int QUICK_CUSTOM_COMPARER_TARGET_OPERATIONS = 150000;
	private const int FULL_CUSTOM_COMPARER_TARGET_OPERATIONS = 500000;
	private const int QUICK_RETAINED_VIEW_PROBE_COUNT = 4096;
	private const int FULL_RETAINED_VIEW_PROBE_COUNT = 16384;
	public const string ImplementationVersion = "V23";
	public const string ImplementationProfile = "V23RemoveOut+V22ContainsValue+V19DirectIndexerSetter+V15DefaultComparerFastPath+V14ExpandedAddTryAdd";
	private struct RawIntEntry
	{
		public int mHashCode;
		public int mNext;
		public int mKey;
		public int mValue;
	}
	[Header("Run")]
	[SerializeField] private bool mRunOnStart = true;
	[SerializeField] private bool mSaveReport = true;

	[Header("Benchmark profile")]
	[Tooltip("Off = QUICK profile (default, targeted at <= 1/3 of the old Player runtime). On = exhaustive V16-style workload.")]
	[SerializeField] private bool mFullBenchmark = false;

	[Header("Main workload")]
	[Min(1)]
	[SerializeField] private int mElementCount = 100000;

	[Range(3, 15)]
	[SerializeField] private int mSampleCount = 7;

	[Min(1)]
	[SerializeField] private int mIterationLoops = 8;

	[Header("GC / memory workload")]
	[Min(1)]
	[SerializeField] private int mViewProbeCount = 4096;

	[Min(1)]
	[SerializeField] private int mViewAccessLoops = 1000000;

	[Range(1, 16)]
	[SerializeField] private int mRetainedMemoryCopies = 4;

	[Header("Collision / string workload")]
	[Min(32)]
	[SerializeField] private int mCollisionCount = 3000;

	[SerializeField] private bool mTestStringKeys = true;

	private int[] mKeys;
	private int[] mMissingKeys;
	private string[] mStringKeys;

	private StringBuilder mReport;
	private bool mAllocatedBytesCounterReliable;

	// Sinks prevent the JIT/AOT compiler from treating read-only benchmark loops
	// as dead code.
	private static long sLongSink;
	private static object sObjectSink;

	// Unity versions differ in whether GC.GetAllocatedBytesForCurrentThread is
	// available in the active API compatibility profile. Resolve it once by
	// reflection so this benchmark still compiles on older Unity/.NET profiles.
	private static readonly Func<long> sGetAllocatedBytes = createAllocatedBytesGetter();
	private static readonly bool sHasPreciseAllocatedBytesCounter =
		typeof(GC).GetMethod(
			"GetAllocatedBytesForCurrentThread",
			BindingFlags.Public | BindingFlags.Static,
			null,
			Type.EmptyTypes,
			null) != null;

	private sealed class ConstantHashIntComparer : IEqualityComparer<int>
	{
		public bool Equals(int x, int y)
		{
			return x == y;
		}

		public int GetHashCode(int obj)
		{
			return 1;
		}
	}

	private sealed class HighBitsOnlyIntComparer : IEqualityComparer<int>
	{
		public bool Equals(int x, int y)
		{
			return x == y;
		}

		public int GetHashCode(int obj)
		{
			return unchecked(obj << 16);
		}
	}

	// Ordinary custom comparer used by the paired final gate. Unlike the
	// collision comparers above, this keeps normal hash quality so the measured
	// difference is mostly custom-comparer dispatch / dictionary control flow.
	private sealed class IdentityIntComparer : IEqualityComparer<int>
	{
		public bool Equals(int x, int y)
		{
			return x == y;
		}

		public int GetHashCode(int obj)
		{
			return obj;
		}
	}

	// Semantically non-default comparer used by correctness tests. Keys with the
	// same low 8 bits are intentionally equal.
	private sealed class LowByteIntComparer : IEqualityComparer<int>
	{
		public bool Equals(int x, int y)
		{
			return (x & 0xFF) == (y & 0xFF);
		}

		public int GetHashCode(int obj)
		{
			return obj & 0xFF;
		}
	}

	private readonly struct BenchStats
	{
		public readonly double mMedianMs;
		public readonly double mMinMs;
		public readonly double mMaxMs;
		public readonly long mMedianAllocBytes;
		public readonly long mMinAllocBytes;
		public readonly long mMaxAllocBytes;
		public readonly int mMaxGC0;
		public readonly int mMaxGC1;
		public readonly int mMaxGC2;

		public BenchStats(
			double medianMs,
			double minMs,
			double maxMs,
			long medianAllocBytes,
			long minAllocBytes,
			long maxAllocBytes,
			int maxGC0,
			int maxGC1,
			int maxGC2)
		{
			mMedianMs = medianMs;
			mMinMs = minMs;
			mMaxMs = maxMs;
			mMedianAllocBytes = medianAllocBytes;
			mMinAllocBytes = minAllocBytes;
			mMaxAllocBytes = maxAllocBytes;
			mMaxGC0 = maxGC0;
			mMaxGC1 = maxGC1;
			mMaxGC2 = maxGC2;
		}
	}


	private readonly struct PairedBenchStats
	{
		public readonly double mSystemMedianNs;
		public readonly double mFastMedianNs;
		public readonly double mMedianRatio;
		public readonly double mMinRatio;
		public readonly double mMaxRatio;
		public readonly int mFastWins;

		public PairedBenchStats(
			double systemMedianNs,
			double fastMedianNs,
			double medianRatio,
			double minRatio,
			double maxRatio,
			int fastWins)
		{
			mSystemMedianNs = systemMedianNs;
			mFastMedianNs = fastMedianNs;
			mMedianRatio = medianRatio;
			mMinRatio = minRatio;
			mMaxRatio = maxRatio;
			mFastWins = fastWins;
		}
	}

	private IEnumerator Start()
	{
		if (!mRunOnStart)
		{
			yield break;
		}

		Debug.Log(
			$"[DictionaryBenchmark] START | Benchmark={BENCHMARK_REVISION} | Profile={(mFullBenchmark ? "FULL" : "QUICK")} | FastDictionary={ImplementationVersion} | Platform={Application.platform} | Mode={getExecutionModeName()} | Backend={getScriptingBackendName()}");

		// Avoid mixing scene/startup allocations into the benchmark.
		yield return null;
		yield return null;

		RunBenchmark();
	}

	[ContextMenu("Run Dictionary Benchmark")]
	public void RunBenchmark()
	{
		int originalSampleCount = mSampleCount;
		int originalIterationLoops = mIterationLoops;
		int originalViewProbeCount = mViewProbeCount;
		int originalViewAccessLoops = mViewAccessLoops;
		int originalRetainedMemoryCopies = mRetainedMemoryCopies;
		int originalCollisionCount = mCollisionCount;

		if (!mFullBenchmark)
		{
			// Apply runtime caps rather than relying on Inspector defaults. This means an
			// existing scene that still serializes V16's 7 samples / 8 loops also becomes
			// QUICK automatically after only replacing this script.
			mSampleCount = Math.Min(Math.Max(3, mSampleCount), QUICK_SAMPLE_COUNT);
			mIterationLoops = Math.Min(Math.Max(1, mIterationLoops), QUICK_ITERATION_LOOPS);
			mViewProbeCount = Math.Min(Math.Max(1, mViewProbeCount), QUICK_VIEW_PROBE_COUNT);
			mViewAccessLoops = Math.Min(Math.Max(1, mViewAccessLoops), QUICK_VIEW_ACCESS_LOOPS);
			mRetainedMemoryCopies = Math.Min(Math.Max(1, mRetainedMemoryCopies), QUICK_RETAINED_MEMORY_COPIES);
			mCollisionCount = Math.Min(Math.Max(32, mCollisionCount), QUICK_COLLISION_COUNT);
		}

		if (mElementCount < 1)
		{
			mElementCount = 1;
		}
		if (mSampleCount < 3)
		{
			mSampleCount = 3;
		}

		long benchmarkStartTick = Stopwatch.GetTimestamp();

		try
		{
		prepareData();
		mAllocatedBytesCounterReliable = testAllocatedBytesCounter();

		mReport = new StringBuilder(32768);
		appendHeader();

		forceFullGC();

		runCorrectnessTests();
		runVersionSemanticTests();

		runIntegerPerformanceTests();
		runIntegerSizeSweepTests();
		runInsertPipelineDiagnostics();
		runSparseMissDiagnostics();
		runEnumerationPerformanceTests();
		runGrowthAndReuseTests();
		runCollisionTests();


		if (mTestStringKeys)
		{
			runStringKeyTests();
		}

		runKeysValuesGCBehaviorTests();
		runRetainedMemoryTests();
		runPairedStabilityTests();

		mReport.AppendLine();
		mReport.AppendLine("============================================================");
		mReport.AppendLine("Benchmark finished");
		mReport.AppendLine("============================================================");
		mReport.AppendLine($"Sink = {sLongSink}, ObjectSink = {(sObjectSink == null ? "null" : sObjectSink.GetType().Name)}");
		double elapsedSeconds = (Stopwatch.GetTimestamp() - benchmarkStartTick) / (double)Stopwatch.Frequency;
		mReport.AppendLine($"Benchmark elapsed  : {elapsedSeconds:F2} s");

		string report = mReport.ToString();

		// Always save the complete report in Player builds. This gives Android/IL2CPP
		// a lossless fallback even if a device/log viewer truncates Console output.
		if (mSaveReport || !Application.isEditor)
		{
			saveReport(report);
		}

		logReportSafely(report);
		}
		finally
		{
			// Do not permanently overwrite the user's serialized Inspector settings.
			mSampleCount = originalSampleCount;
			mIterationLoops = originalIterationLoops;
			mViewProbeCount = originalViewProbeCount;
			mViewAccessLoops = originalViewAccessLoops;
			mRetainedMemoryCopies = originalRetainedMemoryCopies;
			mCollisionCount = originalCollisionCount;
		}
	}


	// Android logcat / vendor log viewers may truncate multi-line Unity log messages
	// even when the source string is well below the documented logcat limit.
	// On Android Player, emit exactly one report line per Debug.Log entry so every
	// benchmark row survives intact. Editor/other Players keep compact chunk output.
	private const int CONSOLE_REPORT_CHUNK_CHAR_LIMIT = 2400;

	private static void logReportSafely(string report)
	{
		if (string.IsNullOrEmpty(report))
		{
			return;
		}

#if UNITY_ANDROID && !UNITY_EDITOR
		logReportLineByLine(report);
#else
		logReportInChunks(report);
#endif
	}

	private static void logReportLineByLine(string report)
	{
		string normalized = report.Replace("\r\n", "\n").Replace('\r', '\n');
		string[] lines = normalized.Split('\n');
		int lineCount = 0;

		for (int i = 0; i < lines.Length; ++i)
		{
			string line = lines[i];

			// Keep blank report lines visible without creating a huge multi-line entry.
			Debug.Log(string.IsNullOrEmpty(line)
				? "[DictionaryBenchmark]"
				: "[DictionaryBenchmark] " + line);
			++lineCount;
		}

		Debug.Log($"[DictionaryBenchmark] COMPLETE | lines={lineCount}");
	}

	private static void logReportInChunks(string report)
	{
		string normalized = report.Replace("\r\n", "\n").Replace('\r', '\n');
		string[] lines = normalized.Split('\n');
		StringBuilder chunk = new StringBuilder(CONSOLE_REPORT_CHUNK_CHAR_LIMIT + 256);
		int chunkIndex = 1;

		for (int i = 0; i < lines.Length; ++i)
		{
			string line = lines[i];

			if (line.Length + 1 > CONSOLE_REPORT_CHUNK_CHAR_LIMIT)
			{
				flushConsoleReportChunk(chunk, ref chunkIndex);

				int lineOffset = 0;
				while (lineOffset < line.Length)
				{
					int partLength = Math.Min(
						CONSOLE_REPORT_CHUNK_CHAR_LIMIT,
						line.Length - lineOffset);

					Debug.Log(
						$"[DictionaryBenchmark report chunk {chunkIndex++}]\n" +
						line.Substring(lineOffset, partLength));
					lineOffset += partLength;
				}
				continue;
			}

			if (chunk.Length > 0 &&
				chunk.Length + line.Length + 1 > CONSOLE_REPORT_CHUNK_CHAR_LIMIT)
			{
				flushConsoleReportChunk(chunk, ref chunkIndex);
			}

			chunk.AppendLine(line);
		}

		flushConsoleReportChunk(chunk, ref chunkIndex);
		Debug.Log($"[DictionaryBenchmark] COMPLETE | chunks={chunkIndex - 1}");
	}

	private static void flushConsoleReportChunk(StringBuilder chunk, ref int chunkIndex)
	{
		if (chunk == null || chunk.Length == 0)
		{
			return;
		}

		Debug.Log($"[DictionaryBenchmark report chunk {chunkIndex++}]\n{chunk}");
		chunk.Length = 0;
	}

	private void appendHeader()
	{
		mReport.AppendLine("============================================================");
		mReport.AppendLine($"FastDictionary {ImplementationVersion} vs System.Dictionary Benchmark");
		mReport.AppendLine("============================================================");
		mReport.AppendLine($"Benchmark Revision : {BENCHMARK_REVISION}");
		mReport.AppendLine($"Implementation     : {ImplementationProfile}");
		mReport.AppendLine($"Benchmark Profile  : {(mFullBenchmark ? "FULL" : "QUICK")}");
		mReport.AppendLine($"Repeat target ops  : {getRepeatTargetOperations():N0}");
		mReport.AppendLine($"Unity              : {Application.unityVersion}");
		mReport.AppendLine($"Platform           : {Application.platform}");
		mReport.AppendLine($"Execution Mode     : {getExecutionModeName()}");
		mReport.AppendLine($"Scripting Backend  : {getScriptingBackendName()}");
		mReport.AppendLine($"Runtime            : {SystemInfo.operatingSystem}");
		mReport.AppendLine($"CPU                : {SystemInfo.processorType}");
		mReport.AppendLine($"CPU Count          : {SystemInfo.processorCount}");
		mReport.AppendLine($"Memory             : {SystemInfo.systemMemorySize} MB");
		mReport.AppendLine($"ElementCount       : {mElementCount:N0}");
		mReport.AppendLine($"SampleCount        : {mSampleCount}");
		mReport.AppendLine($"IterationLoops     : {mIterationLoops}");
		mReport.AppendLine($"CollisionCount     : {mCollisionCount:N0}");
		mReport.AppendLine($"StopwatchFreq      : {Stopwatch.Frequency:N0}");
		mReport.AppendLine($"Incremental GC     : {UnityEngine.Scripting.GarbageCollector.isIncremental}");
		mReport.AppendLine(
			$"Alloc counter      : {(mAllocatedBytesCounterReliable ? "GC.GetAllocatedBytesForCurrentThread (verified)" : "UNRELIABLE on this runtime; Alloc columns reported N/A")}");
		mReport.AppendLine();
		mReport.AppendLine("Timing values are medians. Allocation bytes are only shown when");
		mReport.AppendLine("GC.GetAllocatedBytesForCurrentThread passes a runtime self-test.");
		mReport.AppendLine();
	}

	private static string getExecutionModeName()
	{
		if (Application.isEditor)
		{
			return "Editor";
		}

		return Debug.isDebugBuild ? "Development Player" : "Release Player";
	}

	private static string getScriptingBackendName()
	{
#if ENABLE_IL2CPP
		return "IL2CPP";
#else
		return "Mono/Managed";
#endif
	}

	#region Correctness

	private void runCorrectnessTests()
	{
		mReport.AppendLine("============================================================");
		mReport.AppendLine("[1] Correctness");
		mReport.AppendLine("============================================================");

		runCheck("Fast.Basic Add/Get/Set", () =>
		{
			FastDictionary<int, int> dic = new FastDictionary<int, int>();
			dic.Add(1, 10);
			dic.Add(2, 20);

			require(dic.Count == 2, "Count != 2");
			require(dic[1] == 10, "key 1 mismatch");
			require(dic[2] == 20, "key 2 mismatch");

			dic[1] = 99;
			require(dic[1] == 99, "existing value update failed");
			require(dic.Count == 2, "updating existing key changed Count");
		});

		runCheck("Fast.Indexer inserts missing key", () =>
		{
			FastDictionary<int, int> dic = new FastDictionary<int, int>();
			dic[5] = 50;
			require(dic.Count == 1, "Count != 1");
			require(dic[5] == 50, "indexer insertion failed");
		});

		runCheck("Fast.ContainsKey/TryGetValue", () =>
		{
			FastDictionary<int, int> dic = new FastDictionary<int, int>();
			dic.Add(7, 70);

			require(dic.ContainsKey(7), "ContainsKey existing failed");
			require(!dic.ContainsKey(8), "ContainsKey missing failed");

			require(dic.TryGetValue(7, out int value), "TryGetValue existing returned false");
			require(value == 70, "TryGetValue value mismatch");
			require(!dic.TryGetValue(8, out _), "TryGetValue missing returned true");
		});

		runCheck("Fast.ContainsValue", () =>
		{
			FastDictionary<int, int> dic = new FastDictionary<int, int>();
			dic.Add(1, 10);
			dic.Add(2, 20);
			dic.Add(3, 30);

			require(dic.ContainsValue(10), "ContainsValue first value failed");
			require(dic.ContainsValue(30), "ContainsValue tail value failed");
			require(!dic.ContainsValue(40), "ContainsValue missing returned true");

			dic.Remove(2);
			require(!dic.ContainsValue(20), "ContainsValue matched a removed slot");

			FastDictionary<int, string> refs = new FastDictionary<int, string>();
			refs.Add(1, null);
			refs.Add(2, "value");
			require(refs.ContainsValue(null), "ContainsValue null reference failed");
			require(refs.ContainsValue("value"), "ContainsValue reference failed");
			refs.Remove(1);
			require(!refs.ContainsValue(null), "ContainsValue null matched removed slot");
		});

		runCheck("Fast.TryAdd", () =>
		{
			FastDictionary<int, int> dic = new FastDictionary<int, int>();
			require(dic.TryAdd(10, 100), "TryAdd missing key returned false");
			require(!dic.TryAdd(10, 200), "TryAdd existing key returned true");
			require(dic[10] == 100, "TryAdd existing key changed value");
		});

		runCheck("Fast.Remove", () =>
		{
			FastDictionary<int, int> dic = new FastDictionary<int, int>();
			for (int i = 0; i < 100; ++i)
			{
				dic.Add(i, i * 10);
			}

			for (int i = 0; i < 100; i += 2)
			{
				require(dic.Remove(i), $"Remove({i}) failed");
			}

			require(dic.Count == 50, "Count after Remove mismatch");

			for (int i = 0; i < 100; ++i)
			{
				if ((i & 1) == 0)
				{
					require(!dic.ContainsKey(i), $"removed key {i} still exists");
				}
				else
				{
					require(dic[i] == i * 10, $"remaining key {i} corrupted");
				}
			}
		});

		
		runCheck("Fast.Remove(out value)", () =>
		{
			FastDictionary<int, int> dic = new FastDictionary<int, int>();
			dic.Add(10, 100);
			dic.Add(20, 200);

			require(dic.Remove(10, out int removedValue), "Remove(out) existing returned false");
			require(removedValue == 100, "Remove(out) existing value mismatch");
			require(!dic.ContainsKey(10), "Remove(out) existing key survived");
			require(dic.Count == 1, "Remove(out) Count mismatch");

			require(!dic.Remove(999, out int missingValue), "Remove(out) missing returned true");
			require(missingValue == default, "Remove(out) missing did not return default");

			FastDictionary<int, int>.KeyEnumerator enumerator = dic.Keys.GetEnumerator();
			require(enumerator.MoveNext(), "Remove(out) enumerator setup failed");
			require(dic.Remove(20, out removedValue) && removedValue == 200, "Remove(out) second remove failed");

			bool threw = false;
			try
			{
				enumerator.MoveNext();
			}
			catch (InvalidOperationException)
			{
				threw = true;
			}
			require(threw, "Remove(out) did not invalidate enumerator");
		});

		runCheck("Fast.Free-list reuse after Remove", () =>
		{
			FastDictionary<int, int> dic = new FastDictionary<int, int>(128);

			for (int i = 0; i < 100; ++i)
			{
				dic.Add(i, i);
			}
			for (int i = 0; i < 100; i += 2)
			{
				dic.Remove(i);
			}
			for (int i = 100; i < 150; ++i)
			{
				dic.Add(i, i * 2);
			}

			require(dic.Count == 100, "Count after free-list reuse mismatch");

			for (int i = 1; i < 100; i += 2)
			{
				require(dic[i] == i, $"old key {i} corrupted");
			}
			for (int i = 100; i < 150; ++i)
			{
				require(dic[i] == i * 2, $"new key {i} corrupted");
			}
		});

		runCheck("Fast.Clear", () =>
		{
			FastDictionary<int, int> dic = new FastDictionary<int, int>();
			for (int i = 0; i < 64; ++i)
			{
				dic.Add(i, i);
			}

			dic.Clear();

			require(dic.Count == 0, "Count after Clear != 0");
			for (int i = 0; i < 64; ++i)
			{
				require(!dic.ContainsKey(i), $"key {i} survived Clear");
			}

			// Verify dictionary is reusable after Clear.
			dic.Add(1000, 2000);
			require(dic.Count == 1 && dic[1000] == 2000, "reuse after Clear failed");
		});

		runCheck("Fast.Duplicate Add throws", () =>
		{
			FastDictionary<int, int> dic = new FastDictionary<int, int>();
			dic.Add(1, 1);

			bool threw = false;
			try
			{
				dic.Add(1, 2);
			}
			catch (ArgumentException)
			{
				threw = true;
			}

			require(threw, "duplicate Add did not throw");
			require(dic[1] == 1, "duplicate Add changed existing value");
		});

		runCheck("Fast.Pair enumeration", () =>
		{
			FastDictionary<int, int> dic = new FastDictionary<int, int>();
			long expected = 0;
			for (int i = 0; i < 1000; ++i)
			{
				dic.Add(i, i * 3);
				expected += i + i * 3L;
			}

			long actual = 0;
			int count = 0;
			foreach (KeyValuePair<int, int> pair in dic)
			{
				actual += pair.Key + pair.Value;
				++count;
			}

			require(count == 1000, "pair enumeration count mismatch");
			require(actual == expected, "pair enumeration data mismatch");
		});

		runCheck("Fast.Keys enumeration", () =>
		{
			FastDictionary<int, int> dic = new FastDictionary<int, int>();
			long expected = 0;
			for (int i = 0; i < 1000; ++i)
			{
				dic.Add(i, i * 2);
				expected += i;
			}

			long actual = 0;
			int count = 0;
			foreach (int key in dic.Keys)
			{
				actual += key;
				++count;
			}

			require(count == 1000, "Keys count mismatch");
			require(actual == expected, "Keys data mismatch");
		});

		runCheck("Fast.Values enumeration", () =>
		{
			FastDictionary<int, int> dic = new FastDictionary<int, int>();
			long expected = 0;
			for (int i = 0; i < 1000; ++i)
			{
				int value = i * 5;
				dic.Add(i, value);
				expected += value;
			}

			long actual = 0;
			int count = 0;
			foreach (int value in dic.Values)
			{
				actual += value;
				++count;
			}

			require(count == 1000, "Values count mismatch");
			require(actual == expected, "Values data mismatch");
		});

		runCheck("Fast.Constant-hash correctness", () =>
		{
			FastDictionary<int, int> dic =
				new FastDictionary<int, int>(256, new ConstantHashIntComparer());

			for (int i = 0; i < 256; ++i)
			{
				dic.Add(i, i * 11);
			}

			for (int i = 0; i < 256; ++i)
			{
				require(dic[i] == i * 11, $"collision lookup failed at {i}");
			}

			for (int i = 0; i < 256; i += 3)
			{
				dic.Remove(i);
			}

			for (int i = 0; i < 256; ++i)
			{
				if (i % 3 == 0)
				{
					require(!dic.ContainsKey(i), $"collision remove failed at {i}");
				}
				else
				{
					require(dic[i] == i * 11, $"collision chain corrupted at {i}");
				}
			}
		});

		runCheck("Fast.Custom comparer semantics", () =>
		{
			LowByteIntComparer comparer = new LowByteIntComparer();
			FastDictionary<int, int> dic = new FastDictionary<int, int>(16, comparer);

			dic.Add(1, 10);
			require(ReferenceEquals(dic.Comparer, comparer), "Comparer property did not return the supplied comparer");
			require(dic.ContainsKey(257), "custom comparer ContainsKey semantics failed");
			require(dic.TryGetValue(513, out int value) && value == 10, "custom comparer TryGetValue semantics failed");

			// Same low byte must be treated as the existing key. This is also a
			// non-structural value update, matching normal indexer-set semantics.
			dic[769] = 20;
			require(dic.Count == 1 && dic[1] == 20, "custom comparer indexer update inserted a duplicate key");

			bool duplicateThrew = false;
			try
			{
				dic.Add(1025, 30);
			}
			catch (ArgumentException)
			{
				duplicateThrew = true;
			}
			require(duplicateThrew, "custom comparer duplicate Add did not throw");

			require(dic.Remove(1281), "custom comparer Remove failed");
			require(dic.Count == 0, "custom comparer Remove left an active entry");

			dic.Add(2, 40);
			require(dic.Remove(258, out int removedValue) && removedValue == 40,
				"custom comparer Remove(out) semantics failed");
			require(dic.Count == 0, "custom comparer Remove(out) left an active entry");
		});

		runCheck("Fast.Differential random operations vs System.Dictionary", () =>
		{
			const int keyRange = 2048;
			const int operationCount = 50000;

			Dictionary<int, int> system = new Dictionary<int, int>();
			FastDictionary<int, int> fast = new FastDictionary<int, int>();

			uint state = 0xC001D00Du;

			for (int op = 0; op < operationCount; ++op)
			{
				state = xorshift(state);
				int key = (int)(state % keyRange);
				int kind = (int)((state >> 16) % 7);

				switch (kind)
				{
					case 0:
					case 1:
					{
						int value = unchecked((int)state);
						system[key] = value;
						fast[key] = value;
						break;
					}
					case 2:
					{
						bool a = system.Remove(key);
						bool b = fast.Remove(key);
						require(a == b, $"Remove result mismatch at op {op}");
						break;
					}
					case 3:
					{
						bool a = system.ContainsKey(key);
						bool b = fast.ContainsKey(key);
						require(a == b, $"ContainsKey mismatch at op {op}");
						break;
					}
					case 4:
					{
						bool a = system.TryGetValue(key, out int av);
						bool b = fast.TryGetValue(key, out int bv);
						require(a == b, $"TryGetValue result mismatch at op {op}");
						if (a)
						{
							require(av == bv, $"TryGetValue value mismatch at op {op}");
						}
						break;
					}
					case 5:
					{
						if (!system.ContainsKey(key))
						{
							int value = op ^ key;
							system.Add(key, value);
							fast.Add(key, value);
						}
						break;
					}
					case 6:
					{
						if ((op & 1023) == 0)
						{
							system.Clear();
							fast.Clear();
						}
						break;
					}
				}

				require(system.Count == fast.Count, $"Count mismatch at op {op}");
			}

			foreach (KeyValuePair<int, int> pair in system)
			{
				require(fast.TryGetValue(pair.Key, out int value), $"final missing key {pair.Key}");
				require(value == pair.Value, $"final value mismatch for key {pair.Key}");
			}
		});


		runCheck("Fast.EnsureCapacity preserves data", () =>
		{
			FastDictionary<int, int> dic = new FastDictionary<int, int>(8);
			for (int i = 0; i < 8; ++i)
			{
				dic.Add(i, i * 7);
			}

			int capacity = dic.EnsureCapacity(1024);
			require(capacity >= 1024, "EnsureCapacity returned insufficient capacity");
			require(dic.Count == 8, "EnsureCapacity changed Count");
			for (int i = 0; i < 8; ++i)
			{
				require(dic[i] == i * 7, $"EnsureCapacity corrupted key {i}");
			}
		});

		runCheck("Fast.Keys/Values CopyTo", () =>
		{
			FastDictionary<int, int> dic = new FastDictionary<int, int>(64);
			long expectedKeys = 0;
			long expectedValues = 0;
			for (int i = 0; i < 64; ++i)
			{
				dic.Add(i, i * 3);
				expectedKeys += i;
				expectedValues += i * 3L;
			}

			int[] keys = new int[64];
			int[] values = new int[64];
			dic.Keys.CopyTo(keys, 0);
			dic.Values.CopyTo(values, 0);

			long actualKeys = 0;
			long actualValues = 0;
			for (int i = 0; i < 64; ++i)
			{
				actualKeys += keys[i];
				actualValues += values[i];
			}

			require(actualKeys == expectedKeys, "Keys.CopyTo data mismatch");
			require(actualValues == expectedValues, "Values.CopyTo data mismatch");
		});

		runCheck("Fast.GetValueOrDefault", () =>
		{
			FastDictionary<int, int> dic = new FastDictionary<int, int>();
			dic.Add(10, 123);
			require(dic.GetValueOrDefault(10) == 123, "existing GetValueOrDefault mismatch");
			require(dic.GetValueOrDefault(11) == 0, "missing GetValueOrDefault mismatch");
		});

		if (mTestStringKeys)
		{
			runCheck("Fast.String keys", () =>
			{
				int stringCount = Mathf.Min(1000, mElementCount);
				FastDictionary<string, int> dic = new FastDictionary<string, int>(stringCount);
				for (int i = 0; i < stringCount; ++i)
				{
					dic.Add(mStringKeys[i], i);
				}
				for (int i = 0; i < stringCount; ++i)
				{
					require(dic[mStringKeys[i]] == i, $"string key mismatch at {i}");
				}
			});

			runCheck("Fast.Null key throws", () =>
			{
				FastDictionary<string, int> dic = new FastDictionary<string, int>();
				bool threw = false;
				try
				{
					dic.Add(null, 1);
				}
				catch (ArgumentNullException)
				{
					threw = true;
				}
				require(threw, "null key Add did not throw");
			});
		}

		mReport.AppendLine();
	}

	private void runVersionSemanticTests()
	{
		mReport.AppendLine("============================================================");
		mReport.AppendLine("[2] Enumeration/version semantics");
		mReport.AppendLine("============================================================");

		runCheck("Fast.Update existing values during Keys foreach", () =>
		{
			FastDictionary<int, int> dic = new FastDictionary<int, int>();
			for (int i = 0; i < 128; ++i)
			{
				dic.Add(i, i + 1);
			}

			foreach (int key in dic.Keys)
			{
				dic[key] = 0;
			}

			foreach (int value in dic.Values)
			{
				require(value == 0, "value was not updated to zero");
			}
		});

		runCheck("Fast.Update existing values during pair foreach", () =>
		{
			FastDictionary<int, int> dic = new FastDictionary<int, int>();
			for (int i = 0; i < 128; ++i)
			{
				dic.Add(i, i);
			}

			foreach (KeyValuePair<int, int> pair in dic)
			{
				dic[pair.Key] = pair.Value + 1000;
			}

			for (int i = 0; i < 128; ++i)
			{
				require(dic[i] == i + 1000, $"value update failed at {i}");
			}
		});

		runCheck("Fast.Update existing values during Values foreach", () =>
		{
			FastDictionary<int, int> dic = new FastDictionary<int, int>();
			for (int i = 0; i < 128; ++i)
			{
				dic.Add(i, i);
			}

			int keyToUpdate = 0;
			foreach (int value in dic.Values)
			{
				sLongSink += value;
				dic[keyToUpdate++] = value + 1;
			}

			require(dic.Count == 128, "Count changed while updating values");
		});

		runCheck("Fast.Add invalidates Keys enumerator", () =>
		{
			FastDictionary<int, int> dic = new FastDictionary<int, int>();
			for (int i = 0; i < 16; ++i)
			{
				dic.Add(i, i);
			}

			bool threw = false;
			try
			{
				foreach (int key in dic.Keys)
				{
					sLongSink += key;
					dic.Add(1000, 1000);
				}
			}
			catch (InvalidOperationException)
			{
				threw = true;
			}

			require(threw, "structural Add did not invalidate enumerator");
		});

		runCheck("Fast.Remove invalidates Keys enumerator", () =>
		{
			FastDictionary<int, int> dic = new FastDictionary<int, int>();
			for (int i = 0; i < 16; ++i)
			{
				dic.Add(i, i);
			}

			bool threw = false;
			try
			{
				foreach (int key in dic.Keys)
				{
					dic.Remove(key);
				}
			}
			catch (InvalidOperationException)
			{
				threw = true;
			}

			require(threw, "structural Remove did not invalidate enumerator");
		});

		runCheck("Fast.Clear invalidates Keys enumerator", () =>
		{
			FastDictionary<int, int> dic = new FastDictionary<int, int>();
			for (int i = 0; i < 16; ++i)
			{
				dic.Add(i, i);
			}

			bool threw = false;
			try
			{
				foreach (int key in dic.Keys)
				{
					sLongSink += key;
					dic.Clear();
				}
			}
			catch (InvalidOperationException)
			{
				threw = true;
			}

			require(threw, "Clear did not invalidate enumerator");
		});

		// This is an observation, not an assertion, because different .NET
		// runtime versions intentionally have different Dictionary semantics.
		Dictionary<int, int> systemDic = new Dictionary<int, int>();
		for (int i = 0; i < 128; ++i)
		{
			systemDic.Add(i, i);
		}

		bool systemUpdateThrew = false;
		try
		{
			foreach (int key in systemDic.Keys)
			{
				systemDic[key] = 0;
			}
		}
		catch (InvalidOperationException)
		{
			systemUpdateThrew = true;
		}

		mReport.AppendLine(
			$"[OBS ] System.Dictionary update-value during Keys foreach: " +
			(systemUpdateThrew ? "THREW InvalidOperationException" : "ALLOWED"));

		mReport.AppendLine();
	}

	private void runCheck(string name, Action test)
	{
		try
		{
			test();
			mReport.AppendLine($"[PASS] {name}");
		}
		catch (Exception e)
		{
			mReport.AppendLine($"[FAIL] {name}");
			mReport.AppendLine($"       {e.GetType().Name}: {e.Message}");
		}
	}

	private static void require(bool condition, string message)
	{
		if (!condition)
		{
			throw new Exception(message);
		}
	}

	#endregion

	#region Main performance

	private void runIntegerPerformanceTests()
	{
		mReport.AppendLine("============================================================");
		mReport.AppendLine("[3] int -> int API performance");
		mReport.AppendLine("============================================================");
		appendBenchColumns();

		Dictionary<int, int> system = null;
		FastDictionary<int, int> fast = null;

		measureAndAppend(
			"Add/pre-sized",
			"System",
			mElementCount,
			() =>
			{
				system = new Dictionary<int, int>(mElementCount);
			},
			() =>
			{
				for (int i = 0; i < mElementCount; ++i)
				{
					system.Add(mKeys[i], i);
				}
				sLongSink += system.Count;
			});

		measureAndAppend(
			"Add/pre-sized",
			"Fast",
			mElementCount,
			() =>
			{
				fast = new FastDictionary<int, int>(mElementCount);
			},
			() =>
			{
				for (int i = 0; i < mElementCount; ++i)
				{
					fast.Add(mKeys[i], i);
				}
				sLongSink += fast.Count;
			});

		measureAndAppend(
			"Indexer read",
			"System",
			mElementCount,
			() =>
			{
				system = createSystemIntDictionary(mElementCount);
			},
			() =>
			{
				long sum = 0;
				for (int i = 0; i < mElementCount; ++i)
				{
					sum += system[mKeys[i]];
				}
				sLongSink = sum;
			});

		measureAndAppend(
			"Indexer read",
			"Fast",
			mElementCount,
			() =>
			{
				fast = createFastIntDictionary(mElementCount);
			},
			() =>
			{
				long sum = 0;
				for (int i = 0; i < mElementCount; ++i)
				{
					sum += fast[mKeys[i]];
				}
				sLongSink = sum;
			});

		measureAndAppend(
			"TryGetValue/hit",
			"System",
			mElementCount,
			() =>
			{
				system = createSystemIntDictionary(mElementCount);
			},
			() =>
			{
				long sum = 0;
				for (int i = 0; i < mElementCount; ++i)
				{
					if (system.TryGetValue(mKeys[i], out int value))
					{
						sum += value;
					}
				}
				sLongSink = sum;
			});

		measureAndAppend(
			"TryGetValue/hit",
			"Fast",
			mElementCount,
			() =>
			{
				fast = createFastIntDictionary(mElementCount);
			},
			() =>
			{
				long sum = 0;
				for (int i = 0; i < mElementCount; ++i)
				{
					if (fast.TryGetValue(mKeys[i], out int value))
					{
						sum += value;
					}
				}
				sLongSink = sum;
			});

		measureAndAppend(
			"TryGetValue/miss",
			"System",
			mElementCount,
			() =>
			{
				system = createSystemIntDictionary(mElementCount);
			},
			() =>
			{
				int hit = 0;
				for (int i = 0; i < mElementCount; ++i)
				{
					if (system.TryGetValue(mMissingKeys[i], out _))
					{
						++hit;
					}
				}
				sLongSink = hit;
			});

		measureAndAppend(
			"TryGetValue/miss",
			"Fast",
			mElementCount,
			() =>
			{
				fast = createFastIntDictionary(mElementCount);
			},
			() =>
			{
				int hit = 0;
				for (int i = 0; i < mElementCount; ++i)
				{
					if (fast.TryGetValue(mMissingKeys[i], out _))
					{
						++hit;
					}
				}
				sLongSink = hit;
			});


		measureAndAppend(
			"GetValueOrDefault/hit",
			"Fast",
			mElementCount,
			() =>
			{
				fast = createFastIntDictionary(mElementCount);
			},
			() =>
			{
				long sum = 0;
				for (int i = 0; i < mElementCount; ++i)
				{
					sum += fast.GetValueOrDefault(mKeys[i]);
				}
				sLongSink = sum;
			});

		measureAndAppend(
			"GetValueOrDefault/miss",
			"Fast",
			mElementCount,
			() =>
			{
				fast = createFastIntDictionary(mElementCount);
			},
			() =>
			{
				long sum = 0;
				for (int i = 0; i < mElementCount; ++i)
				{
					sum += fast.GetValueOrDefault(mMissingKeys[i]);
				}
				sLongSink = sum;
			});

		measureAndAppend(
			"ContainsKey/hit",
			"System",
			mElementCount,
			() =>
			{
				system = createSystemIntDictionary(mElementCount);
			},
			() =>
			{
				int hit = 0;
				for (int i = 0; i < mElementCount; ++i)
				{
					if (system.ContainsKey(mKeys[i]))
					{
						++hit;
					}
				}
				sLongSink = hit;
			});

		measureAndAppend(
			"ContainsKey/hit",
			"Fast",
			mElementCount,
			() =>
			{
				fast = createFastIntDictionary(mElementCount);
			},
			() =>
			{
				int hit = 0;
				for (int i = 0; i < mElementCount; ++i)
				{
					if (fast.ContainsKey(mKeys[i]))
					{
						++hit;
					}
				}
				sLongSink = hit;
			});

		measureAndAppend(
			"ContainsKey/miss",
			"System",
			mElementCount,
			() =>
			{
				system = createSystemIntDictionary(mElementCount);
			},
			() =>
			{
				int hit = 0;
				for (int i = 0; i < mElementCount; ++i)
				{
					if (system.ContainsKey(mMissingKeys[i]))
					{
						++hit;
					}
				}
				sLongSink = hit;
			});

		measureAndAppend(
			"ContainsKey/miss",
			"Fast",
			mElementCount,
			() =>
			{
				fast = createFastIntDictionary(mElementCount);
			},
			() =>
			{
				int hit = 0;
				for (int i = 0; i < mElementCount; ++i)
				{
					if (fast.ContainsKey(mMissingKeys[i]))
					{
						++hit;
					}
				}
				sLongSink = hit;
			});

		int containsValueLoops = Math.Max(1, getRepeatTargetOperations() / mElementCount);
		long containsValueScanOps = (long)mElementCount * containsValueLoops;

		measureAndAppend(
			"ContainsValue/tail",
			"System",
			containsValueScanOps,
			() => system = createSystemIntDictionary(mElementCount),
			() =>
			{
				int hits = 0;
				for (int loop = 0; loop < containsValueLoops; ++loop)
				{
					if (system.ContainsValue(mElementCount - 1)) ++hits;
				}
				sLongSink = hits;
			});

		measureAndAppend(
			"ContainsValue/tail",
			"Fast",
			containsValueScanOps,
			() => fast = createFastIntDictionary(mElementCount),
			() =>
			{
				int hits = 0;
				for (int loop = 0; loop < containsValueLoops; ++loop)
				{
					if (fast.ContainsValue(mElementCount - 1)) ++hits;
				}
				sLongSink = hits;
			});

		measureAndAppend(
			"ContainsValue/miss",
			"System",
			containsValueScanOps,
			() => system = createSystemIntDictionary(mElementCount),
			() =>
			{
				int hits = 0;
				for (int loop = 0; loop < containsValueLoops; ++loop)
				{
					if (system.ContainsValue(-1)) ++hits;
				}
				sLongSink = hits;
			});

		measureAndAppend(
			"ContainsValue/miss",
			"Fast",
			containsValueScanOps,
			() => fast = createFastIntDictionary(mElementCount),
			() =>
			{
				int hits = 0;
				for (int loop = 0; loop < containsValueLoops; ++loop)
				{
					if (fast.ContainsValue(-1)) ++hits;
				}
				sLongSink = hits;
			});

		measureAndAppend(
			"Set existing",
			"System",
			mElementCount,
			() =>
			{
				system = createSystemIntDictionary(mElementCount);
			},
			() =>
			{
				for (int i = 0; i < mElementCount; ++i)
				{
					system[mKeys[i]] = i + 1;
				}
				sLongSink += system.Count;
			});

		measureAndAppend(
			"Set existing",
			"Fast",
			mElementCount,
			() =>
			{
				fast = createFastIntDictionary(mElementCount);
			},
			() =>
			{
				for (int i = 0; i < mElementCount; ++i)
				{
					fast[mKeys[i]] = i + 1;
				}
				sLongSink += fast.Count;
			});

		measureAndAppend(
			"Indexer insert missing",
			"System",
			mElementCount,
			() =>
			{
				system = new Dictionary<int, int>(mElementCount);
			},
			() =>
			{
				for (int i = 0; i < mElementCount; ++i)
				{
					system[mKeys[i]] = i;
				}
				sLongSink += system.Count;
			});

		measureAndAppend(
			"Indexer insert missing",
			"Fast",
			mElementCount,
			() =>
			{
				fast = new FastDictionary<int, int>(mElementCount);
			},
			() =>
			{
				for (int i = 0; i < mElementCount; ++i)
				{
					fast[mKeys[i]] = i;
				}
				sLongSink += fast.Count;
			});

		measureAndAppend(
			"Contains+Add/missing",
			"System",
			mElementCount,
			() =>
			{
				system = new Dictionary<int, int>(mElementCount);
			},
			() =>
			{
				int added = 0;
				for (int i = 0; i < mElementCount; ++i)
				{
					if (systemTryAddCompat(system, mKeys[i], i))
					{
						++added;
					}
				}
				sLongSink = added;
			});

		measureAndAppend(
			"TryAdd/missing",
			"Fast",
			mElementCount,
			() =>
			{
				fast = new FastDictionary<int, int>(mElementCount);
			},
			() =>
			{
				int added = 0;
				for (int i = 0; i < mElementCount; ++i)
				{
					if (fast.TryAdd(mKeys[i], i))
					{
						++added;
					}
				}
				sLongSink = added;
			});

		measureAndAppend(
			"Contains+Add/existing",
			"System",
			mElementCount,
			() =>
			{
				system = createSystemIntDictionary(mElementCount);
			},
			() =>
			{
				int added = 0;
				for (int i = 0; i < mElementCount; ++i)
				{
					if (systemTryAddCompat(system, mKeys[i], i))
					{
						++added;
					}
				}
				sLongSink = added;
			});

		measureAndAppend(
			"TryAdd/existing",
			"Fast",
			mElementCount,
			() =>
			{
				fast = createFastIntDictionary(mElementCount);
			},
			() =>
			{
				int added = 0;
				for (int i = 0; i < mElementCount; ++i)
				{
					if (fast.TryAdd(mKeys[i], i))
					{
						++added;
					}
				}
				sLongSink = added;
			});

		mReport.AppendLine("[INFO] Unity's legacy System.Dictionary has no TryAdd API; System rows use ContainsKey + Add compatibility semantics.");

		measureAndAppend(
			"Remove/hit",
			"System",
			mElementCount,
			() =>
			{
				system = createSystemIntDictionary(mElementCount);
			},
			() =>
			{
				int removed = 0;
				for (int i = 0; i < mElementCount; ++i)
				{
					if (system.Remove(mKeys[i]))
					{
						++removed;
					}
				}
				sLongSink = removed;
			});

		measureAndAppend(
			"Remove/hit",
			"Fast",
			mElementCount,
			() =>
			{
				fast = createFastIntDictionary(mElementCount);
			},
			() =>
			{
				int removed = 0;
				for (int i = 0; i < mElementCount; ++i)
				{
					if (fast.Remove(mKeys[i]))
					{
						++removed;
					}
				}
				sLongSink = removed;
			});

		measureAndAppend(
			"Remove/miss",
			"System",
			mElementCount,
			() =>
			{
				system = createSystemIntDictionary(mElementCount);
			},
			() =>
			{
				int removed = 0;
				for (int i = 0; i < mElementCount; ++i)
				{
					if (system.Remove(mMissingKeys[i]))
					{
						++removed;
					}
				}
				sLongSink = removed;
			});

		measureAndAppend(
			"Remove/miss",
			"Fast",
			mElementCount,
			() =>
			{
				fast = createFastIntDictionary(mElementCount);
			},
			() =>
			{
				int removed = 0;
				for (int i = 0; i < mElementCount; ++i)
				{
					if (fast.Remove(mMissingKeys[i]))
					{
						++removed;
					}
				}
				sLongSink = removed;
			});


		measureAndAppend(
			"Remove(out)/hit semantic",
			"System",
			mElementCount,
			() => system = createSystemIntDictionary(mElementCount),
			() =>
			{
				long sum = 0;
				int removed = 0;
				for (int i = 0; i < mElementCount; ++i)
				{
					if (systemRemoveWithValueCompat(system, mKeys[i], out int value))
					{
						sum += value;
						++removed;
					}
				}
				sLongSink = sum + removed;
			});

		measureAndAppend(
			"Remove(out)/hit semantic",
			"Fast",
			mElementCount,
			() => fast = createFastIntDictionary(mElementCount),
			() =>
			{
				long sum = 0;
				int removed = 0;
				for (int i = 0; i < mElementCount; ++i)
				{
					if (fast.Remove(mKeys[i], out int value))
					{
						sum += value;
						++removed;
					}
				}
				sLongSink = sum + removed;
			});

		measureAndAppend(
			"Remove(out)/miss semantic",
			"System",
			mElementCount,
			() => system = createSystemIntDictionary(mElementCount),
			() =>
			{
				long sum = 0;
				int removed = 0;
				for (int i = 0; i < mElementCount; ++i)
				{
					if (systemRemoveWithValueCompat(system, mMissingKeys[i], out int value))
					{
						sum += value;
						++removed;
					}
				}
				sLongSink = sum + removed;
			});

		measureAndAppend(
			"Remove(out)/miss semantic",
			"Fast",
			mElementCount,
			() => fast = createFastIntDictionary(mElementCount),
			() =>
			{
				long sum = 0;
				int removed = 0;
				for (int i = 0; i < mElementCount; ++i)
				{
					if (fast.Remove(mMissingKeys[i], out int value))
					{
						sum += value;
						++removed;
					}
				}
				sLongSink = sum + removed;
			});

		mReport.AppendLine("[INFO] Unity's legacy System.Dictionary has no Remove(key, out value); System rows use TryGetValue + Remove compatibility semantics.");

		measureAndAppend(
			"Mixed read/update",
			"System",
			mElementCount,
			() =>
			{
				system = createSystemIntDictionary(mElementCount);
			},
			() =>
			{
				long sum = 0;
				for (int i = 0; i < mElementCount; ++i)
				{
					int key = mKeys[i];

					if ((i & 3) == 0)
					{
						system[key] = i;
					}
					else if (system.TryGetValue(key, out int value))
					{
						sum += value;
					}
				}
				sLongSink = sum;
			});

		measureAndAppend(
			"Mixed read/update",
			"Fast",
			mElementCount,
			() =>
			{
				fast = createFastIntDictionary(mElementCount);
			},
			() =>
			{
				long sum = 0;
				for (int i = 0; i < mElementCount; ++i)
				{
					int key = mKeys[i];

					if ((i & 3) == 0)
					{
						fast[key] = i;
					}
					else if (fast.TryGetValue(key, out int value))
					{
						sum += value;
					}
				}
				sLongSink = sum;
			});

		mReport.AppendLine();
	}


	private int getRepeatTargetOperations()
	{
		return mFullBenchmark
			? FULL_REPEAT_TARGET_OPERATIONS
			: QUICK_REPEAT_TARGET_OPERATIONS;
	}

	private void runIntegerSizeSweepTests()
	{
		mReport.AppendLine("============================================================");
		mReport.AppendLine("[3B] int lookup/update size sweep");
		mReport.AppendLine("============================================================");
		mReport.AppendLine(
			"Each row targets roughly " + getRepeatTargetOperations().ToString("N0") +
			" operations so small dictionaries are not dominated by Stopwatch resolution.");
		appendBenchColumns();

		int[] requestedSizes = { 16, 128, 1024, 8192, 65536, 100000 };

		for (int sizeIndex = 0; sizeIndex < requestedSizes.Length; ++sizeIndex)
		{
			int count = Mathf.Min(requestedSizes[sizeIndex], mElementCount);
			if (count <= 0)
			{
				continue;
			}

			// Avoid printing duplicate rows when mElementCount clamps several sizes.
			if (sizeIndex > 0 &&
				count == Mathf.Min(requestedSizes[sizeIndex - 1], mElementCount))
			{
				continue;
			}

			int loops = Math.Max(1, getRepeatTargetOperations() / count);
			long operations = (long)count * loops;

			Dictionary<int, int> system = null;
			FastDictionary<int, int> fast = null;

			measureAndAppend(
				$"Lookup N={count:N0}",
				"System",
				operations,
				() =>
				{
					system = createSystemIntDictionary(count);
				},
				() =>
				{
					long sum = 0;
					for (int loop = 0; loop < loops; ++loop)
					{
						for (int i = 0; i < count; ++i)
						{
							if (system.TryGetValue(mKeys[i], out int value))
							{
								sum += value;
							}
						}
					}
					sLongSink = sum;
				});

			measureAndAppend(
				$"Lookup N={count:N0}",
				"Fast",
				operations,
				() =>
				{
					fast = createFastIntDictionary(count);
				},
				() =>
				{
					long sum = 0;
					for (int loop = 0; loop < loops; ++loop)
					{
						for (int i = 0; i < count; ++i)
						{
							if (fast.TryGetValue(mKeys[i], out int value))
							{
								sum += value;
							}
						}
					}
					sLongSink = sum;
				});

			measureAndAppend(
				$"Set N={count:N0}",
				"System",
				operations,
				() =>
				{
					system = createSystemIntDictionary(count);
				},
				() =>
				{
					for (int loop = 0; loop < loops; ++loop)
					{
						for (int i = 0; i < count; ++i)
						{
							system[mKeys[i]] = loop + i;
						}
					}
					sLongSink += system.Count;
				});

			measureAndAppend(
				$"Set N={count:N0}",
				"Fast",
				operations,
				() =>
				{
					fast = createFastIntDictionary(count);
				},
				() =>
				{
					for (int loop = 0; loop < loops; ++loop)
					{
						for (int i = 0; i < count; ++i)
						{
							fast[mKeys[i]] = loop + i;
						}
					}
					sLongSink += fast.Count;
				});
		}

		mReport.AppendLine();
	}




	private void runInsertPipelineDiagnostics()
	{
		mReport.AppendLine("============================================================");
		mReport.AppendLine("[3D] Android/IL2CPP insert-pipeline diagnostics");
		mReport.AppendLine("============================================================");
		mReport.AppendLine("These rows are diagnostics only. They do not change FastDictionary semantics.");
		mReport.AppendLine("Raw rows remove duplicate probing/free-list/version bookkeeping so we can isolate hash/bucket/layout cost.");
		appendBenchColumns();

		int count = Math.Min(mElementCount, 100000);
		int loops = Math.Max(1, getRepeatTargetOperations() / count);
		long repeatedOps = (long)count * loops;
		IEqualityComparer<int> defaultComparer = EqualityComparer<int>.Default;
		int fastBucketCapacity = getPowerOfTwoBucketCapacityForDiagnostic(count);
		int fastBucketMask = fastBucketCapacity - 1;

		Dictionary<int, int> systemProbe = new Dictionary<int, int>(count);
		int systemBucketCapacity = tryGetBackingArrayLength(
			systemProbe,
			"buckets",
			"_buckets",
			"mBuckets");

		if (systemBucketCapacity <= 0)
		{
			systemBucketCapacity = count;
		}

		measureAndAppend(
			"Hash int.GetHashCode",
			"Raw",
			repeatedOps,
			() => { },
			() =>
			{
				long sum = 0;
				for (int loop = 0; loop < loops; ++loop)
				{
					for (int i = 0; i < count; ++i)
					{
						sum += mKeys[i].GetHashCode() & 0x7FFFFFFF;
					}
				}
				sLongSink = sum;
			});

		measureAndAppend(
			"Hash default comparer",
			"Raw",
			repeatedOps,
			() => { },
			() =>
			{
				long sum = 0;
				for (int loop = 0; loop < loops; ++loop)
				{
					for (int i = 0; i < count; ++i)
					{
						sum += defaultComparer.GetHashCode(mKeys[i]) & 0x7FFFFFFF;
					}
				}
				sLongSink = sum;
			});

		measureAndAppend(
			"Bucket fold+mask",
			"Raw",
			repeatedOps,
			() => { },
			() =>
			{
				long sum = 0;
				for (int loop = 0; loop < loops; ++loop)
				{
					for (int i = 0; i < count; ++i)
					{
						int hashCode = mKeys[i] & 0x7FFFFFFF;
						sum += (hashCode ^ (int)((uint)hashCode >> 16)) & fastBucketMask;
					}
				}
				sLongSink = sum;
			});

		measureAndAppend(
			"Bucket modulo",
			"Raw",
			repeatedOps,
			() => { },
			() =>
			{
				long sum = 0;
				for (int loop = 0; loop < loops; ++loop)
				{
					for (int i = 0; i < count; ++i)
					{
						int hashCode = mKeys[i] & 0x7FFFFFFF;
						sum += hashCode % systemBucketCapacity;
					}
				}
				sLongSink = sum;
			});

		int[] rawBuckets = null;
		RawIntEntry[] rawEntries = null;

		measureAndAppend(
			"Raw insert power2",
			"Raw",
			count,
			() =>
			{
				rawBuckets = new int[fastBucketCapacity];
				rawEntries = new RawIntEntry[count];
			},
			() =>
			{
				for (int i = 0; i < count; ++i)
				{
					int key = mKeys[i];
					int hashCode = key & 0x7FFFFFFF;
					int bucket = (hashCode ^ (int)((uint)hashCode >> 16)) & fastBucketMask;
					int headPlusOne = rawBuckets[bucket];

					rawEntries[i].mHashCode = hashCode;
					rawEntries[i].mNext = headPlusOne - 1;
					rawEntries[i].mKey = key;
					rawEntries[i].mValue = i;
					rawBuckets[bucket] = i + 1;
				}

				sLongSink += rawBuckets[mKeys[0] & fastBucketMask];
			});

		measureAndAppend(
			"Raw insert modulo",
			"Raw",
			count,
			() =>
			{
				rawBuckets = new int[systemBucketCapacity];
				rawEntries = new RawIntEntry[count];
			},
			() =>
			{
				for (int i = 0; i < count; ++i)
				{
					int key = mKeys[i];
					int hashCode = key & 0x7FFFFFFF;
					int bucket = hashCode % systemBucketCapacity;
					int headPlusOne = rawBuckets[bucket];

					rawEntries[i].mHashCode = hashCode;
					rawEntries[i].mNext = headPlusOne - 1;
					rawEntries[i].mKey = key;
					rawEntries[i].mValue = i;
					rawBuckets[bucket] = i + 1;
				}

				sLongSink += rawBuckets[mKeys[0] % systemBucketCapacity];
			});

		mReport.AppendLine(
			$"[INFO] Diagnostic bucket capacities: Fast power2={fastBucketCapacity:N0}, System-like modulo={systemBucketCapacity:N0}.");
		mReport.AppendLine(
			"[INFO] If raw power2 is already slower, bucket-array size/cache locality is implicated. If raw is similar but Fast.Add stays slower, generic guards/comparer/free-list/version bookkeeping remain the likely cost.");
		mReport.AppendLine();
	}

	private static int getPowerOfTwoBucketCapacityForDiagnostic(int entryCapacity)
	{
		int value = Math.Max(4, entryCapacity);
		--value;
		value |= value >> 1;
		value |= value >> 2;
		value |= value >> 4;
		value |= value >> 8;
		value |= value >> 16;
		++value;
		return value;
	}

	private void runSparseMissDiagnostics()
	{
		mReport.AppendLine("============================================================");
		mReport.AppendLine("[3C] sparse miss-path diagnostics");
		mReport.AppendLine("============================================================");
		mReport.AppendLine(
			"Dictionaries reserve roughly 4x the inserted item count. This isolates " +
			"the fixed/empty-bucket cost of missing TryGetValue and Remove calls.");
		appendBenchColumns();

		int count = Mathf.Min(25000, mElementCount);
		if (count <= 0)
		{
			mReport.AppendLine();
			return;
		}

		int capacity = Math.Min(mElementCount, count * 4);
		if (capacity < count)
		{
			capacity = count;
		}

		int loops = Math.Max(1, getRepeatTargetOperations() / count);
		long operations = (long)count * loops;

		Dictionary<int, int> system = null;
		FastDictionary<int, int> fast = null;

		measureAndAppend(
			$"Sparse miss N={count:N0}",
			"System",
			operations,
			() =>
			{
				system = new Dictionary<int, int>(capacity);
				for (int i = 0; i < count; ++i)
				{
					system.Add(mKeys[i], i);
				}
			},
			() =>
			{
				int hits = 0;
				for (int loop = 0; loop < loops; ++loop)
				{
					for (int i = 0; i < count; ++i)
					{
						if (system.TryGetValue(mMissingKeys[i], out _))
						{
							++hits;
						}
					}
				}
				sLongSink = hits;
			});

		measureAndAppend(
			$"Sparse miss N={count:N0}",
			"Fast",
			operations,
			() =>
			{
				fast = new FastDictionary<int, int>(capacity);
				for (int i = 0; i < count; ++i)
				{
					fast.Add(mKeys[i], i);
				}
			},
			() =>
			{
				int hits = 0;
				for (int loop = 0; loop < loops; ++loop)
				{
					for (int i = 0; i < count; ++i)
					{
						if (fast.TryGetValue(mMissingKeys[i], out _))
						{
							++hits;
						}
					}
				}
				sLongSink = hits;
			});

		measureAndAppend(
			$"Sparse Remove miss",
			"System",
			operations,
			() =>
			{
				system = new Dictionary<int, int>(capacity);
				for (int i = 0; i < count; ++i)
				{
					system.Add(mKeys[i], i);
				}
			},
			() =>
			{
				int removed = 0;
				for (int loop = 0; loop < loops; ++loop)
				{
					for (int i = 0; i < count; ++i)
					{
						if (system.Remove(mMissingKeys[i]))
						{
							++removed;
						}
					}
				}
				sLongSink = removed;
			});

		measureAndAppend(
			$"Sparse Remove miss",
			"Fast",
			operations,
			() =>
			{
				fast = new FastDictionary<int, int>(capacity);
				for (int i = 0; i < count; ++i)
				{
					fast.Add(mKeys[i], i);
				}
			},
			() =>
			{
				int removed = 0;
				for (int loop = 0; loop < loops; ++loop)
				{
					for (int i = 0; i < count; ++i)
					{
						if (fast.Remove(mMissingKeys[i]))
						{
							++removed;
						}
					}
				}
				sLongSink = removed;
			});


		// Empty-bucket-only misses isolate fixed Remove/TryGetValue overhead from
		// chain traversal. Build deterministic candidates by inspecting the bucket
		// mapping used by the test key domain rather than timing candidate search.
		int emptyProbeCount = Math.Min(8192, Math.Max(128, count));
		int[] emptyBucketMissingKeys = buildFastEmptyBucketMissingKeys(fast, emptyProbeCount);
		int emptyLoops = Math.Max(1, getRepeatTargetOperations() / emptyProbeCount);
		long emptyOps = (long)emptyProbeCount * emptyLoops;

		measureAndAppend(
			"Empty-bucket TryGet miss",
			"Fast",
			emptyOps,
			() =>
			{
				fast = createSparseFastIntDictionaryForProbe(count, capacity);
				emptyBucketMissingKeys = buildFastEmptyBucketMissingKeys(fast, emptyProbeCount);
			},
			() =>
			{
				int hit = 0;
				for (int loop = 0; loop < emptyLoops; ++loop)
				{
					for (int i = 0; i < emptyProbeCount; ++i)
					{
						if (fast.TryGetValue(emptyBucketMissingKeys[i], out _))
						{
							++hit;
						}
					}
				}
				sLongSink = hit;
			});

		measureAndAppend(
			"Empty-bucket Remove miss",
			"Fast",
			emptyOps,
			() =>
			{
				fast = createSparseFastIntDictionaryForProbe(count, capacity);
				emptyBucketMissingKeys = buildFastEmptyBucketMissingKeys(fast, emptyProbeCount);
			},
			() =>
			{
				int removed = 0;
				for (int loop = 0; loop < emptyLoops; ++loop)
				{
					for (int i = 0; i < emptyProbeCount; ++i)
					{
						if (fast.Remove(emptyBucketMissingKeys[i]))
						{
							++removed;
						}
					}
				}
				sLongSink = removed;
			});

		mReport.AppendLine(
			"[INFO] If empty-bucket Remove miss is close to TryGetValue miss but the mixed sparse Remove miss is slower, " +
			"the remaining gap comes from occupied-bucket chain probing rather than fixed API overhead.");
		mReport.AppendLine();
	}

	private void runEnumerationPerformanceTests()
	{
		mReport.AppendLine("============================================================");
		mReport.AppendLine("[4] Enumeration performance / GC");
		mReport.AppendLine("============================================================");
		appendBenchColumns();

		Dictionary<int, int> system = null;
		FastDictionary<int, int> fast = null;

		long ops = (long)mElementCount * mIterationLoops;

		measureAndAppend(
			"foreach pairs",
			"System",
			ops,
			() =>
			{
				system = createSystemIntDictionary(mElementCount);
			},
			() =>
			{
				long sum = 0;
				for (int loop = 0; loop < mIterationLoops; ++loop)
				{
					foreach (KeyValuePair<int, int> pair in system)
					{
						sum += pair.Key + pair.Value;
					}
				}
				sLongSink = sum;
			});

		measureAndAppend(
			"foreach pairs",
			"Fast",
			ops,
			() =>
			{
				fast = createFastIntDictionary(mElementCount);
			},
			() =>
			{
				long sum = 0;
				for (int loop = 0; loop < mIterationLoops; ++loop)
				{
					foreach (KeyValuePair<int, int> pair in fast)
					{
						sum += pair.Key + pair.Value;
					}
				}
				sLongSink = sum;
			});

		measureAndAppend(
			"foreach Keys",
			"System",
			ops,
			() =>
			{
				system = createSystemIntDictionary(mElementCount);
				// Warm the cached KeyCollection so the iteration benchmark itself
				// does not include first-access collection allocation.
				sLongSink += system.Keys.Count;
			},
			() =>
			{
				long sum = 0;
				for (int loop = 0; loop < mIterationLoops; ++loop)
				{
					foreach (int key in system.Keys)
					{
						sum += key;
					}
				}
				sLongSink = sum;
			});

		measureAndAppend(
			"foreach Keys",
			"Fast",
			ops,
			() =>
			{
				fast = createFastIntDictionary(mElementCount);
				sLongSink += fast.Keys.Count;
			},
			() =>
			{
				long sum = 0;
				for (int loop = 0; loop < mIterationLoops; ++loop)
				{
					foreach (int key in fast.Keys)
					{
						sum += key;
					}
				}
				sLongSink = sum;
			});

		measureAndAppend(
			"foreach Values",
			"System",
			ops,
			() =>
			{
				system = createSystemIntDictionary(mElementCount);
				sLongSink += system.Values.Count;
			},
			() =>
			{
				long sum = 0;
				for (int loop = 0; loop < mIterationLoops; ++loop)
				{
					foreach (int value in system.Values)
					{
						sum += value;
					}
				}
				sLongSink = sum;
			});

		measureAndAppend(
			"foreach Values",
			"Fast",
			ops,
			() =>
			{
				fast = createFastIntDictionary(mElementCount);
				sLongSink += fast.Values.Count;
			},
			() =>
			{
				long sum = 0;
				for (int loop = 0; loop < mIterationLoops; ++loop)
				{
					foreach (int value in fast.Values)
					{
						sum += value;
					}
				}
				sLongSink = sum;
			});

		measureAndAppend(
			"Keys + set existing",
			"Fast",
			ops,
			() =>
			{
				fast = createFastIntDictionary(mElementCount);
			},
			() =>
			{
				for (int loop = 0; loop < mIterationLoops; ++loop)
				{
					foreach (int key in fast.Keys)
					{
						fast[key] = loop;
					}
				}
				sLongSink += fast.Count;
			});

		mReport.AppendLine(
			"[INFO] System 'Keys + set existing' is intentionally omitted from timing: " +
			"on the Unity/.NET implementation that invalidates version on value overwrite, " +
			"it throws instead of completing.");
		mReport.AppendLine();
	}

	private void runGrowthAndReuseTests()
	{
		mReport.AppendLine("============================================================");
		mReport.AppendLine("[5] Growth, Clear, free-list reuse");
		mReport.AppendLine("============================================================");
		appendBenchColumns();

		Dictionary<int, int> system = null;
		FastDictionary<int, int> fast = null;

		measureAndAppend(
			"Add/from zero capacity",
			"System",
			mElementCount,
			() =>
			{
				system = new Dictionary<int, int>();
			},
			() =>
			{
				for (int i = 0; i < mElementCount; ++i)
				{
					system.Add(mKeys[i], i);
				}
				sLongSink += system.Count;
			});

		measureAndAppend(
			"Add/from zero capacity",
			"Fast",
			mElementCount,
			() =>
			{
				fast = new FastDictionary<int, int>();
			},
			() =>
			{
				for (int i = 0; i < mElementCount; ++i)
				{
					fast.Add(mKeys[i], i);
				}
				sLongSink += fast.Count;
			});

		measureAndAppend(
			"Clear populated",
			"System",
			mElementCount,
			() =>
			{
				system = createSystemIntDictionary(mElementCount);
			},
			() =>
			{
				system.Clear();
				sLongSink += system.Count;
			});

		measureAndAppend(
			"Clear populated",
			"Fast",
			mElementCount,
			() =>
			{
				fast = createFastIntDictionary(mElementCount);
			},
			() =>
			{
				fast.Clear();
				sLongSink += fast.Count;
			});

		measureAndAppend(
			"Remove half + refill",
			"System",
			mElementCount,
			() =>
			{
				system = createSystemIntDictionary(mElementCount);
			},
			() =>
			{
				for (int i = 0; i < mElementCount; i += 2)
				{
					system.Remove(mKeys[i]);
				}

				for (int i = 0; i < mElementCount; i += 2)
				{
					system.Add(mMissingKeys[i], i);
				}

				sLongSink += system.Count;
			});

		measureAndAppend(
			"Remove half + refill",
			"Fast",
			mElementCount,
			() =>
			{
				fast = createFastIntDictionary(mElementCount);
			},
			() =>
			{
				for (int i = 0; i < mElementCount; i += 2)
				{
					fast.Remove(mKeys[i]);
				}

				for (int i = 0; i < mElementCount; i += 2)
				{
					fast.Add(mMissingKeys[i], i);
				}

				sLongSink += fast.Count;
			});

		mReport.AppendLine();
	}

	#endregion

	#region Collision / string tests

	private void runCollisionTests()
	{
		int count = Mathf.Min(mCollisionCount, mElementCount);

		mReport.AppendLine("============================================================");
		mReport.AppendLine("[6] Hash-quality / collision stress");
		mReport.AppendLine("============================================================");
		mReport.AppendLine($"Collision workload count = {count:N0}");
		appendBenchColumns();

		ConstantHashIntComparer constantComparer = new ConstantHashIntComparer();
		HighBitsOnlyIntComparer highBitsComparer = new HighBitsOnlyIntComparer();

		Dictionary<int, int> system = null;
		FastDictionary<int, int> fast = null;

		measureAndAppend(
			"Constant hash Add",
			"System",
			count,
			() =>
			{
				system = new Dictionary<int, int>(count, constantComparer);
			},
			() =>
			{
				for (int i = 0; i < count; ++i)
				{
					system.Add(i, i);
				}
				sLongSink += system.Count;
			});

		measureAndAppend(
			"Constant hash Add",
			"Fast",
			count,
			() =>
			{
				fast = new FastDictionary<int, int>(count, constantComparer);
			},
			() =>
			{
				for (int i = 0; i < count; ++i)
				{
					fast.Add(i, i);
				}
				sLongSink += fast.Count;
			});

		measureAndAppend(
			"Constant hash lookup",
			"System",
			count,
			() =>
			{
				system = new Dictionary<int, int>(count, constantComparer);
				for (int i = 0; i < count; ++i)
				{
					system.Add(i, i);
				}
			},
			() =>
			{
				long sum = 0;
				for (int i = 0; i < count; ++i)
				{
					sum += system[i];
				}
				sLongSink = sum;
			});

		measureAndAppend(
			"Constant hash lookup",
			"Fast",
			count,
			() =>
			{
				fast = new FastDictionary<int, int>(count, constantComparer);
				for (int i = 0; i < count; ++i)
				{
					fast.Add(i, i);
				}
			},
			() =>
			{
				long sum = 0;
				for (int i = 0; i < count; ++i)
				{
					sum += fast[i];
				}
				sLongSink = sum;
			});

		measureAndAppend(
			"High-bits hash lookup",
			"System",
			count,
			() =>
			{
				system = new Dictionary<int, int>(count, highBitsComparer);
				for (int i = 0; i < count; ++i)
				{
					system.Add(i, i);
				}
			},
			() =>
			{
				long sum = 0;
				for (int i = 0; i < count; ++i)
				{
					sum += system[i];
				}
				sLongSink = sum;
			});

		measureAndAppend(
			"High-bits hash lookup",
			"Fast",
			count,
			() =>
			{
				fast = new FastDictionary<int, int>(count, highBitsComparer);
				for (int i = 0; i < count; ++i)
				{
					fast.Add(i, i);
				}
			},
			() =>
			{
				long sum = 0;
				for (int i = 0; i < count; ++i)
				{
					sum += fast[i];
				}
				sLongSink = sum;
			});

		mReport.AppendLine();
	}

	private void runStringKeyTests()
	{
		int count = mElementCount;

		mReport.AppendLine("============================================================");
		mReport.AppendLine("[7] string -> int performance");
		mReport.AppendLine("============================================================");
		mReport.AppendLine("Strings are pre-created before measurement, so string creation");
		mReport.AppendLine("and ToString allocations are not included.");
		appendBenchColumns();

		Dictionary<string, int> system = null;
		FastDictionary<string, int> fast = null;

		measureAndAppend(
			"String Add/pre-sized",
			"System",
			count,
			() =>
			{
				system = new Dictionary<string, int>(count);
			},
			() =>
			{
				for (int i = 0; i < count; ++i)
				{
					system.Add(mStringKeys[i], i);
				}
				sLongSink += system.Count;
			});

		measureAndAppend(
			"String Add/pre-sized",
			"Fast",
			count,
			() =>
			{
				fast = new FastDictionary<string, int>(count);
			},
			() =>
			{
				for (int i = 0; i < count; ++i)
				{
					fast.Add(mStringKeys[i], i);
				}
				sLongSink += fast.Count;
			});

		measureAndAppend(
			"String TryGetValue",
			"System",
			count,
			() =>
			{
				system = createSystemStringDictionary(count);
			},
			() =>
			{
				long sum = 0;
				for (int i = 0; i < count; ++i)
				{
					if (system.TryGetValue(mStringKeys[i], out int value))
					{
						sum += value;
					}
				}
				sLongSink = sum;
			});

		measureAndAppend(
			"String TryGetValue",
			"Fast",
			count,
			() =>
			{
				fast = createFastStringDictionary(count);
			},
			() =>
			{
				long sum = 0;
				for (int i = 0; i < count; ++i)
				{
					if (fast.TryGetValue(mStringKeys[i], out int value))
					{
						sum += value;
					}
				}
				sLongSink = sum;
			});

		measureAndAppend(
			"String Set existing",
			"System",
			count,
			() =>
			{
				system = createSystemStringDictionary(count);
			},
			() =>
			{
				for (int i = 0; i < count; ++i)
				{
					system[mStringKeys[i]] = i + 1;
				}
				sLongSink += system.Count;
			});

		measureAndAppend(
			"String Set existing",
			"Fast",
			count,
			() =>
			{
				fast = createFastStringDictionary(count);
			},
			() =>
			{
				for (int i = 0; i < count; ++i)
				{
					fast[mStringKeys[i]] = i + 1;
				}
				sLongSink += fast.Count;
			});

		mReport.AppendLine();
	}

	#endregion

	#region Keys / Values GC

	private void runKeysValuesGCBehaviorTests()
	{
		int count = Mathf.Max(1, mViewProbeCount);

		mReport.AppendLine("============================================================");
		mReport.AppendLine("[8] Keys / Values zero-GC probes");
		mReport.AppendLine("============================================================");
		mReport.AppendLine(
			"Cold-view tests pre-create dictionaries outside the measured region, " +
			"then access Keys/Values for the first time inside it.");
		appendBenchColumns();

		Dictionary<int, int>[] systemArray = null;
		FastDictionary<int, int>[] fastArray = null;

		measureAndAppend(
			"Keys first access",
			"System",
			count,
			() =>
			{
				systemArray = new Dictionary<int, int>[count];
				for (int i = 0; i < count; ++i)
				{
					Dictionary<int, int> dic = new Dictionary<int, int>(1);
					dic.Add(i, i);
					systemArray[i] = dic;
				}
			},
			() =>
			{
				long sum = 0;
				for (int i = 0; i < count; ++i)
				{
					var keys = systemArray[i].Keys;
					sum += keys.Count;
				}
				sLongSink = sum;
			});

		measureAndAppend(
			"Keys first access",
			"Fast",
			count,
			() =>
			{
				fastArray = new FastDictionary<int, int>[count];
				for (int i = 0; i < count; ++i)
				{
					FastDictionary<int, int> dic = new FastDictionary<int, int>(1);
					dic.Add(i, i);
					fastArray[i] = dic;
				}
			},
			() =>
			{
				long sum = 0;
				for (int i = 0; i < count; ++i)
				{
					var keys = fastArray[i].Keys;
					sum += keys.Count;
				}
				sLongSink = sum;
			});

		measureAndAppend(
			"Values first access",
			"System",
			count,
			() =>
			{
				systemArray = new Dictionary<int, int>[count];
				for (int i = 0; i < count; ++i)
				{
					Dictionary<int, int> dic = new Dictionary<int, int>(1);
					dic.Add(i, i);
					systemArray[i] = dic;
				}
			},
			() =>
			{
				long sum = 0;
				for (int i = 0; i < count; ++i)
				{
					var values = systemArray[i].Values;
					sum += values.Count;
				}
				sLongSink = sum;
			});

		measureAndAppend(
			"Values first access",
			"Fast",
			count,
			() =>
			{
				fastArray = new FastDictionary<int, int>[count];
				for (int i = 0; i < count; ++i)
				{
					FastDictionary<int, int> dic = new FastDictionary<int, int>(1);
					dic.Add(i, i);
					fastArray[i] = dic;
				}
			},
			() =>
			{
				long sum = 0;
				for (int i = 0; i < count; ++i)
				{
					var values = fastArray[i].Values;
					sum += values.Count;
				}
				sLongSink = sum;
			});

		mReport.AppendLine();
		int retainedProbeCount = Mathf.Max(count, mFullBenchmark ? FULL_RETAINED_VIEW_PROBE_COUNT : QUICK_RETAINED_VIEW_PROBE_COUNT);
		long systemKeysRetained = measureSystemColdViewRetainedBytes(retainedProbeCount, true);
		long fastKeysRetained = measureFastColdViewRetainedBytes(retainedProbeCount, true);
		long systemValuesRetained = measureSystemColdViewRetainedBytes(retainedProbeCount, false);
		long fastValuesRetained = measureFastColdViewRetainedBytes(retainedProbeCount, false);

		mReport.AppendLine($"Cold Keys retained  System ~= {formatBytes(systemKeysRetained)}, Fast ~= {formatBytes(fastKeysRetained)} ({retainedProbeCount:N0} dictionaries)");
		mReport.AppendLine($"Cold Values retained System ~= {formatBytes(systemValuesRetained)}, Fast ~= {formatBytes(fastValuesRetained)} ({retainedProbeCount:N0} dictionaries)");
		mReport.AppendLine("This GC.GetTotalMemory delta is only a coarse retained-allocation probe; heap compaction/noise can clamp small deltas to 0 B.");
		mReport.AppendLine();

		Dictionary<int, int> system = null;
		FastDictionary<int, int> fast = null;

		measureAndAppend(
			"Keys property warm",
			"System",
			mViewAccessLoops,
			() =>
			{
				system = createSystemIntDictionary(32);
				sLongSink += system.Keys.Count;
			},
			() =>
			{
				long sum = 0;
				for (int i = 0; i < mViewAccessLoops; ++i)
				{
					var keys = system.Keys;
					sum += keys.Count;
				}
				sLongSink = sum;
			});

		measureAndAppend(
			"Keys property",
			"Fast",
			mViewAccessLoops,
			() =>
			{
				fast = createFastIntDictionary(32);
			},
			() =>
			{
				long sum = 0;
				for (int i = 0; i < mViewAccessLoops; ++i)
				{
					var keys = fast.Keys;
					sum += keys.Count;
				}
				sLongSink = sum;
			});

		measureAndAppend(
			"Values property warm",
			"System",
			mViewAccessLoops,
			() =>
			{
				system = createSystemIntDictionary(32);
				sLongSink += system.Values.Count;
			},
			() =>
			{
				long sum = 0;
				for (int i = 0; i < mViewAccessLoops; ++i)
				{
					var values = system.Values;
					sum += values.Count;
				}
				sLongSink = sum;
			});

		measureAndAppend(
			"Values property",
			"Fast",
			mViewAccessLoops,
			() =>
			{
				fast = createFastIntDictionary(32);
			},
			() =>
			{
				long sum = 0;
				for (int i = 0; i < mViewAccessLoops; ++i)
				{
					var values = fast.Values;
					sum += values.Count;
				}
				sLongSink = sum;
			});

		mReport.AppendLine();
		mReport.AppendLine(
			"[EXPECT] Fast cold Keys/Values retained delta should stay at ~0 B (small GC.GetTotalMemory noise is possible). " +
			"If the thread allocation counter is verified, direct property/foreach should also report 0 B.");
		mReport.AppendLine(
			"[NOTE ] Do not cast a struct view/enumerator to IEnumerable/IEnumerator in a " +
			"zero-GC hot path; interface conversion can box value types.");
		mReport.AppendLine();
	}

	private long measureSystemColdViewRetainedBytes(int count, bool keys)
	{
		Dictionary<int, int>[] dictionaries = new Dictionary<int, int>[count];
		for (int i = 0; i < count; ++i)
		{
			Dictionary<int, int> dic = new Dictionary<int, int>(1);
			dic.Add(i, i);
			dictionaries[i] = dic;
		}

		forceFullGC();
		long before = GC.GetTotalMemory(true);
		long sum = 0;
		for (int i = 0; i < count; ++i)
		{
			if (keys)
			{
				sum += dictionaries[i].Keys.Count;
			}
			else
			{
				sum += dictionaries[i].Values.Count;
			}
		}
		long after = GC.GetTotalMemory(true);
		sLongSink = sum;
		GC.KeepAlive(dictionaries);
		return Math.Max(0L, after - before);
	}

	private long measureFastColdViewRetainedBytes(int count, bool keys)
	{
		FastDictionary<int, int>[] dictionaries = new FastDictionary<int, int>[count];
		for (int i = 0; i < count; ++i)
		{
			FastDictionary<int, int> dic = new FastDictionary<int, int>(1);
			dic.Add(i, i);
			dictionaries[i] = dic;
		}

		forceFullGC();
		long before = GC.GetTotalMemory(true);
		long sum = 0;
		for (int i = 0; i < count; ++i)
		{
			if (keys)
			{
				var view = dictionaries[i].Keys;
				sum += view.Count;
			}
			else
			{
				var view = dictionaries[i].Values;
				sum += view.Count;
			}
		}
		long after = GC.GetTotalMemory(true);
		sLongSink = sum;
		GC.KeepAlive(dictionaries);
		return Math.Max(0L, after - before);
	}

	#endregion

	#region Retained memory

	private void runRetainedMemoryTests()
	{
		mReport.AppendLine("============================================================");
		mReport.AppendLine("[9] Retained managed-memory approximation");
		mReport.AppendLine("============================================================");
		mReport.AppendLine(
			"This section uses GC.GetTotalMemory(true). It is intentionally reported " +
			"as an approximation, not an exact object-size profiler.");
		mReport.AppendLine();

		long systemBytes =
			measureRetainedBytesPerDictionary(
				() => createSystemIntDictionary(mElementCount),
				mRetainedMemoryCopies);

		long fastBytes =
			measureRetainedBytesPerDictionary(
				() => createFastIntDictionary(mElementCount),
				mRetainedMemoryCopies);

		Dictionary<int, int> sysInspect = createSystemIntDictionary(mElementCount);
		FastDictionary<int, int> fastInspect = createFastIntDictionary(mElementCount);

		int systemCapacity = tryGetBackingArrayLength(
			sysInspect,
			"entries",
			"_entries");

		int fastCapacity = tryGetBackingArrayLength(
			fastInspect,
			"mEntries");
		int systemBucketCapacity = tryGetBackingArrayLength(
			sysInspect,
			"buckets",
			"_buckets");
		int fastBucketCapacity = tryGetBackingArrayLength(
			fastInspect,
			"mBuckets");

		mReport.AppendLine(
			$"System retained ~= {formatBytes(systemBytes)} / dictionary, " +
			$"Entry capacity = {(systemCapacity >= 0 ? systemCapacity.ToString("N0") : "unknown")}, " +
			$"Bucket capacity = {(systemBucketCapacity >= 0 ? systemBucketCapacity.ToString("N0") : "unknown")}");

		mReport.AppendLine(
			$"Fast   retained ~= {formatBytes(fastBytes)} / dictionary, " +
			$"Entry capacity = {(fastCapacity >= 0 ? fastCapacity.ToString("N0") : "unknown")}, " +
			$"Bucket capacity = {(fastBucketCapacity >= 0 ? fastBucketCapacity.ToString("N0") : "unknown")}");

		if (systemBytes > 0 && fastBytes > 0)
		{
			double ratio = (double)fastBytes / systemBytes;
			mReport.AppendLine($"Fast/System retained-memory ratio ~= {ratio:F3}x");
		}

		sObjectSink = sysInspect;
		sLongSink += fastInspect.Count;

		mReport.AppendLine();
	}

	private long measureRetainedBytesPerDictionary(Func<object> factory, int copies)
	{
		if (copies < 1)
		{
			copies = 1;
		}

		object[] holders = new object[copies];

		forceFullGC();
		long before = GC.GetTotalMemory(true);

		for (int i = 0; i < copies; ++i)
		{
			holders[i] = factory();
		}

		long after = GC.GetTotalMemory(true);
		long delta = Math.Max(0L, after - before);

		// Keep objects alive until after "after" was read.
		sObjectSink = holders[copies - 1];

		for (int i = 0; i < holders.Length; ++i)
		{
			holders[i] = null;
		}

		return delta / copies;
	}

	private static int tryGetBackingArrayLength(object dictionary, params string[] fieldNames)
	{
		if (dictionary == null)
		{
			return -1;
		}

		Type type = dictionary.GetType();

		foreach (string name in fieldNames)
		{
			FieldInfo field = type.GetField(
				name,
				BindingFlags.Instance | BindingFlags.NonPublic);

			if (field == null)
			{
				continue;
			}

			Array array = field.GetValue(dictionary) as Array;
			if (array != null)
			{
				return array.Length;
			}
		}

		return -1;
	}

	#endregion


	private void runPairedStabilityTests()
	{
		mReport.AppendLine("============================================================");
		mReport.AppendLine("[10] Paired A/B stability (alternating execution order)");
		mReport.AppendLine("============================================================");
		mReport.AppendLine("System and Fast are prepared together for every sample. Execution order alternates each sample.");
		mReport.AppendLine("Ratio = Fast/System; < 1.000 means Fast wins. This section is the preferred timing comparison in Editor.");
		mReport.AppendLine($"Benchmark={BENCHMARK_REVISION}, FastDictionary={ImplementationVersion}, Profile={ImplementationProfile}");
		mReport.AppendLine("V23 keeps all validated V22 paths unchanged and adds the modern Remove(key, out value) API as a separate one-pass overload. Existing Remove(key), lookup, insert, ContainsValue and enumeration code is unchanged.");
		mReport.AppendLine("The paired Add/Indexer/TryAdd, lookup/update, ContainsValue, Remove(out), sparse-miss, string, and custom-comparer rows are the production-path reference. Android emits one report line per Debug.Log entry and Player builds save the complete report.");
		mReport.AppendLine();
		mReport.AppendLine("Case                     Ops   System ns    Fast ns    Ratio       Range FastWins");
		mReport.AppendLine(new string('-', 92));

		Dictionary<int, int> system = null;
		FastDictionary<int, int> fast = null;

		int count = mElementCount;
		int loops = Math.Max(1, getRepeatTargetOperations() / count);
		long repeatedOps = (long)count * loops;

		measurePairedAndAppend(
			"Add/pre-sized",
			count,
			() => system = new Dictionary<int, int>(count),
			() => fast = new FastDictionary<int, int>(count),
			() =>
			{
				for (int i = 0; i < count; ++i)
				{
					system.Add(mKeys[i], i);
				}
				sLongSink += system.Count;
			},
			() =>
			{
				for (int i = 0; i < count; ++i)
				{
					fast.Add(mKeys[i], i);
				}
				sLongSink += fast.Count;
			});

		measurePairedAndAppend(
			"Indexer insert/missing",
			count,
			() => system = new Dictionary<int, int>(count),
			() => fast = new FastDictionary<int, int>(count),
			() =>
			{
				for (int i = 0; i < count; ++i)
				{
					system[mKeys[i]] = i;
				}
				sLongSink += system.Count;
			},
			() =>
			{
				for (int i = 0; i < count; ++i)
				{
					fast[mKeys[i]] = i;
				}
				sLongSink += fast.Count;
			});

		measurePairedAndAppend(
			"TryAdd semantic/missing",
			count,
			() => system = new Dictionary<int, int>(count),
			() => fast = new FastDictionary<int, int>(count),
			() =>
			{
				// Unity's legacy Dictionary has no TryAdd. Compare equivalent semantics:
				// "insert only when missing and report success".
				int added = 0;
				for (int i = 0; i < count; ++i)
				{
					if (!system.ContainsKey(mKeys[i]))
					{
						system.Add(mKeys[i], i);
						++added;
					}
				}
				sLongSink += added;
			},
			() =>
			{
				int added = 0;
				for (int i = 0; i < count; ++i)
				{
					if (fast.TryAdd(mKeys[i], i)) ++added;
				}
				sLongSink += added;
			});

		measurePairedAndAppend(
			"TryGetValue/hit",
			repeatedOps,
			() => system = createSystemIntDictionary(count),
			() => fast = createFastIntDictionary(count),
			() =>
			{
				long sum = 0;
				for (int loop = 0; loop < loops; ++loop)
				{
					for (int i = 0; i < count; ++i)
					{
						if (system.TryGetValue(mKeys[i], out int value)) sum += value;
					}
				}
				sLongSink = sum;
			},
			() =>
			{
				long sum = 0;
				for (int loop = 0; loop < loops; ++loop)
				{
					for (int i = 0; i < count; ++i)
					{
						if (fast.TryGetValue(mKeys[i], out int value)) sum += value;
					}
				}
				sLongSink = sum;
			});

		measurePairedAndAppend(
			"TryGetValue/miss",
			repeatedOps,
			() => system = createSystemIntDictionary(count),
			() => fast = createFastIntDictionary(count),
			() =>
			{
				int hits = 0;
				for (int loop = 0; loop < loops; ++loop)
				{
					for (int i = 0; i < count; ++i) if (system.TryGetValue(mMissingKeys[i], out _)) ++hits;
				}
				sLongSink = hits;
			},
			() =>
			{
				int hits = 0;
				for (int loop = 0; loop < loops; ++loop)
				{
					for (int i = 0; i < count; ++i) if (fast.TryGetValue(mMissingKeys[i], out _)) ++hits;
				}
				sLongSink = hits;
			});

		measurePairedAndAppend(
			"ContainsKey/hit",
			repeatedOps,
			() => system = createSystemIntDictionary(count),
			() => fast = createFastIntDictionary(count),
			() =>
			{
				int hits = 0;
				for (int loop = 0; loop < loops; ++loop)
				{
					for (int i = 0; i < count; ++i) if (system.ContainsKey(mKeys[i])) ++hits;
				}
				sLongSink = hits;
			},
			() =>
			{
				int hits = 0;
				for (int loop = 0; loop < loops; ++loop)
				{
					for (int i = 0; i < count; ++i) if (fast.ContainsKey(mKeys[i])) ++hits;
				}
				sLongSink = hits;
			});

		measurePairedAndAppend(
			"ContainsKey/miss",
			repeatedOps,
			() => system = createSystemIntDictionary(count),
			() => fast = createFastIntDictionary(count),
			() =>
			{
				int hits = 0;
				for (int loop = 0; loop < loops; ++loop)
				{
					for (int i = 0; i < count; ++i) if (system.ContainsKey(mMissingKeys[i])) ++hits;
				}
				sLongSink = hits;
			},
			() =>
			{
				int hits = 0;
				for (int loop = 0; loop < loops; ++loop)
				{
					for (int i = 0; i < count; ++i) if (fast.ContainsKey(mMissingKeys[i])) ++hits;
				}
				sLongSink = hits;
			});

		measurePairedAndAppend(
			"ContainsValue/tail",
			repeatedOps,
			() => system = createSystemIntDictionary(count),
			() => fast = createFastIntDictionary(count),
			() =>
			{
				int hits = 0;
				for (int loop = 0; loop < loops; ++loop) if (system.ContainsValue(count - 1)) ++hits;
				sLongSink = hits;
			},
			() =>
			{
				int hits = 0;
				for (int loop = 0; loop < loops; ++loop) if (fast.ContainsValue(count - 1)) ++hits;
				sLongSink = hits;
			});

		measurePairedAndAppend(
			"ContainsValue/miss",
			repeatedOps,
			() => system = createSystemIntDictionary(count),
			() => fast = createFastIntDictionary(count),
			() =>
			{
				int hits = 0;
				for (int loop = 0; loop < loops; ++loop) if (system.ContainsValue(-1)) ++hits;
				sLongSink = hits;
			},
			() =>
			{
				int hits = 0;
				for (int loop = 0; loop < loops; ++loop) if (fast.ContainsValue(-1)) ++hits;
				sLongSink = hits;
			});

		measurePairedAndAppend(
			"Set existing",
			repeatedOps,
			() => system = createSystemIntDictionary(count),
			() => fast = createFastIntDictionary(count),
			() =>
			{
				for (int loop = 0; loop < loops; ++loop)
				{
					for (int i = 0; i < count; ++i) system[mKeys[i]] = i + loop;
				}
				sLongSink += system.Count;
			},
			() =>
			{
				for (int loop = 0; loop < loops; ++loop)
				{
					for (int i = 0; i < count; ++i) fast[mKeys[i]] = i + loop;
				}
				sLongSink += fast.Count;
			});

		measurePairedAndAppend(
			"Remove/hit",
			count,
			() => system = createSystemIntDictionary(count),
			() => fast = createFastIntDictionary(count),
			() =>
			{
				int removed = 0;
				for (int i = 0; i < count; ++i) if (system.Remove(mKeys[i])) ++removed;
				sLongSink = removed;
			},
			() =>
			{
				int removed = 0;
				for (int i = 0; i < count; ++i) if (fast.Remove(mKeys[i])) ++removed;
				sLongSink = removed;
			});

		measurePairedAndAppend(
			"Remove/miss",
			repeatedOps,
			() => system = createSystemIntDictionary(count),
			() => fast = createFastIntDictionary(count),
			() =>
			{
				int removed = 0;
				for (int loop = 0; loop < loops; ++loop)
				{
					for (int i = 0; i < count; ++i) if (system.Remove(mMissingKeys[i])) ++removed;
				}
				sLongSink = removed;
			},
			() =>
			{
				int removed = 0;
				for (int loop = 0; loop < loops; ++loop)
				{
					for (int i = 0; i < count; ++i) if (fast.Remove(mMissingKeys[i])) ++removed;
				}
				sLongSink = removed;
			});

		// Miss-heavy sparse dictionaries make most probes land on empty buckets.
		// These paired rows are more useful than the standalone [3C] numbers for
		// deciding whether a miss-path change is actually stable in Editor.
		int sparseCount = Math.Min(25000, count);
		int sparseCapacity = Math.Min(count, Math.Max(sparseCount, sparseCount * 4));
		int sparseLoops = Math.Max(1, getRepeatTargetOperations() / sparseCount);
		long sparseOps = (long)sparseCount * sparseLoops;


		measurePairedAndAppend(
			"Remove(out) semantic/hit",
			count,
			() => system = createSystemIntDictionary(count),
			() => fast = createFastIntDictionary(count),
			() =>
			{
				long sum = 0;
				int removed = 0;
				for (int i = 0; i < count; ++i)
				{
					if (systemRemoveWithValueCompat(system, mKeys[i], out int value))
					{
						sum += value;
						++removed;
					}
				}
				sLongSink = sum + removed;
			},
			() =>
			{
				long sum = 0;
				int removed = 0;
				for (int i = 0; i < count; ++i)
				{
					if (fast.Remove(mKeys[i], out int value))
					{
						sum += value;
						++removed;
					}
				}
				sLongSink = sum + removed;
			});

		measurePairedAndAppend(
			"Remove(out) semantic/miss",
			repeatedOps,
			() => system = createSystemIntDictionary(count),
			() => fast = createFastIntDictionary(count),
			() =>
			{
				long sum = 0;
				int removed = 0;
				for (int loop = 0; loop < loops; ++loop)
				{
					for (int i = 0; i < count; ++i)
					{
						if (systemRemoveWithValueCompat(system, mMissingKeys[i], out int value))
						{
							sum += value;
							++removed;
						}
					}
				}
				sLongSink = sum + removed;
			},
			() =>
			{
				long sum = 0;
				int removed = 0;
				for (int loop = 0; loop < loops; ++loop)
				{
					for (int i = 0; i < count; ++i)
					{
						if (fast.Remove(mMissingKeys[i], out int value))
						{
							sum += value;
							++removed;
						}
					}
				}
				sLongSink = sum + removed;
			});

		measurePairedAndAppend(
			"Sparse TryGet/miss",
			sparseOps,
			() =>
			{
				system = new Dictionary<int, int>(sparseCapacity);
				for (int i = 0; i < sparseCount; ++i) system.Add(mKeys[i], i);
			},
			() =>
			{
				fast = new FastDictionary<int, int>(sparseCapacity);
				for (int i = 0; i < sparseCount; ++i) fast.Add(mKeys[i], i);
			},
			() =>
			{
				int hits = 0;
				for (int loop = 0; loop < sparseLoops; ++loop)
				{
					for (int i = 0; i < sparseCount; ++i) if (system.TryGetValue(mMissingKeys[i], out _)) ++hits;
				}
				sLongSink = hits;
			},
			() =>
			{
				int hits = 0;
				for (int loop = 0; loop < sparseLoops; ++loop)
				{
					for (int i = 0; i < sparseCount; ++i) if (fast.TryGetValue(mMissingKeys[i], out _)) ++hits;
				}
				sLongSink = hits;
			});

		measurePairedAndAppend(
			"Sparse Contains/miss",
			sparseOps,
			() =>
			{
				system = new Dictionary<int, int>(sparseCapacity);
				for (int i = 0; i < sparseCount; ++i) system.Add(mKeys[i], i);
			},
			() =>
			{
				fast = new FastDictionary<int, int>(sparseCapacity);
				for (int i = 0; i < sparseCount; ++i) fast.Add(mKeys[i], i);
			},
			() =>
			{
				int hits = 0;
				for (int loop = 0; loop < sparseLoops; ++loop)
				{
					for (int i = 0; i < sparseCount; ++i) if (system.ContainsKey(mMissingKeys[i])) ++hits;
				}
				sLongSink = hits;
			},
			() =>
			{
				int hits = 0;
				for (int loop = 0; loop < sparseLoops; ++loop)
				{
					for (int i = 0; i < sparseCount; ++i) if (fast.ContainsKey(mMissingKeys[i])) ++hits;
				}
				sLongSink = hits;
			});

		measurePairedAndAppend(
			"Sparse Remove/miss",
			sparseOps,
			() =>
			{
				system = new Dictionary<int, int>(sparseCapacity);
				for (int i = 0; i < sparseCount; ++i) system.Add(mKeys[i], i);
			},
			() =>
			{
				fast = new FastDictionary<int, int>(sparseCapacity);
				for (int i = 0; i < sparseCount; ++i) fast.Add(mKeys[i], i);
			},
			() =>
			{
				int removed = 0;
				for (int loop = 0; loop < sparseLoops; ++loop)
				{
					for (int i = 0; i < sparseCount; ++i) if (system.Remove(mMissingKeys[i])) ++removed;
				}
				sLongSink = removed;
			},
			() =>
			{
				int removed = 0;
				for (int loop = 0; loop < sparseLoops; ++loop)
				{
					for (int i = 0; i < sparseCount; ++i) if (fast.Remove(mMissingKeys[i])) ++removed;
				}
				sLongSink = removed;
			});

		long enumOps = (long)count * mIterationLoops;
		measurePairedAndAppend(
			"foreach Keys",
			enumOps,
			() => { system = createSystemIntDictionary(count); sLongSink += system.Keys.Count; },
			() => fast = createFastIntDictionary(count),
			() =>
			{
				long sum = 0;
				for (int loop = 0; loop < mIterationLoops; ++loop) foreach (int key in system.Keys) sum += key;
				sLongSink = sum;
			},
			() =>
			{
				long sum = 0;
				for (int loop = 0; loop < mIterationLoops; ++loop) foreach (int key in fast.Keys) sum += key;
				sLongSink = sum;
			});

		measurePairedAndAppend(
			"foreach Values",
			enumOps,
			() => { system = createSystemIntDictionary(count); sLongSink += system.Values.Count; },
			() => fast = createFastIntDictionary(count),
			() =>
			{
				long sum = 0;
				for (int loop = 0; loop < mIterationLoops; ++loop) foreach (int value in system.Values) sum += value;
				sLongSink = sum;
			},
			() =>
			{
				long sum = 0;
				for (int loop = 0; loop < mIterationLoops; ++loop) foreach (int value in fast.Values) sum += value;
				sLongSink = sum;
			});

		// V19's standalone string rows occasionally disagreed with the paired int
		// results when Android CPU frequency changed during the suite. Before adding
		// any string-specific production specialization, measure strings with the
		// same alternating A/B protocol used for the int hot paths. QUICK deliberately
		// uses only half of the key set and ~150k repeated operations to keep the
		// complete Player run around the existing <= 1/3 runtime target.
		if (mTestStringKeys && mStringKeys != null && mStringKeys.Length >= 2)
		{
			mReport.AppendLine();
			mReport.AppendLine("String-key paired A/B (V20 gate passed; retained for regression coverage)");

			int stringCount = Math.Min(50000, Math.Max(1, Math.Min(count, mStringKeys.Length) / 2));
			int stringMissingOffset = stringCount;
			int stringTargetOps = mFullBenchmark
				? FULL_STRING_PAIRED_TARGET_OPERATIONS
				: QUICK_STRING_PAIRED_TARGET_OPERATIONS;
			int stringLoops = Math.Max(1, stringTargetOps / stringCount);
			long stringRepeatedOps = (long)stringCount * stringLoops;

			Dictionary<string, int> systemString = null;
			FastDictionary<string, int> fastString = null;

			Action setupSystemString = () =>
			{
				systemString = new Dictionary<string, int>(stringCount);
				for (int i = 0; i < stringCount; ++i) systemString.Add(mStringKeys[i], i);
			};
			Action setupFastString = () =>
			{
				fastString = new FastDictionary<string, int>(stringCount);
				for (int i = 0; i < stringCount; ++i) fastString.Add(mStringKeys[i], i);
			};

			measurePairedAndAppend(
				"String Add/pre-sized",
				stringCount,
				() => systemString = new Dictionary<string, int>(stringCount),
				() => fastString = new FastDictionary<string, int>(stringCount),
				() =>
				{
					for (int i = 0; i < stringCount; ++i) systemString.Add(mStringKeys[i], i);
					sLongSink += systemString.Count;
				},
				() =>
				{
					for (int i = 0; i < stringCount; ++i) fastString.Add(mStringKeys[i], i);
					sLongSink += fastString.Count;
				});

			measurePairedAndAppend(
				"String TryGet/hit",
				stringRepeatedOps,
				setupSystemString,
				setupFastString,
				() =>
				{
					long sum = 0;
					for (int loop = 0; loop < stringLoops; ++loop)
					{
						for (int i = 0; i < stringCount; ++i) if (systemString.TryGetValue(mStringKeys[i], out int value)) sum += value;
					}
					sLongSink = sum;
				},
				() =>
				{
					long sum = 0;
					for (int loop = 0; loop < stringLoops; ++loop)
					{
						for (int i = 0; i < stringCount; ++i) if (fastString.TryGetValue(mStringKeys[i], out int value)) sum += value;
					}
					sLongSink = sum;
				});

			measurePairedAndAppend(
				"String TryGet/miss",
				stringRepeatedOps,
				setupSystemString,
				setupFastString,
				() =>
				{
					int hits = 0;
					for (int loop = 0; loop < stringLoops; ++loop)
					{
						for (int i = 0; i < stringCount; ++i) if (systemString.TryGetValue(mStringKeys[stringMissingOffset + i], out _)) ++hits;
					}
					sLongSink = hits;
				},
				() =>
				{
					int hits = 0;
					for (int loop = 0; loop < stringLoops; ++loop)
					{
						for (int i = 0; i < stringCount; ++i) if (fastString.TryGetValue(mStringKeys[stringMissingOffset + i], out _)) ++hits;
					}
					sLongSink = hits;
				});

			measurePairedAndAppend(
				"String Contains/hit",
				stringRepeatedOps,
				setupSystemString,
				setupFastString,
				() =>
				{
					int hits = 0;
					for (int loop = 0; loop < stringLoops; ++loop)
					{
						for (int i = 0; i < stringCount; ++i) if (systemString.ContainsKey(mStringKeys[i])) ++hits;
					}
					sLongSink = hits;
				},
				() =>
				{
					int hits = 0;
					for (int loop = 0; loop < stringLoops; ++loop)
					{
						for (int i = 0; i < stringCount; ++i) if (fastString.ContainsKey(mStringKeys[i])) ++hits;
					}
					sLongSink = hits;
				});

			measurePairedAndAppend(
				"String Set existing",
				stringRepeatedOps,
				setupSystemString,
				setupFastString,
				() =>
				{
					for (int loop = 0; loop < stringLoops; ++loop)
					{
						for (int i = 0; i < stringCount; ++i) systemString[mStringKeys[i]] = i + loop;
					}
					sLongSink += systemString.Count;
				},
				() =>
				{
					for (int loop = 0; loop < stringLoops; ++loop)
					{
						for (int i = 0; i < stringCount; ++i) fastString[mStringKeys[i]] = i + loop;
					}
					sLongSink += fastString.Count;
				});
		}

		// V15 introduced a null-sentinel default-comparer fast path. Collision tests
		// already exercise custom comparers, but they are dominated by chain length.
		// These ordinary-hash paired rows make sure a real custom comparer remains
		// competitive with System.Dictionary without changing production code.
		mReport.AppendLine();
		mReport.AppendLine("Custom-comparer paired A/B (ordinary hash quality)");

		int customCount = Math.Min(50000, count);
		int customTargetOps = mFullBenchmark
			? FULL_CUSTOM_COMPARER_TARGET_OPERATIONS
			: QUICK_CUSTOM_COMPARER_TARGET_OPERATIONS;
		int customLoops = Math.Max(1, customTargetOps / customCount);
		long customRepeatedOps = (long)customCount * customLoops;
		IdentityIntComparer identityComparer = new IdentityIntComparer();
		Dictionary<int, int> systemCustom = null;
		FastDictionary<int, int> fastCustom = null;

		Action setupSystemCustom = () =>
		{
			systemCustom = new Dictionary<int, int>(customCount, identityComparer);
			for (int i = 0; i < customCount; ++i) systemCustom.Add(mKeys[i], i);
		};
		Action setupFastCustom = () =>
		{
			fastCustom = new FastDictionary<int, int>(customCount, identityComparer);
			for (int i = 0; i < customCount; ++i) fastCustom.Add(mKeys[i], i);
		};

		measurePairedAndAppend(
			"CustomCmp Add/pre-sized",
			customCount,
			() => systemCustom = new Dictionary<int, int>(customCount, identityComparer),
			() => fastCustom = new FastDictionary<int, int>(customCount, identityComparer),
			() =>
			{
				for (int i = 0; i < customCount; ++i) systemCustom.Add(mKeys[i], i);
				sLongSink += systemCustom.Count;
			},
			() =>
			{
				for (int i = 0; i < customCount; ++i) fastCustom.Add(mKeys[i], i);
				sLongSink += fastCustom.Count;
			});

		measurePairedAndAppend(
			"CustomCmp TryGet/hit",
			customRepeatedOps,
			setupSystemCustom,
			setupFastCustom,
			() =>
			{
				long sum = 0;
				for (int loop = 0; loop < customLoops; ++loop)
				{
					for (int i = 0; i < customCount; ++i)
					{
						if (systemCustom.TryGetValue(mKeys[i], out int value)) sum += value;
					}
				}
				sLongSink = sum;
			},
			() =>
			{
				long sum = 0;
				for (int loop = 0; loop < customLoops; ++loop)
				{
					for (int i = 0; i < customCount; ++i)
					{
						if (fastCustom.TryGetValue(mKeys[i], out int value)) sum += value;
					}
				}
				sLongSink = sum;
			});

		measurePairedAndAppend(
			"CustomCmp TryGet/miss",
			customRepeatedOps,
			setupSystemCustom,
			setupFastCustom,
			() =>
			{
				int hits = 0;
				for (int loop = 0; loop < customLoops; ++loop)
				{
					for (int i = 0; i < customCount; ++i) if (systemCustom.TryGetValue(mMissingKeys[i], out _)) ++hits;
				}
				sLongSink = hits;
			},
			() =>
			{
				int hits = 0;
				for (int loop = 0; loop < customLoops; ++loop)
				{
					for (int i = 0; i < customCount; ++i) if (fastCustom.TryGetValue(mMissingKeys[i], out _)) ++hits;
				}
				sLongSink = hits;
			});

		measurePairedAndAppend(
			"CustomCmp Set existing",
			customRepeatedOps,
			setupSystemCustom,
			setupFastCustom,
			() =>
			{
				for (int loop = 0; loop < customLoops; ++loop)
				{
					for (int i = 0; i < customCount; ++i) systemCustom[mKeys[i]] = i + loop;
				}
				sLongSink += systemCustom.Count;
			},
			() =>
			{
				for (int loop = 0; loop < customLoops; ++loop)
				{
					for (int i = 0; i < customCount; ++i) fastCustom[mKeys[i]] = i + loop;
				}
				sLongSink += fastCustom.Count;
			});

		mReport.AppendLine();
		mReport.AppendLine("[NOTE] In Editor, treat ratios within roughly 0.95-1.05 as effectively tied. For final decisions, prefer the same benchmark in a Development Player build; compare Mono and IL2CPP when both are relevant.");
		mReport.AppendLine();
	}

	private void measurePairedAndAppend(
		string caseName,
		long operations,
		Action setupSystem,
		Action setupFast,
		Action bodySystem,
		Action bodyFast)
	{
		PairedBenchStats stats = measurePaired(operations, setupSystem, setupFast, bodySystem, bodyFast);
		mReport.AppendFormat(
			"{0,-24} {1,9:N0} {2,11:F1} {3,10:F1} {4,8:F3} {5,5:F3}-{6,-5:F3} {7,3}/{8,-3}\n",
			caseName,
			operations,
			stats.mSystemMedianNs,
			stats.mFastMedianNs,
			stats.mMedianRatio,
			stats.mMinRatio,
			stats.mMaxRatio,
			stats.mFastWins,
			mSampleCount);
	}

	private PairedBenchStats measurePaired(
		long operations,
		Action setupSystem,
		Action setupFast,
		Action bodySystem,
		Action bodyFast)
	{
		setupSystem();
		setupFast();
		bodySystem();
		bodyFast();

		double[] systemNs = new double[mSampleCount];
		double[] fastNs = new double[mSampleCount];
		double[] ratios = new double[mSampleCount];
		int fastWins = 0;

		for (int sample = 0; sample < mSampleCount; ++sample)
		{
			setupSystem();
			setupFast();

			double systemMs;
			double fastMs;
			if ((sample & 1) == 0)
			{
				systemMs = timeBody(bodySystem);
				fastMs = timeBody(bodyFast);
			}
			else
			{
				fastMs = timeBody(bodyFast);
				systemMs = timeBody(bodySystem);
			}

			double systemSampleNs = systemMs * 1000000.0 / operations;
			double fastSampleNs = fastMs * 1000000.0 / operations;
			double ratio = systemSampleNs > 0.0 ? fastSampleNs / systemSampleNs : 0.0;

			systemNs[sample] = systemSampleNs;
			fastNs[sample] = fastSampleNs;
			ratios[sample] = ratio;
			if (ratio < 1.0) ++fastWins;
		}

		Array.Sort(systemNs);
		Array.Sort(fastNs);
		Array.Sort(ratios);
		return new PairedBenchStats(
			median(systemNs),
			median(fastNs),
			median(ratios),
			ratios[0],
			ratios[ratios.Length - 1],
			fastWins);
	}

	private static double timeBody(Action body)
	{
		long before = Stopwatch.GetTimestamp();
		body();
		long after = Stopwatch.GetTimestamp();
		return (after - before) * 1000.0 / Stopwatch.Frequency;
	}

	#region Measurement core

	private void measureAndAppend(
		string caseName,
		string implementation,
		long operations,
		Action setup,
		Action body)
	{
		BenchStats stats = measure(setup, body);

		double nsPerOp =
			operations > 0
				? stats.mMedianMs * 1000000.0 / operations
				: 0.0;

		string allocText;
		string bytesPerOpText;
		if (stats.mMedianAllocBytes >= 0)
		{
			allocText = stats.mMedianAllocBytes.ToString("N0");
			bytesPerOpText = operations > 0
				? ((double)stats.mMedianAllocBytes / operations).ToString("F4")
				: "0.0000";
		}
		else
		{
			allocText = "N/A";
			bytesPerOpText = "N/A";
		}

		mReport.AppendFormat(
			"{0,-24} {1,-8} {2,12:N0} {3,10:F3} {4,10:F1} {5,12} {6,10}  {7}/{8}/{9}\n",
			caseName,
			implementation,
			operations,
			stats.mMedianMs,
			nsPerOp,
			allocText,
			bytesPerOpText,
			stats.mMaxGC0,
			stats.mMaxGC1,
			stats.mMaxGC2);
	}


	private bool testAllocatedBytesCounter()
	{
		if (!sHasPreciseAllocatedBytesCounter)
		{
			return false;
		}

		try
		{
			long before = getAllocatedBytes();
			byte[] probe = new byte[256 * 1024];
			probe[0] = 1;
			sObjectSink = probe;
			long after = getAllocatedBytes();

			// Allow generous overhead variance, but a functional cumulative
			// allocation counter must observe most of this 256 KB array.
			return after - before >= 128 * 1024;
		}
		catch
		{
			return false;
		}
	}


	private static Func<long> createAllocatedBytesGetter()
	{
		MethodInfo method = typeof(GC).GetMethod(
			"GetAllocatedBytesForCurrentThread",
			BindingFlags.Public | BindingFlags.Static,
			null,
			Type.EmptyTypes,
			null);

		if (method != null)
		{
			try
			{
				return (Func<long>)Delegate.CreateDelegate(typeof(Func<long>), method);
			}
			catch
			{
				// Fall through to the portable approximation below.
			}
		}

		return getTotalManagedMemoryWithoutCollection;
	}

	private static long getAllocatedBytes()
	{
		return sGetAllocatedBytes();
	}

	private static long getTotalManagedMemoryWithoutCollection()
	{
		return GC.GetTotalMemory(false);
	}

	private BenchStats measure(Action setup, Action body)
	{
		// Warm-up JIT/caches and make sure the measured path has already executed.
		setup();
		body();

		double[] msSamples = new double[mSampleCount];
		long[] allocSamples = new long[mSampleCount];

		int maxGC0 = 0;
		int maxGC1 = 0;
		int maxGC2 = 0;

		for (int sample = 0; sample < mSampleCount; ++sample)
		{
			setup();

			int gc0Before = GC.CollectionCount(0);
			int gc1Before = GC.CollectionCount(1);
			int gc2Before = GC.CollectionCount(2);

			long allocBefore = mAllocatedBytesCounterReliable ? getAllocatedBytes() : 0L;
			long tickBefore = Stopwatch.GetTimestamp();

			body();

			long tickAfter = Stopwatch.GetTimestamp();
			long allocAfter = mAllocatedBytesCounterReliable ? getAllocatedBytes() : 0L;

			int gc0After = GC.CollectionCount(0);
			int gc1After = GC.CollectionCount(1);
			int gc2After = GC.CollectionCount(2);

			msSamples[sample] =
				(tickAfter - tickBefore) * 1000.0 / Stopwatch.Frequency;

			allocSamples[sample] = mAllocatedBytesCounterReliable
				? allocAfter - allocBefore
				: -1L;

			maxGC0 = Math.Max(maxGC0, gc0After - gc0Before);
			maxGC1 = Math.Max(maxGC1, gc1After - gc1Before);
			maxGC2 = Math.Max(maxGC2, gc2After - gc2Before);
		}

		Array.Sort(msSamples);
		Array.Sort(allocSamples);

		double medianMs = median(msSamples);
		long medianAlloc = median(allocSamples);

		return new BenchStats(
			medianMs,
			msSamples[0],
			msSamples[msSamples.Length - 1],
			medianAlloc,
			allocSamples[0],
			allocSamples[allocSamples.Length - 1],
			maxGC0,
			maxGC1,
			maxGC2);
	}

	private static double median(double[] sorted)
	{
		int mid = sorted.Length >> 1;
		if ((sorted.Length & 1) != 0)
		{
			return sorted[mid];
		}
		return (sorted[mid - 1] + sorted[mid]) * 0.5;
	}

	private static long median(long[] sorted)
	{
		int mid = sorted.Length >> 1;
		if ((sorted.Length & 1) != 0)
		{
			return sorted[mid];
		}
		return (sorted[mid - 1] + sorted[mid]) / 2;
	}

	private void appendBenchColumns()
	{
		mReport.AppendLine(
			"Case                     Impl              Ops  Median ms      ns/op      Alloc B       B/op  GC0/1/2");
		mReport.AppendLine(new string('-', 104));
	}

	private static bool systemTryAddCompat(Dictionary<int, int> dictionary, int key, int value)
	{
		if (dictionary.ContainsKey(key))
		{
			return false;
		}

		dictionary.Add(key, value);
		return true;
	}

	private static bool systemRemoveWithValueCompat(Dictionary<int, int> dictionary, int key, out int value)
	{
		if (!dictionary.TryGetValue(key, out value))
		{
			value = default;
			return false;
		}

		dictionary.Remove(key);
		return true;
	}

	#endregion

	private FastDictionary<int, int> createSparseFastIntDictionaryForProbe(int count, int capacity)
	{
		FastDictionary<int, int> dictionary = new FastDictionary<int, int>(capacity);
		for (int i = 0; i < count; ++i)
		{
			dictionary.Add(mKeys[i], i);
		}
		return dictionary;
	}

	private static int[] buildFastEmptyBucketMissingKeys(FastDictionary<int, int> dictionary, int count)
	{
		// Reflection is setup-only and never part of a measured region. It lets
		// the benchmark guarantee that these keys map to empty Fast buckets.
		Type type = dictionary.GetType();
		FieldInfo bucketsField = type.GetField("mBuckets", BindingFlags.Instance | BindingFlags.NonPublic);
		FieldInfo maskField = type.GetField("mBucketMask", BindingFlags.Instance | BindingFlags.NonPublic);
		if (bucketsField == null || maskField == null)
		{
			throw new InvalidOperationException("FastDictionary bucket fields not found.");
		}

		int[] buckets = (int[])bucketsField.GetValue(dictionary);
		int mask = (int)maskField.GetValue(dictionary);
		int[] result = new int[count];
		int found = 0;
		int candidate = 1500000000;

		while (found < count)
		{
			int hashCode = candidate & 0x7FFFFFFF;
			int bucket = (hashCode ^ (int)((uint)hashCode >> 16)) & mask;
			if (buckets[bucket] == 0)
			{
				result[found++] = candidate;
			}
			++candidate;
		}

		return result;
	}

	#region Dictionary creation

	private Dictionary<int, int> createSystemIntDictionary(int count)
	{
		Dictionary<int, int> dic = new Dictionary<int, int>(count);

		for (int i = 0; i < count; ++i)
		{
			dic.Add(mKeys[i], i);
		}

		return dic;
	}

	private FastDictionary<int, int> createFastIntDictionary(int count)
	{
		FastDictionary<int, int> dic = new FastDictionary<int, int>(count);

		for (int i = 0; i < count; ++i)
		{
			dic.Add(mKeys[i], i);
		}

		return dic;
	}

	private Dictionary<string, int> createSystemStringDictionary(int count)
	{
		Dictionary<string, int> dic = new Dictionary<string, int>(count);

		for (int i = 0; i < count; ++i)
		{
			dic.Add(mStringKeys[i], i);
		}

		return dic;
	}

	private FastDictionary<string, int> createFastStringDictionary(int count)
	{
		FastDictionary<string, int> dic = new FastDictionary<string, int>(count);

		for (int i = 0; i < count; ++i)
		{
			dic.Add(mStringKeys[i], i);
		}

		return dic;
	}

	#endregion

	#region Data / output

	private void prepareData()
	{
		mKeys = new int[mElementCount];
		mMissingKeys = new int[mElementCount];

		for (int i = 0; i < mElementCount; ++i)
		{
			mKeys[i] = i;
		}

		// Deterministic Fisher-Yates shuffle.
		uint state = 0x12345678u;

		for (int i = mElementCount - 1; i > 0; --i)
		{
			state = xorshift(state);
			int j = (int)(state % (uint)(i + 1));

			int temp = mKeys[i];
			mKeys[i] = mKeys[j];
			mKeys[j] = temp;
		}

		for (int i = 0; i < mElementCount; ++i)
		{
			mMissingKeys[i] = unchecked(mElementCount + 1000003 + i);
		}

		if (mTestStringKeys)
		{
			mStringKeys = new string[mElementCount];
			for (int i = 0; i < mElementCount; ++i)
			{
				mStringKeys[i] = "Key_" + mKeys[i].ToString();
			}
		}
	}

	private static uint xorshift(uint value)
	{
		value ^= value << 13;
		value ^= value >> 17;
		value ^= value << 5;
		return value;
	}

	private void saveReport(string report)
	{
		try
		{
			string fileName =
				$"DictionaryBenchmark_{DateTime.Now:yyyyMMdd_HHmmss}_{Application.platform}.txt";

			string path = Path.Combine(Application.persistentDataPath, fileName);
			File.WriteAllText(path, report, Encoding.UTF8);

			Debug.Log($"Dictionary benchmark report saved: {path}");
		}
		catch (Exception e)
		{
			Debug.LogError($"Failed to save dictionary benchmark report: {e}");
		}
	}

	private static void forceFullGC()
	{
		GC.Collect();
		GC.WaitForPendingFinalizers();
		GC.Collect();
	}

	private static string formatBytes(long bytes)
	{
		if (bytes < 1024)
		{
			return $"{bytes} B";
		}
		if (bytes < 1024L * 1024L)
		{
			return $"{bytes / 1024.0:F2} KB";
		}
		return $"{bytes / (1024.0 * 1024.0):F2} MB";
	}

	#endregion
}
