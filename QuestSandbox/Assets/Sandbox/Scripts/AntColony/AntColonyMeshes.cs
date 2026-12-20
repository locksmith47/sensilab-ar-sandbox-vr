//
//  AntColonyMeshes.cs
//
//  Low-poly meshes for the ant colony, built in code (the original's spider and grasshopper were Asset Store
//  models, which can't go in this repository): the ants (a frame of their walk each), the water quad, a spider's and a
//  grasshopper's bodies (their legs are separate segments posed each frame), a blueberry, the food piles, the
//  nest mound and the crumb an ant carries. Vertex colour alpha 1 marks parts tinted by the instance colour
//  (AntBody.shader). Sizes are about 1 unit; AntColonyRenderer scales them.
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using System.Collections.Generic;
using UnityEngine;

namespace ARSandbox.AntColony
{
    public static class AntColonyMeshes
    {
        public class Builder
        {
            private readonly List<Vector3> v = new List<Vector3>();
            private readonly List<Vector3> n = new List<Vector3>();
            private readonly List<Color> c = new List<Color>();
            private readonly List<int> t = new List<int>();

            public void Tri(Vector3 a, Vector3 b, Vector3 d, Color col)
            {
                Vector3 normal = Vector3.Cross(b - a, d - a).normalized;
                int i = v.Count;
                v.Add(a); v.Add(b); v.Add(d);
                n.Add(normal); n.Add(normal); n.Add(normal);
                c.Add(col); c.Add(col); c.Add(col);
                t.Add(i); t.Add(i + 1); t.Add(i + 2);
            }

            public void Quad(Vector3 a, Vector3 b, Vector3 d, Vector3 e, Color col)
            {
                Tri(a, b, d, col);
                Tri(a, d, e, col);
            }

            // A low-poly ellipsoid, flat shaded. `colour(p)` picks each face's colour from its centre (unit sphere).
            public void Ellipsoid(Vector3 centre, Vector3 radii, int rings, int segments, System.Func<Vector3, Color> colour)
            {
                for (int r = 0; r < rings; r++)
                {
                    float a0 = Mathf.PI * r / rings - Mathf.PI / 2, a1 = Mathf.PI * (r + 1) / rings - Mathf.PI / 2;
                    for (int s = 0; s < segments; s++)
                    {
                        float b0 = 2 * Mathf.PI * s / segments, b1 = 2 * Mathf.PI * (s + 1) / segments;
                        Vector3 p00 = Sphere(a0, b0), p01 = Sphere(a0, b1), p10 = Sphere(a1, b0), p11 = Sphere(a1, b1);
                        Color col = colour((p00 + p01 + p10 + p11).normalized);
                        Vector3 q00 = centre + Vector3.Scale(p00, radii), q01 = centre + Vector3.Scale(p01, radii);
                        Vector3 q10 = centre + Vector3.Scale(p10, radii), q11 = centre + Vector3.Scale(p11, radii);
                        if (r == 0) Tri(q00, q11, q10, col);
                        else if (r == rings - 1) Tri(q00, q01, q11, col);
                        else Quad(q00, q01, q11, q10, col);
                    }
                }
            }

            public void Ellipsoid(Vector3 centre, Vector3 radii, int rings, int segments, Color col)
            {
                Ellipsoid(centre, radii, rings, segments, p => col);
            }

            private static Vector3 Sphere(float lat, float lon)
            {
                return new Vector3(Mathf.Cos(lat) * Mathf.Cos(lon), Mathf.Sin(lat), Mathf.Cos(lat) * Mathf.Sin(lon));
            }

