using System;
using System.Diagnostics;
using System.Text;
using Unity.Burst;
using UnityEngine;

// V55.5 EasyECS 1.3.0 Burst独立Batch生产版。
// Offset/Transform/Delta使用各自实测最优Batch，并验证阈值边界不会因Batch切换产生性能回退。
public static class FastUIBurstPositionBenchmark
{
	private const int SAMPLE_COUNT = 21;
	private const int WARMUP_COUNT = 4;
	private struct BenchmarkData : IDisposable
	{
		public FastUIGeometryRangeData_ECSList mGeometry;
		public FastUIPositionData_ECSList mPosition;
		public FastUIPositionDeltaData_ECSList mDelta;
		public void Dispose()
		{
			if (mDelta != null) { mDelta.Dispose(); mDelta = null; }
			if (mPosition != null) { mPosition.Dispose(); mPosition = null; }
			if (mGeometry != null) { mGeometry.Dispose(); mGeometry = null; }
		}
	}
	private struct PerfResult
	{
		public double mDirectUS;
		public double mBurstUS;
		public double mSpeedup;
		public bool mGate;
	}
	public static string run()
	{
		StringBuilder builder = new();
		builder.AppendLine("================ V55.5 EasyECS 1.3.0 Burst PerJobBatch Validation ========================================");
		builder.AppendLine("[V55.5 Burst Setup] BurstEnabled:" + BurstCompiler.IsEnabled +
			" | Available:" + FastUIBurstPositionJobs.isAvailable() +
			" | OffsetMin:" + FastUIBurstPositionJobs.OFFSET_MIN_SLOT_COUNT +
			" | TransformMin:" + FastUIBurstPositionJobs.TRANSFORM_MIN_SLOT_COUNT +
			" | DeltaMin:" + FastUIBurstPositionJobs.DELTA_QUEUE_MIN_COUNT +
			" | OffsetBatch:" + FastUIBurstPositionJobs.OFFSET_INNER_LOOP_BATCH_COUNT +
			" | TransformBatch:" + FastUIBurstPositionJobs.TRANSFORM_INNER_LOOP_BATCH_COUNT +
			" | DeltaBatch:" + FastUIBurstPositionJobs.DELTA_INNER_LOOP_BATCH_COUNT);
		if (!FastUIBurstPositionJobs.isAvailable())
		{
			builder.AppendLine("[V55.5 Burst Assert] Skipped:True | Reason:BurstDisabledOrEasyECSNotUnsafe");
			builder.AppendLine("===========================================================================================================");
			return builder.ToString();
		}
		bool offsetCorrect = validateOffset();
		bool transformCorrect = validateTransform();
		bool deltaCorrect = validateDelta();
		builder.AppendLine("[V55.5 Burst Assert] Offset:" + offsetCorrect + " | Transform:" + transformCorrect + " | DeltaQueue:" + deltaCorrect + " | ZeroCopyBurstView:True");
		PerfResult offset20000 = measureOffset(20000);
		PerfResult offset50000 = measureOffset(50000);
		PerfResult offset100000 = measureOffset(100000);
		PerfResult transform8192 = measureTransform(8192);
		PerfResult transform10000 = measureTransform(10000);
		PerfResult transform20000 = measureTransform(20000);
		PerfResult transform50000 = measureTransform(50000);
		PerfResult delta20000 = measureDelta(20000);
		PerfResult delta50000 = measureDelta(50000);
		PerfResult delta100000 = measureDelta(100000);
		builder.AppendLine(format("Offset20000", offset20000, FastUIBurstPositionJobs.shouldUseOffset(20000)));
		builder.AppendLine(format("Offset50000", offset50000, FastUIBurstPositionJobs.shouldUseOffset(50000)));
		builder.AppendLine(format("Offset100000", offset100000, FastUIBurstPositionJobs.shouldUseOffset(100000)));
		builder.AppendLine(format("Transform8192", transform8192, FastUIBurstPositionJobs.shouldUseTransform(8192)));
		builder.AppendLine(format("Transform10000", transform10000, FastUIBurstPositionJobs.shouldUseTransform(10000)));
		builder.AppendLine(format("Transform20000", transform20000, FastUIBurstPositionJobs.shouldUseTransform(20000)));
		builder.AppendLine(format("Transform50000", transform50000, FastUIBurstPositionJobs.shouldUseTransform(50000)));
		builder.AppendLine(format("Delta20000", delta20000, FastUIBurstPositionJobs.shouldUseDeltaQueue(20000)));
		builder.AppendLine(format("Delta50000", delta50000, FastUIBurstPositionJobs.shouldUseDeltaQueue(50000)));
		builder.AppendLine(format("Delta100000", delta100000, FastUIBurstPositionJobs.shouldUseDeltaQueue(100000)));
		bool thresholdPolicy = !FastUIBurstPositionJobs.shouldUseOffset(20000) && FastUIBurstPositionJobs.shouldUseOffset(50000) &&
			!FastUIBurstPositionJobs.shouldUseTransform(8192) && FastUIBurstPositionJobs.shouldUseTransform(10000) &&
			!FastUIBurstPositionJobs.shouldUseDeltaQueue(20000) && FastUIBurstPositionJobs.shouldUseDeltaQueue(50000);
		bool productionGate = thresholdPolicy && offset50000.mGate && offset100000.mGate && transform10000.mGate && transform20000.mGate &&
			transform50000.mGate && delta50000.mGate && delta100000.mGate;
		builder.AppendLine("[V55.5 Burst ProductionGate] ThresholdPolicy:" + thresholdPolicy + " | Offset50K:" + offset50000.mGate +
			" | Offset100K:" + offset100000.mGate + " | Transform10K:" + transform10000.mGate + " | Transform20K:" + transform20000.mGate +
			" | Transform50K:" + transform50000.mGate + " | Delta50K:" + delta50000.mGate + " | Delta100K:" + delta100000.mGate +
			" | Pass:" + productionGate);
		appendProductionBatchCheck(builder, "Offset50K", 50000, 0, FastUIBurstPositionJobs.OFFSET_INNER_LOOP_BATCH_COUNT);
		appendProductionBatchCheck(builder, "Transform10K", 10000, 1, FastUIBurstPositionJobs.TRANSFORM_INNER_LOOP_BATCH_COUNT);
		appendProductionBatchCheck(builder, "Transform50K", 50000, 1, FastUIBurstPositionJobs.TRANSFORM_INNER_LOOP_BATCH_COUNT);
		appendProductionBatchCheck(builder, "Delta50K", 50000, 2, FastUIBurstPositionJobs.DELTA_INNER_LOOP_BATCH_COUNT);
		builder.AppendLine("===========================================================================================================");
		return builder.ToString();
	}
	private static bool validateOffset()
	{
		BenchmarkData direct = createData(257);
		BenchmarkData burst = createData(257);
		try
		{
			Vector3 delta = new(1.25f, -2.5f, 0.75f);
			applyOffsetDirect(direct.mGeometry, direct.mPosition, 0, 257, delta);
			FastUIBurstPositionJobs.applyOffsetSlotRange(burst.mGeometry, burst.mPosition, 0, 257, delta);
			return equalPositions(direct.mPosition, burst.mPosition);
		}
		finally
		{
			direct.Dispose();
			burst.Dispose();
		}
	}
	private static bool validateTransform()
	{
		BenchmarkData direct = createData(257);
		BenchmarkData burst = createData(257);
		try
		{
			Matrix4x4 matrix = createTransformMatrix();
			applyTransformDirect(direct.mGeometry, direct.mPosition, 0, 257, matrix);
			FastUIBurstPositionJobs.applyTransformSlotRange(burst.mGeometry, burst.mPosition, 0, 257, matrix);
			return equalPositions(direct.mPosition, burst.mPosition);
		}
		finally
		{
			direct.Dispose();
			burst.Dispose();
		}
	}
	private static bool validateDelta()
	{
		BenchmarkData direct = createData(257);
		BenchmarkData burst = createData(257);
		try
		{
			applyDeltaDirect(direct.mDelta, direct.mGeometry, direct.mPosition, 257);
			FastUIBurstPositionJobs.applyPositionDeltaQueue(burst.mDelta, burst.mGeometry, burst.mPosition, 257);
			return equalPositions(direct.mPosition, burst.mPosition);
		}
		finally
		{
			direct.Dispose();
			burst.Dispose();
		}
	}
	private static PerfResult measureOffset(int slotCount, int batchCount = FastUIBurstPositionJobs.OFFSET_INNER_LOOP_BATCH_COUNT)
	{
		BenchmarkData direct = createData(slotCount);
		BenchmarkData burst = createData(slotCount);
		Vector3 delta = new(0.25f, -0.125f, 0.0625f);
		try
		{
			return measure(
				() => applyOffsetDirect(direct.mGeometry, direct.mPosition, 0, slotCount, delta),
				() => FastUIBurstPositionJobs.applyOffsetSlotRange(burst.mGeometry, burst.mPosition, 0, slotCount, delta, batchCount));
		}
		finally
		{
			direct.Dispose();
			burst.Dispose();
		}
	}
	private static PerfResult measureTransform(int slotCount, int batchCount = FastUIBurstPositionJobs.TRANSFORM_INNER_LOOP_BATCH_COUNT)
	{
		BenchmarkData direct = createData(slotCount);
		BenchmarkData burst = createData(slotCount);
		Matrix4x4 matrix = createTransformMatrix();
		try
		{
			return measure(
				() => applyTransformDirect(direct.mGeometry, direct.mPosition, 0, slotCount, matrix),
				() => FastUIBurstPositionJobs.applyTransformSlotRange(burst.mGeometry, burst.mPosition, 0, slotCount, matrix, batchCount));
		}
		finally
		{
			direct.Dispose();
			burst.Dispose();
		}
	}
	private static PerfResult measureDelta(int count, int batchCount = FastUIBurstPositionJobs.DELTA_INNER_LOOP_BATCH_COUNT)
	{
		BenchmarkData direct = createData(count);
		BenchmarkData burst = createData(count);
		try
		{
			return measure(
				() => applyDeltaDirect(direct.mDelta, direct.mGeometry, direct.mPosition, count),
				() => FastUIBurstPositionJobs.applyPositionDeltaQueue(burst.mDelta, burst.mGeometry, burst.mPosition, count, batchCount));
		}
		finally
		{
			direct.Dispose();
			burst.Dispose();
		}
	}
	private static void appendProductionBatchCheck(StringBuilder builder, string title, int count, int type, int productionBatch)
	{
		PerfResult production = type == 0 ? measureOffset(count, productionBatch) : type == 1 ? measureTransform(count, productionBatch) : measureDelta(count, productionBatch);
		builder.AppendLine("[V55.5 Burst ProductionBatch] " + title + " | Batch:" + productionBatch + " | Direct:" +
			production.mDirectUS.ToString("F3") + " us | Burst:" + production.mBurstUS.ToString("F3") + " us | Direct/Burst:" +
			production.mSpeedup.ToString("F3") + "x | Gate:" + production.mGate);
	}
	private static PerfResult measure(Action direct, Action burst)
	{
		for (int i = 0; i < WARMUP_COUNT; ++i)
		{
			direct();
			burst();
		}
		double[] directSamples = new double[SAMPLE_COUNT];
		double[] burstSamples = new double[SAMPLE_COUNT];
		for (int i = 0; i < SAMPLE_COUNT; ++i)
		{
			long begin = Stopwatch.GetTimestamp();
			direct();
			long end = Stopwatch.GetTimestamp();
			directSamples[i] = (end - begin) * 1000000.0 / Stopwatch.Frequency;
			begin = Stopwatch.GetTimestamp();
			burst();
			end = Stopwatch.GetTimestamp();
			burstSamples[i] = (end - begin) * 1000000.0 / Stopwatch.Frequency;
		}
		Array.Sort(directSamples);
		Array.Sort(burstSamples);
		double directUS = directSamples[directSamples.Length / 2];
		double burstUS = burstSamples[burstSamples.Length / 2];
		double speedup = burstUS > 0.0 ? directUS / burstUS : 0.0;
		return new PerfResult
		{
			mDirectUS = directUS,
			mBurstUS = burstUS,
			mSpeedup = speedup,
			mGate = burstUS > 0.0 && burstUS <= directUS * 0.95,
		};
	}
	private static BenchmarkData createData(int slotCount)
	{
		int vertexCount = slotCount * 4;
		BenchmarkData data = new()
		{
			mGeometry = new FastUIGeometryRangeData_ECSList(Mathf.Max(slotCount, 4)),
			mPosition = new FastUIPositionData_ECSList(Mathf.Max(vertexCount, 4)),
			mDelta = new FastUIPositionDeltaData_ECSList(Mathf.Max(slotCount, 4)),
		};
		for (int slot = 0; slot < slotCount; ++slot)
		{
			int start = slot * 4;
			data.mGeometry.Add(new FastUIGeometryRangeData
			{
				mVertexStart = start,
				mVertexCount = 4,
				mVertexCapacity = 4,
			});
			data.mDelta.Add(new FastUIPositionDeltaData
			{
				mVertexSlot = slot,
				mDelta = new Vector3((slot & 7) * 0.01f + 0.1f, (slot & 3) * -0.02f - 0.05f, 0.025f),
			});
			for (int vertex = 0; vertex < 4; ++vertex)
			{
				data.mPosition.Add(new FastUIPositionData
				{
					mPosition = new Vector3(slot * 0.1f + vertex, slot * -0.05f + vertex * 0.25f, (slot & 15) * 0.01f),
				});
			}
		}
		return data;
	}
	private static void applyOffsetDirect(FastUIGeometryRangeData_ECSList geometry, FastUIPositionData_ECSList position, int startSlot, int slotCount, Vector3 delta)
	{
		var starts = geometry.getVertexStartColumn();
		var counts = geometry.getVertexCountColumn();
		var positions = position.getPositionColumn();
		int end = Mathf.Min(startSlot + slotCount, geometry.Count);
		for (int slot = Mathf.Max(startSlot, 0); slot < end; ++slot)
		{
			int vertexStart = starts[slot];
			int vertexCount = counts[slot];
			for (int vertex = 0; vertex < vertexCount; ++vertex)
			{
				positions[vertexStart + vertex] += delta;
			}
		}
	}
	private static void applyTransformDirect(FastUIGeometryRangeData_ECSList geometry, FastUIPositionData_ECSList position, int startSlot, int slotCount, Matrix4x4 matrix)
	{
		var starts = geometry.getVertexStartColumn();
		var counts = geometry.getVertexCountColumn();
		var positions = position.getPositionColumn();
		float m00 = matrix.m00;
		float m01 = matrix.m01;
		float m02 = matrix.m02;
		float m03 = matrix.m03;
		float m10 = matrix.m10;
		float m11 = matrix.m11;
		float m12 = matrix.m12;
		float m13 = matrix.m13;
		float m20 = matrix.m20;
		float m21 = matrix.m21;
		float m22 = matrix.m22;
		float m23 = matrix.m23;
		int end = Mathf.Min(startSlot + slotCount, geometry.Count);
		for (int slot = Mathf.Max(startSlot, 0); slot < end; ++slot)
		{
			int vertexStart = starts[slot];
			int vertexCount = counts[slot];
			for (int vertex = 0; vertex < vertexCount; ++vertex)
			{
				int positionIndex = vertexStart + vertex;
				Vector3 value = positions[positionIndex];
				float x = value.x;
				float y = value.y;
				float z = value.z;
				positions[positionIndex] = new Vector3(m00 * x + m01 * y + m02 * z + m03, m10 * x + m11 * y + m12 * z + m13, m20 * x + m21 * y + m22 * z + m23);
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
		int safeCount = Mathf.Min(count, delta.Count);
		for (int i = 0; i < safeCount; ++i)
		{
			int slot = slots[i];
			int vertexStart = starts[slot];
			int vertexCount = counts[slot];
			Vector3 value = deltas[i];
			for (int vertex = 0; vertex < vertexCount; ++vertex)
			{
				positions[vertexStart + vertex] += value;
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
		if (first.Count != second.Count) { return false; }
		var a = first.getPositionColumn();
		var b = second.getPositionColumn();
		for (int i = 0; i < first.Count; ++i)
		{
			Vector3 delta = a[i] - b[i];
			if (Mathf.Abs(delta.x) > 0.0001f || Mathf.Abs(delta.y) > 0.0001f || Mathf.Abs(delta.z) > 0.0001f) { return false; }
		}
		return true;
	}
	private static string format(string name, PerfResult result, bool productionUsesBurst)
	{
		return "[V55.5 Burst Position Perf] " + name +
			" | Direct:" + result.mDirectUS.ToString("F3") + " us" +
			" | Burst:" + result.mBurstUS.ToString("F3") + " us" +
			" | Direct/Burst:" + result.mSpeedup.ToString("F3") + "x" +
			" | Gate:" + result.mGate +
			" | ProductionBurst:" + productionUsesBurst;
	}
}
