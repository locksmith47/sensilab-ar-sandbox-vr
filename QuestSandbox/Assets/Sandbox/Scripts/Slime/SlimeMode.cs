//
//  SlimeMode.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using UnityEngine;
using UnityEngine.UI;

namespace ARSandbox.Slime
{
    // Slime mode: a slime mould (Physarum-style agents, SlimeSim) grows over the sand. Thousands of agents start
    // in the middle of the pit, follow each other's trails and grow into a network of veins. Up to four species,
    // each its own colour, that like their own trail and avoid (or chase) the others'. They feel the sand, each in
    // its own way: peaks or valleys, steep or flat ground, and ridges and troughs running one way or the other. To
    // begin with one runs down into valleys, one keeps to slopes, one climbs peaks and one follows ridges; the page
    // shows every species' likes and has sliders for the picked one's taste in sand.
    // The sand goes dark while it runs, with white contour lines if contours are showing (SlimeGround.shader), and
    // species can glow. Holding an open hand, palm down, over the sand adds more of the species picked on the page
    // (HandSimTrigger); Restart can begin with the burst in the middle or with nothing, so all the slime is what
    // hands add. The room dims while it runs (RoomDimmer), so the glow stands out.
    //
    // Built at startup like volcano mode (a main-menu button and page copied from the wind simulation's), so the
    // scene doesn't change. Exit Simulation turns it off; the slime is kept until Restart.
    public class SlimeMode : MonoBehaviour
    {
        public static SlimeMode Instance { get; private set; }

        public SandboxVRCamera VRCamera;

        [Header("Simulation")]
        // Trail cells across the pit (the depth follows the pit's shape).
        public int Resolution = 384;
        public int Agents = 150000;
        // Room for the ones added by hand; past this they replace the ones that have been around longest.
        public int MaxAgents = 220000;
        // How fast it runs: 1 = 72 steps a second, as first built.
        public const float MinSpeed = 0.05f, MaxSpeed = 2f;
        public float Speed = 0.5f;
        public float AddedPerSecond = 9000f;
        // Begin with no slime (the last kind of restart picked).
        public bool StartEmpty;
        // How bright the room is while the mode runs, 1 = as usual. Never black, so people can see where they are.
        public const float MinRoomLight = 0.1f;
        public float RoomLight = 0.3f;
        public Color GroundColour = new Color(0.17f, 0.18f, 0.22f);
        [Range(1, 4)] public int SpeciesCount = 1;

        public SlimeSim Sim { get { return sim; } }

        private SlimeSim sim;
        private bool simFailed;
        private SlimeSim.Species[] species;
        private Shader groundShader;
        private bool groundApplied;
        private float toAdd;
        private bool[] glow = { true, true, true, true };
        private int selected;
        private UI_MenuManager menuManager;
        private ModeSelector modeSelector;
        private GameObject optionsMenu;

        private const string SpeciesKey = "Slime.Species";
        private const string BehaviourKey = "Slime.Behaviour";
        private const string SpeedKey = "Slime.Speed";
        private const string SelectedKey = "Slime.Selected";
        private const string GlowKey = "Slime.Glow";
        private const string EmptyKey = "Slime.StartEmpty";
        private const string RoomKey = "Slime.RoomLight";

        // The species hands add and the page's glow switch is for.
        public int Selected { get { return Mathf.Clamp(selected, 0, SpeciesCount - 1); } }
        public Color SelectedColour { get { return SlimeSim.Colours[Selected]; } }
        public bool SelectedGlows { get { return glow[Selected]; } }
        public SlimeSim.Species SpeciesAt(int i) { return species[i]; }
        // How far ahead a species senses, in millimetres of sand.
        public float SenseMillimetres(int i)
        {
            return VRCamera != null ? species[i].SensorDistance * VRCamera.SandpitSizeMetres().x / Mathf.Max(32, Resolution) * 1000f : 0;
        }

