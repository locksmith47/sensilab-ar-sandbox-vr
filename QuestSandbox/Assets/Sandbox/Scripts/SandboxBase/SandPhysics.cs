//
//  SandPhysics.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using System.Collections.Generic;
using UnityEngine;

namespace ARSandbox
{
    // Sand that leaves the height map and comes back to it: what a hand or the spade carries, and clumps
    // flying through the air after a throw or a pour, which land back on the sand. Also converts metres and
    // litres into DepthSource units, so hands and the spade move sand around without making or losing any
    // (except sand thrown out of the tray, which is gone).
    public class SandPhysics : MonoBehaviour
    {
        public SandboxVRCamera SandboxVRCamera;
        public DepthSource DepthSource;
        // Material for carried and flying sand. Saved as an asset by VRSetup so its shader is in builds.
        public Material ClumpMaterial;
        public Color SandColour = new Color(0.86f, 0.74f, 0.52f);
        // Carried and flying sand use the tray's sand texture (Resources/SandLook/SandAlbedo), repeated this many
        // times around each lump.
        public Vector2 ClumpTextureTiling = new Vector2(1.5f, 0.75f);
        private bool clumpMaterialReady;

        [Header("Sand")]
        // Steepest slope sand settles to once it slides (after being dug, dropped or pushed). Renamed from
        // AngleOfReposeDegrees so scenes saved with the old 35 pick up the new default.
        [Range(10, 70)] public float ReposeAngleDegrees = 40f;
        // Inertia: sand that hasn't been disturbed holds until its slope is steeper than the repose angle by this
        // share of it (in height step), so slopes near the limit stay put instead of always creeping down. Sand
        // that is moving (dug, dropped on, or hit by a slide) settles all the way to the repose angle.
        [Range(0, 1)] public float SlumpInertia = 0.3f;
        // Each spot's limit varies by up to this share either way, so settled sand isn't perfectly even.
        [Range(0, 0.5f)] public float SlumpVariability = 0.15f;
        public int RelaxIterations = 3;
        // No sliding at all (set while a real place is loaded): dug and piled sand keeps exactly the shape it's
        // given, since the slump to the angle of repose read as smoothing on real terrain.
        public static bool FreezeSlopes;
        // Steep sand anywhere (spires from pinching, steep pours) slowly slumps to the angle of repose: one pass
        // over this many rows of the height map each frame, so the whole map is covered every few frames.
        public bool SlumpEverywhere = true;
        public int SlumpRowsPerFrame = 64;
        private int slumpRow;

        [Header("Flying sand")]
        // Size of each clump a throw or pour breaks into.
        public float ClumpLitres = 0.008f;
        public int MaxClumps = 300;
        public float DragPerSecond = 0.3f;
        // The tray walls reach this far above the sand bed; clumps hitting them from inside fall back in.
        public float WallTopMetres = 0.2f;
        // Clumps that miss the tray are removed once they fall this far below the sand bed, or after this long.
        public float LostBelowBedMetres = 1.5f;
        public float MaxLifetimeSeconds = 6f;

        [Header("Spilling over a pusher")]
        // Sand pushed along (by a hand or the trowel) piles up ahead; where the pile ahead is already higher than
        // the top of the pusher by more than this, the sand spills over as flying clumps instead of building a
        // tall wall.
        public float SpillAboveMetres = 0.015f;
        // Spilled sand leaves from the crest of the pile ahead (searched up to SpillSearchMetres ahead) and is
        // scattered in a fan: SpillForwardMetres past the crest and SpillSideMetres to either side, so it spreads
        // out like sand tumbling off a blade instead of stacking back up in front of it.
        public float SpillSearchMetres = 0.25f;
        public Vector2 SpillForwardMetres = new Vector2(0.03f, 0.16f);
        public Vector2 SpillSideMetres = new Vector2(0.04f, 0.14f);
        // How high above the crest the lob rises, and how wide each spilled clump spreads when it lands.
        public float SpillArcMetres = 0.04f;
        public float SpillLandRadiusMetres = 0.03f;
        // Spilled sand flies in fewer, bigger lots than thrown sand (so a push doesn't fill the air), drawn
        // smaller than their true volume; each still lands with all of its sand.
        public float SpillClumpLitres = 0.024f;
        [Range(0.2f, 1f)] public float SpillVisualScale = 0.5f;
        private float spillUnits;
        private Vector3 spillPosition, spillDir;

