//
//  AntBurrows.cs
//
//  The inside of a nest where it has been dug into. The sand can't have holes in it, so where its surface cuts through
//  a tunnel or a chamber (AntNestTunnels) the sand's own shader (SandSurface.shader, ANT_BURROWS) looks on into it: a
//  hollow with a floor, walls and whatever is lying in it, eggs or food. This picks out the few tunnels
//  the surface cuts through now, and the ones joined to them, and hands them to the shader. Nothing is drawn, and the
//  sand's shader is the plain one, while nothing is dug open.
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using System.Collections.Generic;
using UnityEngine;

namespace ARSandbox.AntColony
{
    public class AntBurrows
    {
        private const int MaxSegments = 40, MaxItems = 24;       // as in SandSurface.shader
        private const string Keyword = "ANT_BURROWS";
        private static readonly int SegId = Shader.PropertyToID("_BurrowSeg"), CountId = Shader.PropertyToID("_BurrowCount"),
            ItemId = Shader.PropertyToID("_BurrowItem"), ItemColourId = Shader.PropertyToID("_BurrowItemColour"),
            MidId = Shader.PropertyToID("_BurrowMid"), HalfId = Shader.PropertyToID("_BurrowHalf");

        public float RefreshSeconds = 0.1f;
        public int EggsPerRoom = 8, FoodPerRoom = 7;
        // How many pieces of tunnel the sand is open to now.
        public int Segments { get; private set; }
        public int Items { get; private set; }

        private readonly Vector4[] segments = new Vector4[MaxSegments * 2], items = new Vector4[MaxItems], itemColours = new Vector4[MaxItems];
        private readonly List<int> near = new List<int>();
        private byte[] mark = new byte[64];
        private float nextRefresh;
        private bool on;
        private Vector3 low, high;

        private static readonly Color EggColour = new Color(0.97f, 0.95f, 0.86f);
        private static readonly Color[] FoodColours =
        {
            new Color(0.75f, 0.1f, 0.22f), new Color(0.4f, 0.25f, 0.1f), new Color(0.95f, 0.95f, 0.93f),
            new Color(0.85f, 0.56f, 0.22f), new Color(0.22f, 0.25f, 0.6f), new Color(0.85f, 0.15f, 0.12f),
        };
        private static readonly Color PreyColour = new Color(0.25f, 0.18f, 0.12f);

        public void Update(AntColonySim sim, AntNestTunnels tunnels, Vector2 sizeMetres)
        {
            if (Time.time < nextRefresh) return;
            nextRefresh = Time.time + RefreshSeconds;
            Segments = Items = 0;
            low = Vector3.one * 1e3f;
            high = Vector3.one * -1e3f;
            foreach (TunnelNetwork n in tunnels.Networks) Gather(sim, tunnels, n);
            foreach (TunnelNetwork n in tunnels.Ruins) Gather(sim, tunnels, n);
            if (Segments == 0) { Clear(); return; }

            Vector3 mid = (low + high) * 0.5f, half = (high - low) * 0.5f;
            Shader.SetGlobalVectorArray(SegId, segments);
            Shader.SetGlobalVectorArray(ItemId, items);
            Shader.SetGlobalVectorArray(ItemColourId, itemColours);
            Shader.SetGlobalVector(CountId, new Vector4(Segments, Items, sizeMetres.x, sizeMetres.y));
            Shader.SetGlobalVector(MidId, mid);
            Shader.SetGlobalVector(HalfId, half);
            if (!on) Shader.EnableKeyword(Keyword);
            on = true;
            SandboxVRCamera.BurrowsInSand = true;
        }

        public void Clear()
        {
            Segments = Items = 0;
            if (!on) return;
            on = false;
            Shader.DisableKeyword(Keyword);
            SandboxVRCamera.BurrowsInSand = false;
        }

        // Whether the sand's surface cuts into a node. The shafts under the nest's hills nearly reach it all the time.
        private static bool Open(AntColonySim sim, AntNestTunnels tunnels, TunnelNode node)
        {
            float above = sim.HeightAt(tunnels.ToSim(node.P)) - node.P.y;
            return above < node.R * (node.Shaft ? 0.3f : 0.95f) && above > -node.R;
        }

