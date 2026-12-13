//  
//  VRPerformance.cs
//
//	Copyright 2021 SensiLab, Monash University <sensilab@monash.edu>
//
//  This file is part of sensilab-ar-sandbox.
//
//  sensilab-ar-sandbox is free software: you can redistribute it and/or modify
//  it under the terms of the GNU General Public License as published by
//  the Free Software Foundation, either version 3 of the License, or
//  (at your option) any later version.
// 
//  sensilab-ar-sandbox is distributed in the hope that it will be useful,
//  but WITHOUT ANY WARRANTY; without even the implied warranty of
//  MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
//  GNU General Public License for more details.
// 
//  You should have received a copy of the GNU General Public License
//  along with sensilab-ar-sandbox.  If not, see <https://www.gnu.org/licenses/>.
//


using System.Collections.Generic;
using System.Text;
using Unity.Profiling;
using Unity.Profiling.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;

namespace ARSandbox
{
    // Low-risk performance settings for the VR build. None of these change the simulations:
    //  - turns off cameras that only fed the projector or calibration screens,
    //  - renders the panel's sandbox preview at a lower resolution,
    //  - caps MSAA,
    //  - logs average and worst frame times so changes can be compared,
    //  - renders the off-screen sandbox cameras (panel preview, contour and label data) only when the sand changed
    //    or a simulation is running, instead of every frame,
    //  - optionally shows frame times and what's running above the tray ("Show performance" in settings).
    // Added automatically by SandboxVRCamera.
    public class VRPerformance : MonoBehaviour
    {
        // Cameras not needed in VR, found by name if the list is empty.
        public Camera[] DisableInVR;
        // "2nd Display UI" drew the screen-space menu for monitor 2; the VR panel is world space.
        public string[] DisableCameraNames = { "SandboxProjectorCamera", "SandboxProjectorCameraRT", "2nd Display UI" };

        // The panel preview's render texture is 1920 x 1080; the panel shows it a few hundred pixels wide.
        public string PreviewCameraName = "SandboxUICamera";
        [Range(0.25f, 1f)]
        public float PreviewResolutionScale = 0.5f;

        // 0 = leave as is. Each MSAA step costs a lot more in multi-pass stereo on PC (Link).
        // Not applied on Quest standalone, where 4x MSAA is close to free on the tiled GPU.
        public int MaxMSAA = 2;

        // Headset eye-buffer resolution multiplier. Above 1 sharpens text and edges everywhere, at a GPU cost
        // that grows with the square (1.25 is about 1.6x the pixels). 1 = leave the runtime's default.
        // Over Link, the PC-side render resolution in the Meta Horizon Link app also limits sharpness.
        [Range(0.5f, 2f)]
        public float EyeResolutionScale = 1f;

        [Header("Off-screen cameras")]
        // These cameras each draw the whole sandbox into a texture every frame. Their pictures only change when
        // the sand does (or a simulation runs), so render them on demand.
        public bool ThrottleOffscreenCameras = true;
        public string[] ThrottledCameraNames = { "SandboxUICamera", "SandboxDataCamera", "SandboxLabelMaskCamera", "SandboxContourCamera" };
        // While a simulation runs, the cameras that show it (the panel's preview) render this often; the others
        // only show the terrain, so they wait for the sand to change. Otherwise all render after each sand change,
        // and at least IdleRenderHz anyway.
        public string[] SimulationCameraNames = { "SandboxUICamera" };
        public float SimulationRenderHz = 15f;
        private float lastSimulationRender = -100f;
        public float IdleRenderHz = 2f;
        // While the sand keeps changing (digging), at most this often: they are previews and label data.
        public float ChangingRenderHz = 8f;
        // Cameras whose picture feeds a simulation: geology colours the sand from the data camera's height texture,
        // and wind particles read it too. While one of those runs, these render on every frame the sand changed,
        // so the simulation keeps pace with the sand instead of trailing it at ChangingRenderHz.
        public string[] DepthFeedCameraNames = { "SandboxDataCamera" };
        private bool depthDirty = true;
        private MonoBehaviour[] depthSimulations;
        private readonly List<Camera> throttled = new List<Camera>();
        private int takeOverTries;
        private float nextTakeOver;
        private bool sandChanged = true;
        private float lastOffscreenRender = -100f;
        private int offscreenRenders, sandboxUpdates;
        private MonoBehaviour[] simulations;

