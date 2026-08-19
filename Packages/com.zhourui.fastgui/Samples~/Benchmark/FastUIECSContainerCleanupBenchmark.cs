using System;
using System.Diagnostics;
using System.Text;

public static class FastUIECSContainerCleanupBenchmark
{
	private const int SAMPLE_COUNT = 31;
	public static string run()
	{
		StringBuilder builder = new();
		builder.AppendLine("================ V55.1 EasyECS Container Cleanup Validation ==============================================");
		bool ensureCount = validateEnsureCount();
		bool intRemoveRange = validateIntRemoveRange();
		bool rangeRemoveRange = validateRangeRemoveRange();
		bool batchRange = validateBatchRange();
		bool intSortEquivalent = validateIntSortEquivalent();
		bool rangeSortEquivalent = validateRangeSortEquivalent();
		double intFast64 = measureIntSort(64, false);
		double intEasy64 = measureIntSort(64, true);
		double intFast256 = measureIntSort(256, false);
		double intEasy256 = measureIntSort(256, true);
		double rangeFast64 = measureRangeSort(64, false);
		double rangeEasy64 = measureRangeSort(64, true);
		double rangeFast256 = measureRangeSort(256, false);
		double rangeEasy256 = measureRangeSort(256, true);
		bool int64Gate = passSortGate(intFast64, intEasy64);
		bool int256Gate = passSortGate(intFast256, intEasy256);
		bool range64Gate = passSortGate(rangeFast64, rangeEasy64);
		bool range256Gate = passSortGate(rangeFast256, rangeEasy256);
		bool readyToRemoveSortFast = int64Gate && int256Gate && range64Gate && range256Gate;
		builder.AppendLine("[V55.1 ECS Container Setup] Utility:EnsureCount+SortFast | RemoveRange:EasyECSBuiltIn | InsertRange:EasyECSBuiltIn | SortCandidate:SortByValue/SortByStart | SortGate:EasyECS<=SortFast*1.05");
		builder.AppendLine("[V55.1 ECS Container Assert] EnsureCount:" + ensureCount +
			" | IntRemoveRange:" + intRemoveRange +
			" | RangeRemoveRange:" + rangeRemoveRange +
			" | BatchRemoveInsertRange:" + batchRange +
			" | IntSortEquivalent:" + intSortEquivalent +
			" | RangeSortEquivalent:" + rangeSortEquivalent);
		builder.AppendLine(formatSort("Int64", intFast64, intEasy64, int64Gate));
		builder.AppendLine(formatSort("Int256", intFast256, intEasy256, int256Gate));
		builder.AppendLine(formatSort("Range64", rangeFast64, rangeEasy64, range64Gate));
		builder.AppendLine(formatSort("Range256", rangeFast256, rangeEasy256, range256Gate));
		builder.AppendLine("[V55.1 ECS Container SortGate] Int64:" + int64Gate + " | Int256:" + int256Gate + " | Range64:" + range64Gate + " | Range256:" + range256Gate + " | ReadyToRemoveSortFast:" + readyToRemoveSortFast);
		builder.AppendLine("===========================================================================================================");
		return builder.ToString();
	}
	private static bool validateEnsureCount()
	{
		FastUIIntDataECSList intList = new(1);
		FastUIBoolDataECSList boolList = new(1);
		FastUISpatialBoundsDataECSList boundsList = new(1);
		try
		{
			intList.Add(new FastUIIntData { mValue = 7 });
			intList.EnsureCount(8, -1);
			boolList.EnsureCount(8, true);
			boundsList.EnsureCount(8);
			if (intList.Count != 8 || boolList.Count != 8 || boundsList.Count != 8 || intList.Capacity < 8 || boolList.Capacity < 8 || boundsList.Capacity < 8)
			{
				return false;
			}
			var intValues = intList.getValueColumn();
			var boolValues = boolList.getValueColumn();
			if (intValues[0] != 7)
			{
				return false;
			}
			for (int i = 1; i < 8; ++i)
			{
				if (intValues[i] != -1 || !boolValues[i])
				{
					return false;
				}
			}
			return true;
		}
		finally
		{
			intList.Dispose();
			boolList.Dispose();
			boundsList.Dispose();
		}
	}
	private static bool validateIntRemoveRange()
	{
		FastUIIntDataECSList list = new(10);
		try
		{
			for (int i = 0; i < 10; ++i)
			{
				list.Add(new FastUIIntData { mValue = i });
			}
			list.RemoveRange(2, 4);
			if (list.Count != 6)
			{
				return false;
			}
			int[] expected = { 0, 1, 6, 7, 8, 9 };
			var values = list.getValueColumn();
			for (int i = 0; i < expected.Length; ++i)
			{
				if (values[i] != expected[i])
				{
					return false;
				}
			}
			return true;
		}
		finally
		{
			list.Dispose();
		}
	}
	private static bool validateRangeRemoveRange()
	{
		FastUIRangeDataECSList list = new(8);
		try
		{
			for (int i = 0; i < 8; ++i)
			{
				list.Add(new FastUIRangeData(i * 10, i * 10 + 5));
			}
			list.RemoveRange(1, 5);
			if (list.Count != 3)
			{
				return false;
			}
			var starts = list.getStartColumn();
			var ends = list.getEndColumn();
			return starts[0] == 0 && ends[0] == 5 && starts[1] == 60 && ends[1] == 65 && starts[2] == 70 && ends[2] == 75;
		}
		finally
		{
			list.Dispose();
		}
	}
	private static bool validateBatchRange()
	{
		FastUIBatchRunDataECSList target = new(8);
		FastUIBatchRunDataECSList source = new(4);
		try
		{
			target.Add(new FastUIBatchRunData(0, null, null));
			target.Add(new FastUIBatchRunData(10, null, null));
			target.Add(new FastUIBatchRunData(40, null, null));
			source.Add(new FastUIBatchRunData(20, null, null));
			source.Add(new FastUIBatchRunData(30, null, null));
			target.InsertRange(2, source);
			if (target.Count != 5)
			{
				return false;
			}
			var starts = target.getRenderStartColumn();
			for (int i = 0; i < 5; ++i)
			{
				if (starts[i] != i * 10)
				{
					return false;
				}
			}
			target.RemoveRange(1, 3);
			starts = target.getRenderStartColumn();
			return target.Count == 2 && starts[0] == 0 && starts[1] == 40;
		}
		finally
		{
			target.Dispose();
			source.Dispose();
		}
	}
	private static bool validateIntSortEquivalent()
	{
		FastUIIntDataECSList fast = createIntSortList(257);
		FastUIIntDataECSList easy = createIntSortList(257);
		try
		{
			fast.SortFast();
			easy.SortByValue();
			var fastValues = fast.getValueColumn();
			var easyValues = easy.getValueColumn();
			for (int i = 0; i < fast.Count; ++i)
			{
				if (fastValues[i] != easyValues[i])
				{
					return false;
				}
			}
			return true;
		}
		finally
		{
			fast.Dispose();
			easy.Dispose();
		}
	}
	private static bool validateRangeSortEquivalent()
	{
		FastUIRangeDataECSList fast = createRangeSortList(257);
		FastUIRangeDataECSList easy = createRangeSortList(257);
		try
		{
			fast.SortFast();
			easy.SortByStart();
			var fastStarts = fast.getStartColumn();
			var fastEnds = fast.getEndColumn();
			var easyStarts = easy.getStartColumn();
			var easyEnds = easy.getEndColumn();
			for (int i = 0; i < fast.Count; ++i)
			{
				if (fastStarts[i] != easyStarts[i] || fastEnds[i] != easyEnds[i])
				{
					return false;
				}
			}
			return true;
		}
		finally
		{
			fast.Dispose();
			easy.Dispose();
		}
	}
	private static FastUIIntDataECSList createIntSortList(int count)
	{
		FastUIIntDataECSList list = new(count);
		for (int i = 0; i < count; ++i)
		{
			list.Add(new FastUIIntData { mValue = (i * 37) % count });
		}
		return list;
	}
	private static FastUIRangeDataECSList createRangeSortList(int count)
	{
		FastUIRangeDataECSList list = new(count);
		for (int i = 0; i < count; ++i)
		{
			int start = (i * 37) % count;
			list.Add(new FastUIRangeData(start, start + 10000));
		}
		return list;
	}
	private static double measureIntSort(int count, bool easyECS)
	{
		double[] samples = new double[SAMPLE_COUNT];
		for (int sample = 0; sample < SAMPLE_COUNT; ++sample)
		{
			FastUIIntDataECSList list = createIntSortList(count);
			long begin = Stopwatch.GetTimestamp();
			if (easyECS)
			{
				list.SortByValue();
			}
			else
			{
				list.SortFast();
			}
			long end = Stopwatch.GetTimestamp();
			samples[sample] = ticksToMicroseconds(end - begin);
			list.Dispose();
		}
		Array.Sort(samples);
		return samples[SAMPLE_COUNT >> 1];
	}
	private static double measureRangeSort(int count, bool easyECS)
	{
		double[] samples = new double[SAMPLE_COUNT];
		for (int sample = 0; sample < SAMPLE_COUNT; ++sample)
		{
			FastUIRangeDataECSList list = createRangeSortList(count);
			long begin = Stopwatch.GetTimestamp();
			if (easyECS)
			{
				list.SortByStart();
			}
			else
			{
				list.SortFast();
			}
			long end = Stopwatch.GetTimestamp();
			samples[sample] = ticksToMicroseconds(end - begin);
			list.Dispose();
		}
		Array.Sort(samples);
		return samples[SAMPLE_COUNT >> 1];
	}
	private static bool passSortGate(double fast, double easyECS)
	{
		return easyECS <= fast * 1.05;
	}
	private static string formatSort(string name, double fast, double easyECS, bool gate)
	{
		double ratio = fast > 0.0 ? easyECS / fast : 0.0;
		return "[V55.1 ECS Container SortPerf] " + name + " | SortFast:" + fast.ToString("F3") + " us | EasyECS:" + easyECS.ToString("F3") + " us | EasyECS/Fast:" + ratio.ToString("F3") + "x | Gate:" + gate;
	}
	private static double ticksToMicroseconds(long ticks)
	{
		return ticks * 1000000.0 / Stopwatch.Frequency;
	}
}
