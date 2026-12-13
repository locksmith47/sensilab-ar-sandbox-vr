// MenuCheck.cs - a driver for AutoCheck runs that uses the panel like a person would. NOT part of the project:
// copy it into the checked copy's Assets (e.g. Assets/_MenuCheck/MenuCheck.cs) and set SANDBOX_MENUCHECK=1, then
//   autocheck.ps1 -Mode capture -NoEdits -WarmupFrames 1500
// It shoots the main menu (top, and scrolled to the end when the list scrolls), then for every button in the
// simulation list: drags the list until the button shows, finds what a pointer at its middle would really hit,
// clicks that, shoots the page it opens, and leaves with the panel's own Exit button. On each page it logs
//   UNREACHABLE  a control outside the panel (and not in a scroll list), or covered by something else
//   CUT TEXT     a label that doesn't fit its box
//   OVERLAP      two controls on top of each other
//   CLASH        two buttons with the same label
// PNGs go to SANDBOX_MENUCHECK_OUT (default: the current folder). Look at them as well: the log can't judge sense.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Oculus.Interaction;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ARSandbox
{
    public class MenuCheck : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (System.Environment.GetEnvironmentVariable("SANDBOX_MENUCHECK") == "1") new GameObject("MenuCheck").AddComponent<MenuCheck>();
        }

        string outDir;
        UI_MenuManager menus;
        Canvas canvas;
        Camera cam;
        int problems;

        IEnumerator Start()
        {
            outDir = System.Environment.GetEnvironmentVariable("SANDBOX_MENUCHECK_OUT");
            if (string.IsNullOrEmpty(outDir)) outDir = Directory.GetCurrentDirectory();
            Directory.CreateDirectory(outDir);
            for (int i = 0; i < 60; i++) yield return null;
            menus = FindFirstObjectByType<UI_MenuManager>();
            canvas = menus.GetComponentInParent<Canvas>().rootCanvas;
            var rig = new GameObject("MenuCheck Camera");
            cam = rig.AddComponent<Camera>();
            cam.enabled = false;
            cam.stereoTargetEye = StereoTargetEyeMask.None;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.2f, 0.22f, 0.25f);
            cam.nearClipPlane = 0.01f;
            cam.fieldOfView = 45f;
            cam.targetTexture = new RenderTexture(1600, 1000, 24) { antiAliasing = 4 };
            canvas.worldCamera = cam;
            Aim();

            Transform list = Deep(menus.UI_MainMenu.transform, "ModesMenu");
            ScrollRect scroll = list.GetComponentInParent<ScrollRect>();
            // Two more modes than there are, one added late: the list has to cope with the next ones too. (The
            // committed scene also has no Gardening button; the one VRSetup makes does.)
            foreach (string extra in new[] { "GardeningBtn", "ExtraModeBtn" })
            {
                if (Deep(list, extra) != null) continue;
                GameObject copy = Instantiate(Deep(list, "WindSimulationBtn").gameObject, list, false);
                copy.name = extra;
                copy.GetComponentInChildren<Text>().text = extra == "GardeningBtn" ? "Gardening" : "Another Mode";
            }
            for (int i = 0; i < 5; i++) yield return null;
            Log("simulation list: " + (scroll != null ? "scrolls" : "doesn't scroll"));
            Shoot("00_main_menu");
            Audit("main menu");
            if (scroll != null)
            {
                yield return Drag(scroll, 2000f);
                Shoot("01_main_menu_end");
                Audit("main menu, dragged to the end");
                yield return Drag(scroll, -4000f);
                Log("dragged back: position " + scroll.verticalNormalizedPosition.ToString("F2"));
            }

            if (scroll != null) yield return Pokes(list, scroll);

            var names = new List<string>();
            foreach (Transform child in list) if (child.gameObject.activeSelf && child.GetComponentInChildren<Button>() != null) names.Add(child.name);
            Log(names.Count + " buttons: " + string.Join(", ", names));
            int n = 2;
            foreach (string name in names)
            {
                Aim();
                Button b = Deep(list, name).GetComponentInChildren<Button>();
                for (int i = 0; i < 20 && scroll != null && !Inside((RectTransform)b.transform, scroll.viewport); i++)
                    yield return Drag(scroll, 120f);
                Button hit = ButtonUnder((RectTransform)b.transform);
                if (hit != b)
                {
                    Problem("UNREACHABLE main menu " + name + " (a pointer there hits " + (hit != null ? hit.name : "nothing") + ")");
                    n++;
                    continue;
                }
                ExecuteEvents.Execute(hit.gameObject, new PointerEventData(EventSystem.current), ExecuteEvents.pointerClickHandler);
                for (int i = 0; i < 25; i++) yield return null;
                Aim();
                Log(name + " opened \"" + menus.UI_MenuTitle.text + "\"");
                Shoot(n.ToString("00") + "_" + name);
                Audit(name + " page");
                // A page that scrolls: the rest of it, a screenful at a time.
                foreach (ScrollRect s in canvas.GetComponentsInChildren<ScrollRect>())
                {
                    if (!s.isActiveAndEnabled || s.viewport == null || s.content == null) continue;
                    float hidden = s.content.rect.height - s.viewport.rect.height;
                    if (hidden < 1) continue;
                    int steps = Mathf.CeilToInt(hidden / (s.viewport.rect.height * 0.8f));
                    for (int i = 1; i <= steps; i++)
                    {
                        s.verticalNormalizedPosition = 1f - i / (float)steps;
                        for (int k = 0; k < 5; k++) yield return null;
                        Shoot(n.ToString("00") + "_" + name + "_scrolled" + i);
                        Audit(name + " page, scrolled " + i + " of " + steps);
                    }
                    s.verticalNormalizedPosition = 1f;
                    yield return null;
                }
                Button exit = menus.UI_CalibrationExitButton.GetComponentInChildren<Button>();
                if (exit == null || ButtonUnder((RectTransform)exit.transform) != exit) Problem("UNREACHABLE exit button on the " + name + " page");
                else ExecuteEvents.Execute(exit.gameObject, new PointerEventData(EventSystem.current), ExecuteEvents.pointerClickHandler);
                for (int i = 0; i < 10; i++) yield return null;
                if (!menus.UI_MainMenu.activeInHierarchy) { Problem("the " + name + " page didn't go back to the main menu"); menus.OpenMainMenu(); yield return null; }
                if (scroll != null) yield return Drag(scroll, -4000f);
                n++;
            }
            Log("finished, " + problems + " problem(s)");
        }

        void Log(string s) { Debug.Log("[MenuCheck] " + s); }
        void Problem(string s) { problems++; Log(s); }

        void Aim()
        {
            var t = (RectTransform)canvas.transform;
            var c = new Vector3[4];
            t.GetWorldCorners(c);
            Vector3 mid = (c[0] + c[2]) * 0.5f;
            // Room to spare around the panel, so anything hanging off it shows.
            float dist = Vector3.Distance(c[0], c[1]) * 0.5f / Mathf.Tan(22.5f * Mathf.Deg2Rad) * 1.5f;
            canvas.worldCamera = cam;   // the headset's input module swaps in its own
            cam.transform.SetPositionAndRotation(mid - t.forward * dist, t.rotation);
        }

        static Transform Deep(Transform root, string name)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true)) if (t.name == name) return t;
            return null;
        }

        static Rect RectIn(RectTransform r, Transform space)
        {
            var c = new Vector3[4];
            r.GetWorldCorners(c);
            Vector3 a = space.InverseTransformPoint(c[0]), b = space.InverseTransformPoint(c[2]);
            return Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
        }

        static bool Inside(RectTransform r, RectTransform area)
        {
            Rect a = RectIn(r, area), o = area.rect;
            return a.xMin >= o.xMin - 2 && a.xMax <= o.xMax + 2 && a.yMin >= o.yMin - 2 && a.yMax <= o.yMax + 2;
        }

        static string PathOf(Transform t) { return (t.parent != null ? t.parent.name + "/" : "") + t.name; }

        GameObject HitAt(Vector3 world)
        {
            var data = new PointerEventData(EventSystem.current) { position = cam.WorldToScreenPoint(world) };
            var hits = new List<RaycastResult>();
            foreach (GraphicRaycaster g in canvas.GetComponentsInChildren<GraphicRaycaster>()) g.Raycast(data, hits);
            return hits.Count > 0 ? hits[0].gameObject : null;
        }

        // What a click on the middle of it would press, or null when that's off the panel.
        Button ButtonUnder(RectTransform r)
        {
            if (!Inside(r, (RectTransform)canvas.transform)) return null;
            GameObject hit = HitAt(r.TransformPoint(r.rect.center));
            return hit != null ? hit.GetComponentInParent<Button>() : null;
        }

        // Drags the list up by `pixels` through the events a finger or ray makes.
        IEnumerator Drag(ScrollRect s, float pixels)
        {
            Vector3 from = s.viewport.TransformPoint(s.viewport.rect.center);
            GameObject hit = HitAt(from);
            GameObject target = hit != null ? ExecuteEvents.GetEventHandler<IDragHandler>(hit) : null;
            if (target != s.gameObject) { Problem("a drag on the list goes to " + (target != null ? target.name : "nothing")); yield break; }
            var e = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left, position = cam.WorldToScreenPoint(from) };
            e.pressPosition = e.position;
            e.pointerPressRaycast = new RaycastResult { gameObject = hit, module = canvas.GetComponent<GraphicRaycaster>() };
            ExecuteEvents.Execute(target, e, ExecuteEvents.initializePotentialDrag);
            ExecuteEvents.Execute(target, e, ExecuteEvents.beginDragHandler);
            for (int i = 1; i <= 6; i++)
            {
                e.position = cam.WorldToScreenPoint(from + s.viewport.TransformVector(new Vector3(0, pixels * i / 6f, 0)));
                ExecuteEvents.Execute(target, e, ExecuteEvents.dragHandler);
                yield return null;
            }
            ExecuteEvents.Execute(target, e, ExecuteEvents.endDragHandler);
            for (int i = 0; i < 90; i++) yield return null;
        }

        // Presses through the headset's own input (PointableCanvas and its module), moving a little or a lot before
        // letting go: a shaky poke still has to click, and a drag has to scroll and not click.
        IEnumerator Pokes(Transform list, ScrollRect scroll)
        {
            var panel = canvas.GetComponentInChildren<PointableCanvas>();
            if (panel == null) { Problem("no PointableCanvas; presses weren't tried"); yield break; }
            Button b = Deep(list, "WindSimulationBtn").GetComponentInChildren<Button>();
            var real = b.onClick;
            int clicks = 0;
            b.onClick = new Button.ButtonClickedEvent();
            b.onClick.AddListener(() => clicks++);
            int usual = EventSystem.current.pixelDragThreshold;
            float mm = canvas.transform.lossyScale.y * 1000f;
            foreach (float units in new[] { 0f, 15f, 30f, 200f })
            {
                clicks = 0;
                Vector3 at = b.transform.TransformPoint(((RectTransform)b.transform).rect.center);
                System.Action<PointerEventType, float> send = (type, up) => panel.ProcessPointerEvent(
                    new PointerEvent(4711, type, new Pose(at + canvas.transform.TransformVector(0, up, 0), canvas.transform.rotation)));
                send(PointerEventType.Hover, 0);
                yield return null; yield return null;
                send(PointerEventType.Select, 0);
                yield return null; yield return null;
                for (int i = 1; i <= 8; i++) { send(PointerEventType.Move, units * i / 8f); yield return null; }
                send(PointerEventType.Unselect, units);
                yield return null; yield return null;
                send(PointerEventType.Unhover, units);
                for (int i = 0; i < 90; i++) yield return null;
                float pos = scroll.verticalNormalizedPosition;
                string what = "poke moving " + units + " units (" + (units * mm).ToString("F0") + " mm): " + clicks + " click(s), list at " + pos.ToString("F2");
                bool ok = units < 100 ? clicks == 1 && pos > 0.99f : clicks == 0 && pos < 0.9f;
                if (ok) Log(what); else Problem("WRONG " + what);
            }
            if (EventSystem.current.pixelDragThreshold != usual) Problem("the drag threshold was left at " + EventSystem.current.pixelDragThreshold);
            b.onClick = real;
            Aim();
            yield return Drag(scroll, -4000f);
        }

        void Audit(string page)
        {
            Canvas.ForceUpdateCanvases();
            var root = (RectTransform)canvas.transform;
            var shown = new List<Selectable>();
            var labels = new Dictionary<string, string>();
            foreach (Selectable s in canvas.GetComponentsInChildren<Selectable>())
            {
                if (!s.isActiveAndEnabled || !s.interactable || s is Scrollbar) continue;
                var r = (RectTransform)s.transform;
                var list = s.GetComponentInParent<ScrollRect>();
                if (list != null && list.viewport != null && !Inside(r, list.viewport)) continue;   // scrolled out of sight
                if (!Inside(r, root)) { Problem("UNREACHABLE " + page + ": " + PathOf(r) + " is off the panel " + RectIn(r, root) + " panel " + root.rect); continue; }
                GameObject hit = HitAt(r.TransformPoint(r.rect.center));
                if (hit == null || hit.GetComponentInParent<Selectable>() != s)
                    Problem("UNREACHABLE " + page + ": " + PathOf(r) + " is covered by " + (hit != null ? PathOf(hit.transform) : "nothing"));
                foreach (Selectable o in shown)
                {
                    Rect a = RectIn(r, root), b = RectIn((RectTransform)o.transform, root);
                    if (Mathf.Min(a.xMax, b.xMax) - Mathf.Max(a.xMin, b.xMin) > 4 && Mathf.Min(a.yMax, b.yMax) - Mathf.Max(a.yMin, b.yMin) > 4)
                        Problem("OVERLAP " + page + ": " + PathOf(r) + " and " + PathOf(o.transform));
                }
                shown.Add(s);
                Text label = s is Button ? s.GetComponentInChildren<Text>() : null;
                if (label != null && label.text.Trim().Length > 1)
                {
                    if (labels.ContainsKey(label.text)) Problem("CLASH " + page + ": two buttons say \"" + label.text + "\"");
                    labels[label.text] = s.name;
                }
            }
            foreach (Text t in canvas.GetComponentsInChildren<Text>())
            {
                if (!t.isActiveAndEnabled || t.text.Trim().Length == 0 || t.resizeTextForBestFit) continue;
                Rect box = t.rectTransform.rect;
                bool wide = t.horizontalOverflow == HorizontalWrapMode.Overflow ? t.preferredWidth > box.width + 4 : false;
                bool tall = t.preferredHeight > box.height + 6;
                if (wide || tall) Problem("CUT TEXT " + page + ": " + PathOf(t.transform) + " \"" + t.text.Replace('\n', ' ') + "\" needs "
                                          + t.preferredWidth.ToString("F0") + "x" + t.preferredHeight.ToString("F0") + " in " + box.width.ToString("F0") + "x" + box.height.ToString("F0"));
            }
        }

        void Shoot(string name)
        {
            Canvas.ForceUpdateCanvases();
            cam.Render();
            RenderTexture before = RenderTexture.active;
            RenderTexture.active = cam.targetTexture;
            var tex = new Texture2D(cam.targetTexture.width, cam.targetTexture.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, tex.width, tex.height), 0, 0);
            tex.Apply();
            RenderTexture.active = before;
            File.WriteAllBytes(Path.Combine(outDir, name + ".png"), tex.EncodeToPNG());
            Destroy(tex);
        }
    }
}
