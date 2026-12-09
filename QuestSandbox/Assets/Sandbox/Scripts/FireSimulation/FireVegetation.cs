//
//  FireVegetation.cs
//
//  Trees, shrubs and grass on the sand for the fire simulation, with flames where it burns, smoke and embers
//  after the fire front passes, and charred plants behind it. Added to the FireSimulation at runtime, so the
//  scene needn't change.
//
//  Everything stays on the GPU: FireVegetation.compute reads the fire landscape and the terrain mesh once a frame
//  and appends the plants, flames and smoke to buffers; each is then one DrawMeshInstancedIndirect on the tray
//  (SandboxVRCamera.DrawOnTray). Plants are low-poly meshes built here; flames and smoke are textureless quads.
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ARSandbox.FireSimulation
{
    public class FireVegetation : MonoBehaviour
    {
        public FireSimulation Fire;

        public bool ShowPlants = true;
        public bool ShowFlames = true;
        public bool ShowSmoke = true;

        // Plant cells along the sandpit's long side (fewer with Settings > General > Half resolution).
        public int CellsAcross = 72;
        // Height of a full-size tree in metres (shrubs and grass are fractions of it).
        public float TreeHeight = 0.06f;
        [Range(0f, 1f)] public float FlameChance = 0.45f;
        [Range(0f, 1f)] public float SmokeChance = 0.12f;
        // How long a cell keeps smoking and glowing after its flames go out.
        public float SmokeSeconds = 3f;

        private const string ResourceFolder = "FireVegetation/";
        private const int Trees = 0, Shrubs = 1, Grass = 2, Flames = 3, Smoke = 4, Kinds = 5;
        private const int InstanceStride = 32;

        private ComputeShader placeShader;
        private int placeKernel = -1;
        private Material[] materials;   // per kind (flames and smoke share one, as two passes)
        private Mesh[] meshes;
        private MaterialPropertyBlock[] blocks;
        private ComputeBuffer[] instances;
        private ComputeBuffer heat, args;
        private uint[] argsData;
        private int gridX, gridY;
        private bool placedThisFrame, failed;
        private Transform keyLight;
        private SandboxVRCamera sceneCamera;

        private void OnEnable()
        {
            if (Fire == null) Fire = GetComponent<FireSimulation>();
            SandboxVRCamera.DrawOnTray += DrawOnTray;
        }

        private void OnDisable()
        {
            SandboxVRCamera.DrawOnTray -= DrawOnTray;
            ReleaseBuffers();
        }

        private void OnDestroy()
        {
            // Smoke shares the flames' material and quad.
            for (int i = 0; i < Smoke; i++)
            {
                if (materials != null && materials[i] != null) Destroy(materials[i]);
                if (meshes != null && meshes[i] != null) Destroy(meshes[i]);
            }
        }

        private bool EnsureResources()
        {
            if (placeShader != null) return true;
            if (failed) return false;
            placeShader = Resources.Load<ComputeShader>(ResourceFolder + "FireVegetation");
            Shader plant = Resources.Load<Shader>(ResourceFolder + "FirePlant");
            Shader effect = Resources.Load<Shader>(ResourceFolder + "FireEffect");
            if (placeShader == null || plant == null || effect == null || !plant.isSupported || !effect.isSupported
                || !SystemInfo.supportsComputeShaders || !SystemInfo.supportsInstancing)
            {
                Debug.LogWarning("[FireVegetation] Shaders missing or unsupported; no plants or flames");
                placeShader = null;
                failed = true;
                return false;
            }
            placeKernel = placeShader.FindKernel("CS_PlaceVegetation");
            materials = new Material[Kinds];
            // Per kind: foliage colour, how burnt foliage shrinks (width, height), sway, culling. (Set on the
            // materials, not a property block: culling is render state.)
            materials[Trees] = PlantMaterial(plant, "Fire Trees", new Color(0.13f, 0.32f, 0.12f), 0.22f, 0.85f, 0.0025f, CullMode.Back);
            materials[Shrubs] = PlantMaterial(plant, "Fire Shrubs", new Color(0.24f, 0.4f, 0.14f), 0.6f, 0.45f, 0.0012f, CullMode.Back);
            materials[Grass] = PlantMaterial(plant, "Fire Grass", new Color(0.46f, 0.58f, 0.2f), 0.8f, 0.3f, 0.0015f, CullMode.Off);
            materials[Flames] = materials[Smoke] = new Material(effect) { name = "Fire Effects" };
            meshes = new Mesh[Kinds];
            meshes[Trees] = FireVegetationMeshes.Tree();
            meshes[Shrubs] = FireVegetationMeshes.Shrub();
            meshes[Grass] = FireVegetationMeshes.GrassTuft();
            meshes[Flames] = meshes[Smoke] = FireVegetationMeshes.Quad();

            blocks = new MaterialPropertyBlock[Kinds];
            for (int i = 0; i < Kinds; i++) blocks[i] = new MaterialPropertyBlock();
            return true;
        }

        private static Material PlantMaterial(Shader shader, string name, Color foliage, float burntRadial, float burntHeight,
                                              float sway, CullMode cull)
        {
            var m = new Material(shader) { name = name };
            m.SetColor("_Foliage", foliage);
            m.SetFloat("_BurntRadial", burntRadial);
            m.SetFloat("_BurntHeight", burntHeight);
            m.SetFloat("_Sway", sway);
            m.SetFloat("_Cull", (float)cull);
            return m;
        }

        private void EnsureBuffers(int x, int y)
        {
            if (instances != null && gridX == x && gridY == y) return;
            ReleaseBuffers();
            gridX = x;
            gridY = y;
            int count = x * y;
            instances = new ComputeBuffer[Kinds];
            for (int i = 0; i < Kinds; i++)
                instances[i] = new ComputeBuffer(count, InstanceStride, ComputeBufferType.Append);
            heat = new ComputeBuffer(count, sizeof(float));
            heat.SetData(new float[count]);
            args = new ComputeBuffer(Kinds * 5, sizeof(uint), ComputeBufferType.IndirectArguments);
            argsData = new uint[Kinds * 5];
            for (int i = 0; i < Kinds; i++)
            {
                argsData[i * 5 + 0] = meshes[i].GetIndexCount(0);
                argsData[i * 5 + 1] = 0;
                argsData[i * 5 + 2] = meshes[i].GetIndexStart(0);
                argsData[i * 5 + 3] = meshes[i].GetBaseVertex(0);
                argsData[i * 5 + 4] = 0;
            }
            args.SetData(argsData);
        }

        private void ReleaseBuffers()
        {
            if (instances != null) foreach (ComputeBuffer b in instances) b.Release();
            instances = null;
            if (heat != null) heat.Release();
            heat = null;
            if (args != null) args.Release();
            args = null;
        }

        private void LateUpdate()
        {
            placedThisFrame = false;
            if (!ShowPlants && !ShowFlames && !ShowSmoke) return;
            if (Fire == null || Fire.Sandbox == null || !Fire.Sandbox.SandboxReady) return;
            RenderTexture landscape = Fire.CurrentLandscape;
            ComputeBuffer vertices = Fire.Sandbox.ProceduralVertexBuffer, uvs = Fire.Sandbox.ProceduralUVBuffer;
            int meshWidth = Fire.Sandbox.ProceduralMeshWidth;
            if (landscape == null || vertices == null || uvs == null || meshWidth < 2) return;
            int meshHeight = vertices.count / meshWidth;
            if (meshHeight < 2 || !EnsureResources()) return;

            // Grid over the pit, cells about square.
            int across = SimQuality.HalfResolution ? Mathf.Max(8, CellsAcross * 3 / 4) : CellsAcross;
            float aspect = (meshHeight - 1) / (float)(meshWidth - 1);
            int x = across, y = Mathf.Max(2, Mathf.RoundToInt(across * aspect));
            EnsureBuffers(x, y);

            for (int i = 0; i < Kinds; i++)
            {
                instances[i].SetCounterValue(0);
            }
            ComputeShader cs = placeShader;
            cs.SetBuffer(placeKernel, "VertexBuffer", vertices);
            cs.SetBuffer(placeKernel, "UVBuffer", uvs);
            cs.SetInt("MeshWidth", meshWidth);
            cs.SetInt("MeshHeight", meshHeight);
            cs.SetTexture(placeKernel, "FireLandscape", landscape);
            cs.SetInt("FireSizeX", landscape.width);
            cs.SetInt("FireSizeY", landscape.height);
            cs.SetInt("GridX", x);
            cs.SetInt("GridY", y);
            cs.SetInt("SeedOffset", Mathf.FloorToInt(Fire.RandomSeed) & 0xffff);
            cs.SetFloat("HeatFade", Time.deltaTime / Mathf.Max(0.1f, SmokeSeconds));
            cs.SetFloat("PlantHeight", TreeHeight);
            cs.SetFloat("SmokeChance", SmokeChance);
            cs.SetFloat("FlameChance", FlameChance);
            cs.SetBuffer(placeKernel, "Heat", heat);
            cs.SetBuffer(placeKernel, "Trees", instances[Trees]);
            cs.SetBuffer(placeKernel, "Shrubs", instances[Shrubs]);
            cs.SetBuffer(placeKernel, "Grass", instances[Grass]);
            cs.SetBuffer(placeKernel, "Flames", instances[Flames]);
            cs.SetBuffer(placeKernel, "Smoke", instances[Smoke]);
            cs.Dispatch(placeKernel, Mathf.CeilToInt(x * y / 64f), 1, 1);
            for (int i = 0; i < Kinds; i++)
                ComputeBuffer.CopyCount(instances[i], args, (i * 5 + 1) * sizeof(uint));
            placedThisFrame = true;
        }

        private void DrawOnTray(SandboxVRCamera vrCamera, CommandBuffer buffer)
        {
            if (!placedThisFrame || !isActiveAndEnabled || vrCamera.Placement == null) return;
            Matrix4x4 sandboxToWorld;
            if (!vrCamera.TryGetSandboxToWorld(out sandboxToWorld)) return;
            Matrix4x4 placementToWorld = vrCamera.Placement.localToWorldMatrix;
            Vector4 light = LightDirection();
            Vector3 wind = WindDrift(vrCamera.Placement);

            for (int i = 0; i < Kinds; i++)
            {
                bool plant = i <= Grass;
                if (plant && !ShowPlants || i == Flames && !ShowFlames || i == Smoke && !ShowSmoke) continue;
                MaterialPropertyBlock block = blocks[i];
                block.SetBuffer("Instances", instances[i]);
                block.SetMatrix("_SandboxToWorld", sandboxToWorld);
                block.SetMatrix("_PlacementToWorld", placementToWorld);
                if (plant) block.SetVector("_LightDir", light);
                else block.SetVector("_Wind", wind);
                int pass = i == Smoke ? 1 : 0;
                buffer.DrawMeshInstancedIndirect(meshes[i], 0, materials[i], pass, args, i * 5 * sizeof(uint), block);
            }
        }

        // For checks: how many trees, shrubs, grass tufts, flames and smoke puffs were placed last frame. Reads back
        // from the GPU, so not for every frame.
        public int[] ReadCounts()
        {
            if (args == null) return null;
            var data = new uint[Kinds * 5];
            args.GetData(data);
            var counts = new int[Kinds];
            for (int i = 0; i < Kinds; i++) counts[i] = (int)data[i * 5 + 1];
            return counts;
        }

        // Towards the room's key light, like the sand's lighting.
        private Vector4 LightDirection()
        {
            if (keyLight == null)
            {
                GameObject go = GameObject.Find(VRRoomLayout.KeyLightName);
                if (go != null) keyLight = go.transform;
                else if (RenderSettings.sun != null) keyLight = RenderSettings.sun.transform;
            }
            Vector3 toLight = keyLight != null ? -keyLight.forward : (Quaternion.Euler(VRRoomLayout.DefaultKeyLightEuler) * Vector3.back);
            return toLight.normalized;
        }

        // How far smoke drifts over one loop, in world metres. The simulation's wind spreads fire towards
        // (-cos a, sin a) in data x/y, which is Placement-local x/z.
        private Vector3 WindDrift(Transform placement)
        {
            if (Fire == null || Fire.WindSpeed <= 0f) return Vector3.zero;
            float a = Fire.WindDirection * Mathf.Deg2Rad;
            Vector3 local = new Vector3(-Mathf.Cos(a), 0f, Mathf.Sin(a)) * Mathf.Min(Fire.WindSpeed, 3f) * 0.04f;
            return placement.TransformVector(local);
        }
    }

    // Low-poly plant meshes, about 1 unit tall, base at the origin, flat shaded. Colour alpha: 1 foliage, 0 trunk.
    // uv.y: height up the plant (0..1).
    public static class FireVegetationMeshes
    {
        public static Mesh Tree()
        {
            var b = new Builder();
            b.Prism(0.06f, 0f, 0.36f, 6, 0f);                 // trunk
            b.Cone(0.36f, 0.22f, 0.68f, 7, 1f, 0.0f);         // lower canopy
            b.Cone(0.27f, 0.48f, 1.0f, 7, 1f, 0.45f);         // upper canopy
            return b.ToMesh("Fire Tree");
        }

        public static Mesh Shrub()
        {
            var b = new Builder();
            // A squashed, slightly lumpy icosahedron sitting on the sand.
            float t = (1f + Mathf.Sqrt(5f)) / 2f;
            Vector3[] v =
            {
                new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0),
                new Vector3(0, -1, t), new Vector3(0, 1, t), new Vector3(0, -1, -t), new Vector3(0, 1, -t),
                new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1),
            };
            int[] f =
            {
                0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11, 1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8,
                3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9, 4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1,
            };
            for (int i = 0; i < v.Length; i++)
            {
                Vector3 n = v[i].normalized * (0.9f + 0.2f * Mathf.Abs(Mathf.Sin(i * 2.3f)));
                v[i] = new Vector3(n.x * 0.62f, n.y * 0.5f + 0.48f, n.z * 0.62f);
            }
            for (int i = 0; i < f.Length; i += 3) b.Tri(v[f[i]], v[f[i + 1]], v[f[i + 2]], 1f);
            return b.ToMesh("Fire Shrub");
        }

        public static Mesh GrassTuft()
        {
            var b = new Builder();
            const int blades = 5;
            for (int i = 0; i < blades; i++)
            {
                float a = i * Mathf.PI * 2f / blades + 0.4f * Mathf.Sin(i * 3.1f);
                Vector3 dir = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                Vector3 side = new Vector3(-dir.z, 0, dir.x);
                float h = 0.75f + 0.25f * Mathf.Sin(i * 1.7f + 0.5f);
                Vector3 root = dir * 0.12f;
                Vector3 tip = dir * (0.35f + 0.1f * (i % 2)) + Vector3.up * h;
                b.Tri(root - side * 0.08f, tip, root + side * 0.08f, 1f);
            }
            return b.ToMesh("Fire Grass");
        }

        public static Mesh Quad()
        {
            var mesh = new Mesh { name = "Fire Effect Quad" };
            mesh.vertices = new[] { new Vector3(-0.5f, 0, 0), new Vector3(0.5f, 0, 0), new Vector3(-0.5f, 1, 0), new Vector3(0.5f, 1, 0) };
            mesh.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) };
            mesh.triangles = new[] { 0, 2, 1, 1, 2, 3 };
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1000f);
            return mesh;
        }

        private class Builder
        {
            private readonly List<Vector3> verts = new List<Vector3>();
            private readonly List<Vector3> normals = new List<Vector3>();
            private readonly List<Color> colours = new List<Color>();
            private readonly List<Vector2> uvs = new List<Vector2>();
            private readonly List<int> tris = new List<int>();
            private float top = 1f;

            public void Tri(Vector3 a, Vector3 b, Vector3 c, float foliage)
            {
                Vector3 n = Vector3.Cross(b - a, c - a).normalized;
                foreach (Vector3 p in new[] { a, b, c })
                {
                    tris.Add(verts.Count);
                    verts.Add(p);
                    normals.Add(n);
                    colours.Add(new Color(1, 1, 1, foliage));
                    uvs.Add(new Vector2(0, p.y));
                }
            }

            public void Prism(float radius, float y0, float y1, int sides, float foliage)
            {
                for (int i = 0; i < sides; i++)
                {
                    Vector3 a = Ring(radius, i, sides), b = Ring(radius, i + 1, sides);
                    Vector3 a0 = a + Vector3.up * y0, b0 = b + Vector3.up * y0, a1 = a + Vector3.up * y1, b1 = b + Vector3.up * y1;
                    Tri(a0, a1, b1, foliage);
                    Tri(a0, b1, b0, foliage);
                }
            }

            public void Cone(float radius, float y0, float y1, int sides, float foliage, float twist)
            {
                Vector3 apex = Vector3.up * y1;
                for (int i = 0; i < sides; i++)
                {
                    Vector3 a = Ring(radius, i + twist, sides) + Vector3.up * y0;
                    Vector3 b = Ring(radius, i + 1 + twist, sides) + Vector3.up * y0;
                    Tri(a, apex, b, foliage);
                    Tri(a, b, Vector3.up * y0, foliage);   // underside
                }
            }

            private static Vector3 Ring(float radius, float i, int sides)
            {
                float a = i * Mathf.PI * 2f / sides;
                return new Vector3(Mathf.Cos(a) * radius, 0, Mathf.Sin(a) * radius);
            }

            public Mesh ToMesh(string name)
            {
                var mesh = new Mesh { name = name };
                mesh.SetVertices(verts);
                mesh.SetNormals(normals);
                mesh.SetColors(colours);
                mesh.SetUVs(0, uvs);
                mesh.SetTriangles(tris, 0);
                // Drawn by instance positions the shader works out; never culled by these bounds.
                mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1000f);
                return mesh;
            }
        }
    }
}
