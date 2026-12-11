//
//  UI_AntColonyMenu.cs
//
//  Ant Colony mode's page on the panel, built at startup from a copy of the Wind Simulation page (its title, a
//  slider row and a toggle row) plus copies of the Water page's button, like the volcano page: a status line
//  (the colony's numbers and what just happened), Water Level, "Dirt and grass ground", "Show scent trails", and Drop Food, Add Spider,
//  Add Grasshopper and New Colony. Exit Simulation (the panel's own button) leaves the mode.
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using UnityEngine;
using UnityEngine.UI;

namespace ARSandbox.AntColony
{
    public class UI_AntColonyMenu : MonoBehaviour
    {
        private AntColonyMode mode;
        private Slider waterSlider;
        private UI_SliderText waterText;
        private Toggle scentToggle, groundToggle;
        private Text statusText;
        private float nextStatus;

        public static GameObject Build(AntColonyMode mode, UI_MenuManager menus)
        {
            if (menus.UI_WindSimulationMenu == null) return null;
            GameObject source = menus.UI_WindSimulationMenu;
            bool wasActive = source.activeSelf;
            source.SetActive(false);
            GameObject menu = Instantiate(source, source.transform.parent, false);
            source.SetActive(wasActive);
            menu.name = "AntColonyMenu";

            foreach (var old in menu.GetComponents<WindSimulation.UI_WindSimulationMenu>()) DestroyImmediate(old);
            var page = menu.AddComponent<UI_AntColonyMenu>();
            page.mode = mode;
            if (!page.Fill(menus))
            {
                Debug.LogWarning("[UI_AntColonyMenu] Couldn't find the wind page's parts; ant colony mode has no options page");
                Destroy(menu);
                return null;
            }
            return menu;
        }

