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
	protected const string FAST_PREFAB_PATH = BENCHMARK_FOLDER + "/FastGUI_Large.prefab";
	protected const string UGUI_PREFAB_PATH = BENCHMARK_FOLDER + "/UGUI_Large.prefab";
	protected const string ATLAS_TEXTURE_PATH = BENCHMARK_FOLDER + "/FastGUI_InventoryAtlas.png";
	protected const string ATLAS_LEGACY_ASSET_PATH = BENCHMARK_FOLDER + "/FastGUI_InventoryAtlasSprites.asset";
	protected const string GENERATOR_MARK = "FastGUI_NormalInventorySpritePrefab";
	protected const int ATLAS_CELL_SIZE = 64;
	protected const int ATLAS_COLUMNS = 8;
	protected const int ATLAS_ROWS = 4;
	protected const int ATLAS_ICON_COUNT = 24;
	public int callbackOrder => -1000;
	public void OnPreprocessBuild(BuildReport report) { generateIfNeeded(false); }
	[InitializeOnLoadMethod]
	protected static void initializeOnLoad() { EditorApplication.delayCall += () => generateIfNeeded(false); }
	[MenuItem("Tools/FastGUI/Benchmark/Generate Normal Inventory Prefabs")]
	public static void generateFromMenu() { generateIfNeeded(true); }
	protected static void generateIfNeeded(bool force)
	{
		ensureFolder(RESOURCE_FOLDER);
		ensureFolder(BENCHMARK_FOLDER);
		if (!force && isCurrent(FAST_PREFAB_PATH) && isCurrent(UGUI_PREFAB_PATH) && validateCurrentSpriteUsage())
		{
			return;
		}
		TMP_FontAsset font = TMP_Settings.defaultFontAsset;
		if (font == null)
		{
			Debug.LogError("FastGUI Prefab Benchmark无法生成：TMP_Settings.defaultFontAsset为空。");
			return;
		}
		FastUIInventoryBenchmarkAtlas atlas = createInventoryAtlas(force);
		if (atlas == null || atlas.mTexture == null || atlas.mItemIcons == null || atlas.mItemIcons.Length == 0)
		{
			Debug.LogError("FastGUI Prefab Benchmark无法生成：背包Sprite图集生成失败。");
			return;
		}
		GameObject fastRoot = null;
		GameObject uguiRoot = null;
		try
		{
			fastRoot = createFastPrefabRoot(font, atlas);
			uguiRoot = createUGUIPrefabRoot(font, atlas);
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
			if (!validateGeneratedHierarchy(savedFast, savedUGUI, atlas, out string validationError))
			{
				throw new BuildFailedException("FastGUI Prefab Benchmark生成结果不正确:" + validationError);
			}
			Debug.Log("FastGUI正常背包Prefab Benchmark已生成：FastGUI/UGUI各" + FastUIPrefabLoadBenchmark.LARGE_PREFAB_ITEM_COUNT +
				"个Item，图片全部使用同一Atlas中的Sprite；FastGUI使用FastImage，UGUI使用Image。\nFast:" + FAST_PREFAB_PATH +
				"\nUGUI:" + UGUI_PREFAB_PATH + "\nAtlas:" + ATLAS_TEXTURE_PATH);
		}
		finally
		{
			if (fastRoot != null) { Object.DestroyImmediate(fastRoot); }
			if (uguiRoot != null) { Object.DestroyImmediate(uguiRoot); }
		}
	}
	protected static bool isCurrent(string path)
	{
		if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null) { return false; }
		AssetImporter importer = AssetImporter.GetAtPath(path);
		return importer != null && importer.userData == GENERATOR_MARK;
	}
	protected static bool validateCurrentSpriteUsage()
	{
		GameObject fast = AssetDatabase.LoadAssetAtPath<GameObject>(FAST_PREFAB_PATH);
		GameObject ugui = AssetDatabase.LoadAssetAtPath<GameObject>(UGUI_PREFAB_PATH);
		if (fast == null || ugui == null) { return false; }
		TextureImporter importer = AssetImporter.GetAtPath(ATLAS_TEXTURE_PATH) as TextureImporter;
		bool multiSpriteAtlas = importer != null && importer.textureType == TextureImporterType.Sprite && importer.spriteImportMode == SpriteImportMode.Multiple && countSprites(ATLAS_TEXTURE_PATH) == ATLAS_COLUMNS * ATLAS_ROWS;
		return multiSpriteAtlas && fast.GetComponentsInChildren<FastImage>(true).Length > 0 && fast.GetComponentsInChildren<FastRawImage>(true).Length == 0 &&
			ugui.GetComponentsInChildren<Image>(true).Length > 0 && ugui.GetComponentsInChildren<RawImage>(true).Length == 0;
	}
	protected static void setImporterMark(string path)
	{
		AssetImporter importer = AssetImporter.GetAtPath(path);
		if (importer == null) { return; }
		importer.userData = GENERATOR_MARK;
		importer.SaveAndReimport();
	}
	protected static void ensureFolder(string path)
	{
		if (AssetDatabase.IsValidFolder(path)) { return; }
		int split = path.LastIndexOf('/');
		string parent = path.Substring(0, split);
		string name = path.Substring(split + 1);
		ensureFolder(parent);
		AssetDatabase.CreateFolder(parent, name);
	}
	protected static FastUIInventoryBenchmarkAtlas createInventoryAtlas(bool force)
	{
		Texture2D atlasTexture = ensureAtlasTexture(force);
		if (atlasTexture == null) { return null; }
		UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath(ATLAS_TEXTURE_PATH);
		FastUIInventoryBenchmarkAtlas atlas = new()
		{
			mTexture = atlasTexture,
			mSlotBackground = findSprite(assets, "SlotBackground"),
			mQualityFrame = findSprite(assets, "QualityFrame"),
			mBindIcon = findSprite(assets, "BindIcon"),
			mLockIcon = findSprite(assets, "LockIcon"),
			mSelected = findSprite(assets, "Selected"),
			mHeaderBackground = findSprite(assets, "HeaderBackground"),
			mTabBackground = findSprite(assets, "TabBackground"),
			mDetailBackground = findSprite(assets, "DetailBackground"),
			mItemIcons = new Sprite[ATLAS_ICON_COUNT],
		};
		for (int i = 0; i < atlas.mItemIcons.Length; ++i) { atlas.mItemIcons[i] = findSprite(assets, "ItemIcon_" + i.ToString("D2")); }
		return atlas;
	}
	protected static Texture2D ensureAtlasTexture(bool force)
	{
		Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(ATLAS_TEXTURE_PATH);
		TextureImporter importer = AssetImporter.GetAtPath(ATLAS_TEXTURE_PATH) as TextureImporter;
		bool multiSpriteReady = texture != null && importer != null && importer.textureType == TextureImporterType.Sprite && importer.spriteImportMode == SpriteImportMode.Multiple && countSprites(ATLAS_TEXTURE_PATH) == ATLAS_COLUMNS * ATLAS_ROWS;
		if (force || !multiSpriteReady)
		{
			AssetDatabase.DeleteAsset(ATLAS_LEGACY_ASSET_PATH);
			generateAtlasPNG();
			AssetDatabase.ImportAsset(ATLAS_TEXTURE_PATH, ImportAssetOptions.ForceSynchronousImport);
			configureAtlasImporter();
		}
		return AssetDatabase.LoadAssetAtPath<Texture2D>(ATLAS_TEXTURE_PATH);
	}
	protected static void configureAtlasImporter()
	{
		TextureImporter importer = AssetImporter.GetAtPath(ATLAS_TEXTURE_PATH) as TextureImporter;
		if (importer == null) { throw new BuildFailedException("无法获得MultiSprite Atlas TextureImporter:" + ATLAS_TEXTURE_PATH); }
		importer.textureType = TextureImporterType.Sprite;
		importer.spriteImportMode = SpriteImportMode.Multiple;
		importer.spritePixelsPerUnit = 100.0f;
		importer.sRGBTexture = true;
		importer.alphaIsTransparency = true;
		importer.mipmapEnabled = false;
		importer.wrapMode = TextureWrapMode.Clamp;
		importer.filterMode = FilterMode.Bilinear;
		importer.textureCompression = TextureImporterCompression.Uncompressed;
		importer.maxTextureSize = ATLAS_CELL_SIZE * ATLAS_COLUMNS;
		importer.isReadable = false;
		TextureImporterSettings settings = new();
		importer.ReadTextureSettings(settings);
		settings.spriteMeshType = SpriteMeshType.FullRect;
		importer.SetTextureSettings(settings);
		SpriteMetaData[] sprites = new SpriteMetaData[ATLAS_COLUMNS * ATLAS_ROWS];
		Vector4 slicedBorder = new(10.0f, 10.0f, 10.0f, 10.0f);
		sprites[0] = createSpriteMetaData("SlotBackground", 0, slicedBorder);
		sprites[1] = createSpriteMetaData("QualityFrame", 1, Vector4.zero);
		sprites[2] = createSpriteMetaData("BindIcon", 2, Vector4.zero);
		sprites[3] = createSpriteMetaData("LockIcon", 3, Vector4.zero);
		sprites[4] = createSpriteMetaData("Selected", 4, Vector4.zero);
		sprites[5] = createSpriteMetaData("HeaderBackground", 5, slicedBorder);
		sprites[6] = createSpriteMetaData("TabBackground", 6, slicedBorder);
		sprites[7] = createSpriteMetaData("DetailBackground", 7, slicedBorder);
		for (int i = 0; i < ATLAS_ICON_COUNT; ++i) { sprites[8 + i] = createSpriteMetaData("ItemIcon_" + i.ToString("D2"), 8 + i, Vector4.zero); }
		var spritesheetProperty = typeof(TextureImporter).GetProperty("spritesheet");
		if (spritesheetProperty == null)
		{
			throw new BuildFailedException("当前Unity版本无法通过TextureImporter配置Multiple Sprite数据。");
		}
		spritesheetProperty.SetValue(importer, sprites);
		importer.SaveAndReimport();
	}
	protected static SpriteMetaData createSpriteMetaData(string name, int cellIndex, Vector4 border)
	{
		int x = (cellIndex % ATLAS_COLUMNS) * ATLAS_CELL_SIZE;
		int y = (cellIndex / ATLAS_COLUMNS) * ATLAS_CELL_SIZE;
		return new SpriteMetaData { name = name, rect = new Rect(x, y, ATLAS_CELL_SIZE, ATLAS_CELL_SIZE), alignment = (int)SpriteAlignment.Center, pivot = new Vector2(0.5f, 0.5f), border = border };
	}
	protected static Sprite findSprite(UnityEngine.Object[] assets, string name)
	{
		for (int i = 0; i < assets.Length; ++i) { if (assets[i] is Sprite sprite && sprite.name == name) { return sprite; } }
		return null;
	}
	protected static int countSprites(string assetPath)
	{
		UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath(assetPath);
		int count = 0;
		for (int i = 0; i < assets.Length; ++i) { if (assets[i] is Sprite) { ++count; } }
		return count;
	}
	protected static void generateAtlasPNG()
	{
		int width = ATLAS_CELL_SIZE * ATLAS_COLUMNS;
		int height = ATLAS_CELL_SIZE * ATLAS_ROWS;
		Texture2D texture = new(width, height, TextureFormat.RGBA32, false, false);
		texture.SetPixels32(new Color32[width * height]);
		for (int cell = 0; cell < ATLAS_COLUMNS * ATLAS_ROWS; ++cell)
		{
			int startX = (cell % ATLAS_COLUMNS) * ATLAS_CELL_SIZE;
			int startY = (cell / ATLAS_COLUMNS) * ATLAS_CELL_SIZE;
			for (int y = 0; y < ATLAS_CELL_SIZE; ++y)
			{
				for (int x = 0; x < ATLAS_CELL_SIZE; ++x) { texture.SetPixel(startX + x, startY + y, getAtlasPixel(cell, x, y)); }
			}
		}
		texture.Apply(false, false);
		System.IO.File.WriteAllBytes(System.IO.Path.GetFullPath(ATLAS_TEXTURE_PATH), texture.EncodeToPNG());
		UnityEngine.Object.DestroyImmediate(texture);
	}
	protected static Color getAtlasPixel(int cellIndex, int x, int y)
	{
		float nx = (x + 0.5f) / ATLAS_CELL_SIZE * 2.0f - 1.0f;
		float ny = (y + 0.5f) / ATLAS_CELL_SIZE * 2.0f - 1.0f;
		bool edge4 = x < 4 || y < 4 || x >= ATLAS_CELL_SIZE - 4 || y >= ATLAS_CELL_SIZE - 4;
		bool edge8 = x < 8 || y < 8 || x >= ATLAS_CELL_SIZE - 8 || y >= ATLAS_CELL_SIZE - 8;
		if (cellIndex == 0) return edge4 ? new Color(0.35f, 0.38f, 0.46f, 1.0f) : new Color(0.10f, 0.11f, 0.14f, 0.88f);
		if (cellIndex == 1) return edge4 ? Color.white : Color.clear;
		if (cellIndex == 2) return Mathf.Abs(nx + ny) < 0.16f || Mathf.Abs(nx + ny - 0.35f) < 0.12f ? new Color(0.15f, 0.75f, 1.0f, 1.0f) : Color.clear;
		if (cellIndex == 3) return Mathf.Abs(nx) < 0.34f && ny < 0.25f && ny > -0.45f || (nx * nx + (ny - 0.25f) * (ny - 0.25f) < 0.13f && ny > 0.1f) ? new Color(1.0f, 0.60f, 0.10f, 1.0f) : Color.clear;
		if (cellIndex == 4) return edge8 ? new Color(1.0f, 0.85f, 0.05f, 1.0f) : Color.clear;
		if (cellIndex == 5) return edge4 ? new Color(0.30f, 0.36f, 0.52f, 1.0f) : new Color(0.10f, 0.14f, 0.24f, 1.0f);
		if (cellIndex == 6) return edge4 ? new Color(0.42f, 0.50f, 0.70f, 1.0f) : new Color(0.18f, 0.22f, 0.32f, 1.0f);
		if (cellIndex == 7) return edge4 ? new Color(0.28f, 0.30f, 0.38f, 1.0f) : new Color(0.11f, 0.12f, 0.16f, 1.0f);
		int iconIndex = cellIndex - 8;
		float hue = (iconIndex * 0.137f) % 1.0f;
		Color baseColor = Color.HSVToRGB(hue, 0.62f, 0.96f);
		float radius = Mathf.Sqrt(nx * nx + ny * ny);
		bool diamond = Mathf.Abs(nx) + Mathf.Abs(ny) < 0.72f;
		bool ring = radius > 0.35f && radius < 0.68f;
		bool cross = Mathf.Abs(nx) < 0.16f || Mathf.Abs(ny) < 0.16f;
		bool shape = iconIndex % 3 == 0 ? diamond : iconIndex % 3 == 1 ? ring : cross && radius < 0.72f;
		if (!shape) return Color.clear;
		float highlight = Mathf.Clamp01(1.15f - radius * 0.45f);
		return new Color(baseColor.r * highlight, baseColor.g * highlight, baseColor.b * highlight, 1.0f);
	}
	protected static GameObject createFastPrefabRoot(TMP_FontAsset font, FastUIInventoryBenchmarkAtlas atlas)
	{
		GameObject root = new("FastGUI_Large", typeof(RectTransform), typeof(FastCanvas));
		RectTransform rootRect = root.GetComponent<RectTransform>();
		setupRect(rootRect, new Vector2(1200.0f, 900.0f), Vector3.zero);
		FastCanvas canvas = root.GetComponent<FastCanvas>();
		canvas.setSortingLayer("Default");
		canvas.setSortingOrder(-500);
		RectTransform content = createRect("Content", rootRect, new Vector2(1100.0f, 5000.0f), Vector3.zero);
		content.gameObject.AddComponent<FastSOARenderGroup>();
		for (int i = 0; i < FastUIPrefabLoadBenchmark.LARGE_PREFAB_ITEM_COUNT; ++i) { createFastItem(content, font, atlas, i); }
		canvas.flushFrameNow();
		return root;
	}
	protected static GameObject createUGUIPrefabRoot(TMP_FontAsset font, FastUIInventoryBenchmarkAtlas atlas)
	{
		GameObject root = new("UGUI_Large", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
		RectTransform rootRect = root.GetComponent<RectTransform>();
		setupRect(rootRect, new Vector2(1200.0f, 900.0f), Vector3.zero);
		Canvas canvas = root.GetComponent<Canvas>();
		canvas.renderMode = RenderMode.ScreenSpaceOverlay;
		canvas.sortingOrder = -500;
		root.GetComponent<CanvasScaler>().uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
		RectTransform content = createRect("Content", rootRect, new Vector2(1100.0f, 5000.0f), Vector3.zero);
		for (int i = 0; i < FastUIPrefabLoadBenchmark.LARGE_PREFAB_ITEM_COUNT; ++i) { createUGUIItem(content, font, atlas, i); }
		Canvas.ForceUpdateCanvases();
		return root;
	}
	protected static void createFastItem(RectTransform parent, TMP_FontAsset font, FastUIInventoryBenchmarkAtlas atlas, int index)
	{
		RectTransform root = createRect("Item_" + index, parent, new Vector2(100.0f, 100.0f), getItemPosition(index));
		createFastImage("Background", root, atlas.mSlotBackground, FastUIImageType.Sliced, new Vector2(96.0f, 96.0f), Vector3.zero, Color.white);
		RectTransform content = createRect("Content", root, new Vector2(100.0f, 100.0f), Vector3.zero);
		RectTransform state = createRect("State", root, new Vector2(100.0f, 100.0f), Vector3.zero);
		RectTransform text = createRect("Text", root, new Vector2(100.0f, 100.0f), Vector3.zero);
		createFastImage("Icon", content, atlas.getItemIcon(index), FastUIImageType.Simple, new Vector2(58.0f, 58.0f), new Vector3(0.0f, 7.0f, 0.0f), Color.white);
		createFastImage("Quality", content, atlas.mQualityFrame, FastUIImageType.Simple, new Vector2(64.0f, 64.0f), new Vector3(0.0f, 7.0f, 0.0f), getQualityColor(index));
		createFastImage("Bind", state, atlas.mBindIcon, FastUIImageType.Simple, new Vector2(16.0f, 16.0f), new Vector3(-29.0f, 29.0f, 0.0f), Color.white);
		createFastImage("Lock", state, atlas.mLockIcon, FastUIImageType.Simple, new Vector2(16.0f, 16.0f), new Vector3(29.0f, 29.0f, 0.0f), Color.white);
		createFastText("Count", text, font, new Vector2(50.0f, 20.0f), new Vector3(21.0f, -32.0f, 0.0f), (index % 999).ToString(), 15.0f);
		createFastText("Name", text, font, new Vector2(88.0f, 20.0f), new Vector3(0.0f, -48.0f, 0.0f), "Item" + index, 14.0f);
	}
	protected static void createUGUIItem(RectTransform parent, TMP_FontAsset font, FastUIInventoryBenchmarkAtlas atlas, int index)
	{
		RectTransform root = createRect("Item_" + index, parent, new Vector2(100.0f, 100.0f), getItemPosition(index));
		createUGUIImage("Background", root, atlas.mSlotBackground, Image.Type.Sliced, new Vector2(96.0f, 96.0f), Vector3.zero, Color.white);
		RectTransform content = createRect("Content", root, new Vector2(100.0f, 100.0f), Vector3.zero);
		RectTransform state = createRect("State", root, new Vector2(100.0f, 100.0f), Vector3.zero);
		RectTransform text = createRect("Text", root, new Vector2(100.0f, 100.0f), Vector3.zero);
		createUGUIImage("Icon", content, atlas.getItemIcon(index), Image.Type.Simple, new Vector2(58.0f, 58.0f), new Vector3(0.0f, 7.0f, 0.0f), Color.white);
		createUGUIImage("Quality", content, atlas.mQualityFrame, Image.Type.Simple, new Vector2(64.0f, 64.0f), new Vector3(0.0f, 7.0f, 0.0f), getQualityColor(index));
		createUGUIImage("Bind", state, atlas.mBindIcon, Image.Type.Simple, new Vector2(16.0f, 16.0f), new Vector3(-29.0f, 29.0f, 0.0f), Color.white);
		createUGUIImage("Lock", state, atlas.mLockIcon, Image.Type.Simple, new Vector2(16.0f, 16.0f), new Vector3(29.0f, 29.0f, 0.0f), Color.white);
		createUGUIText("Count", text, font, new Vector2(50.0f, 20.0f), new Vector3(21.0f, -32.0f, 0.0f), (index % 999).ToString(), 15.0f);
		createUGUIText("Name", text, font, new Vector2(88.0f, 20.0f), new Vector3(0.0f, -48.0f, 0.0f), "Item" + index, 14.0f);
	}
	protected static FastImage createFastImage(string name, RectTransform parent, Sprite sprite, FastUIImageType type, Vector2 size, Vector3 position, Color color)
	{
		RectTransform rect = createRect(name, parent, size, position);
		FastImage image = rect.gameObject.AddComponent<FastImage>();
		image.setSprite(sprite);
		image.setType(type);
		image.setColor(color);
		return image;
	}
	protected static Image createUGUIImage(string name, RectTransform parent, Sprite sprite, Image.Type type, Vector2 size, Vector3 position, Color color)
	{
		RectTransform rect = createRect(name, parent, size, position);
		Image image = rect.gameObject.AddComponent<Image>();
		image.sprite = sprite;
		image.type = type;
		image.color = color;
		image.raycastTarget = false;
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
	protected static bool validateGeneratedHierarchy(GameObject fastPrefab, GameObject uguiPrefab, FastUIInventoryBenchmarkAtlas atlas, out string error)
	{
		error = string.Empty;
		if (fastPrefab == null || uguiPrefab == null) { error = "Prefab为空"; return false; }
		Transform fastContent = fastPrefab.transform.Find("Content");
		Transform uguiContent = uguiPrefab.transform.Find("Content");
		if (fastContent == null || uguiContent == null) { error = "缺少Content"; return false; }
		if (!compareHierarchy(fastContent, uguiContent, out error)) { return false; }
		if (fastPrefab.GetComponentsInChildren<FastRawImage>(true).Length != 0 || uguiPrefab.GetComponentsInChildren<RawImage>(true).Length != 0)
		{
			error = "正常背包Prefab中不应包含RawImage";
			return false;
		}
		FastImage[] fastImages = fastPrefab.GetComponentsInChildren<FastImage>(true);
		Image[] uguiImages = uguiPrefab.GetComponentsInChildren<Image>(true);
		if (fastImages.Length == 0 || fastImages.Length != uguiImages.Length) { error = "FastImage/Image数量不匹配"; return false; }
		for (int i = 0; i < fastImages.Length; ++i)
		{
			if (fastImages[i].getSprite() == null || fastImages[i].getSprite().texture != atlas.mTexture) { error = "FastImage未使用统一Atlas Sprite:" + fastImages[i].name; return false; }
		}
		for (int i = 0; i < uguiImages.Length; ++i)
		{
			if (uguiImages[i].sprite == null || uguiImages[i].sprite.texture != atlas.mTexture) { error = "UGUI Image未使用统一Atlas Sprite:" + uguiImages[i].name; return false; }
		}
		for (int i = 0; i < FastUIPrefabLoadBenchmark.LARGE_PREFAB_ITEM_COUNT; ++i)
		{
			Transform fastItem = fastContent.Find("Item_" + i);
			Transform uguiItem = uguiContent.Find("Item_" + i);
			if (!isBackgroundFirst(fastItem) || !isBackgroundFirst(uguiItem)) { error = "Item_" + i + "的Background不是Sibling 0"; return false; }
		}
		return true;
	}
	protected static bool compareHierarchy(Transform fast, Transform ugui, out string error)
	{
		error = string.Empty;
		if (fast == null || ugui == null) { error = "Hierarchy节点为空"; return false; }
		if (fast.childCount != ugui.childCount) { error = fast.name + " ChildCount " + fast.childCount + " != " + ugui.childCount; return false; }
		for (int i = 0; i < fast.childCount; ++i)
		{
			Transform fastChild = fast.GetChild(i);
			Transform uguiChild = ugui.GetChild(i);
			if (fastChild.name != uguiChild.name) { error = fast.name + " Sibling[" + i + "] " + fastChild.name + " != " + uguiChild.name; return false; }
			if (!compareHierarchy(fastChild, uguiChild, out error)) { return false; }
		}
		return true;
	}
	protected static bool isBackgroundFirst(Transform item) { return item != null && item.childCount > 0 && item.GetChild(0).name == "Background"; }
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
