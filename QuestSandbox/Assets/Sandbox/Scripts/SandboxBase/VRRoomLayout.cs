// VRRoomLayout.cs
// Lays out the VR room at startup: settings panel size and placement, the grab bar under it, the colours of
// the tray and panel backing, and a key light for them. Values come from the defaults below, so changing them
// here (and pulling) is enough; Sandbox > Set Up VR only needs rerunning when the scene's objects change.
// Where the user last left the panel and tray (moved or resized by grabbing) is saved and restored.
// Added at runtime by SecondDisplayHandler when it uses the world-space panel.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).

using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;

namespace ARSandbox
{
    public class VRRoomLayout : MonoBehaviour
    {
        // Settings panel, relative to a standing user at the floor origin looking along +Z.
        // The panel shows a 1920 x 1080 UI, so its size in view decides how sharp it looks.
        public const float DefaultPanelWidthMetres = 1.35f;
        public const float DefaultPanelDistanceMetres = 1.1f;    // horizontal, from the user's standing spot
        public const float DefaultPanelBearingDegrees = 63f;     // clockwise from straight ahead; clears the tray
        public const float DefaultPanelCentreHeightMetres = 1.4f;
        public const float DefaultEyeHeightMetres = 1.6f;        // the panel is turned to face this point

        // Names of the objects VRSetup builds.
        public const string PanelBackingName = "SettingsPanelBacking";
        public const string GrabBarName = "SettingsPanelGrabBar";
        public const string KeyLightName = "VRKeyLight";
        // Corner handles that resize the panel: top left, top right, bottom left, bottom right.
        public static readonly string[] PanelCornerNames =
        {
            "SettingsPanelCornerTL", "SettingsPanelCornerTR", "SettingsPanelCornerBL", "SettingsPanelCornerBR",
        };
        public const string EnvironmentLockName = "EnvironmentLockCanvas";
        public const string SandToggleName = "SandToggleCanvas";
        // Size of the lock button's canvas in metres (at panel scale 1).
        // Grab hit areas, as multiples of the handle's drawn size (x, y, depth), so they're easy to hit by hand
        // or ray without changing the shapes. Corners stay small enough not to cover the panel's buttons much.
        public static readonly Vector3 BarHitScale = new Vector3(1.15f, 3f, 3f);
        public static readonly Vector3 CornerHitScale = new Vector3(1.4f, 1.4f, 4f);
        public static readonly Vector2 EnvironmentLockSizeMetres = new Vector2(0.34f, 0.07f);
        public static readonly string[] BoxNames =
        {
            "SandpitBase", "SandpitWallLeft", "SandpitWallRight", "SandpitWallFront", "SandpitWallBack", PanelBackingName,
        };

        // Light grey (sRGB). Dark grey with no ambient light read as pure black in passthrough.
        public static readonly Color DefaultBoxColour = new Color(0.62f, 0.62f, 0.64f);
        public static readonly Color DefaultGrabBarColour = new Color(0.85f, 0.85f, 0.88f);
        // Share of the box colour added as emission, so faces the key light misses still read as grey.
        public const float DefaultBoxFill = 0.6f;
        public static readonly Vector3 DefaultKeyLightEuler = new Vector3(50f, 20f, 0f);

        public float PanelWidthMetres = DefaultPanelWidthMetres;
        public float PanelDistanceMetres = DefaultPanelDistanceMetres;
        public float PanelBearingDegrees = DefaultPanelBearingDegrees;
        public float PanelCentreHeightMetres = DefaultPanelCentreHeightMetres;
        public float EyeHeightMetres = DefaultEyeHeightMetres;
        public Color BoxColour = DefaultBoxColour;
        public Color GrabBarColour = DefaultGrabBarColour;
        public float BoxFill = DefaultBoxFill;

        // Restore the panel and tray where the user last left them.
        public bool RememberLayout = true;

        // Saved layouts are keyed on the defaults, so changing a default in code starts fresh.
        private string SaveKey => "VRRoomLayout/" + PanelWidthMetres + "/" + PanelDistanceMetres + "/" +
                                  PanelBearingDegrees + "/" + PanelCentreHeightMetres + "/";

        private Transform panelAnchor;
        private Transform trayAnchor;
        // Default poses (relative to a user standing at the floor origin), kept to re-place things near the head.
        private Vector3 panelDefaultPos, trayDefaultPos;
        private Quaternion panelDefaultRot = Quaternion.identity, trayDefaultRot = Quaternion.identity;
        private bool haveDefaults;

