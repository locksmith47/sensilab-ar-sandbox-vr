//
//  GardenPlantMesh.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using System.Collections.Generic;
using UnityEngine;

namespace ARSandbox.Gardening
{
    // How a flower looks at one moment, from which its mesh is built.
    public struct PlantLook
    {
        // Growth through the stages, 0..5: 0 seed, 1 sprout, 2 seedling, 3 young plant, 4 bud, 5 in flower.
        public float Progress;
        // 0 upright .. 1 drooping right over (thirsty).
        public float Droop;
        // Lean towards the sun, in the plant's local XZ (length 0..1).
        public Vector2 Lean;
        // 1 healthy green .. 0 yellow-brown.
        public float Health;
        // 0 .. 1: grown with too little sun (taller, thinner, paler).
        public float Leggy;
        public Color Petal;
        public int Seed;

        // Coarse steps of everything, so the mesh is only rebuilt when the change would show.
        public int Key()
        {
            int k = Mathf.RoundToInt(Progress * 24f);
            k = k * 9 + Mathf.RoundToInt(Mathf.Clamp01(Droop) * 8f);
            k = k * 7 + Mathf.RoundToInt(Mathf.Clamp01(Health) * 6f);
            k = k * 5 + Mathf.RoundToInt(Mathf.Clamp01(Leggy) * 4f);
            k = k * 9 + Mathf.RoundToInt(Mathf.Clamp(Lean.x, -1f, 1f) * 4f + 4f);
            k = k * 9 + Mathf.RoundToInt(Mathf.Clamp(Lean.y, -1f, 1f) * 4f + 4f);
            return k;
        }
    }

    // Builds a flower's mesh (one mesh, one draw, vertex coloured) for a PlantLook. Local space: origin at the
    // foot of the stem on the sand, +Y up, metres.
    public static class GardenPlantMesh
    {
        public static readonly Color SeedColour = new Color(0.36f, 0.24f, 0.13f);
        static readonly Color StemGreen = new Color(0.30f, 0.55f, 0.18f);
        static readonly Color LeafGreen = new Color(0.25f, 0.62f, 0.20f);
        static readonly Color Dry = new Color(0.62f, 0.52f, 0.22f);
        static readonly Color Pale = new Color(0.72f, 0.80f, 0.45f);
        static readonly Color CentreColour = new Color(0.95f, 0.75f, 0.15f);

        static readonly List<Vector3> verts = new List<Vector3>(1024);
        static readonly List<Vector3> norms = new List<Vector3>(1024);
        static readonly List<Color> cols = new List<Color>(1024);
        static readonly List<int> tris = new List<int>(2048);

        // Height of the stem (metres) at a given progress, before legginess.
        public static float StemHeight(float p)
        {
            if (p < 0.6f) return 0f;
            if (p < 1f) return Mathf.Lerp(0.002f, 0.02f, (p - 0.6f) / 0.4f);
            if (p < 2f) return Mathf.Lerp(0.02f, 0.05f, p - 1f);
            if (p < 3f) return Mathf.Lerp(0.05f, 0.09f, p - 2f);
            if (p < 4f) return Mathf.Lerp(0.09f, 0.12f, p - 3f);
            return Mathf.Lerp(0.12f, 0.14f, Mathf.Clamp01(p - 4f));
        }

        public static float Height(PlantLook look)
        {
            return Mathf.Max(0.006f, StemHeight(look.Progress) * (1f + 0.35f * look.Leggy));
        }

