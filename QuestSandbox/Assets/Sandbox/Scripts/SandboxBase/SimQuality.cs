// SimQuality.cs
// "Half resolution" on Settings > General: draws the sand with half the points each way (a quarter of the
// vertices, in the headset and in every off-screen sandbox camera) and runs the fire, wind and geology
// simulations on half-size textures. For Quest GPU headroom. Saved in PlayerPrefs; switching it restarts the
// running simulation.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).

using UnityEngine;

namespace ARSandbox
{
    public static class SimQuality
    {
        private const string Key = "SimQuality/HalfResolution";
        private static bool loaded;
        private static bool half;

        public static bool HalfResolution
        {
            get
            {
                if (!loaded)
                {
                    half = PlayerPrefs.GetInt(Key, 0) == 1;
                    loaded = true;
                }
                return half;
            }
        }

        // Size of a simulation texture side that is `full` at full resolution.
        public static int Scale(int full)
        {
            return HalfResolution ? Mathf.Max(8, full / 2) : full;
        }

        public static void SetHalfResolution(bool on)
        {
            if (loaded && half == on) return;
            half = on;
            loaded = true;
            PlayerPrefs.SetInt(Key, on ? 1 : 0);
            PlayerPrefs.Save();

            var sandbox = Object.FindFirstObjectByType<Sandbox>();
            if (sandbox != null) sandbox.ApplySimQuality();
            // Restart whichever simulation is running so it rebuilds its textures at the new size.
            RestartIfRunning(Object.FindFirstObjectByType<global::ARSandbox.FireSimulation.FireSimulation>());
            RestartIfRunning(Object.FindFirstObjectByType<global::ARSandbox.WindSimulation.WindSimulation>());
            RestartIfRunning(Object.FindFirstObjectByType<global::ARSandbox.GeologySimulation.GeologySimulation>());
        }

        private static void RestartIfRunning(Behaviour simulation)
        {
            if (simulation == null || !simulation.isActiveAndEnabled) return;
            simulation.enabled = false;
            simulation.enabled = true;
        }
    }
}