        // Called by SecondDisplayHandler before it sizes the canvas.
        public void Apply(SecondDisplayHandler display)
        {
            display.PanelWidthMetres = PanelWidthMetres;
            panelAnchor = display.PanelAnchor;
            var vrCamera = FindFirstObjectByType<SandboxVRCamera>();
            trayAnchor = vrCamera != null ? vrCamera.Placement : null;

            Vector2 refSize = new Vector2(1920, 1080);
            Vector2 pivot = new Vector2(0.5f, 0.5f);
            if (display.UICanvas != null)
            {
                var scaler = display.UICanvas.GetComponent<CanvasScaler>();
                if (scaler != null) refSize = scaler.referenceResolution;
                pivot = display.UICanvas.GetComponent<RectTransform>().pivot;
            }
            float width = PanelWidthMetres;
            float height = width * refSize.y / refSize.x;

            if (panelAnchor != null)
            {
                panelAnchor.localScale = Vector3.one;
                PlacePanelAnchor(panelAnchor, width, height, pivot,
                    PanelDistanceMetres, PanelBearingDegrees, PanelCentreHeightMetres, EyeHeightMetres);
                SizePanelExtras(panelAnchor, width, height, pivot);
            }
            if (panelAnchor != null) { panelDefaultPos = panelAnchor.position; panelDefaultRot = panelAnchor.rotation; }
            if (trayAnchor != null) { trayDefaultPos = trayAnchor.position; trayDefaultRot = trayAnchor.rotation; }
            haveDefaults = true;
            if (RememberLayout)
            {
                Restore(panelAnchor, "panel");
                Restore(trayAnchor, "tray");
            }

            foreach (string name in BoxNames) Colour(GameObject.Find(name), BoxColour, BoxFill);
            if (trayAnchor != null) RoundTray(trayAnchor);
            if (panelAnchor != null)
            {
            }
            if (GameObject.Find(KeyLightName) == null) AddKeyLight();
        }

        // Puts the panel centre `distance` from the user at `bearing`, turned to face their eyes (so it tilts back
        // slightly). The anchor is the canvas pivot, so it is offset when the pivot isn't centred. A world-space
        // canvas faces along -forward, so forward points away from the user.
        public static void PlacePanelAnchor(Transform anchor, float width, float height, Vector2 pivot,
            float distance, float bearingDegrees, float centreHeight, float eyeHeight)
        {
            float bearing = bearingDegrees * Mathf.Deg2Rad;
            var centre = new Vector3(Mathf.Sin(bearing) * distance, centreHeight, Mathf.Cos(bearing) * distance);
            var eye = new Vector3(0f, eyeHeight, 0f);
            anchor.rotation = Quaternion.LookRotation(centre - eye, Vector3.up);
            var pivotOffset = new Vector3((pivot.x - 0.5f) * width, (pivot.y - 0.5f) * height, 0f);
            anchor.position = centre + anchor.rotation * pivotOffset;
        }

        // Backing box just behind the canvas and the grab bar just under it, both centred on the canvas.
        public static void SizePanelExtras(Transform anchor, float width, float height, Vector2 pivot)
        {
            var centre = new Vector3((0.5f - pivot.x) * width, (0.5f - pivot.y) * height, 0f);
            Transform backing = anchor.Find(PanelBackingName);
            if (backing != null)
            {
                backing.localPosition = centre + new Vector3(0f, 0f, 0.02f);
                backing.localScale = new Vector3(width + 0.06f, height + 0.06f, 0.03f);
            }
            Transform bar = anchor.Find(GrabBarName);
            float barWidth = Mathf.Min(0.5f, width * 0.4f);
            float barY = -height / 2f - 0.08f;
            if (bar != null)
            {
                bar.localPosition = centre + new Vector3(0f, barY, 0.01f);
                bar.localScale = new Vector3(barWidth, 0.035f, 0.035f);
                SetHitArea(bar, BarHitScale);
            }
            // Rounded L corners just outside the backing's corners: big enough to hit with a ray (see HoverReveal).
            for (int i = 0; i < PanelCornerNames.Length; i++)
            {
                Transform corner = anchor.Find(PanelCornerNames[i]);
                if (corner == null) continue;
                float sx = (i % 2 == 0) ? -1f : 1f;
                float sy = (i < 2) ? 1f : -1f;
                corner.localPosition = centre + new Vector3(sx * (width / 2f + 0.06f), sy * (height / 2f + 0.06f), 0.01f);
                corner.localScale = new Vector3(0.12f, 0.12f, 0.03f);
                SetHitArea(corner, CornerHitScale);
            }
            // Lock button to the right of the bar, sand button to the left.
            Transform lockCanvas = anchor.Find(EnvironmentLockName);
            if (lockCanvas != null)
            {
                lockCanvas.localPosition = centre + new Vector3(barWidth / 2f + 0.06f + EnvironmentLockSizeMetres.x / 2f, barY, -0.005f);
                lockCanvas.localRotation = Quaternion.identity;
            }
            Transform sandCanvas = anchor.Find(SandToggleName);
            if (sandCanvas == null && lockCanvas != null && Application.isPlaying) sandCanvas = MakeSandToggle(anchor, lockCanvas);
            if (sandCanvas != null)
            {
                sandCanvas.localPosition = centre + new Vector3(-(barWidth / 2f + 0.06f + EnvironmentLockSizeMetres.x / 2f), barY, -0.005f);
                sandCanvas.localRotation = Quaternion.identity;
                sandCanvas.localScale = lockCanvas != null ? lockCanvas.localScale : sandCanvas.localScale;
            }
        }

