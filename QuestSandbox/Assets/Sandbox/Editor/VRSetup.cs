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
using UnityEditor.XR.OpenXR.Features;
using Oculus.Interaction.Editor.QuickActions;
using Oculus.Interaction.OVR.Editor.QuickActions;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;

namespace ARSandbox.EditorTools
{
    public static class VRSetup
    {
        const string SourceScene = "Assets/Sandbox/Scenes/SandboxScene.unity";
        const string VRScene = "Assets/Sandbox/Scenes/SandboxVR.unity";
        const string XRSettingsFolder = "Assets/XR";
        const string VRMaterialsFolder = "Assets/Sandbox/Materials/VR";
        // Light grey (sRGB). The old 0.25 grey with no ambient light read as pure black in passthrough.
        static readonly Color BoxGrey = new Color(0.62f, 0.62f, 0.64f);
        // Share of the box colour added as emission, so faces the key light misses still read as grey.
        const float BoxFill = 0.6f;
        // Width of the terrain in the room; also written to SandboxVRCamera so the tray and terrain agree.
        const float SandpitWidthMetres = 1.0f;

        // Settings panel placement, relative to a standing user at the floor origin looking along +Z.
        // The panel shows a 1920 x 1080 UI, so its size in the user's view decides how sharp it looks:
        // 1.7 m at 1.2 m away covers about 70 degrees, versus about 31 degrees for the old 0.6 m panel.
        const float PanelWidthMetres = 1.7f;
        const float PanelDistanceMetres = 1.2f;     // horizontal, from the user's standing spot
        const float PanelBearingDegrees = 63f;      // clockwise from straight ahead; clears the tray's right wall
        const float PanelCentreHeightMetres = 1.45f;
        const float EyeHeightMetres = 1.6f;         // the panel is turned to face this point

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
            // Feature instances are only created once the feature list is refreshed (the settings UI normally does this).
            FeatureHelpers.RefreshFeatures(group);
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
            config.handTrackingFrequency = OVRProjectConfig.HandTrackingFrequency.HIGH;
            OVRProjectConfig.CommitProjectConfig(config);
        }

        // ------ Scene ------
        static void BuildVRScene()
        {
            // Rebuilt from SandboxScene every run, so hand edits to SandboxVR are overwritten.
            // Overwrite the file in place when it exists, so the scene keeps its GUID (build settings and
            // anything else referencing it stay valid) and keeps its own lighting settings asset.
            const string VRLighting = "Assets/Sandbox/Scenes/SandboxVRSettings.lighting";
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(VRScene) != null)
            {
                System.IO.File.Copy(SourceScene, VRScene, true);
                AssetDatabase.ImportAsset(VRScene, ImportAssetOptions.ForceUpdate);
            }
            else
            {
                AssetDatabase.CopyAsset(SourceScene, VRScene);
            }
            var scene = EditorSceneManager.OpenScene(VRScene, OpenSceneMode.Single);
            var vrLighting = AssetDatabase.LoadAssetAtPath<LightingSettings>(VRLighting);
            if (vrLighting != null) Lightmapping.lightingSettings = vrLighting;

            // Room anchors: sandpit on a table in front of the user, settings panel to its right.
            var sandpitAnchor = new GameObject("VRSandpitAnchor");
            sandpitAnchor.transform.position = new Vector3(0f, 1.0f, 0.7f);
            // Placed once the canvas pivot is known (see "Settings UI" below).
            var panelAnchor = new GameObject("VRSettingsPanelAnchor");

            // Test terrain: generated Perlin noise on the DepthSource's (square, 512x512) grid.
            var depthSource = Object.FindFirstObjectByType<DepthSource>();
            if (depthSource != null)
            {
                depthSource.Mode = DepthSource.SourceMode.PerlinNoise;
                EditorUtility.SetDirty(depthSource);
                Debug.Log("[VRSetup] DepthSource set to PerlinNoise, " + depthSource.FrameWidth + "x" + depthSource.FrameHeight);
            }

