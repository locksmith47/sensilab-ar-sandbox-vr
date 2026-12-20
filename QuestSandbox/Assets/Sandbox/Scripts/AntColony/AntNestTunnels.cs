//
//  AntNestTunnels.cs
//
//  The nests under the sand: each nest on the surface (AntColonySim.Nest) has a network of tunnels and chambers
//  below it that the colony digs over time, faster the more ants are at home. A queen's new nest starts as a
//  shaft down to one founding chamber; from there tunnels wander outwards and downwards, branch, and end in more
//  chambers. Ants that are home (not out foraging) walk the tunnels and rest in the chambers. Nothing here is
//  drawn: AntNestCutaway shows the tunnels and the ants in them where the cutaway tool slices the sand.
//
//  The tunnels are fixed in the tray's space once dug, so the sand above them can change. Dig the sand down onto
//  a tunnel and it opens there as a new hole (a nest entrance the foragers use; sand piled back on closes it);
//  dig below a tunnel and that part of it is gone. Either way the ants in there come flying out. The holes are
//  extra AntColonySim nests (Nest.Entrance), which only this file makes and removes. A grown colony digs itself
//  a few of those too, each with a small hill.
//
//  Digging at the nest itself only takes its hill away, and the ants put up another once it's quiet. It's wrecked
//  when the queen's chamber is dug open; its tunnels stay where they were (Ruins) for AntBurrows to show.
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using System.Collections.Generic;
using UnityEngine;

namespace ARSandbox.AntColony
{
    public class TunnelNode
    {
        public Vector3 P;               // tray-local metres (x across, y height above the bed, z along)
        public float R;                 // radius, metres
        public int Parent = -1;
        public readonly List<int> Links = new List<int>(3);
        public bool Chamber;
        public bool Broken;             // dug away from above
        public bool Opened;             // the sand's surface has cut into it (and its ants have been thrown out)
        public bool Filled;             // buried again since it was dug away: nothing's left of it
        public bool Cut;                // no way from here to the queen any more
        public bool Shaft;              // runs up to an entrance, so it's meant to reach the surface
        public bool DeadEnd;            // no more digging from here
        public float PreferredDepth;    // metres below the nest's starting surface this branch keeps to
    }

    // What a chamber is for: the queen's (the founding chamber), the nursery (eggs), the pantry (stored food), or
    // somewhere to rest.
    public enum RoomKind { Queen, Nursery, Pantry, Rest }

    public class Room
    {
        public int A, B;                // its two nodes (a short wide gallery)
        public RoomKind Kind;
    }

    public class TunnelNetwork
    {
        public readonly List<Room> Rooms = new List<Room>();
        public Nest Nest;
        public readonly List<TunnelNode> Nodes = new List<TunnelNode>();
        public readonly List<Nest> Holes = new List<Nest>();
        public readonly List<int> HoleNodes = new List<int>();
        public int FoundingChamber = -1;
        public bool Has(RoomKind kind) { foreach (Room r in Rooms) if (r.Kind == kind) return true; return false; }
        public int Count(RoomKind kind) { int c = 0; foreach (Room r in Rooms) if (r.Kind == kind) c++; return c; }
        public float DigCredit;
        public float SurfaceAtNest;     // tray-local height of the sand at the nest when it was founded
        // Digging at the nest: how high the sand was there when last looked at, and since when that hasn't changed.
        public float LastSurface, QuietSince;
        public int EntrancesDug { get { int c = 0; foreach (Nest h in Holes) if (h.HillSize > 0f) c++; return c; } }
    }

    // An ant walking the tunnels (drawn only where the cutaway shows it).
    public class TunnelAnt
    {
        public TunnelNetwork Net;
        public int From, To;
        public float T;                 // 0..1 from From to To
        public float Pause;             // seconds left resting
        public float Side;              // -1..1 across the tunnel floor
        public float Speed;             // metres a second
        public float WalkPhase;         // metres walked (for the walk frames)
        public int Variant;
        public bool Soldier;
        public float StopAt = 2f;       // rests partway along a gallery at this T
    }

