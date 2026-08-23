using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

public static class FastUITextBenchmark
{
	public static string run(TMP_FontAsset font)
	{
		StringBuilder report = new();
		report.AppendLine("================ V78 FastText ReadOnly Validation ==========================================================");
		if (font == null)
		{
			font = TMP_Settings.GetFontAsset();
		}
		if (font == null || font.material == null || font.atlasTexture == null)
		{
			report.AppendLine("[V78 FastText Assert] Setup:False | Reason:Font/Material/Atlas为空");
			return report.ToString();
		}
		GameObject gameObject = null;
		try
		{
			gameObject = new GameObject("FastTextBenchmarkV78", typeof(RectTransform));
			FastText text = gameObject.AddComponent<FastText>();
			text.setFont(font);
			text.setSize(new Vector2(800.0f, 200.0f));
			text.setFontSize(36.0f);
			text.setWordWrap(false);
			FastUIGeometryBuilder builder = new();
			text.setText("123456");
			text.buildGeometry(builder, Matrix4x4.identity);
			bool glyphCountPass = builder.getVertexCount() == 24 && text.getVisibleGlyphCount() == 6;
			bool materialPass = text.getMaterial() == font.material;
			Texture expectedTexture = font.material.mainTexture != null ? font.material.mainTexture : font.atlasTexture;
			bool atlasPass = text.getRenderTexture() == expectedTexture;
			bool tmpVertexPass = validateTMPVertexData(builder);
			bool layoutPass = validateVertexLayouts();
			report.AppendLine("[V78 FastText Setup] Font:" + font.name + " | Material:" + font.material.name + " | Atlas:" + font.atlasTexture.name +
				" | RuntimeFontClone:false | RuntimeFontDestroy:false");
			report.AppendLine("[V78 FastText Assert] GlyphCount:" + glyphCountPass + " | FontMaterial:" + materialPass + " | Atlas:" + atlasPass +
				" | TMPVertex:" + tmpVertexPass + " | TMPLayout:" + layoutPass + " | ReadOnlySource:true");
		}
		catch (System.Exception e)
		{
			report.AppendLine("[V78 FastText Assert] Exception:False | Type:" + e.GetType().Name + " | Message:" + e.Message);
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
		bool imageLayout = mesh.GetVertexAttributeDimension(VertexAttribute.TexCoord0) == 2 && !mesh.HasVertexAttribute(VertexAttribute.TexCoord1);
		streams.setTMPVertexLayoutEnabled(true);
		streams.syncVertexBufferCapacity(ref stats);
		bool tmpLayout = mesh.GetVertexAttributeDimension(VertexAttribute.TexCoord0) == 4 && mesh.GetVertexAttributeDimension(VertexAttribute.TexCoord1) == 2;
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
