// TrayLockButton.cs
// Button beside the settings panel's grab bar that locks the sandbox tray in place: while locked, the tray's
// grab handles are hidden, so the tray can't be moved or resized by accident. Remembered between sessions.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).

using UnityEngine;
using UnityEngine.UI;

namespace ARSandbox
{
    public class TrayLockButton : MonoBehaviour
    {
        public Button Button;
        public Text Label;
        public Image Background;
        // The tray's grab handles.
        public GameObject[] Handles;
        public bool LockedByDefault = false;

        public static readonly Color UnlockedColour = new Color(0.92f, 0.92f, 0.94f);
        public static readonly Color LockedColour = new Color(1f, 0.82f, 0.45f);
        private const string SaveKey = "VRRoomLayout/TrayLocked";

        public bool Locked { get; private set; }

        private void Start()
        {
            Locked = PlayerPrefs.GetInt(SaveKey, LockedByDefault ? 1 : 0) == 1;
            if (Button != null) Button.onClick.AddListener(Toggle);
            Refresh();
        }

        public void Toggle()
        {
            Locked = !Locked;
            PlayerPrefs.SetInt(SaveKey, Locked ? 1 : 0);
            PlayerPrefs.Save();
            Refresh();
        }

        private void Refresh()
        {
            if (Handles != null)
                foreach (GameObject handle in Handles)
                    if (handle != null) handle.SetActive(!Locked);
            if (Label != null) Label.text = Locked ? "Sandbox locked" : "Lock sandbox";
            if (Background != null) Background.color = Locked ? LockedColour : UnlockedColour;
        }
    }
}
