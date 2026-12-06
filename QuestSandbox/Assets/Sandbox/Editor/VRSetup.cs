// VRSetup.cs
// Editor-only one-shot setup for the Quest 3 build: XR plug-in settings, passthrough support, and a
// SandboxVR scene built from SandboxScene with a Meta camera rig, passthrough and a placed sandpit.
// Run from the menu (Sandbox > Set Up VR) or in batch mode:
//   Unity -batchmode -quit -projectPath <QuestSandbox> -executeMethod ARSandbox.EditorTools.VRSetup.RunBatch
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).

using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEngine;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;

namespace ARSandbox.EditorTools
{
    public static class VRSetup
    {
        const string SourceScene = "Assets/Sandbox/Scenes/SandboxScene.unity";
        const string VRScene = "Assets/Sandbox/Scenes/SandboxVR.unity";
        const string XRSettingsFolder = "Assets/XR";

        // OpenXR features to switch on, by class name, so this file doesn't depend on exact namespaces.
        static readonly HashSet<string> FeaturesToEnable = new HashSet<string>
        {
            "MetaQuestFeature",                      // Unity OpenXR: Meta Quest support (Android)
            "MetaXRFeature",                         // Meta XR Core SDK OpenXR feature
            "OculusTouchControllerProfile",          // Quest controllers
            "MetaQuestTouchPlusControllerProfile",   // Quest 3 controllers
        };

        [MenuItem("Sandbox/Set Up VR")]
        public static void Run()
        {
            ConfigureXR(BuildTargetGroup.Standalone);   // Quest Link from the editor
            ConfigureXR(BuildTargetGroup.Android);      // Quest standalone builds
            ConfigurePassthroughSupport();
            BuildVRScene();
            AssetDatabase.SaveAssets();
            Debug.Log("[VRSetup] Done.");
        }

        public static void RunBatch()
        {
            Run();
        }

        // ------ XR plug-in management + OpenXR ------
        static void ConfigureXR(BuildTargetGroup group)
        {
            XRGeneralSettingsPerBuildTarget perTarget;
            EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey, out perTarget);
            if (perTarget == null)
            {
                if (!AssetDatabase.IsValidFolder(XRSettingsFolder)) AssetDatabase.CreateFolder("Assets", "XR");
                perTarget = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
                AssetDatabase.CreateAsset(perTarget, XRSettingsFolder + "/XRGeneralSettingsPerBuildTarget.asset");
                EditorBuildSettings.AddConfigObject(XRGeneralSettings.k_SettingsKey, perTarget, true);
            }

            if (!perTarget.HasSettingsForBuildTarget(group))
                perTarget.CreateDefaultSettingsForBuildTarget(group);
            if (!perTarget.HasManagerSettingsForBuildTarget(group))
                perTarget.CreateDefaultManagerSettingsForBuildTarget(group);

            XRGeneralSettings settings = perTarget.SettingsForBuildTarget(group);
            settings.InitManagerOnStart = true;
            XRPackageMetadataStore.AssignLoader(settings.Manager, "UnityEngine.XR.OpenXR.OpenXRLoader", group);
            EditorUtility.SetDirty(settings);
            EditorUtility.SetDirty(perTarget);

            OpenXRSettings openXR = OpenXRSettings.GetSettingsForBuildTargetGroup(group);
            if (openXR == null)
            {
                Debug.LogWarning("[VRSetup] No OpenXR settings for " + group);
                return;
            }
            // The sandbox shaders aren't single-pass-instanced aware yet.
            openXR.renderMode = OpenXRSettings.RenderMode.MultiPass;
            foreach (var feature in openXR.GetFeatures())
            {
                if (FeaturesToEnable.Contains(feature.GetType().Name))
                {
                    feature.enabled = true;
                    Debug.Log("[VRSetup] Enabled OpenXR feature " + feature.GetType().Name + " for " + group);
                }
            }
            EditorUtility.SetDirty(openXR);
        }

