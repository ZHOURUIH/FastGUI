using TMPro;
using UnityEditor;
using UnityEngine;

public abstract class FastUIRenderElementEditorBase : Editor
{
	protected bool mShowRuntime;
	protected void beginInspector(string title, string description)
	{
		serializedObject.Update();
		FastGUIInspectorUtility.drawHeader(title, description);
		FastGUIInspectorUtility.drawCanvasBinding(target as Component);
	}
	protected void endInspector(bool changed)
	{
		serializedObject.ApplyModifiedProperties();
		if (changed)
		{
			FastGUIInspectorUtility.notifyGraphicInspectorChanged(targets);
		}
		if (targets.Length == 1 && FastGUIInspectorUtility.drawFoldout(ref mShowRuntime, "运行时状态（高级）"))
		{
			FastGUIInspectorUtility.drawGraphicRuntimeStatus(target as FastUIRenderElement);
		}
	}
}

[CustomEditor(typeof(FastCanvas))]
[CanEditMultipleObjects]
public class FastCanvasEditor : Editor
{
	private bool mShowPerformance;
	private bool mShowRuntime;
	public override void OnInspectorGUI()
	{
		serializedObject.Update();
		FastGUIInspectorUtility.drawHeader("FastCanvas", "FastGUI 的 UI 根节点。FastImage、FastRawImage、FastText 等子节点会由它统一收集和渲染。");
		FastGUIInspectorUtility.drawSection("渲染");
		FastGUIInspectorUtility.drawProperty(serializedObject, "mDefaultMaterial", "默认材质", "子节点没有单独指定 Material 时使用这里的材质");
		drawSortingLayer();
		FastGUIInspectorUtility.drawProperty(serializedObject, "mSortingOrder", "排序值");
		FastGUIInspectorUtility.drawProperty(serializedObject, "mRenderVisible", "显示", "只控制这个 FastCanvas 是否绘制，不会停用 GameObject，也不会触发 OnEnable / OnDisable");
		mShowPerformance = EditorGUILayout.Foldout(mShowPerformance, "高级性能设置（一般无需修改）", true);
		if (mShowPerformance)
		{
			EditorGUI.indentLevel++;
			EditorGUILayout.HelpBox("这些参数用于极端规模 UI 的性能调优。没有专门 Benchmark 数据时建议保持默认值。", MessageType.Info);
			FastGUIInspectorUtility.drawProperty(serializedObject, "mVisibilityIndexThreshold", "局部显隐阈值", "控制大量显隐变化时何时切换索引更新策略。普通项目保持默认值即可");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mPositionDeltaPackedQueueMinCount", "批量位置更新阈值", "控制大量位置变化时何时切换批量处理方式。普通项目保持默认值即可");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mSimpleTextCanvasBatchMinCount", "文本批处理阈值", "简单文本达到该数量后启用批量处理。普通项目保持默认值即可");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mBulkPositionDirtyEnvelopeEnabled", "合并批量位置更新范围", "大量节点一起移动时合并需要更新的顶点范围");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mBulkPositionSlotCacheEnabled", "缓存批量位置槽位", "减少重复查找需要更新的顶点位置");
			SerializedProperty originShift = FastGUIInspectorUtility.drawProperty(serializedObject, "mRenderOriginShiftEnabled", "大子树整体移动优化", "移动包含大量子节点的 UI 块时减少逐顶点位置更新；自定义 Shader 读取 Object Space 顶点位置时不要开启");
			if (originShift != null && !originShift.hasMultipleDifferentValues && originShift.boolValue)
			{
				FastGUIInspectorUtility.drawProperty(serializedObject, "mRenderOriginShiftMinSavedVertexCount", "最少节省顶点数");
				EditorGUILayout.HelpBox("该优化会改变内部 Mesh 的对象空间顶点位置。使用普通 UI Shader 时通常没有问题；如果自定义 Shader 读取 Object Space 顶点位置，请保持关闭。", MessageType.Warning);
			}
			EditorGUI.indentLevel--;
		}
		serializedObject.ApplyModifiedProperties();
		if (targets.Length == 1 && target is FastCanvas canvas)
		{
			mShowRuntime = EditorGUILayout.Foldout(mShowRuntime, "运行时状态（只读）", true);
			if (mShowRuntime)
			{
				drawCanvasStatus(canvas);
			}
			drawCanvasActions(canvas);
		}
	}
	private void drawSortingLayer()
	{
		SerializedProperty property = serializedObject.FindProperty("mSortingLayerName");
		if (property == null)
		{
			return;
		}
		if (property.hasMultipleDifferentValues)
		{
			EditorGUILayout.PropertyField(property, new GUIContent("Sorting Layer"));
			return;
		}
		SortingLayer[] layers = SortingLayer.layers;
		string[] names = new string[layers.Length];
		int currentIndex = 0;
		for (int i = 0; i < layers.Length; ++i)
		{
			names[i] = layers[i].name;
			if (names[i] == property.stringValue)
			{
				currentIndex = i;
			}
		}
		int nextIndex = EditorGUILayout.Popup("Sorting Layer", currentIndex, names);
		if (nextIndex >= 0 && nextIndex < names.Length)
		{
			property.stringValue = names[nextIndex];
		}
	}
	private void drawCanvasStatus(FastCanvas canvas)
	{
		FastGUIInspectorUtility.drawReadOnlyInt("渲染元素", canvas.getRenderElementCount());
		FastGUIInspectorUtility.drawReadOnlyInt("文本元素", canvas.getTextElementCount());
		FastGUIInspectorUtility.drawReadOnlyInt("绘制批次", canvas.getBatchCount());
		FastGUIInspectorUtility.drawReadOnlyInt("布局节点", canvas.getTransformNodeCount());
		FastGUIInspectorUtility.drawReadOnlyInt("待整理排序槽位", canvas.getTombstoneCount());
		FastGUIInspectorUtility.drawReadOnlyInt("隐藏子树", canvas.getHiddenRootCount());
		FastGUIInspectorUtility.drawReadOnlyInt("裁剪区域", canvas.getClipRootCount());
		FastGUIInspectorUtility.drawReadOnlyInt("重复列表优化组", canvas.getSOAGroupCount());
		FastGUIInspectorUtility.drawReadOnlyInt("相邻SOA合并簇", canvas.getSOAAdjacentMergeClusterCount());
		FastGUIInspectorUtility.drawReadOnlyText("布局数据后端（高级）", canvas.getTransformNodeBackendName());
		FastUIMeshRenderer renderer = canvas.getMeshRenderer();
		if (renderer != null)
		{
			FastGUIInspectorUtility.drawReadOnlyText("顶点上传方式", renderer.getVertexUploadBackend().ToString());
			FastGUIInspectorUtility.drawReadOnlyText("索引上传方式", renderer.getIndexUploadBackend().ToString());
			FastGUIInspectorUtility.drawReadOnlyText("GPU 索引格式", renderer.getGPUIndexFormat() + " / " + renderer.getGPUIndexStride() + "B");
			FastGUIInspectorUtility.drawReadOnlyInt("GPU 顶点范围", renderer.getVertexSpan());
			FastGUIInspectorUtility.drawReadOnlyText("索引上传详情（高级）", renderer.getDirectGPUIndexStatus());
		}
	}
	private void drawCanvasActions(FastCanvas canvas)
	{
		FastGUIInspectorUtility.drawSection("维护工具");
		using (new EditorGUILayout.HorizontalScope())
		{
			if (GUILayout.Button("重新扫描子节点"))
			{
				canvas.refreshDescendantBindings();
				SceneView.RepaintAll();
			}
			if (GUILayout.Button("立即刷新渲染"))
			{
				canvas.flushFrameNow();
				SceneView.RepaintAll();
			}
		}
		using (new EditorGUI.DisabledScope(canvas.getTombstoneCount() <= 0))
		{
			if (GUILayout.Button("整理无效排序槽位"))
			{
				canvas.compactRenderOrderTombstones();
			}
		}
	}
}

