// GeologyCheck.cs - a driver for AutoCheck runs of geology mode. NOT part of the project: copy it into the
// checked copy's Assets (e.g. Assets/_GeologyCheck/GeologyCheck.cs) and set SANDBOX_GEOLOGYCHECK=1, then run
//   autocheck.ps1 -Mode capture -NoEdits -WarmupFrames 600
// It turns geology mode on, then drags a digging brush across the sand for 3 s (one edit per frame, like a hand)
// and logs, per second, how many frames changed the sand, how many re-rendered the height texture and how many
// redrew the geology layers. When geology keeps pace, all three match. Screenshots go to SANDBOX_GEOLOGYCHECK_OUT.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
using System.IO;
using UnityEngine;

namespace ARSandbox.GeologySimulation
{
    [DefaultExecutionOrder(10000)]
    public class GeologyCheck : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (System.Environment.GetEnvironmentVariable("SANDBOX_GEOLOGYCHECK") != "1") return;
            new GameObject("GeologyCheck").AddComponent<GeologyCheck>();
        }

        const int DigStart = 120, DigFrames = 216;
        int frame;
        string outDir;
        GeologySimulation geology;
        DepthSource depth;
        SandboxVRCamera vr;
        int sandUpdates, heightRenders;
        int sandFrames, heightFrames, redrawFrames, laggingFrames;
        int lastSand, lastHeight, lastRedraw;
        int totalSandFrames, totalRedrawFrames, totalLagging;

        void Start()
        {
            outDir = System.Environment.GetEnvironmentVariable("SANDBOX_GEOLOGYCHECK_OUT");
            if (string.IsNullOrEmpty(outDir)) outDir = Directory.GetCurrentDirectory();
            Directory.CreateDirectory(outDir);
            Sandbox.OnNewProcessedData += () => sandUpdates++;
            SandboxDataCamera.OnHeightTextureRendered += () => heightRenders++;
        }

        void Update()
        {
            frame++;
            if (frame == 10)
            {
                var modes = FindFirstObjectByType<ModeSelector>(FindObjectsInactive.Include);
                depth = FindFirstObjectByType<DepthSource>(FindObjectsInactive.Include);
                vr = FindFirstObjectByType<SandboxVRCamera>(FindObjectsInactive.Include);
                if (modes == null || depth == null) { Debug.LogError("[GeologyCheck] no ModeSelector or DepthSource"); return; }
                modes.EnableGeologySimulation();
                geology = modes.GeologySimulation;
                Debug.Log("[GeologyCheck] geology on: " + (geology != null && geology.isActiveAndEnabled));
            }
            if (geology == null) return;
            if (frame == DigStart - 1) Shots("g0_before");
            if (frame >= DigStart && frame < DigStart + DigFrames)
            {
                // A trench dragged across the middle, then a mound raised beside it: one brush stroke a frame.
                float t = (frame - DigStart) / (float)DigFrames;
                Vector2 uv = new Vector2(Mathf.Lerp(0.15f, 0.85f, t), 0.5f + 0.12f * Mathf.Sin(t * 6.283f));
                depth.ApplyBrush(uv, 0.05f, -0.004f);
                depth.ApplyBrush(new Vector2(uv.x, 0.25f), 0.04f, 0.004f);
            }
            if (frame == DigStart + DigFrames / 2) Shots("g1_digging");
            if (frame == DigStart + DigFrames + 60) Shots("g2_after");
            if (frame == DigStart + DigFrames + 72)
                Debug.Log(string.Format("[GeologyCheck] TOTAL while digging: sand changed on {0} frames, geology redrew on {1}, "
                    + "{2} frames where the sand changed but geology did not redraw by the end of the frame",
                    totalSandFrames, totalRedrawFrames, totalLagging));
        }

        // Runs after VRPerformance renders the off-screen cameras, so it sees this frame's redraws.
        void LateUpdate()
        {
            if (geology == null) return;
            bool sand = sandUpdates != lastSand, height = heightRenders != lastHeight, redraw = geology.RedrawCount != lastRedraw;
            lastSand = sandUpdates; lastHeight = heightRenders; lastRedraw = geology.RedrawCount;
            bool digging = frame >= DigStart && frame < DigStart + DigFrames + 4;
            if (!digging) return;
            if (sand) { sandFrames++; totalSandFrames++; }
            if (height) heightFrames++;
            if (redraw) { redrawFrames++; totalRedrawFrames++; }
            if (sand && !redraw) { laggingFrames++; totalLagging++; }
            if ((frame - DigStart + 1) % 72 == 0)
            {
                Debug.Log(string.Format("[GeologyCheck] frames {0}-{1}: sand changed {2}, height texture rendered {3}, geology redrew {4}, lagging {5}",
                    frame - 71, frame, sandFrames, heightFrames, redrawFrames, laggingFrames));
                sandFrames = heightFrames = redrawFrames = laggingFrames = 0;
            }
        }

        void Shots(string prefix)
        {
            var camGo = GameObject.Find("AutoCheck Camera");
            var cam = camGo != null ? camGo.GetComponent<Camera>() : null;
            if (cam == null || vr == null || vr.Placement == null) { Debug.LogWarning("[GeologyCheck] no capture camera"); return; }
            Transform p = vr.Placement;
            Vector3 c = p.TransformPoint(new Vector3(0, 0.05f, 0));
            Vector3 up = p.up, fwd = p.forward;
            bool wasOrtho = cam.orthographic;
            float fov = cam.fieldOfView;
            cam.orthographic = false;
            cam.fieldOfView = 50f;
            Shot(cam, prefix + "_front", c + (-fwd * Mathf.Cos(40 * Mathf.Deg2Rad) + up * Mathf.Sin(40 * Mathf.Deg2Rad)) * 1.1f, c, up);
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
            Debug.Log("[GeologyCheck] saved " + name + ".png");
        }
    }
}
