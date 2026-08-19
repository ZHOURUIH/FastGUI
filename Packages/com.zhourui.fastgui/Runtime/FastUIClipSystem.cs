using System.Collections.Generic;
using UnityEngine;

// FastUI层级矩形裁剪子系统。
// 负责Clip Root注册、元素Clip成员关系缓存，以及在元素完成原始几何构建后执行祖先Clip求交。
// 不拥有Mesh/Material/Shader，不参与BatchKey；裁剪结果仍然只表现为普通Position/UV/Index变化。
public sealed class FastUIClipSystem
{
	private readonly List<FastClipRect> mClipRects = new();
	private bool mStructureDirty = true;
	private int mClippedElementCount;
	public int getClipRootCount()
	{
		return mClipRects.Count;
	}
	public int getClippedElementCount()
	{
		return mClippedElementCount;
	}
	public bool isStructureDirty()
	{
		return mStructureDirty;
	}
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
		// 没有任何Clip Root且当前也没有被Clip的元素时，Hierarchy结构变化不可能改变Clip成员关系。
		// Sibling调整、普通节点创建/销毁都无需因此触发一次全RenderOrder扫描。
		if (mClipRects.Count == 0 && mClippedElementCount == 0)
		{
			mStructureDirty = false;
			return;
		}
		mStructureDirty = true;
	}
	// Clip启用、禁用、换父节点时重新计算成员关系。
	// 有Clip时保持原来的完整正确性扫描；无Clip时直接退出，避免与普通Hierarchy结构变化绑定成O(N)成本。
	public int refreshStructure(List<FastRawImage> renderElements, FastCanvas owner)
	{
		if (!mStructureDirty || renderElements == null || owner == null)
		{
			return 0;
		}
		removeInvalidClips(owner);
		if (mClipRects.Count == 0 && mClippedElementCount == 0)
		{
			mStructureDirty = false;
			return 0;
		}
		int scanCount = 0;
		if (mClipRects.Count == 0)
		{
			// 最后一个Clip被移除后只需要清掉旧成员，不再逐元素向上遍历Transform查找Clip。
			for (int i = 0; i < renderElements.Count; ++i)
			{
				FastRawImage element = renderElements[i];
				if (element == null || element.getCanvas() != owner)
				{
					continue;
				}
				++scanCount;
				if (!element.hasActiveClip())
				{
					continue;
				}
				element.setHasActiveClip(false);
				owner.markElementDirty(element, FastUIDirtyFlags.Geometry);
			}
			mClippedElementCount = 0;
			mStructureDirty = false;
			return scanCount;
		}
		mClippedElementCount = 0;
		for (int i = 0; i < renderElements.Count; ++i)
		{
			FastRawImage element = renderElements[i];
			if (element == null || element.getCanvas() != owner)
			{
				continue;
			}
			++scanCount;
			bool oldHasClip = element.hasActiveClip();
			bool newHasClip = hasActiveClipInHierarchy(element.transform, owner);
			element.setHasActiveClip(newHasClip);
			if (newHasClip)
			{
				++mClippedElementCount;
			}
			if (oldHasClip || newHasClip)
			{
				owner.markElementDirty(element, FastUIDirtyFlags.Geometry);
			}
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
	// 原始几何已经在Canvas局部空间中。每遇到一个祖先FastClipRect，就把Canvas顶点转换到该Clip局部空间进行矩形裁剪。
	// 多层Clip通过连续裁剪自然得到交集，旋转/缩放Clip也不需要退化成Canvas AABB。
	public int applyClip(FastRawImage element, FastUIGeometryBuilder builder, FastCanvas owner)
	{
		if (element == null || builder == null || owner == null || !element.hasActiveClip() || builder.getVertexCount() <= 0)
		{
			return 0;
		}
		int appliedCount = 0;
		Matrix4x4 canvasLocalToWorld = owner.transform.localToWorldMatrix;
		Transform current = element.transform;
		while (current != null)
		{
			if (current.TryGetComponent(out FastClipRect clip) && clip.isClipActiveForCanvas(owner))
			{
				RectTransform clipTransform = clip.getRectTransform();
				Matrix4x4 canvasToClip = clipTransform.worldToLocalMatrix * canvasLocalToWorld;
				builder.ClipAgainstRect(canvasToClip, clip.getClipRect());
				++appliedCount;
				if (builder.getVertexCount() <= 0)
				{
					break;
				}
			}
			if (current == owner.transform)
			{
				break;
			}
			current = current.parent;
		}
		return appliedCount;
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
