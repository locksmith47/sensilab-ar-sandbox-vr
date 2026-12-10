// UI_SandLookSettings.cs
// Rows on the General page of Sandbox Settings, under Contour Thickness: how opaque the map is over the sand,
// and "Push with whole hand" (off = fingertips and palm only). Sand on/off is the button left of the panel's
// move bar (SandToggleButton). Built at runtime from copies of
// the menu's own toggle and slider rows, so the scene doesn't change. Added by SandboxVRCamera.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).

using UnityEngine;
using UnityEngine.UI;

namespace ARSandbox
{
    public class UI_SandLookSettings : MonoBehaviour
    {
        private SandboxVRCamera vrCamera;
        private UI_SandboxSettings settings;
        private Toggle wholeHandToggle;
        private Toggle layersToggle;
        private Toggle perfToggle;
        private Toggle hzToggle;
        private Toggle halfResToggle;
        private DepthSource depthSource;
        private Slider speedSlider;
        private UI_SliderText speedText;
        private HandSculpt handSculpt;
        private Slider opacitySlider;
        private UI_SliderText opacityText;
        private GameObject[] built = new GameObject[0];

        public void Init(SandboxVRCamera vrCamera, UI_SandboxSettings settings)
        {
            this.vrCamera = vrCamera;
            this.settings = settings;
            handSculpt = FindFirstObjectByType<HandSculpt>(FindObjectsInactive.Include);
            if (!Build())
            {
                Debug.LogWarning("[UI_SandLookSettings] Couldn't find the settings menu's parts; no sand settings");
                foreach (var go in built) if (go != null) Destroy(go);
                wholeHandToggle = null;
                perfToggle = null;
                opacitySlider = null;
            }
            Refresh();
        }