[CustomEditor(typeof(FastRawImage))]
[CanEditMultipleObjects]
public class FastRawImageEditor : FastUIRenderElementEditorBase
{
	public override void OnInspectorGUI()
	{
		beginInspector("FastRawImage", "直接显示 Texture 的图片组件。适合大图、RenderTexture、下载图片或其他不需要 Sprite 功能的纹理；普通小图标优先使用 FastImage。");
		EditorGUI.BeginChangeCheck();
		FastGUIInspectorUtility.drawGraphicCommon(serializedObject);
		FastGUIInspectorUtility.drawSection("纹理");
		SerializedProperty texture = FastGUIInspectorUtility.drawProperty(serializedObject, "mTexture", "Texture", "大图、RenderTexture、运行时下载纹理等直接使用 Texture 的内容");
		FastGUIInspectorUtility.drawProperty(serializedObject, "mUVRect", "UV 区域", "通常保持 (0,0,1,1)；需要显示 Texture 的局部区域时再修改");
		bool changed = EditorGUI.EndChangeCheck();
		endInspector(changed);
		if (texture != null && !texture.hasMultipleDifferentValues && texture.objectReferenceValue == null)
		{
			EditorGUILayout.HelpBox("未指定 Texture 时会显示白色，可配合 Color 作为纯色块使用。", MessageType.Info);
		}
	}
}

