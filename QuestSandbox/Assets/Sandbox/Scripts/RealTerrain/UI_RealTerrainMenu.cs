//
//  UI_RealTerrainMenu.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using UnityEngine;
using UnityEngine.UI;

namespace ARSandbox.RealTerrain
{
    // The Real Places page on the panel, built at startup from a copy of the Wind Simulation page (like the volcano
    // page): a status line (the place, its scale and the imagery's credit), Area and Height sliders, switches for
    // street map instead of satellite and for the height map over the imagery, and Search, Sample Place and Back
    // to Sand buttons. Search opens the panel's on-screen keyboard.
    public class UI_RealTerrainMenu : MonoBehaviour
    {
        private RealTerrain terrain;
        private UI_MenuManager menus;
        private Slider areaSlider, heightSlider;
        private UI_SliderText areaText, heightText;
        private Toggle streetToggle, mapToggle;
        private Text statusText;
        private string lastQuery = "";
        private bool dirty = true;

        public static GameObject Build(RealTerrain terrain, UI_MenuManager menus)
        {
            if (menus.UI_WindSimulationMenu == null) return null;
            GameObject source = menus.UI_WindSimulationMenu;
            bool wasActive = source.activeSelf;
            source.SetActive(false);
            GameObject menu = Instantiate(source, source.transform.parent, false);
            source.SetActive(wasActive);
            menu.name = "RealPlacesMenu";
            // Right after the wind page, not last: the on-screen keyboard is a later sibling and must draw on top.
            menu.transform.SetSiblingIndex(source.transform.GetSiblingIndex() + 1);

            foreach (var old in menu.GetComponents<WindSimulation.UI_WindSimulationMenu>()) DestroyImmediate(old);
            var page = menu.AddComponent<UI_RealTerrainMenu>();
            page.terrain = terrain;
            page.menus = menus;
            if (!page.Fill())
            {
                Debug.LogWarning("[UI_RealTerrainMenu] Couldn't find the wind page's parts; Real Places has no page");
                Destroy(menu);
                return null;
            }
            terrain.Changed += page.MarkDirty;
            return menu;
        }

        private void MarkDirty() { dirty = true; }