        [Header("Overlay")]
        private const string OverlayKey = "VRPerformance/ShowOverlay";
        public static bool ShowOverlay { get; private set; }
        private TextMesh overlay;
        private float overlayNext;
        private int overlayFrames;
        private float overlayStart;
        private double overlayCpu, overlayGpu;
        private int overlaySamples;
        private int overlayRenders, overlayUpdates;

        public static void SetShowOverlay(bool on)
        {
            ShowOverlay = on;
            PlayerPrefs.SetInt(OverlayKey, on ? 1 : 0);
            PlayerPrefs.Save();
        }

        public bool LogFrameTimes = true;

        // Quest apps run at 72 Hz unless they ask for more. 72 Hz is the default and the performance target;
        // "90 Hz display" on Settings > General asks for 90 (saved in PlayerPrefs).
        public const float DefaultRefreshHz = 72f;
        public const float HighRefreshHz = 90f;
        private const string HighRefreshKey = "VRPerformance/HighRefresh";
        public static bool HighRefresh { get; private set; }
        private static float TargetRefreshHz { get { return HighRefresh ? HighRefreshHz : DefaultRefreshHz; } }
        private static int refreshTries;
        private static float nextRefreshTry;

        public static void SetHighRefresh(bool on)
        {
            HighRefresh = on;
            PlayerPrefs.SetInt(HighRefreshKey, on ? 1 : 0);
            PlayerPrefs.Save();
            refreshTries = 0;
            nextRefreshTry = 0f;
        }

        private float RefreshHz
        {
            get
            {
                try { return OVRPlugin.systemDisplayFrequency; }
                catch (System.Exception) { return 0f; }
            }
        }

        // OVRPlugin only takes the request once the XR session is running, so it is retried for a few seconds.
        private void RequestRefreshRate()
        {
            if (refreshTries >= 20 || Time.unscaledTime < nextRefreshTry) return;
            refreshTries++;
            nextRefreshTry = Time.unscaledTime + 0.5f;
            try
            {
                float[] offered = OVRPlugin.systemDisplayFrequenciesAvailable;
                if (offered == null || offered.Length == 0) return;
                float best = 0f;
                foreach (float hz in offered)
                    if (hz <= TargetRefreshHz + 0.5f && hz > best) best = hz;
                if (best <= 0f) return;
                if (Mathf.Abs(OVRPlugin.systemDisplayFrequency - best) < 0.5f)
                {
                    Debug.Log("[VRPerformance] Display refresh rate " + best + " Hz (offered: " + string.Join(", ", offered) + ")");
                    refreshTries = int.MaxValue;
                    return;
                }
                OVRPlugin.systemDisplayFrequency = best;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[VRPerformance] Couldn't set the display refresh rate: " + e.Message);
                refreshTries = int.MaxValue;
            }
        }
        public float LogInterval = 5f;

        // Main-thread breakdown, logged with the frame times. Markers that don't exist in this
        // Unity version are skipped.
        static readonly string[] Markers =
        {
            "PlayerLoop", "EditorLoop",
            "Update.ScriptRunBehaviourUpdate", "PreLateUpdate.ScriptRunBehaviourLateUpdate",
            "PostLateUpdate.FinishFrameRendering", "Camera.Render", "Render.OpaqueGeometry",
            "Gfx.WaitForPresentOnGfxThread", "Gfx.WaitForRenderThread", "Gfx.WaitForGfxCommandsFromMainThread",
            "XR.WaitForGPU", "XRWaitForGPU", "WaitForTargetFPS", "Semaphore.WaitForSignal",
            "Physics.Simulate", "Physics.ProcessReports", "Canvas.SendWillRenderCanvases", "UIEvents.ProcessEvents",
            "GC.Collect", "Profiler.CollectEditorStats", "Debug.Log",
        };
        private readonly List<KeyValuePair<string, ProfilerRecorder>> recorders = new List<KeyValuePair<string, ProfilerRecorder>>();
        private readonly Dictionary<string, double> markerTotals = new Dictionary<string, double>();
        private ProfilerRecorder gcAlloc;
        private long gcBytes;

