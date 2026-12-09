//
//  MouldScenario.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using System.Collections.Generic;
using UnityEngine;

namespace ARSandbox
{
    // A scripted run of the sandcastle mould for checks without a headset (an AutoCheck run that calls Step once a
    // frame): turns the bucket upside down above the sand, lowers it onto the sand, lifts it off, then watches the
    // castle stand and slump, asking for screenshots and noting its height and steepest slope along the way.
    // Finally checks the empty bucket refills when turned upright and still pours when tipped. Not used in the app.
    public static class MouldScenario
    {
        public static readonly List<string> Notes = new List<string>();

        private static BucketTool bucket;
        private static Vector3 centre;     // on the sand, where the castle goes (world)
        private static Vector2 centreUv;
        private static float baseMetres;
        private static int clumpsWhileMoulding, landedBefore;
        private const int Lower = 36, Lift = 30;
        private const int Built = 1 + Lower + 6 + Lift + 4;   // frame the castle is first photographed
        private static readonly float[] WatchSeconds = { 0f, 4f, 12f, 20f, 28f, 36f, 48f, 60f };

        public static bool Step(int frame, out string shot, out Vector3 eye, out Vector3 target)
        {
            shot = null;
            eye = target = Vector3.zero;
            if (frame == 0)
            {
                Notes.Clear();
                bucket = Object.FindFirstObjectByType<BucketTool>(FindObjectsInactive.Include);
                if (bucket == null) { Notes.Add("No bucket in the scene (run Set Up VR first)"); return false; }
            }
            SandPhysics sand = bucket.Sand;
            if (sand == null || !sand.Ready) { if (frame > 600) { Notes.Add("Sand never ready"); return false; } return true; }
            Transform tray = sand.SandboxVRCamera.Placement;
            Vector3 up = sand.Up, fwd = tray.forward;
            float h = bucket.Mouth.localPosition.y * bucket.transform.lossyScale.y;
            Quaternion upsideDown = tray.rotation * Quaternion.Euler(180f, 20f, 0f);

            int f = frame;
            if (f == 0)
            {
                bucket.enabled = false;   // its LateUpdate would dock it; this script moves it
                centreUv = new Vector2(0.5f, 0.42f);
                Vector2 size = sand.SandboxVRCamera.SandpitSizeMetres();
                Vector3 p = tray.TransformPoint(new Vector3((centreUv.x - 0.5f) * size.x, 0.4f, (centreUv.y - 0.5f) * size.y));
                Vector2 uv;
                float above, surface;
                sand.Probe(p, out uv, out above, out surface, 10f);
                centre = p + up * (surface - above) * tray.lossyScale.x;
                baseMetres = surface;
                landedBefore = sand.FlyingClumps;
                Notes.Add(string.Format("Castle spot uv {0}, sand {1:F3} m above the bed; bucket full {2}", centreUv, surface, bucket.Full));
                return true;
            }
            f -= 1;
            if (f < Lower)
            {
                // Upside down, rim from 10 cm above the sand down to 4 mm into it.
                float t = (f + 1) / (float)Lower;
                PlaceMouth(Vector3.Lerp(centre + up * 0.10f, centre - up * 0.004f, t), upsideDown, h, up);
                bucket.StepMould();
                clumpsWhileMoulding = Mathf.Max(clumpsWhileMoulding, sand.FlyingClumps);
                if (f == Lower - 1)
                    Notes.Add("Rim on the sand: planted " + bucket.Planted + ", clumps poured on the way down " + clumpsWhileMoulding);
                return true;
            }
            f -= Lower;
            if (f < 6)
            {
                bucket.StepMould();
                if (f == 3) { SandOnly(true); return Closeup("1_planted_closeup", up, fwd, out shot, out eye, out target); }
                return true;
            }
            f -= 6;
            if (f < Lift)
            {
                float t = (f + 1) / (float)Lift;
                PlaceMouth(Vector3.Lerp(centre - up * 0.004f, centre + up * 0.16f, t), upsideDown, h, up);
                bucket.StepMould();
                clumpsWhileMoulding = Mathf.Max(clumpsWhileMoulding, sand.FlyingClumps);
                if (f == Lift - 1)
                    Notes.Add("Lifted 16 cm: castles made " + bucket.CastlesMade + ", bucket full " + bucket.Full
                              + ", clumps poured while moulding " + clumpsWhileMoulding);
                return true;
            }
            f -= Lift;
            if (f < 4)
            {
                if (f == 2) { SandOnly(true); return Closeup("2_lifted_closeup", up, fwd, out shot, out eye, out target); }
                if (f == 3) bucket.transform.position = tray.TransformPoint(bucket.DockPosition);   // out of the way
                return true;
            }
            // Watch it stand, then slump.
            float since = (frame - Built) / 72f;
            for (int k = 0; k < WatchSeconds.Length; k++)
            {
                int start = Built + Mathf.RoundToInt(WatchSeconds[k] * 72f);
                int i = frame - start;
                if (i < 0 || i > 4) continue;
                string tag = "3_castle_" + Mathf.RoundToInt(WatchSeconds[k]).ToString("00") + "s";
                if (i == 0) Notes.Add(tag + ": " + Stats(sand));
                switch (i)
                {
                    case 0: SandOnly(true); return Closeup(tag + "_closeup", up, fwd, out shot, out eye, out target);
                    case 1:
                        shot = tag + "_low";
                        eye = centre - fwd * 0.32f + tray.right * 0.08f + up * 0.06f;
                        target = centre + up * 0.05f;
                        return true;
                    case 2:
                        if (k != 0 && k != WatchSeconds.Length - 1) return true;
                        shot = tag + "_top";
                        eye = centre + up * 0.45f - fwd * 0.01f;
                        target = centre;
                        return true;
                    case 3:
                        if (k != 0) return true;
                        SandOnly(false);
                        shot = tag + "_map";
                        eye = centre + (-fwd * 0.85f + up * 0.6f).normalized * 0.42f;
                        target = centre + up * 0.03f;
                        return true;
                    case 4:
                        if (k != 0) { SandOnly(false); return true; }
                        shot = tag + "_standing";
                        Vector2 size = sand.SandboxVRCamera.SandpitSizeMetres() * tray.lossyScale.x;
                        eye = tray.position - fwd * (size.y * 0.5f + 0.45f) + up * 0.8f;
                        target = tray.position + fwd * (size.y * 0.1f);
                        SandOnly(false);
                        return true;
                }
            }
            int end = Built + Mathf.RoundToInt(WatchSeconds[WatchSeconds.Length - 1] * 72f) + 10;
            if (frame == end)
            {
                // Empty after the castle: turn it upright (refills), then tip it well above the sand (pours).
                Notes.Add("Before refilling: full " + bucket.Full);
                PlaceMouth(centre + up * 0.35f + tray.right * 0.2f, tray.rotation, h, up);
                bucket.StepMould();
                Notes.Add("Turned upright: full " + bucket.Full);
                landedBefore = sand.FlyingClumps;
                return true;
            }
            if (frame > end && frame <= end + 40)
            {
                Quaternion tipped = tray.rotation * Quaternion.Euler(0f, 0f, 125f);
                PlaceMouth(centre + up * 0.35f + tray.right * 0.2f, tipped, h, up);
                bucket.StepMould();
                if (frame == end + 40)
                {
                    Notes.Add("Tipped 125 deg, 35 cm above the sand for 40 frames: clumps in flight " + sand.FlyingClumps
                              + " (were " + landedBefore + ")");
                    bucket.enabled = true;
                    return false;
                }
                return true;
            }
            return frame < end + 41;
        }

