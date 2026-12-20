//  
//  SandboxVRCamera.cs
//
//	Copyright 2021 SensiLab, Monash University <sensilab@monash.edu>
//
//  This file is part of sensilab-ar-sandbox.
//
//  sensilab-ar-sandbox is free software: you can redistribute it and/or modify
//  it under the terms of the GNU General Public License as published by
//  the Free Software Foundation, either version 3 of the License, or
//  (at your option) any later version.
// 
//  sensilab-ar-sandbox is distributed in the hope that it will be useful,
//  but WITHOUT ANY WARRANTY; without even the implied warranty of
//  MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
//  GNU General Public License for more details.
// 
//  You should have received a copy of the GNU General Public License
//  along with sensilab-ar-sandbox.  If not, see <https://www.gnu.org/licenses/>.
//


using UnityEngine;
using UnityEngine.Rendering;

namespace ARSandbox
{
    // Draws the sandbox terrain for a VR (or any perspective) camera, placed in the room at Placement
    // instead of in the projector's sandbox space. The other sandbox cameras (data, contour, projector)
    // keep working in sandbox space; this only changes where this camera sees the terrain.
    //
    // Uses CommandBuffers on camera events, which only exist in the built-in render pipeline. Set the
    // OpenXR render mode to Multi-pass: the sandbox shaders are not single-pass-instanced aware yet.
    [RequireComponent(typeof(Camera))]
    public class SandboxVRCamera : MonoBehaviour
    {
        public Sandbox Sandbox;
        // The sandpit's centre at sand-bed level, in the room. Local +Z runs along the sandbox's long-side "up"
        // direction (data Y), local +Y is up.
        public Transform Placement;
        // Width of the sandpit's long side in metres.
        public float SandpitWidthMetres = 1.0f;
        // Height scale relative to the horizontal scale. 1 = true proportions of the depth data.
        public float VerticalExaggeration = 0.5f;
        // Camera whose render material (normal, geology, black and white...) this view copies.
        // If empty, the first SandboxCamera in the scene is used.
        public SandboxCamera MirrorCamera;

        // ------ Sand look ------
        // The terrain is drawn as lit sand, with the map (contours and colours, or a simulation's view) over it.
        // Off: the map alone, as before the sand look. Set from the "Show sand" switch in Sandbox Settings.
        public bool ShowSand = true;
        // The sand button by the panel's move bar: plain sand with no map over it (one draw, cheapest), or the map
        // over the sand at MapOverlayOpacity. A running simulation still shows at half strength over plain sand.
        public bool SandOnly = false;
        private const string SandOnlyKey = "SandLook/SandOnly";
        // How opaque the map is over the sand (1 = the map alone, as before).
        [Range(0f, 1f)] public float MapOverlayOpacity = DefaultMapOverlayOpacity;
        // How much the terrain's lighting darkens the map, so its slopes read in 3D (0 = flat, as before).
        [Range(0f, 1f)] public float MapOverlayShading = 0.55f;
        // Size of one repeat of the sand texture, in metres.
        public float SandTileMetres = 0.25f;
        public Color SandTint = Color.white;
        [Range(0f, 1f)] public float SandAmbient = 0.42f;

        // ------ Level of detail ------
        // From further away, draw the terrain with a quarter of the points: once a mesh cell would be smaller
        // than this many pixels in the headset, the extra triangles cost a lot on a mobile GPU (tiny triangles
        // shade 2-4x the pixels) and add nothing you can see.
        public bool DistanceLod = true;
        public float LodMinCellPixels = 6f;
        // Pixels per radian at the centre of the headset's view (Quest 3 eye buffer ~1832 px over ~105 degrees).
        public float PixelsPerRadian = 1000f;
        public bool UsingCoarseMesh { get; private set; }