[CustomEditor(typeof(FastImage))]
[CanEditMultipleObjects]
public class FastImageEditor : FastUIRenderElementEditorBase
{
	private static readonly string[] IMAGE_TYPE_NAMES = { "Simple", "Sliced", "Tiled", "Filled" };
	private static readonly string[] FILL_METHOD_NAMES = { "Horizontal", "Vertical", "Radial 90", "Radial 180", "Radial 360" };
	private static readonly string[] ORIGIN_HORIZONTAL = { "Left", "Right" };
	private static readonly string[] ORIGIN_VERTICAL = { "Bottom", "Top" };
	private static readonly string[] ORIGIN_RADIAL90 = { "Bottom Left", "Top Left", "Top Right", "Bottom Right" };
	private static readonly string[] ORIGIN_RADIAL180 = { "Bottom", "Left", "Top", "Right" };
	private static readonly string[] ORIGIN_RADIAL360 = { "Bottom", "Right", "Top", "Left" };
	private bool mShowFastGUI;
	public override void OnInspectorGUI()
	{
		serializedObject.Update();
		drawScript();
		EditorGUI.BeginChangeCheck();
		SerializedProperty sprite = FastGUIInspectorUtility.drawProperty(serializedObject, "mSprite", "Source Image");
		FastGUIInspectorUtility.drawProperty(serializedObject, "mColor", "Color");
		FastGUIInspectorUtility.drawProperty(serializedObject, "mMaterial", "Material");
		SerializedProperty type = FastGUIInspectorUtility.drawEnumPopup(serializedObject, "mType", "Image Type", IMAGE_TYPE_NAMES);
		if (type != null && !type.hasMultipleDifferentValues)
		{
			FastUIImageType imageType = (FastUIImageType)type.enumValueIndex;
			drawTypeProperties(imageType);
		}
		bool changed = EditorGUI.EndChangeCheck();
		serializedObject.ApplyModifiedProperties();
		if (changed)
		{
			FastGUIInspectorUtility.notifyGraphicInspectorChanged(targets);
		}
		drawNativeSizeButton(sprite);
		drawWarnings(sprite, type);
		drawFastGUIOptions();
	}
	private void drawScript()
	{
		SerializedProperty script = serializedObject.FindProperty("m_Script");
		if (script == null)
		{
			return;
		}
		using (new EditorGUI.DisabledScope(true))
		{
			EditorGUILayout.PropertyField(script);
		}
	}
	private void drawTypeProperties(FastUIImageType imageType)
	{
		if (imageType == FastUIImageType.Simple)
		{
			FastGUIInspectorUtility.drawProperty(serializedObject, "mPreserveAspect", "Preserve Aspect");
			return;
		}
		if (imageType == FastUIImageType.Sliced || imageType == FastUIImageType.Tiled)
		{
			FastGUIInspectorUtility.drawProperty(serializedObject, "mFillCenter", "Fill Center");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mPixelsPerUnitMultiplier", "Pixels Per Unit Multiplier");
			return;
		}
		if (imageType != FastUIImageType.Filled)
		{
			return;
		}
		SerializedProperty fillMethod = FastGUIInspectorUtility.drawEnumPopup(serializedObject, "mFillMethod", "Fill Method", FILL_METHOD_NAMES);
		if (fillMethod != null && !fillMethod.hasMultipleDifferentValues)
		{
			drawFillOrigin((FastUIImageFillMethod)fillMethod.enumValueIndex);
		}
		FastGUIInspectorUtility.drawProperty(serializedObject, "mFillAmount", "Fill Amount");
		FastGUIInspectorUtility.drawProperty(serializedObject, "mFillClockwise", "Clockwise");
		FastGUIInspectorUtility.drawProperty(serializedObject, "mPreserveAspect", "Preserve Aspect");
	}
	private void drawFillOrigin(FastUIImageFillMethod method)
	{
		string[] originNames = getFillOriginNames(method);
		SerializedProperty fillOrigin = serializedObject.FindProperty("mFillOrigin");
		if (fillOrigin == null)
		{
			return;
		}
		EditorGUI.showMixedValue = fillOrigin.hasMultipleDifferentValues;
		EditorGUI.BeginChangeCheck();
		int value = Mathf.Clamp(fillOrigin.intValue, 0, originNames.Length - 1);
		int next = EditorGUILayout.Popup("Fill Origin", value, originNames);
		if (EditorGUI.EndChangeCheck())
		{
			fillOrigin.intValue = next;
		}
		EditorGUI.showMixedValue = false;
	}
	private void drawNativeSizeButton(SerializedProperty sprite)
	{
		bool disabled = sprite == null || (!sprite.hasMultipleDifferentValues && sprite.objectReferenceValue == null);
		using (new EditorGUI.DisabledScope(disabled))
		{
			using (new EditorGUILayout.HorizontalScope())
			{
				GUILayout.FlexibleSpace();
				if (GUILayout.Button("Set Native Size", GUILayout.Width(120.0f)))
				{
					for (int i = 0; i < targets.Length; ++i)
					{
						if (targets[i] is FastImage image)
						{
							Undo.RecordObject(image.getRectTransform(), "Set Native Size");
							image.setNativeSize();
							EditorUtility.SetDirty(image.getRectTransform());
							PrefabUtility.RecordPrefabInstancePropertyModifications(image.getRectTransform());
						}
					}
					SceneView.RepaintAll();
				}
			}
		}
	}
	private void drawWarnings(SerializedProperty sprite, SerializedProperty type)
	{
		if (targets.Length == 1 && target is FastImage image && image.GetComponentInParent<FastCanvas>(true) == null)
		{
			EditorGUILayout.HelpBox("This FastImage is not under a FastCanvas and will not be rendered.", MessageType.Warning);
		}
		if (sprite == null || type == null || sprite.hasMultipleDifferentValues || type.hasMultipleDifferentValues)
		{
			return;
		}
		if (sprite.objectReferenceValue is Sprite sourceSprite && (FastUIImageType)type.enumValueIndex == FastUIImageType.Sliced && sourceSprite.border == Vector4.zero)
		{
			EditorGUILayout.HelpBox("Sliced requires Border values on the Sprite. Set the border in Sprite Editor or use Simple.", MessageType.Warning);
		}
	}
	private void drawFastGUIOptions()
	{
		mShowFastGUI = EditorGUILayout.Foldout(mShowFastGUI, "FastGUI", true);
		if (!mShowFastGUI)
		{
			return;
		}
		EditorGUI.indentLevel++;
		serializedObject.Update();
		EditorGUI.BeginChangeCheck();
		FastGUIInspectorUtility.drawProperty(serializedObject, "mVisible", "Visible", "Controls FastGUI rendering only. It does not disable the GameObject.");
		FastGUIInspectorUtility.drawProperty(serializedObject, "mCull", "Cull", "Forces this element to skip rendering. Normally leave this disabled.");
		bool changed = EditorGUI.EndChangeCheck();
		serializedObject.ApplyModifiedProperties();
		if (changed)
		{
			FastGUIInspectorUtility.notifyGraphicInspectorChanged(targets);
		}
		FastGUIInspectorUtility.drawCanvasBinding(target as Component);
		if (targets.Length == 1 && FastGUIInspectorUtility.drawFoldout(ref mShowRuntime, "Runtime (Read Only)"))
		{
			FastGUIInspectorUtility.drawGraphicRuntimeStatus(target as FastUIRenderElement);
		}
		EditorGUI.indentLevel--;
	}
	private static string[] getFillOriginNames(FastUIImageFillMethod method)
	{
		switch (method)
		{
			case FastUIImageFillMethod.Horizontal: return ORIGIN_HORIZONTAL;
			case FastUIImageFillMethod.Vertical: return ORIGIN_VERTICAL;
			case FastUIImageFillMethod.Radial90: return ORIGIN_RADIAL90;
			case FastUIImageFillMethod.Radial180: return ORIGIN_RADIAL180;
			default: return ORIGIN_RADIAL360;
		}
	}
}

