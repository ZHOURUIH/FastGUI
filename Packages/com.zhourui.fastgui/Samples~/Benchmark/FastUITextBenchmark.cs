using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

public static class FastUITextBenchmark
{
	public static string run(TMP_FontAsset font)
	{
		StringBuilder report = new();
		report.AppendLine("================ FastText Simple-Layout FastPath Validation ==============================================");
		string fontSource = "FastUITest.mTextBenchmarkFont";
		if (font == null)
		{
			font = TMP_Settings.GetFontAsset();
			fontSource = "TMP_Settings.GetFontAsset";
		}
		if (font == null)
		{
			report.AppendLine("[FastText Assert] Setup:False | Reason:未指定mTextBenchmarkFont且Player中不存在TMP Settings默认字体");
			return report.ToString();
		}
		report.AppendLine("[FastText Setup] Font:" + font.name + " | Source:" + fontSource + " | Material:" +
			(font.material != null ? font.material.name : "Null") + " | Atlas:" + (font.atlasTexture != null ? font.atlasTexture.name : "Null"));
		GameObject gameObject = null;
		string step = "CreateFastText";
		try
		{
			gameObject = new GameObject("FastTextBenchmark", typeof(RectTransform));
			FastText text = gameObject.AddComponent<FastText>();
			step = "SetFont";
			text.setFont(font);
			text.setSize(new Vector2(800.0f, 200.0f));
			text.setFontSize(36.0f);
			text.setWordWrap(false);
			FastUIGeometryBuilder builder = new();
			step = "GlyphCount";
			text.setText("12345");
			text.buildGeometry(builder, Matrix4x4.identity);
			int vertex5 = builder.getVertexCount();
			text.setText("123456");
			text.buildGeometry(builder, Matrix4x4.identity);
			int vertex6 = builder.getVertexCount();
			bool glyphCountPass = vertex5 == 20 && vertex6 == 24 && text.getVisibleGlyphCount() == 6;
			step = "MaterialAtlas";
			Material fontMaterial = font.material;
			Material textMaterial = text.getMaterial();
			Texture expectedTexture = fontMaterial != null && fontMaterial.mainTexture != null ? fontMaterial.mainTexture : font.atlasTexture;
			bool materialPass = textMaterial == fontMaterial;
			bool atlasPass = text.getRenderTexture() == expectedTexture;
			step = "TMPVertex";
			bool tmpVertexPass = validateTMPVertexData(builder);
			step = "DynamicLayout";
			bool layoutPass = validateVertexLayouts();
			step = "Preferred";
			float preferredWidth = text.getPreferredWidth();
			float preferredHeight = text.getPreferredHeight();
			bool preferredPass = preferredWidth > 0.0f && preferredHeight > 0.0f;
			step = "Wrap";
			text.setSize(new Vector2(Mathf.Max(preferredWidth * 0.45f, 1.0f), 200.0f));
			text.setWordWrap(true);
			text.setText("1234567890");
			text.buildGeometry(builder, Matrix4x4.identity);
			bool wrapPass = text.getLineCount() > 1;
			step = "Alignment";
			text.setSize(new Vector2(800.0f, 200.0f));
			text.setWordWrap(false);
			text.setText("123");
			text.setHorizontalAlignment(FastUITextHorizontalAlignment.Left);
			text.buildGeometry(builder, Matrix4x4.identity);
			float leftX = builder.getVertexCount() > 0 ? builder.getPositions()[0].x : 0.0f;
			text.setHorizontalAlignment(FastUITextHorizontalAlignment.Right);
			text.buildGeometry(builder, Matrix4x4.identity);
			float rightX = builder.getVertexCount() > 0 ? builder.getPositions()[0].x : 0.0f;
			bool alignmentPass = rightX > leftX;
			step = "RichColor";
			text.setHorizontalAlignment(FastUITextHorizontalAlignment.Left);
			text.setText("1<color=#FF0000>2</color>3");
			text.buildGeometry(builder, Matrix4x4.identity);
			Color32[] richColors = builder.getColors();
			bool richColorPass = builder.getVertexCount() == 12 && builder.hasVertexColors() && text.getRichColorTagCount() == 1 &&
				richColors[0].r == 255 && richColors[0].g == 255 && richColors[4].r == 255 && richColors[4].g == 0 &&
				richColors[8].r == 255 && richColors[8].g == 255;
			step = "SimpleToggleWarmup";
			const int warmupCount = 500;
			for (int i = 0; i < warmupCount; ++i)
			{
				text.setText((i & 1) == 0 ? "HP:99" : "HP:100");
				text.buildGeometry(builder, Matrix4x4.identity);
			}
			step = "SimpleToggle5000";
			const int sampleCount = 5000;
			long startTick = System.Diagnostics.Stopwatch.GetTimestamp();
			for (int i = 0; i < sampleCount; ++i)
			{
				text.setText((i & 1) == 0 ? "HP:99" : "HP:100");
				text.buildGeometry(builder, Matrix4x4.identity);
			}
			double totalMS = (System.Diagnostics.Stopwatch.GetTimestamp() - startTick) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
			report.AppendLine("[FastText] SimpleToggle5000 | Avg:" + (totalMS / sampleCount).ToString("F4") + " ms | Vertex5:" + vertex5 +
				" | Vertex6:" + vertex6 + " | Preferred:" + preferredWidth.ToString("F1") + "x" + preferredHeight.ToString("F1") +
				" | Padding:" + text.getMaterialPadding().ToString("F2") + " | Missing:" + text.getMissingGlyphCount() +
				" | UnsupportedAtlas:" + text.getUnsupportedAtlasGlyphCount());
			step = "SimpleGeometryWarmup";
			text.setText("HP:100");
			text.getVisibleGlyphCount();
			for (int i = 0; i < warmupCount; ++i)
			{
				text.buildGeometry(builder, Matrix4x4.identity);
			}
			step = "SimpleGeometry5000";
			startTick = System.Diagnostics.Stopwatch.GetTimestamp();
			for (int i = 0; i < sampleCount; ++i)
			{
				text.buildGeometry(builder, Matrix4x4.identity);
			}
			double geometryMS = (System.Diagnostics.Stopwatch.GetTimestamp() - startTick) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
			report.AppendLine("[FastText Geometry] SimpleBuild5000 | Avg:" + (geometryMS / sampleCount).ToString("F4") +
				" ms | Glyphs:" + text.getVisibleGlyphCount() + " | Vertices:" + builder.getVertexCount());
			report.AppendLine("[FastText Assert] GlyphCount:" + glyphCountPass + " | Preferred:" + preferredPass + " | Wrap:" + wrapPass +
				" | Alignment:" + alignmentPass + " | RichColor:" + richColorPass + " | FontMaterial:" + materialPass + " | Atlas:" + atlasPass +
				" | TMPVertex:" + tmpVertexPass + " | DynamicLayout:" + layoutPass + " | SingleAtlas:" +
				(text.getUnsupportedAtlasGlyphCount() == 0));
		}
		catch (System.Exception e)
		{
			report.AppendLine("[FastText Assert] Exception:False | Step:" + step + " | Type:" + e.GetType().Name + " | Message:" + e.Message);
		}
		finally
		{
			if (gameObject != null)
			{
				if (Application.isPlaying)
				{
					Object.Destroy(gameObject);
				}
				else
				{
					Object.DestroyImmediate(gameObject);
				}
			}
		}
		return report.ToString();
	}
	private static bool validateTMPVertexData(FastUIGeometryBuilder builder)
	{
		if (!builder.hasTMPVertexData() || builder.getVertexCount() < 4)
		{
			return false;
		}
		Vector4[] uv0 = builder.getTMPUV0s();
		Vector2[] uv2 = builder.getTMPUV2s();
		return uv0[0].w > 0.0f && uv2[0] == new Vector2(0.0f, 0.0f) && uv2[1] == new Vector2(0.0f, 1.0f) &&
			uv2[2] == new Vector2(1.0f, 1.0f) && uv2[3] == new Vector2(1.0f, 0.0f);
	}
	private static bool validateVertexLayouts()
	{
		Mesh mesh = new();
		FastUIVertexStreamSystem streams = new(mesh);
		FastUIFrameStats stats = default;
		streams.syncVertexBufferCapacity(ref stats);
		bool imageLayout = mesh.GetVertexAttributeDimension(VertexAttribute.TexCoord0) == 2 &&
			!mesh.HasVertexAttribute(VertexAttribute.TexCoord1);
		streams.setTMPVertexLayoutEnabled(true);
		streams.syncVertexBufferCapacity(ref stats);
		bool tmpLayout = mesh.GetVertexAttributeDimension(VertexAttribute.TexCoord0) == 4 &&
			mesh.GetVertexAttributeDimension(VertexAttribute.TexCoord1) == 2;
		streams.dispose();
		if (Application.isPlaying)
		{
			Object.Destroy(mesh);
		}
		else
		{
			Object.DestroyImmediate(mesh);
		}
		return imageLayout && tmpLayout;
	}
}
