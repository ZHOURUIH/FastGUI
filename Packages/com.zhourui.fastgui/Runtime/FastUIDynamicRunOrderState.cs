using UnityEngine;

// StableLinkedRunOrder的链式状态容器。
// 使用Prev/Next/Present维护稳定RunOrder，避免Split/Merge时重新编号后续所有Run。

public sealed class FastUIDynamicRunOrderState
{
	private readonly FastUIIntDataECSList mPrevByKey;
	private readonly FastUIIntDataECSList mNextByKey;
	private readonly FastUIBoolDataECSList mPresentByKey;
	private readonly FastUIIntDataECSList mMutationKeys;
	private readonly FastUIIntDataECSList mPatchKeys;
	private readonly FastUIBoolDataECSList mMutationMarkedByKey;
	private readonly FastUIBoolDataECSList mPatchMarkedByKey;
	private int mHeadKey = -1;
	private int mTailKey = -1;
	private int mCount;
	public FastUIDynamicRunOrderState(int capacity)
	{
		int initialCapacity = Mathf.Max(capacity, 4);
		mPrevByKey = new FastUIIntDataECSList(initialCapacity);
		mNextByKey = new FastUIIntDataECSList(initialCapacity);
		mPresentByKey = new FastUIBoolDataECSList(initialCapacity);
		mMutationKeys = new FastUIIntDataECSList(initialCapacity);
		mPatchKeys = new FastUIIntDataECSList(initialCapacity);
		mMutationMarkedByKey = new FastUIBoolDataECSList(initialCapacity);
		mPatchMarkedByKey = new FastUIBoolDataECSList(initialCapacity);
	}
	public int getHeadKey()
	{
		return mHeadKey;
	}
	public int getTailKey()
	{
		return mTailKey;
	}
	public int getCount()
	{
		return mCount;
	}
	public FastUIIntDataECSList getPatchKeys()
	{
		return mPatchKeys;
	}
	public FastUIBoolDataECSList getPatchMarkedFlags()
	{
		return mPatchMarkedByKey;
	}
	public FastUIBoolDataECSList getMutationMarkedFlags()
	{
		return mMutationMarkedByKey;
	}
	public FastUIIntDataECSList getMutationKeys()
	{
		return mMutationKeys;
	}
	public void ensureCapacity(int capacity)
	{
		if (capacity <= mPresentByKey.Count)
		{
			return;
		}
		// 这些表需要按RunKey直接寻址，只扩有效Count；容量增长由EasyECS内部Add自动处理。
		mPrevByKey.EnsureCount(capacity, -1);
		mNextByKey.EnsureCount(capacity, -1);
		mPresentByKey.EnsureCount(capacity);
		mMutationMarkedByKey.EnsureCount(capacity);
		mPatchMarkedByKey.EnsureCount(capacity);
	}
	public bool contains(int runKey)
	{
		if ((uint)runKey >= (uint)mPresentByKey.Count)
		{
			return false;
		}
		return mPresentByKey.getValueColumn()[runKey];
	}
	public int getPrevious(int runKey)
	{
		if (!contains(runKey))
		{
			return -1;
		}
		return mPrevByKey.getValueColumn()[runKey];
	}
	public int getNext(int runKey)
	{
		if (!contains(runKey))
		{
			return -1;
		}
		return mNextByKey.getValueColumn()[runKey];
	}
	// 正常只沿当前Active Run链清理，避免RunKey稀疏时扫描整个按Key寻址表；链状态异常时回退Full Clear。
	public void clearLinks()
	{
		var presentColumn = mPresentByKey.getValueColumn();
		var prevColumn = mPrevByKey.getValueColumn();
		var nextColumn = mNextByKey.getValueColumn();
		int expectedCount = mCount;
		int runKey = mHeadKey;
		int clearedCount = 0;
		while (runKey >= 0 && clearedCount < expectedCount && (uint)runKey < (uint)mPresentByKey.Count && presentColumn[runKey])
		{
			int nextKey = nextColumn[runKey];
			presentColumn[runKey] = false;
			prevColumn[runKey] = -1;
			nextColumn[runKey] = -1;
			runKey = nextKey;
			++clearedCount;
		}
		if (clearedCount != expectedCount || runKey >= 0)
		{
			clearAllLinks();
			return;
		}
		mHeadKey = -1;
		mTailKey = -1;
		mCount = 0;
	}
	private void clearAllLinks()
	{
		var presentColumn = mPresentByKey.getValueColumn();
		var prevColumn = mPrevByKey.getValueColumn();
		var nextColumn = mNextByKey.getValueColumn();
		int count = mPresentByKey.Count;
		for (int i = 0; i < count; ++i)
		{
			presentColumn[i] = false;
			prevColumn[i] = -1;
			nextColumn[i] = -1;
		}
		mHeadKey = -1;
		mTailKey = -1;
		mCount = 0;
	}
	public bool insertAfter(int anchorKey, int runKey)
	{
		if ((uint)runKey >= (uint)mPresentByKey.Count)
		{
			return false;
		}
		var presentColumn = mPresentByKey.getValueColumn();
		var prevColumn = mPrevByKey.getValueColumn();
		var nextColumn = mNextByKey.getValueColumn();
		if (presentColumn[runKey])
		{
			return false;
		}
		if (anchorKey < 0)
		{
			int oldHead = mHeadKey;
			presentColumn[runKey] = true;
			prevColumn[runKey] = -1;
			nextColumn[runKey] = oldHead;
			if (oldHead >= 0)
			{
				prevColumn[oldHead] = runKey;
			}
			else
			{
				mTailKey = runKey;
			}
			mHeadKey = runKey;
			++mCount;
			return true;
		}
		if ((uint)anchorKey >= (uint)mPresentByKey.Count || !presentColumn[anchorKey])
		{
			return false;
		}
		int nextKey = nextColumn[anchorKey];
		presentColumn[runKey] = true;
		prevColumn[runKey] = anchorKey;
		nextColumn[runKey] = nextKey;
		nextColumn[anchorKey] = runKey;
		if (nextKey >= 0)
		{
			prevColumn[nextKey] = runKey;
		}
		else
		{
			mTailKey = runKey;
		}
		++mCount;
		return true;
	}
	public bool unlink(int runKey)
	{
		if (!contains(runKey))
		{
			return false;
		}
		var presentColumn = mPresentByKey.getValueColumn();
		var prevColumn = mPrevByKey.getValueColumn();
		var nextColumn = mNextByKey.getValueColumn();
		int prevKey = prevColumn[runKey];
		int nextKey = nextColumn[runKey];
		if (prevKey >= 0)
		{
			nextColumn[prevKey] = nextKey;
		}
		else
		{
			mHeadKey = nextKey;
		}
		if (nextKey >= 0)
		{
			prevColumn[nextKey] = prevKey;
		}
		else
		{
			mTailKey = prevKey;
		}
		presentColumn[runKey] = false;
		prevColumn[runKey] = -1;
		nextColumn[runKey] = -1;
		--mCount;
		return true;
	}
	public bool isBuildDifferent(FastUIIntDataECSList build)
	{
		if (mCount != build.Count)
		{
			return true;
		}
		int runKey = mHeadKey;
		for (int orderIndex = 0; orderIndex < build.Count; ++orderIndex)
		{
			if (runKey != build[orderIndex].mValue)
			{
				return true;
			}
			runKey = getNext(runKey);
		}
		return runKey >= 0;
	}
	public bool commitBuild(FastUIIntDataECSList build, ref FastUIFrameStats stats)
	{
		clearLinks();
		int previousKey = -1;
		for (int orderIndex = 0; orderIndex < build.Count; ++orderIndex)
		{
			int runKey = build[orderIndex].mValue;
			if (!insertAfter(previousKey, runKey))
			{
				clearAllLinks();
				return false;
			}
			previousKey = runKey;
			++stats.mDynamicBatchRunOrderReindexCount;
		}
		return true;
	}
	public bool isMutationMarked(int runKey)
	{
		return (uint)runKey < (uint)mMutationMarkedByKey.Count && mMutationMarkedByKey[runKey].mValue;
	}
	public void markMutationKey(int runKey)
	{
		if ((uint)runKey >= (uint)mMutationMarkedByKey.Count || mMutationMarkedByKey[runKey].mValue)
		{
			return;
		}
		mMutationMarkedByKey[runKey].mValue = true;
		mMutationKeys.Add(new FastUIIntData { mValue = runKey });
	}
	public void clearMutationMarks()
	{
		for (int i = 0; i < mMutationKeys.Count; ++i)
		{
			int runKey = mMutationKeys[i].mValue;
			if ((uint)runKey < (uint)mMutationMarkedByKey.Count)
			{
				mMutationMarkedByKey[runKey].mValue = false;
			}
		}
		mMutationKeys.Clear();
	}
	public bool isPatchMarked(int runKey)
	{
		return (uint)runKey < (uint)mPatchMarkedByKey.Count && mPatchMarkedByKey[runKey].mValue;
	}
	public void markPatchKey(int runKey)
	{
		if (!contains(runKey) || isPatchMarked(runKey))
		{
			return;
		}
		mPatchMarkedByKey[runKey].mValue = true;
		mPatchKeys.Add(new FastUIIntData { mValue = runKey });
	}
	public void clearPatchMarks()
	{
		for (int i = 0; i < mPatchKeys.Count; ++i)
		{
			int runKey = mPatchKeys[i].mValue;
			if ((uint)runKey < (uint)mPatchMarkedByKey.Count)
			{
				mPatchMarkedByKey[runKey].mValue = false;
			}
		}
		mPatchKeys.Clear();
	}
	public void dispose()
	{
		mPrevByKey.Dispose();
		mNextByKey.Dispose();
		mPresentByKey.Dispose();
		mMutationKeys.Dispose();
		mPatchKeys.Dispose();
		mMutationMarkedByKey.Dispose();
		mPatchMarkedByKey.Dispose();
	}
}
