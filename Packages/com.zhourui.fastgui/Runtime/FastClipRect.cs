using UnityEngine;

// FastUI矩形裁剪组件。
// 只描述一个RectTransform局部矩形裁剪区域，不参与渲染、不持有Material，也不要求任何专用Shader。
// FastCanvas会把它作为层级裁剪根注册到FastUIClipSystem；后代FastRawImage/FastImage统一在CPU几何阶段执行裁剪。
[DefaultExecutionOrder(-100)]
[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform))]
public class FastClipRect : MonoBehaviour
{
	// Padding顺序固定为Left/Bottom/Right/Top，正值表示向内收缩Clip Rect。
	[SerializeField] protected Vector4 mPadding;
	protected RectTransform mRectTransform;
	protected FastCanvas mCanvas;
	protected Rect mCachedRect;
	protected Matrix4x4 mCachedLocalToWorld;
	protected Vector4 mCachedPadding;
	protected bool mInitialized;
	protected void Awake()
	{
		ensureInit();
		refreshCanvas();
		cacheState();
	}
	protected void OnEnable()
	{
		ensureInit();
		refreshCanvas();
		cacheState();
	}
	protected void OnDisable()
	{
		unregisterCanvas();
	}
	protected void OnDestroy()
	{
		unregisterCanvas();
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
		if (mCanvas != null)
		{
			mCanvas.notifyClipRectChanged(this);
			// FastRawImage会自己处理RenderOrder；纯容器Clip Root换父节点时则需要由Clip组件通知整棵RenderBlock重排。
			if (oldCanvas == mCanvas && !TryGetComponent<FastRawImage>(out _))
			{
				mCanvas.notifyTransformHierarchyOrderChanged(mRectTransform);
			}
		}
	}
	protected void OnRectTransformDimensionsChange()
	{
		if (!mInitialized)
		{
			return;
		}
		cacheState();
		mCanvas?.notifyClipRectChanged(this);
	}
	protected void OnDidApplyAnimationProperties()
	{
		if (!mInitialized)
		{
			return;
		}
		cacheState();
		mCanvas?.notifyClipRectChanged(this);
	}
	// 外部直接修改RectTransform/父节点Transform时，localToWorldMatrix也会变化。
	// 这里在FastCanvas.LateUpdate之前检测一次，保证不强迫业务必须通过FastClipRect专用Transform API才能获得正确裁剪。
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
		mCanvas.notifyClipRectChanged(this);
	}
	public RectTransform getRectTransform()
	{
		ensureInit();
		return mRectTransform;
	}
	public FastCanvas getCanvas()
	{
		return mCanvas;
	}
	public Vector4 getPadding()
	{
		return mPadding;
	}
	public void setPadding(Vector4 padding)
	{
		if (mPadding == padding)
		{
			return;
		}
		mPadding = padding;
		mCachedPadding = padding;
		mCanvas?.notifyClipRectChanged(this);
	}
	// 返回真正参与裁剪的局部Rect。Padding过大时返回空Rect，后代几何会被完整裁掉。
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
	public bool isClipActiveForCanvas(FastCanvas canvas)
	{
		return isActiveAndEnabled && mCanvas == canvas;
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
			return;
		}
		unregisterCanvas();
		mCanvas = canvas;
		if (mCanvas != null && isActiveAndEnabled)
		{
			mCanvas.registerClipRect(this);
		}
	}
	public void notifyClipChanged()
	{
		ensureInit();
		cacheState();
		mCanvas?.notifyClipRectChanged(this);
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
	protected void cacheState()
	{
		ensureInit();
		mCachedRect = mRectTransform.rect;
		mCachedLocalToWorld = mRectTransform.localToWorldMatrix;
		mCachedPadding = mPadding;
	}
}
