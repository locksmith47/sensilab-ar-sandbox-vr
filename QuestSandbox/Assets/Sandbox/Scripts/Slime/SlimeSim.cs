//
//  SlimeSim.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using UnityEngine;

namespace ARSandbox.Slime
{
    // Slime mode's simulation, on the GPU (Resources/Slime/SlimeSim.compute): agents walking a grid over the
    // sandpit and the trails they lay, ported from the slime-simulation project. Each step the grid's terrain is
    // sampled from the sandbox's mesh, every agent senses, turns, moves and deposits, then the trails blur and
    // fade. Speed sets how many steps run a second; Publish gives SlimeGround.shader the last two to blend
    // between, so slow speeds stay smooth (and cost less).
    public class SlimeSim
    {
        public const int MaxSpecies = 4;

        public struct Species
        {
            public float Speed;           // cells a step (at 72 steps a second)
            public float SensorDistance;  // cells
            public float SensorAngle;     // degrees
            public float TurnAngle;       // degrees a step
            public Vector4 Likes;         // of species 0..3's trail
        }

        public int Width { get; private set; }
        public int Height { get; private set; }
        // Agents running now, how many a restart begins with, and the most there's room for.
        public int AgentCount { get; private set; }
        public int StartAgents { get; private set; }
        public bool StartedEmpty { get; private set; }
        public int Capacity { get; private set; }
        public bool HasTerrain { get; private set; }

        public readonly Species[] SpeciesSettings = new Species[MaxSpecies];
        public int SpeciesCount = 1;
        // + climb to the peaks, - run down into the valleys.
        public float TerrainPull = -0.5f;
        public float TerrainWeight = 12f;
        public float ClimbDrag = 1.5f;
        public float SpawnRadius = 0.12f;
        public float Deposit = 1f;
        public float DiffuseRate = 0.4f;
        public float Decay = 0.12f;
        public float MaxTrail = 24f;
        // 1 = 72 steps a second.
        public float Speed = 1f;
        public const int MaxStepsPerFrame = 3;
        // How fast trail strength turns solid on screen.
        public float Gain = 0.45f;
        public bool[] Glow = { true, true, true, true };
        public int StepsRun { get; private set; }

        public static readonly string[] Names = { "Yellow", "Blue", "Pink", "Green" };

        public static readonly Color[] Colours =
        {
            new Color(1.00f, 0.86f, 0.00f),   // physarum yellow
            new Color(0.15f, 0.85f, 1.00f),   // cyan
            new Color(1.00f, 0.25f, 0.65f),   // magenta
            new Color(0.40f, 1.00f, 0.30f),   // green
        };

        public static bool Supported
        {
            get { return SystemInfo.supportsComputeShaders && SystemInfo.maxComputeBufferInputsCompute >= 2; }
        }

        private readonly ComputeShader shader;
        private readonly int kTerrain, kInit, kSpecies, kUpdate, kDiffuse, kClear, kAdd, kGlowDown, kGlowBlur, kGlowClear;
        private readonly int glowWidth, glowHeight;
        private RenderTexture terrain, trailA, trailB;           // A: the latest step, B: the one before
        private RenderTexture glowA, glowB, glowTemp1, glowTemp2;
        private ComputeBuffer agents, deposits;
        private readonly Vector4[] behaviour = new Vector4[MaxSpecies];
        private readonly Vector4[] likes = new Vector4[MaxSpecies];
        private readonly Vector4[] colours = new Vector4[MaxSpecies];
        private uint frameSeed = 1;
        private float stepTime;    // steps due, less those run: 0..1 of the way to the next
        private int nextSlot;      // where added agents go

