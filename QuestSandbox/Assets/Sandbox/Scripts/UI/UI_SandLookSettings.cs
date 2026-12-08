// UI_SandLookSettings.cs
// A "Sand" tab in the sandbox settings menu, next to General and Contour Labels: a switch for the contour map
// (off = plain sand) and how opaque the map is over the sand. Built at runtime from copies of the menu's own
// toggle, slider and close button, so the scene doesn't change. Added by SandboxVRCamera.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).

using UnityEngine;
using UnityEngine.UI;

namespace ARSandbox
{
    public class UI_SandLookSettings : MonoBehaviour
    {
        // Same highlight UI_SandboxSettings gives the open tab's button.
        private static readonly Color SelectedTabColour = new Color(0.5f, 1, 0);

        private SandboxVRCamera vrCamera;
        private UI_SandboxSettings settings;
        private GameObject content;
        private Image tabButtonImage;
        private Toggle mapToggle;
        private Slider opacitySlider;
        private UI_SliderText opacityText;

        public void Init(SandboxVRCamera vrCamera, UI_SandboxSettings settings)
        {
            this.vrCamera = vrCamera;
            this.settings = settings;
            if (!Build())
            {
                Debug.LogWarning("[UI_SandLookSettings] Couldn't find the settings menu's parts; no Sand tab");
                if (content != null) Destroy(content);
                if (tabButtonImage != null) Destroy(tabButtonImage.gameObject);
                content = null;
                tabButtonImage = null;
            }
        }

        private bool Build()
        {
            if (settings.UI_LabelSettingsBtn == null || settings.UI_LabelSettings == null) return false;

            // ------ Tab button: a copy of "Contour Labels" ------
            GameObject labelBtn = settings.UI_LabelSettingsBtn.gameObject;
            GameObject tabBtn = Instantiate(labelBtn, labelBtn.transform.parent, false);
            tabBtn.name = "SandLookBtn";
            tabBtn.transform.SetSiblingIndex(labelBtn.transform.GetSiblingIndex() + 1);
            tabButtonImage = tabBtn.GetComponent<Image>();
            tabButtonImage.color = Color.white;
            Text tabText = tabBtn.GetComponentInChildren<Text>(true);
            if (tabText != null)
            {
                tabText.text = "Sand";
                // The copy keeps the label button's width; size it to the shorter word.
                foreach (var le in tabText.GetComponents<LayoutElement>())
                {
                    if (le.preferredWidth > 0) le.preferredWidth = 70;
                    if (le.minWidth > 0) le.minWidth = 70;
                }
                var textRect = tabText.rectTransform;
                if (textRect.anchorMin.x == textRect.anchorMax.x) textRect.sizeDelta = new Vector2(70, textRect.sizeDelta.y);
            }
            var tabRect = (RectTransform)tabBtn.transform;
            tabRect.sizeDelta = new Vector2(90, tabRect.sizeDelta.y);
            foreach (var le in tabBtn.GetComponents<LayoutElement>())
            {
                if (le.preferredWidth > 0) le.preferredWidth = 90;
                if (le.minWidth > 0) le.minWidth = 90;
            }
            var tabButton = tabBtn.GetComponent<Button>();
            if (tabButton == null) return false;
            tabButton.onClick = new Button.ButtonClickedEvent();   // drop the copied "open labels" call
            tabButton.onClick.AddListener(OpenTab);

            // The other tabs close this one.
            var generalButton = settings.UI_GeneralSettingsBtn != null ? settings.UI_GeneralSettingsBtn.GetComponent<Button>() : null;
            var labelButton = labelBtn.GetComponent<Button>();
            if (generalButton != null) generalButton.onClick.AddListener(CloseTab);
            if (labelButton != null) labelButton.onClick.AddListener(CloseTab);

            // ------ Tab content: an empty panel shaped like the Contour Labels one ------
            Transform labelPanel = settings.UI_LabelSettings.transform;
            content = new GameObject("SandLookSettings", typeof(RectTransform));
            content.SetActive(false);
            var rect = (RectTransform)content.transform;
            rect.SetParent(labelPanel.parent, false);
            CopyRect((RectTransform)labelPanel, rect);
            rect.SetSiblingIndex(labelPanel.GetSiblingIndex() + 1);
            var srcImage = labelPanel.GetComponent<Image>();
            if (srcImage != null)
            {
                var image = content.AddComponent<Image>();
                image.sprite = srcImage.sprite;
                image.type = srcImage.type;
                image.color = srcImage.color;
                image.pixelsPerUnitMultiplier = srcImage.pixelsPerUnitMultiplier;
                image.raycastTarget = srcImage.raycastTarget;
            }
            var srcLayout = labelPanel.GetComponent<VerticalLayoutGroup>();
            if (srcLayout != null)
            {
                var layout = content.AddComponent<VerticalLayoutGroup>();
                layout.padding = srcLayout.padding;
                layout.spacing = srcLayout.spacing;
                layout.childAlignment = srcLayout.childAlignment;
                layout.childControlWidth = srcLayout.childControlWidth;
                layout.childControlHeight = srcLayout.childControlHeight;
                layout.childForceExpandWidth = srcLayout.childForceExpandWidth;
                layout.childForceExpandHeight = srcLayout.childForceExpandHeight;
                layout.childScaleWidth = srcLayout.childScaleWidth;
                layout.childScaleHeight = srcLayout.childScaleHeight;
            }

            // Map on/off: a copy of the "show labels" toggle row.
            if (settings.UI_LabelsEnabledToggle == null) return false;
            Transform toggleRow = RowOf(settings.UI_LabelsEnabledToggle.transform, labelPanel);
            GameObject toggleCopy = Instantiate(toggleRow.gameObject, content.transform, false);
            toggleCopy.name = "ShowMapToggle";
            toggleCopy.SetActive(true);
            mapToggle = toggleCopy.GetComponentInChildren<Toggle>(true);
            mapToggle.onValueChanged = new Toggle.ToggleEvent();
            mapToggle.onValueChanged.AddListener(OnMapToggle);
            SetText(toggleCopy, "Description", "Show contours & colours");

            // Map opacity: copies of the contour thickness title and slider rows.
            if (settings.UI_ContourWidthSlider != null)
            {
                Transform sliderRow = settings.UI_ContourWidthSlider.transform.parent;
                Transform sliderPanel = sliderRow.parent;
                int index = sliderRow.GetSiblingIndex();
                if (index > 0)
                {
                    GameObject title = Instantiate(sliderPanel.GetChild(index - 1).gameObject, content.transform, false);
                    title.name = "MapOpacityTitle";
                    title.SetActive(true);
                    var titleText = title.GetComponentInChildren<Text>(true);
                    if (titleText != null) titleText.text = "Map Opacity Over Sand";
                }
                GameObject row = Instantiate(sliderRow.gameObject, content.transform, false);
                row.name = "MapOpacitySlider";
                row.SetActive(true);
                opacitySlider = row.GetComponentInChildren<Slider>(true);
                opacitySlider.onValueChanged = new Slider.SliderEvent();
                opacitySlider.minValue = 0;
                opacitySlider.maxValue = 100;
                opacitySlider.wholeNumbers = true;
                opacityText = opacitySlider.GetComponent<UI_SliderText>();
                if (opacityText != null)
                {
                    opacityText.TextPrefix = "";
                    opacityText.TextSuffix = "%";
                    opacityText.ValueScale = 1;
                    opacityText.DecimalsToShow = 0;
                    opacityText.UseValueStrings = false;
                    opacitySlider.onValueChanged.AddListener(opacityText.UpdateText);
                }
                opacitySlider.onValueChanged.AddListener(OnOpacityChanged);
                SetText(row, "SliderMinTitle", "Sand");
                SetText(row, "SliderMaxTitle", "Map");
            }

            // Filler and the close button, as at the bottom of the Contour Labels panel.
            Transform fill = labelPanel.Find("ExtraFill");
            Transform close = labelPanel.Find("CloseButtonRightAligned");
            if (fill != null) Instantiate(fill.gameObject, content.transform, false).SetActive(true);
            if (close != null) Instantiate(close.gameObject, content.transform, false).SetActive(true);

            LayoutRebuilder.MarkLayoutForRebuild((RectTransform)labelBtn.transform.parent);
            return true;
        }