    public class AntNestTunnels
    {
        public float TunnelRadius = 0.0038f;   // 20% up with the ants (13.2 mm long)
        public float ChamberRadius = 0.0078f;
        public float StepMetres = 0.008f;
        public int MaxNodesPerNest = 300;
        public float MinCover = 0.009f;             // metres of sand kept over a tunnel when it's dug
        public float MinAboveBed = 0.005f;
        // Digging: tunnel steps a second, plus this many for each ant at home.
        public float DigPerSecond = 0.4f;
        public float DigPerAntAtHome = 0.003f;
        public int StartingSteps = 10;              // the queen's shaft and founding chamber
        public int MaxTunnelAnts = 160;
        public float HoleSpacingMetres = 0.03f;
        // The colony digs another entrance each time it gets this big, this far (metres) at least from the others.
        public int[] EntranceAt = { 120, 240, 380, 540 };
        public float EntranceSpacingMetres = 0.06f;
        public float EntranceHillSize = 0.62f;
        // Ants thrown out where a tunnel or a chamber is dug open, and at most this many in any few seconds.
        public int AntsPerTunnel = 4, AntsPerChamber = 14, MostThrown = 60;
        // Digging this much (metres) off the nest takes its hill away; left alone this long (seconds), they rebuild it.
        public float RazeMetres = 0.006f, RebuildSeconds = 6f;

        public readonly List<TunnelNetwork> Networks = new List<TunnelNetwork>();
        public readonly List<TunnelAnt> Ants = new List<TunnelAnt>();
        // The tunnels of wrecked nests, as long as the wreck is there.
        public readonly List<TunnelNetwork> Ruins = new List<TunnelNetwork>();
        private const int MaxRuins = 3;
        public int AntsAtHome { get; private set; }
        public int HolesOpened { get; private set; }

        private const float U = AntColonySim.UnitMetres;
        private float nextExposureCheck, nextEntrance, thrown;
        private Vector2 half;
        private System.Random rng = new System.Random(1234);

        private float Rand() { return (float)rng.NextDouble(); }
        private float Rand(float a, float b) { return a + (b - a) * Rand(); }

        public Vector2 ToSim(Vector3 local) { return new Vector2((local.x + half.x) / U, (local.z + half.y) / U); }
        public Vector3 ToLocal(Vector2 sim, float y) { return new Vector3(sim.x * U - half.x, y, sim.y * U - half.y); }

        public void Clear(AntColonySim sim)
        {
            foreach (TunnelNetwork n in Networks) RemoveHoles(sim, n);
            Networks.Clear();
            Ruins.Clear();
            Ants.Clear();
        }

        // Call once a frame while the mode runs.
        public void Update(AntColonySim sim, Vector2 sizeMetres, float dt)
        {
            half = sizeMetres * 0.5f;
            if (sim == null || !sim.HeightsReady) return;

            // A network for each real nest (not the holes this opened), dropped once its nest is wrecked or gone.
            for (int i = Networks.Count - 1; i >= 0; i--)
            {
                TunnelNetwork n = Networks[i];
                if (n.Nest.Destroyed || n.Nest.Gone || !sim.Nests.Contains(n.Nest))
                {
                    RemoveHoles(sim, n);
                    Networks.RemoveAt(i);
                    if (n.Nest.Destroyed) Ruins.Add(n);
                }
            }
            // The sand slumping in soon hides where the nest was, but not the tunnels round it: those fill piece by piece.
            while (Ruins.Count > MaxRuins) Ruins.RemoveAt(0);
            foreach (Nest nest in sim.Nests)
            {
                if (nest.Destroyed || nest.Entrance || Find(nest) != null) continue;
                Found(sim, nest);
            }

            int home = Mathf.Max(0, sim.ForagersLeft - sim.FieldForagers) + Mathf.Max(0, sim.SoldiersLeft - sim.FieldSoldiers);
            AntsAtHome = home;
            foreach (TunnelNetwork n in Networks)
            {
                if (n.Nodes.Count >= MaxNodesPerNest) continue;
                n.DigCredit += dt * (DigPerSecond + DigPerAntAtHome * home / Mathf.Max(1, Networks.Count));
                int guard = 0;
                while (n.DigCredit >= 1f && guard++ < 4)
                {
                    n.DigCredit -= 1f;
                    DigStep(sim, n);
                }
            }

            thrown = Mathf.Max(0f, thrown - dt * MostThrown / 4f);
            if (Time.time >= nextExposureCheck)
            {
                nextExposureCheck = Time.time + 0.1f;
                foreach (TunnelNetwork n in Networks) { CheckExposure(sim, n, home); CheckNest(sim, n); }
                foreach (TunnelNetwork n in Ruins) CheckRuin(sim, n);
            }
            if (Time.time >= nextEntrance)
            {
                nextEntrance = Time.time + 2f;
                foreach (TunnelNetwork n in Networks) DigEntrances(sim, n);
            }
            UpdateAnts(dt, home);
        }