        // Moves the bucket so its rim centre is at `mouth`.
        private static void PlaceMouth(Vector3 mouth, Quaternion rotation, float h, Vector3 up)
        {
            bucket.transform.rotation = rotation;
            bucket.transform.position = mouth - rotation * Vector3.up * h;
        }

        private static bool Closeup(string name, Vector3 up, Vector3 fwd, out string shot, out Vector3 eye, out Vector3 target)
        {
            shot = name;
            eye = centre + (-fwd * Mathf.Cos(32f * Mathf.Deg2Rad) + up * Mathf.Sin(32f * Mathf.Deg2Rad)) * 0.38f;
            target = centre + up * 0.04f;
            return true;
        }

        private static void SandOnly(bool on)
        {
            foreach (SandboxVRCamera v in Object.FindObjectsByType<SandboxVRCamera>(FindObjectsSortMode.None)) v.SandOnly = on;
        }

        // Peak above the original sand, and the steepest and 95th-percentile slopes over the castle and round it.
        private static string Stats(SandPhysics sand)
        {
            DepthSource ds = sand.DepthSource;
            SandboxVRCamera vr = sand.SandboxVRCamera;
            Point frame = ds.GetFrameSize();
            float pixel = vr.SandpitSizeMetres().x / frame.x;
            int cx = Mathf.RoundToInt(centreUv.x * frame.x), cy = Mathf.RoundToInt(centreUv.y * frame.y);
            int r = Mathf.CeilToInt(0.11f / pixel);
            float peak = 0;
            var slopes = new List<float>();
            for (int y = cy - r; y <= cy + r; y++)
                for (int x = cx - r; x <= cx + r; x++)
                {
                    if (x < 1 || y < 1 || x >= frame.x - 1 || y >= frame.y - 1) continue;
                    float hgt = H(ds, vr, x, y, frame);
                    peak = Mathf.Max(peak, hgt - baseMetres);
                    float step = Mathf.Max(Mathf.Abs(H(ds, vr, x + 1, y, frame) - hgt), Mathf.Abs(H(ds, vr, x, y + 1, frame) - hgt));
                    slopes.Add(Mathf.Atan(step / pixel) * Mathf.Rad2Deg);
                }
            slopes.Sort();
            if (slopes.Count == 0) return "-";
            int steep = 0;
            foreach (float s in slopes) if (s > 60f) steep++;
            return string.Format("peak {0:F3} m above the sand, steepest {1:F0} deg, 95% under {2:F0} deg, {3} cells over 60 deg",
                peak, slopes[slopes.Count - 1], slopes[(int)(slopes.Count * 0.95f)], steep);
        }

        private static float H(DepthSource ds, SandboxVRCamera vr, int x, int y, Point frame)
        {
            return vr.HeightToMetres(ds.GetHeight(new Vector2((x + 0.5f) / frame.x, (y + 0.5f) / frame.y)));
        }
    }
}
