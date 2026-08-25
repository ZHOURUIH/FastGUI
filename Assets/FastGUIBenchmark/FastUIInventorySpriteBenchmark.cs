using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// 真实背包使用方式对比：小图全部使用Sprite/Image，同一图集内切换Sprite；RawImage不参与背包Item。
public static class FastUIInventorySpriteBenchmark
{
	private const int ITEM_COUNT = 2400;
	private const int COLUMN_COUNT = 10;
	private const int SPRITE_CHANGE_COUNT = 1400;
	private const int TEXT_CHANGE_COUNT = 1400;
	private const int SELECT_CHANGE_COUNT = 800;
	private const int WARMUP_COUNT = 3;
	private const int SAMPLE_COUNT = 12;
	private struct CompareResult
	{
		public string mName;
		public double mFastMS;
		public double mUGUIMS;
		public string mDetail;
	}
	private sealed class RuntimeScene
	{
		public GameObject mFastRoot;
		public FastCanvas mFastCanvas;
		public RectTransform mFastContent;
		public FastUIInventoryFastItemView[] mFastItems;
		public GameObject mUGUIRoot;
		public RectTransform mUGUIContent;
		public FastUIInventoryUGUIItemView[] mUGUIItems;
	}
	public static string run(GameObject fastItemPrefab, GameObject uguiItemPrefab, FastUIInventoryBenchmarkAtlas atlas, Material fastMaterial)
	{
		StringBuilder builder = new();
		builder.AppendLine("================ Inventory Sprite Usage Benchmark ==============================================================");
		builder.AppendLine("Purpose:按常规背包用法测试。Item小图全部使用Sprite/FastImage或Image；所有Sprite来自同一张Atlas Texture；RawImage只留给独立Texture专项测试。");
		if (!validateAssets(builder, fastItemPrefab, uguiItemPrefab, atlas))
		{
			return builder.ToString();
		}
		appendPrefabShape(builder, fastItemPrefab, uguiItemPrefab, atlas);
		RuntimeScene scene = null;
		List<CompareResult> results = new();
		try
		{
			scene = createRuntimeScene(fastItemPrefab, uguiItemPrefab, atlas, fastMaterial);
			runSpriteSwap(results, scene, atlas);
			runTextChange(results, scene);
			runSelectionChange(results, scene);
			runFullRebind(results, scene, atlas);
			runContentMove(results, scene);
			for (int i = 0; i < results.Count; ++i)
			{
				appendResult(builder, results[i]);
			}
			appendSummary(builder, results);
		}
		catch (Exception e)
		{
			builder.AppendLine("[InventorySprite Assert] Valid=False | Exception=" + e.GetType().FullName + " | Message=" + e.Message + " | Stack=" + e.StackTrace);
		}
		finally
		{
			disposeRuntimeScene(scene);
		}
		return builder.ToString();
	}
	private static bool validateAssets(StringBuilder builder, GameObject fastItemPrefab, GameObject uguiItemPrefab, FastUIInventoryBenchmarkAtlas atlas)
	{
		if (fastItemPrefab == null || uguiItemPrefab == null || atlas == null || atlas.mTexture == null || atlas.mItemIcons == null || atlas.mItemIcons.Length < 2)
		{
			builder.AppendLine("[InventorySprite Assert] Valid=False | Reason=Benchmark资源未生成或Scene引用缺失。请重新执行 FastGUI/Benchmark/初始化测试环境。");
			return false;
		}
		if (fastItemPrefab.GetComponent<FastUIInventoryFastItemView>() == null || uguiItemPrefab.GetComponent<FastUIInventoryUGUIItemView>() == null)
		{
			builder.AppendLine("[InventorySprite Assert] Valid=False | Reason=Inventory Item Prefab缺少View组件。请重新初始化测试环境。");
			return false;
		}
		return true;
	}
	private static void appendPrefabShape(StringBuilder builder, GameObject fastItemPrefab, GameObject uguiItemPrefab, FastUIInventoryBenchmarkAtlas atlas)
	{
		int fastImages = fastItemPrefab.GetComponentsInChildren<FastImage>(true).Length;
		int fastRawImages = fastItemPrefab.GetComponentsInChildren<FastRawImage>(true).Length;
		int fastTexts = fastItemPrefab.GetComponentsInChildren<FastText>(true).Length;
		int uguiImages = uguiItemPrefab.GetComponentsInChildren<Image>(true).Length;
		int uguiRawImages = uguiItemPrefab.GetComponentsInChildren<RawImage>(true).Length;
		int uguiTexts = uguiItemPrefab.GetComponentsInChildren<TextMeshProUGUI>(true).Length;
		bool sameShape = fastImages == uguiImages && fastRawImages == uguiRawImages && fastTexts == uguiTexts;
		bool normalUsage = fastImages > 0 && uguiImages > 0 && fastRawImages == 0 && uguiRawImages == 0;
		bool sameAtlas = validateSameAtlas(fastItemPrefab, uguiItemPrefab, atlas.mTexture);
		builder.AppendLine("[InventorySprite Shape] FastImage=" + fastImages + " | FastRawImage=" + fastRawImages + " | FastText=" + fastTexts +
			" | UGUIImage=" + uguiImages + " | UGUIRawImage=" + uguiRawImages + " | TMP=" + uguiTexts + " | SameShape=" + sameShape +
			" | NormalSpriteUsage=" + normalUsage + " | SameAtlasTexture=" + sameAtlas + " | Atlas=" + atlas.mTexture.width + "x" + atlas.mTexture.height +
			" | ItemIcons=" + atlas.mItemIcons.Length + " | Valid=" + (sameShape && normalUsage && sameAtlas));
	}
	private static bool validateSameAtlas(GameObject fastItemPrefab, GameObject uguiItemPrefab, Texture2D atlasTexture)
	{
		FastImage[] fastImages = fastItemPrefab.GetComponentsInChildren<FastImage>(true);
		for (int i = 0; i < fastImages.Length; ++i)
		{
			Sprite sprite = fastImages[i].getSprite();
			if (sprite != null && sprite.texture != atlasTexture)
			{
				return false;
			}
		}
		Image[] uguiImages = uguiItemPrefab.GetComponentsInChildren<Image>(true);
		for (int i = 0; i < uguiImages.Length; ++i)
		{
			Sprite sprite = uguiImages[i].sprite;
			if (sprite != null && sprite.texture != atlasTexture)
			{
				return false;
			}
		}
		return true;
	}
	private static RuntimeScene createRuntimeScene(GameObject fastItemPrefab, GameObject uguiItemPrefab, FastUIInventoryBenchmarkAtlas atlas, Material fastMaterial)
	{
		RuntimeScene scene = new();
		scene.mFastRoot = new GameObject("InventorySpriteBenchmark_FastGUI", typeof(RectTransform));
		scene.mFastRoot.SetActive(false);
		scene.mFastCanvas = scene.mFastRoot.AddComponent<FastCanvas>();
		if (fastMaterial != null)
		{
			scene.mFastCanvas.setDefaultMaterial(fastMaterial);
		}
		RectTransform fastViewport = createRect("Viewport", scene.mFastRoot.transform, new Vector2(720.0f, 720.0f), Vector3.zero);
		fastViewport.gameObject.AddComponent<FastRectMask2D>();
		scene.mFastContent = createRect("Content", fastViewport, new Vector2(760.0f, 24000.0f), Vector3.zero);
		scene.mFastItems = new FastUIInventoryFastItemView[ITEM_COUNT];
		for (int i = 0; i < ITEM_COUNT; ++i)
		{
			GameObject itemObject = UnityEngine.Object.Instantiate(fastItemPrefab, scene.mFastContent, false);
			itemObject.name = "Item_" + i;
			RectTransform rect = itemObject.transform as RectTransform;
			if (rect != null)
			{
				rect.localPosition = getItemPosition(i);
			}
			FastUIInventoryFastItemView item = itemObject.GetComponent<FastUIInventoryFastItemView>();
			setupFastItem(item, atlas, i);
			scene.mFastItems[i] = item;
		}
		scene.mUGUIRoot = new GameObject("InventorySpriteBenchmark_UGUI", typeof(RectTransform), typeof(Canvas));
		scene.mUGUIRoot.SetActive(false);
		Canvas uguiCanvas = scene.mUGUIRoot.GetComponent<Canvas>();
		uguiCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
		RectTransform uguiViewport = createRect("Viewport", scene.mUGUIRoot.transform, new Vector2(720.0f, 720.0f), Vector3.zero);
		uguiViewport.gameObject.AddComponent<RectMask2D>();
		scene.mUGUIContent = createRect("Content", uguiViewport, new Vector2(760.0f, 24000.0f), Vector3.zero);
		scene.mUGUIItems = new FastUIInventoryUGUIItemView[ITEM_COUNT];
		for (int i = 0; i < ITEM_COUNT; ++i)
		{
			GameObject itemObject = UnityEngine.Object.Instantiate(uguiItemPrefab, scene.mUGUIContent, false);
			itemObject.name = "Item_" + i;
			RectTransform rect = itemObject.transform as RectTransform;
			if (rect != null)
			{
				rect.localPosition = getItemPosition(i);
			}
			FastUIInventoryUGUIItemView item = itemObject.GetComponent<FastUIInventoryUGUIItemView>();
			setupUGUIItem(item, atlas, i);
			scene.mUGUIItems[i] = item;
		}
		scene.mFastRoot.SetActive(true);
		scene.mFastCanvas.flushFrameNow();
		scene.mUGUIRoot.SetActive(true);
		Canvas.ForceUpdateCanvases();
		return scene;
	}
	private static void setupFastItem(FastUIInventoryFastItemView item, FastUIInventoryBenchmarkAtlas atlas, int index)
	{
		item.mIcon.setSprite(atlas.getItemIcon(index));
		item.mCount.setText(((index % 99) + 1).ToString(CultureInfo.InvariantCulture));
		item.mLevel.setText(((index % 80) + 1).ToString(CultureInfo.InvariantCulture));
		item.mSelected.setVisible(false);
		item.mBindIcon.setVisible((index & 3) == 0);
		item.mLockIcon.setVisible((index & 7) == 0);
		item.mQualityFrame.setColor(getQualityColor(index));
	}
	private static void setupUGUIItem(FastUIInventoryUGUIItemView item, FastUIInventoryBenchmarkAtlas atlas, int index)
	{
		item.mIcon.sprite = atlas.getItemIcon(index);
		item.mCount.text = ((index % 99) + 1).ToString(CultureInfo.InvariantCulture);
		item.mLevel.text = ((index % 80) + 1).ToString(CultureInfo.InvariantCulture);
		item.mSelected.enabled = false;
		item.mBindIcon.enabled = (index & 3) == 0;
		item.mLockIcon.enabled = (index & 7) == 0;
		item.mQualityFrame.color = getQualityColor(index);
	}
	private static void runSpriteSwap(List<CompareResult> results, RuntimeScene scene, FastUIInventoryBenchmarkAtlas atlas)
	{
		double fast = measure(iteration =>
		{
			int offset = (iteration & 1) == 0 ? 3 : 7;
			for (int i = 0; i < SPRITE_CHANGE_COUNT; ++i)
			{
				scene.mFastItems[i].mIcon.setSprite(atlas.getItemIcon(i + offset));
			}
			scene.mFastCanvas.flushFrameNow();
		});
		double ugui = measure(iteration =>
		{
			int offset = (iteration & 1) == 0 ? 3 : 7;
			for (int i = 0; i < SPRITE_CHANGE_COUNT; ++i)
			{
				scene.mUGUIItems[i].mIcon.sprite = atlas.getItemIcon(i + offset);
			}
			Canvas.ForceUpdateCanvases();
		});
		results.Add(new CompareResult { mName = "IconSpriteSwapSameAtlas", mFastMS = fast, mUGUIMS = ugui, mDetail = "Changed=" + SPRITE_CHANGE_COUNT + "/" + ITEM_COUNT });
	}
	private static void runTextChange(List<CompareResult> results, RuntimeScene scene)
	{
		double fast = measure(iteration =>
		{
			int add = (iteration & 1) == 0 ? 10 : 20;
			for (int i = 0; i < TEXT_CHANGE_COUNT; ++i)
			{
				scene.mFastItems[i].mCount.setText(((i + add) % 999 + 1).ToString(CultureInfo.InvariantCulture));
			}
			scene.mFastCanvas.flushFrameNow();
		});
		double ugui = measure(iteration =>
		{
			int add = (iteration & 1) == 0 ? 10 : 20;
			for (int i = 0; i < TEXT_CHANGE_COUNT; ++i)
			{
				scene.mUGUIItems[i].mCount.text = ((i + add) % 999 + 1).ToString(CultureInfo.InvariantCulture);
			}
			Canvas.ForceUpdateCanvases();
		});
		results.Add(new CompareResult { mName = "CountTextChange", mFastMS = fast, mUGUIMS = ugui, mDetail = "Changed=" + TEXT_CHANGE_COUNT + "/" + ITEM_COUNT });
	}
	private static void runSelectionChange(List<CompareResult> results, RuntimeScene scene)
	{
		double fast = measure(iteration =>
		{
			bool visible = (iteration & 1) == 0;
			for (int i = 0; i < SELECT_CHANGE_COUNT; ++i)
			{
				scene.mFastItems[i].mSelected.setVisible(visible);
			}
			scene.mFastCanvas.flushFrameNow();
		});
		double ugui = measure(iteration =>
		{
			bool visible = (iteration & 1) == 0;
			for (int i = 0; i < SELECT_CHANGE_COUNT; ++i)
			{
				scene.mUGUIItems[i].mSelected.enabled = visible;
			}
			Canvas.ForceUpdateCanvases();
		});
		results.Add(new CompareResult { mName = "SelectionGraphicVisibility", mFastMS = fast, mUGUIMS = ugui, mDetail = "Changed=" + SELECT_CHANGE_COUNT + "/" + ITEM_COUNT + " | Semantics=GraphicVisible" });
	}
	private static void runFullRebind(List<CompareResult> results, RuntimeScene scene, FastUIInventoryBenchmarkAtlas atlas)
	{
		double fast = measure(iteration =>
		{
			int offset = (iteration & 1) == 0 ? 5 : 11;
			for (int i = 0; i < ITEM_COUNT; ++i)
			{
				FastUIInventoryFastItemView item = scene.mFastItems[i];
				item.mIcon.setSprite(atlas.getItemIcon(i + offset));
				item.mCount.setText(((i + offset) % 999 + 1).ToString(CultureInfo.InvariantCulture));
				item.mLevel.setText(((i + offset) % 100 + 1).ToString(CultureInfo.InvariantCulture));
				item.mQualityFrame.setColor(getQualityColor(i + offset));
				item.mSelected.setVisible(((i + offset) & 7) == 0);
			}
			scene.mFastCanvas.flushFrameNow();
		});
		double ugui = measure(iteration =>
		{
			int offset = (iteration & 1) == 0 ? 5 : 11;
			for (int i = 0; i < ITEM_COUNT; ++i)
			{
				FastUIInventoryUGUIItemView item = scene.mUGUIItems[i];
				item.mIcon.sprite = atlas.getItemIcon(i + offset);
				item.mCount.text = ((i + offset) % 999 + 1).ToString(CultureInfo.InvariantCulture);
				item.mLevel.text = ((i + offset) % 100 + 1).ToString(CultureInfo.InvariantCulture);
				item.mQualityFrame.color = getQualityColor(i + offset);
				item.mSelected.enabled = ((i + offset) & 7) == 0;
			}
			Canvas.ForceUpdateCanvases();
		});
		results.Add(new CompareResult { mName = "FullItemRebind", mFastMS = fast, mUGUIMS = ugui, mDetail = "Changed=" + ITEM_COUNT + "/" + ITEM_COUNT + " | Sprite+Text+Color+Selection" });
	}
	private static void runContentMove(List<CompareResult> results, RuntimeScene scene)
	{
		double fast = measure(iteration =>
		{
			Vector3 position = (iteration & 1) == 0 ? new Vector3(0.0f, 160.0f, 0.0f) : Vector3.zero;
			Vector3 oldPosition = scene.mFastContent.localPosition;
			scene.mFastContent.localPosition = position;
			scene.mFastCanvas.notifyTransformPositionChanged(scene.mFastContent, oldPosition);
			scene.mFastCanvas.flushFrameNow();
		});
		double ugui = measure(iteration =>
		{
			scene.mUGUIContent.localPosition = (iteration & 1) == 0 ? new Vector3(0.0f, 160.0f, 0.0f) : Vector3.zero;
			Canvas.ForceUpdateCanvases();
		});
		results.Add(new CompareResult { mName = "ContentScrollMove", mFastMS = fast, mUGUIMS = ugui, mDetail = "Items=" + ITEM_COUNT + " | Viewport=RectMask2D | RootMoveOnly=True" });
	}
	private static double measure(Action<int> action)
	{
		for (int i = 0; i < WARMUP_COUNT; ++i)
		{
			action(i);
		}
		double[] samples = new double[SAMPLE_COUNT];
		for (int i = 0; i < SAMPLE_COUNT; ++i)
		{
			long start = System.Diagnostics.Stopwatch.GetTimestamp();
			action(i + WARMUP_COUNT);
			samples[i] = (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
		}
		Array.Sort(samples);
		int middle = samples.Length >> 1;
		return (samples.Length & 1) != 0 ? samples[middle] : (samples[middle - 1] + samples[middle]) * 0.5;
	}
	private static void appendResult(StringBuilder builder, CompareResult result)
	{
		double ratio = result.mFastMS > 0.0 ? result.mUGUIMS / result.mFastMS : 0.0;
		string verdict = ratio < 1.0 ? "FastWorse" : ratio < 1.2 ? "NearParity" : "FastAdvantage";
		builder.AppendLine("[InventorySprite Compare] Case=" + result.mName + " | FastGUI=" + format(result.mFastMS) + "ms | UGUI=" + format(result.mUGUIMS) + "ms | UGUI/Fast=" + ratio.ToString("F2", CultureInfo.InvariantCulture) + "x | Verdict=" + verdict + " | " + result.mDetail);
	}
	private static void appendSummary(StringBuilder builder, List<CompareResult> results)
	{
		int worse = 0;
		int near = 0;
		double worstRatio = double.MaxValue;
		string worstName = "None";
		for (int i = 0; i < results.Count; ++i)
		{
			double ratio = results[i].mFastMS > 0.0 ? results[i].mUGUIMS / results[i].mFastMS : 0.0;
			if (ratio < 1.0) ++worse;
			else if (ratio < 1.2) ++near;
			if (ratio < worstRatio)
			{
				worstRatio = ratio;
				worstName = results[i].mName;
			}
		}
		builder.AppendLine("[InventorySprite Summary] Cases=" + results.Count + " | FastWorse=" + worse + " | NearParity=" + near + " | Worst=" + worstName + " | UGUI/Fast=" + (worstRatio == double.MaxValue ? "N/A" : worstRatio.ToString("F2", CultureInfo.InvariantCulture) + "x"));
	}
	private static RectTransform createRect(string name, Transform parent, Vector2 size, Vector3 position)
	{
		GameObject gameObject = new(name, typeof(RectTransform));
		RectTransform rect = gameObject.GetComponent<RectTransform>();
		rect.SetParent(parent, false);
		rect.anchorMin = new Vector2(0.5f, 0.5f);
		rect.anchorMax = new Vector2(0.5f, 0.5f);
		rect.pivot = new Vector2(0.5f, 0.5f);
		rect.sizeDelta = size;
		rect.localPosition = position;
		return rect;
	}
	private static Vector3 getItemPosition(int index)
	{
		const float step = 72.0f;
		return new Vector3((index % COLUMN_COUNT) * step, -(index / COLUMN_COUNT) * step, 0.0f);
	}
	private static Color getQualityColor(int index)
	{
		switch (index & 3)
		{
			case 0: return new Color(0.45f, 0.78f, 1.0f, 1.0f);
			case 1: return new Color(0.45f, 1.0f, 0.55f, 1.0f);
			case 2: return new Color(0.78f, 0.50f, 1.0f, 1.0f);
			default: return new Color(1.0f, 0.68f, 0.28f, 1.0f);
		}
	}
	private static string format(double value) { return value.ToString("F4", CultureInfo.InvariantCulture); }
	private static void disposeRuntimeScene(RuntimeScene scene)
	{
		if (scene == null)
		{
			return;
		}
		if (scene.mFastRoot != null)
		{
			scene.mFastRoot.SetActive(false);
			UnityEngine.Object.Destroy(scene.mFastRoot);
		}
		if (scene.mUGUIRoot != null)
		{
			scene.mUGUIRoot.SetActive(false);
			UnityEngine.Object.Destroy(scene.mUGUIRoot);
		}
	}
}
