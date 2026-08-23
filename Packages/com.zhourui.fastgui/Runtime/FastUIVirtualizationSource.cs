using UnityEngine;

// 源Prefab上的虚拟化Bake描述。正式Clone只读取已经由Editor生成的Baked Prefab引用，Player不做Hierarchy破坏/重建。
[DisallowMultipleComponent]
[AddComponentMenu("")]
public sealed class FastUIVirtualizationSource : MonoBehaviour
{
	[SerializeField, HideInInspector] private GameObject mBakedTemplate;
	[SerializeField, HideInInspector] private int mSourceRectCount;
	[SerializeField, HideInInspector] private int mRuntimeRectCount;
	[SerializeField, HideInInspector] private int mVirtualizedNodeCount;
	[SerializeField, HideInInspector] private int mVirtualGroupCount;
	[SerializeField, HideInInspector] private int mVirtualQuadCount;
	[SerializeField, HideInInspector] private int mRejectedMarkerCount;
	public GameObject getBakedTemplate() { return mBakedTemplate; }
	public bool hasValidBakedTemplate() { return mBakedTemplate != null && mVirtualizedNodeCount > 0 && mVirtualGroupCount > 0 && mRejectedMarkerCount == 0; }
	public FastUIVirtualizationStats getStats()
	{
		return new FastUIVirtualizationStats(hasValidBakedTemplate(), mSourceRectCount, mRuntimeRectCount, mVirtualizedNodeCount, mVirtualGroupCount, mVirtualQuadCount, mRejectedMarkerCount);
	}
	public void configureBakedTemplate(GameObject bakedTemplate, FastUIVirtualizationStats stats)
	{
		mBakedTemplate = bakedTemplate;
		mSourceRectCount = stats.mSourceRectCount;
		mRuntimeRectCount = stats.mRuntimeRectCount;
		mVirtualizedNodeCount = stats.mVirtualizedNodeCount;
		mVirtualGroupCount = stats.mVirtualGroupCount;
		mVirtualQuadCount = stats.mVirtualQuadCount;
		mRejectedMarkerCount = stats.mRejectedMarkerCount;
	}
	public void clearBakedTemplate()
	{
		mBakedTemplate = null;
		mSourceRectCount = 0;
		mRuntimeRectCount = 0;
		mVirtualizedNodeCount = 0;
		mVirtualGroupCount = 0;
		mVirtualQuadCount = 0;
		mRejectedMarkerCount = 0;
	}
}
