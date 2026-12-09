// SandToggleButton.cs
// Sand button on the left of the settings panel's move bar (the lock button is on the right). Switches between
// plain sand (no map over it) and the map over the sand. Made at runtime by VRRoomLayout as a copy of the lock button, so
// the scene doesn't change.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).

using UnityEngine;
using UnityEngine.UI;

namespace ARSandbox
{
    public class SandToggleButton : MonoBehaviour
    {
        public Button Button;
        public Text Label;
        public Image Background;

        public static readonly Color OnColour = new Color(0.93f, 0.84f, 0.62f);   // sand
        public static readonly Color OffColour = new Color(0.92f, 0.92f, 0.94f);

        private SandboxVRCamera vrCamera;

        private void Start()
        {
            if (Button == null) Button = GetComponentInChildren<Button>(true);
            if (Label == null) Label = GetComponentInChildren<Text>(true);
            if (Background == null && Button != null) Background = Button.targetGraphic as Image;
            if (Button != null)
            {
                Button.onClick = new Button.ButtonClickedEvent();
                Button.onClick.AddListener(Toggle);
            }
            Refresh();
        }

        private SandboxVRCamera VRCam
        {
            get
            {
                if (vrCamera == null) vrCamera = FindFirstObjectByType<SandboxVRCamera>(FindObjectsInactive.Include);
                return vrCamera;
            }
        }

        public void Toggle()
        {
            if (VRCam == null) return;
            VRCam.SetSandOnly(!VRCam.SandOnly);
            Refresh();
            // The Map Over Sand slider is only usable with the map showing.
            var settings = FindFirstObjectByType<UI_SandLookSettings>(FindObjectsInactive.Include);
            if (settings != null) settings.Refresh();
        }

        private void Refresh()
        {
            bool on = VRCam != null && VRCam.SandOnly;
            if (Label != null) Label.text = on ? "Sand only" : "Map on sand";
            if (Background != null) Background.color = on ? OnColour : OffColour;
        }
    }
}
