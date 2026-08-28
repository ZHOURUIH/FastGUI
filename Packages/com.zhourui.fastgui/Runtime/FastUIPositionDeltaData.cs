using EasyECS;
using UnityEngine;

// 叶节点PositionDelta PackedQueue使用的ECS数据。
// 记录VertexSlot和本帧位移增量，用于大批量纯平移节点的快速应用。

// 叶节点PositionDelta Packed Queue使用的连续增量数据。
// 只保存最终消费阶段需要的数据:VertexSlot + Canvas空间Delta.
// 纯unmanaged结构,用于EasyECS Unsafe SoA连续访问.
// EasyECS生成代码依赖字段布局，结构中不添加实例Property或额外包装访问。
[ECS]
public struct FastUIPositionDeltaData
{
	public int mVertexSlot;
	public Vector3 mDelta;
}