        private bool Build()
        {
            if (settings.UI_GeneralSettings == null || settings.UI_ContourWidthSlider == null) return false;
            if (settings.UI_LabelSettings == null || settings.UI_LabelsEnabledToggle == null) return false;

            Transform generalPanel = settings.UI_GeneralSettings.transform;
            Transform sliderRow = RowOf(settings.UI_ContourWidthSlider.transform, generalPanel);
            int index = sliderRow.GetSiblingIndex();
            if (index < 1) return false;
            Transform sliderTitle = generalPanel.GetChild(index - 1);
            int insertAt = index + 1;

            // Toggle rows are copies of the Contour Labels page's "show labels" row.
            Transform toggleRow = RowOf(settings.UI_LabelsEnabledToggle.transform, settings.UI_LabelSettings.transform);

            // Map opacity: copies of the Contour Thickness title and slider rows.
            GameObject title = Instantiate(sliderTitle.gameObject, generalPanel, false);
            title.name = "MapOpacityTitle";
            title.SetActive(true);
            title.transform.SetSiblingIndex(insertAt++);
            var titleText = title.GetComponentInChildren<Text>(true);
            if (titleText != null) titleText.text = "Map Over Sand";

            GameObject row = Instantiate(sliderRow.gameObject, generalPanel, false);
            row.name = "MapOpacitySlider";
            row.SetActive(true);
            row.transform.SetSiblingIndex(insertAt++);
            // "Slide updates": how often sliding sand updates the sandbox (DepthSource.SlideUpdateHz). Digging
            // itself updates every frame.
            depthSource = FindFirstObjectByType<DepthSource>(FindObjectsInactive.Include);
            GameObject speedRow = null;
            if (depthSource != null)
            {
                speedRow = Instantiate(sliderRow.gameObject, generalPanel, false);
                speedRow.name = "SandSpeedSlider";
                speedRow.SetActive(true);
                speedRow.transform.SetSiblingIndex(insertAt++);
                speedSlider = speedRow.GetComponentInChildren<Slider>(true);
                if (speedSlider != null)
                {
                    speedSlider.onValueChanged = new Slider.SliderEvent();
                    speedSlider.minValue = DepthSource.MinSlideUpdateHz;
                    speedSlider.maxValue = DepthSource.MaxSlideUpdateHz;
                    speedSlider.wholeNumbers = true;
                    speedText = speedSlider.GetComponent<UI_SliderText>();
                    if (speedText == null) speedText = speedRow.GetComponentInChildren<UI_SliderText>(true);
                    if (speedText != null)
                    {
                        speedText.TextPrefix = "Slide:";
                        speedText.TextSuffix = "/s";
                        Text label = speedText.UI_Text;
                        if (label != null) label.horizontalOverflow = HorizontalWrapMode.Overflow;
                        speedText.ValueScale = 1;
                        speedText.DecimalsToShow = 0;
                        speedText.UseValueStrings = false;
                        speedSlider.onValueChanged.AddListener(speedText.UpdateText);
                    }
                    speedSlider.onValueChanged.AddListener(v => depthSource.SetSlideUpdateHz(v));
                }
                SetText(speedRow, "SliderMinTitle", "Light");
                SetText(speedRow, "SliderMaxTitle", "Smooth");
            }
            // "Push with whole hand": another copy of the toggle row.
            GameObject handCopy = null;
            if (handSculpt != null)
            {
                handCopy = Instantiate(toggleRow.gameObject, generalPanel, false);
                handCopy.name = "WholeHandToggle";
                handCopy.SetActive(true);
                handCopy.transform.SetSiblingIndex(insertAt++);
                wholeHandToggle = handCopy.GetComponentInChildren<Toggle>(true);
                if (wholeHandToggle != null)
                {
                    wholeHandToggle.onValueChanged = new Toggle.ToggleEvent();
                    wholeHandToggle.onValueChanged.AddListener(on => handSculpt.SetWholeHand(on));
                }
                SetText(handCopy, "Description", "Push with whole hand");
            }
            // "Dig layers": damp sand (or soil and rock on a real place) shows where the sand's dug.
            GameObject layersCopy = Instantiate(toggleRow.gameObject, generalPanel, false);
            layersCopy.name = "DigLayersToggle";
            layersCopy.SetActive(true);
            layersCopy.transform.SetSiblingIndex(insertAt++);
            layersToggle = layersCopy.GetComponentInChildren<Toggle>(true);
            if (layersToggle != null)
            {
                layersToggle.onValueChanged = new Toggle.ToggleEvent();
                layersToggle.SetIsOnWithoutNotify(SandboxVRCamera.ShowDigLayers);
                layersToggle.onValueChanged.AddListener(SandboxVRCamera.SetShowDigLayers);
            }
            SetText(layersCopy, "Description", "Dig layers");
            // "Show performance": frame times and what's running, shown above the tray (VRPerformance).
            GameObject perfCopy = Instantiate(toggleRow.gameObject, generalPanel, false);
            perfCopy.name = "ShowPerformanceToggle";
            perfCopy.SetActive(true);
            perfCopy.transform.SetSiblingIndex(insertAt++);
            perfToggle = perfCopy.GetComponentInChildren<Toggle>(true);
            if (perfToggle != null)
            {
                perfToggle.onValueChanged = new Toggle.ToggleEvent();
                perfToggle.onValueChanged.AddListener(VRPerformance.SetShowOverlay);
            }
            SetText(perfCopy, "Description", "Show performance");
            // "90 Hz display": asks the headset for 90 Hz instead of the default 72 (VRPerformance).
            GameObject hzCopy = Instantiate(toggleRow.gameObject, generalPanel, false);
            hzCopy.name = "HighRefreshToggle";
            hzCopy.SetActive(true);
            hzCopy.transform.SetSiblingIndex(insertAt++);
            hzToggle = hzCopy.GetComponentInChildren<Toggle>(true);
            if (hzToggle != null)
            {
                hzToggle.onValueChanged = new Toggle.ToggleEvent();
                hzToggle.onValueChanged.AddListener(VRPerformance.SetHighRefresh);
            }
            SetText(hzCopy, "Description", "90 Hz display");
            // "Half resolution": half the sand mesh points and half-size simulation textures (SimQuality).
            GameObject halfCopy = Instantiate(toggleRow.gameObject, generalPanel, false);
            halfCopy.name = "HalfResolutionToggle";
            halfCopy.SetActive(true);
            halfCopy.transform.SetSiblingIndex(insertAt++);
            halfResToggle = halfCopy.GetComponentInChildren<Toggle>(true);
            if (halfResToggle != null)
            {
                halfResToggle.onValueChanged = new Toggle.ToggleEvent();
                halfResToggle.onValueChanged.AddListener(SimQuality.SetHalfResolution);
            }
            SetText(halfCopy, "Description", "Half resolution");
            // The General page ran off the bottom of the panel, and there's no room for a second column beside the
            // map preview, so the Quest rows get their own tab ("Quest") next to General and Contour Labels.
            GameObject questTab = BuildQuestPage(generalPanel, new[] { speedRow, perfCopy, hzCopy, halfCopy });
            built = new[] { title, row, speedRow, handCopy, layersCopy, perfCopy, hzCopy, halfCopy, questPage, questTab };

            opacitySlider = row.GetComponentInChildren<Slider>(true);
            if (opacitySlider == null) return false;
            opacitySlider.onValueChanged = new Slider.SliderEvent();
            opacitySlider.minValue = 0;
            opacitySlider.maxValue = 100;
            opacitySlider.wholeNumbers = true;
            opacityText = opacitySlider.GetComponent<UI_SliderText>();
            if (opacityText == null) opacityText = row.GetComponentInChildren<UI_SliderText>(true);
            if (opacityText != null)
            {
                opacityText.TextPrefix = "Map:";
                opacityText.TextSuffix = "%";
                opacityText.ValueScale = 1;
                opacityText.DecimalsToShow = 0;
                opacityText.UseValueStrings = false;
                opacitySlider.onValueChanged.AddListener(opacityText.UpdateText);
            }
            opacitySlider.onValueChanged.AddListener(OnOpacityChanged);
            SetText(row, "SliderMinTitle", "Sand");
            SetText(row, "SliderMaxTitle", "Map");

            LayoutRebuilder.MarkLayoutForRebuild((RectTransform)generalPanel);
            return true;
        }

