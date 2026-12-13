//
//  UI_SlimeMenu.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using UnityEngine;
using UnityEngine.UI;

namespace ARSandbox.Slime
{
    // Slime mode's page on the panel, built at startup from a copy of the Wind Simulation page, and made to scroll
    // (UI_ScrollList). From the top: how many Species; which one is picked (a row of coloured buttons, there again above the sand sliders: hands add that
    // one, and the Glow switch and the sand sliders are for it); Restart, with slime or empty; how much each species
    // likes or avoids the others, with New Species and Reset; Speed and Room Light; and the picked species' taste in
    // sand. Exit Simulation (the panel's own button) leaves the mode.
    public class UI_SlimeMenu : MonoBehaviour
    {
        private SlimeMode slime;
        private Slider speciesSlider, speedSlider, roomSlider;
        private UI_SliderText speciesText, speedText, roomText;
        private Toggle glowToggle;
        private Text glowLabel;
        private readonly GameObject[] picks = new GameObject[SlimeSim.MaxSpecies * 2];   // two rows of them
        private readonly Image[] pickFrames = new Image[SlimeSim.MaxSpecies * 2];
        private static readonly Color Picked = new Color(0.12f, 0.12f, 0.14f, 1f), NotPicked = new Color(1f, 1f, 1f, 0.392f);

        // The table of likes: a row for each species, and in it a cell for each species.
        private readonly GameObject[] likeRows = new GameObject[SlimeSim.MaxSpecies];
        private readonly Text[] tastes = new Text[SlimeSim.MaxSpecies];
        private readonly GameObject[,] cells = new GameObject[SlimeSim.MaxSpecies, SlimeSim.MaxSpecies];
        private readonly Text[,] cellTexts = new Text[SlimeSim.MaxSpecies, SlimeSim.MaxSpecies];
        private readonly GameObject[] headCells = new GameObject[SlimeSim.MaxSpecies];
        private Text moves, sandHeading;

        // The sand sliders, in order.
        private struct SandRow
        {
            public SlimeSim.Sand What;
            public string Title, Min, Max;
            public SandRow(SlimeSim.Sand what, string title, string min, string max) { What = what; Title = title; Min = min; Max = max; }
        }
        private static readonly SandRow[] SandRows =
        {
            new SandRow(SlimeSim.Sand.Height, "Height", "Valleys", "Peaks"),
            new SandRow(SlimeSim.Sand.Slopes, "Slopes", "Flat", "Steep"),
            new SandRow(SlimeSim.Sand.RidgesLeftRight, "Ridges, Left to Right", "Avoid", "Like"),
            new SandRow(SlimeSim.Sand.RidgesFrontBack, "Ridges, Front to Back", "Avoid", "Like"),
            new SandRow(SlimeSim.Sand.TroughsLeftRight, "Troughs, Left to Right", "Avoid", "Like"),
            new SandRow(SlimeSim.Sand.TroughsFrontBack, "Troughs, Front to Back", "Avoid", "Like"),
        };
        private readonly Slider[] sandSliders = new Slider[SlimeSim.SandTastes];
        private readonly UI_SliderText[] sandTexts = new UI_SliderText[SlimeSim.SandTastes];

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

            // Copies first, while the parts are as they come.
            GameObject titleSource = title.gameObject, sliderSource = sliderRow.gameObject;
            Transform restartRow = Instantiate(pickRow.gameObject, panel, false).transform;
            Transform sandPickRow = Instantiate(pickRow.gameObject, panel, false).transform;
            Transform behaviourRow = Instantiate(pickRow.gameObject, panel, false).transform;
            System.Func<string, string, Transform> addTitle = (name, text) =>
            {
                Transform t = Instantiate(titleSource, panel, false).transform;
                t.name = name;
                SetTitle(t, text);
                return t;
            };
            System.Func<string, Transform> addSlider = name =>
            {
                Transform t = Instantiate(sliderSource, panel, false).transform;
                t.name = name;
                return t;
            };
            var order = new System.Collections.Generic.List<Transform>();

