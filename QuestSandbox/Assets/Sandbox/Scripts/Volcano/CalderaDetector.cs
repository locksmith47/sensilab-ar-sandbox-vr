//
//  CalderaDetector.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using System.Collections.Generic;
using UnityEngine;

namespace ARSandbox.Volcano
{
    // Finds volcanoes in a height grid (metres above the sand bed): a large mound with a caldera, a crater sunk
    // into its summit. For each low point (a local minimum of the grid), rays go out in Rays directions:
    //  - along each ray the highest point within MaxCraterRadius is the rim; it must be at least MinCraterDepth
    //    above the low point, and not at the end of the search (still climbing = a valley, not a crater),
    //  - beyond the rim the ground must fall at least MinFlankDrop within FlankMetres (the mound's outer slope).
    // RaysNeeded of them must pass (so a notch where lava spills out is fine), and the rim must stand
    // MinMoundHeight above the ground BaseMetres further out: a big mound, not a dent in a hillside.
    public static class CalderaDetector
    {
        [System.Serializable]
        public class Settings
        {
            public float MinMoundHeight = 0.05f;
            public float MinCraterDepth = 0.006f;
            public float MinFlankDrop = 0.015f;
            public float MinCraterRadius = 0.012f;
            public float MaxCraterRadius = 0.13f;
            public float FlankMetres = 0.06f;
            public float BaseMetres = 0.12f;
            public int Rays = 16;
            [Range(0.5f, 1f)] public float RaysNeeded = 0.75f;
            public int MaxResults = 4;
        }

        public struct Caldera
        {
            public Vector2 Uv;                // the crater's low point, on the sandpit (0..1)
            public float CraterRadius;        // mean rim distance (metres)
            public float FloorHeight;         // above the sand bed (metres)
            public float RimHeight;           // mean
            public float BaseHeight;          // mean of the ground around the mound
            public float Prominence { get { return RimHeight - BaseHeight; } }
            public float Depth { get { return RimHeight - FloorHeight; } }
            public int RaysPassed;
        }

        // The best near-miss of the last Detect (highest mound that had a dip on top), for telling people what's
        // missing. RaysPassed 0 when there was none.
        public static Caldera NearMiss;

        // heights: w x h grid, row-major, metres; cell: grid spacing in metres; uv of cell (x, y) is its centre.
        public static void Detect(float[] heights, int w, int h, float cell, Settings s, List<Caldera> results)
        {
            results.Clear();
            NearMiss = default(Caldera);
            if (heights == null || w < 8 || h < 8 || cell <= 0) return;

            float maxR = s.MaxCraterRadius / cell;
            float minR = s.MinCraterRadius / cell;
            float flank = s.FlankMetres / cell;
            float baseR = s.BaseMetres / cell;
            int rays = Mathf.Max(4, s.Rays);
            int allowedFails = rays - Mathf.CeilToInt(rays * s.RaysNeeded);
            var found = new List<Caldera>();

            for (int y = 2; y < h - 2; y++)
            {
                for (int x = 2; x < w - 2; x++)
                {
                    int i = y * w + x;
                    float c = heights[i];
                    if (!IsLowPoint(heights, w, x, y, i, c)) continue;

                    int fails = 0, passed = 0;
                    float rimSum = 0, rimRSum = 0, baseSum = 0;
                    for (int k = 0; k < rays && fails <= allowedFails; k++)
                    {
                        float a = k * Mathf.PI * 2f / rays;
                        float dx = Mathf.Cos(a), dy = Mathf.Sin(a);
                        float best = float.MinValue, bestR = 0;
                        for (float r = 0.5f; r <= maxR; r += 0.5f)
                        {
                            float v = Sample(heights, w, h, x + dx * r, y + dy * r);
                            if (v > best) { best = v; bestR = r; }
                        }
                        bool ok = bestR >= minR && bestR < maxR - 0.4f && best - c >= s.MinCraterDepth;
                        if (ok)
                        {
                            float outside = Sample(heights, w, h, x + dx * (bestR + flank), y + dy * (bestR + flank));
                            ok = best - outside >= s.MinFlankDrop;
                        }
                        if (!ok) { fails++; continue; }
                        passed++;
                        rimSum += best;
                        rimRSum += bestR;
                        baseSum += Sample(heights, w, h, x + dx * (bestR + baseR), y + dy * (bestR + baseR));
                    }
                    if (passed == 0) continue;
                    var cal = new Caldera
                    {
                        Uv = new Vector2((x + 0.5f) / w, (y + 0.5f) / h),
                        CraterRadius = rimRSum / passed * cell,
                        FloorHeight = c,
                        RimHeight = rimSum / passed,
                        BaseHeight = baseSum / passed,
                        RaysPassed = passed,
                    };
                    bool enoughRays = fails <= allowedFails;
                    if (enoughRays && cal.Prominence >= s.MinMoundHeight) found.Add(cal);
                    else if (cal.Prominence > NearMiss.Prominence || NearMiss.RaysPassed == 0) NearMiss = cal;
                }
            }

            // Strongest first; one per crater.
            found.Sort((a, b) => b.Prominence.CompareTo(a.Prominence));
            foreach (Caldera cal in found)
            {
                bool near = false;
                foreach (Caldera kept in results)
                {
                    float d = Vector2.Distance(Scale(cal.Uv, w, h, cell), Scale(kept.Uv, w, h, cell));
                    if (d < kept.CraterRadius + cal.CraterRadius + 0.02f) { near = true; break; }
                }
                if (near) continue;
                results.Add(cal);
                if (results.Count >= s.MaxResults) break;
            }
        }

        private static Vector2 Scale(Vector2 uv, int w, int h, float cell)
        {
            return new Vector2(uv.x * w * cell, uv.y * h * cell);
        }

        // No lower cell within two cells (ties go to the first in the grid, so a flat floor has one low point).
        private static bool IsLowPoint(float[] heights, int w, int x, int y, int i, float c)
        {
            for (int oy = -2; oy <= 2; oy++)
            {
                for (int ox = -2; ox <= 2; ox++)
                {
                    if (ox == 0 && oy == 0) continue;
                    int j = (y + oy) * w + x + ox;
                    float v = heights[j];
                    if (v < c || (v == c && j < i)) return false;
                }
            }
            return true;
        }

        // Bilinear, clamped to the grid.
        public static float Sample(float[] heights, int w, int h, float x, float y)
        {
            x = Mathf.Clamp(x, 0, w - 1.001f);
            y = Mathf.Clamp(y, 0, h - 1.001f);
            int x0 = (int)x, y0 = (int)y;
            float tx = x - x0, ty = y - y0;
            int i = y0 * w + x0;
            float a = heights[i] + (heights[i + 1] - heights[i]) * tx;
            float b = heights[i + w] + (heights[i + w + 1] - heights[i + w]) * tx;
            return a + (b - a) * ty;
        }
    }
}
