// AntColonyCheck.cs - a driver for AutoCheck runs of Ant Colony mode. NOT part of the project: copy it into the
// checked copy's Assets (e.g. Assets/_AntColonyCheck/AntColonyCheck.cs) and set SANDBOX_ANTCHECK=1, then run
//   autocheck.ps1 -Mode capture -NoEdits -WarmupFrames 2700
// It turns the mode on, logs the colony (ants out, soldiers, food home, nests) and the main-thread cost of the
// simulation and of gathering the draws, adds a spider and a grasshopper next to the ants' trail, shows the scent
// trails, digs up the nest, and saves screenshots (the whole pit, the nest, the food, the spider, the trails and
// the page) to SANDBOX_ANTCHECK_OUT (default: the current folder).
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
using System.IO;
using UnityEngine;

namespace ARSandbox.AntColony
{
    public class AntColonyCheck : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (System.Environment.GetEnvironmentVariable("SANDBOX_ANTCHECK") != "1") return;
            new GameObject("AntColonyCheck").AddComponent<AntColonyCheck>();
        }

        int frame;
        AntColonyMode mode;
        string outDir;
        float maxTick, sumTick, maxBuild, sumBuild;
        int samples;

        void Start()
        {
            outDir = System.Environment.GetEnvironmentVariable("SANDBOX_ANTCHECK_OUT");
            if (string.IsNullOrEmpty(outDir)) outDir = Directory.GetCurrentDirectory();
            Directory.CreateDirectory(outDir);
        }

        void Update()
        {
            frame++;
            if (frame == 10)
            {
                mode = AntColonyMode.Instance != null ? AntColonyMode.Instance : FindFirstObjectByType<AntColonyMode>(FindObjectsInactive.Include);
                if (mode == null) { Debug.LogError("[AntColonyCheck] no AntColonyMode"); return; }
                mode.SetShowScent(false);
                mode.SetWaterLevel(0.25f);
                mode.Open();
                Debug.Log("[AntColonyCheck] ant colony on: " + mode.isActiveAndEnabled + "; main-menu button " + FindInactive("AntColonyBtn") + "; page " + FindInactive("AntColonyMenu"));
            }
            if (mode == null || mode.Sim == null) return;
            var sim = mode.Sim;
            if (frame > 120)
            {
                maxTick = Mathf.Max(maxTick, mode.LastTickMs);
                maxBuild = Mathf.Max(maxBuild, mode.LastBuildMs);
                sumTick += mode.LastTickMs;
                sumBuild += mode.LastBuildMs;
                samples++;
            }
            if (frame % 144 == 0) Log();
            if (frame == 700) Shots("a0700", Nest(), 0.35f);
            if (frame == 900 && sim.Foragers.Count > 0) Shots("a0900_close", sim.Foragers[sim.Foragers.Count / 2].Pos, 0.07f);
            if (frame == 1000 && sim.Foragers.Count > 0) Shots("a1000_close", sim.Foragers[sim.Foragers.Count - 1].Pos, 0.12f);
            if (frame == 1100) Shots("a1100_food", Food(), 0.3f);
            if (frame == 1150)
            {
                // A spider and a grasshopper where the ants walk (between the nest and the food).
                Vector2 a = Nest(), b = Food();
                sim.AddSpider(Vector2.Lerp(a, b, 0.5f) + new Vector2(8, 0));
                sim.AddGrasshopper(Vector2.Lerp(a, b, 0.3f) + new Vector2(-10, 6));
                Debug.Log("[AntColonyCheck] added a spider and a grasshopper");
            }
            if (frame == 1400) Shots("a1400_spider", SpiderPos(), 0.25f);
            if (frame == 1900) Shots("a1900_spider", SpiderPos(), 0.25f);
            if (frame == 1950) mode.SetShowScent(true);
            if (frame == 2000) { Shots("a2000_scent", Nest(), 0.5f); Overview("a2000_scent"); }
            if (frame == 2050) { mode.SetShowScent(false); Overview("a2050"); Panel("a2050"); }
            if (frame == 2100)
            {
                var ds = FindFirstObjectByType<DepthSource>();
                Vector2 n = Nest();
                Vector2 uv = new Vector2(n.x / sim.Width, n.y / sim.Height);
                for (int i = 0; i < 3; i++) ds.ApplyBrush(uv, 0.05f, -0.2f);
                Debug.Log("[AntColonyCheck] dug up the nest at uv " + uv);
            }
            if (frame == 2300) Shots("a2300_dug", sim.Queen != null ? sim.Queen.Pos : Nest(), 0.35f);
            if (frame == 2400) { Vector2 at = sim.Queen != null ? sim.Queen.Pos : Nest(); sim.CreateAnts(800, at, 0f); Debug.Log("[AntColonyCheck] stress: 800 more ants by the queen"); }
            if (frame == 2650) { Log(); Overview("a2650"); }
            if (frame == 2700) { sumTick = sumBuild = maxTick = maxBuild = 0; samples = 0; }
            if (frame == 3100) { Log(); Shots("a3100_crowd", sim.Queen != null ? sim.Queen.Pos : Nest(), 0.4f); Overview("a3100"); }
        }

        Vector2 Nest()
        {
            var sim = mode.Sim;
            foreach (var n in sim.Nests) return n.Pos;
            return new Vector2(sim.Width / 2, sim.Height / 2);
        }

        Vector2 Food()
        {
            var sim = mode.Sim;
            foreach (var f in sim.Foods) return f.Pos;
            return Nest();
        }

        Vector2 SpiderPos()
        {
            foreach (var o in mode.Sim.Others) if (o.Kind == AgentKind.Spider) return o.Pos;
            return Nest();
        }

        static bool FindInactive(string name)
        {
            foreach (var t in Resources.FindObjectsOfTypeAll<Transform>())
                if (t.name == name && t.gameObject.scene.IsValid()) return true;
            return false;
        }

        void Log()
        {
            var sim = mode.Sim;
            int spiders = 0, hoppers = 0, berries = 0, carried = 0;
            foreach (var o in sim.Others)
            {
                if (o.Kind == AgentKind.Spider) spiders++;
                else if (o.Kind == AgentKind.Grasshopper) hoppers++;
                else berries++;
                if (o.Lifters.Count > 0) carried++;
            }
            int nests = 0, broken = 0;
            foreach (var n in sim.Nests) { if (n.Destroyed) broken++; else nests++; }
            foreach (var o in sim.Others)
                if (o.Kind != AgentKind.Berry)
                    Debug.Log(string.Format("[AntColonyCheck]   {0} at ({1:F1},{2:F1}) dir {3:F0} goal {4:F0} alive {5} hp {6:F0} attacking {7} stop {8} blocked {9} lifters {10}",
                        o.Kind, o.Pos.x, o.Pos.y, o.Dir, o.GoalDir, o.Alive, o.Health, o.Attacking, o.StopTime, sim.Blocked(o.Pos), o.Lifters.Count));
            Debug.Log(string.Format("[AntColonyCheck] frame {0} t={1:F1}s sim t={2:F1}s: {3} ants out ({4} left), {5} soldiers, {6} dead, food home {7}, foods {8}, nests {9} (+{10} broken), queen {11}, spiders {12}, grasshoppers {13}, berries {14}, being carried {15}; water {16:F3} m (range {17:F3}..{18:F3}); tick {19:F2} ms (avg {20:F2}, max {21:F2}), draw build {22:F2} ms (avg {23:F2}, max {24:F2}); \"{25}\"",
                frame, Time.time, sim.Time, sim.FieldForagers, sim.ForagersLeft, sim.FieldSoldiers, sim.Dead.Count, sim.FoodCollected, sim.Foods.Count,
                nests, broken, sim.Queen != null, spiders, hoppers, berries, carried, sim.WaterHeight, sim.LowHeight, sim.HighHeight,
                mode.LastTickMs, samples > 0 ? sumTick / samples : 0, maxTick, mode.LastBuildMs, samples > 0 ? sumBuild / samples : 0, maxBuild,
                mode.Status.Replace("\n", " | ")));
        }

        Camera Cam()
        {
            var camGo = GameObject.Find("AutoCheck Camera");
            return camGo != null ? camGo.GetComponent<Camera>() : null;
        }

        // Close-ups around a sim position: from the front at 35 degrees and from above.
        void Shots(string prefix, Vector2 simPos, float dist)
        {
            var cam = Cam();
            var vr = mode.VRCamera;
            if (cam == null || vr == null || vr.Placement == null) { Debug.LogWarning("[AntColonyCheck] no capture camera"); return; }
            Transform p = vr.Placement;
            Vector2 size = vr.SandpitSizeMetres();
            var sim = mode.Sim;
            Vector3 local = new Vector3(simPos.x * AntColonySim.UnitMetres - size.x / 2, sim.HeightAt(simPos), simPos.y * AntColonySim.UnitMetres - size.y / 2);
            Vector3 c = p.TransformPoint(local);
            Vector3 up = p.up, fwd = p.forward;
            bool wasOrtho = cam.orthographic;
            float fov = cam.fieldOfView;
            cam.orthographic = false;
            cam.fieldOfView = 40f;
            Shot(cam, prefix + "_front", c + (-fwd * Mathf.Cos(40 * Mathf.Deg2Rad) + up * Mathf.Sin(40 * Mathf.Deg2Rad)) * dist, c, up);
            Shot(cam, prefix + "_above", c + up * dist - fwd * 0.05f, c, fwd);
            cam.orthographic = wasOrtho;
            cam.fieldOfView = fov;
        }

        // The whole pit from where someone would stand, and from straight above.
        void Overview(string prefix)
        {
            var cam = Cam();
            var vr = mode.VRCamera;
            if (cam == null || vr == null || vr.Placement == null) return;
            Transform p = vr.Placement;
            Vector2 size = vr.SandpitSizeMetres();
            bool wasOrtho = cam.orthographic;
            float fov = cam.fieldOfView;
            cam.orthographic = false;
            cam.fieldOfView = 60f;
            Vector3 c = p.TransformPoint(new Vector3(0, 0.03f, 0));
            Shot(cam, prefix + "_standing", p.TransformPoint(new Vector3(0, 0.75f, -size.y * 0.5f - 0.4f)), c, p.up);
            Shot(cam, prefix + "_top", p.TransformPoint(new Vector3(0, 1.05f, -0.01f)), c, p.forward);
            cam.orthographic = wasOrtho;
            cam.fieldOfView = fov;
        }

        void Panel(string prefix)
        {
            var cam = Cam();
            var menus = FindFirstObjectByType<UI_MenuManager>();
            Canvas canvas = menus != null ? menus.GetComponentInParent<Canvas>() : null;
            if (cam == null || canvas == null) { Debug.LogWarning("[AntColonyCheck] no panel canvas found"); return; }
            canvas = canvas.rootCanvas;
            Transform t = canvas.transform;
            Vector3[] corners = new Vector3[4];
            ((RectTransform)t).GetWorldCorners(corners);
            Vector3 mid = (corners[0] + corners[2]) * 0.5f;
            float height = Vector3.Distance(corners[0], corners[1]);
            float dist = height * 0.5f / Mathf.Tan(22.5f * Mathf.Deg2Rad) * 1.15f;
            bool wasOrtho = cam.orthographic;
            float fov = cam.fieldOfView;
            cam.orthographic = false;
            cam.fieldOfView = 45f;
            Shot(cam, prefix + "_panel", mid - t.forward * dist, mid, t.up);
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
            Debug.Log("[AntColonyCheck] saved " + name + ".png");
        }
    }
}
