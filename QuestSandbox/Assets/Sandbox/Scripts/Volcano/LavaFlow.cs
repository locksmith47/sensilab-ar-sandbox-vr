//
//  LavaFlow.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace ARSandbox.Volcano
{
    // Volcano mode's lava, on the GPU (Resources/Volcano/LavaFlow.compute and Lava.shader). A grid of nodes over
    // the sandpit, in tray-local metres: lava comes out of vents, flows downhill over the rendered sand, cools and
    // crusts over, turns to rock and the rock fades away after RockSeconds. Drawn on the tray through
    // SandboxVRCamera.DrawOnTray, only where there is lava or rock (an indirect draw of the grid's quads).
    public class LavaFlow
    {
        public struct Vent
        {
            public Vector2 Uv;            // on the sandpit, 0..1
            public float RadiusMetres;
            public float CubicMetresPerSecond;
        }

        public const int MaxVents = 8;
        public int Width { get; private set; }
        public int Height { get; private set; }

        // Tuning (see LavaFlow.compute).
        public float FlowRate = 20f;
        public float YieldMetres = 0.0004f;
        public float ThickFlowMetres = 0.0025f;
        public float CoolRate = 0.045f;
        public float ThinCool = 0.00008f;
        public float RockSeconds = 45f;
        public float RockFadeMetresPerSecond = 0.0004f;
        public float MinShowMetres = 0.0006f;
        public float BiasMetres = 0.0015f;

        // From the last readback (about once a second): what's on the grid.
        public int MoltenNodes { get; private set; }
        public int RockNodes { get; private set; }
        public float MaxMoltenMetres { get; private set; }
        public float MoltenLitres { get; private set; }
        public float LastStatsTime { get; private set; }
        public bool HasTerrain { get { return hasTerrain; } }

        private readonly ComputeShader shader;
        private readonly Material material;
        private readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        private readonly int kTerrain, kFlux, kApply, kGather, kDisplay, kClear;
        private RenderTexture terrain, stateA, stateB, flux, display;
        private ComputeBuffer cells, args, vents;
        private readonly Vector4[] ventData = new Vector4[MaxVents];
        private bool hasTerrain;
        private bool readbackPending;
        private float nextStats;
        private Vector2 nodeSpacing, halfSize;

        public static bool Supported
        {
            get { return SystemInfo.supportsComputeShaders && SystemInfo.supportsAsyncGPUReadback; }
        }

        public LavaFlow(ComputeShader shader, Shader drawShader, int width, int height)
        {
            this.shader = shader;
            Width = Mathf.Max(8, width);
            Height = Mathf.Max(8, height);
            kTerrain = shader.FindKernel("Terrain");
            kFlux = shader.FindKernel("Flux");
            kApply = shader.FindKernel("Apply");
            kGather = shader.FindKernel("Gather");
            kDisplay = shader.FindKernel("Display");
            kClear = shader.FindKernel("Clear");
            terrain = MakeRT(RenderTextureFormat.RFloat, "Lava Terrain");
            stateA = MakeRT(RenderTextureFormat.ARGBFloat, "Lava State A");
            stateB = MakeRT(RenderTextureFormat.ARGBFloat, "Lava State B");
            flux = MakeRT(RenderTextureFormat.ARGBFloat, "Lava Flux");
            display = MakeRT(RenderTextureFormat.ARGBFloat, "Lava Display");
            cells = new ComputeBuffer(Width * Height, sizeof(uint), ComputeBufferType.Append);
            args = new ComputeBuffer(4, sizeof(uint), ComputeBufferType.IndirectArguments);
            args.SetData(new uint[] { 6, 0, 0, 0 });
            vents = new ComputeBuffer(MaxVents, sizeof(float) * 4);
            vents.SetData(ventData);
            material = new Material(drawShader) { name = "Lava" };
            Clear();
        }

        private RenderTexture MakeRT(RenderTextureFormat format, string name)
        {
            var rt = new RenderTexture(Width, Height, 0, format, RenderTextureReadWrite.Linear)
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

        private int GroupsX { get { return (Width + 7) / 8; } }
        private int GroupsY { get { return (Height + 7) / 8; } }

        public void Clear()
        {
            shader.SetInts("Size", Width, Height);
            foreach (RenderTexture target in new[] { stateA, stateB })
            {
                shader.SetTexture(kClear, "StateOut", target);
                shader.SetTexture(kClear, "FluxOut", flux);
                shader.Dispatch(kClear, GroupsX, GroupsY, 1);
            }
            cells.SetCounterValue(0);
            ComputeBuffer.CopyCount(cells, args, sizeof(uint));
            hasTerrain = false;   // the display texture is redrawn on the next Step
            MoltenNodes = RockNodes = 0;
            MaxMoltenMetres = MoltenLitres = 0;
        }

        // One frame: the ground from the sandbox's terrain mesh, then `substeps` flow steps sharing dt.
        // sandboxToLocal maps sandbox space to the tray's local space (metres, up = +Y); sizeLocal is the pit.
        public void Step(Sandbox sandbox, Matrix4x4 sandboxToLocal, Vector2 sizeLocal, float dt, int substeps,
                         List<Vent> ventList)
        {
            nodeSpacing = new Vector2(sizeLocal.x / (Width - 1), sizeLocal.y / (Height - 1));
            halfSize = sizeLocal * 0.5f;
            shader.SetInts("Size", Width, Height);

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
                hasTerrain = true;
            }
            if (!hasTerrain) return;

            int count = 0;
            if (ventList != null)
            {
                float nodeArea = nodeSpacing.x * nodeSpacing.y;
                foreach (Vent v in ventList)
                {
                    if (count >= MaxVents) break;
                    float radiusNodes = Mathf.Max(1.2f, v.RadiusMetres / nodeSpacing.x);
                    // The vent adds (1 - d^2) of its centre rate over a disc: pi r^2 / 2 nodes' worth in all.
                    float centre = v.CubicMetresPerSecond / (nodeArea * Mathf.PI * radiusNodes * radiusNodes * 0.5f);
                    ventData[count++] = new Vector4(v.Uv.x * (Width - 1), v.Uv.y * (Height - 1), radiusNodes, centre);
                }
            }
            if (count > 0) vents.SetData(ventData, 0, 0, count);
            shader.SetInt("VentCount", count);
            shader.SetBuffer(kApply, "Vents", vents);

            substeps = Mathf.Max(1, substeps);
            shader.SetFloat("Dt", dt / substeps);
            shader.SetFloat("FlowRate", FlowRate);
            shader.SetFloat("Yield", YieldMetres);
            shader.SetFloat("ThickFlow", ThickFlowMetres);
            shader.SetFloat("CoolRate", CoolRate);
            shader.SetFloat("ThinCool", ThinCool);
            shader.SetFloat("RockSeconds", RockSeconds);
            shader.SetFloat("RockFade", RockFadeMetresPerSecond);
            shader.SetFloat("MinShow", MinShowMetres);
            for (int i = 0; i < substeps; i++)
            {
                shader.SetTexture(kFlux, "StateIn", stateA);
                shader.SetTexture(kFlux, "TerrainIn", terrain);
                shader.SetTexture(kFlux, "FluxOut", flux);
                shader.Dispatch(kFlux, GroupsX, GroupsY, 1);
                shader.SetTexture(kApply, "StateIn", stateA);
                shader.SetTexture(kApply, "FluxIn", flux);
                shader.SetTexture(kApply, "StateOut", stateB);
                shader.Dispatch(kApply, GroupsX, GroupsY, 1);
                RenderTexture t = stateA; stateA = stateB; stateB = t;
            }

            cells.SetCounterValue(0);
            shader.SetTexture(kGather, "StateIn", stateA);
            shader.SetBuffer(kGather, "Cells", cells);
            shader.Dispatch(kGather, GroupsX, GroupsY, 1);
            ComputeBuffer.CopyCount(cells, args, sizeof(uint));
            shader.SetTexture(kDisplay, "StateIn", stateA);
            shader.SetTexture(kDisplay, "TerrainIn", terrain);
            shader.SetTexture(kDisplay, "DisplayOut", display);
            shader.Dispatch(kDisplay, GroupsX, GroupsY, 1);

            if (Time.unscaledTime >= nextStats && !readbackPending)
            {
                nextStats = Time.unscaledTime + 1f;
                readbackPending = true;
                AsyncGPUReadback.Request(stateA, 0, OnStats);
            }
        }

        private void OnStats(AsyncGPUReadbackRequest request)
        {
            readbackPending = false;
            if (request.hasError || stateA == null) return;
            NativeArray<Vector4> data = request.GetData<Vector4>();
            int molten = 0, rock = 0;
            float max = 0, volume = 0;
            for (int i = 0; i < data.Length; i++)
            {
                Vector4 s = data[i];
                if (s.x > MinShowMetres) { molten++; volume += s.x; if (s.x > max) max = s.x; }
                else if (s.z > MinShowMetres) rock++;
            }
            MoltenNodes = molten;
            RockNodes = rock;
            MaxMoltenMetres = max;
            MoltenLitres = volume * nodeSpacing.x * nodeSpacing.y * 1000f;
            LastStatsTime = Time.unscaledTime;
        }

        // Adds the draw to a camera's tray buffer. trayToWorld: the tray's local space to the room.
        public void Draw(CommandBuffer buffer, Matrix4x4 trayToWorld, Vector3 lightDirection)
        {
            if (!hasTerrain || material == null) return;
            block.SetBuffer("_Cells", cells);
            block.SetTexture("_Display", display);
            block.SetVector("_Size", new Vector4(Width, Height, 0, 0));
            block.SetMatrix("_TrayToWorld", trayToWorld);
            block.SetVector("_Grid", new Vector4(nodeSpacing.x, nodeSpacing.y, halfSize.x, halfSize.y));
            block.SetFloat("_Bias", BiasMetres);
            block.SetFloat("_MinShow", MinShowMetres);
            block.SetVector("_LightDir", lightDirection);
            buffer.DrawProceduralIndirect(Matrix4x4.identity, material, 0, MeshTopology.Triangles, args, 0, block);
        }

        public void Release()
        {
            foreach (RenderTexture rt in new[] { terrain, stateA, stateB, flux, display })
                if (rt != null) rt.Release();
            terrain = stateA = stateB = flux = display = null;
            if (cells != null) cells.Release();
            if (args != null) args.Release();
            if (vents != null) vents.Release();
            cells = args = vents = null;
            if (material != null) Object.Destroy(material);
        }
    }
}
