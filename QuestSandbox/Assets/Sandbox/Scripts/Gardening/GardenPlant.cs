//
//  GardenPlant.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using UnityEngine;

namespace ARSandbox.Gardening
{
    // One flower in the garden, from seed to bloom. It is a HeldTool whose "resting place" is where it's planted:
    // while planted it stands on the sand there (rising and sinking with it) and grows; pinch it or close a hand
    // round it to pull it up, then throw it (it lands and tumbles like the tools) or set it down upright on the
    // sand to replant it. Dig the sand away from round its roots (trowel, hands) and it pops loose.
    //
    // Growth (GardeningMode ticks it): it drinks from the wet sand under it into its own Water store, which it
    // uses up as it grows (faster in strong sun). It moves through the stages at a rate set by its water and the
    // sun on it; a seed needs only water to sprout. Dry: droops, then browns (recovers when watered). Little sun
    // while growing: taller, thinner and paler, with a smaller flower. It leans towards the sun.
    public class GardenPlant : HeldTool
    {
        public const int StageSeed = 0, StageSprout = 1, StageSeedling = 2, StageYoung = 3, StageBud = 4, StageFlower = 5;
        public static readonly string[] StageNames = { "seed", "sprout", "seedling", "young plant", "bud", "flower" };

        // 0..5 (see PlantLook.Progress).
        public float Progress;
        // Water inside the plant, 0..1.
        public float Water = 0.1f;
        public float Health = 1f;
        public float Droop;
        // Sun it has grown in lately (0..1).
        public float SunAverage = 0.6f;
        public float LastSun;
        public Color Petal;
        // Roots hold until the sand drops to this far below where it was planted (metres).
        public float RootDepthMetres = 0.012f;

        // Doesn't grow, drink or droop (for checks that show each stage side by side).
        public bool Frozen;

        public bool IsPlanted { get { return IsDocked; } }
        public int Stage { get { return Mathf.Clamp(Mathf.FloorToInt(Progress), 0, StageFlower); } }
        public string StageName { get { return StageNames[Stage]; } }
        public int Uprootings { get; private set; }

        private GardeningMode garden;
        private Vector2 uv;
        private float rootBottom;   // tray metres above the bed
        private bool rootKnown;
        private int seed;
        private float yaw;
        private Vector2 lean;
        private Mesh mesh;
        private int builtKey = int.MinValue;
        private CapsuleCollider capsule;
        private float builtHeight = -1f;

        private static int rebuildFrame = -1, rebuildsThisFrame;
        private const int MaxRebuildsPerFrame = 6;

        public void Init(GardeningMode garden, Vector2 uv, Color petal, float progress, int seed)
        {
            this.garden = garden;
            this.uv = uv;
            this.seed = seed;
            Petal = petal;
            Progress = progress;
            yaw = seed % 360;
            mesh = new Mesh { name = "Flower" };
            mesh.MarkDynamic();
            GetComponent<MeshFilter>().sharedMesh = mesh;
            capsule = GetComponent<CapsuleCollider>();

            PinchGrab = true;
            PinchGrabDistance = 0.025f;
            FistGrab = true;
            FistGrabDistance = 0.05f;
            RayGrab = false;   // pulling one up by pointing from afar would happen too easily by accident
            MassKg = 0.05f;
            Bounce = 0.1f;
            Friction = 0.9f;
            RedockDistanceMetres = 0f;
            DockEuler = new Vector3(0f, yaw, 0f);
            PlaceAt(uv, true);
            Rebuild(true);
            GripColliders = new Collider[] { capsule };
            Transform tray = Tray;
            if (tray != null)
                transform.SetPositionAndRotation(tray.TransformPoint(DockPosition), tray.rotation * Quaternion.Euler(DockEuler));
        }

        private void OnDestroy()
        {
            if (garden != null) garden.Forget(this);
            if (mesh != null) Destroy(mesh);
        }