        // Clumps in the air right now.
        public int FlyingClumps { get { return clumps.Count; } }
        // Sand spilled over pushers so far (litres), for checking.
        public float SpilledLitres { get; private set; }
        // Thrown sand lands as this many times its volume, so a throw makes a bigger splash (and makes up for
        // sand lost while digging). Poured sand lands as it is.
        public float ThrownLandingScale = 1.5f;

        private class Clump
        {
            public Vector3 Position, Velocity;
            public float Units, Age;
            public float LandingScale = 1f;
            public float LandingRadius;
            public Transform Visual;
        }
        private readonly List<Clump> clumps = new List<Clump>();
        private readonly Stack<Transform> pool = new Stack<Transform>();
        private Transform visualRoot;

        public bool Ready
        {
            get
            {
                return SandboxVRCamera != null && SandboxVRCamera.Placement != null && SandboxVRCamera.Sandbox != null
                       && DepthSource != null && DepthSource.StreamStarted();
            }
        }

        // ------ Units ------
        // Metres (in the tray's local space) per DepthSource height unit.
        public float MetresPerUnit { get { return Mathf.Max(1e-6f, SandboxVRCamera.HeightToMetres(1)); } }
        public float PixelMetres { get { return SandboxVRCamera.SandpitSizeMetres().x / DepthSource.GetFrameSize().x; } }
        public float UnitsPerLitre { get { return 0.001f / (PixelMetres * PixelMetres * MetresPerUnit); } }
        public float MaxStep01
        {
            get { return Mathf.Tan(ReposeAngleDegrees * Mathf.Deg2Rad) * PixelMetres / MetresPerUnit; }
        }
        public Vector3 Up { get { return SandboxVRCamera.Placement.up; } }

        // Sphere radius (world metres, ignoring tray scale) of a lump of sand.
        public float RadiusForUnits(float units)
        {
            float cubicMetres = Mathf.Max(0, units) / UnitsPerLitre * 0.001f;
            return Mathf.Pow(cubicMetres * 3f / (4f * Mathf.PI), 1f / 3f);
        }

        // World point -> uv in the pit, height above the bed and the sand surface height there (tray metres).
        // True when the point is over the sand and not below the bed.
        public bool Probe(Vector3 world, out Vector2 uv, out float aboveBed, out float surface, float belowBedTolerance = 0.02f)
        {
            uv = SandboxVRCamera.WorldToSandpit(world, out aboveBed);
            surface = 0;
            if (uv.x < 0 || uv.x > 1 || uv.y < 0 || uv.y > 1 || aboveBed < -belowBedTolerance) return false;
            surface = SandboxVRCamera.HeightToMetres(DepthSource.GetHeight(uv));
            return true;
        }

        // ------ Moving sand on the surface ------
        // Push a ball of radius `radius` (metres) centred at `world` into the sand: sand inside the ball is
        // removed, at most maxStepMetres deep per call. Returns the volume removed (DepthSource units).
        public float CarveAt(Vector3 world, float radius, float maxStepMetres, bool relax = true)
        {
            Vector2 uv;
            float above, surface;
            if (!Probe(world, out uv, out above, out surface)) return 0;
            if (above - radius >= surface) return 0;
            float mpu = MetresPerUnit;
            float removed = DepthSource.Carve(uv, radius / SandboxVRCamera.SandpitSizeMetres().x,
                (above - radius) / mpu, radius / mpu, Mathf.Max(0.0001f, maxStepMetres / mpu));
            if (removed > 0 && relax) Relax(uv, radius * 1.5f);
            return removed;
        }

