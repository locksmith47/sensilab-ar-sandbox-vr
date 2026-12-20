//
//  AntColonySim.cs
//
//  The ant colony itself, ported from the projector sandbox's ant simulation (AntSimulation, ForagerAnt,
//  SoldierAnt, QueenAnt, SpiderAgent, GrassHopper, BlueBerryAgent, LiftedAgentHandler, Nest, FoodSource,
//  AgentPartitioningGrid). The behaviour is the original's; what changed is the plumbing:
//
//  - One object steps everything on a fixed 50 Hz tick (the original's FixedUpdate), instead of a MonoBehaviour
//    and coroutines per ant. Timers are kept on the agents.
//  - Distances are in sim units of UnitMetres (4 mm, about a Kinect pixel of the original), so its numbers
//    (speeds per tick, ranges, radii) carry over. x/y here are tray x/z.
//  - Water and the pit's edges block ants through a lookup in a cached height grid, not Physics2D colliders
//    traced from a texture. Water is the sand lower than a level the page sets.
//  - Agents look for each other with distance checks and a grid rebuilt each tick, not physics raycasts.
//
//  Nothing here draws; AntColonyRenderer reads the lists.
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using System.Collections.Generic;
using UnityEngine;

namespace ARSandbox.AntColony
{
    public enum AgentKind { Forager, Soldier, Queen, Spider, Grasshopper, Berry }

    public class Agent
    {
        public AgentKind Kind;
        public Vector2 Pos;             // sim units, x across the tray, y along it
        public float Dir;               // degrees, from +x towards +y
        public bool Active = true;      // false once gone (back in the nest, removed); dropped from lists
        public bool Alive = true;

        // Movement, as the original's SetAgentProperties.
        public float Speed, ChangeProb, DirVar, StopProb, StopMean, StopVar;
        public float Health, Radius, Weight, LiftStrength;
        public bool IsFoodSource;
        public int StopTime;

        // Being carried (spiders, grasshoppers and berries).
        public float WeightSupported;
        public readonly List<Agent> Lifters = new List<Agent>(4);
        public bool LiftedToDestination;
        public float CarryDir, CarryGoal, CarryIgnoreUntil, CarryScent;
        public bool CarryStarted;
        public float CarryNearest, CarryNearerAt, CarryMemoryUntil;    // how near home it has got, when, and whether to stop trusting the trail
        public float Shrink = 1f;       // 1 .. 0 as it is pulled down into the nest

        // Foragers.
        public bool HasFood, AlertFood, FearMode, ForceReturnHome;
        public int FoodType;
        public float Scent, ScentDecay;
        public float HomeScent;         // what it lays on the way out: full at the nest, less the further it walks
        public float ReturnAt, StarveClock, StarveSeconds, BaseSpeed;
        public bool AttemptingLift, InLiftPosition, RepositioningDuringLift;
        public Agent Lifted;
        public float LiftAngle, LiftWaitStart;
        public Vector2 LiftVec;
        public int LiftRepositions;
        public float IgnoreScentUntil;

        // Soldiers.
        public bool FoundThreat, Attacking, MakeFoodScent;
        public Agent Target;
        public Vector2 BiteVec;
        public int AttackTime;
        public float IgnoreTargetUntil, NextScentCheck;

        // Queen.
        public float NestAt;
        public bool Digging;
        public float DigStart;

        // Spider and grasshopper.
        public float GoalDir, StopRotDelta, SpawnTime, AttackStart, HurtUntil;
        public Agent Prey;
        public float NextLook, NextAttack;
        public int Kills;
        public float DropFrom = 0.1f;   // metres above the sand it was dropped from (drawn falling)
        public Agent Meal;              // the ant a spider has caught and is eating
        public float MealUntil, HungryAt, ChaseUntil, BittenAt, FleeUntil;
        public int MealsWanted;
        public int HopRest;
        public float HopUntil;

        // Drawing.
        public float WalkPhase;         // sim units walked
        public float DeathTime;
        public int Variant;
        public Vector2 Lunge;           // soldier bite, sim units
        // Where an ant is drawn, which way its body points (a unit vector) and how far its legs have walked: its nose
        // goes where it is, and the rest of it is pulled along behind (AntColonySim.Follow).
        public Vector2 Shown, Facing, Tow;
        public float Stride;
        public bool Following;
        // Thrown up out of an opened nest, and then running about for a bit before it thinks of home.
        public float AirFrom, AirUntil, AirHeight;      // seconds, metres
        public float ScatterUntil;
        // An egg carried out of a flooded nest, and how long it has still to go before it hatches (seconds).
        public bool HasEgg;
        public float EggLeft;
        // Loose things lying in water drift to the shore: which way, and when to look again.
        public Vector2 Drift;
        public float NextDrift;
    }

    public class Nest
    {
        public Vector2 Pos;
        public float StartHeight, BrokenHeight;     // metres
        public bool Destroyed;
        public bool Gone;
        public float Born;
        public float AttractionRange = 10f, CollectionRange = 0.5f;
        // A way in besides the main one: dug by a grown colony, or opened by digging the sand off a tunnel. The tunnels
        // (AntNestTunnels) make and remove these.
        public bool Entrance;
        // The tunnels under it are watched (AntNestTunnels), which says when it's wrecked; otherwise digging here does.
        public bool Tunnelled;
        // Its ant hill: how big (1 the main one's, 0 none), and whether it has been scooped away for now.
        public float HillSize = 1f;
        public bool Razed;
        // How full of water it is (rain soaking in, the water coming up close): 1 and it floods.
        public float Soak;

        public bool InAttraction(Vector2 p) { return !Destroyed && (p - Pos).sqrMagnitude < AttractionRange * AttractionRange; }
        public bool InCollection(Vector2 p) { return !Destroyed && (p - Pos).sqrMagnitude < CollectionRange * CollectionRange; }
    }

    // One thing carried home and not eaten yet: a FoodSource type, or a dead animal.
    public struct StoredFood
    {
        public const int Prey = -1;
        public int Type;
        public float Left;      // how much of it, in ants' loads
    }

    public class FoodSource
    {
        // Fruit is big: ants break pieces off it (a blueberry, a chunk of strawberry, a raspberry's drupelets) that
        // several carry home together. One ant carries a seed, a sugar crystal or a crumb.
        public const int Raspberry = 0, Seeds = 1, Sugar = 2, Crumbs = 3, Blueberries = 4, Strawberry = 5, Types = 6;
        public static readonly string[] Names = { "Raspberry", "Seeds", "Sugar", "Crumbs", "Blueberries", "Strawberry" };
        public static bool IsLarge(int type) { return type == Raspberry || type >= Blueberries; }
        public Vector2 Pos;
        public int Type, Left, Max;
        public float DelayUntil, Rotation, Born;
        public float DropFrom;      // metres above the sand it was dropped from (drawn falling)
        public bool Gone;
        public float AttractionRange = 6f, CollectionRange = 3f;

        public bool Large { get { return IsLarge(Type); } }
        public float LeftRatio { get { return Max > 0 ? (float)Left / Max : 0; } }
        public bool InAttraction(Vector2 p) { return (p - Pos).sqrMagnitude < AttractionRange * AttractionRange; }
        public bool InCollection(Vector2 p) { return (p - Pos).sqrMagnitude < CollectionRange * CollectionRange; }
    }

    public class AntColonySim
    {
        public const float UnitMetres = 0.004f;
        public const float TickSeconds = 0.02f;

        // ------ Settings (the original's numbers) ------
        // A new colony is the queen and a few ants. She lays an egg for every FoodPerAnt of food brought home (an ant
        // carries 1, a piece of fruit is worth 4 to 6), and they hatch HatchSeconds later, one in ten a soldier.
        public int StartForagers = 20;
        public int StartSoldiers = 2;
        public float FoodPerAnt = 2f;
        public float HatchSeconds = 10f;
        public float EggsPerSecond = 4f;
        // She eats into the store slowly, so it fills up while food is coming in: about this long to finish it.
        public float StoreSeconds = 20f;
        public int MaxForagers = 700;           // as big as the colony gets
        public int MaxSoldiers = 70;
        // With fewer foragers than this she lays from her own reserves, so bad luck doesn't end a young colony.
        public int FewForagers = 20;
        // How long a forager looks for food before it turns back, and how long it lasts after that. (The original's 25
        // and 35 s didn't get an ant across this pit and home again.)
        public float ForageSeconds = 45f, HomewardSeconds = 60f;
        // How much of the colony goes out without being called to food, and how much at most.
        public float OutShare = 0.6f, MostOutShare = 0.9f;
        public int FieldForagersForSteadySpawn = 175;
        public float SteadyAntsPerSecond = 10f;
        public int MaxDeadBodies = 300;
        public float DeadFadeSeconds = 45f;
        public int MaxBerries = 40;
        public float WaterLevel = 0.2f;          // fraction of the sand's height range (frozen at Freeze) under water
        // How far the sand at a nest may be dug down (or a broken one built back up) before it counts, metres.
        public float NestDigMetres = 0.012f;
        // Spiders hunt to eat: an ant or two, then nothing until they're hungry again. How far they notice ants
        // (units), how fast they run at them (units a tick; ants walk at about 0.18), how long they chase one before
        // giving up, how long a meal takes, and how long one or two last them.
        public float SpiderSight = 26f;
        public float SpiderChaseSpeed = 0.25f;
        public float SpiderChaseSeconds = 5f;
        public float SpiderEatSeconds = 6f;
        public float SpiderFedSeconds = 25f;
        public float SpiderHealth = 120f;
        // How many soldiers at once it runs from, how fast, and how long after that it stays off its food.
        public int SpiderFleesFrom = 4;
        public float SpiderFleeSpeed = 0.32f;
        public float SpiderShakenSeconds = 4f;
        // Soldiers run at a threat (times their walk), and lose it when it gets this far away (units).
        public float SoldierCharge = 1.3f;
        public float SoldierLoseUnits = 14f;
        // How near one has to come to a spider to go for it, and what each bite (two or three a second) takes off it.
        public float SoldierNoticeUnits = 6f;
        public float SoldierBite = 1.5f;
        public float NestBuryMetres = 0.012f;
        // Rain: how long it has to fall right on the nest (or a way into it) to flood it, how far from a way in it
        // still soaks in (units, falling off with distance), and how long a soaked nest takes to dry out. The water
        // coming up within FloodSeepLevels of the nest (a fraction of the height range) seeps in too, slower.
        public float FloodSeconds = 6f;
        public float SoakUnits = 15f;
        public float DrySeconds = 25f;
        public float FloodSeepLevels = 0.15f;
        // A flooded nest: how many of the ants at home come rushing out at most, and over how long.
        public int MostFloodedOut = 260;
        public float FloodOutSeconds = 3.5f;

        // ------ State ------
        public readonly List<Agent> Foragers = new List<Agent>();
        public readonly List<Agent> Soldiers = new List<Agent>();
        public readonly List<Agent> Others = new List<Agent>();      // spiders, grasshoppers, berries
        public readonly List<Agent> Dead = new List<Agent>();        // dead ants and soldiers (bodies)
        public readonly List<Nest> Nests = new List<Nest>();
        public readonly List<FoodSource> Foods = new List<FoodSource>();
        public Agent Queen;

