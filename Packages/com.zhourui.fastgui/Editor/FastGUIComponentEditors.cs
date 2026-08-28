using System;
using TMPro;
using UnityEditor;
using UnityEngine;

public abstract class FastUIRenderElementEditorBase : Editor
{
	protected bool mDebug;

	protected void beginInspector()
	{
		serializedObject.Update();
		FastGUIInspectorUtility.drawScript(serializedObject);
	}

	protected void drawVisible()
	{
		FastGUIInspectorUtility.drawBool<FastUIRenderElement>(
			targets,
			"Visible",
			element => element.getVisible(),
			(element, value) => element.setVisible(value),
			"Controls FastGUI rendering only. It does not disable the GameObject or invoke OnEnable/OnDisable.");
	}

	protected void drawCommonGraphicFields()
	{
		FastGUIInspectorUtility.drawColor<FastUIRenderElement>(
			targets,
			"Color",
			element => element.getColor(),
			(element, value) => element.setColor(value));
		FastGUIInspectorUtility.drawObject<FastUIRenderElement, Material>(
			targets,
			"Material",
			element => element.getMaterial(),
			(element, value) => element.setMaterial(value));
	}

	protected void drawDebug(Action extra = null)
	{
		FastGUIInspectorUtility.drawCanvasWarning(target as Component);
		if (!FastGUIInspectorUtility.drawDebugFoldout(ref mDebug))
		{
			return;
		}
		EditorGUI.indentLevel++;
		FastGUIInspectorUtility.drawCanvasBinding(target as Component);
		if (targets.Length == 1 && target is FastUIRenderElement element)
		{
			FastGUIInspectorUtility.drawGraphicRuntimeStatus(element);
			extra?.Invoke();
			FastGUIInspectorUtility.drawAllSerializedPropertiesReadOnly(serializedObject);
		}
		else
		{
			EditorGUILayout.HelpBox("Runtime debug data is available when a single object is selected.", MessageType.Info);
		}
		EditorGUI.indentLevel--;
	}
}

[CustomEditor(typeof(FastCanvas))]
[CanEditMultipleObjects]
public class FastCanvasEditor : Editor
{
	private bool mDebug;
	private bool mShowPerformance;