            // Species.
            order.Add(addTitle("SpeciesTitle", "Species"));
            Transform countRow = addSlider("SpeciesSlider");
            order.Add(countRow);
            speciesSlider = SetUpSlider(countRow, 1, SlimeSim.MaxSpecies, true, slime.SpeciesCount, "Species:", "",
                                        SpeciesLabels, 0, out speciesText);
            if (speciesSlider == null) return false;
            speciesSlider.onValueChanged.AddListener(v => { slime.SetSpeciesCount(v); Refresh(); });
            SetText(countRow, "SliderMinTitle", "One");
            SetText(countRow, "SliderMaxTitle", "Four");

            // Which one hands add, and whether it glows.
            order.Add(addTitle("PickTitle", "Your Hand Adds"));
            order.Add(pickRow);
            pickRow.name = "PickSpecies";
            if (!FillPicks(pickRow, 0, "Pick")) return false;
            order.Add(glowRow);
            glowRow.name = "GlowToggle";
            glowToggle = glowRow.GetComponentInChildren<Toggle>(true);
            Transform description = Volcano.VolcanoMode.FindDeep(glowRow, "Description");
            glowLabel = description != null ? description.GetComponent<Text>() : null;
            if (glowToggle == null) return false;
            glowToggle.onValueChanged = new Toggle.ToggleEvent();
            glowToggle.onValueChanged.AddListener(slime.SetSelectedGlow);

            order.Add(addTitle("RestartTitle", "Restart"));
            order.Add(restartRow);
            restartRow.name = "RestartSlime";
            if (!FillPair(restartRow, "RestartWithSlime", "With Slime", () => slime.Restart(false),
                          "RestartEmpty", "Empty", () => slime.Restart(true))) return false;

            // What each species makes of the others.
            order.Add(addTitle("LikesTitle", "Likes (+) and Avoids (-)"));
            Text style = titleSource.GetComponentInChildren<Text>(true);
            Sprite sprite = titleSource.GetComponent<Image>() != null ? titleSource.GetComponent<Image>().sprite : null;
            order.Add(AddLikesHead(panel, style, sprite));
            for (int i = 0; i < SlimeSim.MaxSpecies; i++) order.Add(AddLikesRow(panel, i, style, sprite));
            moves = AddNote(panel, "Moves", style, sprite, 84);
            order.Add(moves.transform.parent);
            order.Add(behaviourRow);
            behaviourRow.name = "Behaviour";
            if (!FillPair(behaviourRow, "NewSpecies", "New Species", () => { slime.NewSpecies(); Refresh(); },
                          "ResetSpecies", "Reset", () => { slime.ResetSpecies(); Refresh(); })) return false;

            // Speed. The slider is a power scale, so the slow end has room.
            order.Add(addTitle("SpeedTitle", "Speed"));
            Transform speedRow = addSlider("SpeedSlider");
            order.Add(speedRow);
            speedSlider = SetUpSlider(speedRow, 0f, 1f, false, SpeedToSlider(slime.Speed), "Speed:", "x", null, 2, out speedText);
            if (speedSlider == null) return false;
            speedSlider.onValueChanged = new Slider.SliderEvent();
            speedSlider.onValueChanged.AddListener(v => { slime.SetSpeed(SliderToSpeed(v)); ShowSpeed(); });
            SetText(speedRow, "SliderMinTitle", "Slow");
            SetText(speedRow, "SliderMaxTitle", "Fast");

            // Room: how bright the real world is.
            order.Add(addTitle("RoomTitle", "Room Light"));
            Transform roomRow = addSlider("RoomSlider");
            order.Add(roomRow);
            roomSlider = SetUpSlider(roomRow, SlimeMode.MinRoomLight, 1f, false, slime.RoomLight, "Room:", "", null, 2, out roomText);
            if (roomSlider == null) return false;
            roomSlider.onValueChanged = new Slider.SliderEvent();
            roomSlider.onValueChanged.AddListener(v => { slime.SetRoomLight(v); ShowRoom(); });
            SetText(roomRow, "SliderMinTitle", "Dark");
            SetText(roomRow, "SliderMaxTitle", "Normal");

