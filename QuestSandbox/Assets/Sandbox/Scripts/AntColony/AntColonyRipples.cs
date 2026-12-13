//
//  AntColonyRipples.cs
//
//  Ripples on the ant colony's water: a wave-equation height field over the pit (one cell every CellMetres),
//  stepped on the GPU (AntRipples.compute) at a fixed rate and stirred by fingers moving through the water.
//  Cells that aren't water (a mask from the colony's heights, refreshed a few rows a frame) stay flat, so waves
//  bounce off the shore. The water's shader takes its surface normal from it (AntOverlay.shader); only the
//  surface is shaded, the water stays flat. A few seconds after the last stir it stops stepping.
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using UnityEngine;

namespace ARSandbox.AntColony
{
    public class AntColonyRipples
    {
        public float CellMetres = 0.006f;
        public float StepSeconds = 1f / 60f;
        // How fast ripples spread. Slower than real ones (about 0.25 m/s at their slowest), so the pit's water looks
        // like a lake seen from above, not a tray of it.
        public float WaveMetresPerSecond = 0.12f;
        public float FadeSeconds = 0.7f;        // ripples lose about two thirds of their movement in this time
        public float SleepSeconds = 5f;
        public const int MaxDrops = 16;

        public int Width { get; private set; }
        public int Height { get; private set; }
        public Texture Texture { get { return state != null ? state[current] : null; } }
        public bool Active { get { return awakeFor > 0; } }
        public int DropsLastFrame { get; private set; }
        public Texture2D WetMask { get { return wetTex; } }

        private RenderTexture[] state;
        private int current;
        private Texture2D wetTex;
        private byte[] wet;
        private ComputeShader compute;
        private int kernel;
        private Vector2 size;
        private float accumulator, awakeFor;
        private int nextWetRow, wetRowsLeft, wetHeights = -1;
        private float wetLevel = float.NaN;
        private bool failed;
        private readonly Vector4[] drops = new Vector4[MaxDrops];
        private int dropCount;

        public bool Ensure(Vector2 sizeMetres)
        {
            if (failed) return false;
            if (compute == null)
            {
                compute = Resources.Load<ComputeShader>("AntColony/AntRipples");
                if (compute == null || !SystemInfo.supportsComputeShaders || !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RGHalf))
                {
                    Debug.LogWarning("[AntColony] Ripple compute shader missing or unsupported; the water stays still");
                    compute = null;
                    failed = true;
                    return false;
                }
                kernel = compute.FindKernel("Step");
            }
            if (state != null && (sizeMetres - size).sqrMagnitude < 1e-8f) return true;
            size = sizeMetres;
            Width = Mathf.Max(8, Mathf.CeilToInt(size.x / CellMetres));
            Height = Mathf.Max(8, Mathf.CeilToInt(size.y / CellMetres));
            ReleaseTextures();
            state = new RenderTexture[2];
            for (int k = 0; k < 2; k++)
            {
                state[k] = new RenderTexture(Width, Height, 0, RenderTextureFormat.RGHalf, RenderTextureReadWrite.Linear)
                {
                    name = "Ant Colony Ripples " + k, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear,
                    enableRandomWrite = true,
                };
                state[k].Create();
            }
            wetTex = new Texture2D(Width, Height, TextureFormat.R8, false, true)
            {
                name = "Ant Colony Water Mask", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Point,
            };
            wet = new byte[Width * Height];
            wetTex.SetPixelData(wet, 0);
            wetTex.Apply(false);
            nextWetRow = 0;
            wetHeights = -1;
            wetRowsLeft = 0;
            Clear();
            return true;
        }

        public void Clear()
        {
            awakeFor = 0;
            dropCount = 0;
            if (state == null) return;
            foreach (RenderTexture rt in state)
            {
                RenderTexture before = RenderTexture.active;
                RenderTexture.active = rt;
                GL.Clear(false, true, Color.clear);
                RenderTexture.active = before;
            }
        }

        // A push down on the water at tray-local (px, pz) metres, spread over `radiusMetres` (negative pulls up).
        public void Disturb(float px, float pz, float strength, float radiusMetres)
        {
            if (state == null || dropCount >= MaxDrops) return;
            drops[dropCount++] = new Vector4((px + size.x * 0.5f) / CellMetres - 0.5f, (pz + size.y * 0.5f) / CellMetres - 0.5f,
                                             Mathf.Max(1.6f, radiusMetres / CellMetres), strength);
            awakeFor = SleepSeconds;
        }

        // Which cells are water: gone over a few rows a frame after the sand or the water level changes, and uploaded
        // once all have been done.
        public void UpdateWet(AntColonySim sim, int rows)
        {
            if (state == null) return;
            float water = sim.WaterHeight;
            if (wetRowsLeft <= 0)
            {
                if (wetHeights == sim.HeightVersion && wetLevel == water) return;
                wetHeights = sim.HeightVersion;
                wetLevel = water;
                wetRowsLeft = Height;
            }
            float unitsPerCell = CellMetres / AntColonySim.UnitMetres;
            for (int r = 0; r < rows && wetRowsLeft > 0; r++)
            {
                int y = nextWetRow;
                float sy = (y + 0.5f) * unitsPerCell;
                int o = y * Width;
                for (int x = 0; x < Width; x++)
                {
                    bool w = water >= 0 && x > 0 && y > 0 && x < Width - 1 && y < Height - 1
                             && sim.HeightAt((x + 0.5f) * unitsPerCell, sy) < water;
                    wet[o + x] = (byte)(w ? 255 : 0);
                }
                nextWetRow = (nextWetRow + 1) % Height;
                if (--wetRowsLeft == 0)
                {
                    wetTex.SetPixelData(wet, 0);
                    wetTex.Apply(false);
                }
            }
        }

        public void Update(float dt)
        {
            DropsLastFrame = dropCount;
            if (state == null) return;
            if (awakeFor <= 0) { accumulator = 0; return; }
            awakeFor -= dt;
            if (awakeFor <= 0) { Clear(); return; }
            accumulator += Mathf.Min(dt, 0.05f);
            int steps = 0;
            compute.SetTexture(kernel, "Wet", wetTex);
            compute.SetInt("Width", Width);
            compute.SetInt("Height", Height);
            // Courant number squared (the scheme needs it under 0.5), and the movement kept each step.
            float courant = WaveMetresPerSecond * StepSeconds / CellMetres;
            compute.SetFloat("Stiffness", Mathf.Min(0.45f, courant * courant));
            compute.SetFloat("Keep", Mathf.Exp(-StepSeconds / FadeSeconds));
            compute.SetVectorArray("Drops", drops);
            int gx = (Width + 7) / 8, gy = (Height + 7) / 8;
            while (accumulator >= StepSeconds && steps < 8)
            {
                compute.SetInt("DropCount", steps == 0 ? dropCount : 0);
                int next = 1 - current;
                compute.SetTexture(kernel, "Source", state[current]);
                compute.SetTexture(kernel, "Result", state[next]);
                compute.Dispatch(kernel, gx, gy, 1);
                current = next;
                accumulator -= StepSeconds;
                steps++;
            }
            if (steps == 8) accumulator = Mathf.Min(accumulator, StepSeconds);
            if (steps > 0) dropCount = 0;
        }

        private void ReleaseTextures()
        {
            if (state != null) foreach (RenderTexture rt in state) if (rt != null) { rt.Release(); Object.Destroy(rt); }
            if (wetTex != null) Object.Destroy(wetTex);
            state = null;
            wetTex = null;
        }

        public void Release()
        {
            ReleaseTextures();
        }
    }
}
