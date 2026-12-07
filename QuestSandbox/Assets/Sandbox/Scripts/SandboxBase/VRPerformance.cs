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
    //  - logs average and worst frame times so changes can be compared.
    // Added automatically by SandboxVRCamera.
    public class VRPerformance : MonoBehaviour
    {
        // Cameras not needed in VR, found by name if the list is empty.
        public Camera[] DisableInVR;
        // ScreenshotCamera is rendered on demand by SharingManager (Camera.Render works while disabled).
        // "2nd Display UI" drew the screen-space menu for monitor 2; the VR panel is world space.
        public string[] DisableCameraNames = { "SandboxProjectorCamera", "SandboxProjectorCameraRT", "ScreenshotCamera", "2nd Display UI" };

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

        public bool LogFrameTimes = true;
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
        private int frames;
        private float worstFrame;

        private void Start()
        {
            DisableUnusedCameras();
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

        private void OnDestroy()
        {
            foreach (var pair in recorders) pair.Value.Dispose();
            gcAlloc.Dispose();
        }

        private void Update()
        {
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
                          + " fps), worst " + (worstFrame * 1000f).ToString("F1") + " ms");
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