        // Put `units` of sand down beside a dig at `world`: ahead of moveDir if moving, otherwise in a rim
        // around it.
        // pushSpeed: how fast the pusher moves (m/s); kept for callers, spilled sand is now aimed past the pile.
        public void PushAside(Vector3 world, float radius, float units, Vector3 moveDir, bool relax = true, float pushSpeed = 0)
        {
            if (units <= 0) return;
            if (moveDir.sqrMagnitude > 0.01f)
            {
                Vector3 dir = moveDir.normalized;
                Vector3 ahead = world + dir * radius * 1.8f;
                // Already piled higher than the pusher ahead: the share above it goes over the top.
                Vector2 uv;
                float aheadAbove, aheadSurface, pusherAbove;
                SandboxVRCamera.WorldToSandpit(world, out pusherAbove);
                if (Probe(ahead, out uv, out aheadAbove, out aheadSurface))
                {
                    // Measured from the top of the pushing ball (a finger or the palm is partly in the sand).
                    float over = aheadSurface - (pusherAbove + radius + SpillAboveMetres);
                    if (over > 0)
                    {
                        float share = Mathf.Clamp01(over / Mathf.Max(0.005f, radius));
                        float spill = units * share;
                        units -= spill;
                        Vector3 flat;
                        Vector3 crest = FindCrest(ahead, aheadAbove, aheadSurface, dir, out flat);
                        Spill(crest, flat, spill);
                    }
                }
                if (units > 0) DepositAt(ahead, radius * 1.5f, units, 0, relax);
            }
            else
            {
                DepositAt(world, radius * 2.2f, units, radius * 0.9f, relax);
            }
        }

        // The top of the pile ahead of `ahead` along `dir` (its surface point), and dir flattened to the tray.
        private Vector3 FindCrest(Vector3 ahead, float aheadAbove, float aheadSurface, Vector3 dir, out Vector3 flat)
        {
            Vector3 up = Up;
            flat = Vector3.ProjectOnPlane(dir, up);
            flat = flat.sqrMagnitude > 1e-6f ? flat.normalized : dir;
            Vector3 crest = ahead + up * (aheadSurface - aheadAbove);
            float crestSurface = aheadSurface;
            Vector2 uv;
            float above, surface;
            for (float d = 0.01f; d <= SpillSearchMetres; d += 0.01f)
            {
                Vector3 p = ahead + flat * d;
                if (!Probe(p, out uv, out above, out surface, 100f)) break;
                if (surface >= crestSurface)
                {
                    crest = p + up * (surface - above);
                    crestSurface = surface;
                }
                else if (surface < crestSurface - 0.02f) break;
            }
            return crest;
        }

        // A ballistic lob from `start` that lands on the sand surface at (or above) `target`, rising SpillArcMetres
        // above the higher of the two.
        private Vector3 LobTo(Vector3 start, Vector3 target)
        {
            Vector3 up = Up;
            Vector2 uv;
            float above, surface;
            if (Probe(target, out uv, out above, out surface, 100f)) target += up * (surface - above);
            float g = Mathf.Max(0.1f, Physics.gravity.magnitude);
            float dy = Vector3.Dot(target - start, up);
            float h = SpillArcMetres + Mathf.Max(0, dy);
            float vy = Mathf.Sqrt(2f * g * h);
            float flight = vy / g + Mathf.Sqrt(2f * Mathf.Max(0, h - dy) / g);
            Vector3 across = Vector3.ProjectOnPlane(target - start, up);
            float dragFix = 1f + DragPerSecond * flight * 0.5f;
            return across / Mathf.Max(0.05f, flight) * dragFix + up * vy;
        }

