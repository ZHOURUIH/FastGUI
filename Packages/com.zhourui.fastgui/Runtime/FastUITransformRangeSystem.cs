using EasyECS;
using System.Collections.Generic;
using UnityEngine;

// Transform到RenderRange的独立状态系统。
// RenderElement本身已经按Hierarchy DFS顺序排列，因此Range重建使用“打开的祖先栈”一次完成。
// Transform使用InstanceID整数Key并保存ParentIndex，让Clip等结构系统直接复用同一份Hierarchy拓扑。
public sealed class FastUITransformRangeSystem
{
	private readonly FastUITransformNode_ECSList mNodes;
	private readonly Int_ECSDictionary<int> mNodeMap;
	private readonly Int_ECSList mElementNodeIndices;
	private readonly Int_ECSList mOpenNodeIndices;
	private readonly List<Transform> mOpenTransforms = new(16);
	private readonly List<Transform> mResolvePath = new(16);
	private bool mDirty = true;
	public FastUITransformRangeSystem(int capacity)
	{
		int safeCapacity = Mathf.Max(capacity, 4);
		mNodes = new FastUITransformNode_ECSList(safeCapacity);
		mNodeMap = new Int_ECSDictionary<int>(safeCapacity);
		mElementNodeIndices = new Int_ECSList(safeCapacity);
		mOpenNodeIndices = new Int_ECSList(16);
	}
	public int getCount() { return mNodes.Count; }
	public bool isDirty() { return mDirty; }
	public void markDirty() { mDirty = true; }
	public FastUITransformNode_ECSList getNodes() { return mNodes; }
	public Int_ECSList getElementNodeIndices() { return mElementNodeIndices; }
	public int getNodeIndexForRenderIndex(int renderIndex)
	{
		return (uint)renderIndex < (uint)mElementNodeIndices.Count ? mElementNodeIndices.getValueColumn()[renderIndex] : -1;
	}
	public bool tryGetRange(Transform root, out int renderStart, out int renderCount)
	{
		if (tryGetNodeIndex(root, out int nodeIndex))
		{
			var renderStarts = mNodes.getRenderStartColumn();
			var renderCounts = mNodes.getRenderCountColumn();
			renderStart = renderStarts[nodeIndex];
			renderCount = renderCounts[nodeIndex];
			return true;
		}
		renderStart = 0;
		renderCount = 0;
		return false;
	}
	public bool tryGetNodeIndex(Transform root, out int nodeIndex)
	{
		nodeIndex = -1;
		if (root == null || !mNodeMap.TryGetValue(root.GetInstanceID(), out int value))
		{
			return false;
		}
		nodeIndex = value;
		return true;
	}
	public FastUITransformNodeRef getNode(int index) { return mNodes[index]; }
	public void rebuild(List<FastUIRenderElement> renderElements, FastCanvas owner, Transform canvasRoot)
	{
		mNodes.Clear();
		mNodeMap.Clear();
		mElementNodeIndices.Clear();
		mOpenNodeIndices.Clear();
		mOpenTransforms.Clear();
		mResolvePath.Clear();
		int renderElementCount = renderElements != null ? renderElements.Count : 0;
		mElementNodeIndices.EnsureCapacity(Mathf.Max(renderElementCount, 4));
		if (canvasRoot != null)
		{
			int rootNodeIndex = addNode(canvasRoot, -1, 0);
			mOpenTransforms.Add(canvasRoot);
			mOpenNodeIndices.Add(rootNodeIndex);
		}
		for (int renderIndex = 0; renderIndex < renderElementCount; ++renderIndex)
		{
			FastUIRenderElement element = renderElements[renderIndex];
			if (element == null || element.getCanvas() != owner)
			{
				mElementNodeIndices.Add(-1);
				continue;
			}
			Transform target = element.getRectTransform();
			int commonDepth = resolveCommonOpenAncestor(target, canvasRoot);
			closeOpenNodes(commonDepth + 1, renderIndex);
			for (int pathIndex = mResolvePath.Count - 1; pathIndex >= 0; --pathIndex)
			{
				Transform nodeTransform = mResolvePath[pathIndex];
				int parentIndex = mOpenNodeIndices.Count > 0 ? mOpenNodeIndices.getValueColumn()[mOpenNodeIndices.Count - 1] : -1;
				int nodeIndex = addNode(nodeTransform, parentIndex, renderIndex);
				mOpenTransforms.Add(nodeTransform);
				mOpenNodeIndices.Add(nodeIndex);
			}
			int targetNodeIndex = mOpenNodeIndices.Count > 0 ? mOpenNodeIndices.getValueColumn()[mOpenNodeIndices.Count - 1] : -1;
			mElementNodeIndices.Add(targetNodeIndex);
		}
		closeOpenNodes(0, renderElementCount);
		var renderStarts = mNodes.getRenderStartColumn();
		var renderCounts = mNodes.getRenderCountColumn();
		var elementNodeIndices = mElementNodeIndices.getValueColumn();
		for (int i = 0; i < renderElementCount; ++i)
		{
			int nodeIndex = elementNodeIndices[i];
			if (nodeIndex < 0)
			{
				continue;
			}
			FastUIRenderElement element = renderElements[i];
			if (element != null)
			{
				element.setCanvasRenderRange(renderStarts[nodeIndex], renderCounts[nodeIndex]);
			}
		}
		mDirty = false;
	}
	public void dispose()
	{
		mNodes.Dispose();
		mNodeMap.Dispose();
		mElementNodeIndices.Dispose();
		mOpenNodeIndices.Dispose();
		mOpenTransforms.Clear();
		mResolvePath.Clear();
	}
	private int resolveCommonOpenAncestor(Transform target, Transform canvasRoot)
	{
		mResolvePath.Clear();
		Transform current = target;
		while (current != null)
		{
			int openDepth = findOpenDepth(current);
			if (openDepth >= 0)
			{
				return openDepth;
			}
			mResolvePath.Add(current);
			if (current == canvasRoot)
			{
				break;
			}
			current = current.parent;
		}
		return -1;
	}
	private int findOpenDepth(Transform target)
	{
		for (int i = mOpenTransforms.Count - 1; i >= 0; --i)
		{
			if (mOpenTransforms[i] == target)
			{
				return i;
			}
		}
		return -1;
	}
	private int addNode(Transform target, int parentIndex, int renderIndex)
	{
		// renderElements来自Hierarchy DFS序；一个Transform离开open stack后不会再次出现。
		// InstanceID避免UnityEngine.Object作为Dictionary Key时的对象Hash/Equality开销。
		int nodeIndex = mNodes.Count;
		mNodeMap.Add(target.GetInstanceID(), nodeIndex);
		mNodes.Add(new FastUITransformNode(target, parentIndex, renderIndex, 0));
		return nodeIndex;
	}
	private void closeOpenNodes(int firstDepth, int renderEndExclusive)
	{
		int openCount = mOpenNodeIndices.Count;
		if (firstDepth < 0)
		{
			firstDepth = 0;
		}
		if (firstDepth >= openCount)
		{
			return;
		}
		var openNodeIndices = mOpenNodeIndices.getValueColumn();
		var renderStarts = mNodes.getRenderStartColumn();
		var renderCounts = mNodes.getRenderCountColumn();
		for (int depth = openCount - 1; depth >= firstDepth; --depth)
		{
			int nodeIndex = openNodeIndices[depth];
			renderCounts[nodeIndex] = Mathf.Max(renderCounts[nodeIndex], renderEndExclusive - renderStarts[nodeIndex]);
		}
		mOpenNodeIndices.RemoveRange(firstDepth, openCount - firstDepth);
		mOpenTransforms.RemoveRange(firstDepth, openCount - firstDepth);
	}
}
