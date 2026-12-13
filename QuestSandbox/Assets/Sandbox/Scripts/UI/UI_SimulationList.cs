//
//  UI_SimulationList.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using UnityEngine;
using UnityEngine.UI;

namespace ARSandbox
{
    // Makes the main menu's list of simulations scroll (UI_ScrollList), so every mode can be reached however many
    // there are. The modes built at startup add their buttons next to the Wind Simulation button;
    // that still works (before or after this), since the list they're added to just becomes the scroll view's
    // content. The buttons are kept in one order, with short names ("Wind", under the "Simulations" heading).
    // Built at startup, so the scene doesn't change.
    public class UI_SimulationList : MonoBehaviour
    {
        // Buttons in the order they're listed. Ones that aren't here go after these; Real Places, which isn't a
        // simulation, is always last.
        private static readonly string[] Order =
        {
            "WaterSimulationBtn", "SphWaterBtn", "FireSimulationBtn", "VolcanoBtn", "GeologySimulationBtn",
            "WindSimulationBtn", "GardeningBtn", "AntColonyBtn", "SlimeBtn",
        };
        private const string LastButton = "RealPlacesBtn";

        private bool tidy = true;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AddToScene()
        {
            var menus = FindFirstObjectByType<UI_MenuManager>(FindObjectsInactive.Include);
            if (menus == null || menus.UI_MainMenu == null) return;
            RectTransform list = null;
            foreach (Transform t in menus.UI_MainMenu.GetComponentsInChildren<Transform>(true))
                if (t.name == "ModesMenu") { list = t as RectTransform; break; }
            if (UI_ScrollList.Wrap(list, list != null ? list.Find("ModesTitle") : null, "SimulationList") == null)
            {
                Debug.LogWarning("[UI_SimulationList] Couldn't find the main menu's simulation list; it won't scroll");
                return;
            }
            if (list.GetComponent<UI_SimulationList>() == null) list.gameObject.AddComponent<UI_SimulationList>();
        }

        private void OnTransformChildrenChanged()
        {
            tidy = true;
        }

        private void Update()
        {
            if (!tidy) return;
            int at = 0;
            foreach (string name in Order) Place(name, ref at);
            Transform last = transform.Find(LastButton);
            if (last != null) last.SetAsLastSibling();
            foreach (Transform child in transform)
                foreach (Text text in child.GetComponentsInChildren<Text>(true))
                    if (text.text.EndsWith(" Simulation")) text.text = text.text.Substring(0, text.text.Length - " Simulation".Length);
            tidy = false;   // after the moves above, which also count as changes
        }

        private void Place(string name, ref int at)
        {
            Transform t = transform.Find(name);
            if (t != null) t.SetSiblingIndex(at++);
        }

    }
}