        // CPU main / CPU render / GPU frame times from FrameTimingManager (needs Frame Timing Stats on in Player settings).
        private readonly FrameTiming[] frameTimings = new FrameTiming[1];
        private double mainMs, renderMs, gpuMs;
        private int timingSamples;

        private float logStart;
        private int logUpdates, logRenders;
        private int frames;
        private float worstFrame;

        private void Awake()
        {
            ShowOverlay = PlayerPrefs.GetInt(OverlayKey, 0) == 1;
            HighRefresh = PlayerPrefs.GetInt(HighRefreshKey, 0) == 1;
        }

        private void Start()
        {
            DisableUnusedCameras();
            Sandbox.OnNewProcessedData += OnSandboxUpdated;
            simulations = FindSimulations();
            depthSimulations = FindDepthSimulations();
            KeepOffscreenCamerasOutOfStereo();
            ScalePreview();
            // The VR scene has no shadow-casting lights; skip shadow-map setup for every camera.
            QualitySettings.shadows = ShadowQuality.Disable;
#if !UNITY_ANDROID
            if (MaxMSAA > 0 && QualitySettings.antiAliasing > MaxMSAA) QualitySettings.antiAliasing = MaxMSAA;
#endif
            if (!Mathf.Approximately(EyeResolutionScale, 1f)) XRSettings.eyeTextureResolutionScale = EyeResolutionScale;
            logStart = Time.unscaledTime;

            // Look markers up by name across all categories.
            var available = new List<ProfilerRecorderHandle>();
            ProfilerRecorderHandle.GetAvailable(available);
            var wanted = new HashSet<string>(Markers);
            foreach (var handle in available)
            {
                string name = ProfilerRecorderHandle.GetDescription(handle).Name;
                if (!wanted.Remove(name)) continue;
                var recorder = new ProfilerRecorder(handle, 1, ProfilerRecorderOptions.Default | ProfilerRecorderOptions.SumAllSamplesInFrame | ProfilerRecorderOptions.StartImmediately);
                if (recorder.Valid) recorders.Add(new KeyValuePair<string, ProfilerRecorder>(name, recorder));
                else recorder.Dispose();
            }
            gcAlloc = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC.Alloc");
        }

        private void OnSandboxUpdated()
        {
            sandChanged = true;
            depthDirty = true;
            sandboxUpdates++;
        }

        private void OnDestroy()
        {
            Sandbox.OnNewProcessedData -= OnSandboxUpdated;
            foreach (Camera c in throttled) if (c != null) c.enabled = true;
            foreach (var pair in recorders) pair.Value.Dispose();
            gcAlloc.Dispose();
        }

        private bool modeDrewGround;
        private TopographyLabelManager labelManager;
        // The contour camera draws from the height texture the data camera made on its last render, so after a
        // sand change its picture (which the contour labels are placed from) is one render behind: the labels
        // came out at the old sand's contours (a freshly loaded real place got the previous terrain's labels).
        // So the frame after a sand change, the contour camera renders again from the new heights, and the
        // labels are placed from that.
        public string ContourCameraName = "SandboxContourCamera";
        private bool contourFollowUp;
        // RenderOrderNote: the contour camera rendered straight after the data camera drew a blank picture (the
        // height texture it samples was still bound as the render target), so the active target is cleared
        // before every on-demand render.

