//
//  AntColonyGround.cs
//
//  The ant colony's ground, in place of the contour map: dirt and grass, with beach sand at the water's edge,
//  as the original ant sandbox drew it. A texture over the whole pit is baked from the colony's height grid,
//  strip by strip whenever the sand changes (AntGround.shader) and draped on the sand through SandSurface.shader's imagery input
//  (_SandImageTex, the one real places use), with the map hidden (SandboxVRCamera.ForceSandOnly) while it's on.
//  A loaded real place keeps its own imagery: the ground isn't applied then.
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using UnityEngine;

namespace ARSandbox.AntColony
{
    public class AntColonyGround
    {
        // Texels along the pit's longer side.
#if UNITY_ANDROID && !UNITY_EDITOR
        public int Resolution = 1024;
#else
        public int Resolution = 2048;
#endif
        // It's only baked when the sand or the water changes, and then over a few frames: this many grid rows read
        // each frame, then this many strips drawn, one a frame.
        public int RowsPerFrame = 64;
        public int Strips = 8;
        public Vector3 TileMetres = new Vector3(0.22f, 0.12f, 0.2f);   // dirt, grass, sand

        private Material material;
        private RenderTexture ground;
        private Texture2D heightTex;
        private ushort[] halfs;
        private bool applied, failed;
        private int heightsSeen = -1, rowsRead, strip = -1;     // strip -1: reading rows or nothing to do
        private Vector4 levelsSeen;
        private bool baking, baked;

        public bool Baking { get { return baking; } }

        public bool Applied { get { return applied; } }

        private static bool RealPlaceLoaded
        {
            get { return ARSandbox.RealTerrain.RealTerrain.Instance != null && ARSandbox.RealTerrain.RealTerrain.Instance.Loaded; }
        }

        // Call every frame the mode runs: `on` puts the ground on the sand (and keeps it up to date), off takes
        // it away.
        public void Update(AntColonySim sim, SandboxVRCamera vr, Vector2 sizeMetres, bool on)
        {
            bool realPlace = RealPlaceLoaded;
            if (!on || realPlace || sim == null || !sim.HeightsReady || vr == null || vr.Placement == null || !Ensure(sim, sizeMetres))
            {
                Remove();
                return;
            }
            var levels = new Vector4(sim.WaterHeight, sim.LowHeight, sim.HighHeight, 0);
            if (!baking && (heightsSeen != sim.HeightVersion || levels != levelsSeen || !baked))
            {
                baking = true;
                heightsSeen = sim.HeightVersion;
                levelsSeen = levels;
                rowsRead = 0;
                strip = -1;
            }
            if (baking)
            {
                // The first one all at once, so there's never an empty ground on the sand.
                do BakeStep(sim, sizeMetres); while (baking && !baked);
            }
            Matrix4x4 toPit = Matrix4x4.Translate(new Vector3(0.5f, 0f, 0.5f))
                              * Matrix4x4.Scale(new Vector3(1f / sizeMetres.x, 1f, 1f / sizeMetres.y))
                              * vr.Placement.worldToLocalMatrix;
            Shader.SetGlobalMatrix("_SandImageMatrix", toPit);
            Shader.SetGlobalTexture("_SandImageTex", ground);
            Shader.SetGlobalFloat("_SandImageAmount", 1f);
            SandboxVRCamera.ForceSandOnly = true;
            applied = true;
        }

        public void Remove()
        {
            if (!applied) return;
            applied = false;
            SandboxVRCamera.ForceSandOnly = false;
            // A real place loaded meanwhile has put its own imagery up; leave it.
            if (!RealPlaceLoaded) Shader.SetGlobalFloat("_SandImageAmount", 0f);
        }

