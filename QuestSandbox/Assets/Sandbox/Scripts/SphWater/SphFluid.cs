//
//  SphFluid.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace ARSandbox.SphWater
{
    // The SPH water mode's fluid, on the GPU (Resources/SphWater/SphFluid.compute and SphWater.shader): up to
    // MaxParticles particles of water in the tray's local space (metres, up = +Y), weakly compressible SPH with a
    // uniform neighbour grid, colliding with the rendered sand and the pit's walls. New particles go into a ring:
    // when it is full, the oldest are reused.
    //
    // Drawn on the tray through SandboxVRCamera.DrawOnTray: the particles that have pooled are splatted into a
    // smooth 2D water surface (drawn only where there is water, an indirect draw like the lava's), and particles
    // in the air are drawn as drops. ShowParticles draws every particle as a drop instead.
    //
    // Hands and tools: SetBodies gives it bodies made of spheres (a tracked hand's joints, a tool's shape) that
    // push water aside, and a bowl for each cupped hand (it holds water, so it can be scooped up and carried).
    // HandWater reports, a few frames late, how much water each cup holds and the water under each palm.
    //
    // Quest cost: each compute dispatch costs a GPU barrier, so a frame is kept to 3 per substep (Bin, Density,
    // Integrate; the grid and splat never need clearing passes) plus 3 for the surface, and the ground is only
    // re-read when the sand changes.
    public class SphFluid
    {
        public int MaxParticles { get; private set; }
        // Live particles (the ring's filled part).
        public int Count { get; private set; }
        public Vector2 SizeLocal { get; private set; }
        public int SurfaceWidth { get; private set; }
        public int SurfaceHeight { get; private set; }

        // Tuning (see SphFluid.compute). Spacing is the rest distance between particles.
        public readonly float Spacing;
        public readonly float SmoothingRadius;
        public float SoundSpeed = 2.5f;
        // Pressure stops growing past this density ratio (deep water at rest is about 1.1).
        public float MaxCompression = 1.3f;
        public float Viscosity = 0.12f;
        public float Xsph = 0.05f;
        public float Gravity = 9.81f;
        public float Friction = 0.04f;
        public float MaxSpeed = 2.5f;
        public float GroundBias = 0.0015f;
        // Substeps: SubstepRate a second (three a frame at 72 Hz) while the water is shallow. Deep water needs
        // smaller steps (pressure at the bottom grows with depth; a CPU copy of the solver blew up in 15 cm deep
        // water at 1/216 s but held at 1/300 s), so past DeepFromMetres the rate grows with depth, up to
        // MaxSubstepRate. A frame runs at most MaxSubsteps (slower frames slow the water down rather than blow it
        // up).
        public float SubstepRate = 216f;
        public float MaxSubstepRate = 432f;
        public float DeepFromMetres = 0.07f;
        public int MaxSubsteps = 6;
        public float SubstepSeconds { get; private set; }
        public float MinShowMetres = 0.0015f;
        public float TimeBlend = 0.45f;
        public bool ShowParticles;
        // Read the surface and particles back about once a second for the stats below (for checks; off on the
        // headset, where a readback can cost a frame).
        public bool StatsEnabled;
        // Hand colliders.
        public float CupShell = 0.015f;
        public float CupFriction = 0.03f;
        // Particles counted as held up when this high above the bed (for checks).
        public float HeldAboveMetres = 0.18f;
        // Thrown water: the tray's rim height (tray-local; water crossing the wall above it leaves the fluid and
        // flies on as a drop), how long such a drop lives, and how much speed it loses a second in the air.
        public float RimHeight = 0.2f;
        public float FreeLifeSeconds = 1.6f;
        public float FreeDrag = 0.3f;

        // From the last readback (about once a second).
        public int WetNodes { get; private set; }
        public float MaxDepthMetres { get; private set; }
        public float SurfaceLitres { get; private set; }
        public int HeldParticles { get; private set; }
        public float LastStepMs { get; private set; }
        public int LastSubsteps { get; private set; }
        // The deepest water (a few frames late), and the deepest water expected soon (DepthHint).
        public float DeepestMetres { get; private set; }
        private float depthHint, depthHintUntil;
        // Root mean square particle speed (m/s), from the stats readback.
        public float RmsSpeed { get; private set; }
        public bool HasTerrain { get { return hasTerrain; } }
        // This frame's water grid (SurfaceWidth x SurfaceHeight, tray-local metres): x surface height, y depth,
        // zw flow (x, z) in metres per second. Node (i, j) is at (-SizeLocal.x / 2 + i * NodeSpacing.x, -SizeLocal.y / 2
        // + j * NodeSpacing.y). For reading back (the boats and fish); swaps every Step.
        public RenderTexture DisplayTexture { get { return displayA; } }
        public Vector2 NodeSpacing { get { return nodeSpacing; } }
        // Particles that are no longer water (thrown out of the tray, or gone), a few frames late; their slots
        // are reused as new water comes in.
        public int Gone { get; private set; }
        // From the stats readback: drops thrown out of the tray still in the air, and their mean position.
        public int ThrownInAir { get; private set; }
        public Vector3 ThrownCentre { get; private set; }
        public int WaterCount { get { return Mathf.Max(0, Count - Gone); } }
        public float Litres { get { return WaterCount * Spacing * Spacing * Spacing * 1000f; } }

        // Slots per grid cell (one smoothing radius across: 8 particles at rest; deep, squeezed water can pass 16).
        private const int MaxPerCell = 24;
        private const int MaxSpawnPerFrame = 4096;
        public const int SpheresPerBody = 32, MaxBodies = 8, MaxCups = 2;

        // Per hand (0 left, 1 right), from a small readback ten times a second.
        public struct HandWaterInfo
        {
            public int Held;              // particles in its cup
            public float Surface;         // water surface under the palm (tray-local height)
            public float Ground;          // the sand there
            public float Depth;           // water depth there
        }
        public HandWaterInfo[] HandWater { get; private set; }
        private readonly ComputeShader shader;
        private readonly Material material;
        private readonly MaterialPropertyBlock surfaceBlock = new MaterialPropertyBlock();
        private readonly MaterialPropertyBlock dropBlock = new MaterialPropertyBlock();
        private readonly int kTerrain, kSpawn, kBin, kDensity, kIntegrate, kSplat, kDisplay, kGather, kClearDisplay, kProbe;
        private RenderTexture terrain, displayA, displayB;
        private ComputeBuffer posA, posB, velA, velB, density, flags, cellCount, cellItems, splatA, splatB, cells, args,
                              spawnPos, spawnVel, spheres, cups, handInfo;
        private readonly Vector4[] sphereData = new Vector4[SpheresPerBody * MaxBodies * 2];
        private readonly Vector4[] cupData = new Vector4[MaxCups * 3];
        private readonly Vector4[] bodyBounds = new Vector4[MaxBodies];
        private readonly uint[] handInfoZero = new uint[12];
        private Vector4 probeXZ;
        private int bodyCount, cupCount;
        private bool handReadbackPending;
        private float nextHandReadback;
        private uint stamp;
        private bool terrainDirty = true;
        private float nextTerrain;
        private bool posReadbackPending;
        private readonly List<Vector4> pendingPos = new List<Vector4>();
        private readonly List<Vector4> pendingVel = new List<Vector4>();
        private readonly Vector4[] spawnPosData = new Vector4[MaxSpawnPerFrame];
        private readonly Vector4[] spawnVelData = new Vector4[MaxSpawnPerFrame];
        private int head;
        private Vector3Int gridDim;
        private Vector3 gridMin;
        private float mass, rho0, poly6, spikyGrad;
        private float accumulator;
        private bool hasTerrain;
        private bool readbackPending;
        private float nextStats;
        private Vector2 nodeSpacing;
        private readonly System.Diagnostics.Stopwatch timer = new System.Diagnostics.Stopwatch();

        // The grid's height: from a little under the bed to this far above it (higher particles share the top row,
        // which is high enough for water carried in a hand).
        private const float GridBottom = -0.03f, GridTop = 0.8f;

        public static bool Supported
        {
            get { return SystemInfo.supportsComputeShaders && SystemInfo.supportsAsyncGPUReadback; }
        }

        public SphFluid(ComputeShader shader, Shader drawShader, int maxParticles, Vector2 sizeLocal, int surfaceWidth,
                        float spacing)
        {
            this.shader = shader;
            MaxParticles = Mathf.Max(256, maxParticles);
            SizeLocal = sizeLocal;
            Spacing = Mathf.Max(0.004f, spacing);
            SmoothingRadius = 2f * Spacing;
            SurfaceWidth = Mathf.Max(16, surfaceWidth);
            SurfaceHeight = Mathf.Max(16, Mathf.RoundToInt(SurfaceWidth * sizeLocal.y / sizeLocal.x));
            nodeSpacing = new Vector2(sizeLocal.x / (SurfaceWidth - 1), sizeLocal.y / (SurfaceHeight - 1));

            kTerrain = shader.FindKernel("Terrain");
            kSpawn = shader.FindKernel("Spawn");
            kBin = shader.FindKernel("Bin");
            kDensity = shader.FindKernel("Density");
            kIntegrate = shader.FindKernel("Integrate");
            kSplat = shader.FindKernel("Splat");
            kDisplay = shader.FindKernel("Display");
            kGather = shader.FindKernel("Gather");
            kClearDisplay = shader.FindKernel("ClearDisplay");
            kProbe = shader.FindKernel("Probe");
            HandWater = new HandWaterInfo[2];

            float h = SmoothingRadius;
            gridMin = new Vector3(-sizeLocal.x * 0.5f, GridBottom, -sizeLocal.y * 0.5f);
            gridDim = new Vector3Int(Mathf.CeilToInt(sizeLocal.x / h) + 1, Mathf.CeilToInt((GridTop - GridBottom) / h) + 1,
                                     Mathf.CeilToInt(sizeLocal.y / h) + 1);
            int cellTotal = gridDim.x * gridDim.y * gridDim.z;

            // Kernel constants, and the rest density: a particle's kernel sum in a full cubic lattice at Spacing,
            // so water packed at Spacing has no pressure.
            poly6 = 315f / (64f * Mathf.PI * Mathf.Pow(h, 9));
            spikyGrad = 45f / (Mathf.PI * Mathf.Pow(h, 6));
            mass = 1000f * Spacing * Spacing * Spacing;
            double sum = 0;
            for (int z = -3; z <= 3; z++)
                for (int y = -3; y <= 3; y++)
                    for (int x = -3; x <= 3; x++)
                    {
                        double r2 = (x * x + y * y + z * z) * (double)Spacing * Spacing;
                        if (r2 < h * h) sum += System.Math.Pow(h * h - r2, 3);
                    }
            rho0 = (float)(sum * mass * poly6);

            posA = new ComputeBuffer(MaxParticles, 16);
            posB = new ComputeBuffer(MaxParticles, 16);
            velA = new ComputeBuffer(MaxParticles, 16);
            velB = new ComputeBuffer(MaxParticles, 16);
            density = new ComputeBuffer(MaxParticles, 8);
            flags = new ComputeBuffer(MaxParticles, 4);
            cellCount = new ComputeBuffer(cellTotal, 4);
            cellItems = new ComputeBuffer(cellTotal * MaxPerCell, 4);
            splatA = new ComputeBuffer(SurfaceWidth * SurfaceHeight * 3, 4);
            splatB = new ComputeBuffer(SurfaceWidth * SurfaceHeight * 3, 4);
            cellCount.SetData(new uint[cellTotal]);
            spheres = new ComputeBuffer(sphereData.Length, 16);
            cups = new ComputeBuffer(cupData.Length, 16);
            spheres.SetData(sphereData);
            cups.SetData(cupData);
            handInfo = new ComputeBuffer(12, 4);
            handInfo.SetData(handInfoZero);
            cells = new ComputeBuffer(SurfaceWidth * SurfaceHeight, 4, ComputeBufferType.Append);
            args = new ComputeBuffer(4, 4, ComputeBufferType.IndirectArguments);
            args.SetData(new uint[] { 6, 0, 0, 0 });
            spawnPos = new ComputeBuffer(MaxSpawnPerFrame, 16);
            spawnVel = new ComputeBuffer(MaxSpawnPerFrame, 16);
            flags.SetData(new uint[MaxParticles]);
            terrain = MakeRT(RenderTextureFormat.RFloat, "SPH Terrain");
            displayA = MakeRT(RenderTextureFormat.ARGBFloat, "SPH Display A");
            displayB = MakeRT(RenderTextureFormat.ARGBFloat, "SPH Display B");
            material = new Material(drawShader) { name = "SPH Water" };
            Clear();
            Debug.Log(string.Format("[SphFluid] {0} particles max, spacing {1:F1} mm, grid {2}x{3}x{4}, surface {5}x{6}, rest density {7:F0}",
                                    MaxParticles, Spacing * 1000, gridDim.x, gridDim.y, gridDim.z, SurfaceWidth, SurfaceHeight, rho0));
        }

        private RenderTexture MakeRT(RenderTextureFormat format, string name)
        {
            var rt = new RenderTexture(SurfaceWidth, SurfaceHeight, 0, format, RenderTextureReadWrite.Linear)
            {
                name = name,
                enableRandomWrite = true,
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                useMipMap = false,
            };
            rt.Create();
            return rt;
        }

        private static int Groups(int n, int size) { return (n + size - 1) / size; }
        private int GroupsX { get { return Groups(SurfaceWidth, 8); } }
        private int GroupsY { get { return Groups(SurfaceHeight, 8); } }

        // Removes all the water.
        public void Clear()
        {
            Count = 0;
            Gone = 0;
            head = 0;
            accumulator = 0;
            pendingPos.Clear();
            pendingVel.Clear();
            shader.SetInts("Size", SurfaceWidth, SurfaceHeight);
            foreach (RenderTexture rt in new[] { displayA, displayB })
            {
                shader.SetTexture(kClearDisplay, "DisplayOut", rt);
                shader.Dispatch(kClearDisplay, GroupsX, GroupsY, 1);
            }
            var zeros = new int[SurfaceWidth * SurfaceHeight * 3];
            splatA.SetData(zeros);
            splatB.SetData(zeros);
            cells.SetCounterValue(0);
            ComputeBuffer.CopyCount(cells, args, 4);
            WetNodes = HeldParticles = 0;
            MaxDepthMetres = SurfaceLitres = 0;
        }

        // Queues a particle (tray-local position and velocity); it joins on the next Step.
        public void Add(Vector3 position, Vector3 velocity)
        {
            if (pendingPos.Count >= MaxParticles) return;
            pendingPos.Add(position);
            pendingVel.Add(velocity);
        }

        public int Pending { get { return pendingPos.Count; } }

        // Water about this deep is on its way (a flood dropping in): take small steps for the next few seconds.
        public void DepthHint(float metres, float seconds = 3f)
        {
            depthHint = Mathf.Max(Time.unscaledTime < depthHintUntil ? depthHint : 0f, metres);
            depthHintUntil = Time.unscaledTime + seconds;
        }

        // The sand changed: re-read the ground (it is also re-read every second in case a change was missed).
        public void MarkTerrainDirty() { terrainDirty = true; }

        // Bodies for the next Step, tray-local. sphereList: centre + radius then velocity, per sphere; counts: how
        // many spheres each body has (at most SpheresPerBody, at most MaxBodies bodies). cupList: centre + radius,
        // opening direction + rim height (along it, from the centre; negative), velocity + hand (0 left, 1 right),
        // per cupped hand. probe: the palms' tray-local x, z (left, right), for HandWater.
        public void SetBodies(List<Vector4> sphereList, List<int> counts, List<Vector4> cupList, Vector4 probe)
        {
            System.Array.Clear(sphereData, 0, sphereData.Length);
            bodyCount = Mathf.Min(counts.Count, MaxBodies);
            int start = 0;
            for (int body = 0; body < MaxBodies; body++)
            {
                int n = body < bodyCount ? Mathf.Min(counts[body], SpheresPerBody) : 0;
                Vector3 lo = Vector3.positiveInfinity, hi = Vector3.negativeInfinity;
                for (int k = 0; k < n; k++)
                {
                    Vector4 sphere = sphereList[(start + k) * 2];
                    sphereData[(body * SpheresPerBody + k) * 2] = sphere;
                    sphereData[(body * SpheresPerBody + k) * 2 + 1] = sphereList[(start + k) * 2 + 1];
                    Vector3 c = sphere;
                    lo = Vector3.Min(lo, c - Vector3.one * sphere.w);
                    hi = Vector3.Max(hi, c + Vector3.one * sphere.w);
                }
                if (body < bodyCount) start += counts[body];
                bodyBounds[body] = n > 0 ? new Vector4((lo.x + hi.x) * 0.5f, (lo.y + hi.y) * 0.5f, (lo.z + hi.z) * 0.5f,
                                                       (hi - lo).magnitude * 0.5f + 0.001f)
                                         : Vector4.zero;
            }
            if (bodyCount > 0) spheres.SetData(sphereData, 0, 0, bodyCount * SpheresPerBody * 2);
            cupCount = Mathf.Min(MaxCups, cupList.Count / 3);
            for (int k = 0; k < cupCount * 3; k++) cupData[k] = cupList[k];
            if (cupCount > 0) cups.SetData(cupData, 0, 0, cupCount * 3);
            probeXZ = probe;
        }

        // One frame: the ground from the sandbox's terrain mesh, new particles, then as many fixed substeps as the
        // frame's time needs (at most MaxSubsteps; slower frames slow the water down rather than blow it up).
        // sandboxToLocal maps sandbox space to the tray's local space (metres, up = +Y).
        public void Step(Sandbox sandbox, Matrix4x4 sandboxToLocal, float dt)
        {
            timer.Restart();
            shader.SetInts("Size", SurfaceWidth, SurfaceHeight);
            shader.SetVector("Grid2D", new Vector4(nodeSpacing.x, nodeSpacing.y, SizeLocal.x * 0.5f, SizeLocal.y * 0.5f));

            ComputeBuffer mesh = sandbox != null ? sandbox.ProceduralVertexBuffer : null;
            int meshWidth = sandbox != null ? sandbox.ProceduralMeshWidth : 0;
            if (!hasTerrain || Time.unscaledTime >= nextTerrain) terrainDirty = true;
            if (terrainDirty && mesh != null && mesh.IsValid() && meshWidth > 1 && mesh.count / meshWidth > 1)
            {
                terrainDirty = false;
                nextTerrain = Time.unscaledTime + 1f;
                shader.SetBuffer(kTerrain, "VertexBuffer", mesh);
                shader.SetInt("MeshWidth", meshWidth);
                shader.SetInt("MeshHeight", mesh.count / meshWidth);
                shader.SetVector("HeightRow", sandboxToLocal.GetRow(1));
                shader.SetTexture(kTerrain, "TerrainOut", terrain);
                shader.Dispatch(kTerrain, GroupsX, GroupsY, 1);
                hasTerrain = true;
            }
            if (!hasTerrain) return;

            SetConstants();
            SpawnPending();

            float deep = Mathf.Max(DeepestMetres, Time.unscaledTime < depthHintUntil ? depthHint : 0f);
            float rate = SubstepRate * Mathf.Pow(Mathf.Max(1f, deep / Mathf.Max(0.01f, DeepFromMetres)), 0.75f);
            SubstepSeconds = 1f / Mathf.Clamp(rate, SubstepRate, MaxSubstepRate);
            shader.SetFloat("Dt", SubstepSeconds);
            accumulator = Mathf.Min(accumulator + dt, SubstepSeconds * MaxSubsteps);
            int steps = 0;
            while (accumulator >= SubstepSeconds && steps < MaxSubsteps)
            {
                accumulator -= SubstepSeconds;
                if (Count > 0) Substep();
                steps++;
            }
            LastSubsteps = steps;

            // The surface.
            shader.SetInt("Count", Count);
            handInfo.SetData(handInfoZero);   // Splat counts each cup's water afresh
            if (Count > 0)
            {
                shader.SetBuffer(kSplat, "Pos", posA);
                shader.SetBuffer(kSplat, "Vel", velA);
                shader.SetBuffer(kSplat, "Flags", flags);
                shader.SetBuffer(kSplat, "SplatBuf", splatA);
                shader.SetBuffer(kSplat, "Cups", cups);
                shader.SetBuffer(kSplat, "HandInfo", handInfo);
                shader.SetTexture(kSplat, "TerrainIn", terrain);
                shader.SetTexture(kSplat, "PrevDisplay", displayA);
                shader.Dispatch(kSplat, Groups(Count, 64), 1, 1);
            }
            // Display reads this frame's splat and zeroes the other one, which next frame's Splat fills.
            shader.SetBuffer(kDisplay, "HandInfo", handInfo);
            shader.SetBuffer(kDisplay, "SplatBuf", splatA);
            shader.SetBuffer(kDisplay, "SplatClear", splatB);
            shader.SetTexture(kDisplay, "TerrainIn", terrain);
            shader.SetTexture(kDisplay, "PrevDisplay", displayA);
            shader.SetTexture(kDisplay, "DisplayOut", displayB);
            shader.Dispatch(kDisplay, GroupsX, GroupsY, 1);
            RenderTexture t = displayA; displayA = displayB; displayB = t;
            ComputeBuffer ts = splatA; splatA = splatB; splatB = ts;

            cells.SetCounterValue(0);
            shader.SetTexture(kGather, "DisplayIn", displayA);
            shader.SetBuffer(kGather, "Cells", cells);
            shader.Dispatch(kGather, GroupsX, GroupsY, 1);
            ComputeBuffer.CopyCount(cells, args, 4);

            // What's under and in each hand, read back ten times a second (32 bytes).
            shader.SetVector("ProbeXZ", probeXZ);
            shader.SetTexture(kProbe, "DisplayIn", displayA);
            shader.SetTexture(kProbe, "TerrainIn", terrain);
            shader.SetBuffer(kProbe, "HandInfo", handInfo);
            shader.Dispatch(kProbe, 1, 1, 1);
            if (!handReadbackPending && Time.unscaledTime >= nextHandReadback)
            {
                nextHandReadback = Time.unscaledTime + 0.1f;
                handReadbackPending = true;
                AsyncGPUReadback.Request(handInfo, OnHandInfo);
            }

            LastStepMs = (float)timer.Elapsed.TotalMilliseconds;
            if (StatsEnabled && Time.unscaledTime >= nextStats && !readbackPending && !posReadbackPending)
            {
                nextStats = Time.unscaledTime + 1f;
                readbackPending = posReadbackPending = true;
                AsyncGPUReadback.Request(displayA, 0, OnStats);
                if (Count > 0)
                {
                    AsyncGPUReadback.Request(posA, Count * 16, 0, OnPositions);
                    AsyncGPUReadback.Request(velA, Count * 16, 0, OnVelocities);
                }
                else posReadbackPending = false;
            }
        }

        private void SetConstants()
        {
            float h = SmoothingRadius;
            shader.SetInts("GridDim", gridDim.x, gridDim.y, gridDim.z);
            shader.SetVector("GridMin", gridMin);
            shader.SetFloat("CellSize", h);
            shader.SetInt("MaxPerCell", MaxPerCell);
            shader.SetInt("MaxParticles", MaxParticles);
            shader.SetFloat("H", h);
            shader.SetFloat("H2", h * h);
            shader.SetFloat("Mass", mass);
            shader.SetFloat("Rho0", rho0);
            shader.SetFloat("Stiffness", rho0 * SoundSpeed * SoundSpeed / 7f);
            shader.SetFloat("SoundSpeed", SoundSpeed);
            shader.SetFloat("MaxCompression", MaxCompression);
            shader.SetFloat("RimHeight", RimHeight);
            shader.SetFloat("FreeLife", FreeLifeSeconds);
            shader.SetFloat("FreeDrag", FreeDrag);
            shader.SetFloat("Viscosity", Viscosity);
            shader.SetFloat("Xsph", Xsph);
            shader.SetFloat("Poly6", poly6);
            shader.SetFloat("SpikyGrad", spikyGrad);
            shader.SetFloat("Gravity", Gravity);
            shader.SetFloat("ParticleRadius", Spacing * 0.5f);
            shader.SetFloat("Friction", Friction);
            shader.SetFloat("MaxSpeed", MaxSpeed);
            shader.SetFloat("GroundBias", GroundBias);
            float splatRadius = Spacing * 1.6f;
            shader.SetFloat("SplatRadius", splatRadius);
            shader.SetFloat("SplatNorm", 3f / (Mathf.PI * splatRadius * splatRadius));
            shader.SetFloat("ParticleVolume", Spacing * Spacing * Spacing);
            shader.SetFloat("PoolContact", Spacing * 1.5f);
            shader.SetFloat("MinShow", MinShowMetres);
            shader.SetFloat("TimeBlend", TimeBlend);
            shader.SetInt("BodyCount", bodyCount);
            shader.SetInt("SpheresPerBody", SpheresPerBody);
            shader.SetVectorArray("BodyBounds", bodyBounds);
            shader.SetInt("CupCount", cupCount);
            shader.SetFloat("CupShell", CupShell);
            shader.SetFloat("CupFriction", CupFriction);
        }

        private void SpawnPending()
        {
            int n = Mathf.Min(pendingPos.Count, MaxSpawnPerFrame);
            if (n == 0) return;
            for (int i = 0; i < n; i++)
            {
                spawnPosData[i] = pendingPos[i];
                spawnVelData[i] = pendingVel[i];
            }
            pendingPos.RemoveRange(0, n);
            pendingVel.RemoveRange(0, n);
            spawnPos.SetData(spawnPosData, 0, 0, n);
            spawnVel.SetData(spawnVelData, 0, 0, n);
            shader.SetInt("SpawnCount", n);
            shader.SetInt("SpawnHead", head);
            shader.SetBuffer(kSpawn, "SpawnPos", spawnPos);
            shader.SetBuffer(kSpawn, "SpawnVel", spawnVel);
            shader.SetBuffer(kSpawn, "PosOut", posA);
            shader.SetBuffer(kSpawn, "VelOut", velA);
            shader.Dispatch(kSpawn, Groups(n, 64), 1, 1);
            head = (head + n) % MaxParticles;
            Count = Mathf.Min(MaxParticles, Count + n);
        }

        private void Substep()
        {
            shader.SetInt("Count", Count);
            // A new stamp each substep, 1..0xFFFFF (it shares the count's uint; 0 is a cleared cell's).
            stamp = stamp % 0xFFFFF + 1;
            shader.SetInt("Stamp", (int)stamp);

            shader.SetBuffer(kBin, "Pos", posA);
            shader.SetBuffer(kBin, "CellCount", cellCount);
            shader.SetBuffer(kBin, "CellItems", cellItems);
            shader.Dispatch(kBin, Groups(Count, 64), 1, 1);

            shader.SetBuffer(kDensity, "Pos", posA);
            shader.SetBuffer(kDensity, "CellCount", cellCount);
            shader.SetBuffer(kDensity, "CellItems", cellItems);
            shader.SetBuffer(kDensity, "DensityOut", density);
            shader.Dispatch(kDensity, Groups(Count, 64), 1, 1);

            shader.SetBuffer(kIntegrate, "Pos", posA);
            shader.SetBuffer(kIntegrate, "Vel", velA);
            shader.SetBuffer(kIntegrate, "DensityIn", density);
            shader.SetBuffer(kIntegrate, "CellCount", cellCount);
            shader.SetBuffer(kIntegrate, "CellItems", cellItems);
            shader.SetTexture(kIntegrate, "TerrainIn", terrain);
            shader.SetBuffer(kIntegrate, "Spheres", spheres);
            shader.SetBuffer(kIntegrate, "Cups", cups);
            shader.SetBuffer(kIntegrate, "PosOut", posB);
            shader.SetBuffer(kIntegrate, "VelOut", velB);
            shader.Dispatch(kIntegrate, Groups(Count, 64), 1, 1);

            ComputeBuffer t = posA; posA = posB; posB = t;
            t = velA; velA = velB; velB = t;
        }

        private void OnHandInfo(AsyncGPUReadbackRequest request)
        {
            handReadbackPending = false;
            if (request.hasError) return;
            NativeArray<uint> data = request.GetData<uint>();
            for (int h = 0; h < 2; h++)
            {
                HandWater[h] = new HandWaterInfo
                {
                    Held = (int)data[h * 4],
                    Surface = System.BitConverter.ToSingle(System.BitConverter.GetBytes(data[h * 4 + 1]), 0),
                    Ground = System.BitConverter.ToSingle(System.BitConverter.GetBytes(data[h * 4 + 2]), 0),
                    Depth = System.BitConverter.ToSingle(System.BitConverter.GetBytes(data[h * 4 + 3]), 0),
                };
            }
            DeepestMetres = System.BitConverter.ToSingle(System.BitConverter.GetBytes(data[8]), 0);
            Gone = (int)data[9];
        }

        private void OnPositions(AsyncGPUReadbackRequest request)
        {
            posReadbackPending = false;
            if (request.hasError) return;
            NativeArray<Vector4> data = request.GetData<Vector4>();
            int held = 0, thrown = 0;
            Vector3 thrownSum = Vector3.zero;
            for (int i = 0; i < data.Length; i++)
            {
                if (data[i].w == 0 && data[i].y > HeldAboveMetres) held++;
                if (data[i].w > 0) { thrown++; thrownSum += (Vector3)data[i]; }
            }
            ThrownInAir = thrown;
            ThrownCentre = thrown > 0 ? thrownSum / thrown : Vector3.zero;
            HeldParticles = held;
        }

        private void OnVelocities(AsyncGPUReadbackRequest request)
        {
            if (request.hasError) return;
            NativeArray<Vector4> data = request.GetData<Vector4>();
            double sum = 0;
            for (int i = 0; i < data.Length; i++) sum += ((Vector3)data[i]).sqrMagnitude;
            RmsSpeed = data.Length > 0 ? (float)System.Math.Sqrt(sum / data.Length) : 0;
        }

        private void OnStats(AsyncGPUReadbackRequest request)
        {
            readbackPending = false;
            if (request.hasError || displayA == null) return;
            NativeArray<Vector4> data = request.GetData<Vector4>();
            int wet = 0;
            float max = 0, volume = 0;
            for (int i = 0; i < data.Length; i++)
            {
                float d = data[i].y;
                if (d <= MinShowMetres) continue;
                wet++;
                volume += d;
                if (d > max) max = d;
            }
            WetNodes = wet;
            MaxDepthMetres = max;
            SurfaceLitres = volume * nodeSpacing.x * nodeSpacing.y * 1000f;
        }

        // Adds the draws to a camera's tray buffer. trayToWorld: the tray's local space to the room.
        public void Draw(CommandBuffer buffer, Matrix4x4 trayToWorld, Vector3 lightDirection)
        {
            if (!hasTerrain || material == null) return;
            Vector4 grid = new Vector4(nodeSpacing.x, nodeSpacing.y, SizeLocal.x * 0.5f, SizeLocal.y * 0.5f);
            if (!ShowParticles)
            {
                surfaceBlock.SetBuffer("_Cells", cells);
                surfaceBlock.SetTexture("_Display", displayA);
                surfaceBlock.SetVector("_Size", new Vector4(SurfaceWidth, SurfaceHeight, 0, 0));
                surfaceBlock.SetMatrix("_TrayToWorld", trayToWorld);
                surfaceBlock.SetVector("_Grid", grid);
                surfaceBlock.SetFloat("_MinShow", MinShowMetres);
                surfaceBlock.SetVector("_LightDir", lightDirection);
                buffer.DrawProceduralIndirect(Matrix4x4.identity, material, 0, MeshTopology.Triangles, args, 0, surfaceBlock);
            }
            if (Count > 0)
            {
                dropBlock.SetBuffer("_Pos", posA);
                dropBlock.SetBuffer("_Vel", velA);
                dropBlock.SetTexture("_Display", displayA);
                dropBlock.SetVector("_Size", new Vector4(SurfaceWidth, SurfaceHeight, 0, 0));
                dropBlock.SetVector("_Grid", grid);
                dropBlock.SetMatrix("_TrayToWorld", trayToWorld);
                // Blobs overlap their neighbours (the spacing) so held or splashing water reads as one mass.
                dropBlock.SetFloat("_DropRadius", Spacing * (ShowParticles ? 0.5f : 1.05f));
                dropBlock.SetFloat("_Spacing", Spacing);
                dropBlock.SetFloat("_MinShow", MinShowMetres);
                dropBlock.SetFloat("_ShowAll", ShowParticles ? 1 : 0);
                dropBlock.SetFloat("_FreeLife", FreeLifeSeconds);
                dropBlock.SetVector("_LightDir", lightDirection);
                buffer.DrawProcedural(Matrix4x4.identity, material, 1, MeshTopology.Triangles, 6, Count, dropBlock);
            }
        }

        public void Release()
        {
            foreach (RenderTexture rt in new[] { terrain, displayA, displayB })
                if (rt != null) rt.Release();
            terrain = displayA = displayB = null;
            foreach (ComputeBuffer b in new[] { posA, posB, velA, velB, density, flags, cellCount, cellItems, splatA, splatB, cells,
                                                 args, spawnPos, spawnVel, spheres, cups, handInfo })
                if (b != null) b.Release();
            posA = posB = velA = velB = density = flags = cellCount = cellItems = splatA = splatB = cells = args = spawnPos = spawnVel = null;
            spheres = cups = handInfo = null;
            if (material != null) Object.Destroy(material);
        }
    }
}