        public static void Build(Mesh mesh, PlantLook look)
        {
            verts.Clear(); norms.Clear(); cols.Clear(); tris.Clear();
            var rng = new System.Random(look.Seed);
            float p = look.Progress;
            float health = Mathf.Clamp01(look.Health);
            Color stemCol = Tint(StemGreen, health, look.Leggy);
            Color leafCol = Tint(LeafGreen, health, look.Leggy);

            // The seed, half sunk in the sand, until the sprout is up.
            if (p < 1.4f)
                Ellipsoid(new Vector3(0.002f, 0.001f, 0f), new Vector3(0.0035f, 0.0025f, 0.0025f),
                          Quaternion.Euler(0f, look.Seed % 180, 20f), SeedColour, 6, 4);

            float height = StemHeight(p) * (1f + 0.35f * look.Leggy);
            if (height <= 0f) { Apply(mesh); return; }

            // The stem: bends towards the sun (lean) and over at the top (droop).
            Vector2 lean = look.Lean;
            float leanAmount = Mathf.Clamp01(lean.magnitude);
            Vector3 bendDir = leanAmount > 0.05f ? new Vector3(lean.x, 0f, lean.y).normalized
                                                 : Quaternion.Euler(0f, look.Seed * 37 % 360, 0f) * Vector3.forward;
            Vector3 bendAxis = Vector3.Cross(Vector3.up, bendDir);
            float leanDegrees = 28f * leanAmount;
            float droopDegrees = 115f * Mathf.Clamp01(look.Droop) * Mathf.Clamp01(p / 2.5f);
            const int segments = 8;
            var points = new Vector3[segments + 1];
            var dirs = new Vector3[segments + 1];
            points[0] = Vector3.zero;
            float stemR = Mathf.Lerp(0.0012f, 0.0028f, Mathf.Clamp01((p - 1f) / 3f)) * (1f - 0.3f * look.Leggy);
            for (int i = 0; i <= segments; i++)
            {
                float t = i / (float)segments;
                float angle = leanDegrees * t + droopDegrees * t * t;
                dirs[i] = Quaternion.AngleAxis(angle, bendAxis) * Vector3.up;
                if (i > 0) points[i] = points[i - 1] + dirs[i - 1] * (height / segments);
            }
            var radii = new float[segments + 1];
            for (int i = 0; i <= segments; i++) radii[i] = stemR * Mathf.Lerp(1f, 0.7f, i / (float)segments);
            Tube(points, dirs, radii, stemCol, 6);
            Vector3 top = points[segments];
            Vector3 topDir = dirs[segments];

            // Seed leaves: a pair at the top of the sprout, staying low on the stem as it grows, then withering.
            if (p >= 0.8f && p < 3.6f)
            {
                float size = Mathf.Lerp(0.004f, 0.012f, Mathf.Clamp01((p - 0.8f) / 1f)) * (p > 3f ? Mathf.Lerp(1f, 0.5f, (p - 3f) / 0.6f) : 1f);
                int at = p < 2f ? segments : Mathf.Max(1, segments / 3);
                float yaw = look.Seed * 53 % 180;
                for (int s = 0; s < 2; s++)
                {
                    Vector3 out_ = Quaternion.AngleAxis(yaw + s * 180f, dirs[at]) * Vector3.Cross(dirs[at], bendAxis.sqrMagnitude > 0 ? bendAxis : Vector3.right).normalized;
                    Leaf(points[at], out_, dirs[at], size, size * 0.75f, 20f + 50f * look.Droop, leafCol);
                }
            }

            // True leaves, alternating up the stem.
            int leaves = Mathf.Clamp(Mathf.FloorToInt((p - 1.5f) * 2f) + 1, 0, 6);
            for (int k = 0; k < leaves; k++)
            {
                float frac = Mathf.Lerp(0.25f, 0.75f, leaves > 1 ? k / (float)(leaves - 1) : 0f);
                int at = Mathf.Clamp(Mathf.RoundToInt(frac * segments), 1, segments - 1);
                float age = Mathf.Clamp01((p - 1.5f) * 2f - k);   // each leaf unfolds over half a stage
                float length = Mathf.Lerp(0.008f, 0.03f + 0.006f * (float)rng.NextDouble(), age) * (1f - 0.25f * look.Leggy);
                float yaw = k * 137.5f + look.Seed % 360;
                Vector3 side = Quaternion.AngleAxis(yaw, dirs[at]) * Vector3.Cross(dirs[at], Vector3.right).normalized;
                if (side.sqrMagnitude < 1e-6f) side = Vector3.forward;
                Leaf(points[at], side.normalized, dirs[at], length, length * 0.42f, 35f + 60f * look.Droop, leafCol);
            }

            // Bud, then the flower opening.
            if (p >= 3f)
            {
                Color petal = Color.Lerp(look.Petal, Dry, 1f - health);
                petal = Color.Lerp(petal, Color.Lerp(petal, Color.white, 0.5f), look.Leggy * 0.6f);
                Quaternion face = Quaternion.FromToRotation(Vector3.up, topDir);
                float open = Mathf.Clamp01((p - 4.3f) / 0.7f);
                float bloom = Mathf.Lerp(1f, 0.65f, look.Leggy) * Mathf.Lerp(0.8f, 1.1f, health);
                if (open <= 0f)
                {
                    float budSize = Mathf.Lerp(0.003f, 0.008f, Mathf.Clamp01((p - 3f) / 1.3f));
                    Color budCol = Color.Lerp(stemCol, petal, Mathf.Clamp01((p - 3.6f) / 0.7f));
                    Ellipsoid(top + topDir * budSize, new Vector3(budSize * 0.75f, budSize * 1.25f, budSize * 0.75f), face, budCol, 8, 5);
                }
                else
                {
                    int count = 5 + (look.Seed % 4);
                    float petalLength = Mathf.Lerp(0.009f, 0.024f, open) * bloom;
                    float tilt = Mathf.Lerp(15f, 78f, open);   // from the stem's axis
                    float centreR = Mathf.Lerp(0.003f, 0.006f, open) * bloom;
                    Vector3 c = top + topDir * 0.002f;
                    for (int k = 0; k < count; k++)
                    {
                        float yaw = k * 360f / count;
                        Vector3 outward = face * (Quaternion.Euler(0f, yaw, 0f) * Vector3.forward);
                        Vector3 axis = Vector3.Cross(topDir, outward);
                        Vector3 dir = Quaternion.AngleAxis(tilt, axis) * topDir;
                        Petal(c, dir, axis, petalLength, petalLength * 0.5f, petal);
                    }
                    Ellipsoid(c + topDir * 0.0015f, new Vector3(centreR, centreR * 0.55f, centreR), face,
                              Color.Lerp(CentreColour, Dry, (1f - health) * 0.7f), 8, 4);
                }
            }
            Apply(mesh);
        }

