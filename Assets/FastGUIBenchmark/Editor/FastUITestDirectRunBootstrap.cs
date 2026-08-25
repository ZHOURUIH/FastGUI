#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
public static class FastUITestDirectRunBootstrap
{
	private const string TEST_SCENE_PATH = "Assets/FastUITestGenerated/FastUITestScene.unity";
	private const string INVENTORY_FAST_ITEM_PREFAB_PATH = "Assets/FastUITestGenerated/Inventory/Prefabs/FastGUIInventoryItem.prefab";
	private const string INVENTORY_UGUI_ITEM_PREFAB_PATH = "Assets/FastUITestGenerated/Inventory/Prefabs/UGUIInventoryItem.prefab";
	private const string INVENTORY_ATLAS_TEXTURE_PATH = "Assets/FastUITestGenerated/Inventory/Atlas/FastGUIInventoryAtlas.png";
	static FastUITestDirectRunBootstrap()
	{
		EditorApplication.delayCall += ensureBenchmarkEnvironment;
	}
	private static void ensureBenchmarkEnvironment()
	{
		if (EditorApplication.isPlayingOrWillChangePlaymode || BuildPipeline.isBuildingPlayer)
		{
			return;
		}
		GameObject fastItemPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(INVENTORY_FAST_ITEM_PREFAB_PATH);
		GameObject uguiItemPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(INVENTORY_UGUI_ITEM_PREFAB_PATH);
		TextureImporter atlasImporter = AssetImporter.GetAtPath(INVENTORY_ATLAS_TEXTURE_PATH) as TextureImporter;
		UnityEngine.Object[] atlasAssets = AssetDatabase.LoadAllAssetsAtPath(INVENTORY_ATLAS_TEXTURE_PATH);
		int spriteCount = 0;
		for (int i = 0; i < atlasAssets.Length; ++i)
		{
			if (atlasAssets[i] is Sprite)
			{
				++spriteCount;
			}
		}
		bool atlasReady = atlasImporter != null && atlasImporter.textureType == TextureImporterType.Sprite &&
			atlasImporter.spriteImportMode == SpriteImportMode.Multiple && spriteCount >= 32;
		bool normalSpriteUsage = fastItemPrefab != null && uguiItemPrefab != null && atlasReady &&
			fastItemPrefab.GetComponentsInChildren<FastImage>(true).Length > 0 && fastItemPrefab.GetComponentsInChildren<FastRawImage>(true).Length == 0 &&
			uguiItemPrefab.GetComponentsInChildren<UnityEngine.UI.Image>(true).Length > 0 && uguiItemPrefab.GetComponentsInChildren<UnityEngine.UI.RawImage>(true).Length == 0;
		bool ready = AssetDatabase.LoadAssetAtPath<SceneAsset>(TEST_SCENE_PATH) != null && normalSpriteUsage;
		if (ready)
		{
			return;
		}
		var activeScene = EditorSceneManager.GetActiveScene();
		if (activeScene.isDirty)
		{
			string path = activeScene.path ?? string.Empty;
			bool benchmarkScene = path.StartsWith("Assets/FastUIBenchmarkGenerated/") || path.StartsWith("Assets/FastUITestGenerated/");
			if (!benchmarkScene || !EditorSceneManager.SaveScene(activeScene))
			{
				Debug.LogWarning("[FastGUI Benchmark] 测试资源缺失，但当前非Benchmark Scene有未保存修改。为避免覆盖你的场景，本次不自动重建；保存后重新编译即可自动生成。");
				return;
			}
		}
		FastUITestEnvironmentEditor.initEnvironment();
	}
}
#endif
