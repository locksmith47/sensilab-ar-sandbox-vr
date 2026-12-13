//
//  RoomDimmer.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using UnityEngine;

namespace ARSandbox
{
    // Dims everything around the sand for a mode whose sand glows: the headset's view of the real room (the
    // passthrough), and the tray and tools, which would look lit up in a dark room. Fades both ways. The sand's
    // own drawing and the panel stay as bright as they were. Set(1) puts it all back.
    public class RoomDimmer : MonoBehaviour
    {
        public static RoomDimmer Instance { get; private set; }

        // Where it is now, 1 = as usual.
        public float Level { get; private set; }
        public bool HasPassthrough { get { return passthrough != null; } }

        private const float FadePerSecond = 1f;
        // The tray keeps at least this much, so its edges can be seen.
        private const float TrayFloor = 0.2f;

        private float target = 1f;
        private OVRPassthroughLayer passthrough;
        private float passthroughUsual = 1f;
        private Light keyLight;
        private float keyLightUsual = 1f;
        private Material tray;
        private Color trayFillUsual;

        public static void Set(float light)
        {
            if (Instance == null)
            {
                if (light >= 1f) return;
                Instance = new GameObject("RoomDimmer").AddComponent<RoomDimmer>();
                Instance.Level = 1f;
            }
            Instance.target = Mathf.Clamp01(light);
            if (Instance.Level >= 1f) Instance.FindParts();
        }

        // Found, and their usual values read, only while nothing is dimmed.
        private void FindParts()
        {
            if (passthrough == null)
            {
                passthrough = FindFirstObjectByType<OVRPassthroughLayer>(FindObjectsInactive.Include);
                if (passthrough != null) passthroughUsual = passthrough.textureOpacity;
            }
            if (keyLight == null)
            {
                var go = GameObject.Find(VRRoomLayout.KeyLightName);
                keyLight = go != null ? go.GetComponent<Light>() : null;
                if (keyLight != null) keyLightUsual = keyLight.intensity;
            }
            if (tray == null)
            {
                var rounded = FindFirstObjectByType<RoundedTrayMesh>();
                tray = rounded != null ? rounded.TrayMaterial : null;
                if (tray != null) trayFillUsual = tray.GetColor("_EmissionColor");
            }
        }

        private void Update()
        {
            if (Mathf.Approximately(Level, target)) return;
            Level = Mathf.MoveTowards(Level, target, FadePerSecond * Time.deltaTime);
            Apply();
        }

        private void Apply()
        {
            if (passthrough != null) passthrough.textureOpacity = passthroughUsual * Level;
            float near = Mathf.Max(Level, TrayFloor);
            if (keyLight != null) keyLight.intensity = keyLightUsual * near;
            if (tray != null) tray.SetColor("_EmissionColor", trayFillUsual * near);
        }

        private void OnDestroy()
        {
            Level = 1f;
            Apply();
            if (Instance == this) Instance = null;
        }
    }
}