        public SlimeSim(ComputeShader shader, int width, int height, int startAgents, int capacity)
        {
            this.shader = shader;
            Width = Mathf.Max(16, width);
            Height = Mathf.Max(16, height);
            StartAgents = Mathf.Max(64, startAgents);
            Capacity = Mathf.Max(StartAgents, capacity);
            glowWidth = (Width + 3) / 4;
            glowHeight = (Height + 3) / 4;
            kTerrain = shader.FindKernel("Terrain");
            kInit = shader.FindKernel("InitAgents");
            kSpecies = shader.FindKernel("SetSpecies");
            kUpdate = shader.FindKernel("UpdateAgents");
            kDiffuse = shader.FindKernel("Diffuse");
            kClear = shader.FindKernel("ClearTrail");
            kAdd = shader.FindKernel("AddAgents");
            kGlowDown = shader.FindKernel("GlowDown");
            kGlowBlur = shader.FindKernel("GlowBlur");
            kGlowClear = shader.FindKernel("ClearGlow");
            terrain = MakeRT(Width, Height, RenderTextureFormat.RFloat, FilterMode.Point, "Slime Terrain");
            trailA = MakeRT(Width, Height, RenderTextureFormat.ARGBHalf, FilterMode.Bilinear, "Slime Trail A");
            trailB = MakeRT(Width, Height, RenderTextureFormat.ARGBHalf, FilterMode.Bilinear, "Slime Trail B");
            glowA = MakeRT(glowWidth, glowHeight, RenderTextureFormat.ARGBHalf, FilterMode.Bilinear, "Slime Glow A");
            glowB = MakeRT(glowWidth, glowHeight, RenderTextureFormat.ARGBHalf, FilterMode.Bilinear, "Slime Glow B");
            glowTemp1 = MakeRT(glowWidth, glowHeight, RenderTextureFormat.ARGBHalf, FilterMode.Bilinear, "Slime Glow Temp 1");
            glowTemp2 = MakeRT(glowWidth, glowHeight, RenderTextureFormat.ARGBHalf, FilterMode.Bilinear, "Slime Glow Temp 2");
            agents = new ComputeBuffer(Capacity, sizeof(float) * 3 + sizeof(uint));
            deposits = new ComputeBuffer(Width * Height * MaxSpecies, sizeof(uint));
            DefaultSpecies();
            Restart();
        }

        private static RenderTexture MakeRT(int width, int height, RenderTextureFormat format, FilterMode filter, string name)
        {
            var rt = new RenderTexture(width, height, 0, format, RenderTextureReadWrite.Linear)
            {
                name = name,
                enableRandomWrite = true,
                filterMode = filter,
                wrapMode = TextureWrapMode.Clamp,
                useMipMap = false,
            };
            rt.Create();
            return rt;
        }

        private int GroupsX { get { return (Width + 7) / 8; } }
        private int GroupsY { get { return (Height + 7) / 8; } }
        private int AgentGroups { get { return (AgentCount + 63) / 64; } }

        // The slime-simulation project's defaults: every species likes its own trail and avoids the others'.
        public void DefaultSpecies()
        {
            for (int i = 0; i < MaxSpecies; i++)
            {
                Vector4 l = -Vector4.one * 0.6f;
                l[i] = 1f;
                SpeciesSettings[i] = new Species
                {
                    Speed = 1.0f,
                    SensorDistance = 6f,
                    SensorAngle = 35f,
                    TurnAngle = 30f,
                    Likes = l,
                };
            }
        }

        // New behaviour for every species, like the original's R key: each still likes its own trail.
        public void RandomiseSpecies()
        {
            for (int i = 0; i < MaxSpecies; i++)
            {
                Vector4 l = new Vector4(Random.Range(-1f, 1f), Random.Range(-1f, 1f), Random.Range(-1f, 1f), Random.Range(-1f, 1f));
                l[i] = Random.Range(0.5f, 1f);
                SpeciesSettings[i] = new Species
                {
                    Speed = Random.Range(0.6f, 1.5f),
                    SensorDistance = Random.Range(4f, 22f),
                    SensorAngle = Random.Range(20f, 80f),
                    TurnAngle = Random.Range(15f, 50f),
                    Likes = l,
                };
            }
        }

        private void SetCommon()
        {
            shader.SetInts("Size", Width, Height);
            shader.SetInt("AgentCount", AgentCount);
            frameSeed = frameSeed * 1664525u + 1013904223u;
            shader.SetInt("Seed", (int)frameSeed);
            int n = Mathf.Clamp(SpeciesCount, 1, MaxSpecies);
            shader.SetVector("SpeciesSplit", new Vector4(1f / n, 2f / n, 3f / n, 2f));
        }