        // A plain ball (the sun).
        public static void BuildBall(Mesh mesh, float radius, Color colour)
        {
            verts.Clear(); norms.Clear(); cols.Clear(); tris.Clear();
            Ellipsoid(Vector3.zero, Vector3.one * radius, Quaternion.identity, colour, 20, 12);
            Apply(mesh);
        }

        static Color Tint(Color green, float health, float leggy)
        {
            Color c = Color.Lerp(Dry, green, health);
            return Color.Lerp(c, Pale, leggy * 0.6f);
        }

        static void Apply(Mesh mesh)
        {
            mesh.Clear();
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetColors(cols);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
        }

        static int V(Vector3 p, Vector3 n, Color c)
        {
            verts.Add(p); norms.Add(n); cols.Add(c);
            return verts.Count - 1;
        }

        static void Tube(Vector3[] points, Vector3[] dirs, float[] radii, Color colour, int sides)
        {
            int start = verts.Count;
            for (int i = 0; i < points.Length; i++)
            {
                Vector3 d = dirs[i];
                Vector3 u = Vector3.Cross(d, Mathf.Abs(d.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
                Vector3 w = Vector3.Cross(d, u);
                for (int s = 0; s < sides; s++)
                {
                    float a = s * Mathf.PI * 2f / sides;
                    Vector3 n = u * Mathf.Cos(a) + w * Mathf.Sin(a);
                    V(points[i] + n * radii[i], n, colour);
                }
            }
            for (int i = 0; i < points.Length - 1; i++)
                for (int s = 0; s < sides; s++)
                {
                    int a = start + i * sides + s, b = start + i * sides + (s + 1) % sides;
                    int c = a + sides, d = b + sides;
                    tris.Add(a); tris.Add(c); tris.Add(b);
                    tris.Add(b); tris.Add(c); tris.Add(d);
                }
        }

        // A leaf from `root`, reaching out along `outward` and sagging by `sag` degrees, as a pointed oval with a
        // fold along its middle.
        static void Leaf(Vector3 root, Vector3 outward, Vector3 stemDir, float length, float width, float sag, Color colour)
        {
            Vector3 side = Vector3.Cross(stemDir, outward).normalized;
            if (side.sqrMagnitude < 1e-6f) side = Vector3.right;
            // Rises from the stem at ~45 degrees, then sags.
            Vector3 dir = Quaternion.AngleAxis(-(45f - sag), side) * outward;
            Vector3 normal = Vector3.Cross(side, dir).normalized;
            const int rows = 4;
            int start = verts.Count;
            Color tipCol = colour * 1.1f; tipCol.a = 1f;
            for (int i = 0; i <= rows; i++)
            {
                float t = i / (float)rows;
                // Curves down towards the tip.
                Vector3 along = Quaternion.AngleAxis(sag * 0.6f * t, side) * dir;
                Vector3 centre = root + along * (length * t);
                float half = width * 0.5f * Mathf.Sin(Mathf.PI * Mathf.Lerp(0.08f, 1f, t)) * (t < 0.999f ? 1f : 0f);
                Color c = Color.Lerp(colour, tipCol, t);
                V(centre - side * half + normal * (half * 0.25f), normal, c);
                V(centre + normal * 0f, normal, c);
                V(centre + side * half + normal * (half * 0.25f), normal, c);
            }
            for (int i = 0; i < rows; i++)
                for (int k = 0; k < 2; k++)
                {
                    int a = start + i * 3 + k, b = a + 1, c = a + 3, d = b + 3;
                    tris.Add(a); tris.Add(c); tris.Add(b);
                    tris.Add(b); tris.Add(c); tris.Add(d);
                }
        }

        // A petal: a rounded spoon shape from `root` along `dir`, flat across `side`.
        static void Petal(Vector3 root, Vector3 dir, Vector3 side, float length, float width, Color colour)
        {
            side = side.normalized;
            Vector3 normal = Vector3.Cross(side, dir).normalized;
            const int rows = 4;
            int start = verts.Count;
            Color inner = Color.Lerp(colour, Color.white, 0.15f);
            for (int i = 0; i <= rows; i++)
            {
                float t = i / (float)rows;
                Vector3 centre = root + dir * (length * t) + normal * (length * 0.12f * t * t);
                float half = width * 0.5f * Mathf.Sqrt(Mathf.Sin(Mathf.PI * Mathf.Lerp(0.15f, 0.92f, t)));
                Color c = Color.Lerp(inner, colour, t);
                V(centre - side * half, normal, c);
                V(centre + side * half, normal, c);
            }
            for (int i = 0; i < rows; i++)
            {
                int a = start + i * 2, b = a + 1, c = a + 2, d = a + 3;
                tris.Add(a); tris.Add(c); tris.Add(b);
                tris.Add(b); tris.Add(c); tris.Add(d);
            }
        }

        static void Ellipsoid(Vector3 centre, Vector3 radii, Quaternion rotation, Color colour, int around, int rings)
        {
            int start = verts.Count;
            for (int r = 0; r <= rings; r++)
            {
                float v = Mathf.PI * r / rings;
                for (int a = 0; a <= around; a++)
                {
                    float u = Mathf.PI * 2f * a / around;
                    Vector3 unit = new Vector3(Mathf.Sin(v) * Mathf.Cos(u), Mathf.Cos(v), Mathf.Sin(v) * Mathf.Sin(u));
                    Vector3 p = Vector3.Scale(unit, radii);
                    Vector3 n = new Vector3(unit.x / Mathf.Max(1e-5f, radii.x), unit.y / Mathf.Max(1e-5f, radii.y), unit.z / Mathf.Max(1e-5f, radii.z)).normalized;
                    V(centre + rotation * p, rotation * n, colour);
                }
            }
            for (int r = 0; r < rings; r++)
                for (int a = 0; a < around; a++)
                {
                    int i0 = start + r * (around + 1) + a, i1 = i0 + 1, i2 = i0 + around + 1, i3 = i2 + 1;
                    tris.Add(i0); tris.Add(i1); tris.Add(i2);
                    tris.Add(i1); tris.Add(i3); tris.Add(i2);
                }
        }
    }
}
