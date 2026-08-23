using UnityEngine;

// SOA只比较显式兼容ID，不依赖具体C#继承类型。
// 兼容ID表达的是“这个Hierarchy Role能否按相同渲染/几何语义组成SOA Lane”，不是类名。
public static class FastUIRenderSOACompatibility
{
	public const int RawImage = 1;
	public const int Image = 2;
	public const int Text = 3;
	public const int TextAtlasRun = 4;
	public const int InputFieldSelection = 5;
	public const int ClipStencil = 6;
	public const int MaskPop = 7;
	public const int VirtualRawImage = 8;
}

// FastCanvas可渲染节点的统一抽象。
// Canvas只依赖RenderElement契约；Graphic公共状态位于FastUIGraphicElement，RawImage专属Texture/UV不允许泄漏到这里。
// 高频数值状态继续驻留EasyECS，本类型只保留Unity对象边界和无法Burst化的几何重建入口。
public abstract class FastUIRenderElement : MonoBehaviour
{
	[SerializeField, HideInInspector] private FastUIVirtualRawImageGroup mVirtualizedOrderOwner;
	public FastUIVirtualRawImageGroup getVirtualizedOrderOwner() { return mVirtualizedOrderOwner; }
	public void setVirtualizedOrderOwner(FastUIVirtualRawImageGroup owner) { mVirtualizedOrderOwner = owner; }
	public abstract RectTransform getRectTransform();
	public abstract FastCanvas getCanvas();
	public abstract Color getColor();
	public abstract bool isRenderActive();
	public abstract bool getVisible();
	public abstract bool isCulled();
	public abstract Texture getRenderTexture();
	public abstract Material getRenderMaterial(Material defaultMaterial);
	public abstract bool isStencilBarrier();
	public abstract int getSOACompatibilityID();
	public virtual string getSOACompatibilityName() { return GetType().Name; }
	public abstract bool syncAfterCanvasHierarchyResume(out bool activeChanged, out bool vertexChanged);
	public abstract bool requiresGeometryRebuildForColor();
	public abstract bool geometryControlsVertexColor();
	public abstract bool requiresGeometryRebuildForMatrixTransform();
	public abstract int getVertexSlot();
	public abstract int getRenderOrderIndex();
	public abstract int getCanvasRenderStart();
	public abstract int getCanvasRenderCount();
	public abstract void setVertexSlot(int slot);
	public abstract void setRenderOrderIndex(int index);
	public abstract void setCanvasRenderRange(int renderStart, int renderCount);
	public abstract void refreshCanvas();
	// matrix参数在RenderOrigin启用后表示World->当前RenderRoot局部几何空间；对外Canvas坐标语义由FastCanvas/FastUIMeshRenderer统一还原。
	public abstract void buildGeometry(FastUIGeometryBuilder builder, Matrix4x4 canvasWorldToLocal);
	public abstract void notifyAttachedMaskGeometryChanged();
	public abstract void refreshTransformCacheFromHierarchyChange();
	public abstract void refreshPositionCacheFromExternalChange();
	public abstract void refreshTransformCacheFromExternalChange();
	// 只有RawImage这类“整个GeometryRange统一使用一个UV Rect”的元素才返回True。
	// 复杂Image/Text的UV由Geometry Builder生成，不能伪装成RawImage的UV快速更新。
	public virtual bool tryGetSimpleUVRect(out Rect uvRect) { uvRect = default; return false; }
	// 固定单Quad元素在Rect/Transform变化时可直接更新Position Stream，跳过GeometryBuilder以及Color/UV重复拷贝。
	// 只有几何拓扑始终为4顶点且Geometry变化不会改变UV/Color语义的元素才允许返回True。
	public virtual bool tryGetSimpleQuadPositionGeometry(Matrix4x4 canvasWorldToLocal, out Vector3 bottomLeft, out Vector3 topLeft, out Vector3 topRight, out Vector3 bottomRight)
	{
		bottomLeft = default;
		topLeft = default;
		topRight = default;
		bottomRight = default;
		return false;
	}
	public virtual bool requiresTMPVertexLayout() { return false; }
}