        public const float DefaultMapOverlayOpacity = 0.9f;
        // Set by a mode (gardening) that wants plain sand while it runs, without changing the saved choice. Static,
        // so every view of the sand (the headset's, a check's capture camera) follows it.
        public static bool ForceSandOnly;
        // Set by a mode (slime) whose own terrain shader draws the whole surface, lit and opaque: only that is drawn,
        // with no sand under or over it and no separate shading pass.
        public static bool ModeDrawsGround;
        // Set by the ant colony while its scent trails show: painted on the sand by the sand's own shader (R food,
        // G alarm, B home, over the pit). Null = none.
        public static Texture ScentOnSand;
        // Set while an ant nest is dug open (AntBurrows), which the sand's shader shows: over the map too, like the trails.
        public static bool BurrowsInSand;
        private const float ScentStrength = 1.3f;
        // Whether the contour map is showing (the sand button is off and the map isn't faded right down).
        public bool ContoursShowing
        {
            get
            {
                if (ContoursOnImagery && ShowSand) return true;   // a real place with its contour lines on
                return !SandOnly && !HideMapForImagery && (!ShowSand || MapOverlayOpacity > 0.15f);
            }
        }
        // When set (non-zero), the sand is lit from this direction (world, towards the light) instead of the
        // room's key light: the garden's sun.
        public static Vector3 LightDirectionOverride;
        // Set while real-world imagery is draped on the sand (RealTerrain) and its contour map is switched off: draw
        // the sand (with the imagery) and no map, like the sand button, without changing the saved choice.
        public static bool HideMapForImagery;
        // With real imagery: draw just the contour lines over it (in the sand shader), no height colours.
        public static bool ContoursOnImagery;
        // Dig layers: where the sand is dug below its starting surface (DepthSource.ReferenceTexture), the layers
        // underneath show: damp then wet sand, or for a real place soil, subsoil, clay and rock at their real depths.
        // Sand piled above the start shows as loose sand (or dirt). Saved; "Dig layers" on Sandbox Settings' General page.
        public static bool ShowDigLayers = true;
        // Tray metres per metre of real ground for a loaded real place (RealTerrain sets it, with the exaggeration);
        // 0 = plain sand.
        public static float LayerGroundScale;
        // 0..1: how much a real place's imagery colours its topsoil (RealTerrain: satellite photos only).
        public static float LayerImageTint;
        private const string DigLayersKey = "SandLook/DigLayers";
        public static void SetShowDigLayers(bool on)
        {
            ShowDigLayers = on;
            PlayerPrefs.SetInt(DigLayersKey, on ? 1 : 0);
            PlayerPrefs.Save();
        }
        private const string SandShaderPath = "SandLook/SandSurface";
        private const string SandTexturePath = "SandLook/SandAlbedo";
        private const string ShowSandKey = "SandLook/ShowSand";
        private const string OpacityKey = "SandLook/MapOverlayOpacity";
        private const int SandOnlyPass = 0, OverlayShadePass = 1, SandBlendPass = 2, ScentPass = 3;

        private Material sandMaterial;
        private bool sandMaterialFailed;
        private MaterialPropertyBlock sandBlock;
        private Light keyLight;

        private Camera vrCamera;
        private CommandBuffer drawSandboxBuffer;
        // Things standing on the sand (the fire simulation's plants, flames and smoke), drawn after the terrain
        // so see-through effects blend over it. Handlers add draws to the buffer; tray mapping comes from the
        // camera (TryGetSandboxToWorld). Static, so every view of the sand (a check's capture camera too) has them.
        public static event System.Action<SandboxVRCamera, CommandBuffer> DrawOnTray;
        private CommandBuffer drawOnTrayBuffer;
        private MaterialPropertyBlock propertyBlock;