        // ------ The "Quest" tab ------
        private GameObject questPage;
        private Image questTabImage;
        private static readonly Color TabOnColour = new Color(0.5f, 1f, 0f);   // as UI_SandboxSettings colours its tabs

        private GameObject BuildQuestPage(Transform generalPanel, GameObject[] rows)
        {
            if (settings.UI_GeneralSettingsBtn == null) return null;
            // An empty page laid out like General: same place, size, background and vertical layout.
            questPage = new GameObject("QuestSettings", typeof(RectTransform));
            questPage.transform.SetParent(generalPanel.parent, false);
            questPage.transform.SetSiblingIndex(generalPanel.GetSiblingIndex() + 1);
            var from = (RectTransform)generalPanel;
            var to = (RectTransform)questPage.transform;
            to.anchorMin = from.anchorMin; to.anchorMax = from.anchorMax; to.pivot = from.pivot;
            to.anchoredPosition = from.anchoredPosition; to.sizeDelta = from.sizeDelta;
            var fromImage = generalPanel.GetComponent<Image>();
            if (fromImage != null)
            {
                var image = questPage.AddComponent<Image>();
                image.sprite = fromImage.sprite; image.type = fromImage.type; image.color = fromImage.color;
            }
            var fromLayout = generalPanel.GetComponent<VerticalLayoutGroup>();
            var layout = questPage.AddComponent<VerticalLayoutGroup>();
            if (fromLayout != null)
            {
                layout.padding = fromLayout.padding; layout.spacing = fromLayout.spacing;
                layout.childAlignment = fromLayout.childAlignment;
                layout.childControlWidth = fromLayout.childControlWidth; layout.childControlHeight = fromLayout.childControlHeight;
                layout.childForceExpandWidth = fromLayout.childForceExpandWidth;
                layout.childForceExpandHeight = fromLayout.childForceExpandHeight;
            }
            var pageElement = questPage.AddComponent<LayoutElement>();
            var generalElement = generalPanel.GetComponent<LayoutElement>();
            if (generalElement != null)
            {
                pageElement.minWidth = generalElement.minWidth; pageElement.preferredWidth = generalElement.preferredWidth;
            }
            foreach (GameObject r in rows) if (r != null) r.transform.SetParent(questPage.transform, false);
            // Copies of General's ExtraFill (its huge preferred height makes the page take the menu's spare height,
            // as General does, instead of the tab bar) and Close row at the bottom.
            Transform fill = generalPanel.Find("ExtraFill");
            if (fill != null) Instantiate(fill.gameObject, questPage.transform, false).name = fill.name;
            Transform close = generalPanel.Find("CloseButtonRightAligned");
            if (close != null)
            {
                GameObject closeCopy = Instantiate(close.gameObject, questPage.transform, false);
                closeCopy.name = close.name;
                // The email button is gone from the VR menu but keeps its space, so Close stays right-aligned.
                Transform email = closeCopy.transform.Find("SendEmailBtn");
                if (email != null)
                {
                    foreach (var g in email.GetComponentsInChildren<Graphic>(true)) g.enabled = false;
                    foreach (var sel in email.GetComponentsInChildren<Selectable>(true)) sel.interactable = false;
                }
            }
            questPage.SetActive(false);

            // The tab: a copy of the General tab button.
            GameObject tab = Instantiate(settings.UI_GeneralSettingsBtn.gameObject, settings.UI_GeneralSettingsBtn.transform.parent, false);
            tab.name = "QuestBtn";
            tab.transform.SetAsLastSibling();
            // Widen the tab bar's background to take the new tab (it was sized for two).
            var bar = tab.transform.parent as RectTransform;
            var tabRect = (RectTransform)tab.transform;
            var barLayout = bar != null ? bar.GetComponent<HorizontalLayoutGroup>() : null;
            float extra = tabRect.rect.width + (barLayout != null ? barLayout.spacing : 0f);
            if (bar != null && extra > 0f)
            {
                bar.sizeDelta += new Vector2(extra, 0f);
                bar.anchoredPosition += new Vector2(extra * bar.pivot.x, 0f);   // keep its left edge
                var barElement = bar.GetComponent<LayoutElement>();
                if (barElement != null)
                {
                    if (barElement.preferredWidth > 0f) barElement.preferredWidth += extra;
                    if (barElement.minWidth > 0f) barElement.minWidth += extra;
                }
            }
            questTabImage = tab.GetComponent<Image>();
            if (questTabImage != null) questTabImage.color = Color.white;
            var tabText = tab.GetComponentInChildren<Text>(true);
            if (tabText != null) tabText.text = "Quest";
            var tabButton = tab.GetComponent<Button>();
            if (tabButton != null)
            {
                tabButton.onClick = new Button.ButtonClickedEvent();
                tabButton.onClick.AddListener(OpenQuestPage);
            }
            return tab;
        }

