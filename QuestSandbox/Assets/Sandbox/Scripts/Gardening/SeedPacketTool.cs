//
//  SeedPacketTool.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using System.Collections.Generic;
using UnityEngine;

namespace ARSandbox.Gardening
{
    // A packet of flower seeds that never runs out, standing beside the tray's left wall. Pick it up like the
    // bucket (pinch it or close a hand round it; see HeldTool) and tip it over: seeds fall from its open top,
    // faster the further it's tipped. Each seed that lands on the sand clear of other flowers is planted there
    // (GardeningMode.TryPlantSeed). Built at startup from a copy of the bucket.
    public class SeedPacketTool : HeldTool
    {
        public GardeningMode Garden;
        public Vector3 Size = new Vector3(0.07f, 0.1f, 0.014f);
        public Color PaperColour = new Color(0.93f, 0.88f, 0.74f);
        public Color PictureColour = new Color(0.92f, 0.35f, 0.45f);
        // Starts pouring once the opening tips below this (opening·up; 1 = upright, 0 = on its side).
        [Range(-1, 1)] public float PourBelow = 0.2f;
        public float SeedsPerSecond = 6f;
        public int MaxFlying = 16;

        // Seeds dropped and planted so far, for checks.
        public int Dropped { get; private set; }
        public int Planted { get; private set; }

        private class Seed
        {
            public Vector3 Position, Velocity;
            public float Age;
            public Transform Visual;
        }
        private readonly List<Seed> flying = new List<Seed>();
        private readonly Stack<Transform> pool = new Stack<Transform>();
        private Mesh seedMesh;
        private float pending;

        public void BuildShape(Material baseMaterial)
        {
            DockPosition = new Vector3(-0.63f, 0.05f, 0.24f);
            DockEuler = new Vector3(0f, 90f, 0f);
            MassKg = 0.08f;
            Material paper = HeldToolBuilder.Tinted(baseMaterial, PaperColour, 0.05f);
            Material picture = HeldToolBuilder.Tinted(baseMaterial, PictureColour, 0.05f);
            Material leaf = HeldToolBuilder.Tinted(baseMaterial, new Color(0.3f, 0.6f, 0.22f), 0.05f);
            var grip = HeldToolBuilder.Part(transform, "PacketBody", PrimitiveType.Cube, new Vector3(0f, Size.y * 0.5f, 0f),
                Quaternion.identity, Size, paper, true);
            // A flower printed on both faces: a round head and a stem.
            foreach (float side in new[] { -1f, 1f })
            {
                float z = side * (Size.z * 0.5f + 0.0008f);
                HeldToolBuilder.Part(transform, "PacketFlower", PrimitiveType.Cylinder, new Vector3(0f, Size.y * 0.6f, z),
                    Quaternion.Euler(90f, 0f, 0f), new Vector3(Size.x * 0.5f, 0.0005f, Size.x * 0.5f), picture, false);
                HeldToolBuilder.Part(transform, "PacketStem", PrimitiveType.Cube, new Vector3(0f, Size.y * 0.27f, z),
                    Quaternion.identity, new Vector3(0.005f, Size.y * 0.3f, 0.001f), leaf, false);
            }
            // The torn-open top.
            HeldToolBuilder.Part(transform, "PacketLip", PrimitiveType.Cube, new Vector3(0f, Size.y + 0.002f, 0f),
                Quaternion.identity, new Vector3(Size.x * 0.96f, 0.004f, Size.z * 0.6f), picture, false);
            GripColliders = new[] { grip };
        }

        protected override void ToolUpdate()
        {
            UpdateFlying(Time.deltaTime);
            if (!IsHeld || Sand == null || !Sand.Ready || Garden == null) { pending = 0; return; }
            float upness = Vector3.Dot(transform.up, Sand.Up);
            if (upness >= PourBelow) { pending = 0; return; }
            float tip = Mathf.InverseLerp(PourBelow, -0.8f, upness);
            pending += Mathf.Lerp(0.3f, 1f, tip) * SeedsPerSecond * Time.deltaTime;
            while (pending >= 1f)
            {
                pending -= 1f;
                Vector3 mouth = transform.TransformPoint(new Vector3(Random.Range(-0.4f, 0.4f) * Size.x, Size.y, 0f));
                Drop(mouth, transform.up * 0.25f + Random.insideUnitSphere * 0.08f);
            }
        }

        // A seed falling from `from` (world) at `velocity` (for checks too).
        public void Drop(Vector3 from, Vector3 velocity)
        {
            if (flying.Count >= MaxFlying) return;
            Dropped++;
            flying.Add(new Seed { Position = from, Velocity = velocity, Visual = TakeVisual() });
        }

        private void UpdateFlying(float dt)
        {
            if (flying.Count == 0) return;
            Vector3 gravity = Physics.gravity;
            for (int i = flying.Count - 1; i >= 0; i--)
            {
                Seed s = flying[i];
                s.Age += dt;
                s.Velocity += gravity * dt;
                s.Position += s.Velocity * dt;
                bool done = s.Age > 3f;
                Vector2 uv;
                float above, surface;
                if (!done && Sand != null && Sand.Ready && Sand.Probe(s.Position, out uv, out above, out surface, 0.05f) && above <= surface)
                {
                    if (Garden.TryPlantSeed(s.Position)) Planted++;
                    done = true;
                }
                if (done)
                {
                    ReturnVisual(s.Visual);
                    flying.RemoveAt(i);
                    continue;
                }
                if (s.Visual != null)
                {
                    s.Visual.position = s.Position;
                    s.Visual.rotation = Quaternion.Euler(s.Age * 400f, s.Age * 250f, 0f);
                }
            }
        }

        public void ClearFlying()
        {
            foreach (Seed s in flying) ReturnVisual(s.Visual);
            flying.Clear();
        }

        protected override void OnDisable()
        {
            base.OnDisable();
            ClearFlying();
        }

        private Transform TakeVisual()
        {
            if (pool.Count > 0)
            {
                Transform t = pool.Pop();
                t.gameObject.SetActive(true);
                return t;
            }
            if (seedMesh == null)
            {
                seedMesh = new Mesh { name = "Seed" };
                GardenPlantMesh.Build(seedMesh, new PlantLook { Progress = 0f, Health = 1f, Seed = 1 });
            }
            var go = new GameObject("FlyingSeed");
            go.transform.SetParent(Garden.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = seedMesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = Garden.PlantMaterial;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            go.transform.localScale = Vector3.one * 1.3f;
            return go.transform;
        }

        private void ReturnVisual(Transform t)
        {
            if (t == null) return;
            t.gameObject.SetActive(false);
            pool.Push(t);
        }
    }
}