        // ------ Building it ------
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AddToScene()
        {
            if (FindFirstObjectByType<SlimeMode>(FindObjectsInactive.Include) != null) return;
            var selector = FindFirstObjectByType<ModeSelector>(FindObjectsInactive.Include);
            var menus = FindFirstObjectByType<UI_MenuManager>(FindObjectsInactive.Include);
            var vr = FindFirstObjectByType<SandboxVRCamera>(FindObjectsInactive.Include);
            if (selector == null || menus == null || vr == null || vr.Sandbox == null || vr.Sandbox.DepthSource == null)
            {
                if (selector != null || vr != null)
                    Debug.LogWarning("[SlimeMode] Couldn't find the mode selector, menus or sandbox; no slime mode");
                return;
            }
            var go = new GameObject("SlimeMode");
            go.SetActive(false);
            Transform parent = selector.WindSimulation != null ? selector.WindSimulation.transform.parent : null;
            go.transform.SetParent(parent, false);
            var mode = go.AddComponent<SlimeMode>();
            mode.Build(selector, menus, vr);
        }

        private void Build(ModeSelector selector, UI_MenuManager menus, SandboxVRCamera vr)
        {
            modeSelector = selector;
            menuManager = menus;
            VRCamera = vr;
            Instance = this;
            SpeciesCount = Mathf.Clamp(PlayerPrefs.GetInt(SpeciesKey, SpeciesCount), 1, SlimeSim.MaxSpecies);
            LoadBehaviour();
            Speed = Mathf.Clamp(PlayerPrefs.GetFloat(SpeedKey, Speed), MinSpeed, MaxSpeed);
            selected = PlayerPrefs.GetInt(SelectedKey, 0);
            StartEmpty = PlayerPrefs.GetInt(EmptyKey, 0) == 1;
            RoomLight = Mathf.Clamp(PlayerPrefs.GetFloat(RoomKey, RoomLight), MinRoomLight, 1f);
            int glowing = PlayerPrefs.GetInt(GlowKey, ~0);
            for (int i = 0; i < glow.Length; i++) glow[i] = (glowing & (1 << i)) != 0;
            if (!BuildMainMenuButton()) Debug.LogWarning("[SlimeMode] Couldn't add the Slime button to the main menu");
            optionsMenu = UI_SlimeMenu.Build(this, menus);
        }

        [System.Serializable]
        private class SavedBehaviour { public SlimeSim.Species[] Species; }

        private void LoadBehaviour()
        {
            species = SlimeSim.DefaultSpecies();
            string saved = PlayerPrefs.GetString(BehaviourKey, "");
            if (saved.Length == 0) return;
            SavedBehaviour read = null;
            try { read = JsonUtility.FromJson<SavedBehaviour>(saved); }
            catch (System.ArgumentException) { }
            if (read == null || read.Species == null || read.Species.Length != SlimeSim.MaxSpecies) return;
            foreach (var s in read.Species) if (s.Sand == null || s.Sand.Length != SlimeSim.SandTastes) return;
            species = read.Species;
        }

        private void SetBehaviour(SlimeSim.Species[] to)
        {
            species = to;
            if (sim != null) sim.SpeciesSettings = species;
            SaveBehaviour();
        }

        private void SaveBehaviour()
        {
            PlayerPrefs.SetString(BehaviourKey, JsonUtility.ToJson(new SavedBehaviour { Species = species }));
            PlayerPrefs.Save();
        }

        // A copy of the Wind Simulation button, under it.
        private bool BuildMainMenuButton()
        {
            if (menuManager.UI_MainMenu == null) return false;
            Transform wind = Volcano.VolcanoMode.FindDeep(menuManager.UI_MainMenu.transform, "WindSimulationBtn");
            if (wind == null) return false;
            GameObject copy = Instantiate(wind.gameObject, wind.parent, false);
            copy.name = "SlimeBtn";
            copy.transform.SetSiblingIndex(wind.GetSiblingIndex() + 1);
            foreach (Text text in copy.GetComponentsInChildren<Text>(true)) text.text = "Slime Mould";
            Button button = copy.GetComponentInChildren<Button>(true);
            if (button == null) return false;
            button.onClick = new Button.ButtonClickedEvent();
            button.onClick.AddListener(Open);
            return true;
        }