[CustomEditor(typeof(FastText))]
[CanEditMultipleObjects]
public class FastTextEditor : FastUIRenderElementEditorBase
{
	private bool mShowLayout;
	public override void OnInspectorGUI()
	{
		beginInspector("FastText", "用于显示 UI 文本。支持字体、富文本、自动换行、字符间距和水平/垂直对齐。");
		EditorGUI.BeginChangeCheck();
		FastGUIInspectorUtility.drawGraphicCommon(serializedObject);
		FastGUIInspectorUtility.drawSection("文本");
		SerializedProperty font = FastGUIInspectorUtility.drawProperty(serializedObject, "mFont", "字体资源");
		FastGUIInspectorUtility.drawProperty(serializedObject, "mText", "文本");
		FastGUIInspectorUtility.drawProperty(serializedObject, "mFontSize", "字号");
		FastGUIInspectorUtility.drawProperty(serializedObject, "mCharacterSpacing", "字符间距");
		FastGUIInspectorUtility.drawProperty(serializedObject, "mLineSpacing", "行间距");
		FastGUIInspectorUtility.drawProperty(serializedObject, "mWordWrap", "自动换行");
		FastGUIInspectorUtility.drawProperty(serializedObject, "mRichText", "富文本");
		FastGUIInspectorUtility.drawProperty(serializedObject, "mHorizontalAlignment", "水平对齐");
		FastGUIInspectorUtility.drawProperty(serializedObject, "mVerticalAlignment", "垂直对齐");
		SerializedProperty missing = FastGUIInspectorUtility.drawProperty(serializedObject, "mMissingCharacter", "缺字替代字符", "字体找不到某个字符时使用的替代字符");
		bool changed = EditorGUI.EndChangeCheck();
		endInspector(changed);
		if (font != null && !font.hasMultipleDifferentValues && font.objectReferenceValue == null)
		{
			EditorGUILayout.HelpBox("需要指定字体资源，否则文本无法正常显示。", MessageType.Error);
		}
		if (missing != null && !missing.hasMultipleDifferentValues)
		{
			EditorGUILayout.LabelField("缺字替代 Unicode", "U+" + missing.longValue.ToString("X4"), EditorStyles.miniLabel);
		}
		if (targets.Length == 1 && target is FastText text)
		{
			mShowLayout = EditorGUILayout.Foldout(mShowLayout, "文本布局状态（只读）", true);
			if (mShowLayout)
			{
				using (new EditorGUI.DisabledScope(true))
				{
					EditorGUILayout.IntField("行数", text.getLineCount());
					EditorGUILayout.IntField("可见字符", text.getVisibleGlyphCount());
					EditorGUILayout.IntField("缺失字符", text.getMissingGlyphCount());
					EditorGUILayout.IntField("备用字体字符", text.getFallbackGlyphCount());
					EditorGUILayout.IntField("字体贴图绘制段", text.getRenderRunCount());
					EditorGUILayout.Vector2Field("建议尺寸", new Vector2(text.getPreferredWidth(), text.getPreferredHeight()));
				}
				if (text.getMissingGlyphCount() > 0)
				{
					EditorGUILayout.HelpBox("当前文本中有字符无法从主字体或备用字体中找到，请检查字体资源。", MessageType.Warning);
				}
			}
		}
	}
}

