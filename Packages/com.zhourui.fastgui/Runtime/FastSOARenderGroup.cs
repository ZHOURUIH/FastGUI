using UnityEngine;

// 显式SOA渲染分组。
// 该节点的直接子节点视为Record；固定结构模式要求同一SOA维度下各Record的RenderElement结构一致。
// SOA可以嵌套：父Group Full Build时会递归展开对应Record中的子Group，最终形成扁平Lane，不在每帧增加递归/层级扫描。
// 应用层只有在确认允许改变这些Record之间的绘制顺序时才添加该组件。
[DefaultExecutionOrder(-90)]
[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform))]
public class FastSOARenderGroup : MonoBehaviour
{
	protected RectTransform mRectTransform;
	protected FastCanvas mCanvas;
	protected bool mInitialized;
	protected bool mLastBuildValid = true;
	protected string mLastBuildError;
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
	protected void OnDisable() { unregisterCanvas(); }
	protected void OnDestroy() { unregisterCanvas(); }
	protected void OnTransformParentChanged()
	{
		if (!mInitialized)
		{
			return;
		}
		refreshCanvas();
		mCanvas?.markSOAStructureDirty();
	}
	protected void OnTransformChildrenChanged() { mCanvas?.markSOAStructureDirty(); }
	public RectTransform getRectTransform() { ensureInit(); return mRectTransform; }
	public FastCanvas getCanvas() { return mCanvas; }
	public bool getLastBuildValid() { return mLastBuildValid; }
	public string getLastBuildError() { return mLastBuildError; }
	public void notifyStructureChanged() { mCanvas?.markSOAStructureDirty(); }
	public void refreshCanvas()
	{
		ensureInit();
		FastCanvas canvas = findCanvas();
		if (mCanvas == canvas)
		{
			if (mCanvas != null && isActiveAndEnabled)
			{
				mCanvas.registerSOARenderGroup(this);
			}
			return;
		}
		unregisterCanvas();
		mCanvas = canvas;
		if (mCanvas != null && isActiveAndEnabled)
		{
			mCanvas.registerSOARenderGroup(this);
		}
	}
	public void setBuildResult(bool valid, string error)
	{
		bool changed = mLastBuildValid != valid || mLastBuildError != error;
		mLastBuildValid = valid;
		mLastBuildError = error;
		if (!valid && changed)
		{
			Debug.LogError("FastSOARenderGroup构建失败,已回退Normal顺序,Root:" + name + ",原因:" + error, this);
		}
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
		canvas.unregisterSOARenderGroup(this);
	}
}
