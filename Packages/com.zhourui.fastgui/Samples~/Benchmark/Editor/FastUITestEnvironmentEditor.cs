#if UNITY_EDITOR
using System;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public static class FastUITestEnvironmentEditor
{
	private const string TEST_FOLDER = "Assets/FastUITestGenerated";
	private const string TEST_TEXTURE_A_PATH = TEST_FOLDER + "/RawImage/FastUITestTextureA.png";
	private const string TEST_TEXTURE_B_PATH = TEST_FOLDER + "/RawImage/FastUITestTextureB.png";
	private const string TEST_MATERIAL_A_PATH = TEST_FOLDER + "/Materials/FastUITestMaterialA.mat";
	private const string TEST_MATERIAL_B_PATH = TEST_FOLDER + "/Materials/FastUITestMaterialB.mat";
	private const string INVENTORY_FOLDER = TEST_FOLDER + "/Inventory";
	private const string INVENTORY_ATLAS_FOLDER = INVENTORY_FOLDER + "/Atlas";
	private const string INVENTORY_PREFAB_FOLDER = INVENTORY_FOLDER + "/Prefabs";
	private const string INVENTORY_ATLAS_TEXTURE_PATH = INVENTORY_ATLAS_FOLDER + "/FastGUIInventoryAtlas.png";
	private const string INVENTORY_ATLAS_LEGACY_ASSET_PATH = INVENTORY_ATLAS_FOLDER + "/FastGUIInventoryAtlasSprites.asset";
	private const string INVENTORY_FAST_ITEM_PREFAB_PATH = INVENTORY_PREFAB_FOLDER + "/FastGUIInventoryItem.prefab";
	private const string INVENTORY_UGUI_ITEM_PREFAB_PATH = INVENTORY_PREFAB_FOLDER + "/UGUIInventoryItem.prefab";
	private const string INVENTORY_USAGE_PREFAB_PATH = INVENTORY_PREFAB_FOLDER + "/FastGUIInventoryUsageExample.prefab";
	private const string TEST_SCENE_PATH = TEST_FOLDER + "/FastUITestScene.unity";
	private const int TEST_TEXTURE_SIZE = 64;
	private const int TEST_GROUP_COUNT = 100;
	private const int TEST_ITEMS_PER_GROUP = 100;
	private const int TEST_GROUP_COLUMN_COUNT = 10;
	private const int TEST_ITEM_COLUMN_COUNT = 10;
	private const int ATLAS_CELL_SIZE = 64;
	private const int ATLAS_COLUMNS = 8;
	private const int ATLAS_ROWS = 4;
	private const int ATLAS_ICON_COUNT = 24;
	[MenuItem("FastGUI/Benchmark/初始化测试环境", false, 0)]
	public static void initEnvironment()
	{
		if (EditorApplication.isPlayingOrWillChangePlaymode)
		{
			Debug.LogError("请先停止 Play Mode，再初始化 FastGUI 测试环境。");
			return;
		}
		if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
		{
			return;
		}
		ensureGeneratedFolders();
		deleteLegacyGeneratedAssets();
		Texture2D textureA = createTestTexture(TEST_TEXTURE_A_PATH, new Color32(45, 170, 255, 255), new Color32(25, 65, 125, 255));
		Texture2D textureB = createTestTexture(TEST_TEXTURE_B_PATH, new Color32(255, 155, 45, 255), new Color32(125, 55, 25, 255));
		Material materialA = createTestMaterial(TEST_MATERIAL_A_PATH, "FastUITestMaterialA");
		Material materialB = createTestMaterial(TEST_MATERIAL_B_PATH, "FastUITestMaterialB");
		TMP_FontAsset font = findBenchmarkFont();
		FastUIInventoryBenchmarkAtlas atlas = createInventoryAtlas();
		GameObject fastItemPrefab = createFastInventoryItemPrefab(atlas, font);
		GameObject uguiItemPrefab = createUGUIInventoryItemPrefab(atlas, font);
		createInventoryUsagePrefab(fastItemPrefab, atlas, materialA);
		createTestScene(textureA, textureB, materialA, materialB, font, atlas, fastItemPrefab, uguiItemPrefab);
		AssetDatabase.SaveAssets();
		AssetDatabase.Refresh();
		UnityEngine.Object sceneAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(TEST_SCENE_PATH);
		Selection.activeObject = sceneAsset;
		EditorGUIUtility.PingObject(sceneAsset);
		Debug.Log("FastGUI 测试环境初始化完成。\n" +
			"常规背包测试使用FastImage/Image + 同一Atlas Sprite，不再使用RawImage模拟小图。\n" +
			"Atlas:" + INVENTORY_ATLAS_TEXTURE_PATH + "\n" +
			"FastGUI Item Prefab:" + INVENTORY_FAST_ITEM_PREFAB_PATH + "\n" +
			"UGUI Item Prefab:" + INVENTORY_UGUI_ITEM_PREFAB_PATH + "\n" +
			"使用示例:" + INVENTORY_USAGE_PREFAB_PATH + "\n" +
			"RawImage仅保留在独立Texture/UV专项测试中。\n" +
			"Scene:" + TEST_SCENE_PATH);
	}
	private static void deleteLegacyGeneratedAssets()
	{
		AssetDatabase.DeleteAsset(TEST_FOLDER + "/FastGUIImageUsageExample.prefab");
		AssetDatabase.DeleteAsset(TEST_FOLDER + "/FastUITestSprite.png");
		AssetDatabase.DeleteAsset(TEST_FOLDER + "/FastUITestTextureA.png");
		AssetDatabase.DeleteAsset(TEST_FOLDER + "/FastUITestTextureB.png");
	}
	private static void ensureGeneratedFolders()
	{
		ensureFolder(TEST_FOLDER);
		ensureFolder(TEST_FOLDER + "/RawImage");
		ensureFolder(TEST_FOLDER + "/Materials");
		ensureFolder(INVENTORY_FOLDER);
		ensureFolder(INVENTORY_ATLAS_FOLDER);
		ensureFolder(INVENTORY_PREFAB_FOLDER);
	}
	private static void ensureFolder(string folder)
	{
		if (AssetDatabase.IsValidFolder(folder))
		{
			return;
		}
		string parent = Path.GetDirectoryName(folder)?.Replace('\\', '/');
		string name = Path.GetFileName(folder);
		if (!string.IsNullOrEmpty(parent) && parent != "Assets")
		{
			ensureFolder(parent);
		}
		AssetDatabase.CreateFolder(string.IsNullOrEmpty(parent) ? "Assets" : parent, name);
	}
	private static Texture2D createTestTexture(string path, Color32 color0, Color32 color1)
	{
		AssetDatabase.DeleteAsset(path);
		Texture2D texture = new(TEST_TEXTURE_SIZE, TEST_TEXTURE_SIZE, TextureFormat.RGBA32, false, false);
		Color32[] pixels = new Color32[TEST_TEXTURE_SIZE * TEST_TEXTURE_SIZE];
		for (int y = 0; y < TEST_TEXTURE_SIZE; ++y)
		{
			for (int x = 0; x < TEST_TEXTURE_SIZE; ++x)
			{
				bool border = x < 2 || y < 2 || x >= TEST_TEXTURE_SIZE - 2 || y >= TEST_TEXTURE_SIZE - 2;
				bool checker = (((x >> 3) + (y >> 3)) & 1) == 0;
				pixels[y * TEST_TEXTURE_SIZE + x] = border ? new Color32(255, 255, 255, 255) : checker ? color0 : color1;
			}
		}
		texture.SetPixels32(pixels);
		texture.Apply(false, false);
		byte[] png = texture.EncodeToPNG();
		UnityEngine.Object.DestroyImmediate(texture);
		File.WriteAllBytes(Path.GetFullPath(path), png);
		AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
		TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
		if (importer != null)
		{
			importer.textureType = TextureImporterType.Default;
			importer.mipmapEnabled = false;
			importer.alphaIsTransparency = true;
			importer.filterMode = FilterMode.Point;
			importer.wrapMode = TextureWrapMode.Clamp;
			importer.textureCompression = TextureImporterCompression.Uncompressed;
			importer.maxTextureSize = TEST_TEXTURE_SIZE;
			importer.SaveAndReimport();
		}
		return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
	}
	private static FastUIInventoryBenchmarkAtlas createInventoryAtlas()
	{
		AssetDatabase.DeleteAsset(INVENTORY_ATLAS_TEXTURE_PATH);
		AssetDatabase.DeleteAsset(INVENTORY_ATLAS_LEGACY_ASSET_PATH);
		int width = ATLAS_CELL_SIZE * ATLAS_COLUMNS;
		int height = ATLAS_CELL_SIZE * ATLAS_ROWS;
		Texture2D texture = new(width, height, TextureFormat.RGBA32, false, false);
		texture.SetPixels32(new Color32[width * height]);
		for (int cell = 0; cell < ATLAS_COLUMNS * ATLAS_ROWS; ++cell)
		{
			drawAtlasCell(texture, cell);
		}
		texture.Apply(false, false);
		File.WriteAllBytes(Path.GetFullPath(INVENTORY_ATLAS_TEXTURE_PATH), texture.EncodeToPNG());
		UnityEngine.Object.DestroyImmediate(texture);
		AssetDatabase.ImportAsset(INVENTORY_ATLAS_TEXTURE_PATH, ImportAssetOptions.ForceSynchronousImport);
		configureInventoryAtlasImporter();
		FastUIInventoryBenchmarkAtlas atlas = loadInventoryAtlasFromTexture();
		if (!isInventoryAtlasValid(atlas))
		{
			throw new InvalidOperationException("生成背包MultiSprite Atlas失败:" + INVENTORY_ATLAS_TEXTURE_PATH);
		}
		return atlas;
	}
	private static void configureInventoryAtlasImporter()
	{
		TextureImporter importer = AssetImporter.GetAtPath(INVENTORY_ATLAS_TEXTURE_PATH) as TextureImporter;
		if (importer == null)
		{
			throw new InvalidOperationException("无法获得背包Atlas TextureImporter:" + INVENTORY_ATLAS_TEXTURE_PATH);
		}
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
		for (int i = 0; i < ATLAS_ICON_COUNT; ++i)
		{
			sprites[8 + i] = createSpriteMetaData("ItemIcon_" + i.ToString("D2"), 8 + i, Vector4.zero);
		}
		var spritesheetProperty = typeof(TextureImporter).GetProperty("spritesheet");
		if (spritesheetProperty == null)
		{
			throw new InvalidOperationException("当前Unity版本无法通过TextureImporter配置Multiple Sprite数据。");
		}
		spritesheetProperty.SetValue(importer, sprites);
		importer.SaveAndReimport();
	}
	private static SpriteMetaData createSpriteMetaData(string name, int cellIndex, Vector4 border)
	{
		int x = (cellIndex % ATLAS_COLUMNS) * ATLAS_CELL_SIZE;
		int y = (cellIndex / ATLAS_COLUMNS) * ATLAS_CELL_SIZE;
		return new SpriteMetaData
		{
			name = name,
			rect = new Rect(x, y, ATLAS_CELL_SIZE, ATLAS_CELL_SIZE),
			alignment = (int)SpriteAlignment.Center,
			pivot = new Vector2(0.5f, 0.5f),
			border = border,
		};
	}
	private static FastUIInventoryBenchmarkAtlas loadInventoryAtlasFromTexture()
	{
		Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(INVENTORY_ATLAS_TEXTURE_PATH);
		if (texture == null)
		{
			return null;
		}
		UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath(INVENTORY_ATLAS_TEXTURE_PATH);
		FastUIInventoryBenchmarkAtlas atlas = new()
		{
			mTexture = texture,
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
		for (int i = 0; i < atlas.mItemIcons.Length; ++i)
		{
			atlas.mItemIcons[i] = findSprite(assets, "ItemIcon_" + i.ToString("D2"));
		}
		return atlas;
	}
	private static Sprite findSprite(UnityEngine.Object[] assets, string name)
	{
		for (int i = 0; i < assets.Length; ++i)
		{
			if (assets[i] is Sprite sprite && sprite.name == name)
			{
				return sprite;
			}
		}
		return null;
	}
	private static bool isInventoryAtlasValid(FastUIInventoryBenchmarkAtlas atlas)
	{
		if (atlas == null || atlas.mTexture == null || atlas.mSlotBackground == null || atlas.mQualityFrame == null ||
			atlas.mBindIcon == null || atlas.mLockIcon == null || atlas.mSelected == null || atlas.mHeaderBackground == null ||
			atlas.mTabBackground == null || atlas.mDetailBackground == null || atlas.mItemIcons == null || atlas.mItemIcons.Length != ATLAS_ICON_COUNT)
		{
			return false;
		}
		for (int i = 0; i < atlas.mItemIcons.Length; ++i)
		{
			if (atlas.mItemIcons[i] == null || atlas.mItemIcons[i].texture != atlas.mTexture)
			{
				return false;
			}
		}
		return true;
	}
	private static void drawAtlasCell(Texture2D texture, int cellIndex)
	{
		int startX = (cellIndex % ATLAS_COLUMNS) * ATLAS_CELL_SIZE;
		int startY = (cellIndex / ATLAS_COLUMNS) * ATLAS_CELL_SIZE;
		for (int y = 0; y < ATLAS_CELL_SIZE; ++y)
		{
			for (int x = 0; x < ATLAS_CELL_SIZE; ++x)
			{
				texture.SetPixel(startX + x, startY + y, getAtlasPixel(cellIndex, x, y));
			}
		}
	}
	private static Color getAtlasPixel(int cellIndex, int x, int y)
	{
		float nx = (x + 0.5f) / ATLAS_CELL_SIZE * 2.0f - 1.0f;
		float ny = (y + 0.5f) / ATLAS_CELL_SIZE * 2.0f - 1.0f;
		bool edge4 = x < 4 || y < 4 || x >= ATLAS_CELL_SIZE - 4 || y >= ATLAS_CELL_SIZE - 4;
		bool edge8 = x < 8 || y < 8 || x >= ATLAS_CELL_SIZE - 8 || y >= ATLAS_CELL_SIZE - 8;
		if (cellIndex == 0) return edge4 ? new Color(0.36f, 0.40f, 0.48f, 1.0f) : new Color(0.13f, 0.15f, 0.19f, 0.96f);
		if (cellIndex == 1) return edge4 ? Color.white : Color.clear;
		if (cellIndex == 2)
		{
			bool chain = Mathf.Abs(nx + ny) < 0.18f || Mathf.Abs(nx + ny - 0.55f) < 0.14f;
			return chain && nx * nx + ny * ny < 0.85f ? new Color(0.32f, 0.80f, 1.0f, 1.0f) : Color.clear;
		}
		if (cellIndex == 3)
		{
			bool body = Mathf.Abs(nx) < 0.42f && ny < 0.32f && ny > -0.58f;
			float lockRadius = (nx * nx) / 0.18f + ((ny - 0.25f) * (ny - 0.25f)) / 0.28f;
			bool arch = lockRadius > 0.52f && lockRadius < 1.0f && ny > 0.05f;
			return body || arch ? new Color(1.0f, 0.68f, 0.24f, 1.0f) : Color.clear;
		}
		if (cellIndex == 4) return edge4 ? new Color(1.0f, 0.84f, 0.18f, 0.92f) : Color.clear;
		if (cellIndex == 5) return edge8 ? new Color(0.22f, 0.28f, 0.42f, 1.0f) : new Color(0.10f, 0.12f, 0.18f, 1.0f);
		if (cellIndex == 6) return edge4 ? new Color(0.40f, 0.52f, 0.82f, 1.0f) : new Color(0.18f, 0.21f, 0.30f, 1.0f);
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
	private static GameObject createFastInventoryItemPrefab(FastUIInventoryBenchmarkAtlas atlas, TMP_FontAsset font)
	{
		AssetDatabase.DeleteAsset(INVENTORY_FAST_ITEM_PREFAB_PATH);
		GameObject root = new("FastGUIInventoryItem", typeof(RectTransform));
		try
		{
			RectTransform rootRect = root.GetComponent<RectTransform>();
			rootRect.sizeDelta = new Vector2(68.0f, 68.0f);
			FastUIInventoryFastItemView view = root.AddComponent<FastUIInventoryFastItemView>();
			view.mBackground = createFastImage("Background", rootRect, atlas.mSlotBackground, new Vector2(68.0f, 68.0f), Vector3.zero, FastUIImageType.Sliced);
			RectTransform content = createRect("Content", rootRect, new Vector2(68.0f, 68.0f), Vector3.zero);
			view.mIcon = createFastImage("Icon", content, atlas.getItemIcon(0), new Vector2(54.0f, 54.0f), new Vector3(0.0f, 4.0f, 0.0f), FastUIImageType.Simple);
			view.mQualityFrame = createFastImage("QualityFrame", content, atlas.mQualityFrame, new Vector2(62.0f, 62.0f), new Vector3(0.0f, 4.0f, 0.0f), FastUIImageType.Simple);
			RectTransform state = createRect("State", content, new Vector2(68.0f, 68.0f), Vector3.zero);
			view.mBindIcon = createFastImage("Bind", state, atlas.mBindIcon, new Vector2(15.0f, 15.0f), new Vector3(-24.0f, 24.0f, 0.0f), FastUIImageType.Simple);
			view.mLockIcon = createFastImage("Lock", state, atlas.mLockIcon, new Vector2(15.0f, 15.0f), new Vector3(24.0f, 24.0f, 0.0f), FastUIImageType.Simple);
			RectTransform textLayer = createRect("Text", content, new Vector2(68.0f, 68.0f), Vector3.zero);
			view.mCount = createFastText("Count", textLayer, font, new Vector2(42.0f, 18.0f), new Vector3(15.0f, -25.0f, 0.0f), "1", 15.0f, FastUITextHorizontalAlignment.Right);
			view.mLevel = createFastText("Level", textLayer, font, new Vector2(30.0f, 18.0f), new Vector3(-20.0f, -25.0f, 0.0f), "1", 14.0f, FastUITextHorizontalAlignment.Left);
			view.mSelected = createFastImage("Selected", rootRect, atlas.mSelected, new Vector2(68.0f, 68.0f), Vector3.zero, FastUIImageType.Simple);
			view.mSelected.setVisible(false);
			return PrefabUtility.SaveAsPrefabAsset(root, INVENTORY_FAST_ITEM_PREFAB_PATH);
		}
		finally { UnityEngine.Object.DestroyImmediate(root); }
	}
	private static GameObject createUGUIInventoryItemPrefab(FastUIInventoryBenchmarkAtlas atlas, TMP_FontAsset font)
	{
		AssetDatabase.DeleteAsset(INVENTORY_UGUI_ITEM_PREFAB_PATH);
		GameObject root = new("UGUIInventoryItem", typeof(RectTransform));
		try
		{
			RectTransform rootRect = root.GetComponent<RectTransform>();
			rootRect.sizeDelta = new Vector2(68.0f, 68.0f);
			FastUIInventoryUGUIItemView view = root.AddComponent<FastUIInventoryUGUIItemView>();
			view.mBackground = createUGUIImage("Background", rootRect, atlas.mSlotBackground, new Vector2(68.0f, 68.0f), Vector3.zero, Image.Type.Sliced);
			RectTransform content = createRect("Content", rootRect, new Vector2(68.0f, 68.0f), Vector3.zero);
			view.mIcon = createUGUIImage("Icon", content, atlas.getItemIcon(0), new Vector2(54.0f, 54.0f), new Vector3(0.0f, 4.0f, 0.0f), Image.Type.Simple);
			view.mQualityFrame = createUGUIImage("QualityFrame", content, atlas.mQualityFrame, new Vector2(62.0f, 62.0f), new Vector3(0.0f, 4.0f, 0.0f), Image.Type.Simple);
			RectTransform state = createRect("State", content, new Vector2(68.0f, 68.0f), Vector3.zero);
			view.mBindIcon = createUGUIImage("Bind", state, atlas.mBindIcon, new Vector2(15.0f, 15.0f), new Vector3(-24.0f, 24.0f, 0.0f), Image.Type.Simple);
			view.mLockIcon = createUGUIImage("Lock", state, atlas.mLockIcon, new Vector2(15.0f, 15.0f), new Vector3(24.0f, 24.0f, 0.0f), Image.Type.Simple);
			RectTransform textLayer = createRect("Text", content, new Vector2(68.0f, 68.0f), Vector3.zero);
			view.mCount = createUGUIText("Count", textLayer, font, new Vector2(42.0f, 18.0f), new Vector3(15.0f, -25.0f, 0.0f), "1", 15.0f, TextAlignmentOptions.Right);
			view.mLevel = createUGUIText("Level", textLayer, font, new Vector2(30.0f, 18.0f), new Vector3(-20.0f, -25.0f, 0.0f), "1", 14.0f, TextAlignmentOptions.Left);
			view.mSelected = createUGUIImage("Selected", rootRect, atlas.mSelected, new Vector2(68.0f, 68.0f), Vector3.zero, Image.Type.Simple);
			view.mSelected.enabled = false;
			return PrefabUtility.SaveAsPrefabAsset(root, INVENTORY_UGUI_ITEM_PREFAB_PATH);
		}
		finally { UnityEngine.Object.DestroyImmediate(root); }
	}
	private static void createInventoryUsagePrefab(GameObject itemPrefab, FastUIInventoryBenchmarkAtlas atlas, Material material)
	{
		AssetDatabase.DeleteAsset(INVENTORY_USAGE_PREFAB_PATH);
		GameObject root = new("FastGUIInventoryUsageExample", typeof(RectTransform));
		try
		{
			RectTransform rootRect = root.GetComponent<RectTransform>();
			rootRect.sizeDelta = new Vector2(820.0f, 520.0f);
			FastCanvas canvas = root.AddComponent<FastCanvas>();
			canvas.setDefaultMaterial(material);
			createFastImage("WindowBackground", rootRect, atlas.mDetailBackground, rootRect.sizeDelta, Vector3.zero, FastUIImageType.Sliced);
			createFastImage("Header", rootRect, atlas.mHeaderBackground, new Vector2(780.0f, 64.0f), new Vector3(0.0f, 215.0f, 0.0f), FastUIImageType.Sliced);
			RectTransform viewport = createRect("Viewport", rootRect, new Vector2(720.0f, 380.0f), new Vector3(-18.0f, -20.0f, 0.0f));
			viewport.gameObject.AddComponent<FastRectMask2D>();
			RectTransform content = createRect("InventoryGrid", viewport, new Vector2(720.0f, 380.0f), Vector3.zero);
			for (int i = 0; i < 40; ++i)
			{
				GameObject item = (GameObject)PrefabUtility.InstantiatePrefab(itemPrefab);
				item.name = "Item_" + i.ToString("D2");
				RectTransform rect = item.transform as RectTransform;
				rect.SetParent(content, false);
				rect.localPosition = new Vector3((i % 8) * 76.0f - 266.0f, -(i / 8) * 76.0f + 150.0f, 0.0f);
				FastUIInventoryFastItemView view = item.GetComponent<FastUIInventoryFastItemView>();
				view.mIcon.setSprite(atlas.getItemIcon(i));
				view.mCount.setText(((i % 9) + 1).ToString());
				view.mLevel.setText(((i % 80) + 1).ToString());
				view.mQualityFrame.setColor(getQualityColor(i));
				view.mSelected.setVisible(i == 5);
			}
			PrefabUtility.SaveAsPrefabAsset(root, INVENTORY_USAGE_PREFAB_PATH);
		}
		finally { UnityEngine.Object.DestroyImmediate(root); }
	}
	private static FastImage createFastImage(string name, RectTransform parent, Sprite sprite, Vector2 size, Vector3 position, FastUIImageType type)
	{
		RectTransform rect = createRect(name, parent, size, position);
		FastImage image = rect.gameObject.AddComponent<FastImage>();
		image.setSprite(sprite);
		image.setType(type);
		return image;
	}
	private static Image createUGUIImage(string name, RectTransform parent, Sprite sprite, Vector2 size, Vector3 position, Image.Type type)
	{
		RectTransform rect = createRect(name, parent, size, position);
		Image image = rect.gameObject.AddComponent<Image>();
		image.sprite = sprite;
		image.type = type;
		image.raycastTarget = false;
		return image;
	}
	private static FastText createFastText(string name, RectTransform parent, TMP_FontAsset font, Vector2 size, Vector3 position, string text, float fontSize, FastUITextHorizontalAlignment alignment)
	{
		RectTransform rect = createRect(name, parent, size, position);
		FastText fastText = rect.gameObject.AddComponent<FastText>();
		fastText.setFont(font);
		fastText.setText(text);
		fastText.setFontSize(fontSize);
		fastText.setHorizontalAlignment(alignment);
		fastText.setVerticalAlignment(FastUITextVerticalAlignment.Middle);
		return fastText;
	}
	private static TextMeshProUGUI createUGUIText(string name, RectTransform parent, TMP_FontAsset font, Vector2 size, Vector3 position, string text, float fontSize, TextAlignmentOptions alignment)
	{
		RectTransform rect = createRect(name, parent, size, position);
		TextMeshProUGUI tmp = rect.gameObject.AddComponent<TextMeshProUGUI>();
		tmp.font = font;
		tmp.text = text;
		tmp.fontSize = fontSize;
		tmp.alignment = alignment;
		tmp.raycastTarget = false;
		return tmp;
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
	private static TMP_FontAsset findBenchmarkFont()
	{
		if (TMP_Settings.defaultFontAsset != null)
		{
			return TMP_Settings.defaultFontAsset;
		}
		string[] guids = AssetDatabase.FindAssets("t:TMP_FontAsset");
		for (int i = 0; i < guids.Length; ++i)
		{
			TMP_FontAsset font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(AssetDatabase.GUIDToAssetPath(guids[i]));
			if (font != null)
			{
				return font;
			}
		}
		Debug.LogWarning("[FastGUI Benchmark] 未找到TMP_FontAsset。背包Prefab仍会生成，但文字几何Benchmark需要先导入TMP Essential Resources或指定字体。");
		return null;
	}
	private static Material createTestMaterial(string path, string materialName)
	{
		AssetDatabase.DeleteAsset(path);
		Shader shader = Shader.Find("UI/Default");
		if (shader == null) shader = Shader.Find("Sprites/Default");
		if (shader == null) throw new InvalidOperationException("找不到Unity内置UI Shader");
		Material material = new(shader) { name = materialName };
		AssetDatabase.CreateAsset(material, path);
		return material;
	}
	private static void createTestScene(Texture2D textureA, Texture2D textureB, Material materialA, Material materialB, TMP_FontAsset font,
		FastUIInventoryBenchmarkAtlas atlas, GameObject fastItemPrefab, GameObject uguiItemPrefab)
	{
		Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
		GameObject cameraObject = new("Main Camera");
		cameraObject.tag = "MainCamera";
		Camera camera = cameraObject.AddComponent<Camera>();
		camera.orthographic = true;
		camera.orthographicSize = 12.0f;
		camera.nearClipPlane = 0.01f;
		camera.farClipPlane = 100.0f;
		camera.clearFlags = CameraClearFlags.SolidColor;
		camera.backgroundColor = new Color(0.04f, 0.04f, 0.04f, 1.0f);
		cameraObject.transform.position = new Vector3(0.0f, 0.0f, -10.0f);
		GameObject rootObject = new("FastUITestRoot", typeof(RectTransform));
		RectTransform rootRect = rootObject.GetComponent<RectTransform>();
		rootRect.localPosition = new Vector3(-10.89f, 10.89f, 0.0f);
		rootRect.localRotation = Quaternion.identity;
		rootRect.localScale = new Vector3(0.01f, 0.01f, 0.01f);
		FastUITest test = rootObject.AddComponent<FastUITest>();
		test.mTextureA = textureA;
		test.mTextureB = textureB;
		test.mMaterialA = materialA;
		test.mMaterialB = materialB;
		test.mTextBenchmarkFont = font;
		test.mInventoryAtlas = atlas;
		test.mFastInventoryItemPrefab = fastItemPrefab;
		test.mUGUIInventoryItemPrefab = uguiItemPrefab;
		test.mGroupCount = TEST_GROUP_COUNT;
		test.mItemsPerGroup = TEST_ITEMS_PER_GROUP;
		test.mGroupColumnCount = TEST_GROUP_COLUMN_COUNT;
		test.mItemColumnCount = TEST_ITEM_COLUMN_COUNT;
		test.mItemSize = new Vector2(20.0f, 20.0f);
		test.mInterval = new Vector2(22.0f, 22.0f);
		test.mAutoBenchmark = true;
		test.mStartDelay = 1.0f;
		test.mWarmupTime = 1.0f;
		test.mSampleTime = 2.0f;
		test.mMoveAmplitude = 8.0f;
		EditorUtility.SetDirty(test);
		Selection.activeGameObject = rootObject;
		EditorSceneManager.MarkSceneDirty(scene);
		if (!EditorSceneManager.SaveScene(scene, TEST_SCENE_PATH)) throw new InvalidOperationException("保存FastUI测试场景失败:" + TEST_SCENE_PATH);
	}
}
#endif
