using EasyECS;
using System.Collections.Generic;
using UnityEngine;

// FastRectMask2D层级成员系统。
// Stencil版本只维护Clip Root和成员关系统计；裁剪不再进入Geometry Builder，也不改变后代顶点/UV/Index。
public sealed class FastUIClipSystem
{
	private const int DEPTH_MASK = 0xFF;
	private const int CLIP_DEPTH_SHIFT = 8;
	private const int NODE_FLAG_CLIP = 1;
	private const int NODE_FLAG_MASK = 2;
	private readonly List<FastRectMask2D> mClipRects = new();
	private readonly List<FastRectMask2D> mHierarchyResumeCache = new();
	private readonly Int_ECSList mNodePackedDepths = new(256);
	private readonly Int_ECSList mNodeFlags = new(256);
	private bool mStructureDirty = true;
	private int mClippedElementCount;
	private int mLastHierarchyNodeCount;
	public int getClipRootCount() { return mClipRects.Count; }
	public int getClippedElementCount() { return mClippedElementCount; }
	public int getLastHierarchyNodeCount() { return mLastHierarchyNodeCount; }
	public bool isStructureDirty() { return mStructureDirty; }
	public void register(FastRectMask2D clip)
	{
		if (clip == null || mClipRects.Contains(clip))
		{
			return;
		}
		mClipRects.Add(clip);
		mStructureDirty = true;
	}
	public void unregister(FastRectMask2D clip)
	{
		if (clip != null && mClipRects.Remove(clip))
		{
			mStructureDirty = true;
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
	}
	// 直接复用TransformRangeSystem已经构建好的DFS Node/ParentIndex。
	// FastRectMask2D由注册表定位节点；FastMask必须与FastUIGraphicElement同节点，因此直接从Graphic的AttachedMask标记。
	// 这样一次Clip Structure Refresh不再创建第二份Transform->Depth Dictionary，也不再对每个Transform执行两次TryGetComponent。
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
		var nodeFlags = mNodeFlags.getValueColumn();
		for (int i = 0; i < mClipRects.Count; ++i)
		{
			FastRectMask2D clip = mClipRects[i];
			if (clip != null && clip.isClipBasicActiveForCanvas(owner) && transformRanges.tryGetNodeIndex(clip.getRectTransform(), out int nodeIndex))
			{
				nodeFlags[nodeIndex] |= NODE_FLAG_CLIP;
			}
		}
		Int_ECSList elementNodeIndicesList = transformRanges.getElementNodeIndices();
		var elementNodeIndices = elementNodeIndicesList.getValueColumn();
		int renderElementCount = renderElements.Count;
		for (int i = 0; i < renderElementCount; ++i)
		{
			FastUIGraphicElement element = renderElements[i] as FastUIGraphicElement;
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
		int scanCount = 0;
		mClippedElementCount = 0;
		for (int i = 0; i < renderElementCount; ++i)
		{
			FastUIGraphicElement element = renderElements[i] as FastUIGraphicElement;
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
		}
		mStructureDirty = false;
		return scanCount;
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
		mClippedElementCount = 0;
		mLastHierarchyNodeCount = 0;
		mStructureDirty = true;
	}
	public void dispose()
	{
		mClipRects.Clear();
		mHierarchyResumeCache.Clear();
		mNodePackedDepths.Dispose();
		mNodeFlags.Dispose();
		mClippedElementCount = 0;
		mLastHierarchyNodeCount = 0;
		mStructureDirty = true;
	}
	private void refreshElementMaskState(FastUIGraphicElement element, int selfPackedDepth, int parentPackedDepth, bool selfClipActive, bool suppressBatchNotify)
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