        // Off-screen cameras render here, after the frame's sandbox update, at most once a frame.
        private void LateUpdate()
        {
            // Some of these cameras get their target textures once the sandbox is ready, so look a few times.
            if (ThrottleOffscreenCameras && takeOverTries < 6 && Time.unscaledTime >= nextTakeOver && sandboxUpdates > 0)
            {
                takeOverTries++;
                nextTakeOver = Time.unscaledTime + 2f;
                TakeOverOffscreenCameras();
            }
            if (throttled.Count > 0)
            {
                float now = Time.unscaledTime;
                if (modeDrewGround != SandboxVRCamera.ModeDrawsGround)
                {
                    modeDrewGround = !modeDrewGround;
                    sandChanged = true;   // the panel's view looks different now
                }
                bool simRunning = AnySimulationRunning();
                bool due = now - lastOffscreenRender >= 1f / Mathf.Max(0.1f, IdleRenderHz);
                if (sandChanged && now - lastOffscreenRender >= 1f / Mathf.Max(1f, ChangingRenderHz)) due = true;
                bool simDue = !due && simRunning && now - lastSimulationRender >= 1f / Mathf.Max(1f, SimulationRenderHz)
                              && now - lastOffscreenRender >= 1f / Mathf.Max(1f, SimulationRenderHz);
                if (contourFollowUp && !due)
                {
                    contourFollowUp = false;
                    foreach (Camera c in throttled)
                    {
                        if (c == null || !c.gameObject.activeInHierarchy || c.name != ContourCameraName) continue;
                        RenderTexture.active = null;   // see RenderOrderNote
                        c.Render();
                        offscreenRenders++;
                        if (labelManager == null) labelManager = FindFirstObjectByType<TopographyLabelManager>(FindObjectsInactive.Include);
                        if (labelManager != null) labelManager.ContoursRedrawn();
                    }
                }
                if (due || simDue)
                {
                    bool redrawnForSand = due && sandChanged;
                    if (due)
                    {
                        sandChanged = false;
                        lastOffscreenRender = now;
                    }
                    lastSimulationRender = now;
                    foreach (Camera c in throttled)
                    {
                        if (c == null || !c.gameObject.activeInHierarchy) continue;
                        if (!due && System.Array.IndexOf(SimulationCameraNames, c.name) < 0) continue;
                        RenderTexture.active = null;   // see RenderOrderNote
                        c.Render();
                        offscreenRenders++;
                    }
                    if (redrawnForSand) contourFollowUp = true;   // labels are placed after the follow-up render
                }
                if (due)
                {
                    depthDirty = false;
                }
                else if (depthDirty)
                {
                    depthDirty = false;
                    if (AnyRunning(depthSimulations))
                    {
                        foreach (Camera c in throttled)
                        {
                            if (c == null || !c.gameObject.activeInHierarchy) continue;
                            if (System.Array.IndexOf(DepthFeedCameraNames, c.name) < 0) continue;
                            RenderTexture.active = null;   // see RenderOrderNote
                            c.Render();
                            offscreenRenders++;
                        }
                    }
                }
            }
            UpdateOverlay();
        }

        private void TakeOverOffscreenCameras()
        {
            foreach (Camera c in FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (System.Array.IndexOf(ThrottledCameraNames, c.name) < 0 || !c.enabled || c.targetTexture == null || throttled.Contains(c)) continue;
                c.enabled = false;   // rendered by hand in LateUpdate
                throttled.Add(c);
                Debug.Log("[VRPerformance] " + c.name + " now renders on demand");
            }
            // Render in ThrottledCameraNames order every time (FindObjectsByType's order varies from run to run).
            throttled.Sort((a, b) => System.Array.IndexOf(ThrottledCameraNames, a.name).CompareTo(System.Array.IndexOf(ThrottledCameraNames, b.name)));
        }

        private static MonoBehaviour[] FindSimulations()
        {
            var list = new List<MonoBehaviour>();
            var water = FindFirstObjectByType<WaterSimulation.WaterSimulation>(FindObjectsInactive.Include);
            var fire = FindFirstObjectByType<FireSimulation.FireSimulation>(FindObjectsInactive.Include);
            var wind = FindFirstObjectByType<WindSimulation.WindSimulation>(FindObjectsInactive.Include);
            var geology = FindFirstObjectByType<GeologySimulation.GeologySimulation>(FindObjectsInactive.Include);
            if (water != null) list.Add(water);
            if (fire != null) list.Add(fire);
            if (wind != null) list.Add(wind);
            if (geology != null) list.Add(geology);
            return list.ToArray();
        }

        private bool AnySimulationRunning()
        {
            // A mode that draws its own ground (slime) moves all the time too, so the panel's view keeps up with it.
            return SandboxVRCamera.ModeDrawsGround || AnyRunning(simulations);
        }