        // Drop `units` of sand onto the surface under `world`. Sand off the edge of the pit is lost.
        public void DepositAt(Vector3 world, float radius, float units, float innerRadius, bool relax = true)
        {
            float above;
            Vector2 uv = SandboxVRCamera.WorldToSandpit(world, out above);
            if (uv.x < 0 || uv.x > 1 || uv.y < 0 || uv.y > 1) return;
            float width = SandboxVRCamera.SandpitSizeMetres().x;
            DepthSource.Deposit(uv, radius / width, units, innerRadius / width);
            if (relax) Relax(uv, radius);
        }

        // Comb the sand with a rake whose tine row went from `fromMid` to `toMid` (world, middle of the row), with
        // its first and last tine tips now at firstTip / lastTip: grooves under the tines, ridges between, the
        // groove-to-ridge wave `amplitude` metres either side of the sand just ahead (see DepthSource.Comb).
        public bool CombAt(Vector3 fromMid, Vector3 toMid, Vector3 firstTip, Vector3 lastTip, float spacing, float amplitude,
                           float ahead, float touch, float maxStep)
        {
            if (!Ready) return false;
            float aFrom, aTo, aFirst, aLast;
            Vector2 from = SandboxVRCamera.WorldToSandpit(fromMid, out aFrom);
            Vector2 to = SandboxVRCamera.WorldToSandpit(toMid, out aTo);
            Vector2 first = SandboxVRCamera.WorldToSandpit(firstTip, out aFirst);
            Vector2 last = SandboxVRCamera.WorldToSandpit(lastTip, out aLast);
            float width = SandboxVRCamera.SandpitSizeMetres().x;
            float mpu = MetresPerUnit;
            float rowHalf = Vector3.Distance(firstTip, lastTip) * 0.5f;
            return DepthSource.Comb(from, to, last - first, (rowHalf + spacing * 0.5f) / width, -rowHalf / width, spacing / width,
                                    ahead / width, amplitude / mpu, aFirst / mpu, aLast / mpu, touch / mpu, Mathf.Max(1e-4f, maxStep / mpu));
        }

        // Let the sand around `world` slide down to the angle of repose (after edits made with relax: false).
        public void RelaxAround(Vector3 world, float radiusMetres)
        {
            float above;
            Vector2 uv = SandboxVRCamera.WorldToSandpit(world, out above);
            Relax(uv, radiusMetres);
        }

        private void Relax(Vector2 uv, float radiusMetres)
        {
            if (FreezeSlopes) return;
            DepthSource.Relax(uv, radiusMetres / SandboxVRCamera.SandpitSizeMetres().x, MaxStep01, RelaxIterations);
        }

        // ------ Flying sand ------
        // Break `units` of sand into clumps leaving `origin` at about `velocity`.
        public void Release(Vector3 origin, Vector3 velocity, float units, float clumpLitres = 0, float landingScale = 1f)
        {
            if (units <= 0 || !Ready) return;
            float clumpUnits = Mathf.Max(1f, (clumpLitres > 0 ? clumpLitres : ClumpLitres) * UnitsPerLitre);
            int count = Mathf.Clamp(Mathf.CeilToInt(units / clumpUnits), 1, 40);
            float each = units / count;
            float spread = 0.08f + 0.12f * velocity.magnitude;
            for (int i = 0; i < count; i++)
            {
                Vector3 v = velocity * Random.Range(0.85f, 1.05f) + Random.insideUnitSphere * spread;
                Launch(origin + Random.insideUnitSphere * 0.015f, v, each, landingScale);
            }
        }

