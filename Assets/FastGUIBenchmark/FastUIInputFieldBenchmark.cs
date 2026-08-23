using System.Diagnostics;
using System.Globalization;
using System.Text;
using TMPro;
using UnityEngine;

public static class FastUIInputFieldBenchmark
{
	public static string run(FastCanvas canvas, TMP_FontAsset font)
	{
		StringBuilder builder = new();
		builder.AppendLine("================ V52 FastInputField TMP Text Validation ==================================================");
		if (canvas == null)
		{
			builder.AppendLine("[V52 FastInputField Assert] Setup:False | Reason:FastCanvas为空");
			return builder.ToString();
		}
		if (font == null)
		{
			builder.AppendLine("[V52 FastInputField Assert] Setup:False | Reason:TMP_FontAsset为空");
			return builder.ToString();
		}
		GameObject root = null;
		try
		{
			root = new GameObject("V52FastInputFieldBenchmark", typeof(RectTransform));
			RectTransform rootRect = (RectTransform)root.transform;
			rootRect.SetParent(canvas.transform, false);
			rootRect.anchorMin = new Vector2(0.5f, 0.5f);
			rootRect.anchorMax = new Vector2(0.5f, 0.5f);
			rootRect.pivot = new Vector2(0.5f, 0.5f);
			rootRect.sizeDelta = new Vector2(320.0f, 120.0f);
			FastInputField input = root.AddComponent<FastInputField>();
			input.setFont(font);
			input.setFontSize(36.0f);
			input.setLineType(FastInputFieldLineType.SingleLine);
			input.setContentType(FastInputFieldContentType.Standard);
			input.setTextWithoutNotify(string.Empty);
			int valueChangedCount = 0;
			input.getOnValueChanged().AddListener(_ => ++valueChangedCount);
			input.activateInputField();
			int valueChangedBeforeInsert = valueChangedCount;
			input.insert("ABC");
			bool basic = input.getText() == "ABC" && input.getCaretPosition() == 3;
			bool batchNotify = valueChangedCount == valueChangedBeforeInsert + 1;
			input.setTextWithoutNotify("ABCDE");
			input.setSelection(1, 4);
			input.insert('X');
			bool selection = input.getText() == "AXE" && !input.hasSelection() && input.getCaretPosition() == 2;
			input.setTextWithoutNotify("ABCDE");
			input.setCaretPosition(3);
			bool backspace = input.backspace() && input.getText() == "ABDE" && input.getCaretPosition() == 2;
			bool deleteForward = input.deleteForward() && input.getText() == "ABE" && input.getCaretPosition() == 2;
			bool delete = backspace && deleteForward;
			input.setCharacterLimit(4);
			input.setTextWithoutNotify(string.Empty);
			input.setCaretPosition(0);
			input.insert("12345");
			bool characterLimit = input.getText() == "1234";
			input.setCharacterLimit(0);
			input.setContentType(FastInputFieldContentType.IntegerNumber);
			input.setTextWithoutNotify(string.Empty);
			input.setCaretPosition(0);
			input.insert("-12a3-");
			bool integer = input.getText() == "-123" && input.getLineType() == FastInputFieldLineType.SingleLine;
			input.setTextWithoutNotify("123");
			input.setSelection(1, 2);
			bool invalidRejected = !input.insert('a');
			bool invalidKeepsSelection = invalidRejected && input.getText() == "123" && input.getSelectionStart() == 1 && input.getSelectionEnd() == 2;
			input.setContentType(FastInputFieldContentType.DecimalNumber);
			input.setTextWithoutNotify(string.Empty);
			input.setCaretPosition(0);
			char separator = getDecimalSeparator();
			input.insert("12" + separator + "3" + separator + "4");
			bool decimalNumber = input.getText() == "12" + separator + "34";
			input.setCharacterValidation(FastInputFieldCharacterValidation.Regex);
			input.setRegexValue("[A-Z]");
			input.setTextWithoutNotify(string.Empty);
			input.setCaretPosition(0);
			input.insert("A1B2");
			bool regex = input.getText() == "AB";
			input.setContentType(FastInputFieldContentType.EmailAddress);
			input.setTextWithoutNotify(string.Empty);
			input.setCaretPosition(0);
			input.insert("a@b@@.com");
			bool email = input.getText() == "a@b.com";
			input.setContentType(FastInputFieldContentType.Pin);
			input.setTextWithoutNotify(string.Empty);
			input.setCaretPosition(0);
			input.insert("12a3");
			bool pin = input.getText() == "123" && input.getInputType() == FastInputFieldInputType.Password;
			input.setContentType(FastInputFieldContentType.Password);
			input.setTextWithoutNotify("Secret12");
			input.setCaretPosition(input.getText().Length);
			bool password = input.getTextComponent().getText() == new string('*', input.getText().Length);
			input.setInputType(FastInputFieldInputType.Standard);
			input.setCharacterValidation(FastInputFieldCharacterValidation.None);
			input.setLineType(FastInputFieldLineType.MultiLineNewline);
			input.setTextWithoutNotify("LineA\nLineB");
			input.setCaretPosition(input.getText().Length);
			bool multiline = input.getTextComponent().getLineCount() >= 2 && input.getTextComponent().getWordWrap();
			input.setLineType(FastInputFieldLineType.SingleLine);
			input.setTextWithoutNotify("<color=#ff0000>A</color>");
			bool literalRichText = !input.getTextComponent().getRichText() && input.getTextComponent().getText() == input.getText();
			Material fontMaterial = font.material;
			Texture expectedTexture = fontMaterial != null ? fontMaterial.mainTexture : null;
			if (expectedTexture == null)
			{
				expectedTexture = font.atlasTexture;
			}
			bool tmpMaterial = input.getTextComponent().getMaterial() == fontMaterial && input.getTextComponent().getRenderTexture() == expectedTexture;
			bool clip = input.getViewportClip() != null && input.getViewportClip().getCanvas() == canvas;
			input.setTextWithoutNotify("ABCDE");
			input.setCaretPosition(2);
			input.activateInputField();
			bool caret = input.getCaretGraphic().getRectCount() == 1 && input.getCaretGraphic().getRect(0).height > 0.0f;
			input.setSelection(1, 4);
			bool selectionGeometry = input.getSelectionGraphic().getRectCount() > 0;
			input.setCaretPosition(2);
			Rect caretRect = input.getTextComponent().getCaretLocalRect(2, 2.0f);
			int hitIndex = input.getTextComponent().getStringIndexFromLocalPosition(caretRect.center);
			bool layoutHit = hitIndex == 2;
			input.deactivateInputField(false);
			input.setTextWithoutNotify("Focus");
			input.setOnFocusSelectAll(true);
			input.activateInputField();
			bool focusSelectAll = input.getSelectionStart() == 0 && input.getSelectionEnd() == input.getText().Length;
			input.setCaretPosition(input.getText().Length);
			input.setContentType(FastInputFieldContentType.Standard);
			input.setTextWithoutNotify("HP:99");
			Stopwatch watch = Stopwatch.StartNew();
			const int toggleCount = 1000;
			int vertex5 = 0;
			int vertex6 = 0;
			for (int i = 0; i < toggleCount; ++i)
			{
				bool longText = (i & 1) != 0;
				input.setTextWithoutNotify(longText ? "HP:100" : "HP:99");
				input.setCaretPosition(input.getText().Length);
				int vertices = input.getTextComponent().getVisibleGlyphCount() * 4;
				if (longText)
				{
					vertex6 = vertices;
				}
				else
				{
					vertex5 = vertices;
				}
			}
			watch.Stop();
			double avgMs = watch.Elapsed.TotalMilliseconds / toggleCount;
			builder.AppendLine("[V52 FastInputField Setup] Font:" + font.name + " | Material:" + (fontMaterial != null ? fontMaterial.name : "null") +
				" | Atlas:" + (expectedTexture != null ? expectedTexture.name : "null") + " | TextRenderer:FastText(TMP) | Viewport:FastClip");
			builder.AppendLine("[V52 FastInputField] ToggleText1000 | Avg:" + avgMs.ToString("F4", CultureInfo.InvariantCulture) + " ms | Vertex5:" + vertex5 +
				" | Vertex6:" + vertex6 + " | CaretRects:" + input.getCaretGraphic().getRectCount() + " | SelectionRects:" +
				input.getSelectionGraphic().getRectCount());
			builder.AppendLine("[V52 FastInputField Assert] Basic:" + basic + " | BatchNotify:" + batchNotify + " | FocusSelectAll:" + focusSelectAll + " | Selection:" + selection + " | InvalidKeepsSelection:" + invalidKeepsSelection +
				" | Delete:" + delete + " | CharacterLimit:" + characterLimit + " | Integer:" + integer + " | Decimal:" + decimalNumber +
				" | Regex:" + regex + " | Email:" + email + " | Pin:" + pin + " | Password:" + password + " | MultiLine:" + multiline +
				" | LiteralRichText:" + literalRichText + " | TMPMaterial:" + tmpMaterial + " | Clip:" + clip + " | Caret:" + caret +
				" | SelectionGeometry:" + selectionGeometry + " | LayoutHit:" + layoutHit);
		}
		catch (System.Exception e)
		{
			builder.AppendLine("[V52 FastInputField Assert] Exception:False | Type:" + e.GetType().FullName + " | Message:" + e.Message + " | Stack:" + e.StackTrace);
		}
		finally
		{
			if (root != null)
			{
				root.SetActive(false);
				Object.Destroy(root);
			}
		}
		return builder.ToString();
	}
	private static char getDecimalSeparator()
	{
		string separator = CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;
		return !string.IsNullOrEmpty(separator) ? separator[0] : '.';
	}
}
