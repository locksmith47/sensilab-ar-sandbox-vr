// SphCrittersCheck.cs - a driver for AutoCheck runs of the boats and fish on SPH Water. NOT part of the project:
// copy it into the checked copy's Assets (e.g. Assets/_SphCrittersCheck/SphCrittersCheck.cs) and set
// SANDBOX_SPHCRITTERSCHECK=1, then run
//   autocheck.ps1 -Mode capture -NoEdits -WarmupFrames 1300
// It turns SPH water on, digs a basin at uv (0.4, 0.5), floods it twice, logs what SphWaterCritters sees (wet,
// launch and pool nodes, boats, fish), makes fish jump, and saves its own screenshots (boats on the pool, fish
// mid-jump, splashes) to SANDBOX_SPHCRITTERSCHECK_OUT (default: the current folder).
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
using System.IO;
using UnityEngine;

namespace ARSandbox.SphWater
{
    public class SphCrittersCheck : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (System.Environment.GetEnvironmentVariable("SANDBOX_SPHCRITTERSCHECK") != "1") return;
            new GameObject("SphCrittersCheck").AddComponent<SphCrittersCheck>();
        }

        static readonly Vector2 PoolUv = new Vector2(0.4f, 0.5f);
        const float PoolRadiusUv = 0.13f;
        int frame;
        SphWaterMode water;
        SphWaterCritters critters;
        SandboxVRCamera vr;
        string outDir;

        void Start()
        {
            outDir = System.Environment.GetEnvironmentVariable("SANDBOX_SPHCRITTERSCHECK_OUT");
            if (string.IsNullOrEmpty(outDir)) outDir = Directory.GetCurrentDirectory();
            Directory.CreateDirectory(outDir);
        }

        void Update()
        {
            frame++;
            if (frame == 10)
            {
                water = SphWaterMode.Instance != null ? SphWaterMode.Instance : FindFirstObjectByType<SphWaterMode>(FindObjectsInactive.Include);
                if (water == null) { Debug.LogError("[SphCrittersCheck] no SphWaterMode"); return; }
                water.Open();
                vr = water.VRCamera;
                Debug.Log("[SphCrittersCheck] SPH water on: " + water.isActiveAndEnabled);
            }
            if (water == null) return;
            if (critters == null) critters = SphWaterCritters.Instance;
            if (frame == 20)
            {
                var ds = FindFirstObjectByType<DepthSource>();
                if (ds != null)
                {
                    for (int i = 0; i < 3; i++) ds.ApplyBrush(PoolUv, PoolRadiusUv, -0.35f);
                    Debug.Log("[SphCrittersCheck] dug a basin at uv " + PoolUv);
                }
            }
            if (frame == 90 || frame == 260) { water.Flood(PoolUv); Debug.Log("[SphCrittersCheck] flood at frame " + frame); }
            if (frame % 72 == 0) Log();

            if (frame == 640) Shots("w0640");
            if (frame == 700 || frame == 820 || frame == 940)
            {
                bool jumped = critters != null && critters.JumpFishNow();
                Debug.Log("[SphCrittersCheck] jump fish now: " + jumped);
            }
            if (frame == 712) Shots("w0712_jump");       // about a fifth of the way through the jump
            if (frame == 726) Shots("w0726_jump");       // near the top
            if (frame == 754) Shots("w0754_splash");     // just after landing
            if (frame == 1000) Shots("w1000");
            if (frame == 1010) BoatShots();
        }

        void Log()
        {
            var f = water.Fluid;
            string fl = f == null ? "no fluid" : string.Format("particles {0}", f.Count);
            string c = critters == null ? "no SphWaterCritters" : string.Format("wet nodes {0}, launch nodes {1}, pool nodes {2}, boats {3}, fish in air {4}",
                critters.WetNodeCount, critters.LaunchNodeCount, critters.PoolNodeCount, critters.BoatCount, critters.FishInAir);
            Debug.Log(string.Format("[SphCrittersCheck] frame {0} t={1:F1}s: {2}; {3}", frame, Time.time, fl, c));
            if (critters == null || vr == null || vr.Placement == null) return;
            Vector2 size = vr.SandpitSizeMetres();
            for (int i = 0; i < critters.BoatCount; i++)
            {
                Vector3 local;
                float d;
                if (critters.TryGetBoat(i, out local, out d))
                    Debug.Log(string.Format("[SphCrittersCheck]   boat {0} at uv ({1:F2},{2:F2}), surface {3:F1} mm, depth under {4:F1} mm",
                        i, local.x / size.x + 0.5f, local.z / size.y + 0.5f, local.y * 1000f, d * 1000f));
            }
        }

        // Close-ups of each boat, from the front and from low down at the side.
        void BoatShots()
        {
            var camGo = GameObject.Find("AutoCheck Camera");
            var cam = camGo != null ? camGo.GetComponent<Camera>() : null;
            if (cam == null || critters == null || vr == null || vr.Placement == null) return;
            Transform p = vr.Placement;
            float fov = cam.fieldOfView;
            bool wasOrtho = cam.orthographic;
            cam.orthographic = false;
            cam.fieldOfView = 40f;
            for (int i = 0; i < critters.BoatCount; i++)
            {
                Vector3 local;
                float d;
                if (!critters.TryGetBoat(i, out local, out d)) continue;
                Vector3 c = p.TransformPoint(local + Vector3.up * 0.01f);
                Shot(cam, "boat" + i + "_front", c + (-p.forward * 0.8f + p.up * 0.6f).normalized * 0.18f, c, p.up);
                Shot(cam, "boat" + i + "_low", c + (p.right * 0.9f - p.forward * 0.4f).normalized * 0.12f + p.up * 0.03f, c, p.up);
            }
            cam.orthographic = wasOrtho;
            cam.fieldOfView = fov;
        }

        void Shots(string prefix)
        {
            var camGo = GameObject.Find("AutoCheck Camera");
            var cam = camGo != null ? camGo.GetComponent<Camera>() : null;
            if (cam == null || vr == null || vr.Placement == null) { Debug.LogWarning("[SphCrittersCheck] no capture camera"); return; }
            Transform p = vr.Placement;
            Vector2 size = vr.SandpitSizeMetres();
            Vector3 c = p.TransformPoint(new Vector3((PoolUv.x - 0.5f) * size.x, 0.03f, (PoolUv.y - 0.5f) * size.y));
            Vector3 up = p.up, fwd = p.forward, right = p.right;
            bool wasOrtho = cam.orthographic;
            float fov = cam.fieldOfView;
            cam.orthographic = false;
            cam.fieldOfView = 45f;
            Shot(cam, prefix + "_front", c + (-fwd * Mathf.Cos(30 * Mathf.Deg2Rad) + up * Mathf.Sin(30 * Mathf.Deg2Rad)) * 0.45f, c, up);
            Shot(cam, prefix + "_low", c + (right * 0.5f - fwd * 0.85f).normalized * 0.3f + up * 0.12f, c, up);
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
            Debug.Log("[SphCrittersCheck] saved " + name + ".png");
        }
    }
}