        private bool Fill()
        {
            foreach (Text t in GetComponentsInChildren<Text>(true))
                if (t.text.Contains("Wind")) t.text = t.text.Replace("Wind Simulation", "Real Places").Replace("Wind", "Real Places");

            Transform panel = null;
            foreach (Transform t in GetComponentsInChildren<Transform>(true))
                if (t != transform && t.name == "WindSimulationMenu") { panel = t; break; }
            if (panel == null) return false;
            panel.name = "RealPlacesOptions";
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
            status.name = "RealPlacesStatus";
            status.transform.SetSiblingIndex(index++);
            Toggle statusToggle = status.GetComponentInChildren<Toggle>(true);
            if (statusToggle != null)
            {
                statusToggle.onValueChanged = new Toggle.ToggleEvent();
                statusToggle.interactable = false;
                if (statusToggle.targetGraphic != null) statusToggle.targetGraphic.gameObject.SetActive(false);
                if (statusToggle.graphic != null) statusToggle.graphic.gameObject.SetActive(false);
            }
            Transform description = Volcano.VolcanoMode.FindDeep(status.transform, "Description");
            statusText = description != null ? description.GetComponent<Text>() : status.GetComponentInChildren<Text>(true);
            if (statusText != null)
            {
                statusText.horizontalOverflow = HorizontalWrapMode.Wrap;
                statusText.verticalOverflow = VerticalWrapMode.Truncate;
                statusText.resizeTextForBestFit = true;
                statusText.resizeTextMaxSize = statusText.fontSize;
                statusText.resizeTextMinSize = Mathf.Max(9, Mathf.RoundToInt(statusText.fontSize * 0.5f));
                statusText.text = "";
                // Two lines: give the row more height if it's in a layout.
                var le = status.GetComponent<LayoutElement>();
                var rt = status.GetComponent<RectTransform>();
                if (le != null && le.preferredHeight > 0) le.preferredHeight *= 1.5f;
                else if (le != null && le.minHeight > 0) le.minHeight *= 1.5f;
                else if (rt != null) rt.sizeDelta = new Vector2(rt.sizeDelta.x, rt.sizeDelta.y * 1.5f);
            }

            // Buttons go first, under the status (copies of the Water page's Reset Landscape button).
            Transform button = menus.UI_WaterSimulation != null
                ? Volcano.VolcanoMode.FindDeep(menus.UI_WaterSimulation.transform, "ResetLandscapeBG") : null;
            if (button != null)
                AddButton(button, panel, index++, "SearchPlace", "Search for a Place", OpenSearch);

            // Area.
            Transform heightTitle = Instantiate(title.gameObject, panel, false).transform;
            Transform heightRow = Instantiate(sliderRow.gameObject, panel, false).transform;
            title.SetSiblingIndex(index++);
            title.name = "AreaTitle";
            foreach (Text t in title.GetComponentsInChildren<Text>(true)) t.text = "Area";
            sliderRow.SetSiblingIndex(index++);
            sliderRow.name = "AreaSlider";
            string[] labels = new string[RealTerrain.AreaKmSteps.Length];
            for (int i = 0; i < labels.Length; i++)
            {
                float km = RealTerrain.AreaKmSteps[i];
                labels[i] = km < 1 ? Mathf.RoundToInt(km * 1000) + " m" : km.ToString("0.#") + " km";
            }
            areaSlider = SetUpSlider(sliderRow, 0, labels.Length - 1, true, terrain.AreaIndex, "Across:", "", labels, 0, out areaText);
            if (areaSlider == null) return false;
            areaSlider.onValueChanged.AddListener(v => terrain.SetAreaIndex(Mathf.RoundToInt(v)));
            SetText(sliderRow, "SliderMinTitle", "Small");
            SetText(sliderRow, "SliderMaxTitle", "Big");

            // Height exaggeration.
            heightTitle.SetSiblingIndex(index++);
            heightTitle.name = "HeightTitle";
            foreach (Text t in heightTitle.GetComponentsInChildren<Text>(true)) t.text = "Height";
            heightRow.SetSiblingIndex(index++);
            heightRow.name = "HeightSlider";
            // Logarithmic: 1x to 100x, so flat places can be stretched a long way.
            heightSlider = SetUpSlider(heightRow, 0f, 1f, false, ToSlider(terrain.Exaggeration), "Height:", "x", null, 1,
                                       out heightText);
            if (heightSlider == null) return false;
            heightSlider.onValueChanged = new Slider.SliderEvent();
            heightSlider.onValueChanged.AddListener(v =>
            {
                float x = FromSlider(v);
                terrain.SetExaggeration(x);
                ShowHeight(x);
            });
            ShowHeight(terrain.Exaggeration);
            SetText(heightRow, "SliderMinTitle", "True");
            SetText(heightRow, "SliderMaxTitle", "Tall");

            // Switches.
            GameObject mapRow = Instantiate(toggleRow.gameObject, panel, false);
            toggleRow.SetSiblingIndex(index++);
            toggleRow.name = "StreetMapToggle";
            streetToggle = toggleRow.GetComponentInChildren<Toggle>(true);
            if (streetToggle != null)
            {
                streetToggle.onValueChanged = new Toggle.ToggleEvent();
                streetToggle.SetIsOnWithoutNotify(!terrain.Satellite);
                streetToggle.onValueChanged.AddListener(on => terrain.SetSatellite(!on));
            }
            SetText(toggleRow, "Description", "Street map, not satellite");
            mapRow.transform.SetSiblingIndex(index++);
            mapRow.name = "HeightMapToggle";
            mapToggle = mapRow.GetComponentInChildren<Toggle>(true);
            if (mapToggle != null)
            {
                mapToggle.onValueChanged = new Toggle.ToggleEvent();
                mapToggle.SetIsOnWithoutNotify(terrain.ShowHeightMap);
                mapToggle.onValueChanged.AddListener(terrain.SetShowHeightMap);
            }
            SetText(mapRow.transform, "Description", "Contour lines over it");

            if (button != null)
            {
                AddButton(button, panel, index++, "SamplePlace", "Sample Place", terrain.NextSample);
                AddButton(button, panel, index++, "BackToSand", "Back to Sand", terrain.BackToSand);
                AddButton(button, panel, index++, "MapCredits", "Map Data Credits", OpenCredits);
            }
            if (fill != null) fill.SetAsLastSibling();
            return true;
        }

        private static float FromSlider(float v)
        {
            float x = RealTerrain.MinExaggeration * Mathf.Pow(RealTerrain.MaxExaggeration / RealTerrain.MinExaggeration, Mathf.Clamp01(v));
            return x < 10f ? Mathf.Round(x * 2f) / 2f : Mathf.Round(x);
        }
        private static float ToSlider(float x)
        {
            return Mathf.Log(Mathf.Max(RealTerrain.MinExaggeration, x) / RealTerrain.MinExaggeration)
                   / Mathf.Log(RealTerrain.MaxExaggeration / RealTerrain.MinExaggeration);
        }
        private void ShowHeight(float x)
        {
            if (heightText != null && heightText.UI_Text != null)
                heightText.UI_Text.text = "Height: " + (x < 10f ? x.ToString("0.#") : x.ToString("0")) + "x";
        }

