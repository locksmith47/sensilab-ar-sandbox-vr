//
//  AntColonyMode.cs
//
//  Ant Colony mode: the projector sandbox's ant simulation (AntColonySim), living on the VR sand. Hold a palm over
//  the sand to set down a queen; she digs a nest there, and the colony grows as it eats. Foragers stream out, find food, and lay scent trails that others follow home and back.
//  Spiders and grasshoppers frighten them; frightened ants run home laying alarm scent and soldiers come out to
//  fight; the dead are carried home, and so are the blueberries broken off a raspberry, by teams of ants. Dig up
//  or flood the nest and the queen escapes to found a new one on high ground. Low ground below the water level
//  is water, which the ants walk around. Rain (from a hand, with Rain picked on the page) brings the water up a
//  little, and it drains away again after; rain on the nest soaks in, and once it's full the ants rush out of every
//  way in, carrying the eggs, and follow the queen to her new nest.
//
//  Hands: ants near a hand on the sand run from it. Hold an open hand, palm down, over the sand and what's picked on
//  the page, a food, a spider or a grasshopper, drops from it (HandSimTrigger, the same gesture as rain in water mode). Fingers through the water make ripples (AntColonyRipples). The sand shows dirt
//  and grass instead of the contour map (AntColonyGround). The page has the water level, the ground, scent
//  trails, what the hand drops, a button that drops one somewhere, and New Colony.
//
//  Built at startup like volcano mode (a main-menu button and a page copied from the wind simulation's), so the
//  scene doesn't change. Exit Simulation turns it off and clears the colony.
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace ARSandbox.AntColony
{
    public class AntColonyMode : MonoBehaviour
    {
        public static AntColonyMode Instance { get; private set; }

        public SandboxVRCamera VRCamera;
        public DepthSource DepthSource;

        [Range(0f, 0.6f)] public float WaterLevel = 0.2f;
        public bool ShowScent = false;
        // Dirt and grass on the sand (as the original drew it) in place of the contour map.
        public bool NaturalGround = true;
        // Steps a frame at most (at 72 Hz there's about one 50 Hz step a frame).
        public int MaxTicksPerFrame = 3;
        // Rows of the height grid read from the sand each frame while it's being changed (the whole grid about five
        // times a second), and the rest of the time.
        public int HeightRowsPerFrame = 16;
        public int IdleHeightRowsPerFrame = 1;

        [Header("Hands")]
        public bool HandsScareAnts = true;
        public float ScareHeightMetres = 0.025f;
        public float ScareRadiusMetres = 0.03f;
        public bool HandsRippleWater = true;
        // While a hand is held over the sand (HandSimTrigger): a pile of food this often, up to this many about.
        public float HandFoodSeconds = 1.5f;
        public int MaxFoods = 16;
        // Spiders and grasshoppers come one at a time, this far apart (seconds) while the hand stays, up to this many.
        public float HandAnimalSeconds = 5f;
        public int MaxSpiders = 3, MaxGrasshoppers = 4;

        [Header("Rain")]
        // Rain brings the water up, this much of the sand's height range a second while it falls, up to RainRiseMost;
        // RainDrainDelay seconds after it stops it drains away again, this much a second.
        public float RainRiseMost = 0.1f;
        public float RainRisePerSecond = 0.012f;
        public float RainDrainPerSecond = 0.004f;
        public float RainDrainDelay = 3f;
        // The page's Rain on the Nest button: rain over the nest (or the highest ground) for this long.
        public float ButtonRainSeconds = 9f;
        public float ButtonRainRadiusMetres = 0.05f;

        public AntColonySim Sim { get { return sim; } }
        public AntColonyRipples Ripples { get { return ripples; } }
        public string Status { get; private set; }
        // Waiting for a hand (or PlaceQueenForMe) to set down the queen a colony starts with.
        public bool WaitingForQueen { get; private set; }
        // What hands and Drop Food drop: a FoodSource type.
        public int FoodType { get; private set; }
        // Or one of these, when the page has a spider or a grasshopper picked: Spider, Grasshopper, or Berry for food.
        public AgentKind InHand { get; private set; } = AgentKind.Berry;
        // Rain picked on the page: a hand held over the sand rains instead (once the queen is down).
        public bool RainInHand { get; private set; }
        public bool RainFromHand { get { return RainInHand && !WaitingForQueen; } }
        // How far rain has brought the water up now (a fraction of the height range, on top of WaterLevel).
        public float RainRise { get; private set; }
        public bool Raining { get { return Time.time - lastRainTime < 0.3f; } }
        public AntColonyHistory History { get { return history; } }
        // Main-thread cost of the last frame's simulation steps, and of gathering what to draw (ms).
        public float LastTickMs { get; private set; }
        public float LastBuildMs { get; private set; }
        public int TicksLastFrame { get; private set; }

        private AntColonySim sim;
        private readonly AntColonyRenderer drawer = new AntColonyRenderer();
        private readonly AntColonyGround ground = new AntColonyGround();
        private readonly AntColonyRipples ripples = new AntColonyRipples();
        private readonly List<Vector3>[] lastJoints = { new List<Vector3>(), new List<Vector3>() };
        private readonly bool[] hadJoints = new bool[2];
        private Vector2 simSize;
        private bool needsStart;
        private float tickAccumulator;
        private int heightRowsLeft;
        private Matrix4x4 builtTray;
        private float nextStatus;
        private UI_MenuManager menuManager;
        private ModeSelector modeSelector;
        private GameObject optionsMenu;
        private HandSculpt hands;
        private bool handsSearched;
        private Transform keyLight;
        private readonly System.Diagnostics.Stopwatch timer = new System.Diagnostics.Stopwatch();
        private readonly List<Vector3> joints = new List<Vector3>();
        private readonly List<Vector2> nearPoints = new List<Vector2>();
        private readonly float[] nextHandFood = new float[2];
        private readonly AntColonyHistory history = new AntColonyHistory();
        private string lastEvent;
        private float lastEventTime = -100f;
        private int lastNestCount, lastEntrances;
        private bool wasScooped;
        private float lastRainTime = -100f, appliedRise, buttonRainUntil;
        private Vector2 buttonRainAt;
        private ParticleSystem buttonRain;
        private int lastFloods;
        private bool wasSoaking;

        private const string WaterKey = "AntColony.WaterLevel";
        private const string ScentKey = "AntColony.ShowScent";
        private const string GroundKey = "AntColony.NaturalGround";
        private const string FoodKey = "AntColony.FoodType";

        // ------ Building it ------
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AddToScene()
        {
            if (FindFirstObjectByType<AntColonyMode>(FindObjectsInactive.Include) != null) return;
            var selector = FindFirstObjectByType<ModeSelector>(FindObjectsInactive.Include);
            var menus = FindFirstObjectByType<UI_MenuManager>(FindObjectsInactive.Include);
            var vr = FindFirstObjectByType<SandboxVRCamera>(FindObjectsInactive.Include);
            if (selector == null || menus == null || vr == null || vr.Sandbox == null || vr.Sandbox.DepthSource == null)
            {
                if (selector != null || vr != null)
                    Debug.LogWarning("[AntColony] Couldn't find the mode selector, menus or sandbox; no ant colony mode");
                return;
            }
            var go = new GameObject("AntColonyMode");
            go.SetActive(false);
            Transform parent = selector.WindSimulation != null ? selector.WindSimulation.transform.parent : null;
            go.transform.SetParent(parent, false);
            var mode = go.AddComponent<AntColonyMode>();
            mode.Build(selector, menus, vr);
        }

        private void Build(ModeSelector selector, UI_MenuManager menus, SandboxVRCamera vr)
        {
            modeSelector = selector;
            menuManager = menus;
            VRCamera = vr;
            DepthSource = vr.Sandbox.DepthSource;
            Instance = this;
            WaterLevel = Mathf.Clamp(PlayerPrefs.GetFloat(WaterKey, WaterLevel), 0f, 0.6f);
            ShowScent = PlayerPrefs.GetInt(ScentKey, ShowScent ? 1 : 0) == 1;
            NaturalGround = PlayerPrefs.GetInt(GroundKey, NaturalGround ? 1 : 0) == 1;
            FoodType = Mathf.Clamp(PlayerPrefs.GetInt(FoodKey, FoodSource.Blueberries), 0, FoodSource.Types - 1);
            Status = "";
            if (!BuildMainMenuButton()) Debug.LogWarning("[AntColony] Couldn't add the Ant Colony button to the main menu");
            optionsMenu = UI_AntColonyMenu.Build(this, menus);
            AntNestCutaway.Build(this);     // the nest cutaway frame on the tool shelf (AntNestCutaway.cs)
        }

        // A copy of the Wind Simulation button, under it.
        private bool BuildMainMenuButton()
        {
            if (menuManager.UI_MainMenu == null) return false;
            Transform wind = FindDeep(menuManager.UI_MainMenu.transform, "WindSimulationBtn");
            if (wind == null) return false;
            GameObject copy = Instantiate(wind.gameObject, wind.parent, false);
            copy.name = "AntColonyBtn";
            copy.transform.SetSiblingIndex(wind.GetSiblingIndex() + 1);
            foreach (Text text in copy.GetComponentsInChildren<Text>(true)) text.text = "Ant Colony";
            Button button = copy.GetComponentInChildren<Button>(true);
            if (button == null) return false;
            button.onClick = new Button.ButtonClickedEvent();
            button.onClick.AddListener(Open);
            return true;
        }

        public static Transform FindDeep(Transform root, string name)
        {
            if (root.name == name) return root;
            foreach (Transform child in root)
            {
                Transform found = FindDeep(child, name);
                if (found != null) return found;
            }
            return null;
        }

        // The main menu's Ant Colony button.
        public void Open()
        {
            modeSelector.EnableMode(gameObject);
            if (optionsMenu != null) menuManager.OpenCustomMenu("Ant Colony", optionsMenu);
        }

        // ------ Running ------
        // Named in the profiler (and read by the AutoCheck driver).
        private static readonly ProfilerMarker HeightsMarker = new ProfilerMarker("AntColony.Heights");
        private static readonly ProfilerMarker RipplesMarker = new ProfilerMarker("AntColony.Ripples");
        private static readonly ProfilerMarker HandsMarker = new ProfilerMarker("AntColony.Hands");
        private static readonly ProfilerMarker TickMarker = new ProfilerMarker("AntColony.Tick");
        private static readonly ProfilerMarker BuildMarker = new ProfilerMarker("AntColony.Build");
        private static readonly ProfilerMarker GroundMarker = new ProfilerMarker("AntColony.Ground");
        private static readonly ProfilerMarker DrawMarker = new ProfilerMarker("AntColony.Draw");

        private void OnEnable()
        {
            Instance = this;
            SandboxVRCamera.DrawOnTray += DrawOnTray;
            Sandbox.OnNewProcessedData += OnSandChanged;
            needsStart = true;
            builtTray = Matrix4x4.zero;
            heightRowsLeft = 600;
            tickAccumulator = 0;
            lastEvent = null;
        }

        private void OnDisable()
        {
            SandboxVRCamera.DrawOnTray -= DrawOnTray;
            Sandbox.OnNewProcessedData -= OnSandChanged;
            if (sim != null) sim.Reset();
            drawer.Clear();
            SandboxVRCamera.ScentOnSand = null;
            ground.Remove();
            ripples.Clear();
            StopRain();
        }

        private void OnDestroy()
        {
            SandboxVRCamera.DrawOnTray -= DrawOnTray;
            drawer.Release();
            ground.Release();
            ripples.Release();
            if (sim != null) sim.Scent.Release();
            if (Instance == this) Instance = null;
        }

        private void OnSandChanged()
        {
            if (sim != null) heightRowsLeft = sim.HeightGridHeight * 2;
        }

        private bool Ready
        {
            get
            {
                return VRCamera != null && VRCamera.Sandbox != null && VRCamera.Sandbox.SandboxReady
                       && VRCamera.Placement != null && DepthSource != null && DepthSource.StreamStarted();
            }
        }

        private void Update()
        {
            if (!Ready || !drawer.EnsureResources()) return;
            Vector2 size = VRCamera.SandpitSizeMetres();
            if (sim == null || (size - simSize).sqrMagnitude > 1e-6f)
            {
                if (sim != null) sim.Scent.Release();
                sim = new AntColonySim(size);
                simSize = size;
                needsStart = true;
            }
            float metresPerUnit = VRCamera.HeightToMetres(1f);
            using (HeightsMarker.Auto())
            {
                // All of it twice over after the last change: once for rows already passed, once for what settles late.
                int rows = heightRowsLeft > 0 ? HeightRowsPerFrame : IdleHeightRowsPerFrame;
                heightRowsLeft = Mathf.Max(0, heightRowsLeft - rows);
                sim.RefreshHeights(DepthSource, metresPerUnit, rows);
            }
            if (needsStart)
            {
                needsStart = false;
                NewColony();
            }

            using (HandsMarker.Auto()) HandleHands(size);
            UpdateRain(Time.deltaTime);
            using (RipplesMarker.Auto())
            {
                if (ripples.Ensure(size)) ripples.UpdateWet(sim, 12);
                ripples.Update(Time.deltaTime);
            }
            drawer.Ripples = ripples;

            timer.Restart();
            tickAccumulator += Mathf.Min(Time.deltaTime, 0.1f);
            int ticks = 0;
            while (tickAccumulator >= AntColonySim.TickSeconds && ticks < MaxTicksPerFrame)
            {
                using (TickMarker.Auto()) sim.Tick();
                tickAccumulator -= AntColonySim.TickSeconds;
                if (!WaitingForQueen) history.Sample(sim);
                ticks++;
            }
            if (ticks == MaxTicksPerFrame) tickAccumulator = Mathf.Min(tickAccumulator, AntColonySim.TickSeconds);
            TicksLastFrame = ticks;
            LastTickMs = (float)timer.Elapsed.TotalMilliseconds;

            SandboxVRCamera.ScentOnSand = ShowScent ? sim.Scent.Texture : null;
            // Nothing moves between steps, so at 72 or 90 Hz a good part of the frames draw the last one's.
            Matrix4x4 tray = VRCamera.Placement.localToWorldMatrix;
            if (ticks > 0 || tray != builtTray)
            {
                builtTray = tray;
                timer.Restart();
                Vector3 eye = VRCamera.Camera != null ? VRCamera.Camera.transform.position : VRCamera.Placement.position + Vector3.up;
                using (BuildMarker.Auto()) drawer.Build(sim, tray, size, eye, LightDirection());
                LastBuildMs = (float)timer.Elapsed.TotalMilliseconds;
            }
            using (GroundMarker.Auto()) ground.Update(sim, VRCamera, size, NaturalGround);

            if (Time.unscaledTime >= nextStatus)
            {
                nextStatus = Time.unscaledTime + 0.25f;     // text is slow to lay out
                UpdateStatus();
            }
        }

        private void DrawOnTray(SandboxVRCamera camera, CommandBuffer buffer)
        {
            if (!isActiveAndEnabled || sim == null) return;
            using (DrawMarker.Auto()) drawer.Draw(buffer, LightDirection());
        }

        private Vector4 LightDirection()
        {
            if (SandboxVRCamera.LightDirectionOverride.sqrMagnitude > 0.5f) return SandboxVRCamera.LightDirectionOverride.normalized;
            if (keyLight == null)
            {
                GameObject go = GameObject.Find(VRRoomLayout.KeyLightName);
                if (go != null) keyLight = go.transform;
                else if (RenderSettings.sun != null) keyLight = RenderSettings.sun.transform;
            }
            Vector3 toLight = keyLight != null ? -keyLight.forward : (Quaternion.Euler(VRRoomLayout.DefaultKeyLightEuler) * Vector3.back);
            return toLight.normalized;
        }

        // ------ Hands ------
        private Vector2 ToSim(Vector3 local, Vector2 size)
        {
            return new Vector2((local.x + size.x * 0.5f) / AntColonySim.UnitMetres, (local.z + size.y * 0.5f) / AntColonySim.UnitMetres);
        }

        private void HandleHands(Vector2 size)
        {
            if (!handsSearched)
            {
                handsSearched = true;
                hands = FindFirstObjectByType<HandSculpt>();
            }
            if (hands == null) return;
            Transform tray = VRCamera.Placement;
            float radius = ScareRadiusMetres / AntColonySim.UnitMetres;
            for (int h = 0; h < 2; h++)
            {
                bool left = h == 0;
                bool tracked = (HandsScareAnts || HandsRippleWater) && hands.TryGetJoints(left, joints);
                if (tracked && HandsRippleWater) StirWater(h, tray);
                hadJoints[h] = tracked;
                // Ants run from any part of the hand that's down on the sand.
                if (HandsScareAnts && tracked)
                {
                    nearPoints.Clear();
                    foreach (Vector3 j in joints)
                    {
                        Vector3 local = tray.InverseTransformPoint(j);
                        Vector2 p = ToSim(local, size);
                        if (p.x < -radius || p.y < -radius || p.x > sim.Width + radius || p.y > sim.Height + radius) continue;
                        if (local.y - sim.HeightAt(p) < ScareHeightMetres) nearPoints.Add(p);
                    }
                    if (nearPoints.Count > 0)
                    {
                        // One scare per hand, around the middle of the points touching, wide enough for them all.
                        Vector2 mid = Vector2.zero;
                        foreach (Vector2 p in nearPoints) mid += p;
                        mid /= nearPoints.Count;
                        float r = 0;
                        foreach (Vector2 p in nearPoints) r = Mathf.Max(r, (p - mid).magnitude);
                        sim.Scare(mid, r + radius);
                    }
                }
            }
        }

        // Fingers moving through the water make ripples: a push for each joint under the surface, by how fast
        // it's moving, and a bigger one where it goes in.
        private void StirWater(int h, Transform tray)
        {
            List<Vector3> last = lastJoints[h];
            bool haveLast = hadJoints[h] && last.Count == joints.Count;
            float dt = Mathf.Max(Time.deltaTime, 1e-3f);
            float water = sim.WaterHeight;
            for (int k = 0; k < joints.Count; k++)
            {
                Vector3 local = tray.InverseTransformPoint(joints[k]);
                if (water >= 0 && haveLast)
                {
                    Vector3 before = last[k];
                    bool inNow = local.y < water + 0.003f, inBefore = before.y < water + 0.003f;
                    if (inNow || inBefore)
                    {
                        Vector3 move = local - before;
                        float speed = new Vector2(move.x, move.z).magnitude / dt;
                        float strength = Mathf.Min(speed * 1.5f, 0.3f);
                        if (inNow != inBefore) strength += 0.5f;
                        if (strength > 0.005f) ripples.Disturb(local.x, local.z, inNow || !inBefore ? strength : -strength, 0.008f);
                    }
                }
                if (k < last.Count) last[k] = local; else last.Add(local);
            }
            if (last.Count > joints.Count) last.RemoveRange(joints.Count, last.Count - joints.Count);
        }

        // For tests and other code: stir the water at a tray-local point.
        public void StirWaterAt(Vector3 trayLocal, float strength)
        {
            ripples.Disturb(trayLocal.x, trayLocal.z, strength, 0.008f);
        }

        // From a hand held over the sand (HandSimTrigger calls this every frame it is): the queen if the colony is still
        // waiting for her, or else food, a pile at the world
        // point under it, then another beside it every HandFoodSeconds. `from`: how far above the sand it falls from.
        public void DropFoodWorld(Vector3 onSand, float from, int hand)
        {
            if (sim == null || !Ready || !sim.HeightsReady || Time.time < nextHandFood[hand]) return;
            Vector2 under = ToSim(VRCamera.Placement.InverseTransformPoint(onSand), simSize);
            nextHandFood[hand] = Time.time + HandFoodSeconds;
            if (WaitingForQueen)
            {
                // The hand sets down the queen first, and then has time to move away before it drops food.
                if (!sim.CanNestAt(under)) { Event("Too wet for a nest: try higher ground"); return; }
                PlaceQueen(under);
                nextHandFood[0] = nextHandFood[1] = Time.time + 4f;
                return;
            }
            if (InHand != AgentKind.Berry)
            {
                for (int i = 0; i < 24; i++)
                {
                    Vector2 p = under + Random.insideUnitCircle * i * 0.7f;
                    if (p.x < 6 || p.y < 6 || p.x > sim.Width - 6 || p.y > sim.Height - 6 || sim.Blocked(p)) continue;
                    if (AddAnimal(InHand, p, Mathf.Clamp(from, 0.05f, 0.4f))) nextHandFood[0] = nextHandFood[1] = Time.time + HandAnimalSeconds;
                    return;
                }
                Event((InHand == AgentKind.Spider ? "Spiders need" : "Grasshoppers need") + " dry sand");
                return;
            }
            if (sim.Foods.Count >= MaxFoods) { Event("That's plenty of food for now"); return; }
            for (int i = 0; i < 24; i++)
            {
                // Right under the hand if there's room, then further and further out.
                Vector2 p = under + Random.insideUnitCircle * i * 0.7f;
                if (p.x < 4 || p.y < 4 || p.x > sim.Width - 4 || p.y > sim.Height - 4 || sim.Blocked(p)) continue;
                bool taken = false;
                foreach (FoodSource other in sim.Foods) if ((other.Pos - p).sqrMagnitude < 8f * 8f) { taken = true; break; }
                if (taken) continue;
                FoodSource f = sim.AddFood(p, FoodType);
                f.DropFrom = Mathf.Max(0.02f, from);
                Event(FoodSource.Names[FoodType] + " dropped: the ants will find it");
                return;
            }
            if (sim.Blocked(under)) Event("Food needs dry sand");
        }

        // ------ The page's controls ------
        // Clears the sand and waits for a queen.
        public void NewColony()
        {
            if (sim == null || !sim.HeightsReady) { needsStart = true; return; }
            sim.Freeze();
            StopRain();
            sim.SetWaterLevel(WaterLevel);
            sim.Reset();
            history.Clear();
            WaitingForQueen = true;
            lastNestCount = lastEntrances = 0;
            lastFloods = 0;
            wasScooped = wasSoaking = false;
            lastEvent = null;
            nextHandFood[0] = nextHandFood[1] = Time.time + 1f;
            // The nest frame back on the shelf too (as the garden's reset does for the sun).
            var cut = GetComponent<AntNestCutaway>();
            if (cut != null && cut.Tool != null && !cut.Tool.IsHeld) cut.Tool.ResetPlace();
        }

        // New Colony's button: starts over, or while that's waiting for a queen puts her on the highest ground.
        public void NewColonyButton()
        {
            if (WaitingForQueen) PlaceQueenForMe(); else NewColony();
        }

        public void PlaceQueenForMe()
        {
            if (sim == null || !sim.HeightsReady) return;
            if (!WaitingForQueen) NewColony();
            PlaceQueen(sim.HighGround());
        }

        private void PlaceQueen(Vector2 at)
        {
            WaitingForQueen = false;
            sim.PlaceQueen(at);
            FirstFood(sim, FoodType);
            lastNestCount = sim.Nests.Count;
            Event("The queen is digging her nest");
        }

        // Two piles of food for a new colony, near enough that its first few ants find them.
        public static void FirstFood(AntColonySim sim, int type)
        {
            for (int i = 0; i < 2; i++)
            {
                Vector2 pos;
                if (sim.TrySpotByNest(18f, 30f, out pos) || sim.TryRandomSpot(20f, 18f, out pos, 60f) || sim.TryRandomSpot(20f, 20f, out pos)) sim.AddFood(pos, i == 0 ? FoodSource.Seeds : type);
            }
        }

        public void SetFoodType(int type)
        {
            InHand = AgentKind.Berry;
            RainInHand = false;
            FoodType = Mathf.Clamp(type, 0, FoodSource.Types - 1);
            PlayerPrefs.SetInt(FoodKey, FoodType);
            PlayerPrefs.Save();
        }

        // Spider or Grasshopper. (Not saved: the next visit starts with food again.)
        public void SetAnimalInHand(AgentKind kind) { InHand = kind; RainInHand = false; }

        // Rain in place of food (not saved either). What was picked before stays picked underneath.
        public void SetRainInHand() { RainInHand = true; }

        // The page's button: one of what's picked, somewhere on the sand.
        public void DropPicked()
        {
            if (RainInHand) RainOnNest();
            else if (InHand == AgentKind.Spider) AddSpider();
            else if (InHand == AgentKind.Grasshopper) AddGrasshopper();
            else DropFood();
        }

        public void DropFood()
        {
            Vector2 pos;
            if (sim == null || !sim.TryRandomSpot(15f, 20f, out pos)) return;
            if (sim.Foods.Count >= MaxFoods) { Event("That's plenty of food for now"); return; }
            FoodSource f = sim.AddFood(pos, FoodType);
            f.DropFrom = 0.06f;
        }

        public void AddSpider()
        {
            Vector2 pos;
            if (sim != null && sim.TryRandomSpot(20f, 30f, out pos)) AddAnimal(AgentKind.Spider, pos, 0.1f);
        }

        public void AddGrasshopper()
        {
            Vector2 pos;
            if (sim != null && sim.TryRandomSpot(20f, 25f, out pos)) AddAnimal(AgentKind.Grasshopper, pos, 0.1f);
        }

        // Drops one at `pos` (sim units) from this high (metres), unless there are plenty already.
        private bool AddAnimal(AgentKind kind, Vector2 pos, float from)
        {
            bool spider = kind == AgentKind.Spider;
            int count = 0;
            foreach (Agent o in sim.Others) if (o.Kind == kind && o.Alive) count++;
            if (count >= (spider ? MaxSpiders : MaxGrasshoppers))
            {
                Event(spider ? "That's plenty of spiders!" : "That's plenty of grasshoppers!");
                return false;
            }
            (spider ? sim.AddSpider(pos) : sim.AddGrasshopper(pos)).DropFrom = from;
            Event(spider ? "A hungry spider! Soldiers can drive it off" : "A grasshopper! The ants will defend the nest");
            return true;
        }

        public void SetWaterLevel(float level)
        {
            WaterLevel = Mathf.Clamp(level, 0f, 0.6f);
            if (sim != null && sim.HeightsReady)
            {
                sim.Freeze();
                sim.SetWaterLevel(WaterLevel + appliedRise);
            }
            PlayerPrefs.SetFloat(WaterKey, WaterLevel);
            PlayerPrefs.Save();
        }

        public void SetNaturalGround(bool on)
        {
            NaturalGround = on;
            PlayerPrefs.SetInt(GroundKey, on ? 1 : 0);
            PlayerPrefs.Save();
        }

        public void SetShowScent(bool on)
        {
            ShowScent = on;
            PlayerPrefs.SetInt(ScentKey, on ? 1 : 0);
            PlayerPrefs.Save();
        }

        // ------ Rain ------
        // From a hand held over the sand with Rain picked (HandSimTrigger calls this every frame it rains): rain over
        // a circle this wide round the world point on the sand under it.
        public void RainWorld(Vector3 onSand, float radiusMetres, float dt)
        {
            if (sim == null || !Ready || !sim.HeightsReady || WaitingForQueen) return;
            Rain(ToSim(VRCamera.Placement.InverseTransformPoint(onSand), simSize), radiusMetres / AntColonySim.UnitMetres, dt);
        }

        // The page's button: a shower over the nest (or the highest ground, with no nest yet).
        public void RainOnNest()
        {
            if (sim == null || !sim.HeightsReady || WaitingForQueen) { Event("Set down the queen first"); return; }
            Nest home = sim.OperatingNest();
            buttonRainAt = home != null ? home.Pos : sim.HighGround();
            buttonRainUntil = Time.time + ButtonRainSeconds;
            Event("Rain is coming down on the nest");
        }

        private void Rain(Vector2 at, float radiusUnits, float dt)
        {
            lastRainTime = Time.time;
            RainRise = Mathf.Min(RainRiseMost, RainRise + RainRisePerSecond * dt);
            sim.RainOn(at, radiusUnits, dt);
            // Drops landing on the water ring it.
            for (int i = 0; i < 3; i++)
            {
                Vector2 p = at + Random.insideUnitCircle * radiusUnits;
                if (!sim.UnderWater(p)) continue;
                ripples.Disturb(p.x * AntColonySim.UnitMetres - simSize.x * 0.5f, p.y * AntColonySim.UnitMetres - simSize.y * 0.5f, 0.12f, 0.005f);
            }
        }

        private void UpdateRain(float dt)
        {
            bool showering = Time.time < buttonRainUntil && !WaitingForQueen;
            if (showering) Rain(buttonRainAt, ButtonRainRadiusMetres / AntColonySim.UnitMetres, dt);
            ShowButtonRain(showering);
            if (Time.time - lastRainTime > RainDrainDelay) RainRise = Mathf.Max(0f, RainRise - RainDrainPerSecond * dt);
            // In steps of a hundredth of the range: the ground, ripples and ways home are worked out again each time
            // the water moves, so not every frame.
            float rise = Mathf.Round(RainRise * 100f) / 100f;
            if (rise != appliedRise && sim.HeightsReady)
            {
                appliedRise = rise;
                sim.SetWaterLevel(Mathf.Clamp01(WaterLevel + rise));
            }
        }

        private void StopRain()
        {
            RainRise = appliedRise = 0f;
            lastRainTime = -100f;
            buttonRainUntil = 0f;
            ShowButtonRain(false);
        }

        // The button's shower: streaks falling from above the sand on to the spot.
        private void ShowButtonRain(bool on)
        {
            if (!on)
            {
                if (buttonRain != null && buttonRain.isEmitting) buttonRain.Stop(false, ParticleSystemStopBehavior.StopEmitting);
                return;
            }
            if (buttonRain == null)
            {
                buttonRain = MakeRain();
                if (buttonRain == null) return;
            }
            Transform tray = VRCamera.Placement;
            const float fall = 0.3f;
            var local = new Vector3(buttonRainAt.x * AntColonySim.UnitMetres - simSize.x * 0.5f, sim.HeightAt(buttonRainAt) + fall,
                                    buttonRainAt.y * AntColonySim.UnitMetres - simSize.y * 0.5f);
            buttonRain.transform.SetPositionAndRotation(tray.TransformPoint(local), Quaternion.LookRotation(-tray.up));
            var main = buttonRain.main;
            main.startLifetime = fall / 2f;
            var shape = buttonRain.shape;
            shape.radius = ButtonRainRadiusMetres;
            if (!buttonRain.isEmitting) buttonRain.Play();
        }

        private ParticleSystem MakeRain()
        {
            Shader shader = Resources.Load<Shader>("HandEffects/HandEffect");
            if (shader == null) shader = Shader.Find("Hidden/Sandbox/HandEffect");
            if (shader == null) return null;
            var material = new Material(shader) { name = "Ant Colony Rain" };
            material.SetFloat("_Shape", 0);
            material.SetFloat("_Core", 1.6f);
            var go = new GameObject("Ant Colony Rain");
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.7f, 2.2f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.004f, 0.007f);
            main.startColor = new Color(0.65f, 0.8f, 1f, 0.7f);
            main.maxParticles = 600;
            var emission = ps.emission;
            emission.rateOverTime = 700f;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 3f;
            shape.radius = ButtonRainRadiusMetres;
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.renderMode = ParticleSystemRenderMode.Stretch;
            renderer.velocityScale = 0.025f;
            renderer.lengthScale = 1f;
            return ps;
        }

        // ------ Status ------
        private void Event(string text)
        {
            lastEvent = text;
            lastEventTime = Time.time;
        }

        private void UpdateStatus()
        {
            if (sim == null) { Status = ""; return; }
            if (WaitingForQueen)
            {
                Status = lastEvent != null && Time.time - lastEventTime < 3f ? lastEvent : "Hold a flat palm over the sand to set down the queen";
                return;
            }
            int alive = 0, entrances = 0;
            bool scooped = false;
            foreach (Nest n in sim.Nests)
            {
                if (n.Destroyed) continue;
                if (!n.Entrance) { alive++; scooped |= n.Razed; }
                else if (n.HillSize > 0f) entrances++;
            }
            Nest home = sim.OperatingNest();
            if (entrances > lastEntrances) Event("The colony has dug another way in");
            lastEntrances = entrances;
            if (scooped && !wasScooped) Event("You've dug into the nest! The ants are pouring out");
            wasScooped = scooped;
            if (alive < lastNestCount) Event("The nest is wrecked! The queen is looking for a new one");
            else if (alive > lastNestCount) Event("The queen has dug a new nest");
            lastNestCount = alive;
            int eggsCarried = 0;
            foreach (Agent a in sim.Foragers) if (a.HasEgg && a.Alive) eggsCarried++;
            if (sim.Floods > lastFloods)
                Event(eggsCarried > 0 ? "The nest has flooded! The ants are rushing out with the eggs"
                                      : "The nest has flooded! The ants are rushing out");
            lastFloods = sim.Floods;
            bool soaking = Raining && sim.NestSoak > 0.2f;
            if (soaking && !wasSoaking) Event("The rain is soaking into the nest...");
            wasSoaking = soaking;

            string colony;
            if (home == null && sim.Queen == null && sim.FieldForagers == 0)
                colony = "No colony left: press New Colony";
            else
                colony = string.Format("{0} ants; {1} food stored", sim.OutCount + sim.InNestCount, sim.Stored.Count);
            if (eggsCarried > 0) colony += string.Format("; {0} eggs being carried", eggsCarried);
            Status = (lastEvent != null && Time.time - lastEventTime < 6f && lastEvent.Length > 0) ? lastEvent : colony;
        }
    }
}
