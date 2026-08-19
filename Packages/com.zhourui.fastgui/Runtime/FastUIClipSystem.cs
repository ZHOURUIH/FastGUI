using System.Collections.Generic;
using UnityEngine;

// FastClipRect层级成员系统。
// Stencil版本只维护Clip Root和成员关系统计；裁剪不再进入Geometry Builder，也不改变后代顶点/UV/Index。
public sealed class FastUIClipSystem
{
	private readonly List<FastClipRect> mClipRects = new();
	private bool mStructureDirty = true;
	private int mClippedElementCount;
	public int getClipRootCount() { return mClipRects.Count; }
	public int getClippedElementCount() { return mClippedElementCount; }
	public bool isStructureDirty() { return mStructureDirty; }
	public void register(FastClipRect clip)
	{
		if (clip == null || mClipRects.Contains(clip))
		{
			return;
		}
		mClipRects.Add(clip);
		mStructureDirty = true;
	}
	public void unregister(FastClipRect clip)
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
	// Clip结构变化只刷新Stencil Reader/Writer状态，不再触发Geometry重建。
	public int refreshStructure(List<FastRawImage> renderElements, FastCanvas owner)
	{
		if (!mStructureDirty || renderElements == null || owner == null)
		{
			return 0;
		}
		removeInvalidClips(owner);
		int scanCount = 0;
		mClippedElementCount = 0;
		for (int i = 0; i < renderElements.Count; ++i)
		{
			FastRawImage element = renderElements[i];
			if (element == null || element.getCanvas() != owner)
			{
				continue;
			}
			++scanCount;
			bool newHasClip = !(element is FastClipStencilGraphic) && hasActiveClipInHierarchy(element.transform, owner);
			element.setHasActiveClip(newHasClip);
			if (newHasClip)
			{
				++mClippedElementCount;
			}
			element.refreshMaskStateFromHierarchy();
		}
		mStructureDirty = false;
		return scanCount;
	}
	public bool hasActiveClipInHierarchy(Transform target, FastCanvas owner)
	{
		Transform current = target;
		while (current != null)
		{
			if (current.TryGetComponent(out FastClipRect clip) && clip.isClipActiveForCanvas(owner))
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
		mClippedElementCount = 0;
		mStructureDirty = true;
	}
	private void removeInvalidClips(FastCanvas owner)
	{
		for (int i = mClipRects.Count - 1; i >= 0; --i)
		{
			FastClipRect clip = mClipRects[i];
			if (clip == null || clip.getCanvas() != owner || !clip.isActiveAndEnabled)
			{
				mClipRects.RemoveAt(i);
			}
		}
	}
}
