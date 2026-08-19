using Unity.Burst;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using UnityEngine;

// EasyECS 1.3.0 BurstView直接处理FastUI原始SoA Column。
// 三类Position计算使用各自实测阈值和BatchSize；小规模继续Direct Column，避免Job固定成本。
public static class FastUIBurstPositionJobs
{
	public const int OFFSET_MIN_SLOT_COUNT = 50000;
	public const int TRANSFORM_MIN_SLOT_COUNT = 10000;
	public const int DELTA_QUEUE_MIN_COUNT = 50000;
	public const int OFFSET_INNER_LOOP_BATCH_COUNT = 256;
	public const int TRANSFORM_INNER_LOOP_BATCH_COUNT = 512;
	public const int DELTA_INNER_LOOP_BATCH_COUNT = 64;
	[BurstCompile]
	private unsafe struct OffsetSlotRangeJob : IJobParallelFor
	{
		[NativeDisableUnsafePtrRestriction] public FastUIGeometryRangeData_ECSList.BurstView mGeometry;
		[NativeDisableUnsafePtrRestriction] public FastUIPositionData_ECSList.BurstView mPosition;
		public int mStartSlot;
		public float mDeltaX;
		public float mDeltaY;
		public float mDeltaZ;
		public void Execute(int index)
		{
			int slot = mStartSlot + index;
			if ((uint)slot >= (uint)mGeometry.Count) { return; }
			int vertexStart = mGeometry.mVertexStart[slot];
			int vertexCount = mGeometry.mVertexCount[slot];
			if (vertexStart < 0 || vertexCount <= 0 || vertexStart + vertexCount > mPosition.Count) { return; }
			for (int vertex = 0; vertex < vertexCount; ++vertex)
			{
				int positionIndex = vertexStart + vertex;
				Vector3 position = mPosition.mPosition[positionIndex];
				position.x += mDeltaX;
				position.y += mDeltaY;
				position.z += mDeltaZ;
				mPosition.mPosition[positionIndex] = position;
			}
		}
	}
	[BurstCompile]
	private unsafe struct TransformSlotRangeJob : IJobParallelFor
	{
		[NativeDisableUnsafePtrRestriction] public FastUIGeometryRangeData_ECSList.BurstView mGeometry;
		[NativeDisableUnsafePtrRestriction] public FastUIPositionData_ECSList.BurstView mPosition;
		public int mStartSlot;
		public float m00;
		public float m01;
		public float m02;
		public float m03;
		public float m10;
		public float m11;
		public float m12;
		public float m13;
		public float m20;
		public float m21;
		public float m22;
		public float m23;
		public void Execute(int index)
		{
			int slot = mStartSlot + index;
			if ((uint)slot >= (uint)mGeometry.Count) { return; }
			int vertexStart = mGeometry.mVertexStart[slot];
			int vertexCount = mGeometry.mVertexCount[slot];
			if (vertexStart < 0 || vertexCount <= 0 || vertexStart + vertexCount > mPosition.Count) { return; }
			for (int vertex = 0; vertex < vertexCount; ++vertex)
			{
				int positionIndex = vertexStart + vertex;
				Vector3 position = mPosition.mPosition[positionIndex];
				float x = position.x;
				float y = position.y;
				float z = position.z;
				position.x = m00 * x + m01 * y + m02 * z + m03;
				position.y = m10 * x + m11 * y + m12 * z + m13;
				position.z = m20 * x + m21 * y + m22 * z + m23;
				mPosition.mPosition[positionIndex] = position;
			}
		}
	}
	[BurstCompile]
	private unsafe struct PositionDeltaQueueJob : IJobParallelFor
	{
		[NativeDisableUnsafePtrRestriction] public FastUIPositionDeltaData_ECSList.BurstView mDelta;
		[NativeDisableUnsafePtrRestriction] public FastUIGeometryRangeData_ECSList.BurstView mGeometry;
		[NativeDisableUnsafePtrRestriction] public FastUIPositionData_ECSList.BurstView mPosition;
		public void Execute(int index)
		{
			if ((uint)index >= (uint)mDelta.Count) { return; }
			int slot = mDelta.mVertexSlot[index];
			if ((uint)slot >= (uint)mGeometry.Count) { return; }
			int vertexStart = mGeometry.mVertexStart[slot];
			int vertexCount = mGeometry.mVertexCount[slot];
			if (vertexStart < 0 || vertexCount <= 0 || vertexStart + vertexCount > mPosition.Count) { return; }
			Vector3 delta = mDelta.mDelta[index];
			for (int vertex = 0; vertex < vertexCount; ++vertex)
			{
				int positionIndex = vertexStart + vertex;
				Vector3 position = mPosition.mPosition[positionIndex];
				position.x += delta.x;
				position.y += delta.y;
				position.z += delta.z;
				mPosition.mPosition[positionIndex] = position;
			}
		}
	}
	public static bool isAvailable()
	{
		return BurstCompiler.IsEnabled && SystemInfo.processorCount > 1 && FastUIPositionData_ECSList.IsUnsafeBackend && FastUIGeometryRangeData_ECSList.IsUnsafeBackend && FastUIPositionDeltaData_ECSList.IsUnsafeBackend;
	}
	public static bool shouldUseOffset(int slotCount) { return slotCount >= OFFSET_MIN_SLOT_COUNT && isAvailable(); }
	public static bool shouldUseTransform(int slotCount) { return slotCount >= TRANSFORM_MIN_SLOT_COUNT && isAvailable(); }
	public static bool shouldUseDeltaQueue(int deltaCount) { return deltaCount >= DELTA_QUEUE_MIN_COUNT && isAvailable(); }
	public static void applyOffsetSlotRange(FastUIGeometryRangeData_ECSList geometry, FastUIPositionData_ECSList position, int startSlot, int slotCount, Vector3 delta, int innerLoopBatchCount = OFFSET_INNER_LOOP_BATCH_COUNT)
	{
		if (geometry == null || position == null || slotCount <= 0) { return; }
		int safeStart = Mathf.Max(startSlot, 0);
		int safeCount = Mathf.Min(slotCount - (safeStart - startSlot), geometry.Count - safeStart);
		if (safeCount <= 0) { return; }
		FastUIGeometryRangeData_ECSList.BurstView geometryView = geometry.GetBurstView();
		FastUIPositionData_ECSList.BurstView positionView = position.GetBurstView();
		JobHandle dependency = JobHandle.CombineDependencies(geometry.GetBurstDependency(), position.GetBurstDependency());
		JobHandle handle = new OffsetSlotRangeJob
		{
			mGeometry = geometryView,
			mPosition = positionView,
			mStartSlot = safeStart,
			mDeltaX = delta.x,
			mDeltaY = delta.y,
			mDeltaZ = delta.z,
		}.Schedule(safeCount, Mathf.Max(innerLoopBatchCount, 1), dependency);
		geometry.RegisterBurstJob(handle);
		position.RegisterBurstJob(handle);
		complete(geometry, position);
	}
	public static void applyTransformSlotRange(FastUIGeometryRangeData_ECSList geometry, FastUIPositionData_ECSList position, int startSlot, int slotCount, Matrix4x4 matrix, int innerLoopBatchCount = TRANSFORM_INNER_LOOP_BATCH_COUNT)
	{
		if (geometry == null || position == null || slotCount <= 0) { return; }
		int safeStart = Mathf.Max(startSlot, 0);
		int safeCount = Mathf.Min(slotCount - (safeStart - startSlot), geometry.Count - safeStart);
		if (safeCount <= 0) { return; }
		FastUIGeometryRangeData_ECSList.BurstView geometryView = geometry.GetBurstView();
		FastUIPositionData_ECSList.BurstView positionView = position.GetBurstView();
		JobHandle dependency = JobHandle.CombineDependencies(geometry.GetBurstDependency(), position.GetBurstDependency());
		JobHandle handle = new TransformSlotRangeJob
		{
			mGeometry = geometryView,
			mPosition = positionView,
			mStartSlot = safeStart,
			m00 = matrix.m00,
			m01 = matrix.m01,
			m02 = matrix.m02,
			m03 = matrix.m03,
			m10 = matrix.m10,
			m11 = matrix.m11,
			m12 = matrix.m12,
			m13 = matrix.m13,
			m20 = matrix.m20,
			m21 = matrix.m21,
			m22 = matrix.m22,
			m23 = matrix.m23,
		}.Schedule(safeCount, Mathf.Max(innerLoopBatchCount, 1), dependency);
		geometry.RegisterBurstJob(handle);
		position.RegisterBurstJob(handle);
		complete(geometry, position);
	}
	public static void applyPositionDeltaQueue(FastUIPositionDeltaData_ECSList delta, FastUIGeometryRangeData_ECSList geometry, FastUIPositionData_ECSList position, int deltaCount, int innerLoopBatchCount = DELTA_INNER_LOOP_BATCH_COUNT)
	{
		if (delta == null || geometry == null || position == null || deltaCount <= 0) { return; }
		int count = Mathf.Min(deltaCount, delta.Count);
		if (count <= 0) { return; }
		FastUIPositionDeltaData_ECSList.BurstView deltaView = delta.GetBurstView();
		FastUIGeometryRangeData_ECSList.BurstView geometryView = geometry.GetBurstView();
		FastUIPositionData_ECSList.BurstView positionView = position.GetBurstView();
		JobHandle dependency = JobHandle.CombineDependencies(delta.GetBurstDependency(), geometry.GetBurstDependency());
		dependency = JobHandle.CombineDependencies(dependency, position.GetBurstDependency());
		JobHandle handle = new PositionDeltaQueueJob
		{
			mDelta = deltaView,
			mGeometry = geometryView,
			mPosition = positionView,
		}.Schedule(count, Mathf.Max(innerLoopBatchCount, 1), dependency);
		delta.RegisterBurstJob(handle);
		geometry.RegisterBurstJob(handle);
		position.RegisterBurstJob(handle);
		position.CompleteBurstJobs();
		geometry.CompleteBurstJobs();
		delta.CompleteBurstJobs();
	}
	private static void complete(FastUIGeometryRangeData_ECSList geometry, FastUIPositionData_ECSList position)
	{
		position.CompleteBurstJobs();
		geometry.CompleteBurstJobs();
	}
}