            // What the picked species makes of the sand.
            sandHeading = AddNote(panel, "SandHeading", style, sprite, 40);
            order.Add(sandHeading.transform.parent);
            order.Add(sandPickRow);
            sandPickRow.name = "PickSandSpecies";
            if (!FillPicks(sandPickRow, SlimeSim.MaxSpecies, "SandOf")) return false;
            for (int i = 0; i < SandRows.Length; i++)
            {
                SandRow row = SandRows[i];
                int n = i;
                order.Add(addTitle(row.What + "Title", row.Title));
                Transform t = addSlider(row.What + "Slider");
                order.Add(t);
                sandSliders[i] = SetUpSlider(t, -1f, 1f, false, 0f, "", "", null, 2, out sandTexts[i]);
                if (sandSliders[i] == null) return false;
                sandSliders[i].onValueChanged = new Slider.SliderEvent();
                sandSliders[i].onValueChanged.AddListener(v => { slime.SetSelectedSand(row.What, v); ShowSand(n, v); ShowTastes(); });
                SetText(t, "SliderMinTitle", row.Min);
                SetText(t, "SliderMaxTitle", row.Max);
            }

            for (int i = 0; i < order.Count; i++)
            {
                order[i].SetSiblingIndex(i);
                if (order[i].name.EndsWith("Title")) continue;
                // Rows fill the width, with or without the scrollbar.
                var size = order[i].GetComponent<LayoutElement>();
                if (size == null) continue;
                size.minWidth = 0;
                size.flexibleWidth = 1;
            }
            Destroy(titleSource);
            Destroy(sliderSource);
            panel.GetComponent<VerticalLayoutGroup>().childForceExpandWidth = false;
            if (UI_ScrollList.Wrap((RectTransform)panel, null, "SlimeScroll") == null)
                Debug.LogWarning("[UI_SlimeMenu] The slime page won't scroll");
            Refresh();
            return true;
        }

        private static void SetTitle(Transform title, string text)
        {
            float width = 0;
            foreach (Text t in title.GetComponentsInChildren<Text>(true))
            {
                t.text = text;
                width = Mathf.Max(width, t.preferredWidth);
            }
            var size = title.GetComponent<LayoutElement>();
            if (size != null) size.minWidth = size.preferredWidth = Mathf.Ceil(width) + 24;
        }

