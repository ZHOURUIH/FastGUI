using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

public static class FastUIVirtualizationEditor
{
	private sealed class MarkerData
	{
		public FastUIVirtualizeStaticRawImage mMarker;
		public FastRawImage mImage;
		public RectTransform mRect;
		public RectTransform mParent;
		public FastUIVirtualRawImageQuad mQuad;
		public int mSourceOrder;
	}
	private sealed class GroupData
	{
		public RectTransform mParent;
		public Texture mTexture;
		public Material mMaterial;
		public FastUIVirtualRawImageGroup mGroup;
		public readonly List<FastUIVirtualRawImageQuad> mQuads = new(4);
		public int mSourceOrder;
	}
	private const string BAKED_SUFFIX = ".FastGUIBaked.prefab";
	[MenuItem("GameObject/FastGUI/Mark Selected RawImage As Virtual Static", false, 31)]
	private static void markSelected()
	{
		GameObject[] selection = Selection.gameObjects;
		int marked = 0;
		int rejected = 0;
		for (int i = 0; i < selection.Length; ++i)
		{
			GameObject gameObject = selection[i];
			if (!canMark(gameObject))
			{
				++rejected;
				continue;
			}
			if (gameObject.GetComponent<FastUIVirtualizeStaticRawImage>() == null)
			{
				Undo.AddComponent<FastUIVirtualizeStaticRawImage>(gameObject);
				++marked;
			}
		}
		Debug.Log("[FastGUI Virtualization] Marked=" + marked + " | Rejected=" + rejected + " | Rule=StaticLeafFastRawImageOnly");
	}
	[MenuItem("GameObject/FastGUI/Mark Selected RawImage As Virtual Static", true)]
	private static bool validateMarkSelected()
	{
		GameObject[] selection = Selection.gameObjects;
		for (int i = 0; i < selection.Length; ++i)
		{
			if (canMark(selection[i]))
			{
				return true;
			}
		}
		return false;
	}
	[MenuItem("GameObject/FastGUI/Unmark Selected Virtual Static", false, 32)]
	private static void unmarkSelected()
	{
		GameObject[] selection = Selection.gameObjects;
		int removed = 0;
		for (int i = 0; i < selection.Length; ++i)
		{
			GameObject gameObject = selection[i];
			if (gameObject == null)
			{
				continue;
			}
			FastUIVirtualizeStaticRawImage marker = gameObject.GetComponent<FastUIVirtualizeStaticRawImage>();
			if (marker != null)
			{
				Undo.DestroyObjectImmediate(marker);
				++removed;
			}
		}
		Debug.Log("[FastGUI Virtualization] Unmarked=" + removed);
	}
	[MenuItem("GameObject/FastGUI/Unmark Selected Virtual Static", true)]
	private static bool validateUnmarkSelected()
	{
		GameObject[] selection = Selection.gameObjects;
		for (int i = 0; i < selection.Length; ++i)
		{
			GameObject gameObject = selection[i];
			if (gameObject != null && gameObject.GetComponent<FastUIVirtualizeStaticRawImage>() != null)
			{
				return true;
			}
		}
		return false;
	}
	[MenuItem("Assets/FastGUI/Bake Selected Prefab Virtualization", false, 2110)]
	private static void bakeSelectedAsset() { bakeSelectedPrefab(); }
	[MenuItem("Assets/FastGUI/Bake Selected Prefab Virtualization", true)]
	private static bool validateBakeSelectedAsset() { return tryGetSelectedPrefabPath(out _); }
	[MenuItem("GameObject/FastGUI/Bake Prefab Virtualization", false, 33)]
	private static void bakeSelectedGameObject() { bakeSelectedPrefab(); }
	[MenuItem("GameObject/FastGUI/Bake Prefab Virtualization", true)]
	private static bool validateBakeSelectedGameObject() { return tryGetSelectedPrefabPath(out _); }
	[MenuItem("Assets/FastGUI/Clear Selected Prefab Virtualization Bake", false, 2111)]
	private static void clearSelectedAssetBake()
	{
		if (tryGetSelectedPrefabPath(out string sourcePath))
		{
			clearBake(sourcePath, true);
		}
	}
	[MenuItem("Assets/FastGUI/Clear Selected Prefab Virtualization Bake", true)]
	private static bool validateClearSelectedAssetBake() { return tryGetSelectedPrefabPath(out _); }
	private static void bakeSelectedPrefab()
	{
		if (!tryGetSelectedPrefabPath(out string sourcePath))
		{
			Debug.LogError("[FastGUI Virtualization] Bake失败:请选择Assets下的Prefab资源或Prefab实例");
			return;
		}
		if (sourcePath.EndsWith(BAKED_SUFFIX, System.StringComparison.OrdinalIgnoreCase))
		{
			Debug.LogError("[FastGUI Virtualization] Bake失败:不能对FastGUIBaked companion prefab再次Bake | " + sourcePath);
			return;
		}
		if (!sourcePath.StartsWith("Assets/", System.StringComparison.Ordinal))
		{
			Debug.LogError("[FastGUI Virtualization] Bake失败:只允许写入Assets目录 | " + sourcePath);
			return;
		}
		if (!tryBuildBakedPrefab(sourcePath, out string bakedPath, out FastUIVirtualizationStats stats, out string error))
		{
			clearSourceReference(sourcePath);
			Debug.LogError("[FastGUI Virtualization] Bake失败 | Prefab=" + sourcePath + " | " + error);
			return;
		}
		GameObject bakedAsset = AssetDatabase.LoadAssetAtPath<GameObject>(bakedPath);
		if (bakedAsset == null || !saveSourceReference(sourcePath, bakedAsset, stats))
		{
			Debug.LogError("[FastGUI Virtualization] Bake已生成但源Prefab引用写入失败 | Source=" + sourcePath + " | Baked=" + bakedPath);
			return;
		}
		AssetDatabase.SaveAssets();
		Debug.Log("[FastGUI Virtualization] Bake完成 | Source=" + sourcePath + " | Baked=" + bakedPath + " | " + stats);
	}
	private static bool tryBuildBakedPrefab(string sourcePath, out string bakedPath, out FastUIVirtualizationStats stats, out string error)
	{
		bakedPath = getBakedPath(sourcePath);
		stats = default;
		error = null;
		GameObject root = null;
		try
		{
			root = PrefabUtility.LoadPrefabContents(sourcePath);
			if (root == null)
			{
				error = "LoadPrefabContents返回null";
				return false;
			}
			if (root.GetComponentInChildren<FastCanvas>(true) != null)
			{
				error = "虚拟化Clone模板不能内含FastCanvas";
				return false;
			}
			if (root.GetComponentInChildren<FastMask>(true) != null || root.GetComponentInChildren<FastRectMask2D>(true) != null)
			{
				error = "静态视觉虚拟化暂不Bake内含FastMask/FastRectMask2D的模板";
				return false;
			}
			FastUIVirtualizeStaticRawImage[] markers = root.GetComponentsInChildren<FastUIVirtualizeStaticRawImage>(true);
			if (markers == null || markers.Length == 0)
			{
				error = "未找到FastUIVirtualizeStaticRawImage Marker";
				return false;
			}
			int sourceRectCount = root.GetComponentsInChildren<RectTransform>(true).Length;
			List<FastUIRenderElement> sourceRenderOrder = new(32);
			root.GetComponentsInChildren(true, sourceRenderOrder);
			Dictionary<FastUIRenderElement, MarkerData> markerMap = new(markers.Length);
			for (int i = 0; i < markers.Length; ++i)
			{
				if (!tryCreateMarkerData(markers[i], sourceRenderOrder, out MarkerData data, out string markerError))
				{
					error = "Marker非法:" + getHierarchyPath(markers[i] != null ? markers[i].transform : null, root.transform) + " | " + markerError;
					return false;
				}
				markerMap.Add(data.mImage, data);
			}
			FastUIVirtualizationSource sourceMetadata = root.GetComponent<FastUIVirtualizationSource>();
			if (sourceMetadata != null)
			{
				Object.DestroyImmediate(sourceMetadata);
			}
			List<GroupData> groups = new(markers.Length);
			List<FastUIRenderElement> orderedElements = new(sourceRenderOrder.Count);
			GroupData previousGroup = null;
			int previousVirtualSourceOrder = -2;
			for (int i = 0; i < sourceRenderOrder.Count; ++i)
			{
				FastUIRenderElement element = sourceRenderOrder[i];
				if (element == null)
				{
					continue;
				}
				if (!markerMap.TryGetValue(element, out MarkerData marker))
				{
					orderedElements.Add(element);
					previousGroup = null;
					previousVirtualSourceOrder = -2;
					continue;
				}
				bool canMerge = previousGroup != null && previousVirtualSourceOrder + 1 == i &&
					previousGroup.mParent == marker.mParent && previousGroup.mTexture == marker.mImage.getTexture() && previousGroup.mMaterial == marker.mImage.getMaterial();
				GroupData group;
				if (canMerge)
				{
					group = previousGroup;
				}
				else
				{
					group = new GroupData
					{
						mParent = marker.mParent,
						mTexture = marker.mImage.getTexture(),
						mMaterial = marker.mImage.getMaterial(),
						mSourceOrder = i,
						mGroup = marker.mParent.gameObject.AddComponent<FastUIVirtualRawImageGroup>(),
					};
					groups.Add(group);
					orderedElements.Add(group.mGroup);
				}
				group.mQuads.Add(marker.mQuad);
				previousGroup = group;
				previousVirtualSourceOrder = i;
			}
			for (int i = 0; i < groups.Count; ++i)
			{
				GroupData group = groups[i];
				group.mGroup.configure(group.mTexture, group.mMaterial, group.mQuads.ToArray(), group.mSourceOrder);
			}
			for (int i = 0; i < markers.Length; ++i)
			{
				if (markers[i] != null)
				{
					Object.DestroyImmediate(markers[i].gameObject);
				}
			}
			if (groups.Count <= 0)
			{
				error = "没有生成VirtualRawImageGroup";
				return false;
			}
			FastUIVirtualRawImageGroup orderOwner = groups[0].mGroup;
			FastUIRenderElement[] orderedArray = orderedElements.ToArray();
			orderOwner.configureOrderOwner(orderedArray);
			for (int i = 0; i < orderedArray.Length; ++i)
			{
				orderedArray[i]?.setVirtualizedOrderOwner(orderOwner);
			}
			int runtimeRectCount = root.GetComponentsInChildren<RectTransform>(true).Length;
			int virtualQuadCount = 0;
			for (int i = 0; i < groups.Count; ++i)
			{
				virtualQuadCount += groups[i].mQuads.Count;
			}
			stats = new FastUIVirtualizationStats(true, sourceRectCount, runtimeRectCount, markers.Length, groups.Count, virtualQuadCount, 0);
			PrefabUtility.SaveAsPrefabAsset(root, bakedPath, out bool saved);
			if (!saved)
			{
				error = "SaveAsPrefabAsset失败:" + bakedPath;
				return false;
			}
			AssetDatabase.ImportAsset(bakedPath, ImportAssetOptions.ForceUpdate);
			return true;
		}
		catch (System.Exception exception)
		{
			error = exception.GetType().Name + ":" + exception.Message;
			return false;
		}
		finally
		{
			if (root != null)
			{
				PrefabUtility.UnloadPrefabContents(root);
			}
		}
	}
	private static bool tryCreateMarkerData(FastUIVirtualizeStaticRawImage marker, List<FastUIRenderElement> sourceRenderOrder, out MarkerData data, out string error)
	{
		data = null;
		error = null;
		if (marker == null || !canMark(marker.gameObject))
		{
			error = "必须是Active的纯FastRawImage叶子，且只能包含RectTransform/FastRawImage/Marker";
			return false;
		}
		FastRawImage image = marker.GetComponent<FastRawImage>();
		RectTransform rect = marker.transform as RectTransform;
		RectTransform parent = rect != null ? rect.parent as RectTransform : null;
		int sourceOrder = sourceRenderOrder.IndexOf(image);
		if (image == null || rect == null || parent == null || sourceOrder < 0)
		{
			error = "无法取得RawImage/RectTransform/Parent/RenderOrder";
			return false;
		}
		Vector3[] corners = new Vector3[4];
		rect.GetLocalCorners(corners);
		Matrix4x4 childToParent = parent.worldToLocalMatrix * rect.localToWorldMatrix;
		FastUIVirtualRawImageQuad quad = new()
		{
			mBottomLeft = childToParent.MultiplyPoint3x4(corners[0]),
			mTopLeft = childToParent.MultiplyPoint3x4(corners[1]),
			mTopRight = childToParent.MultiplyPoint3x4(corners[2]),
			mBottomRight = childToParent.MultiplyPoint3x4(corners[3]),
			mUVRect = image.getUVRect(),
			mColor = image.getColor(),
		};
		data = new MarkerData { mMarker = marker, mImage = image, mRect = rect, mParent = parent, mQuad = quad, mSourceOrder = sourceOrder };
		return true;
	}
	private static bool saveSourceReference(string sourcePath, GameObject bakedAsset, FastUIVirtualizationStats stats)
	{
		GameObject root = null;
		try
		{
			root = PrefabUtility.LoadPrefabContents(sourcePath);
			if (root == null)
			{
				return false;
			}
			FastUIVirtualizationSource source = root.GetComponent<FastUIVirtualizationSource>();
			if (source == null)
			{
				source = root.AddComponent<FastUIVirtualizationSource>();
			}
			source.configureBakedTemplate(bakedAsset, stats);
			PrefabUtility.SaveAsPrefabAsset(root, sourcePath, out bool saved);
			return saved;
		}
		finally
		{
			if (root != null)
			{
				PrefabUtility.UnloadPrefabContents(root);
			}
		}
	}
	private static void clearBake(string sourcePath, bool deleteBakedAsset)
	{
		clearSourceReference(sourcePath);
		string bakedPath = getBakedPath(sourcePath);
		if (deleteBakedAsset && AssetDatabase.LoadAssetAtPath<GameObject>(bakedPath) != null)
		{
			AssetDatabase.DeleteAsset(bakedPath);
		}
		AssetDatabase.SaveAssets();
		Debug.Log("[FastGUI Virtualization] Bake已清除 | Source=" + sourcePath + " | Baked=" + bakedPath);
	}
	private static void clearSourceReference(string sourcePath)
	{
		if (string.IsNullOrEmpty(sourcePath))
		{
			return;
		}
		GameObject root = null;
		try
		{
			root = PrefabUtility.LoadPrefabContents(sourcePath);
			if (root == null)
			{
				return;
			}
			FastUIVirtualizationSource source = root.GetComponent<FastUIVirtualizationSource>();
			if (source == null)
			{
				return;
			}
			Object.DestroyImmediate(source);
			PrefabUtility.SaveAsPrefabAsset(root, sourcePath);
		}
		finally
		{
			if (root != null)
			{
				PrefabUtility.UnloadPrefabContents(root);
			}
		}
	}
	private static bool canMark(GameObject gameObject)
	{
		if (gameObject == null || !gameObject.activeSelf || !(gameObject.transform is RectTransform rect) || !(rect.parent is RectTransform parent) || gameObject.transform.childCount != 0)
		{
			return false;
		}
		FastRawImage image = gameObject.GetComponent<FastRawImage>();
		if (image == null || image.GetType() != typeof(FastRawImage) || !image.enabled || !image.getVisible() || image.isCulled() || image.getAttachedMask() != null)
		{
			return false;
		}
		if (parent.GetComponent<FastMask>() != null || parent.GetComponent<FastRectMask2D>() != null)
		{
			return false;
		}
		Component[] components = gameObject.GetComponents<Component>();
		for (int i = 0; i < components.Length; ++i)
		{
			Component component = components[i];
			if (!(component is RectTransform) && !(component is FastRawImage) && !(component is FastUIVirtualizeStaticRawImage))
			{
				return false;
			}
		}
		return true;
	}
	private static bool tryGetSelectedPrefabPath(out string path)
	{
		path = null;
		Object selected = Selection.activeObject;
		if (selected is GameObject gameObject)
		{
			path = AssetDatabase.GetAssetPath(gameObject);
			if (string.IsNullOrEmpty(path))
			{
				path = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(gameObject);
			}
		}
		if (string.IsNullOrEmpty(path) || !path.EndsWith(".prefab", System.StringComparison.OrdinalIgnoreCase))
		{
			path = null;
			return false;
		}
		return AssetDatabase.LoadAssetAtPath<GameObject>(path) != null;
	}
	private static string getBakedPath(string sourcePath)
	{
		string directory = Path.GetDirectoryName(sourcePath)?.Replace('\\', '/');
		string name = Path.GetFileNameWithoutExtension(sourcePath);
		return (string.IsNullOrEmpty(directory) ? "Assets" : directory) + "/" + name + BAKED_SUFFIX;
	}
	private static string getHierarchyPath(Transform target, Transform root)
	{
		if (target == null)
		{
			return "null";
		}
		string path = target.name;
		Transform current = target.parent;
		while (current != null && current != root)
		{
			path = current.name + "/" + path;
			current = current.parent;
		}
		return path;
	}
}
