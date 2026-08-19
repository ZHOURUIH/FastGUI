﻿using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore;

public static class FastUITextMultiAtlasFallbackBenchmark
{
	public static string run(FastCanvas canvas, TMP_FontAsset font)
	{
		StringBuilder report = new();
		report.AppendLine("================ V54 FastText MultiAtlas + Fallback Validation ================================================");
		if (canvas == null || font == null || font.material == null)
		{
			report.AppendLine("[V54 FastText MultiAtlas Assert] Setup:False | Reason:Canvas/Font/Material为空");
			return report.ToString();
		}
		GameObject textObject = null;
		TMP_FontAsset primaryClone = null;
		TMP_FontAsset fallbackClone = null;
		Texture2D atlasBindingTestTexture = null;
		Material atlasBindingMaterialA = null;
		Material atlasBindingMaterialB = null;
		string step = "Prepare";
		try
		{
			step = "CloneFont";
			primaryClone = Object.Instantiate(font);
			fallbackClone = Object.Instantiate(font);
			primaryClone.name = font.name + " [FastUI Primary Test]";
			fallbackClone.name = font.name + " [FastUI Fallback Test]";
			primaryClone.fallbackFontAssetTable = new List<TMP_FontAsset> { fallbackClone };
			if (!findThreeVisibleCharacters(primaryClone, out uint leftUnicode, out uint fallbackUnicode, out uint rightUnicode))
			{
				report.AppendLine("[V54 FastText MultiAtlas Assert] Setup:False | Reason:字体中找不到3个可见测试字符");
				return report.ToString();
			}
			Dictionary<uint, TMP_Character> primaryLookup = primaryClone.characterLookupTable;
			if (primaryLookup == null || !primaryLookup.Remove(fallbackUnicode))
			{
				report.AppendLine("[V54 FastText MultiAtlas Assert] Setup:False | Reason:无法构造Fallback测试字体");
				return report.ToString();
			}
			step = "CreateText";
			textObject = new GameObject("FastTextV54Benchmark", typeof(RectTransform));
			RectTransform rect = (RectTransform)textObject.transform;
			rect.SetParent(canvas.transform, false);
			rect.sizeDelta = new Vector2(800.0f, 160.0f);
			FastText text = textObject.AddComponent<FastText>();
			text.setFont(primaryClone);
			text.setFontSize(36.0f);
			text.setWordWrap(false);
			string fallbackText = toString(leftUnicode) + toString(fallbackUnicode) + toString(rightUnicode);
			step = "FallbackRuns";
			text.setText(fallbackText);
			int fallbackGlyphCount = text.getFallbackGlyphCount();
			int fallbackRunCount = text.getRenderRunCount();
			bool fallbackPass = fallbackGlyphCount == 1 && fallbackRunCount == 3 && text.isUsingAtlasRunElements() &&
				text.getMissingGlyphCount() == 0 && text.getUnsupportedAtlasGlyphCount() == 0;
			FastTextAtlasRun[] fallbackRuns = textObject.GetComponentsInChildren<FastTextAtlasRun>(true);
			bool runElementsPass = fallbackRuns.Length == 3;
			step = "RunColor";
			Color testColor = new(0.25f, 0.5f, 0.75f, 0.8f);
			text.setColor(testColor);
			bool colorPass = true;
			for (int i = 0; i < fallbackRuns.Length; ++i)
			{
				colorPass &= approximately(fallbackRuns[i].getColor(), testColor);
			}
			step = "DisablePropagation";
			text.enabled = false;
			bool disablePass = true;
			for (int i = 0; i < fallbackRuns.Length; ++i)
			{
				disablePass &= !fallbackRuns[i].gameObject.activeInHierarchy;
			}
			text.enabled = true;
			bool enablePass = true;
			for (int i = 0; i < fallbackRuns.Length; ++i)
			{
				enablePass &= fallbackRuns[i].gameObject.activeInHierarchy;
			}
			step = "SingleAtlasFastPath";
			primaryClone.fallbackFontAssetTable = null;
			text.notifyFontAssetChanged();
			text.setText(toString(leftUnicode) + toString(rightUnicode));
			bool singleFastPathPass = text.getFallbackGlyphCount() == 0 && text.getRenderRunCount() == 1 && !text.isUsingAtlasRunElements();
			step = "AtlasBindingModel";
			int materialCloneCountBefore = FastUITextMaterialVariantCache.getVariantCount();
			atlasBindingTestTexture = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = "FastUI V54 Atlas Binding Test" };
			atlasBindingMaterialA = FastUITextMaterialVariantCache.acquire(font.material, atlasBindingTestTexture);
			atlasBindingMaterialB = FastUITextMaterialVariantCache.acquire(font.material, atlasBindingTestTexture);
			bool baseMaterialSharedPass = atlasBindingMaterialA == font.material && atlasBindingMaterialB == font.material;
			bool noMaterialClonePass = FastUITextMaterialVariantCache.getVariantCount() == materialCloneCountBefore;
			FastUITextMaterialVariantCache.release(font.material, atlasBindingTestTexture, atlasBindingMaterialA);
			atlasBindingMaterialA = null;
			FastUITextMaterialVariantCache.release(font.material, atlasBindingTestTexture, atlasBindingMaterialB);
			atlasBindingMaterialB = null;
			noMaterialClonePass &= FastUITextMaterialVariantCache.getVariantCount() == materialCloneCountBefore;
			bool atlasBindingModelPass = baseMaterialSharedPass && noMaterialClonePass;
			step = "RealMultiAtlas";
			bool realMultiAtlasAvailable = tryFindMultiAtlasCharacter(font, out uint multiAtlasUnicode, out int expectedAtlasIndex);
			bool realMultiAtlasPass = true;
			int realAtlasRunCount = 0;
			int realMultiAtlasGlyphCount = 0;
			if (realMultiAtlasAvailable)
			{
				text.setFont(font);
				text.setText(toString(multiAtlasUnicode));
				realAtlasRunCount = text.getRenderRunCount();
				realMultiAtlasGlyphCount = text.getMultiAtlasGlyphCount();
				FastTextAtlasRun[] allRuns = textObject.GetComponentsInChildren<FastTextAtlasRun>(true);
				FastTextAtlasRun realRun = null;
				int activeOwnedRunCount = 0;
				for (int i = 0; i < allRuns.Length; ++i)
				{
					FastTextAtlasRun run = allRuns[i];
					if (run == null || run.getOwner() != text || !run.gameObject.activeInHierarchy)
					{
						continue;
					}
					++activeOwnedRunCount;
					realRun = run;
				}
				Texture2D[] atlases = font.atlasTextures;
				Texture expectedTexture = atlases != null && expectedAtlasIndex < atlases.Length ? atlases[expectedAtlasIndex] : null;
				bool runTexturePass = realRun != null && realRun.getTexture() == expectedTexture;
				bool runBaseMaterialPass = realRun != null && realRun.getMaterial() == font.material;
				realMultiAtlasPass = realMultiAtlasGlyphCount == 1 && realAtlasRunCount == 1 && text.isUsingAtlasRunElements() &&
					activeOwnedRunCount == 1 && runTexturePass && runBaseMaterialPass && text.getUnsupportedAtlasGlyphCount() == 0;
			}
			report.AppendLine("[V54 FastText MultiAtlas Setup] Font:" + font.name + " | AtlasCount:" +
				(font.atlasTextures != null ? font.atlasTextures.Length : 0) + " | RealMultiAtlasGlyph:" + realMultiAtlasAvailable +
				" | FallbackText:" + fallbackText + " | FallbackRuns:" + fallbackRunCount + " | FallbackGlyphs:" + fallbackGlyphCount);
			report.AppendLine("[V54 FastText MultiAtlas] RealAtlasRun:" + realAtlasRunCount + " | RealMultiAtlasGlyphs:" + realMultiAtlasGlyphCount +
				" | BaseMaterialShared:" + baseMaterialSharedPass + " | MaterialCloneCount:" + FastUITextMaterialVariantCache.getVariantCount() +
				" | AtlasTextureSeparate:" + atlasBindingModelPass);
			report.AppendLine("[V54 FastText MultiAtlas Assert] Fallback:" + fallbackPass + " | RunElements:" + runElementsPass +
				" | RunColor:" + colorPass + " | DisablePropagation:" + disablePass + " | EnablePropagation:" + enablePass +
				" | SingleAtlasFastPath:" + singleFastPathPass + " | AtlasBindingModel:" + atlasBindingModelPass +
				" | RealMultiAtlas:" + realMultiAtlasPass + " | UnsupportedAtlas:" + (text.getUnsupportedAtlasGlyphCount() == 0));
		}
		catch (System.Exception e)
		{
			report.AppendLine("[V54 FastText MultiAtlas Assert] Exception:False | Step:" + step + " | Type:" + e.GetType().Name + " | Message:" + e.Message);
		}
		finally
		{
			if (atlasBindingMaterialA != null)
			{
				FastUITextMaterialVariantCache.release(font != null ? font.material : null, atlasBindingTestTexture, atlasBindingMaterialA);
			}
			if (atlasBindingMaterialB != null)
			{
				FastUITextMaterialVariantCache.release(font != null ? font.material : null, atlasBindingTestTexture, atlasBindingMaterialB);
			}
			destroy(textObject);
			destroy(primaryClone);
			destroy(fallbackClone);
			destroy(atlasBindingTestTexture);
		}
		return report.ToString();
	}
	private static bool findThreeVisibleCharacters(TMP_FontAsset font, out uint left, out uint fallback, out uint right)
	{
		left = 0;
		fallback = 0;
		right = 0;
		Dictionary<uint, TMP_Character> table = font != null ? font.characterLookupTable : null;
		if (table == null)
		{
			return false;
		}
		foreach (KeyValuePair<uint, TMP_Character> pair in table)
		{
			TMP_Character character = pair.Value;
			Glyph glyph = character != null ? character.glyph : null;
			if (glyph == null || glyph.metrics.width <= 0.0f || glyph.metrics.height <= 0.0f || pair.Key > 0x10FFFF)
			{
				continue;
			}
			if (left == 0)
			{
				left = pair.Key;
			}
			else if (fallback == 0 && pair.Key != left)
			{
				fallback = pair.Key;
			}
			else if (right == 0 && pair.Key != left && pair.Key != fallback)
			{
				right = pair.Key;
				return true;
			}
		}
		return false;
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
	private static bool approximately(Color a, Color b)
	{
		return Mathf.Abs(a.r - b.r) <= 0.001f && Mathf.Abs(a.g - b.g) <= 0.001f && Mathf.Abs(a.b - b.b) <= 0.001f &&
			Mathf.Abs(a.a - b.a) <= 0.001f;
	}
	private static void destroy(Object target)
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