            public void Box(Vector3 centre, Vector3 size, Quaternion rot, Color col)
            {
                Vector3 h = size * 0.5f;
                Vector3[] p = new Vector3[8];
                for (int i = 0; i < 8; i++)
                    p[i] = centre + rot * new Vector3((i & 1) != 0 ? h.x : -h.x, (i & 2) != 0 ? h.y : -h.y, (i & 4) != 0 ? h.z : -h.z);
                Quad(p[0], p[2], p[3], p[1], col);   // -z
                Quad(p[4], p[5], p[7], p[6], col);   // +z
                Quad(p[0], p[4], p[6], p[2], col);   // -x
                Quad(p[1], p[3], p[7], p[5], col);   // +x
                Quad(p[0], p[1], p[5], p[4], col);   // -y
                Quad(p[2], p[6], p[7], p[3], col);   // +y
            }

            // A thin three-sided prism from a (thickness ta) to b (thickness tb), no end caps: a leg segment,
            // antenna or mandible.
            public void Limb(Vector3 a, Vector3 b, float ta, float tb, Color col)
            {
                Vector3 d = b - a;
                if (d.sqrMagnitude < 1e-10f) return;
                Vector3 f = d.normalized;
                Vector3 side = Vector3.Cross(Mathf.Abs(f.y) > 0.9f ? Vector3.forward : Vector3.up, f).normalized;
                Vector3 up = Vector3.Cross(f, side);
                Vector3[] o = new Vector3[3];
                for (int k = 0; k < 3; k++)
                {
                    float ang = k * 2f * Mathf.PI / 3f + Mathf.PI / 2f;
                    o[k] = side * Mathf.Cos(ang) + up * Mathf.Sin(ang);
                }
                for (int k = 0; k < 3; k++)
                {
                    int j = (k + 1) % 3;
                    Quad(a + o[k] * ta * 0.5f, a + o[j] * ta * 0.5f, b + o[j] * tb * 0.5f, b + o[k] * tb * 0.5f, col);
                }
            }

            // A flat strip from a (width wa) to b (width wb), as level as it can be, so it's widest from above.
            public void Strip(Vector3 a, Vector3 b, float wa, float wb, Color col)
            {
                Vector3 side = Vector3.Cross(Vector3.up, b - a).normalized * 0.5f;
                Quad(a - side * wa, a + side * wa, b + side * wb, b - side * wb, col);
            }

            public Mesh ToMesh(string name)
            {
                var m = new Mesh { name = name };
                m.SetVertices(v);
                m.SetNormals(n);
                m.SetColors(c);
                m.SetTriangles(t, 0);
                m.RecalculateBounds();
                m.UploadMeshData(true);
                return m;
            }
        }

        private static readonly Color Tinted = new Color(1, 1, 1, 1);

        public const int Forager = 0, Soldier = 1, Queen = 2;
        public const int AntFrames = 6;

