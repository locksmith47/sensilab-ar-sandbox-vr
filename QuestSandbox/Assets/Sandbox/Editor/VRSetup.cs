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
using Oculus.Interaction;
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
        // Box colours, panel size and placement live in VRRoomLayout (applied again at runtime).
        // Width of the terrain in the room; also written to SandboxVRCamera so the tray and terrain agree.
        const float SandpitWidthMetres = 1.0f;
        // Range the panel and tray can be resized to with a two-handed grab (1 = as built).
        const float MinGrabScale = 0.5f, MaxGrabScale = 2f;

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
            Box("SandpitBase", tray, new Vector3(0f, -0.03f, 0f), new Vector3(outerX, 0.06f, outerZ));
            Box("SandpitWallLeft", tray, new Vector3(-wallX, 0.07f, 0f), new Vector3(0.03f, 0.26f, outerZ), keepCollider: true);
            Box("SandpitWallRight", tray, new Vector3(wallX, 0.07f, 0f), new Vector3(0.03f, 0.26f, outerZ), keepCollider: true);
            Box("SandpitWallFront", tray, new Vector3(0f, 0.07f, -wallZ), new Vector3(outerX, 0.26f, 0.03f), keepCollider: true);
            Box("SandpitWallBack", tray, new Vector3(0f, 0.07f, wallZ), new Vector3(outerX, 0.26f, 0.03f), keepCollider: true);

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
                display.PanelWidthMetres = VRRoomLayout.DefaultPanelWidthMetres;
                EditorUtility.SetDirty(display);
            }

            // Backing box just behind the panel and a grab bar under it, centred on the canvas even if its pivot isn't.
            float panelWidth = VRRoomLayout.DefaultPanelWidthMetres;
            Vector2 refSize = new Vector2(1920, 1080);
            Vector2 pivot = new Vector2(0.5f, 0.5f);
            if (display != null && display.UICanvas != null)
            {
                var scaler = display.UICanvas.GetComponent<CanvasScaler>();
                if (scaler != null) refSize = scaler.referenceResolution;
                pivot = display.UICanvas.GetComponent<RectTransform>().pivot;
            }
            float panelHeight = panelWidth * refSize.y / refSize.x;
            VRRoomLayout.PlacePanelAnchor(panelAnchor.transform, panelWidth, panelHeight, pivot,
                VRRoomLayout.DefaultPanelDistanceMetres, VRRoomLayout.DefaultPanelBearingDegrees,
                VRRoomLayout.DefaultPanelCentreHeightMetres, VRRoomLayout.DefaultEyeHeightMetres);
            Box(VRRoomLayout.PanelBackingName, panelAnchor.transform, Vector3.zero, Vector3.one);
            AddPanelBar(panelAnchor.transform);
            for (int i = 0; i < VRRoomLayout.PanelCornerNames.Length; i++)
                AddPanelCorner(panelAnchor.transform, i);
            // Lock button: hides the panel's bar and corners and stops the tray being grabbed (its wall colliders).
            var panelHandles = new[] { VRRoomLayout.GrabBarName }.Concat(VRRoomLayout.PanelCornerNames)
                .Select(n => panelAnchor.transform.Find(n).gameObject).ToArray();
            var trayColliders = sandpitAnchor.GetComponentsInChildren<Collider>(true);
            var environmentLock = AddEnvironmentLockButton(panelAnchor.transform, panelHandles, trayColliders);
            VRRoomLayout.SizePanelExtras(panelAnchor.transform, panelWidth, panelHeight, pivot);

            var keyLight = VRRoomLayout.AddKeyLight();
            keyLight.lightmapBakeType = LightmapBakeType.Realtime;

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

            // Sand you can scoop, carry, pour and throw (hands and spade share it).
            var sandPhysics = rig.AddComponent<SandPhysics>();
            sandPhysics.SandboxVRCamera = vrCamera;
            sandPhysics.DepthSource = sculpt.DepthSource;
            sandPhysics.ClumpMaterial = SandMaterial(sandPhysics.SandColour);
            sculpt.Sand = sandPhysics;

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

            // Lock button: a small canvas of its own, so it needs its own poke and ray interaction.
            QuickActionsAPI.AddPokeCanvasInteraction(environmentLock);
            QuickActionsAPI.AddRayCanvasInteraction(environmentLock);

            // ------ Grab to move and resize ------
            // Panel, like Meta's OS windows: the bar under it moves it (always facing you, same apparent size),
            // the corners resize it about the bar (facing unchanged); both at once works. Hand or controller up
            // close, ray from a distance. Corners are hidden until hovered.
            var grabBar = panelAnchor.transform.Find(VRRoomLayout.GrabBarName).gameObject;
            AddPanelHandle(grabBar, panelAnchor.transform, grabBar.transform, centerEye.transform, corner: false);
            foreach (string cornerName in VRRoomLayout.PanelCornerNames)
                AddPanelHandle(panelAnchor.transform.Find(cornerName).gameObject, panelAnchor.transform, grabBar.transform,
                    centerEye.transform, corner: true);
            // Tray: grab it by any wall (the base has no collider, so sculpting inside isn't a grab). Two hands
            // resize. Stays level.
            QuickActionsAPI.AddGrabInteraction(sandpitAnchor);
            ConfigureGrabbables(sandpitAnchor, sandpitAnchor.transform, keepLevel: true);
            PinchOnlyNoSnapping(sandpitAnchor);
            Debug.Log("[VRSetup] Added panel move bar + resize corners, tray grab and the environment lock button");

            // Trowel and bucket: pinch (or close a fist round) them to pick them up. Not children of the tray, so it isn't part of the tray's grab;
            // it docks beside the tray at runtime.
            sculpt.Spade = AddSpade(sandPhysics);
            AddBucket(sandPhysics);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);

            // Put the VR scene first in the build.
            var scenes = EditorBuildSettings.scenes.Where(s => s.path != VRScene).ToList();
            scenes.Insert(0, new EditorBuildSettingsScene(new GUID(AssetDatabase.AssetPathToGUID(VRScene)), true));
            // Clear first: Unity skips the write when only an entry's GUID differs, which left a stale GUID before.
            EditorBuildSettings.scenes = new EditorBuildSettingsScene[0];
            EditorBuildSettings.scenes = scenes.ToArray();
        }

        // Grabbables the Quick Actions added: move `target`, never throw it, and resize with two hands within
        // [MinGrabScale, MaxGrabScale]. The default transformer would lock the scale. keepLevel stops tilting
        // (pitch and roll); otherwise only roll is stopped, so the panel can still be angled up or down.
        static void ConfigureGrabbables(GameObject go, Transform target, bool keepLevel)
        {
            foreach (var grabbable in go.GetComponents<Grabbable>())
            {
                grabbable.InjectOptionalTargetTransform(target);
                grabbable.InjectOptionalThrowWhenUnselected(false);

                var transformer = go.AddComponent<GrabFreeTransformer>();
                var scaleRange = new TransformerUtils.ConstrainedAxis
                {
                    ConstrainAxis = true,
                    AxisRange = new TransformerUtils.FloatRange { Min = MinGrabScale, Max = MaxGrabScale },
                };
                transformer.InjectOptionalScaleConstraints(new TransformerUtils.ScaleConstraints
                {
                    ConstraintsAreRelative = false,
                    XAxis = scaleRange, YAxis = scaleRange, ZAxis = scaleRange,
                });
                var locked = new TransformerUtils.ConstrainedAxis
                {
                    ConstrainAxis = true,
                    AxisRange = new TransformerUtils.FloatRange { Min = 0f, Max = 0f },
                };
                transformer.InjectOptionalRotationConstraints(new TransformerUtils.RotationConstraints
                {
                    XAxis = keepLevel ? locked : new TransformerUtils.ConstrainedAxis(),
                    YAxis = new TransformerUtils.ConstrainedAxis(),
                    ZAxis = locked,
                });
                grabbable.InjectOptionalOneGrabTransformer(transformer);
                grabbable.InjectOptionalTwoGrabTransformer(transformer);
                // At the scale limits, follow the hands again as soon as they reverse instead of
                // waiting for them to come back to where the limit was hit.
                var transformerSo = new SerializedObject(transformer);
                SetBool(transformerSo, true, "_resetScaleResponsivenessOnConstraintOvershoot");
                transformerSo.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(transformer);
                EditorUtility.SetDirty(grabbable);
            }
        }

        // One handle of the settings panel: grabbing it (hand or controller up close, ray from a distance) moves
        // the panel anchor. The bar moves it facing the user; a corner resizes it about its centre. One grab
        // point at a time, never thrown.
        static void AddPanelHandle(GameObject handle, Transform anchor, Transform bar, Transform head, bool corner)
        {
            QuickActionsAPI.AddGrabInteraction(handle);
            QuickActionsAPI.AddRayGrabInteraction(handle);
            PinchOnlyNoSnapping(handle);
            foreach (var grabbable in handle.GetComponents<Grabbable>())
            {
                grabbable.InjectOptionalTargetTransform(anchor);
                grabbable.InjectOptionalThrowWhenUnselected(false);
                var so = new SerializedObject(grabbable);
                var maxPoints = FindProperty(so, "_maxGrabPoints");
                if (maxPoints != null) maxPoints.intValue = 1;
                so.ApplyModifiedPropertiesWithoutUndo();

                ITransformer transformer;
                if (corner)
                {
                    var scale = handle.AddComponent<PanelCornerScaleTransformer>();
                    scale.Bar = bar;
                    transformer = scale;
                }
                else
                {
                    var move = handle.AddComponent<PanelMoveTransformer>();
                    move.Center = head;
                    transformer = move;
                }
                grabbable.InjectOptionalOneGrabTransformer(transformer);
                grabbable.InjectOptionalTwoGrabTransformer(transformer);
                EditorUtility.SetDirty((Object)transformer);
                EditorUtility.SetDirty(grabbable);
            }
            // Corners: hidden until the panel's handles are in use. Bar: faint until hovered.
            var reveal = handle.GetComponent<HoverReveal>();
            if (reveal == null) reveal = handle.AddComponent<HoverReveal>();
            reveal.Group = new[] { VRRoomLayout.GrabBarName }.Concat(VRRoomLayout.PanelCornerNames)
                .Select(n => anchor.Find(n)).Where(t => t != null).Select(t => t.gameObject).ToArray();
            if (!corner)
            {
                reveal.IdleAlpha = 0.3f;
                reveal.GroupAlpha = 0.5f;
                reveal.Colour = VRRoomLayout.DefaultGrabBarColour;
            }
            EditorUtility.SetDirty(reveal);
        }

        // The move bar: a box collider to grab, drawn as a flat pill (generated at runtime), faded by HoverReveal.
        static GameObject AddPanelBar(Transform anchor)
        {
            var go = Box(VRRoomLayout.GrabBarName, anchor, Vector3.zero, Vector3.one, keepCollider: true);
            UseHandleMaterial(go);
            go.AddComponent<RoundedBarMesh>();
            return go;
        }

        // Unlit alpha-blended material shared by the panel's handles, so they can fade. Saved as an asset so the
        // shader is kept in builds.
        static void UseHandleMaterial(GameObject go)
        {
            string matPath = VRMaterialsFolder + "/SettingsPanelHandle.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Sprites/Default"));
                AssetDatabase.CreateAsset(mat, matPath);
            }
            mat.color = Color.white;
            EditorUtility.SetDirty(mat);
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = mat;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        // A corner handle: a box collider to grab, drawn as a rounded L (generated at runtime) with an unlit
        // alpha-blended material so it can be shown faintly. The material asset keeps its shader in builds.
        static GameObject AddPanelCorner(Transform anchor, int index)
        {
            var go = Box(VRRoomLayout.PanelCornerNames[index], anchor, Vector3.zero, Vector3.one, keepCollider: true);
            UseHandleMaterial(go);
            var corner = go.AddComponent<RoundedCornerMesh>();
            float sx = (index % 2 == 0) ? -1f : 1f;      // matches VRRoomLayout.SizePanelExtras
            float sy = (index < 2) ? 1f : -1f;
            corner.ArmDirectionX = -sx;
            corner.ArmDirectionY = -sy;
            return go;
        }

        // Small world-space button beside the panel's move bar that locks the environment (tray and panel).
        static GameObject AddEnvironmentLockButton(Transform panelAnchor, GameObject[] panelHandles, Collider[] trayColliders)
        {
            const float unitsPerMetre = 1000f;
            var go = new GameObject(VRRoomLayout.EnvironmentLockName, typeof(RectTransform), typeof(Canvas),
                typeof(CanvasScaler), typeof(GraphicRaycaster));
            go.layer = LayerMask.NameToLayer("UI");
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            go.GetComponent<CanvasScaler>().dynamicPixelsPerUnit = 2f;
            var rect = go.GetComponent<RectTransform>();
            rect.SetParent(panelAnchor, false);
            rect.sizeDelta = VRRoomLayout.EnvironmentLockSizeMetres * unitsPerMetre;
            rect.localScale = Vector3.one / unitsPerMetre;
            rect.localRotation = Quaternion.identity;

            var buttonGo = new GameObject("Button", typeof(RectTransform), typeof(UnityEngine.UI.Image), typeof(UnityEngine.UI.Button));
            buttonGo.layer = go.layer;
            var buttonRect = buttonGo.GetComponent<RectTransform>();
            buttonRect.SetParent(rect, false);
            buttonRect.anchorMin = Vector2.zero;
            buttonRect.anchorMax = Vector2.one;
            buttonRect.offsetMin = buttonRect.offsetMax = Vector2.zero;
            var image = buttonGo.GetComponent<UnityEngine.UI.Image>();
            image.sprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");
            image.type = UnityEngine.UI.Image.Type.Sliced;
            image.color = EnvironmentLockButton.UnlockedColour;
            var button = buttonGo.GetComponent<UnityEngine.UI.Button>();
            button.targetGraphic = image;

            var labelGo = new GameObject("Label", typeof(RectTransform), typeof(UnityEngine.UI.Text));
            labelGo.layer = go.layer;
            var labelRect = labelGo.GetComponent<RectTransform>();
            labelRect.SetParent(buttonRect, false);
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = labelRect.offsetMax = Vector2.zero;
            var label = labelGo.GetComponent<UnityEngine.UI.Text>();
            label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            label.fontSize = 34;
            label.alignment = TextAnchor.MiddleCenter;
            label.color = new Color(0.1f, 0.1f, 0.12f);
            label.text = "Lock environment";
            label.raycastTarget = false;

            var lockButton = go.AddComponent<EnvironmentLockButton>();
            lockButton.Button = button;
            lockButton.Label = label;
            lockButton.Background = image;
            lockButton.HideWhenLocked = panelHandles;
            lockButton.DisableWhenLocked = trayColliders;
            return go;
        }

        // Hand grabs from the Quick Action accept a palm grab as well as a pinch, and snap the drawn hand onto the
        // grab point. A closed hand near a handle then grabbed by accident, a grab stayed held after the pinch
        // opened (the hand still counted as a palm grab), and the drawn hand stayed glued to the handle while
        // resizing. Pinch only, and the drawn hand follows the real one. Set by field name so this doesn't
        // depend on Interaction SDK enum types; anything not found is logged.
        static void PinchOnlyNoSnapping(GameObject root)
        {
            foreach (var behaviour in root.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (behaviour == null || behaviour.GetType().Name != "HandGrabInteractable") continue;
                var so = new SerializedObject(behaviour);
                var grabTypes = FindProperty(so, "_supportedGrabTypes");
                if (grabTypes != null) grabTypes.intValue = 1;   // GrabTypeFlags.Pinch
                var align = FindProperty(so, "_handAligment", "_handAlignment");
                if (align != null)
                {
                    int none = System.Array.IndexOf(align.enumNames, "None");
                    if (none >= 0) align.enumValueIndex = none;
                    else Debug.LogWarning("[VRSetup] HandAlignType has no None value on " + root.name);
                }
                so.ApplyModifiedPropertiesWithoutUndo();
                Debug.Log("[VRSetup] " + root.name + ": hand grab is pinch-only" + (align != null ? ", no hand snapping" : ""));
            }
        }

        static SerializedProperty FindProperty(SerializedObject so, params string[] names)
        {
            foreach (string name in names)
            {
                var property = so.FindProperty(name);
                if (property != null) return property;
            }
            Debug.LogWarning("[VRSetup] " + so.targetObject.GetType().Name + " has no field " + string.Join(" / ", names));
            return null;
        }

        static void SetBool(SerializedObject so, bool value, params string[] names)
        {
            var property = FindProperty(so, names);
            if (property != null) property.boolValue = value;
        }

        // A pot-plant hand trowel (about 30 cm): padded handle, collar, thin cranked neck and a slightly dished,
        // shield-shaped blade with a pointed tip. SpadeTool holds it in the fist and digs with the blade. Local +Y
        // runs up the handle; "SpadeBlade" is an invisible box the size of the blade, its hollow facing local +Z.
        static SpadeTool AddSpade(SandPhysics sand)
        {
            var spade = new GameObject("Spade");
            var grip = new Color(0.12f, 0.12f, 0.13f);
            var accent = new Color(0.98f, 0.78f, 0.1f);
            var steel = new Color(0.2f, 0.2f, 0.22f);
            // Cylinders are 2 units tall: a y scale of h/2 makes them h long. The handle sits 2 cm above the
            // blade's plane (the neck is cranked), so knuckles clear the sand.
            var handle = Box("SpadeGrip", spade.transform, new Vector3(0f, 0.1f, 0.02f), new Vector3(0.03f, 0.06f, 0.03f),
                keepCollider: true, colour: grip, shape: PrimitiveType.Cylinder);
            Box("SpadeCollar", spade.transform, new Vector3(0f, 0.034f, 0.02f), new Vector3(0.026f, 0.006f, 0.026f),
                colour: accent, shape: PrimitiveType.Cylinder);
            var neck = Box("SpadeShaft", spade.transform, new Vector3(0f, 0.012f, 0.01f), new Vector3(0.01f, 0.022f, 0.01f),
                keepCollider: true, colour: steel, shape: PrimitiveType.Cylinder);
            neck.transform.localRotation = Quaternion.Euler(26f, 0f, 0f);   // from the collar (2 cm up in Z) down to the blade
            // Blade: 9.5 cm wide, a flat middle and two wings tilted up 15 degrees, then a pointed tip.
            const float bladeTop = -0.01f, bladeLength = 0.1f, plate = 0.003f, middle = 0.06f, wing = 0.018f, tilt = 15f;
            const float bladeY = bladeTop - bladeLength * 0.5f;
            Box("SpadeBladeFloor", spade.transform, new Vector3(0f, bladeY, 0f), new Vector3(middle, bladeLength, plate), colour: steel);
            foreach (float side in new[] { -1f, 1f })
            {
                float rad = tilt * Mathf.Deg2Rad;
                var w = Box(side < 0 ? "SpadeBladeWingL" : "SpadeBladeWingR", spade.transform,
                    new Vector3(side * (middle * 0.5f + wing * 0.5f * Mathf.Cos(rad)), bladeY, wing * 0.5f * Mathf.Sin(rad)),
                    new Vector3(wing, bladeLength, plate), colour: steel);
                w.transform.localRotation = Quaternion.Euler(0f, -tilt * side, 0f);
            }
            // Pointed tip: a square turned 45 degrees under the blade's end (reaches ~4.6 cm past it).
            var tip = Box("SpadeBladeTip", spade.transform, new Vector3(0f, bladeTop - bladeLength, 0f),
                new Vector3(0.065f, 0.065f, plate), colour: steel);
            tip.transform.localRotation = Quaternion.Euler(0f, 0f, 45f);
            // What SpadeTool digs with: an invisible box the size of the blade.
            var blade = new GameObject("SpadeBlade");
            blade.transform.SetParent(spade.transform, false);
            blade.transform.localPosition = new Vector3(0f, bladeY - 0.02f, 0.006f);
            blade.transform.localScale = new Vector3(0.095f, bladeLength + 0.04f, 0.012f);

            MakeHoldable(spade);
            var tool = spade.AddComponent<SpadeTool>();
            tool.Sand = sand;
            tool.Blade = blade.transform;
            tool.GripColliders = new[] { handle.GetComponent<Collider>(), neck.GetComponent<Collider>() };
            tool.GripLocalPosition = handle.transform.localPosition;
            tool.Hands = Object.FindFirstObjectByType<HandSculpt>();
            // Upright beside the tray's right wall, tip just above the sand bed.
            tool.DockPosition = new Vector3(0.62f, 0.17f, -0.3f);
            tool.DockEuler = new Vector3(0f, 90f, 0f);
            PlaceAtDock(tool, sand);
            Debug.Log("[VRSetup] Added the trowel");
            return tool;
        }

        // A bucket of sand that never runs out (BucketTool): tip it to pour. Pick it up by the body.
        static BucketTool AddBucket(SandPhysics sand)
        {
            var bucket = new GameObject("Bucket");
            var plastic = new Color(0.2f, 0.55f, 0.85f);
            const float height = 0.14f, bottomRadius = 0.06f, topRadius = 0.075f, wall = 0.004f;
            const int sides = 14;
            Box("BucketBase", bucket.transform, new Vector3(0f, 0.003f, 0f), new Vector3(bottomRadius * 2f, 0.003f, bottomRadius * 2f),
                colour: plastic, shape: PrimitiveType.Cylinder);
            // Tapered wall: a ring of thin panels leaning out.
            float lean = Mathf.Atan2(topRadius - bottomRadius, height) * Mathf.Rad2Deg;
            float midRadius = (topRadius + bottomRadius) * 0.5f;
            float panelWidth = 2f * Mathf.PI * topRadius / sides * 1.08f;
            float slant = Mathf.Sqrt(height * height + (topRadius - bottomRadius) * (topRadius - bottomRadius));
            for (int i = 0; i < sides; i++)
            {
                float angle = i * 360f / sides;
                var panel = Box("BucketWall" + i, bucket.transform, Vector3.zero, new Vector3(panelWidth, slant, wall), colour: plastic);
                Quaternion around = Quaternion.Euler(0f, angle, 0f);
                panel.transform.localRotation = around * Quaternion.Euler(-lean, 0f, 0f);
                panel.transform.localPosition = around * new Vector3(0f, height * 0.5f, -midRadius);
            }
            // Sand inside, 1.5 cm under the rim, with the sand texture.
            var fill = Box("BucketSand", bucket.transform, new Vector3(0f, height - 0.015f, 0f),
                new Vector3(topRadius * 1.9f, 0.004f, topRadius * 1.9f), shape: PrimitiveType.Cylinder);
            fill.GetComponent<MeshRenderer>().sharedMaterial = sand.ClumpMaterial;
            // Handle (bail): an arch of short bars over the top.
            const int bailBars = 7;
            for (int i = 0; i < bailBars; i++)
            {
                float a = Mathf.PI * (i + 0.5f) / bailBars;
                var bar = Box("BucketBail" + i, bucket.transform,
                    new Vector3(Mathf.Cos(a) * topRadius, height + Mathf.Sin(a) * topRadius * 0.8f, 0f),
                    new Vector3(0.006f, Mathf.PI * topRadius / bailBars * 1.1f, 0.006f), colour: new Color(0.75f, 0.75f, 0.78f));
                bar.transform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(Mathf.Sin(a) * 0.8f, Mathf.Cos(a)) * Mathf.Rad2Deg);
            }
            // Where you grab it: the whole body.
            var gripGo = new GameObject("BucketGrip");
            gripGo.transform.SetParent(bucket.transform, false);
            var grip = gripGo.AddComponent<BoxCollider>();
            grip.center = new Vector3(0f, height * 0.5f, 0f);
            grip.size = new Vector3(topRadius * 2f, height, topRadius * 2f);
            var mouth = new GameObject("BucketMouth");
            mouth.transform.SetParent(bucket.transform, false);
            mouth.transform.localPosition = new Vector3(0f, height, 0f);

            MakeHoldable(bucket);
            var tool = bucket.AddComponent<BucketTool>();
            tool.Sand = sand;
            tool.Mouth = mouth.transform;
            tool.RimRadiusMetres = topRadius;
            tool.GripColliders = new Collider[] { grip };
            tool.Hands = Object.FindFirstObjectByType<HandSculpt>();
            // Beside the tray's left wall, standing level with the sand bed.
            tool.DockPosition = new Vector3(-0.64f, 0f, -0.3f);
            tool.DockEuler = Vector3.zero;
            PlaceAtDock(tool, sand);
            Debug.Log("[VRSetup] Added the sand bucket");
            return tool;
        }

        // Pinch grab (Interaction SDK), moved freely, never thrown or scaled. HeldTool keeps it in the hand.
        static void MakeHoldable(GameObject go)
        {
            QuickActionsAPI.AddGrabInteraction(go);
            PinchOnlyNoSnapping(go);
            var body = go.GetComponent<Rigidbody>();
            if (body == null) body = go.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;
            var locked = new TransformerUtils.ConstrainedAxis
            {
                ConstrainAxis = true,
                AxisRange = new TransformerUtils.FloatRange { Min = 1f, Max = 1f },
            };
            foreach (var grabbable in go.GetComponents<Grabbable>())
            {
                grabbable.InjectOptionalTargetTransform(go.transform);
                grabbable.InjectOptionalThrowWhenUnselected(false);
                var transformer = go.AddComponent<GrabFreeTransformer>();
                transformer.InjectOptionalScaleConstraints(new TransformerUtils.ScaleConstraints
                {
                    ConstraintsAreRelative = false,
                    XAxis = locked, YAxis = locked, ZAxis = locked,
                });
                grabbable.InjectOptionalOneGrabTransformer(transformer);
                grabbable.InjectOptionalTwoGrabTransformer(transformer);
                EditorUtility.SetDirty(transformer);
                EditorUtility.SetDirty(grabbable);
            }
        }

        // Placed at runtime beside the tray; start roughly there.
        static void PlaceAtDock(HeldTool tool, SandPhysics sand)
        {
            if (sand.SandboxVRCamera == null || sand.SandboxVRCamera.Placement == null) return;
            var tray = sand.SandboxVRCamera.Placement;
            tool.transform.SetPositionAndRotation(tray.TransformPoint(tool.DockPosition), tray.rotation * Quaternion.Euler(tool.DockEuler));
        }

        // Material for carried and thrown sand, saved as an asset so its shader is kept in builds.
        static Material SandMaterial(Color colour)
        {
            if (!AssetDatabase.IsValidFolder(VRMaterialsFolder))
                AssetDatabase.CreateFolder("Assets/Sandbox/Materials", "VR");
            string matPath = VRMaterialsFolder + "/SandClump.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Standard"));
                AssetDatabase.CreateAsset(mat, matPath);
            }
            // The tray's sand texture (also put on at runtime by SandPhysics); plain sand colour if it's missing.
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Sandbox/Resources/SandLook/SandAlbedo.png");
            mat.mainTexture = texture;
            mat.mainTextureScale = new Vector2(1.5f, 0.75f);
            mat.color = texture != null ? Color.white : colour;
            mat.SetFloat("_Glossiness", 0.05f);
            EditorUtility.SetDirty(mat);
            return mat;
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

        // Cube with a Standard material saved as an asset, so the scene keeps the reference. Existing material
        // assets are updated in place each run. Only boxes meant to be grabbed keep their collider.
        static GameObject Box(string name, Transform parent, Vector3 localPos, Vector3 localScale,
            bool keepCollider = false, Color? colour = null, PrimitiveType shape = PrimitiveType.Cube)
        {
            var go = GameObject.CreatePrimitive(shape);
            go.name = name;
            if (!keepCollider) Object.DestroyImmediate(go.GetComponent<Collider>());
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
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            VRRoomLayout.Colour(go, colour ?? VRRoomLayout.DefaultBoxColour, VRRoomLayout.DefaultBoxFill);
            EditorUtility.SetDirty(mat);
            return go;
        }
    }
}