	public override void OnInspectorGUI()
	{
		serializedObject.Update();
		FastGUIInspectorUtility.drawScript(serializedObject);
		drawDefaultMaterial();
		drawSortingLayer();
		FastGUIInspectorUtility.drawInt<FastCanvas>(targets, "Order in Layer", canvas => canvas.getSortingOrder(), (canvas, value) => canvas.setSortingOrder(value));
		FastGUIInspectorUtility.drawBool<FastCanvas>(
			targets,
			"Visible",
			canvas => canvas.getVisible(),
			(canvas, value) => canvas.setVisible(value),
			"Controls FastGUI rendering only. The GameObject remains active.");

		if (!FastGUIInspectorUtility.drawDebugFoldout(ref mDebug))
		{
			return;
		}

		EditorGUI.indentLevel++;
		mShowPerformance = EditorGUILayout.Foldout(mShowPerformance, "Performance Settings", true);
		if (mShowPerformance)
		{
			EditorGUI.indentLevel++;
			serializedObject.Update();
			FastGUIInspectorUtility.drawProperty(serializedObject, "mVisibilityIndexThreshold", "Visibility Index Threshold");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mPositionDeltaPackedQueueMinCount", "Position Delta Batch Threshold");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mSimpleTextCanvasBatchMinCount", "Simple Text Batch Threshold");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mBulkPositionDirtyEnvelopeEnabled", "Merge Position Dirty Range");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mBulkPositionSlotCacheEnabled", "Cache Position Slots");
			SerializedProperty originShift = FastGUIInspectorUtility.drawProperty(serializedObject, "mRenderOriginShiftEnabled", "Render Origin Shift");
			if (originShift != null && !originShift.hasMultipleDifferentValues && originShift.boolValue)
			{
				FastGUIInspectorUtility.drawProperty(serializedObject, "mRenderOriginShiftMinSavedVertexCount", "Min Saved Vertex Count");
			}
			serializedObject.ApplyModifiedProperties();
			EditorGUI.indentLevel--;
		}

		FastGUIInspectorUtility.drawAllSerializedPropertiesReadOnly(serializedObject);

		if (targets.Length == 1 && target is FastCanvas canvas)
		{
			drawCanvasStatus(canvas);
			drawCanvasActions(canvas);
		}
		else
		{
			EditorGUILayout.HelpBox("Runtime debug data is available when a single FastCanvas is selected.", MessageType.Info);
		}
		EditorGUI.indentLevel--;
	}

	private void drawDefaultMaterial()
	{
		SerializedProperty property = serializedObject.FindProperty("mDefaultMaterial");
		if (property == null)
		{
			return;
		}
		EditorGUI.showMixedValue = property.hasMultipleDifferentValues;
		EditorGUI.BeginChangeCheck();
		Material current = property.objectReferenceValue as Material;
		Material next = EditorGUILayout.ObjectField(new GUIContent("Default Material", "The default material used by FastGUI graphics that do not specify their own material."), current, typeof(Material), false) as Material;
		bool changed = EditorGUI.EndChangeCheck();
		EditorGUI.showMixedValue = false;
		if (!changed)
		{
			return;
		}
		Undo.RecordObjects(targets, "Set Default Material");
		for (int i = 0; i < targets.Length; ++i)
		{
			if (targets[i] is FastCanvas canvas)
			{
				canvas.setDefaultMaterial(next);
				EditorUtility.SetDirty(canvas);
				PrefabUtility.RecordPrefabInstancePropertyModifications(canvas);
			}
		}
		serializedObject.Update();
		SceneView.RepaintAll();
		EditorApplication.QueuePlayerLoopUpdate();
	}

	private void drawSortingLayer()
	{
		if (targets.Length <= 0 || targets[0] is not FastCanvas first)
		{
			return;
		}
		string current = first.getSortingLayer();
		bool mixed = false;
		for (int i = 1; i < targets.Length; ++i)
		{
			if (targets[i] is FastCanvas canvas && canvas.getSortingLayer() != current)
			{
				mixed = true;
				break;
			}
		}

		SortingLayer[] layers = SortingLayer.layers;
		string[] names = new string[layers.Length];
		int currentIndex = 0;
		for (int i = 0; i < layers.Length; ++i)
		{
			names[i] = layers[i].name;
			if (names[i] == current)
			{
				currentIndex = i;
			}
		}

		EditorGUI.showMixedValue = mixed;
		EditorGUI.BeginChangeCheck();
		int nextIndex = EditorGUILayout.Popup(new GUIContent("Sorting Layer", "The Sorting Layer used by this FastCanvas renderer."), currentIndex, names);
		bool changed = EditorGUI.EndChangeCheck();
		EditorGUI.showMixedValue = false;
		if (!changed || nextIndex < 0 || nextIndex >= names.Length)
		{
			return;
		}

		Undo.RecordObjects(targets, "Set Sorting Layer");
		for (int i = 0; i < targets.Length; ++i)
		{
			if (targets[i] is FastCanvas canvas)
			{
				canvas.setSortingLayer(names[nextIndex]);
				EditorUtility.SetDirty(canvas);
				PrefabUtility.RecordPrefabInstancePropertyModifications(canvas);
			}
		}
		SceneView.RepaintAll();
		EditorApplication.QueuePlayerLoopUpdate();
	}

	private static void drawCanvasStatus(FastCanvas canvas)
	{
		FastGUIInspectorUtility.drawReadOnlyInt("Render Elements", canvas.getRenderElementCount());
		FastGUIInspectorUtility.drawReadOnlyInt("Text Elements", canvas.getTextElementCount());
		FastGUIInspectorUtility.drawReadOnlyInt("Batches", canvas.getBatchCount());
		FastGUIInspectorUtility.drawReadOnlyInt("Transform Nodes", canvas.getTransformNodeCount());
		FastGUIInspectorUtility.drawReadOnlyInt("Tombstones", canvas.getTombstoneCount());
		FastGUIInspectorUtility.drawReadOnlyInt("Hidden Roots", canvas.getHiddenRootCount());
		FastGUIInspectorUtility.drawReadOnlyInt("Clip Roots", canvas.getClipRootCount());
		FastGUIInspectorUtility.drawReadOnlyInt("SOA Groups", canvas.getSOAGroupCount());
		FastGUIInspectorUtility.drawReadOnlyInt("Adjacent SOA Clusters", canvas.getSOAAdjacentMergeClusterCount());
		FastGUIInspectorUtility.drawReadOnlyText("Transform Backend", canvas.getTransformNodeBackendName());
		FastUIMeshRenderer renderer = canvas.getMeshRenderer();
		if (renderer != null)
		{
			FastGUIInspectorUtility.drawReadOnlyText("Vertex Upload", renderer.getVertexUploadBackend().ToString());
			FastGUIInspectorUtility.drawReadOnlyText("Index Upload", "MeshCPUCopy");
			FastGUIInspectorUtility.drawReadOnlyText("GPU Index Format", renderer.getGPUIndexFormat() + " / " + renderer.getGPUIndexStride() + "B");
			FastGUIInspectorUtility.drawReadOnlyInt("GPU Vertex Span", renderer.getVertexSpan());
		}
	}

	private static void drawCanvasActions(FastCanvas canvas)
	{
		EditorGUILayout.Space(3.0f);
		using (new EditorGUILayout.HorizontalScope())
		{
			if (GUILayout.Button("Refresh Bindings"))
			{
				canvas.refreshDescendantBindings();
				SceneView.RepaintAll();
			}
			if (GUILayout.Button("Flush Now"))
			{
				canvas.flushFrameNow();
				SceneView.RepaintAll();
			}
		}
		using (new EditorGUI.DisabledScope(canvas.getTombstoneCount() <= 0))
		{
			if (GUILayout.Button("Compact Tombstones"))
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
		beginInspector();
		FastGUIInspectorUtility.drawObject<FastRawImage, Texture>(targets, "Texture", image => image.getTexture(), (image, value) => image.setTexture(value));
		FastGUIInspectorUtility.drawColor<FastUIRenderElement>(targets, "Color", image => image.getColor(), (image, value) => image.setColor(value));
		FastGUIInspectorUtility.drawObject<FastUIRenderElement, Material>(targets, "Material", image => image.getMaterial(), (image, value) => image.setMaterial(value));
		FastGUIInspectorUtility.drawRect<FastRawImage>(targets, "UV Rect", image => image.getUVRect(), (image, value) => image.setUVRect(value));
		drawVisible();

		if (targets.Length == 1 && target is FastRawImage rawImage && rawImage.getTexture() == null)
		{
			EditorGUILayout.HelpBox("No Texture assigned. The element will use a white texture and can be used as a solid color block.", MessageType.Info);
		}
		drawDebug();
	}
}