        // Stands it on the sand at uv (tray-local DockPosition).
        private bool PlaceAt(Vector2 at, bool newRoots)
        {
            if (Sand == null || !Sand.Ready) return false;
            SandboxVRCamera cam = Sand.SandboxVRCamera;
            Vector2 size = cam.SandpitSizeMetres();
            float surface = cam.HeightToMetres(Sand.DepthSource.GetHeight(at));
            if (newRoots || !rootKnown)
            {
                rootBottom = surface - RootDepthMetres;
                rootKnown = true;
            }
            DockPosition = new Vector3((at.x - 0.5f) * size.x, surface - 0.001f, (at.y - 0.5f) * size.y);
            return true;
        }

        protected override void ToolUpdate()
        {
            if (Sand == null || !Sand.Ready) return;
            if (IsPlanted)
            {
                float surface = Sand.SandboxVRCamera.HeightToMetres(Sand.DepthSource.GetHeight(uv));
                if (!rootKnown) PlaceAt(uv, true);
                // Sand piled on deepens the roots (up to twice their depth); sand dug away below them frees it.
                rootBottom = Mathf.Max(rootBottom, surface - RootDepthMetres * 2f);
                if (surface < rootBottom + 0.001f)
                {
                    Uproot(Sand.Up * Random.Range(0.35f, 0.7f) + Random.insideUnitSphere * 0.15f);
                }
                else
                {
                    PlaceAt(uv, false);
                }
            }
            Rebuild(false);
        }

        // Knocked loose (dug up): flies from where it stands.
        public void Uproot(Vector3 velocity)
        {
            if (!IsPlanted) return;
            Uprootings++;
            rootKnown = false;
            Free(velocity, Random.insideUnitSphere * 4f);
        }

        // Pulled up by hand: nothing to do (HeldTool lifts it); it just isn't planted any more.
        protected override bool DockOnRelease(Transform tray, Vector3 velocity)
        {
            // Set down gently, upright, with its foot at or just in the sand: planted there.
            if (Sand == null || !Sand.Ready || velocity.magnitude > 0.8f) return false;
            if (Vector3.Dot(transform.up, Sand.Up) < 0.5f) return false;
            Vector2 at;
            float above, surface;
            if (!Sand.Probe(transform.position, out at, out above, out surface, 0.05f)) return false;
            if (above - surface > 0.035f) return false;
            if (at.x < 0.01f || at.x > 0.99f || at.y < 0.01f || at.y > 0.99f) return false;
            uv = at;
            Vector3 forward = Vector3.ProjectOnPlane(transform.forward, Sand.Up);
            if (forward.sqrMagnitude > 1e-4f)
                yaw = (Quaternion.Inverse(tray.rotation) * Quaternion.LookRotation(forward, Sand.Up)).eulerAngles.y;
            DockEuler = new Vector3(0f, yaw, 0f);
            PlaceAt(uv, true);
            return true;
        }

        // Off the tray: gone.
        protected override void OnOutOfReach()
        {
            Destroy(gameObject);
        }

        // Planted at uv now (for scripted checks).
        public void DebugReplant(Vector2 at)
        {
            uv = at;
            PlaceAt(uv, true);
            Dock();
        }

        public Vector2 UV { get { return uv; } }

        // ------ Growing (called by GardeningMode a few times a second) ------
        public void Grow(float dt, GardeningMode garden, Vector3 sunWorld)
        {
            if (Frozen) return;
            float speed = garden.GrowthSpeed;
            float sun;
            if (IsPlanted)
            {
                // Drink from the sand.
                float want = Mathf.Max(0f, 1f - Water) * 0.5f * dt * speed;
                Water += garden.DrinkAt(uv, want * 0.4f) * 2.5f;   // a little ground water goes a long way
                Vector3 top = transform.position + Sand.Up * Mathf.Max(0.01f, GardenPlantMesh.Height(Look()) * 0.8f);
                sun = garden.SunExposure(top);
            }
            else sun = 0f;
            LastSun = sun;

            // Use water: seeds barely, growing plants more, more in strong sun; out of the ground, fast.
            float use = Progress < 1f ? 1f / 200f : (1f / 45f) * (0.6f + 0.8f * sun);
            if (!IsPlanted) use = 1f / 20f;
            Water = Mathf.Clamp01(Water - use * dt * speed);

            float wet = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.05f, 0.35f, Water));
            if (IsPlanted && Progress < StageFlower && Health > 0.15f)
            {
                // Seeds sprout in the dark; after that growth needs sun.
                float sunFactor = Progress < 1f ? 1f : 0.1f + 0.9f * sun;
                Progress = Mathf.Min(StageFlower, Progress + wet * sunFactor * Health * dt * speed / Mathf.Max(0.5f, StageSeconds));
            }
            if (Progress >= 1f && IsPlanted)
            {
                float k = 1f - Mathf.Exp(-dt * speed / 15f);
                SunAverage = Mathf.Lerp(SunAverage, sun, k);
            }