        public float Time { get; private set; }
        public float Width { get; private set; }        // sim units
        public float Height { get; private set; }
        public AntPheromones Scent { get; private set; }
        public AntWayHome Way { get; private set; }
        public int FoodCollected { get; private set; }
        public int ForagersLeft { get { return totalForagers; } }
        public int SoldiersLeft { get { return totalSoldiers; } }
        public int FieldForagers { get { return fieldForagers; } }
        public int FieldSoldiers { get { return fieldSoldiers; } }
        public int OutCount { get { return fieldForagers + fieldSoldiers; } }
        public int InNestCount { get { return totalForagers + totalSoldiers - OutCount; } }
        public int EggCount { get { return eggs.Count; } }
        // What's in the nest's store, oldest (next to be eaten) first: one entry for each thing carried home.
        public readonly List<StoredFood> Stored = new List<StoredFood>();
        public float FoodStore { get { float sum = 0; foreach (StoredFood f in Stored) sum += f.Left; return sum; } }
        // Floods so far, and eggs carried out of one and safely into a nest again.
        public int Floods { get; private set; }
        public int EggsSaved { get; private set; }
        // How soaked the colony's nest is now (0..1).
        public float NestSoak { get { Nest n = OperatingNest(); return n != null ? n.Soak : 0f; } }
        public float WaterHeight { get; private set; }  // metres above the sand bed; below it is water
        public float LowHeight { get; private set; }
        public float HighHeight { get; private set; }

        private int totalForagers, totalSoldiers, fieldForagers, fieldSoldiers;
        private float antsPerSecond, antsOnTick, nextEgg;
        private readonly Queue<float> eggs = new Queue<float>();      // when each hatches
        private readonly Queue<float> eggsOut = new Queue<float>();   // eggs on their way out of a flooded nest (seconds left)
        private float lastRain = -100f;
        private float nextDecay;
        private int nextWaterRow;

        // Heights, metres, at whole sim units (0..Width x 0..Height inclusive).
        private int hw, hh;
        private float[] heights;
        private int nextHeightRow;
        private bool heightsReady;

        // The grid ants are sorted into each tick (spiders find their prey with it; ants avoid crowds).
        private const int GridW = 30, GridH = 24;
        private readonly int[] cellStart = new int[GridW * GridH + 1];
        private Agent[] sorted = new Agent[256];
        private int[] agentCell = new int[256];
        private readonly List<Agent> gridAgents = new List<Agent>();

        private readonly List<Agent> scratch = new List<Agent>();

        public AntColonySim(Vector2 sizeMetres)
        {
            Width = sizeMetres.x / UnitMetres;
            Height = sizeMetres.y / UnitMetres;
            hw = Mathf.CeilToInt(Width) + 1;
            hh = Mathf.CeilToInt(Height) + 1;
            heights = new float[hw * hh];
            Scent = new AntPheromones(Mathf.CeilToInt(Width / 2f), Mathf.CeilToInt(Height / 2f));
            Way = new AntWayHome(Width, Height);
        }

        // ------ Heights ------
        // Reads `rows` rows of the height grid from the sand (all of it when rows <= 0), carrying on next call.
        public void RefreshHeights(DepthSource ds, float metresPerUnit, int rows)
        {
            if (rows <= 0 || !heightsReady) rows = hh;
            for (int r = 0; r < rows; r++)
            {
                int y = nextHeightRow;
                float v = Mathf.Clamp01(y / Height);
                int o = y * hw;
                bool changed = false;
                for (int x = 0; x < hw; x++)
                {
                    float h = ds.GetHeight(new Vector2(Mathf.Clamp01(x / Width), v)) * metresPerUnit, d = h - heights[o + x];
                    if (d > HeightTolerance || d < -HeightTolerance) { heights[o + x] = h; changed = true; }
                }
                if (changed) HeightVersion++;
                nextHeightRow = (nextHeightRow + 1) % hh;
            }
            heightsReady = true;
        }

        public bool HeightsReady { get { return heightsReady; } }
        // Goes up whenever the height grid changes, so what's made from it is only made again when it has to be.
        public int HeightVersion { get; private set; }
        private const float HeightTolerance = 0.0001f;
        // The height grid itself (metres, row-major, GridWidth x GridHeight samples at whole sim units). Read only.
        public float[] HeightGrid { get { return heights; } }
        public int HeightGridWidth { get { return hw; } }
        public int HeightGridHeight { get { return hh; } }

        // The sand's height range now (2nd and 98th percentile), which the water level and the "high ground"
        // the queen wants are measured against. Kept until frozen again, so digging doesn't move the water.
        public void Freeze()
        {
            int step = Mathf.Max(1, heights.Length / 4000);
            var sample = new List<float>(heights.Length / step + 1);
            for (int i = 0; i < heights.Length; i += step) sample.Add(heights[i]);
            sample.Sort();
            LowHeight = sample[Mathf.Clamp((int)(sample.Count * 0.02f), 0, sample.Count - 1)];
            HighHeight = sample[Mathf.Clamp((int)(sample.Count * 0.98f), 0, sample.Count - 1)];
            UpdateWaterHeight();
        }

        public void SetWaterLevel(float level)
        {
            WaterLevel = Mathf.Clamp01(level);
            UpdateWaterHeight();
        }

        private void UpdateWaterHeight()
        {
            // No water at level 0 (even where the sand is lower than the 2nd percentile).
            WaterHeight = WaterLevel <= 0.001f ? -1f : LowHeight + WaterLevel * (HighHeight - LowHeight);
        }

        // 0 at the low end of the range, 1 at the top (1 everywhere when the sand is flat).
        public float HeightFraction(float h)
        {
            float range = HighHeight - LowHeight;
            if (range < 0.005f) return 1f;
            return Mathf.Clamp01((h - LowHeight) / range);
        }

        // Bilinear height (metres) at a sim position.
        public float HeightAt(float x, float y)
        {
            float fx = Mathf.Clamp(x, 0, hw - 1.001f), fy = Mathf.Clamp(y, 0, hh - 1.001f);
            int x0 = (int)fx, y0 = (int)fy;
            float tx = fx - x0, ty = fy - y0;
            int i = y0 * hw + x0;
            float a = heights[i] + (heights[i + 1] - heights[i]) * tx;
            float b = heights[i + hw] + (heights[i + hw + 1] - heights[i + hw]) * tx;
            return a + (b - a) * ty;
        }

        public float HeightAt(Vector2 p) { return HeightAt(p.x, p.y); }

        // Under water, or off the sand (with a margin of a unit at the edges).
        public bool Blocked(float x, float y)
        {
            if (x < 1f || y < 1f || x > Width - 1f || y > Height - 1f) return true;
            if (WaterHeight < 0) return false;
            return heights[(int)(y + 0.5f) * hw + (int)(x + 0.5f)] < WaterHeight;
        }

        public bool Blocked(Vector2 p) { return Blocked(p.x, p.y); }

        public bool UnderWater(Vector2 p)
        {
            return WaterHeight >= 0 && HeightAt(p) < WaterHeight;
        }

        // ------ Starting over ------
        public void Reset()
        {
            Foragers.Clear();
            Soldiers.Clear();
            Others.Clear();
            Dead.Clear();
            Nests.Clear();
            Foods.Clear();
            Queen = null;
            Scent.Clear();
            Way.Clear();
            bursts.Clear();
            FoodCollected = 0;
            totalForagers = totalSoldiers = 0;
            eggs.Clear();
            eggsOut.Clear();
            Floods = EggsSaved = 0;
            lastRain = -100f;
            Stored.Clear();
            nextEgg = 0;
            fieldForagers = fieldSoldiers = 0;
            antsPerSecond = 0;
            antsOnTick = 0;
            nextDecay = Time + 0.1f;
        }

        // A colony on the highest ground away from the edges (the original started here).
        public void StartColony()
        {
            Reset();
            PlaceQueen(HighGround());
        }

        public Vector2 HighGround()
        {
            Vector2 best = new Vector2(Width * 0.5f, Height * 0.5f);
            float bestH = float.MinValue;
            const int margin = 25;
            for (int y = margin; y < hh - margin; y += 2)
            {
                for (int x = margin; x < hw - margin; x += 2)
                {
                    float h = heights[y * hw + x];
                    if (h > bestH) { bestH = h; best = new Vector2(x, y); }
                }
            }
            return best;
        }

        // Dry enough for a nest to last, and clear of the edges.
        public bool CanNestAt(Vector2 pos)
        {
            const float margin = 8f;
            if (pos.x < margin || pos.y < margin || pos.x > Width - margin || pos.y > Height - margin || Blocked(pos)) return false;
            return WaterHeight < 0 || HeightFraction(HeightAt(pos)) > WaterLevel + 0.12f;
        }

        // Sets down a queen who digs her nest right there, with the few ants she starts with.
        public Nest PlaceQueen(Vector2 pos)
        {
            totalForagers = StartForagers;
            totalSoldiers = StartSoldiers;
            SpawnQueen(pos);
            Nest nest = AddNest(pos);
            nest.Born = Time + 1.5f;
            Queen.Digging = true;
            Queen.DigStart = Time + 1.5f;
            return nest;
        }

        public Nest AddNest(Vector2 pos)
        {
            Scent.ClearType(AntPheromones.Home);    // trails to an old nest
            var nest = new Nest { Pos = pos, StartHeight = HeightAt(pos), Born = Time };
            Nests.Add(nest);
            return nest;
        }

        // Another way in to the nest there is.
        public Nest AddEntrance(Vector2 pos, float hillSize)
        {
            var nest = new Nest { Pos = pos, StartHeight = HeightAt(pos), Born = Time, Entrance = true, HillSize = hillSize };
            Nests.Add(nest);
            return nest;
        }

        // The colony's main nest.
        public Nest OperatingNest()
        {
            foreach (Nest n in Nests) if (!n.Destroyed && !n.Entrance) return n;
            return null;
        }

        // The way in nearest to `from`.
        public Nest NearestNest(Vector2 from)
        {
            Nest best = null;
            float bestSqr = float.MaxValue;
            foreach (Nest n in Nests)
            {
                float d = (n.Pos - from).sqrMagnitude;
                if (n.Destroyed || d >= bestSqr) continue;
                bestSqr = d;
                best = n;
            }
            return best;
        }

        // The way out an ant takes: any of them, the main one twice as often as each of the others.
        private Nest WayOut()
        {
            Nest pick = null;
            int seen = 0;
            foreach (Nest n in Nests)
            {
                if (n.Destroyed || Time < n.Born + (n.Entrance ? 3f : 0f)) continue;
                int weight = n.Entrance ? 1 : 2;
                seen += weight;
                if (Random.Range(0, seen) < weight) pick = n;
            }
            return pick ?? OperatingNest();
        }

        // ------ Stepping ------
        public void Tick()
        {
            Time += TickSeconds;
            Breed();
            Spawn();
            EmitBursts();
            Way.Tick(this);
            if (Time >= nextDecay)
            {
                nextDecay += 0.1f;
                if (nextDecay < Time) nextDecay = Time + 0.1f;
                Scent.Decay();
            }
            ClearScentUnderWater();
            RebuildGrid();

            for (int i = 0; i < Foragers.Count; i++) if (Foragers[i].Active) UpdateForager(Foragers[i]);
            for (int i = 0; i < Soldiers.Count; i++) if (Soldiers[i].Active) UpdateSoldier(Soldiers[i]);
            if (Queen != null && Queen.Active) UpdateQueen(Queen);
            for (int i = 0; i < Others.Count; i++)
            {
                Agent o = Others[i];
                if (!o.Active) continue;
                if (o.LiftedToDestination) { o.Shrink *= 0.93f; if (o.Shrink < 0.02f) o.Active = false; continue; }
                if ((!o.Alive || o.Kind == AgentKind.Berry) && !IsLifted(o)) WashAshore(o);
                switch (o.Kind)
                {
                    case AgentKind.Spider: UpdateSpider(o); break;
                    case AgentKind.Grasshopper: UpdateGrasshopper(o); break;
                }
            }
            UpdateNests();

            Compact(Foragers);
            Compact(Soldiers);
            Compact(Others);
            for (int i = Dead.Count - 1; i >= 0; i--)
                if (Time - Dead[i].DeathTime > DeadFadeSeconds) Dead.RemoveAt(i);
            while (Dead.Count > MaxDeadBodies) Dead.RemoveAt(0);
            for (int i = Foods.Count - 1; i >= 0; i--) if (Foods[i].Gone) Foods.RemoveAt(i);
            for (int i = Nests.Count - 1; i >= 0; i--) if (Nests[i].Gone) Nests.RemoveAt(i);
            if (Queen != null && !Queen.Active) Queen = null;

            for (int i = 0; i < Foragers.Count; i++) Follow(Foragers[i]);
            for (int i = 0; i < Soldiers.Count; i++) Follow(Soldiers[i]);
            if (Queen != null) Follow(Queen);
        }