        private TunnelNetwork Find(Nest nest)
        {
            foreach (TunnelNetwork n in Networks) if (n.Nest == nest) return n;
            return null;
        }

        // ------ Digging ------
        private void Found(AntColonySim sim, Nest nest)
        {
            var n = new TunnelNetwork { Nest = nest };
            nest.Tunnelled = true;
            float surface = sim.HeightAt(nest.Pos);
            n.SurfaceAtNest = n.LastSurface = surface;
            n.QuietSince = sim.Time;
            // The entrance, just under the surface at the nest.
            AddNode(n, -1, ToLocal(nest.Pos, surface - TunnelRadius * 0.6f), TunnelRadius, false, 0.03f);
            Networks.Add(n);
            for (int i = 0; i < StartingSteps; i++) DigStep(sim, n);
            for (int i = 0; i < n.FoundingChamber; i++) n.Nodes[i].Shaft = true;
        }

        private int AddNode(TunnelNetwork n, int parent, Vector3 p, float r, bool chamber, float preferredDepth)
        {
            var node = new TunnelNode { P = p, R = r, Parent = parent, Chamber = chamber, PreferredDepth = preferredDepth };
            int i = n.Nodes.Count;
            n.Nodes.Add(node);
            if (parent >= 0)
            {
                node.Links.Add(parent);
                n.Nodes[parent].Links.Add(i);
            }
            return i;
        }

        private void DigStep(AntColonySim sim, TunnelNetwork n)
        {
            if (n.Nodes.Count >= MaxNodesPerNest) return;
            // The founding chamber first: a shaft down, sloping a little, then a chamber.
            if (n.FoundingChamber < 0)
            {
                DigShaft(sim, n);
                return;
            }
            // Mostly carry on a tunnel's end; sometimes branch off the middle of one.
            for (int attempt = 0; attempt < 6; attempt++)
            {
                int from = PickDigFrom(n, Rand() < 0.72f);
                if (from < 0) return;
                if (TryExtend(sim, n, from)) return;
            }
        }

        private void DigShaft(AntColonySim sim, TunnelNetwork n)
        {
            int last = n.Nodes.Count - 1;
            TunnelNode tip = n.Nodes[last];
            float depthNow = n.SurfaceAtNest - tip.P.y;
            float bed = MinAboveBed + ChamberRadius;
            float targetDepth = Mathf.Min(0.03f, n.SurfaceAtNest - bed);
            if (depthNow >= targetDepth - 0.002f || tip.P.y - StepMetres < bed || n.Nodes.Count > 8)
            {
                // The founding chamber: a short, wide gallery.
                float yaw = Rand(0f, Mathf.PI * 2f);
                Vector3 d = new Vector3(Mathf.Cos(yaw), 0, Mathf.Sin(yaw));
                int a = AddNode(n, last, tip.P + d * ChamberRadius * 0.8f + Vector3.down * 0.002f, ChamberRadius * 1.15f, true, depthNow);
                AddNode(n, a, n.Nodes[a].P + d * ChamberRadius * 1.8f, ChamberRadius * 1.15f, true, depthNow);
                n.FoundingChamber = a;
                n.Rooms.Add(new Room { A = a, B = a + 1, Kind = RoomKind.Queen });
                return;
            }
            float angle = (last * 0.5f + n.Nest.Pos.x * 0.37f) % (Mathf.PI * 2f);
            Vector3 step = new Vector3(Mathf.Cos(angle), -1.1f, Mathf.Sin(angle)).normalized * StepMetres;
            AddNode(n, last, tip.P + step, TunnelRadius, false, targetDepth);
        }

        // The next chamber's use: a nursery, then a pantry, then more of each (about one of each per 60 tunnel
        // pieces), otherwise somewhere to rest.
        private RoomKind NextRoomKind(TunnelNetwork n)
        {
            if (!n.Has(RoomKind.Nursery)) return RoomKind.Nursery;
            if (!n.Has(RoomKind.Pantry)) return RoomKind.Pantry;
            int pantries = n.Count(RoomKind.Pantry), nurseries = n.Count(RoomKind.Nursery);
            int wanted = 1 + n.Nodes.Count / 40;
            if (pantries < wanted && pantries <= nurseries) return RoomKind.Pantry;
            if (nurseries < wanted) return RoomKind.Nursery;
            return RoomKind.Rest;
        }

