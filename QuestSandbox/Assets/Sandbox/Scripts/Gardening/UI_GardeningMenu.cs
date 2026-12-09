//
//  UI_GardeningMenu.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using UnityEngine;
using UnityEngine.UI;

namespace ARSandbox.Gardening
{
    // Gardening mode's page on the panel, built at startup from a copy of the Wind Simulation page (its title,
    // a slider row and a toggle row) plus copies of the Water page's button: Growth Speed, "Sun lights the sand",
    // Water Everything, Clear Garden and Reset Tools. Exit Simulation (the panel's own button) leaves the mode.
    public class UI_GardeningMenu : MonoBehaviour
    {
        private GardeningMode garden;
        private Slider speedSlider;
        private Toggle sunToggle;

        public static GameObject Build(GardeningMode garden, UI_MenuManager menus)
        {
            if (menus.UI_WindSimulationMenu == null) return null;
            GameObject source = menus.UI_WindSimulationMenu;
            bool wasActive = source.activeSelf;
            source.SetActive(false);
            GameObject menu = Instantiate(source, source.transform.parent, false);
            source.SetActive(wasActive);
            menu.name = "GardeningMenu";

            foreach (var old in menu.GetComponents<WindSimulation.UI_WindSimulationMenu>()) DestroyImmediate(old);
            var page = menu.AddComponent<UI_GardeningMenu>();
            page.garden = garden;
            if (!page.Fill(menus))
            {
                Debug.LogWarning("[UI_GardeningMenu] Couldn't find the wind page's parts; gardening has no options page");
                Destroy(menu);
                return null;
            }
            return menu;
        }

        private bool Fill(UI_MenuManager menus)
        {
            foreach (Text t in GetComponentsInChildren<Text>(true))
                if (t.text.Contains("Wind")) t.text = t.text.Replace("Wind", "Garden");

            Transform panel = GardeningMode.FindDeep(transform, "WindSimulationMenu");
            if (panel == transform) panel = null;
            if (panel == null)
                foreach (Transform t in GetComponentsInChildren<Transform>(true))
                    if (t != transform && t.name == "WindSimulationMenu") { panel = t; break; }
            if (panel == null) return false;
            panel.name = "GardeningOptions";
            Transform title = panel.Find("WindSpeedTitle");
            Transform sliderRow = panel.Find("WindSpeedSlider");
            Transform toggleRow = panel.Find("EnableWindToggle");
            Transform fill = panel.Find("ExtraFill");
            if (title == null || sliderRow == null || toggleRow == null) return false;
            foreach (Transform child in panel)
                if (child != title && child != sliderRow && child != toggleRow && child != fill)
                    Destroy(child.gameObject);
            int index = 0;
            // Growth speed.
            title.SetSiblingIndex(index++);
            title.name = "GrowthSpeedTitle";
            foreach (Text t in title.GetComponentsInChildren<Text>(true)) t.text = "Growth Speed";
            sliderRow.SetSiblingIndex(index++);
            sliderRow.name = "GrowthSpeedSlider";
            speedSlider = sliderRow.GetComponentInChildren<Slider>(true);
            if (speedSlider == null) return false;
            speedSlider.onValueChanged = new Slider.SliderEvent();
            speedSlider.wholeNumbers = false;
            speedSlider.minValue = 0.25f;
            speedSlider.maxValue = 4f;
            speedSlider.SetValueWithoutNotify(garden.GrowthSpeed);
            var sliderText = speedSlider.GetComponent<UI_SliderText>();
            if (sliderText == null) sliderText = sliderRow.GetComponentInChildren<UI_SliderText>(true);
            if (sliderText != null)
            {
                sliderText.TextPrefix = "Speed:";
                sliderText.TextSuffix = "x";
                sliderText.ValueScale = 1;
                sliderText.DecimalsToShow = 2;
                sliderText.UseValueStrings = false;
                speedSlider.onValueChanged.AddListener(sliderText.UpdateText);
                sliderText.UpdateText(garden.GrowthSpeed);
            }
            speedSlider.onValueChanged.AddListener(garden.SetGrowthSpeed);
            SetText(sliderRow, "SliderMinTitle", "Slow");
            SetText(sliderRow, "SliderMaxTitle", "Fast");

            // Sun lights the sand.
            toggleRow.SetSiblingIndex(index++);
            toggleRow.name = "SunLightsSandToggle";
            sunToggle = toggleRow.GetComponentInChildren<Toggle>(true);
            if (sunToggle != null)
            {
                sunToggle.onValueChanged = new Toggle.ToggleEvent();
                sunToggle.SetIsOnWithoutNotify(garden.SunLightsSand);
                sunToggle.onValueChanged.AddListener(garden.SetSunLightsSand);
            }
            SetText(toggleRow, "Description", "Sun lights the sand");

            // Buttons: copies of the Water page's Reset Landscape button.
            Transform button = menus.UI_WaterSimulation != null
                ? GardeningMode.FindDeep(menus.UI_WaterSimulation.transform, "ResetLandscapeBG") : null;
            if (button != null)
            {
                AddButton(button, panel, index++, "WaterEverything", "Water Everything", garden.WaterEverything);
                AddButton(button, panel, index++, "ClearGarden", "Clear Garden", garden.ClearGarden);
                AddButton(button, panel, index++, "ResetTools", "Reset Tools", garden.ResetTools);
            }
            if (fill != null) fill.SetAsLastSibling();
            return true;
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
            Transform t = GardeningMode.FindDeep(row, child);
            if (t == null) return;
            var label = t.GetComponent<Text>();
            if (label != null) label.text = text;
        }

        private void OnEnable()
        {
            if (garden == null) return;
            if (speedSlider != null) speedSlider.SetValueWithoutNotify(garden.GrowthSpeed);
            if (sunToggle != null) sunToggle.SetIsOnWithoutNotify(garden.SunLightsSand);
        }
    }
}