        // An ant's heading is changed by chance and by scent every step, up to 50 times a second, which looked like it
        // was shaking. So it's drawn as if its nose went where it is and its body was towed behind: that swings round
        // smoothly, and turning back, it turns on the spot first. Held to something (carrying, biting), it faces that.
        private const float TowUnits = 1.6f, TurnDegrees = 11f, MostShift = 0.8f;

        private void Follow(Agent a)
        {
            if (!a.Following)
            {
                a.Following = true;
                a.Facing = Heading(a.Dir);
                a.Tow = a.Pos - a.Facing * TowUnits;
                a.Shown = a.Pos;
                return;
            }
            bool held = (a.AttemptingLift && a.InLiftPosition) || a.Attacking || a.Digging;
            Vector2 want = a.Facing, d = a.Pos - a.Tow;
            float m = d.magnitude;
            if (held) want = Heading(a.Dir);
            else if (m > TowUnits * 0.4f) want = d / m;
            float off = Mathf.Atan2(a.Facing.x * want.y - a.Facing.y * want.x, Vector2.Dot(a.Facing, want));
            float turn = Mathf.Clamp(off * 0.3f, -TurnDegrees * Mathf.Deg2Rad, TurnDegrees * Mathf.Deg2Rad);
            if (Mathf.Abs(turn) > 1e-4f)
            {
                float c = Mathf.Cos(turn), s = Mathf.Sin(turn);
                a.Facing = new Vector2(a.Facing.x * c - a.Facing.y * s, a.Facing.x * s + a.Facing.y * c).normalized;
            }
            if (held) a.Tow = a.Pos - a.Facing * TowUnits;
            else if (m > TowUnits) a.Tow = a.Pos - d * (TowUnits / m);
            Vector2 shift = a.Tow + a.Facing * TowUnits - a.Shown;
            float far = shift.magnitude;
            if (far > MostShift) { shift *= MostShift / far; far = MostShift; }
            a.Shown += shift;
            a.Stride += far + Mathf.Abs(turn) * 0.6f;
        }

        // ------ Bursting out ------
        // Digging into a nest: the ants in there come flying out, over a second or two, and run about in a panic.
        // A flood's ants aren't thrown: they rush out (Rush), some with eggs (Eggs, taken from eggsOut).
        private struct Burst { public Vector2 Pos; public float Foragers, Soldiers, PerTick; public int Eggs; public bool Rush; }
        private readonly List<Burst> bursts = new List<Burst>();
        public int BurstCount { get; private set; }     // ants thrown out so far

        public void BurstOut(Vector2 pos, int foragers, int soldiers, float seconds, int eggsCarried = 0, bool rush = false)
        {
            if (bursts.Count >= 24 || foragers + soldiers <= 0) return;
            bursts.Add(new Burst
            {
                Pos = pos, Foragers = foragers, Soldiers = soldiers, Eggs = eggsCarried, Rush = rush,
                PerTick = (foragers + soldiers) * TickSeconds / Mathf.Max(TickSeconds, seconds),
            });
        }

        private void EmitBursts()
        {
            for (int i = bursts.Count - 1; i >= 0; i--)
            {
                Burst b = bursts[i];
                int n = (int)b.PerTick + (Random.value < b.PerTick - (int)b.PerTick ? 1 : 0);
                for (; n > 0 && b.Foragers + b.Soldiers >= 1f; n--)
                {
                    bool soldier = Random.value * (b.Foragers + b.Soldiers) < b.Soldiers;
                    List<Agent> list = soldier ? Soldiers : Foragers;
                    int before = list.Count;
                    Vector2 at = b.Pos + Random.insideUnitCircle;
                    if (Blocked(at)) at = b.Pos;
                    if (soldier) { b.Soldiers--; CreateSoldiers(1, at, Random.value * 360f); }
                    else { b.Foragers--; CreateAnts(1, at, 0, true); }
                    if (list.Count <= before) continue;
                    Agent a = list[list.Count - 1];
                    if (!b.Rush) { Throw(a); continue; }
                    Rush(a);
                    // Eggs first: every one that can be carried out is.
                    if (!soldier && b.Eggs > 0 && eggsOut.Count > 0)
                    {
                        b.Eggs--;
                        a.HasEgg = true;
                        a.EggLeft = eggsOut.Dequeue();
                        a.ReturnAt = Time + ForageSeconds * 2f;     // patient: it's waiting for a new nest
                    }
                }
                if (b.Foragers + b.Soldiers < 1f) bursts.RemoveAt(i); else bursts[i] = b;
            }
        }

        private void Throw(Agent a)
        {
            a.AirFrom = Time;
            a.AirUntil = Time + Random.Range(0.3f, 0.6f);
            a.AirHeight = Random.Range(0.012f, 0.035f);
            a.ScatterUntil = a.AirUntil + Random.Range(1.5f, 4.5f);
            BurstCount++;
        }

        // Out of a flooded nest at a run, in every direction, before it thinks where to go.
        private void Rush(Agent a)
        {
            a.ScatterUntil = Time + Random.Range(1f, 2.5f);
            a.Speed = a.BaseSpeed * 1.5f;
            BurstCount++;
        }

        // In the air: carries on the way it was thrown, as far as the water.
        private bool Flying(Agent a)
        {
            if (Time >= a.AirUntil) return false;
            Vector2 next = a.Pos + Heading(a.Dir) * a.BaseSpeed * 2.5f;
            if (!Blocked(next)) a.Pos = next;
            return true;
        }

        // ------ Things lying in the water ------
        // Something dead or dropped in a puddle (or too near one for ants to stand round it) drifts to the shore:
        // nothing could get at it, and it lay there until somebody put sand under it.
        private void WashAshore(Agent o)
        {
            if (Time >= o.NextDrift)
            {
                o.NextDrift = Time + 0.4f;
                o.Drift = Vector2.zero;
                int dry = 0;
                Vector2 towards = Vector2.zero;
                for (int k = 0; k < 12; k++)
                {
                    Vector2 h = Heading(k * 30f);
                    if (Blocked(o.Pos + h * o.Radius)) continue;
                    dry++;
                    towards += h;
                }
                if (!Blocked(o.Pos) && dry >= 7) return;
                if (dry > 0 && towards.sqrMagnitude > 0.04f) o.Drift = towards.normalized;
                else
                {
                    // Nothing dry near it: the nearest that is.
                    for (int r = 3; r <= 60 && o.Drift == Vector2.zero; r += 3)
                        for (int k = 0; k < 16; k++)
                            if (!Blocked(o.Pos + Heading(k * 22.5f) * (o.Radius + r))) { o.Drift = Heading(k * 22.5f); break; }
                }
            }
            if (o.Drift == Vector2.zero) return;
            o.Pos += o.Drift * 0.08f;
            foreach (Agent l in o.Lifters) l.Pos += o.Drift * 0.08f;
        }

        private static void Compact(List<Agent> list)
        {
            int w = 0;
            for (int r = 0; r < list.Count; r++)
                if (list[r].Active) list[w++] = list[r];
            if (w < list.Count) list.RemoveRange(w, list.Count - w);
        }

        // The queen lays while there's food in the nest, and eggs hatch.
        private void Breed()
        {
            if (OperatingNest() == null) return;
            int foragers = totalForagers + eggs.Count;
            if (Time >= nextEgg)
            {
                float store = FoodStore;
                if (store >= FoodPerAnt && foragers + totalSoldiers < MaxForagers + MaxSoldiers)
                {
                    EatFromStore(FoodPerAnt);
                    eggs.Enqueue(Time + HatchSeconds);
                    nextEgg = Time + Mathf.Max(1f / EggsPerSecond, FoodPerAnt * StoreSeconds / Mathf.Max(store, 10f));
                }
                else if (foragers < FewForagers)
                {
                    eggs.Enqueue(Time + HatchSeconds);
                    nextEgg = Time + 2.5f;
                }
            }
            while (eggs.Count > 0 && eggs.Peek() <= Time)
            {
                eggs.Dequeue();
                if (totalSoldiers < MaxSoldiers && (totalSoldiers * 10 < totalForagers || totalForagers >= MaxForagers)) totalSoldiers++;
                else if (totalForagers < MaxForagers) totalForagers++;
            }
        }

        // A colony that can't grow any more doesn't pile up food for ever: the oldest goes.
        private const int MostStored = 200;

        private void Store(int type, float amount)
        {
            if (Stored.Count >= MostStored) Stored.RemoveAt(0);
            Stored.Add(new StoredFood { Type = type, Left = amount });
        }

        private void EatFromStore(float amount)
        {
            while (amount > 0.001f && Stored.Count > 0)
            {
                StoredFood f = Stored[0];
                float bite = Mathf.Min(amount, f.Left);
                amount -= bite;
                f.Left -= bite;
                if (f.Left > 0.001f) Stored[0] = f; else Stored.RemoveAt(0);
            }
        }

        // Ants come out: a steady trickle until OutShare of them are, more when food is coming in.
        private void Spawn()
        {
            Nest nest = OperatingNest();
            if (nest == null || Time < nest.Born + 2f) return;
            bool hungry = Stored.Count == 0 && totalForagers < 60;      // a small colony with nothing in store: nearly all go
            float steady = fieldForagers < Mathf.Min(FieldForagersForSteadySpawn, totalForagers * (hungry ? MostOutShare : OutShare))
                           ? Mathf.Min(SteadyAntsPerSecond, 1f + totalForagers * 0.05f) : 0f;
            antsPerSecond *= Mathf.Pow(0.99f, TickSeconds * 60f);
            antsOnTick += TickSeconds * (steady + antsPerSecond);
            if (antsOnTick > 1f && Random.value < 0.4f * TickSeconds * 60f)
            {
                int n = Mathf.FloorToInt(antsOnTick);
                antsOnTick -= n;
                n = Mathf.Min(n, Mathf.CeilToInt(totalForagers * MostOutShare) - fieldForagers);
                // A small colony with nothing in store can't count on its few scouts stumbling over food: half of
                // them set off roughly towards the nearest, as if they'd caught its smell.
                FoodSource smelt = hungry ? NearestFood(nest.Pos, 60f) : null;
                if (smelt == null) { for (int i = 0; i < n; i++) CreateAnts(1); return; }
                for (int i = 0; i < n; i++)
                {
                    if (Random.value < 0.5f) CreateAnts(1, nest.Pos, DirDeg(smelt.Pos - nest.Pos) + Random.Range(-25f, 25f));
                    else CreateAnts(1);
                }
            }
        }

        private FoodSource NearestFood(Vector2 from, float within)
        {
            FoodSource best = null;
            float bestSqr = within * within;
            foreach (FoodSource f in Foods)
            {
                float d = (f.Pos - from).sqrMagnitude;
                if (f.Gone || d > bestSqr) continue;
                bestSqr = d;
                best = f;
            }
            return best;
        }

        // For tests: a colony this big, all at once.
        public void SetPopulation(int foragers, int soldiers)
        {
            totalForagers = Mathf.Clamp(foragers, fieldForagers, MaxForagers);
            totalSoldiers = Mathf.Clamp(soldiers, fieldSoldiers, MaxSoldiers);
        }

