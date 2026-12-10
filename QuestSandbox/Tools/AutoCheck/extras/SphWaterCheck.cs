// SphWaterCheck.cs - a driver for AutoCheck runs of the SPH water mode. NOT part of the project: copy it into the
// checked copy's Assets (e.g. Assets/_SphWaterCheck/SphWaterCheck.cs) and set SANDBOX_SPHWATERCHECK=1, then run
//   autocheck.ps1 -Mode capture -NoEdits -WarmupFrames 1300
// It turns SPH water on, puts a cupped debug hand on the sand at uv (0.3, 0.5), floods over it, lifts the hand
// 30 cm (it should carry water up), opens it (the water pours out), rains on a second spot, logs the fluid
// (particles, wet nodes, depth, particles held up, step time) and saves its own screenshots to
// SANDBOX_SPHWATERCHECK_OUT.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
using System.IO;
using UnityEngine;

namespace ARSandbox.SphWater
{
    public class SphWaterCheck : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (System.Environment.GetEnvironmentVariable("SANDBOX_SPHWATERCHECK") != "1") return;
            new GameObject("SphWaterCheck").AddComponent<SphWaterCheck>();
        }

        static readonly Vector2 Uv = new Vector2(0.3f, 0.5f);
        int frame;
        SphWaterMode water;
        string outDir;
        float maxStepMs;
        float cupHeight;
        float shotHeight = 0.08f;
        Vector2 shotUv = Uv;
        HandSimTrigger trigger;

        void Start()
        {
            outDir = System.Environment.GetEnvironmentVariable("SANDBOX_SPHWATERCHECK_OUT");
            if (string.IsNullOrEmpty(outDir)) outDir = Directory.GetCurrentDirectory();
            Directory.CreateDirectory(outDir);
        }

        // The cupped debug hand's palm at Uv, `height` above the sand there (world).
        Vector3 CupPalm(float height)
        {
            var vr = water.VRCamera;
            Vector2 size = vr.SandpitSizeMetres();
            float ground = water.DepthSource.GetHeight(Uv) * vr.HeightToMetres(1f);
            return vr.Placement.TransformPoint(new Vector3((Uv.x - 0.5f) * size.x, ground + height, (Uv.y - 0.5f) * size.y));
        }

        void Update()
        {
            frame++;
            if (frame == 10)
            {
                water = SphWaterMode.Instance != null ? SphWaterMode.Instance : FindFirstObjectByType<SphWaterMode>(FindObjectsInactive.Include);
                if (water == null) { Debug.LogError("[SphWaterCheck] no SphWaterMode"); return; }
                water.Open();
                Debug.Log("[SphWaterCheck] SPH water on: " + water.isActiveAndEnabled
                          + "; main-menu button " + FindInactive("SphWaterBtn") + "; page " + FindInactive("SphWaterMenu"));
            }
            if (water == null) return;
            if (water.Fluid != null) water.Fluid.StatsEnabled = true;
            // A cupped hand resting on the sand, then a flood on top of it.
            if (frame == 60) { water.DebugCup = true; cupHeight = 0.004f; Debug.Log("[SphWaterCheck] cupped hand down at uv " + Uv); }
            if (water.DebugCup) water.DebugCupPalmWorld = CupPalm(cupHeight);
            if (frame == 80) water.Flood(Uv);
            // More water in one spot, stacked deep (the old pressure solver "boiled" in deep water).
            if (frame == 90 || frame == 100 || frame == 110) water.Flood(new Vector2(0.65f, 0.35f));
            // Lift it 30 cm over 2 s, hold, then open it (the water pours out).
            if (frame > 300 && frame <= 444) cupHeight = Mathf.Lerp(0.004f, 0.3f, (frame - 300) / 144f);
            if (frame == 700) { water.DebugCup = false; Debug.Log("[SphWaterCheck] hand opened"); }
            // Rain from a debug hand held still 20 cm over the far side for 2.5 s: the cloud builds for 0.9 s, then
            // it rains (HandSimTrigger, as on the headset).
            if (frame == 740)
            {
                trigger = FindFirstObjectByType<HandSimTrigger>();
                if (trigger == null) Debug.LogWarning("[SphWaterCheck] no HandSimTrigger: raining directly");
                else { trigger.DebugHover = true; trigger.DebugLog = true; }
            }
            if (frame >= 740 && frame < 920)
            {
                Vector2 rainUv = new Vector2(0.7f, 0.6f);
                if (trigger != null)
                {
                    var vr = water.VRCamera;
                    Vector2 size = vr.SandpitSizeMetres();
                    float ground = water.DepthSource.GetHeight(rainUv) * vr.HeightToMetres(1f);
                    trigger.DebugPalmWorld = vr.Placement.TransformPoint(new Vector3((rainUv.x - 0.5f) * size.x, ground + 0.2f, (rainUv.y - 0.5f) * size.y));
                }
                else if (water.Fluid != null && frame >= 805)
                {
                    Vector2 size = water.Fluid.SizeLocal;
                    water.AddRainLocal(new Vector2((rainUv.x - 0.5f) * size.x, (rainUv.y - 0.5f) * size.y), 0.036f, 0.06f, 1f / 72f, 0);
                }
                if (frame == 770) { shotUv = rainUv; shotHeight = 0.15f; Shots("s0770_cloud_building", false); shotUv = Uv; }
                if (frame == 880) { shotUv = rainUv; shotHeight = 0.12f; Shots("s0880_raining", false); shotUv = Uv; }
            }
            if (frame == 920 && trigger != null) trigger.DebugHover = false;
            // Water thrown over the +x wall: it should leave the fluid and fly on as fading drops.
            if (frame == 960 && water.Fluid != null)
            {
                var f = water.Fluid;
                float x0 = f.SizeLocal.x * 0.5f - 0.07f, y0 = f.RimHeight + 0.02f;
                int added = 0;
                for (int a = 0; a < 5; a++)
                    for (int b = 0; b < 5; b++)
                        for (int c = 0; c < 3; c++, added++)
                            f.Add(new Vector3(x0 + a * f.Spacing, y0 + c * f.Spacing, -0.03f + b * f.Spacing), new Vector3(1.6f, 1.2f, 0));
                Debug.Log(string.Format("[SphWaterCheck] threw {0} particles over the +x wall (rim {1:F3} m)", added, f.RimHeight));
            }
            // ~0.15 s and ~0.35 s after the throw: the drops are about 0.15 m and 0.45 m past the wall.
            if (frame == 972) { shotUv = new Vector2(1.1f, 0.5f); shotHeight = 0.22f; Shots("s0972_thrown", false); shotUv = Uv; }
            if (frame == 985) { shotUv = new Vector2(1.3f, 0.5f); shotHeight = 0.12f; Shots("s0985_thrown", false); shotUv = Uv; }
            if (water.Fluid != null) maxStepMs = Mathf.Max(maxStepMs, water.Fluid.LastStepMs);
            if (frame % 36 == 0) Log();
            if (frame == 200) { shotHeight = 0.06f; Shots("s0200_cup_in_flood", false); }
            if (frame == 400) { shotHeight = 0.08f; Shots("s0400", true); }
            if (frame == 560) { shotHeight = 0.25f; Shots("s0560_lifted", false); }
            if (frame == 712) { shotHeight = 0.15f; Shots("s0712_pouring", false); }
            if (frame == 1000) { shotHeight = 0.08f; Shots("s1000", false); }
            if (frame == 1100) water.SetShowParticles(true);
            if (frame == 1110) { Shots("s1110_particles", false); water.SetShowParticles(false); }
            if (frame == 1150) { water.Drain(); Debug.Log("[SphWaterCheck] drained"); }
            if (frame == 1180) Log();
        }

        static bool FindInactive(string name)
        {
            foreach (var t in Resources.FindObjectsOfTypeAll<Transform>())
                if (t.name == name && t.gameObject.scene.IsValid()) return true;
            return false;
        }

        void Log()
        {
            var f = water.Fluid;
            string text = f == null ? "no fluid" : string.Format("count {0}, pending {1}, wet nodes {2}, max depth {3:F1} mm, surface {4:F2} L of {5:F2} L, held up {6}, cup {7} at {8:F2} m, substeps {9}, step {10:F2} ms (max {11:F2}), rms speed {12:F3} m/s, deepest {13:F1} mm, substep 1/{14:F0} s, not water {15}, thrown in the air {16} around {17}",
                f.Count, f.Pending, f.WetNodes, f.MaxDepthMetres * 1000, f.SurfaceLitres, f.Litres, f.HeldParticles, water.DebugCup, cupHeight, f.LastSubsteps, f.LastStepMs, maxStepMs, f.RmsSpeed, f.DeepestMetres * 1000, f.SubstepSeconds > 0 ? 1f / f.SubstepSeconds : 0, f.Gone, f.ThrownInAir, f.ThrownCentre.ToString("F2"));
            string hand = "";
            if (f != null)
            {
                var info = f.HandWater[1];
                hand = string.Format("; right hand: cup holds {0}, water under palm {1:F1} mm (surface {2:F3}, ground {3:F3}), water owns it {4}; bodies {5}",
                    info.Held, info.Depth * 1000, info.Surface, info.Ground, water.WaterOwns[1], water.LastBodyCount);
            }
            string rain = trigger != null ? string.Format("; rain trigger mode {0}, touches {1}", trigger.ActiveMode, trigger.TouchFrames) : "";
            Debug.Log(string.Format("[SphWaterCheck] frame {0} t={1:F1}s: \"{2}\"; {3}{4}{5}", frame, Time.time, water.Status, text, hand, rain));
        }

        void Shots(string prefix, bool panel)
        {
            var camGo = GameObject.Find("AutoCheck Camera");
            var cam = camGo != null ? camGo.GetComponent<Camera>() : null;
            var vr = water.VRCamera;
            if (cam == null || vr == null || vr.Placement == null) { Debug.LogWarning("[SphWaterCheck] no capture camera"); return; }
            Transform p = vr.Placement;
            Vector2 size = vr.SandpitSizeMetres();
            Vector3 c = p.TransformPoint(new Vector3((shotUv.x - 0.5f) * size.x, shotHeight, (shotUv.y - 0.5f) * size.y));
            Vector3 up = p.up, fwd = p.forward, right = p.right;
            bool wasOrtho = cam.orthographic;
            float fov = cam.fieldOfView;
            cam.orthographic = false;
            cam.fieldOfView = 45f;
            Shot(cam, prefix + "_front", c + (-fwd * Mathf.Cos(30 * Mathf.Deg2Rad) + up * Mathf.Sin(30 * Mathf.Deg2Rad)) * 0.6f, c, up);
            Shot(cam, prefix + "_side", c + (right * Mathf.Cos(35 * Mathf.Deg2Rad) - fwd * 0.3f + up * Mathf.Sin(35 * Mathf.Deg2Rad)) * 0.6f, c, up);
            Shot(cam, prefix + "_above", c + up * 0.55f - fwd * 0.12f, c, fwd);
            if (panel)
            {
                var menus = FindFirstObjectByType<UI_MenuManager>();
                Canvas canvas = menus != null ? menus.GetComponentInParent<Canvas>() : null;
                if (canvas != null)
                {
                    canvas = canvas.rootCanvas;
                    Transform t = canvas.transform;
                    Vector3[] corners = new Vector3[4];
                    ((RectTransform)t).GetWorldCorners(corners);
                    Vector3 mid = (corners[0] + corners[2]) * 0.5f;
                    float height = Vector3.Distance(corners[0], corners[1]);
                    float dist = height * 0.5f / Mathf.Tan(22.5f * Mathf.Deg2Rad) * 1.15f;
                    Shot(cam, prefix + "_panel", mid - t.forward * dist, mid, t.up);
                }
                else Debug.LogWarning("[SphWaterCheck] no panel canvas found");
            }
            cam.orthographic = wasOrtho;
            cam.fieldOfView = fov;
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
            Debug.Log("[SphWaterCheck] saved " + name + ".png");
        }
    }
}
