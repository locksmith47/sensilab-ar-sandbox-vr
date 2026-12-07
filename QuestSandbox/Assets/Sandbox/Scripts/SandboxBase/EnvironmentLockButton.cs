// EnvironmentLockButton.cs
// Button beside the settings panel's move bar that locks the environment in place: while locked, the sandbox
// tray can't be grabbed (its grab colliders are off) and the panel's move bar and corner handles are hidden.
// Remembered between sessions.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).

using UnityEngine;
using UnityEngine.UI;

namespace ARSandbox
{
    public class EnvironmentLockButton : MonoBehaviour
    {
        public Button Button;
        public Text Label;
        public Image Background;
        // Hidden while locked (the panel's move bar and corner handles).
        public GameObject[] HideWhenLocked;
        // Turned off while locked (the colliders the tray is grabbed by).
        public Collider[] DisableWhenLocked;
        public bool LockedByDefault = false;

        public static readonly Color UnlockedColour = new Color(0.92f, 0.92f, 0.94f);
        public static readonly Color LockedColour = new Color(1f, 0.82f, 0.45f);
        private const string SaveKey = "VRRoomLayout/EnvironmentLocked";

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
            if (HideWhenLocked != null)
                foreach (GameObject go in HideWhenLocked)
                    if (go != null) go.SetActive(!Locked);
            if (DisableWhenLocked != null)
                foreach (Collider c in DisableWhenLocked)
                    if (c != null) c.enabled = !Locked;
            if (Label != null) Label.text = Locked ? "Environment locked" : "Lock environment";
            if (Background != null) Background.color = Locked ? LockedColour : UnlockedColour;
        }
    }
}
