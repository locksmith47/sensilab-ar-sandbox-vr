//
//  AntColonyRenderer.cs
//
//  Draws the ant colony on the tray (SandboxVRCamera.DrawOnTray): the ants as low-poly 3D models standing on the
//  slope under them (a frame of their walk each, by how far they've walked), the crumbs they carry,
//  spiders and grasshoppers (bodies plus leg segments posed each frame), berries and food piles (low-poly meshes,
//  AntColonyMeshes), the ant hills (AntColonyNests), then the water level and the scent trails over the sand. Everything is instanced:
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
        public const float AntLengthMetres = 0.0132f;
        public const float SoldierLengthMetres = 0.0168f;
        public const float QueenLengthMetres = 0.024f;
        public bool ShowScent;
        public AntColonyRipples Ripples;

        private const int Chunk = 1023;
        private const float U = AntColonySim.UnitMetres;

        private static readonly int ColourId = Shader.PropertyToID("_Color"), LightId = Shader.PropertyToID("_LightDir");

        // Ants nearer the eye than this are drawn with the detailed model, the rest with one of a third of the
        // triangles (at arm's length an ant is only some 25 pixels long).
        public float DetailMetres = 0.35f;

        private class Batch
        {
            public Mesh Mesh;
            public Material Material;
            public int Count;
            public readonly List<Matrix4x4[]> Matrices = new List<Matrix4x4[]>();
            public readonly List<Vector4[]> Colours = new List<Vector4[]>();
            public readonly List<MaterialPropertyBlock> Blocks = new List<MaterialPropertyBlock>();

            public void Add(Matrix4x4 m, Color c)
            {
                int k = Count / Chunk, i = Count % Chunk;
                if (k >= Matrices.Count)
                {
                    Matrices.Add(new Matrix4x4[Chunk]);
                    Colours.Add(new Vector4[Chunk]);
                    Blocks.Add(new MaterialPropertyBlock());
                }
                Matrices[k][i] = m;
                Colours[k][i] = c;
                Count++;
            }

            // Once a build: the arrays are copied whole, which adds up when it's done for each eye.
            public void Upload(Vector4 light)
            {
                for (int k = 0; k * Chunk < Count; k++)
                {
                    Blocks[k].SetVectorArray(ColourId, Colours[k]);
                    Blocks[k].SetVector(LightId, light);
                }
            }

            public void Draw(CommandBuffer buffer)
            {
                for (int k = 0; k * Chunk < Count; k++)
                    buffer.DrawMeshInstanced(Mesh, 0, Material, 0, Matrices[k], Mathf.Min(Chunk, Count - k * Chunk), Blocks[k]);
            }
        }

        private Material bodyMaterial, overlayMaterial;
        private readonly Batch[,,] ants = new Batch[2, 3, AntColonyMeshes.AntFrames];      // [0 simple, 1 detailed]
        private readonly Batch[] deadAnts = new Batch[3];
        private Batch grains, spiders, hoppers, legs;
        private readonly Batch[] carriedFood = new Batch[FoodSource.Types];   // what an ant, or several, take from each
        private readonly AntColonyNests nests = new AntColonyNests();
        private System.Action<Vector2, float, float, float> addGrain;
        private readonly Batch[] foods = new Batch[FoodSource.Types];
        private readonly List<Batch> bodyBatches = new List<Batch>();
        private Mesh waterQuad, scentMesh;
        private MaterialPropertyBlock overlayBlock;
        private Vector3[] scentVerts;
        private float nextScentMesh;
        private bool failed;
        private Matrix4x4 trayToWorld;
        private Vector2 half;
        private Vector3 axisX, axisY, axisZ, origin, eye;   // the tray in the world; the headset on the tray
        private AntColonySim sim;

        public bool Ready { get { return bodyMaterial != null; } }

        public bool EnsureResources()
        {
            if (bodyMaterial != null) return true;
            if (failed) return false;
            Shader body = Resources.Load<Shader>("AntColony/AntBody");
            Shader overlay = Resources.Load<Shader>("AntColony/AntOverlay");
            if (body == null || overlay == null || !body.isSupported || !SystemInfo.supportsInstancing)
            {
                Debug.LogWarning("[AntColony] Shaders missing or instancing unsupported; the colony can't be drawn");
                failed = true;
                return false;
            }
            bodyMaterial = new Material(body) { name = "Ant Colony Bodies", enableInstancing = true };
            overlayMaterial = new Material(overlay) { name = "Ant Colony Overlay" };
            overlayMaterial.SetTexture("_DirtTex", Resources.Load<Texture2D>("AntColony/GroundDirt"));
            overlayBlock = new MaterialPropertyBlock();
            addGrain = AddGrain;

            for (int c = 0; c < 3; c++)
            {
                for (int f = 0; f < AntColonyMeshes.AntFrames; f++)
                {
                    ants[0, c, f] = BodyBatch(AntColonyMeshes.SimpleAnt(c, f));
                    ants[1, c, f] = BodyBatch(AntColonyMeshes.Ant(c, f, false));
                }
                deadAnts[c] = BodyBatch(AntColonyMeshes.Ant(c, 0, true));
            }

            grains = BodyBatch(AntColonyMeshes.Bit());
            for (int i = 0; i < carriedFood.Length; i++)
                carriedFood[i] = BodyBatch(i == FoodSource.Blueberries ? AntColonyMeshes.Berry()
                                       : i == FoodSource.Strawberry ? AntColonyMeshes.StrawberryPiece()
                                       : i == FoodSource.Raspberry ? AntColonyMeshes.RaspberryPiece() : AntColonyMeshes.Carried(i));
            spiders = BodyBatch(AntColonyMeshes.Spider());
            hoppers = BodyBatch(AntColonyMeshes.Grasshopper());
            legs = BodyBatch(AntColonyMeshes.LegSegment());
            for (int i = 0; i < foods.Length; i++) foods[i] = BodyBatch(AntColonyMeshes.Food(i));

            waterQuad = AntColonyMeshes.Quad();
            return true;
        }

        private Batch BodyBatch(Mesh mesh)
        {
            var b = new Batch { Mesh = mesh, Material = bodyMaterial };
            bodyBatches.Add(b);
            return b;
        }

        public void Release()
        {
            foreach (Material m in new[] { bodyMaterial, overlayMaterial }) if (m != null) Object.Destroy(m);
            var meshes = new HashSet<Mesh>();
            foreach (Batch b in bodyBatches) meshes.Add(b.Mesh);
            meshes.Add(waterQuad);
            meshes.Add(scentMesh);
            foreach (Mesh m in meshes) if (m != null) Object.Destroy(m);
            bodyBatches.Clear();
            nests.Clear();
            bodyMaterial = null;
        }

        public void Clear()
        {
            foreach (Batch b in bodyBatches) b.Count = 0;
            nests.Clear();
            sim = null;
        }

        // ------ Gathering instances ------
        public void Build(AntColonySim s, Matrix4x4 trayLocalToWorld, Vector2 sizeMetres, Vector3 eyeWorld, Vector4 light)
        {
            foreach (Batch b in bodyBatches) b.Count = 0;
            sim = s;
            trayToWorld = trayLocalToWorld;
            half = sizeMetres * 0.5f;
            axisX = trayToWorld.GetColumn(0);
            axisY = trayToWorld.GetColumn(1);
            axisZ = trayToWorld.GetColumn(2);
            origin = trayToWorld.GetColumn(3);
            eye = trayToWorld.inverse.MultiplyPoint3x4(eyeWorld);
            if (s == null || !s.HeightsReady) return;
            float now = s.Time;

            nests.Update(s, half);
            nests.ScatterGrains(addGrain);
            foreach (FoodSource f in s.Foods) AddFood(f, now);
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
            foreach (Batch b in bodyBatches) if (b.Count > 0) b.Upload(light);
        }

        // What things stand on: the sand, or an ant hill on it.
        private float GroundAt(Vector2 p)
        {
            return sim.HeightAt(p) + nests.At(p);
        }

        private Vector3 Local(Vector2 p, float lift)
        {
            return new Vector3(p.x * U - half.x, GroundAt(p) + lift, p.y * U - half.y);
        }

        private Vector3 Normal(Vector2 p, float reach)
        {
            float dx = (GroundAt(new Vector2(p.x + reach, p.y)) - GroundAt(new Vector2(p.x - reach, p.y))) / (2 * reach * U);
            float dz = (GroundAt(new Vector2(p.x, p.y + reach)) - GroundAt(new Vector2(p.x, p.y - reach))) / (2 * reach * U);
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

        // Ant colours (the instance tint; the models darken the gaster and lighten the legs). They show what an ant is
        // up to: brown workers about their business, violet ones panicking (like the alarm trail they lay), red
        // soldiers.
        public static readonly Color ForagerColour = new Color(0.16f, 0.09f, 0.06f);
        public static readonly Color FrightenedColour = new Color(0.5f, 0.16f, 0.85f);
        public static readonly Color SoldierColour = new Color(0.5f, 0.1f, 0.05f);
        public static readonly Color QueenColour = new Color(0.3f, 0.15f, 0.07f);

        private static int Caste(Agent a)
        {
            return a.Kind == AgentKind.Soldier ? AntColonyMeshes.Soldier : a.Kind == AgentKind.Queen ? AntColonyMeshes.Queen : AntColonyMeshes.Forager;
        }

        // There can be a thousand of these, so the ground is looked at as few times as will do and the matrix is
        // written out directly.
        private void AddAnt(Agent a, float length)
        {
            if (!a.Active) return;
            Vector2 p = a.Pos + a.Lunge;
            float r = a.Dir * Mathf.Deg2Rad, cos = Mathf.Cos(r), sin = Mathf.Sin(r);
            // The sand under its middle, head, gaster and feet to each side.
            float along = length / U * 0.42f, across = length / U * 0.3f;
            float ax = cos * along, ay = sin * along, bx = -sin * across, by = cos * across;
            float h, front, back, left, right;
            if (nests.Near(p, along))
            {
                h = GroundAt(p);
                front = GroundAt(new Vector2(p.x + ax, p.y + ay));
                back = GroundAt(new Vector2(p.x - ax, p.y - ay));
                left = GroundAt(new Vector2(p.x + bx, p.y + by));
                right = GroundAt(new Vector2(p.x - bx, p.y - by));
            }
            else
            {
                h = sim.HeightAt(p.x, p.y);
                front = sim.HeightAt(p.x + ax, p.y + ay);
                back = sim.HeightAt(p.x - ax, p.y - ay);
                left = sim.HeightAt(p.x + bx, p.y + by);
                right = sim.HeightAt(p.x - bx, p.y - by);
            }
            // Along the line from gaster to head, lifted until neither it nor the middle sinks into the sand.
            float slope = (front - back) * 0.5f, tilt = (left - right) * 0.5f;
            float lift = Mathf.Max(0f, (front + back) * 0.5f - h) + 0.0003f;
            float px = p.x * U - half.x, py = h + lift, pz = p.y * U - half.y;

            // Tray-local axes: f forward, s to its left (made square to it), n = up.
            float fl = 1f / Mathf.Sqrt(along * along * U * U + slope * slope);
            float fx = ax * U * fl, fy = slope * fl, fz = ay * U * fl;
            float sx = bx * U, sy = tilt, sz = by * U;
            float d = sx * fx + sy * fy + sz * fz;
            sx -= fx * d; sy -= fy * d; sz -= fz * d;
            float sl = 1f / Mathf.Sqrt(sx * sx + sy * sy + sz * sz);
            sx *= sl; sy *= sl; sz *= sl;
            // The model's +x is to the right: -s. Up is f x -s.
            float nx = sy * fz - sz * fy, ny = sz * fx - sx * fz, nz = sx * fy - sy * fx;

            float k = length * (a.Kind == AgentKind.Queen ? a.Shrink : 1f);
            Matrix4x4 m;
            m.m00 = -(axisX.x * sx + axisY.x * sy + axisZ.x * sz) * k;
            m.m10 = -(axisX.y * sx + axisY.y * sy + axisZ.y * sz) * k;
            m.m20 = -(axisX.z * sx + axisY.z * sy + axisZ.z * sz) * k;
            m.m30 = 0f;
            m.m01 = (axisX.x * nx + axisY.x * ny + axisZ.x * nz) * k;
            m.m11 = (axisX.y * nx + axisY.y * ny + axisZ.y * nz) * k;
            m.m21 = (axisX.z * nx + axisY.z * ny + axisZ.z * nz) * k;
            m.m31 = 0f;
            m.m02 = (axisX.x * fx + axisY.x * fy + axisZ.x * fz) * k;
            m.m12 = (axisX.y * fx + axisY.y * fy + axisZ.y * fz) * k;
            m.m22 = (axisX.z * fx + axisY.z * fy + axisZ.z * fz) * k;
            m.m32 = 0f;
            m.m03 = axisX.x * px + axisY.x * py + axisZ.x * pz + origin.x;
            m.m13 = axisX.y * px + axisY.y * py + axisZ.y * pz + origin.y;
            m.m23 = axisX.z * px + axisY.z * py + axisZ.z * pz + origin.z;
            m.m33 = 1f;

            int caste = Caste(a);
            Color tint = caste == AntColonyMeshes.Soldier ? SoldierColour : caste == AntColonyMeshes.Queen ? QueenColour
                       : a.FearMode ? FrightenedColour : ForagerColour;
            int frame = ((int)(a.WalkPhase / (length / U * 0.12f)) + a.Variant) % AntColonyMeshes.AntFrames;
            float ex = px - eye.x, ey = py - eye.y, ez = pz - eye.z;
            int detail = ex * ex + ey * ey + ez * ez < DetailMetres * DetailMetres || caste == AntColonyMeshes.Queen ? 1 : 0;
            ants[detail, caste, frame].Add(m, tint);
            if (a.HasFood && a.Kind == AgentKind.Forager) AddBit(new Vector3(px, py, pz), new Vector3(nx, ny, nz), a.Dir, length, a.FoodType);
        }

        // Seeds, sugar and crumbs, by food type (the rest are fruit, which takes several ants).
        private static readonly Color[] BitColours =
        {
            Color.white, new Color(0.34f, 0.2f, 0.08f), new Color(0.97f, 0.97f, 0.95f), new Color(0.85f, 0.56f, 0.22f), Color.white, Color.white,
        };

        private void AddBit(Vector3 pos, Vector3 up, float dirDeg, float length, int type)
        {
            float r = dirDeg * Mathf.Deg2Rad;
            Vector3 f = new Vector3(Mathf.Cos(r), 0, Mathf.Sin(r));
            Vector3 at = pos + f * (length * 0.52f) + up * (length * 0.14f);
            Matrix4x4 m = trayToWorld * Basis(at, up, dirDeg, Vector3.one * length * 0.38f);
            if (FoodSource.IsLarge(type)) return;
            carriedFood[type].Add(m, BitColours[type]);
        }

        private void AddDead(Agent a, float now)
        {
            float age = now - a.DeathTime;
            float fade = Mathf.Clamp01((sim.DeadFadeSeconds - age) / 5f);
            if (fade <= 0) return;
            float length = a.Kind == AgentKind.Soldier ? SoldierLengthMetres : a.Kind == AgentKind.Queen ? QueenLengthMetres : AntLengthMetres;
            Vector3 up = Normal(a.Pos, Mathf.Max(1.5f, length / U * 0.45f));
            // On its back (the model turned over about its length), shrinking into the sand as it fades.
            float scale = length * Mathf.Sqrt(fade);
            Matrix4x4 m = trayToWorld * Basis(Local(a.Pos, 0f), up, a.Dir, Vector3.one * scale)
                          * Matrix4x4.Translate(new Vector3(0, 0.3f, 0)) * Matrix4x4.Rotate(Quaternion.Euler(0, 0, 180));
            int caste = Caste(a);
            Color c = caste == AntColonyMeshes.Soldier ? SoldierColour : caste == AntColonyMeshes.Queen ? QueenColour : ForagerColour;
            deadAnts[caste].Add(m, c * 0.8f);
        }

        private void AddGrain(Vector2 p, float size, float turn, float shade)
        {
            if (size <= 0) return;
            Matrix4x4 m = trayToWorld * Matrix4x4.TRS(Local(p, size * 0.2f), Quaternion.Euler(turn * 1.7f, turn, turn * 0.6f), Vector3.one * size);
            grains.Add(m, Color.Lerp(new Color(0.25f, 0.17f, 0.1f), new Color(0.5f, 0.37f, 0.24f), shade));
        }

        private void AddFood(FoodSource f, float now)
        {
            float size = (f.Large ? 0.032f : 0.034f) * (0.3f + 0.7f * f.LeftRatio);
            Vector3 pos = Local(f.Pos, 0f);
            float t = (now - f.Born) / 0.35f;
            if (t < 1f) pos.y += f.DropFrom * (1f - t * t);
            Vector3 up = Vector3.Slerp(Vector3.up, Normal(f.Pos, 3f), 0.6f);
            Matrix4x4 m = trayToWorld * Basis(pos, up, f.Rotation, Vector3.one * size);
            foods[f.Type].Add(m, Color.white);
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
            carriedFood[b.FoodType].Add(m, c);     // (only blueberries take the tint)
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
            float pitch = attacking ? Mathf.Sin(Mathf.Clamp01((now - s.AttackStart) / (AntColonySim.SpiderStrikeSeconds * 2f)) * Mathf.PI) * 25f : 0f;
            // Lunges at its prey, and back.
            if (attacking)
            {
                float r = dir * Mathf.Deg2Rad;
                centre += new Vector3(Mathf.Cos(r), 0, Mathf.Sin(r)) * (pitch / 25f * B * 0.35f);
            }

            Matrix4x4 frame = Basis(centre, up, dir, Vector3.one);
            if (pitch != 0) frame = frame * Matrix4x4.Rotate(Quaternion.Euler(-pitch, 0, 0));
            if (!s.Alive) frame = frame * Matrix4x4.Translate(new Vector3(0, B * 0.45f, 0)) * Matrix4x4.Rotate(Quaternion.Euler(0, 0, 180));
            spiders.Add(trayToWorld * frame * Matrix4x4.Scale(Vector3.one * B), SpiderColour);

            if (s.Meal != null)
            {
                // In its fangs, worked at and shrinking as it's eaten.
                float left = Mathf.Clamp01((s.MealUntil - now) / Mathf.Max(0.1f, sim.SpiderEatSeconds));
                Matrix4x4 held = frame * Matrix4x4.TRS(new Vector3(0, B * (0.1f + 0.02f * Mathf.Sin(now * 9f)), B * 0.62f), Quaternion.Euler(0, 80f, 160f),
                                                       Vector3.one * AntLengthMetres * Mathf.Lerp(0.45f, 1f, left));
                deadAnts[AntColonyMeshes.Forager].Add(trayToWorld * held, ForagerColour);
            }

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
                        float ground = GroundAt(new Vector2((foot.x + half.x) / U, (foot.z + half.y) / U));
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
            legs.Add(trayToWorld * m, c);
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
            hoppers.Add(trayToWorld * frame * Matrix4x4.Scale(Vector3.one * G), HopperColour);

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
            if (bodyMaterial == null || sim == null || !sim.HeightsReady) return;
            overlayBlock.SetVector("_LightDir", light);
            overlayBlock.SetVector("_PitSize", new Vector4(half.x * 2f, half.y * 2f, 0, 0));
            nests.Draw(buffer, trayToWorld, overlayMaterial, 2, overlayBlock);
            foreach (Batch b in bodyBatches) if (b.Count > 0) b.Draw(buffer);

            if (sim.WaterHeight >= 0)
            {
                Matrix4x4 m = trayToWorld * Matrix4x4.TRS(new Vector3(0, sim.WaterHeight, 0), Quaternion.identity,
                                                          new Vector3(half.x * 2f, 1f, half.y * 2f));
                if (Ripples != null && Ripples.Texture != null)
                {
                    overlayBlock.SetTexture("_RippleTex", Ripples.Texture);
                    overlayBlock.SetVector("_RippleTexel", new Vector4(1f / Ripples.Width, 1f / Ripples.Height, Ripples.CellMetres, 0));
                }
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