        // The main menu's Slime button.
        public void Open()
        {
            modeSelector.EnableMode(gameObject);
            if (optionsMenu != null) menuManager.OpenCustomMenu("Slime Mould", optionsMenu);
        }

        // ------ Running ------
        private void OnEnable()
        {
            Instance = this;
            RoomDimmer.Set(RoomLight);
        }

        private void OnDisable()
        {
            RoomDimmer.Set(1f);
            RemoveGround();
            toAdd = 0;
        }

        private void OnDestroy()
        {
            RemoveGround();
            if (sim != null) sim.Release();
            sim = null;
            if (Instance == this) Instance = null;
        }

        // Dark ground in place of the map, on the headset's view and the panel's.
        private void ApplyGround(Matrix4x4 sandboxToLocal)
        {
            Sandbox sandbox = VRCamera.Sandbox;
            if (!groundApplied || !sandbox.UsingCustomShader) sandbox.SetSandboxShader(groundShader);
            groundApplied = true;
            SandboxVRCamera.ModeDrawsGround = true;
            VRContourLabels.OnDarkGround = true;
            float lines = !VRCamera.ContoursShowing ? 0f : VRCamera.ShowSand ? VRCamera.MapOverlayOpacity : 1f;
            Shader.SetGlobalFloat("_SlimeContours", lines);
            Shader.SetGlobalVector("_SlimeGround", GroundColour.linear);
            Shader.SetGlobalMatrix("_SlimeToTray", sandboxToLocal);
            Shader.SetGlobalVector("_SlimeLight", VRCamera.Placement.InverseTransformDirection(VRCamera.LightDirection()));
        }

        private void RemoveGround()
        {
            if (!groundApplied) return;
            groundApplied = false;
            SandboxVRCamera.ModeDrawsGround = false;
            VRContourLabels.OnDarkGround = false;
            if (VRCamera != null && VRCamera.Sandbox != null) VRCamera.Sandbox.SetDefaultShader();
        }

        private bool EnsureSim()
        {
            if (sim != null) return true;
            if (simFailed) return false;
            var cs = Resources.Load<ComputeShader>("Slime/SlimeSim");
            groundShader = Resources.Load<Shader>("Slime/SlimeGround");
            if (!SlimeSim.Supported || cs == null || groundShader == null || !groundShader.isSupported)
            {
                Debug.LogWarning("[SlimeMode] Slime shaders missing or compute unsupported; no slime");
                simFailed = true;
                return false;
            }
            Vector2 size = VRCamera.SandpitSizeMetres();
            int w = Mathf.Max(32, Resolution);
            int h = Mathf.Max(32, Mathf.RoundToInt(w * size.y / size.x));
            sim = new SlimeSim(cs, w, h, Agents, MaxAgents) { SpeciesCount = SpeciesCount, SpeciesSettings = species };
            sim.Restart(StartEmpty);   // with the species it's just been given
            Debug.Log(string.Format("[SlimeMode] {0} agents on a {1} x {2} grid ({3:F1} mm cells)", sim.AgentCount, w, h,
                                    size.x / w * 1000));
            return true;
        }

        private bool Ready
        {
            get
            {
                return VRCamera != null && VRCamera.Sandbox != null && VRCamera.Sandbox.SandboxReady
                       && VRCamera.Placement != null;
            }
        }