        // Gathers spilled sand from many contact points into clumps of ClumpLitres (so a hand's ~30 contact points
        // don't each launch a speck), launching each as soon as it's full.
        private void Spill(Vector3 crest, Vector3 flatDir, float units)
        {
            if (units <= 0) return;
            float total = spillUnits + units;
            spillPosition = Vector3.Lerp(spillPosition, crest, units / total);
            spillDir = Vector3.Lerp(spillDir, flatDir, units / total);
            spillUnits = total;
            SpilledLitres += units / UnitsPerLitre;
            float clumpUnits = Mathf.Max(1f, SpillClumpLitres * UnitsPerLitre);
            if (spillUnits < clumpUnits) return;
            Vector3 forward = spillDir.sqrMagnitude > 1e-6f ? spillDir.normalized : Vector3.ProjectOnPlane(Vector3.forward, Up).normalized;
            Vector3 side = Vector3.Cross(Up, forward).normalized;
            float sideSign = Random.value < 0.5f ? -1f : 1f;
            Vector3 start = spillPosition + Up * 0.01f;
            Vector3 target = spillPosition
                + forward * Random.Range(SpillForwardMetres.x, SpillForwardMetres.y)
                + side * sideSign * Random.Range(SpillSideMetres.x, SpillSideMetres.y);
            Launch(start, LobTo(start, target), spillUnits, 1f, SpillLandRadiusMetres, SpillVisualScale);
            spillUnits = 0;
        }

        public void Launch(Vector3 position, Vector3 velocity, float units, float landingScale = 1f, float landingRadius = 0, float visualScale = 1f)
        {
            if (units <= 0) return;
            if (clumps.Count >= MaxClumps)
            {
                // Too much in the air: put this one straight down where it is.
                DepositAt(position, Mathf.Max(0.015f, RadiusForUnits(units) * 2f), units, 0);
                return;
            }
            var clump = new Clump { Position = position, Velocity = velocity, Units = units, LandingScale = landingScale, LandingRadius = landingRadius, Visual = TakeVisual() };
            float r = RadiusForUnits(units);
            clump.Visual.localScale = Vector3.one * (2f * r * visualScale);
            clump.Visual.position = position;
            clump.Visual.gameObject.SetActive(true);
            clumps.Add(clump);
        }

        private void Update()
        {
            if (Ready)
            {
                // On the GPU, DepthSource slumps the whole map every frame after an edit; on the CPU, a band here.
                DepthSource.SlumpMaxStep01 = SlumpEverywhere && !FreezeSlopes ? MaxStep01 : 0;
                DepthSource.SlumpInertia = SlumpInertia;
                DepthSource.SlumpVariability = SlumpVariability;
                if (SlumpEverywhere && !FreezeSlopes && !DepthSource.GpuSlump) Slump();
            }
            if (clumps.Count == 0) return;
            if (!Ready)
            {
                for (int i = clumps.Count - 1; i >= 0; i--) RemoveClump(i);
                return;
            }
            float dt = Time.deltaTime;
            Vector3 gravity = Physics.gravity;
            float drag = Mathf.Exp(-DragPerSecond * dt);
            for (int i = clumps.Count - 1; i >= 0; i--)
            {
                Clump c = clumps[i];
                float prevAbove;
                Vector2 prevUv = SandboxVRCamera.WorldToSandpit(c.Position, out prevAbove);
                bool wasInPit = InPit(prevUv);

                c.Velocity = (c.Velocity + gravity * dt) * drag;
                Vector3 next = c.Position + c.Velocity * dt;
                c.Age += dt;

                float above;
                Vector2 uv = SandboxVRCamera.WorldToSandpit(next, out above);
                if (wasInPit && !InPit(uv) && above < WallTopMetres)
                {
                    // Hit a wall from the inside: stop sideways and slide down it.
                    Vector3 up = Up;
                    Vector3 vertical = Vector3.Project(c.Velocity, up);
                    c.Velocity = vertical - (c.Velocity - vertical) * 0.15f;
                    next = c.Position + vertical * dt;
                    uv = SandboxVRCamera.WorldToSandpit(next, out above);
                }
                c.Position = next;

                if (InPit(uv) && above >= -0.05f)
                {
                    float surface = SandboxVRCamera.HeightToMetres(DepthSource.GetHeight(uv));
                    if (above <= surface)
                    {
                        float r = RadiusForUnits(c.Units);
                        Vector3 landing = next + Up * (surface - above);
                        DepositAt(landing, Mathf.Max(Mathf.Max(0.015f, c.LandingRadius), r * 2f), c.Units * c.LandingScale, 0);
                        RemoveClump(i);
                        continue;
                    }
                }
                if (above < -LostBelowBedMetres || c.Age > MaxLifetimeSeconds)
                {
                    RemoveClump(i);
                    continue;
                }
                c.Visual.position = next;
            }
        }

