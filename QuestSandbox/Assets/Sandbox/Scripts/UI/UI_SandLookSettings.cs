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
                        speedText.TextPrefix = "Slide updates:";
                        speedText.TextSuffix = "/s";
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
            built = new[] { title, row, speedRow, handCopy, perfCopy, hzCopy, halfCopy };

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

        private void OnEnable()
        {
            Refresh();
            fitPending = true;
        }

        // The menu's green backing (MenuBG) is a fixed 628 tall, sized for the original rows, so the rows added
        // here hung below it. Grow it (and the menu) down to cover the General page's lowest row, keeping the top.
        private bool fitPending = true;

        private void LateUpdate()
        {
            if (!fitPending || settings == null || settings.UI_GeneralSettings == null) return;
            if (!settings.UI_GeneralSettings.activeInHierarchy) return;
            fitPending = false;
            var menu = transform as RectTransform;
            Transform bgTransform = transform.Find("MenuBG");
            var bg = bgTransform as RectTransform;
            if (menu == null || bg == null) return;
            Canvas.ForceUpdateCanvases();
            float lowest = float.MaxValue;
            var corners = new Vector3[4];
            foreach (Transform row in settings.UI_GeneralSettings.transform)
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
