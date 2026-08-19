using EasyECS;
using UnityEngine;

// 顶点Position Stream使用的ECS数据。
// 四个顶点位置按元素连续存储，供Direct Column批量更新和上传。

// FastUI Position Stream的唯一CPU数据源。
// EasyECS 1.4.0 已提供 Vector3_ECSList，但 BuiltIn Vector3 会拆成 x/y/z 三个 float SoA Column。
// FastGUI Position Stream 需要把连续 Vector3 直接零拷贝交给 Mesh.SetVertexBufferData，因此这里故意保留
// 单字段 Packed Vector3 ECS 结构；它不是为了绕过基础类型容器能力，而是 GPU Stream 的存储格式适配层。
[ECS]
public struct FastUIPositionData
{
	public Vector3 mPosition;
}
