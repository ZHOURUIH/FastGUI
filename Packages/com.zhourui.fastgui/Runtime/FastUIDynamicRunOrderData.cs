using EasyECS;
// Dynamic RunOrder决策缓存使用的ECS数据结构。
// 字段保持纯数据形式，便于EasyECS生成Direct Column和Generated Ref访问接口。

// EasyECS生成代码依赖字段布局，结构中不添加实例Property或额外包装访问。
[ECS]
public struct FastUIDynamicRunDecisionData
{
	public bool mReordered;
	public bool mStructuralAllowed;
	public int mAnchorKey;
	public int mRestoreAnchorKey;
	public int mCrossedMemberCount;
	public float mCrossedMinX;
	public float mCrossedMinY;
	public float mCrossedMaxX;
	public float mCrossedMaxY;
	public float mCrossedCenterZ;
	public bool mCrossedBoundsValid;
}
