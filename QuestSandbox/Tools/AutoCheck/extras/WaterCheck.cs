// WaterCheck.cs - a driver for AutoCheck runs of the water simulation's boats and fish. NOT part of the project:
// copy it into the checked copy's Assets (e.g. Assets/_WaterCheck/WaterCheck.cs) and set SANDBOX_WATERCHECK=1, then
//   autocheck.ps1 -Mode capture -NoEdits -WarmupFrames 1300
// It turns the water simulation on, digs a basin at uv (0.4, 0.5), pours droplets into it, logs what WaterCritters
// sees (wet and pool cells, boats, fish), makes fish jump, and saves its own screenshots (boats on the pool, fish
// mid-jump, splashes) to SANDBOX_WATERCHECK_OUT (default: the current folder).
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
using System.IO;
using UnityEngine;

namespace ARSandbox.WaterSimulation
{
    public class WaterCheck : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (System.Environment.GetEnvironmentVariable("SANDBOX_WATERCHECK") != "1") return;
            new GameObject("WaterCheck").AddComponent<WaterCheck>();
        }

        static readonly Vector2 PoolUv = new Vector2(0.4f, 0.5f);
        const float PoolRadiusUv = 0.13f;
        const int PourStart = 120, PourEnd = 560, DropletsPerFrame = 1;
        int frame;
        WaterSimulation water;
        WaterCritters critters;
        SandboxVRCamera vr;
        string outDir;

        void Start()
        {
            outDir = System.Environment.GetEnvironmentVariable("SANDBOX_WATERCHECK_OUT");
            if (string.IsNullOrEmpty(outDir)) outDir = Directory.GetCurrentDirectory();
            Directory.CreateDirectory(outDir);
        }

        void Update()
        {
            frame++;
            if (frame == 10)
            {
                var selector = FindFirstObjectByType<ModeSelector>(FindObjectsInactive.Include);
                if (selector == null) { Debug.LogError("[WaterCheck] no ModeSelector"); return; }
                selector.EnableWaterSimulation();
                water = selector.WaterSimulation;
                vr = FindFirstObjectByType<SandboxVRCamera>(FindObjectsInactive.Include);
                Debug.Log("[WaterCheck] water on: " + (water != null && water.isActiveAndEnabled));
            }
            if (water == null) return;
            if (critters == null) critters = water.GetComponent<WaterCritters>();
            if (frame == 20)
            {
                var ds = FindFirstObjectByType<DepthSource>();
                if (ds != null)
                {
                    for (int i = 0; i < 3; i++) ds.ApplyBrush(PoolUv, PoolRadiusUv, -0.35f);
                    Debug.Log("[WaterCheck] dug a basin at uv " + PoolUv);
                }
            }
            if (frame >= PourStart && frame < PourEnd) Pour();
            if (frame % 72 == 0) Log();

            if (frame == 640) Shots("w0640");
            if (frame == 700 || frame == 820 || frame == 940)
            {
                bool jumped = critters != null && critters.JumpFishNow();
                Debug.Log("[WaterCheck] jump fish now: " + jumped);
            }
            if (frame == 712) Shots("w0712_jump");       // about a fifth of the way through the jump
            if (frame == 726) Shots("w0726_jump");       // near the top
            if (frame == 754) Shots("w0754_splash");     // just after landing
            if (frame == 1000) Shots("w1000");
        }

        void Pour()
        {
            var d = water.Sandbox.GetSandboxDescriptor();
            if (d == null) return;
            for (int i = 0; i < DropletsPerFrame; i++)
            {
                Vector2 uv = PoolUv + Random.insideUnitCircle * PoolRadiusUv * 0.6f;
                float x = Mathf.Lerp(d.MeshStart.x, d.MeshEnd.x, uv.x);
                float y = Mathf.Lerp(d.MeshStart.y, d.MeshEnd.y, uv.y);
                float sandZ = water.Sandbox.GetDepthFromWorldPos(new Vector3(x, y, 0));
                if (sandZ <= 0) continue;
                water.SpawnDroplet(new Vector3(x, y, sandZ - 40f));
            }
        }

        void Log()
        {
            int droplets = water.Droplets != null ? water.Droplets.Count : -1;
            string c = critters == null ? "no WaterCritters" : string.Format("wet cells {0}, pool cells {1}, boats {2}, fish in air {3}",
                critters.WetCellCount, critters.PoolCellCount, critters.BoatCount, critters.FishInAir);
            Debug.Log(string.Format("[WaterCheck] frame {0} t={1:F1}s: droplets {2}; {3}", frame, Time.time, droplets, c));
        }

        void Shots(string prefix)
        {
            var camGo = GameObject.Find("AutoCheck Camera");
            var cam = camGo != null ? camGo.GetComponent<Camera>() : null;
            if (cam == null || vr == null || vr.Placement == null) { Debug.LogWarning("[WaterCheck] no capture camera"); return; }
            Transform p = vr.Placement;
            Vector2 size = vr.SandpitSizeMetres();
            Vector3 c = p.TransformPoint(new Vector3((PoolUv.x - 0.5f) * size.x, 0.03f, (PoolUv.y - 0.5f) * size.y));
            Vector3 up = p.up, fwd = p.forward, right = p.right;
            bool wasOrtho = cam.orthographic;
            float fov = cam.fieldOfView;
            cam.orthographic = false;
            cam.fieldOfView = 45f;
            Shot(cam, prefix + "_front", c + (-fwd * Mathf.Cos(30 * Mathf.Deg2Rad) + up * Mathf.Sin(30 * Mathf.Deg2Rad)) * 0.45f, c, up);
            Shot(cam, prefix + "_low", c + (right * 0.5f - fwd * 0.85f).normalized * 0.3f + up * 0.06f, c, up);
            Shot(cam, prefix + "_above", c + up * 0.45f - fwd * 0.1f, c, fwd);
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
            Debug.Log("[WaterCheck] saved " + name + ".png");
        }
    }
}
