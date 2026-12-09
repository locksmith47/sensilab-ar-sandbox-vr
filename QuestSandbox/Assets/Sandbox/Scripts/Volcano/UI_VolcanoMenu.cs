//
//  UI_VolcanoMenu.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using UnityEngine;
using UnityEngine.UI;

namespace ARSandbox.Volcano
{
    // Volcano mode's page on the panel, built at startup from a copy of the Wind Simulation page (its title, a
    // slider row and a toggle row) plus copies of the Water page's button: a status line (what the sand search
    // found), Eruption Size, "Erupt by itself", and Build Volcano, Erupt Now and Clear Lava.
    // Exit Simulation (the panel's own button) leaves the mode.
    public class UI_VolcanoMenu : MonoBehaviour
    {
        private VolcanoMode volcano;
        private Slider sizeSlider;
        private Toggle autoToggle;
        private Text statusText;
        private float nextStatus;

        public static GameObject Build(VolcanoMode volcano, UI_MenuManager menus)
        {
            if (menus.UI_WindSimulationMenu == null) return null;
            GameObject source = menus.UI_WindSimulationMenu;
            bool wasActive = source.activeSelf;
            source.SetActive(false);
            GameObject menu = Instantiate(source, source.transform.parent, false);
            source.SetActive(wasActive);
            menu.name = "VolcanoMenu";

            foreach (var old in menu.GetComponents<WindSimulation.UI_WindSimulationMenu>()) DestroyImmediate(old);
            var page = menu.AddComponent<UI_VolcanoMenu>();
            page.volcano = volcano;
            if (!page.Fill(menus))
            {
                Debug.LogWarning("[UI_VolcanoMenu] Couldn't find the wind page's parts; volcano mode has no options page");
                Destroy(menu);
                return null;
            }
            return menu;
        }

        private bool Fill(UI_MenuManager menus)
        {
            foreach (Text t in GetComponentsInChildren<Text>(true))
                if (t.text.Contains("Wind")) t.text = t.text.Replace("Wind", "Volcano");

            Transform panel = null;
            foreach (Transform t in GetComponentsInChildren<Transform>(true))
                if (t != transform && t.name == "WindSimulationMenu") { panel = t; break; }
            if (panel == null) return false;
            panel.name = "VolcanoOptions";
            Transform title = panel.Find("WindSpeedTitle");
            Transform sliderRow = panel.Find("WindSpeedSlider");
            Transform toggleRow = panel.Find("EnableWindToggle");
            Transform fill = panel.Find("ExtraFill");
            if (title == null || sliderRow == null || toggleRow == null) return false;
            foreach (Transform child in panel)
                if (child != title && child != sliderRow && child != toggleRow && child != fill)
                    Destroy(child.gameObject);
            int index = 0;

            // Status: a copy of the toggle row with its tick box hidden (a wide, white row to read from).
            GameObject status = Instantiate(toggleRow.gameObject, panel, false);
            status.name = "VolcanoStatus";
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

            // Eruption size.
            title.SetSiblingIndex(index++);
            title.name = "EruptionSizeTitle";
            foreach (Text t in title.GetComponentsInChildren<Text>(true)) t.text = "Eruption Size";
            sliderRow.SetSiblingIndex(index++);
            sliderRow.name = "EruptionSizeSlider";
            sizeSlider = sliderRow.GetComponentInChildren<Slider>(true);
            if (sizeSlider == null) return false;
            sizeSlider.onValueChanged = new Slider.SliderEvent();
            sizeSlider.wholeNumbers = false;
            sizeSlider.minValue = 0.25f;
            sizeSlider.maxValue = 3f;
            sizeSlider.SetValueWithoutNotify(volcano.EruptionSize);
            var sliderText = sizeSlider.GetComponent<UI_SliderText>();
            if (sliderText == null) sliderText = sliderRow.GetComponentInChildren<UI_SliderText>(true);
            if (sliderText != null)
            {
                sliderText.TextPrefix = "Size:";
                sliderText.TextSuffix = "x";
                sliderText.ValueScale = 1;
                sliderText.DecimalsToShow = 2;
                sliderText.UseValueStrings = false;
                sizeSlider.onValueChanged.AddListener(sliderText.UpdateText);
                sliderText.UpdateText(volcano.EruptionSize);
            }
            sizeSlider.onValueChanged.AddListener(volcano.SetEruptionSize);
            SetText(sliderRow, "SliderMinTitle", "Small");
            SetText(sliderRow, "SliderMaxTitle", "Big");

            // Erupt by itself.
            toggleRow.SetSiblingIndex(index++);
            toggleRow.name = "AutoEruptToggle";
            autoToggle = toggleRow.GetComponentInChildren<Toggle>(true);
            if (autoToggle != null)
            {
                autoToggle.onValueChanged = new Toggle.ToggleEvent();
                autoToggle.SetIsOnWithoutNotify(volcano.AutoErupt);
                autoToggle.onValueChanged.AddListener(volcano.SetAutoErupt);
            }
            SetText(toggleRow, "Description", "Erupt by itself");

            // Buttons: copies of the Water page's Reset Landscape button.
            Transform button = menus.UI_WaterSimulation != null
                ? VolcanoMode.FindDeep(menus.UI_WaterSimulation.transform, "ResetLandscapeBG") : null;
            if (button != null)
            {
                AddButton(button, panel, index++, "BuildVolcano", "Build Volcano", volcano.BuildVolcano);
                AddButton(button, panel, index++, "EruptNow", "Erupt Now", volcano.EruptNow);
                AddButton(button, panel, index++, "ClearLava", "Clear Lava", volcano.ClearLava);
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
            Transform t = VolcanoMode.FindDeep(row, child);
            if (t == null) return;
            var label = t.GetComponent<Text>();
            if (label != null) label.text = text;
        }

        private void OnEnable()
        {
            if (volcano == null) return;
            if (sizeSlider != null) sizeSlider.SetValueWithoutNotify(volcano.EruptionSize);
            if (autoToggle != null) autoToggle.SetIsOnWithoutNotify(volcano.AutoErupt);
        }

        private void Update()
        {
            if (statusText == null || volcano == null || Time.time < nextStatus) return;
            nextStatus = Time.time + 0.25f;
            string s = volcano.isActiveAndEnabled ? volcano.Status : "";
            if (statusText.text != s) statusText.text = s;
        }
    }
}