        private void Start()
        {
            if (GetComponent<VRPerformance>() == null) gameObject.AddComponent<VRPerformance>();
            vrCamera = GetComponent<Camera>();
            drawSandboxBuffer = new CommandBuffer();
            drawSandboxBuffer.name = "Draw Sandbox (VR)";
            vrCamera.AddCommandBuffer(CameraEvent.AfterForwardOpaque, drawSandboxBuffer);
            drawOnTrayBuffer = new CommandBuffer { name = "Draw On Tray (VR)" };
            vrCamera.AddCommandBuffer(CameraEvent.AfterForwardOpaque, drawOnTrayBuffer);
            propertyBlock = new MaterialPropertyBlock();
            sandBlock = new MaterialPropertyBlock();
            ShowSand = PlayerPrefs.GetInt(ShowSandKey, ShowSand ? 1 : 0) == 1;
            SandOnly = PlayerPrefs.GetInt(SandOnlyKey, SandOnly ? 1 : 0) == 1;
            MapOverlayOpacity = Mathf.Clamp01(PlayerPrefs.GetFloat(OpacityKey, MapOverlayOpacity));
            ShowDigLayers = PlayerPrefs.GetInt(DigLayersKey, ShowDigLayers ? 1 : 0) == 1;
            AddSandLookSettingsTab();
            VRContourLabels.Attach(this);
        }

        public void SetShowSand(bool show)
        {
            ShowSand = show;
            PlayerPrefs.SetInt(ShowSandKey, show ? 1 : 0);
            PlayerPrefs.Save();
        }

        public void SetSandOnly(bool sandOnly)
        {
            SandOnly = sandOnly;
            PlayerPrefs.SetInt(SandOnlyKey, sandOnly ? 1 : 0);
            if (!ShowSand) SetShowSand(true);   // the button no longer turns the sand off
            PlayerPrefs.Save();
        }

        public void SetMapOverlayOpacity(float opacity)
        {
            MapOverlayOpacity = Mathf.Clamp01(opacity);
            PlayerPrefs.SetFloat(OpacityKey, MapOverlayOpacity);
            PlayerPrefs.Save();
        }

        // The sand rows on Sandbox Settings' General page (built at runtime, so the scene needn't change).
        private void AddSandLookSettingsTab()
        {
            var settings = FindFirstObjectByType<UI_SandboxSettings>(FindObjectsInactive.Include);
            if (settings == null || settings.GetComponent<UI_SandLookSettings>() != null) return;
            var tab = settings.gameObject.AddComponent<UI_SandLookSettings>();
            tab.Init(this, settings);
        }
        private void OnDestroy()
        {
            if (vrCamera != null && drawSandboxBuffer != null)
                vrCamera.RemoveCommandBuffer(CameraEvent.AfterForwardOpaque, drawSandboxBuffer);
            if (vrCamera != null && drawOnTrayBuffer != null)
                vrCamera.RemoveCommandBuffer(CameraEvent.AfterForwardOpaque, drawOnTrayBuffer);
            if (sandMaterial != null) Destroy(sandMaterial);
        }

        private bool mirrorSearched;