        private int PickDigFrom(TunnelNetwork n, bool tip)
        {
            int count = n.Nodes.Count;
            for (int k = 0; k < 12; k++)
            {
                int i = rng.Next(count);
                TunnelNode node = n.Nodes[i];
                if (node.Broken || node.Cut || node.DeadEnd) continue;
                if (i == 0) continue;
                if (tip ? node.Links.Count == 1 : node.Links.Count < 3) return i;
            }
            // No open tip found: branch from anywhere that can.
            for (int k = 0; k < 20; k++)
            {
                int i = rng.Next(count);
                TunnelNode node = n.Nodes[i];
                if (!node.Broken && !node.Cut && !node.DeadEnd && node.Links.Count < 3 && i != 0) return i;
            }
            return -1;
        }

        private bool TryExtend(AntColonySim sim, TunnelNetwork n, int from)
        {
            TunnelNode node = n.Nodes[from];
            Vector3 heading;
            bool branching = node.Links.Count != 1;
            float preferred = node.PreferredDepth;
            if (!branching && node.Parent >= 0)
            {
                heading = node.P - n.Nodes[node.Parent].P;
                heading.y = 0;
                if (heading.sqrMagnitude < 1e-8f) heading = new Vector3(Rand(-1f, 1f), 0, Rand(-1f, 1f));
            }
            else
            {
                // Off to one side of the tunnel it branches from (or anywhere, from a chamber).
                Vector3 along = node.Parent >= 0 ? node.P - n.Nodes[node.Parent].P : Vector3.right;
                along.y = 0;
                Vector3 side = Vector3.Cross(Vector3.up, along.sqrMagnitude > 1e-8f ? along.normalized : Vector3.right);
                heading = side * (Rand() < 0.5f ? -1f : 1f) + along.normalized * Rand(-0.4f, 0.6f);
                // Some branches head well down from the start, so the nest fills the ground below too.
                preferred = Rand() < 0.35f ? Rand(0.05f, 0.1f) : Mathf.Clamp(preferred + Rand(-0.008f, 0.02f), 0.012f, 0.1f);
            }
            heading.Normalize();

            for (int attempt = 0; attempt < 5; attempt++)
            {
                float turn = Rand(-35f, 35f) * (attempt + 1) * 0.6f;
                Vector3 h = Quaternion.Euler(0, turn, 0) * heading;
                // Slope towards the depth this branch keeps to.
                float depth = n.SurfaceAtNest - node.P.y;
                float slope = Mathf.Clamp((preferred - depth) / 0.01f, -1f, 1f) * 0.7f + Rand(-0.15f, 0.15f);
                Vector3 dir = (h + Vector3.down * slope).normalized;
                // The colony wants a nursery soon after the queen's chamber, then a pantry, then more of either.
                bool needRoom = (!n.Has(RoomKind.Nursery) && n.Nodes.Count >= 12) || (!n.Has(RoomKind.Pantry) && n.Nodes.Count >= 18);
                bool chamber = depth > 0.012f && (needRoom || (!branching && Rand() < 0.12f));
                float r = chamber ? ChamberRadius * Rand(0.85f, 1.1f) : TunnelRadius * Rand(0.9f, 1.1f);
                Vector3 p = node.P + dir * (StepMetres + (chamber ? r : 0f));
                if (!Fits(sim, n, from, p, r)) continue;
                if (chamber)
                {
                    // A gallery: two wide nodes along the way it was heading.
                    Vector3 flat = new Vector3(dir.x, 0, dir.z).normalized;
                    Vector3 q = p + flat * r * 1.6f;
                    if (!Fits(sim, n, from, q, r)) chamber = false;
                    else
                    {
                        int a = AddNode(n, from, p, r, true, depth);
                        int b = AddNode(n, a, q, r, true, depth);
                        n.Rooms.Add(new Room { A = a, B = b, Kind = NextRoomKind(n) });
                        n.Nodes[b].DeadEnd = Rand() < 0.6f;
                        return true;
                    }
                    r = TunnelRadius;
                    p = node.P + dir * StepMetres;
                    if (!Fits(sim, n, from, p, r)) continue;
                }
                AddNode(n, from, p, r, false, preferred);
                return true;
            }
            if (!branching) node.DeadEnd = true;
            return false;
        }

