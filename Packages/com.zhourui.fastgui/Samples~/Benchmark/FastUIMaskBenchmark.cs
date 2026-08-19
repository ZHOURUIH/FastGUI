using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

public static class FastUIMaskBenchmark
{
	public static string run(FastCanvas canvas)
	{
		StringBuilder builder = new();
		builder.AppendLine("================ V55.8 FastMask UGUI Default Shader Validation ==========================================================");
		if (canvas == null)
		{
			builder.AppendLine("[V55.8 FastMask Assert] Canvas:False");
			return builder.ToString();
		}
		GameObject outerObject = createNode("V55MaskOuter", canvas.transform, new Vector2(160.0f, 160.0f));
		FastRawImage outer = outerObject.AddComponent<FastRawImage>();
		FastMask outerMask = outerObject.AddComponent<FastMask>();
		GameObject childObject = createNode("V55MaskChild", outerObject.transform, new Vector2(120.0f, 120.0f));
		FastRawImage child = childObject.AddComponent<FastRawImage>();
		GameObject child2Object = createNode("V55MaskChild2", outerObject.transform, new Vector2(110.0f, 110.0f));
		FastRawImage child2 = child2Object.AddComponent<FastRawImage>();
		GameObject innerObject = createNode("V55MaskInner", outerObject.transform, new Vector2(100.0f, 100.0f));
		FastRawImage inner = innerObject.AddComponent<FastRawImage>();
		FastMask innerMask = innerObject.AddComponent<FastMask>();
		GameObject innerChildObject = createNode("V55MaskInnerChild", innerObject.transform, new Vector2(80.0f, 80.0f));
		FastRawImage innerChild = innerChildObject.AddComponent<FastRawImage>();
		outerMask.refreshMaskStates();
		innerMask.refreshMaskStates();
		FastMaskUtility.refreshSubtree(outerObject.transform);
		FastUIMaskState outerState = outer.getMaskState();
		FastUIMaskState childState = child.getMaskState();
		FastUIMaskState innerState = inner.getMaskState();
		FastUIMaskState innerChildState = innerChild.getMaskState();
		FastMaskPopGraphic outerPop = outerMask.getPopGraphic();
		FastMaskPopGraphic innerPop = innerMask.getPopGraphic();
		FastUIMaskState outerPopState = outerPop != null ? outerPop.getMaskState() : default;
		FastUIMaskState innerPopState = innerPop != null ? innerPop.getMaskState() : default;
		bool outerWriter = outerState.mMode == FastUIMaskMaterialMode.Writer && outerState.mStencilRef == 1 &&
			outerState.mReadMask == 0 && outerState.mWriteMask == 1 && outerState.mCompareFunction == CompareFunction.Always;
		bool outerReader = childState.mMode == FastUIMaskMaterialMode.Reader && childState.mStencilRef == 1 && childState.mReadMask == 1;
		bool innerWriter = innerState.mMode == FastUIMaskMaterialMode.Writer && innerState.mStencilRef == 3 &&
			innerState.mReadMask == 1 && innerState.mWriteMask == 2 && innerState.mCompareFunction == CompareFunction.Equal;
		bool innerReader = innerChildState.mMode == FastUIMaskMaterialMode.Reader && innerChildState.mStencilRef == 3 &&
			innerChildState.mReadMask == 3;
		bool outerPopValid = outerPopState.mMode == FastUIMaskMaterialMode.Pop && outerPopState.mStencilRef == 1 &&
			outerPopState.mWriteMask == 1 && outerPopState.mStencilOp == StencilOp.Zero;
		bool innerPopValid = innerPopState.mMode == FastUIMaskMaterialMode.Pop && innerPopState.mStencilRef == 3 &&
			innerPopState.mReadMask == 3 && innerPopState.mWriteMask == 2 && innerPopState.mStencilOp == StencilOp.Zero;
		bool popLast = outerPop != null && outerPop.transform.GetSiblingIndex() == outerObject.transform.childCount - 1 &&
			innerPop != null && innerPop.transform.GetSiblingIndex() == innerObject.transform.childCount - 1;
		Material defaultMaterial = canvas.getDefaultMaterial();
		Material outerMaterial = outer.getRenderMaterial(defaultMaterial);
		Material childMaterial = child.getRenderMaterial(defaultMaterial);
		Material child2Material = child2.getRenderMaterial(defaultMaterial);
		Material innerMaterial = inner.getRenderMaterial(defaultMaterial);
		Material innerChildMaterial = innerChild.getRenderMaterial(defaultMaterial);
		Material outerPopMaterial = outerPop != null ? outerPop.getRenderMaterial(defaultMaterial) : null;
		Material innerPopMaterial = innerPop != null ? innerPop.getRenderMaterial(defaultMaterial) : null;
		Material uguiDefaultMaterial = Canvas.GetDefaultCanvasMaterial();
		bool defaultMaskShader = outerMaterial != null && outerMaterial.shader != null && uguiDefaultMaterial != null &&
			uguiDefaultMaterial.shader != null && outerMaterial.shader == uguiDefaultMaterial.shader;
		appendMaterialDiagnostic(builder, "OuterWriter", defaultMaterial, outerMaterial, outerState);
		appendMaterialDiagnostic(builder, "OuterReader", defaultMaterial, childMaterial, childState);
		appendMaterialDiagnostic(builder, "InnerWriter", defaultMaterial, innerMaterial, innerState);
		appendMaterialDiagnostic(builder, "InnerReader", defaultMaterial, innerChildMaterial, innerChildState);
		appendMaterialDiagnostic(builder, "OuterPop", defaultMaterial, outerPopMaterial, outerPopState);
		appendMaterialDiagnostic(builder, "InnerPop", defaultMaterial, innerPopMaterial, innerPopState);
		bool writerMaterial = checkMaterialState(outerMaterial, outerState);
		bool readerMaterial = checkMaterialState(childMaterial, childState) && checkMaterialState(innerChildMaterial, innerChildState);
		bool nestedMaterial = checkMaterialState(innerMaterial, innerState);
		bool popMaterial = checkMaterialState(outerPopMaterial, outerPopState) && checkMaterialState(innerPopMaterial, innerPopState);
		outerMask.setShowMaskGraphic(false);
		FastUIMaskState hiddenWriterState = outer.getMaskState();
		Material hiddenWriterMaterial = outer.getRenderMaterial(defaultMaterial);
		appendMaterialDiagnostic(builder, "HiddenWriter", defaultMaterial, hiddenWriterMaterial, hiddenWriterState);
		bool hiddenGraphic = hiddenWriterState.mColorMask == 0 && checkMaterialState(hiddenWriterMaterial, hiddenWriterState);
		outerMask.setShowMaskGraphic(true);
		int cacheCount = FastUIMaskMaterialCache.getCachedMaterialCount();
		bool sharedReaderMaterial = childMaterial != null && childMaterial == child2Material;
		bool nestedDepth = outerMask.getDepth() == 0 && innerMask.getDepth() == 1;
		builder.AppendLine("[V55.8 FastMask Setup] Model:StencilBits+Pop | MaxDepth:" + FastMaskUtility.MAX_MASK_DEPTH +
			" | DefaultShader:" + (outerMaterial != null && outerMaterial.shader != null ? outerMaterial.shader.name : "null") +
			" | UGUIDefaultShader:" + (uguiDefaultMaterial != null && uguiDefaultMaterial.shader != null ? uguiDefaultMaterial.shader.name : "null") +
			" | CachedMaterials:" + cacheCount);
		builder.AppendLine("[V55.8 FastMask State] Outer:" + outerState.mStencilRef + "/" + outerState.mReadMask + "/" + outerState.mWriteMask +
			" | Child:" + childState.mStencilRef + "/" + childState.mReadMask +
			" | Inner:" + innerState.mStencilRef + "/" + innerState.mReadMask + "/" + innerState.mWriteMask +
			" | InnerChild:" + innerChildState.mStencilRef + "/" + innerChildState.mReadMask);
		builder.AppendLine("[V55.8 FastMask Assert] OuterWriter:" + outerWriter +
			" | OuterReader:" + outerReader +
			" | InnerWriter:" + innerWriter +
			" | InnerReader:" + innerReader +
			" | OuterPop:" + outerPopValid +
			" | InnerPop:" + innerPopValid +
			" | PopLast:" + popLast +
			" | DefaultMaskShader:" + defaultMaskShader +
			" | WriterMaterial:" + writerMaterial +
			" | ReaderMaterial:" + readerMaterial +
			" | NestedMaterial:" + nestedMaterial +
			" | PopMaterial:" + popMaterial +
			" | HiddenGraphic:" + hiddenGraphic +
			" | NestedDepth:" + nestedDepth +
			" | Cache:" + (cacheCount > 0) +
			" | ReaderMaterialShared:" + sharedReaderMaterial);
		outerObject.SetActive(false);
		destroyObject(outerObject);
		builder.AppendLine("===========================================================================================================");
		return builder.ToString();
	}
	private static void appendMaterialDiagnostic(StringBuilder builder, string label, Material source, Material material, FastUIMaskState state)
	{
		string shaderName = material != null && material.shader != null ? material.shader.name : "null";
		int sourceID = source != null ? source.GetInstanceID() : 0;
		int materialID = material != null ? material.GetInstanceID() : 0;
		builder.AppendLine("[V55.8 Mask Material] " + label +
			" | SourceID:" + sourceID + " | RuntimeID:" + materialID + " | SameSource:" + (source == material) + " | Shader:" + shaderName +
			" | Has:" + getHas(material, "_Stencil") + "/" + getHas(material, "_StencilComp") + "/" + getHas(material, "_StencilOp") + "/" +
			getHas(material, "_StencilWriteMask") + "/" + getHas(material, "_StencilReadMask") + "/" + getHas(material, "_ColorMask") +
			" | Expected:" + state.mStencilRef + "/" + (int)state.mCompareFunction + "/" + (int)state.mStencilOp + "/" + state.mWriteMask + "/" +
			state.mReadMask + "/" + state.mColorMask +
			" | Actual:" + getValue(material, "_Stencil") + "/" + getValue(material, "_StencilComp") + "/" + getValue(material, "_StencilOp") + "/" +
			getValue(material, "_StencilWriteMask") + "/" + getValue(material, "_StencilReadMask") + "/" + getValue(material, "_ColorMask"));
	}
	private static int getHas(Material material, string property)
	{
		return material != null && material.HasProperty(property) ? 1 : 0;
	}
	private static string getValue(Material material, string property)
	{
		return material != null && material.HasProperty(property) ? material.GetFloat(property).ToString("F3") : "NA";
	}
	private static bool checkMaterialState(Material material, FastUIMaskState state)
	{
		if (material == null)
		{
			return false;
		}
		return getInt(material, "_Stencil") == state.mStencilRef &&
			getInt(material, "_StencilComp") == (int)state.mCompareFunction &&
			getInt(material, "_StencilOp") == (int)state.mStencilOp &&
			getInt(material, "_StencilWriteMask") == state.mWriteMask &&
			getInt(material, "_StencilReadMask") == state.mReadMask &&
			getInt(material, "_ColorMask") == state.mColorMask;
	}
	private static int getInt(Material material, string property)
	{
		return material.HasProperty(property) ? Mathf.RoundToInt(material.GetFloat(property)) : -1;
	}
	private static GameObject createNode(string name, Transform parent, Vector2 size)
	{
		GameObject gameObject = new(name, typeof(RectTransform));
		RectTransform rect = (RectTransform)gameObject.transform;
		rect.SetParent(parent, false);
		rect.anchorMin = new Vector2(0.5f, 0.5f);
		rect.anchorMax = new Vector2(0.5f, 0.5f);
		rect.pivot = new Vector2(0.5f, 0.5f);
		rect.sizeDelta = size;
		rect.anchoredPosition = Vector2.zero;
		return gameObject;
	}
	private static void destroyObject(Object target)
	{
		if (target == null)
		{
			return;
		}
		if (Application.isPlaying)
		{
			Object.Destroy(target);
		}
		else
		{
			Object.DestroyImmediate(target);
		}
	}
}
