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
//  dig below a tunnel and that part of it is gone. The holes are extra AntColonySim nests whose starting height
//  is set far below the bed, so the sim never counts them as dug up (only this file removes them).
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
        public float TunnelRadius = 0.0032f;
        public float ChamberRadius = 0.0065f;
        public float StepMetres = 0.008f;
        public int MaxNodesPerNest = 200;
        public float MinCover = 0.009f;             // metres of sand kept over a tunnel when it's dug
        public float MinAboveBed = 0.005f;
        // Digging: tunnel steps a second, plus this many for each ant at home.
        public float DigPerSecond = 0.4f;
        public float DigPerAntAtHome = 0.003f;
        public int StartingSteps = 10;              // the queen's shaft and founding chamber
        public int MaxTunnelAnts = 160;
        public float HoleSpacingMetres = 0.03f;

        public readonly List<TunnelNetwork> Networks = new List<TunnelNetwork>();
        public readonly List<TunnelAnt> Ants = new List<TunnelAnt>();
        public int AntsAtHome { get; private set; }
        public int HolesOpened { get; private set; }
        // Food stored in the pantries, by type (FoodSource), oldest first: what the foragers and the teams carrying
        // fruit have brought home, eaten away as the queen lays (it follows the sim's FoodStore).
        public readonly List<int> Pantry = new List<int>();
        public int MaxPantryItems = 48;
        public float PantryEatSeconds = 12f;
        private float nextEaten;
        private readonly HashSet<Agent> carrying = new HashSet<Agent>(), stillCarrying = new HashSet<Agent>();

        private const float U = AntColonySim.UnitMetres;
        private float nextExposureCheck;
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
                }
            }
            foreach (Nest nest in sim.Nests)
            {
                if (nest.Destroyed || IsHole(nest) || Find(nest) != null) continue;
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

            if (Time.time >= nextExposureCheck)
            {
                nextExposureCheck = Time.time + 0.2f;
                foreach (TunnelNetwork n in Networks) CheckExposure(sim, n);
            }
            UpdateAnts(dt, home);
            TrackFood(sim);
        }

        public bool IsHole(Nest nest)
        {
            foreach (TunnelNetwork n in Networks) if (n.Holes.Contains(nest)) return true;
            return false;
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
            float surface = sim.HeightAt(nest.Pos);
            n.SurfaceAtNest = surface;
            // The entrance, just under the surface at the nest.
            AddNode(n, -1, ToLocal(nest.Pos, surface - TunnelRadius * 0.6f), TunnelRadius, false, 0.03f);
            Networks.Add(n);
            for (int i = 0; i < StartingSteps; i++) DigStep(sim, n);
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
            int wanted = 1 + n.Nodes.Count / 60;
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
                if (node.Broken || node.DeadEnd) continue;
                if (i == 0) continue;
                if (tip ? node.Links.Count == 1 : node.Links.Count < 3) return i;
            }
            // No open tip found: branch from anywhere that can.
            for (int k = 0; k < 20; k++)
            {
                int i = rng.Next(count);
                TunnelNode node = n.Nodes[i];
                if (!node.Broken && !node.DeadEnd && node.Links.Count < 3 && i != 0) return i;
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
                preferred = Mathf.Clamp(preferred + Rand(-0.008f, 0.014f), 0.012f, 0.06f);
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
                bool chamber = depth > 0.012f && (needRoom || (!branching && Rand() < 0.08f));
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
        private void CheckExposure(AntColonySim sim, TunnelNetwork n)
        {
            for (int i = 1; i < n.Nodes.Count; i++)
            {
                TunnelNode node = n.Nodes[i];
                if (node.Broken) continue;
                Vector2 s = ToSim(node.P);
                float surface = sim.HeightAt(s);
                if (surface < node.P.y - node.R * 0.7f)
                {
                    // Dug straight through: the tunnel now opens into the pit, so a hole here leads into whatever
                    // is left of it.
                    node.Broken = true;
                    foreach (int l in node.Links)
                    {
                        if (n.Nodes[l].Broken || l == 0) continue;
                        if (sim.WaterHeight >= 0 && sim.HeightFraction(surface) < sim.WaterLevel + 0.12f) break;
                        if (NearHole(n, node.P) || (n.Nest.Pos - s).magnitude * U < HoleSpacingMetres) break;
                        OpenHole(sim, n, s, l);
                        break;
                    }
                    continue;
                }
                if (surface > node.P.y + node.R * 0.8f) continue;
                // Opened from above: a new hole, unless one is already close by.
                if (sim.WaterHeight >= 0 && sim.HeightFraction(surface) < sim.WaterLevel + 0.12f) continue;
                if (NearHole(n, node.P) || (n.Nest.Pos - s).magnitude * U < HoleSpacingMetres) continue;
                OpenHole(sim, n, s, i);
            }
            // Holes close when the tunnel under them is dug away, sand is piled back over them, or water comes up.
            for (int h = n.Holes.Count - 1; h >= 0; h--)
            {
                TunnelNode node = n.Nodes[n.HoleNodes[h]];
                Nest hole = n.Holes[h];
                float surface = sim.HeightAt(hole.Pos);
                bool flooded = sim.WaterHeight >= 0 && sim.HeightFraction(surface) < sim.WaterLevel + 0.12f;
                if (node.Broken || flooded || surface > node.P.y + node.R + 0.008f || hole.Destroyed)
                {
                    sim.Nests.Remove(hole);
                    n.Holes.RemoveAt(h);
                    n.HoleNodes.RemoveAt(h);
                }
            }
        }

        private void OpenHole(AntColonySim sim, TunnelNetwork n, Vector2 at, int node)
        {
            Nest hole = sim.AddNest(at);
            hole.StartHeight = -1000f;      // never "dug up" in the sim's eyes; this removes it
            n.Holes.Add(hole);
            n.HoleNodes.Add(node);
            HolesOpened++;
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

        // ------ The pantry ------
        private void TrackFood(AntColonySim sim)
        {
            stillCarrying.Clear();
            foreach (Agent a in sim.Foragers) if (a.Active && a.HasFood) stillCarrying.Add(a);
            foreach (Agent o in sim.Others) if (o.Active && o.IsFoodSource && o.Lifters.Count > 0) stillCarrying.Add(o);
            foreach (Agent a in carrying)
            {
                if (stillCarrying.Contains(a)) continue;
                // Gone home with it (not died, not dropped it).
                bool home = a.Kind == AgentKind.Berry ? (a.LiftedToDestination || !a.Active) : (!a.Active && a.Alive);
                if (home && Networks.Count > 0) Pantry.Add(a.FoodType);
            }
            carrying.Clear();
            foreach (Agent a in stillCarrying) carrying.Add(a);
            // Eaten slowly (the colony keeps a store; the sim spends its own FoodStore on eggs straight away).
            while (Pantry.Count > MaxPantryItems) Pantry.RemoveAt(0);
            if (Pantry.Count > 0 && UnityEngine.Time.time >= nextEaten)
            {
                Pantry.RemoveAt(0);
                nextEaten = UnityEngine.Time.time + PantryEatSeconds * 24f / (24f + Pantry.Count);
            }
            else if (Pantry.Count == 0) nextEaten = UnityEngine.Time.time + PantryEatSeconds;
            if (Networks.Count == 0) Pantry.Clear();
        }

        // ------ Ants at home ------
        private void UpdateAnts(float dt, int home)
        {
            int nodes = 0;
            foreach (TunnelNetwork n in Networks) nodes += n.Nodes.Count;
            int target = Networks.Count == 0 ? 0 : Mathf.Min(Mathf.Min(MaxTunnelAnts, home), nodes * 2);
            for (int i = Ants.Count - 1; i >= 0; i--)
                if (!Networks.Contains(Ants[i].Net) || i >= target) Ants.RemoveAt(i);
            while (Ants.Count < target)
            {
                TunnelNetwork net = Networks[rng.Next(Networks.Count)];
                int start = rng.Next(net.Nodes.Count);
                if (net.Nodes[start].Broken) start = 0;
                var a = new TunnelAnt
                {
                    Net = net, From = start, To = start, T = 1f, Pause = Rand(0f, 2f), Side = Rand(-1f, 1f),
                    Speed = Rand(0.014f, 0.024f), Variant = rng.Next(4), Soldier = Rand() < 0.08f,
                };
                Ants.Add(a);
            }
            foreach (TunnelAnt a in Ants) StepAnt(a, dt);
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
