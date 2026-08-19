using System.Collections.Generic;
using UnityEngine;

// Transform层级顺序比较器。
// 复用比较路径缓存来判断两个节点在Hierarchy中的稳定先后关系。

public sealed class FastUIHierarchyOrderComparer
{
	private readonly Transform mCanvasRoot;
	private readonly List<Transform> mPathA = new();
	private readonly List<Transform> mPathB = new();
	public FastUIHierarchyOrderComparer(Transform canvasRoot) { mCanvasRoot = canvasRoot; }
	public int compare(Transform first, Transform second)
	{
		if (first == second)
		{
			return 0;
		}
		if (first == null)
		{
			return second == null ? 0 : 1;
		}
		if (second == null)
		{
			return -1;
		}
		if (isClipWriterForSource(first, second))
		{
			return -1;
		}
		if (isClipWriterForSource(second, first))
		{
			return 1;
		}
		Transform firstParent = first.parent;
		Transform secondParent = second.parent;
		if (firstParent == secondParent)
		{
			int firstSibling = first.GetSiblingIndex();
			int secondSibling = second.GetSiblingIndex();
			if (firstSibling != secondSibling)
			{
				return firstSibling.CompareTo(secondSibling);
			}
			return first.GetInstanceID().CompareTo(second.GetInstanceID());
		}
		buildPath(first, mPathA);
		buildPath(second, mPathB);
		int firstIndex = mPathA.Count - 1;
		int secondIndex = mPathB.Count - 1;
		while (firstIndex >= 0 && secondIndex >= 0 && mPathA[firstIndex] == mPathB[secondIndex])
		{
			--firstIndex;
			--secondIndex;
		}
		if (firstIndex < 0 && secondIndex < 0)
		{
			return first.GetInstanceID().CompareTo(second.GetInstanceID());
		}
		if (firstIndex < 0)
		{
			return -1;
		}
		if (secondIndex < 0)
		{
			return 1;
		}
		int firstSibling2 = mPathA[firstIndex].GetSiblingIndex();
		int secondSibling2 = mPathB[secondIndex].GetSiblingIndex();
		if (firstSibling2 != secondSibling2)
		{
			return firstSibling2.CompareTo(secondSibling2);
		}
		return first.GetInstanceID().CompareTo(second.GetInstanceID());
	}
	private bool isClipWriterForSource(Transform candidate, Transform source)
	{
		if (candidate == null || source == null || candidate.parent != source || !candidate.TryGetComponent(out FastClipStencilGraphic graphic))
		{
			return false;
		}
		return graphic.isWriter() && graphic.getSource() != null && graphic.getSource().transform == source;
	}
	private void buildPath(Transform node, List<Transform> path)
	{
		path.Clear();
		Transform current = node;
		int guard = 0;
		while (current != null && current != mCanvasRoot)
		{
			path.Add(current);
			Transform parent = current.parent;
			if (parent == current)
			{
				Debug.LogError("FastUI检测到异常Transform父子关系,节点:" + current.name);
				break;
			}
			current = parent;
			++guard;
			if (guard > 512)
			{
				Debug.LogError("FastUI构建Hierarchy比较路径超过512层,节点:" + node.name);
				break;
			}
		}
	}
}