        // ------ Species information ------
        private static RectTransform NewRow(Transform panel, string name, float height)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = panel.gameObject.layer;
            go.transform.SetParent(panel, false);
            var size = go.AddComponent<LayoutElement>();
            size.minHeight = size.preferredHeight = height;
            return (RectTransform)go.transform;
        }

        private static Image NewCell(Transform row, string name, Sprite sprite, Color colour, float width, Text style, int fontSize, out Text text)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = row.gameObject.layer;
            go.transform.SetParent(row, false);
            var image = go.AddComponent<Image>();
            image.sprite = sprite;
            image.type = Image.Type.Sliced;
            image.color = colour;
            image.raycastTarget = false;
            var size = go.AddComponent<LayoutElement>();
            size.minWidth = 0;
            size.preferredWidth = 0;
            size.flexibleWidth = width;
            text = NewText(go.transform, style, fontSize);
            return image;
        }

        private static Text NewText(Transform parent, Text style, int fontSize)
        {
            var go = new GameObject("Text", typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(4, 1);
            rt.offsetMax = new Vector2(-4, -1);
            var text = go.AddComponent<Text>();
            text.font = style.font;
            text.fontSize = fontSize;
            text.color = new Color(0.12f, 0.12f, 0.14f);
            text.alignment = TextAnchor.MiddleCenter;
            text.raycastTarget = false;
            return text;
        }

        private static Text AddNote(Transform panel, string name, Text style, Sprite sprite, float height)
        {
            RectTransform row = NewRow(panel, name, height);
            var image = row.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.type = Image.Type.Sliced;
            image.color = new Color(1f, 1f, 1f, 0.76f);
            image.raycastTarget = false;
            return NewText(row, style, 19);
        }

        // The species' names along the top of the table.
        private Transform AddLikesHead(Transform panel, Text style, Sprite sprite)
        {
            RectTransform row = NewTableRow(panel, "LikesHead", 30);
            Text corner;
            NewCell(row, "Corner", sprite, Color.clear, 2.1f, style, 18, out corner);
            for (int j = 0; j < SlimeSim.MaxSpecies; j++)
            {
                Text text;
                headCells[j] = NewCell(row, "Of" + SlimeSim.Names[j], sprite, Color.Lerp(SlimeSim.Colours[j], Color.white, 0.15f), 1f, style, 18, out text).gameObject;
                text.text = SlimeSim.Names[j];
            }
            return row;
        }

        private static RectTransform NewTableRow(Transform panel, string name, float height)
        {
            RectTransform row = NewRow(panel, name, height);
            var layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = 4;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = layout.childForceExpandHeight = true;
            return row;
        }

        private Transform AddLikesRow(Transform panel, int species, Text style, Sprite sprite)
        {
            RectTransform row = NewTableRow(panel, SlimeSim.Names[species] + "Likes", 56);
            NewCell(row, "Name", sprite, Color.Lerp(SlimeSim.Colours[species], Color.white, 0.15f), 2.1f, style, 20, out tastes[species]);
            for (int j = 0; j < SlimeSim.MaxSpecies; j++)
                cells[species, j] = NewCell(row, "Of" + SlimeSim.Names[j], sprite, Color.white, 1f, style, 24, out cellTexts[species, j]).gameObject;
            likeRows[species] = row.gameObject;
            return row;
        }

        private static string Signed(float v)
        {
            return (v < -0.05f ? "-" : v > 0.05f ? "+" : "") + Mathf.Abs(v).ToString("F1");
        }

        private void ShowTastes()
        {
            for (int i = 0; i < SlimeSim.MaxSpecies; i++)
            {
                likeRows[i].SetActive(i < slime.SpeciesCount);
                headCells[i].SetActive(i < slime.SpeciesCount);
                SlimeSim.Species s = slime.SpeciesAt(i);
                tastes[i].text = SlimeSim.Names[i] + "\n<size=17>" + Describe(s.Sand) + "</size>";
                for (int j = 0; j < SlimeSim.MaxSpecies; j++)
                {
                    cells[i, j].SetActive(j < slime.SpeciesCount);
                    float v = s.Likes[j];
                    cellTexts[i, j].text = Signed(v);
                    // Strong colour for what it likes, grey for what it avoids.
                    cells[i, j].GetComponent<Image>().color = Color.Lerp(new Color(0.72f, 0.72f, 0.74f), Color.Lerp(SlimeSim.Colours[j], Color.white, 0.3f), Mathf.Clamp01(v));
                }
            }
            SlimeSim.Species p = slime.SpeciesAt(slime.Selected);
            string name = SlimeSim.Names[slime.Selected];
            moves.text = name + " moves at " + p.Speed.ToString("F1") + "x speed,\nturns " + p.TurnAngle.ToString("F0") + "\u00b0 a step and senses\n"
                         + slime.SenseMillimetres(slime.Selected).ToString("F0") + " mm ahead and " + p.SensorAngle.ToString("F0") + "\u00b0 to each side";
            sandHeading.text = "What " + name + " Likes About the Sand";
        }

        // A species' strongest taste in sand, in a couple of words.
        private static string Describe(float[] sand)
        {
            int strongest = 0;
            for (int i = 1; i < sand.Length; i++) if (Mathf.Abs(sand[i]) > Mathf.Abs(sand[strongest])) strongest = i;
            float v = sand[strongest];
            if (Mathf.Abs(v) < 0.05f) return "any sand";
            switch ((SlimeSim.Sand)strongest)
            {
                case SlimeSim.Sand.Height: return v > 0 ? "likes peaks" : "likes valleys";
                case SlimeSim.Sand.Slopes: return v > 0 ? "likes slopes" : "likes flat sand";
                case SlimeSim.Sand.RidgesLeftRight:
                case SlimeSim.Sand.RidgesFrontBack: return v > 0 ? "likes ridges" : "avoids ridges";
                default: return v > 0 ? "likes troughs" : "avoids troughs";
            }
        }

        // Four copies of one of the row's two buttons, in the species' colours.
        private bool FillPicks(Transform row, int first, string prefix)
        {
            Transform group = row.childCount > 0 ? row.GetChild(0) : null;
            if (group == null || group.childCount == 0) return false;
            GameObject template = group.GetChild(0).gameObject;
            for (int i = 1; i < group.childCount; i++) Destroy(group.GetChild(i).gameObject);
            for (int i = 0; i < SlimeSim.MaxSpecies; i++)
            {
                GameObject pick = i == 0 ? template : Instantiate(template, group, false);
                pick.name = prefix + SlimeSim.Names[i];
                Button button = pick.GetComponentInChildren<Button>(true);
                if (button == null) return false;
                int species = i;
                button.onClick = new Button.ButtonClickedEvent();
                button.onClick.AddListener(() => { slime.Select(species); Refresh(); });
                var face = button.GetComponent<Image>();
                if (face != null) face.color = Color.Lerp(SlimeSim.Colours[i], Color.white, 0.15f);
                foreach (Text t in pick.GetComponentsInChildren<Text>(true)) t.text = SlimeSim.Names[i];
                picks[first + i] = pick;
                pickFrames[first + i] = pick.GetComponent<Image>();
            }
            return true;
        }

        // Sets up a row's two buttons.
        private static bool FillPair(Transform row, string nameA, string labelA, UnityEngine.Events.UnityAction actionA,
                                     string nameB, string labelB, UnityEngine.Events.UnityAction actionB)
        {
            Transform group = row.childCount > 0 ? row.GetChild(0) : null;
            if (group == null || group.childCount < 2) return false;
            for (int i = group.childCount - 1; i >= 2; i--) Destroy(group.GetChild(i).gameObject);
            for (int i = 0; i < 2; i++)
            {
                Transform item = group.GetChild(i);
                item.name = i == 0 ? nameA : nameB;
                Button button = item.GetComponentInChildren<Button>(true);
                if (button == null) return false;
                button.onClick = new Button.ButtonClickedEvent();
                button.onClick.AddListener(i == 0 ? actionA : actionB);
                foreach (Text t in item.GetComponentsInChildren<Text>(true)) t.text = i == 0 ? labelA : labelB;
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
            if (slime == null || speciesSlider == null || speedSlider == null || roomSlider == null || sandHeading == null || sandSliders[SandRows.Length - 1] == null) return;
            speciesSlider.SetValueWithoutNotify(slime.SpeciesCount);
            if (speciesText != null) speciesText.UpdateText(slime.SpeciesCount);
            for (int i = 0; i < picks.Length; i++)
            {
                if (picks[i] == null) continue;
                int species = i % SlimeSim.MaxSpecies;
                picks[i].SetActive(species < slime.SpeciesCount);
                if (pickFrames[i] != null) pickFrames[i].color = species == slime.Selected ? Picked : NotPicked;
            }
            if (glowToggle != null) glowToggle.SetIsOnWithoutNotify(slime.SelectedGlows);
            if (glowLabel != null) glowLabel.text = SlimeSim.Names[slime.Selected] + " Glows";
            speedSlider.SetValueWithoutNotify(SpeedToSlider(slime.Speed));
            ShowSpeed();
            ShowTastes();
            float[] sand = slime.SpeciesAt(slime.Selected).Sand;
            for (int i = 0; i < SandRows.Length; i++)
            {
                float v = sand[(int)SandRows[i].What];
                sandSliders[i].SetValueWithoutNotify(v);
                ShowSand(i, v);
            }
            roomSlider.SetValueWithoutNotify(slime.RoomLight);
            ShowRoom();
        }

        private void ShowSand(int row, float v)
        {
            Text text = sandTexts[row] != null ? sandTexts[row].UI_Text : null;
            if (text == null) return;
            int percent = Mathf.RoundToInt(Mathf.Abs(v) * 100);
            text.text = percent < 3 ? "Doesn't mind" : (v < 0 ? SandRows[row].Min : SandRows[row].Max) + " " + percent + "%";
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
