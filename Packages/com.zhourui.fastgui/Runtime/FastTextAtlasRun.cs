using UnityEngine;

// FastText只有在同一段文字真实跨Font/Atlas时才创建该节点。
// 普通单Atlas文字仍然由FastText自身一个RenderElement完成，不经过这里。
[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform))]
public class FastTextAtlasRun : FastRawImage
{
	protected FastText mOwner;
	protected int mRunIndex = -1;
	protected Material mBaseMaterial;
	protected Texture mAtlasTexture;
	public FastText getOwner() { return mOwner; }
	public int getRunIndex() { return mRunIndex; }
	public override bool requiresGeometryRebuildForColor() { return mOwner != null && mOwner.hasRichColor(); }
	public override bool geometryControlsVertexColor() { return true; }
	public override bool requiresGeometryRebuildForMatrixTransform() { return true; }
	public void setOwnerAndRun(FastText owner, int runIndex)
	{
		bool changed = mOwner != owner || mRunIndex != runIndex;
		mOwner = owner;
		mRunIndex = runIndex;
		if (changed)
		{
			markVertexDirty(FastUIDirtyFlags.Geometry);
		}
	}
	public void setRenderSource(Material baseMaterial, Texture atlasTexture)
	{
		if (mBaseMaterial == baseMaterial && mAtlasTexture == atlasTexture)
		{
			return;
		}
		releaseMaterialVariant();
		mBaseMaterial = baseMaterial;
		mAtlasTexture = atlasTexture;
		Material material = FastUITextMaterialVariantCache.acquire(baseMaterial, atlasTexture);
		base.setMaterial(material);
		setTexture(atlasTexture);
		markVertexDirty(FastUIDirtyFlags.Geometry);
	}
	public void releaseRenderSource()
	{
		releaseMaterialVariant();
		base.setMaterial(null);
		setTexture(null);
	}
	public void syncOwnerColor(Color color)
	{
		base.setColor(color);
	}
	public void markRunGeometryDirty()
	{
		markVertexDirty(FastUIDirtyFlags.Geometry);
	}
	public override void buildGeometry(FastUIGeometryBuilder builder, Matrix4x4 canvasWorldToLocal)
	{
		builder.Clear();
		mOwner?.buildRenderRunGeometry(mRunIndex, builder, canvasWorldToLocal);
	}
	protected override void OnDestroy()
	{
		releaseMaterialVariant();
		mOwner = null;
		base.OnDestroy();
	}
	protected void releaseMaterialVariant()
	{
		FastUITextMaterialVariantCache.release(mBaseMaterial, mAtlasTexture, mMaterial);
		mBaseMaterial = null;
		mAtlasTexture = null;
	}
}
