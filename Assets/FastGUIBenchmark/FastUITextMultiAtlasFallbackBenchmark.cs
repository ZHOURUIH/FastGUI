using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore;

public static class FastUITextMultiAtlasFallbackBenchmark
{
	public static string run(FastCanvas canvas, TMP_FontAsset font)
	{
		StringBuilder report = new();
		report.AppendLine("================ FastText MultiAtlas ReadOnly Validation ================================================");
		if (canvas == null || font == null || font.material == null || font.atlasTexture == null)
		{
			report.AppendLine("[FastText MultiAtlas Assert] Setup:False | Reason:Canvas/Font/Material/Atlas为空");
			return report.ToString();
		}
		GameObject textObject = null;
		try
		{
			bool realMultiAtlasAvailable = tryFindMultiAtlasCharacter(font, out uint multiAtlasUnicode, out int expectedAtlasIndex);
			bool realMultiAtlasPass = true;
			int runCount = 0;
			int multiAtlasGlyphCount = 0;
			if (realMultiAtlasAvailable)
			{
				textObject = new GameObject("FastTextMultiAtlasValidation", typeof(RectTransform));
				RectTransform rect = (RectTransform)textObject.transform;
				rect.SetParent(canvas.transform, false);
				rect.sizeDelta = new Vector2(800.0f, 160.0f);
				FastText text = textObject.AddComponent<FastText>();
				text.setFont(font);
				text.setFontSize(36.0f);
				text.setWordWrap(false);
				text.setText(toString(multiAtlasUnicode));
				runCount = text.getRenderRunCount();
				multiAtlasGlyphCount = text.getMultiAtlasGlyphCount();
				FastTextAtlasRun[] runs = textObject.GetComponentsInChildren<FastTextAtlasRun>(true);
				FastTextAtlasRun activeRun = null;
				int activeRunCount = 0;
				for (int i = 0; i < runs.Length; ++i)
				{
					FastTextAtlasRun run = runs[i];
					if (run == null || run.getOwner() != text || !run.gameObject.activeInHierarchy)
					{
						continue;
					}
					++activeRunCount;
					activeRun = run;
				}
				Texture2D[] atlases = font.atlasTextures;
				Texture expectedTexture = atlases != null && expectedAtlasIndex >= 0 && expectedAtlasIndex < atlases.Length ? atlases[expectedAtlasIndex] : null;
				realMultiAtlasPass = runCount == 1 && multiAtlasGlyphCount == 1 && activeRunCount == 1 && activeRun != null &&
					activeRun.getRenderTexture() == expectedTexture && activeRun.getMaterial() == font.material && text.getUnsupportedAtlasGlyphCount() == 0;
			}
			report.AppendLine("[FastText MultiAtlas Setup] Font:" + font.name + " | AtlasCount:" + (font.atlasTextures != null ? font.atlasTextures.Length : 0) +
				" | RealMultiAtlasGlyph:" + realMultiAtlasAvailable + " | RuntimeFontClone:false | RuntimeFontDestroy:false | SyntheticFallbackMutation:false");
			report.AppendLine("[FastText MultiAtlas Assert] RealMultiAtlas:" + realMultiAtlasPass + " | RunCount:" + runCount +
				" | MultiAtlasGlyphs:" + multiAtlasGlyphCount + " | SourceMaterialAlive:" + (font.material != null) +
				" | SourceAtlasAlive:" + (font.atlasTexture != null) + " | ReadOnlySource:true");
		}
		catch (System.Exception e)
		{
			report.AppendLine("[FastText MultiAtlas Assert] Exception:False | Type:" + e.GetType().Name + " | Message:" + e.Message);
		}
		finally
		{
			if (textObject != null)
			{
				textObject.SetActive(false);
				if (Application.isPlaying)
				{
					Object.Destroy(textObject);
				}
				else
				{
					Object.DestroyImmediate(textObject);
				}
			}
		}
		return report.ToString();
	}
	private static bool tryFindMultiAtlasCharacter(TMP_FontAsset font, out uint unicode, out int atlasIndex)
	{
		unicode = 0;
		atlasIndex = 0;
		if (font == null || font.atlasTextures == null || font.atlasTextures.Length <= 1 || font.characterLookupTable == null)
		{
			return false;
		}
		foreach (KeyValuePair<uint, TMP_Character> pair in font.characterLookupTable)
		{
			TMP_Character character = pair.Value;
			Glyph glyph = character != null ? character.glyph : null;
			if (glyph == null || glyph.atlasIndex <= 0 || glyph.atlasIndex >= font.atlasTextures.Length || glyph.metrics.width <= 0.0f ||
				glyph.metrics.height <= 0.0f || font.atlasTextures[glyph.atlasIndex] == null)
			{
				continue;
			}
			unicode = pair.Key;
			atlasIndex = glyph.atlasIndex;
			return true;
		}
		return false;
	}
	private static string toString(uint unicode)
	{
		return unicode <= 0xFFFF ? ((char)unicode).ToString() : char.ConvertFromUtf32((int)unicode);
	}
}
