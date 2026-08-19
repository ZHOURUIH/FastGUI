using System;
using UnityEngine;
using SpatialBounds = FastUISpatialBoundsData;

// Dynamic RunOrder的决策缓存。
// 保存局部重排时可复用的依赖关系和CrossedRun信息，用于减少重复空间判断。

public sealed class FastUIDynamicRunDecisionCache
{
	private readonly FastUIDynamicRunDecisionDataECSDictionary<int> mDecisionByKey;
	private FastUIIntDataECSList[] mCrossedRunKeysByKey = Array.Empty<FastUIIntDataECSList>();
	private int mDependencyInitialCapacity = 4;
	public FastUIDynamicRunDecisionCache(int capacity)
	{
		mDecisionByKey = new FastUIDynamicRunDecisionDataECSDictionary<int>(Mathf.Max(capacity, 4));
	}
	public void setDependencyInitialCapacity(int capacity)
	{
		mDependencyInitialCapacity = Mathf.Max(capacity, 4);
	}
	public void ensureKeyCapacity(int capacity)
	{
		if (capacity <= mCrossedRunKeysByKey.Length)
		{
			return;
		}
		Array.Resize(ref mCrossedRunKeysByKey, capacity);
	}
	public bool tryGet(int runKey, out bool reordered, out bool structuralAllowed, out int anchorKey, out int restoreAnchorKey, out int crossedMemberCount,
		out SpatialBounds crossedBounds, out bool crossedBoundsValid)
	{
		if (mDecisionByKey.TryGetIndex(runKey, out int index))
		{
			var reorderedColumn = mDecisionByKey.getReorderedColumn();
			var structuralColumn = mDecisionByKey.getStructuralAllowedColumn();
			var anchorColumn = mDecisionByKey.getAnchorKeyColumn();
			var restoreColumn = mDecisionByKey.getRestoreAnchorKeyColumn();
			var countColumn = mDecisionByKey.getCrossedMemberCountColumn();
			var minXColumn = mDecisionByKey.getCrossedMinXColumn();
			var minYColumn = mDecisionByKey.getCrossedMinYColumn();
			var maxXColumn = mDecisionByKey.getCrossedMaxXColumn();
			var maxYColumn = mDecisionByKey.getCrossedMaxYColumn();
			var centerZColumn = mDecisionByKey.getCrossedCenterZColumn();
			var validColumn = mDecisionByKey.getCrossedBoundsValidColumn();
			reordered = reorderedColumn[index];
			structuralAllowed = structuralColumn[index];
			anchorKey = anchorColumn[index];
			restoreAnchorKey = restoreColumn[index];
			crossedMemberCount = countColumn[index];
			crossedBounds = new SpatialBounds(minXColumn[index], minYColumn[index], maxXColumn[index], maxYColumn[index], centerZColumn[index]);
			crossedBoundsValid = validColumn[index];
			return true;
		}
		reordered = false;
		structuralAllowed = false;
		anchorKey = -1;
		restoreAnchorKey = -1;
		crossedMemberCount = 0;
		crossedBounds = default;
		crossedBoundsValid = false;
		return false;
	}
	public void set(int runKey, bool reordered, bool structuralAllowed, int anchorKey, int restoreAnchorKey, int crossedMemberCount,
		SpatialBounds crossedBounds, bool crossedBoundsValid)
	{
		if (mDecisionByKey.TryGetIndex(runKey, out int index))
		{
			mDecisionByKey.getReorderedColumn()[index] = reordered;
			mDecisionByKey.getStructuralAllowedColumn()[index] = structuralAllowed;
			mDecisionByKey.getAnchorKeyColumn()[index] = anchorKey;
			mDecisionByKey.getRestoreAnchorKeyColumn()[index] = restoreAnchorKey;
			mDecisionByKey.getCrossedMemberCountColumn()[index] = crossedMemberCount;
			mDecisionByKey.getCrossedMinXColumn()[index] = crossedBounds.mMinX;
			mDecisionByKey.getCrossedMinYColumn()[index] = crossedBounds.mMinY;
			mDecisionByKey.getCrossedMaxXColumn()[index] = crossedBounds.mMaxX;
			mDecisionByKey.getCrossedMaxYColumn()[index] = crossedBounds.mMaxY;
			mDecisionByKey.getCrossedCenterZColumn()[index] = crossedBounds.mCenterZ;
			mDecisionByKey.getCrossedBoundsValidColumn()[index] = crossedBoundsValid;
		}
		else
		{
			mDecisionByKey.Add(runKey, new FastUIDynamicRunDecisionData
			{
				mReordered = reordered,
				mStructuralAllowed = structuralAllowed,
				mAnchorKey = anchorKey,
				mRestoreAnchorKey = restoreAnchorKey,
				mCrossedMemberCount = crossedMemberCount,
				mCrossedMinX = crossedBounds.mMinX,
				mCrossedMinY = crossedBounds.mMinY,
				mCrossedMaxX = crossedBounds.mMaxX,
				mCrossedMaxY = crossedBounds.mMaxY,
				mCrossedCenterZ = crossedBounds.mCenterZ,
				mCrossedBoundsValid = crossedBoundsValid,
			});
		}
		if (!structuralAllowed)
		{
			clearDependencies(runKey);
		}
	}
	public FastUIIntDataECSList getDependencies(int runKey)
	{
		if ((uint)runKey >= (uint)mCrossedRunKeysByKey.Length)
		{
			return null;
		}
		return mCrossedRunKeysByKey[runKey];
	}
	public FastUIIntDataECSList getOrCreateDependencies(int runKey)
	{
		if ((uint)runKey >= (uint)mCrossedRunKeysByKey.Length)
		{
			return null;
		}
		FastUIIntDataECSList list = mCrossedRunKeysByKey[runKey];
		if (list == null)
		{
			list = new FastUIIntDataECSList(mDependencyInitialCapacity);
			mCrossedRunKeysByKey[runKey] = list;
		}
		return list;
	}
	public void clearDependencies(int runKey)
	{
		if ((uint)runKey >= (uint)mCrossedRunKeysByKey.Length)
		{
			return;
		}
		mCrossedRunKeysByKey[runKey]?.Clear();
	}
	public void clearAllDependencies()
	{
		for (int i = 0; i < mCrossedRunKeysByKey.Length; ++i)
		{
			mCrossedRunKeysByKey[i]?.Clear();
		}
	}
	public void remove(int runKey)
	{
		mDecisionByKey.Remove(runKey);
		clearDependencies(runKey);
	}
	public void clear()
	{
		mDecisionByKey.Clear();
		clearAllDependencies();
	}
	public void dispose()
	{
		for (int i = 0; i < mCrossedRunKeysByKey.Length; ++i)
		{
			FastUIIntDataECSList list = mCrossedRunKeysByKey[i];
			if (list != null)
			{
				list.Dispose();
				mCrossedRunKeysByKey[i] = null;
			}
		}
		mCrossedRunKeysByKey = Array.Empty<FastUIIntDataECSList>();
		mDecisionByKey.Dispose();
	}
}