        private Slider SetUpSlider(Transform row, float min, float max, bool whole, float value, string prefix,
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

        // ------ Credits page ------
        private GameObject creditsPage;
        public static readonly string[] Credits =
        {
            "Heights: Terrain Tiles (Mapzen, AWS Open Data), from SRTM, GMTED2010, ETOPO1, NED, Geoscience Australia and others",
            "Satellite: Sentinel-2 cloudless (s2maps.eu) by EOX IT Services GmbH, modified Copernicus Sentinel data 2024. CC BY-NC-SA 4.0: non-commercial use",
            "Street map: © OpenStreetMap contributors (openstreetmap.org/copyright), ODbL",
            "Place search: Nominatim, © OpenStreetMap contributors",
        };

        private void OpenCredits()
        {
            if (creditsPage == null) creditsPage = BuildCredits();
            if (creditsPage != null) menus.OpenCustomMenu("Map Data Credits", creditsPage);
        }

        private GameObject BuildCredits()
        {
            GameObject source = menus.UI_WindSimulationMenu;
            if (source == null) return null;
            bool wasActive = source.activeSelf;
            source.SetActive(false);
            GameObject page = Instantiate(source, source.transform.parent, false);
            source.SetActive(wasActive);
            page.name = "RealPlacesCreditsMenu";
            page.transform.SetSiblingIndex(transform.GetSiblingIndex() + 1);
            foreach (var old in page.GetComponents<WindSimulation.UI_WindSimulationMenu>()) DestroyImmediate(old);
            foreach (Text t in page.GetComponentsInChildren<Text>(true))
                if (t.text.Contains("Wind")) t.text = "Credits";

            Transform panel = null;
            foreach (Transform t in page.GetComponentsInChildren<Transform>(true))
                if (t != page.transform && t.name == "WindSimulationMenu") { panel = t; break; }
            if (panel == null) { Destroy(page); return null; }
            panel.name = "CreditsOptions";
            Transform toggleRow = panel.Find("EnableWindToggle");
            Transform fill = panel.Find("ExtraFill");
            if (toggleRow == null) { Destroy(page); return null; }
            foreach (Transform child in panel)
                if (child != toggleRow && child != fill) Destroy(child.gameObject);
            int index = 0;
            foreach (string line in Credits)
            {
                GameObject row = Instantiate(toggleRow.gameObject, panel, false);
                row.name = "Credit";
                row.transform.SetSiblingIndex(index++);
                Toggle toggle = row.GetComponentInChildren<Toggle>(true);
                if (toggle != null)
                {
                    toggle.onValueChanged = new Toggle.ToggleEvent();
                    toggle.interactable = false;
                    if (toggle.targetGraphic != null) toggle.targetGraphic.gameObject.SetActive(false);
                    if (toggle.graphic != null) toggle.graphic.gameObject.SetActive(false);
                }
                Transform d = Volcano.VolcanoMode.FindDeep(row.transform, "Description");
                Text text = d != null ? d.GetComponent<Text>() : row.GetComponentInChildren<Text>(true);
                if (text != null)
                {
                    text.text = line;
                    text.horizontalOverflow = HorizontalWrapMode.Wrap;
                    text.verticalOverflow = VerticalWrapMode.Truncate;
                    text.resizeTextForBestFit = true;
                    text.resizeTextMaxSize = text.fontSize;
                    text.resizeTextMinSize = Mathf.Max(9, Mathf.RoundToInt(text.fontSize * 0.5f));
                }
                var le = row.GetComponent<LayoutElement>();
                if (le == null) le = row.AddComponent<LayoutElement>();
                float h = ((RectTransform)row.transform).rect.height;
                float baseHeight = le.preferredHeight > 1 ? le.preferredHeight : (h > 1 ? h : 36f);
                le.preferredHeight = baseHeight * 2f;
                le.minHeight = le.preferredHeight;
            }
            Destroy(toggleRow.gameObject);
            Transform button = menus.UI_WaterSimulation != null
                ? Volcano.VolcanoMode.FindDeep(menus.UI_WaterSimulation.transform, "ResetLandscapeBG") : null;
            if (button != null) AddButton(button, panel, index++, "BackToRealPlaces", "Back", terrain.Open);
            if (fill != null) fill.SetAsLastSibling();
            return page;
        }

        private void OpenSearch()
        {
            if (menus.UI_OnScreenKeyboardMenu != null && menus.UI_OnScreenKeyboardMenu.transform.parent == transform.parent)
                menus.UI_OnScreenKeyboardMenu.transform.SetAsLastSibling();
            menus.OpenOnScreenKeyboard("Search for a place", lastQuery, query =>
            {
                lastQuery = query;
                terrain.Search(query);
            }, () => { }, UI_OnScreenKeyboard.KeyboardType.Normal, 48);
        }

        private void OnEnable()
        {
            dirty = true;
        }

        private void Update()
        {
            if (!dirty || terrain == null) return;
            dirty = false;
            if (areaSlider != null && Mathf.RoundToInt(areaSlider.value) != terrain.AreaIndex)
            {
                areaSlider.SetValueWithoutNotify(terrain.AreaIndex);
                if (areaText != null) areaText.UpdateText(terrain.AreaIndex);
            }
            if (heightSlider != null && Mathf.Abs(FromSlider(heightSlider.value) - terrain.Exaggeration) > 0.01f)
            {
                heightSlider.SetValueWithoutNotify(ToSlider(terrain.Exaggeration));
                ShowHeight(terrain.Exaggeration);
            }
            if (streetToggle != null) streetToggle.SetIsOnWithoutNotify(!terrain.Satellite);
            if (mapToggle != null) mapToggle.SetIsOnWithoutNotify(terrain.ShowHeightMap);
            if (statusText != null && statusText.text != terrain.Status) statusText.text = terrain.Status ?? "";
        }

        private void OnDestroy()
        {
            if (terrain != null) terrain.Changed -= MarkDirty;
        }
    }
}