        private void ClearScentUnderWater()
        {
            if (WaterHeight < 0) return;
            // A few rows a step: the whole pit twice a second.
            AntPheromones s = Scent;
            for (int r = s.Height / 25; r >= 0; r--)
            {
                int y = nextWaterRow = (nextWaterRow + 1) % s.Height;
                for (int x = 0; x < s.Width; x++)
                {
                    float px = (x + 0.5f) * Width / s.Width, py = (y + 0.5f) * Height / s.Height;
                    if (Blocked(px, py)) s.ClearCell(x, y);
                }
            }
        }

        // ------ Creating things ------
        public void CreateAnts(int amount)
        {
            Nest nest = WayOut();
            if (nest != null) CreateAnts(amount, nest.Pos, 360f * Random.value);
        }

        public void CreateAnts(int amount, Vector2 pos, float dir, bool frightened = false)
        {
            int n = Mathf.Min(amount, totalForagers - fieldForagers);
            for (int i = 0; i < n; i++)
            {
                var a = new Agent { Kind = AgentKind.Forager, Pos = pos, Dir = dir, Variant = Random.Range(0, 4) };
                a.Speed = 0.14f + Random.value * 0.075f;
                a.ChangeProb = 0.5f; a.DirVar = 40; a.StopProb = 0.005f; a.StopMean = 15; a.StopVar = 10;
                a.Health = 10f; a.Radius = 0.1f; a.Weight = 1; a.LiftStrength = 1;
                a.BaseSpeed = a.Speed;
                a.Scent = a.HomeScent = 255f; a.ScentDecay = 0.06f;
                a.ReturnAt = Time + ForageSeconds;
                a.StarveSeconds = HomewardSeconds;
                a.FearMode = frightened;
                if (frightened) a.Dir = 360f * Random.value;
                Foragers.Add(a);
                fieldForagers++;
            }
        }

        public void CreateSoldiers(int amount, float dir)
        {
            Nest nest = OperatingNest();
            if (nest != null) CreateSoldiers(amount, nest.Pos, dir);
        }

        public void CreateSoldiers(int amount, Vector2 pos, float dir)
        {
            int n = Mathf.Min(amount, totalSoldiers - fieldSoldiers);
            for (int i = 0; i < n; i++)
            {
                var s = new Agent { Kind = AgentKind.Soldier, Pos = pos, Dir = dir, Variant = Random.Range(0, 4) };
                s.Speed = 0.14f + Random.value * 0.075f;
                s.ChangeProb = 0.3f; s.DirVar = 30; s.StopProb = 0.005f; s.StopMean = 15; s.StopVar = 10;
                s.Health = 100f; s.Radius = 0.2f; s.Weight = 1; s.LiftStrength = 1;
                s.BaseSpeed = s.Speed;
                s.Scent = 255f; s.ScentDecay = 0.4f;
                s.ReturnAt = Time + 30f;
                s.StarveSeconds = 60f;
                Soldiers.Add(s);
                fieldSoldiers++;
            }
        }

        public FoodSource AddFood(Vector2 pos, int type)
        {
            var f = new FoodSource { Pos = pos, Type = type, Rotation = Random.value * 360f, Born = Time };
            f.Max = f.Left = f.Large ? 15 : 250;
            Foods.Add(f);
            return f;
        }

        public Agent AddSpider(Vector2 pos)
        {
            var s = new Agent { Kind = AgentKind.Spider, Pos = pos, Dir = Random.value * 360f, SpawnTime = Time };
            s.Speed = 0.07f + Random.value * 0.05f;
            s.ChangeProb = 0.2f; s.DirVar = 15; s.StopProb = 0.015f; s.StopMean = 20; s.StopVar = 10;
            s.Health = SpiderHealth; s.Radius = 4.5f; s.Weight = 20; s.LiftStrength = 1;
            s.GoalDir = s.Dir;
            s.BittenAt = -100f;
            s.HungryAt = Time + 3f;
            s.MealsWanted = 2;
            Others.Add(s);
            return s;
        }

        public Agent AddGrasshopper(Vector2 pos)
        {
            var g = new Agent { Kind = AgentKind.Grasshopper, Pos = pos, Dir = Random.value * 360f, SpawnTime = Time };
            g.Speed = 0.4f + Random.value * 0.1f;
            g.ChangeProb = 0.2f; g.DirVar = 15; g.StopMean = 30; g.StopVar = 15;
            g.Health = 25f; g.Radius = 4f; g.Weight = 10; g.LiftStrength = 1;
            g.DropFrom = 0f;
            g.HopRest = 20;     // lands first
            Others.Add(g);
            return g;
        }

        // A piece of fruit, broken off a source of `type`.
        public Agent AddBerry(Vector2 pos, int type)
        {
            int berries = 0;
            foreach (Agent o in Others) if (o.Kind == AgentKind.Berry) berries++;
            if (berries >= MaxBerries) return null;
            var b = new Agent { Kind = AgentKind.Berry, Pos = pos, Dir = Random.value * 360f, Alive = false, SpawnTime = Time };
            // 4 to 6 ants' worth, or less while only a few are out: they'd never get a big piece moving.
            b.Weight = Mathf.Min(4f + Random.value * 2f, 1.5f + fieldForagers * 0.1f);
            b.Health = 1f; b.Radius = 2.4f * Mathf.Pow(Mathf.Min(1f, b.Weight / 4f), 1f / 3f); b.LiftStrength = 1; b.IsFoodSource = true;
            b.FoodType = type;
            b.Variant = Random.Range(0, 3);
            Others.Add(b);
            return b;
        }

        // A spot that's dry and on the sand, at least `awayFromNest` units from the colony's nest. Tries a few times.
        public bool TryRandomSpot(float margin, float awayFromNest, out Vector2 pos, float withinOfNest = float.MaxValue)
        {
            Nest nest = OperatingNest();
            for (int i = 0; i < 60; i++)
            {
                pos = new Vector2(Random.Range(margin, Width - margin), Random.Range(margin, Height - margin));
                if (Blocked(pos)) continue;
                if (nest != null && (pos - nest.Pos).magnitude < awayFromNest) continue;
                if (nest != null && (pos - nest.Pos).magnitude > withinOfNest) continue;
                return true;
            }
            pos = new Vector2(Width * 0.5f, Height * 0.5f);
            return withinOfNest == float.MaxValue && !Blocked(pos);
        }

        // A dry spot between `near` and `far` from the nest, with dry ground all the way there.
        public bool TrySpotByNest(float near, float far, out Vector2 pos)
        {
            pos = Vector2.zero;
            Nest nest = OperatingNest();
            if (nest == null) return false;
            const float margin = 12f;
            for (int i = 0; i < 80; i++)
            {
                Vector2 dir = Heading(Random.value * 360f);
                float d = Random.Range(near, far);
                pos = nest.Pos + dir * d;
                if (pos.x < margin || pos.y < margin || pos.x > Width - margin || pos.y > Height - margin) continue;
                bool clear = true;
                for (float s = 2f; s <= d + 4f && clear; s += 2f) clear = !Blocked(nest.Pos + dir * s);
                if (clear) return true;
            }
            return false;
        }

        // A hand on the sand: ants close by panic and run for home, laying alarm scent.
        public void Scare(Vector2 pos, float radius)
        {
            float r2 = radius * radius;
            foreach (Agent a in Foragers)
            {
                if (!a.Alive || a.AttemptingLift) continue;
                Vector2 d = a.Pos - pos;
                if (d.sqrMagnitude > r2) continue;
                if (!a.FearMode) { a.FearMode = true; a.Scent = 255f; }
                a.Dir = DirDeg(d) + Random.Range(-30f, 30f);
            }
            if (Queen != null && Queen.Alive && !Queen.Digging && (Queen.Pos - pos).sqrMagnitude < r2)
                Queen.Dir = DirDeg(Queen.Pos - pos);
        }

        // ------ Helpers ------
        public static float NormaliseAngle(float a)
        {
            if (a > 180) return a - 360 * Mathf.Ceil((a - 180) / 360);
            if (a < -180) return a + 360 * Mathf.Ceil((-a - 180) / 360);
            return a;
        }

        public static float DirDeg(Vector2 v) { return Mathf.Atan2(v.y, v.x) * Mathf.Rad2Deg; }
        public static float DirDeg(float x, float y) { return Mathf.Atan2(y, x) * Mathf.Rad2Deg; }

        public static Vector2 Heading(float deg)
        {
            float r = deg * Mathf.Deg2Rad;
            return new Vector2(Mathf.Cos(r), Mathf.Sin(r));
        }

        private int ScentX(Vector2 p) { return Mathf.Clamp((int)(p.x / Width * Scent.Width), 0, Scent.Width - 1); }
        private int ScentY(Vector2 p) { return Mathf.Clamp((int)(p.y / Height * Scent.Height), 0, Scent.Height - 1); }

        private static void ProbabilityToStop(Agent a)
        {
            if (Random.value < a.StopProb)
                a.StopTime = (int)(a.StopMean - a.StopVar / 2f + a.StopVar * Random.value);
        }

        private static bool IsStopped(Agent a)
        {
            if (a.StopTime > 0) { a.StopTime--; return true; }
            return false;
        }

        private static void ProbabilityToChangeDirection(Agent a)
        {
            if (Random.value < a.ChangeProb) a.Dir += -a.DirVar / 2f + Random.value * a.DirVar;
        }

        private static void Move(Agent a, float step)
        {
            a.Pos += Heading(a.Dir) * step;
            a.WalkPhase += step;
        }

        // An ant about to walk into water or off the sand turns away (90..270 degrees) instead. One already in
        // water (it rose, or the sand was dug from under it) climbs out to the nearest dry spot, or drowns.
        private bool Compensate(Agent a)
        {
            Vector2 next = a.Pos + Heading(a.Dir) * Mathf.Max(a.Speed, a.Radius);
            if (!Blocked(next)) return false;
            a.Dir += 90 + Random.value * 180;
            if (Blocked(a.Pos) && !Escape(a)) Kill(a);
            return true;
        }

        private bool Escape(Agent a)
        {
            for (int r = 1; r <= 16; r++)
            {
                float start = Random.value * 360f;
                int steps = r < 4 ? 8 : 16;
                for (int k = 0; k < steps; k++)
                {
                    Vector2 p = a.Pos + Heading(start + k * 360f / steps) * r;
                    if (!Blocked(p)) { a.Pos = p; return true; }
                }
            }
            return false;
        }

        private void Kill(Agent a)
        {
            if (!a.Alive) return;
            Hurt(a, a.Health + 1);
        }

        // ------ Hurting ------
        public bool Hurt(Agent a, float damage)
        {
            if (!a.Alive) return false;
            a.Health -= damage;
            switch (a.Kind)
            {
                case AgentKind.Forager:
                    if (a.Health < 0)
                    {
                        a.Alive = false;
                        a.DeathTime = Time;
                        a.Variant = Random.Range(0, 2);
                        if (a.AttemptingLift && a.InLiftPosition && a.Lifted != null) DropLift(a.Lifted, a);
                        a.AttemptingLift = false;
                        fieldForagers--;
                        totalForagers--;
                        a.Active = false;
                        Dead.Add(a);
                    }
                    break;
                case AgentKind.Soldier:
                    if (a.Health < 0)
                    {
                        a.Alive = false;
                        a.DeathTime = Time;
                        fieldSoldiers--;
                        totalSoldiers--;
                        a.Active = false;
                        Dead.Add(a);
                    }
                    break;
                case AgentKind.Queen:
                    if (a.Health < 0)
                    {
                        a.Alive = false;
                        a.DeathTime = Time;
                        a.Active = false;
                        Dead.Add(a);
                    }
                    break;
                case AgentKind.Spider:
                    if (a.Health < 0) { a.Alive = false; a.DeathTime = Time; a.Attacking = false; DropMeal(a); }
                    a.BittenAt = Time;
                    if (Time >= a.HurtUntil) a.HurtUntil = Time + 0.97f;
                    break;
                default:
                    if (a.Health < 0) { a.Alive = false; a.DeathTime = Time; }
                    break;
            }
            return a.Alive;
        }

