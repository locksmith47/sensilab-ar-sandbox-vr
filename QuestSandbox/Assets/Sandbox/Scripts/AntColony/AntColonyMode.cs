//
//  AntColonyMode.cs
//
//  Ant Colony mode: the projector sandbox's ant simulation (AntColonySim), living on the VR sand. A nest starts
//  on the highest ground; foragers stream out, find food, and lay scent trails that others follow home and back.
//  Spiders and grasshoppers frighten them; frightened ants run home laying alarm scent and soldiers come out to
//  fight; the dead are carried home, and so are the blueberries broken off a raspberry, by teams of ants. Dig up
//  or flood the nest and the queen escapes to found a new one on high ground. Low ground below the water level
//  is water, which the ants walk around.
//
//  Hands: ants near a hand on the sand run from it. Hold a hand still a few centimetres over the sand and food
//  grows under it, then drops. Fingers through the water make ripples (AntColonyRipples). The sand shows dirt
//  and grass instead of the contour map (AntColonyGround). The page has the water level, the ground, scent
//  trails, Drop Food, Add Spider, Add Grasshopper and New Colony.
//
//  Built at startup like volcano mode (a main-menu button and a page copied from the wind simulation's), so the
//  scene doesn't change. Exit Simulation turns it off and clears the colony.
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using System.Collections.Generic;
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
        // Rows of the height grid read from the sand each frame (the whole grid about five times a second).
        public int HeightRowsPerFrame = 16;

        [Header("Hands")]
        public bool HandsScareAnts = true;
        public float ScareHeightMetres = 0.025f;
        public float ScareRadiusMetres = 0.03f;
        public bool HoverForFood = true;
        public bool HandsRippleWater = true;
        public Vector2 HoverHeightMetres = new Vector2(0.02f, 0.14f);
        public float HoverSeconds = 1.5f;

        public AntColonySim Sim { get { return sim; } }
        public AntColonyRipples Ripples { get { return ripples; } }
        public string Status { get; private set; }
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
        private UI_MenuManager menuManager;
        private ModeSelector modeSelector;
        private GameObject optionsMenu;
        private HandSculpt hands;
        private bool handsSearched;
        private Transform keyLight;
        private readonly System.Diagnostics.Stopwatch timer = new System.Diagnostics.Stopwatch();
        private readonly List<Vector3> joints = new List<Vector3>();
        private readonly List<Vector2> nearPoints = new List<Vector2>();
        private readonly Hover[] hovers = { new Hover(), new Hover() };
        private int nextFoodType;
        private string lastEvent;
        private float lastEventTime = -100f;
        private int lastNestCount;

        private class Hover
        {
            public Vector3 Anchor;      // tray-local
            public float Start;
            public bool Armed = true;   // false after a drop, until the hand moves away
            public float Grow;
            public Vector3 Local;
            public bool Active;
        }

        private const string WaterKey = "AntColony.WaterLevel";
        private const string ScentKey = "AntColony.ShowScent";
        private const string GroundKey = "AntColony.NaturalGround";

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
            Status = "";
            if (!BuildMainMenuButton()) Debug.LogWarning("[AntColony] Couldn't add the Ant Colony button to the main menu");
            optionsMenu = UI_AntColonyMenu.Build(this, menus);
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
        private void OnEnable()
        {
            Instance = this;
            SandboxVRCamera.DrawOnTray += DrawOnTray;
            needsStart = true;
            tickAccumulator = 0;
            lastEvent = null;
        }

        private void OnDisable()
        {
            SandboxVRCamera.DrawOnTray -= DrawOnTray;
            if (sim != null) sim.Reset();
            drawer.Clear();
            ground.Remove();
            ripples.Clear();
            foreach (Hover h in hovers) { h.Active = false; h.Grow = 0; }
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
            sim.RefreshHeights(DepthSource, metresPerUnit, HeightRowsPerFrame);
            if (needsStart)
            {
                needsStart = false;
                NewColony();
            }

            if (ripples.Ensure(size)) ripples.UpdateWet(sim, 12);
            HandleHands(size);
            ripples.Update(Time.deltaTime);
            drawer.Ripples = ripples;

            timer.Restart();
            tickAccumulator += Mathf.Min(Time.deltaTime, 0.1f);
            int ticks = 0;
            while (tickAccumulator >= AntColonySim.TickSeconds && ticks < MaxTicksPerFrame)
            {
                sim.Tick();
                tickAccumulator -= AntColonySim.TickSeconds;
                ticks++;
            }
            if (ticks == MaxTicksPerFrame) tickAccumulator = Mathf.Min(tickAccumulator, AntColonySim.TickSeconds);
            TicksLastFrame = ticks;
            LastTickMs = (float)timer.Elapsed.TotalMilliseconds;

            timer.Restart();
            drawer.ShowScent = ShowScent;
            Hover shown = hovers[0].Active && hovers[0].Grow >= hovers[1].Grow ? hovers[0] : hovers[1];
            drawer.Build(sim, VRCamera.Placement.localToWorldMatrix, size, shown.Active ? nextFoodType : -1, shown.Local, shown.Grow);
            LastBuildMs = (float)timer.Elapsed.TotalMilliseconds;
            ground.Update(sim, VRCamera, size, NaturalGround);

            UpdateStatus();
        }

        private void DrawOnTray(SandboxVRCamera camera, CommandBuffer buffer)
        {
            if (!isActiveAndEnabled || sim == null) return;
            drawer.Draw(buffer, LightDirection());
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
                UpdateHover(hovers[h], left, tray, size);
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

        // A palm held still over the sand grows food under it, then drops it.
        private void UpdateHover(Hover hover, bool left, Transform tray, Vector2 size)
        {
            Vector3 palm, normal;
            hover.Active = false;
            if (!HoverForFood || !hands.TryGetPalm(left, out palm, out normal)) { hover.Grow = 0; return; }
            Vector3 local = tray.InverseTransformPoint(palm);
            Vector2 p = ToSim(local, size);
            float above = local.y - sim.HeightAt(p);
            bool over = p.x > 4 && p.y > 4 && p.x < sim.Width - 4 && p.y < sim.Height - 4 && !sim.Blocked(p)
                        && above > HoverHeightMetres.x && above < HoverHeightMetres.y;
            if (!over)
            {
                hover.Grow = 0;
                hover.Armed = true;
                hover.Start = Time.time;
                hover.Anchor = local;
                return;
            }
            if ((local - hover.Anchor).magnitude > 0.015f)
            {
                if ((local - hover.Anchor).magnitude > 0.05f) hover.Armed = true;
                hover.Anchor = local;
                hover.Start = Time.time;
                hover.Grow = 0;
                return;
            }
            if (!hover.Armed) return;
            float t = (Time.time - hover.Start) / HoverSeconds;
            // Nothing shows for the first third, so a hand just passing over doesn't flicker food.
            hover.Grow = Mathf.Clamp01((t - 0.33f) / 0.67f);
            hover.Active = hover.Grow > 0;
            hover.Local = new Vector3(local.x, sim.HeightAt(p) + above * 0.5f, local.z);
            if (t < 1f) return;
            FoodSource f = sim.AddFood(p, nextFoodType);
            f.DropFrom = above * 0.5f;
            nextFoodType = RandomFoodType();
            hover.Armed = false;
            hover.Grow = 0;
            hover.Active = false;
            Event("Food dropped: the ants will find it");
        }

        private static int RandomFoodType()
        {
            return Random.value < 0.3f ? FoodSource.Raspberry : Random.Range(1, FoodSource.Types);
        }

        // ------ The page's controls ------
        public void NewColony()
        {
            if (sim == null || !sim.HeightsReady) { needsStart = true; return; }
            sim.Freeze();
            sim.SetWaterLevel(WaterLevel);
            sim.StartColony();
            Nest nest = sim.OperatingNest();
            // Two piles of food to start with, a fair way from the nest.
            for (int i = 0; i < 2; i++)
            {
                Vector2 pos;
                float near = Mathf.Min(sim.Width, sim.Height);
                if (sim.TryRandomSpot(20f, near * 0.15f, out pos, near * 0.35f) || sim.TryRandomSpot(20f, 20f, out pos)) sim.AddFood(pos, i == 0 ? FoodSource.Seeds : RandomFoodType());
            }
            nextFoodType = RandomFoodType();
            lastNestCount = sim.Nests.Count;
            Event(nest != null ? "A new colony on the highest ground" : "");
        }

        public void DropFood()
        {
            Vector2 pos;
            if (sim == null || !sim.TryRandomSpot(15f, 20f, out pos)) return;
            FoodSource f = sim.AddFood(pos, nextFoodType);
            f.DropFrom = 0.06f;
            nextFoodType = RandomFoodType();
        }

        public void AddSpider()
        {
            Vector2 pos;
            if (sim == null) return;
            int spiders = 0;
            foreach (Agent o in sim.Others) if (o.Kind == AgentKind.Spider && o.Alive) spiders++;
            if (spiders >= 3) { Event("Three spiders is plenty!"); return; }
            if (sim.TryRandomSpot(20f, 30f, out pos)) { sim.AddSpider(pos); Event("A spider! Watch the soldiers"); }
        }

        public void AddGrasshopper()
        {
            Vector2 pos;
            if (sim == null) return;
            int count = 0;
            foreach (Agent o in sim.Others) if (o.Kind == AgentKind.Grasshopper && o.Alive) count++;
            if (count >= 4) return;
            if (sim.TryRandomSpot(20f, 25f, out pos)) sim.AddGrasshopper(pos);
        }

        public void SetWaterLevel(float level)
        {
            WaterLevel = Mathf.Clamp(level, 0f, 0.6f);
            if (sim != null && sim.HeightsReady)
            {
                sim.Freeze();
                sim.SetWaterLevel(WaterLevel);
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

        // ------ Status ------
        private void Event(string text)
        {
            lastEvent = text;
            lastEventTime = Time.time;
        }

        private void UpdateStatus()
        {
            if (sim == null) { Status = ""; return; }
            int destroyed = 0;
            foreach (Nest n in sim.Nests) if (n.Destroyed) destroyed++;
            Nest home = sim.OperatingNest();
            int alive = sim.Nests.Count - destroyed;
            if (alive < lastNestCount) Event("The nest is wrecked! The queen is looking for a new home");
            else if (alive > lastNestCount) Event("The queen has dug a new nest");
            lastNestCount = alive;

            string colony;
            if (home == null && sim.Queen == null && sim.FieldForagers == 0)
                colony = "No colony left: press New Colony";
            else
                colony = string.Format("{0} ants out, {1} soldiers; {2} food brought home", sim.FieldForagers, sim.FieldSoldiers, sim.FoodCollected);
            Status = (lastEvent != null && Time.time - lastEventTime < 6f && lastEvent.Length > 0) ? lastEvent + "\n" + colony : colony;
        }
    }
}