[CustomEditor(typeof(FastImage))]
[CanEditMultipleObjects]
public class FastImageEditor : FastUIRenderElementEditorBase
{
	private static readonly string[] FILL_ORIGIN_HORIZONTAL = { "Left", "Right" };
	private static readonly string[] FILL_ORIGIN_VERTICAL = { "Bottom", "Top" };
	private static readonly string[] FILL_ORIGIN_RADIAL90 = { "Bottom Left", "Top Left", "Top Right", "Bottom Right" };
	private static readonly string[] FILL_ORIGIN_RADIAL180 = { "Bottom", "Left", "Top", "Right" };
	private static readonly string[] FILL_ORIGIN_RADIAL360 = { "Bottom", "Right", "Top", "Left" };

	public override void OnInspectorGUI()
	{
		beginInspector();
		FastGUIInspectorUtility.drawObject<FastImage, Sprite>(targets, "Source Image", image => image.getSprite(), (image, value) => image.setSprite(value));
		FastGUIInspectorUtility.drawColor<FastUIRenderElement>(targets, "Color", image => image.getColor(), (image, value) => image.setColor(value));
		FastGUIInspectorUtility.drawObject<FastUIRenderElement, Material>(targets, "Material", image => image.getMaterial(), (image, value) => image.setMaterial(value));
		FastGUIInspectorUtility.drawEnum<FastImage, FastUIImageType>(targets, "Image Type", image => image.getType(), (image, value) => image.setType(value));

		serializedObject.Update();
		SerializedProperty imageTypeProperty = serializedObject.FindProperty("mType");
		if (imageTypeProperty != null && !imageTypeProperty.hasMultipleDifferentValues)
		{
			drawTypeProperties((FastUIImageType)imageTypeProperty.enumValueIndex);
		}

		drawWarnings();
		drawVisible();
		drawNativeSizeButton();
		drawDebug();
	}