        private static bool AnyRunning(MonoBehaviour[] sims)
        {
            if (sims == null) return false;
            foreach (MonoBehaviour sim in sims) if (sim != null && sim.isActiveAndEnabled) return true;
            return false;
        }

        // Simulations that read the sand's height texture every time they update.
        private static MonoBehaviour[] FindDepthSimulations()
        {
            var list = new List<MonoBehaviour>();
            var wind = FindFirstObjectByType<WindSimulation.WindSimulation>(FindObjectsInactive.Include);
            var geology = FindFirstObjectByType<GeologySimulation.GeologySimulation>(FindObjectsInactive.Include);
            if (wind != null) list.Add(wind);
            if (geology != null) list.Add(geology);
            return list.ToArray();
        }

        // ------ Overlay ------
        private void UpdateOverlay()
        {
            if (!ShowOverlay)
            {
                if (overlay != null && overlay.gameObject.activeSelf) overlay.gameObject.SetActive(false);
                return;
            }
            if (overlay == null && !MakeOverlay()) return;
            if (!overlay.gameObject.activeSelf)
            {
                overlay.gameObject.SetActive(true);
                overlayStart = Time.unscaledTime;
                overlayFrames = overlaySamples = 0;
                overlayCpu = overlayGpu = 0;
                overlayRenders = offscreenRenders;
                overlayUpdates = sandboxUpdates;
            }
            overlayFrames++;
            FrameTimingManager.CaptureFrameTimings();
            if (FrameTimingManager.GetLatestTimings(1, frameTimings) > 0)
            {
                overlayCpu += frameTimings[0].cpuMainThreadFrameTime;
                overlayGpu += frameTimings[0].gpuFrameTime;
                overlaySamples++;
            }
            PlaceOverlay();
            float elapsed = Time.unscaledTime - overlayStart;
            if (elapsed < 0.5f) return;
            var depth = FindFirstObjectByType<DepthSource>();
            var hands = FindFirstObjectByType<HandSculpt>();
            string handState = "";
            if (hands != null)
            {
                float open;
                bool pinch;
                handState = "hands L " + (hands.TryGetGripState(true, out open, out pinch) ? "on" : "off")
                          + " R " + (hands.TryGetGripState(false, out open, out pinch) ? "on" : "off");
            }
            var text = new StringBuilder();
            text.Append((overlayFrames / elapsed).ToString("F0")).Append(" fps");
            float refresh = RefreshHz;
            if (refresh > 0) text.Append(" of ").Append(refresh.ToString("F0")).Append(" Hz");
            if (overlaySamples > 0)
                text.Append("\nCPU ").Append((overlayCpu / overlaySamples).ToString("F1")).Append(" ms");
            // Unity's GPU frame time is 0 on Quest standalone (Vulkan), so the headset's own figures are used there.
            float metaGpuMs, metaGpuBusy;
            bool haveUnityGpu = overlaySamples > 0 && overlayGpu > 0;
            if (haveUnityGpu) text.Append("  GPU ").Append((overlayGpu / overlaySamples).ToString("F1")).Append(" ms");
            else if (TryGetMetaGpu(out metaGpuMs, out metaGpuBusy))
            {
                if (metaGpuMs > 0) text.Append("  GPU ").Append(metaGpuMs.ToString("F1")).Append(" ms");
                if (metaGpuBusy > 0) text.Append("  GPU busy ").Append(metaGpuBusy.ToString("F0")).Append("%");
            }
            else text.Append("  GPU n/a");
            text.Append("\nsand updates ").Append(((sandboxUpdates - overlayUpdates) / elapsed).ToString("F0")).Append("/s");
            text.Append("  sliding ").Append(depth != null && depth.Slumping ? "yes" : "no");
            text.Append("\npreview renders ").Append(((offscreenRenders - overlayRenders) / elapsed).ToString("F0")).Append("/s");
            text.Append("  sim ").Append(AnySimulationRunning() ? "on" : "off");
            var vrCam = GetComponent<SandboxVRCamera>();
            if (vrCam != null) text.Append("  mesh ").Append(vrCam.UsingCoarseMesh ? "coarse" : "fine");
            if (handState.Length > 0) text.Append("\n").Append(handState);
            overlay.text = text.ToString();
            overlayStart = Time.unscaledTime;
            overlayFrames = overlaySamples = 0;
            overlayCpu = overlayGpu = 0;
            overlayRenders = offscreenRenders;
            overlayUpdates = sandboxUpdates;
        }

