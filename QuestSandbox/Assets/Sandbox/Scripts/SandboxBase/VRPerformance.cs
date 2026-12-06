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


using UnityEngine;
using UnityEngine.UI;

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

        // 0 = leave as is. Each MSAA step costs a lot more in multi-pass stereo.
        public int MaxMSAA = 2;

        public bool LogFrameTimes = true;
        public float LogInterval = 5f;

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
            if (MaxMSAA > 0 && QualitySettings.antiAliasing > MaxMSAA) QualitySettings.antiAliasing = MaxMSAA;
            logStart = Time.unscaledTime;
        }

        private void Update()
        {
            if (!LogFrameTimes) return;
            frames++;
            worstFrame = Mathf.Max(worstFrame, Time.unscaledDeltaTime);
            float elapsed = Time.unscaledTime - logStart;
            if (elapsed >= LogInterval)
            {
                Debug.Log("[VRPerformance] avg " + (elapsed / frames * 1000f).ToString("F1") + " ms (" + (frames / elapsed).ToString("F0")
                          + " fps), worst " + (worstFrame * 1000f).ToString("F1") + " ms");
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
