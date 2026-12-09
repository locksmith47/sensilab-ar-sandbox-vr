//
//  GardenScenario.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using System.Collections.Generic;
using UnityEngine;

namespace ARSandbox.Gardening
{
    // A scripted run through gardening mode for checks without a headset (Tools/AutoCheck with -Garden calls Step
    // once a frame): opens the mode, lays out every growth stage side by side plus a dry, a healthy and a
    // sun-starved flower, drops seeds, waters with the can, digs one flower up, throws one, replants one, lets
    // real growth run, and asks for screenshots along the way. Not used in the app itself.
    public static class GardenScenario
    {
        public static readonly List<string> Notes = new List<string>();

        private static GardenPlant dug, thrown, moved;
        private static readonly List<GardenPlant> sown = new List<GardenPlant>();
        private static Vector3 throwStart;
        private static bool threw;
        // How far back (in v) the can is held from where the water should land, corrected as it pours.
        private static float canBack = 0.08f;

        // Call with frame = 0, 1, 2... Returns false when finished. When it wants a screenshot, shot is its name and
        // eye/target are world points.
        public static bool Step(int frame, out string shot, out Vector3 eye, out Vector3 target)
        {
            shot = null;
            eye = target = Vector3.zero;
            GardeningMode g = GardeningMode.Instance;
            if (g == null) { Notes.Add("No gardening mode in the scene"); return false; }
            SandPhysics sand = g.Sand;
            if (sand == null || !sand.Ready) { if (frame > 600) { Notes.Add("Sand never ready"); return false; } return true; }
            Transform tray = sand.SandboxVRCamera.Placement;
            Vector2 size = sand.SandboxVRCamera.SandpitSizeMetres();
            System.Func<float, float, float, Vector3> at = (u, v, h) =>
            {
                Vector3 p = tray.TransformPoint(new Vector3((u - 0.5f) * size.x, 0.4f, (v - 0.5f) * size.y));
                Vector2 uv;
                float above, surface;
                if (sand.Probe(p, out uv, out above, out surface, 10f)) p += sand.Up * (surface - above + h);
                return p;
            };
            Vector3 up = sand.Up;

            switch (frame)
            {
                case 0:
                    g.Open();
                    g.ClearGarden();
                    Notes.Add("Gardening opened; active " + g.isActiveAndEnabled + ", sand only " + SandboxVRCamera.ForceSandOnly);
                    break;
                case 3:
                {
                    g.Sun.PlaceAt(new Vector3(-0.05f, 0.42f, 0.05f));
                    // Every stage, near the front.
                    float[] stages = { 0f, 0.85f, 1.6f, 2.5f, 3.5f, 4.55f, 5f };
                    for (int i = 0; i < stages.Length; i++)
                        Frozen(g, new Vector2(0.2f + 0.1f * i, 0.3f), stages[i], 1f, 0.7f, 1f, 0f, i);
                    // Thirsty, healthy and sun-starved flowers behind them.
                    Frozen(g, new Vector2(0.35f, 0.47f), 4.7f, 0.0f, 0.7f, 0.35f, 1f, 1);
                    Frozen(g, new Vector2(0.5f, 0.47f), 5f, 1f, 0.8f, 1f, 0f, 2);
                    Frozen(g, new Vector2(0.65f, 0.47f), 5f, 1f, 0.03f, 1f, 0f, 3);
                    // One to throw.
                    Frozen(g, new Vector2(0.85f, 0.6f), 5f, 1f, 0.8f, 1f, 0f, 0);
                    // Seeds onto a dry patch at the back; they're watered below.
                    for (int i = 0; i < 5; i++) g.Seeds.Drop(at(0.3f + 0.1f * i, 0.78f, 0.12f), Vector3.zero);
                    break;
                }
                case 60:
                    foreach (GardenPlant p in g.Plants)
                        if (!p.Frozen) sown.Add(p);
                    Notes.Add("Seeds dropped " + g.Seeds.Dropped + ", planted " + g.Seeds.Planted + ", flowers " + g.Plants.Count);
                    g.Can.DebugPickUp(false);
                    break;
            }

            // Watering the sown seeds: the can held over the back, tipped forward.
            if (frame >= 60 && frame < 260)
            {
                float u = Mathf.Lerp(0.25f, 0.75f, Mathf.PingPong((frame - 60) / 100f, 1f));
                // Aim the stream at the sown row (v 0.78): move the can by however far the last frame missed.
                if (frame > 62 && g.Can.Flow > 0f)
                    canBack = Mathf.Clamp(canBack + (UV(sand, g.Can.LastLanding).y - 0.78f) * 0.5f, -0.2f, 0.4f);
                Vector3 pos = at(u, 0.78f - canBack, 0.2f);
                g.Can.transform.SetPositionAndRotation(pos, tray.rotation * Quaternion.Euler(70f, 0f, 0f));
            }
            if (frame == 120)
            {
                shot = "5_watering";
                Vector3 c = at(0.5f, 0.75f, 0f);
                eye = c - tray.forward * 0.45f + tray.right * 0.25f + up * 0.35f;
                target = c + up * 0.06f;
 Notes.Add("Can flow " + g.Can.Flow.ToString("0.00") + ", landing uv " + UV(sand, g.Can.LastLanding).ToString("0.00") + ", wet at landing " + g.MoistureAt(UV(sand, g.Can.LastLanding)).ToString("0.00"));
            }
            if (frame == 260)
            {
                g.Can.DebugLetGo();
                Notes.Add("Can poured " + g.Can.PouredSeconds.ToString("0.0") + " s at full; mean wetness " + g.MeanMoisture().ToString("0.000"));
                g.SetGrowthSpeed(4f);
            }

            // Dig one up: carve the sand away round its roots.
            if (frame == 266) g.Can.Respawn();   // after its let-go has been handled
            if (frame == 270)
            {
                dug = Find(g, new Vector2(0.6f, 0.3f));
                if (dug != null)
                    for (int k = 0; k < 6; k++) sand.CarveAt(dug.transform.position, 0.035f, 0.05f);
            }
            if (frame == 280 && dug != null)
                Notes.Add("Dug flower: planted " + dug.IsPlanted + ", loose " + dug.IsFree + ", uprootings " + dug.Uprootings);

            // Throw one: pick it up, swing it up and to the right, let go.
            if (frame == 290)
            {
                thrown = Find(g, new Vector2(0.85f, 0.6f));
                if (thrown != null) { thrown.DebugPickUp(false); throwStart = thrown.transform.position + up * 0.05f; threw = true; }
                else Notes.Add("No flower found to throw");
            }
            if (thrown != null && frame >= 290 && frame <= 302)
            {
                float t = (frame - 290) / 72f;
                thrown.transform.SetPositionAndRotation(throwStart + (-tray.right * 1.2f + up * 1.0f) * t, tray.rotation * Quaternion.Euler(0f, 0f, -frame * 4f));
                if (frame == 302) thrown.DebugLetGo();
            }
            if (threw && (frame == 303 || frame == 330 || frame == 400 || frame == 460))
            {
                if (thrown == null) Notes.Add("Thrown flower, frame " + frame + ": gone (fell off the tray)");
                else
                {
                    Vector2 uv = UV(sand, thrown.transform.position);
                    Notes.Add("Thrown flower, frame " + frame + ": held " + thrown.IsHeld + ", free " + thrown.IsFree + ", resting " + thrown.IsResting
                              + ", uv " + uv.ToString("0.00") + ", height " + sand.SandboxVRCamera.Placement.InverseTransformPoint(thrown.transform.position).y.ToString("0.000"));
                }
            }

            // Replant one: lift it and set it down upright somewhere else.
            if (frame == 300)
            {
                moved = Find(g, new Vector2(0.7f, 0.3f));
                if (moved != null) moved.DebugPickUp(true);
            }
            if (moved != null && frame >= 300 && frame <= 330)
            {
                Vector3 from = at(0.7f, 0.3f, 0.1f), to = at(0.86f, 0.4f, 0.004f);
                moved.transform.SetPositionAndRotation(Vector3.Lerp(from, to, Mathf.Clamp01((frame - 300) / 24f)), tray.rotation);
                if (frame == 330)
                {
                    moved.DebugLetGo();
                }
            }
            if (frame == 335 && moved != null)
                Notes.Add("Replanted flower: planted " + moved.IsPlanted + " at uv " + moved.UV.ToString("0.00"));

            if (frame == 700)
            {
                var sb = new System.Text.StringBuilder("Sown seeds after watering, sun at 0.42 m, ~6 s at 4x: ");
                foreach (GardenPlant p in sown)
                    if (p != null) sb.Append(p.StageName).Append(" (").Append(p.Progress.ToString("0.0")).Append(", water ").Append(p.Water.ToString("0.00")).Append(", sun ").Append(p.LastSun.ToString("0.00")).Append(") ");
                Notes.Add(sb.ToString());
                g.SetGrowthSpeed(1f);
            }

            // Screenshots.
            Vector3 mid = at(0.5f, 0.38f, 0f);
            switch (frame)
            {
                case 705:
                    shot = "6_lineup";
                    eye = at(0.5f, 0.3f, 0f) - tray.forward * 0.38f + up * 0.3f;
                    target = at(0.5f, 0.3f, 0.03f);
                    break;
                case 706:
                    shot = "6_compare";
                    eye = at(0.5f, 0.47f, 0f) - tray.forward * 0.32f + up * 0.22f;
                    target = at(0.5f, 0.47f, 0.06f);
                    break;
                case 707:
                    shot = "6_sown";
                    eye = at(0.5f, 0.78f, 0f) - tray.forward * 0.35f + up * 0.2f;
                    target = at(0.5f, 0.78f, 0.03f);
                    break;
                case 708:
                    shot = "6_standing";
                    eye = tray.position - tray.forward * (size.y * 0.5f + 0.45f) + up * 0.8f;
                    target = tray.position + tray.forward * (size.y * 0.1f);
                    break;
                case 709:
                    shot = "6_shelf";
                    eye = tray.TransformPoint(new Vector3(1.0f, 0.55f, -0.75f));
                    target = tray.TransformPoint(new Vector3(0.68f, 0.05f, 0f));
                    break;
                case 710:
                    shot = "6_overview";
                    eye = mid - tray.forward * 0.9f + tray.right * 0.5f + up * 0.75f;
                    target = mid;
                    break;
                case 712:
                    return false;
            }
            return true;
        }

        private static GardenPlant Frozen(GardeningMode g, Vector2 uv, float progress, float water, float sun, float health, float droop, int colour)
        {
            Color[] colours = { new Color(0.92f, 0.18f, 0.22f), new Color(0.98f, 0.82f, 0.15f), new Color(0.95f, 0.45f, 0.70f), new Color(0.58f, 0.30f, 0.85f) };
            GardenPlant p = g.SpawnPlant(uv, colours[colour % colours.Length], progress);
            p.Frozen = true;
            p.Water = water;
            p.SunAverage = sun;
            p.Health = health;
            p.Droop = droop;
            return p;
        }

        private static GardenPlant Find(GardeningMode g, Vector2 uv)
        {
            GardenPlant best = null;
            float bestD = 0.02f;
            foreach (GardenPlant p in g.Plants)
            {
                if (p == null) continue;
                float d = (p.UV - uv).magnitude;
                if (d < bestD) { bestD = d; best = p; }
            }
            return best;
        }

        private static Vector2 UV(SandPhysics sand, Vector3 world)
        {
            float above;
            return sand.SandboxVRCamera.WorldToSandpit(world, out above);
        }
    }
}
