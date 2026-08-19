using UnityEngine;

// FastUI的Sprite图片组件。
// Simple/Sliced/Tiled/Filled全部通过真实Position/UV几何实现，不要求FastUI专用Shader。
// 一个FastImage仍然只占一个稳定VertexSlot，但该Slot可以映射到任意长度的GeometryRange。
public enum FastUIImageType
{
	Simple = 0,
	Sliced = 1,
	Tiled = 2,
	Filled = 3,
}
public enum FastUIImageFillMethod
{
	Horizontal = 0,
	Vertical = 1,
	Radial90 = 2,
	Radial180 = 3,
	Radial360 = 4,
}
[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform))]
public class FastImage : FastRawImage
{
	[SerializeField] protected Sprite mSprite;
	[SerializeField] protected FastUIImageType mType = FastUIImageType.Simple;
	[SerializeField] protected bool mPreserveAspect;
	[SerializeField] protected bool mFillCenter = true;
	[SerializeField] protected FastUIImageFillMethod mFillMethod = FastUIImageFillMethod.Horizontal;
	[SerializeField, Range(0.0f, 1.0f)] protected float mFillAmount = 1.0f;
	[SerializeField] protected bool mFillClockwise = true;
	[SerializeField] protected int mFillOrigin;
	[SerializeField] protected float mPixelsPerUnitMultiplier = 1.0f;
	public Sprite getSprite()
	{
		return mSprite;
	}
	public FastUIImageType getType()
	{
		return mType;
	}
	public bool getPreserveAspect()
	{
		return mPreserveAspect;
	}
	public bool getFillCenter()
	{
		return mFillCenter;
	}
	public FastUIImageFillMethod getFillMethod()
	{
		return mFillMethod;
	}
	public float getFillAmount()
	{
		return mFillAmount;
	}
	public bool getFillClockwise()
	{
		return mFillClockwise;
	}
	public int getFillOrigin()
	{
		return mFillOrigin;
	}
	public float getPixelsPerUnitMultiplier()
	{
		return mPixelsPerUnitMultiplier;
	}
	public void setSprite(Sprite sprite)
	{
		if (mSprite == sprite)
		{
			return;
		}
		mSprite = sprite;
		applySprite(true);
	}
	public void setType(FastUIImageType type)
	{
		if (mType == type)
		{
			return;
		}
		mType = type;
		markVertexDirty(FastUIDirtyFlags.Geometry);
	}
	public void setPreserveAspect(bool preserveAspect)
	{
		if (mPreserveAspect == preserveAspect)
		{
			return;
		}
		mPreserveAspect = preserveAspect;
		if (usesPreserveAspectGeometry(mType))
		{
			markVertexDirty(FastUIDirtyFlags.Geometry);
		}
	}
	public void setFillCenter(bool fillCenter)
	{
		if (mFillCenter == fillCenter)
		{
			return;
		}
		mFillCenter = fillCenter;
		if (mType == FastUIImageType.Sliced || mType == FastUIImageType.Tiled)
		{
			markVertexDirty(FastUIDirtyFlags.Geometry);
		}
	}
	public void setFillMethod(FastUIImageFillMethod fillMethod)
	{
		if (mFillMethod == fillMethod)
		{
			return;
		}
		mFillMethod = fillMethod;
		mFillOrigin = FastUIImageUtility.clampFillOrigin(mFillMethod, mFillOrigin);
		if (mType == FastUIImageType.Filled)
		{
			markVertexDirty(FastUIDirtyFlags.Geometry);
		}
	}
	public void setFillAmount(float fillAmount)
	{
		fillAmount = Mathf.Clamp01(fillAmount);
		if (Mathf.Approximately(mFillAmount, fillAmount))
		{
			return;
		}
		mFillAmount = fillAmount;
		if (mType == FastUIImageType.Filled)
		{
			markVertexDirty(FastUIDirtyFlags.Geometry);
		}
	}
	public void setFillClockwise(bool clockwise)
	{
		if (mFillClockwise == clockwise)
		{
			return;
		}
		mFillClockwise = clockwise;
		if (mType == FastUIImageType.Filled)
		{
			markVertexDirty(FastUIDirtyFlags.Geometry);
		}
	}
	public void setFillOrigin(int fillOrigin)
	{
		fillOrigin = FastUIImageUtility.clampFillOrigin(mFillMethod, fillOrigin);
		if (mFillOrigin == fillOrigin)
		{
			return;
		}
		mFillOrigin = fillOrigin;
		if (mType == FastUIImageType.Filled)
		{
			markVertexDirty(FastUIDirtyFlags.Geometry);
		}
	}
	public void setPixelsPerUnitMultiplier(float multiplier)
	{
		multiplier = Mathf.Max(multiplier, 0.01f);
		if (Mathf.Approximately(mPixelsPerUnitMultiplier, multiplier))
		{
			return;
		}
		mPixelsPerUnitMultiplier = multiplier;
		if (mType == FastUIImageType.Sliced || mType == FastUIImageType.Tiled)
		{
			markVertexDirty(FastUIDirtyFlags.Geometry);
		}
	}
	public void setNativeSize()
	{
		if (mSprite == null)
		{
			return;
		}
		setSize(FastUIImageUtility.getNativeSize(mSprite, mPixelsPerUnitMultiplier));
	}
	// FastImage先在RectTransform局部空间生成真实几何，再统一转换到Canvas局部空间。
	// 几何Builder由Canvas复用；Tiled即使生成大量Quad也不会为每帧Dirty产生临时数组GC。
	public override void buildGeometry(FastUIGeometryBuilder builder, Matrix4x4 canvasWorldToLocal)
	{
		ensureInit();
		refreshLocalGeometryCache();
		syncLocalTransformCache();
		builder.Clear();
		Rect rect = mRectTransform.rect;
		if (mPreserveAspect && usesPreserveAspectGeometry(mType))
		{
			rect = FastUIImageUtility.getPreserveAspectRect(rect, mSprite);
		}
		switch (mType)
		{
			case FastUIImageType.Sliced:
				FastUIImageUtility.buildSliced(builder, rect, mSprite, mFillCenter, mPixelsPerUnitMultiplier);
				break;
			case FastUIImageType.Tiled:
				FastUIImageUtility.buildTiled(builder, rect, mSprite, mFillCenter, mPixelsPerUnitMultiplier);
				break;
			case FastUIImageType.Filled:
				FastUIImageUtility.buildFilled(builder, rect, mSprite, mFillMethod, mFillAmount, mFillClockwise, mFillOrigin);
				break;
			default:
				FastUIImageUtility.buildSimple(builder, rect, mSprite);
				break;
		}
		Vector3[] positions = builder.getPositions();
		for (int i = 0; i < builder.getVertexCount(); ++i)
		{
			positions[i] = transformGeometryPoint(canvasWorldToLocal, positions[i]);
		}
	}
	protected override void Awake()
	{
		applySprite(false);
		base.Awake();
	}
	protected override void OnDidApplyAnimationProperties()
	{
		mFillAmount = Mathf.Clamp01(mFillAmount);
		mPixelsPerUnitMultiplier = Mathf.Max(mPixelsPerUnitMultiplier, 0.01f);
		mFillOrigin = FastUIImageUtility.clampFillOrigin(mFillMethod, mFillOrigin);
		applySprite(true);
		base.OnDidApplyAnimationProperties();
	}
	protected void applySprite(bool notify)
	{
		Texture texture = mSprite != null ? mSprite.texture : null;
		Rect uvRect = FastUIImageUtility.getOuterUVRect(mSprite);
		if (!notify)
		{
			mTexture = texture;
			mUVRect = uvRect;
			return;
		}
		setTexture(texture);
		mUVRect = uvRect;
		markVertexDirty(FastUIDirtyFlags.Geometry);
	}
	private bool usesPreserveAspectGeometry(FastUIImageType type)
	{
		return type == FastUIImageType.Simple || type == FastUIImageType.Filled;
	}
}
