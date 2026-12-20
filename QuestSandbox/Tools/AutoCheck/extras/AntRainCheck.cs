// AntRainCheck.cs - a driver for AutoCheck runs that rains on an ant nest until it floods. NOT part of the project:
// copy it into the checked copy's Assets (e.g. Assets/_XCheck/AntRainCheck.cs) and set SANDBOX_ANTRAIN=1, then run
//   autocheck.ps1 -Mode capture -NoEdits -SetUpVR -WarmupFrames 3600
// A colony grows a while, Rain is picked on the page and a hand is held over the nest until it floods. Logs the water
// coming up, the nest soaking, the ants rushing out with eggs and the water draining, and saves screenshots (and the
// panel) to SANDBOX_ANTRAIN_OUT (default: the current folder).
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
using System.Collections;
using System.IO;
using UnityEngine;

namespace ARSandbox.AntColony
{
    public class AntRainCheck : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (System.Environment.GetEnvironmentVariable("SANDBOX_ANTRAIN") == "1") new GameObject("AntRainCheck").AddComponent<AntRainCheck>();
        }

        AntColonyMode mode;
        string outDir;
        AntColonySim Sim { get { return mode.Sim; } }

        static void Log(string s) { Debug.Log("[AntRain] frame " + Time.frameCount + ": " + s); }

        IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }

        int Carrying() { int c = 0; foreach (Agent a in Sim.Foragers) if (a.HasEgg && a.Alive) c++; return c; }

        void State(string what)
        {
            Log(what + ": water " + Sim.WaterLevel.ToString("F3") + " (rise " + mode.RainRise.ToString("F3") + "), soak " + Sim.NestSoak.ToString("F2")
                + ", floods " + Sim.Floods + ", out " + Sim.OutCount + ", in " + Sim.InNestCount + ", eggs in nest " + Sim.EggCount
                + ", carried " + Carrying() + ", saved " + EggsSaved() + ", nests " + Sim.Nests.Count + ", queen out " + (Sim.Queen != null) + "; \"" + mode.Status + "\"");
        }

        int EggsSaved() { return Sim.EggsSaved; }

        IEnumerator Start()
        {
            outDir = System.Environment.GetEnvironmentVariable("SANDBOX_ANTRAIN_OUT");
            if (string.IsNullOrEmpty(outDir)) outDir = Directory.GetCurrentDirectory();
            Directory.CreateDirectory(outDir);
            yield return Frames(10);
            mode = AntColonyMode.Instance != null ? AntColonyMode.Instance : FindFirstObjectByType<AntColonyMode>(FindObjectsInactive.Include);
            mode.SetShowScent(false);
            mode.SetNaturalGround(true);
            mode.SetWaterLevel(0.15f);
            mode.Open();
            while (mode.Sim == null || !mode.WaitingForQueen) yield return null;
            mode.PlaceQueenForMe();
            yield return Frames(200);
            Sim.SetPopulation(300, 30);
            yield return Frames(900);
            Nest home = Sim.OperatingNest();
            if (home == null) { Log("no nest to rain on"); yield break; }
            Vector2 at = home.Pos;
            State("before rain");
            Overview("r0");
            Shots("r0_nest", at, 0.2f);

            // Rain picked on the page.
            var page = FindFirstObjectByType<UI_AntColonyMenu>();
            foreach (var b in page.GetComponentsInChildren<UnityEngine.UI.Button>())
            {
                var label = b.GetComponentInChildren<UnityEngine.UI.Text>();
                if (label != null && label.text == "Rain") b.onClick.Invoke();
            }
            yield return Frames(10);
            Log("rain picked: " + mode.RainInHand);
            Panel("r1");

            // A hand over the nest until it floods (or 25 s).
            var trigger = FindFirstObjectByType<HandSimTrigger>();
            Vector2 size = mode.VRCamera.SandpitSizeMetres();
            trigger.DebugPalmWorld = mode.VRCamera.Placement.TransformPoint(new Vector3(at.x * 0.004f - size.x / 2, Sim.HeightAt(at) + 0.2f, at.y * 0.004f - size.y / 2));
            trigger.DebugHover = true;
            int frames = 0, shot = 0;
            while (Sim.Floods == 0 && frames < 1800)
            {
                yield return null;
                frames++;
                if (frames % 180 == 0) State("raining " + frames + " frames");
                if (frames == 300) Shots("r2_raining", at, 0.35f);
            }
            State("flooded after " + frames + " frames");
            for (int i = 0; i < 4; i++)
            {
                yield return Frames(45);
                Shots("r3_rush" + shot++, at, 0.18f);
                State("rushing");
            }
            trigger.DebugHover = false;

            // Draining, and the queen's new nest.
            for (int i = 0; i < 8; i++)
            {
                yield return Frames(360);
                State("after " + (i + 1) * 5 + " s");
                if (i == 1) Overview("r4");
            }
            if (Sim.Queen != null) Shots("r5_queen", Sim.Queen.Pos, 0.2f);
            Nest again = Sim.OperatingNest();
            if (again != null) Shots("r5_newnest", again.Pos, 0.2f);
            Overview("r5");
            Log("done");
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
            if (cam == null || vr == null || vr.Placement == null) { Debug.LogWarning("[AntRain] no capture camera"); return; }
            Transform p = vr.Placement;
            Vector2 size = vr.SandpitSizeMetres();
            var sim = Sim;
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
            if (cam == null || canvas == null) { Debug.LogWarning("[AntRain] no panel canvas found"); return; }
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
            Debug.Log("[AntRain] saved " + name + ".png");
        }
    }
}
