using EasyECS;
using System.Collections.Generic;
using UnityEngine;

// Transform到RenderRange的独立状态系统。
// RenderElement本身已经按Hierarchy DFS顺序排列，因此Range重建使用“打开的祖先栈”一次完成。
// Open Transform栈只保存InstanceID，避免热路径反复触发UnityEngine.Object的Transform相等比较。
// Transform使用InstanceID整数Key并保存ParentIndex，让Clip等结构系统直接复用同一份Hierarchy拓扑。
public sealed class FastUITransformRangeSystem
{
	private static readonly double TICK_TO_MS = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
	private static bool sInstanceIDOpenCompareEnabled = true;
	private static bool sDetailedBuildBreakdownEnabled;
	private readonly FastUITransformNode_ECSList mNodes;
	private readonly Int_ECSDictionary<int> mNodeMap;
	private readonly Int_ECSList mElementNodeIndices;
	private readonly Int_ECSList mOpenNodeIndices;
	private readonly Int_ECSList mOpenTransformIDs;
	private readonly List<Transform> mOpenTransforms = new(16);
	private readonly List<Transform> mResolvePath = new(16);
	private bool mDirty = true;
	private double mLastClearCPUTimeMS;
	private double mLastReserveCPUTimeMS;
	private double mLastBuildCPUTimeMS;
	private double mLastFinalCloseCPUTimeMS;
	private double mLastApplyCPUTimeMS;
	private int mLastResolveParentStepCount;
	private int mLastOpenDepthCompareCount;
	private int mLastNodeAddCount;
	private int mLastCloseNodeCount;
	private int mLastElementMapCount;
	private int mLastMaxOpenDepth;
	private int mLastNodeReserveTarget;
	private int mLastNodeListCapacity;
	private int mLastNodeMapCapacity;
	private int mLastHierarchyCapacityHintCount;
	private double mLastResolveCPUTimeMS;
	private double mLastCloseCPUTimeMS;
	private double mLastPathAddCPUTimeMS;
	private double mLastNodeMapAddCPUTimeMS;
	private double mLastNodeECSAddCPUTimeMS;
	private double mLastOpenStackAddCPUTimeMS;
	private double mLastElementMapCPUTimeMS;
	public FastUITransformRangeSystem(int capacity)
	{
		int safeCapacity = Mathf.Max(capacity, 4);
		mNodes = new FastUITransformNode_ECSList(safeCapacity);
		mNodeMap = new Int_ECSDictionary<int>(safeCapacity);
		mElementNodeIndices = new Int_ECSList(safeCapacity);
		mOpenNodeIndices = new Int_ECSList(16);
		mOpenTransformIDs = new Int_ECSList(16);
	}
	public static void setInstanceIDOpenCompareEnabled(bool enabled) { sInstanceIDOpenCompareEnabled = enabled; }
	public static bool isInstanceIDOpenCompareEnabled() { return sInstanceIDOpenCompareEnabled; }
	public static void setDetailedBuildBreakdownEnabled(bool enabled) { sDetailedBuildBreakdownEnabled = enabled; }
	public static bool isDetailedBuildBreakdownEnabled() { return sDetailedBuildBreakdownEnabled; }
	public int getCount() { return mNodes.Count; }
	public bool isDirty() { return mDirty; }
	public void markDirty() { mDirty = true; }
	public FastUITransformNode_ECSList getNodes() { return mNodes; }
	public Int_ECSList getElementNodeIndices() { return mElementNodeIndices; }
	public double getLastClearCPUTimeMS() { return mLastClearCPUTimeMS; }
	public double getLastReserveCPUTimeMS() { return mLastReserveCPUTimeMS; }
	public double getLastBuildCPUTimeMS() { return mLastBuildCPUTimeMS; }
	public double getLastFinalCloseCPUTimeMS() { return mLastFinalCloseCPUTimeMS; }
	public double getLastApplyCPUTimeMS() { return mLastApplyCPUTimeMS; }
	public int getLastResolveParentStepCount() { return mLastResolveParentStepCount; }
	public int getLastOpenDepthCompareCount() { return mLastOpenDepthCompareCount; }
	public int getLastNodeAddCount() { return mLastNodeAddCount; }
	public int getLastCloseNodeCount() { return mLastCloseNodeCount; }
	public int getLastElementMapCount() { return mLastElementMapCount; }
	public int getLastMaxOpenDepth() { return mLastMaxOpenDepth; }
	public int getLastNodeReserveTarget() { return mLastNodeReserveTarget; }
	public int getLastNodeListCapacity() { return mLastNodeListCapacity; }
	public int getLastNodeMapCapacity() { return mLastNodeMapCapacity; }
	public int getLastHierarchyCapacityHintCount() { return mLastHierarchyCapacityHintCount; }
	public double getLastResolveCPUTimeMS() { return mLastResolveCPUTimeMS; }
	public double getLastCloseCPUTimeMS() { return mLastCloseCPUTimeMS; }
	public double getLastPathAddCPUTimeMS() { return mLastPathAddCPUTimeMS; }
	public double getLastNodeMapAddCPUTimeMS() { return mLastNodeMapAddCPUTimeMS; }
	public double getLastNodeECSAddCPUTimeMS() { return mLastNodeECSAddCPUTimeMS; }
	public double getLastOpenStackAddCPUTimeMS() { return mLastOpenStackAddCPUTimeMS; }
	public double getLastElementMapCPUTimeMS() { return mLastElementMapCPUTimeMS; }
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
		mLastResolveParentStepCount = 0;
		mLastOpenDepthCompareCount = 0;
		mLastNodeAddCount = 0;
		mLastCloseNodeCount = 0;
		mLastElementMapCount = 0;
		mLastMaxOpenDepth = 0;
		mLastNodeReserveTarget = 0;
		mLastNodeListCapacity = 0;
		mLastNodeMapCapacity = 0;
		mLastHierarchyCapacityHintCount = 0;
		mLastResolveCPUTimeMS = 0.0;
		mLastCloseCPUTimeMS = 0.0;
		mLastPathAddCPUTimeMS = 0.0;
		mLastNodeMapAddCPUTimeMS = 0.0;
		mLastNodeECSAddCPUTimeMS = 0.0;
		mLastOpenStackAddCPUTimeMS = 0.0;
		mLastElementMapCPUTimeMS = 0.0;
		bool detailedBreakdown = sDetailedBuildBreakdownEnabled;
		long stageStart = System.Diagnostics.Stopwatch.GetTimestamp();
		mNodes.Clear();
		mNodeMap.Clear();
		mElementNodeIndices.Clear();
		mOpenNodeIndices.Clear();
		mOpenTransformIDs.Clear();
		mOpenTransforms.Clear();
		mResolvePath.Clear();
		mLastClearCPUTimeMS = (System.Diagnostics.Stopwatch.GetTimestamp() - stageStart) * TICK_TO_MS;
		int renderElementCount = renderElements != null ? renderElements.Count : 0;
		stageStart = System.Diagnostics.Stopwatch.GetTimestamp();
		int nodeReserveTarget = estimateInitialNodeCapacity(renderElementCount, canvasRoot, out bool hierarchyHintUsed);
		mLastNodeReserveTarget = nodeReserveTarget;
		mLastNodeListCapacity = mNodes.EnsureCapacity(nodeReserveTarget);
		mLastNodeMapCapacity = mNodeMap.EnsureCapacity(nodeReserveTarget);
		mLastHierarchyCapacityHintCount = hierarchyHintUsed ? 1 : 0;
		mElementNodeIndices.EnsureCapacity(Mathf.Max(renderElementCount, 4));
		mLastReserveCPUTimeMS = (System.Diagnostics.Stopwatch.GetTimestamp() - stageStart) * TICK_TO_MS;
		stageStart = System.Diagnostics.Stopwatch.GetTimestamp();
		if (canvasRoot != null)
		{
			int rootNodeIndex = addNode(canvasRoot, -1, 0, detailedBreakdown);
			long openStackStart = detailedBreakdown ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
			if (sInstanceIDOpenCompareEnabled)
			{
				mOpenTransformIDs.Add(canvasRoot.GetInstanceID());
			}
			else
			{
				mOpenTransforms.Add(canvasRoot);
			}
			mOpenNodeIndices.Add(rootNodeIndex);
			if (detailedBreakdown) { mLastOpenStackAddCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - openStackStart) * TICK_TO_MS; }
			mLastMaxOpenDepth = 1;
		}
		for (int renderIndex = 0; renderIndex < renderElementCount; ++renderIndex)
		{
			FastUIRenderElement element = renderElements[renderIndex];
			if (element == null || element.getCanvas() != owner)
			{
				mElementNodeIndices.Add(-1);
				++mLastElementMapCount;
				continue;
			}
			Transform target = element.getRectTransform();
			long detailStart = detailedBreakdown ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
			int commonDepth = resolveCommonOpenAncestor(target, canvasRoot);
			if (detailedBreakdown) { mLastResolveCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - detailStart) * TICK_TO_MS; }
			detailStart = detailedBreakdown ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
			closeOpenNodes(commonDepth + 1, renderIndex);
			if (detailedBreakdown) { mLastCloseCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - detailStart) * TICK_TO_MS; }
			detailStart = detailedBreakdown ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
			for (int pathIndex = mResolvePath.Count - 1; pathIndex >= 0; --pathIndex)
			{
				Transform nodeTransform = mResolvePath[pathIndex];
				int parentIndex = mOpenNodeIndices.Count > 0 ? mOpenNodeIndices.getValueColumn()[mOpenNodeIndices.Count - 1] : -1;
				int nodeIndex = addNode(nodeTransform, parentIndex, renderIndex, detailedBreakdown);
				long openStackStart = detailedBreakdown ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
				if (sInstanceIDOpenCompareEnabled)
				{
					mOpenTransformIDs.Add(nodeTransform.GetInstanceID());
				}
				else
				{
					mOpenTransforms.Add(nodeTransform);
				}
				mOpenNodeIndices.Add(nodeIndex);
				if (detailedBreakdown) { mLastOpenStackAddCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - openStackStart) * TICK_TO_MS; }
			}
			if (detailedBreakdown) { mLastPathAddCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - detailStart) * TICK_TO_MS; }
			if (mOpenNodeIndices.Count > mLastMaxOpenDepth)
			{
				mLastMaxOpenDepth = mOpenNodeIndices.Count;
			}
			detailStart = detailedBreakdown ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
			int targetNodeIndex = mOpenNodeIndices.Count > 0 ? mOpenNodeIndices.getValueColumn()[mOpenNodeIndices.Count - 1] : -1;
			mElementNodeIndices.Add(targetNodeIndex);
			++mLastElementMapCount;
			if (detailedBreakdown) { mLastElementMapCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - detailStart) * TICK_TO_MS; }
		}
		mLastBuildCPUTimeMS = (System.Diagnostics.Stopwatch.GetTimestamp() - stageStart) * TICK_TO_MS;
		stageStart = System.Diagnostics.Stopwatch.GetTimestamp();
		closeOpenNodes(0, renderElementCount);
		mLastFinalCloseCPUTimeMS = (System.Diagnostics.Stopwatch.GetTimestamp() - stageStart) * TICK_TO_MS;
		stageStart = System.Diagnostics.Stopwatch.GetTimestamp();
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
		mLastApplyCPUTimeMS = (System.Diagnostics.Stopwatch.GetTimestamp() - stageStart) * TICK_TO_MS;
		mDirty = false;
	}
	public void dispose()
	{
		mNodes.Dispose();
		mNodeMap.Dispose();
		mElementNodeIndices.Dispose();
		mOpenNodeIndices.Dispose();
		mOpenTransformIDs.Dispose();
		mOpenTransforms.Clear();
		mResolvePath.Clear();
	}
	private static int estimateInitialNodeCapacity(int renderElementCount, Transform canvasRoot, out bool hierarchyHintUsed)
	{
		hierarchyHintUsed = false;
		int renderCapacity = Mathf.Max(renderElementCount, 4);
		if (canvasRoot != null && canvasRoot.root == canvasRoot)
		{
			int hierarchyCount = canvasRoot.hierarchyCount;
			if (hierarchyCount > 0)
			{
				hierarchyHintUsed = true;
				return Mathf.Max(renderCapacity, hierarchyCount);
			}
		}
		// 非Root Canvas无法直接用hierarchyCount得到自身子树规模。FastGUI常见层级中非Render容器约为Render节点的一半；
		// 这里仅用于Capacity Hint，低估时容器仍会正常扩容，不改变Range/DFS语义。
		long estimated = renderElementCount + (renderElementCount >> 1) + 16L;
		if (estimated > int.MaxValue)
		{
			estimated = int.MaxValue;
		}
		return Mathf.Max(renderCapacity, (int)estimated);
	}
	private int resolveCommonOpenAncestor(Transform target, Transform canvasRoot)
	{
		mResolvePath.Clear();
		Transform current = target;
		while (current != null)
		{
			++mLastResolveParentStepCount;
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
		if (sInstanceIDOpenCompareEnabled)
		{
			int targetInstanceID = target.GetInstanceID();
			var openTransformIDs = mOpenTransformIDs.getValueColumn();
			for (int i = mOpenTransformIDs.Count - 1; i >= 0; --i)
			{
				++mLastOpenDepthCompareCount;
				if (openTransformIDs[i] == targetInstanceID)
				{
					return i;
				}
			}
			return -1;
		}
		for (int i = mOpenTransforms.Count - 1; i >= 0; --i)
		{
			++mLastOpenDepthCompareCount;
			if (mOpenTransforms[i] == target)
			{
				return i;
			}
		}
		return -1;
	}
	private int addNode(Transform target, int parentIndex, int renderIndex, bool detailedBreakdown)
	{
		// renderElements来自Hierarchy DFS序；一个Transform离开open stack后不会再次出现。
		// InstanceID避免UnityEngine.Object作为Dictionary Key时的对象Hash/Equality开销。
		int nodeIndex = mNodes.Count;
		long detailStart = detailedBreakdown ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
		mNodeMap.Add(target.GetInstanceID(), nodeIndex);
		if (detailedBreakdown) { mLastNodeMapAddCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - detailStart) * TICK_TO_MS; }
		detailStart = detailedBreakdown ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
		mNodes.Add(new FastUITransformNode(target, parentIndex, renderIndex, 0));
		if (detailedBreakdown) { mLastNodeECSAddCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - detailStart) * TICK_TO_MS; }
		++mLastNodeAddCount;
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
			++mLastCloseNodeCount;
		}
		mOpenNodeIndices.RemoveRange(firstDepth, openCount - firstDepth);
		if (sInstanceIDOpenCompareEnabled)
		{
			mOpenTransformIDs.RemoveRange(firstDepth, openCount - firstDepth);
		}
		else
		{
			mOpenTransforms.RemoveRange(firstDepth, openCount - firstDepth);
		}
	}
}