	private void drawTypeProperties(FastUIImageType imageType)
	{
		switch (imageType)
		{
			case FastUIImageType.Simple:
				break;
			case FastUIImageType.Sliced:
			case FastUIImageType.Tiled:
				FastGUIInspectorUtility.drawBool<FastImage>(targets, "Fill Center", image => image.getFillCenter(), (image, value) => image.setFillCenter(value));
				FastGUIInspectorUtility.drawFloat<FastImage>(targets, "Pixels Per Unit Multiplier", image => image.getPixelsPerUnitMultiplier(), (image, value) => image.setPixelsPerUnitMultiplier(value));
				break;
			case FastUIImageType.Filled:
				FastGUIInspectorUtility.drawEnum<FastImage, FastUIImageFillMethod>(targets, "Fill Method", image => image.getFillMethod(), (image, value) => image.setFillMethod(value));
				drawFillOrigin();
				FastGUIInspectorUtility.drawFloat<FastImage>(targets, "Fill Amount", image => image.getFillAmount(), (image, value) => image.setFillAmount(value));
				FastGUIInspectorUtility.drawBool<FastImage>(targets, "Clockwise", image => image.getFillClockwise(), (image, value) => image.setFillClockwise(value));
				break;
		}
	}

	private void drawFillOrigin()
	{
		serializedObject.Update();
		SerializedProperty fillMethodProperty = serializedObject.FindProperty("mFillMethod");
		if (fillMethodProperty == null || fillMethodProperty.hasMultipleDifferentValues || target is not FastImage image)
		{
			return;
		}
		string[] names = getFillOriginNames(image.getFillMethod());
		FastGUIInspectorUtility.drawPopup<FastImage>(targets, "Fill Origin", item => item.getFillOrigin(), (item, value) => item.setFillOrigin(value), names);
	}