        private void OnPreRender()
        {
            if (drawSandboxBuffer == null) return;
            drawSandboxBuffer.Clear();
            if (drawOnTrayBuffer != null) drawOnTrayBuffer.Clear();
            if (Sandbox == null || !Sandbox.SandboxReady || Placement == null) return;
            if (DrawOnTray != null && drawOnTrayBuffer != null) DrawOnTray(this, drawOnTrayBuffer);

            // Every sandbox camera shares the Sandbox's material state, and the data/contour cameras switch it
            // to their own data materials. Select ours explicitly, or the headset view flickers between them.
            // (Looked for once: a scene search on every eye's render is slow.)
            if (MirrorCamera == null && !mirrorSearched)
            {
                mirrorSearched = true;
                MirrorCamera = FindFirstObjectByType<SandboxCamera>(FindObjectsInactive.Include);
            }
            Sandbox.SetRenderMaterial(MirrorCamera != null ? MirrorCamera.RenderMaterial : SandboxRenderMaterial.Normal);

            Material material;
            int totalVerts;
            Sandbox.GetSandboxProceduralMaterials(out material, out totalVerts);

            Matrix4x4 object2World = Placement.localToWorldMatrix * SandboxToPlacement();
            ComputeBuffer meshVertices = Sandbox.ProceduralVertexBuffer, meshUVs = Sandbox.ProceduralUVBuffer;
            int meshWidth = Sandbox.ProceduralMeshWidth;
            UsingCoarseMesh = false;
            ComputeBuffer coarseVertices, coarseUVs;
            int coarseWidth, coarseVerts;
            if (DistanceLod && meshWidth > 1 && WantCoarse(meshWidth)
                && Sandbox.TryGetCoarseMesh(out coarseVertices, out coarseUVs, out coarseWidth, out coarseVerts))
            {
                meshVertices = coarseVertices;
                meshUVs = coarseUVs;
                meshWidth = coarseWidth;
                totalVerts = coarseVerts;
                UsingCoarseMesh = true;
            }
            if (meshVertices != null)
            {
                propertyBlock.SetBuffer("VertexBuffer", meshVertices);
                propertyBlock.SetBuffer("UVBuffer", meshUVs);
                propertyBlock.SetInt("MeshWidth", meshWidth);
            }
            bool sand = ShowSand && EnsureSandMaterial() && meshVertices != null;
            // At 0% opacity the plain contour map is hidden, but simulations (water, fire...) always stay at least
            // half visible, since hiding them isn't what the slider is for.
            float chosenOpacity = (SandOnly || ForceSandOnly || HideMapForImagery) && sand ? 0f : MapOverlayOpacity;
            float mapOpacity = Sandbox.UsingCustomShader ? Mathf.Max(chosenOpacity, 0.5f) : chosenOpacity;
            bool drawMap = !sand || mapOpacity > 0f;
            if (ModeDrawsGround && Sandbox.UsingCustomShader) sand = false;   // after drawMap: the mode's shader is the map

            if (drawMap)
            {
                propertyBlock.SetMatrix("Mat_Object2World", object2World);
                drawSandboxBuffer.DrawProcedural(Matrix4x4.identity, material, 0, MeshTopology.Triangles, totalVerts, 1, propertyBlock);
            }
            if (!sand)
            {
                if ((ScentOnSand != null || BurrowsInSand) && !ModeDrawsGround && meshVertices != null && EnsureSandMaterial())
                {
                    SetSandProperties(object2World, 1f, meshVertices, meshUVs, meshWidth);
                    drawSandboxBuffer.DrawProcedural(Matrix4x4.identity, sandMaterial, ScentPass, MeshTopology.Triangles, totalVerts, 1, sandBlock);
                }
                return;
            }

            SetSandProperties(object2World, drawMap ? 1f - mapOpacity : 1f, meshVertices, meshUVs, meshWidth);
            if (!drawMap)
            {
                drawSandboxBuffer.DrawProcedural(Matrix4x4.identity, sandMaterial, SandOnlyPass, MeshTopology.Triangles, totalVerts, 1, sandBlock);
                return;
            }
            // Always drawn (even with no shading): it also sets the eye buffer's alpha to 1 over the terrain, so
            // the passthrough can't show through a map shader that writes alpha below 1.
            drawSandboxBuffer.DrawProcedural(Matrix4x4.identity, sandMaterial, OverlayShadePass, MeshTopology.Triangles, totalVerts, 1, sandBlock);
            if (mapOpacity < 1f)
                drawSandboxBuffer.DrawProcedural(Matrix4x4.identity, sandMaterial, SandBlendPass, MeshTopology.Triangles, totalVerts, 1, sandBlock);
            if (ScentOnSand != null || BurrowsInSand)
                drawSandboxBuffer.DrawProcedural(Matrix4x4.identity, sandMaterial, ScentPass, MeshTopology.Triangles, totalVerts, 1, sandBlock);
        }

