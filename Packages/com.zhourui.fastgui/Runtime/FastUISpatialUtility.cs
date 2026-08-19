using UnityEngine;
using SpatialBounds = FastUISpatialBoundsData;
using SpatialRun = FastUISpatialRunData;

// DynamicSpatial相关无状态公共算法和限制。
// 集中保存AABB判断及多个Spatial子系统共享的阈值，避免职责类之间复制实现。

public static class FastUISpatialUtility
{
	public const int MAX_LOCAL_RUN_ORDER_RUN_COUNT = 128;
	// 将EasyECS中的Bounds数据读取为Spatial算法使用的值类型。
	// 这是领域数据转换，不包装List的Count/Add/Resize等容器能力。
	public static SpatialBounds getBounds(FastUISpatialBoundsDataECSList bounds, int index)
	{
		FastUISpatialBoundsData value = bounds.Get(index);
		return new SpatialBounds(value.mMinX, value.mMinY, value.mMaxX, value.mMaxY, value.mCenterZ);
	}
	public static bool isOverlap(SpatialRun run, SpatialBounds bounds)
	{
		if (!run.mBoundsValid)
		{
			return false;
		}
		SpatialBounds runBounds = new(run.mMinX, run.mMinY, run.mMaxX, run.mMaxY, run.mCenterZ);
		return isOverlap(runBounds, bounds);
	}
	public static bool isOverlap(SpatialBounds first, SpatialBounds second)
	{
		if (Mathf.Abs(first.mCenterZ - second.mCenterZ) > 0.0001f)
		{
			return false;
		}
		return first.mMinX <= second.mMaxX && first.mMaxX >= second.mMinX && first.mMinY <= second.mMaxY && first.mMaxY >= second.mMinY;
	}
}
