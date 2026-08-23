using UnityEngine;

// Benchmark场景执行器。
// 只负责构造测试基线和执行每帧Mutation，不负责采样统计和结果输出。

public sealed class FastUIBenchmarkCaseExecutor
{
	private static readonly double TICK_TO_MS = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
	private readonly FastCanvas mCanvas;
	private readonly RectTransform mWindow;
	private readonly FastUIVisibility mWindowVisibility;
	private readonly RectTransform[] mGroups;
	private readonly FastUIVisibility[] mGroupVisibility;
	private readonly FastUIGraphicElement[] mImages;
	private readonly Vector3[] mImageBasePositions;
	private readonly RectTransform[] mImageRects;
	private readonly Vector3[] mMutationOldPositions;
	private readonly Texture mTextureA;
	private readonly Texture mTextureB;
	private readonly Material mMaterialA;
	private readonly Material mMaterialB;
	private readonly FastImage mFastImage;
	private readonly Texture2D mFastImageTexture;
	private readonly Sprite mFastImageSprite;
	private readonly Sprite mFastImageBaselineSpriteA;
	private readonly Sprite mFastImageBaselineSpriteB;
	private readonly FastRawImage mClipRawImage;
	private readonly FastRectMask2D mRawClip;
	private readonly FastRectMask2D mFastImageClip;
	private readonly FastRectMask2D mGroupClip;
	private readonly RectTransform mClipGroupTransform;
	private readonly Vector2 mClipGroupBaseSize;
	private readonly int mGroupCount;
	private readonly int mItemsPerGroup;
	private readonly int mItemColumnCount;
	private readonly Vector2 mItemSize;
	private readonly Vector2 mInterval;
	private readonly float mMoveAmplitude;
	private GameObject mDynamicObject;
	private bool mToggleState;
	private double mLastRectWriteMS;
	private double mLastNotifyMS;
	public FastUIBenchmarkCaseExecutor(FastCanvas canvas, RectTransform window, FastUIVisibility windowVisibility, RectTransform[] groups,
		FastUIVisibility[] groupVisibility, FastUIGraphicElement[] images, Vector3[] imageBasePositions, RectTransform[] imageRects,
		Vector3[] mutationOldPositions, Texture textureA, Texture textureB, Material materialA, Material materialB, int groupCount,
		int itemsPerGroup, int itemColumnCount, Vector2 itemSize, Vector2 interval, float moveAmplitude)
	{
		mCanvas = canvas;
		mWindow = window;
		mWindowVisibility = windowVisibility;
		mGroups = groups;
		mGroupVisibility = groupVisibility;
		mImages = images;
		mImageBasePositions = imageBasePositions;
		mImageRects = imageRects;
		mMutationOldPositions = mutationOldPositions;
		mTextureA = textureA;
		mTextureB = textureB;
		mMaterialA = materialA;
		mMaterialB = materialB;
		mFastImage = null;
		if (mImages != null)
		{
			for (int i = 0; i < mImages.Length; ++i)
			{
				if (mImages[i] is FastImage fastImage)
				{
					mFastImage = fastImage;
					break;
				}
			}
		}
		if (mFastImage != null)
		{
			mFastImageBaselineSpriteA = createBenchmarkSprite(mTextureA as Texture2D, Vector4.zero, "FastUI_Benchmark_BaselineSpriteA");
			mFastImageBaselineSpriteB = createBenchmarkSprite(mTextureB as Texture2D, Vector4.zero, "FastUI_Benchmark_BaselineSpriteB");
			mFastImageTexture = new Texture2D(32, 32, TextureFormat.RGBA32, false);
			mFastImageTexture.name = "FastUI_Benchmark_ImageTexture";
			mFastImageTexture.wrapMode = TextureWrapMode.Clamp;
			mFastImageTexture.hideFlags = HideFlags.HideAndDontSave;
			mFastImageSprite = Sprite.Create(
				mFastImageTexture,
				new Rect(0.0f, 0.0f, 32.0f, 32.0f),
				new Vector2(0.5f, 0.5f),
				1.0f,
				0,
				SpriteMeshType.FullRect,
				new Vector4(4.0f, 4.0f, 4.0f, 4.0f),
				false
			);
			mFastImageSprite.name = "FastUI_Benchmark_ImageSprite";
			mFastImageSprite.hideFlags = HideFlags.HideAndDontSave;
		}
		mClipRawImage = null;
		if (mFastImage != null)
		{
			mFastImageClip = mFastImage.gameObject.AddComponent<FastRectMask2D>();
			mFastImageClip.enabled = false;
			mClipGroupTransform = mFastImage.getRectTransform().parent as RectTransform;
			if (mClipGroupTransform != null)
			{
				mClipGroupBaseSize = mClipGroupTransform.sizeDelta;
				mGroupClip = mClipGroupTransform.gameObject.AddComponent<FastRectMask2D>();
				mGroupClip.enabled = false;
			}
		}
		// MoveLeaf必须选择与FastImage同一个Clip Group中的普通RawImage。
		// 不依赖itemsPerGroup=100或“中心元素+1仍在同组”这种Benchmark默认布局，避免自定义参数造成伪失败。
		if (mImages != null && mImages.Length > 1)
		{
			Transform preferredParent = mClipGroupTransform;
			for (int i = 0; i < mImages.Length; ++i)
			{
				FastUIGraphicElement image = mImages[i];
				if (image is not FastRawImage rawImage)
				{
					continue;
				}
				if (preferredParent != null && rawImage.transform.parent != preferredParent)
				{
					continue;
				}
				mClipRawImage = rawImage;
				break;
			}
			if (mClipRawImage == null)
			{
				for (int i = 0; i < mImages.Length; ++i)
				{
					if (mImages[i] is FastRawImage rawImage)
					{
						mClipRawImage = rawImage;
						break;
					}
				}
			}
		}
		if (mClipRawImage != null)
		{
			mRawClip = mClipRawImage.gameObject.AddComponent<FastRectMask2D>();
			mRawClip.enabled = false;
		}
		mGroupCount = groupCount;
		mItemsPerGroup = itemsPerGroup;
		mItemColumnCount = itemColumnCount;
		mItemSize = itemSize;
		mInterval = interval;
		mMoveAmplitude = moveAmplitude;
	}
	public double getLastRectWriteMS()
	{
		return mLastRectWriteMS;
	}
	public double getLastNotifyMS()
	{
		return mLastNotifyMS;
	}
	public void resetFrameTimings()
	{
		mLastRectWriteMS = 0.0;
		mLastNotifyMS = 0.0;
	}
	// 根据当前TestMode执行一次Mutation。所有Case都必须基于beginCase阶段建立好的Baseline。
	public void execute(FastUIStructureTestMode mode)
	{
		mToggleState = !mToggleState;
		switch (mode)
		{
			case FastUIStructureTestMode.StaticSingleBatch:
				break;
			case FastUIStructureTestMode.Move1:
				move1();
				break;
			case FastUIStructureTestMode.Color1:
				color1();
				break;
			case FastUIStructureTestMode.UV1:
				uv1();
				break;
			case FastUIStructureTestMode.ToggleEnabled1:
				toggleEnabled1();
				break;
			case FastUIStructureTestMode.ToggleTexture1:
				toggleTexture1();
				break;
			case FastUIStructureTestMode.ToggleTexture100Contiguous:
				toggleTexture100Contiguous();
				break;
			case FastUIStructureTestMode.SubMeshVisibilityFirstChanged1:
				toggleGroupVisibleByIndex(0);
				break;
			case FastUIStructureTestMode.SubMeshVisibilityMiddleChanged2:
				toggleGroupVisibleByIndex(mGroupVisibility.Length / 2);
				break;
			case FastUIStructureTestMode.ToggleTexture100Sparse:
				toggleTexture100Sparse();
				break;
			case FastUIStructureTestMode.ToggleMaterial1:
				toggleMaterial1();
				break;
			case FastUIStructureTestMode.ToggleActive1:
				toggleActive(1);
				break;
			case FastUIStructureTestMode.ToggleActive100:
				toggleActive(Mathf.Min(100, mImages.Length));
				break;
			case FastUIStructureTestMode.ToggleGroupActive100:
				toggleGroupActive100();
				break;
			case FastUIStructureTestMode.ToggleWindowActive10000:
				toggleWindowActive10000();
				break;
			case FastUIStructureTestMode.ToggleVisible1:
				toggleVisible1();
				break;
			case FastUIStructureTestMode.ToggleCull1:
				toggleCull1();
				break;
			case FastUIStructureTestMode.ToggleGroupVisible100:
				toggleGroupVisible100();
				break;
			case FastUIStructureTestMode.ToggleWindowVisible10000:
				toggleWindowVisible10000();
				break;
			case FastUIStructureTestMode.MoveGroup100:
				moveGroup100();
				break;
			case FastUIStructureTestMode.MoveWindow10000:
				moveWindow10000();
				break;
			case FastUIStructureTestMode.RotateGroup100:
				rotateGroup100();
				break;
			case FastUIStructureTestMode.RotateWindow10000:
				rotateWindow10000();
				break;
			case FastUIStructureTestMode.ScaleWindow10000:
				scaleWindow10000();
				break;
			case FastUIStructureTestMode.ChangeSibling1:
				changeSibling1();
				break;
			case FastUIStructureTestMode.DynamicCreateDestroy1:
				dynamicCreateDestroy1();
				break;
			case FastUIStructureTestMode.StaticMultiBatch:
				break;
			case FastUIStructureTestMode.MoveLeaves1000MultiBatch:
				moveLeaves(Mathf.Min(1000, mImages.Length));
				break;
			case FastUIStructureTestMode.PositionDeltaMutationSplit1000:
				moveLeavesMutationSplit(Mathf.Min(1000, mImages.Length));
				break;
			case FastUIStructureTestMode.DuplicateDirty1x1000:
				moveLeavesRepeated(1, 1000);
				break;
			case FastUIStructureTestMode.DuplicateDirty10x100:
				moveLeavesRepeated(10, 100);
				break;
			case FastUIStructureTestMode.DuplicateDirty100x10:
				moveLeavesRepeated(100, 10);
				break;
			case FastUIStructureTestMode.DuplicateDirty1000x1:
				moveLeavesRepeated(1000, 1);
				break;
			case FastUIStructureTestMode.FastImageSimple:
				toggleFastImageSimple();
				break;
			case FastUIStructureTestMode.FastImageSliced:
			case FastUIStructureTestMode.FastImageSlicedNoCenter:
			case FastUIStructureTestMode.FastImageTiled:
				toggleFastImagePixelsPerUnit();
				break;
			case FastUIStructureTestMode.FastImageFilledHorizontal:
			case FastUIStructureTestMode.FastImageFilledVertical:
			case FastUIStructureTestMode.FastImageRadial90:
			case FastUIStructureTestMode.FastImageRadial180:
			case FastUIStructureTestMode.FastImageRadial360:
				toggleFastImageFillAmount();
				break;
			case FastUIStructureTestMode.FastImageFillAmountAnimation:
				animateFastImageFillAmount();
				break;
			case FastUIStructureTestMode.FastImageTopologySimpleSliced:
				toggleFastImageTopology();
				break;
			case FastUIStructureTestMode.FastClipRawInset:
				toggleRawClipInset();
				break;
			case FastUIStructureTestMode.FastClipRawOutside:
				toggleRawClipOutside();
				break;
			case FastUIStructureTestMode.FastClipNested:
				toggleNestedClipInset();
				break;
			case FastUIStructureTestMode.FastClipMoveLeaf:
				moveClippedLeaf();
				break;
			case FastUIStructureTestMode.FastClipFastImageSliced:
				toggleFastImageClipInset();
				break;
			case FastUIStructureTestMode.DynamicSpatialStaticInterval0:
			case FastUIStructureTestMode.DynamicSpatialStaticInterval1:
			case FastUIStructureTestMode.DynamicSpatialStaticInterval4:
			case FastUIStructureTestMode.DynamicSpatialStaticInterval8:
			case FastUIStructureTestMode.DynamicSpatialOverlapInterval8:
			case FastUIStructureTestMode.DynamicSpatialHiddenFallbackInterval8:
				mCanvas.markBatchStructureDirty();
				break;
			case FastUIStructureTestMode.DynamicSpatialSteadyInterval4:
				break;
			case FastUIStructureTestMode.DynamicSpatialMoveStableInterval4:
				moveDynamicSpatialStable();
				break;
			case FastUIStructureTestMode.DynamicSpatialRunOrderWindowInterval4:
				moveDynamicSpatialRunOrderWindow();
				break;
			case FastUIStructureTestMode.DynamicSpatialMoveCrossInterval1:
				moveDynamicSpatialCross();
				break;
			case FastUIStructureTestMode.DynamicSpatialMoveCrossMiddleInterval1:
				moveDynamicSpatialCrossMiddle();
				break;
			case FastUIStructureTestMode.DynamicSpatialTexture1Interval4:
				toggleTexture1();
				break;
			case FastUIStructureTestMode.DynamicSpatialMaterial1Interval4:
				toggleMaterial1();
				break;
			case FastUIStructureTestMode.DynamicSpatialStrictMergeLeftInterval4:
				toggleDynamicStrictMergeLeft();
				break;
			case FastUIStructureTestMode.DynamicSpatialStrictMergeRightInterval4:
				toggleDynamicStrictMergeRight();
				break;
		}
	}
	private void move1()
	{
		int index = mImages.Length / 2;
		float offset = Mathf.Sin(Time.unscaledTime * 5.0f) * mMoveAmplitude;
		mImages[index].setLocalPosition(mImageBasePositions[index] + new Vector3(offset, 0.0f, 0.0f));
	}
	private void moveDynamicSpatialStable()
	{
		if (mImages.Length == 0)
		{
			return;
		}
		int index = Mathf.Min(500, mImages.Length - 1);
		float offset = Mathf.Sin(Time.unscaledTime * 5.0f) * 0.5f;
		mImages[index].setLocalPosition(mImageBasePositions[index] + new Vector3(offset, 0.0f, 0.0f));
	}
	private void moveDynamicSpatialRunOrderWindow()
	{
		if (mImages.Length == 0)
		{
			return;
		}
		int index = Mathf.Min(50, mImages.Length - 1);
		float offset = Mathf.Sin(Time.unscaledTime * 5.0f) * 0.5f;
		mImages[index].setLocalPosition(mImageBasePositions[index] + new Vector3(offset, 0.0f, 0.0f));
	}
	private void moveDynamicSpatialCross()
	{
		if (mImages.Length < 3)
		{
			return;
		}
		Vector3 target = mToggleState ? mImageBasePositions[1] : mImageBasePositions[2];
		mImages[2].setLocalPosition(target);
	}
	private void moveDynamicSpatialCrossMiddle()
	{
		if (mImages.Length < 5)
		{
			return;
		}
		int middleIndex = Mathf.Clamp(mImages.Length / 2, 1, mImages.Length - 3);
		Vector3 target = mToggleState ? mImageBasePositions[middleIndex + 1] : mImageBasePositions[middleIndex + 2];
		mImages[middleIndex + 2].setLocalPosition(target);
	}
	private void toggleFastImageSimple()
	{
		if (mFastImage == null)
		{
			return;
		}
		mFastImage.setPreserveAspect(mToggleState);
	}
	private void toggleFastImagePixelsPerUnit()
	{
		if (mFastImage == null)
		{
			return;
		}
		mFastImage.setPixelsPerUnitMultiplier(mToggleState ? 1.01f : 1.0f);
	}
	private void toggleFastImageFillAmount()
	{
		if (mFastImage == null)
		{
			return;
		}
		mFastImage.setFillAmount(mToggleState ? 0.75f : 0.25f);
	}
	private void animateFastImageFillAmount()
	{
		if (mFastImage == null)
		{
			return;
		}
		float amount = 0.5f + Mathf.Sin(Time.unscaledTime * 5.0f) * 0.45f;
		mFastImage.setFillAmount(amount);
	}
	private void toggleFastImageTopology()
	{
		if (mFastImage == null)
		{
			return;
		}
		mFastImage.setType(mToggleState ? FastUIImageType.Sliced : FastUIImageType.Simple);
	}
	private void toggleRawClipInset()
	{
		if (mRawClip != null)
		{
			mRawClip.setPadding(new Vector4(mToggleState ? 5.0f : 2.0f, 0.0f, 0.0f, 0.0f));
		}
	}
	private void toggleRawClipOutside()
	{
		if (mRawClip != null)
		{
			mRawClip.setPadding(new Vector4(mToggleState ? 14.0f : 12.0f, 0.0f, 12.0f, 0.0f));
		}
	}
	private void toggleNestedClipInset()
	{
		if (mFastImageClip != null)
		{
			mFastImageClip.setPadding(new Vector4(mToggleState ? 16.0f : 4.0f, 4.0f, 4.0f, 4.0f));
		}
	}
	private void moveClippedLeaf()
	{
		if (mClipRawImage == null)
		{
			return;
		}
		Vector3 position = new Vector3(mToggleState ? 14.0f : -8.0f, 0.0f, 0.0f);
		mClipRawImage.setLocalPosition(position);
	}
	private void toggleFastImageClipInset()
	{
		if (mFastImageClip != null)
		{
			mFastImageClip.setPadding(new Vector4(mToggleState ? 3.0f : 2.0f, 2.0f, 2.0f, 2.0f));
		}
	}
	private void color1()
	{
		mImages[mImages.Length / 2].setColor(mToggleState ? new Color(1.0f, 0.5f, 0.5f, 1.0f) : Color.white);
	}
	private void uv1()
	{
		FastRawImage image = getRawImageAtOrNear(mImages.Length / 2);
		if (image != null)
		{
			image.setUVRect(mToggleState ? new Rect(0.1f, 0.1f, 0.8f, 0.8f) : new Rect(0.0f, 0.0f, 1.0f, 1.0f));
		}
	}
	private void toggleEnabled1()
	{
		mImages[mImages.Length / 2].enabled = !mToggleState;
	}
	private void toggleTexture1()
	{
		FastRawImage image = getRawImageAtOrNear(mImages.Length / 2);
		image?.setTexture(mToggleState ? mTextureB : mTextureA);
	}
	private void toggleDynamicStrictMergeLeft()
	{
		if (mImages.Length < 3)
		{
			return;
		}
		int center = Mathf.Clamp(mImages.Length / 2, 1, mImages.Length - 2);
		getRawImageAtOrNear(center)?.setTexture(mToggleState ? mTextureB : mTextureA);
	}
	private void toggleDynamicStrictMergeRight()
	{
		if (mImages.Length < 3)
		{
			return;
		}
		int center = Mathf.Clamp(mImages.Length / 2, 1, mImages.Length - 2);
		getRawImageAtOrNear(center)?.setTexture(mToggleState ? mTextureA : mTextureB);
	}
	private void toggleTexture100Contiguous()
	{
		toggleTextureContiguous(100);
	}
	private void toggleTexture100Sparse()
	{
		toggleTextureSparse(100);
	}
	private void toggleTextureContiguous(int count)
	{
		Texture texture = mToggleState ? mTextureB : mTextureA;
		int rawCount = getRawImageCount();
		count = Mathf.Min(Mathf.Max(count, 1), rawCount);
		if (count <= 0)
		{
			return;
		}
		int center = mImages.Length / 2;
		int left = center;
		int right = center + 1;
		int changed = 0;
		while (changed < count && (left >= 0 || right < mImages.Length))
		{
			if (left >= 0)
			{
				if (mImages[left] is FastRawImage leftRaw)
				{
					leftRaw.setTexture(texture);
					++changed;
				}
				--left;
			}
			if (changed >= count)
			{
				break;
			}
			if (right < mImages.Length)
			{
				if (mImages[right] is FastRawImage rightRaw)
				{
					rightRaw.setTexture(texture);
					++changed;
				}
				++right;
			}
		}
	}
	private void toggleTextureSparse(int count)
	{
		Texture texture = mToggleState ? mTextureB : mTextureA;
		int rawCount = getRawImageCount();
		count = Mathf.Min(Mathf.Max(count, 1), rawCount);
		if (count <= 0)
		{
			return;
		}
		int step = Mathf.Max(rawCount / count, 1);
		int rawIndex = 0;
		int changed = 0;
		for (int i = 0; i < mImages.Length && changed < count; ++i)
		{
			if (mImages[i] is not FastRawImage rawImage)
			{
				continue;
			}
			if (rawIndex % step == 0)
			{
				rawImage.setTexture(texture);
				++changed;
			}
			++rawIndex;
		}
	}
	private void toggleMaterial1()
	{
		mImages[mImages.Length / 2].setMaterial(mToggleState ? mMaterialB : null);
	}
	private void toggleActive(int count)
	{
		bool active = !mToggleState;
		for (int i = 0; i < count; ++i)
		{
			if (mImages[i].gameObject.activeSelf != active)
			{
				mImages[i].gameObject.SetActive(active);
			}
		}
	}
	private void toggleGroupActive100()
	{
		bool active = !mToggleState;
		if (mGroups.Length > 0 && mGroups[0].gameObject.activeSelf != active)
		{
			mGroups[0].gameObject.SetActive(active);
		}
	}
	private void toggleWindowActive10000()
	{
		bool active = !mToggleState;
		if (mWindow != null && mWindow.gameObject.activeSelf != active)
		{
			mWindow.gameObject.SetActive(active);
		}
	}
	private void toggleVisible1()
	{
		mImages[mImages.Length / 2].setVisible(!mToggleState);
	}
	private void toggleCull1()
	{
		mImages[mImages.Length / 2].cull(mToggleState);
	}
	private void toggleGroupVisible100()
	{
		toggleGroupVisibleByIndex(0);
	}
	private void toggleGroupVisibleByIndex(int groupIndex)
	{
		if (groupIndex >= 0 && groupIndex < mGroupVisibility.Length && mGroupVisibility[groupIndex] != null)
		{
			mGroupVisibility[groupIndex].setVisible(!mToggleState);
		}
	}
	private void toggleWindowVisible10000()
	{
		if (mWindowVisibility != null)
		{
			mWindowVisibility.setVisible(!mToggleState);
		}
	}
	private void moveGroup100()
	{
		if (mGroups.Length == 0 || mGroups[0] == null)
		{
			return;
		}
		setContainerPosition(mGroups[0], mToggleState ? new Vector3(mMoveAmplitude, 0.0f, 0.0f) : Vector3.zero);
	}
	private void moveWindow10000()
	{
		if (mWindow == null)
		{
			return;
		}
		setContainerPosition(mWindow, mToggleState ? new Vector3(mMoveAmplitude, 0.0f, 0.0f) : Vector3.zero);
	}
	private void setContainerPosition(RectTransform rectTransform, Vector3 position)
	{
		if (rectTransform.localPosition == position)
		{
			return;
		}
		if (mCanvas.isRenderBoundaryRoot(rectTransform))
		{
			rectTransform.localPosition = position;
			return;
		}
		Vector3 oldLocalPosition = rectTransform.localPosition;
		rectTransform.localPosition = position;
		mCanvas.notifyTransformPositionChanged(rectTransform, oldLocalPosition, position);
	}
	private void rotateGroup100()
	{
		if (mGroups.Length == 0 || mGroups[0] == null)
		{
			return;
		}
		setContainerRotation(mGroups[0], mToggleState ? Quaternion.Euler(0.0f, 0.0f, 8.0f) : Quaternion.identity);
	}
	private void rotateWindow10000()
	{
		if (mWindow == null)
		{
			return;
		}
		setContainerRotation(mWindow, mToggleState ? Quaternion.Euler(0.0f, 0.0f, 8.0f) : Quaternion.identity);
	}
	private void scaleWindow10000()
	{
		if (mWindow == null)
		{
			return;
		}
		setContainerScale(mWindow, mToggleState ? new Vector3(1.08f, 0.92f, 1.0f) : Vector3.one);
	}
	private void setContainerRotation(RectTransform rectTransform, Quaternion rotation)
	{
		if (rectTransform.localRotation == rotation)
		{
			return;
		}
		if (mCanvas.isRenderBoundaryRoot(rectTransform))
		{
			rectTransform.localRotation = rotation;
			return;
		}
		Matrix4x4 oldLocalToWorld = rectTransform.localToWorldMatrix;
		rectTransform.localRotation = rotation;
		mCanvas.notifyTransformMatrixChanged(rectTransform, oldLocalToWorld);
	}
	private void setContainerScale(RectTransform rectTransform, Vector3 scale)
	{
		if (rectTransform.localScale == scale)
		{
			return;
		}
		if (mCanvas.isRenderBoundaryRoot(rectTransform))
		{
			rectTransform.localScale = scale;
			return;
		}
		Matrix4x4 oldLocalToWorld = rectTransform.localToWorldMatrix;
		rectTransform.localScale = scale;
		mCanvas.notifyTransformMatrixChanged(rectTransform, oldLocalToWorld);
	}
	private void changeSibling1()
	{
		FastUIGraphicElement image = mImages[0];
		if (mToggleState)
		{
			image.setAsLastSibling();
		}
		else
		{
			image.setAsFirstSibling();
		}
	}
	private void dynamicCreateDestroy1()
	{
		if (mDynamicObject == null)
		{
			createDynamicImage();
		}
		else
		{
			UnityEngine.Object.Destroy(mDynamicObject);
			mDynamicObject = null;
		}
	}
	private void createDynamicImage()
	{
		mDynamicObject = new GameObject("DynamicFastRawImage", typeof(RectTransform));
		RectTransform rect = mDynamicObject.GetComponent<RectTransform>();
		rect.SetParent(mGroups[0], false);
		rect.anchorMin = new Vector2(0.5f, 0.5f);
		rect.anchorMax = new Vector2(0.5f, 0.5f);
		rect.pivot = new Vector2(0.5f, 0.5f);
		rect.sizeDelta = mItemSize;
		rect.localPosition = new Vector3(mItemColumnCount * mInterval.x, 0.0f, 0.0f);
		FastRawImage image = mDynamicObject.AddComponent<FastRawImage>();
		image.setTexture(mTextureA);
	}
	private void moveLeaves(int count)
	{
		float offset = Mathf.Sin(Time.unscaledTime * 5.0f) * mMoveAmplitude;
		Vector3 delta = new(offset, 0.0f, 0.0f);
		for (int i = 0; i < count; ++i)
		{
			mImages[i].setLocalPosition(mImageBasePositions[i] + delta);
		}
	}
	private void moveLeavesRepeated(int uniqueNodeCount, int writesPerNode)
	{
		int nodeCount = Mathf.Min(Mathf.Max(uniqueNodeCount, 1), mImages.Length);
		int repeatCount = Mathf.Max(writesPerNode, 1);
		float offset = Mathf.Sin(Time.unscaledTime * 5.0f) * mMoveAmplitude;
		for (int i = 0; i < nodeCount; ++i)
		{
			Vector3 baseTarget = mImageBasePositions[i] + new Vector3(offset, 0.0f, 0.0f);
			for (int writeIndex = 0; writeIndex < repeatCount; ++writeIndex)
			{
				float jitter = writeIndex == repeatCount - 1 ? 0.0f : ((writeIndex & 1) == 0 ? 0.25f : -0.25f);
				mImages[i].setLocalPosition(baseTarget + new Vector3(jitter, 0.0f, 0.0f));
			}
		}
	}
	private void moveLeavesMutationSplit(int count)
	{
		float offset = Mathf.Sin(Time.unscaledTime * 5.0f) * mMoveAmplitude;
		Vector3 delta = new(offset, 0.0f, 0.0f);
		long startTick = System.Diagnostics.Stopwatch.GetTimestamp();
		for (int i = 0; i < count; ++i)
		{
			RectTransform rect = mImageRects[i];
			Vector3 oldPosition = rect.localPosition;
			mMutationOldPositions[i] = oldPosition;
			Vector3 newPosition = mImageBasePositions[i] + delta;
			if (oldPosition != newPosition)
			{
				rect.localPosition = newPosition;
			}
		}
		mLastRectWriteMS = (System.Diagnostics.Stopwatch.GetTimestamp() - startTick) * TICK_TO_MS;
		startTick = System.Diagnostics.Stopwatch.GetTimestamp();
		for (int i = 0; i < count; ++i)
		{
			RectTransform rect = mImageRects[i];
			Vector3 oldPosition = mMutationOldPositions[i];
			if (oldPosition != rect.localPosition)
			{
				mImages[i].notifyPositionChanged(oldPosition);
			}
		}
		mLastNotifyMS = (System.Diagnostics.Stopwatch.GetTimestamp() - startTick) * TICK_TO_MS;
	}
	// 构造Dynamic专用基线，包括交错BatchKey、Overlap、HiddenRange和CrossMove所需结构。
	private void setupDynamicSpatialBaseline(FastUIStructureTestMode mode)
	{
		if (mode == FastUIStructureTestMode.DynamicSpatialMoveCrossInterval1)
		{
			for (int i = 0; i < mImages.Length; ++i)
			{
				setBenchmarkTexture(mImages[i], mTextureB);
				if (i >= 3)
				{
					mImages[i].setMaterial(mMaterialB);
				}
			}
			if (mImages.Length > 0)
			{
				setBenchmarkTexture(mImages[0], mTextureA);
			}
			if (mImages.Length > 2)
			{
				setBenchmarkTexture(mImages[2], mTextureA);
			}
			return;
		}
		if (mode == FastUIStructureTestMode.DynamicSpatialMoveCrossMiddleInterval1)
		{
			for (int i = 0; i < mImages.Length; ++i)
			{
				setBenchmarkTexture(mImages[i], mTextureB);
				mImages[i].setMaterial(mMaterialB);
			}
			if (mImages.Length >= 5)
			{
				int middleIndex = Mathf.Clamp(mImages.Length / 2, 1, mImages.Length - 3);
				mImages[middleIndex].setMaterial(mMaterialA);
				mImages[middleIndex + 1].setMaterial(mMaterialA);
				mImages[middleIndex + 2].setMaterial(mMaterialA);
				setBenchmarkTexture(mImages[middleIndex], mTextureA);
				setBenchmarkTexture(mImages[middleIndex + 2], mTextureA);
			}
			return;
		}
		if (mode == FastUIStructureTestMode.DynamicSpatialStrictMergeLeftInterval4 ||
			mode == FastUIStructureTestMode.DynamicSpatialStrictMergeRightInterval4)
		{
			for (int i = 0; i < mImages.Length; ++i)
			{
				mImages[i].setMaterial(mMaterialB);
				setBenchmarkTexture(mImages[i], mTextureB);
			}
			if (mImages.Length >= 3)
			{
				int center = Mathf.Clamp(mImages.Length / 2, 1, mImages.Length - 2);
				if (mode == FastUIStructureTestMode.DynamicSpatialStrictMergeLeftInterval4)
				{
					mImages[center - 1].setMaterial(mMaterialA);
					setBenchmarkTexture(mImages[center - 1], mTextureA);
					mImages[center].setMaterial(mMaterialA);
					setBenchmarkTexture(mImages[center], mTextureB);
				}
				else
				{
					mImages[center].setMaterial(mMaterialA);
					setBenchmarkTexture(mImages[center], mTextureA);
					mImages[center + 1].setMaterial(mMaterialA);
					setBenchmarkTexture(mImages[center + 1], mTextureB);
				}
			}
			return;
		}
		int alternatingCount = Mathf.Min(Mathf.Min(100, mItemsPerGroup), mImages.Length);
		for (int i = 0; i < mImages.Length; ++i)
		{
			setBenchmarkTexture(mImages[i], mTextureB);
		}
		// 构造不同间隔的A-B...-A局部结构,使Interval1/4/8都能验证阈值差异。
		// Gap循环:4,5,1。每个段尾额外放一个B,避免相邻A直接成为Strict同一Batch。
		int writeIndex = 0;
		int gapIndex = 0;
		while (writeIndex < alternatingCount)
		{
			setBenchmarkTexture(mImages[writeIndex++], mTextureA);
			int gapMode = gapIndex++ % 3;
			int gap = gapMode == 0 ? 4 : gapMode == 1 ? 5 : 1;
			for (int gapFillIndex = 0; gapFillIndex < gap && writeIndex < alternatingCount; ++gapFillIndex)
			{
				setBenchmarkTexture(mImages[writeIndex++], mTextureB);
			}
			if (writeIndex < alternatingCount)
			{
				setBenchmarkTexture(mImages[writeIndex++], mTextureA);
			}
			if (writeIndex < alternatingCount)
			{
				setBenchmarkTexture(mImages[writeIndex++], mTextureB);
			}
		}
		if (mode == FastUIStructureTestMode.DynamicSpatialOverlapInterval8)
		{
			for (int overlapImageIndex = 0; overlapImageIndex < alternatingCount; ++overlapImageIndex)
			{
				mImages[overlapImageIndex].setLocalPosition(Vector3.zero);
			}
		}
		if (mode == FastUIStructureTestMode.DynamicSpatialHiddenFallbackInterval8 && mGroupVisibility != null && mGroupVisibility.Length > 0 &&
			mGroupVisibility[0] != null)
		{
			mGroupVisibility[0].setVisible(false);
		}
	}
	// 基线构造入口。DynamicSpatial必须优先分流到专用Baseline，不能退化为普通单Batch场景。
	public void setupCaseBaseline(FastUIStructureTestMode mode)
	{
		if (FastUIBenchmarkModeUtility.isFastClipMode(mode))
		{
			setupFastClipBaseline(mode);
			return;
		}
		if (FastUIBenchmarkModeUtility.isFastImageMode(mode))
		{
			setupFastImageBaseline(mode);
			return;
		}
		if (FastUIBenchmarkModeUtility.isDynamicSpatialMode(mode))
		{
			setupDynamicSpatialBaseline(mode);
			return;
		}
		if (!FastUIBenchmarkModeUtility.isMultiBatchBaselineMode(mode))
		{
			return;
		}
		for (int groupIndex = 0; groupIndex < mGroupCount; ++groupIndex)
		{
			Texture texture = (groupIndex & 1) == 0 ? mTextureA : mTextureB;
			int start = groupIndex * mItemsPerGroup;
			int end = Mathf.Min(start + mItemsPerGroup, mImages.Length);
			for (int i = start; i < end; ++i)
			{
				setBenchmarkTexture(mImages[i], texture);
			}
		}
	}
	// FastClip专项Case只启用测试目标上的Clip组件，不改变生产Shader/Material。
	// RawInset/Outside验证单层几何裁剪；Nested验证祖先求交；MoveLeaf验证Clip内PositionDelta不会错误走纯平移FastPath。
	private void setupFastClipBaseline(FastUIStructureTestMode mode)
	{
		switch (mode)
		{
			case FastUIStructureTestMode.FastClipRawInset:
				if (mRawClip != null)
				{
					mRawClip.setPadding(new Vector4(2.0f, 0.0f, 0.0f, 0.0f));
					mRawClip.enabled = true;
				}
				break;
			case FastUIStructureTestMode.FastClipRawOutside:
				if (mRawClip != null)
				{
					mRawClip.setPadding(new Vector4(12.0f, 0.0f, 12.0f, 0.0f));
					mRawClip.enabled = true;
				}
				break;
			case FastUIStructureTestMode.FastClipNested:
				setupFastImageForClip(false);
				if (mClipGroupTransform != null)
				{
					mClipGroupTransform.sizeDelta = new Vector2(60.0f, 60.0f);
				}
				if (mGroupClip != null)
				{
					mGroupClip.setPadding(Vector4.zero);
					mGroupClip.enabled = true;
				}
				if (mFastImageClip != null)
				{
					mFastImageClip.setPadding(new Vector4(4.0f, 4.0f, 4.0f, 4.0f));
					mFastImageClip.enabled = true;
				}
				break;
			case FastUIStructureTestMode.FastClipMoveLeaf:
				if (mClipRawImage != null)
				{
					mClipRawImage.setLocalPosition(Vector3.zero);
				}
				if (mClipGroupTransform != null)
				{
					mClipGroupTransform.sizeDelta = new Vector2(60.0f, 40.0f);
				}
				if (mGroupClip != null)
				{
					mGroupClip.setPadding(Vector4.zero);
					mGroupClip.enabled = true;
				}
				break;
			case FastUIStructureTestMode.FastClipFastImageSliced:
				setupFastImageForClip(true);
				if (mFastImageClip != null)
				{
					mFastImageClip.setPadding(new Vector4(2.0f, 2.0f, 2.0f, 2.0f));
					mFastImageClip.enabled = true;
				}
				break;
		}
	}
	private void setupFastImageForClip(bool sliced)
	{
		if (mFastImage == null || mFastImageSprite == null)
		{
			return;
		}
		mFastImage.setSprite(mFastImageSprite);
		mFastImage.setSize(new Vector2(80.0f, 80.0f));
		mFastImage.setLocalPosition(Vector3.zero);
		mFastImage.setType(sliced ? FastUIImageType.Sliced : FastUIImageType.Simple);
		mFastImage.setPreserveAspect(false);
		mFastImage.setFillCenter(true);
		mFastImage.setPixelsPerUnitMultiplier(1.0f);
	}
	// FastImage专项Case统一使用带Border的运行时Sprite，保证Sliced/Tiled不依赖工程外部资源。
	private void setupFastImageBaseline(FastUIStructureTestMode mode)
	{
		if (mFastImage == null || mFastImageSprite == null)
		{
			return;
		}
		mFastImage.setSprite(mFastImageSprite);
		mFastImage.setSize(new Vector2(80.0f, 80.0f));
		mFastImage.setPreserveAspect(false);
		mFastImage.setFillCenter(true);
		mFastImage.setFillClockwise(true);
		mFastImage.setFillOrigin(0);
		mFastImage.setFillAmount(0.25f);
		mFastImage.setPixelsPerUnitMultiplier(1.0f);
		switch (mode)
		{
			case FastUIStructureTestMode.FastImageSliced:
				mFastImage.setType(FastUIImageType.Sliced);
				break;
			case FastUIStructureTestMode.FastImageSlicedNoCenter:
				mFastImage.setType(FastUIImageType.Sliced);
				mFastImage.setFillCenter(false);
				break;
			case FastUIStructureTestMode.FastImageTiled:
				mFastImage.setType(FastUIImageType.Tiled);
				break;
			case FastUIStructureTestMode.FastImageFilledHorizontal:
				mFastImage.setType(FastUIImageType.Filled);
				mFastImage.setFillMethod(FastUIImageFillMethod.Horizontal);
				break;
			case FastUIStructureTestMode.FastImageFilledVertical:
				mFastImage.setType(FastUIImageType.Filled);
				mFastImage.setFillMethod(FastUIImageFillMethod.Vertical);
				break;
			case FastUIStructureTestMode.FastImageRadial90:
				mFastImage.setType(FastUIImageType.Filled);
				mFastImage.setFillMethod(FastUIImageFillMethod.Radial90);
				break;
			case FastUIStructureTestMode.FastImageRadial180:
				mFastImage.setType(FastUIImageType.Filled);
				mFastImage.setFillMethod(FastUIImageFillMethod.Radial180);
				break;
			case FastUIStructureTestMode.FastImageRadial360:
			case FastUIStructureTestMode.FastImageFillAmountAnimation:
				mFastImage.setType(FastUIImageType.Filled);
				mFastImage.setFillMethod(FastUIImageFillMethod.Radial360);
				break;
			default:
				mFastImage.setType(FastUIImageType.Simple);
				break;
		}
	}
	// Case结束后恢复测试对象状态，避免可见性、Transform和临时对象泄漏到下一个Case。
	public void resetState()
	{
		if (mDynamicObject != null)
		{
			UnityEngine.Object.Destroy(mDynamicObject);
			mDynamicObject = null;
		}
		if (mRawClip != null)
		{
			mRawClip.enabled = false;
			mRawClip.setPadding(Vector4.zero);
		}
		if (mFastImageClip != null)
		{
			mFastImageClip.enabled = false;
			mFastImageClip.setPadding(Vector4.zero);
		}
		if (mGroupClip != null)
		{
			mGroupClip.enabled = false;
			mGroupClip.setPadding(Vector4.zero);
		}
		if (mClipGroupTransform != null)
		{
			mClipGroupTransform.sizeDelta = mClipGroupBaseSize;
		}
		if (mImages == null)
		{
			return;
		}
		if (mWindow != null && !mWindow.gameObject.activeSelf)
		{
			mWindow.gameObject.SetActive(true);
		}
		if (mWindowVisibility != null)
		{
			mWindowVisibility.setVisible(true);
		}
		if (mWindow != null)
		{
			setContainerPosition(mWindow, Vector3.zero);
			setContainerRotation(mWindow, Quaternion.identity);
			setContainerScale(mWindow, Vector3.one);
		}
		if (mGroups != null)
		{
			for (int i = 0; i < mGroups.Length; ++i)
			{
				if (mGroups[i] != null && !mGroups[i].gameObject.activeSelf)
				{
					mGroups[i].gameObject.SetActive(true);
				}
				if (mGroupVisibility != null && mGroupVisibility[i] != null)
				{
					mGroupVisibility[i].setVisible(true);
				}
				if (mGroups[i] != null)
				{
					if (i == 0)
					{
						setContainerPosition(mGroups[i], Vector3.zero);
					}
					setContainerRotation(mGroups[i], Quaternion.identity);
					setContainerScale(mGroups[i], Vector3.one);
				}
			}
		}
		for (int i = 0; i < mImages.Length; ++i)
		{
			FastUIGraphicElement image = mImages[i];
			if (image is FastImage fastImage)
			{
				fastImage.setSprite(mFastImageBaselineSpriteA);
				fastImage.setType(FastUIImageType.Simple);
				fastImage.setPreserveAspect(false);
				fastImage.setFillCenter(true);
				fastImage.setFillMethod(FastUIImageFillMethod.Horizontal);
				fastImage.setFillAmount(1.0f);
				fastImage.setFillClockwise(true);
				fastImage.setFillOrigin(0);
				fastImage.setPixelsPerUnitMultiplier(1.0f);
			}
			if (!image.gameObject.activeSelf)
			{
				image.gameObject.SetActive(true);
			}
			if (!image.enabled)
			{
				image.enabled = true;
			}
			image.setVisible(true);
			image.cull(false);
			image.setColor(Color.white);
			if (image is FastRawImage rawImage)
			{
				rawImage.setUVRect(new Rect(0.0f, 0.0f, 1.0f, 1.0f));
				rawImage.setTexture(mTextureA);
			}
			image.setMaterial(null);
			image.setSize(mItemSize);
			image.setLocalPosition(mImageBasePositions[i]);
		}
		if (mImages.Length > 0)
		{
			mImages[0].setAsFirstSibling();
		}
	}
	private FastRawImage getRawImageAtOrNear(int preferredIndex)
	{
		if (mImages == null || mImages.Length == 0)
		{
			return null;
		}
		preferredIndex = Mathf.Clamp(preferredIndex, 0, mImages.Length - 1);
		if (mImages[preferredIndex] is FastRawImage preferred)
		{
			return preferred;
		}
		for (int distance = 1; distance < mImages.Length; ++distance)
		{
			int left = preferredIndex - distance;
			if (left >= 0 && mImages[left] is FastRawImage leftRaw)
			{
				return leftRaw;
			}
			int right = preferredIndex + distance;
			if (right < mImages.Length && mImages[right] is FastRawImage rightRaw)
			{
				return rightRaw;
			}
		}
		return null;
	}
	private int getRawImageCount()
	{
		int count = 0;
		for (int i = 0; i < mImages.Length; ++i)
		{
			if (mImages[i] is FastRawImage)
			{
				++count;
			}
		}
		return count;
	}
	private void setBenchmarkTexture(FastUIGraphicElement element, Texture texture)
	{
		if (element is FastRawImage rawImage)
		{
			rawImage.setTexture(texture);
			return;
		}
		if (element is FastImage fastImage)
		{
			fastImage.setSprite(texture == mTextureB ? mFastImageBaselineSpriteB : mFastImageBaselineSpriteA);
		}
	}
	private Sprite createBenchmarkSprite(Texture2D texture, Vector4 border, string name)
	{
		if (texture == null)
		{
			return null;
		}
		Sprite sprite = Sprite.Create(texture, new Rect(0.0f, 0.0f, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100.0f, 0, SpriteMeshType.FullRect, border, false);
		sprite.name = name;
		sprite.hideFlags = HideFlags.HideAndDontSave;
		return sprite;
	}
	public void dispose()
	{
		if (mFastImageSprite != null)
		{
			UnityEngine.Object.Destroy(mFastImageSprite);
		}
		if (mFastImageBaselineSpriteA != null)
		{
			UnityEngine.Object.Destroy(mFastImageBaselineSpriteA);
		}
		if (mFastImageBaselineSpriteB != null)
		{
			UnityEngine.Object.Destroy(mFastImageBaselineSpriteB);
		}
		if (mFastImageTexture != null)
		{
			UnityEngine.Object.Destroy(mFastImageTexture);
		}
	}
}