            // Floating open-top tray around the terrain, sized from the frame aspect (sand bed at local y = 0).
            float pitWidth = SandpitWidthMetres;
            float pitDepth = depthSource != null
                ? pitWidth * depthSource.FrameHeight / depthSource.FrameWidth
                : pitWidth;
            var tray = sandpitAnchor.transform;
            float outerX = pitWidth + 0.06f, outerZ = pitDepth + 0.06f;
            float wallX = pitWidth / 2f + 0.015f, wallZ = pitDepth / 2f + 0.015f;
            Box("SandpitBase", tray, new Vector3(0f, -0.03f, 0f), new Vector3(outerX, 0.06f, outerZ), BoxGrey);
            Box("SandpitWallLeft", tray, new Vector3(-wallX, 0.07f, 0f), new Vector3(0.03f, 0.26f, outerZ), BoxGrey);
            Box("SandpitWallRight", tray, new Vector3(wallX, 0.07f, 0f), new Vector3(0.03f, 0.26f, outerZ), BoxGrey);
            Box("SandpitWallFront", tray, new Vector3(0f, 0.07f, -wallZ), new Vector3(outerX, 0.26f, 0.03f), BoxGrey);
            Box("SandpitWallBack", tray, new Vector3(0f, 0.07f, wallZ), new Vector3(outerX, 0.26f, 0.03f), BoxGrey);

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

            // Meta XR Core 210 always draws OVRPassthroughLayer as an underlay; there is no overlay-type setting.
            rig.AddComponent<OVRPassthroughLayer>();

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
            vrCamera.SandpitWidthMetres = SandpitWidthMetres;

            // Settings UI on a world-space panel beside the sandpit.
            var display = Object.FindFirstObjectByType<SecondDisplayHandler>();
            if (display != null)
            {
                display.UseWorldSpacePanel = true;
                display.PanelAnchor = panelAnchor.transform;
                display.PanelWidthMetres = PanelWidthMetres;
                EditorUtility.SetDirty(display);
            }

            // Backing box just behind the panel, centred on the canvas even if its pivot isn't.
            float panelWidth = PanelWidthMetres;
            Vector2 refSize = new Vector2(1920, 1080);
            Vector2 pivot = new Vector2(0.5f, 0.5f);
            if (display != null && display.UICanvas != null)
            {
                var scaler = display.UICanvas.GetComponent<CanvasScaler>();
                if (scaler != null) refSize = scaler.referenceResolution;
                pivot = display.UICanvas.GetComponent<RectTransform>().pivot;
            }
            float panelHeight = panelWidth * refSize.y / refSize.x;
            PlacePanelAnchor(panelAnchor.transform, panelWidth, panelHeight, pivot);
            var backingPos = new Vector3((0.5f - pivot.x) * panelWidth, (0.5f - pivot.y) * panelHeight, 0.02f);
            Box("SettingsPanelBacking", panelAnchor.transform, backingPos,
                new Vector3(panelWidth + 0.06f, panelHeight + 0.06f, 0.03f), BoxGrey);

            AddKeyLight();

            // ------ Hands ------
            // Interaction SDK comprehensive rig: hand + controller visuals, poke and ray interactors.
            OVRQuickActionsAPI.AddOVRInteractionRig(false);
            Debug.Log("[VRSetup] Added OVR comprehensive interaction rig");

            // HandSculpt reads OVRHand + OVRSkeleton, which the interaction rig doesn't provide,
            // so add a mesh-less pair under each hand anchor.
            var leftHand = AddTrackedHand(rig.transform, "LeftHandAnchor", OVRHand.Hand.HandLeft);
            var rightHand = AddTrackedHand(rig.transform, "RightHandAnchor", OVRHand.Hand.HandRight);

            var sculpt = rig.AddComponent<HandSculpt>();
            sculpt.SandboxVRCamera = vrCamera;
            sculpt.DepthSource = Object.FindFirstObjectByType<DepthSource>();
            sculpt.LeftHand = leftHand;
            sculpt.RightHand = rightHand;
            sculpt.LeftSkeleton = leftHand != null ? leftHand.GetComponent<OVRSkeleton>() : null;
            sculpt.RightSkeleton = rightHand != null ? rightHand.GetComponent<OVRSkeleton>() : null;
            if (sculpt.DepthSource == null) Debug.LogWarning("[VRSetup] No DepthSource in scene for HandSculpt");
            Debug.Log("[VRSetup] Added HandSculpt");

