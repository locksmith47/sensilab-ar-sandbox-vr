//
//  SlimeMode.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace ARSandbox.Slime
{
    // Slime mode: a slime mould (Physarum-style agents, SlimeSim) grows over the sand. Thousands of agents start
    // in the middle of the pit, follow each other's trails and grow into a network of veins. Up to four species,
    // each its own colour, that like their own trail and avoid (or chase) the others'. They feel the sand: by
    // default they run down into the valleys and pits and slow climbing a slope, so digging a channel or a hole
    // draws the slime in and a mound parts it; the page's Sand slider turns that round so they climb the peaks.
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
        [Range(1, 4)] public int SpeciesCount = 1;
        // + climb to the peaks, - run down into the valleys.
        [Range(-1, 1)] public float SandPull = -0.5f;

        public SlimeSim Sim { get { return sim; } }

        private SlimeSim sim;
        private bool simFailed;
        private Light keyLight;
        private UI_MenuManager menuManager;
        private ModeSelector modeSelector;
        private GameObject optionsMenu;

        private const string SpeciesKey = "Slime.Species";
        private const string PullKey = "Slime.SandPull";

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
            SandPull = Mathf.Clamp(PlayerPrefs.GetFloat(PullKey, SandPull), -1f, 1f);
            if (!BuildMainMenuButton()) Debug.LogWarning("[SlimeMode] Couldn't add the Slime button to the main menu");
            optionsMenu = UI_SlimeMenu.Build(this, menus);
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
            SandboxVRCamera.DrawOnTray += DrawSlime;
        }

        private void OnDisable()
        {
            SandboxVRCamera.DrawOnTray -= DrawSlime;
        }

        private void OnDestroy()
        {
            SandboxVRCamera.DrawOnTray -= DrawSlime;
            if (sim != null) sim.Release();
            sim = null;
            if (Instance == this) Instance = null;
        }

        private bool EnsureSim()
        {
            if (sim != null) return true;
            if (simFailed) return false;
            var cs = Resources.Load<ComputeShader>("Slime/SlimeSim");
            var draw = Resources.Load<Shader>("Slime/Slime");
            if (!SlimeSim.Supported || cs == null || draw == null || !draw.isSupported)
            {
                Debug.LogWarning("[SlimeMode] Slime shaders missing or compute unsupported; no slime");
                simFailed = true;
                return false;
            }
            Vector2 size = VRCamera.SandpitSizeMetres();
            int w = Mathf.Max(32, Resolution);
            int h = Mathf.Max(32, Mathf.RoundToInt(w * size.y / size.x));
            sim = new SlimeSim(cs, draw, w, h, Agents) { SpeciesCount = SpeciesCount, TerrainPull = SandPull };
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
            sim.TerrainPull = SandPull;
            sim.Step(VRCamera.Sandbox, sandboxToLocal, VRCamera.SandpitSizeMetres(), Time.deltaTime);
        }

        private void DrawSlime(SandboxVRCamera camera, CommandBuffer buffer)
        {
            if (sim == null || camera == null || camera.Placement == null) return;
            sim.Draw(buffer, camera.Placement.localToWorldMatrix, LightDirection());
        }

        private Vector3 LightDirection()
        {
            if (keyLight == null)
            {
                var go = GameObject.Find(VRRoomLayout.KeyLightName);
                keyLight = go != null ? go.GetComponent<Light>() : RenderSettings.sun;
            }
            Vector3 toLight = keyLight != null ? -keyLight.transform.forward
                                               : (Quaternion.Euler(VRRoomLayout.DefaultKeyLightEuler) * Vector3.back);
            return toLight.normalized;
        }

        // ------ The page's controls ------
        public void Restart()
        {
            if (sim == null) return;
            sim.SpeciesCount = SpeciesCount;
            sim.Restart();
        }

        // New behaviour for every species (the original's R key), keeping the slime where it is.
        public void NewSpecies()
        {
            if (sim != null) sim.RandomiseSpecies();
        }

        public void SetSpeciesCount(float count)
        {
            int n = Mathf.Clamp(Mathf.RoundToInt(count), 1, SlimeSim.MaxSpecies);
            if (n == SpeciesCount) return;
            SpeciesCount = n;
            PlayerPrefs.SetInt(SpeciesKey, n);
            PlayerPrefs.Save();
            if (sim != null)
            {
                sim.SpeciesCount = n;
                sim.ReassignSpecies();
            }
        }

        public void SetSandPull(float pull)
        {
            SandPull = Mathf.Clamp(pull, -1f, 1f);
            PlayerPrefs.SetFloat(PullKey, SandPull);
            PlayerPrefs.Save();
        }
    }
}
