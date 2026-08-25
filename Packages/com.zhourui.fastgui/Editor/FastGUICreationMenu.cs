using UnityEditor;
using UnityEngine;

public static class FastGUICreationMenu
{
	[MenuItem("GameObject/FastGUI/Canvas", false, 10)]
	private static void createCanvas(MenuCommand command)
	{
		GameObject gameObject = createRectObject("FastCanvas", command.context as GameObject, new Vector2(1920.0f, 1080.0f));
		Undo.AddComponent<FastCanvas>(gameObject);
		Selection.activeGameObject = gameObject;
	}
	[MenuItem("GameObject/FastGUI/Image (Sprite)", false, 20)]
	private static void createImage(MenuCommand command)
	{
		GameObject gameObject = createRectObject("FastImage", command.context as GameObject, new Vector2(100.0f, 100.0f));
		Undo.AddComponent<FastImage>(gameObject);
		Selection.activeGameObject = gameObject;
	}
	[MenuItem("GameObject/FastGUI/Raw Image (Texture)", false, 21)]
	private static void createRawImage(MenuCommand command)
	{
		GameObject gameObject = createRectObject("FastRawImage", command.context as GameObject, new Vector2(100.0f, 100.0f));
		Undo.AddComponent<FastRawImage>(gameObject);
		Selection.activeGameObject = gameObject;
	}
	[MenuItem("GameObject/FastGUI/Text", false, 22)]
	private static void createText(MenuCommand command)
	{
		GameObject gameObject = createRectObject("FastText", command.context as GameObject, new Vector2(240.0f, 60.0f));
		Undo.AddComponent<FastText>(gameObject);
		Selection.activeGameObject = gameObject;
	}
	[MenuItem("GameObject/FastGUI/Input Field", false, 23)]
	private static void createInputField(MenuCommand command)
	{
		GameObject gameObject = createRectObject("FastInputField", command.context as GameObject, new Vector2(240.0f, 50.0f));
		FastInputField input = Undo.AddComponent<FastInputField>(gameObject);
		Undo.RegisterFullObjectHierarchyUndo(gameObject, "Create FastInputField Hierarchy");
		input.getTextComponent();
		input.getPlaceholderComponent();
		input.getViewportClip();
		input.getSelectionGraphic();
		input.getCaretGraphic();
		EditorUtility.SetDirty(input);
		Selection.activeGameObject = gameObject;
	}
	[MenuItem("GameObject/FastGUI/显示隐藏分组", false, 30)]
	private static void createVisibilityRoot(MenuCommand command)
	{
		GameObject gameObject = createRectObject("FastVisibilityRoot", command.context as GameObject, new Vector2(100.0f, 100.0f));
		Undo.AddComponent<FastUIVisibility>(gameObject);
		Selection.activeGameObject = gameObject;
	}
	[MenuItem("GameObject/FastGUI/矩形裁剪区域", false, 31)]
	private static void createRectMask(MenuCommand command)
	{
		GameObject gameObject = createRectObject("FastRectMask2D", command.context as GameObject, new Vector2(300.0f, 300.0f));
		Undo.AddComponent<FastRectMask2D>(gameObject);
		Selection.activeGameObject = gameObject;
	}
	[MenuItem("GameObject/FastGUI/重复列表优化 (SOA)", false, 32)]
	private static void createSOAGroup(MenuCommand command)
	{
		GameObject gameObject = createRectObject("FastSOARenderGroup", command.context as GameObject, new Vector2(100.0f, 100.0f));
		Undo.AddComponent<FastSOARenderGroup>(gameObject);
		Selection.activeGameObject = gameObject;
	}
	private static GameObject createRectObject(string name, GameObject parent, Vector2 size)
	{
		GameObject gameObject = new(name, typeof(RectTransform));
		Undo.RegisterCreatedObjectUndo(gameObject, "Create " + name);
		if (parent == null && Selection.activeTransform != null)
		{
			parent = Selection.activeTransform.gameObject;
		}
		if (parent != null)
		{
			GameObjectUtility.SetParentAndAlign(gameObject, parent);
		}
		RectTransform rectTransform = (RectTransform)gameObject.transform;
		rectTransform.sizeDelta = size;
		rectTransform.localScale = Vector3.one;
		rectTransform.localRotation = Quaternion.identity;
		rectTransform.anchoredPosition3D = Vector3.zero;
		return gameObject;
	}
}
