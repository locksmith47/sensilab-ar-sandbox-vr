//
//  VolcanoMode.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace ARSandbox.Volcano
{
    // Volcano mode: a mode on the panel's main menu like the simulations. While it runs, the sand is searched a
    // few times a second for volcanoes, a large mound with a caldera (a crater in its summit; CalderaDetector).
    // A volcano that stays found for SecondsToConfirm starts to rumble (steam and a glow in the crater), then
    // erupts: lava wells up from the crater floor, fills it, spills over the lowest part of the rim and runs
    // downhill (LavaFlow, on the GPU), with lava bombs, sparks and dark smoke. After EruptSeconds it rests, and
    // erupts again after RestSeconds while it is still there. Lava cools, crusts over and turns to rock, which
    // fades after a while. Dig the volcano away and it stops.
    //
    // Built at startup like gardening mode (a main-menu button and page copied from the wind simulation's), so
    // the scene doesn't change. Exit Simulation turns it off and clears the lava.
    public class VolcanoMode : MonoBehaviour
    {
        public static VolcanoMode Instance { get; private set; }

        public SandboxVRCamera VRCamera;
        public DepthSource DepthSource;

        [Header("Detection")]
        public CalderaDetector.Settings Detection = new CalderaDetector.Settings();
        public int DetectionGrid = 64;
        public float DetectEverySeconds = 0.3f;
        // A volcano must be found this long before it does anything (so one being built doesn't go off early).
        public float SecondsToConfirm = 1f;
        // Not found for this long: it's gone.
        public float ForgetAfterSeconds = 1.2f;

        [Header("Eruptions")]
        // Erupt by themselves when found (the page's switch). Off: only Erupt Now.
        public bool AutoErupt = true;
        // Multiplies the lava (the page's slider).
        [Range(0.25f, 3f)] public float EruptionSize = 1f;
        public float RumbleSeconds = 2.5f;
        public float EruptSeconds = 12f;
        public float RestSeconds = 10f;
        public float LitresPerSecond = 0.02f;

        [Header("Lava")]
        public int LavaResolution = 128;
        public int Substeps = 2;

        [Header("Building")]
        // Build Volcano: a cone this tall and this wide at the base, with a crater this wide and deep.
        public float BuildHeightMetres = 0.17f;
        public float BuildBaseRadiusMetres = 0.22f;
        public float BuildCraterRadiusMetres = 0.05f;
        public float BuildCraterDepthMetres = 0.03f;

        public enum Stage { Found, Rumbling, Erupting, Resting }

        public class Site
        {
            public CalderaDetector.Caldera Caldera;
            public float FirstSeen, LastSeen;
            public Stage Stage;
            public float StageStarted;
            public float Seed;
        }

        public IReadOnlyList<Site> Sites { get { return sites; } }
        public LavaFlow Lava { get { return lava; } }
        public string Status { get; private set; }
        // How long the last search of the sand took on the main thread (ms).
        public float LastDetectMs { get; private set; }

        private readonly List<Site> sites = new List<Site>();
        private readonly List<CalderaDetector.Caldera> found = new List<CalderaDetector.Caldera>();
        private readonly List<LavaFlow.Vent> vents = new List<LavaFlow.Vent>();
        private float[] grid;
        private int gridW, gridH;
        private float nextDetect;
        private LavaFlow lava;
        private bool lavaFailed;
        private ParticleSystem smoke, embers, glow;
        private Material particleMaterial;
        private float glowTimer;
        private Light keyLight;
        private UI_MenuManager menuManager;
        private ModeSelector modeSelector;
        private GameObject optionsMenu;

        private const string SizeKey = "Volcano.EruptionSize";
        private const string AutoKey = "Volcano.AutoErupt";

        // ------ Building it ------
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AddToScene()
        {
            if (FindFirstObjectByType<VolcanoMode>(FindObjectsInactive.Include) != null) return;
            var selector = FindFirstObjectByType<ModeSelector>(FindObjectsInactive.Include);
            var menus = FindFirstObjectByType<UI_MenuManager>(FindObjectsInactive.Include);
            var vr = FindFirstObjectByType<SandboxVRCamera>(FindObjectsInactive.Include);
            if (selector == null || menus == null || vr == null || vr.Sandbox == null || vr.Sandbox.DepthSource == null)
            {
                if (selector != null || vr != null)
                    Debug.LogWarning("[VolcanoMode] Couldn't find the mode selector, menus or sandbox; no volcano mode");
                return;
            }
            var go = new GameObject("VolcanoMode");
            go.SetActive(false);
            Transform parent = selector.WindSimulation != null ? selector.WindSimulation.transform.parent : null;
            go.transform.SetParent(parent, false);
            var mode = go.AddComponent<VolcanoMode>();
            mode.Build(selector, menus, vr);
        }

        private void Build(ModeSelector selector, UI_MenuManager menus, SandboxVRCamera vr)
        {
            modeSelector = selector;
            menuManager = menus;
            VRCamera = vr;
            DepthSource = vr.Sandbox.DepthSource;
            Instance = this;
            EruptionSize = Mathf.Clamp(PlayerPrefs.GetFloat(SizeKey, EruptionSize), 0.25f, 3f);
            AutoErupt = PlayerPrefs.GetInt(AutoKey, AutoErupt ? 1 : 0) == 1;
            Status = "";

            var dot = Resources.Load<Shader>("HandEffects/HandEffect");
            if (dot != null && dot.isSupported)
            {
                particleMaterial = new Material(dot) { name = "Volcano Particles" };
                particleMaterial.SetFloat("_Shape", 0);
                particleMaterial.SetFloat("_Core", 1f);
            }
            smoke = MakeParticles("Volcano Smoke", 400, 0f, false);
            var smokeSize = smoke.sizeOverLifetime;
            smokeSize.enabled = true;
            smokeSize.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0, 0.6f, 1, 2.6f));
            var smokeNoise = smoke.noise;
            smokeNoise.enabled = true;
            smokeNoise.strength = 0.02f;
            smokeNoise.frequency = 1.5f;
            SetFade(smoke, 0.15f, 0.55f);
            embers = MakeParticles("Volcano Embers", 500, 1f, true);
            SetFade(embers, 0f, 0.8f);
            glow = MakeParticles("Volcano Glow", 40, 0f, false);
            SetFade(glow, 0.3f, 0.6f);

            if (!BuildMainMenuButton()) Debug.LogWarning("[VolcanoMode] Couldn't add the Volcano button to the main menu");
            optionsMenu = UI_VolcanoMenu.Build(this, menus);
        }

        private ParticleSystem MakeParticles(string name, int max, float gravity, bool streak)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startSpeed = 0f;
            main.startLifetime = 1f;
            main.gravityModifier = gravity;
            main.maxParticles = max;
            var emission = ps.emission;
            emission.enabled = false;
            var shape = ps.shape;
            shape.enabled = false;
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = particleMaterial;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            if (streak)
            {
                renderer.renderMode = ParticleSystemRenderMode.Stretch;
                renderer.velocityScale = 0.02f;
                renderer.lengthScale = 1f;
            }
            ps.Play();
            return ps;
        }

        // Alpha in over the first `inUntil` of a particle's life and out after `outFrom`.
        private static void SetFade(ParticleSystem ps, float inUntil, float outFrom)
        {
            var c = ps.colorOverLifetime;
            c.enabled = true;
            var g = new Gradient();
            var alpha = inUntil > 0
                ? new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(1, inUntil), new GradientAlphaKey(1, outFrom), new GradientAlphaKey(0, 1) }
                : new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(1, outFrom), new GradientAlphaKey(0, 1) };
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) }, alpha);
            c.color = g;
        }

        // A copy of the Wind Simulation button, under it.
        private bool BuildMainMenuButton()
        {
            if (menuManager.UI_MainMenu == null) return false;
            Transform wind = FindDeep(menuManager.UI_MainMenu.transform, "WindSimulationBtn");
            if (wind == null) return false;
            GameObject copy = Instantiate(wind.gameObject, wind.parent, false);
            copy.name = "VolcanoBtn";
            copy.transform.SetSiblingIndex(wind.GetSiblingIndex() + 1);
            foreach (Text text in copy.GetComponentsInChildren<Text>(true)) text.text = "Volcano";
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

        // The main menu's Volcano button.
        public void Open()
        {
            modeSelector.EnableMode(gameObject);
            if (optionsMenu != null) menuManager.OpenCustomMenu("Volcano", optionsMenu);
        }

        // ------ Running ------
        private void OnEnable()
        {
            Instance = this;
            SandboxVRCamera.DrawOnTray += DrawLava;
            nextDetect = 0;
        }

        private void OnDisable()
        {
            SandboxVRCamera.DrawOnTray -= DrawLava;
            sites.Clear();
            if (lava != null) lava.Clear();
            foreach (ParticleSystem ps in new[] { smoke, embers, glow })
                if (ps != null) ps.Clear();
        }

        private void OnDestroy()
        {
            SandboxVRCamera.DrawOnTray -= DrawLava;
            if (lava != null) lava.Release();
            lava = null;
            if (particleMaterial != null) Destroy(particleMaterial);
            if (Instance == this) Instance = null;
        }

        private bool EnsureLava()
        {
            if (lava != null) return true;
            if (lavaFailed) return false;
            var cs = Resources.Load<ComputeShader>("Volcano/LavaFlow");
            var draw = Resources.Load<Shader>("Volcano/Lava");
            if (!LavaFlow.Supported || cs == null || draw == null || !draw.isSupported)
            {
                Debug.LogWarning("[VolcanoMode] Lava shaders missing or compute unsupported; volcanoes only smoke");
                lavaFailed = true;
                return false;
            }
            Vector2 size = VRCamera.SandpitSizeMetres();
            int w = Mathf.Max(16, LavaResolution);
            int h = Mathf.Max(16, Mathf.RoundToInt(w * size.y / size.x));
            lava = new LavaFlow(cs, draw, w, h);
            return true;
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
            if (!Ready) return;
            float now = Time.time;
            if (now >= nextDetect)
            {
                nextDetect = now + DetectEverySeconds;
                Detect(now);
            }
            Advance(now);
            UpdateStatus();

            Matrix4x4 sandboxToWorld;
            if (EnsureLava() && VRCamera.TryGetSandboxToWorld(out sandboxToWorld))
            {
                Matrix4x4 sandboxToLocal = VRCamera.Placement.worldToLocalMatrix * sandboxToWorld;
                vents.Clear();
                foreach (Site s in sites)
                {
                    if (s.Stage != Stage.Erupting) continue;
                    // Surges, so the flow pulses.
                    float t = now - s.StageStarted;
                    float pulse = 0.65f + 0.7f * Mathf.PerlinNoise(s.Seed, t * 0.7f);
                    float rampUp = Mathf.Clamp01(t / 1.5f);
                    vents.Add(new LavaFlow.Vent
                    {
                        Uv = s.Caldera.Uv,
                        RadiusMetres = Mathf.Max(0.012f, s.Caldera.CraterRadius * 0.45f),
                        CubicMetresPerSecond = LitresPerSecond * 0.001f * EruptionSize * pulse * rampUp,
                    });
                }
                float dt = Mathf.Min(Time.deltaTime, 1f / 30f);
                lava.Step(VRCamera.Sandbox, sandboxToLocal, VRCamera.SandpitSizeMetres(), dt, Substeps, vents);
            }
            EmitEffects(now);
        }

        private void DrawLava(SandboxVRCamera camera, CommandBuffer buffer)
        {
            if (lava == null || camera == null || camera.Placement == null) return;
            lava.Draw(buffer, camera.Placement.localToWorldMatrix, LightDirection());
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

        // ------ Finding volcanoes ------
        private readonly System.Diagnostics.Stopwatch detectTimer = new System.Diagnostics.Stopwatch();

        private void Detect(float now)
        {
            detectTimer.Restart();
            Vector2 size = VRCamera.SandpitSizeMetres();
            gridW = Mathf.Max(16, DetectionGrid);
            gridH = Mathf.Max(16, Mathf.RoundToInt(gridW * size.y / size.x));
            if (grid == null || grid.Length != gridW * gridH) grid = new float[gridW * gridH];
            float metresPerUnit = VRCamera.HeightToMetres(1f);
            // Each cell: the mean of 2 x 2 samples of the height map.
            for (int y = 0; y < gridH; y++)
            {
                for (int x = 0; x < gridW; x++)
                {
                    float sum = 0;
                    for (int sy = 0; sy < 2; sy++)
                        for (int sx = 0; sx < 2; sx++)
                            sum += DepthSource.GetHeight(new Vector2((x + 0.25f + 0.5f * sx) / gridW, (y + 0.25f + 0.5f * sy) / gridH));
                    grid[y * gridW + x] = sum * 0.25f * metresPerUnit;
                }
            }
            CalderaDetector.Detect(grid, gridW, gridH, size.x / gridW, Detection, found);
            LastDetectMs = (float)detectTimer.Elapsed.TotalMilliseconds;

            // Match to the volcanoes already known.
            foreach (CalderaDetector.Caldera c in found)
            {
                Site match = null;
                float best = float.MaxValue;
                foreach (Site s in sites)
                {
                    float d = Vector2.Scale(c.Uv - s.Caldera.Uv, size).magnitude;
                    if (d < Mathf.Max(0.06f, s.Caldera.CraterRadius + 0.02f) && d < best) { best = d; match = s; }
                }
                if (match == null)
                {
                    match = new Site { FirstSeen = now, Stage = Stage.Found, StageStarted = now, Seed = Random.Range(0f, 100f) };
                    sites.Add(match);
                    Debug.Log(string.Format("[VolcanoMode] Volcano found at uv ({0:F2}, {1:F2}): {2:F0} cm tall, crater {3:F0} cm across and {4:F1} cm deep",
                                            c.Uv.x, c.Uv.y, c.Prominence * 100, c.CraterRadius * 200, c.Depth * 100));
                }
                match.Caldera = c;
                match.LastSeen = now;
            }
            for (int i = sites.Count - 1; i >= 0; i--)
            {
                if (now - sites[i].LastSeen <= ForgetAfterSeconds) continue;
                Debug.Log("[VolcanoMode] Volcano at uv " + sites[i].Caldera.Uv + " is gone");
                sites.RemoveAt(i);
            }
        }

        private void Advance(float now)
        {
            foreach (Site s in sites)
            {
                float t = now - s.StageStarted;
                switch (s.Stage)
                {
                    case Stage.Found:
                        if (AutoErupt && now - s.FirstSeen >= SecondsToConfirm) SetStage(s, Stage.Rumbling, now);
                        break;
                    case Stage.Rumbling:
                        if (t >= RumbleSeconds) SetStage(s, Stage.Erupting, now);
                        break;
                    case Stage.Erupting:
                        if (t >= EruptSeconds) SetStage(s, Stage.Resting, now);
                        break;
                    case Stage.Resting:
                        if (AutoErupt && t >= RestSeconds) SetStage(s, Stage.Rumbling, now);
                        break;
                }
            }
        }

        private static void SetStage(Site s, Stage stage, float now)
        {
            s.Stage = stage;
            s.StageStarted = now;
            Debug.Log("[VolcanoMode] Volcano at uv " + s.Caldera.Uv.ToString("F2") + ": " + stage);
        }

        // ------ Smoke, sparks and glow ------
        private Vector3 CraterWorld(Site s, float height)
        {
            Vector2 size = VRCamera.SandpitSizeMetres();
            Vector3 local = new Vector3((s.Caldera.Uv.x - 0.5f) * size.x, height, (s.Caldera.Uv.y - 0.5f) * size.y);
            return VRCamera.Placement.TransformPoint(local);
        }

        private void EmitEffects(float now)
        {
            if (particleMaterial == null) return;
            float dt = Time.deltaTime;
            Transform tray = VRCamera.Placement;
            Vector3 up = tray.up;
            glowTimer += dt;
            bool glowNow = glowTimer >= 0.08f;
            if (glowNow) glowTimer = 0;
            foreach (Site s in sites)
            {
                CalderaDetector.Caldera c = s.Caldera;
                float t = now - s.StageStarted;
                bool erupting = s.Stage == Stage.Erupting;
                bool rumbling = s.Stage == Stage.Rumbling;
                Vector3 floor = CraterWorld(s, c.FloorHeight + 0.004f);
                Vector3 rim = CraterWorld(s, c.RimHeight);
                float craterR = Mathf.Max(0.012f, c.CraterRadius);

                // Smoke: dark ash while erupting, white steam otherwise.
                float smokeRate = erupting ? 14f * Mathf.Sqrt(EruptionSize) : rumbling ? 6f : s.Stage == Stage.Resting ? 2.5f : 0.8f;
                int puffs = Poisson(smokeRate * dt);
                for (int i = 0; i < puffs; i++)
                {
                    var p = new ParticleSystem.EmitParams();
                    Vector2 jitter = Random.insideUnitCircle * craterR * 0.6f;
                    p.position = rim + tray.right * jitter.x + tray.forward * jitter.y;
                    p.velocity = up * Random.Range(0.04f, erupting ? 0.12f : 0.07f) + (Vector3)(Random.insideUnitSphere * 0.012f);
                    p.startSize = craterR * Random.Range(0.9f, 1.5f) * (erupting ? 1.3f : 1f);
                    p.startLifetime = Random.Range(4f, 6.5f);
                    float grey = erupting ? Random.Range(0.22f, 0.34f) : Random.Range(0.72f, 0.85f);
                    p.startColor = new Color(grey, grey * 0.97f, grey * 0.95f, erupting ? 0.6f : 0.35f);
                    smoke.Emit(p, 1);
                }

                // Lava bombs and sparks, in bursts.
                if (erupting)
                {
                    float burst = 0.6f + 0.8f * Mathf.PerlinNoise(s.Seed + 31f, t * 1.3f);
                    int sparks = Poisson(45f * burst * Mathf.Sqrt(EruptionSize) * dt);
                    for (int i = 0; i < sparks; i++)
                    {
                        var p = new ParticleSystem.EmitParams();
                        Vector2 jitter = Random.insideUnitCircle * craterR * 0.4f;
                        p.position = floor + tray.right * jitter.x + tray.forward * jitter.y;
                        float upSpeed = Random.Range(0.9f, 2.0f) * Mathf.Lerp(0.8f, 1.15f, EruptionSize / 3f);
                        Vector2 side = Random.insideUnitCircle * 0.35f;
                        p.velocity = up * upSpeed + tray.right * side.x + tray.forward * side.y;
                        bool bomb = Random.value < 0.2f;
                        p.startSize = bomb ? Random.Range(0.008f, 0.013f) : Random.Range(0.003f, 0.006f);
                        p.startLifetime = 2f * upSpeed / 9.81f + 0.05f;
                        p.startColor = bomb ? new Color(1f, 0.35f, 0.05f, 1f) : new Color(1f, Random.Range(0.55f, 0.85f), 0.2f, 1f);
                        embers.Emit(p, 1);
                    }
                }

                // Glow over the crater: faint while rumbling, bright while erupting, fading as it rests.
                float glowAmount = erupting ? 0.55f + 0.2f * Mathf.Sin(t * 9f + s.Seed)
                                 : rumbling ? 0.25f * Mathf.Clamp01(t / RumbleSeconds) * (0.8f + 0.2f * Mathf.Sin(t * 13f))
                                 : s.Stage == Stage.Resting ? 0.3f * Mathf.Clamp01(1f - t / 4f) : 0f;
                if (glowNow && glowAmount > 0.01f)
                {
                    var p = new ParticleSystem.EmitParams();
                    p.position = Vector3.Lerp(floor, rim, 0.7f);
                    p.velocity = Vector3.zero;
                    p.startSize = craterR * 3.2f;
                    p.startLifetime = 0.2f;
                    p.startColor = new Color(1f, 0.38f, 0.08f, glowAmount);
                    glow.Emit(p, 1);
                }
            }
        }

        private static int Poisson(float mean)
        {
            int n = Mathf.FloorToInt(mean);
            if (Random.value < mean - n) n++;
            return n;
        }

        private void UpdateStatus()
        {
            if (sites.Count == 0)
            {
                CalderaDetector.Caldera near = CalderaDetector.NearMiss;
                if (near.RaysPassed > 0 && near.Prominence > Detection.MinMoundHeight * 0.5f && near.Prominence < Detection.MinMoundHeight)
                    Status = string.Format("Almost: the mound is {0:F0} cm tall, it needs {1:F0} cm", near.Prominence * 100, Detection.MinMoundHeight * 100);
                else
                    Status = string.Format("No volcano: pile up a mound {0:F0} cm+ tall with a crater on top", Detection.MinMoundHeight * 100);
                return;
            }
            Site first = sites[0];
            foreach (Site s in sites)
                if ((int)s.Stage > (int)first.Stage || (s.Stage == Stage.Erupting && first.Stage != Stage.Erupting)) first = s;
            string what;
            switch (first.Stage)
            {
                case Stage.Rumbling: what = "rumbling..."; break;
                case Stage.Erupting: what = "erupting!"; break;
                case Stage.Resting: what = AutoErupt ? "resting" : "resting (Erupt Now to go again)"; break;
                default: what = AutoErupt ? "found" : "found: press Erupt Now"; break;
            }
            string many = sites.Count > 1 ? sites.Count + " volcanoes, " : "Volcano ";
            Status = string.Format("{0}{1:F0} cm tall, crater {2:F0} cm: {3}", many, first.Caldera.Prominence * 100,
                                   first.Caldera.CraterRadius * 200, what);
        }

        // ------ The page's controls ------
        public void EruptNow()
        {
            float now = Time.time;
            if (sites.Count == 0 && Ready) Detect(now);
            foreach (Site s in sites) SetStage(s, Stage.Erupting, now);
        }

        public void ClearLava()
        {
            if (lava != null) lava.Clear();
            foreach (ParticleSystem ps in new[] { embers })
                if (ps != null) ps.Clear();
        }

        // A volcano in the middle of the pit (or at uv), built on the sand that's there.
        public void BuildVolcano()
        {
            BuildVolcano(new Vector2(0.5f, 0.5f));
        }

        public void BuildVolcano(Vector2 uv)
        {
            if (DepthSource == null || VRCamera == null) return;
            float metresPerUnit = VRCamera.HeightToMetres(1f);
            if (metresPerUnit <= 0) return;
            float width = VRCamera.SandpitSizeMetres().x;
            float heightUnits = BuildHeightMetres / metresPerUnit;
            // A cone from stacked smooth bumps, widest first. The narrowest is still wider than the crater, so the
            // top is broad enough to sink one into.
            const int layers = 10, skip = 2;
            for (int k = layers; k > skip; k--)
                DepthSource.ApplyBrush(uv, BuildBaseRadiusMetres / width * k / layers, heightUnits / (layers - skip));
            // The crater: a bowl sunk into the top, its edge at the lowest point of the rim.
            float craterUv = BuildCraterRadiusMetres / width;
            float depthUnits = BuildCraterDepthMetres / metresPerUnit;
            float rim = float.MaxValue;
            for (int k = 0; k < 8; k++)
            {
                float a = k * Mathf.PI / 4f;
                rim = Mathf.Min(rim, DepthSource.GetHeight(uv + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * craterUv));
            }
            DepthSource.Carve(uv, craterUv, rim - depthUnits, depthUnits, 1f);
            nextDetect = Time.time + 0.5f;   // let it settle a moment
        }

        public void SetEruptionSize(float size)
        {
            EruptionSize = Mathf.Clamp(size, 0.25f, 3f);
            PlayerPrefs.SetFloat(SizeKey, EruptionSize);
            PlayerPrefs.Save();
        }

        public void SetAutoErupt(bool on)
        {
            AutoErupt = on;
            PlayerPrefs.SetInt(AutoKey, on ? 1 : 0);
            PlayerPrefs.Save();
        }
    }
}