        // Room for a node at `p` (radius r) dug from `from`: under enough sand, above the bed, on the pit, away from
        // water and from other tunnels.
        private bool Fits(AntColonySim sim, TunnelNetwork n, int from, Vector3 p, float r)
        {
            const float margin = 0.02f;
            if (Mathf.Abs(p.x) > half.x - margin || Mathf.Abs(p.z) > half.y - margin) return false;
            if (p.y - r < MinAboveBed) return false;
            Vector2 s = ToSim(p);
            float surface = sim.HeightAt(s);
            if (surface - (p.y + r) < MinCover) return false;
            if (sim.WaterHeight >= 0 && sim.HeightFraction(surface) < sim.WaterLevel + 0.12f) return false;
            Vector3 a = n.Nodes[from].P;
            Near(n, from);
            foreach (TunnelNetwork other in Networks)
            {
                for (int i = 0; i < other.Nodes.Count; i++)
                {
                    TunnelNode o = other.Nodes[i];
                    // Its own neighbours (two links away) are meant to be close.
                    if (other == n && near.Contains(i)) continue;
                    float clear = r + o.R + 0.0025f;
                    if (o.Parent >= 0 && !(other == n && near.Contains(o.Parent)))
                    {
                        if (SegmentDistance(p, o.P, other.Nodes[o.Parent].P) < clear) return false;
                    }
                    else if ((o.P - p).sqrMagnitude < clear * clear) return false;
                    // And the new tunnel itself shouldn't cut through another one's node.
                    if (SegmentDistance(o.P, a, p) < clear) return false;
                }
            }
            return true;
        }

        private readonly List<int> near = new List<int>(16);

        // `from`, its neighbours and theirs.
        private void Near(TunnelNetwork n, int from)
        {
            near.Clear();
            near.Add(from);
            foreach (int l in n.Nodes[from].Links)
            {
                if (!near.Contains(l)) near.Add(l);
                foreach (int m in n.Nodes[l].Links) if (!near.Contains(m)) near.Add(m);
            }
        }

        public static float SegmentDistance(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float t = ab.sqrMagnitude > 1e-12f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
            return Vector3.Distance(p, a + ab * t);
        }

        // ------ The sand above ------
        private void CheckExposure(AntColonySim sim, TunnelNetwork n, int home)
        {
            bool broke = false;
            for (int i = 0; i < n.Nodes.Count; i++)
            {
                TunnelNode node = n.Nodes[i];
                Vector2 s = ToSim(node.P);
                float surface = sim.HeightAt(s);
                bool gone = surface < node.P.y - node.R * 0.7f;
                if (node.Broken)
                {
                    if (surface > node.P.y - node.R * 0.2f) node.Filled = true;
                    continue;
                }
                if ((gone || (!node.Shaft && surface < node.P.y + node.R * 0.7f)) && !node.Opened)
                {
                    node.Opened = true;
                    if (!node.Cut) ThrowOut(sim, s, node.Chamber ? AntsPerChamber : AntsPerTunnel, home);
                }
                if (gone) broke = true;
                if (i == 0)
                {
                    // The nest's own entrance: CheckNest sees to that.
                    node.Broken = gone;
                    continue;
                }
                if (gone)
                {
                    // Dug straight through: the tunnel now opens into the pit, so a hole here leads into whatever
                    // is left of it.
                    // A big scoop can cut through several nodes at once, so look a few links out for the
                    // nearest tunnel that is still whole.
                    node.Broken = true;
                    if (sim.WaterHeight >= 0 && sim.HeightFraction(surface) < sim.WaterLevel + 0.12f) continue;
                    if (NearHole(n, node.P) || (n.Nest.Pos - s).magnitude * U < HoleSpacingMetres) continue;
                    int whole = NearestWhole(n, i, 4);
                    if (whole > 0) OpenHole(sim, n, s, whole, 0f);
                    continue;
                }
                if (node.Shaft || node.Cut || surface > node.P.y + node.R * 0.8f) continue;
                // Opened from above: a new hole, unless one is already close by.
                if (sim.WaterHeight >= 0 && sim.HeightFraction(surface) < sim.WaterLevel + 0.12f) continue;
                if (NearHole(n, node.P) || (n.Nest.Pos - s).magnitude * U < HoleSpacingMetres) continue;
                OpenHole(sim, n, s, i, 0f);
            }
            if (broke) FindCutOff(n);
            // Holes close when the tunnel under them is dug away, sand is piled back over them, or water comes up.
            for (int h = n.Holes.Count - 1; h >= 0; h--)
            {
                TunnelNode node = n.Nodes[n.HoleNodes[h]];
                Nest hole = n.Holes[h];
                float surface = sim.HeightAt(hole.Pos);
                bool flooded = sim.WaterHeight >= 0 && sim.HeightFraction(surface) < sim.WaterLevel + 0.12f;
                if (node.Broken || node.Cut || flooded || surface > node.P.y + node.R + 0.008f)
                {
                    sim.Nests.Remove(hole);
                    n.Holes.RemoveAt(h);
                    n.HoleNodes.RemoveAt(h);
                }
            }
        }