        // ------ Carrying ------
        private static bool IsLifted(Agent t) { return t.WeightSupported >= t.Weight || t.LiftedToDestination; }

        private static void AttemptLift(Agent t, Agent lifter)
        {
            if (t.Lifters.Contains(lifter)) return;
            t.WeightSupported += lifter.LiftStrength;
            t.Lifters.Add(lifter);
        }

        private static void DropLift(Agent t, Agent lifter)
        {
            if (!t.Lifters.Remove(lifter)) return;
            t.WeightSupported -= lifter.LiftStrength;
        }

        private static void StopLifting(Agent lifter)
        {
            lifter.AttemptingLift = false;
            lifter.InLiftPosition = false;
            lifter.RepositioningDuringLift = false;
        }

        private void NewLiftVector(Agent a, float angle)
        {
            angle = NormaliseAngle(angle);
            a.LiftAngle = angle;
            float r = a.Lifted.Radius;
            float radius = r - r * 0.1f * Random.value + r * 0.2f * Random.value;
            // A dry place to stand, if there is one.
            for (int i = 0; i < 10 && Blocked(a.Lifted.Pos + Heading(angle) * radius); i++) angle += 137.5f;
            a.LiftAngle = NormaliseAngle(angle);
            a.LiftVec = Heading(angle) * radius;
        }

        // Two or more ants stuck with a piece of fruit too heavy for them cut it down, until they can carry it. A dead
        // spider or grasshopper takes more of them, and gets lighter, not smaller.
        private void Trim(Agent t)
        {
            bool fruit = t.Kind == AgentKind.Berry;
            float least = fruit ? 2f : 4f;
            if (t.WeightSupported < least || t.Weight <= least || IsLifted(t)) return;
            float w = Mathf.Max(least, t.Weight - 0.3f * TickSeconds);
            if (fruit) t.Radius *= Mathf.Pow(w / t.Weight, 1f / 3f);
            t.Weight = w;
        }

        // Everyone carrying `t` lets go and heads home.
        private void FreeLifters(Agent t)
        {
            for (int i = t.Lifters.Count - 1; i >= 0; i--)
            {
                Agent l = t.Lifters[i];
                l.ForceReturnHome = true;
                StopLifting(l);
            }
            t.Lifters.Clear();
            t.WeightSupported = 0;
        }

        // The carried thing, moved by its first carrier: home along the home trail, laying a food trail if it's food.
        private void UpdateCarry(Agent t, float speed)
        {
            if (Time >= t.CarryIgnoreUntil)
            {
                bool found = false;
                foreach (Nest nest in Nests)
                {
                    if (nest.InCollection(t.Pos) || (!nest.Destroyed && (nest.Pos - t.Pos).sqrMagnitude < (t.Radius * 0.6f) * (t.Radius * 0.6f)))
                    {
                        FreeLifters(t);
                        FoodCollected++;
                        antsPerSecond += t.Weight;
                        if (t.IsFoodSource || !t.Alive) Store(t.IsFoodSource ? t.FoodType : StoredFood.Prey, t.Weight);
                        t.LiftedToDestination = true;
                        return;
                    }
                    if (nest.InAttraction(t.Pos))
                    {
                        t.CarryDir = t.CarryGoal = DirDeg(nest.Pos - t.Pos);
                        found = true;
                    }
                }
                if (!found)
                {
                    // Everyone carrying it sniffs for the way home, not only where the middle of it is: a thin trail
                    // is easily missed by a big berry. Without a trail they go by memory, roughly towards the nest.
                    if (!t.CarryStarted) { t.CarryStarted = true; t.CarryDir = t.CarryGoal = WayHome(t.Pos); t.CarryNearest = float.MaxValue; }
                    // Trails cross and loop: when they've got no nearer home for a while they trust their memory instead.
                    // (Nearer the way they'd have to walk, round any water.)
                    Nest home = NearestNest(t.Pos);
                    float toGo = Way.Distance(t.Pos);
                    if (toGo < 0f) toGo = home == null ? 0f : (home.Pos - t.Pos).magnitude;
                    if (toGo < t.CarryNearest - 1f) { t.CarryNearest = toGo; t.CarryNearerAt = Time; }
                    else if (home != null && Time - t.CarryNearerAt > 3f && Time >= t.CarryMemoryUntil)
                    {
                        t.CarryMemoryUntil = Time + 5f;
                        t.CarryNearerAt = Time + 5f;
                        t.CarryNearest = toGo;
                    }
                    bool byMemory = Time < t.CarryMemoryUntil;
                    ScentResult best = Scent.Strongest(ScentX(t.Pos), ScentY(t.Pos), AntPheromones.Home, t.CarryDir);
                    Vector2 from = t.Pos;
                    foreach (Agent l in t.Lifters)
                    {
                        ScentResult r = Scent.Strongest(ScentX(l.Pos), ScentY(l.Pos), AntPheromones.Home, t.CarryDir);
                        if (r.Highest > best.Highest) { best = r; from = l.Pos; }
                    }
                    if (!byMemory && best.Highest > 0 && Random.value < best.Life / 255f)
                        t.CarryGoal = DirDeg(from + new Vector2(best.Dx * Width / Scent.Width, best.Dy * Height / Scent.Height) - t.Pos);
                    else if ((byMemory || best.Highest <= 0) && Random.value < 0.1f) t.CarryGoal = WayHome(t.Pos);
                }
            }
            if (Random.value < 0.3f) t.CarryGoal += -10f + Random.value * 20f;
            t.CarryDir = NormaliseAngle(Mathf.LerpAngle(t.CarryDir, t.CarryGoal, 0.3f));

            Vector2 dir = Heading(t.CarryDir);
            // Going by the trail it's kept well clear of water. Going by memory they know the way round, which may be
            // a gap narrower than what they're carrying.
            bool squeeze = Time < t.CarryMemoryUntil;
            float probe = squeeze ? 0.6f + speed : t.Radius * 0.8f + speed;
            if (Blocked(t.Pos))
            {
                // The water has risen round it, or the sand under it was dug: out to the nearest dry sand.
                WashAshore(t);
            }
            else if (Blocked(t.Pos + dir * probe))
            {
                if (!squeeze && Way.Distance(t.Pos) >= 0f)
                {
                    // Water in the way: round it, the way they remember.
                    t.CarryMemoryUntil = Time + 4f;
                    t.CarryNearerAt = Time + 4f;
                    t.CarryGoal = WayHome(t.Pos);
                }
                else
                {
                    t.CarryGoal = BounceDir(t.Pos, t.CarryDir, probe);
                    if (Time >= t.CarryIgnoreUntil) t.CarryIgnoreUntil = Time + (squeeze ? 0.25f : 1f);
                }
            }
            else
            {
                t.Pos += dir * speed;
            }
            if (t.IsFoodSource)
            {
                t.CarryScent = Mathf.Clamp(t.CarryScent - 0.06f, 0, 255);
                Scent.Lay(ScentX(t.Pos), ScentY(t.Pos), AntPheromones.Food, t.CarryScent);
            }
        }

        // Roughly towards the nest, as well as an ant remembers it: straight there, or if there's water between, the way
        // round it.
        private float WayHome(Vector2 from)
        {
            Nest nest = NearestNest(from);
            if (nest == null) return Random.value * 360f;
            Vector2 along;
            if (!ClearPath(from, nest.Pos, 0f) && Way.Along(from, 4, out along)) return DirDeg(along - from) + Random.Range(-8f, 8f);
            return DirDeg(nest.Pos - from) + Random.Range(-20f, 20f);
        }

        // A direction bounced off the water or edge around `pos`: the heading reflected about the shore's normal
        // (from which of eight points around are blocked), with a little randomness.
        private float BounceDir(Vector2 pos, float dirDeg, float probe)
        {
            Vector2 normal = Vector2.zero;
            for (int k = 0; k < 8; k++)
            {
                Vector2 h = Heading(k * 45f);
                if (Blocked(pos + h * probe)) normal -= h;
            }
            Vector2 d = Heading(dirDeg);
            if (normal.sqrMagnitude < 1e-4f) return dirDeg + 180f;
            normal.Normalize();
            Vector2 r = d - 2f * Vector2.Dot(d, normal) * normal;
            if (Vector2.Dot(r, normal) < 0.2f) r = (r + normal).normalized;
            return DirDeg(r) + Random.Range(-20f, 20f);
        }

        // ------ Foragers ------
        private void UpdateForager(Agent a)
        {
            if (!a.Alive || Flying(a)) return;
            if (!a.ForceReturnHome && Time >= a.ReturnAt) a.ForceReturnHome = true;
            // Rushing out of a flood: back to a walk once it has got clear.
            if (!a.ForceReturnHome && a.Speed > a.BaseSpeed && Time >= a.ScatterUntil + 2f) a.Speed = a.BaseSpeed;
            if (a.ForceReturnHome && !a.AttemptingLift)
            {
                // Tired: slows to 30% over StarveSeconds, then drops any food and tries again, then dies.
                a.StarveClock += TickSeconds;
                a.Speed = a.BaseSpeed * (1f - 0.7f * Mathf.Clamp01(a.StarveClock / a.StarveSeconds));
                if (a.StarveClock >= a.StarveSeconds)
                {
                    if (a.HasFood) { a.HasFood = false; a.StarveClock = 0; }
                    else if (a.HasEgg) { a.HasEgg = false; a.StarveClock = 0; }     // the egg's lost
                    else { Kill(a); return; }
                }
            }

            if (a.AttemptingLift) LiftingLogic(a);
            else ForagingLogic(a);
            a.Dir = NormaliseAngle(a.Dir);
        }

        private void ForagingLogic(Agent a)
        {
            // (Just thrown out of its nest, it runs anywhere.)
            if (Time >= a.ScatterUntil)
            {
                if (a.HasFood || a.HasEgg || a.FearMode || a.ForceReturnHome) SearchForNest(a);
                else SearchForFood(a);
            }
            if (!a.Active || !a.Alive) return;

            ProbabilityToStop(a);
            if (IsStopped(a)) return;
            CheckForOtherAgents(a);
            ProbabilityToChangeDirection(a);
            AvoidCrowds(a);
            if (!Compensate(a)) Move(a, a.Speed);
            if (!a.Alive) return;
            LayForagerScent(a);
        }

        private void SearchForNest(Agent a)
        {
            foreach (FoodSource f in Foods)
            {
                if (f.Gone || !f.InCollection(a.Pos)) continue;
                if (a.HasEgg) break;      // its jaws are full
                if (!a.HasFood)
                {
                    TakeFood(f);
                    if (!f.Large)
                    {
                        a.HasFood = true;
                        a.FoodType = f.Type;
                        if (f.LeftRatio > 0.2f) a.Scent = 255f;
                        a.Dir += 180;
                    }
                }
                else a.Scent = 255f;
                break;
            }
            bool foundNest = false;
            foreach (Nest nest in Nests)
            {
                if (nest.InCollection(a.Pos))
                {
                    if (a.FearMode && Random.value < 0.7f) CreateSoldiers(1, nest.Pos, a.Dir + 180f);   // back the way it came
                    if (a.HasFood) ReturnFood(a.FoodType);
                    if (a.HasEgg)
                    {
                        // Into the new nursery, still on its way to hatching. (Behind any laid meanwhile: it may hatch a
                        // little late.)
                        eggs.Enqueue(Time + a.EggLeft);
                        a.HasEgg = false;
                        EggsSaved++;
                    }
                    foundNest = true;
                    ReturnForager(a);
                    break;
                }
                if (nest.InAttraction(a.Pos))
                {
                    a.Dir = DirDeg(nest.Pos - a.Pos);
                    break;
                }
            }
            if (!foundNest && Time >= a.IgnoreScentUntil)
            {
                ScentResult r = Scent.Strongest(ScentX(a.Pos), ScentY(a.Pos), AntPheromones.Home, a.Dir);
                if (Random.value < r.Highest / 512f) a.Dir = DirDeg(r.Dx, r.Dy);
                // Off the trail it goes by memory, roughly towards the nest (not a frightened one, unless it has an egg
                // to bring in).
                else if (r.Highest <= 0f && (!a.FearMode || a.HasEgg) && OperatingNest() != null && Random.value < 0.05f) a.Dir = WayHome(a.Pos);
            }
            // With an egg and no nest yet, it keeps near the queen while she looks for one.
            if (!foundNest && a.HasEgg && OperatingNest() == null && Queen != null && Queen.Active && Queen.Alive)
            {
                Vector2 to = Queen.Pos - a.Pos;
                if (to.sqrMagnitude > 6f * 6f && Random.value < 0.08f) a.Dir = DirDeg(to) + Random.Range(-35f, 35f);
            }
        }