        public void OpenQuestPage()
        {
            if (questPage == null) return;
            settings.UI_GeneralSettings.SetActive(false);
            if (settings.UI_LabelSettings != null) settings.UI_LabelSettings.SetActive(false);
            settings.UI_GeneralSettingsBtn.color = Color.white;
            if (settings.UI_LabelSettingsBtn != null) settings.UI_LabelSettingsBtn.color = Color.white;
            questPage.SetActive(true);
            if (questTabImage != null) questTabImage.color = TabOnColour;
            Refresh();
            fitPending = true;
        }

        // The menu's own tabs (and opening the menu) show General or Contour Labels: hide the Quest page then.
        private void HideQuestPageIfOtherShown()
        {
            if (questPage == null || !questPage.activeSelf) return;
            bool otherShown = settings.UI_GeneralSettings.activeSelf
                              || (settings.UI_LabelSettings != null && settings.UI_LabelSettings.activeSelf);
            if (!otherShown) return;
            questPage.SetActive(false);
            if (questTabImage != null) questTabImage.color = Color.white;
            fitPending = true;
        }

        private void OnEnable()
        {
            Refresh();
            fitPending = true;
        }

        // The menu's green backing (MenuBG) is a fixed 628 tall, sized for the original rows, so the rows added
        // here hung below it. Grow it (and the menu) down to cover the General page's lowest row, keeping the top.
        private bool fitPending = true;