        private void Slump()
        {
            int rows = DepthSource.GetFrameSize().y;
            int count = Mathf.Clamp(SlumpRowsPerFrame, 1, rows);
            if (slumpRow >= rows) slumpRow = 0;
            DepthSource.RelaxRows(slumpRow, slumpRow + count, MaxStep01);
            slumpRow += count;
        }

        private static bool InPit(Vector2 uv)
        {
            return uv.x >= 0 && uv.x <= 1 && uv.y >= 0 && uv.y <= 1;
        }

        private void RemoveClump(int i)
        {
            ReturnVisual(clumps[i].Visual);
            clumps.RemoveAt(i);
        }

        // ------ Visuals ------
        // A sand-coloured sphere with no collider; callers position and scale it.
        public Transform TakeVisual()
        {
            if (pool.Count > 0) return pool.Pop();
            if (visualRoot == null) visualRoot = new GameObject("Flying Sand").transform;
            PrepareClumpMaterial();
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = "Sand";
            Destroy(go.GetComponent<Collider>());
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = ClumpMaterial;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            go.transform.SetParent(visualRoot, false);
            go.SetActive(false);
            return go.transform;
        }

        // A copy of ClumpMaterial (so the saved asset isn't changed in the editor) with the sand texture on it.
        private void PrepareClumpMaterial()
        {
            if (clumpMaterialReady) return;
            clumpMaterialReady = true;
            ClumpMaterial = ClumpMaterial != null ? new Material(ClumpMaterial) : new Material(Shader.Find("Standard"));
            ClumpMaterial.name = "Sand Clump (textured)";
            ClumpMaterial.enableInstancing = true;   // many clumps fly at once: batch them into few draws
            var texture = Resources.Load<Texture2D>("SandLook/SandAlbedo");
            if (texture != null)
            {
                ClumpMaterial.mainTexture = texture;
                ClumpMaterial.mainTextureScale = ClumpTextureTiling;
                // The texture is already sand coloured; match the tray's sand tint.
                ClumpMaterial.color = SandboxVRCamera != null ? SandboxVRCamera.SandTint : Color.white;
            }
            else
            {
                ClumpMaterial.color = SandColour;
            }
            if (ClumpMaterial.HasProperty("_Glossiness")) ClumpMaterial.SetFloat("_Glossiness", 0.05f);
        }

        public void ReturnVisual(Transform visual)
        {
            if (visual == null) return;
            visual.gameObject.SetActive(false);
            pool.Push(visual);
        }
    }

    // Sand held in a hand or on the spade: shows it as a mound, pours it out when tipped over, and throws it
    // when flicked fast.
    public class SandLoad
    {
        public float Units;
        public float CapacityUnits;
        public Vector3 Velocity { get; private set; }
        public float Speed { get { return Velocity.magnitude; } }

        private Transform visual;
        private Vector3 lastPosition;
        private bool hasLast;
        private bool throwArmed;
        private float throwArmedAt;
        private Vector3 peakVelocity;
        private float pouring;

        public float Space { get { return Mathf.Max(0, CapacityUnits - Units); } }

        // Follow the holder, to know how fast it is moving (smoothed over a few frames).
        public void Track(Vector3 position)
        {
            float dt = Time.deltaTime;
            if (hasLast && dt > 0)
            {
                Vector3 raw = (position - lastPosition) / dt;
                Velocity = Vector3.Lerp(Velocity, raw, 1f - Mathf.Exp(-25f * dt));
            }
            else
            {
                Velocity = Vector3.zero;
            }
            lastPosition = position;
            hasLast = true;
        }