        // An ant 1 long (+z forward, from z = -0.5 to 0.5) standing on its feet at y = 0: gaster, petiole node,
        // thorax, head with eyes, mandibles and elbowed antennae, and six legs posed at `frame` (0..AntFrames-1)
        // of an alternating-tripod walk. Soldiers have a big head and jaws, the queen a long, heavy gaster.
        // `dead`: legs curled in (drawn upside down by the renderer). Body tinted by the instance colour (the
        // gaster a little darker), eyes fixed.
        public static Mesh Ant(int caste, int frame, bool dead)
        {
            var b = new Builder();
            Color body = Tinted;
            Color gaster = new Color(0.62f, 0.62f, 0.62f, 1);
            Color legCol = new Color(0.85f, 0.85f, 0.85f, 1);
            Color eye = new Color(0.02f, 0.02f, 0.02f, 0);
            bool soldier = caste == Soldier, queen = caste == Queen;

            float headR = soldier ? 0.13f : 0.095f;
            Vector3 head = new Vector3(0, 0.19f, soldier ? 0.3f : 0.28f);
            Vector3 thorax = new Vector3(0, 0.18f, queen ? 0.1f : 0.05f);
            Vector3 thoraxR = queen ? new Vector3(0.09f, 0.09f, 0.14f) : new Vector3(0.065f, 0.07f, 0.13f);
            Vector3 gasterC = queen ? new Vector3(0, 0.19f, -0.25f) : new Vector3(0, 0.18f, -0.28f);
            Vector3 gasterR = queen ? new Vector3(0.15f, 0.14f, 0.25f) : new Vector3(0.12f, 0.115f, 0.19f);

            b.Ellipsoid(gasterC, gasterR, 4, 7, gaster);
            b.Ellipsoid(new Vector3(0, 0.16f, queen ? -0.04f : -0.07f), new Vector3(0.04f, 0.05f, 0.04f), 3, 4, body);
            b.Ellipsoid(thorax, thoraxR, 3, 6, body);
            b.Ellipsoid(head, new Vector3(headR, headR * 0.85f, headR * 1.05f), 4, 6, body);
            for (int i = -1; i <= 1; i += 2)
            {
                b.Ellipsoid(head + new Vector3(i * headR * 0.85f, headR * 0.2f, headR * 0.35f), Vector3.one * 0.025f, 2, 4, eye);
                // Mandibles, closing in front of the head.
                float jaw = soldier ? 1.6f : 1f;
                Vector3 jawRoot = head + new Vector3(i * headR * 0.45f, -headR * 0.35f, headR * 0.8f);
                b.Limb(jawRoot, jawRoot + new Vector3(-i * 0.03f, -0.01f, 0.08f) * jaw, 0.035f * jaw, 0.015f, body);
                // Antennae: scape up and out, then the funiculus forward.
                Vector3 ant0 = head + new Vector3(i * headR * 0.4f, headR * 0.5f, headR * 0.6f);
                Vector3 ant1 = ant0 + new Vector3(i * 0.1f, 0.1f, 0.04f);
                Vector3 ant2 = ant1 + (dead ? new Vector3(i * 0.02f, -0.05f, 0.08f) : new Vector3(i * 0.05f, -0.02f, 0.17f));
                b.Limb(ant0, ant1, 0.022f, 0.016f, legCol);
                b.Limb(ant1, ant2, 0.016f, 0.012f, legCol);
            }

            // Legs: front, middle and hind, from the thorax. Tripods: left front, right middle, left hind swing
            // together, then the others.
            float[] hipZ = { 0.1f, 0.04f, -0.03f };
            Vector3[] footRest = { new Vector3(0.27f, 0, 0.33f), new Vector3(0.33f, 0, 0.03f), new Vector3(0.3f, 0, -0.33f) };
            float cycle = 2f * Mathf.PI * frame / AntFrames;
            for (int i = -1; i <= 1; i += 2)
            {
                for (int l = 0; l < 3; l++)
                {
                    Vector3 hip = new Vector3(i * 0.05f, 0.14f, hipZ[l] + (queen ? 0.05f : 0f));
                    Vector3 foot, knee;
                    if (dead)
                    {
                        // Curled in under the (upturned) body.
                        knee = hip + new Vector3(i * 0.12f, -0.1f, (l - 1) * -0.05f);
                        foot = hip + new Vector3(i * 0.05f, -0.2f, (l - 1) * -0.08f);
                    }
                    else
                    {
                        bool groupA = (l == 1) == (i > 0);
                        float ph = cycle + (groupA ? 0f : Mathf.PI);
                        foot = footRest[l];
                        foot.x *= i;
                        foot.z += Mathf.Sin(ph) * 0.09f;
                        foot.y = Mathf.Max(0f, Mathf.Cos(ph)) * 0.05f;
                        knee = Vector3.Lerp(hip, foot, 0.45f);
                        knee.x = i * Mathf.Max(Mathf.Abs(knee.x), Mathf.Abs(foot.x) * 0.7f);
                        knee.y = 0.27f + foot.y * 0.5f;
                    }
                    b.Limb(hip, knee, 0.03f, 0.022f, legCol);
                    b.Limb(knee, foot, 0.022f, 0.012f, legCol);
                }
            }
            string name = (caste == Soldier ? "Soldier" : caste == Queen ? "Queen" : "Ant") + (dead ? " (dead)" : " " + frame);
            return b.ToMesh("Ant Colony " + name);
        }

