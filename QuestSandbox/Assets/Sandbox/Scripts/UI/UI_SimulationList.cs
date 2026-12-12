//
//  UI_SimulationList.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ARSandbox
{
    // Makes the main menu's list of simulations scroll, so every mode can be reached however many there are: drag
    // the list, or its scrollbar. The modes built at startup add their buttons next to the Wind Simulation button;
    // that still works (before or after this), since the list they're added to just becomes the scroll view's
    // content. The buttons are kept in one order, with short names ("Wind", under the "Simulations" heading).
    // Built at startup, so the scene doesn't change.
    //
    // A press that moves counts as a drag, not a click, and the event system's own limit (5 pixels, a few mm in VR)
    // is less than a finger poking a button moves. So for presses on this list the limit is DragStart instead.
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
        private const float ScrollbarWidth = 40f, Gap = 6f;
        private const float DragStart = 40f;   // canvas units; the buttons are 100 tall

        private bool tidy = true;
        private ScrollRect scroll;
        private PointerEventData press;
        private int usualThreshold;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AddToScene()
        {
            var menus = FindFirstObjectByType<UI_MenuManager>(FindObjectsInactive.Include);
            if (menus == null || menus.UI_MainMenu == null) return;
            RectTransform list = null;
            foreach (Transform t in menus.UI_MainMenu.GetComponentsInChildren<Transform>(true))
                if (t.name == "ModesMenu") { list = t as RectTransform; break; }
            if (list == null || list.GetComponent<VerticalLayoutGroup>() == null || list.GetComponent<Image>() == null)
            {
                Debug.LogWarning("[UI_SimulationList] Couldn't find the main menu's simulation list; it won't scroll");
                return;
            }
            if (list.GetComponent<UI_SimulationList>() == null) list.gameObject.AddComponent<UI_SimulationList>().Build(list);
        }

        private void Build(RectTransform list)
        {
            var listImage = list.GetComponent<Image>();
            var listLayout = list.GetComponent<VerticalLayoutGroup>();

            // The panel that takes the list's place: the heading, then the scroll view filling the rest.
            RectTransform panel = NewImage("SimulationList", list.parent, listImage.sprite, listImage.color);
            panel.SetSiblingIndex(list.GetSiblingIndex());
            var panelSize = panel.gameObject.AddComponent<LayoutElement>();
            panelSize.minHeight = 0;
            panelSize.preferredHeight = 8000000;   // all that's left in the column, as the list's own filler did
            var panelLayout = panel.gameObject.AddComponent<VerticalLayoutGroup>();
            panelLayout.padding = new RectOffset(10, 10, 10, 10);
            panelLayout.spacing = Gap;
            panelLayout.childControlWidth = panelLayout.childControlHeight = true;
            panelLayout.childForceExpandWidth = panelLayout.childForceExpandHeight = false;

            Transform title = list.Find("ModesTitle");
            if (title != null)
            {
                title.SetParent(panel, false);
                var size = title.GetComponent<LayoutElement>();
                if (size != null) size.preferredWidth = ((RectTransform)title).sizeDelta.x;
            }

            RectTransform view = New("ScrollView", panel);
            var viewSize = view.gameObject.AddComponent<LayoutElement>();
            viewSize.flexibleWidth = viewSize.flexibleHeight = 1;
            viewSize.minHeight = 0;

            RectTransform viewport = New("Viewport", view);
            viewport.anchorMin = Vector2.zero;
            viewport.anchorMax = Vector2.one;
            viewport.pivot = new Vector2(0, 1);
            viewport.sizeDelta = viewport.anchoredPosition = Vector2.zero;
            viewport.gameObject.AddComponent<RectMask2D>();

            // The list itself: as tall as its buttons, and as wide as the viewport.
            list.SetParent(viewport, false);
            list.anchorMin = new Vector2(0, 1);
            list.anchorMax = Vector2.one;
            list.pivot = new Vector2(0.5f, 1);
            list.sizeDelta = list.anchoredPosition = Vector2.zero;
            listImage.color = Color.clear;         // still there to be dragged by the gaps between buttons
            listLayout.padding = new RectOffset(0, 0, 0, 0);
            listLayout.childControlWidth = true;
            listLayout.childForceExpandHeight = false;
            list.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            Transform filler = list.Find("ExtraFill");
            if (filler != null) filler.gameObject.SetActive(false);

            RectTransform bar = NewImage("Scrollbar", view, listImage.sprite, new Color(0.25f, 0.25f, 0.25f, 0.6f));
            bar.anchorMin = new Vector2(1, 0);
            bar.anchorMax = Vector2.one;
            bar.pivot = Vector2.one;
            bar.sizeDelta = new Vector2(ScrollbarWidth, 0);
            bar.anchoredPosition = Vector2.zero;
            RectTransform handle = NewImage("Handle", bar, listImage.sprite, Color.white);
            handle.sizeDelta = new Vector2(-8, -8);
            handle.anchoredPosition = Vector2.zero;
            var scrollbar = bar.gameObject.AddComponent<Scrollbar>();
            scrollbar.handleRect = handle;
            scrollbar.targetGraphic = handle.GetComponent<Image>();
            scrollbar.direction = Scrollbar.Direction.BottomToTop;

            scroll = view.gameObject.AddComponent<ScrollRect>();
            scroll.content = list;
            scroll.viewport = viewport;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 40;
            scroll.verticalScrollbar = scrollbar;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHideAndExpandViewport;
            scroll.verticalScrollbarSpacing = Gap;
            scroll.verticalNormalizedPosition = 1;

            view.gameObject.AddComponent<PressListener>().Pressed = OnPressed;
        }

        // Just this event: an EventTrigger would take the clicks and drags too.
        private class PressListener : MonoBehaviour, IInitializePotentialDragHandler
        {
            public System.Action<PointerEventData> Pressed;
            public void OnInitializePotentialDrag(PointerEventData data) { Pressed(data); }
        }

        private void OnPressed(PointerEventData data)
        {
            EventSystem events = EventSystem.current;
            Camera cam = data.pressEventCamera;
            if (events == null || cam == null) return;
            if (press == null) usualThreshold = events.pixelDragThreshold;
            press = data;
            Vector3 at = data.pointerPressRaycast.worldPosition;
            Vector2 a = cam.WorldToScreenPoint(at), b = cam.WorldToScreenPoint(at + transform.TransformVector(0, DragStart, 0));
            events.pixelDragThreshold = Mathf.Max(usualThreshold, Mathf.RoundToInt(Vector2.Distance(a, b)));
        }

        // Back to the usual limit once the press has ended or become a drag.
        private void EndPress()
        {
            if (press == null) return;
            press = null;
            if (EventSystem.current != null) EventSystem.current.pixelDragThreshold = usualThreshold;
        }

        private void OnDisable()
        {
            EndPress();
        }

        private void OnTransformChildrenChanged()
        {
            tidy = true;
        }

        private void Update()
        {
            if (press != null && (press.dragging || press.pointerDrag != scroll.gameObject)) EndPress();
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

        private static RectTransform New(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        private static RectTransform NewImage(string name, Transform parent, Sprite sprite, Color colour)
        {
            RectTransform rt = New(name, parent);
            var image = rt.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.type = Image.Type.Sliced;
            image.color = colour;
            return rt;
        }
    }
}