        private void SearchForFood(Agent a)
        {
            foreach (Nest nest in Nests)
            {
                if (nest.InCollection(a.Pos)) { a.Scent = a.HomeScent = 255f; break; }
            }
            bool foundFood = false;
            foreach (FoodSource f in Foods)
            {
                if (f.Gone) continue;
                if (f.InCollection(a.Pos))
                {
                    TakeFood(f);
                    if (!f.Large)
                    {
                        foundFood = true;
                        a.HasFood = true;
                        a.FoodType = f.Type;
                        if (f.LeftRatio > 0.2f) a.Scent = 255f;
                        a.Dir += 180;
                    }
                    else if (f.LeftRatio > 0.8f || (f.LeftRatio > 0.1f && Random.value < 0.3f))
                    {
                        // A big find: go back and recruit. Later on only some do, so a half-eaten one isn't forgotten.
                        if (Random.value < 0.5f) a.AlertFood = true;
                        a.Scent = 255f;
                        a.Dir += 180;
                        a.ForceReturnHome = true;
                    }
                    break;
                }
                if (f.InAttraction(a.Pos))
                {
                    a.Dir = DirDeg(f.Pos - a.Pos);
                    break;
                }
            }
            if (!foundFood && Time >= a.IgnoreScentUntil)
            {
                ScentResult r = Scent.Strongest(ScentX(a.Pos), ScentY(a.Pos), AntPheromones.Food, a.Dir);
                if (Random.value < r.Life / 255f) a.Dir = DirDeg(r.Dx, r.Dy);
            }
        }

        private void LayForagerScent(Agent a)
        {
            a.Scent = Mathf.Clamp(a.Scent - a.ScentDecay, 0, 255);
            a.HomeScent = Mathf.Clamp(a.HomeScent - a.ScentDecay, 0, 255);
            int x = ScentX(a.Pos), y = ScentY(a.Pos);
            if (a.FearMode) Scent.Lay(x, y, AntPheromones.Alarm, a.Scent);
            else if (a.ForceReturnHome && (a.HasFood || a.AlertFood)) Scent.Lay(x, y, AntPheromones.Food, a.Scent);
            else if (a.HasFood) Scent.Lay(x, y, AntPheromones.Food, a.Scent);
            // Only on the way out, and never renewed but at the nest: an ant that came back from a big find laying
            // fresh home scent made the food smell like home, and others carried pieces round and round it.
            else if (!a.ForceReturnHome) Scent.Lay(x, y, AntPheromones.Home, a.HomeScent);
        }

        // Something in front (up to 7 units): alive, the ant takes fright and turns back; dead and not yet
        // carried, it goes to pick it up.
        private void CheckForOtherAgents(Agent a)
        {
            Agent hit = RayHit(a.Pos, a.Dir, 7f);
            if (hit == null) return;
            if (hit.Alive)
            {
                a.FearMode = true;
                a.Dir += 180;
            }
            else if (!a.HasEgg && !IsLifted(hit) && !hit.LiftedToDestination)
            {
                a.AttemptingLift = true;
                a.InLiftPosition = false;
                a.Lifted = hit;
                a.LiftRepositions = 0;
                NewLiftVector(a, 360f * Random.value);
            }
        }

        private Agent RayHit(Vector2 from, float dirDeg, float length)
        {
            Vector2 d = Heading(dirDeg);
            Agent best = null;
            float bestT = float.MaxValue;
            foreach (Agent o in Others)
            {
                if (!o.Active || o.LiftedToDestination) continue;
                if (o.Kind == AgentKind.Spider && Time - o.SpawnTime < 0.7f) continue;
                Vector2 to = o.Pos - from;
                float reach = length + o.Radius;
                if (to.sqrMagnitude > reach * reach) continue;
                float t = Vector2.Dot(to, d);
                if (t < -o.Radius) continue;
                float perp2 = to.sqrMagnitude - t * t;
                if (perp2 > o.Radius * o.Radius) continue;
                if (t < bestT) { bestT = t; best = o; }
            }
            return best;
        }

        private void AvoidCrowds(Agent a)
        {
            int n = CountAt(a.Pos);
            if (n > 40 && Random.value < 0.05f + 0.2f * (n - 40) / 100f) a.IgnoreScentUntil = Time + 5f;
        }

        private void LiftingLogic(Agent a)
        {
            Agent t = a.Lifted;
            if (t == null || !t.Active || t.LiftedToDestination || (t.Alive && t.Kind != AgentKind.Berry))
            {
                StopLifting(a);
                return;
            }
            if (t.Lifters.Count > 0 && t.Lifters[0] == a) Trim(t);
            if (!a.InLiftPosition)
            {
                GetIntoLiftPosition(a, t);
                return;
            }
            if (IsLifted(t))
            {
                if (t.Lifters.Count > 0 && t.Lifters[0] == a) UpdateCarry(t, a.Speed * 0.5f);
                if (!a.AttemptingLift || t.LiftedToDestination) return;
                Vector2 anchor = t.Pos;
                if (a.RepositioningDuringLift) RepositionDuringLift(a, anchor);
                else if (!ChanceToReposition(a) && !LiftCollision(a, a.Pos, anchor + a.LiftVec))
                {
                    Vector2 before = a.Pos;
                    a.Pos = anchor + a.LiftVec;
                    a.WalkPhase += (a.Pos - before).magnitude;
                    a.Dir = DirDeg(anchor - a.Pos);
                }
            }
            else
            {
                if (Blocked(a.Pos))
                {
                    // Standing in a puddle: let go, and get out of it.
                    DropLift(t, a);
                    StopLifting(a);
                    if (!Escape(a)) Kill(a);
                }
                // Nobody came to help: give up after a while (the original waited for ever).
                else if (Time - a.LiftWaitStart > 30f)
                {
                    DropLift(t, a);
                    StopLifting(a);
                }
            }
        }

        private void GetIntoLiftPosition(Agent a, Agent t)
        {
            if (IsLifted(t))
            {
                a.AttemptingLift = false;
                return;
            }
            Vector2 spot = t.Pos + a.LiftVec;
            if ((spot - a.Pos).sqrMagnitude >= 0.2f * 0.2f)
            {
                a.Dir = DirDeg(spot - a.Pos);
                if (!Compensate(a)) Move(a, Mathf.Min(a.Speed, (spot - a.Pos).magnitude));
                else
                {
                    if (a.LiftRepositions > 5) { a.LiftRepositions = 0; a.AttemptingLift = false; }
                    NewLiftVector(a, 360f * Random.value);
                    a.LiftRepositions++;
                }
            }
            else
            {
                a.Dir = DirDeg(t.Pos - a.Pos);
                a.InLiftPosition = true;
                a.LiftWaitStart = Time;
                AttemptLift(t, a);
            }
        }

        private void RepositionDuringLift(Agent a, Vector2 anchor)
        {
            Vector2 spot = anchor + a.LiftVec;
            if ((spot - a.Pos).sqrMagnitude >= 0.2f * 0.2f)
            {
                a.Dir = DirDeg(spot - a.Pos);
                if (!Blocked(a.Pos + Heading(a.Dir) * a.Speed)) Move(a, Mathf.Min(a.Speed * 1.5f, (spot - a.Pos).magnitude));
                else NewLiftVector(a, 360f * Random.value);
            }
            else
            {
                a.Dir = DirDeg(anchor - a.Pos);
                a.RepositioningDuringLift = false;
            }
        }

        private bool ChanceToReposition(Agent a)
        {
            float c = Random.value;
            if (c < 0.0025f) NewLiftVector(a, 360f * Random.value);
            else if (c < 0.01f) NewLiftVector(a, a.LiftAngle - 10 + 20 * Random.value);
            else return false;
            a.RepositioningDuringLift = true;
            return true;
        }

        private bool LiftCollision(Agent a, Vector2 from, Vector2 to)
        {
            if (!Blocked(to) && !Blocked((from + to) * 0.5f)) return false;
            NewLiftVector(a, 360f * Random.value);
            a.RepositioningDuringLift = true;
            return true;
        }

        // ------ Soldiers ------

        private void UpdateSoldier(Agent s)
        {
            if (!s.Alive || Flying(s)) return;
            if (!s.ForceReturnHome && Time >= s.ReturnAt) s.ForceReturnHome = true;
            if (s.ForceReturnHome && !s.FoundThreat)
            {
                s.StarveClock += TickSeconds;
                s.Speed = s.BaseSpeed * (1f - 0.7f * Mathf.Clamp01(s.StarveClock / s.StarveSeconds));
                if (s.StarveClock >= s.StarveSeconds) { Kill(s); return; }
            }
            if (s.FoundThreat) ThreatLogic(s);
            else SoldierSearch(s);
            s.Dir = NormaliseAngle(s.Dir);
        }

        private void SoldierSearch(Agent s)
        {
            ProbabilityToStop(s);
            if (IsStopped(s)) return;
            if (s.ForceReturnHome) SoldierSearchForNest(s);
            else SearchForThreat(s);
            if (!s.Active) return;
            if (CheckForThreat(s)) return;
            ProbabilityToChangeDirection(s);
            if (!Compensate(s)) Move(s, s.Speed);
            if (!s.Alive) return;
            s.Scent = Mathf.Clamp(s.Scent - s.ScentDecay, 0, 255);
            Scent.Lay(ScentX(s.Pos), ScentY(s.Pos), s.MakeFoodScent ? AntPheromones.Food : AntPheromones.Home, s.Scent);
        }

        private void SoldierSearchForNest(Agent s)
        {
            bool found = false;
            foreach (Nest nest in Nests)
            {
                if (nest.InCollection(s.Pos)) { ReturnSoldier(s); return; }
                if (nest.InAttraction(s.Pos)) { s.Dir = DirDeg(nest.Pos - s.Pos); found = true; break; }
            }
            if (!found)
            {
                ScentResult r = Scent.Strongest(ScentX(s.Pos), ScentY(s.Pos), AntPheromones.Home, s.Dir);
                if (Random.value < r.Highest / 256f) s.Dir = DirDeg(r.Dx, r.Dy);
            }
        }

        private void SearchForThreat(Agent s)
        {
            if (Time < s.NextScentCheck) return;
            ScentResult r = Scent.Freshest(ScentX(s.Pos), ScentY(s.Pos), AntPheromones.Alarm, s.Dir);
            if (Random.value < r.Life / 64f) s.Dir = DirDeg(r.Dx, r.Dy);
            s.NextScentCheck = Time + 0.5f;
        }

        private bool CheckForThreat(Agent s)
        {
            foreach (Agent o in Others)
            {
                if (!o.Active || !o.Alive) continue;
                if (o.Kind == AgentKind.Spider && Time - o.SpawnTime < 0.7f) continue;
                float reach = o.Radius + 2f, notice = o.Radius + (o.Kind == AgentKind.Spider ? SoldierNoticeUnits : 2f);
                if ((o.Pos - s.Pos).sqrMagnitude > notice * notice) continue;
                s.FoundThreat = true;
                s.Target = o;
                s.BiteVec = Heading(Random.value * 360f) * reach;
                return true;
            }
            return false;
        }

