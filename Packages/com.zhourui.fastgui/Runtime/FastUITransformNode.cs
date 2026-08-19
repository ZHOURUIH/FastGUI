using EasyECS;
using UnityEngine;

// FastCanvas层级节点使用的ECS数据。
// 保存Transform关系和RenderRange索引等热状态。

// FastCanvas按需建立的Transform->RenderRange索引,只依赖真实Unity Transform层级
// EasyECS生成代码依赖字段布局，结构中不添加实例Property或额外包装访问。
[ECS]
public struct FastUITransformNode
{
	public Transform mTransform;
	public int mRenderStart;
	public int mRenderCount;
	public FastUITransformNode(Transform transform, int renderStart, int renderCount)
	{
		mTransform = transform;
		mRenderStart = renderStart;
		mRenderCount = renderCount;
	}
}
