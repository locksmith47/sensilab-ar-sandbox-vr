//
//  AntColonyNests.cs
//
//  The ant hills: each is a mound raised out of the sand itself. Its mesh lies on the sand's own heights (so it
//  follows a slope, a ridge or a dig under it) with the hill's shape added on top, and it fades out towards the
//  foot, so it has no edge and no underside to float. A new one rises over a few seconds; a dug-up one slumps into
//  a low ring round a hollow. At() is the height it adds, so the ants climb it and walk down into the entrance.
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ARSandbox.AntColony
{
    public class AntColonyNests
    {
        public float RadiusMetres = 0.036f;
        public float HeightMetres = 0.014f;
        public float RiseSeconds = 4f;
        public int Grains = 36;

        private const int Rings = 16, Segments = 40;
        private const float U = AntColonySim.UnitMetres;
        private const float RefreshSeconds = 0.15f;     // how often the sand under a finished mound is looked at

        private class Mound
        {
            public Nest Nest;
            public Mesh Mesh;
            public float Grown, Slumped;                // 0..1
            public float NextRefresh;
            public int Heights = -1;                    // the sand it was last shaped to (AntColonySim.HeightVersion)
            public float Turn;                          // so no two have the same outline
            public bool Seen;
        }

        private readonly List<Mound> mounds = new List<Mound>();
        private readonly Vector3[] verts = new Vector3[Rings * Segments + 1];
        private readonly Color[] colours = new Color[Rings * Segments + 1];
        private int[] triangles;

        public void Update(AntColonySim sim, Vector2 half)
        {
            foreach (Mound m in mounds) m.Seen = false;
            foreach (Nest n in sim.Nests)
            {
                if (n.HillSize <= 0f) continue;     // only a hole, dug open
                Mound m = null;
                foreach (Mound other in mounds) if (other.Nest == n) { m = other; break; }
                if (m == null)
                {
                    m = new Mound { Nest = n, Turn = n.Pos.x * 1.7f + n.Pos.y * 0.9f, Mesh = new Mesh { name = "Ant Hill" } };
                    m.Mesh.MarkDynamic();
                    mounds.Add(m);
                }
                m.Seen = true;
                // Scooped away, it's gone at once, and rises again when they rebuild it.
                float grown = n.Razed ? Mathf.MoveTowards(m.Grown, 0f, Time.deltaTime * 6f) : Mathf.SmoothStep(0f, 1f, (sim.Time - n.Born) / RiseSeconds);
                float slumped = Mathf.MoveTowards(m.Slumped, n.Destroyed ? 1f : 0f, Time.deltaTime * 2f);
                bool changing = grown != m.Grown || slumped != m.Slumped;
                m.Grown = grown;
                m.Slumped = slumped;
                if (!changing && (m.Heights == sim.HeightVersion || Time.time < m.NextRefresh)) continue;
                m.NextRefresh = Time.time + RefreshSeconds;
                m.Heights = sim.HeightVersion;
                Shape(m, sim, half);
            }
            for (int i = mounds.Count - 1; i >= 0; i--)
            {
                if (mounds[i].Seen) continue;
                Object.Destroy(mounds[i].Mesh);
                mounds.RemoveAt(i);
            }
        }

        // Whether an ant hill may reach within `margin` units of a sim position.
        public bool Near(Vector2 p, float margin)
        {
            for (int i = 0; i < mounds.Count; i++)
            {
                float reach = RadiusMetres * mounds[i].Nest.HillSize * 1.2f / U + margin;
                if ((p - mounds[i].Nest.Pos).sqrMagnitude < reach * reach) return true;
            }
            return false;
        }

        // How much higher than the sand the ant hills are at a sim position (metres).
        public float At(Vector2 p)
        {
            float h = 0;
            for (int i = 0; i < mounds.Count; i++)
            {
                Vector2 d = (p - mounds[i].Nest.Pos) * U;
                if (d.sqrMagnitude < RadiusMetres * RadiusMetres * 1.4f) h = Mathf.Max(h, Rise(mounds[i], d));
            }
            return h;
        }

        private float Outline(Mound m, float angle)
        {
            return RadiusMetres * m.Nest.HillSize * Mathf.Lerp(0.5f, 1f, m.Grown)
                   * (1f + 0.07f * Mathf.Sin(angle * 2f + m.Turn) + 0.05f * Mathf.Sin(angle * 3f + m.Turn * 2.3f));
        }

        private float Rise(Mound m, Vector2 metres)
        {
            float t = metres.magnitude / Outline(m, Mathf.Atan2(metres.y, metres.x));
            return t >= 1f ? 0f : Profile(t, m.Slumped) * HeightMetres * m.Nest.HillSize * m.Grown;
        }

        // The hill's height (of 1) from its middle (t = 0) to its foot (1), meeting the sand level.
        private static float Profile(float t, float slumped)
        {
            float hill = (1 - t * t) * (1 - t * t);
            float up = hill * Mathf.Lerp(0.3f, 1f, Mathf.SmoothStep(0f, 1f, (t - 0.07f) / 0.13f));
            float down = 0.45f * hill * Mathf.Lerp(0.1f, 1f, Mathf.SmoothStep(0f, 1f, (t - 0.1f) / 0.35f));
            return Mathf.Lerp(up, down, slumped);
        }

        private static readonly Color Soil = new Color(1.25f, 1.12f, 0.95f);
        private static readonly Color Hole = new Color(0.13f, 0.1f, 0.08f);

        private void Shape(Mound m, AntColonySim sim, Vector2 half)
        {
            Vector2 centre = m.Nest.Pos;
            for (int i = 0; i < verts.Length; i++)
            {
                int ring = i == 0 ? 0 : (i - 1) / Segments + 1, seg = i == 0 ? 0 : (i - 1) % Segments;
                float t = (float)ring / Rings;
                float angle = seg * 2f * Mathf.PI / Segments;
                float r = t * Outline(m, angle);
                Vector2 p = centre + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * (r / U);
                // Lumpy with grains, less towards the foot.
                float lump = Mathf.PerlinNoise(p.x * 1.9f + 50f, p.y * 1.9f + 50f);
                float rise = Profile(t, m.Slumped) * HeightMetres * m.Nest.HillSize * m.Grown;
                float y = sim.HeightAt(p) + rise + (lump - 0.5f) * 0.0022f * (1 - t) * m.Grown + 0.0007f;
                verts[i] = new Vector3(p.x * U - half.x, y, p.y * U - half.y);

                float mouth = Mathf.Lerp(0.16f, 0.1f, m.Slumped);
                Color c = Color.Lerp(Hole, Soil * (0.8f + 0.4f * lump), Mathf.SmoothStep(0f, 1f, (t - mouth * 0.5f) / mouth));
                c.a = Mathf.SmoothStep(0f, 1f, (1f - t) / 0.45f + (lump - 0.5f) * 0.5f * Mathf.Min(1f, (1f - t) * 6f)) * Mathf.Clamp01(m.Grown * 3f);
                colours[i] = c;
            }
            if (triangles == null) triangles = Triangles();
            bool first = m.Mesh.vertexCount == 0;
            m.Mesh.vertices = verts;
            m.Mesh.colors = colours;
            if (first) m.Mesh.triangles = triangles;
            m.Mesh.RecalculateNormals();
            m.Mesh.RecalculateBounds();
        }

        private static int[] Triangles()
        {
            var t = new int[Segments * 3 + (Rings - 1) * Segments * 6];
            int k = 0;
            for (int s = 0; s < Segments; s++)
            {
                int next = (s + 1) % Segments;
                t[k++] = 0; t[k++] = 1 + next; t[k++] = 1 + s;
                for (int r = 0; r < Rings - 1; r++)
                {
                    int a = 1 + r * Segments + s, b = 1 + r * Segments + next, c = a + Segments, d = b + Segments;
                    t[k++] = a; t[k++] = b; t[k++] = c;
                    t[k++] = b; t[k++] = d; t[k++] = c;
                }
            }
            return t;
        }

        // Loose grains on and around each mound: calls `add` with the sim position, size (metres), turn (degrees)
        // and shade of each.
        public void ScatterGrains(System.Action<Vector2, float, float, float> add)
        {
            foreach (Mound m in mounds)
            {
                int grains = Mathf.RoundToInt(Grains * m.Nest.HillSize);
                for (int i = 0; i < grains; i++)
                {
                    float a = i * 2.39996f + m.Turn, k = Mathf.Repeat(i * 0.754877f + m.Turn, 1f);
                    float r = Mathf.Lerp(0.3f, m.Slumped > 0.5f ? 1.35f : 1.12f, k) * Outline(m, a);
                    add(m.Nest.Pos + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (r / U), Mathf.Lerp(0.0012f, 0.0024f, Mathf.Repeat(k * 7.3f, 1f)) * m.Grown, i * 47f, Mathf.Repeat(k * 3.1f, 1f));
                }
            }
        }

        public void Draw(CommandBuffer buffer, Matrix4x4 trayToWorld, Material material, int pass, MaterialPropertyBlock block)
        {
            foreach (Mound m in mounds) buffer.DrawMesh(m.Mesh, trayToWorld, material, 0, pass, block);
        }

        public void Clear()
        {
            foreach (Mound m in mounds) Object.Destroy(m.Mesh);
            mounds.Clear();
        }
    }
}