        private bool EnsureSandMaterial()
        {
            if (sandMaterial != null) return true;
            if (sandMaterialFailed) return false;
            var shader = Resources.Load<Shader>(SandShaderPath);
            var texture = Resources.Load<Texture2D>(SandTexturePath);
            if (shader == null || !shader.isSupported || texture == null)
            {
                Debug.LogWarning("[SandboxVRCamera] Sand shader or texture missing or unsupported; drawing the map only");
                sandMaterialFailed = true;
                return false;
            }
            sandMaterial = new Material(shader) { name = "Sand Surface (VR)" };
            // Seen at grazing angles across the tray, so filter it well (also set in the import settings).
            texture.wrapMode = TextureWrapMode.Repeat;
            texture.filterMode = FilterMode.Trilinear;
            texture.anisoLevel = Mathf.Max(texture.anisoLevel, 8);
            sandMaterial.SetTexture("_SandTex", texture);
            return true;
        }

        // Whether a cell of the main mesh (meshWidth points across) would be under LodMinCellPixels where the
        // tray is nearest the camera. A little hysteresis stops it flicking between the two at the threshold.
        private bool WantCoarse(int meshWidth)
        {
            Vector3 eye = Camera.transform.position;
            Vector3 local = Placement.InverseTransformPoint(eye);
            Vector2 size = SandpitSizeMetres();
            Vector3 nearest = new Vector3(Mathf.Clamp(local.x, -size.x / 2, size.x / 2), Mathf.Clamp(local.y, 0f, 0.15f),
                                          Mathf.Clamp(local.z, -size.y / 2, size.y / 2));
            float distance = Mathf.Max(0.05f, Vector3.Distance(local, nearest));
            float cellPixels = size.x / (meshWidth - 1) / distance * PixelsPerRadian;
            float threshold = UsingCoarseLast ? LodMinCellPixels * 1.2f : LodMinCellPixels;
            UsingCoarseLast = cellPixels < threshold;
            return UsingCoarseLast;
        }
        private bool UsingCoarseLast;

        private void SetSandProperties(Matrix4x4 object2World, float sandAlpha, ComputeBuffer vertices, ComputeBuffer uvs, int meshWidth)
        {
            Vector2 size = SandpitSizeMetres();
            float fine = Mathf.Max(0.01f, SandTileMetres);
            float coarse = fine * 3.7f;
            sandBlock.SetMatrix("Mat_Object2World", object2World);
            sandBlock.SetBuffer("VertexBuffer", vertices);
            sandBlock.SetBuffer("UVBuffer", uvs);
            sandBlock.SetInt("MeshWidth", meshWidth);
            sandBlock.SetVector("_SandTiling", new Vector4(size.x / fine, size.y / fine, size.x / coarse, size.y / coarse));
            sandBlock.SetVector("_SandLightDir", LightDirection());
            sandBlock.SetColor("_SandTint", SandTint);
            sandBlock.SetFloat("_SandAmbient", SandAmbient);
            sandBlock.SetFloat("_SandAlpha", sandAlpha);
            sandBlock.SetFloat("_OverlayShading", MapOverlayShading);
            Matrix4x4 toRef = Matrix4x4.Translate(new Vector3(0.5f, 0f, 0.5f))
                              * Matrix4x4.Scale(new Vector3(1f / size.x, 1f, 1f / size.y))
                              * Placement.worldToLocalMatrix;
            sandBlock.SetMatrix("_SandRefMatrix", toRef);
            Texture reference = ShowDigLayers ? Sandbox.DepthSource.ReferenceTexture : null;
            if (reference != null)
            {
                sandBlock.SetTexture("_SandRefTex", reference);
                sandBlock.SetVector("_SandLayers", new Vector4(1f, HeightToMetres(1f), LayerGroundScale, LayerImageTint));
            }
            else sandBlock.SetVector("_SandLayers", Vector4.zero);
            if (ScentOnSand != null) sandBlock.SetTexture("_SandScentTex", ScentOnSand);
            sandBlock.SetFloat("_SandScentAmount", ScentOnSand != null ? ScentStrength : 0f);
            // Contour lines drawn over real imagery (no height colours): metres between major lines, minor lines
            // per major + 1.
            if (ContoursOnImagery)
            {
                float metresPerUnit = HeightToMetres(1f) / Mathf.Max(1f, Sandbox.DepthSource.FarDepth - Sandbox.DepthSource.NearDepth);
                sandBlock.SetVector("_SandContours", new Vector4(1f, Sandbox.MajorContourSpacing * metresPerUnit,
                                                                 Sandbox.MinorContours + 1, 1.6f));
            }
            else sandBlock.SetVector("_SandContours", Vector4.zero);
        }

