using EasyECS;
using System.Collections.Generic;
using UnityEngine;

// 应用层显式SOA分组的RenderOrder投影器。
// Logical Hierarchy始终保持AoS；Full Build只在结构变化时执行。
// BatchKey变化只标记对应Lane Dirty，不重新扫描全部Record。
// Nested SOA会在Full Build阶段递归展开为最终扁平Lane；运行期Dirty Lane仍然直接O(1)定位。
// 当前仍是Fixed-Structure SOA：同一SOA维度的Record RenderElement结构必须一致；Sparse SOA后续单独处理。
public sealed class FastUISOARenderSystem
{
	private readonly FastCanvas mOwnerCanvas;
	private readonly HashSet<FastSOARenderGroup> mGroups = new();
	private readonly List<FastSOARenderGroup> mSortedGroups = new();
	private readonly HashSet<FastSOARenderGroup> mConsumedGroups = new();
	private readonly List<List<int>> mBuildLanes = new();
	private readonly List<FastSOARenderGroup> mBuildGroups = new();
	private readonly List<int> mBuildGroupDepths = new();
	private readonly HashSet<FastSOARenderGroup> mBuildGroupSet = new();
	private readonly HashSet<int> mBuildRenderIndexSet = new();
	private readonly Int_ECSList mDrawOrder;
	private readonly Int_ECSList mRecordStarts;
	private readonly Int_ECSList mRenderToLaneIndex;
	private readonly Int_ECSList mLaneDrawStarts;
	private readonly Int_ECSList mLaneCounts;
	private readonly Int_ECSList mLaneBatchKeyCounts;
	private readonly Int_ECSList mDirtyLanes;
	private readonly Bool_ECSList mLaneDirtyFlags;
	private readonly Int_ECSList mLaneMembers;
	private readonly List<Material> mLaneMaterials = new();
	private readonly List<Texture> mLaneTextures = new();
	private int mConvertedGroupCount;
	private int mRootGroupCount;
	private int mNestedGroupCount;
	private int mMaxNestedDepth;
	private int mRecordCount;
	private int mLaneCount;
	private int mProjectedElementCount;
	private int mBatchKeyGroupCount;
	private int mInvalidGroupCount;
	private int mBuildLaneCount;
	private int mBuildRecordCount;
	private bool mDrawOrderReordered;
	public FastUISOARenderSystem(FastCanvas ownerCanvas)
	{
		mOwnerCanvas = ownerCanvas;
		mDrawOrder = new Int_ECSList(256);
		mRecordStarts = new Int_ECSList(256);
		mRenderToLaneIndex = new Int_ECSList(256);
		mLaneDrawStarts = new Int_ECSList(16);
		mLaneCounts = new Int_ECSList(16);
		mLaneBatchKeyCounts = new Int_ECSList(16);
		mDirtyLanes = new Int_ECSList(16);
		mLaneDirtyFlags = new Bool_ECSList(16);
		mLaneMembers = new Int_ECSList(256);
	}
	public int getGroupCount() { return mGroups.Count; }
	public int getConvertedGroupCount() { return mConvertedGroupCount; }
	public int getRootGroupCount() { return mRootGroupCount; }
	public int getNestedGroupCount() { return mNestedGroupCount; }
	public int getMaxNestedDepth() { return mMaxNestedDepth; }
	public int getRecordCount() { return mRecordCount; }
	public int getLaneCount() { return mLaneCount; }
	public int getProjectedElementCount() { return mProjectedElementCount; }
	public int getBatchKeyGroupCount() { return mBatchKeyGroupCount; }
	public int getInvalidGroupCount() { return mInvalidGroupCount; }
	public bool isDrawOrderReordered() { return mDrawOrderReordered; }
	public bool hasDirtyLanes() { return mDirtyLanes.Count > 0; }
	public Int_ECSList getDrawOrder() { return mDrawOrder; }
	public int getLaneIndexForRenderIndex(int renderIndex)
	{
		return (uint)renderIndex < (uint)mRenderToLaneIndex.Count ? mRenderToLaneIndex[renderIndex] : -1;
	}
	public void register(FastSOARenderGroup group)
	{
		if (group != null)
		{
			mGroups.Add(group);
		}
	}
	public void unregister(FastSOARenderGroup group)
	{
		if (group != null)
		{
			mGroups.Remove(group);
		}
	}
	// O(1)判断RenderElement是否属于已成功转换的SOA Lane，并去重记录Dirty Lane。
	public bool markBatchKeyDirty(int renderIndex)
	{
		if ((uint)renderIndex >= (uint)mRenderToLaneIndex.Count)
		{
			return false;
		}
		int laneIndex = mRenderToLaneIndex[renderIndex];
		if ((uint)laneIndex >= (uint)mLaneDrawStarts.Count)
		{
			return false;
		}
		var laneDirtyFlags = mLaneDirtyFlags.getValueColumn();
		if (!laneDirtyFlags[laneIndex])
		{
			laneDirtyFlags[laneIndex] = true;
			mDirtyLanes.Add(laneIndex);
		}
		return true;
	}
	public void buildDrawOrder(List<FastRawImage> renderElements, FastUITransformRangeSystem transformRanges, Material defaultMaterial,
		ref FastUIFrameStats stats)
	{
		long startTick = System.Diagnostics.Stopwatch.GetTimestamp();
		++stats.mSOABuildCount;
		int renderCount = renderElements != null ? renderElements.Count : 0;
		prepareIdentityOrder(renderCount);
		prepareRenderToLaneIndex(renderCount);
		mLaneDrawStarts.Clear();
		mLaneCounts.Clear();
		mLaneBatchKeyCounts.Clear();
		mLaneDirtyFlags.Clear();
		mDirtyLanes.Clear();
		mConsumedGroups.Clear();
		mConvertedGroupCount = 0;
		mRootGroupCount = 0;
		mNestedGroupCount = 0;
		mMaxNestedDepth = 0;
		mRecordCount = 0;
		mLaneCount = 0;
		mProjectedElementCount = 0;
		mBatchKeyGroupCount = 0;
		mInvalidGroupCount = 0;
		mSortedGroups.Clear();
		if (mGroups.Count == 1)
		{
			foreach (FastSOARenderGroup group in mGroups)
			{
				if (isUsableGroup(group))
				{
					mSortedGroups.Add(group);
				}
			}
		}
		else
		{
			foreach (FastSOARenderGroup group in mGroups)
			{
				if (isUsableGroup(group) && !hasUsableSOAAncestor(group.transform))
				{
					mSortedGroups.Add(group);
				}
			}
		}
		mSortedGroups.Sort(compareGroupByRenderStart);
		mRootGroupCount = mSortedGroups.Count;
		int previousGroupEnd = -1;
		for (int groupIndex = 0; groupIndex < mSortedGroups.Count; ++groupIndex)
		{
			FastSOARenderGroup group = mSortedGroups[groupIndex];
			if (!tryBuildGroup(renderElements, transformRanges, defaultMaterial, group, previousGroupEnd, out int groupEnd))
			{
				continue;
			}
			previousGroupEnd = groupEnd;
		}
		refreshDrawOrderReordered(renderCount);
		stats.mSOABuildCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - startTick) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
		writeStats(ref stats);
	}
	// BatchKey变化只重排Dirty Lane。Nested SOA在Full Build后已经完全扁平化，因此这里与单层SOA完全相同。
	public bool refreshDirtyLanes(List<FastRawImage> renderElements, Material defaultMaterial, ref FastUIFrameStats stats)
	{
		if (mDirtyLanes.Count == 0)
		{
			return false;
		}
		long startTick = System.Diagnostics.Stopwatch.GetTimestamp();
		++stats.mSOALaneRefreshCount;
		stats.mSOADirtyLaneCount += mDirtyLanes.Count;
		bool orderChanged = false;
		var dirtyLaneColumn = mDirtyLanes.getValueColumn();
		var laneDirtyFlags = mLaneDirtyFlags.getValueColumn();
		for (int i = 0; i < mDirtyLanes.Count; ++i)
		{
			int laneIndex = dirtyLaneColumn[i];
			if ((uint)laneIndex >= (uint)mLaneDrawStarts.Count)
			{
				continue;
			}
			orderChanged |= reorderLane(renderElements, defaultMaterial, laneIndex, ref stats);
			laneDirtyFlags[laneIndex] = false;
		}
		mDirtyLanes.Clear();
		stats.mSOALaneRefreshCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - startTick) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
		writeStats(ref stats);
		return orderChanged;
	}
	public void dispose()
	{
		mGroups.Clear();
		mSortedGroups.Clear();
		mConsumedGroups.Clear();
		mBuildGroups.Clear();
		mBuildGroupDepths.Clear();
		mBuildGroupSet.Clear();
		mBuildRenderIndexSet.Clear();
		for (int i = 0; i < mBuildLanes.Count; ++i)
		{
			mBuildLanes[i].Clear();
		}
		mBuildLanes.Clear();
		mLaneMaterials.Clear();
		mLaneTextures.Clear();
		mDrawOrder.Dispose();
		mRecordStarts.Dispose();
		mRenderToLaneIndex.Dispose();
		mLaneDrawStarts.Dispose();
		mLaneCounts.Dispose();
		mLaneBatchKeyCounts.Dispose();
		mDirtyLanes.Dispose();
		mLaneDirtyFlags.Dispose();
		mLaneMembers.Dispose();
	}
	private bool isUsableGroup(FastSOARenderGroup group)
	{
		return group != null && group.isActiveAndEnabled && group.getCanvas() == mOwnerCanvas;
	}
	private bool hasUsableSOAAncestor(Transform transform)
	{
		Transform current = transform != null ? transform.parent : null;
		while (current != null)
		{
			if (current.TryGetComponent(out FastSOARenderGroup group) && isUsableGroup(group))
			{
				return true;
			}
			if (current == mOwnerCanvas.transform)
			{
				break;
			}
			current = current.parent;
		}
		return false;
	}
	private int compareGroupByRenderStart(FastSOARenderGroup first, FastSOARenderGroup second)
	{
		return getGroupRenderStart(first).CompareTo(getGroupRenderStart(second));
	}
	private int getGroupRenderStart(FastSOARenderGroup group)
	{
		if (group == null || group.getRectTransform().childCount == 0)
		{
			return int.MaxValue;
		}
		Transform firstChild = group.getRectTransform().GetChild(0);
		if (mOwnerCanvas.tryGetTransformRenderRange(firstChild, out int start, out _))
		{
			return start;
		}
		return int.MaxValue;
	}
	private bool tryBuildGroup(List<FastRawImage> renderElements, FastUITransformRangeSystem transformRanges, Material defaultMaterial,
		FastSOARenderGroup group, int previousGroupEnd, out int groupEnd)
	{
		if (mGroups.Count == mRootGroupCount || !hasUsableSOADescendant(group))
		{
			return tryBuildFlatGroup(renderElements, transformRanges, defaultMaterial, group, previousGroupEnd, out groupEnd);
		}
		return tryBuildNestedGroup(renderElements, transformRanges, defaultMaterial, group, previousGroupEnd, out groupEnd);
	}
	private bool hasUsableSOADescendant(FastSOARenderGroup root)
	{
		if (root == null || mGroups.Count <= mRootGroupCount)
		{
			return false;
		}
		foreach (FastSOARenderGroup group in mGroups)
		{
			if (group != root && isUsableGroup(group) && group.transform.IsChildOf(root.transform))
			{
				return true;
			}
		}
		return false;
	}
	// 单层Fixed-Structure SOA保持1.0.12的直接构建路径。
	// 不创建Managed Record/List/HashSet，不递归扫描Hierarchy；Nested功能不会让普通SOA承担额外构建成本。
	private bool tryBuildFlatGroup(List<FastRawImage> renderElements, FastUITransformRangeSystem transformRanges, Material defaultMaterial,
		FastSOARenderGroup group, int previousGroupEnd, out int groupEnd)
	{
		groupEnd = previousGroupEnd;
		RectTransform root = group.getRectTransform();
		int recordCount = root.childCount;
		if (recordCount <= 1)
		{
			group.setBuildResult(true, null);
			return true;
		}
		mRecordStarts.Clear();
		int recordRenderCount = -1;
		int firstStart = -1;
		int expectedStart = -1;
		for (int recordIndex = 0; recordIndex < recordCount; ++recordIndex)
		{
			Transform record = root.GetChild(recordIndex);
			if (!transformRanges.tryGetRange(record, out int recordStart, out int renderCount) || renderCount <= 0)
			{
				group.setBuildResult(false, "直接子节点没有RenderElement,Record=" + record.name);
				++mInvalidGroupCount;
				return false;
			}
			if (recordRenderCount < 0)
			{
				recordRenderCount = renderCount;
				firstStart = recordStart;
				expectedStart = recordStart;
			}
			else if (recordRenderCount != renderCount)
			{
				group.setBuildResult(false, "Record RenderElement数量不一致,期望=" + recordRenderCount + ",实际=" + renderCount + ",Record=" + record.name);
				++mInvalidGroupCount;
				return false;
			}
			if (recordStart != expectedStart)
			{
				group.setBuildResult(false, "Record RenderRange不连续,当前仍为Fixed-Structure SOA,Record=" + record.name);
				++mInvalidGroupCount;
				return false;
			}
			for (int slot = 0; slot < renderCount; ++slot)
			{
				int renderIndex = recordStart + slot;
				FastRawImage element = (uint)renderIndex < (uint)renderElements.Count ? renderElements[renderIndex] : null;
				if (element == null || (element.transform != record && !element.transform.IsChildOf(record)))
				{
					group.setBuildResult(false, "Record中存在空RenderSlot或非本Record元素,Record=" + record.name + ",Slot=" + slot);
					++mInvalidGroupCount;
					return false;
				}
				FastUIMaskMaterialMode mode = element.getMaskState().mMode;
				if (mode == FastUIMaskMaterialMode.Writer || mode == FastUIMaskMaterialMode.Pop)
				{
					group.setBuildResult(false, "Record内部包含Stencil Writer/Pop,SOA不能跨越Stencil Barrier,Record=" + record.name);
					++mInvalidGroupCount;
					return false;
				}
				if (recordIndex > 0)
				{
					FastRawImage reference = renderElements[mRecordStarts[0] + slot];
					if (reference == null || reference.GetType() != element.GetType())
					{
						group.setBuildResult(false, "相同RenderSlot类型不一致,Slot=" + slot + ",Record=" + record.name);
						++mInvalidGroupCount;
						return false;
					}
				}
			}
			mRecordStarts.Add(recordStart);
			expectedStart += renderCount;
		}
		int regionEnd = firstStart + recordCount * recordRenderCount;
		if (firstStart <= previousGroupEnd)
		{
			group.setBuildResult(false, "顶层SOA Group RenderRange发生重叠");
			++mInvalidGroupCount;
			return false;
		}
		int writeIndex = firstStart;
		var recordStarts = mRecordStarts.getValueColumn();
		var drawOrder = mDrawOrder.getValueColumn();
		var renderToLane = mRenderToLaneIndex.getValueColumn();
		for (int slot = 0; slot < recordRenderCount; ++slot)
		{
			int laneIndex = mLaneDrawStarts.Count;
			int laneDrawStart = writeIndex;
			mLaneMaterials.Clear();
			mLaneTextures.Clear();
			for (int recordIndex = 0; recordIndex < recordCount; ++recordIndex)
			{
				FastRawImage element = renderElements[recordStarts[recordIndex] + slot];
				Material material = element.getRenderMaterial(defaultMaterial);
				Texture texture = element.getRenderTexture();
				if (!containsBatchKey(material, texture))
				{
					mLaneMaterials.Add(material);
					mLaneTextures.Add(texture);
				}
			}
			for (int keyIndex = 0; keyIndex < mLaneMaterials.Count; ++keyIndex)
			{
				Material material = mLaneMaterials[keyIndex];
				Texture texture = mLaneTextures[keyIndex];
				for (int recordIndex = 0; recordIndex < recordCount; ++recordIndex)
				{
					int renderIndex = recordStarts[recordIndex] + slot;
					FastRawImage element = renderElements[renderIndex];
					if (element.getRenderMaterial(defaultMaterial) == material && element.getRenderTexture() == texture)
					{
						drawOrder[writeIndex++] = renderIndex;
					}
				}
			}
			mLaneDrawStarts.Add(laneDrawStart);
			mLaneCounts.Add(recordCount);
			mLaneBatchKeyCounts.Add(mLaneMaterials.Count);
			mLaneDirtyFlags.Add(false);
			for (int recordIndex = 0; recordIndex < recordCount; ++recordIndex)
			{
				renderToLane[recordStarts[recordIndex] + slot] = laneIndex;
			}
			mBatchKeyGroupCount += mLaneMaterials.Count;
			++mLaneCount;
		}
		if (writeIndex != regionEnd)
		{
			for (int i = firstStart; i < regionEnd; ++i)
			{
				drawOrder[i] = i;
				renderToLane[i] = -1;
			}
			group.setBuildResult(false, "SOA投影成员数量异常");
			++mInvalidGroupCount;
			return false;
		}
		group.setBuildResult(true, null);
		++mConvertedGroupCount;
		mRecordCount += recordCount;
		mProjectedElementCount += recordCount * recordRenderCount;
		groupEnd = regionEnd - 1;
		return true;
	}
	private bool tryBuildNestedGroup(List<FastRawImage> renderElements, FastUITransformRangeSystem transformRanges, Material defaultMaterial,
		FastSOARenderGroup group, int previousGroupEnd, out int groupEnd)
	{
		groupEnd = previousGroupEnd;
		if (!tryGetGroupRegion(group, transformRanges, out int firstStart, out int regionCount, out string regionError))
		{
			markGroupTreeInvalid(group, regionError);
			return false;
		}
		if (regionCount <= 0)
		{
			group.setBuildResult(true, null);
			return true;
		}
		int regionEnd = firstStart + regionCount;
		if (firstStart <= previousGroupEnd)
		{
			markGroupTreeInvalid(group, "顶层SOA Group RenderRange发生重叠");
			return false;
		}
		resetBuildScratch();
		List<FastSOARenderGroup> rootSet = new(1) { group };
		if (!tryCollectGroupSet(rootSet, 0, renderElements, transformRanges, out string error))
		{
			markGroupTreeInvalid(group, error);
			return false;
		}
		if (!validateBuildProjection(firstStart, regionEnd, out error))
		{
			markGroupTreeInvalid(group, error);
			return false;
		}
		commitBuildProjection(renderElements, defaultMaterial, firstStart);
		commitBuildGroups();
		mRecordCount += mBuildRecordCount;
		mProjectedElementCount += regionCount;
		groupEnd = regionEnd - 1;
		return true;
	}
	private bool tryCollectGroupSet(List<FastSOARenderGroup> groups, int depth, List<FastRawImage> renderElements,
		FastUITransformRangeSystem transformRanges, out string error)
	{
		error = null;
		if (groups == null || groups.Count == 0)
		{
			return true;
		}
		int recordCountPerGroup = -1;
		for (int i = 0; i < groups.Count; ++i)
		{
			FastSOARenderGroup group = groups[i];
			if (!isUsableGroup(group))
			{
				error = "Nested SOA Group未激活或不属于当前FastCanvas";
				return false;
			}
			int childCount = group.getRectTransform().childCount;
			if (recordCountPerGroup < 0)
			{
				recordCountPerGroup = childCount;
			}
			else if (recordCountPerGroup != childCount)
			{
				error = "Nested SOA对应Group的Record数量不一致,Depth=" + depth + ",Root=" + group.name;
				return false;
			}
			addBuildGroup(group, depth);
		}
		if (recordCountPerGroup <= 0)
		{
			return true;
		}
		List<Transform> records = new(groups.Count * recordCountPerGroup);
		for (int groupIndex = 0; groupIndex < groups.Count; ++groupIndex)
		{
			RectTransform root = groups[groupIndex].getRectTransform();
			for (int recordIndex = 0; recordIndex < recordCountPerGroup; ++recordIndex)
			{
				records.Add(root.GetChild(recordIndex));
			}
		}
		mBuildRecordCount += records.Count;
		return tryCollectRecordSet(records, depth, renderElements, transformRanges, out error);
	}
	private bool tryCollectRecordSet(List<Transform> records, int depth, List<FastRawImage> renderElements,
		FastUITransformRangeSystem transformRanges, out string error)
	{
		error = null;
		if (records == null || records.Count == 0)
		{
			return true;
		}
		int[] recordStarts = new int[records.Count];
		int recordRenderCount = -1;
		for (int i = 0; i < records.Count; ++i)
		{
			Transform record = records[i];
			if (!transformRanges.tryGetRange(record, out int recordStart, out int renderCount) || renderCount <= 0)
			{
				error = "SOA Record没有RenderElement,Record=" + (record != null ? record.name : "null");
				return false;
			}
			if (recordRenderCount < 0)
			{
				recordRenderCount = renderCount;
			}
			else if (recordRenderCount != renderCount)
			{
				error = "Record RenderElement数量不一致,期望=" + recordRenderCount + ",实际=" + renderCount +
					",Record=" + record.name + ",Depth=" + depth;
				return false;
			}
			recordStarts[i] = recordStart;
		}
		List<FastSOARenderGroup> referenceNestedGroups = new();
		collectImmediateNestedGroups(records[0], referenceNestedGroups);
		sortGroupsByRenderStart(referenceNestedGroups, transformRanges);
		int nestedCount = referenceNestedGroups.Count;
		int[] nestedRelativeStarts = new int[nestedCount];
		int[] nestedRegionCounts = new int[nestedCount];
		List<List<FastSOARenderGroup>> nestedGroupSets = new(nestedCount);
		int referenceCursor = 0;
		for (int nestedIndex = 0; nestedIndex < nestedCount; ++nestedIndex)
		{
			FastSOARenderGroup nestedGroup = referenceNestedGroups[nestedIndex];
			if (!tryGetGroupRegion(nestedGroup, transformRanges, out int nestedStart, out int nestedRegionCount, out string nestedError))
			{
				error = nestedError;
				return false;
			}
			int relativeStart = nestedStart - recordStarts[0];
			if (nestedRegionCount <= 0 || relativeStart < referenceCursor || relativeStart + nestedRegionCount > recordRenderCount)
			{
				error = "Nested SOA RenderRange不在父Record连续范围内,Group=" + nestedGroup.name + ",Depth=" + (depth + 1);
				return false;
			}
			nestedRelativeStarts[nestedIndex] = relativeStart;
			nestedRegionCounts[nestedIndex] = nestedRegionCount;
			referenceCursor = relativeStart + nestedRegionCount;
			nestedGroupSets.Add(new List<FastSOARenderGroup>(records.Count));
		}
		List<FastSOARenderGroup> nestedScratch = new();
		for (int recordIndex = 0; recordIndex < records.Count; ++recordIndex)
		{
			nestedScratch.Clear();
			collectImmediateNestedGroups(records[recordIndex], nestedScratch);
			sortGroupsByRenderStart(nestedScratch, transformRanges);
			if (nestedScratch.Count != nestedCount)
			{
				error = "Record Nested SOA数量不一致,期望=" + nestedCount + ",实际=" + nestedScratch.Count +
					",Record=" + records[recordIndex].name + ",Depth=" + depth;
				return false;
			}
			for (int nestedIndex = 0; nestedIndex < nestedCount; ++nestedIndex)
			{
				FastSOARenderGroup nestedGroup = nestedScratch[nestedIndex];
				if (!tryGetGroupRegion(nestedGroup, transformRanges, out int nestedStart, out int nestedRegionCount, out string nestedError))
				{
					error = nestedError;
					return false;
				}
				int relativeStart = nestedStart - recordStarts[recordIndex];
				if (relativeStart != nestedRelativeStarts[nestedIndex] || nestedRegionCount != nestedRegionCounts[nestedIndex])
				{
					error = "Record Nested SOA布局不一致,Record=" + records[recordIndex].name + ",NestedIndex=" + nestedIndex +
						",Depth=" + depth;
					return false;
				}
				nestedGroupSets[nestedIndex].Add(nestedGroup);
			}
		}
		int cursor = 0;
		for (int nestedIndex = 0; nestedIndex < nestedCount; ++nestedIndex)
		{
			int nestedStart = nestedRelativeStarts[nestedIndex];
			for (; cursor < nestedStart; ++cursor)
			{
				if (!tryAddSlotLane(records, recordStarts, cursor, renderElements, out error))
				{
					return false;
				}
			}
			if (!tryCollectGroupSet(nestedGroupSets[nestedIndex], depth + 1, renderElements, transformRanges, out error))
			{
				return false;
			}
			cursor = nestedStart + nestedRegionCounts[nestedIndex];
		}
		for (; cursor < recordRenderCount; ++cursor)
		{
			if (!tryAddSlotLane(records, recordStarts, cursor, renderElements, out error))
			{
				return false;
			}
		}
		return true;
	}
	private bool tryAddSlotLane(List<Transform> records, int[] recordStarts, int slot, List<FastRawImage> renderElements, out string error)
	{
		error = null;
		List<int> lane = acquireBuildLane();
		System.Type referenceType = null;
		for (int recordIndex = 0; recordIndex < records.Count; ++recordIndex)
		{
			int renderIndex = recordStarts[recordIndex] + slot;
			FastRawImage element = (uint)renderIndex < (uint)renderElements.Count ? renderElements[renderIndex] : null;
			if (element == null || element.getCanvas() != mOwnerCanvas)
			{
				error = "Record中存在空RenderSlot或元素不属于当前FastCanvas,Record=" + records[recordIndex].name + ",Slot=" + slot;
				return false;
			}
			Transform elementTransform = element.transform;
			Transform record = records[recordIndex];
			if (elementTransform != record && !elementTransform.IsChildOf(record))
			{
				error = "Record RenderRange包含非本Record元素,Record=" + record.name + ",Slot=" + slot;
				return false;
			}
			FastUIMaskMaterialMode mode = element.getMaskState().mMode;
			if (mode == FastUIMaskMaterialMode.Writer || mode == FastUIMaskMaterialMode.Pop)
			{
				error = "SOA Record内部包含Stencil Writer/Pop,SOA不能跨越Stencil Barrier,Record=" + record.name + ",Slot=" + slot;
				return false;
			}
			System.Type type = element.GetType();
			if (referenceType == null)
			{
				referenceType = type;
			}
			else if (referenceType != type)
			{
				error = "相同SOA Slot类型不一致,Slot=" + slot + ",Record=" + record.name +
					",期望=" + referenceType.Name + ",实际=" + type.Name;
				return false;
			}
			lane.Add(renderIndex);
		}
		return true;
	}
	private void collectImmediateNestedGroups(Transform root, List<FastSOARenderGroup> result)
	{
		if (root == null)
		{
			return;
		}
		if (root.TryGetComponent(out FastSOARenderGroup rootGroup) && isUsableGroup(rootGroup))
		{
			result.Add(rootGroup);
			return;
		}
		for (int i = 0; i < root.childCount; ++i)
		{
			collectImmediateNestedGroups(root.GetChild(i), result);
		}
	}
	private void sortGroupsByRenderStart(List<FastSOARenderGroup> groups, FastUITransformRangeSystem transformRanges)
	{
		for (int i = 1; i < groups.Count; ++i)
		{
			FastSOARenderGroup value = groups[i];
			int valueStart = getGroupRegionStart(value, transformRanges);
			int j = i - 1;
			while (j >= 0 && getGroupRegionStart(groups[j], transformRanges) > valueStart)
			{
				groups[j + 1] = groups[j];
				--j;
			}
			groups[j + 1] = value;
		}
	}
	private int getGroupRegionStart(FastSOARenderGroup group, FastUITransformRangeSystem transformRanges)
	{
		if (tryGetGroupRegion(group, transformRanges, out int start, out _, out _))
		{
			return start;
		}
		return int.MaxValue;
	}
	private bool tryGetGroupRegion(FastSOARenderGroup group, FastUITransformRangeSystem transformRanges,
		out int regionStart, out int regionCount, out string error)
	{
		regionStart = -1;
		regionCount = 0;
		error = null;
		if (group == null)
		{
			error = "FastSOARenderGroup为空";
			return false;
		}
		RectTransform root = group.getRectTransform();
		int recordCount = root.childCount;
		if (recordCount == 0)
		{
			return true;
		}
		int expectedStart = -1;
		for (int recordIndex = 0; recordIndex < recordCount; ++recordIndex)
		{
			Transform record = root.GetChild(recordIndex);
			if (!transformRanges.tryGetRange(record, out int recordStart, out int renderCount) || renderCount <= 0)
			{
				error = "SOA直接子Record没有RenderElement,Group=" + group.name + ",Record=" + record.name;
				return false;
			}
			if (recordIndex == 0)
			{
				regionStart = recordStart;
				expectedStart = recordStart;
			}
			if (recordStart != expectedStart)
			{
				error = "SOA Record RenderRange不连续,Group=" + group.name + ",Record=" + record.name;
				return false;
			}
			expectedStart += renderCount;
		}
		regionCount = expectedStart - regionStart;
		return true;
	}
	private void resetBuildScratch()
	{
		for (int i = 0; i < mBuildLaneCount; ++i)
		{
			mBuildLanes[i].Clear();
		}
		mBuildLaneCount = 0;
		mBuildRecordCount = 0;
		mBuildGroups.Clear();
		mBuildGroupDepths.Clear();
		mBuildGroupSet.Clear();
		mBuildRenderIndexSet.Clear();
	}
	private List<int> acquireBuildLane()
	{
		List<int> lane;
		if (mBuildLaneCount < mBuildLanes.Count)
		{
			lane = mBuildLanes[mBuildLaneCount];
			lane.Clear();
		}
		else
		{
			lane = new List<int>(16);
			mBuildLanes.Add(lane);
		}
		++mBuildLaneCount;
		return lane;
	}
	private void addBuildGroup(FastSOARenderGroup group, int depth)
	{
		if (group == null || !mBuildGroupSet.Add(group))
		{
			return;
		}
		mBuildGroups.Add(group);
		mBuildGroupDepths.Add(depth);
	}
	private bool validateBuildProjection(int regionStart, int regionEnd, out string error)
	{
		error = null;
		mBuildRenderIndexSet.Clear();
		int memberCount = 0;
		for (int laneIndex = 0; laneIndex < mBuildLaneCount; ++laneIndex)
		{
			List<int> lane = mBuildLanes[laneIndex];
			for (int i = 0; i < lane.Count; ++i)
			{
				int renderIndex = lane[i];
				if (renderIndex < regionStart || renderIndex >= regionEnd)
				{
					error = "Nested SOA投影成员超出顶层Group RenderRange,RenderIndex=" + renderIndex;
					return false;
				}
				if (!mBuildRenderIndexSet.Add(renderIndex))
				{
					error = "Nested SOA投影成员重复,RenderIndex=" + renderIndex;
					return false;
				}
				++memberCount;
			}
		}
		if (memberCount != regionEnd - regionStart)
		{
			error = "Nested SOA投影成员数量异常,期望=" + (regionEnd - regionStart) + ",实际=" + memberCount;
			return false;
		}
		return true;
	}
	private void commitBuildProjection(List<FastRawImage> renderElements, Material defaultMaterial, int writeStart)
	{
		int writeIndex = writeStart;
		var drawOrder = mDrawOrder.getValueColumn();
		var renderToLane = mRenderToLaneIndex.getValueColumn();
		for (int buildLaneIndex = 0; buildLaneIndex < mBuildLaneCount; ++buildLaneIndex)
		{
			List<int> lane = mBuildLanes[buildLaneIndex];
			int laneIndex = mLaneDrawStarts.Count;
			int laneDrawStart = writeIndex;
			mLaneMaterials.Clear();
			mLaneTextures.Clear();
			for (int i = 0; i < lane.Count; ++i)
			{
				FastRawImage element = renderElements[lane[i]];
				Material material = element.getRenderMaterial(defaultMaterial);
				Texture texture = element.getRenderTexture();
				if (!containsBatchKey(material, texture))
				{
					mLaneMaterials.Add(material);
					mLaneTextures.Add(texture);
				}
			}
			for (int keyIndex = 0; keyIndex < mLaneMaterials.Count; ++keyIndex)
			{
				Material material = mLaneMaterials[keyIndex];
				Texture texture = mLaneTextures[keyIndex];
				for (int i = 0; i < lane.Count; ++i)
				{
					int renderIndex = lane[i];
					FastRawImage element = renderElements[renderIndex];
					if (element.getRenderMaterial(defaultMaterial) == material && element.getRenderTexture() == texture)
					{
						drawOrder[writeIndex++] = renderIndex;
					}
				}
			}
			mLaneDrawStarts.Add(laneDrawStart);
			mLaneCounts.Add(lane.Count);
			mLaneBatchKeyCounts.Add(mLaneMaterials.Count);
			mLaneDirtyFlags.Add(false);
			for (int i = 0; i < lane.Count; ++i)
			{
				renderToLane[lane[i]] = laneIndex;
			}
			mBatchKeyGroupCount += mLaneMaterials.Count;
			++mLaneCount;
		}
	}
	private void commitBuildGroups()
	{
		for (int i = 0; i < mBuildGroups.Count; ++i)
		{
			FastSOARenderGroup group = mBuildGroups[i];
			int depth = mBuildGroupDepths[i];
			group.setBuildResult(true, null);
			if (!mConsumedGroups.Add(group))
			{
				continue;
			}
			++mConvertedGroupCount;
			if (depth > 0)
			{
				++mNestedGroupCount;
			}
			if (depth > mMaxNestedDepth)
			{
				mMaxNestedDepth = depth;
			}
		}
	}
	private void markGroupTreeInvalid(FastSOARenderGroup root, string error)
	{
		int invalidCount = 0;
		foreach (FastSOARenderGroup group in mGroups)
		{
			if (!isUsableGroup(group) || !isSameOrChildGroup(group, root))
			{
				continue;
			}
			group.setBuildResult(false, group == root ? error : "父SOA Group构建失败:" + error);
			++invalidCount;
		}
		mInvalidGroupCount += Mathf.Max(invalidCount, 1);
	}
	private bool isSameOrChildGroup(FastSOARenderGroup group, FastSOARenderGroup root)
	{
		if (group == root)
		{
			return true;
		}
		return group != null && root != null && group.transform.IsChildOf(root.transform);
	}
	private bool reorderLane(List<FastRawImage> renderElements, Material defaultMaterial, int laneIndex, ref FastUIFrameStats stats)
	{
		int drawStart = mLaneDrawStarts[laneIndex];
		int count = mLaneCounts[laneIndex];
		if (count <= 1)
		{
			return false;
		}
		mLaneMembers.Clear();
		mLaneMembers.EnsureCount(count);
		var laneMembers = mLaneMembers.getValueColumn();
		var drawOrder = mDrawOrder.getValueColumn();
		for (int i = 0; i < count; ++i)
		{
			laneMembers[i] = drawOrder[drawStart + i];
		}
		mLaneMaterials.Clear();
		mLaneTextures.Clear();
		for (int i = 0; i < count; ++i)
		{
			FastRawImage element = renderElements[laneMembers[i]];
			Material material = element.getRenderMaterial(defaultMaterial);
			Texture texture = element.getRenderTexture();
			if (!containsBatchKey(material, texture))
			{
				mLaneMaterials.Add(material);
				mLaneTextures.Add(texture);
			}
		}
		bool changed = false;
		int writeIndex = drawStart;
		for (int keyIndex = 0; keyIndex < mLaneMaterials.Count; ++keyIndex)
		{
			Material material = mLaneMaterials[keyIndex];
			Texture texture = mLaneTextures[keyIndex];
			for (int i = 0; i < count; ++i)
			{
				int renderIndex = laneMembers[i];
				FastRawImage element = renderElements[renderIndex];
				if (element.getRenderMaterial(defaultMaterial) != material || element.getRenderTexture() != texture)
				{
					continue;
				}
				if (drawOrder[writeIndex] != renderIndex)
				{
					changed = true;
				}
				drawOrder[writeIndex++] = renderIndex;
			}
		}
		var laneBatchKeyCounts = mLaneBatchKeyCounts.getValueColumn();
		int oldKeyCount = laneBatchKeyCounts[laneIndex];
		int newKeyCount = mLaneMaterials.Count;
		laneBatchKeyCounts[laneIndex] = newKeyCount;
		mBatchKeyGroupCount += newKeyCount - oldKeyCount;
		stats.mSOALaneScannedElementCount += count;
		return changed;
	}
	private bool containsBatchKey(Material material, Texture texture)
	{
		for (int i = 0; i < mLaneMaterials.Count; ++i)
		{
			if (mLaneMaterials[i] == material && mLaneTextures[i] == texture)
			{
				return true;
			}
		}
		return false;
	}
	private void prepareIdentityOrder(int count)
	{
		mDrawOrder.Clear();
		mDrawOrder.EnsureCount(count);
		var order = mDrawOrder.getValueColumn();
		for (int i = 0; i < count; ++i)
		{
			order[i] = i;
		}
	}
	private void prepareRenderToLaneIndex(int count)
	{
		mRenderToLaneIndex.Clear();
		mRenderToLaneIndex.EnsureCount(count);
		var laneIndexColumn = mRenderToLaneIndex.getValueColumn();
		for (int i = 0; i < count; ++i)
		{
			laneIndexColumn[i] = -1;
		}
	}
	private void refreshDrawOrderReordered(int renderCount)
	{
		mDrawOrderReordered = false;
		var order = mDrawOrder.getValueColumn();
		for (int i = 0; i < renderCount; ++i)
		{
			if (order[i] != i)
			{
				mDrawOrderReordered = true;
				return;
			}
		}
	}
	private void writeStats(ref FastUIFrameStats stats)
	{
		stats.mSOAGroupCount = mGroups.Count;
		stats.mSOAConvertedGroupCount = mConvertedGroupCount;
		stats.mSOAInvalidGroupCount = mInvalidGroupCount;
		stats.mSOARecordCount = mRecordCount;
		stats.mSOALaneCount = mLaneCount;
		stats.mSOAProjectedElementCount = mProjectedElementCount;
		stats.mSOABatchKeyGroupCount = mBatchKeyGroupCount;
		stats.mSOADrawOrderReordered = mDrawOrderReordered;
	}
}