        private void ThreatLogic(Agent s)
        {
            if (s.Attacking)
            {
                if (s.AttackTime > 0)
                {
                    float offset = s.AttackTime > 15 ? (5 - (s.AttackTime - 15)) / 5f * 1.5f : s.AttackTime / 15f * 1.5f;
                    s.Lunge = Heading(s.Dir) * offset;
                    s.AttackTime--;
                }
                else
                {
                    s.Attacking = false;
                    s.Lunge = Vector2.zero;
                }
                return;
            }
            bool inRange = false;
            if (Time >= s.IgnoreTargetUntil) inRange = TrackThreat(s);
            if (!s.FoundThreat || inRange) return;
            Vector2 spot = s.Target != null ? s.Target.Pos + s.BiteVec : s.Pos;
            if (!Compensate(s)) Move(s, Mathf.Min(s.Speed * SoldierCharge, Mathf.Max(0.05f, (spot - s.Pos).magnitude)));
            else if (Time >= s.IgnoreTargetUntil) s.IgnoreTargetUntil = Time + 0.5f;
        }

        private bool TrackThreat(Agent s)
        {
            Agent t = s.Target;
            if (t != null && t.Active && t.Alive && (t.Pos - s.Pos).sqrMagnitude > SoldierLoseUnits * SoldierLoseUnits)
            {
                // It got away: back to following the alarm.
                s.Target = null;
                s.FoundThreat = false;
                return false;
            }
            if (t != null && t.Active && t.Alive)
            {
                // Bites from its own place around the threat, or from anywhere close enough when that is moving about.
                // (Waiting to reach its place exactly, a soldier never got to bite a spider that kept walking.)
                Vector2 spot = t.Pos + s.BiteVec;
                float reach = t.Radius + 1.2f;
                if ((spot - s.Pos).sqrMagnitude < 0.2f * 0.2f || (t.Pos - s.Pos).sqrMagnitude < reach * reach)
                {
                    s.Attacking = true;
                    s.AttackTime = 20;
                    Hurt(t, SoldierBite);
                    s.Dir = DirDeg(t.Pos - s.Pos);
                    return true;
                }
                s.Dir = DirDeg(spot - s.Pos);
                return false;
            }
            s.Target = null;
            s.FoundThreat = false;
            s.ForceReturnHome = true;
            s.MakeFoodScent = true;
            s.Scent = 100;
            return false;
        }

        // ------ The queen ------
        private void SpawnQueen(Vector2 pos)
        {
            var q = new Agent { Kind = AgentKind.Queen, Pos = pos, Dir = Random.value * 360f };
            q.Speed = 0.2f + Random.value * 0.075f;
            q.ChangeProb = 0.3f; q.DirVar = 20; q.StopProb = 0.005f; q.StopMean = 15; q.StopVar = 10;
            q.Health = 10f; q.Radius = 0.1f; q.Weight = 1; q.LiftStrength = 1;
            q.NestAt = Time + 15f + 2f * Random.value;
            q.Shrink = 1f;
            Queen = q;
        }

        private void UpdateQueen(Agent q)
        {
            if (!q.Alive) return;
            if (q.Digging)
            {
                // Waits a second, then disappears into her new nest.
                float t = Time - q.DigStart - 1f;
                if (t > 0) q.Shrink = Mathf.Clamp01(1f - t / 0.4f);
                if (q.Shrink <= 0.02f) q.Active = false;
                return;
            }
            if (Time >= q.NestAt)
            {
                if (TryFoundNest(q)) return;
                q.NestAt = Time + 0.2f * Random.value;
            }
            ProbabilityToStop(q);
            if (!IsStopped(q))
            {
                Agent hit = RayHit(q.Pos, q.Dir, 7f);
                if (hit != null && hit.Alive) q.Dir += 180;
                ProbabilityToChangeDirection(q);
                if (!Compensate(q)) Move(q, q.Speed);
            }
            q.Dir = NormaliseAngle(q.Dir);
            // Always smells of alarm, so the soldiers keep to her.
            Scent.Lay(ScentX(q.Pos), ScentY(q.Pos), AntPheromones.Alarm, 255f);
        }

        private bool TryFoundNest(Agent q)
        {
            const float margin = 25f;
            if (q.Pos.x <= margin || q.Pos.x >= Width - margin || q.Pos.y <= margin || q.Pos.y >= Height - margin) return false;
            float f = HeightFraction(HeightAt(q.Pos));
            if (f <= WaterLevel + 0.1f || f <= 0.5f) return false;
            AddNest(q.Pos);
            q.Digging = true;
            q.DigStart = Time;
            return true;
        }

        // ------ Nests ------
        private void UpdateNests()
        {
            foreach (Nest nest in Nests)
            {
                if (nest.Gone || nest.Entrance) continue;
                float h = HeightAt(nest.Pos);
                if (!nest.Destroyed)
                {
                    bool flooded = WaterHeight >= 0 && HeightFraction(h) < WaterLevel + 0.1f;
                    if (!flooded) flooded = Seep(nest, h);
                    if (flooded) Wreck(nest, true);
                    else if (h - nest.StartHeight < -NestDigMetres && !nest.Tunnelled) Wreck(nest);
                }
                else if (h - nest.BrokenHeight > NestBuryMetres || UnderWater(nest.Pos))
                {
                    nest.Gone = true;
                }
            }
        }

        // The nest is wrecked: the queen escapes with some of the colony to found a new one. Flooded, most of the ants
        // at home rush out of it and every other way in, carrying the eggs.
        public void Wreck(Nest nest, bool flooded = false)
        {
            if (nest.Destroyed) return;
            nest.Destroyed = true;
            nest.BrokenHeight = HeightAt(nest.Pos);
            if (Queen == null || !Queen.Active) SpawnQueen(nest.Pos);
            if (flooded) FloodOut(nest);
            else BurstOut(nest.Pos, Mathf.Clamp((totalForagers - fieldForagers) / 3, 30, 90), 10, 2f);
        }

        // ------ Rain ------
        // Rain falling on the sand at `at` (sim units, over a circle this wide) for this long: what lands on the nest,
        // or near a way into it, soaks in.
        public void RainOn(Vector2 at, float radiusUnits, float seconds)
        {
            Nest home = OperatingNest();
            if (home == null || Time < home.Born + 2f) return;
            float near = 0f;
            foreach (Nest n in Nests)
            {
                if (n.Destroyed) continue;
                float d = Mathf.Max(0f, (n.Pos - at).magnitude - radiusUnits);
                near = Mathf.Max(near, 1f - Mathf.Clamp01(d / SoakUnits));
            }
            if (near <= 0f) return;
            home.Soak += near * seconds / Mathf.Max(0.1f, FloodSeconds);
            lastRain = Time;
        }

        // A step of the nest soaking (water close below it seeps in) or drying out; true once it's full.
        private bool Seep(Nest nest, float h)
        {
            float seep = 0f;
            if (WaterHeight >= 0 && FloodSeepLevels > 0f)
                seep = 1f - Mathf.Clamp01((HeightFraction(h) - WaterLevel - 0.1f) / FloodSeepLevels);
            if (seep > 0f) nest.Soak += seep * TickSeconds / (FloodSeconds * 3f);
            else if (Time - lastRain > 1f) nest.Soak = Mathf.Max(0f, nest.Soak - TickSeconds / Mathf.Max(0.1f, DrySeconds));
            return nest.Soak >= 1f;
        }

        private readonly List<Vector2> waysOut = new List<Vector2>();

        private void FloodOut(Nest nest)
        {
            Floods++;
            int home = Mathf.Max(0, totalForagers - fieldForagers);
            int homeSoldiers = Mathf.Max(0, totalSoldiers - fieldSoldiers);
            int down = eggs.Count;
            int foragers = Mathf.Min(home, Mathf.Clamp(home * 3 / 4, Mathf.Max(30, down), MostFloodedOut));
            int soldiers = Mathf.Min(homeSoldiers, Mathf.Max(4, homeSoldiers / 2));
            // The eggs go with the workers, as many as there are workers to carry them; the rest are lost.
            eggsOut.Clear();
            while (eggs.Count > 0)
            {
                float hatch = eggs.Dequeue();
                if (eggsOut.Count < foragers) eggsOut.Enqueue(Mathf.Max(1f, hatch - Time));
            }
            // Out of the nest and every other way in.
            waysOut.Clear();
            waysOut.Add(nest.Pos);
            foreach (Nest n in Nests)
                if (n.Entrance && !n.Destroyed && (n.Pos - nest.Pos).sqrMagnitude < 80f * 80f) waysOut.Add(n.Pos);
            int ways = waysOut.Count, eggsLeft = eggsOut.Count;
            for (int i = 0; i < ways; i++)
            {
                int left = ways - i;
                int f = foragers / left, s = soldiers / left, e = eggsLeft / left;
                foragers -= f; soldiers -= s; eggsLeft -= e;
                BurstOut(waysOut[i], f, s, FloodOutSeconds, e, true);
            }
        }

        // ------ Food ------
        private void TakeFood(FoodSource f)
        {
            if (Time < f.DelayUntil || f.Gone) return;
            if (f.Large)
            {
                // Pieces already waiting for enough ants to carry them come first; more only spread the ants thinner.
                int waiting = 0;
                foreach (Agent o in Others)
                    if (o.Kind == AgentKind.Berry && !IsLifted(o) && (o.Pos - f.Pos).sqrMagnitude < 20f * 20f) waiting++;
                if (waiting > fieldForagers / 150) return;
                AddBerry(f.Pos + new Vector2(Random.Range(-1f, 1f), Random.Range(-1f, 1f)), f.Type);
                f.DelayUntil = Time + 1.5f;
            }
            f.Left--;
            if (f.Left <= 0) f.Gone = true;
        }

        private void ReturnFood(int type)
        {
            FoodCollected++;
            Store(type, 1f);
            antsPerSecond += 1.2f;
        }

        private void ReturnForager(Agent a)
        {
            fieldForagers--;
            a.Active = false;
        }

        private void ReturnSoldier(Agent s)
        {
            fieldSoldiers--;
            s.Active = false;
        }

        // ------ Spiders ------
        // Hunts to eat. Hungry, it runs down the nearest worker it can reach; it carries its catch in its fangs and
        // stands eating it, and after an ant or two it wanders about, leaving the ants alone until it's hungry again.
        // It never goes looking for soldiers: bitten by one it snaps back now and then, and from a few, or once badly
        // hurt, it drops everything and runs. (The original's only wandered, slower than the ants walk, and struck at
        // what it bumped into.)
        public const float SpiderStrikeSeconds = 0.18f, SpiderAttackSeconds = 0.42f;