        // Towards the room's key light (the one that lights the tray), so the sand matches the tray.
        public Vector4 LightDirection()
        {
            if (LightDirectionOverride.sqrMagnitude > 1e-6f) return LightDirectionOverride.normalized;
            if (keyLight == null)
            {
                var go = GameObject.Find(VRRoomLayout.KeyLightName);
                keyLight = go != null ? go.GetComponent<Light>() : RenderSettings.sun;
            }
            Vector3 toLight = keyLight != null ? -keyLight.transform.forward
                                               : (Quaternion.Euler(VRRoomLayout.DefaultKeyLightEuler) * Vector3.back);
            return toLight.normalized;
        }

        // ------ Geometry helpers for hand interaction (Placement-local metres) ------
        // Size of the sandpit in metres: x = width (data X), y = depth (data Y).
        public Vector2 SandpitSizeMetres()
        {
            Point frame = Sandbox.DepthSource.GetFrameSize();
            return new Vector2(SandpitWidthMetres, SandpitWidthMetres * frame.y / (float)frame.x);
        }
        // Height in metres above the sand bed of a normalised DepthSource height (0..1).
        public float HeightToMetres(float height01)
        {
            Point frame = Sandbox.DepthSource.GetFrameSize();
            float s = SandpitWidthMetres / (frame.x * Sandbox.MESH_XY_STRIDE.x);
            float range = (Sandbox.DepthSource.FarDepth - Sandbox.DepthSource.NearDepth) * Sandbox.MESH_Z_SCALE;
            return height01 * range * s * VerticalExaggeration;
        }
        // World point -> sandpit uv (0..1 inside the pit) and height above the sand bed in metres.
        public Vector2 WorldToSandpit(Vector3 world, out float metresAboveBed)
        {
            Vector3 local = Placement.InverseTransformPoint(world);
            Vector2 size = SandpitSizeMetres();
            metresAboveBed = local.y;
            return new Vector2(local.x / size.x + 0.5f, local.z / size.y + 0.5f);
        }

        // Sandbox space -> room (world) space, for drawing sandbox-space objects (water droplets) on the tray.
        public bool TryGetSandboxToWorld(out Matrix4x4 sandboxToWorld)
        {
            sandboxToWorld = Matrix4x4.identity;
            if (Sandbox == null || !Sandbox.SandboxReady || Placement == null) return false;
            sandboxToWorld = Placement.localToWorldMatrix * SandboxToPlacement();
            return true;
        }
        public Camera Camera
        {
            get { return vrCamera != null ? vrCamera : GetComponent<Camera>(); }
        }

        // Maps sandbox space (X/Y = data pixels * MESH_XY_STRIDE, Z = depth * MESH_Z_SCALE, larger Z = lower)
        // to Placement's local space in metres: centred on X/Z, sand bed (FarDepth) at Y = 0, up = +Y.
        private Matrix4x4 SandboxToPlacement()
        {
            Point frame = Sandbox.DepthSource.GetFrameSize();
            float width = frame.x * Sandbox.MESH_XY_STRIDE.x;
            float height = frame.y * Sandbox.MESH_XY_STRIDE.y;
            float zBase = Sandbox.DepthSource.FarDepth * Sandbox.MESH_Z_SCALE;

            float s = SandpitWidthMetres / width;
            float sz = s * VerticalExaggeration;

            Matrix4x4 m = Matrix4x4.zero;
            m.m00 = s;   m.m03 = -width / 2 * s;      // x -> x
            m.m12 = -sz; m.m13 = zBase * sz;          // -z -> y
            m.m21 = s;   m.m23 = -height / 2 * s;     // y -> z
            m.m33 = 1;
            return m;
        }
    }
}
