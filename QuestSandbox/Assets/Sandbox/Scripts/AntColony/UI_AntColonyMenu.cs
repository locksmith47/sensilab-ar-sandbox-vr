//
//  UI_AntColonyMenu.cs
//
//  Ant Colony mode's page on the panel, built at startup from a copy of the Wind Simulation page (its title, a
//  slider row and a toggle row) plus copies of the Water page's button, like the volcano page: a status line (what
//  just happened), a graph of the ants out and in the nest, what a hand held over the sand drops (a food, a spider, a
//  grasshopper or rain) and a button that drops one (or rains on the nest), Water Level, "Dirt and grass ground", "Show scent trails" and New Colony. Exit Simulation (the panel's own button) leaves the mode.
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
        private AntColonyGraph graph;
        private Text newColonyText;
        private readonly Image[] foodFrames = new Image[FoodSource.Types], animalFrames = new Image[3];
        private static readonly AgentKind[] Animals = { AgentKind.Spider, AgentKind.Grasshopper };
        private Text dropText;
        private static readonly Color Picked = new Color(0.12f, 0.12f, 0.14f, 1f), NotPicked = new Color(1f, 1f, 1f, 0.392f);
        // As on the page, three to a row.
        private static readonly int[] FoodOrder =
        {
            FoodSource.Blueberries, FoodSource.Strawberry, FoodSource.Raspberry, FoodSource.Seeds, FoodSource.Sugar, FoodSource.Crumbs,
        };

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
            Transform pairRow = panel.Find("HemisphereRadioButtons");
            if (title == null || sliderRow == null || toggleRow == null || pairRow == null) return false;
            foreach (Transform child in panel)
                if (child != title && child != sliderRow && child != toggleRow && child != fill && child != pairRow)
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

            // The colony over time.
            graph = AntColonyGraph.Add(panel, toggleRow, statusText, mode);
            graph.transform.parent.SetSiblingIndex(index++);

            // What the hand drops: the foods, then the animals.
            Transform foodTitle = Instantiate(title.gameObject, panel, false).transform;
            foodTitle.name = "FoodTitle";
            foodTitle.SetSiblingIndex(index++);
            foreach (Text t in foodTitle.GetComponentsInChildren<Text>(true)) t.text = "Drop from Your Hand";
            for (int r = 0; r < 2; r++)
            {
                Transform row = Instantiate(pairRow.gameObject, panel, false).transform;
                row.name = "FoodRow" + r;
                row.SetSiblingIndex(index++);
                int first = r * 3;
                if (!FillRow(row, 3, i => FoodSource.Names[FoodOrder[first + i]], i => { mode.SetFoodType(FoodOrder[first + i]); ShowFood(); },
                             (i, frame) => foodFrames[FoodOrder[first + i]] = frame)) return false;
            }
            pairRow.name = "AnimalRow";
            pairRow.SetSiblingIndex(index++);
            // Spider, Grasshopper, and Rain (third, as the food rows have three).
            if (!FillRow(pairRow, 3, i => i == 0 ? "Spider" : i == 1 ? "Grasshopper" : "Rain",
                         i => { if (i < Animals.Length) mode.SetAnimalInHand(Animals[i]); else mode.SetRainInHand(); ShowFood(); },
                         (i, frame) => animalFrames[i] = frame)) return false;
            Transform button = menus.UI_WaterSimulation != null
                ? AntColonyMode.FindDeep(menus.UI_WaterSimulation.transform, "ResetLandscapeBG") : null;
            if (button != null) dropText = AddButton(button, panel, index++, "DropFood", "Drop Food", mode.DropPicked);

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

            if (button != null) newColonyText = AddButton(button, panel, index++, "NewColony", "New Colony", mode.NewColonyButton);
            ShowFood();
            if (fill != null) fill.SetAsLastSibling();
            return true;
        }

        // A copy of the wind page's pair of buttons, filled with `count` of them.
        private static bool FillRow(Transform row, int count, System.Func<int, string> label, System.Action<int> action, System.Action<int, Image> frame)
        {
            Transform group = row.childCount > 0 ? row.GetChild(0) : null;
            if (group == null || group.childCount == 0) return false;
            GameObject template = group.GetChild(0).gameObject;
            for (int i = group.childCount - 1; i >= 1; i--) DestroyImmediate(group.GetChild(i).gameObject);
            for (int i = 0; i < count; i++)
            {
                GameObject item = i == 0 ? template : Instantiate(template, group, false);
                int which = i;
                item.name = label(i).Replace(" ", "");
                Button button = item.GetComponentInChildren<Button>(true);
                if (button == null) return false;
                button.onClick = new Button.ButtonClickedEvent();
                button.onClick.AddListener(() => action(which));
                foreach (Text t in item.GetComponentsInChildren<Text>(true))
                {
                    t.text = label(i);
                    t.resizeTextForBestFit = true;
                    t.resizeTextMaxSize = t.fontSize;
                    t.resizeTextMinSize = 10;
                    t.horizontalOverflow = HorizontalWrapMode.Wrap;
                    t.verticalOverflow = VerticalWrapMode.Truncate;
                }
                var image = item.GetComponent<Image>();
                if (image != null) image.color = NotPicked;
                if (frame != null) frame(i, image);
            }
            return true;
        }

        private void ShowFood()
        {
            bool rain = mode.RainInHand;
            bool food = !rain && mode.InHand == AgentKind.Berry;
            for (int i = 0; i < foodFrames.Length; i++) if (foodFrames[i] != null) foodFrames[i].color = food && i == mode.FoodType ? Picked : NotPicked;
            for (int i = 0; i < animalFrames.Length; i++)
            {
                if (animalFrames[i] == null) continue;
                bool picked = i < Animals.Length ? !rain && mode.InHand == Animals[i] : rain;
                animalFrames[i].color = picked ? Picked : NotPicked;
            }
            if (dropText != null)
                dropText.text = rain ? "Rain on the Nest" : food ? "Drop Food" : mode.InHand == AgentKind.Spider ? "Drop a Spider" : "Drop a Grasshopper";
        }

        private static Text AddButton(Transform template, Transform panel, int index, string name, string label,
                                      UnityEngine.Events.UnityAction action)
        {
            GameObject copy = Instantiate(template.gameObject, panel, false);
            copy.name = name;
            copy.SetActive(true);
            copy.transform.SetSiblingIndex(index);
            foreach (Text t in copy.GetComponentsInChildren<Text>(true)) t.text = label;
            Button b = copy.GetComponentInChildren<Button>(true);
            if (b == null) return null;
            b.onClick = new Button.ButtonClickedEvent();
            b.onClick.AddListener(action);
            return copy.GetComponentInChildren<Text>(true);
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
            ShowFood();
        }

        private void Update()
        {
            if (statusText == null || mode == null || Time.time < nextStatus) return;
            nextStatus = Time.time + 0.25f;
            string s = mode.isActiveAndEnabled ? mode.Status : "";
            if (statusText.text != s) statusText.text = s;
            string again = mode.WaitingForQueen ? "Place Queen for Me" : "New Colony";
            if (newColonyText != null && newColonyText.text != again) newColonyText.text = again;
        }
    }
}
