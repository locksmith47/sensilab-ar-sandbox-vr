//
//  UI_SphWaterMenu.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using UnityEngine;
using UnityEngine.UI;
using ARSandbox.Volcano;

namespace ARSandbox.SphWater
{
    // SPH Water's page on the panel, built at startup from a copy of the Wind Simulation page (its title, slider
    // and toggle rows) plus copies of the Water page's button: a status line, Rain, Particles (how many the
    // fluid holds), Show particles, and Flood and Drain Water. Exit Simulation (the panel's own button) leaves it.
    public class UI_SphWaterMenu : MonoBehaviour
    {
        private SphWaterMode water;
        private Slider rainSlider, maxSlider;
        private Toggle showToggle;
        private Text statusText;
        private float nextStatus;

        public static GameObject Build(SphWaterMode water, UI_MenuManager menus)
        {
            if (menus.UI_WindSimulationMenu == null) return null;
            GameObject source = menus.UI_WindSimulationMenu;
            bool wasActive = source.activeSelf;
            source.SetActive(false);
            GameObject menu = Instantiate(source, source.transform.parent, false);
            source.SetActive(wasActive);
            menu.name = "SphWaterMenu";

            foreach (var old in menu.GetComponents<WindSimulation.UI_WindSimulationMenu>()) DestroyImmediate(old);
            var page = menu.AddComponent<UI_SphWaterMenu>();
            page.water = water;
            if (!page.Fill(menus))
            {
                Debug.LogWarning("[UI_SphWaterMenu] Couldn't find the wind page's parts; SPH water has no options page");
                Destroy(menu);
                return null;
            }
            return menu;
        }

        private bool Fill(UI_MenuManager menus)
        {
            foreach (Text t in GetComponentsInChildren<Text>(true))
                if (t.text.Contains("Wind")) t.text = t.text.Replace("Wind", "SPH Water");

            Transform panel = null;
            foreach (Transform t in GetComponentsInChildren<Transform>(true))
                if (t != transform && t.name == "WindSimulationMenu") { panel = t; break; }
            if (panel == null) return false;
            panel.name = "SphWaterOptions";
            Transform title = panel.Find("WindSpeedTitle");
            Transform sliderRow = panel.Find("WindSpeedSlider");
            Transform toggleRow = panel.Find("EnableWindToggle");
            Transform fill = panel.Find("ExtraFill");
            if (title == null || sliderRow == null || toggleRow == null) return false;
            foreach (Transform child in panel)
                if (child != title && child != sliderRow && child != toggleRow && child != fill)
                    Destroy(child.gameObject);
            int index = 0;

            // Status: a copy of the toggle row with its tick box hidden.
            GameObject status = Instantiate(toggleRow.gameObject, panel, false);
            status.name = "SphWaterStatus";
            status.transform.SetSiblingIndex(index++);
            Toggle statusToggle = status.GetComponentInChildren<Toggle>(true);
            if (statusToggle != null)
            {
                statusToggle.onValueChanged = new Toggle.ToggleEvent();
                statusToggle.interactable = false;
                if (statusToggle.targetGraphic != null) statusToggle.targetGraphic.gameObject.SetActive(false);
                if (statusToggle.graphic != null) statusToggle.graphic.gameObject.SetActive(false);
            }
            Transform description = VolcanoMode.FindDeep(status.transform, "Description");
            statusText = description != null ? description.GetComponent<Text>() : status.GetComponentInChildren<Text>(true);
            if (statusText != null)
            {
                statusText.horizontalOverflow = HorizontalWrapMode.Wrap;
                statusText.verticalOverflow = VerticalWrapMode.Truncate;
                statusText.resizeTextForBestFit = true;
                statusText.resizeTextMaxSize = statusText.fontSize;
                statusText.resizeTextMinSize = Mathf.Max(10, Mathf.RoundToInt(statusText.fontSize * 0.6f));
                statusText.text = "";
            }

            // Particles: copies of the title and slider rows, made before the originals are changed.
            GameObject maxTitle = Instantiate(title.gameObject, panel, false);
            GameObject maxRow = Instantiate(sliderRow.gameObject, panel, false);

            // Rain.
            title.SetSiblingIndex(index++);
            title.name = "RainTitle";
            foreach (Text t in title.GetComponentsInChildren<Text>(true)) t.text = "Rain";
            sliderRow.SetSiblingIndex(index++);
            sliderRow.name = "RainSlider";
            rainSlider = SetUpSlider(sliderRow, 0.25f, 3f, false, water.RainAmount, "Rain:", "x", 2, water.SetRainAmount);
            if (rainSlider == null) return false;
            SetText(sliderRow, "SliderMinTitle", "Drizzle");
            SetText(sliderRow, "SliderMaxTitle", "Downpour");

            // Particles (in 1024s).
            maxTitle.name = "ParticlesTitle";
            maxTitle.transform.SetSiblingIndex(index++);
            foreach (Text t in maxTitle.GetComponentsInChildren<Text>(true)) t.text = "Particles (more water, slower)";
            maxRow.name = "ParticlesSlider";
            maxRow.transform.SetSiblingIndex(index++);
            maxSlider = SetUpSlider(maxRow.transform, SphWaterMode.MinParticlesK, SphWaterMode.MaxParticlesK, true,
                                    water.MaxParticles / 1024f, "Particles:", "k", 0, water.SetMaxParticlesK);
            SetText(maxRow.transform, "SliderMinTitle", "Fewer");
            SetText(maxRow.transform, "SliderMaxTitle", "More");

            // Show particles.
            toggleRow.SetSiblingIndex(index++);
            toggleRow.name = "ShowParticlesToggle";
            showToggle = toggleRow.GetComponentInChildren<Toggle>(true);
            if (showToggle != null)
            {
                showToggle.onValueChanged = new Toggle.ToggleEvent();
                showToggle.SetIsOnWithoutNotify(water.ShowParticles);
                showToggle.onValueChanged.AddListener(water.SetShowParticles);
            }
            SetText(toggleRow, "Description", "Show particles");

            // Buttons: copies of the Water page's Reset Landscape button.
            Transform button = menus.UI_WaterSimulation != null
                ? VolcanoMode.FindDeep(menus.UI_WaterSimulation.transform, "ResetLandscapeBG") : null;
            if (button != null)
            {
                AddButton(button, panel, index++, "Flood", "Flood", water.Flood);
                AddButton(button, panel, index++, "DrainWater", "Drain Water", water.Drain);
            }
            if (fill != null) fill.SetAsLastSibling();
            return true;
        }

