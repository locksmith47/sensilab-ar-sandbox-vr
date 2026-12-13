//
//  SphWaterMode.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace ARSandbox.SphWater
{
    // SPH Water: a second water simulation, alongside the original (metaball droplet) one. Water is a few
    // thousand SPH particles on the GPU (SphFluid) that run downhill over the rendered sand, pool in hollows and
    // splash, drawn as one smooth water surface with drops for spray. Rain on it with an open hand held palm down
    // over the sand (HandSimTrigger), or by touching the panel's sandbox view; Flood drops a block of water.
    // Tracked hands push the water about, and a cupped hand (palm up, fingers a little curled) holds it: scoop
    // some up, carry it, tip the hand to pour it out.
    //
    // Built at startup like volcano mode (a main-menu button, under Water, and a page copied from the wind
    // simulation's), so the scene doesn't change. Exit Simulation turns it off and drains the water.
    public class SphWaterMode : MonoBehaviour
    {
        public static SphWaterMode Instance { get; private set; }

        public SandboxVRCamera VRCamera;
        public DepthSource DepthSource;

        [Header("Fluid")]
        // Particles in the ring (the page's slider, in 1024s). More water, more GPU time.
        public int MaxParticles = 16384;
        // Rest distance between particles (metres); the smoothing radius is twice this.
        public float Spacing = 0.0125f;
        public int SurfaceResolution = 128;

        [Header("Rain")]
        // Multiplies the rain (the page's slider).
        [Range(0.25f, 3f)] public float RainAmount = 1f;
        // Particles a second from one hand at 1x.
        public float RainPerSecond = 450f;
        public float RainSpeed = 1.2f;
        // Rain starts at most this high above the sand (it falls from the hand, but the drops form near the sand).
        public float RainStartMetres = 0.08f;
        public float TouchRainRadiusMetres = 0.04f;

        [Header("Hands")]
        // A hand holds water when its palm faces at least this much up (1 = straight up) and it isn't a fist.
        [Range(-1, 1)] public float CupPalmUp = 0.45f;
        public float CupMinOpenness = 0.045f;
        // Once cupped, a hand stays cupped until its palm faces up less than this (tipping it pours the water out
        // of the bowl first) or it closes to under this share of CupMinOpenness, so tracking jitter doesn't drop
        // the bowl mid-scoop.
        [Range(-1, 1)] public float CupKeepPalmUp = 0.15f;
        [Range(0, 1)] public float CupKeepOpenness = 0.6f;
        // After a hand stops cupping, its joints don't push water for this long, so the water it held pours off
        // instead of being shoved out by a palm appearing inside it.
        public float ReleaseGraceSeconds = 0.4f;
        // The bowl: a sphere this big whose bottom is at the palm; it holds water up to RimFraction of its radius
        // below its centre (so it is 1 - RimFraction radii deep, and about two radii across).
        public float CupRadiusMetres = 0.07f;
        [Range(0, 1)] public float CupRimFraction = 0.3f;
        // Smooths the hand's tracked velocity that cupped water is dragged along with (0..1, higher follows faster).
        [Range(0, 1)] public float CupVelocityFollow = 0.35f;
        // The palm joint sits inside the hand; the skin is about this far towards the palm side.
        public float PalmSkinMetres = 0.012f;
        public float JointRadiusMetres = 0.011f;
        public float PalmRadiusMetres = 0.03f;
        // Water or sand (see UpdateHands): a cup holding this many particles is holding water; a palm this far
        // into the sand under the water is digging; water shallower than this doesn't count.
        public int HoldingWaterParticles = 3;
        public float DeepIntoSandMetres = 0.01f;
        public float MinWaterDepthMetres = 0.004f;
        // Tracking jumps aren't passed on to the water faster than this.
        public float MaxHandSpeed = 2.5f;

        [Header("Testing")]
        // A cupped right hand at DebugCupPalmWorld (palm up), for scripted checks without a headset.
        public bool DebugCup;
        public Vector3 DebugCupPalmWorld;

        // The tray's rim height if its mesh can't be found (tray-local metres above the bed).
        public float FallbackRimMetres = 0.2f;

        [Header("Flood")]
        public float FloodWidthMetres = 0.22f;
        public int FloodLayers = 12;

        public SphFluid Fluid { get { return fluid; } }
        public string Status { get; private set; }
        public bool ShowParticles { get; private set; }

        private SphFluid fluid;
        private bool fluidFailed;
        private float rebuildAt = -1;
        private readonly float[] rainCarry = new float[4];
        private HandInput handInput;
        private Light keyLight;
        private UI_MenuManager menuManager;
        private HandSculpt hands;
        private float nextHandFind;
        private readonly System.Collections.Generic.List<Vector3> joints = new System.Collections.Generic.List<Vector3>();
        private readonly System.Collections.Generic.List<Vector4> sphereList = new System.Collections.Generic.List<Vector4>();
        private readonly System.Collections.Generic.List<Vector4> cupList = new System.Collections.Generic.List<Vector4>();
        private readonly Vector3[][] prevJoints = { new Vector3[32], new Vector3[32] };
        private readonly int[] prevJointCount = new int[2];
        private readonly Vector3[] prevPalm = new Vector3[2];
        private readonly bool[] hadPalm = new bool[2];
        private readonly Vector3[] cupVel = new Vector3[2];
        private readonly float[] graceUntil = new float[2];
        private readonly System.Collections.Generic.List<int> bodyCounts = new System.Collections.Generic.List<int>();
        public bool[] Cupped { get; private set; }
        // Per hand: it is working the water, so HandSculpt leaves the sand alone.
        public readonly bool[] WaterOwns = new bool[2];
        // Hands and tools pushing water last frame (for checks).
        public int LastBodyCount { get; private set; }
        private ModeSelector modeSelector;
        private GameObject optionsMenu;

        private const string RainKey = "SphWater.RainAmount";
        private const string MaxKey = "SphWater.MaxParticles";
        private const string ShowKey = "SphWater.ShowParticles";
        public const int MinParticlesK = 2, MaxParticlesK = 32;

        // ------ Building it ------
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AddToScene()
        {
            if (FindFirstObjectByType<SphWaterMode>(FindObjectsInactive.Include) != null) return;
            var selector = FindFirstObjectByType<ModeSelector>(FindObjectsInactive.Include);
            var menus = FindFirstObjectByType<UI_MenuManager>(FindObjectsInactive.Include);
            var vr = FindFirstObjectByType<SandboxVRCamera>(FindObjectsInactive.Include);
            if (selector == null || menus == null || vr == null || vr.Sandbox == null || vr.Sandbox.DepthSource == null)
            {
                if (selector != null || vr != null)
                    Debug.LogWarning("[SphWaterMode] Couldn't find the mode selector, menus or sandbox; no SPH water");
                return;
            }
            var go = new GameObject("SphWaterMode");
            go.SetActive(false);
            Transform parent = selector.WaterSimulation != null ? selector.WaterSimulation.transform.parent : null;
            go.transform.SetParent(parent, false);
            var mode = go.AddComponent<SphWaterMode>();
            mode.Build(selector, menus, vr);
        }

        private void Build(ModeSelector selector, UI_MenuManager menus, SandboxVRCamera vr)
        {
            modeSelector = selector;
            menuManager = menus;
            VRCamera = vr;
            DepthSource = vr.Sandbox.DepthSource;
            Instance = this;
            RainAmount = Mathf.Clamp(PlayerPrefs.GetFloat(RainKey, RainAmount), 0.25f, 3f);
            MaxParticles = Mathf.Clamp(PlayerPrefs.GetInt(MaxKey, MaxParticles), MinParticlesK * 1024, MaxParticlesK * 1024);
            ShowParticles = PlayerPrefs.GetInt(ShowKey, 0) == 1;
            Status = "";
            if (!BuildMainMenuButton()) Debug.LogWarning("[SphWaterMode] Couldn't add the SPH Water button to the main menu");
            optionsMenu = UI_SphWaterMenu.Build(this, menus);
        }

        // The main menu's water button. SPH Water replaces the old (metaball) water simulation there: its button is
        // copied and the original hidden (the old simulation stays in the project, unused, while
        // ShowOldWaterButton is off).
        public static bool ShowOldWaterButton = false;
        public const string MenuName = "Water";

        private bool BuildMainMenuButton()
        {
            if (menuManager.UI_MainMenu == null) return false;
            Transform water = Volcano.VolcanoMode.FindDeep(menuManager.UI_MainMenu.transform, "WaterSimulationBtn");
            if (water == null) return false;
            GameObject copy = Instantiate(water.gameObject, water.parent, false);
            copy.name = "SphWaterBtn";
            copy.SetActive(true);
            copy.transform.SetSiblingIndex(water.GetSiblingIndex() + 1);
            foreach (Text text in copy.GetComponentsInChildren<Text>(true)) text.text = MenuName;
            if (!ShowOldWaterButton) water.gameObject.SetActive(false);
            Button button = copy.GetComponentInChildren<Button>(true);
            if (button == null) return false;
            button.onClick = new Button.ButtonClickedEvent();
            button.onClick.AddListener(Open);
            return true;
        }

        // The main menu's SPH Water button.
        public void Open()
        {
            modeSelector.EnableMode(gameObject);
            if (optionsMenu != null) menuManager.OpenCustomMenu(MenuName, optionsMenu);
        }

        // ------ Running ------
        private void OnEnable()
        {
            Instance = this;
            SandboxVRCamera.DrawOnTray += DrawWater;
            HandInput.OnGesturesReady += OnGesturesReady;
            Sandbox.OnNewProcessedData += OnSandChanged;
            HandSculpt.WaterOwnsHand = WaterOwnsHand;
            if (Cupped == null) Cupped = new bool[2];
        }

        private void OnSandChanged()
        {
            if (fluid != null) fluid.MarkTerrainDirty();
        }

        private void OnDisable()
        {
            SandboxVRCamera.DrawOnTray -= DrawWater;
            HandInput.OnGesturesReady -= OnGesturesReady;
            Sandbox.OnNewProcessedData -= OnSandChanged;
            if (HandSculpt.WaterOwnsHand == (System.Func<bool, bool>)WaterOwnsHand) HandSculpt.WaterOwnsHand = null;
            WaterOwns[0] = WaterOwns[1] = false;
            if (fluid != null) fluid.Clear();
        }

        private void OnDestroy()
        {
            SandboxVRCamera.DrawOnTray -= DrawWater;
            HandInput.OnGesturesReady -= OnGesturesReady;
            Sandbox.OnNewProcessedData -= OnSandChanged;
            ReleaseFluid();
            if (Instance == this) Instance = null;
        }

        private void ReleaseFluid()
        {
            if (fluid != null) fluid.Release();
            fluid = null;
        }

        private bool EnsureFluid()
        {
            Vector2 size = VRCamera.SandpitSizeMetres();
            if (fluid != null && (fluid.SizeLocal - size).sqrMagnitude > 1e-6f) ReleaseFluid();
            if (fluid != null) return true;
            if (fluidFailed) return false;
            var cs = Resources.Load<ComputeShader>("SphWater/SphFluid");
            var draw = Resources.Load<Shader>("SphWater/SphWater");
            if (!SphFluid.Supported || cs == null || draw == null || !draw.isSupported)
            {
                Debug.LogWarning("[SphWaterMode] SPH shaders missing or compute unsupported; no SPH water");
                fluidFailed = true;
                return false;
            }
            fluid = new SphFluid(cs, draw, MaxParticles, size, SurfaceResolution, Spacing);
            fluid.ShowParticles = ShowParticles;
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
            if (rebuildAt > 0 && Time.unscaledTime >= rebuildAt)
            {
                rebuildAt = -1;
                ReleaseFluid();
            }
            if (!Ready) return;
            Matrix4x4 sandboxToWorld;
            if (!EnsureFluid() || !VRCamera.TryGetSandboxToWorld(out sandboxToWorld)) return;
            Matrix4x4 sandboxToLocal = VRCamera.Placement.worldToLocalMatrix * sandboxToWorld;
            UpdateHands(Mathf.Max(Time.deltaTime, 1e-3f));
            fluid.RimHeight = RimHeightLocal();
            fluid.Step(VRCamera.Sandbox, sandboxToLocal, Mathf.Min(Time.deltaTime, 1f / 30f));
            Status = string.Format("{0:F1} L of water ({1} of {2} particles){3}", fluid.Litres, fluid.WaterCount, fluid.MaxParticles,
                                   fluid.Count >= fluid.MaxParticles ? ": full, old water is reused" : "");
        }

        // The top of the tray's walls, tray-local: water thrown over it leaves the tray.
        private RoundedTrayMesh trayMesh;
        private float RimHeightLocal()
        {
            Transform placement = VRCamera.Placement;
            if (trayMesh == null) trayMesh = placement.GetComponentInParent<RoundedTrayMesh>();
            if (trayMesh == null) trayMesh = placement.GetComponentInChildren<RoundedTrayMesh>();
            if (trayMesh == null) return FallbackRimMetres;
            return placement.InverseTransformPoint(trayMesh.transform.TransformPoint(new Vector3(0, trayMesh.Top, 0))).y;
        }

        private void DrawWater(SandboxVRCamera camera, CommandBuffer buffer)
        {
            if (fluid == null || camera == null || camera.Placement == null) return;
            fluid.Draw(buffer, camera.Placement.localToWorldMatrix, LightDirection());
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

        // ------ Hands and tools ------
        // Spheres on each tracked hand's joints push water aside; a cupped hand (palm up, not a fist) is a bowl
        // that holds water instead (its own spheres are left out so they don't push the water out of it). The
        // tools (trowel, rake, bucket...) push water with spheres spread over their shape.
        //
        // Water or sand: a hand in the water, or holding some, works the water and leaves the sand alone
        // (HandSculpt asks WaterOwnsHand), unless it goes clearly into the sand under the water
        // (DeepIntoSandMetres), and then the sand takes over. A hand holds one or the other, never both: one
        // carrying sand gets no bowl, one holding water can't scoop sand.
        private void UpdateHands(float dt)
        {
            if (Cupped == null) Cupped = new bool[2];
            if (hands == null && Time.unscaledTime >= nextHandFind)
            {
                nextHandFind = Time.unscaledTime + 2f;
                hands = FindFirstObjectByType<HandSculpt>();
            }
            Transform tray = VRCamera.Placement;
            sphereList.Clear();
            cupList.Clear();
            bodyCounts.Clear();
            Vector4 probe = Vector4.zero;
            for (int h = 0; h < 2; h++)
            {
                bool left = h == 0;
                bool cupped = false;
                Vector3 palmW = Vector3.zero, normalW = Vector3.up;
                bool tracked;
                joints.Clear();
                if (DebugCup && !left)
                {
                    tracked = true;
                    cupped = true;
                    palmW = DebugCupPalmWorld;
                    normalW = tray.up;
                }
                else if (hands != null && !hands.IsHoldingTool(left) && hands.TryGetPalm(left, out palmW, out normalW))
                {
                    tracked = hands.TryGetJoints(left, joints);
                    float openness;
                    bool pinching;
                    bool was = Cupped[h];
                    float up = Vector3.Dot(normalW, tray.up);
                    cupped = tracked && !hands.IsCarryingSand(left) && hands.TryGetGripState(left, out openness, out pinching)
                             && !pinching && openness >= CupMinOpenness * (was ? CupKeepOpenness : 1f)
                             && up >= (was ? CupKeepPalmUp : CupPalmUp);
                }
                else tracked = false;
                if (Cupped[h] && !cupped) graceUntil[h] = Time.time + ReleaseGraceSeconds;
                Cupped[h] = cupped;
                if (!tracked)
                {
                    hadPalm[h] = false;
                    prevJointCount[h] = 0;
                    WaterOwns[h] = false;
                    continue;
                }

                Vector3 palm = tray.InverseTransformPoint(palmW);
                Vector3 normal = tray.InverseTransformDirection(normalW).normalized;
                Vector3 palmVel = hadPalm[h] ? Vector3.ClampMagnitude((palm - prevPalm[h]) / dt, MaxHandSpeed) : Vector3.zero;
                prevPalm[h] = palm;
                hadPalm[h] = true;
                if (left) { probe.x = palm.x; probe.y = palm.z; } else { probe.z = palm.x; probe.w = palm.z; }
                WaterOwns[h] = DecideWaterOwns(h, palm);

                cupVel[h] = cupped ? Vector3.Lerp(cupVel[h], palmVel, CupVelocityFollow) : palmVel;
                if (cupped)
                {
                    float r = CupRadiusMetres;
                    Vector3 centre = palm + normal * (PalmSkinMetres + r);
                    cupList.Add(new Vector4(centre.x, centre.y, centre.z, r));
                    cupList.Add(new Vector4(normal.x, normal.y, normal.z, -CupRimFraction * r));
                    cupList.Add(new Vector4(cupVel[h].x, cupVel[h].y, cupVel[h].z, h));
                    prevJointCount[h] = 0;
                    continue;
                }
                if (Time.time < graceUntil[h])
                {
                    prevJointCount[h] = 0;
                    continue;
                }

                // Spheres: the palm and every joint, moving as the hand moved since last frame.
                int count = 0;
                AddSphere(palm + normal * (PalmSkinMetres * 0.5f), PalmRadiusMetres, palmVel);
                count++;
                Vector3[] prev = prevJoints[h];
                int n = Mathf.Min(joints.Count, Mathf.Min(prev.Length, SphFluid.SpheresPerBody - 1));
                for (int k = 0; k < n; k++)
                {
                    Vector3 j = tray.InverseTransformPoint(joints[k]);
                    Vector3 v = prevJointCount[h] == joints.Count ? Vector3.ClampMagnitude((j - prev[k]) / dt, MaxHandSpeed) : palmVel;
                    prev[k] = j;
                    AddSphere(j, JointRadiusMetres, v);
                    count++;
                }
                prevJointCount[h] = joints.Count;
                bodyCounts.Add(count);
            }
            AddTools(tray, dt);
            LastBodyCount = bodyCounts.Count;
            fluid.SetBodies(sphereList, bodyCounts, cupList, probe);
        }

        private bool DecideWaterOwns(int h, Vector3 palm)
        {
            if (hands != null && hands.IsCarryingSand(h == 0)) return false;
            SphFluid.HandWaterInfo info = fluid.HandWater[h];
            if (info.Held >= HoldingWaterParticles) return true;
            float ground = GroundLocal(palm.x, palm.z);
            bool deepInSand = palm.y < ground - DeepIntoSandMetres;
            return info.Depth > MinWaterDepthMetres && !deepInSand && palm.y < info.Surface + 0.05f;
        }

        // Is this hand working the water (so it leaves the sand alone)? For HandSculpt.
        public bool WaterOwnsHand(bool left)
        {
            return isActiveAndEnabled && fluid != null && WaterOwns[left ? 0 : 1];
        }

        private class ToolShape
        {
            public Vector3[] Local;     // sample points, tool space
            public float Radius;
            public Vector3[] Prev;      // last frame's, tray-local
            public bool HasPrev;
        }
        private readonly System.Collections.Generic.Dictionary<HeldTool, ToolShape> toolShapes =
            new System.Collections.Generic.Dictionary<HeldTool, ToolShape>();

        private void AddTools(Transform tray, float dt)
        {
            Vector2 half = fluid.SizeLocal * 0.5f;
            foreach (HeldTool tool in HeldTool.Active)
            {
                if (bodyCounts.Count >= SphFluid.MaxBodies) break;
                if (tool == null || !tool.isActiveAndEnabled) continue;
                ToolShape shape;
                if (!toolShapes.TryGetValue(tool, out shape)) toolShapes[tool] = shape = BuildToolShape(tool);
                if (shape.Local.Length == 0) continue;
                // Only tools at the pit (in it, or just over it).
                Vector3 at = tray.InverseTransformPoint(tool.transform.position);
                if (Mathf.Abs(at.x) > half.x + 0.2f || Mathf.Abs(at.z) > half.y + 0.2f || at.y < -0.1f || at.y > 0.45f)
                {
                    shape.HasPrev = false;
                    continue;
                }
                for (int k = 0; k < shape.Local.Length; k++)
                {
                    Vector3 p = tray.InverseTransformPoint(tool.transform.TransformPoint(shape.Local[k]));
                    Vector3 v = shape.HasPrev ? Vector3.ClampMagnitude((p - shape.Prev[k]) / dt, MaxHandSpeed) : Vector3.zero;
                    shape.Prev[k] = p;
                    AddSphere(p, shape.Radius, v);
                }
                shape.HasPrev = true;
                bodyCounts.Add(shape.Local.Length);
            }
        }

        // Spheres over a tool's rendered shape: its mesh vertices thinned to at most SpheresPerBody, picked so
        // they spread out (each next one the furthest from those picked). Meshes that can't be read use the
        // corners and face middles of their bounds.
        private static ToolShape BuildToolShape(HeldTool tool)
        {
            var points = new System.Collections.Generic.List<Vector3>();
            foreach (MeshFilter filter in tool.GetComponentsInChildren<MeshFilter>(true))
            {
                var renderer = filter.GetComponent<Renderer>();
                Mesh mesh = filter.sharedMesh;
                if (mesh == null || renderer == null || !renderer.enabled) continue;
                if (mesh.isReadable)
                {
                    Vector3[] vertices = mesh.vertices;
                    int step = Mathf.Max(1, vertices.Length / 2000);
                    for (int i = 0; i < vertices.Length; i += step)
                        points.Add(tool.transform.InverseTransformPoint(filter.transform.TransformPoint(vertices[i])));
                }
                else
                {
                    Bounds b = mesh.bounds;
                    for (int c = 0; c < 27; c++)
                    {
                        Vector3 f = new Vector3(c % 3, (c / 3) % 3, c / 9) * 0.5f;
                        Vector3 corner = b.min + Vector3.Scale(b.size, f);
                        points.Add(tool.transform.InverseTransformPoint(filter.transform.TransformPoint(corner)));
                    }
                }
            }
            int max = SphFluid.SpheresPerBody;
            var picked = new System.Collections.Generic.List<Vector3>();
            float lastGap = 0.02f;
            if (points.Count > 0)
            {
                var nearest = new float[points.Count];
                for (int i = 0; i < nearest.Length; i++) nearest[i] = float.MaxValue;
                int next = 0;
                while (picked.Count < max)
                {
                    Vector3 p = points[next];
                    picked.Add(p);
                    float far = -1;
                    for (int i = 0; i < points.Count; i++)
                    {
                        nearest[i] = Mathf.Min(nearest[i], (points[i] - p).sqrMagnitude);
                        if (nearest[i] > far) { far = nearest[i]; next = i; }
                    }
                    if (far <= 1e-8f) break;
                    lastGap = Mathf.Sqrt(far);
                }
            }
            return new ToolShape
            {
                Local = picked.ToArray(),
                Radius = Mathf.Clamp(lastGap * 0.75f, 0.008f, 0.03f),
                Prev = new Vector3[picked.Count],
            };
        }

        private void AddSphere(Vector3 centre, float radius, Vector3 velocity)
        {
            sphereList.Add(new Vector4(centre.x, centre.y, centre.z, radius));
            sphereList.Add(velocity);
        }

        // ------ Adding water ------
        // The rendered sand's height (tray-local metres) at tray-local x, z, from the height map.
        private float GroundLocal(float x, float z)
        {
            Vector2 size = VRCamera.SandpitSizeMetres();
            Vector2 uv = new Vector2(Mathf.Clamp01(x / size.x + 0.5f), Mathf.Clamp01(z / size.y + 0.5f));
            return DepthSource.GetHeight(uv) * VRCamera.HeightToMetres(1f) + (fluid != null ? fluid.GroundBias : 0f);
        }

        // Rain from a hand (HandSimTrigger): palm and the sand point under it, world. key: which hand (0..3).
        public void AddRainWorld(Vector3 palmWorld, Vector3 surfaceWorld, float radius, float dt, int key)
        {
            if (fluid == null || VRCamera == null || VRCamera.Placement == null) return;
            Vector3 palm = VRCamera.Placement.InverseTransformPoint(palmWorld);
            Vector3 surface = VRCamera.Placement.InverseTransformPoint(surfaceWorld);
            float height = Mathf.Clamp(palm.y - surface.y, 0.02f, RainStartMetres);
            AddRainLocal(new Vector2(surface.x, surface.z), radius * 0.6f, height, dt, key);
        }

        // Rain over a disc (tray-local centre and radius, metres), starting `height` above the sand.
        public void AddRainLocal(Vector2 centre, float radius, float height, float dt, int key)
        {
            if (fluid == null) return;
            key = Mathf.Clamp(key, 0, rainCarry.Length - 1);
            float s = fluid.Spacing;
            Vector2 half = fluid.SizeLocal * 0.5f - Vector2.one * s;
            radius = Mathf.Max(radius, s);
            // Each burst is one layer of a lattice over the disc, so new particles never start on top of each other.
            int perLayer = Mathf.Max(1, Mathf.RoundToInt(Mathf.PI * radius * radius / (s * s)));
            rainCarry[key] += RainPerSecond * RainAmount * dt;
            int guard = 0;
            while (rainCarry[key] >= perLayer && guard++ < 4)
            {
                rainCarry[key] -= perLayer;
                Vector2 offset = new Vector2(Random.value, Random.value) * s;
                int n = Mathf.CeilToInt(radius / s);
                float layerLift = Random.value * s;
                for (int iz = -n; iz <= n; iz++)
                {
                    for (int ix = -n; ix <= n; ix++)
                    {
                        Vector2 d = new Vector2(ix * s, iz * s) + offset - Vector2.one * (s * 0.5f);
                        if (d.sqrMagnitude > radius * radius) continue;
                        Vector2 p = centre + d;
                        if (Mathf.Abs(p.x) > half.x || Mathf.Abs(p.y) > half.y) continue;
                        float y = GroundLocal(p.x, p.y) + height + layerLift;
                        Vector3 v = new Vector3(Random.Range(-0.05f, 0.05f), -RainSpeed * Random.Range(0.85f, 1.1f), Random.Range(-0.05f, 0.05f));
                        fluid.Add(new Vector3(p.x, y, p.y), v);
                    }
                }
            }
        }

        // Panel touches on the sandbox view (and any other gesture): rain where touched.
        private void OnGesturesReady()
        {
            if (fluid == null || !isActiveAndEnabled) return;
            Matrix4x4 sandboxToWorld;
            if (!VRCamera.TryGetSandboxToWorld(out sandboxToWorld)) return;
            Matrix4x4 sandboxToLocal = VRCamera.Placement.worldToLocalMatrix * sandboxToWorld;
            int key = 2;
            foreach (HandInputGesture gesture in handInput != null ? handInput.GetCurrentGestures() : FindGestures())
            {
                if (gesture.OutOfBounds) continue;
                Vector3 local = sandboxToLocal.MultiplyPoint3x4(gesture.WorldPosition);
                AddRainLocal(new Vector2(local.x, local.z), TouchRainRadiusMetres, RainStartMetres * 0.6f, 1f / HandInput.GestureRateHz, key);
                key = 3;
            }
        }

        private System.Collections.Generic.List<HandInputGesture> FindGestures()
        {
            handInput = FindFirstObjectByType<HandInput>(FindObjectsInactive.Include);
            return handInput != null ? handInput.GetCurrentGestures() : new System.Collections.Generic.List<HandInputGesture>();
        }

        // A block of water dropped at uv (0..1 on the pit), like a burst dam.
        public void Flood(Vector2 uv)
        {
            if (!Ready || !EnsureFluid()) return;
            float s = fluid.Spacing;
            Vector2 size = fluid.SizeLocal;
            int n = Mathf.Max(2, Mathf.RoundToInt(FloodWidthMetres / s));
            Vector2 centre = new Vector2((uv.x - 0.5f) * size.x, (uv.y - 0.5f) * size.y);
            Vector2 half = size * 0.5f - Vector2.one * s;
            centre.x = Mathf.Clamp(centre.x, -half.x + n * s * 0.5f, half.x - n * s * 0.5f);
            centre.y = Mathf.Clamp(centre.y, -half.y + n * s * 0.5f, half.y - n * s * 0.5f);
            float baseY = 0;
            for (int iz = 0; iz < n; iz += 2)
                for (int ix = 0; ix < n; ix += 2)
                    baseY = Mathf.Max(baseY, GroundLocal(centre.x + (ix - n * 0.5f) * s, centre.y + (iz - n * 0.5f) * s));
            baseY += s;
            // The block drops onto the lowest ground under it: deep water for a while, which needs small steps.
            float lowY = baseY;
            for (int iz = 0; iz < n; iz += 2)
                for (int ix = 0; ix < n; ix += 2)
                    lowY = Mathf.Min(lowY, GroundLocal(centre.x + (ix - n * 0.5f) * s, centre.y + (iz - n * 0.5f) * s));
            fluid.DepthHint(baseY - lowY + FloodLayers * s);
            for (int layer = 0; layer < FloodLayers; layer++)
                for (int iz = 0; iz < n; iz++)
                    for (int ix = 0; ix < n; ix++)
                        fluid.Add(new Vector3(centre.x + (ix - n * 0.5f + 0.5f) * s, baseY + layer * s, centre.y + (iz - n * 0.5f + 0.5f) * s),
                                  Vector3.zero);
            Debug.Log(string.Format("[SphWaterMode] Flood: {0} particles at uv {1}", n * n * FloodLayers, uv));
        }

        // ------ The page's controls ------
        public void Flood()
        {
            Flood(new Vector2(0.3f, 0.6f));
        }

        public void Drain()
        {
            if (fluid != null) fluid.Clear();
        }

        public void SetRainAmount(float amount)
        {
            RainAmount = Mathf.Clamp(amount, 0.25f, 3f);
            PlayerPrefs.SetFloat(RainKey, RainAmount);
            PlayerPrefs.Save();
        }

        // In 1024s. The fluid is rebuilt (and drained) a moment after the slider stops moving.
        public void SetMaxParticlesK(float thousands)
        {
            int max = Mathf.Clamp(Mathf.RoundToInt(thousands), MinParticlesK, MaxParticlesK) * 1024;
            if (max == MaxParticles) return;
            MaxParticles = max;
            PlayerPrefs.SetInt(MaxKey, MaxParticles);
            PlayerPrefs.Save();
            rebuildAt = Time.unscaledTime + 0.6f;
        }

        public void SetShowParticles(bool show)
        {
            ShowParticles = show;
            if (fluid != null) fluid.ShowParticles = show;
            PlayerPrefs.SetInt(ShowKey, show ? 1 : 0);
            PlayerPrefs.Save();
        }
    }
}