        private bool baseSaved;
        private Vector2 bgBaseSize, menuBaseSize, menuBasePos;
        private bool wasGeneral, wasLabels;

        private void LateUpdate()
        {
            if (settings == null || settings.UI_GeneralSettings == null) return;
            bool general = settings.UI_GeneralSettings.activeSelf;
            bool labels = settings.UI_LabelSettings != null && settings.UI_LabelSettings.activeSelf;
            if (general != wasGeneral || labels != wasLabels) fitPending = true;
            wasGeneral = general;
            wasLabels = labels;
            HideQuestPageIfOtherShown();
            if (!fitPending) return;
            GameObject page = general ? settings.UI_GeneralSettings
                            : questPage != null && questPage.activeInHierarchy ? questPage
                            : labels ? settings.UI_LabelSettings : null;
            if (page == null || !page.activeInHierarchy) return;
            fitPending = false;
            var menu = transform as RectTransform;
            Transform bgTransform = transform.Find("MenuBG");
            var bg = bgTransform as RectTransform;
            if (menu == null || bg == null) return;
            // Start from the scene's size each time, so a shorter page shrinks it back.
            if (!baseSaved)
            {
                baseSaved = true;
                bgBaseSize = bg.sizeDelta; menuBaseSize = menu.sizeDelta; menuBasePos = menu.anchoredPosition;
            }
            bg.sizeDelta = bgBaseSize; menu.sizeDelta = menuBaseSize; menu.anchoredPosition = menuBasePos;
            Canvas.ForceUpdateCanvases();
            float lowest = float.MaxValue;
            var corners = new Vector3[4];
            foreach (Transform row in page.transform)
            {
                var rt = row as RectTransform;
                if (rt == null || !row.gameObject.activeSelf || rt.rect.height <= 0f || rt.rect.height > 2000f) continue;
                rt.GetWorldCorners(corners);
                lowest = Mathf.Min(lowest, bg.InverseTransformPoint(corners[0]).y);
            }
            if (lowest == float.MaxValue) return;
            const float Padding = 15f;
            float bottom = bg.rect.yMin;
            float extra = Mathf.Max(0f, bottom - (lowest - Padding));
            if (extra < 1f) return;
            // MenuBG is centred on the menu, so growing both and moving the menu down by half keeps both tops put.
            bg.sizeDelta += new Vector2(0f, extra);
            menu.sizeDelta += new Vector2(0f, extra);
            menu.anchoredPosition -= new Vector2(0f, extra * (1f - menu.pivot.y));
        }

        // Shows the current values (the menu's own Start/refresh doesn't know these rows).
        public void Refresh()
        {
            if (vrCamera == null) return;
            if (wholeHandToggle != null && handSculpt != null) wholeHandToggle.SetIsOnWithoutNotify(handSculpt.WholeHand);
            if (layersToggle != null) layersToggle.SetIsOnWithoutNotify(SandboxVRCamera.ShowDigLayers);
            if (perfToggle != null) perfToggle.SetIsOnWithoutNotify(VRPerformance.ShowOverlay);
            if (hzToggle != null) hzToggle.SetIsOnWithoutNotify(VRPerformance.HighRefresh);
            if (halfResToggle != null) halfResToggle.SetIsOnWithoutNotify(SimQuality.HalfResolution);
            if (speedSlider != null && depthSource != null)
            {
                speedSlider.SetValueWithoutNotify(Mathf.Round(depthSource.SlideUpdateHz));
                if (speedText != null) speedText.UpdateText(speedSlider.value);
            }
            if (opacitySlider != null)
            {
                opacitySlider.SetValueWithoutNotify(Mathf.Round(vrCamera.MapOverlayOpacity * 100f));
                if (opacityText != null) opacityText.UpdateText(opacitySlider.value);
                opacitySlider.interactable = vrCamera.ShowSand && !vrCamera.SandOnly;
            }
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
    }
}