        private bool Ensure(AntColonySim sim, Vector2 size)
        {
            if (failed) return false;
            if (material == null)
            {
                Shader shader = Resources.Load<Shader>("AntColony/AntGround");
                Texture2D dirt = Resources.Load<Texture2D>("AntColony/GroundDirt");
                Texture2D grass = Resources.Load<Texture2D>("AntColony/GroundGrass");
                Texture2D sand = Resources.Load<Texture2D>("AntColony/GroundSand");
                if (shader == null || !shader.isSupported || dirt == null || grass == null || sand == null)
                {
                    Debug.LogWarning("[AntColony] Ground shader or textures missing; the map stays on the sand");
                    failed = true;
                    return false;
                }
                material = new Material(shader) { name = "Ant Colony Ground" };
                material.SetTexture("_DirtTex", dirt);
                material.SetTexture("_GrassTex", grass);
                material.SetTexture("_SandTex", sand);
            }

            int w = size.x >= size.y ? Resolution : Mathf.Max(64, Mathf.RoundToInt(Resolution * size.x / size.y));
            int h = size.x >= size.y ? Mathf.Max(64, Mathf.RoundToInt(Resolution * size.y / size.x)) : Resolution;
            if (ground == null || ground.width != w || ground.height != h)
            {
                if (ground != null) { ground.Release(); Object.Destroy(ground); }
                ground = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
                {
                    name = "Ant Colony Ground", useMipMap = true, autoGenerateMips = false,
                    wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 4,
                };
                ground.Create();
                baked = baking = false;
            }

            int gw = sim.HeightGridWidth, gh = sim.HeightGridHeight;
            if (heightTex == null || heightTex.width != gw || heightTex.height != gh)
            {
                if (heightTex != null) Object.Destroy(heightTex);
                bool halfOk = SystemInfo.SupportsTextureFormat(TextureFormat.RHalf);
                heightTex = new Texture2D(gw, gh, halfOk ? TextureFormat.RHalf : TextureFormat.RFloat, false, true)
                {
                    name = "Ant Colony Heights", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear,
                };
                halfs = halfOk ? new ushort[gw * gh] : null;
            }
            return true;
        }

        // A frame's worth of baking.
        private void BakeStep(AntColonySim sim, Vector2 size)
        {
            int gw = sim.HeightGridWidth, gh = sim.HeightGridHeight;
            if (strip < 0)
            {
                float[] heights = sim.HeightGrid;
                int to = Mathf.Min(gh, rowsRead + RowsPerFrame);
                if (halfs != null) for (int i = rowsRead * gw; i < to * gw; i++) halfs[i] = Mathf.FloatToHalf(heights[i]);
                rowsRead = to;
                if (rowsRead < gh) return;
                if (halfs != null) heightTex.SetPixelData(halfs, 0); else heightTex.SetPixelData(heights, 0);
                heightTex.Apply(false);
                strip = 0;
                return;
            }

            material.SetTexture("_HeightTex", heightTex);
            // Texel i of the grid is sim unit i: pit uv u is unit u * Width, at texture uv (u * Width + 0.5) / gw.
            material.SetVector("_HeightMap", new Vector4(sim.Width / gw, sim.Height / gh, 0.5f / gw, 0.5f / gh));
            material.SetVector("_PitSize", new Vector4(size.x, size.y, 0, 0));
            material.SetVector("_Tiles", TileMetres);
            material.SetVector("_Levels", levelsSeen);
            float y0 = (float)strip / Strips, y1 = (float)(strip + 1) / Strips;
            RenderTexture before = RenderTexture.active;
            Graphics.SetRenderTarget(ground);
            GL.PushMatrix();
            GL.LoadOrtho();
            material.SetPass(0);
            GL.Begin(GL.QUADS);
            GL.TexCoord2(0, y0); GL.Vertex3(0, y0, 0);
            GL.TexCoord2(0, y1); GL.Vertex3(0, y1, 0);
            GL.TexCoord2(1, y1); GL.Vertex3(1, y1, 0);
            GL.TexCoord2(1, y0); GL.Vertex3(1, y0, 0);
            GL.End();
            GL.PopMatrix();
            RenderTexture.active = before;
            if (++strip < Strips) return;
            ground.GenerateMips();
            baking = false;
            baked = true;
        }

        public void Release()
        {
            Remove();
            if (material != null) Object.Destroy(material);
            if (ground != null) { ground.Release(); Object.Destroy(ground); }
            if (heightTex != null) Object.Destroy(heightTex);
            baked = baking = false;
            material = null;
            ground = null;
            heightTex = null;
        }
    }
}
