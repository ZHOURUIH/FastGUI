using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;

// FastCanvas的可见性状态子系统。
// 独立维护HiddenRoot、当前/上一帧HiddenRange，并判断Visibility变化是否需要重建Draw结构。

public sealed class FastUIVisibilitySystem
{
	private static readonly ProfilerMarker REBUILD_VISIBILITY_MARKER = new("FastUI.Visibility.RebuildRanges");
	private static readonly double TICK_TO_MS = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
	private readonly HashSet<Transform> mHiddenRoots = new();
	private readonly FastUIRangeData_ECSList mHiddenRenderRanges;
	private readonly FastUIRangeData_ECSList mIndexHiddenRenderRanges;
	private readonly FastUIRangeData_ECSList mPreviousHiddenRenderRanges;
	private readonly FastUIRangeData_ECSList mPreviousIndexHiddenRenderRanges;
	private readonly List<Transform> mRemoveCache = new();
	private bool mDirty = true;
	public FastUIVisibilitySystem(int rangeCapacity)
	{
		int capacity = Mathf.Max(rangeCapacity, 4);
		mHiddenRenderRanges = new FastUIRangeData_ECSList(capacity);
		mIndexHiddenRenderRanges = new FastUIRangeData_ECSList(capacity);
		mPreviousHiddenRenderRanges = new FastUIRangeData_ECSList(capacity);
		mPreviousIndexHiddenRenderRanges = new FastUIRangeData_ECSList(capacity);
	}
	public FastUIRangeData_ECSList getDrawHiddenRanges() { return mHiddenRenderRanges; }
	public FastUIRangeData_ECSList getIndexHiddenRanges() { return mIndexHiddenRenderRanges; }
	public int getHiddenRootCount() { return mHiddenRoots.Count; }
	public int getHiddenRangeCount() { return mHiddenRenderRanges.Count + mIndexHiddenRenderRanges.Count; }
	public bool isDirty() { return mDirty; }
	public bool getVisible(Transform root, FastCanvas owner)
	{
		if (root == null)
		{
			return true;
		}
		if (root.TryGetComponent(out FastRawImage element) && element.getCanvas() == owner && !element.getVisible())
		{
			return false;
		}
		return !mHiddenRoots.Contains(root);
	}
	public void setVisible(Transform root, bool visible, FastCanvas owner, Transform canvasRoot)
	{
		if (root == null || !isTransformInCanvas(root, owner, canvasRoot))
		{
			return;
		}
		bool changed = visible ? mHiddenRoots.Remove(root) : mHiddenRoots.Add(root);
		if (changed)
		{
			mDirty = true;
		}
	}
	public void removeRoot(Transform root)
	{
		if (root != null && mHiddenRoots.Remove(root))
		{
			mDirty = true;
		}
	}
	public void setElementVisibleRoot(Transform root, bool visible)
	{
		if (root == null)
		{
			return;
		}
		bool changed = visible ? mHiddenRoots.Remove(root) : mHiddenRoots.Add(root);
		if (changed)
		{
			mDirty = true;
		}
	}
	public void clear()
	{
		if (mHiddenRoots.Count == 0)
		{
			return;
		}
		mHiddenRoots.Clear();
		mDirty = true;
	}
	public void markStructureChanged()
	{
		if (hasHierarchyState())
		{
			mDirty = true;
		}
	}
	public bool rebuild(FastCanvas owner, Transform canvasRoot, List<FastRawImage> renderElements, FastUITransformRangeSystem transformRanges,
		FastUIRangeData_ECSList indexDirtyRanges, bool forceIndexMode, int visibilityIndexThreshold, ref FastUIFrameStats stats)
	{
		long startTick = System.Diagnostics.Stopwatch.GetTimestamp();
		FastUIRangeUtility.copy(mHiddenRenderRanges, mPreviousHiddenRenderRanges);
		FastUIRangeUtility.copy(mIndexHiddenRenderRanges, mPreviousIndexHiddenRenderRanges);
		using (REBUILD_VISIBILITY_MARKER.Auto())
		{
			mHiddenRenderRanges.Clear();
			mIndexHiddenRenderRanges.Clear();
			mRemoveCache.Clear();
			if (mHiddenRoots.Count > 0)
			{
				int indexThreshold = Mathf.Max(visibilityIndexThreshold, 0);
				foreach (Transform root in mHiddenRoots)
				{
					if (root == null || !isTransformInCanvas(root, owner, canvasRoot))
					{
						mRemoveCache.Add(root);
						continue;
					}
					int start;
					int end;
					if (root == canvasRoot)
					{
						start = 0;
						end = renderElements.Count;
					}
					else
					{
						if (!transformRanges.tryGetNodeIndex(root, out int nodeIndex))
						{
							continue;
						}
						FastUITransformNodeRef node = transformRanges.getNode(nodeIndex);
						start = Mathf.Clamp(node.mRenderStart, 0, renderElements.Count);
						end = Mathf.Clamp(node.mRenderStart + node.mRenderCount, start, renderElements.Count);
					}
					int count = end - start;
					if (count <= 0)
					{
						continue;
					}
					if (forceIndexMode || count <= indexThreshold)
					{
						mIndexHiddenRenderRanges.Add(new FastUIRangeData(start, end));
					}
					else
					{
						mHiddenRenderRanges.Add(new FastUIRangeData(start, end));
					}
				}
				for (int i = 0; i < mRemoveCache.Count; ++i)
				{
					mHiddenRoots.Remove(mRemoveCache[i]);
				}
				FastUIRangeUtility.merge(mHiddenRenderRanges);
				FastUIRangeUtility.merge(mIndexHiddenRenderRanges);
			}
			appendIndexDirtyRanges(mPreviousIndexHiddenRenderRanges, indexDirtyRanges, renderElements.Count);
			appendIndexDirtyRanges(mIndexHiddenRenderRanges, indexDirtyRanges, renderElements.Count);
		}
		mDirty = false;
		stats.mVisibilityBuildCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - startTick) * TICK_TO_MS;
		stats.mVisibilityRebuilt = true;
		stats.mHiddenRootCount = mHiddenRoots.Count;
		stats.mHiddenRangeCount = getHiddenRangeCount();
		return !FastUIRangeUtility.isSame(mPreviousHiddenRenderRanges, mHiddenRenderRanges);
	}
	public void dispose()
	{
		mHiddenRoots.Clear();
		mRemoveCache.Clear();
		mHiddenRenderRanges.Dispose();
		mIndexHiddenRenderRanges.Dispose();
		mPreviousHiddenRenderRanges.Dispose();
		mPreviousIndexHiddenRenderRanges.Dispose();
	}
	private bool hasHierarchyState()
	{
		return mHiddenRoots.Count > 0 || mHiddenRenderRanges.Count > 0 || mIndexHiddenRenderRanges.Count > 0 || mPreviousHiddenRenderRanges.Count > 0 ||
			mPreviousIndexHiddenRenderRanges.Count > 0;
	}
	private bool isTransformInCanvas(Transform root, FastCanvas owner, Transform canvasRoot)
	{
		Transform current = root;
		while (current != null)
		{
			if (current == canvasRoot)
			{
				return true;
			}
			if (current.TryGetComponent(out FastCanvas canvas) && canvas != owner)
			{
				return false;
			}
			current = current.parent;
		}
		return false;
	}
	private void appendIndexDirtyRanges(FastUIRangeData_ECSList source, FastUIRangeData_ECSList target, int renderCount)
	{
		var starts = source.getStartColumn();
		var ends = source.getEndColumn();
		for (int i = 0; i < source.Count; ++i)
		{
			FastUIRangeUtility.addRange(target, starts[i], ends[i] - starts[i], renderCount);
		}
	}
}
