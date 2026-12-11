//
//  SlimeSim.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using UnityEngine;
using UnityEngine.Rendering;

namespace ARSandbox.Slime
{
    // Slime mode's simulation, on the GPU (Resources/Slime/SlimeSim.compute and Slime.shader): agents walking a
    // grid over the sandpit and the trails they lay, ported from the slime-simulation project. Each frame the
    // grid's terrain is sampled from the sandbox's mesh, every agent senses, turns, moves and deposits, then the
    // trails blur and fade. Drawn on the tray through SandboxVRCamera.DrawOnTray.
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
        public int AgentCount { get; private set; }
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
        public float BiasMetres = 0.0015f;
        public int DrawCellsAcross = 160;

        public static readonly Color[] Colours =
        {
            new Color(1.00f, 0.86f, 0.00f),   // physarum yellow
            new Color(0.15f, 0.85f, 1.00f),   // cyan
            new Color(1.00f, 0.25f, 0.65f),   // magenta
            new Color(0.40f, 1.00f, 0.30f),   // green
        };

        public static bool Supported
        {
            get { return SystemInfo.supportsComputeShaders && SystemInfo.maxComputeBufferInputsCompute >= 4; }
        }

        private readonly ComputeShader shader;
        private readonly Material material;
        private readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        private readonly int kTerrain, kInit, kSpecies, kUpdate, kDiffuse, kClear;
        private RenderTexture terrain, trailA, trailB;
        private ComputeBuffer agents, deposits;
        private readonly Vector4[] behaviour = new Vector4[MaxSpecies];
        private readonly Vector4[] likes = new Vector4[MaxSpecies];
        private Vector2 halfSize;
        private uint frameSeed = 1;

        public SlimeSim(ComputeShader shader, Shader drawShader, int width, int height, int agentCount)
        {
            this.shader = shader;
            Width = Mathf.Max(16, width);
            Height = Mathf.Max(16, height);
            AgentCount = Mathf.Max(64, agentCount);
            kTerrain = shader.FindKernel("Terrain");
            kInit = shader.FindKernel("InitAgents");
            kSpecies = shader.FindKernel("SetSpecies");
            kUpdate = shader.FindKernel("UpdateAgents");
            kDiffuse = shader.FindKernel("Diffuse");
            kClear = shader.FindKernel("ClearTrail");
            terrain = MakeRT(RenderTextureFormat.RFloat, FilterMode.Point, "Slime Terrain");
            trailA = MakeRT(RenderTextureFormat.ARGBHalf, FilterMode.Bilinear, "Slime Trail A");
            trailB = MakeRT(RenderTextureFormat.ARGBHalf, FilterMode.Bilinear, "Slime Trail B");
            agents = new ComputeBuffer(AgentCount, sizeof(float) * 3 + sizeof(uint));
            deposits = new ComputeBuffer(Width * Height * MaxSpecies, sizeof(uint));
            material = new Material(drawShader) { name = "Slime" };
            DefaultSpecies();
            Restart();
        }

        private RenderTexture MakeRT(RenderTextureFormat format, FilterMode filter, string name)
        {
            var rt = new RenderTexture(Width, Height, 0, format, RenderTextureReadWrite.Linear)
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

        // Every agent back in the middle; trails cleared.
        public void Restart()
        {
            SetCommon();
            shader.SetFloat("SpawnRadius", SpawnRadius);
            shader.SetBuffer(kInit, "Agents", agents);
            shader.Dispatch(kInit, AgentGroups, 1, 1);
            foreach (RenderTexture t in new[] { trailA, trailB })
            {
                shader.SetTexture(kClear, "TrailOut", t);
                shader.SetBuffer(kClear, "Deposits", deposits);
                shader.Dispatch(kClear, GroupsX, GroupsY, 1);
            }
        }

        // Shares the agents out between SpeciesCount species again (where they are).
        public void ReassignSpecies()
        {
            SetCommon();
            shader.SetBuffer(kSpecies, "Agents", agents);
            shader.Dispatch(kSpecies, AgentGroups, 1, 1);
        }

        // One frame. sandboxToLocal maps sandbox space to the tray's local space (metres, up = +Y).
        public void Step(Sandbox sandbox, Matrix4x4 sandboxToLocal, Vector2 sizeLocal, float dt)
        {
            halfSize = sizeLocal * 0.5f;
            SetCommon();

            ComputeBuffer mesh = sandbox != null ? sandbox.ProceduralVertexBuffer : null;
            int meshWidth = sandbox != null ? sandbox.ProceduralMeshWidth : 0;
            if (mesh != null && mesh.IsValid() && meshWidth > 1 && mesh.count / meshWidth > 1)
            {
                shader.SetBuffer(kTerrain, "VertexBuffer", mesh);
                shader.SetInt("MeshWidth", meshWidth);
                shader.SetInt("MeshHeight", mesh.count / meshWidth);
                shader.SetVector("HeightRow", sandboxToLocal.GetRow(1));
                shader.SetTexture(kTerrain, "TerrainOut", terrain);
                shader.Dispatch(kTerrain, GroupsX, GroupsY, 1);
                HasTerrain = true;
            }
            if (!HasTerrain) return;

            for (int i = 0; i < MaxSpecies; i++)
            {
                Species s = SpeciesSettings[i];
                behaviour[i] = new Vector4(s.Speed, s.SensorDistance, s.SensorAngle * Mathf.Deg2Rad, s.TurnAngle * Mathf.Deg2Rad);
                likes[i] = s.Likes;
            }
            shader.SetVectorArray("Behaviour", behaviour);
            shader.SetVectorArray("Attraction", likes);
            shader.SetFloat("StepScale", Mathf.Clamp(dt * 72f, 0.5f, 2f));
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
            shader.Dispatch(kUpdate, AgentGroups, 1, 1);

            shader.SetBuffer(kDiffuse, "Deposits", deposits);
            shader.SetTexture(kDiffuse, "TrailIn", trailA);
            shader.SetTexture(kDiffuse, "TrailOut", trailB);
            shader.Dispatch(kDiffuse, GroupsX, GroupsY, 1);
            RenderTexture t = trailA; trailA = trailB; trailB = t;
        }

        // Adds the draw to a camera's tray buffer. trayToWorld: the tray's local space to the room.
        public void Draw(CommandBuffer buffer, Matrix4x4 trayToWorld, Vector3 lightDirection)
        {
            if (!HasTerrain || material == null) return;
            int across = Mathf.Clamp(DrawCellsAcross, 8, Width);
            int down = Mathf.Max(8, Mathf.RoundToInt(across * (float)Height / Width));
            block.SetTexture("_Terrain", terrain);
            block.SetTexture("_Trail", trailA);
            block.SetVector("_TrailSize", new Vector4(Width, Height, 0, 0));
            block.SetVector("_Grid", new Vector4(across + 1, down + 1, halfSize.x, halfSize.y));
            block.SetMatrix("_TrayToWorld", trayToWorld);
            block.SetFloat("_Bias", BiasMetres);
            block.SetVector("_LightDir", lightDirection);
            for (int i = 0; i < MaxSpecies; i++) block.SetColor("_Colour" + i, Colours[i]);
            buffer.DrawProcedural(Matrix4x4.identity, material, 0, MeshTopology.Triangles, across * down * 6, 1, block);
        }

        public void Release()
        {
            foreach (RenderTexture rt in new[] { terrain, trailA, trailB })
                if (rt != null) rt.Release();
            terrain = trailA = trailB = null;
            if (agents != null) agents.Release();
            if (deposits != null) deposits.Release();
            agents = deposits = null;
            if (material != null) Object.Destroy(material);
        }
    }
}
