using System;
using UnityEngine;

// FastUI最基础的可渲染元素。
// 负责保存单个UI节点的渲染状态，并把Position、Color、UV、Visibility、BatchKey等变化通知给FastCanvas。

[Flags]
public enum FastUIDirtyFlags : byte
{
	None = 0,
	Transform = 1 << 0,
	Geometry = 1 << 1,
	Color = 1 << 2,
	UV = 1 << 3,
	PositionDelta = 1 << 4,
	AllVertex = Transform | Geometry | Color | UV,
}

// FastUI的RawImage数据节点,RectTransform仍然是唯一Transform数据源
// StableVertexSlot规则：只要节点没有Destroy或移出FastCanvas，VertexSlot和已构建顶点数据就一直保留。
// SetActive(false)和enabled=false只改变RenderActive;叶节点setVisible/cull只退化当前GeometryRange对应的Index,父节点setVisible使用Hierarchy Visibility Range
// 真正Destroy/移出Canvas才释放Slot并留下RenderOrder Tombstone
[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform))]
public class FastRawImage : MonoBehaviour
{
	[SerializeField] protected Texture mTexture;
	[SerializeField] protected Material mMaterial;
	[SerializeField] protected Color mColor = Color.white;
	[SerializeField] protected Rect mUVRect = new(0.0f, 0.0f, 1.0f, 1.0f);
	[SerializeField] protected bool mCull;
	[SerializeField] protected bool mVisible = true;
	protected RectTransform mRectTransform;
	protected FastCanvas mCanvas;
	protected int mVertexSlot = -1;
	protected int mRenderOrderIndex = -1;
	protected int mCanvasRenderStart = -1;
	protected int mCanvasRenderCount = 1;
	protected bool mRenderActive;
	protected bool mHasActiveClip;
	protected bool mVertexDirtyQueued;
	protected bool mInitialized;
	protected bool mDirectChildOfCanvas;
	protected bool mCanvasHierarchySuspended;
	private FastUIDirtyFlags mVertexDirtyFlags;
	protected Vector3 mLocalBottomLeft;
	protected Vector3 mLocalTopLeft;
	protected Vector3 mLocalTopRight;
	protected Vector3 mLocalBottomRight;
	protected Vector3 mCachedLocalPosition;
	protected Quaternion mCachedLocalRotation;
	protected Vector3 mCachedLocalScale;
	protected Rect mCachedRect;
	protected Vector3 mPendingLocalPositionDelta;
	protected FastMask mAttachedMask;
	protected FastUIMaskState mMaskState;
	protected Material mMaskRuntimeMaterial;
	protected Material mMaskRuntimeSourceMaterial;
	protected virtual void Awake()
	{
		ensureInit();
		registerCanvas();
	}
	protected virtual void OnEnable()
	{
		ensureInit();
		if (mCanvasHierarchySuspended && mCanvas != null && mVertexSlot >= 0)
		{
			mCanvasHierarchySuspended = false;
			return;
		}
		registerCanvas();
		setRenderActiveState(true);
		refreshChangedDataAfterEnable();
		mAttachedMask?.notifyGraphicActiveChanged();
		refreshMaskStateFromHierarchy();
	}
	protected virtual void OnDisable()
	{
		if (!mInitialized)
		{
			return;
		}
		if (mCanvas != null && !mCanvas.gameObject.activeInHierarchy)
		{
			mCanvasHierarchySuspended = true;
			return;
		}
		setRenderActiveState(false);
		mAttachedMask?.notifyGraphicActiveChanged();
	}
	protected virtual void OnDestroy()
	{
		releaseMaskRuntimeMaterial();
		mAttachedMask?.detachGraphic(this);
		unregisterCanvas();
	}
	protected virtual void OnTransformParentChanged()
	{
		if (!mInitialized)
		{
			return;
		}
		FastCanvas oldCanvas = mCanvas;
		FastCanvas newCanvas = findCanvas();
		if (oldCanvas != newCanvas)
		{
			if (oldCanvas != null)
			{
				oldCanvas.removeVisibilityRoot(mRectTransform);
				oldCanvas.unregister(this);
			}
			mCanvas = newCanvas;
			mVertexSlot = -1;
			mRenderOrderIndex = -1;
			mCanvasRenderStart = -1;
			mCanvasRenderCount = 1;
			refreshDirectChildMode();
			if (mCanvas != null)
			{
				mCanvas.register(this);
				if (!mVisible)
				{
					mCanvas.setVisible(mRectTransform, false);
				}
			}
		}
		else
		{
			refreshDirectChildMode();
			mCanvas?.notifyElementHierarchyOrderChanged(this);
			mCanvas?.notifyElementTransformDirty(this);
		}
		FastMaskUtility.refreshSubtree(transform);
	}
	protected virtual void OnRectTransformDimensionsChange()
	{
		if (!mInitialized)
		{
			return;
		}
		refreshLocalGeometryCache();
		syncLocalTransformCache();
		mCanvas?.notifyElementGeometryDirty(this);
	}
	protected virtual void OnDidApplyAnimationProperties()
	{
		if (!mInitialized)
		{
			return;
		}
		refreshLocalGeometryCache();
		syncLocalTransformCache();
		mCanvas?.notifyElementGeometryDirty(this);
	}
	public RectTransform getRectTransform()
	{
		ensureInit();
		return mRectTransform;
	}
	public FastCanvas getCanvas() { return mCanvas; }
	public Texture getTexture() { return mTexture; }
	public Material getMaterial() { return mMaterial; }
	public Color getColor() { return mColor; }
	public Rect getUVRect() { return mUVRect; }
	public bool isCulled() { return mCull; }
	public bool isRenderActive() { return mRenderActive; }
	public bool syncAfterCanvasHierarchyResume(out bool activeChanged, out bool vertexChanged)
	{
		mCanvasHierarchySuspended = false;
		bool active = isActiveAndEnabled;
		activeChanged = mRenderActive != active;
		mRenderActive = active;
		vertexChanged = active && refreshChangedDataAfterEnable();
		return active;
	}
	public bool getVisible() { return mVisible; }
	public bool hasActiveClip() { return mHasActiveClip; }
	public FastUIMaskState getMaskState() { return mMaskState; }
	public bool hasActiveMask() { return mMaskState.mMode != FastUIMaskMaterialMode.None; }
	public FastMask getAttachedMask() { return mAttachedMask; }
	public void setAttachedMask(FastMask mask)
	{
		mAttachedMask = mask;
		refreshMaskStateFromHierarchy();
	}
	public void clearAttachedMask(FastMask mask)
	{
		if (mAttachedMask != mask)
		{
			return;
		}
		mAttachedMask = null;
		refreshMaskStateFromHierarchy();
	}
	public virtual void refreshMaskStateFromHierarchy()
	{
		FastUIMaskState state = FastMaskUtility.calculateState(this);
		setMaskState(state);
	}
	public void setMaskState(FastUIMaskState state)
	{
		if (mMaskState == state)
		{
			return;
		}
		bool oldBarrier = isStencilBarrierState(mMaskState);
		bool newBarrier = isStencilBarrierState(state);
		releaseMaskRuntimeMaterial();
		mMaskState = state;
		mCanvas?.notifyElementBatchChanged(this);
		if (oldBarrier != newBarrier)
		{
			mCanvas?.notifyStencilBarrierChanged();
		}
	}
	private bool isStencilBarrierState(FastUIMaskState state)
	{
		return state.mMode == FastUIMaskMaterialMode.Writer || state.mMode == FastUIMaskMaterialMode.Pop;
	}
	public virtual bool requiresGeometryRebuildForColor() { return false; }
	public virtual bool geometryControlsVertexColor() { return false; }
	public virtual bool requiresGeometryRebuildForMatrixTransform() { return false; }
	public void setHasActiveClip(bool hasClip) { mHasActiveClip = hasClip; }
	public int getVertexSlot() { return mVertexSlot; }
	public int getRenderOrderIndex() { return mRenderOrderIndex; }
	public int getCanvasRenderStart() { return mCanvasRenderStart; }
	public int getCanvasRenderCount() { return mCanvasRenderCount; }
	public FastUIDirtyFlags getVertexDirtyFlags() { return mVertexDirtyFlags; }
	public bool isVertexDirtyQueued() { return mVertexDirtyQueued; }
	public void setTexture(Texture texture)
	{
		if (mTexture == texture)
		{
			return;
		}
		mTexture = texture;
		mCanvas?.notifyElementBatchChanged(this);
		mAttachedMask?.notifyGraphicBatchChanged();
	}
	public virtual void setMaterial(Material material)
	{
		if (mMaterial == material)
		{
			return;
		}
		releaseMaskRuntimeMaterial();
		mMaterial = material;
		mCanvas?.notifyElementBatchChanged(this);
		mAttachedMask?.notifyGraphicBatchChanged();
	}
	public virtual void setColor(Color color)
	{
		if (mColor == color)
		{
			return;
		}
		mColor = color;
		markVertexDirty(FastUIDirtyFlags.Color);
		mAttachedMask?.notifyGraphicColorChanged();
	}
	public virtual void setAlpha(float alpha)
	{
		if (Mathf.Approximately(mColor.a, alpha))
		{
			return;
		}
		mColor.a = alpha;
		markVertexDirty(FastUIDirtyFlags.Color);
		mAttachedMask?.notifyGraphicColorChanged();
	}
	public float getAlpha() { return mColor.a; }
	public void setUVRect(Rect uvRect)
	{
		if (mUVRect == uvRect)
		{
			return;
		}
		mUVRect = uvRect;
		markVertexDirty(FastUIDirtyFlags.UV);
		mAttachedMask?.notifyGraphicGeometryChanged();
	}
	public virtual void cull(bool cull)
	{
		if (mCull == cull)
		{
			return;
		}
		mCull = cull;
		mCanvas?.notifyElementCullChanged(this);
		mAttachedMask?.notifyGraphicCullChanged();
	}
	public virtual void setVisible(bool visible)
	{
		if (mVisible == visible)
		{
			return;
		}
		bool oldVisible = mVisible;
		mVisible = visible;
		mCanvas?.notifyElementVisibleChanged(this, oldVisible, visible);
	}
	public void setLocalPosition(Vector3 position)
	{
		ensureInit();
		Vector3 oldPosition = mCachedLocalPosition;
		if (oldPosition == position)
		{
			return;
		}
		mRectTransform.localPosition = position;
		mCachedLocalPosition = position;
		if (mCanvas != null)
		{
			mCanvas.notifyElementPositionDeltaFast(this, mVertexSlot, mCanvasRenderCount, position - oldPosition);
		}
	}
	public void setAnchoredPosition(Vector2 position)
	{
		ensureInit();
		if (mRectTransform.anchoredPosition == position)
		{
			return;
		}
		Vector3 oldLocalPosition = mRectTransform.localPosition;
		mRectTransform.anchoredPosition = position;
		Vector3 newLocalPosition = mRectTransform.localPosition;
		mCachedLocalPosition = newLocalPosition;
		if (mCanvas != null)
		{
			mCanvas.notifyElementPositionDeltaFast(this, mVertexSlot, mCanvasRenderCount, newLocalPosition - oldLocalPosition);
		}
	}
	public void setLocalScale(Vector3 scale)
	{
		ensureInit();
		if (mRectTransform.localScale == scale)
		{
			return;
		}
		Matrix4x4 oldLocalToWorld = mRectTransform.localToWorldMatrix;
		mRectTransform.localScale = scale;
		mCachedLocalScale = scale;
		mCanvas?.notifyElementTransformMatrixChanged(this, oldLocalToWorld, mRectTransform.localToWorldMatrix);
	}
	public void setLocalRotation(Quaternion rotation)
	{
		ensureInit();
		if (mRectTransform.localRotation == rotation)
		{
			return;
		}
		Matrix4x4 oldLocalToWorld = mRectTransform.localToWorldMatrix;
		mRectTransform.localRotation = rotation;
		mCachedLocalRotation = rotation;
		mCanvas?.notifyElementTransformMatrixChanged(this, oldLocalToWorld, mRectTransform.localToWorldMatrix);
	}
	public void setPivot(Vector2 pivot)
	{
		ensureInit();
		if (mRectTransform.pivot == pivot)
		{
			return;
		}
		mRectTransform.pivot = pivot;
		refreshLocalGeometryCache();
		syncLocalTransformCache();
		mCanvas?.notifyElementGeometryDirty(this);
	}
	public void setSize(Vector2 size)
	{
		ensureInit();
		if (mRectTransform.rect.size == size)
		{
			return;
		}
		Vector2 parentSize = Vector2.zero;
		if (mRectTransform.parent is RectTransform parentRect)
		{
			parentSize = parentRect.rect.size;
		}
		Vector2 anchorRange = mRectTransform.anchorMax - mRectTransform.anchorMin;
		Vector2 anchorSize = new(parentSize.x * anchorRange.x, parentSize.y * anchorRange.y);
		mRectTransform.sizeDelta = size - anchorSize;
		refreshLocalGeometryCache();
		mCanvas?.notifyElementGeometryDirty(this);
	}
	public Vector2 getSize()
	{
		ensureInit();
		return mRectTransform.rect.size;
	}
	public void notifyTransformChanged()
	{
		ensureInit();
		syncLocalTransformCache();
		mCanvas?.notifyElementTransformDirty(this);
	}
	public void notifyTransformMatrixChanged(Matrix4x4 oldLocalToWorld)
	{
		ensureInit();
		syncLocalTransformCache();
		mCanvas?.notifyElementTransformMatrixChanged(this, oldLocalToWorld, mRectTransform.localToWorldMatrix);
	}
	public void notifyPositionChanged(Vector3 oldLocalPosition)
	{
		ensureInit();
		Vector3 newLocalPosition = mRectTransform.localPosition;
		mCachedLocalPosition = newLocalPosition;
		if (mCanvas != null)
		{
			mCanvas.notifyElementPositionDeltaFast(this, mVertexSlot, mCanvasRenderCount, newLocalPosition - oldLocalPosition);
		}
	}
	public void notifyGeometryChanged()
	{
		ensureInit();
		refreshLocalGeometryCache();
		syncLocalTransformCache();
		mCanvas?.notifyElementGeometryDirty(this);
	}
	public void notifyHierarchyChanged()
	{
		mCanvas?.notifyElementHierarchyOrderChanged(this);
	}
	public void setSiblingIndex(int index)
	{
		if (transform.GetSiblingIndex() == index)
		{
			return;
		}
		transform.SetSiblingIndex(index);
		mCanvas?.notifyElementHierarchyOrderChanged(this);
	}
	public void setAsFirstSibling()
	{
		if (transform.GetSiblingIndex() == 0)
		{
			return;
		}
		transform.SetAsFirstSibling();
		mCanvas?.notifyElementHierarchyOrderChanged(this);
	}
	public void setAsLastSibling()
	{
		Transform parent = transform.parent;
		if (parent == null || transform.GetSiblingIndex() == parent.childCount - 1)
		{
			return;
		}
		transform.SetAsLastSibling();
		mCanvas?.notifyElementHierarchyOrderChanged(this);
	}
	public void refreshCanvas()
	{
		ensureInit();
		registerCanvas();
	}
	public virtual Texture getRenderTexture() { return mTexture != null ? mTexture : Texture2D.whiteTexture; }
	public virtual Material getSourceRenderMaterial(Material defaultMaterial)
	{
		return mMaterial != null ? mMaterial : defaultMaterial;
	}
	public virtual Material getRenderMaterial(Material defaultMaterial)
	{
		Material sourceMaterial = getSourceRenderMaterial(defaultMaterial);
		if (mMaskState.mMode == FastUIMaskMaterialMode.None || sourceMaterial == null)
		{
			releaseMaskRuntimeMaterial();
			return sourceMaterial;
		}
		if (mMaskRuntimeMaterial != null && mMaskRuntimeSourceMaterial == sourceMaterial)
		{
			return mMaskRuntimeMaterial;
		}
		releaseMaskRuntimeMaterial();
		mMaskRuntimeSourceMaterial = sourceMaterial;
		mMaskRuntimeMaterial = FastUIMaskMaterialCache.acquire(sourceMaterial, mMaskState);
		return mMaskRuntimeMaterial != null ? mMaskRuntimeMaterial : sourceMaterial;
	}
	public void notifyRenderMaterialPropertiesChanged()
	{
		Material sourceMaterial = mMaterial != null ? mMaterial : mCanvas?.getDefaultMaterial();
		FastUIMaskMaterialCache.refresh(sourceMaterial);
		releaseMaskRuntimeMaterial();
		mCanvas?.notifyElementBatchChanged(this);
		mAttachedMask?.notifyGraphicBatchChanged();
	}
	// 构建当前元素完整几何。默认RawImage固定一个Quad；FastImage可以覆写为多Quad。
	// 输出位置已经转换到Canvas局部空间，VertexStream只负责把连续数据写入GeometryRange。
	public virtual void buildGeometry(FastUIGeometryBuilder builder, Matrix4x4 canvasWorldToLocal)
	{
		ensureInit();
		refreshLocalGeometryCache();
		syncLocalTransformCache();
		builder.Clear();
		calculatePositionVertices(canvasWorldToLocal, out Vector3 bottomLeft, out Vector3 topLeft, out Vector3 topRight, out Vector3 bottomRight);
		float uvLeft = mUVRect.x;
		float uvBottom = mUVRect.y;
		float uvRight = mUVRect.x + mUVRect.width;
		float uvTop = mUVRect.y + mUVRect.height;
		builder.AddQuad(
			bottomLeft,
			topLeft,
			topRight,
			bottomRight,
			new Vector2(uvLeft, uvBottom),
			new Vector2(uvLeft, uvTop),
			new Vector2(uvRight, uvTop),
			new Vector2(uvRight, uvBottom)
		);
	}
	public void setVertexSlot(int slot) { mVertexSlot = slot; }
	public void setRenderOrderIndex(int index) { mRenderOrderIndex = index; }
	public void setCanvasRenderRange(int renderStart, int renderCount)
	{
		mCanvasRenderStart = renderStart;
		mCanvasRenderCount = renderCount;
	}
	public bool tryAccumulateQueuedPositionDeltaFast(Vector3 delta)
	{
		if (!mVertexDirtyQueued || (mVertexDirtyFlags & FastUIDirtyFlags.PositionDelta) == 0 ||
			(mVertexDirtyFlags & (FastUIDirtyFlags.Transform | FastUIDirtyFlags.Geometry)) != 0)
		{
			return false;
		}
		mPendingLocalPositionDelta += delta;
		return true;
	}
	public bool queuePositionDeltaDirtyFast(Vector3 delta, out bool firstPositionDelta)
	{
		firstPositionDelta = (mVertexDirtyFlags & FastUIDirtyFlags.PositionDelta) == 0;
		mPendingLocalPositionDelta += delta;
		mVertexDirtyFlags |= FastUIDirtyFlags.PositionDelta;
		if (mVertexDirtyQueued)
		{
			return false;
		}
		mVertexDirtyQueued = true;
		return true;
	}
	public void addVertexDirtyFlags(FastUIDirtyFlags flags)
	{
		mVertexDirtyFlags |= flags;
		if ((flags & FastUIDirtyFlags.Geometry) != 0)
		{
			mAttachedMask?.notifyGraphicGeometryChanged();
		}
	}
	public void addPendingLocalPositionDelta(Vector3 delta)
	{
		mPendingLocalPositionDelta += delta;
	}
	public Vector3 getPendingLocalPositionDelta() { return mPendingLocalPositionDelta; }
	public void clearPendingLocalPositionDelta() { mPendingLocalPositionDelta = Vector3.zero; }
	public void setVertexDirtyQueued(bool queued) { mVertexDirtyQueued = queued; }
	public void clearVertexDirtyState()
	{
		mVertexDirtyFlags = FastUIDirtyFlags.None;
		mVertexDirtyQueued = false;
		mPendingLocalPositionDelta = Vector3.zero;
	}
	public void buildVertexStreams(Matrix4x4 canvasWorldToLocal, Vector3[] positions, Color32[] colors, Vector2[] uvs, int vertexStart)
	{
		ensureInit();
		refreshLocalGeometryCache();
		syncLocalTransformCache();
		updatePositionVertices(canvasWorldToLocal, positions, vertexStart);
		updateColorVertices(colors, vertexStart);
		updateUVVertices(uvs, vertexStart);
	}
	public void updateVertexStreams(
		Matrix4x4 canvasWorldToLocal,
		Vector3[] positions,
		Color32[] colors,
		Vector2[] uvs,
		int vertexStart,
		FastUIDirtyFlags flags
	)
	{
		if ((flags & (FastUIDirtyFlags.Transform | FastUIDirtyFlags.Geometry)) != 0)
		{
			updatePositionVertices(canvasWorldToLocal, positions, vertexStart);
		}
		if ((flags & FastUIDirtyFlags.Color) != 0)
		{
			updateColorVertices(colors, vertexStart);
		}
		if ((flags & FastUIDirtyFlags.UV) != 0)
		{
			updateUVVertices(uvs, vertexStart);
		}
	}
	public void refreshTransformCacheFromHierarchyChange()
	{
		syncLocalTransformCache();
		refreshDirectChildMode();
	}
	public void refreshPositionCacheFromExternalChange() { mCachedLocalPosition = mRectTransform.localPosition; }
	public void refreshTransformCacheFromExternalChange()
	{
		syncLocalTransformCache();
	}
	public void getPositionVertices(
		Matrix4x4 canvasWorldToLocal,
		out Vector3 bottomLeft,
		out Vector3 topLeft,
		out Vector3 topRight,
		out Vector3 bottomRight
	)
	{
		ensureInit();
		calculatePositionVertices(canvasWorldToLocal, out bottomLeft, out topLeft, out topRight, out bottomRight);
	}
	protected void updatePositionVertices(Matrix4x4 canvasWorldToLocal, Vector3[] positions, int vertexStart)
	{
		calculatePositionVertices(canvasWorldToLocal, out Vector3 bottomLeft, out Vector3 topLeft, out Vector3 topRight, out Vector3 bottomRight);
		positions[vertexStart + 0] = bottomLeft;
		positions[vertexStart + 1] = topLeft;
		positions[vertexStart + 2] = topRight;
		positions[vertexStart + 3] = bottomRight;
	}
	protected void calculatePositionVertices(
		Matrix4x4 canvasWorldToLocal,
		out Vector3 bottomLeft,
		out Vector3 topLeft,
		out Vector3 topRight,
		out Vector3 bottomRight
	)
	{
		if (mDirectChildOfCanvas)
		{
			if (mCachedLocalRotation == Quaternion.identity && mCachedLocalScale == Vector3.one)
			{
				bottomLeft = mLocalBottomLeft + mCachedLocalPosition;
				topLeft = mLocalTopLeft + mCachedLocalPosition;
				topRight = mLocalTopRight + mCachedLocalPosition;
				bottomRight = mLocalBottomRight + mCachedLocalPosition;
			}
			else
			{
				bottomLeft = transformLocalPoint(mLocalBottomLeft);
				topLeft = transformLocalPoint(mLocalTopLeft);
				topRight = transformLocalPoint(mLocalTopRight);
				bottomRight = transformLocalPoint(mLocalBottomRight);
			}
		}
		else
		{
			Matrix4x4 matrix = canvasWorldToLocal * mRectTransform.localToWorldMatrix;
			bottomLeft = matrix.MultiplyPoint3x4(mLocalBottomLeft);
			topLeft = matrix.MultiplyPoint3x4(mLocalTopLeft);
			topRight = matrix.MultiplyPoint3x4(mLocalTopRight);
			bottomRight = matrix.MultiplyPoint3x4(mLocalBottomRight);
		}
	}
	protected void updateColorVertices(Color32[] colors, int vertexStart)
	{
		Color32 color = mColor;
		colors[vertexStart + 0] = color;
		colors[vertexStart + 1] = color;
		colors[vertexStart + 2] = color;
		colors[vertexStart + 3] = color;
	}
	protected void updateUVVertices(Vector2[] uvs, int vertexStart)
	{
		float uvLeft = mUVRect.x;
		float uvBottom = mUVRect.y;
		float uvRight = mUVRect.x + mUVRect.width;
		float uvTop = mUVRect.y + mUVRect.height;
		uvs[vertexStart + 0] = new Vector2(uvLeft, uvBottom);
		uvs[vertexStart + 1] = new Vector2(uvLeft, uvTop);
		uvs[vertexStart + 2] = new Vector2(uvRight, uvTop);
		uvs[vertexStart + 3] = new Vector2(uvRight, uvBottom);
	}
	// 把任意局部几何点转换到Canvas局部空间。
	// 直接子节点继续保留平移/缓存TRS快速路径，复杂层级才读取localToWorldMatrix。
	protected Vector3 transformGeometryPoint(Matrix4x4 canvasWorldToLocal, Vector3 localPoint)
	{
		if (mDirectChildOfCanvas)
		{
			if (mCachedLocalRotation == Quaternion.identity && mCachedLocalScale == Vector3.one)
			{
				return localPoint + mCachedLocalPosition;
			}
			return transformLocalPoint(localPoint);
		}
		Matrix4x4 matrix = canvasWorldToLocal * mRectTransform.localToWorldMatrix;
		return matrix.MultiplyPoint3x4(localPoint);
	}
	protected Vector3 transformLocalPoint(Vector3 point)
	{
		Vector3 scaled = new(point.x * mCachedLocalScale.x, point.y * mCachedLocalScale.y, point.z * mCachedLocalScale.z);
		return mCachedLocalPosition + mCachedLocalRotation * scaled;
	}
	protected virtual void refreshLocalGeometryCache()
	{
		Rect rect = mRectTransform.rect;
		mCachedRect = rect;
		mLocalBottomLeft = new Vector3(rect.xMin, rect.yMin, 0.0f);
		mLocalTopLeft = new Vector3(rect.xMin, rect.yMax, 0.0f);
		mLocalTopRight = new Vector3(rect.xMax, rect.yMax, 0.0f);
		mLocalBottomRight = new Vector3(rect.xMax, rect.yMin, 0.0f);
	}
	protected void syncLocalTransformCache()
	{
		mCachedLocalPosition = mRectTransform.localPosition;
		mCachedLocalRotation = mRectTransform.localRotation;
		mCachedLocalScale = mRectTransform.localScale;
	}
	protected void markVertexDirty(FastUIDirtyFlags flags)
	{
		mCanvas?.markElementDirty(this, flags);
	}
	protected void setRenderActiveState(bool active)
	{
		if (mRenderActive == active)
		{
			return;
		}
		bool oldActive = mRenderActive;
		mRenderActive = active;
		mCanvas?.notifyElementActiveChanged(this, oldActive, active);
	}
	protected bool refreshChangedDataAfterEnable()
	{
		if (mRectTransform == null || mCanvas == null || mVertexSlot < 0)
		{
			return false;
		}
		FastUIDirtyFlags flags = FastUIDirtyFlags.None;
		if (mCachedLocalPosition != mRectTransform.localPosition || mCachedLocalRotation != mRectTransform.localRotation ||
			mCachedLocalScale != mRectTransform.localScale)
		{
			flags |= FastUIDirtyFlags.Transform;
		}
		if (mCachedRect != mRectTransform.rect)
		{
			flags |= FastUIDirtyFlags.Geometry | FastUIDirtyFlags.Transform;
		}
		if (flags == FastUIDirtyFlags.None)
		{
			return false;
		}
		refreshLocalGeometryCache();
		syncLocalTransformCache();
		mCanvas.markElementDirty(this, flags);
		return true;
	}
	protected void registerCanvas()
	{
		FastCanvas canvas = findCanvas();
		if (mCanvas == canvas)
		{
			refreshDirectChildMode();
			if (mCanvas != null && mVertexSlot < 0)
			{
				mCanvas.register(this);
				if (!mVisible)
				{
					mCanvas.setVisible(mRectTransform, false);
				}
			}
			return;
		}
		if (mCanvas != null)
		{
			mCanvas.removeVisibilityRoot(mRectTransform);
			mCanvas.unregister(this);
		}
		mCanvas = canvas;
		mCanvasHierarchySuspended = false;
		mVertexSlot = -1;
		mRenderOrderIndex = -1;
		mCanvasRenderStart = -1;
		mCanvasRenderCount = 1;
		refreshDirectChildMode();
		if (mCanvas != null)
		{
			mCanvas.register(this);
			if (!mVisible)
			{
				mCanvas.setVisible(mRectTransform, false);
			}
		}
	}
	protected void unregisterCanvas()
	{
		if (mCanvas == null)
		{
			return;
		}
		FastCanvas canvas = mCanvas;
		mCanvas = null;
		mCanvasHierarchySuspended = false;
		canvas.removeVisibilityRoot(mRectTransform);
		canvas.unregister(this);
		mVertexSlot = -1;
		mRenderOrderIndex = -1;
		mCanvasRenderStart = -1;
		mCanvasRenderCount = 1;
		mVertexDirtyFlags = FastUIDirtyFlags.None;
		mVertexDirtyQueued = false;
		mDirectChildOfCanvas = false;
	}
	protected FastCanvas findCanvas()
	{
		Transform cur = transform.parent;
		while (cur != null)
		{
			if (cur.TryGetComponent(out FastCanvas canvas))
			{
				return canvas;
			}
			cur = cur.parent;
		}
		return null;
	}
	protected void refreshDirectChildMode()
	{
		mDirectChildOfCanvas = mCanvas != null && mRectTransform != null && mRectTransform.parent == mCanvas.transform;
	}
	protected void releaseMaskRuntimeMaterial()
	{
		if (mMaskRuntimeMaterial != null && mMaskRuntimeSourceMaterial != null)
		{
			FastUIMaskMaterialCache.release(mMaskRuntimeSourceMaterial, mMaskState, mMaskRuntimeMaterial);
		}
		mMaskRuntimeMaterial = null;
		mMaskRuntimeSourceMaterial = null;
	}
	protected void ensureInit()
	{
		if (mInitialized)
		{
			return;
		}
		mRectTransform = GetComponent<RectTransform>();
		refreshLocalGeometryCache();
		syncLocalTransformCache();
		mRenderActive = isActiveAndEnabled;
		mInitialized = true;
		refreshDirectChildMode();
	}
}