        // The same ant for further off: no eyes, jaws or waist, coarser body parts, and legs and antennae that are
        // flat strips (both faces are drawn) instead of prisms. About a third of the triangles.
        public static Mesh SimpleAnt(int caste, int frame)
        {
            if (caste == Queen) return Ant(caste, frame, false);    // there's only one
            var b = new Builder();
            Color legCol = new Color(0.85f, 0.85f, 0.85f, 1);
            bool soldier = caste == Soldier;
            float headR = soldier ? 0.14f : 0.1f;
            Vector3 head = new Vector3(0, 0.19f, soldier ? 0.3f : 0.28f);
            b.Ellipsoid(new Vector3(0, 0.18f, -0.28f), new Vector3(0.125f, 0.12f, 0.2f), 3, 5, new Color(0.62f, 0.62f, 0.62f, 1));
            b.Ellipsoid(new Vector3(0, 0.18f, 0.03f), new Vector3(0.07f, 0.075f, 0.16f), 2, 4, Tinted);
            b.Ellipsoid(head, new Vector3(headR, headR * 0.85f, headR * (soldier ? 1.5f : 1.2f)), 3, 4, Tinted);
            float[] hipZ = { 0.1f, 0.04f, -0.03f };
            Vector3[] footRest = { new Vector3(0.27f, 0, 0.33f), new Vector3(0.33f, 0, 0.03f), new Vector3(0.3f, 0, -0.33f) };
            float cycle = 2f * Mathf.PI * frame / AntFrames;
            for (int i = -1; i <= 1; i += 2)
            {
                Vector3 ant0 = head + new Vector3(i * headR * 0.4f, headR * 0.4f, headR * 0.6f), ant1 = ant0 + new Vector3(i * 0.13f, 0.07f, 0.2f);
                b.Strip(ant0, ant1, 0.022f, 0.016f, legCol);
                for (int l = 0; l < 3; l++)
                {
                    float ph = cycle + ((l == 1) == (i > 0) ? 0f : Mathf.PI);
                    Vector3 hip = new Vector3(i * 0.05f, 0.14f, hipZ[l]);
                    Vector3 foot = footRest[l];
                    foot.x *= i;
                    foot.z += Mathf.Sin(ph) * 0.09f;
                    foot.y = Mathf.Max(0f, Mathf.Cos(ph)) * 0.05f;
                    Vector3 knee = Vector3.Lerp(hip, foot, 0.45f);
                    knee.x = i * Mathf.Max(Mathf.Abs(knee.x), Mathf.Abs(foot.x) * 0.7f);
                    knee.y = 0.27f + foot.y * 0.5f;
                    b.Strip(hip, knee, 0.034f, 0.026f, legCol);
                    b.Strip(knee, foot, 0.026f, 0.015f, legCol);
                }
            }
            return b.ToMesh("Ant Colony " + (soldier ? "Soldier" : "Ant") + " simple " + frame);
        }

