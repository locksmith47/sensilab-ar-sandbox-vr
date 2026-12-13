// SlimeCheck.cs - a driver for AutoCheck runs of slime mode. NOT part of the project: copy it into the checked
// copy's Assets (e.g. Assets/_SlimeCheck/SlimeCheck.cs) and set SANDBOX_SLIMECHECK=1, then run
//   autocheck.ps1 -Mode capture -NoEdits -WarmupFrames 6000 (the last shots wait a second of real time)
// It turns slime mode on, raises a mound at uv (0.3, 0.5) and digs a pit at (0.72, 0.5), and saves screenshots to
// SANDBOX_SLIMECHECK_OUT (default: current folder) of: one species at full speed, with contours and with the sand
// button on; slow running (logging steps run); four species with the real hand trigger held over the sand adding
// pink (logging agents before and after); glow off for half of them; a restart with no slime, then
// two species put down by hand, with the room dimmed (logging the passthrough and key light); the panel at each; the main menu; and the
// sand after leaving the mode (it should be back to normal). It also times the sim's GPU work on this PC.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace ARSandbox.Slime
{
    public class SlimeCheck : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (System.Environment.GetEnvironmentVariable("SANDBOX_SLIMECHECK") != "1") return;
            new GameObject("SlimeCheck").AddComponent<SlimeCheck>();
        }

        int frame;
        SlimeMode slime;
        string outDir;
        RenderTexture syncRT;

        void Start()
        {
            outDir = System.Environment.GetEnvironmentVariable("SANDBOX_SLIMECHECK_OUT");
            if (string.IsNullOrEmpty(outDir)) outDir = Directory.GetCurrentDirectory();
            Directory.CreateDirectory(outDir);
            syncRT = new RenderTexture(4, 4, 0, RenderTextureFormat.ARGB32);
            syncRT.Create();
        }

        void Update()
        {
            frame++;
            if (frame == 10)
            {
                slime = SlimeMode.Instance != null ? SlimeMode.Instance : FindFirstObjectByType<SlimeMode>(FindObjectsInactive.Include);
                if (slime == null) { Debug.LogError("[SlimeCheck] no SlimeMode"); return; }
                slime.SetSpeciesCount(1);
                slime.ResetSpecies();
                slime.SetSpeed(1f);
                slime.Select(0); slime.SetSelectedGlow(true);
                slime.Open();
                Debug.Log("[SlimeCheck] slime mode on: " + slime.isActiveAndEnabled + "; main-menu button "
                          + FindInactive("SlimeBtn") + "; page " + FindInactive("SlimeMenu"));
            }
            if (slime == null) return;
            if (frame == 20)
            {
                var depth = slime.VRCamera.Sandbox.DepthSource;
                float units = 0.12f / Mathf.Max(1e-5f, slime.VRCamera.HeightToMetres(1f));
                for (int k = 6; k > 0; k--) depth.ApplyBrush(new Vector2(0.3f, 0.5f), 0.14f * k / 6f, units / 6f);
                for (int k = 6; k > 0; k--) depth.ApplyBrush(new Vector2(0.72f, 0.5f), 0.12f * k / 6f, -units / 8f);
            }
            if (frame == 30 && slime.Sim != null) { slime.SetRoomLight(0.3f); slime.Restart(false); }
            if (frame == 60 || frame == 300 || frame == 599 || frame == 1109) LogLabels();
            if (frame == 600) Shots("a_one_species", true);
            if (frame == 601) SetSandOnly(true);
            if (frame == 605) Shots("b_sand_button_on", false);
            if (frame == 606) SetSandOnly(false);
            // Slow: 0.05x for 144 frames (2 s) should run about 7 steps.
            if (frame == 610) { slime.SetSpeed(0.05f); steps = slime.Sim.StepsRun; }
            if (frame == 754) Debug.Log("[SlimeCheck] 0.05x ran " + (slime.Sim.StepsRun - steps) + " steps in 144 frames (expect about 7)");
            if (frame == 755) { slime.SetSpeed(0.5f); slime.SetSpeciesCount(4); slime.Restart(false); for (int i = 0; i < 4; i++) { slime.Select(i); slime.SetSelectedGlow(true); } slime.Select(2); RefreshPage(); }
            // The real hand trigger, with a pretend hand over the front left of the pit.
            if (frame == 900)
            {
                hand = FindFirstObjectByType<HandSimTrigger>();
                if (hand == null) Debug.LogError("[SlimeCheck] no HandSimTrigger");
                else
                {
                    Vector2 size = slime.VRCamera.SandpitSizeMetres();
                    hand.DebugPalmWorld = slime.VRCamera.Placement.TransformPoint(new Vector3(-0.22f * size.x, 0.36f, -0.3f * size.y));
                    hand.DebugHover = true;
                    agents = slime.Sim.AgentCount;
                }
            }
            if (frame == 1100 && hand != null)
            {
                Debug.Log(string.Format("[SlimeCheck] hand: mode {0}, ticks {1}, agents {2} -> {3}", hand.ActiveMode, hand.TouchFrames, agents, slime.Sim.AgentCount));
                if (slime.Sim.AgentCount <= agents) Debug.LogError("[SlimeCheck] the hand added nothing");
                Shots("c_hand_adds_pink", true);
                hand.DebugHover = false;
            }
            if (frame == 1101)
            {
                slime.Select(0); slime.SetSelectedGlow(false);
                slime.Select(2); slime.SetSelectedGlow(false);
                RefreshPage();
            }
            if (frame == 1110) Shots("d_yellow_pink_no_glow", true);
            if (frame >= 1120 && frame < 1180) TimeGpu();
            // Restart empty, then yellow and blue put down by hand. Going up to two species must leave the yellow yellow.
            if (frame == 1181)
            {
                slime.SetSpeciesCount(1); slime.Select(0); slime.SetSelectedGlow(true);
                slime.Restart(true);
                RefreshPage();
                Debug.Log("[SlimeCheck] empty restart: " + slime.Sim.AgentCount + " agents");
            }
            if (frame == 1190) { LogRoom("in slime mode"); Shots("f_empty", true); }
            if (frame == 1200) HoverAt(-0.22f, -0.1f, true);
            if (frame == 1330) HoverAt(0, 0, false);
            if (frame == 1375)   // once the last drops have landed
            {
                Debug.Log("[SlimeCheck] yellow by hand: " + slime.Sim.AgentCount + " agents");
                slime.SetSpeciesCount(2); slime.Select(1); slime.SetSelectedGlow(true); RefreshPage();
            }
            if (frame == 1380) HoverAt(0.2f, -0.15f, true);
            if (frame == 1510) { HoverAt(0, 0, false); Debug.Log("[SlimeCheck] and blue: " + slime.Sim.AgentCount + " agents"); }
            if (frame == 1600) Shots("g_added_by_hand", true);
            if (frame == 1180)
                Debug.Log(string.Format("[SlimeCheck] PC GPU: empty sync {0:F3} ms, step+sync {1:F3} ms -> sim about {2:F3} ms a step",
                                        emptyMs / timed, stepMs / timed, (stepMs - emptyMs) / timed));
            if (frame == 1610)
            {
                slime.Restart(false);   // leave the setting as it comes
                exitTime = Time.unscaledTime;
                FindFirstObjectByType<ModeSelector>(FindObjectsInactive.Include).DisableCurrentMode();
                var menus = FindFirstObjectByType<UI_MenuManager>(FindObjectsInactive.Include);
                if (menus != null) menus.OpenMainMenu();
            }
            if (exitTime > 0 && !exitShot && Time.unscaledTime - exitTime > 1f && frame > 1710)
            {
                exitShot = true;
                LogRoom("after leaving");
                LogLabels();
                Shots("e_after_exit", false); PanelShot("e_main_menu");
            }
        }

        static void LogLabels()
        {
            var m = FindFirstObjectByType<TopographyLabelManager>(FindObjectsInactive.Include);
            var v = FindFirstObjectByType<VRContourLabels>(FindObjectsInactive.Include);
            int showing = 0, all = 0;
            if (v != null)
                foreach (Transform t in v.transform) { all++; if (t.gameObject.activeInHierarchy) showing++; }
            Debug.Log(string.Format("[SlimeCheck] contour labels: manager {0}, enabled {1}, labels {2}, readbacks {3}/{4}, places {5}; in the headset view {6} of {7}",
                                    m != null && m.isActiveAndEnabled, m != null && m.ContourLabelsEnabled, m != null && m.Labels != null ? m.Labels.Count : -1,
                                    TopographyLabelManager.DebugProcessed, TopographyLabelManager.DebugRequests, TopographyLabelManager.DebugPotential, showing, all));
        }

        void HoverAt(float x, float z, bool on)
        {
            if (hand == null) return;
            Vector2 size = slime.VRCamera.SandpitSizeMetres();
            if (on) hand.DebugPalmWorld = slime.VRCamera.Placement.TransformPoint(new Vector3(x * size.x, 0.36f, z * size.y));
            hand.DebugHover = on;
        }

        static void LogRoom(string when)
        {
            var pass = FindFirstObjectByType<OVRPassthroughLayer>(FindObjectsInactive.Include);
            var key = GameObject.Find(VRRoomLayout.KeyLightName);
            Debug.Log(string.Format("[SlimeCheck] room {0}: level {1:F2}, passthrough {2}, key light {3}", when,
                                    RoomDimmer.Instance != null ? RoomDimmer.Instance.Level : 1f,
                                    pass != null ? pass.textureOpacity.ToString("F2") : "none",
                                    key != null ? key.GetComponent<Light>().intensity.ToString("F2") : "none"));
        }

        float exitTime;
        bool exitShot;
        int steps, agents;
        HandSimTrigger hand;

        static void SetSandOnly(bool on)
        {
            foreach (var v in FindObjectsByType<SandboxVRCamera>(FindObjectsSortMode.None)) v.SandOnly = on;
        }

        static void RefreshPage()
        {
            foreach (var m in Resources.FindObjectsOfTypeAll<UI_SlimeMenu>()) if (m.gameObject.scene.IsValid()) m.Refresh();
        }

        // ------ GPU timing ------
        float emptyMs, stepMs;
        int timed;

        void TimeGpu()
        {
            var sim = slime.Sim;
            if (sim == null) return;
            Sync();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Sync();
            float empty = (float)sw.Elapsed.TotalMilliseconds;
            Matrix4x4 s2w;
            if (!slime.VRCamera.TryGetSandboxToWorld(out s2w)) return;
            Matrix4x4 s2l = slime.VRCamera.Placement.worldToLocalMatrix * s2w;
            sw.Restart();
            sim.Speed = 1f;
            sim.Advance(slime.VRCamera.Sandbox, s2l, slime.VRCamera.SandpitSizeMetres(), 1f / 72f);
            Sync();
            float step = (float)sw.Elapsed.TotalMilliseconds;
            emptyMs += empty;
            stepMs += step;
            timed++;
        }

        void Sync()
        {
            Graphics.Blit(Texture2D.blackTexture, syncRT);
            AsyncGPUReadback.Request(syncRT).WaitForCompletion();
        }

        static bool FindInactive(string name)
        {
            foreach (var t in Resources.FindObjectsOfTypeAll<Transform>())
                if (t.name == name && t.gameObject.scene.IsValid()) return true;
            return false;
        }

        Camera Cam()
        {
            var camGo = GameObject.Find("AutoCheck Camera");
            return camGo != null ? camGo.GetComponent<Camera>() : null;
        }

        void Shots(string prefix, bool panel)
        {
            var cam = Cam();
            var vr = slime.VRCamera;
            if (cam == null || vr == null || vr.Placement == null) { Debug.LogWarning("[SlimeCheck] no capture camera"); return; }
            Transform p = vr.Placement;
            Vector2 size = vr.SandpitSizeMetres();
            Vector3 c = p.TransformPoint(new Vector3(0, 0.03f, 0));
            Vector3 up = p.up, fwd = p.forward, right = p.right;
            bool wasOrtho = cam.orthographic;
            float fov = cam.fieldOfView;
            cam.orthographic = false;
            cam.fieldOfView = 50f;
            float dist = size.x * 0.5f / Mathf.Tan(25f * Mathf.Deg2Rad) / (1280f / 800f) * 1.25f;
            Shot(cam, prefix + "_above", c + up * dist * 1.0f, c, fwd);
            Shot(cam, prefix + "_front", c + (-fwd * Mathf.Cos(40 * Mathf.Deg2Rad) + up * Mathf.Sin(40 * Mathf.Deg2Rad)) * dist * 0.9f, c, up);
            Vector3 m = p.TransformPoint(new Vector3(-0.2f * size.x, 0.05f, 0));
            Shot(cam, prefix + "_mound", m + (-fwd * 0.8f + right * 0.3f + up * 0.6f).normalized * 0.45f, m, up);
            if (panel)
            {
                // The page scrolls: its top, middle and end.
                UnityEngine.UI.ScrollRect scroll = null;
                foreach (var s in FindObjectsByType<UnityEngine.UI.ScrollRect>(FindObjectsSortMode.None))
                    if (s.GetComponentInParent<UI_SlimeMenu>() != null) scroll = s;
                if (scroll == null) Debug.LogError("[SlimeCheck] the slime page doesn't scroll");
                for (int i = 0; i < 4 && scroll != null; i++)
                {
                    scroll.verticalNormalizedPosition = 1f - i / 3f;
                    PanelShot(prefix + "_panel" + i);
                }
                if (scroll != null) scroll.verticalNormalizedPosition = 1f;
            }
            cam.orthographic = wasOrtho;
            cam.fieldOfView = fov;
        }

        void PanelShot(string name)
        {
            var cam = Cam();
            var menus = FindFirstObjectByType<UI_MenuManager>();
            Canvas canvas = menus != null ? menus.GetComponentInParent<Canvas>() : null;
            if (cam == null || canvas == null) { Debug.LogWarning("[SlimeCheck] no panel canvas found"); return; }
            canvas = canvas.rootCanvas;
            Transform t = canvas.transform;
            Vector3[] corners = new Vector3[4];
            ((RectTransform)t).GetWorldCorners(corners);
            Vector3 mid = (corners[0] + corners[2]) * 0.5f;
            float height = Vector3.Distance(corners[0], corners[1]);
            cam.orthographic = false;
            cam.fieldOfView = 45f;
            float dist = height * 0.5f / Mathf.Tan(22.5f * Mathf.Deg2Rad) * 1.15f;
            Shot(cam, name, mid - t.forward * dist, mid, t.up);
        }

        void Shot(Camera cam, string name, Vector3 pos, Vector3 target, Vector3 up)
        {
            cam.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(target - pos, up));
            const int w = 1280, h = 800;
            var rt = RenderTexture.GetTemporary(w, h, 24, RenderTextureFormat.ARGB32);
            rt.antiAliasing = 4;
            var old = cam.targetTexture;
            var oldEye = cam.stereoTargetEye;
            cam.stereoTargetEye = StereoTargetEyeMask.None;
            cam.targetTexture = rt;
            cam.Render();
            cam.targetTexture = old;
            cam.stereoTargetEye = oldEye;
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            File.WriteAllBytes(Path.Combine(outDir, name + ".png"), tex.EncodeToPNG());
            Destroy(tex);
            Debug.Log("[SlimeCheck] saved " + name + ".png");
        }
    }
}
