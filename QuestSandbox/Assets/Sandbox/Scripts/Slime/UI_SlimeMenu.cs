//
//  UI_SlimeMenu.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using UnityEngine;
using UnityEngine.UI;

namespace ARSandbox.Slime
{
    // Slime mode's page on the panel, built at startup from a copy of the Wind Simulation page (its title and
    // slider rows) plus copies of the Water page's button: Species (1 to 4), Sand (valleys to peaks), and
    // New Species and Restart. Exit Simulation (the panel's own button) leaves the mode.
    public class UI_SlimeMenu : MonoBehaviour
    {
        private SlimeMode slime;
        private Slider speciesSlider, sandSlider;
        private UI_SliderText sandText;

        private static readonly string[] SpeciesLabels = { "", "1", "2", "3", "4" };

        public static GameObject Build(SlimeMode slime, UI_MenuManager menus)
        {
            if (menus.UI_WindSimulationMenu == null) return null;
            GameObject source = menus.UI_WindSimulationMenu;
            bool wasActive = source.activeSelf;
            source.SetActive(false);
            GameObject menu = Instantiate(source, source.transform.parent, false);
            source.SetActive(wasActive);
            menu.name = "SlimeMenu";

            foreach (var old in menu.GetComponents<WindSimulation.UI_WindSimulationMenu>()) DestroyImmediate(old);
            var page = menu.AddComponent<UI_SlimeMenu>();
            page.slime = slime;
            if (!page.Fill(menus))
            {
                Debug.LogWarning("[UI_SlimeMenu] Couldn't find the wind page's parts; slime mode has no options page");
                Destroy(menu);
                return null;
            }
            return menu;
        }

        private bool Fill(UI_MenuManager menus)
        {
            foreach (Text t in GetComponentsInChildren<Text>(true))
                if (t.text.Contains("Wind")) t.text = t.text.Replace("Wind", "Slime");

            Transform panel = null;
            foreach (Transform t in GetComponentsInChildren<Transform>(true))
                if (t != transform && t.name == "WindSimulationMenu") { panel = t; break; }
            if (panel == null) return false;
            panel.name = "SlimeOptions";
            Transform title = panel.Find("WindSpeedTitle");
            Transform sliderRow = panel.Find("WindSpeedSlider");
            Transform fill = panel.Find("ExtraFill");
            if (title == null || sliderRow == null) return false;
            foreach (Transform child in panel)
                if (child != title && child != sliderRow && child != fill)
                    Destroy(child.gameObject);
            int index = 0;

            Transform sandTitle = Instantiate(title.gameObject, panel, false).transform;
            Transform sandRow = Instantiate(sliderRow.gameObject, panel, false).transform;

            // Species.
            title.SetSiblingIndex(index++);
            title.name = "SpeciesTitle";
            foreach (Text t in title.GetComponentsInChildren<Text>(true)) t.text = "Species";
            sliderRow.SetSiblingIndex(index++);
            sliderRow.name = "SpeciesSlider";
            UI_SliderText unused;
            speciesSlider = SetUpSlider(sliderRow, 1, SlimeSim.MaxSpecies, true, slime.SpeciesCount, "Species:", "",
                                        SpeciesLabels, 0, out unused);
            if (speciesSlider == null) return false;
            speciesSlider.onValueChanged.AddListener(slime.SetSpeciesCount);
            SetText(sliderRow, "SliderMinTitle", "One");
            SetText(sliderRow, "SliderMaxTitle", "Four");

            // Sand: which way the slime goes on slopes.
            sandTitle.SetSiblingIndex(index++);
            sandTitle.name = "SandTitle";
            foreach (Text t in sandTitle.GetComponentsInChildren<Text>(true)) t.text = "Sand";
            sandRow.SetSiblingIndex(index++);
            sandRow.name = "SandSlider";
            sandSlider = SetUpSlider(sandRow, -1f, 1f, false, slime.SandPull, "Sand:", "", null, 2, out sandText);
            if (sandSlider == null) return false;
            sandSlider.onValueChanged = new Slider.SliderEvent();
            sandSlider.onValueChanged.AddListener(v => { slime.SetSandPull(v); ShowSand(v); });
            ShowSand(slime.SandPull);
            SetText(sandRow, "SliderMinTitle", "Valleys");
            SetText(sandRow, "SliderMaxTitle", "Peaks");

            // Buttons: copies of the Water page's Reset Landscape button.
            Transform button = menus.UI_WaterSimulation != null
                ? Volcano.VolcanoMode.FindDeep(menus.UI_WaterSimulation.transform, "ResetLandscapeBG") : null;
            if (button != null)
            {
                AddButton(button, panel, index++, "NewSpecies", "New Species", slime.NewSpecies);
                AddButton(button, panel, index++, "RestartSlime", "Restart", slime.Restart);
            }
            if (fill != null) fill.SetAsLastSibling();
            return true;
        }

        private void ShowSand(float v)
        {
            if (sandText == null || sandText.UI_Text == null) return;
            int percent = Mathf.RoundToInt(Mathf.Abs(v) * 100);
            sandText.UI_Text.text = percent < 5 ? "Sand: off" : (v < 0 ? "Valleys " : "Peaks ") + percent + "%";
        }

        private static Slider SetUpSlider(Transform row, float min, float max, bool whole, float value, string prefix,
                                          string suffix, string[] labels, int decimals, out UI_SliderText text)
        {
            text = null;
            Slider slider = row.GetComponentInChildren<Slider>(true);
            if (slider == null) return null;
            slider.onValueChanged = new Slider.SliderEvent();
            slider.wholeNumbers = whole;
            slider.minValue = min;
            slider.maxValue = max;
            slider.SetValueWithoutNotify(value);
            text = slider.GetComponent<UI_SliderText>();
            if (text == null) text = row.GetComponentInChildren<UI_SliderText>(true);
            if (text != null)
            {
                text.TextPrefix = prefix;
                text.TextSuffix = suffix;
                text.ValueScale = 1;
                text.DecimalsToShow = decimals;
                text.UseValueStrings = labels != null;
                text.ValueStrings = labels ?? new string[0];
                slider.onValueChanged.AddListener(text.UpdateText);
                text.UpdateText(value);
            }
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
            Transform t = Volcano.VolcanoMode.FindDeep(row, child);
            if (t == null) return;
            var label = t.GetComponent<Text>();
            if (label != null) label.text = text;
        }

        private void OnEnable()
        {
            if (slime == null) return;
            if (speciesSlider != null) speciesSlider.SetValueWithoutNotify(slime.SpeciesCount);
            if (sandSlider != null) sandSlider.SetValueWithoutNotify(slime.SandPull);
            ShowSand(slime.SandPull);
        }
    }
}