            // Thirst: droops first, then browns; both come back with water.
            float targetDroop = Progress < 1f ? 0f : 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.02f, 0.15f, Water));
            Droop = Mathf.MoveTowards(Droop, targetDroop, dt * speed * (targetDroop > Droop ? 0.12f : 0.3f));
            if (Progress >= 1f)
            {
                if (Water < 0.02f && Droop > 0.8f) Health = Mathf.Max(0f, Health - dt * speed * 0.03f);
                else if (Water > 0.15f) Health = Mathf.Min(1f, Health + dt * speed * 0.05f);
            }

            // Lean towards the sun (more when starved of it), in the plant's own frame.
            if (IsPlanted && garden.Sun != null)
            {
                Vector3 to = transform.InverseTransformDirection(garden.Sun.transform.position - transform.position);
                Vector2 flat = new Vector2(to.x, to.z);
                float strength = (0.35f + 0.65f * Leggy) * Mathf.Clamp01(flat.magnitude / Mathf.Max(0.01f, to.magnitude)) * (sun > 0.02f ? 1f : 0f);
                Vector2 target = flat.sqrMagnitude > 1e-6f ? flat.normalized * strength : Vector2.zero;
                lean = Vector2.Lerp(lean, target, 1f - Mathf.Exp(-dt * 0.5f * speed));
            }
        }

        private float StageSeconds { get { return garden != null ? garden.StageSeconds : 10f; } }
        public float Leggy { get { return 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.12f, 0.55f, SunAverage)); } }

        public PlantLook Look()
        {
            return new PlantLook
            {
                Progress = Progress,
                Droop = Droop,
                Lean = lean,
                Health = Health,
                Leggy = Progress >= 1f ? Leggy : 0f,
                Petal = Petal,
                Seed = seed,
            };
        }

        // Rebuilds the mesh (and the grip) when the look has changed enough to show; a few flowers a frame at most.
        private void Rebuild(bool force)
        {
            if (mesh == null) return;
            PlantLook look = Look();
            int key = look.Key();
            if (!force && key == builtKey) return;
            if (!force)
            {
                if (rebuildFrame != Time.frameCount) { rebuildFrame = Time.frameCount; rebuildsThisFrame = 0; }
                if (rebuildsThisFrame >= MaxRebuildsPerFrame) return;
                rebuildsThisFrame++;
            }
            builtKey = key;
            GardenPlantMesh.Build(mesh, look);
            float height = GardenPlantMesh.Height(look);
            if (capsule != null && Mathf.Abs(height - builtHeight) > 0.004f)
            {
                builtHeight = height;
                capsule.radius = Progress < 1f ? 0.008f : 0.012f;
                capsule.height = Mathf.Max(capsule.radius * 2f, height + 0.01f);
                capsule.center = new Vector3(0f, Mathf.Max(capsule.radius, height * 0.5f), 0f);
                if (!IsPlanted) RefreshContactPoints();
            }
        }

        // Lying down: a capsule round the stem (a seed: its bounds).
        protected override Vector3[] BuildContactPoints()
        {
            if (Progress < 1f) return base.BuildContactPoints();
            return CapsuleContactPoints(0.7f, 4, 6);
        }
    }
}