[CustomEditor(typeof(FastMask))]
[CanEditMultipleObjects]
public class FastMaskEditor : Editor
{
	public override void OnInspectorGUI()
	{
		serializedObject.Update();
		FastGUIInspectorUtility.drawHeader("FastMask", "使用当前图片或文字的形状裁剪子节点。矩形区域请优先使用 FastRectMask2D，只有非矩形裁剪才需要 FastMask。");
		FastGUIInspectorUtility.drawCanvasBinding(target as Component);
		EditorGUI.BeginChangeCheck();
		FastGUIInspectorUtility.drawProperty(serializedObject, "mShowMaskGraphic", "显示遮罩本身", "关闭后遮罩仍然生效，但遮罩图片/文字本身不显示");
		bool changed = EditorGUI.EndChangeCheck();
		serializedObject.ApplyModifiedProperties();
		if (changed)
		{
			for (int i = 0; i < targets.Length; ++i)
			{
				if (targets[i] is FastMask changedMask)
				{
					changedMask.refreshMaskStates();
				}
			}
		}
		if (targets.Length == 1 && target is FastMask mask)
		{
			FastUIRenderElement graphic = mask.GetComponent<FastUIRenderElement>();
			if (graphic == null)
			{
				EditorGUILayout.HelpBox("FastMask需要与FastRawImage / FastImage / FastText等FastUIRenderElement位于同一GameObject。", MessageType.Error);
			}
			int depth = mask.getDepth();
			FastGUIInspectorUtility.drawReadOnlyInt("遮罩嵌套层级", depth);
			if (depth >= FastMaskUtility.MAX_MASK_DEPTH)
			{
				EditorGUILayout.HelpBox("遮罩嵌套已经达到 FastGUI 支持的最大层级 " + FastMaskUtility.MAX_MASK_DEPTH + "，请减少嵌套。", MessageType.Error);
			}
		}
	}
}

[CustomEditor(typeof(FastRectMask2D))]
[CanEditMultipleObjects]
public class FastRectMask2DEditor : Editor
{
	public override void OnInspectorGUI()
	{
		serializedObject.Update();
		FastGUIInspectorUtility.drawHeader("FastRectMask2D", "使用当前 RectTransform 的矩形范围裁剪子节点，常用于滚动列表、窗口和局部可视区域。");
		FastGUIInspectorUtility.drawCanvasBinding(target as Component);
		EditorGUI.BeginChangeCheck();
		FastGUIInspectorUtility.drawProperty(serializedObject, "mPadding", "边距 (左/下/右/上)", "正值会从对应方向向内缩小可见区域");
		bool changed = EditorGUI.EndChangeCheck();
		serializedObject.ApplyModifiedProperties();
		if (changed)
		{
			for (int i = 0; i < targets.Length; ++i)
			{
				if (targets[i] is FastRectMask2D changedMask)
				{
					changedMask.notifyClipChanged();
				}
			}
		}
		if (targets.Length == 1 && target is FastRectMask2D mask)
		{
			FastGUIInspectorUtility.drawReadOnlyInt("遮罩嵌套层级", mask.getDepth());
			using (new EditorGUI.DisabledScope(true))
			{
				EditorGUILayout.RectField("实际裁剪区域", mask.getClipRect());
			}
			if (mask.getDepth() >= FastMaskUtility.MAX_MASK_DEPTH)
			{
				EditorGUILayout.HelpBox("遮罩嵌套已经达到 FastGUI 支持的最大层级 " + FastMaskUtility.MAX_MASK_DEPTH + "，请减少嵌套。", MessageType.Error);
			}
		}
	}
}

[CustomEditor(typeof(FastUIVisibility))]
[CanEditMultipleObjects]
public class FastUIVisibilityEditor : Editor
{
	public override void OnInspectorGUI()
	{
		serializedObject.Update();
		FastGUIInspectorUtility.drawHeader("FastUIVisibility", "用于高频显示或隐藏一组 FastGUI 子节点。它只停止绘制，不会停用 GameObject，也不会触发 OnEnable / OnDisable。");
		FastGUIInspectorUtility.drawCanvasBinding(target as Component);
		EditorGUI.BeginChangeCheck();
		SerializedProperty visible = FastGUIInspectorUtility.drawProperty(serializedObject, "mVisible", "显示");
		bool changed = EditorGUI.EndChangeCheck();
		serializedObject.ApplyModifiedProperties();
		if (changed)
		{
			for (int i = 0; i < targets.Length; ++i)
			{
				if (targets[i] is FastUIVisibility visibility)
				{
					visibility.refreshCanvas();
				}
			}
		}
		EditorGUILayout.HelpBox("只想让 UI 显示/隐藏时优先使用这里的显示状态。只有确实需要停用 GameObject、暂停脚本或触发 Unity 生命周期回调时才使用 SetActive。", MessageType.Info);
	}
}

