using System;
using System.Diagnostics;
using System.Text;
using Unity.Burst;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Jobs.LowLevel.Unsafe;
using UnityEngine;

// 按计算类型验证EasyECS Burst Position独立阈值。
// 固定Chunk1024可以保留，但统一阈值不成立：Transform较早进入并行收益区，Offset/Delta需要更大规模，因此分别验证20K/2K/15K生产阈值。
public static class FastUIBurstPositionBenchmark
{
	private const int SAMPLE_COUNT = 15;
	private const int TUNING_SAMPLE_COUNT = 15;
	private const int WARMUP_COUNT = 3;
	private enum TestKind { Offset, Transform, Delta }
	private struct BenchmarkData : IDisposable
	{
		public FastUIGeometryRangeData_ECSList mGeometry;
		public FastUIPositionData_ECSList mPosition;
		public FastUIPositionDeltaData_ECSList mDelta;
		public void Dispose()
		{
			if (mDelta != null)
			{
				mDelta.Dispose();
				mDelta = null;
			}
			if (mPosition != null)
			{
				mPosition.Dispose();
				mPosition = null;
			}
			if (mGeometry != null)
			{
				mGeometry.Dispose();
				mGeometry = null;
			}
		}
	}
	private struct MeasureStats
	{
		public double mMedian;
		public double mMin;
		public double mMax;
		public double getSpreadPercent() { return mMedian > 0.0 ? (mMax - mMin) * 100.0 / mMedian : 0.0; }
	}
	private struct ComparisonResult
	{
		public MeasureStats mDirect;
		public MeasureStats mSingle;
		public MeasureStats mChunk;
	}
	[BurstCompile(OptimizeFor = OptimizeFor.Performance)]
	private unsafe struct OffsetSingleJob : IJob
	{
		[NativeDisableUnsafePtrRestriction] public FastUIGeometryRangeData_ECSList.BurstView mGeometry;
		[NativeDisableUnsafePtrRestriction] public FastUIPositionData_ECSList.BurstView mPosition;
		public int mCount;
		public float mX;
		public float mY;
		public float mZ;
		public void Execute()
		{
			for (int slot = 0; slot < mCount; ++slot)
			{
				int start = mGeometry.mVertexStart[slot];
				int end = start + mGeometry.mVertexCount[slot];
				for (int i = start; i < end; ++i)
				{
					Vector3 value = mPosition.mPosition[i];
					value.x += mX;
					value.y += mY;
					value.z += mZ;
					mPosition.mPosition[i] = value;
				}
			}
		}
	}
	[BurstCompile(OptimizeFor = OptimizeFor.Performance)]
	private unsafe struct TransformSingleJob : IJob
	{
		[NativeDisableUnsafePtrRestriction] public FastUIGeometryRangeData_ECSList.BurstView mGeometry;
		[NativeDisableUnsafePtrRestriction] public FastUIPositionData_ECSList.BurstView mPosition;
		public int mCount;
		public float m00, m01, m02, m03, m10, m11, m12, m13, m20, m21, m22, m23;
		public void Execute()
		{
			for (int slot = 0; slot < mCount; ++slot)
			{
				int start = mGeometry.mVertexStart[slot];
				int end = start + mGeometry.mVertexCount[slot];
				for (int i = start; i < end; ++i)
				{
					Vector3 value = mPosition.mPosition[i];
					float x = value.x;
					float y = value.y;
					float z = value.z;
					value.x = m00 * x + m01 * y + m02 * z + m03;
					value.y = m10 * x + m11 * y + m12 * z + m13;
					value.z = m20 * x + m21 * y + m22 * z + m23;
					mPosition.mPosition[i] = value;
				}
			}
		}
	}
	[BurstCompile(OptimizeFor = OptimizeFor.Performance)]
	private unsafe struct DeltaSingleJob : IJob
	{
		[NativeDisableUnsafePtrRestriction] public FastUIPositionDeltaData_ECSList.BurstView mDelta;
		[NativeDisableUnsafePtrRestriction] public FastUIGeometryRangeData_ECSList.BurstView mGeometry;
		[NativeDisableUnsafePtrRestriction] public FastUIPositionData_ECSList.BurstView mPosition;
		public int mCount;
		public void Execute()
		{
			for (int index = 0; index < mCount; ++index)
			{
				int slot = mDelta.mVertexSlot[index];
				int start = mGeometry.mVertexStart[slot];
				int end = start + mGeometry.mVertexCount[slot];
				Vector3 delta = mDelta.mDelta[index];
				for (int i = start; i < end; ++i)
				{
					Vector3 value = mPosition.mPosition[i];
					value.x += delta.x;
					value.y += delta.y;
					value.z += delta.z;
					mPosition.mPosition[i] = value;
				}
			}
		}
	}
	[BurstCompile(OptimizeFor = OptimizeFor.Performance)]
	private unsafe struct OffsetChunkJob : IJobParallelFor
	{
		[NativeDisableUnsafePtrRestriction] public FastUIGeometryRangeData_ECSList.BurstView mGeometry;
		[NativeDisableUnsafePtrRestriction] public FastUIPositionData_ECSList.BurstView mPosition;
		public int mCount;
		public int mChunkSize;
		public float mX;
		public float mY;
		public float mZ;
		public void Execute(int chunkIndex)
		{
			mGeometry.GetChunkRange(chunkIndex, mChunkSize, out int start, out int count);
			int endSlot = start + count;
			if (endSlot > mCount)
			{
				endSlot = mCount;
			}
			for (int slot = start; slot < endSlot; ++slot)
			{
				int vertexStart = mGeometry.mVertexStart[slot];
				int end = vertexStart + mGeometry.mVertexCount[slot];
				for (int i = vertexStart; i < end; ++i)
				{
					Vector3 value = mPosition.mPosition[i];
					value.x += mX;
					value.y += mY;
					value.z += mZ;
					mPosition.mPosition[i] = value;
				}
			}
		}
	}
	[BurstCompile(OptimizeFor = OptimizeFor.Performance)]
	private unsafe struct TransformChunkJob : IJobParallelFor
	{
		[NativeDisableUnsafePtrRestriction] public FastUIGeometryRangeData_ECSList.BurstView mGeometry;
		[NativeDisableUnsafePtrRestriction] public FastUIPositionData_ECSList.BurstView mPosition;
		public int mCount;
		public int mChunkSize;
		public float m00, m01, m02, m03, m10, m11, m12, m13, m20, m21, m22, m23;
		public void Execute(int chunkIndex)
		{
			mGeometry.GetChunkRange(chunkIndex, mChunkSize, out int start, out int count);
			int endSlot = start + count;
			if (endSlot > mCount)
			{
				endSlot = mCount;
			}
			for (int slot = start; slot < endSlot; ++slot)
			{
				int vertexStart = mGeometry.mVertexStart[slot];
				int end = vertexStart + mGeometry.mVertexCount[slot];
				for (int i = vertexStart; i < end; ++i)
				{
					Vector3 value = mPosition.mPosition[i];
					float x = value.x;
					float y = value.y;
					float z = value.z;
					value.x = m00 * x + m01 * y + m02 * z + m03;
					value.y = m10 * x + m11 * y + m12 * z + m13;
					value.z = m20 * x + m21 * y + m22 * z + m23;
					mPosition.mPosition[i] = value;
				}
			}
		}
	}
	[BurstCompile(OptimizeFor = OptimizeFor.Performance)]
	private unsafe struct DeltaChunkJob : IJobParallelFor
	{
		[NativeDisableUnsafePtrRestriction] public FastUIPositionDeltaData_ECSList.BurstView mDelta;
		[NativeDisableUnsafePtrRestriction] public FastUIGeometryRangeData_ECSList.BurstView mGeometry;
		[NativeDisableUnsafePtrRestriction] public FastUIPositionData_ECSList.BurstView mPosition;
		public int mCount;
		public int mChunkSize;
		public void Execute(int chunkIndex)
		{
			mDelta.GetChunkRange(chunkIndex, mChunkSize, out int start, out int count);
			int endIndex = start + count;
			if (endIndex > mCount)
			{
				endIndex = mCount;
			}
			for (int index = start; index < endIndex; ++index)
			{
				int slot = mDelta.mVertexSlot[index];
				int vertexStart = mGeometry.mVertexStart[slot];
				int end = vertexStart + mGeometry.mVertexCount[slot];
				Vector3 delta = mDelta.mDelta[index];
				for (int i = vertexStart; i < end; ++i)
				{
					Vector3 value = mPosition.mPosition[i];
					value.x += delta.x;
					value.y += delta.y;
					value.z += delta.z;
					mPosition.mPosition[i] = value;
				}
			}
		}
	}
	public static string run()
	{
		StringBuilder builder = new();
		int workerCount = Mathf.Max(JobsUtility.JobWorkerCount, 1);
		builder.AppendLine("================ EasyECS Burst Position Threshold Calibration =========================================");
		builder.AppendLine("[Burst Position Setup] BurstEnabled:" + BurstCompiler.IsEnabled + " | Available:" + FastUIBurstPositionJobs.isAvailable() + " | WorkerCount:" + workerCount + " | OffsetMin:" + FastUIBurstPositionJobs.OFFSET_MIN_SLOT_COUNT + " | TransformMin:" + FastUIBurstPositionJobs.TRANSFORM_MIN_SLOT_COUNT + " | DeltaMin:" + FastUIBurstPositionJobs.DELTA_QUEUE_MIN_COUNT + " | Chunk:" + FastUIBurstPositionJobs.PRODUCTION_CHUNK_SIZE + " | OuterBatch:" + FastUIBurstPositionJobs.PARALLEL_OUTER_BATCH_COUNT + " | Samples:" + SAMPLE_COUNT + "/" + TUNING_SAMPLE_COUNT);
		if (!FastUIBurstPositionJobs.isAvailable())
		{
			builder.AppendLine("[Burst Position Assert] Skipped:True | Reason:BurstDisabledOrEasyECSNotUnsafe");
			builder.AppendLine("==========================================================================================================");
			return builder.ToString();
		}
		builder.AppendLine("[Burst Position Correctness] Offset:" + validate(TestKind.Offset) + " | Transform:" + validate(TestKind.Transform) + " | Delta:" + validate(TestKind.Delta));
		int[] counts = { 1000, 1500, 2000, 3000, 4000, 5000, 7500, 10000, 12500, 15000, 17500, 20000, 30000, 50000, 100000 };
		for (int i = 0; i < counts.Length; ++i)
		{
			appendComparison(builder, TestKind.Offset, counts[i], 4);
			appendComparison(builder, TestKind.Transform, counts[i], 4);
			appendComparison(builder, TestKind.Delta, counts[i], 4);
		}
		int[] sweepCounts = { 5000, 10000, 20000, 100000, 500000, 1000000 };
		for (int i = 0; i < sweepCounts.Length; ++i)
		{
			appendChunkSweep(builder, TestKind.Offset, sweepCounts[i], 4);
			appendChunkSweep(builder, TestKind.Transform, sweepCounts[i], 4);
			appendChunkSweep(builder, TestKind.Delta, sweepCounts[i], 4);
		}
		appendOuterBatchSweep(builder, TestKind.Offset, 100000, 4);
		appendOuterBatchSweep(builder, TestKind.Transform, 100000, 4);
		appendOuterBatchSweep(builder, TestKind.Delta, 100000, 4);
		appendWorkload(builder, 100000, 4);
		appendWorkload(builder, 100000, 16);
		appendWorkload(builder, 100000, 64);
		builder.AppendLine("==========================================================================================================");
		return builder.ToString();
	}
	private static bool validate(TestKind kind)
	{
		BenchmarkData direct = createData(257, 4);
		BenchmarkData single = createData(257, 4);
		BenchmarkData chunk = createData(257, 4);
		try
		{
			runDirect(kind, direct, 257);
			runSingle(kind, single, 257);
			runChunk(kind, chunk, 257, 64, 1);
			return equalPositions(direct.mPosition, single.mPosition) && equalPositions(direct.mPosition, chunk.mPosition);
		}
		finally
		{
			direct.Dispose();
			single.Dispose();
			chunk.Dispose();
		}
	}
	private static void appendComparison(StringBuilder builder, TestKind kind, int count, int verticesPerEntity)
	{
		BenchmarkData data = createData(count, verticesPerEntity);
		try
		{
			int productionChunk = FastUIBurstPositionJobs.getProductionChunkSize(count);
			ComparisonResult result = measureComparisonBalanced(kind, data, count, productionChunk);
			bool chunkWinsSingle = result.mChunk.mMedian < result.mSingle.mMedian;
			bool chunkWinsDirect = result.mChunk.mMedian < result.mDirect.mMedian;
			string mode = count >= getProductionMinCount(kind) ? "Chunk" + productionChunk : "Direct";
			builder.AppendLine("[Burst Position Compare] Kind=" + kind + " | Entity=" + count + " | VPE=" + verticesPerEntity + " | ProdChunk=" + productionChunk + " | Jobs=" + FastUIBurstPositionJobs.calculateChunkCount(count, productionChunk) + " | Direct=" + result.mDirect.mMedian.ToString("F3") + "us(" + result.mDirect.getSpreadPercent().ToString("F1") + "%) | Single=" + result.mSingle.mMedian.ToString("F3") + "us(" + result.mSingle.getSpreadPercent().ToString("F1") + "%) | Chunk=" + result.mChunk.mMedian.ToString("F3") + "us(" + result.mChunk.getSpreadPercent().ToString("F1") + "%) | Direct/Chunk=" + ratio(result.mDirect.mMedian, result.mChunk.mMedian).ToString("F3") + "x | Single/Chunk=" + ratio(result.mSingle.mMedian, result.mChunk.mMedian).ToString("F3") + "x | ChunkWinsDirect=" + chunkWinsDirect + " | ChunkWinsSingle=" + chunkWinsSingle + " | ProductionMode=" + mode);
		}
		finally
		{
			data.Dispose();
		}
	}
	private static int getProductionMinCount(TestKind kind)
	{
		if (kind == TestKind.Offset)
		{
			return FastUIBurstPositionJobs.OFFSET_MIN_SLOT_COUNT;
		}
		if (kind == TestKind.Transform)
		{
			return FastUIBurstPositionJobs.TRANSFORM_MIN_SLOT_COUNT;
		}
		return FastUIBurstPositionJobs.DELTA_QUEUE_MIN_COUNT;
	}
	private static ComparisonResult measureComparisonBalanced(TestKind kind, BenchmarkData data, int count, int chunkSize)
	{
		for (int i = 0; i < WARMUP_COUNT; ++i)
		{
			runDirect(kind, data, count);
			runSingle(kind, data, count);
			runChunk(kind, data, count, chunkSize, 1);
		}
		double[] direct = new double[SAMPLE_COUNT];
		double[] single = new double[SAMPLE_COUNT];
		double[] chunk = new double[SAMPLE_COUNT];
		for (int round = 0; round < SAMPLE_COUNT; ++round)
		{
			int startMode = round % 3;
			for (int step = 0; step < 3; ++step)
			{
				int mode = (startMode + step) % 3;
				if (mode == 0)
				{
					direct[round] = measureOnce(() => runDirect(kind, data, count));
				}
				else if (mode == 1)
				{
					single[round] = measureOnce(() => runSingle(kind, data, count));
				}
				else
				{
					chunk[round] = measureOnce(() => runChunk(kind, data, count, chunkSize, 1));
				}
			}
		}
		return new ComparisonResult { mDirect = calculateStats(direct), mSingle = calculateStats(single), mChunk = calculateStats(chunk) };
	}
	private static void appendChunkSweep(StringBuilder builder, TestKind kind, int count, int verticesPerEntity)
	{
		BenchmarkData data = createData(count, verticesPerEntity);
		try
		{
			int[] chunks = { 512, 1024, 2048, 4096, 8192, 16384 };
			int productionChunk = FastUIBurstPositionJobs.getProductionChunkSize(count);
			MeasureStats[] stats = measureChunkCandidatesBalanced(kind, data, count, chunks);
			double bestUS = double.MaxValue;
			double secondUS = double.MaxValue;
			int bestChunk = 0;
			double productionUS = 0.0;
			double productionSpread = 0.0;
			StringBuilder values = new();
			for (int i = 0; i < chunks.Length; ++i)
			{
				int chunk = chunks[i];
				double us = stats[i].mMedian;
				if (chunk == productionChunk)
				{
					productionUS = us;
					productionSpread = stats[i].getSpreadPercent();
				}
				if (us < bestUS)
				{
					secondUS = bestUS;
					bestUS = us;
					bestChunk = chunk;
				}
				else if (us < secondUS)
				{
					secondUS = us;
				}
				if (values.Length > 0)
				{
					values.Append(",");
				}
				values.Append(chunk).Append(":").Append(us.ToString("F3")).Append("(").Append(stats[i].getSpreadPercent().ToString("F1")).Append("%)");
			}
			double winnerMargin = secondUS < double.MaxValue && bestUS > 0.0 ? (secondUS - bestUS) * 100.0 / bestUS : 0.0;
			builder.AppendLine("[Burst Position ChunkSweep] Kind=" + kind + " | Entity=" + count + " | VPE=" + verticesPerEntity + " | Values(us,Spread)=" + values);
			builder.AppendLine("[Burst Position ChunkSweepResult] Kind=" + kind + " | Entity=" + count + " | BestChunk=" + bestChunk + " | Best=" + bestUS.ToString("F3") + "us | WinnerMargin=" + winnerMargin.ToString("F1") + "% | ProdChunk=" + productionChunk + " | Prod=" + productionUS.ToString("F3") + "us | ProdSpread=" + productionSpread.ToString("F1") + "% | Prod/Best=" + ratio(productionUS, bestUS).ToString("F3") + "x | NearBest15%=" + (productionUS <= bestUS * 1.15));
		}
		finally
		{
			data.Dispose();
		}
	}
	private static MeasureStats[] measureChunkCandidatesBalanced(TestKind kind, BenchmarkData data, int count, int[] chunks)
	{
		int candidateCount = chunks.Length;
		for (int warmup = 0; warmup < WARMUP_COUNT; ++warmup)
		{
			int start = warmup % candidateCount;
			for (int step = 0; step < candidateCount; ++step)
			{
				int index = (start + step) % candidateCount;
				runChunk(kind, data, count, chunks[index], 1);
			}
		}
		double[][] samples = new double[candidateCount][];
		for (int i = 0; i < candidateCount; ++i)
		{
			samples[i] = new double[TUNING_SAMPLE_COUNT];
		}
		for (int round = 0; round < TUNING_SAMPLE_COUNT; ++round)
		{
			int start = round % candidateCount;
			for (int step = 0; step < candidateCount; ++step)
			{
				int index = (start + step) % candidateCount;
				int chunk = chunks[index];
				samples[index][round] = measureOnce(() => runChunk(kind, data, count, chunk, 1));
			}
		}
		MeasureStats[] result = new MeasureStats[candidateCount];
		for (int i = 0; i < candidateCount; ++i)
		{
			result[i] = calculateStats(samples[i]);
		}
		return result;
	}
	private static void appendOuterBatchSweep(StringBuilder builder, TestKind kind, int count, int verticesPerEntity)
	{
		BenchmarkData data = createData(count, verticesPerEntity);
		try
		{
			int chunkSize = FastUIBurstPositionJobs.getProductionChunkSize(count);
			int[] batches = { 1, 2, 4, 8 };
			double[][] samples = new double[batches.Length][];
			for (int i = 0; i < batches.Length; ++i)
			{
				samples[i] = new double[TUNING_SAMPLE_COUNT];
			}
			for (int warmup = 0; warmup < WARMUP_COUNT; ++warmup)
			{
				for (int step = 0; step < batches.Length; ++step)
				{
					runChunk(kind, data, count, chunkSize, batches[(warmup + step) % batches.Length]);
				}
			}
			for (int round = 0; round < TUNING_SAMPLE_COUNT; ++round)
			{
				int start = round % batches.Length;
				for (int step = 0; step < batches.Length; ++step)
				{
					int index = (start + step) % batches.Length;
					int batch = batches[index];
					samples[index][round] = measureOnce(() => runChunk(kind, data, count, chunkSize, batch));
				}
			}
			double bestUS = double.MaxValue;
			int bestBatch = 1;
			StringBuilder values = new();
			for (int i = 0; i < batches.Length; ++i)
			{
				MeasureStats stat = calculateStats(samples[i]);
				if (stat.mMedian < bestUS)
				{
					bestUS = stat.mMedian;
					bestBatch = batches[i];
				}
				if (values.Length > 0)
				{
					values.Append(",");
				}
				values.Append(batches[i]).Append(":").Append(stat.mMedian.ToString("F3")).Append("(").Append(stat.getSpreadPercent().ToString("F1")).Append("%)");
			}
			builder.AppendLine("[Burst Position OuterBatchSweepResult] Kind=" + kind + " | Entity=" + count + " | Chunk=" + chunkSize + " | Values(us,Spread)=" + values + " | BestOuterBatch=" + bestBatch + " | Best=" + bestUS.ToString("F3") + "us");
		}
		finally
		{
			data.Dispose();
		}
	}
	private static void appendWorkload(StringBuilder builder, int count, int verticesPerEntity)
	{
		BenchmarkData data = createData(count, verticesPerEntity);
		try
		{
			int chunkSize = FastUIBurstPositionJobs.getProductionChunkSize(count);
			for (int i = 0; i < WARMUP_COUNT; ++i)
			{
				runSingle(TestKind.Transform, data, count);
				runChunk(TestKind.Transform, data, count, chunkSize, 1);
			}
			double[] single = new double[TUNING_SAMPLE_COUNT];
			double[] chunk = new double[TUNING_SAMPLE_COUNT];
			for (int round = 0; round < TUNING_SAMPLE_COUNT; ++round)
			{
				if ((round & 1) == 0)
				{
					single[round] = measureOnce(() => runSingle(TestKind.Transform, data, count));
					chunk[round] = measureOnce(() => runChunk(TestKind.Transform, data, count, chunkSize, 1));
				}
				else
				{
					chunk[round] = measureOnce(() => runChunk(TestKind.Transform, data, count, chunkSize, 1));
					single[round] = measureOnce(() => runSingle(TestKind.Transform, data, count));
				}
			}
			MeasureStats singleStat = calculateStats(single);
			MeasureStats chunkStat = calculateStats(chunk);
			builder.AppendLine("[Burst Position Workload] Kind=Transform | Entity=" + count + " | VPE=" + verticesPerEntity + " | Chunk=" + chunkSize + " | Single=" + singleStat.mMedian.ToString("F3") + "us(" + singleStat.getSpreadPercent().ToString("F1") + "%) | ChunkTime=" + chunkStat.mMedian.ToString("F3") + "us(" + chunkStat.getSpreadPercent().ToString("F1") + "%) | Single/Chunk=" + ratio(singleStat.mMedian, chunkStat.mMedian).ToString("F3") + "x | ChunkWins=" + (chunkStat.mMedian < singleStat.mMedian));
		}
		finally
		{
			data.Dispose();
		}
	}
	private static MeasureStats calculateStats(double[] values)
	{
		double[] sorted = (double[])values.Clone();
		Array.Sort(sorted);
		return new MeasureStats { mMedian = sorted[sorted.Length / 2], mMin = sorted[0], mMax = sorted[sorted.Length - 1] };
	}
	private static double measureOnce(Action action)
	{
		long begin = Stopwatch.GetTimestamp();
		action();
		long end = Stopwatch.GetTimestamp();
		return (end - begin) * 1000000.0 / Stopwatch.Frequency;
	}
	private static void runDirect(TestKind kind, BenchmarkData data, int count)
	{
		if (kind == TestKind.Offset)
		{
			applyOffsetDirect(data.mGeometry, data.mPosition, count, new Vector3(0.25f, -0.125f, 0.0625f));
		}
		else if (kind == TestKind.Transform)
		{
			applyTransformDirect(data.mGeometry, data.mPosition, count, createTransformMatrix());
		}
		else
		{
			applyDeltaDirect(data.mDelta, data.mGeometry, data.mPosition, count);
		}
	}
	private static void runSingle(TestKind kind, BenchmarkData data, int count)
	{
		if (kind == TestKind.Offset)
		{
			scheduleOffsetSingle(data, count);
		}
		else if (kind == TestKind.Transform)
		{
			scheduleTransformSingle(data, count);
		}
		else
		{
			scheduleDeltaSingle(data, count);
		}
	}
	private static void runChunk(TestKind kind, BenchmarkData data, int count, int chunkSize, int outerBatch)
	{
		if (kind == TestKind.Offset)
		{
			scheduleOffsetChunk(data, count, chunkSize, outerBatch);
		}
		else if (kind == TestKind.Transform)
		{
			scheduleTransformChunk(data, count, chunkSize, outerBatch);
		}
		else
		{
			scheduleDeltaChunk(data, count, chunkSize, outerBatch);
		}
	}
	private static void scheduleOffsetSingle(BenchmarkData data, int count)
	{
		JobHandle dependency = JobHandle.CombineDependencies(data.mGeometry.GetBurstDependency(), data.mPosition.GetBurstDependency());
		JobHandle handle = new OffsetSingleJob { mGeometry = data.mGeometry.GetBurstView(), mPosition = data.mPosition.GetBurstView(), mCount = count, mX = 0.25f, mY = -0.125f, mZ = 0.0625f }.Schedule(dependency);
		data.mGeometry.RegisterBurstJob(handle);
		data.mPosition.RegisterBurstJob(handle);
		complete(data);
	}
	private static void scheduleTransformSingle(BenchmarkData data, int count)
	{
		Matrix4x4 m = createTransformMatrix();
		JobHandle dependency = JobHandle.CombineDependencies(data.mGeometry.GetBurstDependency(), data.mPosition.GetBurstDependency());
		JobHandle handle = new TransformSingleJob { mGeometry = data.mGeometry.GetBurstView(), mPosition = data.mPosition.GetBurstView(), mCount = count, m00 = m.m00, m01 = m.m01, m02 = m.m02, m03 = m.m03, m10 = m.m10, m11 = m.m11, m12 = m.m12, m13 = m.m13, m20 = m.m20, m21 = m.m21, m22 = m.m22, m23 = m.m23 }.Schedule(dependency);
		data.mGeometry.RegisterBurstJob(handle);
		data.mPosition.RegisterBurstJob(handle);
		complete(data);
	}
	private static void scheduleDeltaSingle(BenchmarkData data, int count)
	{
		JobHandle dependency = JobHandle.CombineDependencies(data.mDelta.GetBurstDependency(), data.mGeometry.GetBurstDependency());
		dependency = JobHandle.CombineDependencies(dependency, data.mPosition.GetBurstDependency());
		JobHandle handle = new DeltaSingleJob { mDelta = data.mDelta.GetBurstView(), mGeometry = data.mGeometry.GetBurstView(), mPosition = data.mPosition.GetBurstView(), mCount = count }.Schedule(dependency);
		data.mDelta.RegisterBurstJob(handle);
		data.mGeometry.RegisterBurstJob(handle);
		data.mPosition.RegisterBurstJob(handle);
		complete(data);
	}
	private static void scheduleOffsetChunk(BenchmarkData data, int count, int chunkSize, int outerBatch)
	{
		int chunkCount = FastUIBurstPositionJobs.calculateChunkCount(count, chunkSize);
		JobHandle dependency = JobHandle.CombineDependencies(data.mGeometry.GetBurstDependency(), data.mPosition.GetBurstDependency());
		JobHandle handle = new OffsetChunkJob { mGeometry = data.mGeometry.GetBurstView(), mPosition = data.mPosition.GetBurstView(), mCount = count, mChunkSize = chunkSize, mX = 0.25f, mY = -0.125f, mZ = 0.0625f }.Schedule(chunkCount, Mathf.Max(outerBatch, 1), dependency);
		data.mGeometry.RegisterBurstJob(handle);
		data.mPosition.RegisterBurstJob(handle);
		complete(data);
	}
	private static void scheduleTransformChunk(BenchmarkData data, int count, int chunkSize, int outerBatch)
	{
		Matrix4x4 m = createTransformMatrix();
		int chunkCount = FastUIBurstPositionJobs.calculateChunkCount(count, chunkSize);
		JobHandle dependency = JobHandle.CombineDependencies(data.mGeometry.GetBurstDependency(), data.mPosition.GetBurstDependency());
		JobHandle handle = new TransformChunkJob { mGeometry = data.mGeometry.GetBurstView(), mPosition = data.mPosition.GetBurstView(), mCount = count, mChunkSize = chunkSize, m00 = m.m00, m01 = m.m01, m02 = m.m02, m03 = m.m03, m10 = m.m10, m11 = m.m11, m12 = m.m12, m13 = m.m13, m20 = m.m20, m21 = m.m21, m22 = m.m22, m23 = m.m23 }.Schedule(chunkCount, Mathf.Max(outerBatch, 1), dependency);
		data.mGeometry.RegisterBurstJob(handle);
		data.mPosition.RegisterBurstJob(handle);
		complete(data);
	}
	private static void scheduleDeltaChunk(BenchmarkData data, int count, int chunkSize, int outerBatch)
	{
		int chunkCount = FastUIBurstPositionJobs.calculateChunkCount(count, chunkSize);
		JobHandle dependency = JobHandle.CombineDependencies(data.mDelta.GetBurstDependency(), data.mGeometry.GetBurstDependency());
		dependency = JobHandle.CombineDependencies(dependency, data.mPosition.GetBurstDependency());
		JobHandle handle = new DeltaChunkJob { mDelta = data.mDelta.GetBurstView(), mGeometry = data.mGeometry.GetBurstView(), mPosition = data.mPosition.GetBurstView(), mCount = count, mChunkSize = chunkSize }.Schedule(chunkCount, Mathf.Max(outerBatch, 1), dependency);
		data.mDelta.RegisterBurstJob(handle);
		data.mGeometry.RegisterBurstJob(handle);
		data.mPosition.RegisterBurstJob(handle);
		complete(data);
	}
	private static void complete(BenchmarkData data)
	{
		data.mPosition.CompleteBurstJobs();
		data.mGeometry.CompleteBurstJobs();
		data.mDelta.CompleteBurstJobs();
	}
	private static BenchmarkData createData(int slotCount, int verticesPerSlot)
	{
		int vertexCount = slotCount * verticesPerSlot;
		BenchmarkData data = new() { mGeometry = new FastUIGeometryRangeData_ECSList(Mathf.Max(slotCount, 4)), mPosition = new FastUIPositionData_ECSList(Mathf.Max(vertexCount, 4)), mDelta = new FastUIPositionDeltaData_ECSList(Mathf.Max(slotCount, 4)) };
		for (int slot = 0; slot < slotCount; ++slot)
		{
			int start = slot * verticesPerSlot;
			data.mGeometry.Add(new FastUIGeometryRangeData { mVertexStart = start, mVertexCount = verticesPerSlot, mVertexCapacity = verticesPerSlot });
			data.mDelta.Add(new FastUIPositionDeltaData { mVertexSlot = slot, mDelta = new Vector3((slot & 7) * 0.01f + 0.1f, (slot & 3) * -0.02f - 0.05f, 0.025f) });
			for (int vertex = 0; vertex < verticesPerSlot; ++vertex)
			{
				data.mPosition.Add(new FastUIPositionData { mPosition = new Vector3(slot * 0.1f + vertex, slot * -0.05f + vertex * 0.25f, (slot & 15) * 0.01f) });
			}
		}
		return data;
	}
	private static void applyOffsetDirect(FastUIGeometryRangeData_ECSList geometry, FastUIPositionData_ECSList position, int count, Vector3 delta)
	{
		var starts = geometry.getVertexStartColumn();
		var counts = geometry.getVertexCountColumn();
		var positions = position.getPositionColumn();
		for (int slot = 0; slot < count; ++slot)
		{
			int start = starts[slot];
			int end = start + counts[slot];
			for (int i = start; i < end; ++i)
			{
				positions[i] += delta;
			}
		}
	}
	private static void applyTransformDirect(FastUIGeometryRangeData_ECSList geometry, FastUIPositionData_ECSList position, int count, Matrix4x4 matrix)
	{
		var starts = geometry.getVertexStartColumn();
		var counts = geometry.getVertexCountColumn();
		var positions = position.getPositionColumn();
		float m00 = matrix.m00, m01 = matrix.m01, m02 = matrix.m02, m03 = matrix.m03, m10 = matrix.m10, m11 = matrix.m11, m12 = matrix.m12, m13 = matrix.m13, m20 = matrix.m20, m21 = matrix.m21, m22 = matrix.m22, m23 = matrix.m23;
		for (int slot = 0; slot < count; ++slot)
		{
			int start = starts[slot];
			int end = start + counts[slot];
			for (int i = start; i < end; ++i)
			{
				Vector3 value = positions[i];
				float x = value.x, y = value.y, z = value.z;
				value.x = m00 * x + m01 * y + m02 * z + m03;
				value.y = m10 * x + m11 * y + m12 * z + m13;
				value.z = m20 * x + m21 * y + m22 * z + m23;
				positions[i] = value;
			}
		}
	}
	private static void applyDeltaDirect(FastUIPositionDeltaData_ECSList delta, FastUIGeometryRangeData_ECSList geometry, FastUIPositionData_ECSList position, int count)
	{
		var slots = delta.getVertexSlotColumn();
		var deltas = delta.getDeltaColumn();
		var starts = geometry.getVertexStartColumn();
		var counts = geometry.getVertexCountColumn();
		var positions = position.getPositionColumn();
		for (int index = 0; index < count; ++index)
		{
			int slot = slots[index];
			int start = starts[slot];
			int end = start + counts[slot];
			Vector3 value = deltas[index];
			for (int i = start; i < end; ++i)
			{
				positions[i] += value;
			}
		}
	}
	private static Matrix4x4 createTransformMatrix()
	{
		float angle = 0.01f;
		float c = Mathf.Cos(angle);
		float s = Mathf.Sin(angle);
		Matrix4x4 matrix = Matrix4x4.identity;
		matrix.m00 = c;
		matrix.m01 = -s;
		matrix.m03 = 0.01f;
		matrix.m10 = s;
		matrix.m11 = c;
		matrix.m13 = -0.02f;
		matrix.m23 = 0.005f;
		return matrix;
	}
	private static bool equalPositions(FastUIPositionData_ECSList first, FastUIPositionData_ECSList second)
	{
		if (first.Count != second.Count)
		{
			return false;
		}
		var a = first.getPositionColumn();
		var b = second.getPositionColumn();
		for (int i = 0; i < first.Count; ++i)
		{
			Vector3 delta = a[i] - b[i];
			if (Mathf.Abs(delta.x) > 0.0001f || Mathf.Abs(delta.y) > 0.0001f || Mathf.Abs(delta.z) > 0.0001f)
			{
				return false;
			}
		}
		return true;
	}
	private static double ratio(double numerator, double denominator) { return denominator > 0.0 ? numerator / denominator : 0.0; }
}
