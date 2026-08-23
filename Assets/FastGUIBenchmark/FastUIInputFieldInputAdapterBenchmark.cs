using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;

public static class FastUIInputFieldInputAdapterBenchmark
{
	private sealed class BenchmarkInput : IFastInputFieldInput
	{
		private readonly HashSet<FastInputField> mInputFields = new();
		public int mRegisterCount;
		public int mUnregisterCount;
		public void registerInputField(FastInputField inputField)
		{
			if (inputField == null || !mInputFields.Add(inputField))
			{
				return;
			}
			++mRegisterCount;
		}
		public void unregisterInputField(FastInputField inputField)
		{
			if (inputField == null || !mInputFields.Remove(inputField))
			{
				return;
			}
			++mUnregisterCount;
		}
		public bool contains(FastInputField inputField) { return mInputFields.Contains(inputField); }
	}
	public static string run(FastCanvas canvas, TMP_FontAsset font)
	{
		StringBuilder builder = new();
		builder.AppendLine("================ V53 FastInputField Input Adapter Validation =============================================");
		if (canvas == null)
		{
			builder.AppendLine("[V53 FastInputField Input Assert] Setup:False | Reason:FastCanvas为空");
			return builder.ToString();
		}
		if (font == null)
		{
			builder.AppendLine("[V53 FastInputField Input Assert] Setup:False | Reason:TMP_FontAsset为空");
			return builder.ToString();
		}
		GameObject root = null;
		GameObject secondRoot = null;
		BenchmarkInput adapter = null;
		IFastInputFieldInput previousInput = FastInputField.getInput();
		try
		{
			FastInputField.unregisterInput();
			bool defaultWhenUnregistered = !FastInputField.hasRegisteredInput() && FastInputField.getInput() == null;
			root = new GameObject("V53FastInputFieldInputAdapterBenchmark", typeof(RectTransform));
			RectTransform rootRect = (RectTransform)root.transform;
			rootRect.SetParent(canvas.transform, false);
			rootRect.anchorMin = new Vector2(0.5f, 0.5f);
			rootRect.anchorMax = new Vector2(0.5f, 0.5f);
			rootRect.pivot = new Vector2(0.5f, 0.5f);
			rootRect.sizeDelta = new Vector2(320.0f, 120.0f);
			FastInputField input = root.AddComponent<FastInputField>();
			input.setFont(font);
			input.setFontSize(36.0f);
			input.setOnFocusSelectAll(false);
			input.setLineType(FastInputFieldLineType.SingleLine);
			input.setTextWithoutNotify("ABCDE");
			adapter = new BenchmarkInput();
			FastInputField.registerInput(adapter);
			bool registerExisting = adapter.contains(input);
			bool registeredDisablesDefault = FastInputField.hasRegisteredInput() && FastInputField.getInput() == adapter;
			secondRoot = new GameObject("V53FastInputFieldInputAdapterSecond", typeof(RectTransform));
			RectTransform secondRect = (RectTransform)secondRoot.transform;
			secondRect.SetParent(canvas.transform, false);
			secondRect.sizeDelta = new Vector2(200.0f, 80.0f);
			FastInputField second = secondRoot.AddComponent<FastInputField>();
			second.setFont(font);
			bool registerNew = adapter.contains(second);
			secondRoot.SetActive(false);
			bool unregisterDisabled = !adapter.contains(second);
			Rect startCaret = input.getTextComponent().getCaretLocalRect(1, 2.0f);
			Rect endCaret = input.getTextComponent().getCaretLocalRect(4, 2.0f);
			bool pointerDown = input.onPointerDownLocal(startCaret.center);
			bool pointerDrag = input.onPointerDragLocal(endCaret.center);
			input.onPointerUpLocal(endCaret.center);
			bool externalPointer = pointerDown && input.isFocused() && input.getCaretPosition() == 4;
			bool externalDragSelection = pointerDrag && input.getSelectionStart() == 1 && input.getSelectionEnd() == 4;
			FastInputField.deactivateFocusedInputField(false);
			bool externalOutsideDefocus = !input.isFocused() && FastInputField.getFocusedInputField() == null;
			int unregisterBefore = adapter.mUnregisterCount;
			FastInputField.unregisterInput(adapter);
			bool unregisterRestoresDefault = !FastInputField.hasRegisteredInput() && FastInputField.getInput() == null && adapter.mUnregisterCount > unregisterBefore && !adapter.contains(input);
			builder.AppendLine("[V53 FastInputField Input Setup] Adapter:IFastInputFieldInput | DefaultHit:RectTransformOnly | RegisteredTakeover:Exclusive | ExternalPointer:ScreenOrTextLocal");
			builder.AppendLine("[V53 FastInputField Input] Register:" + adapter.mRegisterCount + " | Unregister:" + adapter.mUnregisterCount + " | Selection:" + input.getSelectionStart() + "-" + input.getSelectionEnd());
			builder.AppendLine("[V53 FastInputField Input Assert] DefaultWhenUnregistered:" + defaultWhenUnregistered + " | RegisterExisting:" + registerExisting + " | RegisteredDisablesDefault:" + registeredDisablesDefault + " | RegisterNew:" + registerNew + " | UnregisterDisabled:" + unregisterDisabled + " | ExternalPointer:" + externalPointer + " | ExternalDragSelection:" + externalDragSelection + " | ExternalOutsideDefocus:" + externalOutsideDefocus + " | UnregisterRestoresDefault:" + unregisterRestoresDefault);
		}
		catch (System.Exception e)
		{
			builder.AppendLine("[V53 FastInputField Input Assert] Exception:False | Type:" + e.GetType().FullName + " | Message:" + e.Message + " | Stack:" + e.StackTrace);
		}
		finally
		{
			if (adapter != null)
			{
				FastInputField.unregisterInput(adapter);
			}
			else
			{
				FastInputField.unregisterInput();
			}
			if (secondRoot != null)
			{
				secondRoot.SetActive(false);
				Object.Destroy(secondRoot);
			}
			if (root != null)
			{
				root.SetActive(false);
				Object.Destroy(root);
			}
			if (previousInput != null)
			{
				FastInputField.registerInput(previousInput);
			}
		}
		return builder.ToString();
	}
}