        private bool Fill(UI_MenuManager menus)
        {
            foreach (Text t in GetComponentsInChildren<Text>(true))
                if (t.text.Contains("Wind")) t.text = t.text.Replace("Wind Simulation", "Ant Colony").Replace("Wind", "Ant Colony");

            Transform panel = null;
            foreach (Transform t in GetComponentsInChildren<Transform>(true))
                if (t != transform && t.name == "WindSimulationMenu") { panel = t; break; }
            if (panel == null) return false;
            panel.name = "AntColonyOptions";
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
            status.name = "AntColonyStatus";
            status.transform.SetSiblingIndex(index++);
            Toggle statusToggle = status.GetComponentInChildren<Toggle>(true);
            if (statusToggle != null)
            {
                statusToggle.onValueChanged = new Toggle.ToggleEvent();
                statusToggle.interactable = false;
                if (statusToggle.targetGraphic != null) statusToggle.targetGraphic.gameObject.SetActive(false);
                if (statusToggle.graphic != null) statusToggle.graphic.gameObject.SetActive(false);
            }
            Transform description = AntColonyMode.FindDeep(status.transform, "Description");
            statusText = description != null ? description.GetComponent<Text>() : status.GetComponentInChildren<Text>(true);
            if (statusText != null)
            {
                statusText.horizontalOverflow = HorizontalWrapMode.Wrap;
                statusText.verticalOverflow = VerticalWrapMode.Truncate;
                statusText.resizeTextForBestFit = true;
                statusText.resizeTextMaxSize = statusText.fontSize;
                statusText.resizeTextMinSize = Mathf.Max(10, Mathf.RoundToInt(statusText.fontSize * 0.55f));
                statusText.text = "";
            }

            // Water level.
            title.SetSiblingIndex(index++);
            title.name = "WaterLevelTitle";
            foreach (Text t in title.GetComponentsInChildren<Text>(true)) t.text = "Water Level";
            sliderRow.SetSiblingIndex(index++);
            sliderRow.name = "WaterLevelSlider";
            waterSlider = sliderRow.GetComponentInChildren<Slider>(true);
            if (waterSlider == null) return false;
            waterSlider.onValueChanged = new Slider.SliderEvent();
            waterSlider.wholeNumbers = false;
            waterSlider.minValue = 0f;
            waterSlider.maxValue = 0.6f;
            waterSlider.SetValueWithoutNotify(mode.WaterLevel);
            var sliderText = waterSlider.GetComponent<UI_SliderText>();
            if (sliderText == null) sliderText = sliderRow.GetComponentInChildren<UI_SliderText>(true);
            waterText = sliderText;
            if (sliderText != null)
            {
                sliderText.TextPrefix = "Water:";
                sliderText.TextSuffix = "%";
                sliderText.ValueScale = 100;
                sliderText.DecimalsToShow = 0;
                sliderText.UseValueStrings = false;
                waterSlider.onValueChanged.AddListener(sliderText.UpdateText);
                sliderText.UpdateText(mode.WaterLevel);
            }
            waterSlider.onValueChanged.AddListener(mode.SetWaterLevel);
            SetText(sliderRow, "SliderMinTitle", "Dry");
            SetText(sliderRow, "SliderMaxTitle", "Flooded");

            // Dirt and grass (a copy of the toggle row, made before it's changed).
            GameObject groundRow = Instantiate(toggleRow.gameObject, panel, false);
            groundRow.name = "NaturalGroundToggle";
            groundRow.transform.SetSiblingIndex(index++);
            groundToggle = groundRow.GetComponentInChildren<Toggle>(true);
            if (groundToggle != null)
            {
                groundToggle.onValueChanged = new Toggle.ToggleEvent();
                groundToggle.SetIsOnWithoutNotify(mode.NaturalGround);
                groundToggle.onValueChanged.AddListener(mode.SetNaturalGround);
            }
            SetText(groundRow.transform, "Description", "Dirt and grass ground");

            // Scent trails.
            toggleRow.SetSiblingIndex(index++);
            toggleRow.name = "ShowScentToggle";
            scentToggle = toggleRow.GetComponentInChildren<Toggle>(true);
            if (scentToggle != null)
            {
                scentToggle.onValueChanged = new Toggle.ToggleEvent();
                scentToggle.SetIsOnWithoutNotify(mode.ShowScent);
                scentToggle.onValueChanged.AddListener(mode.SetShowScent);
            }
            SetText(toggleRow, "Description", "Show scent trails");

            // Buttons: copies of the Water page's Reset Landscape button.
            Transform button = menus.UI_WaterSimulation != null
                ? AntColonyMode.FindDeep(menus.UI_WaterSimulation.transform, "ResetLandscapeBG") : null;
            if (button != null)
            {
                AddButton(button, panel, index++, "DropFood", "Drop Food", mode.DropFood);
                AddButton(button, panel, index++, "AddSpider", "Add Spider", mode.AddSpider);
                AddButton(button, panel, index++, "AddGrasshopper", "Add Grasshopper", mode.AddGrasshopper);
                AddButton(button, panel, index++, "NewColony", "New Colony", mode.NewColony);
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
            Transform t = AntColonyMode.FindDeep(row, child);
            if (t == null) return;
            var label = t.GetComponent<Text>();
            if (label != null) label.text = text;
        }

        private void OnEnable()
        {
            if (mode == null) return;
            if (waterSlider != null) waterSlider.SetValueWithoutNotify(mode.WaterLevel);
            if (waterText != null) waterText.UpdateText(mode.WaterLevel);
            if (scentToggle != null) scentToggle.SetIsOnWithoutNotify(mode.ShowScent);
            if (groundToggle != null) groundToggle.SetIsOnWithoutNotify(mode.NaturalGround);
        }

        private void Update()
        {
            if (statusText == null || mode == null || Time.time < nextStatus) return;
            nextStatus = Time.time + 0.25f;
            string s = mode.isActiveAndEnabled ? mode.Status : "";
            if (statusText.text != s) statusText.text = s;
        }
    }
}
