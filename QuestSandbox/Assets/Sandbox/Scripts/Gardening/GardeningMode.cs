//
//  GardeningMode.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace ARSandbox.Gardening
{
    // Gardening mode: a mode on the panel's main menu like the simulations. While it runs:
    //  - the sand is drawn plain (no contour map), lit from the sun, and darkens where it's wet,
    //  - a seed packet, a watering can and a sun stand beside the tray (held tools, like the trowel and rake),
    //  - seeds shaken from the packet onto the sand become flowers, which grow through stages (seed, sprout,
    //    seedling, young plant, bud, flower) as fast as their water and sun allow. Dry ones droop and brown,
    //    ones grown with little sun are tall, thin and pale and lean towards it,
    //  - flowers are dug up when the sand round their roots goes (trowel, hands), can be pulled up with a pinch or
    //    a fist, thrown, and replanted by setting them down upright on the sand.
    // Water: a wetness map over the pit (MoistureResolution square) that the can and the hand rain fill, the
    // plants drink from and the sun dries.
    //
    // All of it is built at startup (tools from a copy of the bucket, like the rake), so the scene doesn't change.
    // Exit Simulation turns it off (ModeSelector.DisableCurrentMode) and hides it all; the garden stays as it was
    // for next time.
    public class GardeningMode : MonoBehaviour
    {
        public static GardeningMode Instance { get; private set; }

        public SandPhysics Sand;
        public HandSculpt Hands;

        [Header("Growth")]
        // Multiplies all growth (the panel's Growth Speed slider).
        [Range(0.25f, 4f)] public float GrowthSpeed = 1f;
        // Seconds per stage with plenty of water and full sun (5 stages from seed to flower).
        public float StageSeconds = 10f;
        public int MaxPlants = 48;
        // A seed landing nearer than this to a flower doesn't take.
        public float MinSpacingMetres = 0.035f;

        [Header("Water")]
        public int MoistureResolution = 48;
        // Seconds for wet sand to dry to a third in the shade; the sun dries it up to SunDrying times faster.
        public float DryingSeconds = 150f;
        public float SunDrying = 2f;

        [Header("Sun")]
        // Full sun within this distance of the sun; none beyond SunReachMetres. Below the plant counts as none.
        public float SunFullWithinMetres = 0.55f;
        public float SunReachMetres = 1.6f;
        // Light the sand from the sun (instead of the room's key light) while gardening.
        public bool SunLightsSand = true;

        public IReadOnlyList<GardenPlant> Plants { get { return plants; } }
        public SunTool Sun { get; private set; }
        public WateringCanTool Can { get; private set; }
        public SeedPacketTool Seeds { get; private set; }
        public Material PlantMaterial { get; private set; }
        public Material GlowMaterial { get; private set; }

        private readonly List<GardenPlant> plants = new List<GardenPlant>();
        private float[] moisture;
        private Texture2D wetTexture;
        private byte[] wetBytes;
        private float tickTimer;
        private const float TickSeconds = 0.1f;
        private UI_MenuManager menuManager;
        private ModeSelector modeSelector;
        private GameObject optionsMenu;
        private SandboxVRCamera vrCamera;

        private static readonly Color[] PetalColours =
        {
            new Color(0.92f, 0.18f, 0.22f), new Color(0.98f, 0.82f, 0.15f), new Color(0.95f, 0.45f, 0.70f),
            new Color(0.58f, 0.30f, 0.85f), new Color(0.97f, 0.97f, 0.95f), new Color(0.98f, 0.52f, 0.12f),
            new Color(0.35f, 0.50f, 0.95f),
        };

        private const string GrowthSpeedKey = "Gardening.GrowthSpeed";
        private const string SunLightsSandKey = "Gardening.SunLightsSand";

        // ------ Building it ------
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AddToScene()
        {
            if (FindFirstObjectByType<GardeningMode>(FindObjectsInactive.Include) != null) return;
            var selector = FindFirstObjectByType<ModeSelector>(FindObjectsInactive.Include);
            var menus = FindFirstObjectByType<UI_MenuManager>(FindObjectsInactive.Include);
            var bucket = FindFirstObjectByType<BucketTool>(FindObjectsInactive.Include);
            if (selector == null || menus == null || bucket == null || bucket.Sand == null)
            {
                if (selector != null || bucket != null)
                    Debug.LogWarning("[GardeningMode] Couldn't find the mode selector, menus or bucket; no gardening mode");
                return;
            }
            var go = new GameObject("GardeningMode");
            go.SetActive(false);
            Transform parent = selector.WindSimulation != null ? selector.WindSimulation.transform.parent : null;
            go.transform.SetParent(parent, false);
            var mode = go.AddComponent<GardeningMode>();
            mode.Build(selector, menus, bucket);
        }

        private void Build(ModeSelector selector, UI_MenuManager menus, BucketTool bucket)
        {
            modeSelector = selector;
            menuManager = menus;
            Sand = bucket.Sand;
            Hands = bucket.Hands;
            vrCamera = Sand.SandboxVRCamera;
            Instance = this;
            GrowthSpeed = PlayerPrefs.GetFloat(GrowthSpeedKey, GrowthSpeed);
            SunLightsSand = PlayerPrefs.GetInt(SunLightsSandKey, SunLightsSand ? 1 : 0) == 1;

            var shader = Resources.Load<Shader>("Gardening/GardenPlant");
            if (shader == null || !shader.isSupported) shader = Shader.Find("Standard");
            PlantMaterial = new Material(shader) { name = "Garden Plant", enableInstancing = true };
            var glowShader = Resources.Load<Shader>("HandEffects/HandEffect");
            if (glowShader != null)
            {
                GlowMaterial = new Material(glowShader) { name = "Garden Glow" };
                GlowMaterial.SetFloat("_Shape", 0);
                GlowMaterial.SetFloat("_Core", 1.4f);
            }

            moisture = new float[MoistureResolution * MoistureResolution];
            wetBytes = new byte[moisture.Length];
            wetTexture = new Texture2D(MoistureResolution, MoistureResolution, TextureFormat.R8, false, true)
            {
                name = "Garden Wetness",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            UploadWetness();

            Material toolMaterial = FindToolMaterial(bucket);
            Seeds = HeldToolBuilder.CloneBucket<SeedPacketTool>(bucket, "Seed Packet", transform);
            Seeds.Garden = this;
            Seeds.BuildShape(toolMaterial);
            Can = HeldToolBuilder.CloneBucket<WateringCanTool>(bucket, "Watering Can", transform);
            Can.Garden = this;
            Can.BuildShape(toolMaterial);
            Sun = HeldToolBuilder.CloneBucket<SunTool>(bucket, "Sun", transform);
            Sun.Garden = this;
            Sun.BuildShape();

            if (!BuildMainMenuButton()) Debug.LogWarning("[GardeningMode] Couldn't add the Gardening button to the main menu");
            optionsMenu = UI_GardeningMenu.Build(this, menus);
        }

        private static Material FindToolMaterial(BucketTool bucket)
        {
            foreach (Renderer r in bucket.GetComponentsInChildren<Renderer>(true))
                if (r.sharedMaterial != null && r.name.StartsWith("BucketWall")) return r.sharedMaterial;
            foreach (Renderer r in bucket.GetComponentsInChildren<Renderer>(true))
                if (r.sharedMaterial != null) return r.sharedMaterial;
            return null;
        }

        // A copy of the Wind Simulation button, under it.
        private bool BuildMainMenuButton()
        {
            if (menuManager.UI_MainMenu == null) return false;
            Transform wind = FindDeep(menuManager.UI_MainMenu.transform, "WindSimulationBtn");
            if (wind == null) return false;
            GameObject copy = Instantiate(wind.gameObject, wind.parent, false);
            copy.name = "GardeningBtn";
            copy.transform.SetSiblingIndex(wind.GetSiblingIndex() + 1);
            foreach (Text text in copy.GetComponentsInChildren<Text>(true)) text.text = "Gardening";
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

        // The main menu's Gardening button.
        public void Open()
        {
            modeSelector.EnableMode(gameObject);
            if (optionsMenu != null) menuManager.OpenCustomMenu("Gardening", optionsMenu);
        }

        // ------ Running ------
        private void OnEnable()
        {
            Instance = this;
            SandboxVRCamera.ForceSandOnly = true;
            Shader.SetGlobalTexture("_SandWetTex", wetTexture);
            Shader.SetGlobalFloat("_SandWetAmount", 1f);
        }

        private void OnDisable()
        {
            SandboxVRCamera.ForceSandOnly = false;
            SandboxVRCamera.LightDirectionOverride = Vector3.zero;
            Shader.SetGlobalFloat("_SandWetAmount", 0f);
        }

        private void Update()
        {
            if (Sand == null || !Sand.Ready) return;
            Transform tray = vrCamera.Placement;
            Vector3 up = tray.up;
            Vector3 sunPos = Sun != null ? Sun.transform.position : tray.position + up;

            // The sand and plants are lit from the sun.
            float sunOverTray = SunExposure(tray.position + up * 0.05f);
            Shader.SetGlobalVector("_GardenSunPos", new Vector4(sunPos.x, sunPos.y, sunPos.z, Mathf.Lerp(0.35f, 1f, sunOverTray)));
            Shader.SetGlobalVector("_GardenUp", up);
            Vector3 toSun = sunPos - tray.position;
            // Kept a little above the horizon, so the sand never goes black.
            float elevation = Vector3.Dot(toSun.normalized, up);
            if (elevation < 0.15f) toSun = Vector3.ProjectOnPlane(toSun, up).normalized + up * 0.15f;
            SandboxVRCamera.LightDirectionOverride = SunLightsSand ? toSun.normalized : Vector3.zero;

            Vector2 size = vrCamera.SandpitSizeMetres();
            Matrix4x4 toUV = Matrix4x4.Translate(new Vector3(0.5f, 0f, 0.5f))
                             * Matrix4x4.Scale(new Vector3(1f / size.x, 1f, 1f / size.y))
                             * tray.worldToLocalMatrix;
            Shader.SetGlobalMatrix("_SandWetMatrix", toUV);

            tickTimer += Time.deltaTime;
            if (tickTimer < TickSeconds) return;
            float dt = Mathf.Min(tickTimer, 0.5f);
            tickTimer = 0;
            Tick(dt, sunPos, tray);
        }

        private void Tick(float dt, Vector3 sunPos, Transform tray)
        {
            // Drying: faster where the sun is.
            int n = MoistureResolution;
            Vector2 size = vrCamera.SandpitSizeMetres();
            float baseRate = dt / Mathf.Max(1f, DryingSeconds);
            Vector3 sunLocal = tray.InverseTransformPoint(sunPos);
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    int i = y * n + x;
                    if (moisture[i] <= 0f) continue;
                    // Cheap sun at the cell (its height ignored).
                    Vector3 cell = new Vector3(((x + 0.5f) / n - 0.5f) * size.x, 0.03f, ((y + 0.5f) / n - 0.5f) * size.y);
                    float sun = SunAt(sunLocal - cell);
                    moisture[i] = Mathf.Max(0f, moisture[i] - moisture[i] * baseRate * (1f + SunDrying * sun));
                    if (moisture[i] < 0.004f) moisture[i] = 0f;
                }
            }

            for (int k = plants.Count - 1; k >= 0; k--)
            {
                GardenPlant plant = plants[k];
                if (plant == null) { plants.RemoveAt(k); continue; }
                plant.Grow(dt, this, sunPos);
            }
            UploadWetness();
        }

        // 0..1 sun at a world point: full near the sun, none far away or with the sun below it.
        public float SunExposure(Vector3 world)
        {
            if (Sun == null || vrCamera == null || vrCamera.Placement == null) return 0f;
            return SunAt(vrCamera.Placement.InverseTransformPoint(Sun.transform.position) - vrCamera.Placement.InverseTransformPoint(world));
        }

        // From a point to the sun, in the tray's local space.
        private float SunAt(Vector3 toSunLocal)
        {
            float distance = toSunLocal.magnitude;
            if (distance < 1e-4f) return 1f;
            float elevation = toSunLocal.y / distance;
            float above = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.05f, 0.35f, elevation));
            float near = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(SunFullWithinMetres, SunReachMetres, distance));
            return above * near;
        }

        // ------ Water ------
        private bool CellOf(Vector2 uv, out int x, out int y)
        {
            x = Mathf.FloorToInt(uv.x * MoistureResolution);
            y = Mathf.FloorToInt(uv.y * MoistureResolution);
            return x >= 0 && y >= 0 && x < MoistureResolution && y < MoistureResolution;
        }

        public float MoistureAt(Vector2 uv)
        {
            int x, y;
            if (!CellOf(uv, out x, out y)) return 0f;
            return moisture[y * MoistureResolution + x];
        }

        // Takes up to `amount` of water from the cell under uv; returns how much it got.
        public float DrinkAt(Vector2 uv, float amount)
        {
            int x, y;
            if (!CellOf(uv, out x, out y)) return 0f;
            int i = y * MoistureResolution + x;
            float got = Mathf.Min(moisture[i], amount);
            moisture[i] -= got;
            return got;
        }

        // Water landing on the sand at `world`: wets a patch `radius` across by up to `amount` (1 = soaked) at
        // the middle.
        public void AddWater(Vector3 world, float radius, float amount)
        {
            if (vrCamera == null || moisture == null) return;
            float above;
            Vector2 uv = vrCamera.WorldToSandpit(world, out above);
            if (uv.x < 0 || uv.x > 1 || uv.y < 0 || uv.y > 1) return;
            Vector2 size = vrCamera.SandpitSizeMetres();
            int n = MoistureResolution;
            float cellMetres = size.x / n;
            int reach = Mathf.Max(1, Mathf.CeilToInt(radius / cellMetres));
            int cx, cy;
            CellOf(uv, out cx, out cy);
            for (int y = cy - reach; y <= cy + reach; y++)
            {
                if (y < 0 || y >= n) continue;
                for (int x = cx - reach; x <= cx + reach; x++)
                {
                    if (x < 0 || x >= n) continue;
                    float dx = ((x + 0.5f) / n - uv.x) * size.x, dy = ((y + 0.5f) / n - uv.y) * size.y;
                    float d = Mathf.Sqrt(dx * dx + dy * dy) / Mathf.Max(1e-4f, radius);
                    if (d >= 1f) continue;
                    int i = y * n + x;
                    moisture[i] = Mathf.Min(1f, moisture[i] + amount * (1f - d * d));
                }
            }
        }

        public void WaterEverything()
        {
            if (moisture == null) return;
            for (int i = 0; i < moisture.Length; i++) moisture[i] = 1f;
            UploadWetness();
        }

        public float MeanMoisture()
        {
            if (moisture == null) return 0f;
            float sum = 0;
            foreach (float m in moisture) sum += m;
            return sum / moisture.Length;
        }

        private void UploadWetness()
        {
            if (wetTexture == null) return;
            for (int i = 0; i < moisture.Length; i++) wetBytes[i] = (byte)Mathf.RoundToInt(Mathf.Clamp01(moisture[i] * 1.4f) * 255f);
            wetTexture.SetPixelData(wetBytes, 0);
            wetTexture.Apply(false, false);
        }

        // ------ Plants ------
        // A seed landing on the sand at `world` (on the surface). False if it didn't take (too crowded, off the
        // pit, too many plants).
        public bool TryPlantSeed(Vector3 world)
        {
            if (plants.Count >= MaxPlants || Sand == null || !Sand.Ready) return false;
            Vector2 uv;
            float above, surface;
            if (!Sand.Probe(world, out uv, out above, out surface, 100f)) return false;
            if (uv.x < 0.02f || uv.x > 0.98f || uv.y < 0.02f || uv.y > 0.98f) return false;
            Vector3 onSand = world + Sand.Up * (surface - above);
            foreach (GardenPlant p in plants)
                if (p != null && p.IsPlanted && (p.transform.position - onSand).sqrMagnitude < MinSpacingMetres * MinSpacingMetres)
                    return false;
            SpawnPlant(uv, PetalColours[Random.Range(0, PetalColours.Length)], 0f);
            return true;
        }

        public GardenPlant SpawnPlant(Vector2 uv, Color petal, float progress)
        {
            var go = new GameObject("Flower");
            go.layer = 2;   // Ignore Raycast: nothing else should hit it
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>();
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = PlantMaterial;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            var capsule = go.AddComponent<CapsuleCollider>();
            capsule.direction = 1;
            var plant = go.AddComponent<GardenPlant>();
            plant.Sand = Sand;
            plant.Hands = Hands;
            plant.Init(this, uv, petal, progress, Random.Range(0, 100000));
            plants.Add(plant);
            return plant;
        }

        public void Forget(GardenPlant plant)
        {
            plants.Remove(plant);
        }

        public void ClearGarden()
        {
            foreach (GardenPlant p in plants)
                if (p != null) Destroy(p.gameObject);
            plants.Clear();
            if (moisture != null) System.Array.Clear(moisture, 0, moisture.Length);
            UploadWetness();
            if (Seeds != null) Seeds.ClearFlying();
        }

        public void ResetTools()
        {
            if (Seeds != null) Seeds.Respawn();
            if (Can != null) Can.Respawn();
            if (Sun != null) Sun.ResetPlace();
        }

        public void SetGrowthSpeed(float speed)
        {
            GrowthSpeed = Mathf.Clamp(speed, 0.25f, 4f);
            PlayerPrefs.SetFloat(GrowthSpeedKey, GrowthSpeed);
            PlayerPrefs.Save();
        }

        public void SetSunLightsSand(bool on)
        {
            SunLightsSand = on;
            PlayerPrefs.SetInt(SunLightsSandKey, on ? 1 : 0);
            PlayerPrefs.Save();
        }
    }
}