        // App GPU time (ms) and GPU utilisation (%) from the Meta runtime's performance metrics.
        private static bool TryGetMetaGpu(out float gpuMs, out float gpuBusyPercent)
        {
            gpuMs = gpuBusyPercent = 0f;
            try
            {
                float? time = OVRPlugin.GetPerfMetricsFloat(OVRPlugin.PerfMetrics.App_GpuTime_Float);
                float? busy = OVRPlugin.GetPerfMetricsFloat(OVRPlugin.PerfMetrics.System_GpuUtilPercentage_Float);
                if (!busy.HasValue && OVRPlugin.gpuUtilSupported) busy = OVRPlugin.gpuUtilLevel * 100f;
                if (time.HasValue) gpuMs = time.Value < 1f ? time.Value * 1000f : time.Value;   // seconds (ms if it's already large)
                if (busy.HasValue) gpuBusyPercent = busy.Value;
                return gpuMs > 0f || gpuBusyPercent > 0f;
            }
            catch (System.Exception)
            {
                return false;
            }
        }

        private bool MakeOverlay()
        {
            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (font == null) return false;
            var go = new GameObject("Performance Overlay");
            overlay = go.AddComponent<TextMesh>();
            overlay.font = font;
            overlay.fontSize = 48;
            overlay.characterSize = 0.0045f;   // readable at arm's length (was 0.0025)
            overlay.anchor = TextAnchor.LowerCenter;
            overlay.alignment = TextAlignment.Center;
            overlay.color = new Color(1f, 1f, 0.6f);
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = font.material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return true;
        }

        // Above the far side of the tray, facing the headset.
        private void PlaceOverlay()
        {
            var vr = GetComponent<SandboxVRCamera>();
            Camera head = vr != null ? vr.Camera : GetComponent<Camera>();
            if (vr == null || vr.Placement == null || head == null) return;
            Transform tray = vr.Placement;
            Vector2 size = vr.SandpitSizeMetres();
            Vector3 toTray = Vector3.ProjectOnPlane(tray.position - head.transform.position, tray.up);
            Vector3 away = toTray.sqrMagnitude > 1e-4f ? toTray.normalized : tray.forward;
            Vector3 position = tray.position + away * (Mathf.Max(size.x, size.y) * 0.5f) + tray.up * 0.35f;
            overlay.transform.position = position;
            overlay.transform.rotation = Quaternion.LookRotation(position - head.transform.position, tray.up);
        }

