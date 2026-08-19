using UnityEngine;

// FastUI层级可见性控制组件。
// 用于把一个Transform子树作为Visibility Root交给FastCanvas管理。

// 非渲染容器节点的专用可见性组件。
// 如果当前节点本身就是FastCanvas RenderBoundary,可见性直接绑定到自身Canvas并裁剪整组DrawRun.
// setVisible只控制FastUI绘制,不会修改GameObject.activeSelf,不会触发OnEnable/OnDisable.
[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform))]
public class FastUIVisibility : MonoBehaviour
{
	[SerializeField] protected bool mVisible = true;
	protected RectTransform mRectTransform;
	protected FastCanvas mCanvas;
	protected bool mInitialized;
	protected void Awake()
	{
		ensureInit();
		refreshCanvas();
	}
	protected void OnEnable()
	{
		ensureInit();
		refreshCanvas();
	}
	protected void OnDestroy()
	{
		if (mCanvas != null)
		{
			mCanvas.removeVisibilityRoot(mRectTransform);
		}
		mCanvas = null;
	}
	protected void OnTransformParentChanged()
	{
		if (!mInitialized)
		{
			return;
		}
		refreshCanvas();
	}
	public bool getVisible()
	{
		return mVisible;
	}
	public void setVisible(bool visible)
	{
		if (mVisible == visible)
		{
			return;
		}
		mVisible = visible;
		if (mCanvas != null)
		{
			mCanvas.setVisible(mRectTransform, visible);
		}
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
	public void refreshCanvas()
	{
		ensureInit();
		FastCanvas canvas = findCanvas();
		if (mCanvas == canvas)
		{
			if (mCanvas != null)
			{
				mCanvas.setVisible(mRectTransform, mVisible);
			}
			return;
		}
		if (mCanvas != null)
		{
			mCanvas.removeVisibilityRoot(mRectTransform);
		}
		mCanvas = canvas;
		if (mCanvas != null)
		{
			mCanvas.setVisible(mRectTransform, mVisible);
		}
	}
	protected FastCanvas findCanvas()
	{
		Transform cur = transform;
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
	protected void ensureInit()
	{
		if (mInitialized)
		{
			return;
		}
		mRectTransform = GetComponent<RectTransform>();
		mInitialized = true;
	}
}
