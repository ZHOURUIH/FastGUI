using EasyECS;
using System.Collections.Generic;
using UnityEngine;

// FastRectMask2D层级成员系统。
// V149在Stencil正确性路径之上增加Clip-aware Batch Window：缓存Canvas空间Geometry/Clip AABB，
// 只标记完全位于有效RectMask交集之外的元素；Batch只裁掉连续外部前后缀，不修改Index Buffer。
public sealed class FastUIClipSystem
{
	private const int DEPTH_MASK = 0xFF;
	private const int CLIP_DEPTH_SHIFT = 8;
	private const int NODE_FLAG_CLIP = 1;
	private const int NODE_FLAG_MASK = 2;
	private const int CULL_FLAG_HAS_CLIP = 1 << 0;
	private const int CULL_FLAG_BOUNDS_VALID = 1 << 1;
	private const int CULL_FLAG_OUTSIDE = 1 << 2;
	private readonly List<FastRectMask2D> mClipRects = new();
	private readonly List<FastRectMask2D> mHierarchyResumeCache = new();
	private readonly Int_ECSList mNodePackedDepths = new(256);
	private readonly Int_ECSList mNodeFlags = new(256);
	private readonly FastUISpatialBoundsData_ECSList mNodeClipBounds = new(256);
	private readonly Bool_ECSList mNodeHasClipBounds = new(256);
	private readonly FastUISpatialBoundsData_ECSList mElementBounds = new(256);
	private readonly FastUISpatialBoundsData_ECSList mElementClipBounds = new(256);
	private readonly Int_ECSList mElementCullFlags = new(256);
	private readonly FastUITransformPositionBatchData_ECSList mPendingTranslations = new(64);
	private readonly FastUIRangeData_ECSList mPendingGeometryRanges = new(64);
	private FastRectMask2D[] mNodeClipRefs = System.Array.Empty<FastRectMask2D>();
	private bool mStructureDirty = true;
	private bool mClipBoundsDirty = true;
	private bool mCullAllDirty = true;
	private int mClippedElementCount;
	private int mLastHierarchyNodeCount;
	private int mClipCullOutsideCount;
	public int getClipRootCount() { return mClipRects.Count; }
	public int getClippedElementCount() { return mClippedElementCount; }
	public int getLastHierarchyNodeCount() { return mLastHierarchyNodeCount; }
	public int getClipCullOutsideCount() { return mClipCullOutsideCount; }
	public bool isStructureDirty() { return mStructureDirty; }
	public void register(FastRectMask2D clip)
	{
		if (clip == null || mClipRects.Contains(clip))
		{
			return;
		}
		mClipRects.Add(clip);
		mStructureDirty = true;
		mClipBoundsDirty = true;
		mCullAllDirty = true;
	}
	public void unregister(FastRectMask2D clip)
	{
		if (clip != null && mClipRects.Remove(clip))
		{
			mStructureDirty = true;
			mClipBoundsDirty = true;
			mCullAllDirty = true;
		}
	}
	public void markStructureDirty()
	{
		if (mClipRects.Count == 0 && mClippedElementCount == 0)
		{
			mStructureDirty = false;
			return;
		}
		mStructureDirty = true;
		mCullAllDirty = true;
	}
	public void markClipBoundsDirty()
	{
		mClipBoundsDirty = true;
		mCullAllDirty = true;
	}
	public void markCullAllDirty()
	{
		mCullAllDirty = true;
	}
	public void markGeometryDirty(int renderIndex)
	{
		if (renderIndex < 0 || mCullAllDirty)
		{
			return;
		}
		FastUIRangeUtility.addRange(mPendingGeometryRanges, renderIndex, 1, mElementCullFlags.Count);
	}
	public void markGeometryRangeDirty(int renderStart, int renderCount)
	{
		if (renderCount <= 0 || mCullAllDirty)
		{
			return;
		}
		FastUIRangeUtility.addRange(mPendingGeometryRanges, renderStart, renderCount, mElementCullFlags.Count);
	}
	public void markTranslatedRange(int renderStart, int renderCount, Vector3 canvasDelta)
	{
		if (renderCount <= 0 || canvasDelta == Vector3.zero || mCullAllDirty || mElementCullFlags.Count == 0)
		{
			return;
		}
		int start = Mathf.Clamp(renderStart, 0, mElementCullFlags.Count);
		int end = Mathf.Clamp(renderStart + renderCount, start, mElementCullFlags.Count);
		if (end <= start)
		{
			return;
		}
		int count = mPendingTranslations.Count;
		if (count > 0)
		{
			int last = count - 1;
			var startColumn = mPendingTranslations.getRenderStartColumn();
			var countColumn = mPendingTranslations.getRenderCountColumn();
			var deltaColumn = mPendingTranslations.getCanvasDeltaColumn();
			if (startColumn[last] + countColumn[last] == start && deltaColumn[last] == canvasDelta)
			{
				countColumn[last] += end - start;
				return;
			}
		}
		mPendingTranslations.Add(new FastUITransformPositionBatchData(start, end - start, canvasDelta));
	}
	// 直接复用TransformRangeSystem已经构建好的DFS Node/ParentIndex。
	// FastRectMask2D由注册表定位节点；FastMask必须与FastUIRenderElement同节点，因此直接从Graphic的AttachedMask标记。
	public int refreshStructure(List<FastUIRenderElement> renderElements, FastCanvas owner,
		FastUITransformRangeSystem transformRanges, bool fullDrawStructurePending)
	{
		if (!mStructureDirty || renderElements == null || owner == null || transformRanges == null)
		{
			return 0;
		}
		removeInvalidClips(owner);
		int nodeCount = transformRanges.getCount();
		mLastHierarchyNodeCount = nodeCount;
		mNodePackedDepths.Clear();
		mNodeFlags.Clear();
		mNodePackedDepths.EnsureCount(nodeCount, 0);
		mNodeFlags.EnsureCount(nodeCount, 0);
		mNodeClipBounds.Clear();
		mNodeHasClipBounds.Clear();
		mNodeClipBounds.EnsureCount(nodeCount);
		mNodeHasClipBounds.EnsureCount(nodeCount, false);
		if (mNodeClipRefs.Length < nodeCount)
		{
			mNodeClipRefs = new FastRectMask2D[Mathf.NextPowerOfTwo(Mathf.Max(nodeCount, 1))];
		}
		else
		{
			System.Array.Clear(mNodeClipRefs, 0, nodeCount);
		}
		var nodeFlags = mNodeFlags.getValueColumn();
		for (int i = 0; i < mClipRects.Count; ++i)
		{
			FastRectMask2D clip = mClipRects[i];
			if (clip != null && clip.isClipBasicActiveForCanvas(owner) && transformRanges.tryGetNodeIndex(clip.getRectTransform(), out int nodeIndex))
			{
				nodeFlags[nodeIndex] |= NODE_FLAG_CLIP;
				mNodeClipRefs[nodeIndex] = clip;
			}
		}
		Int_ECSList elementNodeIndicesList = transformRanges.getElementNodeIndices();
		var elementNodeIndices = elementNodeIndicesList.getValueColumn();
		int renderElementCount = renderElements.Count;
		for (int i = 0; i < renderElementCount; ++i)
		{
			FastUIRenderElement element = renderElements[i];
			if (element == null || element.getCanvas() != owner || (uint)i >= (uint)elementNodeIndicesList.Count)
			{
				continue;
			}
			FastMask mask = element.getAttachedMask();
			int nodeIndex = elementNodeIndices[i];
			if (nodeIndex >= 0 && mask != null && mask.isMaskBasicActiveForCanvas(owner))
			{
				nodeFlags[nodeIndex] |= NODE_FLAG_MASK;
			}
		}
		FastUITransformNode_ECSList nodes = transformRanges.getNodes();
		var parentIndices = nodes.getParentIndexColumn();
		var packedDepths = mNodePackedDepths.getValueColumn();
		for (int nodeIndex = 0; nodeIndex < nodeCount; ++nodeIndex)
		{
			int parentIndex = parentIndices[nodeIndex];
			int parentPackedDepth = parentIndex >= 0 ? packedDepths[parentIndex] : 0;
			int maskDepth = getMaskDepth(parentPackedDepth);
			int clipDepth = getClipDepth(parentPackedDepth);
			int flags = nodeFlags[nodeIndex];
			if ((flags & NODE_FLAG_CLIP) != 0 && maskDepth < FastMaskUtility.MAX_MASK_DEPTH)
			{
				++maskDepth;
				++clipDepth;
			}
			if ((flags & NODE_FLAG_MASK) != 0 && maskDepth < FastMaskUtility.MAX_MASK_DEPTH)
			{
				++maskDepth;
			}
			packedDepths[nodeIndex] = packDepth(maskDepth, clipDepth);
		}
		rebuildNodeClipBounds(owner, transformRanges);
		mElementBounds.Clear();
		mElementClipBounds.Clear();
		mElementCullFlags.Clear();
		mElementBounds.EnsureCount(renderElementCount);
		mElementClipBounds.EnsureCount(renderElementCount);
		mElementCullFlags.EnsureCount(renderElementCount, 0);
		int scanCount = 0;
		mClippedElementCount = 0;
		mClipCullOutsideCount = 0;
		var elementFlags = mElementCullFlags.getValueColumn();
		var nodeHasClip = mNodeHasClipBounds.getValueColumn();
		var nodeClipMinX = mNodeClipBounds.getMinXColumn();
		var nodeClipMinY = mNodeClipBounds.getMinYColumn();
		var nodeClipMaxX = mNodeClipBounds.getMaxXColumn();
		var nodeClipMaxY = mNodeClipBounds.getMaxYColumn();
		var elementClipMinX = mElementClipBounds.getMinXColumn();
		var elementClipMinY = mElementClipBounds.getMinYColumn();
		var elementClipMaxX = mElementClipBounds.getMaxXColumn();
		var elementClipMaxY = mElementClipBounds.getMaxYColumn();
		for (int i = 0; i < renderElementCount; ++i)
		{
			FastUIRenderElement element = renderElements[i];
			if (element == null || element.getCanvas() != owner || (uint)i >= (uint)elementNodeIndicesList.Count)
			{
				continue;
			}
			int nodeIndex = elementNodeIndices[i];
			if ((uint)nodeIndex >= (uint)nodeCount)
			{
				continue;
			}
			++scanCount;
			int parentIndex = parentIndices[nodeIndex];
			int selfDepth = packedDepths[nodeIndex];
			int parentDepth = parentIndex >= 0 ? packedDepths[parentIndex] : 0;
			int selfClipDepth = getClipDepth(selfDepth);
			int parentClipDepth = getClipDepth(parentDepth);
			bool isClipStencil = element is FastClipStencilGraphic;
			bool hasClip = !isClipStencil && selfClipDepth > 0;
			element.setHasActiveClip(hasClip);
			if (hasClip)
			{
				++mClippedElementCount;
			}
			if (!isClipStencil && !(element is FastMaskPopGraphic))
			{
				refreshElementMaskState(element, selfDepth, parentDepth, selfClipDepth > parentClipDepth, fullDrawStructurePending);
			}
			int cullFlags = element.isClipCullOutside() ? CULL_FLAG_OUTSIDE : 0;
			if (hasClip && nodeHasClip[nodeIndex])
			{
				cullFlags |= CULL_FLAG_HAS_CLIP;
				elementClipMinX[i] = nodeClipMinX[nodeIndex];
				elementClipMinY[i] = nodeClipMinY[nodeIndex];
				elementClipMaxX[i] = nodeClipMaxX[nodeIndex];
				elementClipMaxY[i] = nodeClipMaxY[nodeIndex];
			}
			elementFlags[i] = cullFlags;
			if ((cullFlags & CULL_FLAG_OUTSIDE) != 0)
			{
				++mClipCullOutsideCount;
			}
		}
		mPendingTranslations.Clear();
		mPendingGeometryRanges.Clear();
		mClipBoundsDirty = false;
		mCullAllDirty = true;
		mStructureDirty = false;
		return scanCount;
	}
	public bool refreshCull(List<FastUIRenderElement> renderElements, FastCanvas owner, FastUITransformRangeSystem transformRanges,
		bool compactMode, bool fullDrawStructurePending)
	{
		if (!compactMode || renderElements == null || owner == null || transformRanges == null)
		{
			return false;
		}
		if (mStructureDirty)
		{
			return false;
		}
		if (mClipBoundsDirty)
		{
			rebuildNodeClipBounds(owner, transformRanges);
			refreshElementClipBounds(renderElements, owner, transformRanges);
			mClipBoundsDirty = false;
			mCullAllDirty = true;
		}
		bool changed = false;
		if (mCullAllDirty)
		{
			mPendingTranslations.Clear();
			mPendingGeometryRanges.Clear();
			int count = Mathf.Min(renderElements.Count, mElementCullFlags.Count);
			for (int i = 0; i < count; ++i)
			{
				changed |= refreshElementBoundsAndCull(i, renderElements[i], owner, fullDrawStructurePending);
			}
			mCullAllDirty = false;
			return changed;
		}
		changed |= applyPendingTranslations(renderElements, owner, fullDrawStructurePending);
		if (mPendingGeometryRanges.Count > 1)
		{
			FastUIRangeUtility.merge(mPendingGeometryRanges);
		}
		var rangeStarts = mPendingGeometryRanges.getStartColumn();
		var rangeEnds = mPendingGeometryRanges.getEndColumn();
		for (int rangeIndex = 0; rangeIndex < mPendingGeometryRanges.Count; ++rangeIndex)
		{
			int start = Mathf.Clamp(rangeStarts[rangeIndex], 0, renderElements.Count);
			int end = Mathf.Clamp(rangeEnds[rangeIndex], start, renderElements.Count);
			for (int i = start; i < end; ++i)
			{
				changed |= refreshElementBoundsAndCull(i, renderElements[i], owner, fullDrawStructurePending);
			}
		}
		mPendingGeometryRanges.Clear();
		return changed;
	}
	// 整个Canvas恢复时通常Clip结构没有任何变化。
	// 只检查Clip Root本身；只有Active/Canvas/Stencil Depth真的变化才把Structure标脏。
	public int syncHierarchyResume(FastCanvas owner, out int dirtyCount)
	{
		dirtyCount = 0;
		if (owner == null || mClipRects.Count == 0)
		{
			return 0;
		}
		mHierarchyResumeCache.Clear();
		for (int i = 0; i < mClipRects.Count; ++i)
		{
			FastRectMask2D clip = mClipRects[i];
			if (clip != null)
			{
				mHierarchyResumeCache.Add(clip);
			}
		}
		int count = mHierarchyResumeCache.Count;
		for (int i = 0; i < count; ++i)
		{
			FastRectMask2D clip = mHierarchyResumeCache[i];
			if (clip != null && clip.syncAfterCanvasHierarchyResume(owner))
			{
				++dirtyCount;
			}
		}
		if (dirtyCount > 0)
		{
			mStructureDirty = true;
			mCullAllDirty = true;
		}
		return count;
	}
	public bool hasActiveClipInHierarchy(Transform target, FastCanvas owner)
	{
		Transform current = target;
		while (current != null)
		{
			if (current.TryGetComponent(out FastRectMask2D clip) && clip.isClipActiveForCanvas(owner))
			{
				return true;
			}
			if (current == owner.transform)
			{
				break;
			}
			current = current.parent;
		}
		return false;
	}
	public void clear()
	{
		mClipRects.Clear();
		mHierarchyResumeCache.Clear();
		mNodePackedDepths.Clear();
		mNodeFlags.Clear();
		mNodeClipBounds.Clear();
		mNodeHasClipBounds.Clear();
		mElementBounds.Clear();
		mElementClipBounds.Clear();
		mElementCullFlags.Clear();
		mPendingTranslations.Clear();
		mPendingGeometryRanges.Clear();
		mClippedElementCount = 0;
		mClipCullOutsideCount = 0;
		mLastHierarchyNodeCount = 0;
		mStructureDirty = true;
		mClipBoundsDirty = true;
		mCullAllDirty = true;
	}
	public void dispose()
	{
		mClipRects.Clear();
		mHierarchyResumeCache.Clear();
		mNodePackedDepths.Dispose();
		mNodeFlags.Dispose();
		mNodeClipBounds.Dispose();
		mNodeHasClipBounds.Dispose();
		mElementBounds.Dispose();
		mElementClipBounds.Dispose();
		mElementCullFlags.Dispose();
		mPendingTranslations.Dispose();
		mPendingGeometryRanges.Dispose();
		mNodeClipRefs = System.Array.Empty<FastRectMask2D>();
		mClippedElementCount = 0;
		mClipCullOutsideCount = 0;
		mLastHierarchyNodeCount = 0;
		mStructureDirty = true;
		mClipBoundsDirty = true;
		mCullAllDirty = true;
	}
	private bool applyPendingTranslations(List<FastUIRenderElement> renderElements, FastCanvas owner, bool fullDrawStructurePending)
	{
		bool changed = false;
		var translationStarts = mPendingTranslations.getRenderStartColumn();
		var translationCounts = mPendingTranslations.getRenderCountColumn();
		var translationDeltas = mPendingTranslations.getCanvasDeltaColumn();
		var flags = mElementCullFlags.getValueColumn();
		var minX = mElementBounds.getMinXColumn();
		var minY = mElementBounds.getMinYColumn();
		var maxX = mElementBounds.getMaxXColumn();
		var maxY = mElementBounds.getMaxYColumn();
		var clipMinX = mElementClipBounds.getMinXColumn();
		var clipMinY = mElementClipBounds.getMinYColumn();
		var clipMaxX = mElementClipBounds.getMaxXColumn();
		var clipMaxY = mElementClipBounds.getMaxYColumn();
		for (int rangeIndex = 0; rangeIndex < mPendingTranslations.Count; ++rangeIndex)
		{
			int start = Mathf.Clamp(translationStarts[rangeIndex], 0, mElementCullFlags.Count);
			int end = Mathf.Clamp(start + translationCounts[rangeIndex], start, mElementCullFlags.Count);
			Vector3 delta = translationDeltas[rangeIndex];
			for (int i = start; i < end; ++i)
			{
				int state = flags[i];
				if ((state & CULL_FLAG_HAS_CLIP) == 0)
				{
					continue;
				}
				if ((state & CULL_FLAG_BOUNDS_VALID) == 0)
				{
					FastUIRangeUtility.addRange(mPendingGeometryRanges, i, 1, mElementCullFlags.Count);
					continue;
				}
				minX[i] += delta.x;
				maxX[i] += delta.x;
				minY[i] += delta.y;
				maxY[i] += delta.y;
				bool outside = isOutside(minX[i], minY[i], maxX[i], maxY[i], clipMinX[i], clipMinY[i], clipMaxX[i], clipMaxY[i]);
				bool oldOutside = (state & CULL_FLAG_OUTSIDE) != 0;
				if (outside == oldOutside)
				{
					continue;
				}
				flags[i] = outside ? state | CULL_FLAG_OUTSIDE : state & ~CULL_FLAG_OUTSIDE;
				mClipCullOutsideCount += outside ? 1 : -1;
				FastUIRenderElement element = i < renderElements.Count ? renderElements[i] : null;
				if (element != null && element.getCanvas() == owner)
				{
					element.setClipCullOutside(outside);
					if (!fullDrawStructurePending)
					{
						owner.patchClipCullState(i, outside);
					}
					changed = true;
				}
			}
		}
		mPendingTranslations.Clear();
		return changed;
	}
	private bool refreshElementBoundsAndCull(int renderIndex, FastUIRenderElement renderElement, FastCanvas owner, bool fullDrawStructurePending)
	{
		if ((uint)renderIndex >= (uint)mElementCullFlags.Count)
		{
			return false;
		}
		FastUIRenderElement element = renderElement;
		if (element == null || element.getCanvas() != owner)
		{
			return false;
		}
		var flagsColumn = mElementCullFlags.getValueColumn();
		int state = flagsColumn[renderIndex];
		bool hasClip = (state & CULL_FLAG_HAS_CLIP) != 0;
		bool outside = false;
		if (hasClip && owner.tryGetClipCullGeometryBounds(element, out FastUISpatialBoundsData bounds))
		{
			var minX = mElementBounds.getMinXColumn();
			var minY = mElementBounds.getMinYColumn();
			var maxX = mElementBounds.getMaxXColumn();
			var maxY = mElementBounds.getMaxYColumn();
			minX[renderIndex] = bounds.mMinX;
			minY[renderIndex] = bounds.mMinY;
			maxX[renderIndex] = bounds.mMaxX;
			maxY[renderIndex] = bounds.mMaxY;
			state |= CULL_FLAG_BOUNDS_VALID;
			var clipMinX = mElementClipBounds.getMinXColumn();
			var clipMinY = mElementClipBounds.getMinYColumn();
			var clipMaxX = mElementClipBounds.getMaxXColumn();
			var clipMaxY = mElementClipBounds.getMaxYColumn();
			outside = isOutside(bounds.mMinX, bounds.mMinY, bounds.mMaxX, bounds.mMaxY,
				clipMinX[renderIndex], clipMinY[renderIndex], clipMaxX[renderIndex], clipMaxY[renderIndex]);
		}
		else
		{
			state &= ~CULL_FLAG_BOUNDS_VALID;
		}
		bool oldOutside = (state & CULL_FLAG_OUTSIDE) != 0;
		if (outside)
		{
			state |= CULL_FLAG_OUTSIDE;
		}
		else
		{
			state &= ~CULL_FLAG_OUTSIDE;
		}
		flagsColumn[renderIndex] = state;
		if (oldOutside == outside && element.isClipCullOutside() == outside)
		{
			return false;
		}
		if (oldOutside != outside)
		{
			mClipCullOutsideCount += outside ? 1 : -1;
		}
		element.setClipCullOutside(outside);
		if (!fullDrawStructurePending)
		{
			owner.patchClipCullState(renderIndex, outside);
		}
		return true;
	}
	private void refreshElementClipBounds(List<FastUIRenderElement> renderElements, FastCanvas owner, FastUITransformRangeSystem transformRanges)
	{
		Int_ECSList elementNodeIndicesList = transformRanges.getElementNodeIndices();
		var elementNodeIndices = elementNodeIndicesList.getValueColumn();
		var nodeHasClip = mNodeHasClipBounds.getValueColumn();
		var nodeMinX = mNodeClipBounds.getMinXColumn();
		var nodeMinY = mNodeClipBounds.getMinYColumn();
		var nodeMaxX = mNodeClipBounds.getMaxXColumn();
		var nodeMaxY = mNodeClipBounds.getMaxYColumn();
		var elementMinX = mElementClipBounds.getMinXColumn();
		var elementMinY = mElementClipBounds.getMinYColumn();
		var elementMaxX = mElementClipBounds.getMaxXColumn();
		var elementMaxY = mElementClipBounds.getMaxYColumn();
		var flags = mElementCullFlags.getValueColumn();
		int count = Mathf.Min(renderElements.Count, mElementCullFlags.Count);
		for (int i = 0; i < count; ++i)
		{
			FastUIRenderElement element = renderElements[i];
			int nodeIndex = (uint)i < (uint)elementNodeIndicesList.Count ? elementNodeIndices[i] : -1;
			bool hasClip = element != null && element.getCanvas() == owner && element.hasActiveClip() &&
				(uint)nodeIndex < (uint)mNodeHasClipBounds.Count && nodeHasClip[nodeIndex];
			int state = flags[i] & ~(CULL_FLAG_HAS_CLIP | CULL_FLAG_BOUNDS_VALID);
			if (hasClip)
			{
				state |= CULL_FLAG_HAS_CLIP;
				elementMinX[i] = nodeMinX[nodeIndex];
				elementMinY[i] = nodeMinY[nodeIndex];
				elementMaxX[i] = nodeMaxX[nodeIndex];
				elementMaxY[i] = nodeMaxY[nodeIndex];
			}
			flags[i] = state;
		}
	}
	private void rebuildNodeClipBounds(FastCanvas owner, FastUITransformRangeSystem transformRanges)
	{
		int nodeCount = transformRanges != null ? transformRanges.getCount() : 0;
		if (nodeCount <= 0)
		{
			return;
		}
		mNodeClipBounds.EnsureCount(nodeCount);
		mNodeHasClipBounds.EnsureCount(nodeCount, false);
		FastUITransformNode_ECSList nodes = transformRanges.getNodes();
		var parentIndices = nodes.getParentIndexColumn();
		var nodeFlags = mNodeFlags.getValueColumn();
		var packedDepths = mNodePackedDepths.getValueColumn();
		var hasBounds = mNodeHasClipBounds.getValueColumn();
		var minX = mNodeClipBounds.getMinXColumn();
		var minY = mNodeClipBounds.getMinYColumn();
		var maxX = mNodeClipBounds.getMaxXColumn();
		var maxY = mNodeClipBounds.getMaxYColumn();
		for (int nodeIndex = 0; nodeIndex < nodeCount; ++nodeIndex)
		{
			int parentIndex = parentIndices[nodeIndex];
			bool parentHas = parentIndex >= 0 && hasBounds[parentIndex];
			float currentMinX = parentHas ? minX[parentIndex] : 0.0f;
			float currentMinY = parentHas ? minY[parentIndex] : 0.0f;
			float currentMaxX = parentHas ? maxX[parentIndex] : 0.0f;
			float currentMaxY = parentHas ? maxY[parentIndex] : 0.0f;
			bool currentHas = parentHas;
			int parentPacked = parentIndex >= 0 ? packedDepths[parentIndex] : 0;
			bool selfClipActive = (nodeFlags[nodeIndex] & NODE_FLAG_CLIP) != 0 && getMaskDepth(parentPacked) < FastMaskUtility.MAX_MASK_DEPTH;
			FastRectMask2D clip = nodeIndex < mNodeClipRefs.Length ? mNodeClipRefs[nodeIndex] : null;
			if (selfClipActive && clip != null && tryGetClipCanvasBounds(clip, owner, out FastUISpatialBoundsData selfBounds))
			{
				if (currentHas)
				{
					currentMinX = Mathf.Max(currentMinX, selfBounds.mMinX);
					currentMinY = Mathf.Max(currentMinY, selfBounds.mMinY);
					currentMaxX = Mathf.Min(currentMaxX, selfBounds.mMaxX);
					currentMaxY = Mathf.Min(currentMaxY, selfBounds.mMaxY);
				}
				else
				{
					currentMinX = selfBounds.mMinX;
					currentMinY = selfBounds.mMinY;
					currentMaxX = selfBounds.mMaxX;
					currentMaxY = selfBounds.mMaxY;
					currentHas = true;
				}
			}
			hasBounds[nodeIndex] = currentHas;
			if (currentHas)
			{
				minX[nodeIndex] = currentMinX;
				minY[nodeIndex] = currentMinY;
				maxX[nodeIndex] = currentMaxX;
				maxY[nodeIndex] = currentMaxY;
			}
		}
	}
	private bool tryGetClipCanvasBounds(FastRectMask2D clip, FastCanvas owner, out FastUISpatialBoundsData bounds)
	{
		bounds = default;
		if (clip == null || owner == null || !clip.isClipActiveForCanvas(owner))
		{
			return false;
		}
		RectTransform rectTransform = clip.getRectTransform();
		Rect rect = clip.getClipRect();
		Matrix4x4 localToCanvas = owner.transform.worldToLocalMatrix * rectTransform.localToWorldMatrix;
		Vector3 p0 = localToCanvas.MultiplyPoint3x4(new Vector3(rect.xMin, rect.yMin, 0.0f));
		Vector3 p1 = localToCanvas.MultiplyPoint3x4(new Vector3(rect.xMin, rect.yMax, 0.0f));
		Vector3 p2 = localToCanvas.MultiplyPoint3x4(new Vector3(rect.xMax, rect.yMax, 0.0f));
		Vector3 p3 = localToCanvas.MultiplyPoint3x4(new Vector3(rect.xMax, rect.yMin, 0.0f));
		float minX = Mathf.Min(Mathf.Min(p0.x, p1.x), Mathf.Min(p2.x, p3.x));
		float minY = Mathf.Min(Mathf.Min(p0.y, p1.y), Mathf.Min(p2.y, p3.y));
		float maxX = Mathf.Max(Mathf.Max(p0.x, p1.x), Mathf.Max(p2.x, p3.x));
		float maxY = Mathf.Max(Mathf.Max(p0.y, p1.y), Mathf.Max(p2.y, p3.y));
		bounds = new FastUISpatialBoundsData(minX, minY, maxX, maxY, 0.0f);
		return true;
	}
	private bool isOutside(float minX, float minY, float maxX, float maxY, float clipMinX, float clipMinY, float clipMaxX, float clipMaxY)
	{
		return maxX <= clipMinX || minX >= clipMaxX || maxY <= clipMinY || minY >= clipMaxY;
	}
	private void refreshElementMaskState(FastUIRenderElement element, int selfPackedDepth, int parentPackedDepth, bool selfClipActive, bool suppressBatchNotify)
	{
		int parentDepth = getMaskDepth(parentPackedDepth);
		int readerDepth = parentDepth + (selfClipActive ? 1 : 0);
		int selfDepth = getMaskDepth(selfPackedDepth);
		FastMask attachedMask = element.getAttachedMask();
		bool selfMaskActive = attachedMask != null && attachedMask.getGraphic() == element && selfDepth > readerDepth;
		if (selfMaskActive)
		{
			element.setMaskState(FastUIMaskState.writer(readerDepth, attachedMask.getShowMaskGraphic()), suppressBatchNotify);
			return;
		}
		element.setMaskState(readerDepth > 0 ? FastUIMaskState.reader(Mathf.Min(readerDepth, FastMaskUtility.MAX_MASK_DEPTH)) : default, suppressBatchNotify);
	}
	private int packDepth(int maskDepth, int clipDepth) { return (maskDepth & DEPTH_MASK) | ((clipDepth & DEPTH_MASK) << CLIP_DEPTH_SHIFT); }
	private int getMaskDepth(int packedDepth) { return packedDepth & DEPTH_MASK; }
	private int getClipDepth(int packedDepth) { return (packedDepth >> CLIP_DEPTH_SHIFT) & DEPTH_MASK; }
	private void removeInvalidClips(FastCanvas owner)
	{
		for (int i = mClipRects.Count - 1; i >= 0; --i)
		{
			FastRectMask2D clip = mClipRects[i];
			if (clip == null || clip.getCanvas() != owner || !clip.isActiveAndEnabled)
			{
				mClipRects.RemoveAt(i);
			}
		}
	}
}