        private void Gather(AntColonySim sim, AntNestTunnels tunnels, TunnelNetwork n)
        {
            int count = n.Nodes.Count;
            if (mark.Length < count) mark = new byte[Mathf.NextPowerOfTwo(count)];
            System.Array.Clear(mark, 0, count);
            near.Clear();
            for (int i = 0; i < count; i++)
            {
                TunnelNode node = n.Nodes[i];
                if (node.Filled || !Open(sim, tunnels, node)) continue;
                mark[i] = 1;
                near.Add(i);
            }
            // A surface steep enough passes between two nodes: one is dug away, the next still buried.
            for (int i = 0; i < count; i++)
            {
                TunnelNode node = n.Nodes[i];
                if (node.Parent < 0 || node.Filled || mark[i] != 0 || node.Broken == n.Nodes[node.Parent].Broken || n.Nodes[node.Parent].Filled) continue;
                mark[i] = 1;
                near.Add(i);
            }
            if (near.Count == 0) return;
            // And what can be seen from there.
            int from = 0;
            for (int hop = 0; hop < 2; hop++)
                for (int end = near.Count; from < end; from++)
                    foreach (int l in n.Nodes[near[from]].Links)
                    {
                        if (mark[l] != 0 || n.Nodes[l].Filled) continue;
                        mark[l] = 2;
                        near.Add(l);
                    }

            foreach (int i in near)
            {
                int parent = n.Nodes[i].Parent;
                if (parent < 0 || mark[parent] == 0 || Segments >= MaxSegments) continue;
                TunnelNode a = n.Nodes[i], b = n.Nodes[parent];
                segments[Segments * 2] = new Vector4(a.P.x, a.P.y, a.P.z, a.R);
                segments[Segments * 2 + 1] = new Vector4(b.P.x, b.P.y, b.P.z, b.R);
                Segments++;
                Include(a);
                Include(b);
            }

            int eggs = sim.EggCount, stored = sim.Stored.Count - 1;
            bool nursery = n.Has(RoomKind.Nursery);
            foreach (Room room in n.Rooms)
            {
                if (mark[room.A] == 0 || mark[room.B] == 0 || n.Nodes[room.A].Broken || n.Nodes[room.B].Broken) continue;
                if (room.Kind == (nursery ? RoomKind.Nursery : RoomKind.Queen))
                    for (int i = 0; i < EggsPerRoom && eggs > 0; i++, eggs--) AddItem(n, room, i, 0.0017f, EggColour);
                else if (room.Kind == RoomKind.Pantry)
                    for (int i = 0; i < FoodPerRoom && stored >= 0; i++, stored--)
                    {
                        int type = sim.Stored[stored].Type;
                        bool known = type >= 0 && type < FoodColours.Length;
                        AddItem(n, room, i, known && FoodSource.IsLarge(type) ? 0.0026f : 0.0018f, known ? FoodColours[type] : PreyColour);
                    }
            }
        }

        private void Include(TunnelNode node)
        {
            Vector3 r = Vector3.one * (node.R + 0.003f);
            low = Vector3.Min(low, node.P - r);
            high = Vector3.Max(high, node.P + r);
        }

        // Something lying on a room's floor.
        private void AddItem(TunnelNetwork n, Room room, int index, float size, Color colour)
        {
            if (Items >= MaxItems) return;
            Vector3 a = n.Nodes[room.A].P, b = n.Nodes[room.B].P;
            float R = Mathf.Min(n.Nodes[room.A].R, n.Nodes[room.B].R);
            Vector3 dir = (b - a).normalized, side = Vector3.Cross(Vector3.up, dir).normalized;
            float across = (Mathf.Repeat(index * 0.3819f + 0.47f, 1f) - 0.5f) * 1.1f * R;
            Vector3 p = Vector3.Lerp(a, b, Mathf.Repeat(index * 0.618034f + 0.21f, 1f)) + side * across;
            p += Vector3.down * (Mathf.Sqrt(R * R - across * across) - size * 0.8f);
            items[Items] = new Vector4(p.x, p.y, p.z, size);
            itemColours[Items] = QualitySettings.activeColorSpace == ColorSpace.Linear ? colour.linear : colour;
            Items++;
        }
    }
}
