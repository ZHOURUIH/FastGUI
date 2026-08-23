using System;
using UnityEngine;

[Serializable]
public struct FastUIVirtualRawImageQuad
{
	public Vector3 mBottomLeft;
	public Vector3 mTopLeft;
	public Vector3 mTopRight;
	public Vector3 mBottomRight;
	public Rect mUVRect;
	public Color32 mColor;
}

// 多个静态RawImage叶子在删除各自GameObject/RectTransform后，由父RectTransform上的一个逻辑Graphic继续提交。
// 一个Group只合并原Hierarchy中连续、且Material/Texture完全相同的RawImage，因此不会改变Batch边界和覆盖顺序。
[AddComponentMenu("")]
public sealed class FastUIVirtualRawImageGroup : FastUIGraphicElement
{
	[SerializeField] private Texture mTexture;
	[SerializeField] private FastUIVirtualRawImageQuad[] mQuads;
	[SerializeField, HideInInspector] private int mSourceOrder;
	[SerializeField, HideInInspector] private FastUIRenderElement[] mOrderedRenderElements;
	public int getSourceOrder() { return mSourceOrder; }
	public int getQuadCount() { return mQuads != null ? mQuads.Length : 0; }
	public int getOrderedRenderElementCount() { return mOrderedRenderElements != null ? mOrderedRenderElements.Length : 0; }
	public FastUIRenderElement getOrderedRenderElement(int index) { return mOrderedRenderElements != null && (uint)index < (uint)mOrderedRenderElements.Length ? mOrderedRenderElements[index] : null; }
	public void configureOrderOwner(FastUIRenderElement[] orderedElements) { mOrderedRenderElements = orderedElements; }
	public override Texture getRenderTexture() { return mTexture != null ? mTexture : Texture2D.whiteTexture; }
	public override int getSOACompatibilityID() { return FastUIRenderSOACompatibility.VirtualRawImage; }
	public override bool requiresGeometryRebuildForColor() { return true; }
	public override bool geometryControlsVertexColor() { return true; }
	public override bool requiresGeometryRebuildForMatrixTransform() { return false; }
	public void configure(Texture texture, Material material, FastUIVirtualRawImageQuad[] quads, int sourceOrder)
	{
		mTexture = texture;
		mMaterial = material;
		mQuads = quads ?? Array.Empty<FastUIVirtualRawImageQuad>();
		mSourceOrder = sourceOrder;
		mColor = Color.white;
		mCull = false;
		mVisible = true;
	}
	public override void buildGeometry(FastUIGeometryBuilder builder, Matrix4x4 canvasWorldToLocal)
	{
		ensureInit();
		syncLocalTransformCache();
		builder.Clear();
		if (mQuads == null || mQuads.Length == 0)
		{
			return;
		}
		Matrix4x4 matrix = getGeometryLocalToCanvasMatrix(canvasWorldToLocal);
		for (int i = 0; i < mQuads.Length; ++i)
		{
			FastUIVirtualRawImageQuad quad = mQuads[i];
			Rect uv = quad.mUVRect;
			builder.AddQuad(
				matrix.MultiplyPoint3x4(quad.mBottomLeft),
				matrix.MultiplyPoint3x4(quad.mTopLeft),
				matrix.MultiplyPoint3x4(quad.mTopRight),
				matrix.MultiplyPoint3x4(quad.mBottomRight),
				new Vector2(uv.xMin, uv.yMin),
				new Vector2(uv.xMin, uv.yMax),
				new Vector2(uv.xMax, uv.yMax),
				new Vector2(uv.xMax, uv.yMin),
				quad.mColor
			);
		}
	}
}
