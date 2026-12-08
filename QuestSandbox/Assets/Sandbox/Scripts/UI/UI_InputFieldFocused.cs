//  
//  UI_InputFieldFocused.cs
//
//	Copyright 2021 SensiLab, Monash University <sensilab@monash.edu>
//
//  This file is part of sensilab-ar-sandbox.
//
//  sensilab-ar-sandbox is free software: you can redistribute it and/or modify
//  it under the terms of the GNU General Public License as published by
//  the Free Software Foundation, either version 3 of the License, or
//  (at your option) any later version.
// 
//  sensilab-ar-sandbox is distributed in the hope that it will be useful,
//  but WITHOUT ANY WARRANTY; without even the implied warranty of
//  MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
//  GNU General Public License for more details.
// 
//  You should have received a copy of the GNU General Public License
//  along with sensilab-ar-sandbox.  If not, see <https://www.gnu.org/licenses/>.
//

using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace ARSandbox
{
    // Text field driven only by the sandbox's own on-screen keyboard and numpad.
    //
    // A normal InputField has to be focused before it accepts key events, and focusing it
    // on Quest (and other Android devices) opens the system TouchScreenKeyboard. InputField
    // then copies that keyboard's text over its own every frame, so keys typed on our
    // virtual keyboard were wiped straight away. This field is never focused: the keyboard
    // edits the text through InsertText/DeleteLastCharacter, and taps on the field do nothing.
    public class UI_InputFieldFocused : InputField
    {
        // True while the starting text is "selected": the next key replaces it, as the
        // desktop field did by selecting all on open. Shown by dimming the text.
        public bool ReplaceOnNextInput { get; private set; }

        private const float SELECTED_TEXT_ALPHA = 0.45f;
        private Color normalTextColour;
        private bool normalTextColourStored;

        // Load starting text. selectAll makes the next key or backspace replace it.
        public void SetInitialText(string initialText, bool selectAll)
        {
            if (isFocused) DeactivateInputField();
            SetTextRaw(initialText);
            SetReplaceOnNextInput(selectAll && text.Length > 0);
            ForceLabelUpdate();
        }

        // Add characters at the end, through onValidateInput and characterLimit.
        public void InsertText(string characters)
        {
            if (string.IsNullOrEmpty(characters)) return;
            ClearIfReplacing();

            string current = text;
            foreach (char c in characters)
            {
                if (characterLimit > 0 && current.Length >= characterLimit) break;

                char validated = onValidateInput != null ? onValidateInput(current, current.Length, c) : c;
                if (validated != '\0') current += validated;
            }
            SetTextRaw(current);
            ForceLabelUpdate();
        }

        public void DeleteLastCharacter()
        {
            if (ReplaceOnNextInput)
            {
                ClearIfReplacing();
            }
            else if (text.Length > 0)
            {
                SetTextRaw(text.Substring(0, text.Length - 1));
            }
            ForceLabelUpdate();
        }

        // Replace the whole text without validation (used for the numpad's minus sign).
        public void SetTextDirect(string newText)
        {
            SetReplaceOnNextInput(false);
            SetTextRaw(newText);
            ForceLabelUpdate();
        }

        private void ClearIfReplacing()
        {
            if (!ReplaceOnNextInput) return;
            SetReplaceOnNextInput(false);
            SetTextRaw("");
        }

        // The text setter runs every character back through onValidateInput, which would
        // re-apply shift/capitalisation to the whole string. Characters are validated once,
        // as they are typed, so set the text with the validator detached.
        private void SetTextRaw(string newText)
        {
            OnValidateInput validator = onValidateInput;
            onValidateInput = null;
            text = newText ?? "";
            onValidateInput = validator;
        }

        private void SetReplaceOnNextInput(bool replace)
        {
            ReplaceOnNextInput = replace;
            if (textComponent == null) return;

            if (!normalTextColourStored)
            {
                normalTextColour = textComponent.color;
                normalTextColourStored = true;
            }
            Color c = normalTextColour;
            if (replace) c.a *= SELECTED_TEXT_ALPHA;
            textComponent.color = c;
        }

        // Never take focus, so the system keyboard never opens.
        public override void OnSelect(BaseEventData eventData) { }
        public override void OnDeselect(BaseEventData eventData) { }
        public override void OnPointerDown(PointerEventData eventData) { }
        public override void OnPointerClick(PointerEventData eventData) { }
        public override void OnBeginDrag(PointerEventData eventData) { }
        public override void OnDrag(PointerEventData eventData) { }
        public override void OnEndDrag(PointerEventData eventData) { }
    }
}
