// VolcanoCheck.cs - a driver for AutoCheck runs of volcano mode. NOT part of the project: copy it into the
// checked copy's Assets (e.g. Assets/_VolcanoCheck/VolcanoCheck.cs) and set SANDBOX_VOLCANOCHECK=1, then run
//   autocheck.ps1 -Mode capture -NoEdits -WarmupFrames 1500
// It turns volcano mode on, builds a volcano at uv (0.3, 0.5) (where AutoCheck's close-up looks), logs what the
// sand search finds and the lava as it erupts, and saves its own screenshots (crater close-ups at several times,
// and the panel's Volcano page) to SANDBOX_VOLCANOCHECK_OUT (default: the current folder).
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
using System.IO;
using UnityEngine;

namespace ARSandbox.Volcano
{
    public class VolcanoCheck : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (System.Environment.GetEnvironmentVariable("SANDBOX_VOLCANOCHECK") != "1") return;
            new GameObject("VolcanoCheck").AddComponent<VolcanoCheck>();
        }

        static readonly Vector2 VolcanoUv = new Vector2(0.3f, 0.5f);
        static readonly int[] ShotFrames = { 150, 330, 520, 760, 1050, 1400 };
        int frame;
        VolcanoMode volcano;
        string outDir;
        float maxDetectMs;

        void Start()
        {
            outDir = System.Environment.GetEnvironmentVariable("SANDBOX_VOLCANOCHECK_OUT");
            if (string.IsNullOrEmpty(outDir)) outDir = Directory.GetCurrentDirectory();
            Directory.CreateDirectory(outDir);
        }

        void Update()
        {
            frame++;
            if (frame == 10)
            {
                volcano = VolcanoMode.Instance != null ? VolcanoMode.Instance : FindFirstObjectByType<VolcanoMode>(FindObjectsInactive.Include);
                if (volcano == null) { Debug.LogError("[VolcanoCheck] no VolcanoMode"); return; }
                volcano.Open();
                Debug.Log("[VolcanoCheck] volcano mode on: " + volcano.isActiveAndEnabled
                          + "; main-menu button " + (GameObject.Find("VolcanoBtn") != null || FindInactive("VolcanoBtn"))
                          + "; page " + FindInactive("VolcanoMenu"));
            }
            if (volcano == null) return;
            if (frame == 60) Debug.Log("[VolcanoCheck] before building: " + volcano.Status + " (sites " + volcano.Sites.Count + ")");
            if (frame == 62)
            {
                volcano.BuildVolcano(VolcanoUv);
                Debug.Log("[VolcanoCheck] built a volcano at uv " + VolcanoUv);
            }
            maxDetectMs = Mathf.Max(maxDetectMs, volcano.LastDetectMs);
            if (frame % 36 == 0) Log();
            foreach (int f in ShotFrames)
                if (frame == f) Shots("v" + f.ToString("0000"), f == ShotFrames[2]);
        }

        static bool FindInactive(string name)
        {
            foreach (var t in Resources.FindObjectsOfTypeAll<Transform>())
                if (t.name == name && t.gameObject.scene.IsValid()) return true;
            return false;
        }

        void Log()
        {
            string sites = "";
            foreach (var s in volcano.Sites)
                sites += string.Format(" [{0} at ({1:F2},{2:F2}) prom {3:F1} cm depth {4:F1} cm crater {5:F1} cm rays {6}]",
                    s.Stage, s.Caldera.Uv.x, s.Caldera.Uv.y, s.Caldera.Prominence * 100, s.Caldera.Depth * 100,
                    s.Caldera.CraterRadius * 200, s.Caldera.RaysPassed);
            var lava = volcano.Lava;
            string lavaText = lava == null ? "no lava sim" : string.Format("molten nodes {0}, rock nodes {1}, max {2:F1} mm, {3:F2} L molten",
                lava.MoltenNodes, lava.RockNodes, lava.MaxMoltenMetres * 1000, lava.MoltenLitres);
            Debug.Log(string.Format("[VolcanoCheck] frame {0} t={1:F1}s: \"{2}\"{3}; {4}; detect {5:F2} ms (max {6:F2})",
                frame, Time.time, volcano.Status, sites, lavaText, volcano.LastDetectMs, maxDetectMs));
        }

        void Shots(string prefix, bool panel)
        {
            var camGo = GameObject.Find("AutoCheck Camera");
            var cam = camGo != null ? camGo.GetComponent<Camera>() : null;
            var vr = volcano.VRCamera;
            if (cam == null || vr == null || vr.Placement == null) { Debug.LogWarning("[VolcanoCheck] no capture camera"); return; }
            Transform p = vr.Placement;
            Vector2 size = vr.SandpitSizeMetres();
            Vector3 c = p.TransformPoint(new Vector3((VolcanoUv.x - 0.5f) * size.x, 0.08f, (VolcanoUv.y - 0.5f) * size.y));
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
                else Debug.LogWarning("[VolcanoCheck] no panel canvas found");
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
            Debug.Log("[VolcanoCheck] saved " + name + ".png");
        }
    }
}