[CustomEditor(typeof(FastSOARenderGroup))]
[CanEditMultipleObjects]
public class FastSOARenderGroupEditor : Editor
{
	public override void OnInspectorGUI()
	{
		serializedObject.Update();
		FastGUIInspectorUtility.drawHeader("FastSOARenderGroup", "高级批处理优化组件。适合背包格子、列表项等大量重复且结构相似的直接子节点；普通 UI 不需要添加。");
		FastGUIInspectorUtility.drawCanvasBinding(target as Component);
		SerializedProperty mode = FastGUIInspectorUtility.drawProperty(serializedObject, "mStructureMode", "子节点结构模式", "FixedStructure 适合每个列表项结构完全一致；SparseStructure 允许少量节点缺失或额外存在");
		FastGUIInspectorUtility.drawProperty(serializedObject, "mAllowAdjacentGroupMerge", "允许相邻SOA合并", "仅在你确认本Group可以和相邻、同样开启此选项的SOA Group互相穿插绘制时开启；Runtime不会做空间重叠检测");
		serializedObject.ApplyModifiedProperties();
		if (mode != null && !mode.hasMultipleDifferentValues && (FastSOAStructureMode)mode.enumValueIndex == FastSOAStructureMode.SparseStructure)
		{
			EditorGUILayout.HelpBox("当前模式允许不同列表项缺少或额外包含少量渲染节点，但只支持一层 FastSOARenderGroup。", MessageType.Info);
		}
		if (targets.Length == 1 && target is FastSOARenderGroup group)
		{
			FastGUIInspectorUtility.drawReadOnlyInt("直接子节点数量", group.transform.childCount);
			if (group.getAllowAdjacentGroupMerge())
			{
				EditorGUILayout.HelpBox("已允许与相邻SOA Group合并。只有双方都开启、均为顶层FixedStructure、无Nested且RenderRange连续时才会生效。开发者负责保证跨Group重排不会改变视觉层级。", MessageType.Warning);
			}
			if (!group.getLastBuildValid())
			{
				EditorGUILayout.HelpBox(group.getLastBuildError(), MessageType.Warning);
			}
			else
			{
				EditorGUILayout.HelpBox("当前重复子节点结构可以正常使用批处理优化。", MessageType.None);
			}
		}
		if (GUILayout.Button("扫描场景中的可优化重复列表"))
		{
			FastSOAEditorAdvisor.scanFromMenu();
		}
	}
}

