using EasyECS;
using UnityEngine;

// 顶点Position Stream使用的ECS数据。
// 四个顶点位置按元素连续存储，供Direct Column批量更新和上传。

// FastUI Position Stream的唯一CPU数据源。
// Vector3作为一个整体字段存储,因为FastUI矩阵热点每次都会同时访问XYZ.
// EasyECS生成代码依赖字段布局，结构中不添加实例Property或额外包装访问。
[ECS]
public struct FastUIPositionData
{
	public Vector3 mPosition;
}