        private void Update()
        {
            if (!Ready || !EnsureSim()) return;
            Matrix4x4 sandboxToWorld;
            if (!VRCamera.TryGetSandboxToWorld(out sandboxToWorld)) return;
            Matrix4x4 sandboxToLocal = VRCamera.Placement.worldToLocalMatrix * sandboxToWorld;
            sim.SpeciesCount = SpeciesCount;
            sim.Speed = Speed;
            glow.CopyTo(sim.Glow, 0);
            sim.Advance(VRCamera.Sandbox, sandboxToLocal, VRCamera.SandpitSizeMetres(), Time.deltaTime);
            sim.Publish();
            ApplyGround(sandboxToLocal);
        }

        // More of the picked species, falling on the sand at a world point for this long (a hand held over it).
        public void AddSlimeWorld(Vector3 onSand, float radiusMetres, float seconds)
        {
            if (sim == null || !Ready) return;
            toAdd += AddedPerSecond * seconds;
            int count = Mathf.FloorToInt(toAdd);
            toAdd -= count;
            float above;
            Vector2 uv = VRCamera.WorldToSandpit(onSand, out above);
            sim.Add(uv, radiusMetres / VRCamera.SandpitSizeMetres().x, count, Selected);
        }

        // ------ The page's controls ------
        // From the burst in the middle, or from nothing, for hands to add to. Kept for the next time it starts.
        public void Restart(bool empty)
        {
            StartEmpty = empty;
            PlayerPrefs.SetInt(EmptyKey, empty ? 1 : 0);
            PlayerPrefs.Save();
            if (sim == null) return;
            sim.SpeciesCount = SpeciesCount;
            sim.Restart(empty);
        }

        public void SetRoomLight(float light)
        {
            RoomLight = Mathf.Clamp(light, MinRoomLight, 1f);
            PlayerPrefs.SetFloat(RoomKey, RoomLight);
            PlayerPrefs.Save();
            if (isActiveAndEnabled) RoomDimmer.Set(RoomLight);
        }

        // New behaviour for every species (the original's R key), keeping the slime where it is.
        public void NewSpecies()
        {
            SetBehaviour(SlimeSim.RandomSpecies());
        }

        // Back to the ones it came with.
        public void ResetSpecies()
        {
            SetBehaviour(SlimeSim.DefaultSpecies());
        }

        public void SetSpeciesCount(float count)
        {
            int n = Mathf.Clamp(Mathf.RoundToInt(count), 1, SlimeSim.MaxSpecies);
            if (n == SpeciesCount) return;
            bool more = n > SpeciesCount;
            SpeciesCount = n;
            PlayerPrefs.SetInt(SpeciesKey, n);
            PlayerPrefs.Save();
            if (sim != null)
            {
                sim.SpeciesCount = n;
                // Fewer: only the ones that went change. More: shared out again, unless people placed them all.
                if (!more) sim.ReassignSpecies(n);
                else if (!sim.StartedEmpty) sim.ReassignSpecies();
            }
        }

        public void Select(int species)
        {
            selected = Mathf.Clamp(species, 0, SlimeSim.MaxSpecies - 1);
            PlayerPrefs.SetInt(SelectedKey, selected);
            PlayerPrefs.Save();
        }

        public void SetSelectedGlow(bool on)
        {
            glow[Selected] = on;
            int mask = 0;
            for (int i = 0; i < glow.Length; i++) if (glow[i]) mask |= 1 << i;
            PlayerPrefs.SetInt(GlowKey, mask);
            PlayerPrefs.Save();
        }

        public void SetSpeed(float speed)
        {
            Speed = Mathf.Clamp(speed, MinSpeed, MaxSpeed);
            PlayerPrefs.SetFloat(SpeedKey, Speed);
            PlayerPrefs.Save();
        }

        // What the picked species likes about the sand, -1 (avoids) to 1.
        public void SetSelectedSand(SlimeSim.Sand what, float taste)
        {
            species[Selected].Sand[(int)what] = Mathf.Clamp(taste, -1f, 1f);
            SaveBehaviour();
        }
    }
}
