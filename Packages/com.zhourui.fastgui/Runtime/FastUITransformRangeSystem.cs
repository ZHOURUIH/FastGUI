using System.Collections.Generic;
using UnityEngine;

// Transform到RenderRange的独立状态系统。
// 负责维护Hierarchy节点对应的连续渲染范围，并提供快速查询。

public sealed class FastUITransformRangeSystem
{
	private readonly FastUITransformNodeECSList mNodes;
	private readonly FastUIIntDataECSDictionary<Transform> mNodeMap;
	private bool mDirty = true;
	public FastUITransformRangeSystem(int capacity)
	{
		mNodes = new FastUITransformNodeECSList(Mathf.Max(capacity, 4));
		mNodeMap = new FastUIIntDataECSDictionary<Transform>(Mathf.Max(capacity, 4));
	}
	public int getCount()
	{
		return mNodes.Count;
	}
	public bool isDirty()
	{
		return mDirty;
	}
	public void markDirty()
	{
		mDirty = true;
	}
	public bool tryGetRange(Transform root, out int renderStart, out int renderCount)
	{
		if (tryGetNodeIndex(root, out int nodeIndex))
		{
			FastUITransformNodeRef node = mNodes[nodeIndex];
			renderStart = node.mRenderStart;
			renderCount = node.mRenderCount;
			return true;
		}
		renderStart = 0;
		renderCount = 0;
		return false;
	}
	public bool tryGetNodeIndex(Transform root, out int nodeIndex)
	{
		nodeIndex = -1;
		if (root == null || !mNodeMap.TryGetValue(root, out FastUIIntDataRef value))
		{
			return false;
		}
		nodeIndex = value.mValue;
		return true;
	}
	public FastUITransformNodeRef getNode(int index)
	{
		return mNodes[index];
	}
	public void rebuild(List<FastRawImage> renderElements, FastCanvas owner, Transform canvasRoot)
	{
		mNodes.Clear();
		mNodeMap.Clear();
		addOrExpandRange(canvasRoot, 0);
		for (int renderIndex = 0; renderIndex < renderElements.Count; ++renderIndex)
		{
			FastRawImage element = renderElements[renderIndex];
			if (element == null || element.getCanvas() != owner)
			{
				continue;
			}
			Transform current = element.transform;
			while (current != null)
			{
				addOrExpandRange(current, renderIndex);
				if (current == canvasRoot)
				{
					break;
				}
				current = current.parent;
			}
		}
		var renderStarts = mNodes.getRenderStartColumn();
		var renderCounts = mNodes.getRenderCountColumn();
		for (int i = 0; i < renderElements.Count; ++i)
		{
			FastRawImage element = renderElements[i];
			if (element == null || !tryGetNodeIndex(element.transform, out int nodeIndex))
			{
				continue;
			}
			element.setCanvasRenderRange(renderStarts[nodeIndex], renderCounts[nodeIndex]);
		}
		mDirty = false;
	}
	public void dispose()
	{
		mNodes.Dispose();
		mNodeMap.Dispose();
	}
	private void addOrExpandRange(Transform target, int renderIndex)
	{
		if (target == null)
		{
			return;
		}
		if (!tryGetNodeIndex(target, out int nodeIndex))
		{
			nodeIndex = mNodes.Count;
			mNodeMap.Add(target, new FastUIIntData { mValue = nodeIndex });
			mNodes.Add(new FastUITransformNode(target, renderIndex, 1));
			return;
		}
		var renderStarts = mNodes.getRenderStartColumn();
		var renderCounts = mNodes.getRenderCountColumn();
		int oldStart = renderStarts[nodeIndex];
		int oldEnd = oldStart + renderCounts[nodeIndex];
		if (renderIndex < oldStart)
		{
			renderCounts[nodeIndex] = oldEnd - renderIndex;
			renderStarts[nodeIndex] = renderIndex;
		}
		else if (renderIndex >= oldEnd)
		{
			renderCounts[nodeIndex] = renderIndex - oldStart + 1;
		}
	}
}
