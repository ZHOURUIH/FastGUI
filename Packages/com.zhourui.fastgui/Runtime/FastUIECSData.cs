using System;
using EasyECS;
using UnityEngine;
using UnityEngine.Rendering;

// FastUI运行时使用的基础ECS数据声明。
// ECS结构只包含字段和必要构造逻辑，不添加实例Property，避免EasyECS Source Generator报错。

// EasyECS数据声明。这里只定义[ECS] struct和无存储逻辑的值类型。
// EasyECS生成代码依赖字段布局，结构中不添加实例Property或额外包装访问。
[ECS]
public struct FastUIIntData
{
	public int mValue;
}
// EasyECS生成代码依赖字段布局，结构中不添加实例Property或额外包装访问。
[ECS]
public struct FastUIBoolData
{
	public bool mValue;
}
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
// EasyECS生成代码依赖字段布局，结构中不添加实例Property或额外包装访问。
[ECS]
public struct FastUIColorData
{
	public Color32 mColor;
}
// EasyECS生成代码依赖字段布局，结构中不添加实例Property或额外包装访问。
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
	public Material mMaterial;
	public Texture mTexture;
	public float mMinX;
	public float mMinY;
	public float mMaxX;
	public float mMaxY;
	public float mCenterZ;
	public bool mBoundsValid;
	public FastUISpatialRunData(int memberStart, Material material, Texture texture, FastUISpatialBoundsData bounds, bool boundsValid)
	{
		mMemberStart = memberStart;
		mMemberCount = 1;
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