[CustomEditor(typeof(FastInputField))]
[CanEditMultipleObjects]
public class FastInputFieldEditor : Editor
{
	private bool mShowVisual = true;
	private bool mShowBehavior = true;
	private bool mShowValidation = true;
	private bool mShowHierarchy;
	private bool mShowEvents;
	public override void OnInspectorGUI()
	{
		serializedObject.Update();
		FastGUIInspectorUtility.drawHeader("FastInputField", "FastGUI 输入框。可以直接设置文字、占位提示、输入规则和事件；内部显示节点通常由组件自动管理。");
		FastGUIInspectorUtility.drawCanvasBinding(target as Component);
		EditorGUI.BeginChangeCheck();
		mShowVisual = EditorGUILayout.Foldout(mShowVisual, "外观", true);
		if (mShowVisual)
		{
			EditorGUI.indentLevel++;
			FastGUIInspectorUtility.drawProperty(serializedObject, "mFont", "字体资源");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mText", "文本");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mPlaceholder", "占位提示");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mFontSize", "字号");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mTextColor", "文字颜色");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mPlaceholderColor", "占位提示颜色");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mCaretColor", "光标颜色");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mSelectionColor", "选区颜色");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mTextPadding", "文字边距 (左/下/右/上)");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mCaretWidth", "光标宽度");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mCaretBlinkRate", "光标闪烁速度");
			EditorGUI.indentLevel--;
		}
		mShowBehavior = EditorGUILayout.Foldout(mShowBehavior, "交互行为", true);
		if (mShowBehavior)
		{
			EditorGUI.indentLevel++;
			FastGUIInspectorUtility.drawProperty(serializedObject, "mInteractable", "允许输入");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mReadOnly", "只读");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mOnFocusSelectAll", "获得焦点时全选");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mRestoreOriginalTextOnEscape", "按 Esc 恢复原文本");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mEnableTouchScreenKeyboard", "启用系统软键盘");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mEventCamera", "事件相机");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mLineType", "行模式");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mCharacterLimit", "字符上限");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mLineLimit", "行数上限");
			EditorGUI.indentLevel--;
		}
		mShowValidation = EditorGUILayout.Foldout(mShowValidation, "输入规则", true);
		if (mShowValidation)
		{
			EditorGUI.indentLevel++;
			FastGUIInspectorUtility.drawProperty(serializedObject, "mContentType", "内容类型");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mInputType", "输入类型");
			SerializedProperty validation = FastGUIInspectorUtility.drawProperty(serializedObject, "mCharacterValidation", "字符校验");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mKeyboardType", "软键盘类型");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mAsteriskChar", "密码替代字符");
			if (validation != null && !validation.hasMultipleDifferentValues)
			{
				FastInputFieldCharacterValidation type = (FastInputFieldCharacterValidation)validation.enumValueIndex;
				if (type == FastInputFieldCharacterValidation.Regex)
				{
					FastGUIInspectorUtility.drawProperty(serializedObject, "mRegexValue", "Regex");
				}
				else if (type == FastInputFieldCharacterValidation.CustomValidator)
				{
					FastGUIInspectorUtility.drawProperty(serializedObject, "mInputValidator", "自定义校验器");
				}
			}
			EditorGUI.indentLevel--;
		}
		bool changed = EditorGUI.EndChangeCheck();
		serializedObject.ApplyModifiedProperties();
		if (changed)
		{
			syncExistingInputFieldVisuals();
		}
		mShowHierarchy = EditorGUILayout.Foldout(mShowHierarchy, "内部显示节点（通常自动管理）", true);
		if (mShowHierarchy)
		{
			EditorGUI.indentLevel++;
			using (new EditorGUI.DisabledScope(true))
			{
				FastGUIInspectorUtility.drawProperty(serializedObject, "mViewportClip", "可视区域");
				FastGUIInspectorUtility.drawProperty(serializedObject, "mTextComponent", "Text");
				FastGUIInspectorUtility.drawProperty(serializedObject, "mPlaceholderComponent", "占位提示");
				FastGUIInspectorUtility.drawProperty(serializedObject, "mSelectionGraphic", "选区");
				FastGUIInspectorUtility.drawProperty(serializedObject, "mCaretGraphic", "光标");
			}
			EditorGUI.indentLevel--;
		}
		if (targets.Length == 1 && target is FastInputField input)
		{
			if (!hasCompleteHierarchy(input))
			{
				EditorGUILayout.HelpBox("输入框的文字、占位提示、光标等显示节点还没有生成。运行时可以自动创建，也可以现在生成以便在编辑器里直接预览。", MessageType.Info);
			}
			if (GUILayout.Button("生成 / 修复输入框显示节点"))
			{
				Undo.RegisterFullObjectHierarchyUndo(input.gameObject, "Build FastInputField Hierarchy");
				input.getTextComponent();
				input.getPlaceholderComponent();
				input.getViewportClip();
				input.getSelectionGraphic();
				input.getCaretGraphic();
				EditorUtility.SetDirty(input);
				serializedObject.Update();
			}
		}
		mShowEvents = EditorGUILayout.Foldout(mShowEvents, "事件", true);
		if (mShowEvents)
		{
			serializedObject.Update();
			FastGUIInspectorUtility.drawProperty(serializedObject, "mOnValueChanged", "内容变化");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mOnSubmit", "提交");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mOnEndEdit", "结束编辑");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mOnSelect", "获得焦点");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mOnDeselect", "失去焦点");
			serializedObject.ApplyModifiedProperties();
		}
	}
	private bool hasCompleteHierarchy(FastInputField input)
	{
		SerializedProperty viewport = serializedObject.FindProperty("mViewportClip");
		SerializedProperty text = serializedObject.FindProperty("mTextComponent");
		SerializedProperty placeholder = serializedObject.FindProperty("mPlaceholderComponent");
		SerializedProperty selection = serializedObject.FindProperty("mSelectionGraphic");
		SerializedProperty caret = serializedObject.FindProperty("mCaretGraphic");
		return viewport != null && viewport.objectReferenceValue != null && text != null && text.objectReferenceValue != null &&
			placeholder != null && placeholder.objectReferenceValue != null && selection != null && selection.objectReferenceValue != null &&
			caret != null && caret.objectReferenceValue != null;
	}
	private void syncExistingInputFieldVisuals()
	{
		for (int i = 0; i < targets.Length; ++i)
		{
			if (targets[i] is not FastInputField input)
			{
				continue;
			}
			SerializedObject inputObject = new(input);
			SerializedProperty text = inputObject.FindProperty("mTextComponent");
			if (text == null || text.objectReferenceValue == null)
			{
				continue;
			}
			input.SendMessage("applyViewportPadding", SendMessageOptions.DontRequireReceiver);
			input.SendMessage("configureVisualComponents", SendMessageOptions.DontRequireReceiver);
			input.SendMessage("refreshTextDisplay", SendMessageOptions.DontRequireReceiver);
			input.SendMessage("refreshPlaceholder", SendMessageOptions.DontRequireReceiver);
			input.SendMessage("refreshCaretAndSelection", SendMessageOptions.DontRequireReceiver);
			EditorUtility.SetDirty(input);
		}
	}
}

[CustomEditor(typeof(FastUIVirtualizeStaticRawImage))]
[CanEditMultipleObjects]
public class FastUIVirtualizeStaticRawImageEditor : Editor
{
	public override void OnInspectorGUI()
	{
		FastGUIInspectorUtility.drawHeader("静态装饰节点优化", "用于纯装饰 FastRawImage。生成优化 Prefab 后，这个独立节点会被合并，从而减少运行时 GameObject / RectTransform 数量。");
		if (targets.Length == 1 && target is FastUIVirtualizeStaticRawImage marker)
		{
			FastRawImage rawImage = marker.GetComponent<FastRawImage>();
			if (rawImage == null)
			{
				EditorGUILayout.HelpBox("该优化标记必须和 FastRawImage 放在同一个 GameObject 上。", MessageType.Error);
			}
			if (marker.transform.childCount != 0)
			{
				EditorGUILayout.HelpBox("静态装饰优化只支持没有子节点的图片；当前节点下面还有其他节点。", MessageType.Warning);
			}
		}
		EditorGUILayout.HelpBox("只应标记运行时不会改图片、颜色、位置、尺寸、显隐，也不会被业务代码单独访问的纯装饰节点。修改纹理、材质或 Prefab 布局后需要重新生成优化 Prefab。", MessageType.Info);
		using (new EditorGUILayout.HorizontalScope())
		{
			if (GUILayout.Button("生成优化 Prefab"))
			{
				EditorApplication.ExecuteMenuItem("GameObject/FastGUI/Bake Prefab Virtualization");
			}
			if (GUILayout.Button("移除标记"))
			{
				for (int i = 0; i < targets.Length; ++i)
				{
					Undo.DestroyObjectImmediate(targets[i]);
				}
			}
		}
	}
}

