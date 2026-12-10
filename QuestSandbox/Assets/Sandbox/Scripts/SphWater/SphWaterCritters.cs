//
//  SphWaterCritters.cs
//
//  A bit of life for SPH Water: tiny sailboats that float on the water and drift with its flow, and fish that now
//  and then leap out of deep pools in an arc and splash back in. Built at startup on its own object; it only acts
//  while SPH Water is running, so SphWaterMode needn't know about it. Drawn on the tray
//  (SandboxVRCamera.DrawOnTray) with four instanced draws: boats, fish, splash drops and splash rings.
//
//  Where the water is comes from SphFluid's display grid (surface height, depth and flow per node, tray-local
//  metres), read back from the GPU a few times a second. Boats ride the surface height, take up the flow, keep to
//  the water (they bump back off the shore), lean over on their keel when it drains away, and are pushed by a hand
//  that comes near (the water the hand pushes carries them too). Fish jump only where the water is deep across a
//  patch, never out of a trickle.
//
//  Everything here is in the tray's local space (Placement): metres, y up, x/z across the sand.
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace ARSandbox.SphWater
{
    public class SphWaterCritters : MonoBehaviour
    {
        public static SphWaterCritters Instance { get; private set; }

        public bool ShowBoats = true;
        public bool ShowFish = true;

        // ------ Boats ------
        public int MaxBoats = 3;
        public float BoatLengthMetres = 0.036f;
        // A new boat is put on the water this often while there are fewer than MaxBoats.
        public float BoatSpawnSeconds = 3f;
        // Water this deep floats a boat; a boat is launched only where it's this deep across a patch.
        public float BoatFloatDepthMetres = 0.003f;
        public float BoatLaunchDepthMetres = 0.006f;
        // How much of the water's speed a boat takes up, and the most it goes.
        [Range(0f, 2f)] public float FlowFollow = 0.9f;
        public float MaxBoatSpeedMetres = 0.15f;
        // A boat left high and dry this long sinks into the sand and a fresh one is launched.
        public float BeachedSeconds = 25f;
        // How hard a hand pushes a boat it comes near (metres per second at contact), and how near counts.
        public float HandPushMetres = 0.25f;
        public float HandReachMetres = 0.03f;

        // ------ Fish ------
        public float FishLengthMetres = 0.022f;
        // Seconds between jumps (random in this range) while there is a deep enough pool.
        public Vector2 FishIntervalSeconds = new Vector2(2.5f, 7f);
        public float FishJumpHeightMetres = 0.05f;
        public Vector2 FishJumpDistanceMetres = new Vector2(0.03f, 0.07f);
        public float FishJumpSeconds = 0.75f;
        // A fish lives where the water is this deep, and at least FishRimFraction of that 2 cm away all round.
        public float FishMinDepthMetres = 0.012f;
        [Range(0f, 1f)] public float FishRimFraction = 0.5f;
        public int MaxFishInAir = 2;

        // How often the water grid is read back from the GPU.
        public float ReadbackHz = 6f;

        private const string ShaderPath = "WaterCritters/WaterCritter";
        private const int MaxInstances = 64;
        private const int OpaquePass = 0, FadePass = 1;

        private class Boat
        {
            public Vector2 Pos, Vel;            // tray-local x/z
            public float Heading;               // radians, from +x towards +z
            public float SurfaceY;              // smoothed water (or sand) height under the boat
            public float Afloat;                // 0 beached .. 1 floating (eased)
            public float Grow;                  // 0..1, launch and sinking animation
            public float DryTime;
            public bool Sinking;
            public float Phase;
            public Color Colour;
        }

        private class Fish
        {
            public Vector3 Start, End;          // tray-local, on the water surface
            public float T, Duration, Height;
            public float Phase;
            public Color Colour;
        }

        private class Drop
        {
            public Vector3 Pos, Vel;            // tray-local
            public float FloorY, Age, Size;
        }

        private class Ring
        {
            public Vector3 Pos;                 // tray-local
            public float Age, Life, Radius;
        }

        private readonly List<Boat> boats = new List<Boat>();
        private readonly List<Fish> fish = new List<Fish>();
        private readonly List<Drop> drops = new List<Drop>();
        private readonly List<Ring> rings = new List<Ring>();

        // The water grid as last read back.
        private int gridW, gridH;
        private Vector2 spacing, half;
        private float[] surface, depth;
        private Vector2[] flow;
        private bool haveGrid, readbackPending;
        private float nextReadback;
        private int wetNodes;
        private readonly List<int> poolNodes = new List<int>();
        private readonly List<int> launchNodes = new List<int>();
        private float noWaterTime, nextBoatTime, nextFishTime;

        private SphWaterMode mode;
        private Transform tray;
        private HandSculpt hands;
        private bool handsSearched;
        private Transform keyLight;

        private Material material;
        private Mesh boatMesh, fishMesh, dropMesh, ringMesh;
        private MaterialPropertyBlock boatBlock, fishBlock, dropBlock, ringBlock;
        private Matrix4x4[] boatMatrices, fishMatrices, dropMatrices, ringMatrices;
        private Vector4[] boatColours, fishColours, dropColours, ringColours;
        private int boatDraws, fishDraws, dropDraws, ringDraws;
        private bool failed;

        private static readonly Color[] HullColours =
        {
            new Color(0.86f, 0.2f, 0.16f), new Color(0.98f, 0.78f, 0.18f), new Color(0.2f, 0.45f, 0.85f),
            new Color(0.95f, 0.95f, 0.92f), new Color(0.2f, 0.7f, 0.45f), new Color(0.95f, 0.5f, 0.15f),
        };
        private static readonly Color[] FishColours =
        {
            new Color(1f, 0.55f, 0.15f), new Color(0.75f, 0.8f, 0.85f), new Color(0.95f, 0.35f, 0.3f), new Color(0.95f, 0.85f, 0.3f),
        };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AddToScene()
        {
            if (FindFirstObjectByType<SphWaterCritters>(FindObjectsInactive.Include) != null) return;
            if (FindFirstObjectByType<SandboxVRCamera>(FindObjectsInactive.Include) == null) return;
            new GameObject("SphWaterCritters").AddComponent<SphWaterCritters>();
        }

        private void OnEnable()
        {
            Instance = this;
            SandboxVRCamera.DrawOnTray += DrawOnTray;
        }

        private void OnDisable()
        {
            SandboxVRCamera.DrawOnTray -= DrawOnTray;
            ResetAll();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (material != null) Destroy(material);
            foreach (Mesh m in new[] { boatMesh, fishMesh, dropMesh, ringMesh }) if (m != null) Destroy(m);
        }

        private void ResetAll()
        {
            boats.Clear();
            fish.Clear();
            drops.Clear();
            rings.Clear();
            haveGrid = false;
            wetNodes = 0;
            poolNodes.Clear();
            launchNodes.Clear();
            boatDraws = fishDraws = dropDraws = ringDraws = 0;
        }

        private bool EnsureResources()
        {
            if (material != null) return true;
            if (failed) return false;
            Shader shader = Resources.Load<Shader>(ShaderPath);
            if (shader == null || !shader.isSupported || !SystemInfo.supportsInstancing)
            {
                Debug.LogWarning("[SphWaterCritters] Shader missing or instancing unsupported; no boats or fish");
                failed = true;
                return false;
            }
            material = new Material(shader) { name = "Water Critters", enableInstancing = true };
            boatMesh = SphCritterMeshes.Boat();
            fishMesh = SphCritterMeshes.Fish();
            dropMesh = SphCritterMeshes.Drop();
            ringMesh = SphCritterMeshes.Ring();
            boatBlock = new MaterialPropertyBlock();
            fishBlock = new MaterialPropertyBlock();
            dropBlock = new MaterialPropertyBlock();
            ringBlock = new MaterialPropertyBlock();
            boatMatrices = new Matrix4x4[MaxInstances];
            fishMatrices = new Matrix4x4[MaxInstances];
            dropMatrices = new Matrix4x4[MaxInstances];
            ringMatrices = new Matrix4x4[MaxInstances];
            boatColours = new Vector4[MaxInstances];
            fishColours = new Vector4[MaxInstances];
            dropColours = new Vector4[MaxInstances];
            ringColours = new Vector4[MaxInstances];
            return true;
        }

        private void LateUpdate()
        {
            boatDraws = fishDraws = dropDraws = ringDraws = 0;
            if (mode == null) mode = SphWaterMode.Instance;
            SphFluid fluid = mode != null && mode.isActiveAndEnabled ? mode.Fluid : null;
            if (fluid == null || mode.VRCamera == null || mode.VRCamera.Placement == null || !fluid.HasTerrain)
            {
                if (boats.Count > 0 || fish.Count > 0 || haveGrid) ResetAll();
                return;
            }
            tray = mode.VRCamera.Placement;
            if (!EnsureResources()) return;

            if (!readbackPending && Time.unscaledTime >= nextReadback && fluid.DisplayTexture != null)
            {
                nextReadback = Time.unscaledTime + 1f / Mathf.Max(1f, ReadbackHz);
                RequestGrid(fluid);
            }
            if (!haveGrid) return;

            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            noWaterTime = wetNodes > 0 ? 0f : noWaterTime + dt;
            UpdateBoats(dt);
            UpdateFish(dt);
            UpdateSplashes(dt);
            BuildInstances();
        }

        // ------ The water grid ------

        private void RequestGrid(SphFluid fluid)
        {
            RenderTexture rt = fluid.DisplayTexture;
            int w = rt.width, h = rt.height;
            Vector2 s = fluid.NodeSpacing, hf = fluid.SizeLocal * 0.5f;
            readbackPending = true;
            AsyncGPUReadback.Request(rt, 0, request => OnGrid(request, w, h, s, hf));
        }

        private void OnGrid(AsyncGPUReadbackRequest request, int w, int h, Vector2 s, Vector2 hf)
        {
            readbackPending = false;
            if (this == null || request.hasError) return;
            NativeArray<Vector4> data = request.GetData<Vector4>();
            if (data.Length < w * h) return;
            if (surface == null || surface.Length != w * h)
            {
                surface = new float[w * h];
                depth = new float[w * h];
                flow = new Vector2[w * h];
            }
            gridW = w;
            gridH = h;
            spacing = s;
            half = hf;
            int wet = 0;
            for (int i = 0; i < w * h; i++)
            {
                Vector4 v = data[i];
                surface[i] = v.x;
                depth[i] = v.y;
                flow[i] = new Vector2(v.z, v.w);
                if (v.y >= BoatFloatDepthMetres) wet++;
            }
            wetNodes = wet;

            // Deep patches: the node and four points about 2 cm away all hold water.
            poolNodes.Clear();
            launchNodes.Clear();
            int r = Mathf.Max(1, Mathf.RoundToInt(0.02f / Mathf.Max(1e-4f, s.x)));
            for (int y = r; y < h - r; y++)
            {
                for (int x = r; x < w - r; x++)
                {
                    int i = y * w + x;
                    float d = depth[i];
                    if (d < BoatLaunchDepthMetres) continue;
                    float rim = Mathf.Min(Mathf.Min(depth[i - r], depth[i + r]), Mathf.Min(depth[i - r * w], depth[i + r * w]));
                    if (rim >= BoatLaunchDepthMetres * 0.6f) launchNodes.Add(i);
                    if (d >= FishMinDepthMetres && rim >= FishMinDepthMetres * FishRimFraction) poolNodes.Add(i);
                }
            }
            haveGrid = true;
        }

        private Vector2 NodePos(int i)
        {
            return new Vector2(-half.x + (i % gridW) * spacing.x, -half.y + (i / gridW) * spacing.y);
        }

        // Bilinear sample of the grid at a tray-local x/z: surface height, depth and flow.
        private void Sample(Vector2 p, out float surfaceY, out float depthM, out Vector2 flowV)
        {
            float fx = Mathf.Clamp((p.x + half.x) / spacing.x, 0f, gridW - 1.001f);
            float fy = Mathf.Clamp((p.y + half.y) / spacing.y, 0f, gridH - 1.001f);
            int x0 = (int)fx, y0 = (int)fy;
            float tx = fx - x0, ty = fy - y0;
            int i00 = y0 * gridW + x0, i10 = i00 + 1, i01 = i00 + gridW, i11 = i01 + 1;
            float w00 = (1 - tx) * (1 - ty), w10 = tx * (1 - ty), w01 = (1 - tx) * ty, w11 = tx * ty;
            surfaceY = surface[i00] * w00 + surface[i10] * w10 + surface[i01] * w01 + surface[i11] * w11;
            depthM = depth[i00] * w00 + depth[i10] * w10 + depth[i01] * w01 + depth[i11] * w11;
            flowV = flow[i00] * w00 + flow[i10] * w10 + flow[i01] * w01 + flow[i11] * w11;
        }

        private float DepthAt(Vector2 p)
        {
            float s, d;
            Vector2 f;
            Sample(p, out s, out d, out f);
            return d;
        }

        private float SurfaceAt(Vector2 p)
        {
            float s, d;
            Vector2 f;
            Sample(p, out s, out d, out f);
            return s;
        }

        // ------ Boats ------

        private void UpdateBoats(float dt)
        {
            if (!ShowBoats)
            {
                boats.Clear();
                return;
            }
            if (boats.Count < MaxBoats && launchNodes.Count > 0 && Time.time >= nextBoatTime)
            {
                nextBoatTime = Time.time + BoatSpawnSeconds;
                LaunchBoat();
            }

            float length = BoatLengthMetres;
            Vector2 min = -half + Vector2.one * length * 0.5f, max = half - Vector2.one * length * 0.5f;

            for (int i = boats.Count - 1; i >= 0; i--)
            {
                Boat b = boats[i];
                float surfaceY, depthM;
                Vector2 water;
                Sample(b.Pos, out surfaceY, out depthM, out water);
                bool afloat = depthM >= BoatFloatDepthMetres;

                if (afloat)
                {
                    Vector2 target = water * FlowFollow;
                    // A lazy wander so a boat on still water isn't frozen.
                    float wander = Mathf.PerlinNoise(b.Phase, Time.time * 0.15f) * Mathf.PI * 4f;
                    target += new Vector2(Mathf.Cos(wander), Mathf.Sin(wander)) * MaxBoatSpeedMetres * 0.06f;
                    if (target.magnitude > MaxBoatSpeedMetres) target = target.normalized * MaxBoatSpeedMetres;
                    b.Vel = Vector2.Lerp(b.Vel, target, 1f - Mathf.Exp(-dt * 2.2f));
                    b.DryTime = 0f;
                }
                else
                {
                    b.Vel *= Mathf.Exp(-dt * 6f);   // aground: scrapes to a halt
                    b.DryTime += dt;
                }

                PushByHands(b, dt);

                for (int j = 0; j < boats.Count; j++)
                {
                    if (j == i) continue;
                    Vector2 away = b.Pos - boats[j].Pos;
                    float dist = away.magnitude;
                    if (dist < length && dist > 1e-5f) b.Vel += away / dist * (length - dist) * 4f * dt;
                }

                Vector2 next = b.Pos + b.Vel * dt;
                // Stay on the water: bump back off the shore rather than sail onto the sand.
                if (afloat && DepthAt(next) < BoatFloatDepthMetres)
                {
                    b.Vel = -b.Vel * 0.3f;
                    next = b.Pos;
                }
                if (next.x < min.x || next.x > max.x) { b.Vel.x = -b.Vel.x * 0.5f; next.x = Mathf.Clamp(next.x, min.x, max.x); }
                if (next.y < min.y || next.y > max.y) { b.Vel.y = -b.Vel.y * 0.5f; next.y = Mathf.Clamp(next.y, min.y, max.y); }
                b.Pos = next;

                if (b.Vel.magnitude > MaxBoatSpeedMetres * 0.04f)
                {
                    float want = Mathf.Atan2(b.Vel.y, b.Vel.x);
                    b.Heading += Mathf.DeltaAngle(b.Heading * Mathf.Rad2Deg, want * Mathf.Rad2Deg) * Mathf.Deg2Rad
                                 * (1f - Mathf.Exp(-dt * 3f));
                }

                b.SurfaceY = Mathf.Lerp(b.SurfaceY, SurfaceAt(b.Pos), 1f - Mathf.Exp(-dt * 8f));
                b.Afloat = Mathf.MoveTowards(b.Afloat, afloat ? 1f : 0f, dt * 1.5f);

                if (!b.Sinking && (b.DryTime > BeachedSeconds || noWaterTime > 3f)) b.Sinking = true;
                b.Grow = Mathf.MoveTowards(b.Grow, b.Sinking ? 0f : 1f, dt * (b.Sinking ? 0.5f : 1.2f));
                if (b.Sinking && b.Grow <= 0f) boats.RemoveAt(i);
            }
        }

        private void LaunchBoat()
        {
            // The deepest of a few random spots that hold water across a patch, clear of the other boats: boats
            // start out in the middle of pools rather than on a thin sheet.
            Vector2 pos = Vector2.zero;
            float best = -1f;
            List<int> source = poolNodes.Count > 0 ? poolNodes : launchNodes;
            for (int attempt = 0; attempt < 16; attempt++)
            {
                int node = source[Random.Range(0, source.Count)];
                Vector2 p = NodePos(node);
                bool clear = true;
                foreach (Boat other in boats)
                    if ((other.Pos - p).magnitude < BoatLengthMetres * 2f) clear = false;
                if (clear && depth[node] > best)
                {
                    best = depth[node];
                    pos = p;
                }
            }
            if (best < 0f) return;
            var b = new Boat
            {
                Pos = pos,
                Heading = Random.Range(0f, Mathf.PI * 2f),
                SurfaceY = SurfaceAt(pos),
                Afloat = 1f,
                Phase = Random.Range(0f, 100f),
                Colour = HullColours[Random.Range(0, HullColours.Length)],
            };
            boats.Add(b);
            AddRing(new Vector3(pos.x, b.SurfaceY, pos.y), 0.025f, 0.8f);
        }

        private void PushByHands(Boat b, float dt)
        {
            if (!handsSearched)
            {
                handsSearched = true;
                hands = FindFirstObjectByType<HandSculpt>();
            }
            if (hands == null) return;
            Vector3 boat = new Vector3(b.Pos.x, b.SurfaceY, b.Pos.y);
            for (int h = 0; h < 2; h++)
            {
                bool left = h == 0;
                Vector3 pinch, fist, palmNormal, thumbSide, palm;
                if (hands.TryGetHandFrame(left, out pinch, out fist, out palmNormal, out thumbSide))
                    Push(b, tray.InverseTransformPoint(pinch), boat, HandReachMetres, dt);
                if (hands.TryGetPalm(left, out palm, out palmNormal))
                    Push(b, tray.InverseTransformPoint(palm), boat, HandReachMetres * 1.3f, dt);
            }
        }

        private void Push(Boat b, Vector3 hand, Vector3 boat, float reach, float dt)
        {
            float above = hand.y - boat.y;
            if (above > reach || above < -reach * 0.5f) return;    // hand well above the boat, or under the water
            Vector2 flat = new Vector2(boat.x - hand.x, boat.z - hand.z);
            float dist = flat.magnitude;
            if (dist > reach) return;
            Vector2 dir = dist > 1e-4f ? flat / dist : Random.insideUnitCircle.normalized;
            float strength = HandPushMetres * (1f - dist / reach) * (b.Afloat > 0.5f ? 1f : 0.3f);
            b.Vel += dir * strength * dt * 8f;
        }

        // ------ Fish ------

        private void UpdateFish(float dt)
        {
            if (ShowFish && poolNodes.Count > 0 && fish.Count < MaxFishInAir && Time.time >= nextFishTime)
            {
                nextFishTime = Time.time + Random.Range(FishIntervalSeconds.x, FishIntervalSeconds.y);
                JumpFish();
            }
            else if (poolNodes.Count == 0 && Time.time >= nextFishTime)
            {
                // No pool yet: check again soon, so the first fish doesn't wait a whole interval.
                nextFishTime = Time.time + 1f;
            }

            for (int i = fish.Count - 1; i >= 0; i--)
            {
                Fish f = fish[i];
                f.T += dt / f.Duration;
                if (f.T >= 1f)
                {
                    Splash(f.End, true);
                    fish.RemoveAt(i);
                }
            }
        }

        private void JumpFish()
        {
            // The deepest of a few random pool spots.
            int startNode = poolNodes[Random.Range(0, poolNodes.Count)];
            for (int k = 0; k < 6; k++)
            {
                int n = poolNodes[Random.Range(0, poolNodes.Count)];
                if (depth[n] > depth[startNode]) startNode = n;
            }
            Vector2 start = NodePos(startNode);
            start += Random.insideUnitCircle * spacing.x * 0.5f;
            Vector2 end = start;
            for (int attempt = 0; attempt < 8; attempt++)
            {
                float a = Random.Range(0f, Mathf.PI * 2f);
                Vector2 tryEnd = start + new Vector2(Mathf.Cos(a), Mathf.Sin(a))
                                 * Random.Range(FishJumpDistanceMetres.x, FishJumpDistanceMetres.y);
                float d = DepthAt(tryEnd);
                if (d >= FishMinDepthMetres * FishRimFraction || (d >= BoatFloatDepthMetres && attempt >= 4))
                {
                    end = tryEnd;
                    break;
                }
            }
            if (end == start)
            {
                // Nowhere to land but where it came from: a little hop on the spot.
                float a = Random.Range(0f, Mathf.PI * 2f);
                end = start + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 0.008f;
            }
            var f = new Fish
            {
                Start = new Vector3(start.x, SurfaceAt(start), start.y),
                End = new Vector3(end.x, SurfaceAt(end), end.y),
                Duration = FishJumpSeconds * Random.Range(0.85f, 1.15f),
                Height = FishJumpHeightMetres * Random.Range(0.7f, 1.2f),
                Phase = Random.Range(0f, 10f),
                Colour = FishColours[Random.Range(0, FishColours.Length)],
            };
            fish.Add(f);
            Splash(f.Start, false);
        }

        private static Vector3 FishPosition(Fish f, float t)
        {
            return Vector3.Lerp(f.Start, f.End, t) + Vector3.up * (f.Height * 4f * t * (1f - t));
        }

        // ------ Splashes ------

        private void Splash(Vector3 pos, bool entry)
        {
            AddRing(pos, entry ? 0.03f : 0.022f, entry ? 0.9f : 0.7f);
            int count = entry ? 9 : 6;
            for (int i = 0; i < count; i++)
            {
                float a = (i + Random.value * 0.6f) * Mathf.PI * 2f / count;
                Vector3 radial = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                drops.Add(new Drop
                {
                    Pos = pos + radial * 0.004f,
                    Vel = Vector3.up * Random.Range(0.25f, 0.5f) + radial * Random.Range(0.06f, 0.16f),
                    FloorY = pos.y,
                    Size = Random.Range(0.0025f, 0.0045f),
                });
            }
            while (drops.Count > MaxInstances) drops.RemoveAt(0);
        }

        private void AddRing(Vector3 pos, float radius, float life)
        {
            rings.Add(new Ring { Pos = pos, Life = life, Radius = radius });
            while (rings.Count > MaxInstances) rings.RemoveAt(0);
        }

        private void UpdateSplashes(float dt)
        {
            const float gravity = 2.2f;   // a slow, toy-like fall
            for (int i = drops.Count - 1; i >= 0; i--)
            {
                Drop d = drops[i];
                d.Age += dt;
                d.Vel += Vector3.down * gravity * dt;
                d.Pos += d.Vel * dt;
                if (d.Age > 1.5f || (d.Pos.y < d.FloorY && d.Vel.y < 0f)) drops.RemoveAt(i);
            }
            for (int i = rings.Count - 1; i >= 0; i--)
            {
                rings[i].Age += dt;
                if (rings[i].Age >= rings[i].Life) rings.RemoveAt(i);
            }
        }

        // ------ Drawing ------

        private void BuildInstances()
        {
            Matrix4x4 toWorld = tray.localToWorldMatrix;
            float t = Time.time;

            foreach (Boat b in boats)
            {
                if (boatDraws >= MaxInstances) break;
                if (b.Grow <= 0.001f) continue;
                // Unity's yaw turns +z towards +x; the heading turns +x towards +z.
                Quaternion rot = Quaternion.Euler(0f, 90f - b.Heading * Mathf.Rad2Deg, 0f);
                // Bob and rock on the water; lean over when aground.
                float roll = Mathf.Lerp(14f, Mathf.Sin(t * 2.1f + b.Phase) * 6f, b.Afloat);
                float pitch = Mathf.Sin(t * 1.6f + b.Phase * 1.3f) * 4f * b.Afloat;
                rot = rot * Quaternion.Euler(pitch, 0f, roll);
                // The mesh's waterline is y = 0 and its keel at -0.12: afloat it sits in the water, aground it rests
                // on its keel. Sinking boats slide down into the sand as they shrink.
                float lift = Mathf.Lerp(0.12f, 0.03f, b.Afloat) * BoatLengthMetres + Mathf.Sin(t * 2.7f + b.Phase) * 0.0012f * b.Afloat;
                if (b.Sinking) lift -= (1f - b.Grow) * 0.3f * BoatLengthMetres;
                float scale = BoatLengthMetres * Mathf.SmoothStep(0f, 1f, b.Grow);
                Vector3 pos = new Vector3(b.Pos.x, b.SurfaceY + lift, b.Pos.y);
                boatMatrices[boatDraws] = toWorld * Matrix4x4.TRS(pos, rot, Vector3.one * scale);
                boatColours[boatDraws] = b.Colour;
                boatDraws++;
            }

            foreach (Fish f in fish)
            {
                if (fishDraws >= MaxInstances) break;
                float ft = Mathf.Clamp01(f.T);
                Vector3 pos = FishPosition(f, ft);
                Vector3 ahead = FishPosition(f, Mathf.Min(1f, ft + 0.02f)) - FishPosition(f, Mathf.Max(0f, ft - 0.02f));
                if (ahead.sqrMagnitude < 1e-10f) ahead = Vector3.up;
                Vector3 across = Vector3.Cross(ahead, Vector3.up);
                if (across.sqrMagnitude < 1e-10f) across = Vector3.right;
                Quaternion rot = Quaternion.LookRotation(ahead.normalized, Vector3.Cross(across, ahead).normalized);
                rot = rot * Quaternion.Euler(0f, Mathf.Sin(t * 28f + f.Phase) * 14f, 0f);   // tail flick
                // Slips out of and back into the water rather than popping.
                float show = Mathf.Clamp01(Mathf.Min(ft, 1f - ft) / 0.08f);
                float scale = FishLengthMetres * Mathf.Lerp(0.5f, 1f, show);
                fishMatrices[fishDraws] = toWorld * Matrix4x4.TRS(pos, rot, Vector3.one * scale);
                fishColours[fishDraws] = f.Colour;
                fishDraws++;
            }

            foreach (Drop d in drops)
            {
                if (dropDraws >= MaxInstances) break;
                float s = d.Size * Mathf.Clamp01(1.4f - d.Age);
                dropMatrices[dropDraws] = toWorld * Matrix4x4.TRS(d.Pos, Quaternion.identity, Vector3.one * s);
                dropColours[dropDraws] = new Color(0.82f, 0.92f, 1f, 1f);
                dropDraws++;
            }

            foreach (Ring r in rings)
            {
                if (ringDraws >= MaxInstances) break;
                float k = r.Age / r.Life;
                float radius = Mathf.Lerp(0.25f, 1f, 1f - (1f - k) * (1f - k)) * r.Radius;
                ringMatrices[ringDraws] = toWorld * Matrix4x4.TRS(r.Pos + Vector3.up * 0.0015f, Quaternion.identity, Vector3.one * radius);
                ringColours[ringDraws] = new Color(0.9f, 0.96f, 1f, 0.85f * (1f - k));
                ringDraws++;
            }
        }

        private void DrawOnTray(SandboxVRCamera trayCamera, CommandBuffer buffer)
        {
            if (!isActiveAndEnabled || material == null) return;
            Vector4 light = LightDirection();
            Draw(buffer, boatMesh, boatBlock, boatMatrices, boatColours, boatDraws, OpaquePass, light);
            Draw(buffer, fishMesh, fishBlock, fishMatrices, fishColours, fishDraws, OpaquePass, light);
            Draw(buffer, dropMesh, dropBlock, dropMatrices, dropColours, dropDraws, OpaquePass, light);
            Draw(buffer, ringMesh, ringBlock, ringMatrices, ringColours, ringDraws, FadePass, light);
        }

        private void Draw(CommandBuffer buffer, Mesh mesh, MaterialPropertyBlock block, Matrix4x4[] matrices, Vector4[] colours,
                          int count, int pass, Vector4 light)
        {
            if (count <= 0) return;
            block.SetVectorArray("_Color", colours);
            block.SetVector("_LightDir", light);
            buffer.DrawMeshInstanced(mesh, 0, material, pass, matrices, count, block);
        }

        // Towards the room's key light, like the sand and the water.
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

        // ------ For checks ------
        public int BoatCount { get { return boats.Count; } }
        public int FishInAir { get { return fish.Count; } }
        public int PoolNodeCount { get { return poolNodes.Count; } }
        public int LaunchNodeCount { get { return launchNodes.Count; } }
        public int WetNodeCount { get { return wetNodes; } }

        // Boat i's tray-local position (on the water) and the water depth under it.
        public bool TryGetBoat(int i, out Vector3 local, out float depthUnder)
        {
            local = Vector3.zero;
            depthUnder = 0f;
            if (i < 0 || i >= boats.Count || !haveGrid) return false;
            Boat b = boats[i];
            local = new Vector3(b.Pos.x, b.SurfaceY, b.Pos.y);
            depthUnder = DepthAt(b.Pos);
            return true;
        }

        // Throw a fish now from a deep pool (false if there's none).
        public bool JumpFishNow()
        {
            if (!haveGrid || poolNodes.Count == 0) return false;
            JumpFish();
            return true;
        }
    }

    // Small low-poly meshes for the boats and fish, flat shaded. Colour rgb is the base colour; alpha 1 means "tint
    // with the instance colour" (hull, fish body), 0 keeps the base colour (sail, deck, eyes).
    public static class SphCritterMeshes
    {
        // About 1 unit long (+Z forward), waterline at y = 0, keel at y = -0.12.
        public static Mesh Boat()
        {
            var b = new Builder();
            Color hull = new Color(1, 1, 1, 1);
            Color deck = new Color(0.72f, 0.52f, 0.32f, 0);
            Color sail = new Color(0.97f, 0.96f, 0.9f, 0);
            Color mast = new Color(0.45f, 0.3f, 0.18f, 0);

            // Hull: deck outline at y = 0.1, narrower bottom at y = -0.12; pointed bow (+Z), square stern.
            Vector3[] top =
            {
                new Vector3(0f, 0.12f, 0.5f), new Vector3(0.16f, 0.1f, 0.25f), new Vector3(0.19f, 0.1f, -0.1f),
                new Vector3(0.15f, 0.1f, -0.42f), new Vector3(-0.15f, 0.1f, -0.42f), new Vector3(-0.19f, 0.1f, -0.1f),
                new Vector3(-0.16f, 0.1f, 0.25f),
            };
            Vector3[] bottom =
            {
                new Vector3(0f, -0.04f, 0.42f), new Vector3(0.08f, -0.12f, 0.2f), new Vector3(0.1f, -0.12f, -0.1f),
                new Vector3(0.08f, -0.1f, -0.38f), new Vector3(-0.08f, -0.1f, -0.38f), new Vector3(-0.1f, -0.12f, -0.1f),
                new Vector3(-0.08f, -0.12f, 0.2f),
            };
            int n = top.Length;
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                b.Quad(top[i], top[j], bottom[j], bottom[i], hull);
            }
            for (int i = 1; i < n - 1; i++)
            {
                b.Tri(bottom[0], bottom[i + 1], bottom[i], hull);
                b.Tri(top[0], top[i], top[i + 1], deck);
            }

            // Mast and a triangular sail, plus a small jib.
            Vector3 foot = new Vector3(0f, 0.1f, 0.05f);
            b.Box(foot + new Vector3(0, 0.33f, 0), new Vector3(0.025f, 0.66f, 0.025f), mast);
            Vector3 head = foot + new Vector3(0, 0.62f, 0);
            b.Tri(head, foot + new Vector3(0, 0.06f, -0.01f), new Vector3(0f, 0.16f, -0.36f), sail);
            b.Tri(head + new Vector3(0, -0.08f, 0.01f), new Vector3(0f, 0.13f, 0.46f), foot + new Vector3(0, 0.08f, 0.02f), sail);
            return b.ToMesh("Water Boat");
        }

        // About 1 unit long (+Z forward): a fat diamond body with a forked tail, a dorsal fin and two dark eyes.
        public static Mesh Fish()
        {
            var b = new Builder();
            Color body = new Color(1, 1, 1, 1);
            Color belly = new Color(0.98f, 0.95f, 0.88f, 0);
            Color fin = new Color(0.85f, 0.85f, 0.85f, 1);
            Color eye = new Color(0.05f, 0.05f, 0.08f, 0);

            Vector3 nose = new Vector3(0, 0, 0.5f), tailJoin = new Vector3(0, 0, -0.25f);
            Vector3 top = new Vector3(0, 0.17f, 0.05f), bottom = new Vector3(0, -0.14f, 0.08f);
            Vector3 right = new Vector3(0.11f, 0.01f, 0.08f), left = new Vector3(-0.11f, 0.01f, 0.08f);
            b.Tri(nose, top, right, body);
            b.Tri(nose, left, top, body);
            b.Tri(nose, right, bottom, belly);
            b.Tri(nose, bottom, left, belly);
            b.Tri(tailJoin, right, top, body);
            b.Tri(tailJoin, top, left, body);
            b.Tri(tailJoin, bottom, right, belly);
            b.Tri(tailJoin, left, bottom, belly);
            b.Tri(tailJoin, new Vector3(0, 0.2f, -0.5f), new Vector3(0, 0.02f, -0.38f), fin);
            b.Tri(tailJoin, new Vector3(0, 0.02f, -0.38f), new Vector3(0, -0.17f, -0.48f), fin);
            b.Tri(top, new Vector3(0, 0.24f, -0.12f), new Vector3(0, 0.1f, -0.15f), fin);
            b.Box(new Vector3(0.075f, 0.05f, 0.3f), new Vector3(0.02f, 0.04f, 0.04f), eye);
            b.Box(new Vector3(-0.075f, 0.05f, 0.3f), new Vector3(0.02f, 0.04f, 0.04f), eye);
            return b.ToMesh("Water Fish");
        }

        // An octahedron 1 unit across.
        public static Mesh Drop()
        {
            var b = new Builder();
            Color c = new Color(1, 1, 1, 1);
            Vector3 u = Vector3.up * 0.5f, d = Vector3.down * 0.5f;
            Vector3[] r = { Vector3.right * 0.5f, Vector3.forward * 0.5f, Vector3.left * 0.5f, Vector3.back * 0.5f };
            for (int i = 0; i < 4; i++)
            {
                b.Tri(u, r[(i + 1) % 4], r[i], c);
                b.Tri(d, r[i], r[(i + 1) % 4], c);
            }
            return b.ToMesh("Water Splash Drop");
        }

        // A flat ring in the XZ plane, outer radius 1.
        public static Mesh Ring()
        {
            var b = new Builder();
            Color c = new Color(1, 1, 1, 1);
            const int segments = 20;
            const float inner = 0.8f;
            for (int i = 0; i < segments; i++)
            {
                float a0 = i * Mathf.PI * 2f / segments, a1 = (i + 1) * Mathf.PI * 2f / segments;
                Vector3 o0 = new Vector3(Mathf.Cos(a0), 0, Mathf.Sin(a0)), o1 = new Vector3(Mathf.Cos(a1), 0, Mathf.Sin(a1));
                b.Quad(o0 * inner, o1 * inner, o1, o0, c);
            }
            return b.ToMesh("Water Splash Ring");
        }

        // Winding doesn't matter: the shader draws both faces and lights the side facing the light.
        private class Builder
        {
            private readonly List<Vector3> verts = new List<Vector3>();
            private readonly List<Vector3> normals = new List<Vector3>();
            private readonly List<Color> colours = new List<Color>();
            private readonly List<int> tris = new List<int>();

            public void Tri(Vector3 a, Vector3 b, Vector3 c, Color colour)
            {
                Vector3 n = Vector3.Cross(b - a, c - a).normalized;
                tris.Add(verts.Count); verts.Add(a); normals.Add(n); colours.Add(colour);
                tris.Add(verts.Count); verts.Add(b); normals.Add(n); colours.Add(colour);
                tris.Add(verts.Count); verts.Add(c); normals.Add(n); colours.Add(colour);
            }

            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color colour)
            {
                Tri(a, b, c, colour);
                Tri(a, c, d, colour);
            }

            public void Box(Vector3 centre, Vector3 size, Color colour)
            {
                Vector3 h = size * 0.5f;
                Vector3[] p = new Vector3[8];
                for (int i = 0; i < 8; i++)
                    p[i] = centre + new Vector3((i & 1) != 0 ? h.x : -h.x, (i & 2) != 0 ? h.y : -h.y, (i & 4) != 0 ? h.z : -h.z);
                Quad(p[0], p[2], p[3], p[1], colour);
                Quad(p[4], p[5], p[7], p[6], colour);
                Quad(p[0], p[4], p[6], p[2], colour);
                Quad(p[1], p[3], p[7], p[5], colour);
                Quad(p[2], p[6], p[7], p[3], colour);
                Quad(p[0], p[1], p[5], p[4], colour);
            }

            public Mesh ToMesh(string name)
            {
                var mesh = new Mesh { name = name };
                mesh.SetVertices(verts);
                mesh.SetNormals(normals);
                mesh.SetColors(colours);
                mesh.SetTriangles(tris, 0);
                mesh.RecalculateBounds();
                return mesh;
            }
        }
    }
}
