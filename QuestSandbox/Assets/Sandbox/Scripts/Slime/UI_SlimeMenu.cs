//
//  UI_SlimeMenu.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using UnityEngine;
using UnityEngine.UI;

namespace ARSandbox.Slime
{
    // Slime mode's page on the panel, built at startup from a copy of the Wind Simulation page: how many Species,
    // which one is picked (a row of coloured buttons, from the page's hemisphere buttons: hands add that one, and
    // the Glow switch under them is for it), Speed, Sand and Room sliders, New Species (a copy of the Water page's
    // button) and Restart, with slime or empty (a row like the species one). Exit Simulation (the panel's own button) leaves the mode.
    public class UI_SlimeMenu : MonoBehaviour
    {
        private SlimeMode slime;
        private Slider speciesSlider, speedSlider, sandSlider, roomSlider;
        private UI_SliderText speciesText, speedText, sandText, roomText;
        private Toggle glowToggle;
        private Text glowLabel;
        private readonly GameObject[] picks = new GameObject[SlimeSim.MaxSpecies];
        private readonly Image[] pickFrames = new Image[SlimeSim.MaxSpecies];
        private static readonly Color Picked = new Color(0.12f, 0.12f, 0.14f, 1f), NotPicked = new Color(1f, 1f, 1f, 0.392f);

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
            Transform glowRow = panel.Find("EnableWindToggle");
            Transform pickRow = panel.Find("HemisphereRadioButtons");
            if (title == null || sliderRow == null || glowRow == null || pickRow == null) return false;
            foreach (Transform child in panel)
                if (child != title && child != sliderRow && child != fill && child != glowRow && child != pickRow)
                    Destroy(child.gameObject);
            int index = 0;

            Transform restartTitle = Instantiate(title.gameObject, panel, false).transform;
            Transform restartRow = Instantiate(pickRow.gameObject, panel, false).transform;
            Transform roomTitle = Instantiate(title.gameObject, panel, false).transform;
            Transform roomRow = Instantiate(sliderRow.gameObject, panel, false).transform;

            Transform sandTitle = Instantiate(title.gameObject, panel, false).transform;
            Transform sandRow = Instantiate(sliderRow.gameObject, panel, false).transform;
            Transform speedTitle = Instantiate(title.gameObject, panel, false).transform;
            Transform speedRow = Instantiate(sliderRow.gameObject, panel, false).transform;
            Transform pickTitle = Instantiate(title.gameObject, panel, false).transform;

            // Species.
            title.SetSiblingIndex(index++);
            title.name = "SpeciesTitle";
            foreach (Text t in title.GetComponentsInChildren<Text>(true)) t.text = "Species";
            sliderRow.SetSiblingIndex(index++);
            sliderRow.name = "SpeciesSlider";
            speciesSlider = SetUpSlider(sliderRow, 1, SlimeSim.MaxSpecies, true, slime.SpeciesCount, "Species:", "",
                                        SpeciesLabels, 0, out speciesText);
            if (speciesSlider == null) return false;
            speciesSlider.onValueChanged.AddListener(v => { slime.SetSpeciesCount(v); Refresh(); });
            SetText(sliderRow, "SliderMinTitle", "One");
            SetText(sliderRow, "SliderMaxTitle", "Four");

            // Which one hands add, and whether it glows.
            pickTitle.SetSiblingIndex(index++);
            pickTitle.name = "PickTitle";
            foreach (Text t in pickTitle.GetComponentsInChildren<Text>(true)) t.text = "Your Hand Adds";
            pickRow.SetSiblingIndex(index++);
            pickRow.name = "PickSpecies";
            if (!FillPicks(pickRow)) return false;
            glowRow.SetSiblingIndex(index++);
            glowRow.name = "GlowToggle";
            glowToggle = glowRow.GetComponentInChildren<Toggle>(true);
            Transform description = Volcano.VolcanoMode.FindDeep(glowRow, "Description");
            glowLabel = description != null ? description.GetComponent<Text>() : null;
            if (glowToggle == null) return false;
            glowToggle.onValueChanged = new Toggle.ToggleEvent();
            glowToggle.onValueChanged.AddListener(slime.SetSelectedGlow);

            // Speed. The slider is a power scale, so the slow end has room.
            speedTitle.SetSiblingIndex(index++);
            speedTitle.name = "SpeedTitle";
            foreach (Text t in speedTitle.GetComponentsInChildren<Text>(true)) t.text = "Speed";
            speedRow.SetSiblingIndex(index++);
            speedRow.name = "SpeedSlider";
            speedSlider = SetUpSlider(speedRow, 0f, 1f, false, SpeedToSlider(slime.Speed), "Speed:", "x", null, 2, out speedText);
            if (speedSlider == null) return false;
            speedSlider.onValueChanged = new Slider.SliderEvent();
            speedSlider.onValueChanged.AddListener(v => { slime.SetSpeed(SliderToSpeed(v)); ShowSpeed(); });
            SetText(speedRow, "SliderMinTitle", "Slow");
            SetText(speedRow, "SliderMaxTitle", "Fast");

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

            // Room: how bright the real world is.
            roomTitle.SetSiblingIndex(index++);
            roomTitle.name = "RoomTitle";
            foreach (Text t in roomTitle.GetComponentsInChildren<Text>(true)) t.text = "Room Light";
            roomRow.SetSiblingIndex(index++);
            roomRow.name = "RoomSlider";
            roomSlider = SetUpSlider(roomRow, SlimeMode.MinRoomLight, 1f, false, slime.RoomLight, "Room:", "", null, 2, out roomText);
            if (roomSlider == null) return false;
            roomSlider.onValueChanged = new Slider.SliderEvent();
            roomSlider.onValueChanged.AddListener(v => { slime.SetRoomLight(v); ShowRoom(); });
            SetText(roomRow, "SliderMinTitle", "Dark");
            SetText(roomRow, "SliderMaxTitle", "Normal");