        public void LoseTracking()
        {
            hasLast = false;
            Velocity = Vector3.zero;
        }

        // Take up to `units`; returns what didn't fit.
        public float Add(float units)
        {
            float take = Mathf.Min(units, Space);
            Units += take;
            return units - take;
        }

        // origin: where the sand sits. loadUp: the direction the sand's side of the holder faces (palm normal,
        // blade face). pourBelow: the sand starts pouring once loadUp·up drops below this. pourSeconds: how long a
        // full load takes to pour out when upside down. maxWidth: the widest the mound is drawn.
        public void Update(SandPhysics sand, Vector3 origin, Vector3 loadUp, float pourBelow, float pourSeconds,
                           float throwSpeed, float maxWidth)
        {
            if (Units <= 0.5f)
            {
                if (Units > 0) sand.Release(origin, Velocity, Units);
                Units = 0;
                throwArmed = false;
                HideVisual(sand);
                return;
            }

            // Throw: once the holder moves faster than throwSpeed, let go at the fastest point of the swing.
            float speed = Speed;
            if (!throwArmed && speed > throwSpeed)
            {
                throwArmed = true;
                throwArmedAt = Time.time;
                peakVelocity = Velocity;
            }
            if (throwArmed)
            {
                if (speed > peakVelocity.magnitude) peakVelocity = Velocity;
                if (speed < peakVelocity.magnitude * 0.8f || Time.time - throwArmedAt > 0.25f)
                {
                    sand.Release(origin + loadUp * 0.02f, peakVelocity, Units, 0, sand.ThrownLandingScale);
                    Units = 0;
                    throwArmed = false;
                    HideVisual(sand);
                    return;
                }
            }

            // Pour: tipped past pourBelow, faster the further it's tipped.
            float tilt = Vector3.Dot(loadUp, sand.Up);
            if (tilt < pourBelow)
            {
                float rate = (pourBelow - tilt) / (pourBelow + 1f) / Mathf.Max(0.05f, pourSeconds);
                float amount = Mathf.Min(Units, CapacityUnits * rate * Time.deltaTime);
                Units -= amount;
                pouring += amount;
                float clumpUnits = sand.ClumpLitres * 0.5f * sand.UnitsPerLitre;
                if (pouring >= clumpUnits || Units <= 0.5f)
                {
                    Vector3 spill = origin + Random.insideUnitSphere * 0.01f;
                    sand.Launch(spill, Velocity + loadUp * 0.15f + Random.insideUnitSphere * 0.05f, pouring);
                    pouring = 0;
                }
            }

            if (Units <= 0.5f)
            {
                if (Units > 0) sand.Release(origin, Velocity, Units);
                Units = 0;
                HideVisual(sand);
                return;
            }

            // Mound on the holder.
            if (visual == null) visual = sand.TakeVisual();
            visual.gameObject.SetActive(true);
            float r = sand.RadiusForUnits(Units) * 1.3f;
            float width = Mathf.Min(2f * r, maxWidth);
            float height = Mathf.Min(r, 2f * r * r / Mathf.Max(0.001f, width));
            visual.rotation = Quaternion.FromToRotation(Vector3.up, loadUp);
            visual.position = origin + loadUp * (height * 0.35f);
            visual.localScale = new Vector3(width, height, width);
        }

        // Let go of everything at `origin` with `velocity` (dropped, or the holder was let go of mid-swing).
        public void ReleaseAll(SandPhysics sand, Vector3 origin, Vector3 velocity)
        {
            if (Units > 0) sand.Release(origin, velocity, Units + pouring);
            Units = 0;
            pouring = 0;
            throwArmed = false;
            HideVisual(sand);
        }

        public void HideVisual(SandPhysics sand)
        {
            if (visual == null) return;
            sand.ReturnVisual(visual);
            visual = null;
        }
    }
}
