// SlimeCheck.cs - a driver for AutoCheck runs of slime mode. NOT part of the project: copy it into the checked
// copy's Assets (e.g. Assets/_SlimeCheck/SlimeCheck.cs) and set SANDBOX_SLIMECHECK=1, then run
//   autocheck.ps1 -Mode capture -NoEdits -WarmupFrames 1600
// It turns slime mode on, raises a mound at uv (0.3, 0.5) and digs a pit at (0.72, 0.5), lets the slime grow and
// saves screenshots of the whole pit (above and at an angle) at several times, then switches to three species
// with new behaviour, and shoots the panel's Slime page and the main menu. It also times the sim's GPU work on
// this PC (a forced sync after each step, minus an empty sync) to SANDBOX_SLIMECHECK_OUT (default: current folder).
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
                slime.SetSandPull(-0.5f);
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
                Debug.Log("[SlimeCheck] raised a mound at (0.3, 0.5) and dug a pit at (0.72, 0.5)");
            }
            if (frame == 30 && slime.Sim != null) slime.Restart();
            if (frame == 300 || frame == 700 || frame == 1050) Shots("s" + frame.ToString("0000"), false);
            if (frame == 1060)
            {
                slime.SetSpeciesCount(3);
                slime.NewSpecies();
                slime.Restart();
                Debug.Log("[SlimeCheck] three species, new behaviour, restarted");
            }
            if (frame == 1450) Shots("s" + frame.ToString("0000") + "_3species", true);
            if (frame >= 1460 && frame < 1520) TimeGpu();
            if (frame == 1520)
            {
                Debug.Log(string.Format("[SlimeCheck] PC GPU: empty sync {0:F3} ms, step+sync {1:F3} ms -> sim about {2:F3} ms a step",
                                        emptyMs / timed, stepMs / timed, (stepMs - emptyMs) / timed));
                var menus = FindFirstObjectByType<UI_MenuManager>(FindObjectsInactive.Include);
                if (menus != null) menus.OpenMainMenu();
            }
            if (frame == 1530) PanelShot("main_menu");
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
            sim.Step(slime.VRCamera.Sandbox, s2l, slime.VRCamera.SandpitSizeMetres(), 1f / 72f);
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
            if (panel) PanelShot(prefix + "_panel");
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