        // Trails cleared, and every agent back in the middle or (empty) none at all until some are added.
        public void Restart(bool empty = false)
        {
            StartedEmpty = empty;
            AgentCount = empty ? 0 : StartAgents;
            nextSlot = AgentCount % Capacity;
            stepTime = 0;
            SetCommon();
            shader.SetFloat("SpawnRadius", SpawnRadius);
            if (AgentCount > 0)
            {
                shader.SetBuffer(kInit, "Agents", agents);
                shader.Dispatch(kInit, AgentGroups, 1, 1);
            }
            foreach (RenderTexture t in new[] { trailA, trailB })
            {
                shader.SetTexture(kClear, "TrailOut", t);
                shader.SetBuffer(kClear, "Deposits", deposits);
                shader.Dispatch(kClear, GroupsX, GroupsY, 1);
            }
            foreach (RenderTexture t in new[] { glowA, glowB })
            {
                shader.SetTexture(kGlowClear, "GlowOut", t);
                shader.Dispatch(kGlowClear, (glowWidth + 7) / 8, (glowHeight + 7) / 8, 1);
            }
        }

        // SpeciesCount has changed: shares the agents out between the species again (where they are). Agents of
        // species under keepBelow stay what they are.
        public void ReassignSpecies(int keepBelow = 0)
        {
            if (AgentCount == 0) return;
            SetCommon();
            shader.SetInt("KeepBelow", keepBelow);
            shader.SetBuffer(kSpecies, "Agents", agents);
            shader.Dispatch(kSpecies, AgentGroups, 1, 1);
        }

        // More agents of one species in a disc on the sand (uv 0..1 over the pit, radius as a share of its width).
        // When there's no room left they take the places of the agents that have been around longest.
        public void Add(Vector2 uv, float radius, int count, int species)
        {
            count = Mathf.Min(count, Capacity);
            if (count <= 0) return;
            SetCommon();
            shader.SetInt("Capacity", Capacity);
            shader.SetInt("AddStart", nextSlot);
            shader.SetInt("AddCount", count);
            shader.SetInt("AddSpecies", Mathf.Clamp(species, 0, MaxSpecies - 1));
            shader.SetVector("AddDisc", new Vector4(uv.x * Width, uv.y * Height, Mathf.Max(1f, radius * Width), 0));
            shader.SetBuffer(kAdd, "Agents", agents);
            shader.Dispatch(kAdd, (count + 63) / 64, 1, 1);
            nextSlot = (nextSlot + count) % Capacity;
            AgentCount = Mathf.Min(Capacity, AgentCount + count);
        }

        // One frame: however many steps are due. sandboxToLocal maps sandbox space to the tray's local space
        // (metres, up = +Y).
        public void Advance(Sandbox sandbox, Matrix4x4 sandboxToLocal, Vector2 sizeLocal, float dt)
        {
            stepTime += dt * 72f * Mathf.Max(0f, Speed);
            int due = Mathf.FloorToInt(stepTime);
            stepTime -= due;
            int steps = Mathf.Min(due, MaxStepsPerFrame);
            if (steps == 0 || !SampleTerrain(sandbox, sandboxToLocal)) return;
            for (int i = 0; i < steps; i++) Step(sizeLocal);
            UpdateGlow();
        }

        private bool SampleTerrain(Sandbox sandbox, Matrix4x4 sandboxToLocal)
        {
            ComputeBuffer mesh = sandbox != null ? sandbox.ProceduralVertexBuffer : null;
            int meshWidth = sandbox != null ? sandbox.ProceduralMeshWidth : 0;
            if (mesh != null && mesh.IsValid() && meshWidth > 1 && mesh.count / meshWidth > 1)
            {
                shader.SetInts("Size", Width, Height);
                shader.SetBuffer(kTerrain, "VertexBuffer", mesh);
                shader.SetInt("MeshWidth", meshWidth);
                shader.SetInt("MeshHeight", mesh.count / meshWidth);
                shader.SetVector("HeightRow", sandboxToLocal.GetRow(1));
                shader.SetTexture(kTerrain, "TerrainOut", terrain);
                shader.Dispatch(kTerrain, GroupsX, GroupsY, 1);
                HasTerrain = true;
            }
            return HasTerrain;
        }