        private void OnDisable()
        {
            // Closing the menu: it reopens on General or Contour Labels, whichever was last open.
            CloseTab();
        }

        public void OpenTab()
        {
            if (content == null) return;
            if (settings.UI_GeneralSettings != null) settings.UI_GeneralSettings.SetActive(false);
            if (settings.UI_LabelSettings != null) settings.UI_LabelSettings.SetActive(false);
            if (settings.UI_GeneralSettingsBtn != null) settings.UI_GeneralSettingsBtn.color = Color.white;
            if (settings.UI_LabelSettingsBtn != null) settings.UI_LabelSettingsBtn.color = Color.white;
            tabButtonImage.color = SelectedTabColour;
            content.SetActive(true);

            mapToggle.SetIsOnWithoutNotify(vrCamera.ShowMapOverlay);
            if (opacitySlider != null)
            {
                opacitySlider.SetValueWithoutNotify(Mathf.Round(vrCamera.MapOverlayOpacity * 100f));
                if (opacityText != null) opacityText.UpdateText(opacitySlider.value);
                opacitySlider.interactable = vrCamera.ShowMapOverlay;
            }
        }

        public void CloseTab()
        {
            if (content != null) content.SetActive(false);
            if (tabButtonImage != null) tabButtonImage.color = Color.white;
        }

        private void OnMapToggle(bool on)
        {
            vrCamera.SetShowMapOverlay(on);
            if (opacitySlider != null) opacitySlider.interactable = on;
        }

        private void OnOpacityChanged(float percent)
        {
            vrCamera.SetMapOverlayOpacity(percent / 100f);
        }

        // The child of `panel` that holds `t`.
        private static Transform RowOf(Transform t, Transform panel)
        {
            while (t.parent != null && t.parent != panel) t = t.parent;
            return t;
        }

        private static void SetText(GameObject root, string childName, string text)
        {
            foreach (var t in root.GetComponentsInChildren<Text>(true))
            {
                if (t.name != childName) continue;
                t.text = text;
                return;
            }
        }

        private static void CopyRect(RectTransform from, RectTransform to)
        {
            to.anchorMin = from.anchorMin;
            to.anchorMax = from.anchorMax;
            to.pivot = from.pivot;
            to.anchoredPosition = from.anchoredPosition;
            to.sizeDelta = from.sizeDelta;
            to.localScale = from.localScale;
            to.localRotation = from.localRotation;
        }
    }
}
