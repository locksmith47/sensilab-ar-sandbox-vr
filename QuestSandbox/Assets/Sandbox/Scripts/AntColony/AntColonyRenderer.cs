//
//  AntColonyRenderer.cs
//
//  Draws the ant colony on the tray (SandboxVRCamera.DrawOnTray): the ants as the original sandbox's top-down
//  sprites on quads that lie on the slope under them (walk-cycle frames while they move), the crumbs they carry,
//  spiders and grasshoppers (bodies plus leg segments posed each frame), berries, food piles and nests (low-poly
//  meshes, AntColonyMeshes), then the water level and the scent trails over the sand. Everything is instanced:
//  instances are gathered once a frame in Build and the draws added to the tray's command buffer in Draw.
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ARSandbox.AntColony
{
    public class AntColonyRenderer
    {
        public float AntLengthMetres = 0.011f;
        public float SoldierLengthMetres = 0.014f;
        public float QueenLengthMetres = 0.02f;
        public bool ShowScent;

        private const int Chunk = 1023;
        private const float U = AntColonySim.UnitMetres;

        private class Batch
        {
            public Mesh Mesh;
            public Material Material;
            public Texture Texture;
            public int Count;
            public readonly List<Matrix4x4[]> Matrices = new List<Matrix4x4[]>();
            public readonly List<Vector4[]> Colours = new List<Vector4[]>();
            public readonly List<Vector4[]> Rects = new List<Vector4[]>();
            public readonly List<MaterialPropertyBlock> Blocks = new List<MaterialPropertyBlock>();

            public void Add(Matrix4x4 m, Color c, Vector4 rect)
            {
                int k = Count / Chunk, i = Count % Chunk;
                if (k >= Matrices.Count)
                {
                    Matrices.Add(new Matrix4x4[Chunk]);
                    Colours.Add(new Vector4[Chunk]);
                    Rects.Add(new Vector4[Chunk]);
                    Blocks.Add(new MaterialPropertyBlock());
                }
                Matrices[k][i] = m;
                Colours[k][i] = c;
                Rects[k][i] = rect;
                Count++;
            }

            public void Draw(CommandBuffer buffer, Vector4 light, bool sprite)
            {
                for (int k = 0; k * Chunk < Count; k++)
                {
                    int n = Mathf.Min(Chunk, Count - k * Chunk);
                    MaterialPropertyBlock b = Blocks[k];
                    b.SetVectorArray("_Color", Colours[k]);
                    if (sprite)
                    {
                        b.SetVectorArray("_UVRect", Rects[k]);
                        b.SetTexture("_MainTex", Texture);
                    }
                    b.SetVector("_LightDir", light);
                    buffer.DrawMeshInstanced(Mesh, 0, Material, 0, Matrices[k], n, b);
                }
            }
        }

        private Material spriteMaterial, bodyMaterial, overlayMaterial;
        private Batch walk, soldier, queen, deadAnt, deadAnt2, deadSoldier;
        private Batch bits, berries, spiders, hoppers, legs, nests, brokenNests;
        private readonly Batch[] foods = new Batch[FoodSource.Types];
        private readonly List<Batch> spriteBatches = new List<Batch>();
        private readonly List<Batch> bodyBatches = new List<Batch>();
        private Mesh waterQuad, scentMesh;
        private MaterialPropertyBlock overlayBlock;
        private Vector3[] scentVerts;
        private float nextScentMesh;
        private bool failed;
        private Matrix4x4 trayToWorld;
        private Vector2 half;
        private AntColonySim sim;

        public bool Ready { get { return spriteMaterial != null; } }

        public bool EnsureResources()
        {
            if (spriteMaterial != null) return true;
            if (failed) return false;
            Shader sprite = Resources.Load<Shader>("AntColony/AntSprite");
            Shader body = Resources.Load<Shader>("AntColony/AntBody");
            Shader overlay = Resources.Load<Shader>("AntColony/AntOverlay");
            if (sprite == null || body == null || overlay == null || !sprite.isSupported || !body.isSupported || !SystemInfo.supportsInstancing)
            {
                Debug.LogWarning("[AntColony] Shaders missing or instancing unsupported; the colony can't be drawn");
                failed = true;
                return false;
            }
            spriteMaterial = new Material(sprite) { name = "Ant Sprites", enableInstancing = true };
            bodyMaterial = new Material(body) { name = "Ant Colony Bodies", enableInstancing = true };
            overlayMaterial = new Material(overlay) { name = "Ant Colony Overlay" };
            overlayBlock = new MaterialPropertyBlock();

            Mesh quad = AntColonyMeshes.Quad();
            walk = SpriteBatch(quad, "AntColony/AntWalk");
            soldier = SpriteBatch(quad, "AntColony/SoldierAnt");
            queen = SpriteBatch(quad, "AntColony/QueenAnt");
            deadAnt = SpriteBatch(quad, "AntColony/DeadAnt");
            deadAnt2 = SpriteBatch(quad, "AntColony/DeadAnt2");
            deadSoldier = SpriteBatch(quad, "AntColony/DeadSoldierAnt");

            bits = BodyBatch(AntColonyMeshes.Bit());
            berries = BodyBatch(AntColonyMeshes.Berry());
            spiders = BodyBatch(AntColonyMeshes.Spider());
            hoppers = BodyBatch(AntColonyMeshes.Grasshopper());
            legs = BodyBatch(AntColonyMeshes.LegSegment());
            nests = BodyBatch(AntColonyMeshes.Nest(false));
            brokenNests = BodyBatch(AntColonyMeshes.Nest(true));
            for (int i = 0; i < foods.Length; i++) foods[i] = BodyBatch(AntColonyMeshes.Food(i));

            waterQuad = AntColonyMeshes.Quad();
            return true;
        }

        private Batch SpriteBatch(Mesh quad, string texture)
        {
            var b = new Batch { Mesh = quad, Material = spriteMaterial, Texture = Resources.Load<Texture2D>(texture) };
            if (b.Texture == null) Debug.LogWarning("[AntColony] Missing sprite " + texture);
            spriteBatches.Add(b);
            return b;
        }

        private Batch BodyBatch(Mesh mesh)
        {
            var b = new Batch { Mesh = mesh, Material = bodyMaterial };
            bodyBatches.Add(b);
            return b;
        }

        public void Release()
        {
            foreach (Material m in new[] { spriteMaterial, bodyMaterial, overlayMaterial }) if (m != null) Object.Destroy(m);
            var meshes = new HashSet<Mesh>();
            foreach (Batch b in spriteBatches) meshes.Add(b.Mesh);
            foreach (Batch b in bodyBatches) meshes.Add(b.Mesh);
            meshes.Add(waterQuad);
            meshes.Add(scentMesh);
            foreach (Mesh m in meshes) if (m != null) Object.Destroy(m);
            spriteBatches.Clear();
            bodyBatches.Clear();
            spriteMaterial = null;
        }

        public void Clear()
        {
            foreach (Batch b in spriteBatches) b.Count = 0;
            foreach (Batch b in bodyBatches) b.Count = 0;
            sim = null;
        }

        // ------ Gathering instances ------
        // `hover`: food held under a still palm before it drops (type, tray-local position, 0..1 grown), or type -1.
        public void Build(AntColonySim s, Matrix4x4 trayLocalToWorld, Vector2 sizeMetres, int hoverType, Vector3 hoverLocal, float hoverGrow)
        {
            foreach (Batch b in spriteBatches) b.Count = 0;
            foreach (Batch b in bodyBatches) b.Count = 0;
            sim = s;
            trayToWorld = trayLocalToWorld;
            half = sizeMetres * 0.5f;
            if (s == null || !s.HeightsReady) return;
            float now = s.Time;

            foreach (Nest n in s.Nests) AddNest(n, now);
            foreach (FoodSource f in s.Foods) AddFood(f, now);
            if (hoverType >= 0 && hoverGrow > 0)
            {
                float size = 0.026f * Mathf.Lerp(0.2f, 0.6f, hoverGrow);
                Matrix4x4 m = Matrix4x4.TRS(hoverLocal, Quaternion.Euler(0, hoverGrow * 90f, 0), Vector3.one * size);
                foods[hoverType].Add(trayToWorld * m, Color.white, Vector4.zero);
            }

            for (int i = 0; i < s.Foragers.Count; i++) AddAnt(s.Foragers[i], AntLengthMetres);
            for (int i = 0; i < s.Soldiers.Count; i++) AddAnt(s.Soldiers[i], SoldierLengthMetres);
            if (s.Queen != null && s.Queen.Active) AddAnt(s.Queen, QueenLengthMetres);
            for (int i = 0; i < s.Dead.Count; i++) AddDead(s.Dead[i], now);
            foreach (Agent o in s.Others)
            {
                if (!o.Active) continue;
                switch (o.Kind)
                {
                    case AgentKind.Spider: AddSpider(o, now); break;
                    case AgentKind.Grasshopper: AddGrasshopper(o, now); break;
                    case AgentKind.Berry: AddBerry(o, now); break;
                }
            }
        }

        private Vector3 Local(Vector2 p, float lift)
        {
            return new Vector3(p.x * U - half.x, sim.HeightAt(p) + lift, p.y * U - half.y);
        }

        private Vector3 Normal(Vector2 p, float reach)
        {
            float dx = (sim.HeightAt(p.x + reach, p.y) - sim.HeightAt(p.x - reach, p.y)) / (2 * reach * U);
            float dz = (sim.HeightAt(p.x, p.y + reach) - sim.HeightAt(p.x, p.y - reach)) / (2 * reach * U);
            return new Vector3(-dx, 1, -dz).normalized;
        }

        // Tray-local basis: forward along `dirDeg` laid on the plane of `up`.
        private static Matrix4x4 Basis(Vector3 pos, Vector3 up, float dirDeg, Vector3 scale)
        {
            float r = dirDeg * Mathf.Deg2Rad;
            Vector3 f = new Vector3(Mathf.Cos(r), 0, Mathf.Sin(r));
            f = (f - up * Vector3.Dot(f, up)).normalized;
            Vector3 right = Vector3.Cross(up, f);
            var m = new Matrix4x4();
            m.SetColumn(0, right * scale.x);
            m.SetColumn(1, up * scale.y);
            m.SetColumn(2, f * scale.z);
            m.SetColumn(3, new Vector4(pos.x, pos.y, pos.z, 1));
            return m;
        }

        private static readonly Vector4 FullRect = new Vector4(1, 1, 0, 0);

        private void AddAnt(Agent a, float length)
        {
            if (!a.Active) return;
            Vector2 p = a.Pos + a.Lunge;
            Vector3 up = Normal(p, 1.5f);
            float side = length / 0.72f;
            Vector3 pos = Local(p, 0.0012f);
            float scale = a.Kind == AgentKind.Queen ? a.Shrink : 1f;
            Matrix4x4 m = trayToWorld * Basis(pos, up, a.Dir, new Vector3(side, side, side) * scale);
            Color tint = a.Kind == AgentKind.Forager && a.FearMode ? new Color(1f, 0.85f, 0.85f, 1) : Color.white;
            switch (a.Kind)
            {
                case AgentKind.Forager:
                {
                    int frame = ((int)(a.WalkPhase / 0.9f) + a.Variant) & 3;
                    walk.Add(m, tint, new Vector4(0.25f, 0.25f, frame * 0.25f, 0.75f));
                    if (a.HasFood) AddBit(pos, up, a.Dir, length, a.FoodType);
                    break;
                }
                case AgentKind.Soldier: soldier.Add(m, tint, FullRect); break;
                case AgentKind.Queen: queen.Add(m, tint, FullRect); break;
            }
        }

        private static readonly Color[] BitColours =
        {
            new Color(0.35f, 0.3f, 0.7f), new Color(0.82f, 0.66f, 0.4f), new Color(0.97f, 0.97f, 0.95f), new Color(0.9f, 0.72f, 0.4f),
        };

        private void AddBit(Vector3 pos, Vector3 up, float dirDeg, float length, int type)
        {
            float r = dirDeg * Mathf.Deg2Rad;
            Vector3 f = new Vector3(Mathf.Cos(r), 0, Mathf.Sin(r));
            Vector3 at = pos + f * (length * 0.55f) + up * 0.0018f;
            Matrix4x4 m = trayToWorld * Basis(at, up, dirDeg, Vector3.one * length * 0.38f);
            bits.Add(m, BitColours[Mathf.Clamp(type, 0, BitColours.Length - 1)], Vector4.zero);
        }

        private void AddDead(Agent a, float now)
        {
            float age = now - a.DeathTime;
            float fade = Mathf.Clamp01((sim.DeadFadeSeconds - age) / 5f);
            float length = a.Kind == AgentKind.Soldier ? SoldierLengthMetres : a.Kind == AgentKind.Queen ? QueenLengthMetres : AntLengthMetres;
            Vector3 up = Normal(a.Pos, 1.5f);
            float side = length / 0.72f;
            Matrix4x4 m = trayToWorld * Basis(Local(a.Pos, 0.001f), up, a.Dir, new Vector3(side, side, side));
            var tint = new Color(0.8f, 0.8f, 0.8f, 0.5f + 0.5f * fade);
            if (fade <= 0) return;
            if (a.Kind == AgentKind.Soldier) deadSoldier.Add(m, tint, FullRect);
            else if (a.Variant == 0) deadAnt.Add(m, tint, FullRect);
            else deadAnt2.Add(m, tint, FullRect);
        }

        private void AddNest(Nest n, float now)
        {
            float grow = Mathf.Sqrt(Mathf.Clamp01((now - n.Born) / 1f));
            float size = 0.05f * Mathf.Max(0.05f, grow);
            Vector3 pos = Local(n.Pos, -0.001f);
            Matrix4x4 m = trayToWorld * Basis(pos, Vector3.up, 0, new Vector3(size, size * 0.6f, size));
            Color sand = new Color(0.78f, 0.62f, 0.42f);
            if (n.Destroyed) brokenNests.Add(m, sand * 0.8f, Vector4.zero);
            else nests.Add(m, sand, Vector4.zero);
        }

        private void AddFood(FoodSource f, float now)
        {
            float size = (f.Large ? 0.032f : 0.034f) * (0.3f + 0.7f * f.LeftRatio);
            Vector3 pos = Local(f.Pos, 0f);
            float t = (now - f.Born) / 0.35f;
            if (t < 1f) pos.y += f.DropFrom * (1f - t * t);
            Vector3 up = Vector3.Slerp(Vector3.up, Normal(f.Pos, 3f), 0.6f);
            Matrix4x4 m = trayToWorld * Basis(pos, up, f.Rotation, Vector3.one * size);
            foods[f.Type].Add(m, Color.white, Vector4.zero);
        }

        private static readonly Color BerryBlue = new Color(0.22f, 0.24f, 0.55f);

        private void AddBerry(Agent b, float now)
        {
            float d = b.Radius * U * 1.6f * b.Shrink;
            bool carried = b.WeightSupported >= b.Weight && !b.LiftedToDestination;
            Vector3 pos = Local(b.Pos, carried ? 0.004f : 0f);
            float grow = Mathf.Clamp01((now - b.SpawnTime) / 0.3f);
            Matrix4x4 m = trayToWorld * Basis(pos, Vector3.up, b.Dir, Vector3.one * d * grow);
            Color c = b.Variant == 1 ? new Color(0.28f, 0.22f, 0.5f) : b.Variant == 2 ? new Color(0.2f, 0.28f, 0.6f) : BerryBlue;
            berries.Add(m, c, Vector4.zero);
        }

        // ------ Spiders ------
        private static readonly float[] SpiderLegAngles = { 40f, 75f, 105f, 140f };
        private static readonly Color SpiderColour = new Color(0.16f, 0.13f, 0.12f);
        private static readonly Color HopperColour = new Color(0.45f, 0.62f, 0.2f);

        private void AddSpider(Agent s, float now)
        {
            float B = s.Radius * U * 1.1f * s.Shrink;               // body length
            float drop = Mathf.Clamp01((now - s.SpawnTime) / 0.67f);
            float above = (1f - drop) * (1f - drop) * 0.1f;
            bool carried = !s.Alive && s.WeightSupported >= s.Weight && !s.LiftedToDestination;
            Vector3 up = s.Alive ? Vector3.Slerp(Vector3.up, Normal(s.Pos, 3f), 0.7f) : Vector3.up;
            Vector3 centre = Local(s.Pos, above + (carried ? 0.004f : 0f));
            float dir = s.Dir;
            if (s.Alive && now < s.HurtUntil) dir += Mathf.Sin(now * 60f) * 6f;
            bool attacking = s.Alive && s.Attacking;
            float pitch = attacking ? Mathf.Sin(Mathf.Clamp01((now - s.AttackStart) / 0.63f) * Mathf.PI) * 25f : 0f;

            Matrix4x4 frame = Basis(centre, up, dir, Vector3.one);
            if (pitch != 0) frame = frame * Matrix4x4.Rotate(Quaternion.Euler(-pitch, 0, 0));
            if (!s.Alive) frame = frame * Matrix4x4.Translate(new Vector3(0, B * 0.45f, 0)) * Matrix4x4.Rotate(Quaternion.Euler(0, 0, 180));
            spiders.Add(trayToWorld * frame * Matrix4x4.Scale(Vector3.one * B), SpiderColour, Vector4.zero);

            float phase = s.WalkPhase * U / (B * 0.5f) * Mathf.PI + s.Dir * 0.08f;
            for (int side = -1; side <= 1; side += 2)
            {
                for (int i = 0; i < 4; i++)
                {
                    float a = SpiderLegAngles[i];
                    float legPhase = phase + ((i + (side > 0 ? 1 : 0)) % 2) * Mathf.PI;
                    Vector3 outward = new Vector3(side * Mathf.Sin(a * Mathf.Deg2Rad), 0, Mathf.Cos(a * Mathf.Deg2Rad));
                    Vector3 hipBody = new Vector3(outward.x * 0.14f, 0.24f, 0.14f + outward.z * 0.1f) * B;
                    Vector3 hip = frame.MultiplyPoint3x4(hipBody);
                    Vector3 foot, knee;
                    if (s.Alive)
                    {
                        float swing = Mathf.Sin(legPhase);
                        Vector3 footBody = outward * B * 1.05f + new Vector3(0, 0, swing * B * 0.18f);
                        if (attacking && i == 0) footBody += new Vector3(0, B * 0.6f * Mathf.Sin(pitch * Mathf.Deg2Rad * 3f), B * 0.2f);
                        foot = frame.MultiplyPoint3x4(footBody);
                        float ground = sim.HeightAt(new Vector2((foot.x + half.x) / U, (foot.z + half.y) / U));
                        if (!attacking || i != 0) foot.y = ground + Mathf.Max(0, Mathf.Cos(legPhase)) * B * 0.15f;
                        knee = Vector3.Lerp(hip, foot, 0.4f) + up * B * 0.45f;
                    }
                    else
                    {
                        // Legs curled up over the upturned body.
                        knee = frame.MultiplyPoint3x4(hipBody + outward * B * 0.35f - new Vector3(0, B * 0.3f, 0));
                        foot = frame.MultiplyPoint3x4(hipBody + outward * B * 0.15f - new Vector3(0, B * 0.55f, 0));
                    }
                    AddSegment(hip, knee, B * 0.07f, SpiderColour);
                    AddSegment(knee, foot, B * 0.05f, SpiderColour);
                }
            }
        }

        private void AddSegment(Vector3 a, Vector3 b, float thick, Color c)
        {
            Vector3 d = b - a;
            float len = d.magnitude;
            if (len < 1e-5f) return;
            Vector3 f = d / len;
            Vector3 refUp = Mathf.Abs(f.y) > 0.95f ? Vector3.forward : Vector3.up;
            Vector3 right = Vector3.Cross(refUp, f).normalized;
            Vector3 up = Vector3.Cross(f, right);
            var m = new Matrix4x4();
            m.SetColumn(0, right * thick);
            m.SetColumn(1, up * thick);
            m.SetColumn(2, f * len);
            m.SetColumn(3, new Vector4(a.x, a.y, a.z, 1));
            legs.Add(trayToWorld * m, c, Vector4.zero);
        }

        // ------ Grasshoppers ------
        private void AddGrasshopper(Agent g, float now)
        {
            float G = g.Radius * U * 1.7f * g.Shrink;
            bool carried = !g.Alive && g.WeightSupported >= g.Weight && !g.LiftedToDestination;
            // Hopping: two arcs over the 0.92 s it moves.
            float hop = 0;
            bool hopping = g.Alive && g.HopRest == 0 && now < g.HopUntil;
            if (hopping)
            {
                float t = 1f - (g.HopUntil - now) / (22f / 24f);
                float arc = (t * 2f) % 1f;
                hop = 4f * arc * (1f - arc) * G * 0.35f;
            }
            Vector3 up = g.Alive ? Vector3.Slerp(Vector3.up, Normal(g.Pos, 3f), 0.7f) : Vector3.up;
            Vector3 centre = Local(g.Pos, hop + (carried ? 0.004f : 0f));
            Matrix4x4 frame = Basis(centre, up, g.Dir, Vector3.one);
            if (!g.Alive) frame = frame * Matrix4x4.Translate(new Vector3(0, G * 0.1f, 0)) * Matrix4x4.Rotate(Quaternion.Euler(0, 0, 90));
            hoppers.Add(trayToWorld * frame * Matrix4x4.Scale(Vector3.one * G), HopperColour, Vector4.zero);

            float extend = hopping ? Mathf.Clamp01(hop / (G * 0.2f)) : 0f;
            for (int side = -1; side <= 1; side += 2)
            {
                // Front and middle legs.
                for (int i = 0; i < 2; i++)
                {
                    float z = i == 0 ? 0.25f : 0.1f;
                    Vector3 hip = frame.MultiplyPoint3x4(new Vector3(side * 0.07f, 0.14f, z) * G);
                    Vector3 foot = frame.MultiplyPoint3x4(new Vector3(side * 0.28f, -0.0f, z + (i == 0 ? 0.12f : -0.02f)) * G);
                    if (g.Alive) foot.y = Mathf.Min(foot.y, centre.y - hop) + (hopping ? hop * 0.3f : 0);
                    Vector3 knee = Vector3.Lerp(hip, foot, 0.5f) + up * G * 0.12f;
                    AddSegment(hip, knee, G * 0.035f, HopperColour);
                    AddSegment(knee, foot, G * 0.03f, HopperColour);
                }
                // The big hind leg: femur up and back, tibia down to the foot behind.
                Vector3 hHip = frame.MultiplyPoint3x4(new Vector3(side * 0.08f, 0.16f, 0.02f) * G);
                Vector3 hKnee = frame.MultiplyPoint3x4(new Vector3(side * 0.15f, 0.38f - extend * 0.15f, -0.38f - extend * 0.1f) * G);
                Vector3 hFoot = frame.MultiplyPoint3x4(new Vector3(side * 0.17f, 0.0f, -0.3f - extend * 0.35f) * G);
                AddSegment(hHip, hKnee, G * 0.06f, HopperColour);
                AddSegment(hKnee, hFoot, G * 0.03f, HopperColour);
            }
        }

        // ------ Drawing ------
        public void Draw(CommandBuffer buffer, Vector4 light)
        {
            if (spriteMaterial == null || sim == null || !sim.HeightsReady) return;
            foreach (Batch b in bodyBatches) if (b.Count > 0) b.Draw(buffer, light, false);
            foreach (Batch b in spriteBatches) if (b.Count > 0 && b.Texture != null) b.Draw(buffer, light, true);

            overlayBlock.SetVector("_LightDir", light);
            if (sim.WaterHeight >= 0)
            {
                Matrix4x4 m = trayToWorld * Matrix4x4.TRS(new Vector3(0, sim.WaterHeight, 0), Quaternion.identity,
                                                          new Vector3(half.x * 2f, 1f, half.y * 2f));
                buffer.DrawMesh(waterQuad, m, overlayMaterial, 0, 0, overlayBlock);
            }
            if (ShowScent)
            {
                UpdateScentMesh();
                overlayBlock.SetTexture("_MainTex", sim.Scent.Texture);
                buffer.DrawMesh(scentMesh, trayToWorld, overlayMaterial, 0, 1, overlayBlock);
            }
        }

        // A mesh lying on the sand at the scent map's resolution, its heights refreshed a few times a second.
        private void UpdateScentMesh()
        {
            AntPheromones p = sim.Scent;
            int w = p.Width + 1, h = p.Height + 1;
            if (scentMesh == null || scentVerts == null || scentVerts.Length != w * h)
            {
                if (scentMesh != null) Object.Destroy(scentMesh);
                scentMesh = new Mesh { name = "Ant Scent", indexFormat = IndexFormat.UInt32 };
                scentMesh.MarkDynamic();
                scentVerts = new Vector3[w * h];
                var uv = new Vector2[w * h];
                var tris = new int[(w - 1) * (h - 1) * 6];
                int k = 0;
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                        uv[y * w + x] = new Vector2((float)x / p.Width, (float)y / p.Height);
                for (int y = 0; y < h - 1; y++)
                    for (int x = 0; x < w - 1; x++)
                    {
                        int i = y * w + x;
                        tris[k++] = i; tris[k++] = i + w; tris[k++] = i + 1;
                        tris[k++] = i + 1; tris[k++] = i + w; tris[k++] = i + w + 1;
                    }
                FillScentVerts(w, h);
                scentMesh.vertices = scentVerts;
                scentMesh.uv = uv;
                scentMesh.triangles = tris;
                scentMesh.bounds = new Bounds(new Vector3(0, 0.1f, 0), new Vector3(half.x * 2, 0.4f, half.y * 2));
                nextScentMesh = Time.unscaledTime + 0.25f;
                return;
            }
            if (Time.unscaledTime < nextScentMesh) return;
            nextScentMesh = Time.unscaledTime + 0.25f;
            FillScentVerts(w, h);
            scentMesh.vertices = scentVerts;
        }

        private void FillScentVerts(int w, int h)
        {
            AntPheromones p = sim.Scent;
            for (int y = 0; y < h; y++)
            {
                float sy = (float)y / p.Height * sim.Height;
                for (int x = 0; x < w; x++)
                {
                    float sx = (float)x / p.Width * sim.Width;
                    scentVerts[y * w + x] = new Vector3(sx * U - half.x, sim.HeightAt(sx, sy) + 0.0015f, sy * U - half.y);
                }
            }
        }
    }
}
