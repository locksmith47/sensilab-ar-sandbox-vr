// AutoCheck.cs
// Unattended check of the QuestSandbox project, run by Tools/AutoCheck/autocheck.ps1 in a shadow copy of the
// project. This file is NOT part of the project's Assets: the wrapper copies it into the shadow copy's
// Assets/_AutoCheck/Editor folder, so it works on any branch and never touches the editor you have open.
//
//   -executeMethod ARSandbox.AutoCheck.AutoCheckRunner.Run
//   -autocheckOut <dir>          where result.json, shaders.txt and the PNGs go (required)
//   -autocheckMode compile|capture
//   -autocheckScene <path>       default Assets/Sandbox/Scenes/SandboxVR.unity
//   -autocheckWarmup <frames>    frames before the first screenshots (default 120)
//   -autocheckSettle <frames>    frames after the scripted sand edits (default 300)
//   -autocheckNoEdits            skip the scripted sand edits
//   -autocheckXR                 leave XR initialisation on (default off: there's no headset in batch mode)
//   -autocheckSize <w>x<h>       screenshot size (default 1600x900)
//
// Time is stepped at a fixed 1/72 s per frame (Time.captureDeltaTime), so results don't depend on how fast the
// PC renders. Exit codes: 0 ok, 1 runtime errors or exceptions logged, 2 shader errors, 3 harness failure.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ARSandbox.AutoCheck
{
    [InitializeOnLoad]
    public static class AutoCheckRunner
    {
        const string ConfigKey = "ARSandbox.AutoCheck.Config";
        const string LogKey = "ARSandbox.AutoCheck.Log";
        const float Step = 1f / 72f;

        [Serializable]
        class Config
        {
            public string outDir;
            public string mode = "capture";
            public string scene = "Assets/Sandbox/Scenes/SandboxVR.unity";
            public int warmup = 120;
            public int settle = 300;
            public bool edits = true;
            public bool xr;
            public bool garden;
            public bool setUpVR;
            public int width = 1600, height = 900;
        }

        [Serializable]
        class LogEntry { public string type, message, stack; public int frame; }

        [Serializable]
        class SlopeStats
        {
            public string when;
            public float maxDeg, p99Deg, moundMaxDeg, moundPeakMetres, pitDepthMetres;
        }

        [Serializable]
        class Result
        {
            public string status = "running";
            public string mode, scene, unityVersion, graphicsDevice, startedUtc, finishedUtc;
            public int framesRun, shaderErrors, shaderWarnings, runtimeErrors, runtimeWarnings;
            public List<string> screenshots = new List<string>();
            public List<SlopeStats> slopes = new List<SlopeStats>();
            public List<LogEntry> log = new List<LogEntry>();
            public List<string> notes = new List<string>();
        }

        static Config config;
        static Result result;
        static int playFrame;
        static GameObject captureGo;
        static Camera captureCam;
        static bool captured0, edited, capturedEdit, captured1;
        const int EditedDelay = 4;
        static Vector2 moundUv = new Vector2(0.3f, 0.5f), pitUv = new Vector2(0.7f, 0.5f);
        const float EditRadius = 0.05f;

        // ------ Entry point (from -executeMethod) ------
        public static void Run()
        {
            try
            {
                config = ParseArgs();
                result = new Result
                {
                    mode = config.mode,
                    scene = config.scene,
                    unityVersion = Application.unityVersion,
                    graphicsDevice = SystemInfo.graphicsDeviceType + " / " + SystemInfo.graphicsDeviceName,
                    startedUtc = DateTime.UtcNow.ToString("o"),
                };
                Directory.CreateDirectory(config.outDir);
                CheckShaders();

                if (config.mode == "compile")
                {
                    Finish(result.shaderErrors > 0 ? 2 : 0);
                    return;
                }

                if (!File.Exists(config.scene))
                {
                    result.notes.Add("Scene not found: " + config.scene);
                    Finish(3);
                    return;
                }
                // The committed VR scene lacks what Sandbox > Set Up VR adds on the PC (sand physics, trowel,
                // bucket): build it in the shadow copy, as the editor would have it.
                if (config.setUpVR) SetUpVR();
                EditorSceneManager.OpenScene(config.scene, OpenSceneMode.Single);
                if (!config.xr) DisableXRInitOnStart();

                SessionState.SetString(ConfigKey, JsonUtility.ToJson(config));
                SessionState.SetString(LogKey, JsonUtility.ToJson(result));
                Time.captureDeltaTime = Step;
                EditorApplication.isPlaying = true;   // domain reload follows; the static constructor picks it up
            }
            catch (Exception e)
            {
                Fail("Run: " + e);
            }
        }

        static AutoCheckRunner()
        {
            string json = SessionState.GetString(ConfigKey, "");
            if (string.IsNullOrEmpty(json)) return;
            config = JsonUtility.FromJson<Config>(json);
            result = JsonUtility.FromJson<Result>(SessionState.GetString(LogKey, "{}"));
            Application.logMessageReceived -= OnLog;
            Application.logMessageReceived += OnLog;
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
        }

        // ------ Play mode driver ------
        static void Tick()
        {
            if (!EditorApplication.isPlaying) return;
            try
            {
                Time.captureDeltaTime = Step;
                playFrame++;
                if (playFrame == 2) CreateCaptureCamera();

                if (!captured0 && playFrame >= config.warmup)
                {
                    captured0 = true;
                    RecordSlopes("before edits");
                    CaptureAll("1_start");
                    if (config.garden) { captured1 = true; edited = true; gardenFrame = 0; return; }
                    if (!config.edits) { captured1 = true; edited = true; Done(); return; }
                }
                else if (gardenFrame >= 0)
                {
                    if (!GardenStep(gardenFrame++)) { Done(); return; }
                }
                else if (captured0 && !edited)
                {
                    edited = true;
                    ApplyEdits();
                    editFrame = playFrame;
                }
                else if (edited && !capturedEdit && playFrame == editFrame + EditedDelay)
                {
                    // A few frames on, so the edit has reached the GPU and the rendered mesh.
                    capturedEdit = true;
                    RecordSlopes("just after edits (" + EditedDelay + " frames)");
                    if (rakeDone) result.notes.Add("Rake profile " + EditedDelay + " frames later: " + RakeProfile());
                    CaptureAll("2_edited");
                }
                else if (edited && !captured1 && playFrame >= editFrame + config.settle)
                {
                    captured1 = true;
                    RecordSlopes("settled (" + config.settle + " frames later)");
                    if (rakeDone) result.notes.Add("Rake profile settled: " + RakeProfile());
                    CaptureAll("3_settled");
                    rakeShotFrame = rakeDone && StartRakeShot() ? playFrame + EditedDelay : -1;
                    if (rakeShotFrame < 0) Done();
                }
                else if (captured1 && rakeShotFrame > 0 && playFrame >= rakeShotFrame)
                {
                    rakeShotFrame = -1;
                    CaptureRake();
                    Done();
                }
                // Hard stop, in case something never becomes ready.
                if (playFrame > config.warmup + config.settle + 2000 + (config.garden ? 2000 : 0)) { result.notes.Add("Frame limit hit"); Done(); }
            }
            catch (Exception e)
            {
                Fail("Tick: " + e);
            }
        }
        static int editFrame;
        static int gardenFrame = -1;

        static void SetUpVR()
        {
            Type type = null;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                type = asm.GetType("ARSandbox.EditorTools.VRSetup") ?? asm.GetType("ARSandbox.VRSetup");
                if (type != null) break;
            }
            var run = type != null ? type.GetMethod("RunBatch") : null;
            if (run == null) { result.notes.Add("No VRSetup.RunBatch; the scene is used as committed"); return; }
            run.Invoke(null, null);
            result.notes.Add("Ran Sandbox > Set Up VR in the shadow copy first");
        }

        // Gardening mode (found by name, so this still compiles on branches without it): its own script decides
        // what happens each frame and when to take screenshots.
        static bool GardenStep(int frame)
        {
            Type type = Type.GetType("ARSandbox.Gardening.GardenScenario, Assembly-CSharp");
            if (type == null) { result.notes.Add("No GardenScenario on this branch"); return false; }
            var step = type.GetMethod("Step");
            object[] args = { frame, null, Vector3.zero, Vector3.zero };
            bool more = (bool)step.Invoke(null, args);
            string shot = args[1] as string;
            if (!string.IsNullOrEmpty(shot) && captureCam != null)
            {
                captureCam.orthographic = false;
                captureCam.fieldOfView = shot.EndsWith("standing") ? 90f : 50f;
                var vr = SceneVRCamera();
                Shot(shot, (Vector3)args[2], (Vector3)args[3], vr != null && vr.Placement != null ? vr.Placement.up : Vector3.up);
            }
            if (!more)
            {
                var notes = type.GetField("Notes").GetValue(null) as System.Collections.IList;
                if (notes != null) foreach (object n in notes) result.notes.Add("Garden: " + n);
            }
            return more;
        }

        static void Done()
        {
            result.framesRun = playFrame;
            int code = result.runtimeErrors > 0 ? 1 : (result.shaderErrors > 0 ? 2 : 0);
            Finish(code);
        }

        // ------ Shaders ------
        static void CheckShaders()
        {
            var sb = new StringBuilder();
            int shaderCount = 0, computeCount = 0;
            string[] roots = { "Assets/Sandbox" };
            foreach (string guid in AssetDatabase.FindAssets("t:Shader", roots))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
                if (shader == null) continue;
                shaderCount++;
                foreach (var m in ShaderUtil.GetShaderMessages(shader)) AddShaderMessage(sb, path, m);
            }
            foreach (string guid in AssetDatabase.FindAssets("t:ComputeShader", roots))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var cs = AssetDatabase.LoadAssetAtPath<ComputeShader>(path);
                if (cs == null) continue;
                computeCount++;
                foreach (var m in ShaderUtil.GetComputeShaderMessages(cs)) AddShaderMessage(sb, path, m);
            }
            result.notes.Add("Shaders checked under Assets/Sandbox: " + shaderCount + " shaders, " + computeCount + " compute shaders");
            File.WriteAllText(Path.Combine(config.outDir, "shaders.txt"),
                sb.Length > 0 ? sb.ToString() : "No shader errors or warnings under Assets/Sandbox.\n");
        }

        static void AddShaderMessage(StringBuilder sb, string path, ShaderMessage m)
        {
            bool error = m.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error;
            if (error) result.shaderErrors++; else result.shaderWarnings++;
            sb.AppendFormat("{0} [{1}] {2}({3}): {4}\n", error ? "ERROR" : "warning", m.platform,
                string.IsNullOrEmpty(m.file) ? path : m.file, m.line, m.message);
            if (!string.IsNullOrEmpty(m.messageDetails)) sb.AppendLine("    " + m.messageDetails.Trim());
        }

        // ------ XR ------
        static void DisableXRInitOnStart()
        {
            // In memory only (the shadow copy is overwritten on the next sync anyway).
            foreach (var group in new[] { BuildTargetGroup.Standalone, BuildTargetGroup.Android })
            {
                var s = UnityEditor.XR.Management.XRGeneralSettingsPerBuildTarget.XRGeneralSettingsForBuildTarget(group);
                if (s != null) s.InitManagerOnStart = false;
            }
        }

        // ------ Scripted sand edits ------
        static void ApplyEdits()
        {
            var ds = UnityEngine.Object.FindFirstObjectByType<DepthSource>();
            if (ds == null) { result.notes.Add("No DepthSource in the scene: edits skipped"); return; }
            // A tall, steep mound (should slump to the angle of repose) and a deep pit.
            for (int i = 0; i < 3; i++) ds.ApplyBrush(moundUv, EditRadius, 0.35f);
            ds.ApplyBrush(moundUv, EditRadius * 0.4f, 0.4f);
            for (int i = 0; i < 3; i++) ds.ApplyBrush(pitUv, EditRadius, -0.35f);
            result.notes.Add(string.Format("Edits: mound at uv {0}, pit at uv {1}, radius {2} (uv of width)", moundUv, pitUv, EditRadius));
            RakeStrokes();
        }

        // On branches with the rake (found by name, so this still compiles without it): two strokes near the
        // front of the pit, 1 cm deep, so the screenshots show its grooves.
        static void RakeStrokes()
        {
            Type type = Type.GetType("ARSandbox.RakeTool, Assembly-CSharp");
            var vr = SceneVRCamera();
            if (type == null || vr == null || vr.Placement == null) return;
            var rake = UnityEngine.Object.FindFirstObjectByType(type, FindObjectsInactive.Include);
            var stroke = type.GetMethod("SimulateStroke");
            if (rake == null || stroke == null) { result.notes.Add("RakeTool type found but no rake in the scene"); return; }
            Vector2 size = vr.SandpitSizeMetres();
            Func<float, float, Vector3> at = (u, v) => vr.Placement.TransformPoint(new Vector3((u - 0.5f) * size.x, 0.3f, (v - 0.5f) * size.y));
            result.notes.Add("Rake profile before: " + RakeProfile());
            object a = stroke.Invoke(rake, new object[] { at(0.15f, 0.2f), at(0.85f, 0.2f), 60, 0.01f });
            object b = stroke.Invoke(rake, new object[] { at(0.15f, 0.36f), at(0.85f, 0.38f), 60, 0.01f });
            result.notes.Add("Rake strokes at v 0.2 and 0.36, 1 cm deep: " + a + " and " + b + " of 61 steps cut sand");
            result.notes.Add("Rake profile just after: " + RakeProfile());
            rakeDone = true;
        }
        static bool rakeDone;
        static int rakeShotFrame = -1;
        static Component rakeTool;
        static Vector3 rakeShotDir;

        // A stroke that stops part-way, the rake left in the sand there (its script switched off so it doesn't go
        // back to its resting place), for close-ups of it raking.
        static bool StartRakeShot()
        {
            Type type = Type.GetType("ARSandbox.RakeTool, Assembly-CSharp");
            var vr = SceneVRCamera();
            if (type == null || vr == null || vr.Placement == null) return false;
            rakeTool = UnityEngine.Object.FindFirstObjectByType(type, FindObjectsInactive.Include) as Component;
            var stroke = type.GetMethod("SimulateStroke");
            if (rakeTool == null || stroke == null) return false;
            Vector2 size = vr.SandpitSizeMetres();
            Func<float, float, Vector3> at = (u, v) => vr.Placement.TransformPoint(new Vector3((u - 0.5f) * size.x, 0.3f, (v - 0.5f) * size.y));
            Vector3 from = at(0.1f, 0.68f), to = at(0.55f, 0.66f);
            object n = stroke.Invoke(rakeTool, new object[] { from, to, 45, 0.012f });
            ((Behaviour)rakeTool).enabled = false;
            rakeShotDir = Vector3.ProjectOnPlane(to - from, vr.Placement.up).normalized;
            result.notes.Add("Rake shot stroke at v 0.67, u 0.1 to 0.55, 1.2 cm deep: " + n + " of 46 steps cut sand");
            return true;
        }

        static void CaptureRake()
        {
            var vr = SceneVRCamera();
            var look = captureGo != null ? captureGo.GetComponent<SandboxVRCamera>() : null;
            if (vr == null || rakeTool == null || captureCam == null) return;
            Vector3 up = vr.Placement.up;
            // About where the tine tips are (below the crossbar, at the far end of the handle).
            Vector3 head = rakeTool.transform.TransformPoint(new Vector3(0f, -0.12f, 0.24f));
            Vector3 side = Vector3.Cross(up, rakeShotDir).normalized;
            bool sandOnly = look != null && look.SandOnly;
            captureCam.orthographic = false;
            captureCam.fieldOfView = 45f;
            for (int pass = 0; pass < 2; pass++)
            {
                if (look != null) { look.ShowSand = true; look.SandOnly = pass == 0; }
                string suffix = pass == 0 ? "_sand" : "_map";
                // Ahead of the rake and to one side, looking back along the grooves it has drawn.
                Vector3 eye = head + (rakeShotDir * 0.8f + side * 0.45f).normalized * 0.42f + up * 0.2f;
                Shot("4_rake_ahead" + suffix, eye, head - rakeShotDir * 0.08f, up);
                // Low from the side, across the grooves.
                eye = head - side * 0.38f + up * 0.16f - rakeShotDir * 0.05f;
                Shot("4_rake_side" + suffix, eye, head - rakeShotDir * 0.1f, up);
                // From behind and above, where someone raking would see it from.
                eye = head - rakeShotDir * 0.45f + side * 0.1f + up * 0.45f;
                Shot("4_rake_user" + suffix, eye, head + rakeShotDir * 0.02f, up);
            }
            if (look != null) look.SandOnly = sandOnly;
        }

        // Sand height (mm) across the first stroke at u 0.5, one height-map cell apart, v 0.13 to 0.27.
        static string RakeProfile()
        {
            var ds = UnityEngine.Object.FindFirstObjectByType<DepthSource>();
            var vr = SceneVRCamera();
            if (ds == null || vr == null) return "-";
            int h = ds.GetFrameSize().y;
            var sb = new StringBuilder();
            for (int y = Mathf.FloorToInt(0.13f * h); y <= Mathf.CeilToInt(0.27f * h); y++)
                sb.Append(Mathf.RoundToInt(vr.HeightToMetres(ds.GetHeight(new Vector2(0.5f, (y + 0.5f) / h))) * 1000f)).Append(' ');
            return sb.ToString().TrimEnd();
        }

        static void RecordSlopes(string when)
        {
            var ds = UnityEngine.Object.FindFirstObjectByType<DepthSource>();
            var vr = SceneVRCamera();
            if (ds == null || vr == null || vr.Sandbox == null) return;
            Point frame = ds.GetFrameSize();
            int w = frame.x, h = frame.y;
            if (w < 2 || h < 2) return;
            float pixel = vr.SandpitSizeMetres().x / w;
            var heights = new float[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    heights[y * w + x] = vr.HeightToMetres(ds.GetHeight(new Vector2((x + 0.5f) / w, (y + 0.5f) / h)));

            var slopes = new List<float>(w * h);
            float moundMax = 0;
            float r2 = (EditRadius * 2f) * (EditRadius * 2f);
            for (int y = 1; y < h - 1; y++)
            {
                for (int x = 1; x < w - 1; x++)
                {
                    int i = y * w + x;
                    // Steepest step to a 4-neighbour: the quantity the slump limits to the angle of repose.
                    float step = Mathf.Max(Mathf.Max(Mathf.Abs(heights[i + 1] - heights[i]), Mathf.Abs(heights[i - 1] - heights[i])),
                                           Mathf.Max(Mathf.Abs(heights[i + w] - heights[i]), Mathf.Abs(heights[i - w] - heights[i])));
                    float deg = Mathf.Atan(step / pixel) * Mathf.Rad2Deg;
                    slopes.Add(deg);
                    float ux = (x + 0.5f) / w - moundUv.x, uy = ((y + 0.5f) / h - moundUv.y) * h / (float)w;
                    if (ux * ux + uy * uy < r2) moundMax = Mathf.Max(moundMax, deg);
                }
            }
            slopes.Sort();
            float peak = vr.HeightToMetres(ds.GetHeight(moundUv));
            float pitRim = vr.HeightToMetres(ds.GetHeight(pitUv + new Vector2(EditRadius * 2f, 0)));
            result.slopes.Add(new SlopeStats
            {
                when = when,
                maxDeg = slopes[slopes.Count - 1],
                p99Deg = slopes[(int)(slopes.Count * 0.99f)],
                moundMaxDeg = moundMax,
                moundPeakMetres = peak,
                pitDepthMetres = pitRim - vr.HeightToMetres(ds.GetHeight(pitUv)),
            });
        }

        // ------ Screenshots ------
        // The scene's own SandboxVRCamera, not the copy on the capture camera.
        static SandboxVRCamera SceneVRCamera()
        {
            foreach (var v in UnityEngine.Object.FindObjectsByType<SandboxVRCamera>(FindObjectsSortMode.None))
                if (captureGo == null || v.gameObject != captureGo) return v;
            return null;
        }

        static void CreateCaptureCamera()
        {
            var vr = SceneVRCamera();
            if (vr == null) { result.notes.Add("No SandboxVRCamera in the scene: only the scene's own cameras are captured"); return; }
            captureGo = new GameObject("AutoCheck Camera");
            captureCam = captureGo.AddComponent<Camera>();
            captureCam.CopyFrom(vr.Camera);
            captureCam.enabled = false;
            captureCam.stereoTargetEye = StereoTargetEyeMask.None;
            captureCam.clearFlags = CameraClearFlags.SolidColor;
            captureCam.backgroundColor = new Color(0.20f, 0.22f, 0.25f, 1f);
            captureCam.nearClipPlane = 0.01f;
            captureCam.farClipPlane = 50f;
            captureCam.allowMSAA = true;
            var copy = captureGo.AddComponent<SandboxVRCamera>();
            EditorUtility.CopySerialized(vr, copy);   // same Sandbox, Placement and look; its Start runs next frame
        }

        static void CaptureAll(string prefix)
        {
            var vr = SceneVRCamera();
            if (vr == null || captureCam == null || vr.Placement == null) return;
            Transform p = vr.Placement;
            Vector2 size = vr.SandpitSizeMetres() * p.lossyScale.x;
            float aspect = config.width / (float)config.height;
            Vector3 c = p.position, right = p.right, fwd = p.forward, up = p.up;
            Vector3 mound = p.TransformPoint(new Vector3((moundUv.x - 0.5f) * vr.SandpitSizeMetres().x, 0, (moundUv.y - 0.5f) * vr.SandpitSizeMetres().y));

            // Top-down, orthographic, long side across the image.
            captureCam.orthographic = true;
            captureCam.orthographicSize = Mathf.Max(size.y * 0.5f, size.x * 0.5f / aspect) * 1.12f;
            Shot(prefix + "_top", c + up * 2f, Quaternion.LookRotation(-up, fwd));
            captureCam.orthographic = false;

            captureCam.fieldOfView = 50f;
            float dist = size.x * 1.25f;
            Shot(prefix + "_front", c + (-fwd * Mathf.Cos(40 * Mathf.Deg2Rad) + up * Mathf.Sin(40 * Mathf.Deg2Rad)) * dist, c, up);
            Shot(prefix + "_side", c + (right * Mathf.Cos(30 * Mathf.Deg2Rad) + up * Mathf.Sin(30 * Mathf.Deg2Rad)) * dist, c, up);
            captureCam.fieldOfView = 40f;
            Shot(prefix + "_closeup", mound + (-fwd * Mathf.Cos(25 * Mathf.Deg2Rad) + up * Mathf.Sin(25 * Mathf.Deg2Rad)) * (size.x * 0.4f), mound, up);

            // A standing person's view: eyes 0.8 m above the sand bed, 0.45 m back from the near edge, with a
            // headset-like field of view. (The rig's own camera has no tracking here, so it sits at the floor.)
            captureCam.fieldOfView = 90f;
            Vector3 eye = c - fwd * (size.y * 0.5f + 0.45f) + up * 0.8f;
            Shot(prefix + "_standing", eye, c + fwd * (size.y * 0.1f), up);
        }

        static void Shot(string name, Vector3 pos, Vector3 target, Vector3 up)
        {
            Shot(name, pos, Quaternion.LookRotation(target - pos, up));
        }

        static void Shot(string name, Vector3 pos, Quaternion rot)
        {
            captureGo.transform.SetPositionAndRotation(pos, rot);
            Render(captureCam, name);
        }

        static void Render(Camera cam, string name)
        {
            var rt = RenderTexture.GetTemporary(config.width, config.height, 24, RenderTextureFormat.ARGB32);
            rt.antiAliasing = 4;
            var old = cam.targetTexture;
            var oldEye = cam.stereoTargetEye;
            cam.stereoTargetEye = StereoTargetEyeMask.None;   // an XR camera won't render to a texture otherwise
            cam.targetTexture = rt;
            cam.Render();
            cam.targetTexture = old;
            cam.stereoTargetEye = oldEye;

            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(config.width, config.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, config.width, config.height), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);

            string file = Path.Combine(config.outDir, name + ".png");
            File.WriteAllBytes(file, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
            result.screenshots.Add(Path.GetFileName(file));
        }

        // ------ Logging and exit ------
        static void OnLog(string message, string stack, LogType type)
        {
            if (result == null || message.StartsWith("[AutoCheck]")) return;
            if (type == LogType.Log) return;
            // Editor-only noise in batch mode, not the project's.
            if (stack != null && stack.Contains("UnityEditor.Search.")) return;
            bool error = type == LogType.Error || type == LogType.Exception || type == LogType.Assert;
            if (error) result.runtimeErrors++; else result.runtimeWarnings++;
            if (result.log.Count < 300)
                result.log.Add(new LogEntry { type = type.ToString(), message = message, stack = error ? stack : null, frame = playFrame });
        }

        static void Fail(string why)
        {
            if (result == null) result = new Result();
            result.notes.Add("Harness failure: " + why);
            Finish(3);
        }

        static void Finish(int code)
        {
            Application.logMessageReceived -= OnLog;
            EditorApplication.update -= Tick;
            SessionState.EraseString(ConfigKey);
            SessionState.EraseString(LogKey);
            result.status = code == 0 ? "ok" : code == 1 ? "runtime errors" : code == 2 ? "shader errors" : "harness failure";
            result.finishedUtc = DateTime.UtcNow.ToString("o");
            if (config != null && !string.IsNullOrEmpty(config.outDir))
                File.WriteAllText(Path.Combine(config.outDir, "result.json"), JsonUtility.ToJson(result, true));
            Debug.Log("[AutoCheck] Finished: " + result.status + " (exit " + code + ")");
            if (EditorApplication.isPlaying) EditorApplication.isPlaying = false;
            EditorApplication.Exit(code);
        }

        static Config ParseArgs()
        {
            var c = new Config();
            string[] a = Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length; i++)
            {
                string next = i + 1 < a.Length ? a[i + 1] : null;
                switch (a[i])
                {
                    case "-autocheckOut": c.outDir = next; break;
                    case "-autocheckMode": c.mode = next; break;
                    case "-autocheckScene": c.scene = next; break;
                    case "-autocheckWarmup": c.warmup = int.Parse(next); break;
                    case "-autocheckSettle": c.settle = int.Parse(next); break;
                    case "-autocheckNoEdits": c.edits = false; break;
                    case "-autocheckXR": c.xr = true; break;
                    case "-autocheckGarden": c.garden = true; c.edits = false; c.setUpVR = true; break;
                    case "-autocheckSetUpVR": c.setUpVR = true; break;
                    case "-autocheckSize":
                        var wh = next.Split('x');
                        c.width = int.Parse(wh[0]); c.height = int.Parse(wh[1]);
                        break;
                }
            }
            if (string.IsNullOrEmpty(c.outDir)) throw new ArgumentException("-autocheckOut <dir> is required");
            return c;
        }
    }
}
