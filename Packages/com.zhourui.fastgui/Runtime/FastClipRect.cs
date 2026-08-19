using UnityEngine;

// FastGUI层级裁剪组件。
// 裁剪通过Stencil实现，后代元素保持原始Geometry；父节点滚动/平移继续走PositionDelta FastPath，不再做CPU几何裁剪。
[DefaultExecutionOrder(-100)]
[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform))]
public class FastClipRect : MonoBehaviour
{
	[SerializeField] protected Vector4 mPadding;
	protected RectTransform mRectTransform;
	protected FastCanvas mCanvas;
	protected FastClipStencilGraphic mWriterGraphic;
	protected FastClipStencilGraphic mPopGraphic;
	protected Rect mCachedRect;
	protected Matrix4x4 mCachedLocalToWorld;
	protected Vector4 mCachedPadding;
	protected bool mInitialized;
	protected bool mChangingChildren;
	protected int mReportedDepth = -1;
	protected void Awake()
	{
		ensureInit();
		refreshCanvas();
		ensureStencilGraphics();
		cacheState();
		refreshStencilStates();
	}
	protected void OnEnable()
	{
		ensureInit();
		refreshCanvas();
		ensureStencilGraphics();
		cacheState();
		refreshStencilStates();
	}
	protected void OnDisable()
	{
		setStencilGraphicsActive(false);
		unregisterCanvas();
	}
	protected void OnDestroy()
	{
		setStencilGraphicsActive(false);
		unregisterCanvas();
		destroyStencilGraphics();
	}
	protected void OnTransformParentChanged()
	{
		if (!mInitialized)
		{
			return;
		}
		FastCanvas oldCanvas = mCanvas;
		refreshCanvas();
		cacheState();
		refreshStencilStates();
		if (mCanvas != null && oldCanvas == mCanvas && !TryGetComponent<FastRawImage>(out _))
		{
			mCanvas.notifyTransformHierarchyOrderChanged(mRectTransform);
		}
	}
	protected void OnTransformChildrenChanged()
	{
		if (mChangingChildren || !isActiveAndEnabled)
		{
			return;
		}
		ensureStencilGraphics();
		keepStencilOrder();
		mCanvas?.markClipStructureDirty();
	}
	protected void OnRectTransformDimensionsChange()
	{
		if (!mInitialized)
		{
			return;
		}
		cacheState();
		notifyStencilGeometryChanged();
	}
	protected void OnDidApplyAnimationProperties()
	{
		if (!mInitialized)
		{
			return;
		}
		cacheState();
		notifyStencilGeometryChanged();
	}
	// 外部直接修改RectTransform时只更新Mask自己的Writer/Pop Geometry，后代顶点不再因为Clip变化重建。
	protected void LateUpdate()
	{
		if (!mInitialized || mCanvas == null)
		{
			return;
		}
		Rect rect = mRectTransform.rect;
		Matrix4x4 matrix = mRectTransform.localToWorldMatrix;
		if (rect == mCachedRect && matrix == mCachedLocalToWorld && mPadding == mCachedPadding)
		{
			return;
		}
		mCachedRect = rect;
		mCachedLocalToWorld = matrix;
		mCachedPadding = mPadding;
		notifyStencilGeometryChanged();
	}
	public RectTransform getRectTransform() { ensureInit(); return mRectTransform; }
	public FastCanvas getCanvas() { return mCanvas; }
	public Vector4 getPadding() { return mPadding; }
	public FastClipStencilGraphic getWriterGraphic() { return mWriterGraphic; }
	public FastClipStencilGraphic getPopGraphic() { return mPopGraphic; }
	public void setPadding(Vector4 padding)
	{
		if (mPadding == padding)
		{
			return;
		}
		mPadding = padding;
		mCachedPadding = padding;
		notifyStencilGeometryChanged();
	}
	// Padding顺序固定为Left/Bottom/Right/Top，正值表示向内收缩Stencil Writer Geometry。
	public Rect getClipRect()
	{
		ensureInit();
		Rect rect = mRectTransform.rect;
		float xMin = rect.xMin + mPadding.x;
		float yMin = rect.yMin + mPadding.y;
		float xMax = rect.xMax - mPadding.z;
		float yMax = rect.yMax - mPadding.w;
		if (xMax <= xMin || yMax <= yMin)
		{
			return new Rect(xMin, yMin, 0.0f, 0.0f);
		}
		return Rect.MinMaxRect(xMin, yMin, xMax, yMax);
	}
	public int getDepth() { return FastMaskUtility.countActiveMasks(transform.parent, mCanvas); }
	public bool isClipActiveForCanvas(FastCanvas canvas)
	{
		return canvas != null && isActiveAndEnabled && mCanvas == canvas && getDepth() < FastMaskUtility.MAX_MASK_DEPTH;
	}
	public void refreshCanvas()
	{
		ensureInit();
		FastCanvas canvas = findCanvas();
		if (mCanvas == canvas)
		{
			if (mCanvas != null && isActiveAndEnabled)
			{
				mCanvas.registerClipRect(this);
			}
			refreshStencilGraphicCanvases();
			return;
		}
		unregisterCanvas();
		mCanvas = canvas;
		if (mCanvas != null && isActiveAndEnabled)
		{
			mCanvas.registerClipRect(this);
		}
		refreshStencilGraphicCanvases();
	}
	public void notifyClipChanged()
	{
		ensureInit();
		cacheState();
		notifyStencilGeometryChanged();
	}
	public void notifyStencilGeometryChanged()
	{
		mWriterGraphic?.notifySourceGeometryChanged();
		mPopGraphic?.notifySourceGeometryChanged();
	}
	public void refreshStencilStates()
	{
		if (!isActiveAndEnabled || mCanvas == null)
		{
			setStencilGraphicsActive(false);
			return;
		}
		ensureStencilGraphics();
		int parentDepth = getDepth();
		if (parentDepth >= FastMaskUtility.MAX_MASK_DEPTH)
		{
			reportDepthOverflow(parentDepth + 1);
			setStencilGraphicsActive(false);
			mCanvas.markClipStructureDirty();
			return;
		}
		mWriterGraphic.setStencilState(FastUIMaskState.writer(parentDepth, false));
		mPopGraphic.setStencilState(FastUIMaskState.pop(parentDepth));
		setStencilGraphicsActive(true);
		keepStencilOrder();
		mCanvas.markClipStructureDirty();
	}
	public void reportDepthOverflow(int depth)
	{
		if (mReportedDepth == depth)
		{
			return;
		}
		mReportedDepth = depth;
		Debug.LogError("[FastClipRect] Stencil最多支持" + FastMaskUtility.MAX_MASK_DEPTH + "层嵌套,当前深度:" + depth + ",节点:" + name);
	}
	protected FastCanvas findCanvas()
	{
		Transform current = transform;
		while (current != null)
		{
			if (current.TryGetComponent(out FastCanvas canvas))
			{
				return canvas;
			}
			current = current.parent;
		}
		return null;
	}
	protected void unregisterCanvas()
	{
		if (mCanvas == null)
		{
			return;
		}
		FastCanvas canvas = mCanvas;
		mCanvas = null;
		canvas.unregisterClipRect(this);
	}
	protected void ensureInit()
	{
		if (mInitialized)
		{
			return;
		}
		mRectTransform = GetComponent<RectTransform>();
		mInitialized = true;
	}
	protected void refreshStencilGraphicCanvases()
	{
		if (mWriterGraphic != null && mWriterGraphic.gameObject.activeInHierarchy)
		{
			mWriterGraphic.refreshCanvas();
		}
		if (mPopGraphic != null && mPopGraphic.gameObject.activeInHierarchy)
		{
			mPopGraphic.refreshCanvas();
		}
	}
	protected void ensureStencilGraphics()
	{
		if (mWriterGraphic == null)
		{
			mWriterGraphic = createStencilGraphic("__FastClipStencilWriter", true);
		}
		if (mPopGraphic == null)
		{
			mPopGraphic = createStencilGraphic("__FastClipStencilPop", false);
		}
		keepStencilOrder();
	}
	protected FastClipStencilGraphic createStencilGraphic(string objectName, bool writer)
	{
		mChangingChildren = true;
		GameObject graphicObject = new(objectName, typeof(RectTransform));
		graphicObject.hideFlags = HideFlags.HideAndDontSave;
		graphicObject.SetActive(false);
		RectTransform rect = (RectTransform)graphicObject.transform;
		rect.SetParent(transform, false);
		rect.anchorMin = Vector2.zero;
		rect.anchorMax = Vector2.one;
		rect.pivot = new Vector2(0.5f, 0.5f);
		rect.sizeDelta = Vector2.zero;
		rect.anchoredPosition = Vector2.zero;
		rect.localPosition = Vector3.zero;
		rect.localRotation = Quaternion.identity;
		rect.localScale = Vector3.one;
		FastClipStencilGraphic graphic = graphicObject.AddComponent<FastClipStencilGraphic>();
		graphic.setSource(this, writer);
		mChangingChildren = false;
		return graphic;
	}
	protected void keepStencilOrder()
	{
		if (mWriterGraphic == null || mPopGraphic == null)
		{
			return;
		}
		mChangingChildren = true;
		Transform writerTransform = mWriterGraphic.transform;
		Transform popTransform = mPopGraphic.transform;
		if (writerTransform.GetSiblingIndex() != 0)
		{
			writerTransform.SetAsFirstSibling();
			mWriterGraphic.notifyHierarchyChanged();
		}
		if (popTransform.GetSiblingIndex() != transform.childCount - 1)
		{
			popTransform.SetAsLastSibling();
			mPopGraphic.notifyHierarchyChanged();
		}
		mChangingChildren = false;
	}
	protected void setStencilGraphicsActive(bool active)
	{
		if (mWriterGraphic != null && mWriterGraphic.gameObject.activeSelf != active)
		{
			mWriterGraphic.gameObject.SetActive(active);
		}
		if (mPopGraphic != null && mPopGraphic.gameObject.activeSelf != active)
		{
			mPopGraphic.gameObject.SetActive(active);
		}
	}
	protected void destroyStencilGraphics()
	{
		destroyStencilGraphic(ref mWriterGraphic);
		destroyStencilGraphic(ref mPopGraphic);
	}
	protected void destroyStencilGraphic(ref FastClipStencilGraphic graphic)
	{
		if (graphic == null)
		{
			return;
		}
		GameObject graphicObject = graphic.gameObject;
		graphic = null;
		if (Application.isPlaying)
		{
			Destroy(graphicObject);
		}
		else
		{
			DestroyImmediate(graphicObject);
		}
	}
	protected void cacheState()
	{
		ensureInit();
		mCachedRect = mRectTransform.rect;
		mCachedLocalToWorld = mRectTransform.localToWorldMatrix;
		mCachedPadding = mPadding;
	}
}