        private void OpenHole(AntColonySim sim, TunnelNetwork n, Vector2 at, int node, float hillSize)
        {
            n.Holes.Add(sim.AddEntrance(at, hillSize));
            n.HoleNodes.Add(node);
            HolesOpened++;
        }

        // The ants in a piece of tunnel that has been dug into, thrown out on to the sand.
        private void ThrowOut(AntColonySim sim, Vector2 at, int ants, int home)
        {
            ants = Mathf.Min(Mathf.Min(ants, home / 3), Mathf.FloorToInt(MostThrown - thrown));
            if (ants <= 0) return;
            thrown += ants;
            int soldiers = ants / 6;
            sim.BurstOut(at, ants - soldiers, soldiers, ants > 6 ? 0.8f : 0.4f);
        }

        private readonly List<int> reach = new List<int>();

        // Which tunnels can't be reached from the queen's chamber any more: nobody lives in those.
        private void FindCutOff(TunnelNetwork n)
        {
            foreach (TunnelNode node in n.Nodes) node.Cut = true;
            reach.Clear();
            if (n.FoundingChamber < 0) return;
            for (int k = 0; k < 2; k++)
            {
                int i = n.FoundingChamber + k;
                if (n.Nodes[i].Broken) continue;
                n.Nodes[i].Cut = false;
                reach.Add(i);
            }
            for (int at = 0; at < reach.Count; at++)
                foreach (int l in n.Nodes[reach[at]].Links)
                {
                    if (n.Nodes[l].Broken || !n.Nodes[l].Cut) continue;
                    n.Nodes[l].Cut = false;
                    reach.Add(l);
                }
        }

        // Digging at the nest itself.
        private void CheckNest(AntColonySim sim, TunnelNetwork n)
        {
            Nest nest = n.Nest;
            if (nest.Destroyed || n.FoundingChamber < 0) return;
            for (int k = 0; k < 2; k++)
            {
                TunnelNode queen = n.Nodes[n.FoundingChamber + k];
                if (sim.HeightAt(ToSim(queen.P)) > queen.P.y + queen.R * 0.3f) continue;
                nest.Razed = true;      // its hill goes too
                sim.Wreck(nest);
                return;
            }
            float surface = sim.HeightAt(nest.Pos);
            if (Mathf.Abs(surface - n.LastSurface) > 0.001f) { n.LastSurface = surface; n.QuietSince = sim.Time; }
            bool quiet = sim.Time - n.QuietSince > RebuildSeconds;
            if (!nest.Razed)
            {
                if (surface < nest.StartHeight - RazeMetres) { nest.Razed = true; ThrowOut(sim, nest.Pos, AntsPerChamber, sim.InNestCount); }
                else if (quiet && surface > nest.StartHeight) nest.StartHeight = surface;
                return;
            }
            if (!quiet) return;
            // A new hill, over what's left of the shaft.
            if (n.Nodes[0].Broken || n.Nodes[0].Cut)
            {
                int whole = -1;
                float best = 0.05f * 0.05f;
                Vector3 at = ToLocal(nest.Pos, surface);
                for (int i = 1; i < n.Nodes.Count; i++)
                {
                    TunnelNode node = n.Nodes[i];
                    float d = (node.P - at).sqrMagnitude;
                    if (node.Broken || node.Cut || d >= best || sim.HeightAt(ToSim(node.P)) < node.P.y || sim.Blocked(ToSim(node.P))) continue;
                    best = d;
                    whole = i;
                }
                if (whole >= 0)
                {
                    DigUp(sim, n, whole);
                    nest.Pos = ToSim(n.Nodes[whole].P);
                }
            }
            nest.StartHeight = n.LastSurface = sim.HeightAt(nest.Pos);
            nest.Razed = false;
            nest.Born = sim.Time;
        }

        // Nobody lives in a wrecked nest, but it still fills with sand.
        private void CheckRuin(AntColonySim sim, TunnelNetwork n)
        {
            foreach (TunnelNode node in n.Nodes)
            {
                float surface = sim.HeightAt(ToSim(node.P));
                if (surface < node.P.y - node.R * 0.7f) node.Broken = true;
                else if (node.Broken && surface > node.P.y - node.R * 0.2f) node.Filled = true;
            }
        }