        private void Update()
        {
            RequestRefreshRate();
            if (!LogFrameTimes) return;
            frames++;
            worstFrame = Mathf.Max(worstFrame, Time.unscaledDeltaTime);
            foreach (var pair in recorders)
            {
                double ms = pair.Value.LastValue * 1e-6;   // nanoseconds -> ms
                double total;
                markerTotals.TryGetValue(pair.Key, out total);
                markerTotals[pair.Key] = total + ms;
            }
            if (gcAlloc.Valid) gcBytes += gcAlloc.LastValue;
            FrameTimingManager.CaptureFrameTimings();
            if (FrameTimingManager.GetLatestTimings(1, frameTimings) > 0)
            {
                mainMs += frameTimings[0].cpuMainThreadFrameTime;
                renderMs += frameTimings[0].cpuRenderThreadFrameTime;
                gpuMs += frameTimings[0].gpuFrameTime;
                timingSamples++;
            }
            float elapsed = Time.unscaledTime - logStart;
            if (elapsed >= LogInterval)
            {
                Debug.Log("[VRPerformance] avg " + (elapsed / frames * 1000f).ToString("F1") + " ms (" + (frames / elapsed).ToString("F0")
                          + " fps), worst " + (worstFrame * 1000f).ToString("F1") + " ms, sand updates " + (sandboxUpdates - logUpdates)
                          + ", off-screen renders " + (offscreenRenders - logRenders));
                logUpdates = sandboxUpdates;
                logRenders = offscreenRenders;
                var labels = FindAnyObjectByType<TopographyLabelManager>();
                string labelState = labels == null ? "n/a" : (labels.ContourLabelsEnabled ? "ON" : "OFF");
                var breakdown = new StringBuilder("[VRPerformance] (labels " + labelState + ") main thread ms/frame:");
                foreach (var pair in markerTotals)
                    if (pair.Value / frames >= 0.05) breakdown.Append(" ").Append(pair.Key).Append("=").Append((pair.Value / frames).ToString("F2"));
                breakdown.Append(" ContourLabels=").Append((TopographyLabelManager.LabelMsTotal / frames).ToString("F2"));
                TopographyLabelManager.LabelMsTotal = 0;
                breakdown.Append(" | GC alloc/frame=").Append((gcBytes / (double)frames / 1024.0).ToString("F1")).Append(" KB");
                Debug.Log(breakdown.ToString());
                if (timingSamples > 0)
                    Debug.Log("[VRPerformance] busy ms/frame: CPU main " + (mainMs / timingSamples).ToString("F2")
                              + ", CPU render " + (renderMs / timingSamples).ToString("F2")
                              + ", GPU " + (gpuMs / timingSamples).ToString("F2")
                              + " | eye texture " + XRSettings.eyeTextureWidth + "x" + XRSettings.eyeTextureHeight
                              + ", MSAA " + QualitySettings.antiAliasing);
                else
                    Debug.Log("[VRPerformance] no FrameTimingManager data (Frame Timing Stats off?)");
                mainMs = renderMs = gpuMs = 0;
                timingSamples = 0;
                markerTotals.Clear();
                gcBytes = 0;
                logStart = Time.unscaledTime;
                frames = 0;
                worstFrame = 0;
            }
        }

        private void DisableUnusedCameras()
        {
            if (DisableInVR != null && DisableInVR.Length > 0)
            {
                foreach (Camera c in DisableInVR) if (c != null) c.enabled = false;
                return;
            }
            foreach (Camera c in FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (System.Array.IndexOf(DisableCameraNames, c.name) >= 0)
                {
                    c.enabled = false;
                    Debug.Log("[VRPerformance] Disabled camera " + c.name);
                }
            }
        }

        // With XR on, every camera whose stereoTargetEye is Both renders once per eye at headset resolution,
        // and cameras without a target texture also draw into the headset. Only the headset camera should.
        private void KeepOffscreenCamerasOutOfStereo()
        {
            Camera headset = GetComponent<Camera>();
            foreach (Camera c in FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (c == headset || c.GetComponentInParent<OVRCameraRig>() != null) continue;
                if (c.stereoTargetEye != StereoTargetEyeMask.None)
                {
                    c.stereoTargetEye = StereoTargetEyeMask.None;
                    Debug.Log("[VRPerformance] " + c.name + " taken out of stereo rendering");
                }
            }
        }

        private void ScalePreview()
        {
            if (PreviewResolutionScale >= 1f) return;
            GameObject previewObject = GameObject.Find(PreviewCameraName);
            Camera preview = previewObject != null ? previewObject.GetComponent<Camera>() : null;
            if (preview == null || preview.targetTexture == null) return;

            RenderTexture original = preview.targetTexture;
            var descriptor = original.descriptor;
            descriptor.width = Mathf.Max(64, Mathf.RoundToInt(original.width * PreviewResolutionScale));
            descriptor.height = Mathf.Max(64, Mathf.RoundToInt(original.height * PreviewResolutionScale));
            RenderTexture scaled = new RenderTexture(descriptor);
            scaled.name = original.name + "_VR";
            scaled.filterMode = original.filterMode;
            scaled.anisoLevel = original.anisoLevel;
            scaled.Create();

            preview.targetTexture = scaled;
            foreach (RawImage image in FindObjectsByType<RawImage>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (image.texture == original) image.texture = scaled;
            }
            Debug.Log("[VRPerformance] Preview " + original.width + "x" + original.height + " -> " + scaled.width + "x" + scaled.height);
        }
    }
}