        static void ConfigurePassthroughSupport()
        {
            OVRProjectConfig config = OVRProjectConfig.CachedProjectConfig;
            config.insightPassthroughSupport = OVRProjectConfig.FeatureSupport.Required;
            config.handTrackingSupport = OVRProjectConfig.HandTrackingSupport.ControllersAndHands;
            OVRProjectConfig.CommitProjectConfig(config);
        }

        // ------ Scene ------
        static void BuildVRScene()
        {
            // Rebuilt from SandboxScene every run, so hand edits to SandboxVR are overwritten.
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(VRScene) != null) AssetDatabase.DeleteAsset(VRScene);
            AssetDatabase.CopyAsset(SourceScene, VRScene);
            var scene = EditorSceneManager.OpenScene(VRScene, OpenSceneMode.Single);

            // Room anchors: sandpit on a table in front of the user, settings panel to its right.
            var sandpitAnchor = new GameObject("VRSandpitAnchor");
            sandpitAnchor.transform.position = new Vector3(0f, 0.8f, 0.7f);
            var panelAnchor = new GameObject("VRSettingsPanelAnchor");
            panelAnchor.transform.position = new Vector3(0.85f, 1.15f, 0.7f);
            panelAnchor.transform.rotation = Quaternion.Euler(0f, 30f, 0f);

            // Projector camera: no longer the main camera, and not rendered (the headset replaces it).
            var projector = GameObject.Find("SandboxProjectorCamera");
            if (projector != null)
            {
                projector.tag = "Untagged";
                var projectorCam = projector.GetComponent<Camera>();
                if (projectorCam != null) projectorCam.enabled = false;
            }

            // Meta camera rig with passthrough.
            string rigPath = AssetDatabase.FindAssets("OVRCameraRig t:Prefab")
                .Select(AssetDatabase.GUIDToAssetPath)
                .FirstOrDefault(p => p.EndsWith("/OVRCameraRig.prefab"));
            if (rigPath == null)
            {
                Debug.LogError("[VRSetup] OVRCameraRig prefab not found. Is com.meta.xr.sdk.core installed?");
                return;
            }
            var rig = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(rigPath));
            rig.transform.position = Vector3.zero;

            var ovrManager = rig.GetComponent<OVRManager>();
            ovrManager.isInsightPassthroughEnabled = true;
            ovrManager.trackingOriginType = OVRManager.TrackingOrigin.FloorLevel;

            var passthrough = rig.AddComponent<OVRPassthroughLayer>();
            passthrough.overlayType = OVROverlay.OverlayType.Underlay;

            var centerEye = rig.GetComponentsInChildren<Camera>(true).First(c => c.name == "CenterEyeAnchor");
            centerEye.tag = "MainCamera";
            centerEye.clearFlags = CameraClearFlags.SolidColor;
            centerEye.backgroundColor = new Color(0, 0, 0, 0);
            centerEye.nearClipPlane = 0.05f;
            // Sandbox-space layers sit far from the room; the headset only sees the placed terrain and UI.
            centerEye.cullingMask = ~LayerMask.GetMask("Sandbox", "MetaballLayer", "WaterVisibleLayer", "WindLabel", "TopographyLabel");

            var sandbox = Object.FindFirstObjectByType<Sandbox>();
            var vrCamera = centerEye.gameObject.AddComponent<SandboxVRCamera>();
            vrCamera.Sandbox = sandbox;
            vrCamera.Placement = sandpitAnchor.transform;

            // Settings UI on a world-space panel beside the sandpit.
            var display = Object.FindFirstObjectByType<SecondDisplayHandler>();
            if (display != null)
            {
                display.UseWorldSpacePanel = true;
                display.PanelAnchor = panelAnchor.transform;
                EditorUtility.SetDirty(display);
            }

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);

            // Put the VR scene first in the build.
            var scenes = EditorBuildSettings.scenes.Where(s => s.path != VRScene).ToList();
            scenes.Insert(0, new EditorBuildSettingsScene(VRScene, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }
    }
}
