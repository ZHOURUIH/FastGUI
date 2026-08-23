using TMPro;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.UI;

public class FastGUIPrefabBenchmarkGenerator : IPreprocessBuildWithReport
{
	protected const string RESOURCE_FOLDER = "Assets/Resources";
	protected const string BENCHMARK_FOLDER = "Assets/Resources/FastGUIBenchmark";
	protected const string FAST_PREFAB_PATH = "Assets/Resources/FastGUIBenchmark/FastGUI_Large.prefab";
	protected const string UGUI_PREFAB_PATH = "Assets/Resources/FastGUIBenchmark/UGUI_Large.prefab";
	protected const string GENERATOR_MARK = "FastGUI_V97_LargePrefab_500_v2";
	public int callbackOrder => -1000;
	public void OnPreprocessBuild(BuildReport report)
	{
		generateIfNeeded(false);
	}
	[MenuItem("Tools/FastGUI/Benchmark/Generate V97 Large Prefabs")]
	public static void generateFromMenu()
	{
		generateIfNeeded(true);
	}
	protected static void generateIfNeeded(bool force)
	{
		ensureFolder(RESOURCE_FOLDER);
		ensureFolder(BENCHMARK_FOLDER);
		if (!force && isCurrent(FAST_PREFAB_PATH) && isCurrent(UGUI_PREFAB_PATH))
		{
			return;
		}
		TMP_FontAsset font = TMP_Settings.defaultFontAsset;
		if (font == null)
		{
			Debug.LogError("FastGUI V97 Prefab Benchmark无法生成：TMP_Settings.defaultFontAsset为空。");
			return;
		}
		GameObject fastRoot = null;
		GameObject uguiRoot = null;
		try
		{
			fastRoot = createFastPrefabRoot(font);
			uguiRoot = createUGUIPrefabRoot(font);
			PrefabUtility.SaveAsPrefabAsset(fastRoot, FAST_PREFAB_PATH);
			PrefabUtility.SaveAsPrefabAsset(uguiRoot, UGUI_PREFAB_PATH);
			AssetDatabase.ImportAsset(FAST_PREFAB_PATH, ImportAssetOptions.ForceSynchronousImport);
			AssetDatabase.ImportAsset(UGUI_PREFAB_PATH, ImportAssetOptions.ForceSynchronousImport);
			setImporterMark(FAST_PREFAB_PATH);
			setImporterMark(UGUI_PREFAB_PATH);
			AssetDatabase.SaveAssets();
			AssetDatabase.Refresh();
			GameObject savedFast = AssetDatabase.LoadAssetAtPath<GameObject>(FAST_PREFAB_PATH);
			GameObject savedUGUI = AssetDatabase.LoadAssetAtPath<GameObject>(UGUI_PREFAB_PATH);
			if (!validateGeneratedHierarchy(savedFast, savedUGUI, out string validationError))
			{
				throw new BuildFailedException("FastGUI V97 Prefab Benchmark生成结果不正确:" + validationError);
			}
			Debug.Log("FastGUI V97 Large Prefab Benchmark已生成并通过Hierarchy校验：FastGUI/UGUI各" +
				FastUIPrefabLoadBenchmark.LARGE_PREFAB_ITEM_COUNT + "个Item。");
		}
		finally
		{
			if (fastRoot != null)
			{
				Object.DestroyImmediate(fastRoot);
			}
			if (uguiRoot != null)
			{
				Object.DestroyImmediate(uguiRoot);
			}
		}
	}
	protected static bool isCurrent(string path)
	{
		if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null)
		{
			return false;
		}
		AssetImporter importer = AssetImporter.GetAtPath(path);
		return importer != null && importer.userData == GENERATOR_MARK;
	}
	protected static void setImporterMark(string path)
	{
		AssetImporter importer = AssetImporter.GetAtPath(path);
		if (importer == null)
		{
			return;
		}
		importer.userData = GENERATOR_MARK;
		importer.SaveAndReimport();
	}
	protected static void ensureFolder(string path)
	{
		if (AssetDatabase.IsValidFolder(path))
		{
			return;
		}
		int split = path.LastIndexOf('/');
		string parent = path.Substring(0, split);
		string name = path.Substring(split + 1);
		ensureFolder(parent);
		AssetDatabase.CreateFolder(parent, name);
	}
	protected static GameObject createFastPrefabRoot(TMP_FontAsset font)
	{
		GameObject root = new("FastGUI_Large", typeof(RectTransform), typeof(FastCanvas));
		RectTransform rootRect = root.GetComponent<RectTransform>();
		setupRect(rootRect, new Vector2(1200.0f, 900.0f), Vector3.zero);
		FastCanvas canvas = root.GetComponent<FastCanvas>();
		canvas.setSortingLayer("Default");
		canvas.setSortingOrder(-500);
		RectTransform content = createRect("Content", rootRect, new Vector2(1100.0f, 5000.0f), Vector3.zero);
		content.gameObject.AddComponent<FastSOARenderGroup>();
		for (int i = 0; i < FastUIPrefabLoadBenchmark.LARGE_PREFAB_ITEM_COUNT; ++i)
		{
			createFastItem(content, font, i);
		}
		canvas.flushFrameNow();
		return root;
	}
	protected static GameObject createUGUIPrefabRoot(TMP_FontAsset font)
	{
		GameObject root = new("UGUI_Large", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
		RectTransform rootRect = root.GetComponent<RectTransform>();
		setupRect(rootRect, new Vector2(1200.0f, 900.0f), Vector3.zero);
		Canvas canvas = root.GetComponent<Canvas>();
		canvas.renderMode = RenderMode.ScreenSpaceOverlay;
		canvas.sortingOrder = -500;
		CanvasScaler scaler = root.GetComponent<CanvasScaler>();
		scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
		RectTransform content = createRect("Content", rootRect, new Vector2(1100.0f, 5000.0f), Vector3.zero);
		for (int i = 0; i < FastUIPrefabLoadBenchmark.LARGE_PREFAB_ITEM_COUNT; ++i)
		{
			createUGUIItem(content, font, i);
		}
		Canvas.ForceUpdateCanvases();
		return root;
	}
	protected static void createFastItem(RectTransform parent, TMP_FontAsset font, int index)
	{
		Vector3 position = getItemPosition(index);
		RectTransform root = createRect("Item_" + index, parent, new Vector2(100.0f, 100.0f), position);
		createFastImage("Background", root, new Vector2(96.0f, 96.0f), Vector3.zero, new Color(0.16f, 0.17f, 0.20f, 1.0f));
		RectTransform content = createRect("Content", root, new Vector2(100.0f, 100.0f), Vector3.zero);
		RectTransform state = createRect("State", root, new Vector2(100.0f, 100.0f), Vector3.zero);
		RectTransform text = createRect("Text", root, new Vector2(100.0f, 100.0f), Vector3.zero);
		createFastImage("Icon", content, new Vector2(58.0f, 58.0f), new Vector3(0.0f, 7.0f, 0.0f), Color.white);
		createFastImage("Quality", content, new Vector2(64.0f, 64.0f), new Vector3(0.0f, 7.0f, 0.0f), getQualityColor(index));
		createFastImage("Bind", state, new Vector2(16.0f, 16.0f), new Vector3(-29.0f, 29.0f, 0.0f), new Color(0.35f, 0.80f, 1.0f, 1.0f));
		createFastImage("Lock", state, new Vector2(16.0f, 16.0f), new Vector3(29.0f, 29.0f, 0.0f), new Color(1.0f, 0.65f, 0.2f, 1.0f));
		createFastText("Count", text, font, new Vector2(50.0f, 20.0f), new Vector3(21.0f, -32.0f, 0.0f), (index % 999).ToString(), 15.0f);
		createFastText("Name", text, font, new Vector2(88.0f, 20.0f), new Vector3(0.0f, -48.0f, 0.0f), "Item" + index, 14.0f);
	}
	protected static void createUGUIItem(RectTransform parent, TMP_FontAsset font, int index)
	{
		Vector3 position = getItemPosition(index);
		RectTransform root = createRect("Item_" + index, parent, new Vector2(100.0f, 100.0f), position);
		createUGUIImage("Background", root, new Vector2(96.0f, 96.0f), Vector3.zero, new Color(0.16f, 0.17f, 0.20f, 1.0f));
		RectTransform content = createRect("Content", root, new Vector2(100.0f, 100.0f), Vector3.zero);
		RectTransform state = createRect("State", root, new Vector2(100.0f, 100.0f), Vector3.zero);
		RectTransform text = createRect("Text", root, new Vector2(100.0f, 100.0f), Vector3.zero);
		createUGUIImage("Icon", content, new Vector2(58.0f, 58.0f), new Vector3(0.0f, 7.0f, 0.0f), Color.white);
		createUGUIImage("Quality", content, new Vector2(64.0f, 64.0f), new Vector3(0.0f, 7.0f, 0.0f), getQualityColor(index));
		createUGUIImage("Bind", state, new Vector2(16.0f, 16.0f), new Vector3(-29.0f, 29.0f, 0.0f), new Color(0.35f, 0.80f, 1.0f, 1.0f));
		createUGUIImage("Lock", state, new Vector2(16.0f, 16.0f), new Vector3(29.0f, 29.0f, 0.0f), new Color(1.0f, 0.65f, 0.2f, 1.0f));
		createUGUIText("Count", text, font, new Vector2(50.0f, 20.0f), new Vector3(21.0f, -32.0f, 0.0f), (index % 999).ToString(), 15.0f);
		createUGUIText("Name", text, font, new Vector2(88.0f, 20.0f), new Vector3(0.0f, -48.0f, 0.0f), "Item" + index, 14.0f);
	}
	protected static FastRawImage createFastImage(string name, RectTransform parent, Vector2 size, Vector3 position, Color color)
	{
		RectTransform rect = createRect(name, parent, size, position);
		FastRawImage image = rect.gameObject.AddComponent<FastRawImage>();
		image.setColor(color);
		return image;
	}
	protected static FastText createFastText(string name, RectTransform parent, TMP_FontAsset font, Vector2 size, Vector3 position, string value, float fontSize)
	{
		RectTransform rect = createRect(name, parent, size, position);
		FastText text = rect.gameObject.AddComponent<FastText>();
		text.setFont(font);
		text.setFontSize(fontSize);
		text.setText(value);
		text.setWordWrap(false);
		text.setHorizontalAlignment(FastUITextHorizontalAlignment.Center);
		text.setVerticalAlignment(FastUITextVerticalAlignment.Middle);
		return text;
	}
	protected static RawImage createUGUIImage(string name, RectTransform parent, Vector2 size, Vector3 position, Color color)
	{
		RectTransform rect = createRect(name, parent, size, position);
		RawImage image = rect.gameObject.AddComponent<RawImage>();
		image.color = color;
		image.raycastTarget = false;
		return image;
	}
	protected static TextMeshProUGUI createUGUIText(string name, RectTransform parent, TMP_FontAsset font, Vector2 size, Vector3 position, string value, float fontSize)
	{
		RectTransform rect = createRect(name, parent, size, position);
		TextMeshProUGUI text = rect.gameObject.AddComponent<TextMeshProUGUI>();
		text.font = font;
		text.fontSize = fontSize;
		text.text = value;
		text.alignment = TextAlignmentOptions.Center;
		text.raycastTarget = false;
		text.enableWordWrapping = false;
		text.overflowMode = TextOverflowModes.Overflow;
		return text;
	}
	protected static RectTransform createRect(string name, Transform parent, Vector2 size, Vector3 position)
	{
		GameObject gameObject = new(name, typeof(RectTransform));
		RectTransform rect = gameObject.GetComponent<RectTransform>();
		rect.SetParent(parent, false);
		setupRect(rect, size, position);
		return rect;
	}
	protected static void setupRect(RectTransform rect, Vector2 size, Vector3 position)
	{
		rect.anchorMin = new Vector2(0.5f, 0.5f);
		rect.anchorMax = new Vector2(0.5f, 0.5f);
		rect.pivot = new Vector2(0.5f, 0.5f);
		rect.sizeDelta = size;
		rect.localPosition = position;
		rect.localScale = Vector3.one;
		rect.localRotation = Quaternion.identity;
	}
	protected static Vector3 getItemPosition(int index)
	{
		int column = index % 10;
		int row = index / 10;
		return new Vector3(-495.0f + column * 110.0f, 2400.0f - row * 110.0f, 0.0f);
	}
	protected static bool validateGeneratedHierarchy(GameObject fastPrefab, GameObject uguiPrefab, out string error)
	{
		error = string.Empty;
		if (fastPrefab == null || uguiPrefab == null)
		{
			error = "Prefab为空";
			return false;
		}
		Transform fastContent = fastPrefab.transform.Find("Content");
		Transform uguiContent = uguiPrefab.transform.Find("Content");
		if (fastContent == null || uguiContent == null)
		{
			error = "缺少Content";
			return false;
		}
		if (!compareHierarchy(fastContent, uguiContent, out error))
		{
			return false;
		}
		for (int i = 0; i < FastUIPrefabLoadBenchmark.LARGE_PREFAB_ITEM_COUNT; ++i)
		{
			Transform fastItem = fastContent.Find("Item_" + i);
			Transform uguiItem = uguiContent.Find("Item_" + i);
			if (!isBackgroundFirst(fastItem) || !isBackgroundFirst(uguiItem))
			{
				error = "Item_" + i + "的Background不是Sibling 0";
				return false;
			}
		}
		return true;
	}
	protected static bool compareHierarchy(Transform fast, Transform ugui, out string error)
	{
		error = string.Empty;
		if (fast == null || ugui == null)
		{
			error = "Hierarchy节点为空";
			return false;
		}
		if (fast.childCount != ugui.childCount)
		{
			error = fast.name + " ChildCount " + fast.childCount + " != " + ugui.childCount;
			return false;
		}
		for (int i = 0; i < fast.childCount; ++i)
		{
			Transform fastChild = fast.GetChild(i);
			Transform uguiChild = ugui.GetChild(i);
			if (fastChild.name != uguiChild.name)
			{
				error = fast.name + " Sibling[" + i + "] " + fastChild.name + " != " + uguiChild.name;
				return false;
			}
			if (!compareHierarchy(fastChild, uguiChild, out error))
			{
				return false;
			}
		}
		return true;
	}
	protected static bool isBackgroundFirst(Transform item)
	{
		return item != null && item.childCount > 0 && item.GetChild(0).name == "Background";
	}
	protected static Color getQualityColor(int index)
	{
		switch (index & 3)
		{
			case 0: return new Color(0.65f, 0.65f, 0.65f, 1.0f);
			case 1: return new Color(0.35f, 0.75f, 1.0f, 1.0f);
			case 2: return new Color(0.70f, 0.45f, 1.0f, 1.0f);
			default: return new Color(1.0f, 0.60f, 0.20f, 1.0f);
		}
	}
}