            // Buttons: copies of the Water page's Reset Landscape button.
            Transform button = menus.UI_WaterSimulation != null
                ? Volcano.VolcanoMode.FindDeep(menus.UI_WaterSimulation.transform, "ResetLandscapeBG") : null;
            if (button != null)
            {
                AddButton(button, panel, index++, "NewSpecies", "New Species", slime.NewSpecies);
            }
            restartTitle.SetSiblingIndex(index++);
            restartTitle.name = "RestartTitle";
            foreach (Text t in restartTitle.GetComponentsInChildren<Text>(true)) t.text = "Restart";
            restartRow.SetSiblingIndex(index++);
            restartRow.name = "RestartSlime";
            if (!FillRestart(restartRow)) return false;
            if (fill != null) fill.SetAsLastSibling();
            Refresh();
            return true;
        }

        // Four copies of one of the row's two buttons, in the species' colours.
        private bool FillPicks(Transform row)
        {
            Transform group = row.childCount > 0 ? row.GetChild(0) : null;
            if (group == null || group.childCount == 0) return false;
            GameObject template = group.GetChild(0).gameObject;
            for (int i = 1; i < group.childCount; i++) Destroy(group.GetChild(i).gameObject);
            for (int i = 0; i < picks.Length; i++)
            {
                GameObject pick = i == 0 ? template : Instantiate(template, group, false);
                pick.name = "Pick" + SlimeSim.Names[i];
                Button button = pick.GetComponentInChildren<Button>(true);
                if (button == null) return false;
                int species = i;
                button.onClick = new Button.ButtonClickedEvent();
                button.onClick.AddListener(() => { slime.Select(species); Refresh(); });
                var face = button.GetComponent<Image>();
                if (face != null) face.color = Color.Lerp(SlimeSim.Colours[i], Color.white, 0.15f);
                foreach (Text t in pick.GetComponentsInChildren<Text>(true)) t.text = SlimeSim.Names[i];
                picks[i] = pick;
                pickFrames[i] = pick.GetComponent<Image>();
            }
            return true;
        }

        // The row's two buttons: start again with the burst in the middle, or with no slime.
        private bool FillRestart(Transform row)
        {
            Transform group = row.childCount > 0 ? row.GetChild(0) : null;
            if (group == null || group.childCount < 2) return false;
            for (int i = group.childCount - 1; i >= 2; i--) Destroy(group.GetChild(i).gameObject);
            for (int i = 0; i < 2; i++)
            {
                bool empty = i == 1;
                Transform item = group.GetChild(i);
                item.name = empty ? "RestartEmpty" : "RestartWithSlime";
                Button button = item.GetComponentInChildren<Button>(true);
                if (button == null) return false;
                button.onClick = new Button.ButtonClickedEvent();
                button.onClick.AddListener(() => slime.Restart(empty));
                foreach (Text t in item.GetComponentsInChildren<Text>(true)) t.text = empty ? "Empty" : "With Slime";
                var frame = item.GetComponent<Image>();
                if (frame != null) frame.color = NotPicked;
            }
            return true;
        }

        private static float SpeedToSlider(float speed)
        {
            return Mathf.Log(speed / SlimeMode.MinSpeed) / Mathf.Log(SlimeMode.MaxSpeed / SlimeMode.MinSpeed);
        }
        private static float SliderToSpeed(float v)
        {
            return SlimeMode.MinSpeed * Mathf.Pow(SlimeMode.MaxSpeed / SlimeMode.MinSpeed, v);
        }
        private void ShowSpeed()
        {
            if (speedText != null && speedText.UI_Text != null) speedText.UI_Text.text = "Speed: " + slime.Speed.ToString("F2") + "x";
        }

        private void ShowRoom()
        {
            if (roomText != null && roomText.UI_Text != null)
                roomText.UI_Text.text = "Room: " + Mathf.RoundToInt(slime.RoomLight * 100) + "%";
        }

        // Everything on the page from the mode's settings.
        public void Refresh()
        {
            if (slime == null || speciesSlider == null || speedSlider == null || sandSlider == null || roomSlider == null) return;
            speciesSlider.SetValueWithoutNotify(slime.SpeciesCount);
            if (speciesText != null) speciesText.UpdateText(slime.SpeciesCount);
            for (int i = 0; i < picks.Length; i++)
            {
                if (picks[i] == null) continue;
                picks[i].SetActive(i < slime.SpeciesCount);
                if (pickFrames[i] != null) pickFrames[i].color = i == slime.Selected ? Picked : NotPicked;
            }
            if (glowToggle != null) glowToggle.SetIsOnWithoutNotify(slime.SelectedGlows);
            if (glowLabel != null) glowLabel.text = SlimeSim.Names[slime.Selected] + " Glows";
            speedSlider.SetValueWithoutNotify(SpeedToSlider(slime.Speed));
            ShowSpeed();
            sandSlider.SetValueWithoutNotify(slime.SandPull);
            ShowSand(slime.SandPull);
            roomSlider.SetValueWithoutNotify(slime.RoomLight);
            ShowRoom();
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
            Refresh();
        }
    }
}
