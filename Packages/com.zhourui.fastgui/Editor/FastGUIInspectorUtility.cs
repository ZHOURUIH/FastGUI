using System;
using UnityEditor;
using UnityEngine;

public static class FastGUIInspectorUtility
{
	public static void drawHeader(string title, string description)
	{
		EditorGUILayout.Space(2.0f);
		EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
		if (!string.IsNullOrEmpty(description))
		{
			EditorGUILayout.LabelField(description, EditorStyles.wordWrappedMiniLabel);
		}
		EditorGUILayout.Space(2.0f);
	}
	public static void drawSection(string title)
	{
		EditorGUILayout.Space(5.0f);
		EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
	}
	public static SerializedProperty drawProperty(SerializedObject serializedObject, string propertyName, string label = null, string tooltip = null, bool includeChildren = true)
	{
		SerializedProperty property = serializedObject.FindProperty(propertyName);
		if (property == null)
		{
			return null;
		}
		GUIContent content = string.IsNullOrEmpty(label) ? null : new GUIContent(label, tooltip ?? string.Empty);
		if (content == null)
		{
			EditorGUILayout.PropertyField(property, includeChildren);
		}
		else
		{
			EditorGUILayout.PropertyField(property, content, includeChildren);
		}
		return property;
	}
	public static void drawGraphicCommon(SerializedObject serializedObject)
	{
		drawSection("基础");
		drawProperty(serializedObject, "mMaterial", "材质（可选）", "不指定时使用所属 FastCanvas 的默认材质");
		drawProperty(serializedObject, "mColor", "颜色");
		drawProperty(serializedObject, "mVisible", "显示", "只控制这个 FastGUI 元素是否绘制，不会停用 GameObject");
		drawProperty(serializedObject, "mCull", "强制不绘制", "通常保持关闭。开启后该元素不会提交绘制，主要用于特殊裁剪或调试");
	}
	public static void drawCanvasBinding(Component component)
	{
		if (component == null)
		{
			return;
		}
		FastCanvas canvas = component.GetComponentInParent<FastCanvas>(true);
		if (canvas == null)
		{
			EditorGUILayout.HelpBox("当前组件不在 FastCanvas 子节点下，因此不会被 FastGUI 渲染。请把它移动到某个 FastCanvas 下面。", MessageType.Warning);
			return;
		}
		using (new EditorGUI.DisabledScope(true))
		{
			EditorGUILayout.ObjectField("FastCanvas", canvas, typeof(FastCanvas), true);
		}
	}
	public static void drawGraphicRuntimeStatus(FastUIRenderElement element)
	{
		if (element == null)
		{
			return;
		}
		drawSection("运行时状态");
		using (new EditorGUI.DisabledScope(true))
		{
			EditorGUILayout.IntField("顶点槽位", element.getVertexSlot());
			EditorGUILayout.IntField("绘制顺序", element.getRenderOrderIndex());
			EditorGUILayout.IntField("顶点起点", element.getCanvasRenderStart());
			EditorGUILayout.IntField("顶点数量", element.getCanvasRenderCount());
			EditorGUILayout.Toggle("实际参与绘制", element.isRenderActive());
			EditorGUILayout.Toggle("受裁剪区域影响", element.hasActiveClip());
			EditorGUILayout.IntField("批处理兼容类型", element.getSOACompatibilityID());
		}
	}
	public static SerializedProperty drawEnumPopup(SerializedObject serializedObject, string propertyName, string label, string[] displayNames, string tooltip = null)
	{
		SerializedProperty property = serializedObject.FindProperty(propertyName);
		if (property == null)
		{
			return null;
		}
		EditorGUI.showMixedValue = property.hasMultipleDifferentValues;
		EditorGUI.BeginChangeCheck();
		int value = Mathf.Clamp(property.enumValueIndex, 0, displayNames.Length - 1);
		int next = EditorGUILayout.Popup(new GUIContent(label, tooltip ?? string.Empty), value, displayNames);
		if (EditorGUI.EndChangeCheck())
		{
			property.enumValueIndex = next;
		}
		EditorGUI.showMixedValue = false;
		return property;
	}
	public static void notifyGraphicInspectorChanged(UnityEngine.Object[] targets)
	{
		for (int i = 0; i < targets.Length; ++i)
		{
			if (targets[i] is FastUIRenderElement element)
			{
				element.SendMessage("OnDidApplyAnimationProperties", SendMessageOptions.DontRequireReceiver);
				EditorUtility.SetDirty(element);
			}
		}
	}
	public static bool drawFoldout(ref bool value, string title)
	{
		value = EditorGUILayout.BeginFoldoutHeaderGroup(value, title);
		EditorGUILayout.EndFoldoutHeaderGroup();
		return value;
	}
	public static void drawReadOnlyText(string label, string value)
	{
		using (new EditorGUI.DisabledScope(true))
		{
			EditorGUILayout.TextField(label, value ?? string.Empty);
		}
	}
	public static void drawReadOnlyInt(string label, int value)
	{
		using (new EditorGUI.DisabledScope(true))
		{
			EditorGUILayout.IntField(label, value);
		}
	}
}