        private void Step(Vector2 sizeLocal)
        {
            SetCommon();
            for (int i = 0; i < MaxSpecies; i++)
            {
                Species s = SpeciesSettings[i];
                behaviour[i] = new Vector4(s.Speed, s.SensorDistance, s.SensorAngle * Mathf.Deg2Rad, s.TurnAngle * Mathf.Deg2Rad);
                likes[i] = s.Likes;
            }
            shader.SetVectorArray("Behaviour", behaviour);
            shader.SetVectorArray("Attraction", likes);
            shader.SetFloat("CellMetres", sizeLocal.x / Width);
            shader.SetFloat("TerrainPull", TerrainPull);
            shader.SetFloat("TerrainWeight", TerrainWeight);
            shader.SetFloat("ClimbDrag", ClimbDrag);
            shader.SetFloat("Deposit", Deposit);
            shader.SetFloat("DiffuseRate", DiffuseRate);
            shader.SetFloat("Decay", Decay);
            shader.SetFloat("MaxTrail", MaxTrail);

            shader.SetBuffer(kUpdate, "Agents", agents);
            shader.SetBuffer(kUpdate, "Deposits", deposits);
            shader.SetTexture(kUpdate, "TerrainIn", terrain);
            shader.SetTexture(kUpdate, "TrailIn", trailA);
            if (AgentCount > 0) shader.Dispatch(kUpdate, AgentGroups, 1, 1);

            shader.SetBuffer(kDiffuse, "Deposits", deposits);
            shader.SetTexture(kDiffuse, "TrailIn", trailA);
            shader.SetTexture(kDiffuse, "TrailOut", trailB);
            shader.Dispatch(kDiffuse, GroupsX, GroupsY, 1);
            RenderTexture t = trailA; trailA = trailB; trailB = t;
            StepsRun++;
        }

        private void UpdateGlow()
        {
            int gx = (glowWidth + 7) / 8, gy = (glowHeight + 7) / 8;
            shader.SetInts("GlowSize", glowWidth, glowHeight);
            shader.SetFloat("GlowGain", Gain);
            shader.SetTexture(kGlowDown, "TrailIn", trailA);
            shader.SetTexture(kGlowDown, "GlowOut", glowTemp1);
            shader.Dispatch(kGlowDown, gx, gy, 1);
            shader.SetInts("GlowDirection", 1, 0);
            shader.SetTexture(kGlowBlur, "GlowIn", glowTemp1);
            shader.SetTexture(kGlowBlur, "GlowOut", glowTemp2);
            shader.Dispatch(kGlowBlur, gx, gy, 1);
            shader.SetInts("GlowDirection", 0, 1);
            shader.SetTexture(kGlowBlur, "GlowIn", glowTemp2);
            shader.SetTexture(kGlowBlur, "GlowOut", glowB);
            shader.Dispatch(kGlowBlur, gx, gy, 1);
            RenderTexture t = glowA; glowA = glowB; glowB = t;
        }

        // What SlimeGround.shader draws, as globals so every view of the sand (headset, panel) has it.
        public void Publish()
        {
            Shader.SetGlobalTexture("_SlimeTrail", trailA);
            Shader.SetGlobalTexture("_SlimeTrailBefore", trailB);
            Shader.SetGlobalTexture("_SlimeGlow", glowA);
            Shader.SetGlobalTexture("_SlimeGlowBefore", glowB);
            Shader.SetGlobalFloat("_SlimeBlend", Mathf.Clamp01(stepTime));
            Shader.SetGlobalFloat("_SlimeGain", Gain);
            for (int i = 0; i < MaxSpecies; i++)
            {
                Color c = Colours[i].linear;
                colours[i] = new Vector4(c.r, c.g, c.b, Glow[i] ? 1f : 0f);
            }
            Shader.SetGlobalVectorArray("_SlimeColours", colours);
        }

        public void Release()
        {
            foreach (RenderTexture rt in new[] { terrain, trailA, trailB, glowA, glowB, glowTemp1, glowTemp2 })
                if (rt != null) { rt.Release(); Object.Destroy(rt); }
            terrain = trailA = trailB = glowA = glowB = glowTemp1 = glowTemp2 = null;
            if (agents != null) agents.Release();
            if (deposits != null) deposits.Release();
            agents = deposits = null;
        }
    }
}
