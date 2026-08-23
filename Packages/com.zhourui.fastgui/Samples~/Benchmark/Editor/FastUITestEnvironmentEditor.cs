#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class FastUITestEnvironmentEditor
{
	private const string TEST_FOLDER = "Assets/FastUITestGenerated";
	private const string TEST_TEXTURE_A_PATH = TEST_FOLDER + "/FastUITestTextureA.png";
	private const string TEST_TEXTURE_B_PATH = TEST_FOLDER + "/FastUITestTextureB.png";
	private const string TEST_MATERIAL_A_PATH = TEST_FOLDER + "/FastUITestMaterialA.mat";
	private const string TEST_MATERIAL_B_PATH = TEST_FOLDER + "/FastUITestMaterialB.mat";
	private const string TEST_SCENE_PATH = TEST_FOLDER + "/FastUITestScene.unity";
	private const int TEST_TEXTURE_SIZE = 64;
	private const int TEST_GROUP_COUNT = 100;
	private const int TEST_ITEMS_PER_GROUP = 100;
	private const int TEST_GROUP_COLUMN_COUNT = 10;
	private const int TEST_ITEM_COLUMN_COUNT = 10;
	[MenuItem("FastUI/初始化环境", false, 0)]
	public static void initEnvironment()
	{
		if (EditorApplication.isPlayingOrWillChangePlaymode)
		{
			Debug.LogError("请先停止Play模式再初始化FastUI测试环境");
			return;
		}
		if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
		{
			return;
		}
		ensureFolder(TEST_FOLDER);
		Texture2D textureA = createTestTexture(TEST_TEXTURE_A_PATH, new Color32(45, 170, 255, 255), new Color32(25, 65, 125, 255));
		Texture2D textureB = createTestTexture(TEST_TEXTURE_B_PATH, new Color32(255, 155, 45, 255), new Color32(125, 55, 25, 255));
		Material materialA = createTestMaterial(TEST_MATERIAL_A_PATH, "FastUITestMaterialA");
		Material materialB = createTestMaterial(TEST_MATERIAL_B_PATH, "FastUITestMaterialB");
		createTestScene(textureA, textureB, materialA, materialB);
		AssetDatabase.SaveAssets();
		AssetDatabase.Refresh();
		Object sceneAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(TEST_SCENE_PATH);
		Selection.activeObject = sceneAsset;
		EditorGUIUtility.PingObject(sceneAsset);
		Debug.Log("FastUI ECS BatchRunLinearMerge测试环境初始化完成.保留RenderBoundary、EasyECS DirectUpload和SubMesh自适应提交,新增Batch Dirty Range批处理与BatchRun线性Merge,去掉离散Texture变化时反复List.Insert/RemoveAt.测试目录:" + TEST_FOLDER);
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
		Object.DestroyImmediate(texture);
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
	private static Material createTestMaterial(string path, string materialName)
	{
		AssetDatabase.DeleteAsset(path);
		Shader shader = Shader.Find("Sprites/Default");
		if (shader == null)
		{
			throw new System.InvalidOperationException("找不到Unity内置Shader:Sprites/Default");
		}
		Material material = new(shader) { name = materialName };
		AssetDatabase.CreateAsset(material, path);
		return material;
	}
	private static void createTestScene(Texture2D textureA, Texture2D textureB, Material materialA, Material materialB)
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
		if (!EditorSceneManager.SaveScene(scene, TEST_SCENE_PATH))
		{
			throw new System.InvalidOperationException("保存FastUI测试场景失败:" + TEST_SCENE_PATH);
		}
	}
}
#endif