        // ------ More entrances ------
        public int EntrancesWanted(int colony)
        {
            int c = 0;
            foreach (int at in EntranceAt) if (colony >= at) c++;
            return c;
        }

        private void DigEntrances(AntColonySim sim, TunnelNetwork n)
        {
            if (n.Nest.Razed || n.Holes.Count >= 10 || n.EntrancesDug >= EntrancesWanted(sim.ForagersLeft + sim.SoldiersLeft)) return;
            // From a tunnel not far down, clear of the other ways in, with dry sand over it. The furthest out of a few.
            int pick = -1;
            float furthest = 0f;
            for (int k = 0; k < 30; k++)
            {
                int i = rng.Next(n.Nodes.Count);
                TunnelNode node = n.Nodes[i];
                if (node.Broken || node.Cut || node.Chamber || node.Shaft) continue;
                Vector2 s = ToSim(node.P);
                float cover = sim.HeightAt(s) - node.P.y;
                if (cover < node.R || cover > 0.06f || !sim.CanNestAt(s)) continue;
                float nearest = float.MaxValue;
                foreach (Nest other in sim.Nests) nearest = Mathf.Min(nearest, (other.Pos - s).magnitude * U);
                if (nearest < EntranceSpacingMetres || nearest <= furthest || !ClearAbove(n, i, sim.HeightAt(s))) continue;
                furthest = nearest;
                pick = i;
            }
            if (pick < 0) return;
            int top = DigUp(sim, n, pick);
            OpenHole(sim, n, ToSim(n.Nodes[top].P), top, EntranceHillSize);
            EntrancesDug++;
        }

        public int EntrancesDug { get; private set; }

        // No other tunnel in the way straight up from a node.
        private bool ClearAbove(TunnelNetwork n, int from, float surface)
        {
            Vector3 a = n.Nodes[from].P, b = new Vector3(a.x, surface, a.z);
            Near(n, from);
            for (int i = 0; i < n.Nodes.Count; i++)
                if (!near.Contains(i) && !n.Nodes[i].Broken && SegmentDistance(n.Nodes[i].P, a, b) < TunnelRadius + n.Nodes[i].R) return false;
            return true;
        }

        // A shaft straight up from a node to just under the surface. Returns its top node.
        private int DigUp(AntColonySim sim, TunnelNetwork n, int from)
        {
            Vector3 p = n.Nodes[from].P;
            float top = sim.HeightAt(ToSim(p)) - TunnelRadius * 0.6f;
            int at = from;
            while (top - p.y > 0.002f)
            {
                p.y = Mathf.Min(top, p.y + StepMetres);
                at = AddNode(n, at, p, TunnelRadius, false, 0.03f);
                n.Nodes[at].Shaft = true;
                n.Nodes[at].DeadEnd = true;
            }
            n.Nodes[at].Shaft = true;
            return at;
        }

        // Breadth-first search along the tunnels from a broken node for the closest node still intact.
        private int NearestWhole(TunnelNetwork n, int from, int maxLinks)
        {
            var seen = new HashSet<int> { from };
            var ring = new List<int> { from };
            for (int depth = 0; depth < maxLinks && ring.Count > 0; depth++)
            {
                var next = new List<int>();
                foreach (int a in ring)
                    foreach (int l in n.Nodes[a].Links)
                    {
                        if (!seen.Add(l)) continue;
                        if (l != 0 && !n.Nodes[l].Broken && !n.Nodes[l].Cut) return l;
                        next.Add(l);
                    }
                ring = next;
            }
            return -1;
        }

        private bool NearHole(TunnelNetwork n, Vector3 p)
        {
            foreach (int i in n.HoleNodes)
                if ((n.Nodes[i].P - p).sqrMagnitude < HoleSpacingMetres * HoleSpacingMetres) return true;
            return false;
        }

        private static void RemoveHoles(AntColonySim sim, TunnelNetwork n)
        {
            if (sim != null) foreach (Nest h in n.Holes) sim.Nests.Remove(h);
            n.Holes.Clear();
            n.HoleNodes.Clear();
        }

