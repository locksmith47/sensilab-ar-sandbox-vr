//
//  AntWayHome.cs
//
//  The way home over dry sand from anywhere in the pit: how far each spot is from the nearest nest entrance, walking
//  round the water. Ants use it when they go by memory rather than scent, most of all the ones carrying something big,
//  which otherwise push at the shore of any puddle between them and the nest. It keeps away from the water's edge where
//  it can, and still goes through a gap where it can't.
//
//  Worked out a little each tick from the entrances outwards (costs in small whole numbers, so four lists do instead
//  of a sorted queue), and again when the sand, the water or the nests have changed.
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using System.Collections.Generic;
using UnityEngine;

namespace ARSandbox.AntColony
{
    public class AntWayHome
    {
        private const float CellUnits = 2f;
        private const int Straight = 2, Diagonal = 3, ByWater = 3;     // costs; Straight is one cell
        private const int Far = int.MaxValue;
        private const int Buckets = Diagonal + ByWater + 1;
        public int CellsPerTick = 1500;
        public float AgainSeconds = 0.7f;       // at most this often

        private readonly int w, h;
        private int[] cost, next;               // in use, and being worked out
        private readonly byte[] ground;         // 0 dry, 1 dry but next to water, 2 water or the edge
        private readonly List<int>[] buckets = new List<int>[Buckets];
        private int level, groundRow, waiting;
        private bool working;
        private float startAgain;
        private int seenHeights = -1, seenNests;
        private float seenWater;

        public bool Ready { get; private set; }

        public AntWayHome(float width, float height)
        {
            w = Mathf.Max(4, Mathf.CeilToInt(width / CellUnits));
            h = Mathf.Max(4, Mathf.CeilToInt(height / CellUnits));
            cost = new int[w * h];
            next = new int[w * h];
            ground = new byte[w * h];
            for (int i = 0; i < Buckets; i++) buckets[i] = new List<int>(256);
        }

        public void Clear()
        {
            Ready = working = false;
            seenHeights = -1;
            startAgain = 0;
        }

        private static int NestsNow(List<Nest> nests)
        {
            int k = 17;
            foreach (Nest n in nests) if (!n.Destroyed) k = k * 31 + n.Pos.GetHashCode();
            return k;
        }

        public void Tick(AntColonySim sim)
        {
            if (!working)
            {
                if (sim.Time < startAgain) return;
                int nests = NestsNow(sim.Nests);
                if (seenHeights == sim.HeightVersion && seenNests == nests && seenWater == sim.WaterHeight) return;
                seenHeights = sim.HeightVersion;
                seenNests = nests;
                seenWater = sim.WaterHeight;
                startAgain = sim.Time + AgainSeconds;
                working = true;
                groundRow = 0;
            }
            int budget = CellsPerTick;
            if (groundRow < h)
            {
                for (; groundRow < h && budget > 0; groundRow++, budget -= w / 2)
                    for (int x = 0; x < w; x++)
                        ground[groundRow * w + x] = (byte)(sim.Blocked((x + 0.5f) * CellUnits, (groundRow + 0.5f) * CellUnits) ? 2 : 0);
                if (groundRow < h) return;
                Begin(sim);
            }
            while (waiting > 0 && budget > 0)
            {
                List<int> now = buckets[level % Buckets];
                if (now.Count == 0) { level++; continue; }
                int c = now[now.Count - 1];
                now.RemoveAt(now.Count - 1);
                waiting--;
                if (next[c] != level) continue;     // reached more cheaply since
                budget--;
                int cx = c % w, cy = c / w;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int x = cx + dx, y = cy + dy;
                        if ((dx == 0 && dy == 0) || (uint)x >= (uint)w || (uint)y >= (uint)h) continue;
                        int to = y * w + x;
                        if (ground[to] == 2) continue;
                        // Not between two corners of water.
                        if (dx != 0 && dy != 0 && (ground[cy * w + x] == 2 || ground[y * w + cx] == 2)) continue;
                        int k = level + (dx != 0 && dy != 0 ? Diagonal : Straight) + (ground[to] == 1 ? ByWater : 0);
                        if (k >= next[to]) continue;
                        next[to] = k;
                        buckets[k % Buckets].Add(to);
                        waiting++;
                    }
            }
            if (waiting > 0) return;
            int[] swap = cost; cost = next; next = swap;
            working = false;
            Ready = true;
        }

        private void Begin(AntColonySim sim)
        {
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    if (ground[i] != 0) continue;
                    if ((x > 0 && ground[i - 1] == 2) || (x < w - 1 && ground[i + 1] == 2) || (y > 0 && ground[i - w] == 2) || (y < h - 1 && ground[i + w] == 2)) ground[i] = 1;
                }
            for (int i = 0; i < next.Length; i++) next[i] = Far;
            foreach (List<int> b in buckets) b.Clear();
            level = waiting = 0;
            foreach (Nest n in sim.Nests)
            {
                if (n.Destroyed) continue;
                int c = Cell(n.Pos);
                if (next[c] == 0) continue;
                next[c] = 0;
                buckets[0].Add(c);
                waiting++;
            }
        }

        private int Cell(Vector2 p)
        {
            return Mathf.Clamp((int)(p.y / CellUnits), 0, h - 1) * w + Mathf.Clamp((int)(p.x / CellUnits), 0, w - 1);
        }

        // How far home is from `p` (sim units, round the water), or -1 if there's no way there (or it isn't known yet).
        public float Distance(Vector2 p)
        {
            if (!Ready) return -1f;
            int c = cost[Cell(p)];
            return c == Far ? -1f : c * CellUnits / Straight;
        }

        // A spot a few cells along the way home from `p`. False if there's no way, or it's home already.
        public bool Along(Vector2 p, int cells, out Vector2 spot)
        {
            spot = p;
            if (!Ready) return false;
            int at = Cell(p), start = at;
            for (int k = 0; k < cells; k++)
            {
                int best = at, cx = at % w, cy = at / w;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int x = cx + dx, y = cy + dy;
                        if ((uint)x >= (uint)w || (uint)y >= (uint)h) continue;
                        int to = y * w + x;
                        if (cost[to] >= cost[best]) continue;
                        if (dx != 0 && dy != 0 && (cost[cy * w + x] == Far || cost[y * w + cx] == Far)) continue;
                        best = to;
                    }
                if (best == at) break;
                at = best;
            }
            if (at == start) return false;
            spot = new Vector2((at % w + 0.5f) * CellUnits, (at / w + 0.5f) * CellUnits);
            return true;
        }
    }
}