        // The "Show sand" button: a copy of the lock button with its own behaviour.
        private static Transform MakeSandToggle(Transform anchor, Transform lockCanvas)
        {
            GameObject copy = Instantiate(lockCanvas.gameObject, anchor, false);
            copy.name = SandToggleName;
            var lockButton = copy.GetComponent<EnvironmentLockButton>();
            if (lockButton != null) DestroyImmediate(lockButton);
            copy.AddComponent<SandToggleButton>();
            copy.SetActive(true);
            return copy.transform;
        }

        // Replaces the tray's square boxes with one rounded mesh (the boxes keep their colliders for grabbing).
        private static void RoundTray(Transform tray)
        {
            var rounded = tray.GetComponent<RoundedTrayMesh>();
            if (rounded == null) rounded = tray.gameObject.AddComponent<RoundedTrayMesh>();
            if (!rounded.MeasureFromBoxes()) return;
            Transform wall = tray.Find("SandpitWallLeft");
            var wallRenderer = wall != null ? wall.GetComponent<Renderer>() : null;
            if (wallRenderer == null) return;
            rounded.Build(wallRenderer.material);
        }

        private static void SetHitArea(Transform handle, Vector3 scale)
        {
            var box = handle.GetComponent<BoxCollider>();
            if (box == null) return;
            box.center = Vector3.zero;
            box.size = scale;
        }

        // The source scene's only light is aimed for the projector setup, and with no baked ambient the boxes'
        // tops and sides came out black. This one shines down and away from the user, only on the Default layer
        // (tray, backing, grab bar), so simulation layers and UI are untouched. Forced per-pixel because the
        // Android quality level allows one pixel light.
        public static Light AddKeyLight()
        {
            var go = new GameObject(KeyLightName);
            go.transform.rotation = Quaternion.Euler(DefaultKeyLightEuler);
            var light = go.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = Color.white;
            light.intensity = 1f;
            light.shadows = LightShadows.None;
            light.renderMode = LightRenderMode.ForcePixel;
            light.cullingMask = LayerMask.GetMask("Default");
            return light;
        }

        // Standard-shader colour plus an emission fill. At runtime this edits an instance of the material.
        public static void Colour(GameObject go, Color colour, float fill)
        {
            if (go == null) return;
            var renderer = go.GetComponent<Renderer>();
            if (renderer == null) return;
            Material mat = Application.isPlaying ? renderer.material : renderer.sharedMaterial;
            if (mat == null) return;
            mat.color = colour;
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", colour * fill);
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        }

        // ------ Keeping the tray and panel within reach ------
        // The layout is in floor-origin room coordinates, but the headset's origin isn't always where that assumes
        // (standalone Quest can start with a different floor or origin than Link, and a saved layout can come from
        // another origin), which left the tray and panel under the floor. Once the head is tracked, anything out
        // of reach of the head is put back in front of the user, at the default spot relative to their head. This
        // runs again when the headset's tracking origin changes (recentring, boundary changes).
        private readonly List<XRInputSubsystem> inputSubsystems = new List<XRInputSubsystem>();
        private bool recheckQueued;

        private IEnumerator Start()
        {
            float giveUp = Time.realtimeSinceStartup + 5f;
            while (Time.realtimeSinceStartup < giveUp && !HeadTracked()) yield return null;
            // A few frames for the camera to take the tracked pose.
            for (int i = 0; i < 3; i++) yield return null;
            // No headset (editor without XR, automated checks): leave the layout alone.
            if (!HeadTracked()) yield break;
            KeepInReach("start");
            SubsystemManager.GetSubsystems(inputSubsystems);
            foreach (var input in inputSubsystems) input.trackingOriginUpdated += OnTrackingOriginUpdated;
        }

        private void OnDestroy()
        {
            foreach (var input in inputSubsystems) if (input != null) input.trackingOriginUpdated -= OnTrackingOriginUpdated;
        }

        private void OnTrackingOriginUpdated(XRInputSubsystem input)
        {
            if (!recheckQueued && isActiveAndEnabled) StartCoroutine(RecheckSoon());
        }