        // A quad on the x/z plane, 1 x 1, centred; uv v runs along +z.
        public static Mesh Quad()
        {
            var m = new Mesh { name = "Ant Sprite Quad" };
            m.vertices = new[] { new Vector3(-0.5f, 0, -0.5f), new Vector3(0.5f, 0, -0.5f), new Vector3(-0.5f, 0, 0.5f), new Vector3(0.5f, 0, 0.5f) };
            m.normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up };
            m.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) };
            m.triangles = new[] { 0, 2, 1, 1, 2, 3 };
            m.RecalculateBounds();
            m.UploadMeshData(true);
            return m;
        }

        // A leg segment: a tapering four-sided prism from z = 0 (1 thick) to z = 1 (0.6 thick), tinted.
        public static Mesh LegSegment()
        {
            var b = new Builder();
            float a = 0.5f, e = 0.3f;
            Vector3[] s = { new Vector3(-a, -a, 0), new Vector3(a, -a, 0), new Vector3(a, a, 0), new Vector3(-a, a, 0) };
            Vector3[] f = { new Vector3(-e, -e, 1), new Vector3(e, -e, 1), new Vector3(e, e, 1), new Vector3(-e, e, 1) };
            for (int i = 0; i < 4; i++)
            {
                int j = (i + 1) % 4;
                b.Quad(s[i], s[j], f[j], f[i], Tinted);
            }
            b.Quad(f[0], f[1], f[2], f[3], Tinted);
            return b.ToMesh("Ant Colony Leg");
        }

        // A spider about 1 long (+z forward), resting with its belly at y = 0: a big abdomen with a red mark, the
        // cephalothorax, fangs and eyes. Body tinted (instance colour), marks fixed.
        public static Mesh Spider()
        {
            var b = new Builder();
            Color mark = new Color(0.75f, 0.08f, 0.06f, 0);
            Color eye = new Color(0.05f, 0.05f, 0.05f, 0);
            Color fang = new Color(0.25f, 0.12f, 0.08f, 0);
            b.Ellipsoid(new Vector3(0, 0.3f, -0.3f), new Vector3(0.3f, 0.26f, 0.36f), 6, 10,
                        p => (p.y > 0.55f && Mathf.Abs(p.x) < 0.3f && p.z < 0.2f && p.z > -0.6f) ? mark : Tinted);
            b.Ellipsoid(new Vector3(0, 0.22f, 0.16f), new Vector3(0.2f, 0.14f, 0.22f), 5, 8, Tinted);
            b.Ellipsoid(new Vector3(0, 0.25f, 0.36f), new Vector3(0.11f, 0.09f, 0.09f), 4, 6, Tinted);
            for (int i = -1; i <= 1; i += 2)
            {
                b.Ellipsoid(new Vector3(0.04f * i, 0.3f, 0.43f), new Vector3(0.025f, 0.025f, 0.025f), 3, 4, eye);
                b.Ellipsoid(new Vector3(0.08f * i, 0.29f, 0.4f), new Vector3(0.02f, 0.02f, 0.02f), 3, 4, eye);
                b.Box(new Vector3(0.04f * i, 0.16f, 0.45f), new Vector3(0.035f, 0.08f, 0.035f), Quaternion.Euler(25, 0, 0), fang);
            }
            return b.ToMesh("Ant Colony Spider");
        }

        // A grasshopper about 1 long (+z forward), belly at y = 0: a long abdomen, thorax, head with big eyes,
        // folded wings and antennae. Body tinted, wings and eyes fixed.
        public static Mesh Grasshopper()
        {
            var b = new Builder();
            Color wing = new Color(0.32f, 0.45f, 0.18f, 0);
            Color eye = new Color(0.35f, 0.2f, 0.1f, 0);
            Color feeler = new Color(0.3f, 0.35f, 0.15f, 0);
            b.Ellipsoid(new Vector3(0, 0.16f, -0.18f), new Vector3(0.1f, 0.11f, 0.34f), 5, 8, Tinted);
            b.Ellipsoid(new Vector3(0, 0.2f, 0.17f), new Vector3(0.11f, 0.13f, 0.14f), 5, 8, Tinted);
            b.Ellipsoid(new Vector3(0, 0.21f, 0.36f), new Vector3(0.08f, 0.1f, 0.09f), 5, 7, Tinted);
            for (int i = -1; i <= 1; i += 2)
            {
                b.Ellipsoid(new Vector3(0.07f * i, 0.25f, 0.38f), new Vector3(0.03f, 0.04f, 0.035f), 3, 5, eye);
                b.Box(new Vector3(0.04f * i, 0.36f, 0.55f), new Vector3(0.012f, 0.012f, 0.4f), Quaternion.Euler(-25, 12 * i, 0), feeler);
                // A wing along each side of the back.
                Vector3 root = new Vector3(0.03f * i, 0.29f, 0.12f);
                b.Tri(root, new Vector3(0.1f * i, 0.24f, -0.5f), new Vector3(0.01f * i, 0.3f, -0.52f), wing);
            }
            return b.ToMesh("Ant Colony Grasshopper");
        }

        // A blueberry, 1 across, sitting on y = 0, with its dark crown on top. Tinted.
        public static Mesh Berry()
        {
            var b = new Builder();
            Color crown = new Color(0.15f, 0.12f, 0.2f, 0);
            b.Ellipsoid(new Vector3(0, 0.45f, 0), new Vector3(0.5f, 0.45f, 0.5f), 6, 10, p => p.y > 0.88f ? crown : Tinted);
            return b.ToMesh("Ant Colony Berry");
        }

        // A chunk of strawberry: red outside with pips, paler where it was bitten off. About 1 across, on y = 0.
        public static Mesh StrawberryPiece()
        {
            var b = new Builder();
            Color red = new Color(0.86f, 0.1f, 0.1f, 0), flesh = new Color(1f, 0.62f, 0.55f, 0);
            b.Ellipsoid(new Vector3(0, 0.4f, 0), new Vector3(0.45f, 0.4f, 0.5f), 5, 8, p => p.x < -0.45f ? flesh : red);
            Pips(b, new Vector3(0, 0.4f, 0), new Vector3(0.45f, 0.4f, 0.5f), 12, 0.07f, p => p.x > -0.35f);
            return b.ToMesh("Ant Colony Strawberry Piece");
        }

        // A few drupelets of a raspberry, about 1 across, on y = 0.
        public static Mesh RaspberryPiece()
        {
            var b = new Builder();
            Vector3[] at = { new Vector3(-0.2f, 0.25f, -0.15f), new Vector3(0.22f, 0.25f, -0.12f), new Vector3(0.02f, 0.25f, 0.24f), new Vector3(0.02f, 0.55f, 0f) };
            for (int i = 0; i < at.Length; i++)
                b.Ellipsoid(at[i], Vector3.one * 0.27f, 4, 7, Color.Lerp(new Color(0.75f, 0.06f, 0.2f, 0), new Color(0.9f, 0.2f, 0.35f, 0), i * 0.3f));
            return b.ToMesh("Ant Colony Raspberry Piece");
        }

        // Pips over an ellipsoid, evenly spread.
        private static void Pips(Builder b, Vector3 centre, Vector3 radii, int count, float size, System.Func<Vector3, bool> where)
        {
            for (int i = 0; i < count; i++)
            {
                float y = 1f - 2f * (i + 0.5f) / count, r = Mathf.Sqrt(1f - y * y), a = i * 2.39996f;
                var d = new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r);
                if (!where(d)) continue;
                Vector3 n = new Vector3(d.x / radii.x, d.y / radii.y, d.z / radii.z).normalized;
                b.Box(centre + Vector3.Scale(d, radii), new Vector3(size * 0.6f, size, size * 0.4f), Quaternion.LookRotation(n), new Color(1f, 0.85f, 0.4f, 0));
            }
        }

        // A lump of dirt by a nest, tinted.
        public static Mesh Bit()
        {
            var b = new Builder();
            b.Ellipsoid(Vector3.zero, new Vector3(0.5f, 0.4f, 0.6f), 3, 5, Tinted);
            return b.ToMesh("Ant Colony Crumb");
        }

        // What one ant carries from a pile, like what the pile is made of (tinted): a seed, a sugar crystal, a crumb.
        public static Mesh Carried(int type)
        {
            var b = new Builder();
            if (type == FoodSource.Seeds) b.Ellipsoid(Vector3.zero, new Vector3(0.3f, 0.25f, 0.65f), 3, 5, Tinted);
            else if (type == FoodSource.Sugar) b.Box(Vector3.zero, Vector3.one * 0.75f, Quaternion.Euler(20, 35, 10), Tinted);
            else b.Box(Vector3.zero, new Vector3(0.95f, 0.6f, 0.75f), Quaternion.Euler(8, 25, 12), Tinted);
            return b.ToMesh("Ant Colony Carried " + type);
        }

        // An ant egg (tinted): a smooth oval, long along z.
        public static Mesh Egg()
        {
            var b = new Builder();
            b.Ellipsoid(Vector3.zero, new Vector3(0.36f, 0.33f, 0.6f), 4, 7, Tinted);
            return b.ToMesh("Ant Colony Carried Egg");
        }

        // Food piles, about 1 across, on y = 0. (Fixed colours; the same seeds each time.)
        public static Mesh Food(int type)
        {
            var b = new Builder();
            var rng = new System.Random(17 + type);
            float R() { return (float)rng.NextDouble(); }
            switch (type)
            {
                case FoodSource.Raspberry:
                {
                    // A raspberry lying on its side: drupelets over a dome, leaves at the base.
                    Color leaf = new Color(0.25f, 0.5f, 0.18f, 0);
                    for (int i = 0; i < 6; i++)
                    {
                        float a = i * 60f + 15f;
                        Vector3 d = Quaternion.Euler(0, a, 0) * Vector3.forward;
                        b.Tri(new Vector3(0, 0.05f, 0), d * 0.5f + Vector3.up * 0.02f + Quaternion.Euler(0, 90, 0) * d * 0.12f,
                              d * 0.5f + Vector3.up * 0.02f - Quaternion.Euler(0, 90, 0) * d * 0.12f, leaf);
                    }
                    for (int ring = 0; ring < 4; ring++)
                    {
                        float lat = 10f + ring * 22f;
                        int count = 9 - ring * 2;
                        for (int k = 0; k < count; k++)
                        {
                            float lon = k * 360f / count + ring * 17f;
                            Vector3 p = Quaternion.Euler(-lat, lon, 0) * Vector3.forward;
                            Vector3 centre = new Vector3(p.x * 0.33f, 0.3f + p.y * 0.3f, p.z * 0.33f);
                            Color red = Color.Lerp(new Color(0.75f, 0.06f, 0.15f, 0), new Color(0.9f, 0.2f, 0.3f, 0), R());
                            b.Ellipsoid(centre, Vector3.one * 0.1f, 3, 5, red);
                        }
                    }
                    b.Ellipsoid(new Vector3(0, 0.62f, 0), Vector3.one * 0.1f, 3, 5, new Color(0.85f, 0.15f, 0.25f, 0));
                    break;
                }
                case FoodSource.Blueberries:
                {
                    // A heap of them.
                    Color crown = new Color(0.12f, 0.1f, 0.2f, 0);
                    for (int i = 0; i < 12; i++)
                    {
                        float r = i < 7 ? 0.33f : i < 11 ? 0.18f : 0f, a = i * 51.4f + (i >= 7 ? 40f : 0f) * i;
                        Vector3 c = Quaternion.Euler(0, a, 0) * new Vector3(r, 0, 0);
                        c.y = i < 7 ? 0.14f : i < 11 ? 0.34f : 0.52f;
                        Color blue = Color.Lerp(new Color(0.2f, 0.22f, 0.52f, 0), new Color(0.3f, 0.32f, 0.65f, 0), R());
                        b.Ellipsoid(c, Vector3.one * 0.16f, 4, 7, p => p.y > 0.85f ? crown : blue);
                    }
                    break;
                }
                case FoodSource.Strawberry:
                {
                    // One big strawberry on its side, pointing along +z, with its leaves at the other end.
                    Color red = new Color(0.86f, 0.1f, 0.1f, 0), pip = new Color(1f, 0.85f, 0.4f, 0), leaf = new Color(0.25f, 0.55f, 0.18f, 0);
                    const int along = 8, around = 12;
                    float Radius(float t) { return 0.34f * Mathf.Sqrt(Mathf.Clamp01(t / 0.18f)) * Mathf.Pow(Mathf.Clamp01((1f - t) / 0.82f), 0.6f); }
                    Vector3 At(float t, float turn)
                    {
                        float r = t < 0.18f ? 0.34f * Mathf.Sin(t / 0.18f * Mathf.PI / 2f) : Radius(t);
                        return new Vector3(Mathf.Cos(turn) * r, 0.32f + Mathf.Sin(turn) * r, -0.42f + t * 0.95f);
                    }
                    for (int i = 0; i < along; i++)
                        for (int k = 0; k < around; k++)
                        {
                            float t0 = (float)i / along, t1 = (float)(i + 1) / along, a0 = 2 * Mathf.PI * k / around, a1 = 2 * Mathf.PI * (k + 1) / around;
                            b.Quad(At(t0, a0), At(t0, a1), At(t1, a1), At(t1, a0), red);
                        }
                    for (int i = 1; i < 7; i++)
                        for (int k = 0; k < 8; k++)
                        {
                            float t = i / 7.5f + 0.02f, turn = 2 * Mathf.PI * (k + (i % 2) * 0.5f) / 8;
                            b.Box(At(t, turn), new Vector3(0.028f, 0.028f, 0.045f), Quaternion.Euler(0, 0, turn * Mathf.Rad2Deg), pip);
                        }
                    for (int i = 0; i < 7; i++)
                    {
                        Quaternion q = Quaternion.Euler(0, 0, i * 360f / 7f);
                        Vector3 root = new Vector3(0, 0.32f, -0.43f);
                        b.Tri(root + q * new Vector3(-0.05f, 0.04f, 0), root + q * new Vector3(0.05f, 0.04f, 0), root + q * new Vector3(0, 0.36f, 0.1f), leaf);
                    }
                    b.Limb(new Vector3(0, 0.32f, -0.42f), new Vector3(0, 0.36f, -0.6f), 0.05f, 0.04f, leaf);
                    break;
                }
                case FoodSource.Seeds:
                {
                    for (int i = 0; i < 36; i++)
                    {
                        float r = Mathf.Sqrt(R()) * 0.42f, a = R() * 360f;
                        Vector3 c = Quaternion.Euler(0, a, 0) * new Vector3(r, 0, 0);
                        c.y = 0.04f + (0.45f - r) * 0.45f * R();
                        Color seed = Color.Lerp(new Color(0.42f, 0.25f, 0.09f, 0), new Color(0.22f, 0.13f, 0.06f, 0), R());
                        Quaternion q = Quaternion.Euler(R() * 40 - 20, R() * 360, 0);
                        b.Box(c, new Vector3(0.07f, 0.05f, 0.14f), q, seed);
                    }
                    break;
                }
                case FoodSource.Sugar:
                {
                    for (int i = 0; i < 30; i++)
                    {
                        float r = Mathf.Sqrt(R()) * 0.4f, a = R() * 360f;
                        Vector3 c = Quaternion.Euler(0, a, 0) * new Vector3(r, 0, 0);
                        c.y = 0.05f + (0.42f - r) * 0.5f * R();
                        float shade = 0.88f + 0.12f * R();
                        b.Box(c, Vector3.one * (0.08f + 0.04f * R()), Quaternion.Euler(R() * 90, R() * 90, R() * 90), new Color(shade, shade, shade * 0.97f, 0));
                    }
                    break;
                }
                default:
                {
                    for (int i = 0; i < 12; i++)
                    {
                        float r = Mathf.Sqrt(R()) * 0.36f, a = R() * 360f;
                        Vector3 c = Quaternion.Euler(0, a, 0) * new Vector3(r, 0, 0);
                        c.y = 0.07f + (0.4f - r) * 0.35f * R();
                        Color crumb = Color.Lerp(new Color(0.9f, 0.62f, 0.25f, 0), new Color(0.62f, 0.36f, 0.14f, 0), R());
                        b.Box(c, new Vector3(0.12f + 0.1f * R(), 0.09f + 0.05f * R(), 0.12f + 0.1f * R()), Quaternion.Euler(R() * 30, R() * 360, R() * 30), crumb);
                    }
                    break;
                }
            }
            return b.ToMesh("Ant Colony Food " + type);
        }
    }
}
