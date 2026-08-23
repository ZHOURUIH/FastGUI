using System;
using EasyECS;
using UnityEngine;
using UnityEngine.Rendering;

// FastUI运行时使用的基础ECS数据声明。
// ECS结构只包含字段和必要构造逻辑，不添加实例Property，避免EasyECS Source Generator报错。

// EasyECS已内置Int_ECSList/Bool_ECSList，FastGUI不再声明单字段int/bool包装结构。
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
// 多个Transform Root在同一业务循环中批量平移时使用的纯数据中间结构。
// notify阶段只解析一次Transform Range并把Canvas空间Delta写入ECS；endTransformPositionBatch统一连续消费。
// 相邻Range且Delta相同会在入队阶段直接合并，避免N个Root重复进入Position FastPath。
[ECS]
public struct FastUITransformPositionBatchData
{
	public int mRenderStart;
	public int mRenderCount;
	public Vector3 mCanvasDelta;
	public FastUITransformPositionBatchData(int renderStart, int renderCount, Vector3 canvasDelta)
	{
		mRenderStart = renderStart;
		mRenderCount = renderCount;
		mCanvasDelta = canvasDelta;
	}
}
// 以下四个结构不是为了绕过 EasyECS 基础类型限制。
// EasyECS的Color32/Vector2/Vector4 BuiltIn会拆成SoA标量列，而Mesh.SetVertexBufferData需要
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
// FastText最常见的“单行、主字体、单Atlas、无富文本”路径使用的中间结果。
// 第一阶段仍由TMP完成字符查找与排版，但只把后续几何阶段真正需要的纯数值缓存到EasyECS。
// 第二阶段直接读取这些连续Column写入最终Vertex ECS，不再重新访问Glyph对象，也不经过GeometryBuilder二次拷贝。
[ECS]
public struct FastUITextSimpleGlyphData
{
	public float mPenX;
	public float mLeftOffset;
	public float mTopOffset;
	public float mRightOffset;
	public float mBottomOffset;
	public float mUVLeft;
	public float mUVBottom;
	public float mUVRight;
	public float mUVTop;
	public float mSDFScale;
}
// Canvas级Text Work。
// 复杂的字体/Glyph查询仍在FastText语义阶段完成；Canvas只保留后续连续顶点计算真正需要的纯数据。
[ECS]
public struct FastUITextBatchWorkData
{
	public int mSlot;
	public int mVertexStart;
	public int mGlyphStart;
	public int mGlyphCount;
	// Text局部坐标z恒为0，只缓存Matrix4x4中真正参与二维UI顶点变换的9个值。
	// x' = x*M00 + y*M01 + M03
	// y' = x*M10 + y*M11 + M13
	// z' = x*M20 + y*M21 + M23
	public float mM00;
	public float mM01;
	public float mM03;
	public float mM10;
	public float mM11;
	public float mM13;
	public float mM20;
	public float mM21;
	public float mM23;
	public Color32 mColor;
	public int mWriteUV;
	public int mWriteColor;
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
// 每个Logical RenderIndex对应的运行时BatchKey快照。
// Material/Texture仍然是Unity对象句柄，但热点扫描只读取EasyECS连续列，不再回到FastRawImage对象取状态。
[ECS]
public struct FastUIBatchElementData
{
	public Material mMaterial;
	public Texture mTexture;
	public int mMember;
	// Index Patch热循环不再回FastUIRenderElement做Active/Visible/Cull三个virtual状态查询。
	// bit0=RenderActive, bit1=Visible, bit2=Culled。
	public int mRenderState;
}
// 稳定VertexSlot对应的纯数据热状态。
// managed/Unity对象引用不进入该ECS；这里只保存跨帧反复扫描和计算的数据，使后续Direct/Burst路径都能连续访问。
// DeltaTransform缓存把Local PositionDelta转换到Canvas空间所需的3x3向量矩阵提前同步到ECS，Dirty消费不再反复查询RectTransform.parent/localToWorldMatrix。
[ECS]
public struct FastUIVertexSlotRuntimeData
{
	public int mDirtyState;
	public Vector3 mPendingLocalPositionDelta;
	public Color32 mColor;
	public Rect mUVRect;
	public int mDeltaTransformMode;
	public Vector3 mDeltaRow0;
	public Vector3 mDeltaRow1;
	public Vector3 mDeltaRow2;
	public int mRequiresGeometryRebuildForColor;
	public int mGeometryControlsVertexColor;
	// 本帧Canvas Text Batch已经为此Slot完成几何准备时记录结果，主Dirty循环直接消费，不再重复进入FastText。
	public int mTextBatchResultFlags;
	// 每个稳定VertexSlot持有一段跨帧复用的Simple Text Glyph Range。
	// Slot释放后保留Capacity，后续复用同一Slot时可直接复用这段缓存；只有需要更大容量时才追加新块。
	public int mPersistentTextGlyphStart;
	public int mPersistentTextGlyphCount;
	public int mPersistentTextGlyphCapacity;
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
