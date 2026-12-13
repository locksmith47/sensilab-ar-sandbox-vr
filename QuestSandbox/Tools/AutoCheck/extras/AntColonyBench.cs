// AntColonyBench.cs - a driver for AutoCheck runs that measures Ant Colony mode. NOT part of the project: copy it
// into the checked copy's Assets (e.g. Assets/_XCheck/AntColonyBench.cs), set SANDBOX_ANTBENCH=1, and run
//   autocheck.ps1 -Mode capture -NoEdits -WarmupFrames 1500
// With a full colony out it logs the main thread's time in each part of the mode ("AntColony.*" profiler markers),
// and the CPU + GPU time of drawing one eye (2000 x 2000, 4x MSAA, from where someone stands) with the mode off,
// on, and on without the ants or without the water. Times come from one machine: compare them with each other.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

namespace ARSandbox.AntColony
{
    public class AntColonyBench : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (System.Environment.GetEnvironmentVariable("SANDBOX_ANTBENCH") == "1") new GameObject("AntColonyBench").AddComponent<AntColonyBench>();
        }

        static readonly string[] Parts = { "Heights", "Hands", "Ripples", "Tick", "Build", "Ground", "Draw" };
        AntColonyMode mode;
        Camera cam;
        RenderTexture eye;

        static void Log(string s) { Debug.Log("[AntColonyBench] " + s); }

        IEnumerator Start()
        {
            Log(SystemInfo.graphicsDeviceName + ", " + SystemInfo.processorType);
            for (int i = 0; i < 30; i++) yield return null;
            mode = AntColonyMode.Instance;
            cam = GameObject.Find("AutoCheck Camera").GetComponent<Camera>();
            eye = new RenderTexture(2000, 2000, 24) { antiAliasing = 4 };
            Render("warm-up");
            Render("mode off");
            mode.SetShowScent(false);
            mode.SetWaterLevel(0.25f);
            mode.Open();
            mode.StartCoroutine(Queen());
            for (int i = 0; i < 120; i++) yield return null;
            Render("mode on, " + mode.Sim.FieldForagers + " ants");
            mode.Sim.SetPopulation(mode.Sim.MaxForagers, 20);
            for (int i = 0; i < 10; i++) { mode.Sim.CreateAnts(100); for (int k = 0; k < 40; k++) yield return null; }

            var recorders = new List<ProfilerRecorder>();
            foreach (string part in Parts)
                recorders.Add(new ProfilerRecorder("AntColony." + part, 1, ProfilerRecorderOptions.Default | ProfilerRecorderOptions.SumAllSamplesInFrame | ProfilerRecorderOptions.StartImmediately));
            var sum = new double[Parts.Length];
            var max = new double[Parts.Length];
            const int frames = 200;
            for (int f = 0; f < frames; f++)
            {
                if (f % 3 == 0) mode.StirWaterAt(new Vector3(-0.2f, 0, 0), 0.1f);
                yield return null;
                for (int i = 0; i < Parts.Length; i++)
                {
                    double ms = recorders[i].LastValue * 1e-6;
                    sum[i] += ms;
                    max[i] = System.Math.Max(max[i], ms);
                }
            }
            string line = mode.Sim.FieldForagers + " ants, main thread ms a frame, average (worst):";
            double total = 0;
            for (int i = 0; i < Parts.Length; i++) { line += " " + Parts[i] + " " + (sum[i] / frames).ToString("F2") + " (" + max[i].ToString("F2") + ")"; total += sum[i] / frames; }
            Log(line + "; total " + total.ToString("F2"));

            Render("mode on, " + mode.Sim.FieldForagers + " ants");
            object drawer = typeof(AntColonyMode).GetField("drawer", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(mode);
            float water = mode.Sim.WaterLevel;
            mode.Sim.SetWaterLevel(0);
            Render("  without the water");
            mode.Sim.SetWaterLevel(water);
            var ants = new List<Agent>(mode.Sim.Foragers);
            mode.Sim.Foragers.Clear();
            yield return null;
            Render("  without the ants");
            mode.Sim.Foragers.AddRange(ants);
            yield return null;

            // While the sand is being dug: the same parts again, with the ground, nests and water mask kept up to date.
            var ds = FindFirstObjectByType<DepthSource>();
            System.Array.Clear(sum, 0, sum.Length);
            System.Array.Clear(max, 0, max.Length);
            for (int f = 0; f < frames; f++)
            {
                ds.ApplyBrush(new Vector2(0.2f + 0.1f * Mathf.Sin(f * 0.1f), 0.2f), 0.04f, f % 2 == 0 ? -0.01f : 0.01f);
                yield return null;
                for (int i = 0; i < Parts.Length; i++)
                {
                    double ms = recorders[i].LastValue * 1e-6;
                    sum[i] += ms;
                    max[i] = System.Math.Max(max[i], ms);
                }
            }
            line = "digging, " + mode.Sim.FieldForagers + " ants, main thread ms a frame, average (worst):";
            total = 0;
            for (int i = 0; i < Parts.Length; i++) { line += " " + Parts[i] + " " + (sum[i] / frames).ToString("F2") + " (" + max[i].ToString("F2") + ")"; total += sum[i] / frames; }
            Log(line + "; total " + total.ToString("F2"));

            // The ground's rebuild a frame of it at a time, and a frame's worth of ripple steps.
            object ground = typeof(AntColonyMode).GetField("ground", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(mode);
            MethodInfo bake = ground.GetType().GetMethod("BakeStep", BindingFlags.NonPublic | BindingFlags.Instance);
            var groundTex = (RenderTexture)ground.GetType().GetField("ground", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(ground);
            FieldInfo strip = ground.GetType().GetField("strip", BindingFlags.NonPublic | BindingFlags.Instance);
            Time1("one strip of the ground (" + groundTex.width + ")", groundTex, 10, () => { strip.SetValue(ground, 3); bake.Invoke(ground, new object[] { mode.Sim, mode.VRCamera.SandpitSizeMetres() }); });
            Time1("the last strip, with mipmaps", groundTex, 10, () => { strip.SetValue(ground, 7); bake.Invoke(ground, new object[] { mode.Sim, mode.VRCamera.SandpitSizeMetres() }); });
            mode.StirWaterAt(Vector3.zero, 0.2f);
            Time1("ripples, 1/72 s (" + mode.Ripples.Width + " x " + mode.Ripples.Height + ")", (RenderTexture)mode.Ripples.Texture, 40, () => mode.Ripples.Update(1f / 72f));
            foreach (ProfilerRecorder r in recorders) r.Dispose();
            Log("finished");
        }

        // The colony waits for someone to set down a queen.
        IEnumerator Queen()
        {
            while (mode.Sim == null || !mode.WaitingForQueen) yield return null;
            mode.PlaceQueenForMe();
            mode.Sim.SetPopulation(60, 5);
        }

        void Render(string what)
        {
            Transform p = mode.VRCamera.Placement;
            Vector2 size = mode.VRCamera.SandpitSizeMetres();
            Vector3 from = p.TransformPoint(new Vector3(0, 0.6f, -size.y * 0.5f - 0.15f));
            Vector3 at = p.TransformPoint(new Vector3(0, 0.03f, 0));
            RenderTexture target = cam.targetTexture;
            bool ortho = cam.orthographic;
            float fov = cam.fieldOfView;
            cam.transform.SetPositionAndRotation(from, Quaternion.LookRotation(at - from, p.up));
            cam.orthographic = false;
            cam.fieldOfView = 95f;
            cam.targetTexture = eye;
            Time1("one eye, " + what, eye, 30, () => cam.Render());
            cam.targetTexture = target;
            cam.orthographic = ortho;
            cam.fieldOfView = fov;
        }

        static void Time1(string what, RenderTexture result, int times, System.Action action)
        {
            Wait(result);
            action();
            Wait(result);
            var w = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < times; i++) action();
            double cpu = w.Elapsed.TotalMilliseconds / times;
            Wait(result);
            Log(what + ": " + (w.Elapsed.TotalMilliseconds / times).ToString("F2") + " ms (CPU " + cpu.ToString("F2") + ")");
        }

        // Until the GPU has finished with it.
        static void Wait(RenderTexture t)
        {
            AsyncGPUReadback.Request(t, 0, 0, 1, 0, 1, 0, 1).WaitForCompletion();
        }
    }
}
