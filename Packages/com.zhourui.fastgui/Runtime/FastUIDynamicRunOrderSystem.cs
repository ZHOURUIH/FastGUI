using UnityEngine;
using SpatialBounds = FastUISpatialBoundsData;
using SpatialRun = FastUISpatialRunData;

// DynamicSpatial的RunOrder子系统。
// 负责StableLinkedRunOrder的Full/Local更新、依赖传播和结构变化后的顺序维护。

public sealed class FastUIDynamicRunOrderSystem
{
	private readonly FastUISpatialRunDataECSList mDynamicStrictRuns;
	private readonly FastUIIntDataECSList mDynamicMemberRenderIndices;
	private readonly FastUIIntDataECSList mDynamicRunBuildIndex;
	private readonly FastUISpatialBoundsDataECSList mDynamicBounds;
	private readonly FastUIBoolDataECSList mDynamicBoundsValid;
	private readonly FastUIIntDataECSList mDynamicRunOrderBuild;
	private readonly FastUIIntDataECSList mDynamicRunIndexOrderBuild;
	private readonly FastUIDynamicRunOrderState mState;
	private readonly FastUIDynamicRunDecisionCache mDecisionCache;
	private FastUIDynamicDrawOrderSystem mDrawOrder;
	private int mDynamicBatchMaxInterval;
	private int mDynamicStructureMutationPrevOutsideKey = -1;
	private int mDynamicStructureMutationNextOutsideKey = -1;
	private int mDynamicStructureMutationDrawStart = -1;
	private int mDynamicStructureMutationDrawEnd = -1;
	private int mDynamicStructureMutationMemberStart = -1;
	private int mDynamicStructureMutationMemberEnd = -1;
	private bool mDynamicStructureMutationPreservePermutation;
	public FastUIDynamicRunOrderSystem(FastUISpatialRunDataECSList strictRuns, FastUIIntDataECSList memberRenderIndices, FastUIIntDataECSList runBuildIndex,
		FastUISpatialBoundsDataECSList bounds, FastUIBoolDataECSList boundsValid)
	{
		mDynamicStrictRuns = strictRuns;
		mDynamicMemberRenderIndices = memberRenderIndices;
		mDynamicRunBuildIndex = runBuildIndex;
		mDynamicBounds = bounds;
		mDynamicBoundsValid = boundsValid;
		mDynamicRunOrderBuild = new FastUIIntDataECSList(256);
		mDynamicRunIndexOrderBuild = new FastUIIntDataECSList(256);
		mState = new FastUIDynamicRunOrderState(256);
		mDecisionCache = new FastUIDynamicRunDecisionCache(64);
	}
	public void setDrawOrderSystem(FastUIDynamicDrawOrderSystem drawOrder)
	{
		mDrawOrder = drawOrder;
	}
	public void setMaxInterval(int interval)
	{
		mDynamicBatchMaxInterval = Mathf.Max(interval, 0);
		mDecisionCache.setDependencyInitialCapacity(Mathf.Max(mDynamicBatchMaxInterval + 1, 4));
	}
	public int getCount()
	{
		return mState.getCount();
	}
	public int getHeadKey()
	{
		return mState.getHeadKey();
	}
	public int getNext(int runKey)
	{
		return mState.getNext(runKey);
	}
	public bool isKeyPresent(int runKey)
	{
		return mState.contains(runKey);
	}
	public int getPreviousKey(int runKey)
	{
		return mState.getPrevious(runKey);
	}
	public void clearPatchMarks()
	{
		mState.clearPatchMarks();
	}
	public FastUIIntDataECSList getPatchKeys()
	{
		return mState.getPatchKeys();
	}
	public FastUIBoolDataECSList getPatchMarkedFlags()
	{
		return mState.getPatchMarkedFlags();
	}
	public FastUIIntDataECSList getBuild()
	{
		return mDynamicRunOrderBuild;
	}
	public FastUIIntDataECSList getIndexOrderBuild()
	{
		return mDynamicRunIndexOrderBuild;
	}
	public void ensureCapacity(int capacity)
	{
		mState.ensureCapacity(capacity);
		mDecisionCache.ensureKeyCapacity(capacity);
		// 两个Build List是顺序追加的临时缓冲，不需要主动改Capacity；Add会按EasyECS规则自动resize。
	}
	public void clear()
	{
		mState.clearLinks();
		mState.clearMutationMarks();
		mState.clearPatchMarks();
		mDynamicRunOrderBuild.Clear();
		mDynamicRunIndexOrderBuild.Clear();
		mDecisionCache.clear();
		resetStructureMutationScratch();
	}
	public void removeDecision(int runKey)
	{
		mDecisionCache.remove(runKey);
	}
	public void dispose()
	{
		mDynamicRunOrderBuild.Dispose();
		mDynamicRunIndexOrderBuild.Dispose();
		mState.dispose();
		mDecisionCache.dispose();
		mDrawOrder = null;
	}
	private void clearDynamicRunOrderMutationScratch()
	{
		mState.clearMutationMarks();
		resetStructureMutationScratch();
	}
	private void resetStructureMutationScratch()
	{
		mDynamicStructureMutationPrevOutsideKey = -1;
		mDynamicStructureMutationNextOutsideKey = -1;
		mDynamicStructureMutationDrawStart = -1;
		mDynamicStructureMutationDrawEnd = -1;
		mDynamicStructureMutationMemberStart = -1;
		mDynamicStructureMutationMemberEnd = -1;
		mDynamicStructureMutationPreservePermutation = false;
	}
	private int findDynamicStrictRunByMemberIndex(int memberIndex)
	{
		int low = 0;
		int high = mDynamicStrictRuns.Count - 1;
		var memberStarts = mDynamicStrictRuns.getMemberStartColumn();
		var memberCounts = mDynamicStrictRuns.getMemberCountColumn();
		while (low <= high)
		{
			int middle = (low + high) >> 1;
			int start = memberStarts[middle];
			if (memberIndex < start)
			{
				high = middle - 1;
			}
			else if (memberIndex >= start + memberCounts[middle])
			{
				low = middle + 1;
			}
			else
			{
				return middle;
			}
		}
		return -1;
	}
	private int findDynamicStrictRunByMemberStart(int memberStart)
	{
		int low = 0;
		int high = mDynamicStrictRuns.Count - 1;
		var starts = mDynamicStrictRuns.getMemberStartColumn();
		while (low <= high)
		{
			int middle = (low + high) >> 1;
			int value = starts[middle];
			if (value == memberStart)
			{
				return middle;
			}
			if (value < memberStart)
			{
				low = middle + 1;
			}
			else
			{
				high = middle - 1;
			}
		}
		return -1;
	}
	public bool prepareDynamicRunOrderStructureMutation(int dirtyMemberStart, int dirtyMemberEnd, ref FastUIFrameStats stats)
	{
		if (mState.getCount() != mDynamicStrictRuns.Count || dirtyMemberStart < 0 || dirtyMemberEnd < dirtyMemberStart)
		{
			return false;
		}
		int oldDirtyRunStart = findDynamicStrictRunByMemberIndex(dirtyMemberStart);
		int oldDirtyRunEnd = findDynamicStrictRunByMemberIndex(dirtyMemberEnd);
		if (oldDirtyRunStart < 0 || oldDirtyRunEnd < oldDirtyRunStart)
		{
			return false;
		}
		int oldSyncRunStart = Mathf.Max(oldDirtyRunStart - 1, 0);
		int oldSyncRunEnd = Mathf.Min(oldDirtyRunEnd + 1, mDynamicStrictRuns.Count - 1);
		int oldRunCount = oldSyncRunEnd - oldSyncRunStart + 1;
		if (oldRunCount <= 0 || oldRunCount > FastUISpatialUtility.MAX_LOCAL_RUN_ORDER_RUN_COUNT)
		{
			return false;
		}
		mDynamicStructureMutationMemberStart = mDynamicStrictRuns[oldSyncRunStart].mMemberStart;
		SpatialRun oldEndRun = mDynamicStrictRuns.Get(oldSyncRunEnd);
		mDynamicStructureMutationMemberEnd = oldEndRun.mMemberStart + oldEndRun.mMemberCount;
		mDynamicStructureMutationDrawStart = int.MaxValue;
		mDynamicStructureMutationDrawEnd = -1;
		int firstKey = -1;
		int firstDrawStart = int.MaxValue;
		int lastKey = -1;
		int lastDrawEnd = -1;
		int previousCapacity = mState.getMutationMarkedFlags().Count;
		if (mDynamicStructureMutationMemberEnd > previousCapacity)
		{
			return false;
		}
		for (int runIndex = oldSyncRunStart; runIndex <= oldSyncRunEnd; ++runIndex)
		{
			SpatialRun run = mDynamicStrictRuns.Get(runIndex);
			int runKey = run.mMemberStart;
			if (!mState.contains(runKey) || mState.getMutationMarkedFlags()[runKey].mValue)
			{
				clearDynamicRunOrderMutationScratch();
				return false;
			}
			mState.getMutationMarkedFlags()[runKey].mValue = true;
			mState.getMutationKeys().Add(new FastUIIntData { mValue = runKey });
			int drawStart = getDynamicRunOldDrawStart(runKey);
			if (drawStart < 0)
			{
				clearDynamicRunOrderMutationScratch();
				return false;
			}
			int drawEnd = drawStart + run.mMemberCount - 1;
			if (drawStart < mDynamicStructureMutationDrawStart)
			{
				mDynamicStructureMutationDrawStart = drawStart;
			}
			if (drawEnd > mDynamicStructureMutationDrawEnd)
			{
				mDynamicStructureMutationDrawEnd = drawEnd;
			}
			if (drawStart < firstDrawStart)
			{
				firstDrawStart = drawStart;
				firstKey = runKey;
			}
			if (drawEnd > lastDrawEnd)
			{
				lastDrawEnd = drawEnd;
				lastKey = runKey;
			}
		}
		if (firstKey < 0 || lastKey < 0)
		{
			clearDynamicRunOrderMutationScratch();
			return false;
		}
		mDynamicStructureMutationPrevOutsideKey = mState.getPrevious(firstKey);
		mDynamicStructureMutationNextOutsideKey = mState.getNext(lastKey);
		bool contiguous = true;
		bool ascending = true;
		int cursorKey = firstKey;
		int previousKey = -1;
		int visited = 0;
		while (cursorKey >= 0 && cursorKey != mDynamicStructureMutationNextOutsideKey)
		{
			++stats.mDynamicBatchRunOrderListVisitCount;
			if ((uint)cursorKey >= (uint)mState.getMutationMarkedFlags().Count || !mState.getMutationMarkedFlags()[cursorKey].mValue)
			{
				contiguous = false;
				break;
			}
			if (previousKey >= 0 && cursorKey <= previousKey)
			{
				ascending = false;
			}
			previousKey = cursorKey;
			cursorKey = mState.getNext(cursorKey);
			if (++visited > oldRunCount)
			{
				contiguous = false;
				break;
			}
		}
		if (visited != oldRunCount || cursorKey != mDynamicStructureMutationNextOutsideKey)
		{
			contiguous = false;
		}
		mDynamicStructureMutationPreservePermutation = contiguous && ascending;
		return true;
	}
	private bool markDynamicRunOrderPatchSegment(int firstKey, int lastKey, ref FastUIFrameStats stats)
	{
		if (firstKey < 0 || lastKey < 0 || !mState.contains(firstKey) || !mState.contains(lastKey))
		{
			return false;
		}
		int runKey = firstKey;
		int visited = 0;
		while (runKey >= 0)
		{
			mState.markPatchKey(runKey);
			++stats.mDynamicBatchRunOrderListVisitCount;
			if (runKey == lastKey)
			{
				return true;
			}
			runKey = mState.getNext(runKey);
			if (++visited > FastUISpatialUtility.MAX_LOCAL_RUN_ORDER_RUN_COUNT)
			{
				return false;
			}
		}
		return false;
	}
	private int getDynamicRunOldDrawStart(int runKey)
	{
		if ((uint)runKey >= (uint)mDynamicMemberRenderIndices.Count)
		{
			return -1;
		}
		var memberRenderIndices = mDynamicMemberRenderIndices.getValueColumn();
		int renderIndex = memberRenderIndices[runKey];
		if ((uint)renderIndex >= (uint)mDrawOrder.getRenderToDrawIndex().Count)
		{
			return -1;
		}
		return mDrawOrder.getRenderToDrawIndex().getValueColumn()[renderIndex];
	}
	private bool includeDynamicRunOldDrawRange(int runKey, ref int drawPatchStart, ref int drawPatchEnd)
	{
		int runIndex = findDynamicStrictRunByMemberStart(runKey);
		if (runIndex < 0)
		{
			return false;
		}
		SpatialRun run = mDynamicStrictRuns.Get(runIndex);
		int drawStart = getDynamicRunOldDrawStart(runKey);
		if (drawStart < 0)
		{
			return false;
		}
		includeDynamicDrawPatchRange(drawStart, drawStart + run.mMemberCount - 1, ref drawPatchStart, ref drawPatchEnd);
		return true;
	}
	private void includeDynamicDrawPatchRange(int patchStart, int patchEnd, ref int combinedStart, ref int combinedEnd)
	{
		if (patchStart < 0 || patchEnd < patchStart)
		{
			return;
		}
		if (combinedStart < 0 || patchStart < combinedStart)
		{
			combinedStart = patchStart;
		}
		if (patchEnd > combinedEnd)
		{
			combinedEnd = patchEnd;
		}
	}
	private bool markDynamicRunOrderPatchByDrawCount(int firstKey, int drawCount, ref FastUIFrameStats stats)
	{
		if (firstKey < 0 || drawCount <= 0)
		{
			return false;
		}
		int runKey = firstKey;
		int memberCount = 0;
		int visited = 0;
		while (runKey >= 0 && memberCount < drawCount)
		{
			int runIndex = findDynamicStrictRunByMemberStart(runKey);
			if (runIndex < 0)
			{
				return false;
			}
			SpatialRun run = mDynamicStrictRuns.Get(runIndex);
			memberCount += run.mMemberCount;
			mState.markPatchKey(runKey);
			++stats.mDynamicBatchRunOrderListVisitCount;
			runKey = mState.getNext(runKey);
			if (++visited > FastUISpatialUtility.MAX_LOCAL_RUN_ORDER_RUN_COUNT)
			{
				return false;
			}
		}
		return memberCount == drawCount;
	}
	private int findDynamicRunOrderKeyByOldDrawStart(int targetDrawStart, int centerKey, ref FastUIFrameStats stats)
	{
		if (centerKey < 0 || !mState.contains(centerKey))
		{
			centerKey = mState.getHeadKey();
		}
		int leftKey = centerKey;
		int rightKey = centerKey >= 0 ? mState.getNext(centerKey) : -1;
		for (int visit = 0; visit < FastUISpatialUtility.MAX_LOCAL_RUN_ORDER_RUN_COUNT; ++visit)
		{
			if (leftKey >= 0)
			{
				++stats.mDynamicBatchRunOrderListVisitCount;
				if (getDynamicRunOldDrawStart(leftKey) == targetDrawStart)
				{
					return leftKey;
				}
				leftKey = mState.getPrevious(leftKey);
			}
			if (rightKey >= 0)
			{
				++stats.mDynamicBatchRunOrderListVisitCount;
				if (getDynamicRunOldDrawStart(rightKey) == targetDrawStart)
				{
					return rightKey;
				}
				rightKey = mState.getNext(rightKey);
			}
			if (leftKey < 0 && rightKey < 0)
			{
				break;
			}
		}
		return -1;
	}
	// Full RunOrder根据StrictRun生成候选顺序；候选与StableLinkedRunOrder一致时保留原链，只有顺序变化才Commit。
	public bool buildDynamicRunOrder(ref FastUIFrameStats stats)
	{
		++stats.mDynamicBatchRunOrderBuildCount;
		mState.clearPatchMarks();
		clearDynamicRunOrderMutationScratch();
		mDynamicRunIndexOrderBuild.Clear();
		mDecisionCache.clearAllDependencies();
		mDecisionCache.clear();
		int runCount = mDynamicStrictRuns.Count;
		for (int runIndex = 0; runIndex < runCount; ++runIndex)
		{
			SpatialRun currentRun = mDynamicStrictRuns.Get(runIndex);
			FastUIIntDataECSList crossedRunKeys = mDecisionCache.getOrCreateDependencies(currentRun.mMemberStart);
			crossedRunKeys?.Clear();
			int previousMatchingRunIndex = -1;
			int sourceIntervalCount = 0;
			for (int sourceRunIndex = runIndex - 1; sourceRunIndex >= 0; --sourceRunIndex)
			{
				SpatialRun sourceRun = mDynamicStrictRuns.Get(sourceRunIndex);
				if (sourceRun.mMaterial == currentRun.mMaterial && sourceRun.mTexture == currentRun.mTexture)
				{
					if (sourceIntervalCount > 0 && sourceIntervalCount <= mDynamicBatchMaxInterval)
					{
						previousMatchingRunIndex = sourceRunIndex;
					}
					break;
				}
				sourceIntervalCount += sourceRun.mMemberCount;
				if (sourceIntervalCount > mDynamicBatchMaxInterval)
				{
					break;
				}
			}
			int insertIndex = -1;
			int crossedMemberCount = 0;
			SpatialBounds crossedBounds = default;
			bool hasCrossedBounds = false;
			bool crossedBoundsValid = true;
			bool structuralAllowed = false;
			int candidateAnchorKey = previousMatchingRunIndex >= 0 ? mDynamicStrictRuns[previousMatchingRunIndex].mMemberStart : -1;
			int restoreAnchorKey = mDynamicRunIndexOrderBuild.Count > 0
				? mDynamicStrictRuns[mDynamicRunIndexOrderBuild[mDynamicRunIndexOrderBuild.Count - 1].mValue].mMemberStart
				: -1;
			if (previousMatchingRunIndex >= 0)
			{
				++stats.mDynamicBatchCandidateCount;
				int previousDrawRunIndex = mDynamicRunBuildIndex[previousMatchingRunIndex].mValue;
				bool canReorder = previousDrawRunIndex >= 0 && previousDrawRunIndex < mDynamicRunIndexOrderBuild.Count - 1;
				if (canReorder)
				{
					for (int intervalOrderIndex = previousDrawRunIndex + 1; intervalOrderIndex < mDynamicRunIndexOrderBuild.Count; ++intervalOrderIndex)
					{
						int crossedRunIndex = mDynamicRunIndexOrderBuild[intervalOrderIndex].mValue;
						if (crossedRunIndex <= previousMatchingRunIndex || crossedRunIndex >= runIndex)
						{
							canReorder = false;
							break;
						}
						SpatialRun crossedRun = mDynamicStrictRuns.Get(crossedRunIndex);
						crossedRunKeys?.Add(new FastUIIntData
						{
							mValue = crossedRun.mMemberStart,
						});
						crossedMemberCount += crossedRun.mMemberCount;
						appendDynamicCrossedBounds(crossedRun, ref crossedBounds, ref hasCrossedBounds, ref crossedBoundsValid);
						if (crossedMemberCount > mDynamicBatchMaxInterval)
						{
							canReorder = false;
							break;
						}
					}
				}
				structuralAllowed = canReorder;
				if (canReorder)
				{
					canReorder = currentRun.mBoundsValid;
					for (int overlapOrderIndex = previousDrawRunIndex + 1; overlapOrderIndex < mDynamicRunIndexOrderBuild.Count && canReorder; ++overlapOrderIndex)
					{
						SpatialRun crossedRun = mDynamicStrictRuns.Get(mDynamicRunIndexOrderBuild[overlapOrderIndex].mValue);
						for (int crossedMemberOffset = 0; crossedMemberOffset < crossedRun.mMemberCount; ++crossedMemberOffset)
						{
							int crossedRenderIndex = mDynamicMemberRenderIndices[crossedRun.mMemberStart + crossedMemberOffset].mValue;
							++stats.mDynamicBatchOverlapCheckCount;
							if (!mDynamicBoundsValid[crossedRenderIndex].mValue)
							{
								canReorder = false;
								break;
							}
							SpatialBounds crossedMemberBounds = FastUISpatialUtility.getBounds(mDynamicBounds, crossedRenderIndex);
							if (FastUISpatialUtility.isOverlap(currentRun, crossedMemberBounds))
							{
								canReorder = false;
								break;
							}
						}
					}
				}
				if (canReorder)
				{
					insertIndex = previousDrawRunIndex + 1;
				}
			}
			if (insertIndex >= 0)
			{
				mDynamicRunIndexOrderBuild.Insert(insertIndex, new FastUIIntData { mValue = runIndex });
				for (int updateIndex = insertIndex; updateIndex < mDynamicRunIndexOrderBuild.Count; ++updateIndex)
				{
					mDynamicRunBuildIndex[mDynamicRunIndexOrderBuild[updateIndex].mValue].mValue = updateIndex;
				}
				++stats.mDynamicBatchReorderCount;
				stats.mDynamicBatchMovedElementCount += crossedMemberCount;
			}
			else
			{
				mDynamicRunBuildIndex[runIndex].mValue = mDynamicRunIndexOrderBuild.Count;
				mDynamicRunIndexOrderBuild.Add(new FastUIIntData { mValue = runIndex });
			}
			mDecisionCache.set(
				currentRun.mMemberStart,
				insertIndex >= 0,
				structuralAllowed,
				candidateAnchorKey,
				restoreAnchorKey,
				crossedMemberCount,
				crossedBounds,
				structuralAllowed && hasCrossedBounds && crossedBoundsValid
			);
		}
		mDynamicRunOrderBuild.Clear();
		for (int i = 0; i < mDynamicRunIndexOrderBuild.Count; ++i)
		{
			mDynamicRunOrderBuild.Add(new FastUIIntData { mValue = mDynamicStrictRuns[mDynamicRunIndexOrderBuild[i].mValue].mMemberStart });
		}
		bool changed = mState.isBuildDifferent(mDynamicRunOrderBuild);
		if (changed && !mState.commitBuild(mDynamicRunOrderBuild, ref stats))
		{
			changed = true;
		}
		mDynamicRunOrderBuild.Clear();
		mDynamicRunIndexOrderBuild.Clear();
		return changed;
	}
	// StrictRun发生Split/Merge后同步链结构，尽量原地保持已有Key顺序和缓存有效性。
	private bool syncDynamicRunOrderStructure(
		int dirtyRunStart,
		int dirtyRunEnd,
		out int evaluateRunStart,
		out int evaluateRunEnd,
		out bool permutationChanged,
		out int drawPatchStart,
		out int drawPatchEnd,
		ref FastUIFrameStats stats
	)
	{
		evaluateRunStart = -1;
		evaluateRunEnd = -1;
		permutationChanged = false;
		drawPatchStart = -1;
		drawPatchEnd = -1;
		if (mState.getMutationKeys().Count == 0 || mDynamicStructureMutationMemberStart < 0 ||
			mDynamicStructureMutationMemberEnd <= mDynamicStructureMutationMemberStart)
		{
			return false;
		}
		int syncRunStart = findDynamicStrictRunByMemberIndex(mDynamicStructureMutationMemberStart);
		int syncRunEnd = findDynamicStrictRunByMemberIndex(mDynamicStructureMutationMemberEnd - 1);
		if (syncRunStart < 0 || syncRunEnd < syncRunStart)
		{
			return false;
		}
		int oldRunCount = mState.getMutationKeys().Count;
		for (int i = 0; i < oldRunCount; ++i)
		{
			int oldKey = mState.getMutationKeys()[i].mValue;
			if (!mState.unlink(oldKey))
			{
				return false;
			}
		}
		int insertAnchorKey = mDynamicStructureMutationPrevOutsideKey;
		if (insertAnchorKey >= 0 && !mState.contains(insertAnchorKey))
		{
			return false;
		}
		if (!mDynamicStructureMutationPreservePermutation)
		{
			drawPatchStart = mDynamicStructureMutationDrawStart;
			drawPatchEnd = mDynamicStructureMutationDrawEnd;
			if (!findDynamicStructureStrictAnchor(syncRunStart, insertAnchorKey, ref drawPatchStart, ref drawPatchEnd, out insertAnchorKey, ref stats))
			{
				return false;
			}
			permutationChanged = true;
		}
		int newRunCount = syncRunEnd - syncRunStart + 1;
		for (int i = 0; i < oldRunCount; ++i)
		{
			int oldKey = mState.getMutationKeys()[i].mValue;
			if (findDynamicStrictRunByMemberStart(oldKey) < 0)
			{
				mDecisionCache.remove(oldKey);
			}
		}
		int firstInsertedKey = -1;
		for (int runIndex = syncRunStart; runIndex <= syncRunEnd; ++runIndex)
		{
			int runKey = mDynamicStrictRuns[runIndex].mMemberStart;
			if (mState.contains(runKey) || !mState.insertAfter(insertAnchorKey, runKey))
			{
				return false;
			}
			if (firstInsertedKey < 0)
			{
				firstInsertedKey = runKey;
			}
			insertAnchorKey = runKey;
			if (permutationChanged)
			{
				mDecisionCache.remove(runKey);
			}
		}
		stats.mDynamicBatchLocalRunOrderOrderRunCount += oldRunCount + newRunCount;
		if (permutationChanged)
		{
			int drawCount = drawPatchEnd - drawPatchStart + 1;
			int firstPatchKey = findDynamicRunOrderKeyByOldDrawStart(drawPatchStart, firstInsertedKey, ref stats);
			if (firstPatchKey < 0 || !markDynamicRunOrderPatchByDrawCount(firstPatchKey, drawCount, ref stats))
			{
				return false;
			}
		}
		evaluateRunStart = syncRunStart;
		evaluateRunEnd = syncRunEnd;
		clearDynamicRunOrderMutationScratch();
		return mState.getCount() == mDynamicStrictRuns.Count;
	}
	// 通过Prev/Next链移动Run，不维护全量OrderIndex，因此局部移动不会重编号后续所有Run。
	private bool moveDynamicRunOrderAfter(int runKey, int anchorKey, ref int drawPatchStart, ref int drawPatchEnd, ref FastUIFrameStats stats)
	{
		if (!mState.contains(runKey) || runKey == anchorKey)
		{
			return false;
		}
		if (anchorKey >= 0 && !mState.contains(anchorKey))
		{
			return false;
		}
		if (anchorKey >= 0 && mState.getNext(anchorKey) == runKey)
		{
			return true;
		}
		int runDrawStart = getDynamicRunOldDrawStart(runKey);
		int runIndex = findDynamicStrictRunByMemberStart(runKey);
		if (runDrawStart < 0 || runIndex < 0)
		{
			return false;
		}
		int runDrawEnd = runDrawStart + mDynamicStrictRuns[runIndex].mMemberCount - 1;
		int oldPrevKey = mState.getPrevious(runKey);
		int oldNextKey = mState.getNext(runKey);
		int anchorDrawStart = anchorKey >= 0 ? getDynamicRunOldDrawStart(anchorKey) : 0;
		int anchorDrawEnd = anchorDrawStart;
		if (anchorKey >= 0)
		{
			int anchorRunIndex = findDynamicStrictRunByMemberStart(anchorKey);
			if (anchorDrawStart < 0 || anchorRunIndex < 0)
			{
				return false;
			}
			anchorDrawEnd = anchorDrawStart + mDynamicStrictRuns[anchorRunIndex].mMemberCount - 1;
		}
		bool moveLeft = anchorKey < 0 || anchorDrawStart < runDrawStart;
		if (moveLeft)
		{
			includeDynamicDrawPatchRange(anchorKey >= 0 ? anchorDrawEnd + 1 : 0, runDrawEnd, ref drawPatchStart, ref drawPatchEnd);
		}
		else
		{
			includeDynamicDrawPatchRange(runDrawStart, anchorDrawEnd, ref drawPatchStart, ref drawPatchEnd);
		}
		if (!mState.unlink(runKey))
		{
			return false;
		}
		if (!mState.insertAfter(anchorKey, runKey))
		{
			return false;
		}
		int firstPatchKey;
		int lastPatchKey;
		if (moveLeft)
		{
			firstPatchKey = runKey;
			lastPatchKey = oldPrevKey >= 0 ? oldPrevKey : runKey;
		}
		else
		{
			firstPatchKey = oldNextKey >= 0 ? oldNextKey : runKey;
			lastPatchKey = runKey;
		}
		if (!markDynamicRunOrderPatchSegment(firstPatchKey, lastPatchKey, ref stats))
		{
			return false;
		}
		++stats.mDynamicBatchLocalRunOrderEntryMoveCount;
		return true;
	}
	private int expandDynamicRunOrderEndRight(int sourceRunStart)
	{
		int sourceRunEnd = sourceRunStart;
		int crossedMemberCount = 0;
		int runCount = mDynamicStrictRuns.Count;
		var memberCounts = mDynamicStrictRuns.getMemberCountColumn();
		for (int runIndex = sourceRunStart + 1; runIndex < runCount; ++runIndex)
		{
			sourceRunEnd = runIndex;
			crossedMemberCount += memberCounts[runIndex];
			if (crossedMemberCount > mDynamicBatchMaxInterval)
			{
				break;
			}
		}
		return sourceRunEnd;
	}
	private int findDynamicPreviousMatchingRunIndex(int sourceRunIndex)
	{
		return findDynamicPreviousMatchingRunIndex(sourceRunIndex, out _);
	}
	private int findDynamicPreviousMatchingRunIndex(int sourceRunIndex, out int sourceIntervalCount)
	{
		sourceIntervalCount = 0;
		int runCount = mDynamicStrictRuns.Count;
		if ((uint)sourceRunIndex >= (uint)runCount)
		{
			return -1;
		}
		var materials = mDynamicStrictRuns.getMaterialColumn();
		var textures = mDynamicStrictRuns.getTextureColumn();
		var memberCounts = mDynamicStrictRuns.getMemberCountColumn();
		Material currentMaterial = materials[sourceRunIndex];
		Texture currentTexture = textures[sourceRunIndex];
		for (int sourceIndex = sourceRunIndex - 1; sourceIndex >= 0; --sourceIndex)
		{
			if (materials[sourceIndex] == currentMaterial && textures[sourceIndex] == currentTexture)
			{
				return sourceIntervalCount > 0 && sourceIntervalCount <= mDynamicBatchMaxInterval ? sourceIndex : -1;
			}
			sourceIntervalCount += memberCounts[sourceIndex];
			if (sourceIntervalCount > mDynamicBatchMaxInterval)
			{
				break;
			}
		}
		return -1;
	}
	private bool doesDynamicRunDependOnSourceRange(int sourceRunIndex, int affectedRunStart, int affectedRunEnd)
	{
		if (sourceRunIndex <= affectedRunStart || affectedRunEnd < affectedRunStart)
		{
			return false;
		}
		int previousMatchingRunIndex = findDynamicPreviousMatchingRunIndex(sourceRunIndex);
		if (previousMatchingRunIndex < 0)
		{
			return false;
		}
		if (previousMatchingRunIndex >= affectedRunStart && previousMatchingRunIndex <= affectedRunEnd)
		{
			return true;
		}
		int crossedRunStart = previousMatchingRunIndex + 1;
		int crossedRunEnd = sourceRunIndex - 1;
		return crossedRunStart <= affectedRunEnd && crossedRunEnd >= affectedRunStart;
	}
	private bool findDynamicStructureStrictAnchor(
		int sourceRunIndex,
		int approximatePrevKey,
		ref int drawPatchStart,
		ref int drawPatchEnd,
		out int strictAnchorKey,
		ref FastUIFrameStats stats
	)
	{
		strictAnchorKey = approximatePrevKey;
		int visitLimit = Mathf.Min(FastUISpatialUtility.MAX_LOCAL_RUN_ORDER_RUN_COUNT, Mathf.Max(mDynamicBatchMaxInterval + mState.getMutationKeys().Count + 8, 12));
		int visited = 0;
		while (strictAnchorKey >= 0)
		{
			int anchorSourceIndex = findDynamicStrictRunByMemberStart(strictAnchorKey);
			if (anchorSourceIndex >= 0 && anchorSourceIndex < sourceRunIndex)
			{
				break;
			}
			if (!includeDynamicRunOldDrawRange(strictAnchorKey, ref drawPatchStart, ref drawPatchEnd))
			{
				return false;
			}
			strictAnchorKey = mState.getPrevious(strictAnchorKey);
			++stats.mDynamicBatchRunOrderListVisitCount;
			if (++visited > visitLimit)
			{
				return false;
			}
		}
		int cursorKey = strictAnchorKey >= 0 ? mState.getNext(strictAnchorKey) : mState.getHeadKey();
		int lastEarlierKey = strictAnchorKey;
		int scanCount = 0;
		while (cursorKey >= 0 && scanCount < visitLimit)
		{
			int cursorSourceIndex = findDynamicStrictRunByMemberStart(cursorKey);
			if (cursorSourceIndex < 0)
			{
				return false;
			}
			++stats.mDynamicBatchRunOrderListVisitCount;
			if (cursorSourceIndex < sourceRunIndex)
			{
				lastEarlierKey = cursorKey;
				if (!includeDynamicRunOldDrawRange(cursorKey, ref drawPatchStart, ref drawPatchEnd))
				{
					return false;
				}
			}
			cursorKey = mState.getNext(cursorKey);
			++scanCount;
		}
		strictAnchorKey = lastEarlierKey;
		return true;
	}
	// 评估单个Run是否需要跨越邻居，并记录依赖信息供后续增量传播复用。
	private bool evaluateDynamicRunDecision(
		int sourceRunIndex,
		int currentKey,
		bool reuseCachedStructure,
		bool reuseCachedCrossedBounds,
		out bool reordered,
		out bool structuralAllowed,
		out int anchorKey,
		out int restoreAnchorKey,
		out int crossedMemberCount,
		out SpatialBounds crossedBounds,
		out bool crossedBoundsValid,
		ref FastUIFrameStats stats
	)
	{
		reordered = false;
		structuralAllowed = false;
		anchorKey = -1;
		restoreAnchorKey = -1;
		crossedMemberCount = 0;
		crossedBounds = default;
		crossedBoundsValid = false;
		int previousMatchingRunIndex = findDynamicPreviousMatchingRunIndex(sourceRunIndex);
		if (previousMatchingRunIndex < 0)
		{
			mDecisionCache.clearDependencies(currentKey);
			return true;
		}
		++stats.mDynamicBatchCandidateCount;
		SpatialRun currentRun = mDynamicStrictRuns.Get(sourceRunIndex);
		anchorKey = mDynamicStrictRuns[previousMatchingRunIndex].mMemberStart;
		var memberRenderIndexColumn = mDynamicMemberRenderIndices.getValueColumn();
		var boundsValidColumn = mDynamicBoundsValid.getValueColumn();
		var boundsMinXColumn = mDynamicBounds.getMinXColumn();
		var boundsMinYColumn = mDynamicBounds.getMinYColumn();
		var boundsMaxXColumn = mDynamicBounds.getMaxXColumn();
		var boundsMaxYColumn = mDynamicBounds.getMaxYColumn();
		var boundsCenterZColumn = mDynamicBounds.getCenterZColumn();
		if (!mState.contains(anchorKey) || !mState.contains(currentKey))
		{
			return false;
		}
		bool hasCachedDecision = mDecisionCache.tryGet(
			currentKey,
			out _,
			out bool cachedStructuralAllowed,
			out int cachedAnchorKey,
			out int cachedRestoreAnchorKey,
			out int cachedCrossedMemberCount,
			out SpatialBounds cachedCrossedBounds,
			out bool cachedCrossedBoundsValid
		);
		int knownRestoreAnchorKey = -1;
		if (reuseCachedStructure && hasCachedDecision && cachedAnchorKey == anchorKey)
		{
			structuralAllowed = cachedStructuralAllowed;
			restoreAnchorKey = cachedRestoreAnchorKey;
			crossedMemberCount = cachedCrossedMemberCount;
			crossedBounds = cachedCrossedBounds;
			crossedBoundsValid = cachedCrossedBoundsValid;
			if (!structuralAllowed || !currentRun.mBoundsValid)
			{
				return true;
			}
			if (reuseCachedCrossedBounds && crossedBoundsValid && !FastUISpatialUtility.isOverlap(currentRun, crossedBounds))
			{
				reordered = true;
				return true;
			}
			FastUIIntDataECSList dependencies = mDecisionCache.getDependencies(currentKey);
			if (dependencies != null && dependencies.Count > 0)
			{
				var dependencyKeys = dependencies.getValueColumn();
				bool canReorder = true;
				bool overlapClear = true;
				bool hasBounds = false;
				bool unionBoundsValid = true;
				crossedMemberCount = 0;
				crossedBounds = default;
				for (int dependencyIndex = 0; dependencyIndex < dependencies.Count; ++dependencyIndex)
				{
					int crossedKey = dependencyKeys[dependencyIndex];
					++stats.mDynamicBatchRunOrderListVisitCount;
					int crossedRunIndex = findDynamicStrictRunByMemberStart(crossedKey);
					if (crossedRunIndex <= previousMatchingRunIndex || crossedRunIndex >= sourceRunIndex)
					{
						canReorder = false;
						break;
					}
					SpatialRun crossedRun = mDynamicStrictRuns.Get(crossedRunIndex);
					crossedMemberCount += crossedRun.mMemberCount;
					appendDynamicCrossedBounds(crossedRun, ref crossedBounds, ref hasBounds, ref unionBoundsValid);
					if (crossedMemberCount > mDynamicBatchMaxInterval)
					{
						canReorder = false;
						break;
					}
					if (overlapClear)
					{
						for (int memberOffset = 0; memberOffset < crossedRun.mMemberCount; ++memberOffset)
						{
							int crossedRenderIndex = memberRenderIndexColumn[crossedRun.mMemberStart + memberOffset];
							++stats.mDynamicBatchOverlapCheckCount;
							if (!boundsValidColumn[crossedRenderIndex])
							{
								overlapClear = false;
								break;
							}
							SpatialBounds memberBounds = new SpatialBounds(
								boundsMinXColumn[crossedRenderIndex],
								boundsMinYColumn[crossedRenderIndex],
								boundsMaxXColumn[crossedRenderIndex],
								boundsMaxYColumn[crossedRenderIndex],
								boundsCenterZColumn[crossedRenderIndex]
							);
							if (FastUISpatialUtility.isOverlap(currentRun, memberBounds))
							{
								overlapClear = false;
								break;
							}
						}
					}
				}
				structuralAllowed = canReorder && dependencies.Count > 0;
				crossedBoundsValid = structuralAllowed && hasBounds && unionBoundsValid;
				reordered = structuralAllowed && overlapClear;
				return true;
			}
			knownRestoreAnchorKey = cachedRestoreAnchorKey;
		}
		FastUIIntDataECSList rebuiltDependencies = mDecisionCache.getOrCreateDependencies(currentKey);
		rebuiltDependencies?.Clear();
		bool allow = true;
		bool hasCrossedEarlierRun = false;
		bool exactOverlapClear = currentRun.mBoundsValid;
		bool hasCrossedBounds = false;
		bool unionValid = true;
		crossedMemberCount = 0;
		crossedBounds = default;
		int lastEarlierKey = anchorKey;
		int cursorKey = mState.getNext(anchorKey);
		int visited = 0;
		bool reachedKnownRestoreAnchor = knownRestoreAnchorKey < 0;
		while (cursorKey >= 0)
		{
			++stats.mDynamicBatchRunOrderListVisitCount;
			int nextKey = mState.getNext(cursorKey);
			if (cursorKey != currentKey)
			{
				int cursorSourceIndex = findDynamicStrictRunByMemberStart(cursorKey);
				if (cursorSourceIndex < 0)
				{
					return false;
				}
				if (cursorSourceIndex < sourceRunIndex)
				{
					lastEarlierKey = cursorKey;
					if (cursorSourceIndex <= previousMatchingRunIndex)
					{
						allow = false;
					}
					else
					{
						hasCrossedEarlierRun = true;
						rebuiltDependencies?.Add(new FastUIIntData
						{
							mValue = cursorKey,
						});
						SpatialRun crossedRun = mDynamicStrictRuns.Get(cursorSourceIndex);
						crossedMemberCount += crossedRun.mMemberCount;
						appendDynamicCrossedBounds(crossedRun, ref crossedBounds, ref hasCrossedBounds, ref unionValid);
						if (crossedMemberCount > mDynamicBatchMaxInterval)
						{
							allow = false;
						}
						if (exactOverlapClear && allow)
						{
							for (int crossedMemberOffset = 0; crossedMemberOffset < crossedRun.mMemberCount; ++crossedMemberOffset)
							{
								int crossedRenderIndex = memberRenderIndexColumn[crossedRun.mMemberStart + crossedMemberOffset];
								++stats.mDynamicBatchOverlapCheckCount;
								if (!boundsValidColumn[crossedRenderIndex])
								{
									exactOverlapClear = false;
									break;
								}
								SpatialBounds memberBounds = new SpatialBounds(
									boundsMinXColumn[crossedRenderIndex],
									boundsMinYColumn[crossedRenderIndex],
									boundsMaxXColumn[crossedRenderIndex],
									boundsMaxYColumn[crossedRenderIndex],
									boundsCenterZColumn[crossedRenderIndex]
								);
								if (FastUISpatialUtility.isOverlap(currentRun, memberBounds))
								{
									exactOverlapClear = false;
									break;
								}
							}
						}
					}
				}
			}
			if (cursorKey == knownRestoreAnchorKey)
			{
				reachedKnownRestoreAnchor = true;
				break;
			}
			cursorKey = nextKey;
			if (++visited > FastUISpatialUtility.MAX_LOCAL_RUN_ORDER_RUN_COUNT)
			{
				return false;
			}
		}
		if (!reachedKnownRestoreAnchor)
		{
			return false;
		}
		restoreAnchorKey = knownRestoreAnchorKey >= 0 ? knownRestoreAnchorKey : lastEarlierKey;
		structuralAllowed = allow && hasCrossedEarlierRun;
		crossedBoundsValid = structuralAllowed && hasCrossedBounds && unionValid;
		reordered = structuralAllowed && exactOverlapClear;
		if (!structuralAllowed)
		{
			rebuiltDependencies?.Clear();
		}
		return true;
	}
	private bool reevaluateDynamicRunOrderEntry(
		int sourceRunIndex,
		bool reuseCachedStructure,
		bool reuseCachedCrossedBounds,
		out bool decisionChanged,
		out bool orderMoved,
		out int changedDrawStart,
		out int changedDrawEnd,
		ref FastUIFrameStats stats
	)
	{
		decisionChanged = false;
		orderMoved = false;
		changedDrawStart = -1;
		changedDrawEnd = -1;
		if ((uint)sourceRunIndex >= (uint)mDynamicStrictRuns.Count)
		{
			return false;
		}
		SpatialRun currentRun = mDynamicStrictRuns.Get(sourceRunIndex);
		int currentKey = currentRun.mMemberStart;
		if (!mState.contains(currentKey))
		{
			return false;
		}
		bool hadPreviousDecision = mDecisionCache.tryGet(
			currentKey,
			out bool previousReordered,
			out _,
			out int previousAnchorKey,
			out int previousRestoreAnchorKey,
			out _,
			out _,
			out _
		);
		if (!evaluateDynamicRunDecision(
			sourceRunIndex,
			currentKey,
			reuseCachedStructure,
			reuseCachedCrossedBounds,
			out bool reordered,
			out bool structuralAllowed,
			out int newAnchorKey,
			out int restoreAnchorKey,
			out int crossedMemberCount,
			out SpatialBounds crossedBounds,
			out bool crossedBoundsValid,
			ref stats))
		{
			return false;
		}
		decisionChanged = !hadPreviousDecision || previousReordered != reordered || (reordered && previousAnchorKey != newAnchorKey);
		if (decisionChanged)
		{
			++stats.mDynamicBatchLocalRunOrderDecisionChangeCount;
		}
		mDecisionCache.set(
			currentKey,
			reordered,
			structuralAllowed,
			newAnchorKey,
			restoreAnchorKey,
			crossedMemberCount,
			crossedBounds,
			crossedBoundsValid
		);
		if (!decisionChanged)
		{
			if (reordered)
			{
				++stats.mDynamicBatchReorderCount;
				stats.mDynamicBatchMovedElementCount += crossedMemberCount;
			}
			return true;
		}
		if (reordered)
		{
			if (!moveDynamicRunOrderAfter(currentKey, newAnchorKey, ref changedDrawStart, ref changedDrawEnd, ref stats))
			{
				return false;
			}
			orderMoved = changedDrawStart >= 0;
			++stats.mDynamicBatchReorderCount;
			stats.mDynamicBatchMovedElementCount += crossedMemberCount;
			return true;
		}
		if (hadPreviousDecision && previousReordered)
		{
			int targetRestoreAnchorKey = restoreAnchorKey;
			if (reuseCachedStructure && previousAnchorKey == newAnchorKey && previousRestoreAnchorKey >= 0)
			{
				targetRestoreAnchorKey = previousRestoreAnchorKey;
			}
			if (targetRestoreAnchorKey >= 0 && !mState.contains(targetRestoreAnchorKey))
			{
				return false;
			}
			int beforePrevKey = mState.getPrevious(currentKey);
			if (beforePrevKey != targetRestoreAnchorKey)
			{
				if (!moveDynamicRunOrderAfter(currentKey, targetRestoreAnchorKey, ref changedDrawStart, ref changedDrawEnd, ref stats))
				{
					return false;
				}
				orderMoved = changedDrawStart >= 0;
			}
		}
		return true;
	}
	// 局部RunOrder只访问依赖窗口；任何不确定情况返回false，让上层回退Full保证正确性。
	public bool tryBuildDynamicRunOrderLocal(
		int dirtyRunStart,
		int dirtyRunEnd,
		bool structureChanged,
		out bool runOrderTouched,
		out int drawPatchStart,
		out int drawPatchEnd,
		ref FastUIFrameStats stats
	)
	{
		runOrderTouched = false;
		drawPatchStart = -1;
		drawPatchEnd = -1;
		mState.clearPatchMarks();
		if (mDynamicStrictRuns.Count == 0 || mState.getCount() == 0 || dirtyRunStart < 0 || dirtyRunEnd < dirtyRunStart ||
			dirtyRunEnd >= mDynamicStrictRuns.Count)
		{
			return false;
		}
		int directAffectedRunStart = dirtyRunStart;
		int directAffectedRunEnd = dirtyRunEnd;
		if (structureChanged)
		{
			if (!syncDynamicRunOrderStructure(
			dirtyRunStart,
			dirtyRunEnd,
			out directAffectedRunStart,
			out directAffectedRunEnd,
			out bool syncPermutationChanged,
			out int syncDrawStart,
			out int syncDrawEnd,
			ref stats))
			{
				return false;
			}
			if (syncPermutationChanged)
			{
				includeDynamicDrawPatchRange(syncDrawStart, syncDrawEnd, ref drawPatchStart, ref drawPatchEnd);
				runOrderTouched = true;
			}
		}
		int searchRunEnd = expandDynamicRunOrderEndRight(directAffectedRunEnd);
		int structureInitialSearchEnd = structureChanged ? searchRunEnd : directAffectedRunEnd;
		if (searchRunEnd < directAffectedRunStart)
		{
			return false;
		}
		++stats.mDynamicBatchLocalRunOrderRefreshCount;
		int evaluatedCount = 0;
		int propagationAffectedRunEnd = directAffectedRunEnd;
		for (int sourceRunIndex = directAffectedRunStart; sourceRunIndex <= searchRunEnd; ++sourceRunIndex)
		{
			bool directAffected = sourceRunIndex <= directAffectedRunEnd;
			bool structureDependency = structureChanged && sourceRunIndex <= structureInitialSearchEnd;
			if (!directAffected && !structureDependency &&
				!doesDynamicRunDependOnSourceRange(sourceRunIndex, directAffectedRunStart, propagationAffectedRunEnd))
			{
				continue;
			}
			if (++evaluatedCount > FastUISpatialUtility.MAX_LOCAL_RUN_ORDER_RUN_COUNT)
			{
				return false;
			}
			++stats.mDynamicBatchLocalRunOrderSourceRunCount;
			++stats.mDynamicBatchLocalRunOrderOrderRunCount;
			bool reuseCachedStructure = !structureChanged && !runOrderTouched;
			bool reuseCachedCrossedBounds = reuseCachedStructure && directAffectedRunStart == directAffectedRunEnd && sourceRunIndex == directAffectedRunStart;
			if (!reevaluateDynamicRunOrderEntry(
			sourceRunIndex,
			reuseCachedStructure,
			reuseCachedCrossedBounds,
			out bool entryDecisionChanged,
			out bool entryOrderMoved,
			out int entryDrawStart,
			out int entryDrawEnd,
			ref stats))
			{
				return false;
			}
			if (!entryDecisionChanged)
			{
				continue;
			}
			if (entryOrderMoved)
			{
				runOrderTouched = true;
				includeDynamicDrawPatchRange(entryDrawStart, entryDrawEnd, ref drawPatchStart, ref drawPatchEnd);
			}
			if (sourceRunIndex > propagationAffectedRunEnd)
			{
				propagationAffectedRunEnd = sourceRunIndex;
			}
			int propagatedEnd = expandDynamicRunOrderEndRight(sourceRunIndex);
			if (propagatedEnd > searchRunEnd)
			{
				searchRunEnd = propagatedEnd;
			}
		}
		return mState.getCount() == mDynamicStrictRuns.Count;
	}
	private void appendDynamicCrossedBounds(SpatialRun run, ref SpatialBounds bounds, ref bool hasBounds, ref bool boundsValid)
	{
		if (!run.mBoundsValid)
		{
			boundsValid = false;
			return;
		}
		if (!hasBounds)
		{
			bounds = new SpatialBounds(run.mMinX, run.mMinY, run.mMaxX, run.mMaxY, run.mCenterZ);
			hasBounds = true;
			return;
		}
		if (Mathf.Abs(bounds.mCenterZ - run.mCenterZ) > 0.0001f)
		{
			boundsValid = false;
			return;
		}
		bounds.mMinX = Mathf.Min(bounds.mMinX, run.mMinX);
		bounds.mMinY = Mathf.Min(bounds.mMinY, run.mMinY);
		bounds.mMaxX = Mathf.Max(bounds.mMaxX, run.mMaxX);
		bounds.mMaxY = Mathf.Max(bounds.mMaxY, run.mMaxY);
	}
}