	private void drawNativeSizeButton()
	{
		bool disabled = true;
		for (int i = 0; i < targets.Length; ++i)
		{
			if (targets[i] is FastImage image && image.getSprite() != null)
			{
				disabled = false;
				break;
			}
		}
		using (new EditorGUI.DisabledScope(disabled))
		{
			using (new EditorGUILayout.HorizontalScope())
			{
				GUILayout.FlexibleSpace();
				if (GUILayout.Button(new GUIContent("Set Native Size", "Sets the RectTransform size to the native size of the Source Image."), GUILayout.Width(120.0f)))
				{
					for (int i = 0; i < targets.Length; ++i)
					{
						if (targets[i] is FastImage image && image.getSprite() != null)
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

	private void drawWarnings()
	{
		if (targets.Length == 1 && target is FastImage image)
		{
			Sprite sprite = image.getSprite();
			if (image.getType() == FastUIImageType.Sliced && sprite != null && !hasSpriteBorder(sprite))
			{
				EditorGUILayout.HelpBox("This image doesn't have a border.", MessageType.Warning);
			}
			return;
		}

		for (int i = 0; i < targets.Length; ++i)
		{
			if (targets[i] is FastImage selectedImage &&
				selectedImage.getType() == FastUIImageType.Sliced &&
				selectedImage.getSprite() != null &&
				!hasSpriteBorder(selectedImage.getSprite()))
			{
				EditorGUILayout.HelpBox("One or more selected images don't have a border.", MessageType.Warning);
				return;
			}
		}
	}

	private static bool hasSpriteBorder(Sprite sprite)
	{
		if (sprite == null)
		{
			return false;
		}
		Vector4 border = sprite.border;
		return border.sqrMagnitude > 0.000001f;
	}

	private static string[] getFillOriginNames(FastUIImageFillMethod method)
	{
		switch (method)
		{
			case FastUIImageFillMethod.Horizontal: return FILL_ORIGIN_HORIZONTAL;
			case FastUIImageFillMethod.Vertical: return FILL_ORIGIN_VERTICAL;
			case FastUIImageFillMethod.Radial90: return FILL_ORIGIN_RADIAL90;
			case FastUIImageFillMethod.Radial180: return FILL_ORIGIN_RADIAL180;
			default: return FILL_ORIGIN_RADIAL360;
		}
	}
}

[CustomEditor(typeof(FastText))]
[CanEditMultipleObjects]
public class FastTextEditor : FastUIRenderElementEditorBase
{
	public override void OnInspectorGUI()
	{
		beginInspector();
		FastGUIInspectorUtility.drawTextArea<FastText>(targets, "Text", text => text.getText(), (text, value) => text.setText(value));
		FastGUIInspectorUtility.drawObject<FastText, TMP_FontAsset>(targets, "Font Asset", text => text.getFont(), (text, value) => text.setFont(value));
		FastGUIInspectorUtility.drawFloat<FastText>(targets, "Font Size", text => text.getFontSize(), (text, value) => text.setFontSize(value));
		FastGUIInspectorUtility.drawColor<FastUIRenderElement>(targets, "Color", text => text.getColor(), (text, value) => text.setColor(value));
		FastGUIInspectorUtility.drawObject<FastUIRenderElement, Material>(targets, "Material", text => text.getMaterial(), (text, value) => text.setMaterial(value));
		FastGUIInspectorUtility.drawFloat<FastText>(targets, "Character Spacing", text => text.getCharacterSpacing(), (text, value) => text.setCharacterSpacing(value));
		FastGUIInspectorUtility.drawFloat<FastText>(targets, "Line Spacing", text => text.getLineSpacing(), (text, value) => text.setLineSpacing(value));
		FastGUIInspectorUtility.drawBool<FastText>(targets, "Wrapping", text => text.getWordWrap(), (text, value) => text.setWordWrap(value));
		FastGUIInspectorUtility.drawBool<FastText>(targets, "Rich Text", text => text.getRichText(), (text, value) => text.setRichText(value));
		FastGUIInspectorUtility.drawEnum<FastText, FastUITextHorizontalAlignment>(targets, "Horizontal Alignment", text => text.getHorizontalAlignment(), (text, value) => text.setHorizontalAlignment(value));
		FastGUIInspectorUtility.drawEnum<FastText, FastUITextVerticalAlignment>(targets, "Vertical Alignment", text => text.getVerticalAlignment(), (text, value) => text.setVerticalAlignment(value));
		drawVisible();

		if (targets.Length == 1 && target is FastText singleText && singleText.getFont() == null)
		{
			EditorGUILayout.HelpBox("A Font Asset is required to render text.", MessageType.Error);
		}

		drawDebug(drawTextDebug);
	}

	private void drawTextDebug()
	{
		if (target is not FastText text)
		{
			return;
		}
		drawMissingCharacter(text);
		FastGUIInspectorUtility.drawReadOnlyInt("Line Count", text.getLineCount());
		FastGUIInspectorUtility.drawReadOnlyInt("Visible Characters", text.getVisibleGlyphCount());
		FastGUIInspectorUtility.drawReadOnlyInt("Missing Characters", text.getMissingGlyphCount());
		FastGUIInspectorUtility.drawReadOnlyInt("Fallback Characters", text.getFallbackGlyphCount());
		FastGUIInspectorUtility.drawReadOnlyInt("Atlas Runs", text.getRenderRunCount());
		FastGUIInspectorUtility.drawReadOnlyVector2("Preferred Size", new Vector2(text.getPreferredWidth(), text.getPreferredHeight()));
		if (text.getMissingGlyphCount() > 0)
		{
			EditorGUILayout.HelpBox("Some characters are missing from the primary font and its fallback fonts.", MessageType.Warning);
		}
	}

	private void drawMissingCharacter(FastText text)
	{
		serializedObject.Update();
		SerializedProperty property = serializedObject.FindProperty("mMissingCharacter");
		if (property == null)
		{
			return;
		}
		EditorGUI.showMixedValue = property.hasMultipleDifferentValues;
		EditorGUI.BeginChangeCheck();
		long current = property.longValue;
		long next = EditorGUILayout.LongField(new GUIContent("Missing Character", "Unicode code point used when a requested character cannot be resolved by the configured font and fallback fonts."), current);
		bool changed = EditorGUI.EndChangeCheck();
		EditorGUI.showMixedValue = false;
		if (changed)
		{
			uint unicode = (uint)Mathf.Clamp((float)next, 0.0f, 0x10FFFF);
			Undo.RecordObjects(targets, "Set Missing Character");
			for (int i = 0; i < targets.Length; ++i)
			{
				if (targets[i] is FastText changedText)
				{
					changedText.setMissingCharacter(unicode);
					EditorUtility.SetDirty(changedText);
					PrefabUtility.RecordPrefabInstancePropertyModifications(changedText);
				}
			}
			serializedObject.Update();
		}
		EditorGUILayout.LabelField("Unicode", "U+" + ((uint)Mathf.Clamp((float)next, 0.0f, 0x10FFFF)).ToString("X4"), EditorStyles.miniLabel);
	}
}

[CustomEditor(typeof(FastMask))]
[CanEditMultipleObjects]
public class FastMaskEditor : Editor
{
	private bool mDebug;

	public override void OnInspectorGUI()
	{
		serializedObject.Update();
		FastGUIInspectorUtility.drawScript(serializedObject);
		FastGUIInspectorUtility.drawBool<FastMask>(targets, "Show Mask Graphic", mask => mask.getShowMaskGraphic(), (mask, value) => mask.setShowMaskGraphic(value));

		if (targets.Length == 1 && target is FastMask mask)
		{
			FastUIRenderElement graphic = mask.GetComponent<FastUIRenderElement>();
			if (graphic == null)
			{
				EditorGUILayout.HelpBox("FastMask must be on the same GameObject as a FastImage, FastRawImage, FastText, or another FastUIRenderElement.", MessageType.Error);
			}
			if (mask.getDepth() >= FastMaskUtility.MAX_MASK_DEPTH)
			{
				EditorGUILayout.HelpBox("Mask nesting has reached the maximum supported depth: " + FastMaskUtility.MAX_MASK_DEPTH + ".", MessageType.Error);
			}
		}

		if (FastGUIInspectorUtility.drawDebugFoldout(ref mDebug))
		{
			EditorGUI.indentLevel++;
			FastGUIInspectorUtility.drawCanvasBinding(target as Component);
			FastGUIInspectorUtility.drawAllSerializedPropertiesReadOnly(serializedObject);
			if (targets.Length == 1 && target is FastMask debugMask)
			{
				FastGUIInspectorUtility.drawReadOnlyInt("Mask Depth", debugMask.getDepth());
			}
			EditorGUI.indentLevel--;
		}
	}
}

[CustomEditor(typeof(FastRectMask2D))]
[CanEditMultipleObjects]
public class FastRectMask2DEditor : Editor
{
	private bool mDebug;

	public override void OnInspectorGUI()
	{
		serializedObject.Update();
		FastGUIInspectorUtility.drawScript(serializedObject);
		FastGUIInspectorUtility.drawVector4<FastRectMask2D>(
			targets,
			"Padding",
			mask => mask.getPadding(),
			(mask, value) => mask.setPadding(value),
			"Left / Bottom / Right / Top");

		if (targets.Length == 1 && target is FastRectMask2D mask && mask.getDepth() >= FastMaskUtility.MAX_MASK_DEPTH)
		{
			EditorGUILayout.HelpBox("Mask nesting has reached the maximum supported depth: " + FastMaskUtility.MAX_MASK_DEPTH + ".", MessageType.Error);
		}

		if (FastGUIInspectorUtility.drawDebugFoldout(ref mDebug))
		{
			EditorGUI.indentLevel++;
			FastGUIInspectorUtility.drawCanvasBinding(target as Component);
			FastGUIInspectorUtility.drawAllSerializedPropertiesReadOnly(serializedObject);
			if (targets.Length == 1 && target is FastRectMask2D debugMask)
			{
				FastGUIInspectorUtility.drawReadOnlyInt("Mask Depth", debugMask.getDepth());
				FastGUIInspectorUtility.drawReadOnlyRect("Clip Rect", debugMask.getClipRect());
			}
			EditorGUI.indentLevel--;
		}
	}
}

[CustomEditor(typeof(FastUIVisibility))]
[CanEditMultipleObjects]
public class FastUIVisibilityEditor : Editor
{
	private bool mDebug;

	public override void OnInspectorGUI()
	{
		serializedObject.Update();
		FastGUIInspectorUtility.drawScript(serializedObject);
		FastGUIInspectorUtility.drawBool<FastUIVisibility>(
			targets,
			"Visible",
			visibility => visibility.getVisible(),
			(visibility, value) => visibility.setVisible(value),
			"Controls FastGUI rendering for this subtree without changing GameObject active state.");

		if (FastGUIInspectorUtility.drawDebugFoldout(ref mDebug))
		{
			EditorGUI.indentLevel++;
			FastGUIInspectorUtility.drawCanvasBinding(target as Component);
			FastGUIInspectorUtility.drawAllSerializedPropertiesReadOnly(serializedObject);
			EditorGUI.indentLevel--;
		}
	}
}

[CustomEditor(typeof(FastSOARenderGroup))]
[CanEditMultipleObjects]
public class FastSOARenderGroupEditor : Editor
{
	private bool mDebug;

	public override void OnInspectorGUI()
	{
		serializedObject.Update();
		FastGUIInspectorUtility.drawScript(serializedObject);
		FastGUIInspectorUtility.drawEnum<FastSOARenderGroup, FastSOAStructureMode>(
			targets,
			"Structure Mode",
			group => group.getStructureMode(),
			(group, value) => group.setStructureMode(value));
		FastGUIInspectorUtility.drawBool<FastSOARenderGroup>(
			targets,
			"Allow Adjacent Group Merge",
			group => group.getAllowAdjacentGroupMerge(),
			(group, value) => group.setAllowAdjacentGroupMerge(value));

		if (!FastGUIInspectorUtility.drawDebugFoldout(ref mDebug))
		{
			return;
		}
		EditorGUI.indentLevel++;
		FastGUIInspectorUtility.drawCanvasBinding(target as Component);
		FastGUIInspectorUtility.drawAllSerializedPropertiesReadOnly(serializedObject);
		if (targets.Length == 1 && target is FastSOARenderGroup group)
		{
			FastGUIInspectorUtility.drawReadOnlyInt("Direct Children", group.transform.childCount);
			FastGUIInspectorUtility.drawReadOnlyBool("Last Build Valid", group.getLastBuildValid());
			if (!group.getLastBuildValid() && !string.IsNullOrEmpty(group.getLastBuildError()))
			{
				EditorGUILayout.HelpBox(group.getLastBuildError(), MessageType.Warning);
			}
			if (GUILayout.Button("Scan Scene for SOA Candidates"))
			{
				FastSOAEditorAdvisor.scanFromMenu();
			}
		}
		EditorGUI.indentLevel--;
	}
}

[CustomEditor(typeof(FastInputField))]
[CanEditMultipleObjects]
public class FastInputFieldEditor : Editor
{
	private bool mShowText = true;
	private bool mShowSettings = true;
	private bool mShowValidation = true;
	private bool mShowEvents = true;
	private bool mDebug;

	public override void OnInspectorGUI()
	{
		serializedObject.Update();
		FastGUIInspectorUtility.drawScript(serializedObject);

		EditorGUI.BeginChangeCheck();
		mShowText = EditorGUILayout.Foldout(mShowText, "Text", true);
		if (mShowText)
		{
			EditorGUI.indentLevel++;
			FastGUIInspectorUtility.drawProperty(serializedObject, "mFont", "Font Asset");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mText", "Text");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mPlaceholder", "Placeholder");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mFontSize", "Font Size");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mTextColor", "Text Color");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mPlaceholderColor", "Placeholder Color");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mTextPadding", "Text Padding");
			EditorGUI.indentLevel--;
		}

		mShowSettings = EditorGUILayout.Foldout(mShowSettings, "Settings", true);
		if (mShowSettings)
		{
			EditorGUI.indentLevel++;
			FastGUIInspectorUtility.drawProperty(serializedObject, "mInteractable", "Interactable");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mReadOnly", "Read Only");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mOnFocusSelectAll", "On Focus - Select All");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mLineType", "Line Type");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mCharacterLimit", "Character Limit");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mLineLimit", "Line Limit");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mCaretBlinkRate", "Caret Blink Rate");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mCaretWidth", "Caret Width");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mCaretColor", "Caret Color");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mSelectionColor", "Selection Color");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mRestoreOriginalTextOnEscape", "Restore On Escape");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mEnableTouchScreenKeyboard", "Touch Screen Keyboard");
			EditorGUI.indentLevel--;
		}

		mShowValidation = EditorGUILayout.Foldout(mShowValidation, "Content Type", true);
		if (mShowValidation)
		{
			EditorGUI.indentLevel++;
			FastGUIInspectorUtility.drawProperty(serializedObject, "mContentType", "Content Type");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mInputType", "Input Type");
			SerializedProperty validation = FastGUIInspectorUtility.drawProperty(serializedObject, "mCharacterValidation", "Character Validation");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mKeyboardType", "Keyboard Type");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mAsteriskChar", "Asterisk Char");
			if (validation != null && !validation.hasMultipleDifferentValues)
			{
				FastInputFieldCharacterValidation validationType = (FastInputFieldCharacterValidation)validation.enumValueIndex;
				if (validationType == FastInputFieldCharacterValidation.Regex)
				{
					FastGUIInspectorUtility.drawProperty(serializedObject, "mRegexValue", "Regex");
				}
				else if (validationType == FastInputFieldCharacterValidation.CustomValidator)
				{
					FastGUIInspectorUtility.drawProperty(serializedObject, "mInputValidator", "Input Validator");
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

		mShowEvents = EditorGUILayout.Foldout(mShowEvents, "Events", true);
		if (mShowEvents)
		{
			serializedObject.Update();
			EditorGUI.indentLevel++;
			FastGUIInspectorUtility.drawProperty(serializedObject, "mOnValueChanged", "On Value Changed (String)");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mOnSubmit", "On Submit (String)");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mOnEndEdit", "On End Edit (String)");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mOnSelect", "On Select");
			FastGUIInspectorUtility.drawProperty(serializedObject, "mOnDeselect", "On Deselect");
			EditorGUI.indentLevel--;
			serializedObject.ApplyModifiedProperties();
		}

		if (FastGUIInspectorUtility.drawDebugFoldout(ref mDebug))
		{
			EditorGUI.indentLevel++;
			FastGUIInspectorUtility.drawCanvasBinding(target as Component);
			serializedObject.Update();
			using (new EditorGUI.DisabledScope(true))
			{
				FastGUIInspectorUtility.drawProperty(serializedObject, "mEventCamera", "Event Camera");
				FastGUIInspectorUtility.drawProperty(serializedObject, "mViewportClip", "Text Viewport");
				FastGUIInspectorUtility.drawProperty(serializedObject, "mTextComponent", "Text Component");
				FastGUIInspectorUtility.drawProperty(serializedObject, "mPlaceholderComponent", "Placeholder Component");
				FastGUIInspectorUtility.drawProperty(serializedObject, "mSelectionGraphic", "Selection Graphic");
				FastGUIInspectorUtility.drawProperty(serializedObject, "mCaretGraphic", "Caret Graphic");
			}
			FastGUIInspectorUtility.drawAllSerializedPropertiesReadOnly(serializedObject);
			if (targets.Length == 1 && target is FastInputField input && !hasCompleteHierarchy())
			{
				EditorGUILayout.HelpBox("The generated visual hierarchy is incomplete.", MessageType.Warning);
			}
			if (targets.Length == 1 && target is FastInputField singleInput && GUILayout.Button("Build / Repair Visual Hierarchy"))
			{
				Undo.RegisterFullObjectHierarchyUndo(singleInput.gameObject, "Build FastInputField Hierarchy");
				singleInput.getTextComponent();
				singleInput.getPlaceholderComponent();
				singleInput.getViewportClip();
				singleInput.getSelectionGraphic();
				singleInput.getCaretGraphic();
				EditorUtility.SetDirty(singleInput);
				serializedObject.Update();
			}
			EditorGUI.indentLevel--;
		}
	}

	private bool hasCompleteHierarchy()
	{
		SerializedProperty viewport = serializedObject.FindProperty("mViewportClip");
		SerializedProperty text = serializedObject.FindProperty("mTextComponent");
		SerializedProperty placeholder = serializedObject.FindProperty("mPlaceholderComponent");
		SerializedProperty selection = serializedObject.FindProperty("mSelectionGraphic");
		SerializedProperty caret = serializedObject.FindProperty("mCaretGraphic");
		return viewport != null && viewport.objectReferenceValue != null &&
			text != null && text.objectReferenceValue != null &&
			placeholder != null && placeholder.objectReferenceValue != null &&
			selection != null && selection.objectReferenceValue != null &&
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

public abstract class FastGeneratedComponentEditorBase : Editor
{
	private bool mDebug;

	public override void OnInspectorGUI()
	{
		serializedObject.Update();
		FastGUIInspectorUtility.drawScript(serializedObject);
		EditorGUILayout.HelpBox("This component is generated and managed by FastGUI. Configure the owning FastMask, FastRectMask2D, FastText, or FastInputField instead.", MessageType.Info);
		if (FastGUIInspectorUtility.drawDebugFoldout(ref mDebug) && target is FastUIRenderElement graphic)
		{
			EditorGUI.indentLevel++;
			FastGUIInspectorUtility.drawCanvasBinding(graphic);
			FastGUIInspectorUtility.drawGraphicRuntimeStatus(graphic);
			FastGUIInspectorUtility.drawAllSerializedPropertiesReadOnly(serializedObject);
			EditorGUI.indentLevel--;
		}
	}
}

[CustomEditor(typeof(FastClipStencilGraphic))]
public class FastClipStencilGraphicEditor : FastGeneratedComponentEditorBase
{
}

[CustomEditor(typeof(FastMaskPopGraphic))]
public class FastMaskPopGraphicEditor : FastGeneratedComponentEditorBase
{
}

[CustomEditor(typeof(FastTextAtlasRun))]
public class FastTextAtlasRunEditor : FastGeneratedComponentEditorBase
{
}

[CustomEditor(typeof(FastInputFieldSelectionGraphic))]
public class FastInputFieldSelectionGraphicEditor : FastGeneratedComponentEditorBase
{
}
