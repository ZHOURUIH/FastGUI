using TMPro;
using System.Collections.Generic;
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
public class FastText : FastUIRenderElement
{
	protected sealed class SharedAsciiCharacterCache
	{
		public int mCharacterCount;
		public TMP_Character[] mCharacters;
	}
	protected static readonly TMP_Character[] EMPTY_ASCII_CHARACTER_CACHE = new TMP_Character[128];
	protected static readonly Dictionary<TMP_FontAsset, SharedAsciiCharacterCache> SHARED_ASCII_CHARACTER_CACHE = new();
	protected struct LineLayout
	{
		public int mStart;
		public int mEnd;
		public float mWidth;
	}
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
	protected struct RenderRunLayout
	{
		public TMP_FontAsset mFont;
		public int mAtlasIndex;
		public int mGlyphStart;
		public int mGlyphCount;
		public Material mBaseMaterial;
		public Texture mTexture;
		public float mPadding;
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
	protected Texture mRenderTexture;
	protected Material mLastFontMaterial;
	protected bool mMaterialOverride;
	protected float mMaterialPadding;
	protected TMP_Character[] mAsciiCharacterCache = EMPTY_ASCII_CHARACTER_CACHE;
	protected LineLayout mFirstLine;
	protected LineLayout[] mExtraLines;
	protected Color32[] mColorStack;
	protected int mLineCount;
	protected int mVisibleGlyphCount;
	protected int mMissingGlyphCount;
	protected int mUnsupportedAtlasGlyphCount;
	protected int mRichColorTagCount;
	protected bool mHasRichColor;
	protected float mPreferredWidth;
	protected float mPreferredHeight;
	protected bool mLayoutDirty = true;
	protected GlyphLayout[] mGlyphLayouts;
	// 无Canvas/尚未注册时使用的本地Fallback缓存；生产Canvas路径直接写Persistent Glyph ECS。
	protected FastUITextSimpleGlyphData_ECSList mSimpleGlyphECS;
	protected FastUITextSimpleGlyphData_ECSList mSimpleGlyphDataECS;
	protected int mSimpleGlyphDataStart;
	protected int mGlyphLayoutCount;
	protected RenderRunLayout mFirstRun;
	protected RenderRunLayout[] mExtraRuns;
	protected int mRenderRunCount;
	protected int mFallbackGlyphCount;
	protected int mMultiAtlasGlyphCount;
	protected TMP_FontAsset[] mFallbackSearchPath;
	protected System.Collections.Generic.List<FastTextAtlasRun> mAtlasRunElements;
	protected RectTransform mAtlasRunRoot;
	protected bool mUsingAtlasRunElements;
	protected bool mSimpleSingleLinePrimaryLayout;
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
	public override Texture getRenderTexture() { return mRenderTexture != null ? mRenderTexture : Texture2D.whiteTexture; }
	public override bool requiresTMPVertexLayout() { return true; }
	public override int getSOACompatibilityID() { return FastUIRenderSOACompatibility.Text; }
	// 不在Dirty入口调用hasRichColor()，否则setText/setFontSize每次都会同步触发ensureLayout。
	// mHasRichColor只会在Layout重建后变化，而所有会改变它的操作本身都会产生Geometry Dirty。
	public override bool requiresGeometryRebuildForColor() { return mHasRichColor; }
	public override bool geometryControlsVertexColor() { return mHasRichColor; }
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
		if (mMaterial == effectiveMaterial && mRenderTexture == texture)
		{
			refreshMaterialPadding();
			refreshMaterialVariants();
			return;
		}
		mMaterial = effectiveMaterial;
		mRenderTexture = texture;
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
		if (mAtlasRunElements != null)
		{
			for (int i = 0; i < mAtlasRunElements.Count; ++i)
			{
				FastTextAtlasRun run = mAtlasRunElements[i];
				if (run != null)
				{
					run.cull(cullValue);
				}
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
		// Simple Glyph缓存包含Padding/SDF相关的预计算结果，材质属性变化必须使Layout缓存失效。
		mLayoutDirty = true;
		markTextGeometryDirty();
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
		return getLineStartValue(lineIndex);
	}
	public int getLineEndStringIndex(int lineIndex)
	{
		ensureLayout();
		if (mLineCount <= 0)
		{
			return 0;
		}
		lineIndex = Mathf.Clamp(lineIndex, 0, mLineCount - 1);
		return getLineEndValue(lineIndex);
	}
	public float getLineWidth(int lineIndex)
	{
		ensureLayout();
		if (mLineCount <= 0)
		{
			return 0.0f;
		}
		lineIndex = Mathf.Clamp(lineIndex, 0, mLineCount - 1);
		return getLineWidthValue(lineIndex);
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
			if (stringIndex >= getLineStartValue(i))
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
		int lineStart = getLineStartValue(lineIndex);
		int lineEnd = getLineEndValue(lineIndex);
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
		float padding = mRenderRunCount > 0 ? getRenderRunLayout(0).mPadding : mMaterialPadding;
		buildGlyphRange(0, mGlyphLayoutCount, padding, builder, canvasWorldToLocal);
	}
	public void buildRenderRunGeometry(int runIndex, FastUIGeometryBuilder builder, Matrix4x4 canvasWorldToLocal)
	{
		ensureLayout();
		if (builder == null || runIndex < 0 || runIndex >= mRenderRunCount)
		{
			return;
		}
		RenderRunLayout run = getRenderRunLayout(runIndex);
		buildGlyphRange(run.mGlyphStart, run.mGlyphCount, run.mPadding, builder, canvasWorldToLocal);
	}
	protected override void Awake()
	{
		mFontSize = Mathf.Max(mFontSize, 0.01f);
		bool cloneDataApplied = FastUICloneUtility.tryApplyTextCloneData(this);
		if (!cloneDataApplied && (mFont != null || mMaterial != null))
		{
			Material fontMaterial = mFont != null ? mFont.material : null;
			mMaterialOverride = mMaterial != null && mMaterial != fontMaterial;
			mLastFontMaterial = fontMaterial;
			refreshCharacterCache();
			syncFontRenderData(false);
		}
		base.Awake();
		// 单Atlas文本不在Awake提前做一次“未注册Canvas”的Layout。
		// Register后第一次Canvas Dirty会直接写Persistent Glyph ECS，避免Prefab Instantiate阶段先建本地Glyph、FirstFlush再重建一次。
		if (fontMayUseMultipleRuns())
		{
			ensureLayout();
			syncRenderRunElements();
		}
	}
	protected override void OnEnable()
	{
		base.OnEnable();
		if ((mAtlasRunElements != null && mAtlasRunElements.Count > 0) || fontMayUseMultipleRuns())
		{
			ensureLayout();
			syncRenderRunElements();
		}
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
		mSimpleGlyphECS?.Dispose();
		mSimpleGlyphECS = null;
		base.OnDestroy();
	}
	protected void setLayoutDirty()
	{
		bool wasDirty = mLayoutDirty;
		mLayoutDirty = true;
		// 同一帧连续修改Text/FontSize/Wrap/Alignment时，只需要第一次进入Canvas Dirty队列。
		// Initial Register已经主动排入Text Dirty，因此新建Text从一开始就天然处于Coalesced状态。
		if (!wasDirty)
		{
			markTextGeometryDirty();
			markRunGeometryDirty();
		}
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
		mCanvas?.syncTextLayoutRuntimeMetadata(this);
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
		mSimpleSingleLinePrimaryLayout = false;
		mSimpleGlyphDataECS = null;
		mSimpleGlyphDataStart = 0;
		mCanvas?.setPersistentTextGlyphCount(this, 0);
		if (mFont == null || string.IsNullOrEmpty(mText))
		{
			return;
		}
		if (tryRebuildSimpleSingleLinePrimaryLayout())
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
			else if (tryGetLayoutCharacter(unicode, true, out character, out sourceFont))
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
	protected bool tryRebuildSimpleSingleLinePrimaryLayout()
	{
		if (mWordWrap || mFont == null || string.IsNullOrEmpty(mText))
		{
			return false;
		}
		if (!tryGetAtlasTexture(mFont, 0, out Texture atlasTexture) || atlasTexture != mRenderTexture)
		{
			return false;
		}
		for (int i = 0; i < mText.Length; ++i)
		{
			char value = mText[i];
			if (value >= mAsciiCharacterCache.Length || value == '\r' || value == '\n' || value == '\t' || (mRichText && value == '<'))
			{
				return false;
			}
			TMP_Character character = mAsciiCharacterCache[value];
			if (character == null || character.glyph == null || character.glyph.atlasIndex != 0)
			{
				return false;
			}
		}
		FaceInfo faceInfo = mFont.faceInfo;
		float fontScale = getFontScale(faceInfo);
		float lineWidth = 0.0f;
		float paddingPixels = Mathf.Max(mMaterialPadding, 0.0f);
		float invAtlasWidth = 1.0f / Mathf.Max(mFont.atlasWidth, 1);
		float invAtlasHeight = 1.0f / Mathf.Max(mFont.atlasHeight, 1);
		float sdfScaleFactor = getSDFScaleFactor();
		acquireSimpleGlyphWriteTarget(mText.Length, out FastUITextSimpleGlyphData_ECSList glyphData, out int glyphDataStart);
		var penXColumn = glyphData.getPenXColumn();
		var leftOffsetColumn = glyphData.getLeftOffsetColumn();
		var topOffsetColumn = glyphData.getTopOffsetColumn();
		var rightOffsetColumn = glyphData.getRightOffsetColumn();
		var bottomOffsetColumn = glyphData.getBottomOffsetColumn();
		var uvLeftColumn = glyphData.getUVLeftColumn();
		var uvBottomColumn = glyphData.getUVBottomColumn();
		var uvRightColumn = glyphData.getUVRightColumn();
		var uvTopColumn = glyphData.getUVTopColumn();
		var sdfScaleColumn = glyphData.getSDFScaleColumn();
		for (int i = 0; i < mText.Length; ++i)
		{
			TMP_Character character = mAsciiCharacterCache[mText[i]];
			Glyph glyph = character.glyph;
			float glyphScale = getGlyphScale(character, glyph, fontScale);
			float glyphPenX = lineWidth;
			GlyphMetrics metrics = glyph.metrics;
			lineWidth += metrics.horizontalAdvance * glyphScale + mCharacterSpacing;
			if (metrics.width <= 0.0f || metrics.height <= 0.0f)
			{
				continue;
			}
			GlyphRect glyphRect = glyph.glyphRect;
			float paddingPosition = paddingPixels * glyphScale;
			float leftOffset = metrics.horizontalBearingX * glyphScale - paddingPosition;
			float topOffset = metrics.horizontalBearingY * glyphScale + paddingPosition;
			int glyphIndex = glyphDataStart + mGlyphLayoutCount++;
			penXColumn[glyphIndex] = glyphPenX;
			leftOffsetColumn[glyphIndex] = leftOffset;
			topOffsetColumn[glyphIndex] = topOffset;
			rightOffsetColumn[glyphIndex] = leftOffset + metrics.width * glyphScale + paddingPosition * 2.0f;
			bottomOffsetColumn[glyphIndex] = topOffset - metrics.height * glyphScale - paddingPosition * 2.0f;
			uvLeftColumn[glyphIndex] = (glyphRect.x - paddingPixels) * invAtlasWidth;
			uvBottomColumn[glyphIndex] = (glyphRect.y - paddingPixels) * invAtlasHeight;
			uvRightColumn[glyphIndex] = (glyphRect.x + glyphRect.width + paddingPixels) * invAtlasWidth;
			uvTopColumn[glyphIndex] = (glyphRect.y + glyphRect.height + paddingPixels) * invAtlasHeight;
			sdfScaleColumn[glyphIndex] = Mathf.Max(glyphScale * sdfScaleFactor, 0.000001f);
			++mVisibleGlyphCount;
		}
		float width = trimEndSpacing(lineWidth, mText.Length > 0);
		addLine(0, mText.Length, width);
		mPreferredWidth = width;
		mPreferredHeight = Mathf.Max((faceInfo.ascentLine - faceInfo.descentLine) * fontScale, 0.0f);
		if (mGlyphLayoutCount > 0)
		{
			mRenderRunCount = 1;
			mFirstRun = new RenderRunLayout
			{
				mFont = mFont,
				mAtlasIndex = 0,
				mGlyphStart = 0,
				mGlyphCount = mGlyphLayoutCount,
				mBaseMaterial = mMaterial,
				mTexture = atlasTexture,
				mPadding = mMaterialPadding,
			};
		}
		mSimpleGlyphDataECS = glyphData;
		mSimpleGlyphDataStart = glyphDataStart;
		mCanvas?.setPersistentTextGlyphCount(this, mGlyphLayoutCount);
		mSimpleSingleLinePrimaryLayout = true;
		return true;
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
			RenderRunLayout lastRun = getRenderRunLayout(last);
			if (lastRun.mFont == font && lastRun.mAtlasIndex == atlasIndex)
			{
				++lastRun.mGlyphCount;
				setRenderRunLayout(last, lastRun);
				return;
			}
		}
		int runIndex = mRenderRunCount++;
		Material material = getRunBaseMaterial(font);
		setRenderRunLayout(runIndex, new RenderRunLayout
		{
			mFont = font,
			mAtlasIndex = atlasIndex,
			mGlyphStart = glyphIndex,
			mGlyphCount = 1,
			mBaseMaterial = material,
			mTexture = atlasTexture,
			mPadding = material != null ? Mathf.Max(ShaderUtilities.GetPadding(material, false, false), 0.0f) : 0.0f,
		});
	}
	protected void ensureSimpleGlyphECSCount(int required)
	{
		if (mSimpleGlyphECS == null)
		{
			mSimpleGlyphECS = new FastUITextSimpleGlyphData_ECSList(Mathf.NextPowerOfTwo(Mathf.Max(required, 16)));
		}
		while (mSimpleGlyphECS.Count < required)
		{
			mSimpleGlyphECS.Add(default);
		}
	}
	protected void acquireSimpleGlyphWriteTarget(int required, out FastUITextSimpleGlyphData_ECSList glyphData, out int glyphStart)
	{
		if (mCanvas != null && mCanvas.tryAcquirePersistentTextGlyphRange(this, required, out glyphData, out glyphStart))
		{
			return;
		}
		ensureSimpleGlyphECSCount(required);
		glyphData = mSimpleGlyphECS;
		glyphStart = 0;
	}
	protected bool tryGetSimpleGlyphReadTarget(out FastUITextSimpleGlyphData_ECSList glyphData, out int glyphStart)
	{
		glyphData = mSimpleGlyphDataECS;
		glyphStart = mSimpleGlyphDataStart;
		return glyphData != null;
	}
	protected int getSimpleGlyphSlotCapacity(int glyphCount)
	{
		int canvasCapacity = mCanvas != null ? mCanvas.getPersistentTextGlyphCapacity(this) : 0;
		return canvasCapacity > 0 ? canvasCapacity : Mathf.NextPowerOfTwo(Mathf.Max(glyphCount, 4));
	}
	protected void markTextGeometryDirty()
	{
		if (mCanvas != null)
		{
			mCanvas.markTextElementGeometryDirty(this);
		}
	}
	// Canvas分配/复用VertexSlot后让下一次Layout直接绑定Persistent Glyph Range。
	public void notifyPersistentGlyphCacheAvailable()
	{
		mLayoutDirty = true;
		mSimpleGlyphDataECS = null;
		mSimpleGlyphDataStart = 0;
	}
	protected void ensureGlyphLayoutCapacity(int required)
	{
		if (mGlyphLayouts != null && required <= mGlyphLayouts.Length)
		{
			return;
		}
		System.Array.Resize(ref mGlyphLayouts, Mathf.NextPowerOfTwo(Mathf.Max(required, 16)));
	}
	protected void ensureRenderRunCapacity(int required)
	{
		int extraRequired = required - 1;
		if (extraRequired <= 0 || (mExtraRuns != null && extraRequired <= mExtraRuns.Length))
		{
			return;
		}
		System.Array.Resize(ref mExtraRuns, Mathf.NextPowerOfTwo(Mathf.Max(extraRequired, 2)));
	}
	protected RenderRunLayout getRenderRunLayout(int index) { return index == 0 ? mFirstRun : mExtraRuns[index - 1]; }
	protected void setRenderRunLayout(int index, RenderRunLayout run)
	{
		if (index == 0)
		{
			mFirstRun = run;
			return;
		}
		ensureRenderRunCapacity(index + 1);
		mExtraRuns[index - 1] = run;
	}
	protected void addLine(int start, int end, float width)
	{
		LineLayout line = new()
		{
			mStart = start,
			mEnd = end,
			mWidth = Mathf.Max(width, 0.0f),
		};
		if (mLineCount == 0)
		{
			mFirstLine = line;
		}
		else
		{
			ensureLineCapacity(mLineCount + 1);
			mExtraLines[mLineCount - 1] = line;
		}
		++mLineCount;
	}
	protected void ensureLineCapacity(int required)
	{
		int extraRequired = required - 1;
		if (extraRequired <= 0 || (mExtraLines != null && extraRequired <= mExtraLines.Length))
		{
			return;
		}
		System.Array.Resize(ref mExtraLines, Mathf.NextPowerOfTwo(Mathf.Max(extraRequired, 4)));
	}
	protected LineLayout getLineLayout(int index) { return index == 0 ? mFirstLine : mExtraLines[index - 1]; }
	protected int getLineStartValue(int index) { return index == 0 ? mFirstLine.mStart : mExtraLines[index - 1].mStart; }
	protected int getLineEndValue(int index) { return index == 0 ? mFirstLine.mEnd : mExtraLines[index - 1].mEnd; }
	protected float getLineWidthValue(int index) { return index == 0 ? mFirstLine.mWidth : mExtraLines[index - 1].mWidth; }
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
	protected bool tryGetLayoutCharacter(uint unicode, bool countMissing, out TMP_Character character, out TMP_FontAsset sourceFont)
	{
		if (mFont != null && unicode < mAsciiCharacterCache.Length)
		{
			character = mAsciiCharacterCache[unicode];
			if (character != null)
			{
				sourceFont = mFont;
				return true;
			}
		}
		return tryGetCharacter(unicode, countMissing, out character, out sourceFont);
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
		if (mFallbackSearchPath != null && required <= mFallbackSearchPath.Length)
		{
			return;
		}
		System.Array.Resize(ref mFallbackSearchPath, Mathf.NextPowerOfTwo(Mathf.Max(required, 16)));
	}
	public FastUITextCloneFontData createCloneFontData()
	{
		Material sourceMaterial = mMaterial;
		Material fontMaterial = mFont != null ? mFont.material : null;
		bool materialOverride = sourceMaterial != null && sourceMaterial != fontMaterial;
		Material effectiveMaterial = materialOverride ? sourceMaterial : fontMaterial;
		Texture texture = getMaterialTexture(effectiveMaterial);
		if (texture == null && mFont != null)
		{
			texture = mFont.atlasTexture;
		}
		float padding = effectiveMaterial != null ? Mathf.Max(ShaderUtilities.GetPadding(effectiveMaterial, false, false), 0.0f) : 0.0f;
		return new FastUITextCloneFontData(mFont, sourceMaterial, effectiveMaterial, texture, fontMaterial, materialOverride, padding, getAsciiCharacterCache(mFont));
	}
	public bool applyCloneFontData(FastUITextCloneFontData data)
	{
		if (data.mFont != mFont || data.mSourceMaterial != mMaterial)
		{
			return false;
		}
		mMaterial = data.mEffectiveMaterial;
		mRenderTexture = data.mRenderTexture;
		mLastFontMaterial = data.mLastFontMaterial;
		mMaterialOverride = data.mMaterialOverride;
		mMaterialPadding = data.mMaterialPadding;
		mAsciiCharacterCache = data.mAsciiCharacterCache ?? EMPTY_ASCII_CHARACTER_CACHE;
		return true;
	}
	protected void refreshCharacterCache() { mAsciiCharacterCache = getAsciiCharacterCache(mFont); }
	protected static TMP_Character[] getAsciiCharacterCache(TMP_FontAsset font)
	{
		if (font == null)
		{
			return EMPTY_ASCII_CHARACTER_CACHE;
		}
		var table = font.characterLookupTable;
		int characterCount = table != null ? table.Count : 0;
		if (SHARED_ASCII_CHARACTER_CACHE.TryGetValue(font, out SharedAsciiCharacterCache shared) &&
			shared != null && shared.mCharacterCount == characterCount && shared.mCharacters != null)
		{
			return shared.mCharacters;
		}
		TMP_Character[] characters = new TMP_Character[128];
		if (table != null)
		{
			for (int i = 0; i < characters.Length; ++i)
			{
				table.TryGetValue((uint)i, out characters[i]);
			}
		}
		SHARED_ASCII_CHARACTER_CACHE[font] = new SharedAsciiCharacterCache
		{
			mCharacterCount = characterCount,
			mCharacters = characters,
		};
		return characters;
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
		int lineStart = getLineStartValue(lineIndex);
		int lineEnd = getLineEndValue(lineIndex);
		stringIndex = normalizeStringIndex(stringIndex);
		float startX = getLineStartX(rect, getLineWidthValue(lineIndex));
		if (stringIndex <= lineStart)
		{
			return startX;
		}
		if (stringIndex >= lineEnd)
		{
			return startX + getLineWidthValue(lineIndex);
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
		int lineStart = getLineStartValue(lineIndex);
		int lineEnd = getLineEndValue(lineIndex);
		Rect rect = mRectTransform.rect;
		float penX = getLineStartX(rect, getLineWidthValue(lineIndex));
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
		if (mSimpleSingleLinePrimaryLayout && glyphStart == 0 && glyphCount == mGlyphLayoutCount)
		{
			buildSimpleSingleLinePrimaryGlyphRange(paddingPixels, builder, canvasWorldToLocal);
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
		bool translationOnly = tryGetGeometryTranslation(out Vector3 translation);
		Matrix4x4 geometryMatrix = translationOnly ? Matrix4x4.identity : getGeometryLocalToCanvasMatrix(canvasWorldToLocal);
		float sdfScaleFactor = getSDFScaleFactor();
		int end = Mathf.Min(glyphStart + glyphCount, mGlyphLayoutCount);
		for (int i = Mathf.Max(glyphStart, 0); i < end; ++i)
		{
			GlyphLayout layout = mGlyphLayouts[i];
			int lineIndex = Mathf.Clamp(layout.mLineIndex, 0, mLineCount - 1);
			float penX = getLineStartX(rect, getLineWidthValue(lineIndex)) + layout.mPenX;
			float baseline = firstBaseline - lineIndex * lineAdvance;
			addGlyph(builder, penX, baseline, layout.mCharacter, layout.mFont, layout.mGlyphScale, paddingPixels, layout.mRichColor,
				translationOnly, translation, geometryMatrix, sdfScaleFactor);
		}
	}
	protected void buildSimpleSingleLinePrimaryGlyphRange(float paddingPixels, FastUIGeometryBuilder builder, Matrix4x4 canvasWorldToLocal)
	{
		FaceInfo faceInfo = mFont.faceInfo;
		float fontScale = getFontScale(faceInfo);
		float ascent = faceInfo.ascentLine * fontScale;
		float textHeight = Mathf.Max(ascent - faceInfo.descentLine * fontScale, 0.0f);
		Rect rect = mRectTransform.rect;
		float baseline = getBlockTop(rect, textHeight) - ascent;
		float lineStartX = getLineStartX(rect, getLineWidthValue(0));
		if (!tryGetSimpleGlyphReadTarget(out FastUITextSimpleGlyphData_ECSList glyphData, out int glyphDataStart))
		{
			return;
		}
		var penXColumn = glyphData.getPenXColumn();
		var leftOffsetColumn = glyphData.getLeftOffsetColumn();
		var topOffsetColumn = glyphData.getTopOffsetColumn();
		var rightOffsetColumn = glyphData.getRightOffsetColumn();
		var bottomOffsetColumn = glyphData.getBottomOffsetColumn();
		var uvLeftColumn = glyphData.getUVLeftColumn();
		var uvBottomColumn = glyphData.getUVBottomColumn();
		var uvRightColumn = glyphData.getUVRightColumn();
		var uvTopColumn = glyphData.getUVTopColumn();
		var sdfScaleColumn = glyphData.getSDFScaleColumn();
		if (tryGetGeometryTranslation(out Vector3 translation))
		{
			for (int i = 0; i < mGlyphLayoutCount; ++i)
			{
				int glyphIndex = glyphDataStart + i;
				addSimplePrimaryGlyphTranslation(builder, lineStartX + penXColumn[glyphIndex], baseline,
					leftOffsetColumn[glyphIndex], topOffsetColumn[glyphIndex], rightOffsetColumn[glyphIndex], bottomOffsetColumn[glyphIndex],
					uvLeftColumn[glyphIndex], uvBottomColumn[glyphIndex], uvRightColumn[glyphIndex], uvTopColumn[glyphIndex], sdfScaleColumn[glyphIndex], translation);
			}
			return;
		}
		Matrix4x4 geometryMatrix = getGeometryLocalToCanvasMatrix(canvasWorldToLocal);
		for (int i = 0; i < mGlyphLayoutCount; ++i)
		{
			int glyphIndex = glyphDataStart + i;
			addSimplePrimaryGlyphMatrix(builder, lineStartX + penXColumn[glyphIndex], baseline,
				leftOffsetColumn[glyphIndex], topOffsetColumn[glyphIndex], rightOffsetColumn[glyphIndex], bottomOffsetColumn[glyphIndex],
				uvLeftColumn[glyphIndex], uvBottomColumn[glyphIndex], uvRightColumn[glyphIndex], uvTopColumn[glyphIndex], sdfScaleColumn[glyphIndex], geometryMatrix);
		}
	}
	protected void addSimplePrimaryGlyphTranslation(FastUIGeometryBuilder builder, float penX, float baseline,
		float leftOffset, float topOffset, float rightOffset, float bottomOffset, float uvLeft, float uvBottom, float uvRight, float uvTop,
		float sdfScale, Vector3 translation)
	{
		float left = penX + leftOffset;
		float top = baseline + topOffset;
		float right = penX + rightOffset;
		float bottom = baseline + bottomOffset;
		Vector3 bottomLeft = new Vector3(left + translation.x, bottom + translation.y, translation.z);
		Vector3 topLeft = new Vector3(left + translation.x, top + translation.y, translation.z);
		Vector3 topRight = new Vector3(right + translation.x, top + translation.y, translation.z);
		Vector3 bottomRight = new Vector3(right + translation.x, bottom + translation.y, translation.z);
		builder.AddTMPQuad(bottomLeft, topLeft, topRight, bottomRight,
			new Vector4(uvLeft, uvBottom, 0.0f, sdfScale), new Vector4(uvLeft, uvTop, 0.0f, sdfScale),
			new Vector4(uvRight, uvTop, 0.0f, sdfScale), new Vector4(uvRight, uvBottom, 0.0f, sdfScale),
			new Vector2(0.0f, 0.0f), new Vector2(0.0f, 1.0f), new Vector2(1.0f, 1.0f), new Vector2(1.0f, 0.0f));
	}
	protected void addSimplePrimaryGlyphMatrix(FastUIGeometryBuilder builder, float penX, float baseline,
		float leftOffset, float topOffset, float rightOffset, float bottomOffset, float uvLeft, float uvBottom, float uvRight, float uvTop,
		float sdfScale, Matrix4x4 geometryMatrix)
	{
		float left = penX + leftOffset;
		float top = baseline + topOffset;
		float right = penX + rightOffset;
		float bottom = baseline + bottomOffset;
		Vector3 bottomLeft = geometryMatrix.MultiplyPoint3x4(new Vector3(left, bottom, 0.0f));
		Vector3 topLeft = geometryMatrix.MultiplyPoint3x4(new Vector3(left, top, 0.0f));
		Vector3 topRight = geometryMatrix.MultiplyPoint3x4(new Vector3(right, top, 0.0f));
		Vector3 bottomRight = geometryMatrix.MultiplyPoint3x4(new Vector3(right, bottom, 0.0f));
		builder.AddTMPQuad(bottomLeft, topLeft, topRight, bottomRight,
			new Vector4(uvLeft, uvBottom, 0.0f, sdfScale), new Vector4(uvLeft, uvTop, 0.0f, sdfScale),
			new Vector4(uvRight, uvTop, 0.0f, sdfScale), new Vector4(uvRight, uvBottom, 0.0f, sdfScale),
			new Vector2(0.0f, 0.0f), new Vector2(0.0f, 1.0f), new Vector2(1.0f, 1.0f), new Vector2(1.0f, 0.0f));
	}
	// 小批量保留直接路径，避免Canvas Batch固定开销。
	public bool tryRebuildSimplePrimaryGeometryDirect(FastUIMeshRenderer renderer, int slot, Matrix4x4 canvasWorldToLocal, Color32 color,
		out FastUIGeometryUpdateResult result, out int glyphCount)
	{
		result = default;
		glyphCount = 0;
		ensureInit();
		refreshLocalGeometryCache();
		syncLocalTransformCache();
		ensureLayout();
		if (!mSimpleSingleLinePrimaryLayout || mUsingAtlasRunElements || mHasRichColor || mFont == null || renderer == null ||
			!tryGetSimpleGlyphReadTarget(out FastUITextSimpleGlyphData_ECSList glyphData, out int glyphStart))
		{
			return false;
		}
		glyphCount = mGlyphLayoutCount;
		int glyphCapacity = getSimpleGlyphSlotCapacity(glyphCount);
		FaceInfo faceInfo = mFont.faceInfo;
		float fontScale = getFontScale(faceInfo);
		float ascent = faceInfo.ascentLine * fontScale;
		float textHeight = Mathf.Max(ascent - faceInfo.descentLine * fontScale, 0.0f);
		Rect rect = mRectTransform.rect;
		float baseline = getBlockTop(rect, textHeight) - ascent;
		float lineStartX = getLineStartX(rect, getLineWidthValue(0));
		bool translationOnly = tryGetGeometryTranslation(out Vector3 translation);
		Matrix4x4 geometryMatrix = translationOnly ? Matrix4x4.identity : getGeometryLocalToCanvasMatrix(canvasWorldToLocal);
		result = renderer.rebuildSimpleTMPTextSlot(slot, glyphData, glyphStart, glyphCount, glyphCapacity, lineStartX, baseline,
			translationOnly, translation, geometryMatrix, color);
		return true;
	}
	// Batch入口只生成轻量Text Work。
	// Glyph中间结果已经由Layout直接写入Canvas Persistent Glyph ECS，这里只引用稳定Glyph Range，不再做第二次Glyph复制。
	public bool tryAppendSimplePrimaryBatchGeometry(FastUITextBatchWorkData_ECSList workECS, FastUIMeshRenderer renderer, int slot,
		Color32 color, FastUIDirtyFlags flags, Matrix4x4 canvasWorldToLocal, out FastUIGeometryUpdateResult result, out int glyphCount,
		out bool writeUV, out bool writeColor)
	{
		result = default;
		glyphCount = 0;
		writeUV = false;
		writeColor = false;
		if (workECS == null || renderer == null || mCanvas == null)
		{
			return false;
		}
		ensureInit();
		refreshLocalGeometryCache();
		syncLocalTransformCache();
		ensureLayout();
		if (!mSimpleSingleLinePrimaryLayout || mUsingAtlasRunElements || mHasRichColor || mFont == null ||
			!mCanvas.tryGetPersistentTextGlyphRange(this, out FastUITextSimpleGlyphData_ECSList glyphData, out int glyphStart, out int persistentGlyphCount) ||
			glyphData == null || persistentGlyphCount != mGlyphLayoutCount)
		{
			return false;
		}
		glyphCount = persistentGlyphCount;
		int glyphCapacity = mCanvas.getPersistentTextGlyphCapacity(this);
		int previousActiveVertexCount = renderer.getSimpleTextActiveVertexCount(slot);
		result = renderer.prepareSimpleTMPTextSlot(slot, glyphCount, glyphCapacity);
		writeUV = (flags & (FastUIDirtyFlags.Geometry | FastUIDirtyFlags.UV)) != 0 ||
			result.mVertexRangeChanged || result.mIndexCountChanged || result.mIndexCapacityChanged;
		writeColor = (flags & FastUIDirtyFlags.Color) != 0 || glyphCount * 4 > previousActiveVertexCount ||
			result.mVertexRangeChanged || result.mIndexCountChanged || result.mIndexCapacityChanged;
		FaceInfo faceInfo = mFont.faceInfo;
		float fontScale = getFontScale(faceInfo);
		float ascent = faceInfo.ascentLine * fontScale;
		float textHeight = Mathf.Max(ascent - faceInfo.descentLine * fontScale, 0.0f);
		Rect rect = mRectTransform.rect;
		float baseline = getBlockTop(rect, textHeight) - ascent;
		float lineStartX = getLineStartX(rect, getLineWidthValue(0));
		// Persistent Glyph保存的是相对PenX的局部Offset；这里把Text对齐产生的lineStart/baseline合并进Affine Translation，
		// 第二阶段因此不用再读取Text对象或重复做Alignment计算。
		Matrix4x4 geometryMatrix = getGeometryLocalToCanvasMatrix(canvasWorldToLocal);
		float alignedM03 = geometryMatrix.m00 * lineStartX + geometryMatrix.m01 * baseline + geometryMatrix.m03;
		float alignedM13 = geometryMatrix.m10 * lineStartX + geometryMatrix.m11 * baseline + geometryMatrix.m13;
		float alignedM23 = geometryMatrix.m20 * lineStartX + geometryMatrix.m21 * baseline + geometryMatrix.m23;
		workECS.Add(new FastUITextBatchWorkData
		{
			mSlot = slot,
			mVertexStart = result.mVertexStart,
			mGlyphStart = glyphStart,
			mGlyphCount = glyphCount,
			mM00 = geometryMatrix.m00,
			mM01 = geometryMatrix.m01,
			mM03 = alignedM03,
			mM10 = geometryMatrix.m10,
			mM11 = geometryMatrix.m11,
			mM13 = alignedM13,
			mM20 = geometryMatrix.m20,
			mM21 = geometryMatrix.m21,
			mM23 = alignedM23,
			mColor = color,
			mWriteUV = writeUV ? 1 : 0,
			mWriteColor = writeColor ? 1 : 0,
		});
		return true;
	}
	protected void addGlyph(FastUIGeometryBuilder builder, float penX, float baseline, TMP_Character character, TMP_FontAsset sourceFont,
		float glyphScale, float paddingPixels, Color32 richColor, bool translationOnly, Vector3 translation, Matrix4x4 geometryMatrix,
		float sdfScaleFactor)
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
		float sdfScale = Mathf.Max(glyphScale * sdfScaleFactor, 0.000001f);
		Vector3 bottomLeft;
		Vector3 topLeft;
		Vector3 topRight;
		Vector3 bottomRight;
		if (translationOnly)
		{
			bottomLeft = new Vector3(left, bottom, 0.0f) + translation;
			topLeft = new Vector3(left, top, 0.0f) + translation;
			topRight = new Vector3(right, top, 0.0f) + translation;
			bottomRight = new Vector3(right, bottom, 0.0f) + translation;
		}
		else
		{
			bottomLeft = geometryMatrix.MultiplyPoint3x4(new Vector3(left, bottom, 0.0f));
			topLeft = geometryMatrix.MultiplyPoint3x4(new Vector3(left, top, 0.0f));
			topRight = geometryMatrix.MultiplyPoint3x4(new Vector3(right, top, 0.0f));
			bottomRight = geometryMatrix.MultiplyPoint3x4(new Vector3(right, bottom, 0.0f));
		}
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
	protected float getSDFScaleFactor()
	{
		float textScaleY = mRectTransform != null ? Mathf.Abs(mRectTransform.lossyScale.y) : 1.0f;
		float canvasScaleY = mCanvas != null ? Mathf.Abs(mCanvas.transform.lossyScale.y) : 1.0f;
		if (canvasScaleY <= 0.000001f)
		{
			canvasScaleY = 1.0f;
		}
		return textScaleY / canvasScaleY;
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
		if (mColorStack != null && required <= mColorStack.Length)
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
		RenderRunLayout run = mFirstRun;
		return run.mFont != mFont || run.mAtlasIndex != 0 || run.mBaseMaterial != mMaterial || run.mTexture != mRenderTexture;
	}
	protected bool shouldSyncRenderRunsImmediately() { return (mAtlasRunElements != null && mAtlasRunElements.Count > 0) || fontMayUseMultipleRuns(); }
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
		mAtlasRunElements ??= new System.Collections.Generic.List<FastTextAtlasRun>(Mathf.Max(desiredCount, 1));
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
			RenderRunLayout runLayout = getRenderRunLayout(i);
			run.setRenderSource(runLayout.mBaseMaterial, runLayout.mTexture);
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
		if (mAtlasRunElements == null)
		{
			return;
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
		if (mAtlasRunElements != null)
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
		}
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
		if (mAtlasRunElements == null)
		{
			return;
		}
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
		if (mAtlasRunElements == null)
		{
			return;
		}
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
			Material baseMaterial = getRenderRunLayout(i).mBaseMaterial;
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
		bool batchChanged = mRenderTexture != texture || mLastFontMaterial != fontMaterial;
		mRenderTexture = texture;
		mLastFontMaterial = fontMaterial;
		refreshMaterialPadding();
		if (notify && batchChanged)
		{
			mCanvas?.notifyElementBatchChanged(this);
		}
	}
	protected Texture getMaterialTexture(Material material) { return material != null ? material.mainTexture : null; }
	protected void refreshMaterialPadding()
	{
		mMaterialPadding = mMaterial != null ? Mathf.Max(ShaderUtilities.GetPadding(mMaterial, false, false), 0.0f) : 0.0f;
	}

}
