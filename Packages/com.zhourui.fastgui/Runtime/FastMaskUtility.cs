using UnityEngine;

public static class FastMaskUtility
{
	public const int MAX_MASK_DEPTH = 8;
	public static FastUIMaskState calculateState(FastRawImage element)
	{
		if (element == null)
		{
			return default;
		}
		FastMask attachedMask = element.getAttachedMask();
		if (attachedMask != null && attachedMask.isMaskActive() && attachedMask.getGraphic() == element)
		{
			int parentDepth = countActiveMasks(element.transform.parent);
			if (parentDepth >= MAX_MASK_DEPTH)
			{
				attachedMask.reportDepthOverflow(parentDepth + 1);
				return FastUIMaskState.reader(MAX_MASK_DEPTH);
			}
			return FastUIMaskState.writer(parentDepth, attachedMask.getShowMaskGraphic());
		}
		int depth = countActiveMasks(element.transform.parent);
		if (depth <= 0)
		{
			return default;
		}
		if (depth > MAX_MASK_DEPTH)
		{
			depth = MAX_MASK_DEPTH;
		}
		return FastUIMaskState.reader(depth);
	}
	public static int countActiveMasks(Transform parent)
	{
		int depth = 0;
		Transform cur = parent;
		while (cur != null)
		{
			if (cur.TryGetComponent(out FastMask mask) && mask.isMaskActive())
			{
				++depth;
			}
			cur = cur.parent;
		}
		return depth;
	}
	public static void refreshSubtree(Transform root)
	{
		if (root == null)
		{
			return;
		}
		refreshRecursive(root);
	}
	private static void refreshRecursive(Transform node)
	{
		if (node.TryGetComponent(out FastRawImage image))
		{
			image.refreshMaskStateFromHierarchy();
		}
		for (int i = 0; i < node.childCount; ++i)
		{
			Transform child = node.GetChild(i);
			if (child != null)
			{
				refreshRecursive(child);
			}
		}
	}
}
