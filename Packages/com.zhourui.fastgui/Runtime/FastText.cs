using TMPro;
using UnityEngine;
using UnityEngine.TextCore;

public enum FastUITextHorizontalAlignment
{
	Left = 0,
	Center = 1,
	Right = 2,
}
public enum FastUITextVerticalAlignment
{
	Top = 0,
	Middle = 1,
	Bottom = 2,
}
[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform))]
public class FastText : FastRawImage
{
	protected struct GlyphLayout
	{
		public TMP_Character mCharacter;
		public TMP_FontAsset mFont;
		public int mAtlasIndex;
		public int mLineIndex;
		public float mPenX;
		public float mGlyphScale;
		public Color32 mRichColor;
	}
	[SerializeField] protected TMP_FontAsset mFont;
	[SerializeField, TextArea] protected string mText = string.Empty;
	[SerializeField] protected float mFontSize = 36.0f;
	[SerializeField] protected float mCharacterSpacing;
	[SerializeField] protected float mLineSpacing;
	[SerializeField] protected bool mWordWrap = true;
	[SerializeField] protected bool mRichText = true;
	[SerializeField] protected FastUITextHorizontalAlignment mHorizontalAlignment = FastUITextHorizontalAlignment.Left;
	[SerializeField] protected FastUITextVerticalAlignment mVerticalAlignment = FastUITextVerticalAlignment.Middle;
	[SerializeField] protected uint mMissingCharacter = 0x25A1;
	protected Material mLastFontMaterial;
	protected bool mMaterialOverride;
	protected float mMaterialPadding;
	protected TMP_Character[] mAsciiCharacterCache = new TMP_Character[128];
	protected int[] mLineStart = new int[8];
	protected int[] mLineEnd = new int[8];
	protected float[] mLineWidth = new float[8];
	protected Color32[] mColorStack = new Color32[8];
	protected int mLineCount;
	protected int mVisibleGlyphCount;
	protected int mMissingGlyphCount;
	protected int mUnsupportedAtlasGlyphCount;
	protected int mRichColorTagCount;
	protected bool mHasRichColor;
	protected float mPreferredWidth;
	protected float mPreferredHeight;
	protected bool mLayoutDirty = true;
	protected GlyphLayout[] mGlyphLayouts = new GlyphLayout[16];
	protected int mGlyphLayoutCount;
	protected TMP_FontAsset[] mRunFonts = new TMP_FontAsset[4];
	protected int[] mRunAtlasIndices = new int[4];
	protected int[] mRunGlyphStarts = new int[4];
	protected int[] mRunGlyphCounts = new int[4];
	protected Material[] mRunBaseMaterials = new Material[4];
	protected Texture[] mRunTextures = new Texture[4];
	protected float[] mRunPaddings = new float[4];
	protected int mRenderRunCount;
	protected int mFallbackGlyphCount;
	protected int mMultiAtlasGlyphCount;
	protected TMP_FontAsset[] mFallbackSearchPath = new TMP_FontAsset[16];
	protected readonly System.Collections.Generic.List<FastTextAtlasRun> mAtlasRunElements = new();
	protected RectTransform mAtlasRunRoot;
	protected bool mUsingAtlasRunElements;
	public TMP_FontAsset getFont() { return mFont; }
	public string getText() { return mText; }
	public float getFontSize() { return mFontSize; }
	public float getCharacterSpacing() { return mCharacterSpacing; }
	public float getLineSpacing() { return mLineSpacing; }
	public bool getWordWrap() { return mWordWrap; }
	public bool getRichText() { return mRichText; }
	public FastUITextHorizontalAlignment getHorizontalAlignment() { return mHorizontalAlignment; }
	public FastUITextVerticalAlignment getVerticalAlignment() { return mVerticalAlignment; }
	public int getLineCount() { ensureLayout(); return mLineCount; }
	public int getVisibleGlyphCount() { ensureLayout(); return mVisibleGlyphCount; }
	public int getMissingGlyphCount() { ensureLayout(); return mMissingGlyphCount; }
	public int getUnsupportedAtlasGlyphCount() { ensureLayout(); return mUnsupportedAtlasGlyphCount; }
	public int getFallbackGlyphCount() { ensureLayout(); return mFallbackGlyphCount; }
	public int getMultiAtlasGlyphCount() { ensureLayout(); return mMultiAtlasGlyphCount; }
	public int getRenderRunCount() { ensureLayout(); return mRenderRunCount; }
	public bool isUsingAtlasRunElements() { ensureLayout(); return mUsingAtlasRunElements; }
	public int getRichColorTagCount() { ensureLayout(); return mRichColorTagCount; }
	public bool hasRichColor() { ensureLayout(); return mHasRichColor; }
	public float getPreferredWidth() { ensureLayout(); return mPreferredWidth; }
	public float getPreferredHeight() { ensureLayout(); return mPreferredHeight; }
	public float getMaterialPadding() { return mMaterialPadding; }
	public bool hasMaterialOverride() { return mMaterialOverride; }
	public override bool requiresGeometryRebuildForColor() { return hasRichColor(); }
	public override bool geometryControlsVertexColor() { return true; }
	public override bool requiresGeometryRebuildForMatrixTransform() { return true; }
	public void setFont(TMP_FontAsset font)
	{
		if (mFont == font)
		{
			return;
		}
		Material oldFontMaterial = mFont != null ? mFont.material : null;
		if (mMaterial == null || mMaterial == oldFontMaterial)
		{
			mMaterialOverride = false;
		}
		mFont = font;
		refreshCharacterCache();
		syncFontRenderData(true);
		setLayoutDirty();
	}
	public override void setMaterial(Material material)
	{
		Material fontMaterial = mFont != null ? mFont.material : null;
		mMaterialOverride = material != null && material != fontMaterial;
		Material effectiveMaterial = material != null ? material : fontMaterial;
		Texture texture = getMaterialTexture(effectiveMaterial);
		if (texture == null && mFont != null)
		{
			texture = mFont.atlasTexture;
		}
		if (mMaterial == effectiveMaterial && mTexture == texture)
		{
			refreshMaterialPadding();
			refreshMaterialVariants();
			return;
		}
		mMaterial = effectiveMaterial;
		mTexture = texture;
		mLastFontMaterial = fontMaterial;
		refreshMaterialPadding();
		mCanvas?.notifyElementBatchChanged(this);
		setLayoutDirty();
	}
	public override void setColor(Color color)
	{
		if (mColor == color)
		{
			return;
		}
		base.setColor(color);
		syncRunColors();
	}
	public override void setAlpha(float alpha)
	{
		if (Mathf.Approximately(mColor.a, alpha))
		{
			return;
		}
		base.setAlpha(alpha);
		syncRunColors();
	}
	public override void cull(bool cullValue)
	{
		if (mCull == cullValue)
		{
			return;
		}
		base.cull(cullValue);
		for (int i = 0; i < mAtlasRunElements.Count; ++i)
		{
			FastTextAtlasRun run = mAtlasRunElements[i];
			if (run != null)
			{
				run.cull(cullValue);
			}
		}
	}
	public void clearMaterialOverride()
	{
		setMaterial(null);
	}
	public void notifyMaterialPropertiesChanged()
	{
		refreshMaterialPadding();
		refreshMaterialVariants();
		markVertexDirty(FastUIDirtyFlags.Geometry);
		markRunGeometryDirty();
	}
	public void notifyFontAssetChanged()
	{
		refreshCharacterCache();
		syncFontRenderData(true);
		setLayoutDirty();
	}
	public void setText(string text)
	{
		text ??= string.Empty;
		if (mText == text)
		{
			return;
		}
		mText = text;
		setLayoutDirty();
	}
	public void setText(int value) { setText(value.ToString()); }
	public void setText(long value) { setText(value.ToString()); }
	public void setFontSize(float fontSize)
	{
		fontSize = Mathf.Max(fontSize, 0.01f);
		if (Mathf.Approximately(mFontSize, fontSize))
		{
			return;
		}
		mFontSize = fontSize;
		setLayoutDirty();
	}
	public void setCharacterSpacing(float spacing)
	{
		if (Mathf.Approximately(mCharacterSpacing, spacing))
		{
			return;
		}
		mCharacterSpacing = spacing;
		setLayoutDirty();
	}
	public void setLineSpacing(float spacing)
	{
		if (Mathf.Approximately(mLineSpacing, spacing))
		{
			return;
		}
		mLineSpacing = spacing;
		setLayoutDirty();
	}
	public void setWordWrap(bool wordWrap)
	{
		if (mWordWrap == wordWrap)
		{
			return;
		}
		mWordWrap = wordWrap;
		setLayoutDirty();
	}
	public void setRichText(bool richText)
	{
		if (mRichText == richText)
		{
			return;
		}
		mRichText = richText;
		setLayoutDirty();
	}
	public void setHorizontalAlignment(FastUITextHorizontalAlignment alignment)
	{
		if (mHorizontalAlignment == alignment)
		{
			return;
		}
		mHorizontalAlignment = alignment;
		setLayoutDirty();
	}
	public void setVerticalAlignment(FastUITextVerticalAlignment alignment)
	{
		if (mVerticalAlignment == alignment)
		{
			return;
		}
		mVerticalAlignment = alignment;
		setLayoutDirty();
	}
	public void setMissingCharacter(uint unicode)
	{
		if (mMissingCharacter == unicode)
		{
			return;
		}
		mMissingCharacter = unicode;
		setLayoutDirty();
	}
	public float getLineAdvance()
	{
		ensureLayout();
		if (mFont == null)
		{
			return 0.0f;
		}
		FaceInfo faceInfo = mFont.faceInfo;
		float fontScale = getFontScale(faceInfo);
		return Mathf.Max(faceInfo.lineHeight * fontScale + mLineSpacing, 0.01f);
	}
	public float getTextLineHeight()
	{
		ensureLayout();
		if (mFont == null)
		{
			return 0.0f;
		}
		FaceInfo faceInfo = mFont.faceInfo;
		float fontScale = getFontScale(faceInfo);
		return Mathf.Max((faceInfo.ascentLine - faceInfo.descentLine) * fontScale, 0.0f);
	}
	public int getLineStartStringIndex(int lineIndex)
	{
		ensureLayout();
		if (mLineCount <= 0)
		{
			return 0;
		}
		lineIndex = Mathf.Clamp(lineIndex, 0, mLineCount - 1);
		return mLineStart[lineIndex];
	}
	public int getLineEndStringIndex(int lineIndex)
	{
		ensureLayout();
		if (mLineCount <= 0)
		{
			return 0;
		}
		lineIndex = Mathf.Clamp(lineIndex, 0, mLineCount - 1);
		return mLineEnd[lineIndex];
	}
	public float getLineWidth(int lineIndex)
	{
		ensureLayout();
		if (mLineCount <= 0)
		{
			return 0.0f;
		}
		lineIndex = Mathf.Clamp(lineIndex, 0, mLineCount - 1);
		return mLineWidth[lineIndex];
	}
	public int getLineIndexFromStringIndex(int stringIndex)
	{
		ensureLayout();
		if (mLineCount <= 0)
		{
			return 0;
		}
		stringIndex = normalizeStringIndex(stringIndex);
		for (int i = mLineCount - 1; i >= 0; --i)
		{
			if (stringIndex >= mLineStart[i])
			{
				return i;
			}
		}
		return 0;
	}
	public Rect getCaretLocalRect(int stringIndex, float caretWidth = 1.0f)
	{
		ensureLayout();
		caretWidth = Mathf.Max(caretWidth, 0.01f);
		if (mFont == null)
		{
			return new Rect(0.0f, 0.0f, caretWidth, 0.0f);
		}
		getLayoutMetrics(out float ascent, out float descent, out float lineAdvance, out float textHeight);
		int lineIndex = getLineIndexFromStringIndex(stringIndex);
		float baseline = getLineBaseline(lineIndex, ascent, lineAdvance, textHeight);
		float x = getStringIndexLocalX(stringIndex, lineIndex);
		return new Rect(x, baseline + descent, caretWidth, Mathf.Max(ascent - descent, 0.01f));
	}
	public bool getSelectionLocalRect(int lineIndex, int selectionStart, int selectionEnd, out Rect rect)
	{
		ensureLayout();
		rect = default;
		if (mFont == null || mLineCount <= 0)
		{
			return false;
		}
		if (selectionStart > selectionEnd)
		{
			(selectionStart, selectionEnd) = (selectionEnd, selectionStart);
		}
		selectionStart = normalizeStringIndex(selectionStart);
		selectionEnd = normalizeStringIndex(selectionEnd);
		lineIndex = Mathf.Clamp(lineIndex, 0, mLineCount - 1);
		int lineStart = mLineStart[lineIndex];
		int lineEnd = mLineEnd[lineIndex];
		int start = Mathf.Max(selectionStart, lineStart);
		int end = Mathf.Min(selectionEnd, lineEnd);
		if (end <= start)
		{
			return false;
		}
		getLayoutMetrics(out float ascent, out float descent, out float lineAdvance, out float textHeight);
		float baseline = getLineBaseline(lineIndex, ascent, lineAdvance, textHeight);
		float x0 = getStringIndexLocalX(start, lineIndex);
		float x1 = getStringIndexLocalX(end, lineIndex);
		if (x1 < x0)
		{
			(x0, x1) = (x1, x0);
		}
		rect = Rect.MinMaxRect(x0, baseline + descent, x1, baseline + ascent);
		return rect.width > 0.0f && rect.height > 0.0f;
	}
	public int getStringIndexFromLocalPosition(Vector2 localPosition)
	{
		ensureLayout();
		if (mFont == null || string.IsNullOrEmpty(mText) || mLineCount <= 0)
		{
			return 0;
		}
		getLayoutMetrics(out float ascent, out float descent, out float lineAdvance, out float textHeight);
		int bestLine = 0;
		float bestDistance = float.MaxValue;
		for (int i = 0; i < mLineCount; ++i)
		{
			float baseline = getLineBaseline(i, ascent, lineAdvance, textHeight);
			float centerY = baseline + (ascent + descent) * 0.5f;
			float distance = Mathf.Abs(localPosition.y - centerY);
			if (distance < bestDistance)
			{
				bestDistance = distance;
				bestLine = i;
			}
		}
		return getNearestStringIndexOnLine(bestLine, localPosition.x);
	}
	public override void buildGeometry(FastUIGeometryBuilder builder, Matrix4x4 canvasWorldToLocal)
	{
		ensureInit();
		refreshLocalGeometryCache();
		syncLocalTransformCache();
		builder.Clear();
		ensureLayout();
		if (mFont == null || mGlyphLayoutCount <= 0 || mUsingAtlasRunElements)
		{
			return;
		}
		float padding = mRenderRunCount > 0 ? mRunPaddings[0] : mMaterialPadding;
		buildGlyphRange(0, mGlyphLayoutCount, padding, builder, canvasWorldToLocal);
	}
	public void buildRenderRunGeometry(int runIndex, FastUIGeometryBuilder builder, Matrix4x4 canvasWorldToLocal)
	{
		ensureLayout();
		if (builder == null || runIndex < 0 || runIndex >= mRenderRunCount)
		{
			return;
		}
		int glyphStart = mRunGlyphStarts[runIndex];
		int glyphCount = mRunGlyphCounts[runIndex];
		buildGlyphRange(glyphStart, glyphCount, mRunPaddings[runIndex], builder, canvasWorldToLocal);
	}
	protected override void Awake()
	{
		mFontSize = Mathf.Max(mFontSize, 0.01f);
		Material fontMaterial = mFont != null ? mFont.material : null;
		mMaterialOverride = mMaterial != null && mMaterial != fontMaterial;
		mLastFontMaterial = fontMaterial;
		refreshCharacterCache();
		syncFontRenderData(false);
		base.Awake();
		ensureLayout();
		syncRenderRunElements();
	}
	protected override void OnEnable()
	{
		base.OnEnable();
		ensureLayout();
		syncRenderRunElements();
		if (mAtlasRunRoot != null && !mAtlasRunRoot.gameObject.activeSelf)
		{
			mAtlasRunRoot.gameObject.SetActive(true);
		}
	}
	protected override void OnDisable()
	{
		if (mAtlasRunRoot != null && mAtlasRunRoot.gameObject.activeSelf)
		{
			mAtlasRunRoot.gameObject.SetActive(false);
		}
		base.OnDisable();
	}
	protected override void OnRectTransformDimensionsChange()
	{
		mLayoutDirty = true;
		syncRunRectTransforms();
		markRunGeometryDirty();
		base.OnRectTransformDimensionsChange();
	}
	protected override void OnDidApplyAnimationProperties()
	{
		mFontSize = Mathf.Max(mFontSize, 0.01f);
		Material fontMaterial = mFont != null ? mFont.material : null;
		mMaterialOverride = mMaterial != null && mMaterial != fontMaterial && mMaterial != mLastFontMaterial;
		refreshCharacterCache();
		syncFontRenderData(true);
		setLayoutDirty();
		base.OnDidApplyAnimationProperties();
	}
	protected override void OnDestroy()
	{
		destroyRenderRunElements();
		base.OnDestroy();
	}
	protected void setLayoutDirty()
	{
		mLayoutDirty = true;
		markVertexDirty(FastUIDirtyFlags.Geometry);
		markRunGeometryDirty();
		if (mCanvas != null && shouldSyncRenderRunsImmediately())
		{
			ensureLayout();
			syncRenderRunElements();
		}
	}
	protected void ensureLayout()
	{
		ensureInit();
		if (!mLayoutDirty)
		{
			return;
		}
		mLayoutDirty = false;
		rebuildLayout();
	}
	protected void rebuildLayout()
	{
		mLineCount = 0;
		mVisibleGlyphCount = 0;
		mMissingGlyphCount = 0;
		mUnsupportedAtlasGlyphCount = 0;
		mFallbackGlyphCount = 0;
		mMultiAtlasGlyphCount = 0;
		mRichColorTagCount = 0;
		mHasRichColor = false;
		mPreferredWidth = 0.0f;
		mPreferredHeight = 0.0f;
		mGlyphLayoutCount = 0;
		mRenderRunCount = 0;
		mUsingAtlasRunElements = false;
		if (mFont == null || string.IsNullOrEmpty(mText))
		{
			return;
		}
		FaceInfo faceInfo = mFont.faceInfo;
		float primaryFontScale = getFontScale(faceInfo);
		float wrapWidth = Mathf.Max(mRectTransform.rect.width, 0.0f);
		float lineWidth = 0.0f;
		float unwrappedWidth = 0.0f;
		int lineStart = 0;
		int charIndex = 0;
		bool lineHasCharacter = false;
		Color32 richColor = new(255, 255, 255, 255);
		int colorStackCount = 0;
		while (charIndex < mText.Length)
		{
			if (mRichText && tryParseColorOpenTag(mText, charIndex, out Color32 tagColor, out int tagLength))
			{
				mHasRichColor = true;
				++mRichColorTagCount;
				ensureColorStackCapacity(colorStackCount + 1);
				mColorStack[colorStackCount++] = richColor;
				richColor = tagColor;
				charIndex += tagLength;
				continue;
			}
			if (mRichText && tryParseColorCloseTag(mText, charIndex, out tagLength))
			{
				mHasRichColor = true;
				richColor = colorStackCount > 0 ? mColorStack[--colorStackCount] : new Color32(255, 255, 255, 255);
				charIndex += tagLength;
				continue;
			}
			int codePointLength = getCodePoint(mText, charIndex, out uint unicode);
			if (unicode == '\r')
			{
				charIndex += codePointLength;
				continue;
			}
			if (unicode == '\n')
			{
				addLine(lineStart, charIndex, trimEndSpacing(lineWidth, lineHasCharacter));
				mPreferredWidth = Mathf.Max(mPreferredWidth, trimEndSpacing(unwrappedWidth, lineHasCharacter));
				charIndex += codePointLength;
				lineStart = charIndex;
				lineWidth = 0.0f;
				unwrappedWidth = 0.0f;
				lineHasCharacter = false;
				continue;
			}
			TMP_Character character = null;
			TMP_FontAsset sourceFont = null;
			Glyph glyph = null;
			float glyphScale = 0.0f;
			float advance;
			if (unicode == '\t')
			{
				advance = getTabAdvance(primaryFontScale);
			}
			else if (tryGetCharacter(unicode, true, out character, out sourceFont))
			{
				glyph = character.glyph;
				float sourceFontScale = getFontScale(sourceFont.faceInfo);
				glyphScale = getGlyphScale(character, glyph, sourceFontScale);
				advance = glyph.metrics.horizontalAdvance * glyphScale + mCharacterSpacing;
			}
			else
			{
				advance = 0.0f;
			}
			if (mWordWrap && wrapWidth > 0.0f && lineHasCharacter && lineWidth + advance > wrapWidth)
			{
				addLine(lineStart, charIndex, trimEndSpacing(lineWidth, true));
				lineStart = charIndex;
				lineWidth = 0.0f;
				lineHasCharacter = false;
			}
			float glyphPenX = lineWidth;
			lineWidth += advance;
			unwrappedWidth += advance;
			lineHasCharacter = true;
			if (character != null && glyph != null && glyph.metrics.width > 0.0f && glyph.metrics.height > 0.0f)
			{
				int atlasIndex = glyph.atlasIndex;
				if (tryGetAtlasTexture(sourceFont, atlasIndex, out Texture atlasTexture))
				{
					int glyphIndex = appendGlyphLayout(character, sourceFont, atlasIndex, mLineCount, glyphPenX, glyphScale, richColor);
					appendRenderRun(sourceFont, atlasIndex, atlasTexture, glyphIndex);
					++mVisibleGlyphCount;
					if (sourceFont != mFont)
					{
						++mFallbackGlyphCount;
					}
					if (atlasIndex > 0)
					{
						++mMultiAtlasGlyphCount;
					}
				}
				else
				{
					++mUnsupportedAtlasGlyphCount;
				}
			}
			charIndex += codePointLength;
		}
		addLine(lineStart, mText.Length, trimEndSpacing(lineWidth, lineHasCharacter));
		mPreferredWidth = Mathf.Max(mPreferredWidth, trimEndSpacing(unwrappedWidth, lineHasCharacter));
		float lineAdvance = Mathf.Max(faceInfo.lineHeight * primaryFontScale + mLineSpacing, 0.01f);
		mPreferredHeight = Mathf.Max(faceInfo.ascentLine * primaryFontScale - faceInfo.descentLine * primaryFontScale, 0.0f) +
			Mathf.Max(0, mLineCount - 1) * lineAdvance;
		mUsingAtlasRunElements = shouldUseAtlasRunElements();
	}
	protected int appendGlyphLayout(TMP_Character character, TMP_FontAsset font, int atlasIndex, int lineIndex, float penX, float glyphScale,
		Color32 richColor)
	{
		ensureGlyphLayoutCapacity(mGlyphLayoutCount + 1);
		int index = mGlyphLayoutCount++;
		mGlyphLayouts[index].mCharacter = character;
		mGlyphLayouts[index].mFont = font;
		mGlyphLayouts[index].mAtlasIndex = atlasIndex;
		mGlyphLayouts[index].mLineIndex = lineIndex;
		mGlyphLayouts[index].mPenX = penX;
		mGlyphLayouts[index].mGlyphScale = glyphScale;
		mGlyphLayouts[index].mRichColor = richColor;
		return index;
	}
	protected void appendRenderRun(TMP_FontAsset font, int atlasIndex, Texture atlasTexture, int glyphIndex)
	{
		if (mRenderRunCount > 0)
		{
			int last = mRenderRunCount - 1;
			if (mRunFonts[last] == font && mRunAtlasIndices[last] == atlasIndex)
			{
				++mRunGlyphCounts[last];
				return;
			}
		}
		ensureRenderRunCapacity(mRenderRunCount + 1);
		int runIndex = mRenderRunCount++;
		mRunFonts[runIndex] = font;
		mRunAtlasIndices[runIndex] = atlasIndex;
		mRunGlyphStarts[runIndex] = glyphIndex;
		mRunGlyphCounts[runIndex] = 1;
		mRunBaseMaterials[runIndex] = getRunBaseMaterial(font);
		mRunTextures[runIndex] = atlasTexture;
		Material material = mRunBaseMaterials[runIndex];
		mRunPaddings[runIndex] = material != null ? Mathf.Max(ShaderUtilities.GetPadding(material, false, false), 0.0f) : 0.0f;
	}
	protected void ensureGlyphLayoutCapacity(int required)
	{
		if (required <= mGlyphLayouts.Length)
		{
			return;
		}
		System.Array.Resize(ref mGlyphLayouts, Mathf.NextPowerOfTwo(Mathf.Max(required, 16)));
	}
	protected void ensureRenderRunCapacity(int required)
	{
		if (required <= mRunFonts.Length)
		{
			return;
		}
		int capacity = Mathf.NextPowerOfTwo(Mathf.Max(required, 4));
		System.Array.Resize(ref mRunFonts, capacity);
		System.Array.Resize(ref mRunAtlasIndices, capacity);
		System.Array.Resize(ref mRunGlyphStarts, capacity);
		System.Array.Resize(ref mRunGlyphCounts, capacity);
		System.Array.Resize(ref mRunBaseMaterials, capacity);
		System.Array.Resize(ref mRunTextures, capacity);
		System.Array.Resize(ref mRunPaddings, capacity);
	}
	protected void addLine(int start, int end, float width)
	{
		ensureLineCapacity(mLineCount + 1);
		mLineStart[mLineCount] = start;
		mLineEnd[mLineCount] = end;
		mLineWidth[mLineCount] = Mathf.Max(width, 0.0f);
		++mLineCount;
	}
	protected void ensureLineCapacity(int required)
	{
		if (required <= mLineStart.Length)
		{
			return;
		}
		int capacity = Mathf.NextPowerOfTwo(Mathf.Max(required, 8));
		System.Array.Resize(ref mLineStart, capacity);
		System.Array.Resize(ref mLineEnd, capacity);
		System.Array.Resize(ref mLineWidth, capacity);
	}
	protected float getCharacterAdvance(uint unicode, float fontScale)
	{
		if (!tryGetCharacter(unicode, false, out TMP_Character character, out TMP_FontAsset sourceFont))
		{
			return 0.0f;
		}
		Glyph glyph = character.glyph;
		float sourceFontScale = sourceFont != null ? getFontScale(sourceFont.faceInfo) : fontScale;
		return glyph.metrics.horizontalAdvance * getGlyphScale(character, glyph, sourceFontScale) + mCharacterSpacing;
	}
	protected float getTabAdvance(float fontScale)
	{
		float space = getCharacterAdvance(' ', fontScale);
		return space > 0.0f ? space * 4.0f : mFontSize;
	}
	protected float trimEndSpacing(float width, bool hasCharacter)
	{
		return hasCharacter ? Mathf.Max(0.0f, width - mCharacterSpacing) : 0.0f;
	}
	protected bool tryGetCharacter(uint unicode, bool countMissing, out TMP_Character character)
	{
		return tryGetCharacter(unicode, countMissing, out character, out _);
	}
	protected bool tryGetCharacter(uint unicode, bool countMissing, out TMP_Character character, out TMP_FontAsset sourceFont)
	{
		character = null;
		sourceFont = null;
		if (mFont == null)
		{
			return false;
		}
		if (tryFindCharacter(mFont, unicode, 0, out character, out sourceFont))
		{
			return true;
		}
		if (countMissing)
		{
			++mMissingGlyphCount;
		}
		if (mMissingCharacter != 0 && unicode != mMissingCharacter &&
			tryFindCharacter(mFont, mMissingCharacter, 0, out character, out sourceFont))
		{
			return true;
		}
		if (unicode != '?' && tryFindCharacter(mFont, '?', 0, out character, out sourceFont))
		{
			return true;
		}
		return false;
	}
	protected bool tryFindCharacter(TMP_FontAsset font, uint unicode, int depth, out TMP_Character character, out TMP_FontAsset sourceFont)
	{
		character = null;
		sourceFont = null;
		if (font == null)
		{
			return false;
		}
		ensureFallbackSearchPathCapacity(depth + 1);
		mFallbackSearchPath[depth] = font;
		if (font == mFont && unicode < mAsciiCharacterCache.Length)
		{
			character = mAsciiCharacterCache[unicode];
			if (character != null)
			{
				sourceFont = font;
				return true;
			}
		}
		var table = font.characterLookupTable;
		if (table != null && table.TryGetValue(unicode, out character))
		{
			sourceFont = font;
			return true;
		}
		var fallbackTable = font.fallbackFontAssetTable;
		if (fallbackTable == null || fallbackTable.Count == 0)
		{
			return false;
		}
		for (int i = 0; i < fallbackTable.Count; ++i)
		{
			TMP_FontAsset fallback = fallbackTable[i];
			if (fallback == null || isFontInFallbackPath(fallback, depth))
			{
				continue;
			}
			if (tryFindCharacter(fallback, unicode, depth + 1, out character, out sourceFont))
			{
				return true;
			}
		}
		return false;
	}
	protected bool isFontInFallbackPath(TMP_FontAsset font, int depth)
	{
		for (int i = 0; i <= depth; ++i)
		{
			if (mFallbackSearchPath[i] == font)
			{
				return true;
			}
		}
		return false;
	}
	protected void ensureFallbackSearchPathCapacity(int required)
	{
		if (required <= mFallbackSearchPath.Length)
		{
			return;
		}
		System.Array.Resize(ref mFallbackSearchPath, Mathf.NextPowerOfTwo(Mathf.Max(required, 16)));
	}
	protected void refreshCharacterCache()
	{
		System.Array.Clear(mAsciiCharacterCache, 0, mAsciiCharacterCache.Length);
		if (mFont == null)
		{
			return;
		}
		var table = mFont.characterLookupTable;
		if (table == null)
		{
			return;
		}
		for (int i = 0; i < mAsciiCharacterCache.Length; ++i)
		{
			table.TryGetValue((uint)i, out mAsciiCharacterCache[i]);
		}
	}
	protected float getFontScale(FaceInfo faceInfo)
	{
		float pointSize = faceInfo.pointSize > 0.0f ? faceInfo.pointSize : 1.0f;
		float faceScale = faceInfo.scale > 0.0f ? faceInfo.scale : 1.0f;
		return mFontSize / pointSize * faceScale;
	}
	protected float getGlyphScale(TMP_Character character, Glyph glyph, float fontScale)
	{
		float characterScale = character.scale > 0.0f ? character.scale : 1.0f;
		float glyphScale = glyph.scale > 0.0f ? glyph.scale : 1.0f;
		return fontScale * characterScale * glyphScale;
	}
	protected float getBlockTop(Rect rect, float textHeight)
	{
		switch (mVerticalAlignment)
		{
			case FastUITextVerticalAlignment.Top:
				return rect.yMax;
			case FastUITextVerticalAlignment.Bottom:
				return rect.yMin + textHeight;
			default:
				return rect.center.y + textHeight * 0.5f;
		}
	}
	protected float getLineStartX(Rect rect, float lineWidth)
	{
		switch (mHorizontalAlignment)
		{
			case FastUITextHorizontalAlignment.Center:
				return rect.center.x - lineWidth * 0.5f;
			case FastUITextHorizontalAlignment.Right:
				return rect.xMax - lineWidth;
			default:
				return rect.xMin;
		}
	}
	protected int normalizeStringIndex(int stringIndex)
	{
		stringIndex = Mathf.Clamp(stringIndex, 0, mText != null ? mText.Length : 0);
		if (mText != null && stringIndex > 0 && stringIndex < mText.Length &&
			char.IsLowSurrogate(mText[stringIndex]) && char.IsHighSurrogate(mText[stringIndex - 1]))
		{
			--stringIndex;
		}
		return stringIndex;
	}
	protected void getLayoutMetrics(out float ascent, out float descent, out float lineAdvance, out float textHeight)
	{
		FaceInfo faceInfo = mFont.faceInfo;
		float fontScale = getFontScale(faceInfo);
		ascent = faceInfo.ascentLine * fontScale;
		descent = faceInfo.descentLine * fontScale;
		lineAdvance = Mathf.Max(faceInfo.lineHeight * fontScale + mLineSpacing, 0.01f);
		int lineCount = Mathf.Max(mLineCount, 1);
		textHeight = Mathf.Max(ascent - descent, 0.0f) + Mathf.Max(0, lineCount - 1) * lineAdvance;
	}
	protected float getLineBaseline(int lineIndex, float ascent, float lineAdvance, float textHeight)
	{
		Rect rect = mRectTransform.rect;
		float blockTop = getBlockTop(rect, textHeight);
		return blockTop - ascent - Mathf.Max(lineIndex, 0) * lineAdvance;
	}
	protected float getStringIndexLocalX(int stringIndex, int lineIndex)
	{
		Rect rect = mRectTransform.rect;
		if (mFont == null || mLineCount <= 0)
		{
			return getLineStartX(rect, 0.0f);
		}
		lineIndex = Mathf.Clamp(lineIndex, 0, mLineCount - 1);
		int lineStart = mLineStart[lineIndex];
		int lineEnd = mLineEnd[lineIndex];
		stringIndex = normalizeStringIndex(stringIndex);
		float startX = getLineStartX(rect, mLineWidth[lineIndex]);
		if (stringIndex <= lineStart)
		{
			return startX;
		}
		if (stringIndex >= lineEnd)
		{
			return startX + mLineWidth[lineIndex];
		}
		FaceInfo faceInfo = mFont.faceInfo;
		float fontScale = getFontScale(faceInfo);
		float x = startX;
		int charIndex = lineStart;
		while (charIndex < stringIndex && charIndex < lineEnd)
		{
			if (mRichText && tryParseColorOpenTag(mText, charIndex, out _, out int tagLength))
			{
				charIndex += tagLength;
				continue;
			}
			if (mRichText && tryParseColorCloseTag(mText, charIndex, out tagLength))
			{
				charIndex += tagLength;
				continue;
			}
			int codePointLength = getCodePoint(mText, charIndex, out uint unicode);
			if (charIndex + codePointLength > stringIndex)
			{
				break;
			}
			if (unicode == '\t')
			{
				x += getTabAdvance(fontScale);
			}
			else if (unicode != '\r' && unicode != '\n')
			{
				x += getCharacterAdvance(unicode, fontScale);
			}
			charIndex += codePointLength;
		}
		return x;
	}
	protected int getNearestStringIndexOnLine(int lineIndex, float localX)
	{
		lineIndex = Mathf.Clamp(lineIndex, 0, mLineCount - 1);
		int lineStart = mLineStart[lineIndex];
		int lineEnd = mLineEnd[lineIndex];
		Rect rect = mRectTransform.rect;
		float penX = getLineStartX(rect, mLineWidth[lineIndex]);
		if (localX <= penX)
		{
			return lineStart;
		}
		FaceInfo faceInfo = mFont.faceInfo;
		float fontScale = getFontScale(faceInfo);
		int charIndex = lineStart;
		while (charIndex < lineEnd)
		{
			if (mRichText && tryParseColorOpenTag(mText, charIndex, out _, out int tagLength))
			{
				charIndex += tagLength;
				continue;
			}
			if (mRichText && tryParseColorCloseTag(mText, charIndex, out tagLength))
			{
				charIndex += tagLength;
				continue;
			}
			int codePointLength = getCodePoint(mText, charIndex, out uint unicode);
			float advance = 0.0f;
			if (unicode == '\t')
			{
				advance = getTabAdvance(fontScale);
			}
			else if (unicode != '\r' && unicode != '\n')
			{
				advance = getCharacterAdvance(unicode, fontScale);
			}
			float nextX = penX + advance;
			if (localX < (penX + nextX) * 0.5f)
			{
				return charIndex;
			}
			penX = nextX;
			charIndex += codePointLength;
		}
		return lineEnd;
	}
	protected void buildGlyphRange(int glyphStart, int glyphCount, float paddingPixels, FastUIGeometryBuilder builder,
		Matrix4x4 canvasWorldToLocal)
	{
		if (glyphCount <= 0 || mFont == null || mLineCount <= 0)
		{
			return;
		}
		FaceInfo faceInfo = mFont.faceInfo;
		float fontScale = getFontScale(faceInfo);
		float ascent = faceInfo.ascentLine * fontScale;
		float descent = faceInfo.descentLine * fontScale;
		float lineAdvance = Mathf.Max(faceInfo.lineHeight * fontScale + mLineSpacing, 0.01f);
		float textHeight = Mathf.Max(ascent - descent, 0.0f) + Mathf.Max(0, mLineCount - 1) * lineAdvance;
		Rect rect = mRectTransform.rect;
		float firstBaseline = getBlockTop(rect, textHeight) - ascent;
		int end = Mathf.Min(glyphStart + glyphCount, mGlyphLayoutCount);
		for (int i = Mathf.Max(glyphStart, 0); i < end; ++i)
		{
			GlyphLayout layout = mGlyphLayouts[i];
			int lineIndex = Mathf.Clamp(layout.mLineIndex, 0, mLineCount - 1);
			float penX = getLineStartX(rect, mLineWidth[lineIndex]) + layout.mPenX;
			float baseline = firstBaseline - lineIndex * lineAdvance;
			addGlyph(builder, penX, baseline, layout.mCharacter, layout.mFont, layout.mGlyphScale, paddingPixels, layout.mRichColor,
				canvasWorldToLocal);
		}
	}
	protected void addGlyph(FastUIGeometryBuilder builder, float penX, float baseline, TMP_Character character, TMP_FontAsset sourceFont,
		float glyphScale, float paddingPixels, Color32 richColor, Matrix4x4 canvasWorldToLocal)
	{
		Glyph glyph = character.glyph;
		GlyphMetrics metrics = glyph.metrics;
		GlyphRect glyphRect = glyph.glyphRect;
		paddingPixels = Mathf.Max(paddingPixels, 0.0f);
		float paddingPosition = paddingPixels * glyphScale;
		float left = penX + metrics.horizontalBearingX * glyphScale - paddingPosition;
		float top = baseline + metrics.horizontalBearingY * glyphScale + paddingPosition;
		float right = left + metrics.width * glyphScale + paddingPosition * 2.0f;
		float bottom = top - metrics.height * glyphScale - paddingPosition * 2.0f;
		float atlasWidth = Mathf.Max(sourceFont != null ? sourceFont.atlasWidth : mFont.atlasWidth, 1);
		float atlasHeight = Mathf.Max(sourceFont != null ? sourceFont.atlasHeight : mFont.atlasHeight, 1);
		float uvLeft = (glyphRect.x - paddingPixels) / atlasWidth;
		float uvBottom = (glyphRect.y - paddingPixels) / atlasHeight;
		float uvRight = (glyphRect.x + glyphRect.width + paddingPixels) / atlasWidth;
		float uvTop = (glyphRect.y + glyphRect.height + paddingPixels) / atlasHeight;
		float sdfScale = getSDFScale(glyphScale);
		Vector3 bottomLeft = transformGeometryPoint(canvasWorldToLocal, new Vector3(left, bottom, 0.0f));
		Vector3 topLeft = transformGeometryPoint(canvasWorldToLocal, new Vector3(left, top, 0.0f));
		Vector3 topRight = transformGeometryPoint(canvasWorldToLocal, new Vector3(right, top, 0.0f));
		Vector3 bottomRight = transformGeometryPoint(canvasWorldToLocal, new Vector3(right, bottom, 0.0f));
		Vector4 bottomLeftUV0 = new(uvLeft, uvBottom, 0.0f, sdfScale);
		Vector4 topLeftUV0 = new(uvLeft, uvTop, 0.0f, sdfScale);
		Vector4 topRightUV0 = new(uvRight, uvTop, 0.0f, sdfScale);
		Vector4 bottomRightUV0 = new(uvRight, uvBottom, 0.0f, sdfScale);
		Vector2 bottomLeftUV2 = new(0.0f, 0.0f);
		Vector2 topLeftUV2 = new(0.0f, 1.0f);
		Vector2 topRightUV2 = new(1.0f, 1.0f);
		Vector2 bottomRightUV2 = new(1.0f, 0.0f);
		if (mHasRichColor)
		{
			builder.AddTMPQuad(bottomLeft, topLeft, topRight, bottomRight, bottomLeftUV0, topLeftUV0, topRightUV0, bottomRightUV0,
				bottomLeftUV2, topLeftUV2, topRightUV2, bottomRightUV2, richColor);
		}
		else
		{
			builder.AddTMPQuad(bottomLeft, topLeft, topRight, bottomRight, bottomLeftUV0, topLeftUV0, topRightUV0, bottomRightUV0,
				bottomLeftUV2, topLeftUV2, topRightUV2, bottomRightUV2);
		}
	}
	protected float getSDFScale(float glyphScale)
	{
		float textScaleY = mRectTransform != null ? Mathf.Abs(mRectTransform.lossyScale.y) : 1.0f;
		float canvasScaleY = mCanvas != null ? Mathf.Abs(mCanvas.transform.lossyScale.y) : 1.0f;
		if (canvasScaleY <= 0.000001f)
		{
			canvasScaleY = 1.0f;
		}
		return Mathf.Max(glyphScale * textScaleY / canvasScaleY, 0.000001f);
	}
	protected int getCodePoint(string text, int index, out uint unicode)
	{
		char first = text[index];
		if (char.IsHighSurrogate(first) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
		{
			unicode = (uint)char.ConvertToUtf32(first, text[index + 1]);
			return 2;
		}
		unicode = first;
		return 1;
	}
	protected void ensureColorStackCapacity(int required)
	{
		if (required <= mColorStack.Length)
		{
			return;
		}
		System.Array.Resize(ref mColorStack, Mathf.NextPowerOfTwo(Mathf.Max(required, 8)));
	}
	protected bool tryParseColorOpenTag(string text, int index, out Color32 color, out int tagLength)
	{
		color = default;
		tagLength = 0;
		const string prefix = "<color=#";
		if (!matchLiteralIgnoreCase(text, index, prefix))
		{
			return false;
		}
		int colorStart = index + prefix.Length;
		int end = colorStart;
		int maxEnd = Mathf.Min(text.Length, colorStart + 9);
		while (end < maxEnd && text[end] != '>')
		{
			++end;
		}
		if (end >= text.Length || text[end] != '>' || !tryParseHexColor(text, colorStart, end - colorStart, out color))
		{
			return false;
		}
		tagLength = end - index + 1;
		return true;
	}
	protected bool tryParseColorCloseTag(string text, int index, out int tagLength)
	{
		const string tag = "</color>";
		if (!matchLiteralIgnoreCase(text, index, tag))
		{
			tagLength = 0;
			return false;
		}
		tagLength = tag.Length;
		return true;
	}
	protected bool matchLiteralIgnoreCase(string text, int index, string literal)
	{
		if (index < 0 || index + literal.Length > text.Length)
		{
			return false;
		}
		for (int i = 0; i < literal.Length; ++i)
		{
			char a = text[index + i];
			char b = literal[i];
			if (a == b)
			{
				continue;
			}
			if (a >= 'A' && a <= 'Z')
			{
				a = (char)(a + ('a' - 'A'));
			}
			if (b >= 'A' && b <= 'Z')
			{
				b = (char)(b + ('a' - 'A'));
			}
			if (a != b)
			{
				return false;
			}
		}
		return true;
	}
	protected bool tryParseHexColor(string text, int start, int length, out Color32 color)
	{
		color = default;
		if (length != 3 && length != 4 && length != 6 && length != 8)
		{
			return false;
		}
		if (length <= 4)
		{
			if (!tryGetHex(text[start], out int r) || !tryGetHex(text[start + 1], out int g) || !tryGetHex(text[start + 2], out int b))
			{
				return false;
			}
			int a = 15;
			if (length == 4 && !tryGetHex(text[start + 3], out a))
			{
				return false;
			}
			color = new Color32((byte)(r * 17), (byte)(g * 17), (byte)(b * 17), (byte)(a * 17));
			return true;
		}
		if (!tryGetHexByte(text, start, out byte red) || !tryGetHexByte(text, start + 2, out byte green) ||
			!tryGetHexByte(text, start + 4, out byte blue))
		{
			return false;
		}
		byte alpha = 255;
		if (length == 8 && !tryGetHexByte(text, start + 6, out alpha))
		{
			return false;
		}
		color = new Color32(red, green, blue, alpha);
		return true;
	}
	protected bool tryGetHexByte(string text, int index, out byte value)
	{
		value = 0;
		if (!tryGetHex(text[index], out int high) || !tryGetHex(text[index + 1], out int low))
		{
			return false;
		}
		value = (byte)((high << 4) | low);
		return true;
	}
	protected bool tryGetHex(char value, out int result)
	{
		if (value >= '0' && value <= '9')
		{
			result = value - '0';
			return true;
		}
		if (value >= 'a' && value <= 'f')
		{
			result = value - 'a' + 10;
			return true;
		}
		if (value >= 'A' && value <= 'F')
		{
			result = value - 'A' + 10;
			return true;
		}
		result = 0;
		return false;
	}
	protected bool tryGetAtlasTexture(TMP_FontAsset font, int atlasIndex, out Texture texture)
	{
		texture = null;
		if (font == null || atlasIndex < 0)
		{
			return false;
		}
		Texture2D[] atlases = font.atlasTextures;
		if (atlases != null && atlasIndex < atlases.Length)
		{
			texture = atlases[atlasIndex];
		}
		if (texture == null && atlasIndex == 0)
		{
			texture = font.atlasTexture;
		}
		return texture != null;
	}
	protected Material getRunBaseMaterial(TMP_FontAsset font)
	{
		if (font == null)
		{
			return null;
		}
		return font == mFont ? mMaterial : font.material;
	}
	protected bool shouldUseAtlasRunElements()
	{
		if (mRenderRunCount <= 0)
		{
			return false;
		}
		if (mRenderRunCount != 1)
		{
			return true;
		}
		return mRunFonts[0] != mFont || mRunAtlasIndices[0] != 0 || mRunBaseMaterials[0] != mMaterial || mRunTextures[0] != mTexture;
	}
	protected bool shouldSyncRenderRunsImmediately()
	{
		return mAtlasRunElements.Count > 0 || fontMayUseMultipleRuns();
	}
	protected bool fontMayUseMultipleRuns()
	{
		if (mFont == null)
		{
			return false;
		}
		Texture2D[] atlases = mFont.atlasTextures;
		if (atlases != null && atlases.Length > 1)
		{
			return true;
		}
		var fallbackTable = mFont.fallbackFontAssetTable;
		return fallbackTable != null && fallbackTable.Count > 0;
	}
	protected void syncRenderRunElements()
	{
		int desiredCount = mUsingAtlasRunElements && mCanvas != null ? mRenderRunCount : 0;
		if (desiredCount <= 0)
		{
			destroyRenderRunElements();
			return;
		}
		ensureRunRoot();
		while (mAtlasRunElements.Count < desiredCount)
		{
			int index = mAtlasRunElements.Count;
			GameObject runObject = new("__FastTextRun" + index, typeof(RectTransform));
			runObject.hideFlags = HideFlags.HideAndDontSave;
			RectTransform runTransform = (RectTransform)runObject.transform;
			runTransform.SetParent(mAtlasRunRoot, false);
			setupStretchRect(runTransform);
			FastTextAtlasRun run = runObject.AddComponent<FastTextAtlasRun>();
			mAtlasRunElements.Add(run);
		}
		while (mAtlasRunElements.Count > desiredCount)
		{
			int last = mAtlasRunElements.Count - 1;
			FastTextAtlasRun run = mAtlasRunElements[last];
			mAtlasRunElements.RemoveAt(last);
			if (run != null)
			{
				run.releaseRenderSource();
				run.gameObject.SetActive(false);
				destroyObject(run.gameObject);
			}
		}
		for (int i = 0; i < desiredCount; ++i)
		{
			FastTextAtlasRun run = mAtlasRunElements[i];
			if (run == null)
			{
				continue;
			}
			run.gameObject.name = "__FastTextRun" + i;
			run.setOwnerAndRun(this, i);
			run.setRenderSource(mRunBaseMaterials[i], mRunTextures[i]);
			run.syncOwnerColor(mColor);
			run.cull(mCull);
			run.markRunGeometryDirty();
		}
	}
	protected void ensureRunRoot()
	{
		if (mAtlasRunRoot != null)
		{
			return;
		}
		GameObject rootObject = new("__FastTextRuns", typeof(RectTransform));
		rootObject.hideFlags = HideFlags.HideAndDontSave;
		mAtlasRunRoot = (RectTransform)rootObject.transform;
		mAtlasRunRoot.SetParent(mRectTransform, false);
		mAtlasRunRoot.SetSiblingIndex(0);
		setupStretchRect(mAtlasRunRoot);
	}
	protected void setupStretchRect(RectTransform rectTransform)
	{
		Vector2 pivot = mRectTransform != null ? mRectTransform.pivot : new Vector2(0.5f, 0.5f);
		Vector2 size = mRectTransform != null ? mRectTransform.rect.size : Vector2.zero;
		rectTransform.anchorMin = pivot;
		rectTransform.anchorMax = pivot;
		rectTransform.pivot = pivot;
		rectTransform.sizeDelta = size;
		rectTransform.anchoredPosition = Vector2.zero;
		rectTransform.localPosition = Vector3.zero;
		rectTransform.localRotation = Quaternion.identity;
		rectTransform.localScale = Vector3.one;
	}
	protected void syncRunRectTransforms()
	{
		if (mAtlasRunRoot != null)
		{
			setupStretchRect(mAtlasRunRoot);
		}
		for (int i = 0; i < mAtlasRunElements.Count; ++i)
		{
			FastTextAtlasRun run = mAtlasRunElements[i];
			if (run != null)
			{
				setupStretchRect(run.getRectTransform());
			}
		}
	}
	protected void destroyRenderRunElements()
	{
		for (int i = 0; i < mAtlasRunElements.Count; ++i)
		{
			FastTextAtlasRun run = mAtlasRunElements[i];
			if (run != null)
			{
				run.releaseRenderSource();
				run.gameObject.SetActive(false);
			}
		}
		mAtlasRunElements.Clear();
		if (mAtlasRunRoot != null)
		{
			GameObject root = mAtlasRunRoot.gameObject;
			mAtlasRunRoot = null;
			root.SetActive(false);
			destroyObject(root);
		}
	}
	protected void destroyObject(Object target)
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
	protected void syncRunColors()
	{
		for (int i = 0; i < mAtlasRunElements.Count; ++i)
		{
			FastTextAtlasRun run = mAtlasRunElements[i];
			if (run != null)
			{
				run.syncOwnerColor(mColor);
			}
		}
	}
	protected void markRunGeometryDirty()
	{
		for (int i = 0; i < mAtlasRunElements.Count; ++i)
		{
			FastTextAtlasRun run = mAtlasRunElements[i];
			if (run != null)
			{
				run.markRunGeometryDirty();
			}
		}
	}
	protected void refreshMaterialVariants()
	{
		FastUITextMaterialVariantCache.refresh(mMaterial);
		for (int i = 0; i < mRenderRunCount; ++i)
		{
			Material baseMaterial = mRunBaseMaterials[i];
			if (baseMaterial != null && baseMaterial != mMaterial)
			{
				FastUITextMaterialVariantCache.refresh(baseMaterial);
			}
		}
	}
	protected void syncFontRenderData(bool notify)
	{
		Material fontMaterial = mFont != null ? mFont.material : null;
		if (!mMaterialOverride || mMaterial == null || mMaterial == mLastFontMaterial)
		{
			mMaterialOverride = false;
			mMaterial = fontMaterial;
		}
		Texture texture = getMaterialTexture(mMaterial);
		if (texture == null && mFont != null)
		{
			texture = mFont.atlasTexture;
		}
		bool batchChanged = mTexture != texture || mLastFontMaterial != fontMaterial;
		mTexture = texture;
		mLastFontMaterial = fontMaterial;
		refreshMaterialPadding();
		if (notify && batchChanged)
		{
			mCanvas?.notifyElementBatchChanged(this);
		}
	}
	protected Texture getMaterialTexture(Material material)
	{
		return material != null ? material.mainTexture : null;
	}
	protected void refreshMaterialPadding()
	{
		mMaterialPadding = mMaterial != null ? Mathf.Max(ShaderUtilities.GetPadding(mMaterial, false, false), 0.0f) : 0.0f;
	}

}