        private void UpdateSpider(Agent s)
        {
            if (Time - s.SpawnTime < 0.67f) return;     // dropping in
            if (!s.Alive) return;
            if (s.Attacking)
            {
                Strike(s);
                return;
            }

            bool turningAway = Time < s.IgnoreTargetUntil;
            bool bitten = Time - s.BittenAt < 0.5f;
            if (bitten && Time >= s.NextLook) Defend(s);
            if (s.Attacking) return;
            bool fleeing = Time < s.FleeUntil;

            if (s.Meal != null && !fleeing)
            {
                if (Time < s.MealUntil) return;
                s.Meal = null;
                s.MealsWanted--;
                s.HungryAt = Time + 1.5f;
                if (s.MealsWanted <= 0)
                {
                    s.MealsWanted = Random.Range(1, 3);
                    s.HungryAt = Time + SpiderFedSeconds * Random.Range(0.7f, 1.3f);
                }
            }

            bool hungry = !fleeing && !turningAway && Time >= s.HungryAt;
            if (!hungry) s.Prey = null;
            else if (Time >= s.NextLook)
            {
                s.NextLook = Time + 0.2f;
                Agent before = s.Prey;
                s.Prey = FindPrey(s);
                if (before == null) s.ChaseUntil = Time + SpiderChaseSeconds;
            }
            if (s.Prey != null && (!s.Prey.Active || !s.Prey.Alive)) { s.Prey = null; s.NextLook = 0; }
            if (s.Prey != null && Time >= s.ChaseUntil)
            {
                // Too quick for it: gets its breath back.
                s.Prey = null;
                s.HungryAt = Time + 2.5f;
            }

            float speed = s.Speed;
            if (fleeing)
            {
                speed = SpiderFleeSpeed;
                s.StopTime = 0;
                s.Dir = NormaliseAngle(Mathf.MoveTowardsAngle(s.Dir, s.GoalDir, 14f));
            }
            else if (s.Prey != null)
            {
                Vector2 to = s.Prey.Pos - s.Pos;
                s.StopTime = 0;
                s.GoalDir = DirDeg(to);
                s.Dir = NormaliseAngle(Mathf.MoveTowardsAngle(s.Dir, s.GoalDir, 10f));
                float off = Mathf.Abs(Mathf.DeltaAngle(s.Dir, s.GoalDir));
                if (to.magnitude < s.Radius * 1.25f)
                {
                    // Close enough: turn to face it, and strike.
                    if (off < 25f && Time >= s.NextAttack) { s.Attacking = true; s.AttackStart = Time; }
                    return;
                }
                // Slower while it's still turning.
                speed = Mathf.Lerp(SpiderChaseSpeed, s.Speed, off / 90f);
            }
            else if (s.StopTime > 0)
            {
                // Turning on the spot now and then.
                s.StopTime--;
                s.Dir = NormaliseAngle(s.Dir + s.StopRotDelta);
                s.GoalDir = s.Dir;
                return;
            }
            else
            {
                if (Random.value < s.StopProb)
                {
                    s.StopTime = (int)(s.StopMean - s.StopVar / 2f + s.StopVar * Random.value);
                    s.StopRotDelta = (-45 + Random.value * 90) / Mathf.Max(1, s.StopTime);
                }
                if (!turningAway)
                {
                    if (hungry && Random.value < 0.02f && Foragers.Count > 0)
                        s.GoalDir = DirDeg(Foragers[Random.Range(0, Foragers.Count)].Pos - s.Pos);
                    else if (Random.value < s.ChangeProb) s.GoalDir = s.GoalDir - s.DirVar / 2f + Random.value * s.DirVar;
                }
                s.Dir = NormaliseAngle(Mathf.LerpAngle(s.Dir, s.GoalDir, 0.1f));
            }

            float probe = s.Radius * 0.8f + speed;
            if (Blocked(s.Pos + Heading(s.Dir) * probe) || Blocked(s.Pos + Heading(s.Dir + 40) * probe) || Blocked(s.Pos + Heading(s.Dir - 40) * probe))
            {
                // Turn away and keep turning for a moment (no wandering back towards the water).
                if (!turningAway) s.GoalDir = s.Dir = BounceDir(s.Pos, s.Dir, probe);
                s.IgnoreTargetUntil = Time + 0.6f;
                s.Prey = null;
                if (Blocked(s.Pos) && !Escape(s)) { DropMeal(s); s.Alive = false; s.DeathTime = Time; }
            }
            else Move(s, speed);
        }

        // A strike at its prey: the lunge, the bite, and drawing back.
        private void Strike(Agent s)
        {
            float t = Time - s.AttackStart;
            if (s.StopTime >= 0)
            {
                // Until the strike lands it keeps facing its prey.
                if (s.Prey != null && s.Prey.Active) s.Dir = s.GoalDir = DirDeg(s.Prey.Pos - s.Pos);
                if (t >= SpiderStrikeSeconds) { SpiderBite(s); s.StopTime = -1; }
            }
            if (t < SpiderAttackSeconds) return;
            s.Attacking = false;
            s.StopTime = 0;
            s.Prey = null;
            s.NextAttack = Time + 1.5f;
            s.NextLook = 0;
        }

        // Something's biting it: snap at the nearest soldier, or run from several.
        private void Defend(Agent s)
        {
            s.NextLook = Time + 0.2f;
            GetAgentsInArea(s.Pos, s.Radius + 5f, scratch);
            Vector2 middle = Vector2.zero;
            int soldiers = 0;
            Agent nearest = null;
            float best = float.MaxValue;
            foreach (Agent a in scratch)
            {
                if (a.Kind != AgentKind.Soldier || !a.Alive) continue;
                middle += a.Pos;
                soldiers++;
                float d = (a.Pos - s.Pos).sqrMagnitude;
                if (d < best) { best = d; nearest = a; }
            }
            if (soldiers == 0) return;
            if (soldiers >= SpiderFleesFrom || s.Health < SpiderHealth * 0.5f)
            {
                if (Time < s.FleeUntil) return;
                DropMeal(s);
                s.FleeUntil = Time + 2.5f;
                s.HungryAt = Mathf.Max(s.HungryAt, Time + SpiderShakenSeconds);
                s.GoalDir = DirDeg(s.Pos - middle / soldiers) + Random.Range(-25f, 25f);
                return;
            }
            if (Time < s.NextAttack || best > (s.Radius + 2.5f) * (s.Radius + 2.5f)) return;
            s.Prey = nearest;
            s.Attacking = true;
            s.AttackStart = Time;
            s.StopTime = 0;
        }

        private void DropMeal(Agent s)
        {
            if (s.Meal == null) return;
            s.Meal.Pos = s.Meal.Shown = s.Pos + Heading(s.Dir) * s.Radius;
            s.Meal.DeathTime = Time;
            Dead.Add(s.Meal);
            s.Meal = null;
        }

        // The worker it can get to soonest: near, and not behind it. Not ones across water.
        private Agent FindPrey(Agent s)
        {
            GetAgentsInArea(s.Pos, SpiderSight, scratch);
            Agent best = null;
            float bestCost = float.MaxValue;
            foreach (Agent a in scratch)
            {
                if (!a.Alive || a.Kind != AgentKind.Forager) continue;
                Vector2 to = a.Pos - s.Pos;
                float d = to.magnitude;
                if (d > SpiderSight) continue;
                float cost = d + Mathf.Abs(Mathf.DeltaAngle(s.Dir, DirDeg(to))) * 0.05f;
                if (a == s.Prey) cost *= 0.6f;      // stays on the one it's after
                if (cost >= bestCost || !ClearPath(s.Pos, a.Pos, s.Radius)) continue;
                bestCost = cost;
                best = a;
            }
            return best;
        }

        private bool ClearPath(Vector2 from, Vector2 to, float stopShort)
        {
            Vector2 d = to - from;
            float length = d.magnitude - stopShort;
            if (length <= 0) return true;
            d.Normalize();
            for (float at = stopShort; at < length + stopShort; at += 3f) if (Blocked(from + d * at)) return false;
            return true;
        }

        // Gets the one it struck at, if that hasn't run out of reach: a worker is its meal, a soldier (100 health)
        // takes two.
        private void SpiderBite(Agent s)
        {
            Agent a = s.Prey;
            if (a == null || !a.Active || !a.Alive) return;
            Vector2 bite = s.Pos + Heading(s.Dir) * s.Radius;
            if ((a.Pos - bite).sqrMagnitude > 2.5f * 2.5f) return;
            Hurt(a, a.Kind == AgentKind.Soldier ? 60f : 101f);
            if (a.Alive) return;
            s.Kills++;
            if (a.Kind != AgentKind.Forager) return;
            Dead.Remove(a);
            s.Meal = a;
            s.MealUntil = Time + SpiderEatSeconds;
        }

        // ------ Grasshoppers ------
        // Rests a moment, then hops off for just under a second, over and over.
        private void UpdateGrasshopper(Agent g)
        {
            if (!g.Alive) return;
            if (g.HopRest > 0)
            {
                g.HopRest--;
                if (g.HopRest == 0) g.HopUntil = Time + 22f / 24f;
                return;
            }
            if (Time >= g.HopUntil)
            {
                g.HopRest = (int)(g.StopMean - g.StopVar / 2f + g.StopVar * Random.value);
                return;
            }
            ProbabilityToChangeDirection(g);
            float probe = g.Radius * 0.6f + g.Speed;
            if (Blocked(g.Pos + Heading(g.Dir) * probe))
            {
                g.Dir = BounceDir(g.Pos, g.Dir, probe);
                if (Blocked(g.Pos) && !Escape(g)) { g.Alive = false; g.DeathTime = Time; }
            }
            else Move(g, g.Speed);
            g.Dir = NormaliseAngle(g.Dir);
        }

        // ------ The ants' grid ------
        private void RebuildGrid()
        {
            gridAgents.Clear();
            foreach (Agent a in Foragers) if (a.Active && a.Alive) gridAgents.Add(a);
            foreach (Agent a in Soldiers) if (a.Active && a.Alive) gridAgents.Add(a);
            if (Queen != null && Queen.Active && Queen.Alive && !Queen.Digging) gridAgents.Add(Queen);
            int n = gridAgents.Count;
            if (sorted.Length < n) { sorted = new Agent[n * 2]; agentCell = new int[n * 2]; }
            System.Array.Clear(cellStart, 0, cellStart.Length);
            for (int i = 0; i < n; i++)
            {
                int c = Cell(gridAgents[i].Pos);
                agentCell[i] = c;
                cellStart[c + 1]++;
            }
            for (int c = 0; c < GridW * GridH; c++) cellStart[c + 1] += cellStart[c];
            // Counting sort (cellStart becomes each cell's end while filling; restored after).
            for (int i = 0; i < n; i++) sorted[cellStart[agentCell[i]]++] = gridAgents[i];
            for (int c = GridW * GridH; c > 0; c--) cellStart[c] = cellStart[c - 1];
            cellStart[0] = 0;
        }

        private int Cell(Vector2 p)
        {
            int x = Mathf.Clamp((int)(p.x / Width * GridW), 0, GridW - 1);
            int y = Mathf.Clamp((int)(p.y / Height * GridH), 0, GridH - 1);
            return y * GridW + x;
        }

        private int CountAt(Vector2 p)
        {
            int c = Cell(p);
            return cellStart[c + 1] - cellStart[c];
        }

        private int CountInArea(Vector2 centre, float half)
        {
            int x0 = Mathf.Clamp((int)((centre.x - half) / Width * GridW), 0, GridW - 1);
            int x1 = Mathf.Clamp((int)((centre.x + half) / Width * GridW), 0, GridW - 1);
            int y0 = Mathf.Clamp((int)((centre.y - half) / Height * GridH), 0, GridH - 1);
            int y1 = Mathf.Clamp((int)((centre.y + half) / Height * GridH), 0, GridH - 1);
            int count = 0;
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                    count += cellStart[y * GridW + x + 1] - cellStart[y * GridW + x];
            return count;
        }

        private void GetAgentsInArea(Vector2 centre, float half, List<Agent> into)
        {
            into.Clear();
            int x0 = Mathf.Clamp((int)((centre.x - half) / Width * GridW), 0, GridW - 1);
            int x1 = Mathf.Clamp((int)((centre.x + half) / Width * GridW), 0, GridW - 1);
            int y0 = Mathf.Clamp((int)((centre.y - half) / Height * GridH), 0, GridH - 1);
            int y1 = Mathf.Clamp((int)((centre.y + half) / Height * GridH), 0, GridH - 1);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    int c = y * GridW + x;
                    for (int i = cellStart[c]; i < cellStart[c + 1]; i++)
                        if (sorted[i].Active) into.Add(sorted[i]);
                }
        }
    }
}
