using System;
using EasyECS;
using UnityEngine;
using UnityEngine.Rendering;

// FastUI运行时使用的基础ECS数据声明。
// ECS结构只包含字段和必要构造逻辑，不添加实例Property，避免EasyECS Source Generator报错。

// EasyECS 1.4.0 已内置 Int_ECSList/Bool_ECSList，FastGUI 不再声明单字段 int/bool 包装结构。
// EasyECS生成代码依赖字段布局，结构中不添加实例Property或额外包装访问。
[ECS]
public struct FastUIRangeData
{
	public int mStart;
	public int mEnd;
	public FastUIRangeData(int start, int end)
	{
		mStart = start;
		mEnd = end;
	}
}
// 以下四个结构不是为了绕过 EasyECS 基础类型限制。
// EasyECS 1.4.0 的 Color32/Vector2/Vector4 BuiltIn 会拆成 SoA 标量列，而 Mesh.SetVertexBufferData 需要
// 连续打包的 Color32/Vector2/Vector4 Stream。这里保留单字段结构，是为了维持现有零拷贝 GPU 上传路径，
// 避免每次 Dirty Upload 额外做 SoA -> Packed Array 重组。
[ECS]
public struct FastUIColorData
{
	public Color32 mColor;
}
[ECS]
public struct FastUIUVData
{
	public Vector2 mUV;
}
// TMP生成材质使用的TEXCOORD0。xy是字形Atlas UV，w保存SDF Scale。
[ECS]
public struct FastUITMPUV0Data
{
	public Vector4 mUV;
}
// TMP生成材质使用的TEXCOORD1。FastText当前写入Character Mapping坐标。
[ECS]
public struct FastUITMPUV2Data
{
	public Vector2 mUV;
}

// 每个稳定VertexSlot映射到一段可变长度的顶点区域。
// mVertexCapacity允许同一元素在小范围拓扑变化时复用原区域，避免搬动其他元素。
[ECS]
public struct FastUIGeometryRangeData
{
	public int mVertexStart;
	public int mVertexCount;
	public int mVertexCapacity;
}
// EasyECS生成代码依赖字段布局，结构中不添加实例Property或额外包装访问。
[ECS]
public struct FastUISubMeshDescriptorData
{
	public SubMeshDescriptor mValue;
}
// EasyECS生成代码依赖字段布局，结构中不添加实例Property或额外包装访问。
[ECS]
public struct FastUIBatchRunData
{
	public int mRenderStart;
	public Material mMaterial;
	public Texture mTexture;
	public FastUIBatchRunData(int renderStart, Material material, Texture texture)
	{
		mRenderStart = renderStart;
		mMaterial = material;
		mTexture = texture;
	}
}
// EasyECS生成代码依赖字段布局，结构中不添加实例Property或额外包装访问。
[ECS]
public struct FastUIDrawRunData
{
	public int mRenderStart;
	public int mRenderEnd;
	public Material mMaterial;
	public Texture mTexture;
	public FastUIDrawRunData(int renderStart, int renderEnd, Material material, Texture texture)
	{
		mRenderStart = renderStart;
		mRenderEnd = renderEnd;
		mMaterial = material;
		mTexture = texture;
	}
}
// EasyECS生成代码依赖字段布局，结构中不添加实例Property或额外包装访问。
[ECS]
public struct FastUISpatialRunData
{
	public int mMemberStart;
	public int mMemberCount;
	public int mBarrierGroup;
	public Material mMaterial;
	public Texture mTexture;
	public float mMinX;
	public float mMinY;
	public float mMaxX;
	public float mMaxY;
	public float mCenterZ;
	public bool mBoundsValid;
	public FastUISpatialRunData(int memberStart, int barrierGroup, Material material, Texture texture, FastUISpatialBoundsData bounds,
		bool boundsValid)
	{
		mMemberStart = memberStart;
		mMemberCount = 1;
		mBarrierGroup = barrierGroup;
		mMaterial = material;
		mTexture = texture;
		mMinX = bounds.mMinX;
		mMinY = bounds.mMinY;
		mMaxX = bounds.mMaxX;
		mMaxY = bounds.mMaxY;
		mCenterZ = bounds.mCenterZ;
		mBoundsValid = boundsValid;
	}
}
// EasyECS生成代码依赖字段布局，结构中不添加实例Property或额外包装访问。
[ECS]
public struct FastUISpatialBoundsData
{
	public float mMinX;
	public float mMinY;
	public float mMaxX;
	public float mMaxY;
	public float mCenterZ;
	public FastUISpatialBoundsData(float minX, float minY, float maxX, float maxY, float centerZ)
	{
		mMinX = minX;
		mMinY = minY;
		mMaxX = maxX;
		mMaxY = maxY;
		mCenterZ = centerZ;
	}
}