            // ------ Hand-usable settings panel ------
            // Convert the canvas to world space here (same values SecondDisplayHandler applies at runtime),
            // so the Interaction SDK's canvas surfaces can be built against it.
            if (display != null && display.UICanvas != null)
            {
                var canvas = display.UICanvas;
                var scaler = canvas.GetComponent<CanvasScaler>();
                if (scaler != null) scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
                canvas.renderMode = RenderMode.WorldSpace;
                var rect = canvas.GetComponent<RectTransform>();
                rect.SetParent(panelAnchor.transform, false);
                rect.sizeDelta = refSize;
                float s = panelWidth / refSize.x;
                rect.localScale = new Vector3(s, s, s);
                rect.localPosition = Vector3.zero;
                rect.localRotation = Quaternion.identity;

                QuickActionsAPI.AddPokeCanvasInteraction(canvas.gameObject);
                QuickActionsAPI.AddRayCanvasInteraction(canvas.gameObject);
                Debug.Log("[VRSetup] Added poke + ray canvas interaction to " + canvas.name);
            }
            else
            {
                Debug.LogWarning("[VRSetup] No settings canvas found; panel is not hand-usable");
            }

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);

            // Put the VR scene first in the build.
            var scenes = EditorBuildSettings.scenes.Where(s => s.path != VRScene).ToList();
            scenes.Insert(0, new EditorBuildSettingsScene(new GUID(AssetDatabase.AssetPathToGUID(VRScene)), true));
            // Clear first: Unity skips the write when only an entry's GUID differs, which left a stale GUID before.
            EditorBuildSettings.scenes = new EditorBuildSettingsScene[0];
            EditorBuildSettings.scenes = scenes.ToArray();
        }

        // Puts the panel centre PanelDistanceMetres from the user at PanelBearingDegrees, turned to face
        // their eyes (so it tilts back slightly). The anchor is the canvas pivot, so offset it when the
        // pivot isn't centred. A world-space canvas faces along -forward, so forward points away from the user.
        static void PlacePanelAnchor(Transform anchor, float width, float height, Vector2 pivot)
        {
            float bearing = PanelBearingDegrees * Mathf.Deg2Rad;
            var centre = new Vector3(Mathf.Sin(bearing) * PanelDistanceMetres, PanelCentreHeightMetres,
                                     Mathf.Cos(bearing) * PanelDistanceMetres);
            var eye = new Vector3(0f, EyeHeightMetres, 0f);
            anchor.rotation = Quaternion.LookRotation(centre - eye, Vector3.up);
            var pivotOffset = new Vector3((pivot.x - 0.5f) * width, (pivot.y - 0.5f) * height, 0f);
            anchor.position = centre + anchor.rotation * pivotOffset;
        }

        // The source scene's only light is a horizontal directional light aimed for the projector setup,
        // and with no baked ambient the boxes' tops and sides came out black. This light shines down and
        // away from the user, only on the Default layer (the tray and panel backing), so the simulation
        // layers and UI are untouched. Forced per-pixel because the Android quality level allows one pixel light.
        static void AddKeyLight()
        {
            var go = new GameObject("VRKeyLight");
            go.transform.rotation = Quaternion.Euler(50f, 20f, 0f);
            var light = go.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = Color.white;
            light.intensity = 1f;
            light.shadows = LightShadows.None;
            light.renderMode = LightRenderMode.ForcePixel;
            light.lightmapBakeType = LightmapBakeType.Realtime;
            light.cullingMask = LayerMask.GetMask("Default");
        }

        static OVRHand AddTrackedHand(Transform rig, string anchorName, OVRHand.Hand handType)
        {
            var anchor = rig.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == anchorName);
            if (anchor == null)
            {
                Debug.LogError("[VRSetup] " + anchorName + " not found under the camera rig");
                return null;
            }
            var go = new GameObject("SculptHand" + (handType == OVRHand.Hand.HandLeft ? "Left" : "Right"));
            go.transform.SetParent(anchor, false);
            var skeleton = go.AddComponent<OVRSkeleton>();
            var hand = go.AddComponent<OVRHand>();
            // HandType is internal; OVRHand.OnValidate then syncs the skeleton type to match.
            var so = new SerializedObject(hand);
            so.FindProperty("HandType").intValue = (int)handType;
            so.ApplyModifiedPropertiesWithoutUndo();
            Debug.Log("[VRSetup] Added " + go.name + " (" + handType + ", skeleton " + skeleton.GetSkeletonType() + ")");
            return hand;
        }

        // Collider-less cube with a Standard material saved as an asset, so the scene keeps the reference.
        // Existing material assets are updated in place each run.
        static GameObject Box(string name, Transform parent, Vector3 localPos, Vector3 localScale, Color color)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = localScale;

            if (!AssetDatabase.IsValidFolder(VRMaterialsFolder))
                AssetDatabase.CreateFolder("Assets/Sandbox/Materials", "VR");
            string matPath = VRMaterialsFolder + "/" + name + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Standard"));
                AssetDatabase.CreateAsset(mat, matPath);
            }
            mat.color = color;
            // Emission as a flat fill light: the scene has no baked ambient, so unlit faces would be black.
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", color * BoxFill);
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            EditorUtility.SetDirty(mat);
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            return go;
        }
    }
}