        // ------ Ants at home ------
        private void UpdateAnts(float dt, int home)
        {
            int nodes = 0;
            foreach (TunnelNetwork n in Networks) nodes += n.Nodes.Count;
            int target = Networks.Count == 0 ? 0 : Mathf.Min(Mathf.Min(MaxTunnelAnts, home), nodes * 2);
            // (The ones in a piece that has been dug away, or cut off from the rest, have gone: they were thrown out.)
            for (int i = Ants.Count - 1; i >= 0; i--)
                if (!Networks.Contains(Ants[i].Net) || i >= target || !Lived(Ants[i].Net, Ants[i].From) || !Lived(Ants[i].Net, Ants[i].To)) Ants.RemoveAt(i);
            for (int tries = target * 4; Ants.Count < target && tries > 0; tries--)
            {
                TunnelNetwork net = Networks[rng.Next(Networks.Count)];
                int start = rng.Next(net.Nodes.Count);
                if (!Lived(net, start)) continue;
                var a = new TunnelAnt
                {
                    Net = net, From = start, To = start, T = 1f, Pause = Rand(0f, 2f), Side = Rand(-1f, 1f),
                    Speed = Rand(0.014f, 0.024f), Variant = rng.Next(4), Soldier = Rand() < 0.08f,
                };
                Ants.Add(a);
            }
            foreach (TunnelAnt a in Ants) StepAnt(a, dt);
        }

        private static bool Lived(TunnelNetwork n, int node)
        {
            return node < n.Nodes.Count && !n.Nodes[node].Broken && !n.Nodes[node].Cut;
        }

        private void StepAnt(TunnelAnt a, float dt)
        {
            List<TunnelNode> nodes = a.Net.Nodes;
            if (a.From >= nodes.Count || a.To >= nodes.Count) { a.From = a.To = 0; a.T = 1f; }
            if (a.Pause > 0) { a.Pause -= dt; return; }
            if (a.T >= 1f)
            {
                // At a node: on to a neighbour (not straight back, unless it's a dead end), resting in chambers.
                int at = a.To;
                TunnelNode node = nodes[at];
                int choices = 0, pick = -1;
                foreach (int l in node.Links)
                {
                    if (nodes[l].Broken || (l == a.From && node.Links.Count > 1)) continue;
                    choices++;
                    if (rng.Next(choices) == 0) pick = l;
                }
                if (pick < 0) pick = a.From != at && !nodes[a.From].Broken ? a.From : at;
                a.From = at;
                a.To = pick;
                a.T = 0f;
                if (node.Chamber && Rand() < 0.5f) a.Pause = Rand(0.5f, 4f);
                if (pick == at) { a.T = 1f; a.Pause = Rand(0.5f, 2f); return; }
                // In a gallery, stop somewhere along it, spread across its floor.
                a.StopAt = node.Chamber && nodes[pick].Chamber && Rand() < 0.7f ? Rand(0.1f, 0.9f) : 2f;
                if (a.StopAt < 1f) a.Side = Rand(-1f, 1f);
            }
            float len = Mathf.Max(0.001f, Vector3.Distance(nodes[a.From].P, nodes[a.To].P));
            float move = a.Speed * dt;
            float before = a.T;
            a.T = Mathf.Min(1f, a.T + move / len);
            a.WalkPhase += move;
            if (before < a.StopAt && a.T >= a.StopAt) { a.T = a.StopAt; a.StopAt = 2f; a.Pause = Rand(1f, 5f); }
        }

        // Where an ant stands (tray-local, on the tunnel floor) and which way it faces.
        public void AntPose(TunnelAnt a, out Vector3 pos, out Vector3 forward, out float radius, out Vector3 centre)
        {
            List<TunnelNode> nodes = a.Net.Nodes;
            TunnelNode f = nodes[Mathf.Min(a.From, nodes.Count - 1)], t = nodes[Mathf.Min(a.To, nodes.Count - 1)];
            centre = Vector3.Lerp(f.P, t.P, a.T);
            radius = Mathf.Lerp(f.R, t.R, a.T);
            forward = t.P - f.P;
            if (forward.sqrMagnitude < 1e-10f) forward = Vector3.forward;
            forward.Normalize();
            Vector3 side = Vector3.Cross(Vector3.up, forward);
            if (side.sqrMagnitude < 1e-6f) side = Vector3.right;
            side.Normalize();
            float across = a.Side * radius * (radius > TunnelRadius * 1.5f ? 0.75f : 0.4f);
            float floor = Mathf.Sqrt(Mathf.Max(0f, radius * radius - across * across));
            pos = centre + side * across + Vector3.down * floor * 0.92f;
        }
    }
}
