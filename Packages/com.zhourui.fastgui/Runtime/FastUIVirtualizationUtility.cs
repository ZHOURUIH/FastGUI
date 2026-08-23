using UnityEngine;

public readonly struct FastUIVirtualizationStats
{
	public readonly bool mEnabled;
	public readonly int mSourceRectCount;
	public readonly int mRuntimeRectCount;
	public readonly int mVirtualizedNodeCount;
	public readonly int mVirtualGroupCount;
	public readonly int mVirtualQuadCount;
	public readonly int mRejectedMarkerCount;
	public FastUIVirtualizationStats(bool enabled, int sourceRectCount, int runtimeRectCount, int virtualizedNodeCount, int virtualGroupCount, int virtualQuadCount, int rejectedMarkerCount)
	{
		mEnabled = enabled;
		mSourceRectCount = sourceRectCount;
		mRuntimeRectCount = runtimeRectCount;
		mVirtualizedNodeCount = virtualizedNodeCount;
		mVirtualGroupCount = virtualGroupCount;
		mVirtualQuadCount = virtualQuadCount;
		mRejectedMarkerCount = rejectedMarkerCount;
	}
	public override string ToString()
	{
		return "Enabled=" + mEnabled + "/Rects=" + mSourceRectCount + "->" + mRuntimeRectCount + "/VirtualNodes=" + mVirtualizedNodeCount + "/Groups=" + mVirtualGroupCount + "/Quads=" + mVirtualQuadCount + "/Rejected=" + mRejectedMarkerCount;
	}
}

// Player只解析Editor已经Bake好的精简模板；不在运行时修改Prefab Hierarchy，也不使用DestroyImmediate。
public static class FastUIVirtualizationUtility
{
	public static GameObject getRuntimeTemplate(GameObject source, out FastUIVirtualizationStats stats)
	{
		stats = default;
		if (source == null)
		{
			return null;
		}
		FastUIVirtualizationSource virtualizationSource = source.GetComponent<FastUIVirtualizationSource>();
		if (virtualizationSource == null || !virtualizationSource.hasValidBakedTemplate())
		{
			return source;
		}
		GameObject bakedTemplate = virtualizationSource.getBakedTemplate();
		if (bakedTemplate == null)
		{
			return source;
		}
		stats = virtualizationSource.getStats();
		return bakedTemplate;
	}
}
