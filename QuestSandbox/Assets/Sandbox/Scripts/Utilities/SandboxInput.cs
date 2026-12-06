//  SandboxInput.cs
//  Keyboard and mouse reads that work with either input backend. Quest (Android) builds use the
//  Input System package only; the old UnityEngine.Input class throws when the legacy backend is off.

using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
#endif

namespace ARSandbox
{
    public static class SandboxInput
    {
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
        static KeyControl KeyFor(KeyCode code)
        {
            if (Keyboard.current == null) return null;
            switch (code)
            {
                case KeyCode.Return: return Keyboard.current.enterKey;
                case KeyCode.Equals: return Keyboard.current.equalsKey;
                default:
                    if (code >= KeyCode.A && code <= KeyCode.Z) return Keyboard.current[Key.A + (code - KeyCode.A)];
                    return null;
            }
        }
        static KeyControl KeyFor(string name)
        {
            if (name == "=") return KeyFor(KeyCode.Equals);
            if (name.Length == 1 && name[0] >= 'a' && name[0] <= 'z') return KeyFor(KeyCode.A + (name[0] - 'a'));
            return null;
        }
        static ButtonControl MouseButton(int button)
        {
            if (Mouse.current == null) return null;
            return button == 0 ? Mouse.current.leftButton : button == 1 ? Mouse.current.rightButton : Mouse.current.middleButton;
        }

        public static bool GetKey(string name) { var k = KeyFor(name); return k != null && k.isPressed; }
        public static bool GetKeyDown(string name) { var k = KeyFor(name); return k != null && k.wasPressedThisFrame; }
        public static bool GetKeyDown(KeyCode code) { var k = KeyFor(code); return k != null && k.wasPressedThisFrame; }
        public static bool GetMouseButton(int b) { var m = MouseButton(b); return m != null && m.isPressed; }
        public static bool GetMouseButtonDown(int b) { var m = MouseButton(b); return m != null && m.wasPressedThisFrame; }
        public static bool GetMouseButtonUp(int b) { var m = MouseButton(b); return m != null && m.wasReleasedThisFrame; }
        public static Vector3 mousePosition { get { return Mouse.current != null ? (Vector3)Mouse.current.position.ReadValue() : Vector3.zero; } }
#else
        public static bool GetKey(string name) { return Input.GetKey(name); }
        public static bool GetKeyDown(string name) { return Input.GetKeyDown(name); }
        public static bool GetKeyDown(KeyCode code) { return Input.GetKeyDown(code); }
        public static bool GetMouseButton(int b) { return Input.GetMouseButton(b); }
        public static bool GetMouseButtonDown(int b) { return Input.GetMouseButtonDown(b); }
        public static bool GetMouseButtonUp(int b) { return Input.GetMouseButtonUp(b); }
        public static Vector3 mousePosition { get { return Input.mousePosition; } }
#endif
    }
}
