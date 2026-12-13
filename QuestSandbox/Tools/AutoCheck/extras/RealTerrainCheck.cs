// RealTerrainCheck.cs - a driver for AutoCheck runs of Real Places (real-world terrain). NOT part of the project:
// copy it into the checked copy's Assets (e.g. Assets/_RealTerrainCheck/RealTerrainCheck.cs) and set
// SANDBOX_REALTERRAINCHECK=1, then run
//   autocheck.ps1 -Mode capture -NoEdits -WarmupFrames 80000   (frames run unthrottled: ~2500 a second on the PC)
// Needs the internet. It loads the first sample place (Uluru) with satellite imagery, then the street map, then
// searches for "Mount Kosciuszko" (Nominatim), digs a hole in it, and goes back to sand, logging each step and
// saving screenshots (front, above, standing, and the panel's page) to SANDBOX_REALTERRAINCHECK_OUT.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
using System.IO;
using UnityEngine;

namespace ARSandbox.RealTerrain
{
    public class RealTerrainCheck : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (System.Environment.GetEnvironmentVariable("SANDBOX_REALTERRAINCHECK") != "1") return;
            new GameObject("RealTerrainCheck").AddComponent<RealTerrainCheck>();
        }

        int frame, step, waitFrames;
        float stepStart;
        RealTerrain terrain;
        string outDir;

        void Start()
        {
            outDir = System.Environment.GetEnvironmentVariable("SANDBOX_REALTERRAINCHECK_OUT");
            if (string.IsNullOrEmpty(outDir)) outDir = Directory.GetCurrentDirectory();
            Directory.CreateDirectory(outDir);
        }

        bool Ready()
        {
            // Loaded and settled for a few frames (the sandbox reprocesses the new heights).
            if (terrain.Busy || Time.realtimeSinceStartup - stepStart < 1.5f) { waitFrames = 0; return false; }
            if (Time.realtimeSinceStartup - stepStart > 90f) { Debug.LogError("[RealTerrainCheck] step " + step + " timed out: " + terrain.Status); return true; }
            return ++waitFrames > 40;
        }

        void Begin(string what)
        {
            step++;
            waitFrames = 0;
            stepStart = Time.realtimeSinceStartup;
            Debug.Log("[RealTerrainCheck] frame " + frame + " step " + step + ": " + what);
        }

        void Update()
        {
            frame++;
            if (frame == 10)
            {
                terrain = RealTerrain.Instance != null ? RealTerrain.Instance : FindFirstObjectByType<RealTerrain>(FindObjectsInactive.Include);
                if (terrain == null) { Debug.LogError("[RealTerrainCheck] no RealTerrain"); enabled = false; return; }
                terrain.Open();
                Debug.Log("[RealTerrainCheck] page open; main-menu button " + FindInactive("RealPlacesBtn") + "; page " + FindInactive("RealPlacesMenu"));
            }
            if (terrain == null || frame < 30) return;

            switch (step)
            {
                case 0:
                    terrain.SetSatellite(true);
                    terrain.SetShowHeightMap(false);
                    Begin("load sample 0");
                    terrain.LoadSample(0);
                    break;
                case 1:
                    if (!Ready()) return;
                    Log();
                    Shots("1_sample_sat", true);
                    Begin("street map");
                    terrain.SetSatellite(false);
                    break;
                case 2:
                    if (!Ready()) return;
                    Log();
                    Shots("2_sample_osm", false);
                    terrain.SetSatellite(true);
                    Begin("search");
                    terrain.Search("Mount Kosciuszko");
                    break;
                case 3:
                    if (!Ready()) return;
                    Log();
                    Shots("3_search", true);
                    Begin("dig");
                    terrain.DepthSource.Carve(new Vector2(0.5f, 0.5f), 0.06f, 0f, 0.05f, 1f);
                    break;
                case 4:
                    if (++waitFrames < 300) return;
                    Log();
                    Shots("4_dug", false);
                    Begin("height map on");
                    terrain.SetShowHeightMap(true);
                    break;
                case 5:
                    if (++waitFrames < 20) return;
                    Shots("5_heightmap", false);
                    terrain.SetShowHeightMap(false);
                    Begin("back to sand");
                    terrain.BackToSand();
                    break;
                case 6:
                    if (++waitFrames < 120) return;
                    Log();
                    Shots("6_sand", false);
                    Begin("keyboard");
                    foreach (var t in Resources.FindObjectsOfTypeAll<Transform>())
                        if (t.name == "SearchPlace" && t.gameObject.scene.IsValid())
                        {
                            var b = t.GetComponentInChildren<UnityEngine.UI.Button>(true);
                            if (b != null) b.onClick.Invoke();
                            Debug.Log("[RealTerrainCheck] pressed Search: " + (b != null));
                            break;
                        }
                    break;
                case 7:
                    if (++waitFrames < 20) return;
                    Shots("7_keyboard", true);
                    var menus = FindFirstObjectByType<UI_MenuManager>();
                    if (menus != null && menus.UI_OnScreenKeyboard != null) menus.UI_OnScreenKeyboard.UI_Cancel();
                    Begin("flat place at 100x");
                    terrain.Load("Lake Eyre flats", -28.37, 137.37);
                    break;
                case 8:
                    if (!Ready()) return;
                    terrain.SetExaggeration(100f);
                    Begin("apply 100x");
                    break;
                case 9:
                    if (!Ready()) return;
                    Log();
                    Shots("8_flat_100x", true);
                    foreach (var t in Resources.FindObjectsOfTypeAll<Transform>())
                        if (t.name == "MapCredits" && t.gameObject.scene.IsValid())
                        {
                            var b = t.GetComponentInChildren<UnityEngine.UI.Button>(true);
                            if (b != null) b.onClick.Invoke();
                            break;
                        }
                    Begin("credits");
                    break;
                case 10:
                    if (++waitFrames < 20) return;
                    Shots("9_credits", true);
                    Debug.Log("[RealTerrainCheck] done at frame " + frame);
                    step++;
                    break;
            }
        }

        void Log()
        {
            var s = terrain.VRCamera.Sandbox;
            var lm = FindFirstObjectByType<TopographyLabelManager>();
            string labels = "";
            if (lm != null && lm.Labels != null)
            {
                for (int i = 0; i < lm.Labels.Count && i < 8; i++) labels += lm.Labels[i].Text + "; ";
                labels = lm.Labels.Count + " labels: " + labels;
                // Each label against the real ground under it, and under the same spot mirrored top to bottom and
                // left to right (a flipped contour picture would put labels at the wrong places).
                if (terrain != null && terrain.Loaded)
                {
                    string cmp = "";
                    for (int i = 0; i < lm.Labels.Count && i < 12; i++)
                    {
                        Vector2 n = lm.Labels[i].ContourLabelProps.NormalisedPosition;
                        cmp += string.Format("{0} @({1:F2},{2:F2}) ground {3:F0} / flipY {4:F0} / flipX {5:F0}; ", lm.Labels[i].Text, n.x, n.y,
                            terrain.ElevationAt(n), terrain.ElevationAt(new Vector2(n.x, 1 - n.y)), terrain.ElevationAt(new Vector2(1 - n.x, n.y)));
                    }
                    Debug.Log("[RealTerrainCheck] label vs ground: " + cmp);
                }
            }
            var vrl = FindFirstObjectByType<VRContourLabels>();
            Debug.Log("[RealTerrainCheck] contour labels enabled " + (lm != null && lm.ContourLabelsEnabled) + ", readbacks " + TopographyLabelManager.DebugRequests
                      + "/" + TopographyLabelManager.DebugProcessed + ", potential " + TopographyLabelManager.DebugPotential
                      + ", max level " + (lm != null ? lm.MaxElevationLevel : -1));
            Debug.Log("[RealTerrainCheck] contour spacing " + s.MajorContourSpacing + ", " + labels + " VR labels " + (vrl != null ? vrl.transform.childCount + " (" + vrl.GetComponentsInChildren<TextMesh>().Length / 2 + " shown)" : "none"));
            Debug.Log(string.Format("[RealTerrainCheck] frame {0}: loaded {1}, \"{2}\", used x{3:F2}, blur {4}/{5}",
                frame, terrain.Loaded, terrain.Status.Replace("\n", " | "), terrain.UsedExaggeration, s.BlurSigma, s.DownsampledBlurSigma));
        }

        static bool FindInactive(string name)
        {
            foreach (var t in Resources.FindObjectsOfTypeAll<Transform>())
                if (t.name == name && t.gameObject.scene.IsValid()) return true;
            return false;
        }

        void Shots(string prefix, bool panel)
        {
            var camGo = GameObject.Find("AutoCheck Camera");
            var cam = camGo != null ? camGo.GetComponent<Camera>() : null;
            var vr = terrain.VRCamera;
            if (cam == null || vr == null || vr.Placement == null) { Debug.LogWarning("[RealTerrainCheck] no capture camera"); return; }
            Transform p = vr.Placement;
            Vector3 c = p.TransformPoint(new Vector3(0, 0.05f, 0));
            Vector3 up = p.up, fwd = p.forward, right = p.right;
            bool wasOrtho = cam.orthographic;
            float fov = cam.fieldOfView;
            cam.orthographic = false;
            cam.fieldOfView = 50f;
            Shot(cam, prefix + "_front", c + (-fwd * Mathf.Cos(35 * Mathf.Deg2Rad) + up * Mathf.Sin(35 * Mathf.Deg2Rad)) * 1.3f, c, up);
            Shot(cam, prefix + "_above", c + up * 1.25f - fwd * 0.05f, c, fwd);
            Shot(cam, prefix + "_low", c + (-fwd * 0.9f + right * 0.3f + up * 0.25f) * 0.8f, c, up);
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
                    float dist = height * 0.5f / Mathf.Tan(25f * Mathf.Deg2Rad) * 1.15f;
                    Shot(cam, prefix + "_panel", mid - t.forward * dist, mid, t.up);
                }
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
            Debug.Log("[RealTerrainCheck] saved " + name + ".png");
        }
    }
}