        private static Slider SetUpSlider(Transform row, float min, float max, bool whole, float value, string prefix,
                                          string suffix, int decimals, UnityEngine.Events.UnityAction<float> onChange)
        {
            Slider slider = row.GetComponentInChildren<Slider>(true);
            if (slider == null) return null;
            slider.onValueChanged = new Slider.SliderEvent();
            slider.wholeNumbers = whole;
            slider.minValue = min;
            slider.maxValue = max;
            slider.SetValueWithoutNotify(value);
            var sliderText = slider.GetComponent<UI_SliderText>();
            if (sliderText == null) sliderText = row.GetComponentInChildren<UI_SliderText>(true);
            if (sliderText != null)
            {
                sliderText.TextPrefix = prefix;
                sliderText.TextSuffix = suffix;
                sliderText.ValueScale = 1;
                sliderText.DecimalsToShow = decimals;
                sliderText.UseValueStrings = false;
                slider.onValueChanged.AddListener(sliderText.UpdateText);
                sliderText.UpdateText(value);
            }
            slider.onValueChanged.AddListener(onChange);
            return slider;
        }

        private static void AddButton(Transform template, Transform panel, int index, string name, string label,
                                      UnityEngine.Events.UnityAction action)
        {
            GameObject copy = Instantiate(template.gameObject, panel, false);
            copy.name = name;
            copy.SetActive(true);
            copy.transform.SetSiblingIndex(index);
            foreach (Text t in copy.GetComponentsInChildren<Text>(true)) t.text = label;
            Button b = copy.GetComponentInChildren<Button>(true);
            if (b == null) return;
            b.onClick = new Button.ButtonClickedEvent();
            b.onClick.AddListener(action);
        }

        private static void SetText(Transform row, string child, string text)
        {
            Transform t = VolcanoMode.FindDeep(row, child);
            if (t == null) return;
            var label = t.GetComponent<Text>();
            if (label != null) label.text = text;
        }

        private void OnEnable()
        {
            if (water == null) return;
            if (rainSlider != null) rainSlider.SetValueWithoutNotify(water.RainAmount);
            if (maxSlider != null) maxSlider.SetValueWithoutNotify(water.MaxParticles / 1024f);
            if (showToggle != null) showToggle.SetIsOnWithoutNotify(water.ShowParticles);
        }

        private void Update()
        {
            if (statusText == null || water == null || Time.time < nextStatus) return;
            nextStatus = Time.time + 0.25f;
            string s = water.isActiveAndEnabled ? water.Status : "";
            if (statusText.text != s) statusText.text = s;
        }
    }
}
