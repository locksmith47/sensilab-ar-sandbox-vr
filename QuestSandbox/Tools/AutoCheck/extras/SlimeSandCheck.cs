// SlimeSandCheck.cs - a driver for AutoCheck runs of slime mode's tastes in sand. NOT part of the project: copy it
// into the checked copy's Assets (e.g. Assets/_SlimeCheck/SlimeSandCheck.cs), set SANDBOX_SLIMESANDCHECK=1, then run
//   autocheck.ps1 -Mode capture -NoEdits -WarmupFrames 9000
// It builds a ridge and a trough running left to right and a ridge and a trough running front to back, then grows one
// species with one taste at a time and logs how many of its agents are on each (as a multiple of an even spread),
// how high they are and how steep their ground is. A taste that works shows up on its own column. Screenshots go
// to SANDBOX_SLIMECHECK_OUT.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
using System.Collections;
using System.IO;
using UnityEngine;

namespace ARSandbox.Slime
{
    public class SlimeSandCheck : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (System.Environment.GetEnvironmentVariable("SANDBOX_SLIMESANDCHECK") == "1") new GameObject("SlimeSandCheck").AddComponent<SlimeSandCheck>();
        }

        struct A { public float X, Y, Angle; public uint Species; }

        SlimeMode slime;
        string outDir;

        // Where the lines are, as shares of the tray from its middle.
        const float RidgeZ = 0.3f, TroughZ = -0.3f, RidgeX = -0.3f, TroughX = 0.3f;

        IEnumerator Start()
        {
            outDir = System.Environment.GetEnvironmentVariable("SANDBOX_SLIMECHECK_OUT");
            if (string.IsNullOrEmpty(outDir)) outDir = Directory.GetCurrentDirectory();
            Directory.CreateDirectory(outDir);
            for (int i = 0; i < 20; i++) yield return null;
            slime = SlimeMode.Instance != null ? SlimeMode.Instance : FindFirstObjectByType<SlimeMode>(FindObjectsInactive.Include);
            var vr = slime.VRCamera;
            float units = 0.05f / Mathf.Max(1e-5f, vr.HeightToMetres(1f));
            for (int i = 0; i <= 60; i++)
            {
                float a = -0.45f + 0.9f * i / 60f;
                Brush(a, RidgeZ, units); Brush(a, TroughZ, -units); Brush(RidgeX, a, units); Brush(TroughX, a, -units);
            }
            slime.Open();
            slime.SetSpeciesCount(1); slime.Select(0); slime.SetSpeed(2f); slime.SetRoomLight(1f);
            for (int i = 0; i < 60; i++) yield return null;
            yield return Try("none", SlimeSim.Sand.Height, 0f);
            yield return Try("valleys", SlimeSim.Sand.Height, -0.7f);
            yield return Try("peaks", SlimeSim.Sand.Height, 0.7f);
            yield return Try("steep", SlimeSim.Sand.Slopes, 0.7f);
            yield return Try("flat", SlimeSim.Sand.Slopes, -0.7f);
            yield return Try("ridges_left_right", SlimeSim.Sand.RidgesLeftRight, 0.7f);
            yield return Try("ridges_front_back", SlimeSim.Sand.RidgesFrontBack, 0.7f);
            yield return Try("troughs_left_right", SlimeSim.Sand.TroughsLeftRight, 0.7f);
            yield return Try("troughs_front_back", SlimeSim.Sand.TroughsFrontBack, 0.7f);
            yield return Try("avoids_ridges_left_right", SlimeSim.Sand.RidgesLeftRight, -0.7f);
            slime.ResetSpecies();
            slime.SetSpeciesCount(4);
            slime.Restart(false);
            for (int i = 0; i < 500; i++) yield return null;
            for (int s = 0; s < 4; s++) Measure("as it comes, " + SlimeSim.Names[s], s);
            Shot("z_all_four");
            slime.SetSpeed(0.5f);
            // The page's own controls: New Species, another species' slider, and Reset; all kept for next time.
            Press("NewSpecies");
            Debug.Log("[SlimeSandCheck] New Species: " + Tell());
            slime.Restart(false);
            for (int i = 0; i < 500; i++) yield return null;
            Shot("z_new_species");
            Press("SandOfBlue");
            var slider = Find("TroughsFrontBackSlider").GetComponentInChildren<UnityEngine.UI.Slider>(true);
            slider.value = -0.4f;
            string saved = PlayerPrefs.GetString("Slime.Behaviour");
            bool ok = slime.Selected == 1 && Mathf.Approximately(slime.SpeciesAt(1).Sand[(int)SlimeSim.Sand.TroughsFrontBack], -0.4f)
                      && Mathf.Approximately(slime.Sim.SpeciesSettings[1].Sand[(int)SlimeSim.Sand.TroughsFrontBack], -0.4f);
            string before = Tell();
            slime.SendMessage("LoadBehaviour");
            ok &= before == Tell() && saved.Length > 100;
            if (ok) Debug.Log("[SlimeSandCheck] the slider works on Blue and is saved: " + before);
            else Debug.LogError("[SlimeSandCheck] slider or saving is wrong: " + before + " / " + Tell());
            Press("ResetSpecies");
            Debug.Log("[SlimeSandCheck] Reset: " + Tell());
            slime.Select(0);
            slime.SetRoomLight(0.3f);
            Debug.Log("[SlimeSandCheck] finished");
        }

        Transform Find(string name)
        {
            foreach (Transform t in FindFirstObjectByType<UI_SlimeMenu>(FindObjectsInactive.Include).GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }

        void Press(string name)
        {
            Find(name).GetComponentInChildren<UnityEngine.UI.Button>(true).onClick.Invoke();
        }

        string Tell()
        {
            var text = new System.Text.StringBuilder();
            for (int i = 0; i < 4; i++)
            {
                var s = slime.SpeciesAt(i);
                text.Append(SlimeSim.Names[i] + " speed " + s.Speed.ToString("F2") + " likes " + s.Likes.ToString("F2") + " sand");
                foreach (float f in s.Sand) text.Append(" " + f.ToString("F2"));
                text.Append("; ");
            }
            return text.ToString();
        }

        void Brush(float x, float z, float units)
        {
            Vector2 size = slime.VRCamera.SandpitSizeMetres();
            float above;
            Vector2 uv = slime.VRCamera.WorldToSandpit(slime.VRCamera.Placement.TransformPoint(new Vector3(x * size.x, 0, z * size.y)), out above);
            slime.VRCamera.Sandbox.DepthSource.ApplyBrush(uv, 0.06f, units / 4f);
        }

        IEnumerator Try(string name, SlimeSim.Sand what, float taste)
        {
            for (int i = 0; i < SlimeSim.SandTastes; i++) slime.SetSelectedSand((SlimeSim.Sand)i, 0f);
            slime.SetSelectedSand(what, taste);
            slime.Restart(false);
            for (int i = 0; i < 500; i++) yield return null;
            Measure(name, 0);
            Shot(name);
        }

        void Measure(string name, int species)
        {
            var sim = slime.Sim;
            int w = sim.Width, h = sim.Height;
            var agents = new A[sim.AgentCount];
            sim.AgentBuffer.GetData(agents, 0, 0, agents.Length);
            var tex = new Texture2D(w, h, TextureFormat.RFloat, false, true);
            RenderTexture.active = sim.TerrainTexture;
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            RenderTexture.active = null;
            var terrain = tex.GetRawTextureData<float>();
            double height = 0, slope = 0, allHeight = 0, allSlope = 0;
            Vector2 size = slime.VRCamera.SandpitSizeMetres();
            float cell = size.x / w;
            int n = 0, cells = 0;
            var on = new double[4]; var even = new double[4];
            for (int y = 8; y < h - 8; y += 2)
                for (int x = 8; x < w - 8; x += 2)
                {
                    cells++;
                    allHeight += terrain[y * w + x];
                    allSlope += Slope(terrain, x, y, w, cell);
                    Count(even, x / (float)w, y / (float)h, size);
                }
            foreach (A a in agents)
            {
                if (a.Species != species) continue;
                int x = Mathf.Clamp((int)a.X, 8, w - 9), y = Mathf.Clamp((int)a.Y, 8, h - 9);
                n++;
                height += terrain[y * w + x];
                slope += Slope(terrain, x, y, w, cell);
                Count(on, a.X / w, a.Y / h, size);
            }
            Destroy(tex);
            if (n == 0) { Debug.LogError("[SlimeSandCheck] " + name + ": no agents"); return; }
            System.Func<int, string> f = i => (on[i] / n / (even[i] / cells)).ToString("F1");
            Debug.Log(string.Format("[SlimeSandCheck] {0}: ridge L-R {1}, ridge F-B {2}, trough L-R {3}, trough F-B {4} (1 = even); height {5:F0} mm above the average; slope {6:F2} (average {7:F2})",
                                    name, f(0), f(1), f(2), f(3), (height / n - allHeight / cells) * 1000, slope / n, allSlope / cells));
        }

        static float Slope(Unity.Collections.NativeArray<float> t, int x, int y, int w, float cell)
        {
            float gx = t[y * w + x + 8] - t[y * w + x - 8], gy = t[(y + 8) * w + x] - t[(y - 8) * w + x];
            return Mathf.Sqrt(gx * gx + gy * gy) / (16 * cell);
        }

        // Within 3 cm of each line, away from where they cross.
        Matrix4x4 uvToTray; bool haveMap;
        void Count(double[] to, float u, float v, Vector2 size)
        {
            if (!haveMap)
            {
                // From three of the tray's points, so this doesn't rely on how the sim thinks the grid lies.
                Vector2 o = Uv(0, 0, size), px = Uv(0.1f, 0, size) - o, pz = Uv(0, 0.1f, size) - o;
                var m = Matrix4x4.identity;
                m.m00 = px.x / 0.1f; m.m01 = pz.x / 0.1f; m.m03 = o.x;
                m.m10 = px.y / 0.1f; m.m11 = pz.y / 0.1f; m.m13 = o.y;
                uvToTray = m.inverse;
                haveMap = true;
            }
            Vector3 t = uvToTray.MultiplyPoint3x4(new Vector3(u, v, 0));
            float bx = 0.03f / size.x, bz = 0.03f / size.y;
            bool nearX = Mathf.Abs(t.x - RidgeX) < 2 * bx || Mathf.Abs(t.x - TroughX) < 2 * bx;
            bool nearZ = Mathf.Abs(t.y - RidgeZ) < 2 * bz || Mathf.Abs(t.y - TroughZ) < 2 * bz;
            if (!nearX && Mathf.Abs(t.y - RidgeZ) < bz) to[0]++;
            if (!nearZ && Mathf.Abs(t.x - RidgeX) < bx) to[1]++;
            if (!nearX && Mathf.Abs(t.y - TroughZ) < bz) to[2]++;
            if (!nearZ && Mathf.Abs(t.x - TroughX) < bx) to[3]++;
        }

        Vector2 Uv(float x, float z, Vector2 size)
        {
            float above;
            return slime.VRCamera.WorldToSandpit(slime.VRCamera.Placement.TransformPoint(new Vector3(x * size.x, 0, z * size.y)), out above);
        }

        void Shot(string name)
        {
            var go = GameObject.Find("AutoCheck Camera");
            if (go == null) return;
            var cam = go.GetComponent<Camera>();
            Transform p = slime.VRCamera.Placement;
            cam.orthographic = false;
            cam.fieldOfView = 50;
            cam.stereoTargetEye = StereoTargetEyeMask.None;
            cam.transform.position = p.TransformPoint(new Vector3(0, 1.15f * slime.VRCamera.SandpitSizeMetres().x, -0.25f));
            cam.transform.LookAt(p.position, p.forward);
            var rt = RenderTexture.GetTemporary(800, 700, 24);
            var old = cam.targetTexture;
            cam.targetTexture = rt;
            cam.Render();
            cam.targetTexture = old;
            RenderTexture.active = rt;
            var tex = new Texture2D(800, 700, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 800, 700), 0, 0);
            RenderTexture.active = null;
            RenderTexture.ReleaseTemporary(rt);
            File.WriteAllBytes(Path.Combine(outDir, name + ".png"), tex.EncodeToPNG());
            Destroy(tex);
        }
    }
}