        private IEnumerator RecheckSoon()
        {
            recheckQueued = true;
            for (int i = 0; i < 3; i++) yield return null;
            recheckQueued = false;
            if (HeadTracked()) KeepInReach("tracking origin changed");
        }

        private static bool HeadTracked()
        {
            if (Camera.main == null) return false;
            InputDevice head = InputDevices.GetDeviceAtXRNode(XRNode.Head);
            bool tracked;
            return head.isValid && head.TryGetFeatureValue(CommonUsages.isTracked, out tracked) && tracked;
        }

        // Tray top between 1.5 m below the eyes and level with them, panel centre within about a metre of eye
        // height, both within a few metres sideways.
        private static bool InReach(Transform t, Vector3 eye, float below, float above, float across)
        {
            if (t == null) return true;
            Vector3 d = t.position - eye;
            if (float.IsNaN(d.x) || float.IsNaN(d.y) || float.IsNaN(d.z)) return false;
            return d.y > -below && d.y < above && new Vector2(d.x, d.z).magnitude < across;
        }

        public void KeepInReach(string why)
        {
            if (!haveDefaults || Camera.main == null) return;
            Transform head = Camera.main.transform;
            Vector3 eye = head.position;
            bool trayOk = InReach(trayAnchor, eye, 1.5f, 0.1f, 3f);
            bool panelOk = InReach(panelAnchor, eye, 1.2f, 0.8f, 4f);
            if (trayOk && panelOk) return;
            Debug.Log("[VRRoomLayout] Tray/panel out of reach (" + why + "; eye at " + eye.ToString("F2") + ", tray at " +
                      (trayAnchor != null ? trayAnchor.position.ToString("F2") : "-") + ", panel at " +
                      (panelAnchor != null ? panelAnchor.position.ToString("F2") : "-") + "): placing them in front of you.");
            // The default layout's frame: a user at the origin with eyes at EyeHeightMetres looking along +Z.
            // Moved so that user stands where the head is, facing the way it faces.
            Vector3 forward = Vector3.ProjectOnPlane(head.forward, Vector3.up);
            if (forward.sqrMagnitude < 1e-4f) forward = Vector3.ProjectOnPlane(head.up, Vector3.up);
            if (forward.sqrMagnitude < 1e-4f) forward = Vector3.forward;
            Quaternion yaw = Quaternion.LookRotation(forward.normalized, Vector3.up);
            Vector3 origin = new Vector3(eye.x, eye.y - EyeHeightMetres, eye.z);
            // Both move together, so the panel stays beside the tray.
            if (trayAnchor != null) trayAnchor.SetPositionAndRotation(origin + yaw * trayDefaultPos, yaw * trayDefaultRot);
            if (panelAnchor != null) panelAnchor.SetPositionAndRotation(origin + yaw * panelDefaultPos, yaw * panelDefaultRot);
            Save();
        }

        // ------ Remembering where the user left things ------
        private void OnApplicationPause(bool paused)
        {
            if (paused) Save();
        }

        private void OnApplicationQuit()
        {
            Save();
        }

        private void OnDisable()
        {
            Save();
        }

        private void Save()
        {
            if (!RememberLayout) return;
            Save(panelAnchor, "panel");
            Save(trayAnchor, "tray");
            PlayerPrefs.Save();
        }

        private void Save(Transform t, string name)
        {
            if (t == null) return;
            var p = t.position;
            var r = t.rotation;
            PlayerPrefs.SetString(SaveKey + name, string.Join(",",
                F(p.x), F(p.y), F(p.z), F(r.x), F(r.y), F(r.z), F(r.w), F(t.localScale.x)));
        }

        private void Restore(Transform t, string name)
        {
            if (t == null) return;
            string saved = PlayerPrefs.GetString(SaveKey + name, "");
            string[] v = saved.Split(',');
            if (v.Length != 8) return;
            var f = new float[8];
            for (int i = 0; i < 8; i++)
            {
                if (!float.TryParse(v[i], System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out f[i])) return;
            }
            t.SetPositionAndRotation(new Vector3(f[0], f[1], f[2]), new Quaternion(f[3], f[4], f[5], f[6]));
            float scale = Mathf.Clamp(f[7], 0.5f, 2f);
            t.localScale = new Vector3(scale, scale, scale);
        }

        private static string F(float x)
        {
            return x.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        }

        // Forget the saved layout and go back to the defaults on next start (also from the component's menu).
        [ContextMenu("Reset saved layout")]
        public void ResetSavedLayout()
        {
            PlayerPrefs.DeleteKey(SaveKey + "panel");
            PlayerPrefs.DeleteKey(SaveKey + "tray");
            PlayerPrefs.Save();
        }
    }
}