[CustomEditor(typeof(FastUIVirtualizationSource))]
public class FastUIVirtualizationSourceEditor : Editor
{
	public override void OnInspectorGUI()
	{
		FastGUIInspectorUtility.drawHeader("静态装饰合并结果", "该组件由 FastGUI 自动维护，用于记录原始 Prefab 与优化后 Prefab 的关系，通常不需要手动修改。");
		if (target is not FastUIVirtualizationSource source)
		{
			return;
		}
		FastUIVirtualizationStats stats = source.getStats();
		using (new EditorGUI.DisabledScope(true))
		{
			EditorGUILayout.ObjectField("优化后 Prefab", source.getBakedTemplate(), typeof(GameObject), false);
			EditorGUILayout.Toggle("优化结果有效", stats.mEnabled);
			EditorGUILayout.IntField("原始 RectTransform", stats.mSourceRectCount);
			EditorGUILayout.IntField("优化后 RectTransform", stats.mRuntimeRectCount);
			EditorGUILayout.IntField("已合并节点", stats.mVirtualizedNodeCount);
			EditorGUILayout.IntField("合并组", stats.mVirtualGroupCount);
			EditorGUILayout.IntField("图片四边形", stats.mVirtualQuadCount);
			EditorGUILayout.IntField("未能合并的标记", stats.mRejectedMarkerCount);
		}
		if (!stats.mEnabled)
		{
			EditorGUILayout.HelpBox("当前没有可用的优化结果。运行时仍会正常使用原始 Prefab，只是不会获得静态装饰节点合并带来的创建性能收益。", MessageType.Warning);
		}
		using (new EditorGUILayout.HorizontalScope())
		{
			if (GUILayout.Button("重新生成优化 Prefab"))
			{
				EditorApplication.ExecuteMenuItem("GameObject/FastGUI/Bake Prefab Virtualization");
			}
			if (GUILayout.Button("清除优化结果"))
			{
				EditorApplication.ExecuteMenuItem("Assets/FastGUI/Clear Selected Prefab Virtualization Bake");
			}
		}
	}
}


public abstract class FastGeneratedComponentEditorBase : Editor
{
	protected abstract string getDescription();
	public override void OnInspectorGUI()
	{
		FastGUIInspectorUtility.drawHeader(target.GetType().Name, getDescription());
		EditorGUILayout.HelpBox("这是 FastGUI 自动生成的内部组件，无需配置。请不要手动修改或删除；需要改变效果时请编辑对应的 FastMask、FastRectMask2D、FastText 或 FastInputField。", MessageType.Info);
		if (target is FastUIRenderElement graphic)
		{
			FastGUIInspectorUtility.drawCanvasBinding(graphic);
			FastGUIInspectorUtility.drawGraphicRuntimeStatus(graphic);
		}
	}
}

[CustomEditor(typeof(FastClipStencilGraphic))]
public class FastClipStencilGraphicEditor : FastGeneratedComponentEditorBase
{
	protected override string getDescription() { return "FastRectMask2D 自动生成的裁剪辅助节点，无需手动操作。"; }
}

[CustomEditor(typeof(FastMaskPopGraphic))]
public class FastMaskPopGraphicEditor : FastGeneratedComponentEditorBase
{
	protected override string getDescription() { return "FastMask 自动生成的裁剪辅助节点，无需手动操作。"; }
}

[CustomEditor(typeof(FastTextAtlasRun))]
public class FastTextAtlasRunEditor : FastGeneratedComponentEditorBase
{
	protected override string getDescription() { return "FastText 在需要多个字体贴图或备用字体时自动生成的额外绘制节点。"; }
}

[CustomEditor(typeof(FastInputFieldSelectionGraphic))]
public class FastInputFieldSelectionGraphicEditor : FastGeneratedComponentEditorBase
{
	protected override string getDescription() { return "FastInputField 自动生成的选区或光标显示节点。"; }
}

[CustomEditor(typeof(FastUIVirtualRawImageGroup))]
public class FastUIVirtualRawImageGroupEditor : FastGeneratedComponentEditorBase
{
	protected override string getDescription() { return "静态装饰优化生成的图片合并节点，无需手动操作。"; }
	public override void OnInspectorGUI()
	{
		base.OnInspectorGUI();
		if (target is FastUIVirtualRawImageGroup group)
		{
			FastGUIInspectorUtility.drawReadOnlyInt("合并图片数", group.getQuadCount());
			FastGUIInspectorUtility.drawReadOnlyInt("保持顺序的元素数", group.getOrderedRenderElementCount());
			FastGUIInspectorUtility.drawReadOnlyInt("原始绘制顺序", group.getSourceOrder());
		}
	}
}
