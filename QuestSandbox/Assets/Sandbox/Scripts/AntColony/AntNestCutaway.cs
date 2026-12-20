//
//  AntNestCutaway.cs
//
//  The ant nest cutaway: stand the cutaway frame (AntCutawayTool) in the sand and the sand on your side of it is
//  taken away for the frame's width, like a trench dug up to a sheet of glass, so you look at a cross-section of
//  the ground. The cut faces (the back, the two sides and the floor of the trench) show the soil and every tunnel
//  and chamber of the nests (AntNestTunnels) where they cross it, with the ants walking through them. It works
//  while the frame is held too, so you can sweep it through the sand. The side of the frame the sand is taken
//  from follows where you stand.
//
//  The sand, the ant hills, the water and the ants on the surface are hidden inside the trench by a clip box the
//  shaders share (the global keyword SANDBOX_CUT and _SandCutMatrix: SandSurface, AntBody and AntOverlay test them). The faces
//  are a mesh rebuilt each frame on the sand's heights, drawn with AntCutaway.shader, which works out the tunnels
//  per pixel from the few capsules near the cut.
//
//  While the frame is held it's a portal instead: look through it and you see into the ground below, as if the
//  sand were dark glass, with the tunnels, chambers, ants, eggs and stores glowing through (AntPortal.shader marks
//  the window, AntTunnelXray.shader draws what's underground only there). No angle to set: tilt it, move it, or
//  move your head.
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ARSandbox.AntColony
{
    public class AntNestCutaway : MonoBehaviour
    {
        public AntColonyMode Mode;
        public AntCutawayTool Tool;
        // The trench: as wide as the frame, this deep on the viewer's side.
        public float TrenchDepthMetres = 0.11f;
        public int Columns = 64;
        public float TopLipMetres = 0.0025f;
        // See-through tunnels: how far behind the face they're shown.
        public bool ShowXray = true;
        public int MaxXrayAnts = 40;
        public float XrayDepthMetres = 0.09f;
        public Color XrayTunnelColour = new Color(1f, 0.55f, 0.2f, 1.25f);
        public Color XrayAntColour = new Color(0.08f, 0.05f, 0.03f, 2.2f);
        public int MaxSegments = 128;
        // The held portal: how far beyond the window things are shown, how many ants, and their colour (light, on
        // the dark soil).
        public float PortalDepthMetres = 0.7f;
        public int MaxPortalAnts = 60;
        public Color PortalAntColour = new Color(1f, 0.9f, 0.7f, 2.2f);
        public Color PortalSoilColour = new Color(0.13f, 0.085f, 0.05f, 0.97f);
        // For checks: where to look from (world), instead of the main camera.
        public static Vector3? ViewFromOverride;

        public AntNestTunnels Tunnels { get { return tunnels; } }
        public bool Cutting { get; private set; }
        // The frame is held and working as a portal.
        public bool Portaling { get; private set; }
        // Main-thread cost of the last frame's tunnel digging and walking, and of building the cut (ms).
        public float LastTunnelMs { get; private set; }
        public float LastCutMs { get; private set; }
        private readonly System.Diagnostics.Stopwatch timer = new System.Diagnostics.Stopwatch();

        private readonly AntNestTunnels tunnels = new AntNestTunnels();
        private readonly AntBurrows burrows = new AntBurrows();
        public AntBurrows Burrows { get { return burrows; } }
        private Material faceMaterial, antMaterial;
        private Mesh faceMesh;
        private Mesh[,] antMeshes;
        private Mesh queenMesh;
        private readonly List<Vector3> verts = new List<Vector3>();
        private readonly List<Vector3> normals = new List<Vector3>();
        private readonly List<Vector2> uvs = new List<Vector2>();
        private readonly List<int> tris = new List<int>();
        private Vector4[] segments;
        private int segmentCount;
        private MaterialPropertyBlock faceBlock;
        // One draw per walk frame, foragers then soldiers, then the queen.
        private const int Slots = AntColonyMeshes.AntFrames * 2 + 1, QueenSlot = Slots - 1, MaxPerSlot = 256;
        private readonly Matrix4x4[][] antMatrices = new Matrix4x4[Slots][];
        private readonly Vector4[][] antColours = new Vector4[Slots][];
        private readonly int[] antCounts = new int[Slots];
        private readonly MaterialPropertyBlock[] antBlocks = new MaterialPropertyBlock[Slots];
        private Transform keyLight;
        // The see-through view: tube pieces, joints and ants behind the face.
        private const int MaxXray = 512;
        private Material xrayMaterial;
        private Mesh tubeMesh, ballMesh;
        private readonly Matrix4x4[] tubeAt = new Matrix4x4[MaxXray], ballAt = new Matrix4x4[MaxXray];
        private readonly Vector4[] tubeColours = new Vector4[MaxXray], ballColours = new Vector4[MaxXray];
        private int tubeCount, ballCount;
        private readonly Matrix4x4[][] xrayAntAt = new Matrix4x4[AntColonyMeshes.AntFrames][];
        private readonly Vector4[] xrayAntColours = new Vector4[MaxPerSlot];
        private readonly int[] xrayAntCounts = new int[AntColonyMeshes.AntFrames];
        private MaterialPropertyBlock tubeBlock, ballBlock;
        private readonly MaterialPropertyBlock[] xrayAntBlocks = new MaterialPropertyBlock[AntColonyMeshes.AntFrames];
        // What's in the rooms: eggs in the nursery, food in the pantry (slot 0 eggs, 1 + type for food), on the face
        // and see-through behind it.
        private const int ItemSlots = 2 + FoodSource.Types, PreySlot = ItemSlots - 1, MaxItems = 128;
        public int MaxStoresShown = 96;
        // The queen underground, small enough to have room in her chamber.
        public Color QueenFaceColour = new Color(0.85f, 0.2f, 0.5f);
        public Color QueenXrayColour = new Color(1f, 0.15f, 0.55f, 2.6f);   // hot pink: nothing else is
        public float QueenScale = AntColonyRenderer.QueenLengthMetres;
        public int MaxEggsShown = 40;
        private Mesh[] itemMeshes;
        private readonly Matrix4x4[][] itemAt = new Matrix4x4[ItemSlots][];
        private readonly Vector4[][] itemColours = new Vector4[ItemSlots][];
        private readonly int[] itemCounts = new int[ItemSlots];
        private readonly MaterialPropertyBlock[] itemBlocks = new MaterialPropertyBlock[ItemSlots];
        private readonly Matrix4x4[][] xrayItemAt = new Matrix4x4[ItemSlots][];
        private readonly Vector4[][] xrayItemColours = new Vector4[ItemSlots][];
        private readonly int[] xrayItemCounts = new int[ItemSlots];
        private readonly MaterialPropertyBlock[] xrayItemBlocks = new MaterialPropertyBlock[ItemSlots];
        // Tints for the food meshes on the face (seeds, sugar and crumbs are tinted; fruit has its own colours), and
        // their colours see-through.
        private static readonly Color[] FoodTint =
        {
            Color.white, new Color(0.34f, 0.2f, 0.08f), new Color(0.97f, 0.97f, 0.95f), new Color(0.85f, 0.56f, 0.22f), new Color(0.2f, 0.25f, 0.62f), Color.white,
        };
        private static readonly Color[] FoodXray =
        {
            new Color(0.85f, 0.15f, 0.3f, 1.4f), new Color(0.6f, 0.4f, 0.18f, 1.4f), new Color(1f, 1f, 1f, 1.4f),
            new Color(0.9f, 0.6f, 0.25f, 1.4f), new Color(0.3f, 0.35f, 0.9f, 1.4f), new Color(0.95f, 0.2f, 0.2f, 1.4f),
        };
        private static readonly Color EggColour = new Color(0.97f, 0.95f, 0.86f, 0f);
        private static readonly Color EggXray = new Color(1f, 0.98f, 0.9f, 1.5f);

        private static readonly int XrayMatrixId = Shader.PropertyToID("_XrayMatrix");
        private static readonly int XrayWorldToTrayId = Shader.PropertyToID("_XrayWorldToTray");
        private readonly Vector4[] xrayTop = new Vector4[8];
        private bool failed, forcedSandOnly;
        private Material portalMaterial;
        private Mesh quadMesh;
        private MaterialPropertyBlock portalBlock, queenXrayBlock;
        private Matrix4x4 portalQuad, trayToPortal;
        private float portalGround, xrayGround;
        private readonly Matrix4x4[] queenXrayAt = new Matrix4x4[1];
        private readonly Vector4[] queenXrayColour = new Vector4[1];
        private int queenXrayCount;
        // She's shown on the cut face this frame (so not see-through behind it as well).
        private bool queenOnFace;
        private bool antColoursPortal;
        private float side = 1f;

        // The cut in tray-local space: centre of the frame's foot (on the bed), its across axis and the normal
        // towards the open side.
        private Vector3 cutCentre, cutRight, cutNormal;
        private float cutWidth;
        private Vector2 half;

        private const int AntFrames = AntColonyMeshes.AntFrames;
        private const string CutKeyword = "SANDBOX_CUT";
        private static readonly int CutMatrixId = Shader.PropertyToID("_SandCutMatrix");

        // Made by AntColonyMode.Build: the cutaway, and its frame on the tool shelf (a copy of the bucket).
        public static AntNestCutaway Build(AntColonyMode mode)
        {
            var cut = mode.gameObject.AddComponent<AntNestCutaway>();
            cut.Mode = mode;
            var bucket = FindFirstObjectByType<BucketTool>(FindObjectsInactive.Include);
            if (bucket == null) { Debug.LogWarning("[AntColony] No bucket to copy; no nest cutaway frame"); return cut; }
            cut.Tool = Gardening.HeldToolBuilder.CloneBucket<AntCutawayTool>(bucket, "Nest Cutaway", mode.transform);
            cut.Tool.Cutaway = cut;
            cut.Tool.BuildShape(FindToolMaterial(bucket));
            return cut;
        }

        private static Material FindToolMaterial(BucketTool bucket)
        {
            foreach (Renderer r in bucket.GetComponentsInChildren<Renderer>(true))
                if (r.sharedMaterial != null) return r.sharedMaterial;
            return null;
        }

        private void OnEnable()
        {
            SandboxVRCamera.DrawOnTray += DrawOnTray;
        }

        private void OnDisable()
        {
            SandboxVRCamera.DrawOnTray -= DrawOnTray;
            StopCut();
            tunnels.Clear(Mode != null ? Mode.Sim : null);
            burrows.Clear();
        }

        private void OnDestroy()
        {
            SandboxVRCamera.DrawOnTray -= DrawOnTray;
            StopCut();
            if (faceMaterial != null) Destroy(faceMaterial);
            if (antMaterial != null) Destroy(antMaterial);
            if (faceMesh != null) Destroy(faceMesh);
        }

        private bool Ensure()
        {
            if (faceMaterial != null) return true;
            if (failed) return false;
            Shader face = Resources.Load<Shader>("AntColony/AntCutaway");
            Shader body = Resources.Load<Shader>("AntColony/AntBody");
            if (face == null || body == null || !face.isSupported || !SystemInfo.supportsInstancing)
            {
                Debug.LogWarning("[AntColony] Cutaway shader missing; no nest cutaway");
                failed = true;
                return false;
            }
            faceMaterial = new Material(face) { name = "Ant Nest Cutaway" };
            faceMaterial.SetTexture("_DirtTex", Resources.Load<Texture2D>("AntColony/GroundDirt"));
            antMaterial = new Material(body) { name = "Ant Nest Ants", enableInstancing = true };
            antMaterial.SetFloat("_IgnoreCut", 1f);
            faceMesh = new Mesh { name = "Ant Nest Cutaway", indexFormat = IndexFormat.UInt32 };
            faceMesh.MarkDynamic();
            faceBlock = new MaterialPropertyBlock();
            segments = new Vector4[MaxSegments * 2];
            antMeshes = new Mesh[2, AntFrames];
            for (int f = 0; f < AntFrames; f++)
            {
                antMeshes[0, f] = AntColonyMeshes.Ant(AntColonyMeshes.Forager, f, false);
                antMeshes[1, f] = AntColonyMeshes.Ant(AntColonyMeshes.Soldier, f, false);
            }
            queenMesh = AntColonyMeshes.Ant(AntColonyMeshes.Queen, 0, false);
            itemMeshes = new Mesh[ItemSlots];
            var egg = new AntColonyMeshes.Builder();
            egg.Ellipsoid(Vector3.zero, new Vector3(0.55f, 0.5f, 0.9f), 4, 8, EggColour);
            itemMeshes[0] = egg.ToMesh("Ant Egg");
            for (int t = 0; t < FoodSource.Types; t++)
                itemMeshes[1 + t] = t == FoodSource.Blueberries ? AntColonyMeshes.Berry()
                                  : t == FoodSource.Strawberry ? AntColonyMeshes.StrawberryPiece()
                                  : t == FoodSource.Raspberry ? AntColonyMeshes.RaspberryPiece() : AntColonyMeshes.Carried(t);
            itemMeshes[PreySlot] = AntColonyMeshes.Ant(AntColonyMeshes.Forager, 0, true);   // a dead animal, in bits
            for (int i = 0; i < ItemSlots; i++)
            {
                itemAt[i] = new Matrix4x4[MaxItems]; itemColours[i] = new Vector4[MaxItems]; itemBlocks[i] = new MaterialPropertyBlock();
                xrayItemAt[i] = new Matrix4x4[MaxItems]; xrayItemColours[i] = new Vector4[MaxItems]; xrayItemBlocks[i] = new MaterialPropertyBlock();
            }
            Shader xray = Resources.Load<Shader>("AntColony/AntTunnelXray");
            if (xray != null && xray.isSupported)
            {
                xrayMaterial = new Material(xray) { name = "Ant Tunnel X-ray", enableInstancing = true };
                tubeMesh = PrimitiveMesh(PrimitiveType.Cylinder);
                ballMesh = PrimitiveMesh(PrimitiveType.Sphere);
                tubeBlock = new MaterialPropertyBlock();
                ballBlock = new MaterialPropertyBlock();
                for (int f = 0; f < AntFrames; f++) { xrayAntAt[f] = new Matrix4x4[MaxPerSlot]; xrayAntBlocks[f] = new MaterialPropertyBlock(); }
                Color joint = XrayTunnelColour; joint.a *= 0.6f;
                for (int i = 0; i < MaxXray; i++) { tubeColours[i] = XrayTunnelColour; ballColours[i] = joint; }
                for (int i = 0; i < MaxPerSlot; i++) xrayAntColours[i] = XrayAntColour;
                Shader portal = Resources.Load<Shader>("AntColony/AntPortal");
                if (portal != null && portal.isSupported)
                {
                    portalMaterial = new Material(portal) { name = "Ant Nest Portal" };
                    quadMesh = PrimitiveMesh(PrimitiveType.Quad);
                    portalBlock = new MaterialPropertyBlock();
                }
                queenXrayBlock = new MaterialPropertyBlock();
            }
            for (int i = 0; i < Slots; i++)
            {
                antMatrices[i] = new Matrix4x4[MaxPerSlot];
                antColours[i] = new Vector4[MaxPerSlot];
                antBlocks[i] = new MaterialPropertyBlock();
            }
            return true;
        }

        private static Mesh PrimitiveMesh(PrimitiveType type)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            Mesh mesh = go.GetComponent<MeshFilter>().sharedMesh;
            Destroy(go);
            return mesh;
        }

        // After AntColonyMode has stepped the sim.
        private void LateUpdate()
        {
            AntColonySim sim = Mode != null ? Mode.Sim : null;
            if (sim == null || !sim.HeightsReady || Mode.VRCamera == null || Mode.VRCamera.Placement == null) { StopCut(); return; }
            Vector2 size = Mode.VRCamera.SandpitSizeMetres();
            half = size * 0.5f;
            timer.Restart();
            tunnels.Update(sim, size, Mathf.Min(Time.deltaTime, 0.1f));
            burrows.Update(sim, tunnels, size);
            LastTunnelMs = (float)timer.Elapsed.TotalMilliseconds;
            LastCutMs = 0f;
            // Without the frame (no bucket to copy) there's nothing to cut with.
            if (Tool == null) StopCut();
        }

        // Called by the frame every frame after it has been moved (HeldTool runs late).
        public void UpdateCut()
        {
            AntColonySim sim = Mode != null ? Mode.Sim : null;
            if (Tool == null || !Tool.isActiveAndEnabled || !isActiveAndEnabled || sim == null || !sim.HeightsReady || !Ensure() || Mode.VRCamera.Placement == null) { StopCut(); return; }
            Transform tray = Mode.VRCamera.Placement;
            half = Mode.VRCamera.SandpitSizeMetres() * 0.5f;
            // Held: a portal to look through, not a cut.
            if (Tool.IsHeld || Tool.Floating) { StopCut(); UpdatePortal(sim, tray); return; }
            Portaling = false;

            Vector3 centre = tray.InverseTransformPoint(Tool.transform.position);
            Vector3 right = tray.InverseTransformDirection(Tool.transform.right);
            right.y = 0;
            if (right.sqrMagnitude < 0.04f) { StopCut(); return; }   // lying flat: no cut
            right.Normalize();
            cutWidth = Tool.WidthMetres;
            float bottom = tray.InverseTransformPoint(Tool.FootWorld).y;
            bool overPit = Mathf.Abs(centre.x) < half.x + 0.01f && Mathf.Abs(centre.z) < half.y + 0.01f;
            float top = 0;
            for (int i = 0; i <= 8; i++)
            {
                Vector3 p = centre + right * cutWidth * (i / 8f - 0.5f);
                top = Mathf.Max(top, HeightAtLocal(sim, p));
            }
            if (!overPit || bottom > top + 0.004f || Tool.IsDocked && !Tool.Placed) { StopCut(); return; }

            // Open on the side the viewer is on (with some stickiness, so it doesn't flicker when edge on).
            Vector3 normal = Vector3.Cross(right, Vector3.up);
            Vector3 eye = ViewFromOverride.HasValue ? ViewFromOverride.Value : (Camera.main != null ? Camera.main.transform.position : tray.position + tray.forward * -1f);
            float facing = Vector3.Dot(tray.InverseTransformPoint(eye) - centre, normal);
            if (Mathf.Abs(facing) > 0.03f) side = Mathf.Sign(facing);
            cutNormal = normal * side;
            cutRight = right * side;
            cutCentre = new Vector3(centre.x, 0f, centre.z);

            // The clip box: x across (-1..1), z out from the face (0..1).
            Matrix4x4 boxToTray = Matrix4x4.identity;
            boxToTray.SetColumn(0, cutRight * (cutWidth * 0.5f));
            boxToTray.SetColumn(1, Vector3.up);
            boxToTray.SetColumn(2, cutNormal * TrenchDepthMetres);
            boxToTray.SetColumn(3, new Vector4(cutCentre.x, 0f, cutCentre.z, 1f));
            Shader.SetGlobalMatrix(CutMatrixId, (tray.localToWorldMatrix * boxToTray).inverse);
            Matrix4x4 xrayToTray = Matrix4x4.identity;
            xrayToTray.SetColumn(0, cutRight * (cutWidth * 0.5f));
            xrayToTray.SetColumn(1, Vector3.up);
            xrayToTray.SetColumn(2, -cutNormal * XrayDepthMetres);
            xrayToTray.SetColumn(3, new Vector4(cutCentre.x, 0f, cutCentre.z, 1f));
            xrayMatrix = (tray.localToWorldMatrix * xrayToTray).inverse;
            worldToTray = tray.worldToLocalMatrix;
            for (int i = 0; i < 32; i++)
            {
                Vector3 p = cutCentre + cutRight * (cutWidth * 0.5f * (i / 31f * 2f - 1f));
                xrayTop[i >> 2][i & 3] = OnPit(p) ? HeightAtLocal(sim, ClampToPit(p)) : 0f;
            }
            if (!Cutting) Shader.EnableKeyword(CutKeyword);
            Cutting = true;
            // The map shaders don't know the clip box; plain sand (or the ant ground) while cutting.
            if (!SandboxVRCamera.ForceSandOnly) { SandboxVRCamera.ForceSandOnly = true; forcedSandOnly = true; }

            timer.Restart();
            // The ground along the face, for darkening the see-through tunnels with depth.
            float topSum = 0f;
            for (int i = 0; i < 32; i++) topSum += xrayTop[i >> 2][i & 3];
            xrayGround = topSum / 32f;
            BuildFaces(sim);
            GatherSegments();
            GatherAnts(sim, tray.localToWorldMatrix);
            GatherXray(tray.localToWorldMatrix);
            GatherRooms(sim, tray.localToWorldMatrix);
            LastCutMs = (float)timer.Elapsed.TotalMilliseconds;
        }

        // ------ The held portal ------
        private void UpdatePortal(AntColonySim sim, Transform tray)
        {
            if (portalMaterial == null) { Portaling = false; return; }
            Transform t = Tool.transform;
            float iw = Tool.WidthMetres - Tool.RodMetres, ih = Tool.HeightMetres - Tool.RodMetres;
            Vector3 eye = ViewFromOverride.HasValue ? ViewFromOverride.Value : (Camera.main != null ? Camera.main.transform.position : t.position - t.forward);
            // Depth runs away from the eye, whichever way the frame faces.
            float away = Vector3.Dot(t.position - eye, t.forward) >= 0f ? 1f : -1f;
            Matrix4x4 portalToWorld = Matrix4x4.identity;
            portalToWorld.SetColumn(0, t.TransformVector(Vector3.right * iw * 0.5f));
            portalToWorld.SetColumn(1, t.TransformVector(Vector3.up * ih * 0.5f));
            portalToWorld.SetColumn(2, t.forward * away * PortalDepthMetres);
            Vector3 o = t.position;
            portalToWorld.SetColumn(3, new Vector4(o.x, o.y, o.z, 1f));
            xrayMatrix = portalToWorld.inverse;
            worldToTray = tray.worldToLocalMatrix;
            trayToPortal = xrayMatrix * tray.localToWorldMatrix;
            portalQuad = t.localToWorldMatrix * Matrix4x4.Scale(new Vector3(iw, ih, 1f));
            // The ground the window looks down onto: the sand's mean height (for where the soil shows).
            float sum = 0f;
            for (int i = 0; i < 8; i++)
                for (int j = 0; j < 8; j++)
                    sum += HeightAtLocal(sim, new Vector3(half.x * ((i + 0.5f) / 4f - 1f), 0f, half.y * ((j + 0.5f) / 4f - 1f)));
            portalGround = sum / 64f;
            // Depth is read from the sand over the colony's nest (it's often in a hill).
            if (tunnels.Networks.Count > 0)
            {
                Vector3 nest = tunnels.Networks[0].Nodes.Count > 0 ? tunnels.Networks[0].Nodes[0].P : Vector3.zero;
                xrayGround = HeightAtLocal(sim, nest);
            }
            else xrayGround = portalGround;
            Portaling = true;

            timer.Restart();
            segmentCount = 0;
            queenOnFace = false;
            for (int i = 0; i < Slots; i++) antCounts[i] = 0;
            Matrix4x4 trayToWorld = tray.localToWorldMatrix;
            GatherXray(trayToWorld);
            GatherRooms(sim, trayToWorld);
            LastCutMs = (float)timer.Elapsed.TotalMilliseconds;
        }

        // Within reach of what's shown: behind the face when cutting, beyond the window when a portal.
        private bool Shown(Vector3 p, float reach, Vector3 c, Vector3 r, Vector3 n, float w)
        {
            if (!Portaling) return Behind(p, reach, c, r, n, w);
            float z = trayToPortal.MultiplyPoint3x4(p).z;
            float rz = reach / PortalDepthMetres;
            return z > -rz && z < 1f + rz;
        }

        private void StopCut()
        {
            Portaling = false;
            if (Cutting) Shader.DisableKeyword(CutKeyword);
            Cutting = false;
            if (forcedSandOnly)
            {
                forcedSandOnly = false;
                // The ant ground sets it again next frame if it's on.
                SandboxVRCamera.ForceSandOnly = false;
            }
        }

        // The sand's height (tray metres above the bed) at a tray-local point, 0 off the pit or before the sim runs.
        public float SandHeightAtLocal(Vector3 local)
        {
            AntColonySim sim = Mode != null ? Mode.Sim : null;
            if (sim == null || !sim.HeightsReady || Mode.VRCamera == null) return 0f;
            half = Mode.VRCamera.SandpitSizeMetres() * 0.5f;
            return OnPit(local) ? HeightAtLocal(sim, local) : 0f;
        }

        private float HeightAtLocal(AntColonySim sim, Vector3 local)
        {
            return sim.HeightAt((local.x + half.x) / AntColonySim.UnitMetres, (local.z + half.y) / AntColonySim.UnitMetres);
        }

        private bool OnPit(Vector3 local)
        {
            return Mathf.Abs(local.x) <= half.x && Mathf.Abs(local.z) <= half.y;
        }

        private Vector3 ClampToPit(Vector3 local)
        {
            return new Vector3(Mathf.Clamp(local.x, -half.x, half.x), local.y, Mathf.Clamp(local.z, -half.y, half.y));
        }

        // ------ The faces ------
        private void BuildFaces(AntColonySim sim)
        {
            verts.Clear(); normals.Clear(); uvs.Clear(); tris.Clear();
            Vector3 c = cutCentre, r = cutRight, n = cutNormal;
            float w = cutWidth * 0.5f, d = TrenchDepthMetres;
            int sideColumns = Mathf.Max(8, Mathf.RoundToInt(Columns * d / cutWidth));
            // Back: from -w to +w along r at the frame. Faces the open side (+n).
            // Each wall runs a couple of millimetres past its corners, so no sliver shows where they meet.
            const float over = 0.002f;
            Wall(sim, c - r * (w + over), c + r * (w + over), Columns, n, 0f);
            // Sides: from the frame out to the trench's open end, facing in.
            Wall(sim, c + r * w + n * (d + over), c + r * w - n * over, sideColumns, -r, 1f);
            Wall(sim, c - r * w - n * over, c - r * w + n * (d + over), sideColumns, r, 1f);
            // The open end: soil under the sand there, facing back towards the frame (seen when looking past the frame).
            Wall(sim, c + r * (w + over) + n * d, c - r * (w + over) + n * d, Columns, -n, 1f);
            // Floor: the bed, a hair up.
            int b = verts.Count;
            Vector3[] corners = { c - r * w, c + r * w, c + r * w + n * d, c - r * w + n * d };
            foreach (Vector3 k in corners)
            {
                verts.Add(ClampToPit(k) + Vector3.up * 0.0004f);
                normals.Add(Vector3.up);
                uvs.Add(new Vector2(0.0004f, 2f));
            }
            tris.Add(b); tris.Add(b + 2); tris.Add(b + 1);
            tris.Add(b); tris.Add(b + 3); tris.Add(b + 2);

            faceMesh.Clear();
            faceMesh.SetVertices(verts);
            faceMesh.SetNormals(normals);
            faceMesh.SetUVs(0, uvs);
            faceMesh.SetTriangles(tris, 0, false);
            faceMesh.bounds = new Bounds(new Vector3(c.x, 0.1f, c.z), new Vector3(1f, 0.4f, 1f));
        }

        // A wall from a to b standing on the bed up to the sand, facing `facing`. uv: x the sand's height above,
        // y the face kind (0 back, 1 side, 2 floor).
        private void Wall(AntColonySim sim, Vector3 a, Vector3 b, int columns, Vector3 facing, float kind)
        {
            int start = verts.Count;
            for (int i = 0; i <= columns; i++)
            {
                Vector3 p = Vector3.Lerp(a, b, (float)i / columns);
                bool on = OnPit(p);
                Vector3 q = ClampToPit(p);
                // A little above the sand, so no gap shows between the face and the sand's edge behind it.
                float top = on ? Mathf.Max(0.0005f, HeightAtLocal(sim, q) + TopLipMetres) : 0f;
                verts.Add(new Vector3(q.x, -0.001f, q.z));
                verts.Add(new Vector3(q.x, top, q.z));
                normals.Add(facing); normals.Add(facing);
                uvs.Add(new Vector2(top, kind)); uvs.Add(new Vector2(top, kind));
            }
            for (int i = 0; i < columns; i++)
            {
                int k = start + i * 2;
                // Wound so the front faces `facing` (the shader draws both sides anyway).
                tris.Add(k); tris.Add(k + 1); tris.Add(k + 3);
                tris.Add(k); tris.Add(k + 3); tris.Add(k + 2);
            }
        }

        // The tunnel capsules near the trench, for the shader.
        private void GatherSegments()
        {
            segmentCount = 0;
            Vector3 c = cutCentre, r = cutRight, n = cutNormal;
            float w = cutWidth * 0.5f;
            foreach (TunnelNetwork net in tunnels.Networks)
            {
                if (roomOf.Length < net.Nodes.Count) roomOf = new int[Mathf.NextPowerOfTwo(net.Nodes.Count)];
                for (int i = 0; i < net.Nodes.Count; i++) roomOf[i] = -1;
                foreach (Room room in net.Rooms) { roomOf[room.A] = (int)room.Kind; roomOf[room.B] = (int)room.Kind; }
                for (int i = 0; i < net.Nodes.Count && segmentCount < MaxSegments; i++)
                {
                    TunnelNode node = net.Nodes[i];
                    if (node.Parent < 0 || node.Broken) continue;
                    TunnelNode parent = net.Nodes[node.Parent];
                    if (parent.Broken) continue;
                    float reach = Mathf.Max(node.R, parent.R) + 0.002f;
                    // Only the ones that a face cuts (the rest are hidden in the soil or were in the cut-away sand).
                    if (!CrossesFace(node.P, parent.P, c, r, n, w, reach)) continue;
                    // w: the section (0 tunnel, 1 + RoomKind) plus the radius, for the shaders' tints.
                    // Each end its own, so the tint fades along the piece joining a room to its tunnel.
                    segments[segmentCount * 2] = new Vector4(node.P.x, node.P.y, node.P.z, 1 + roomOf[i] + node.R);
                    segments[segmentCount * 2 + 1] = new Vector4(parent.P.x, parent.P.y, parent.P.z, 1 + roomOf[node.Parent] + parent.R);
                    segmentCount++;
                }
            }
        }

        private bool CrossesFace(Vector3 a, Vector3 b, Vector3 c, Vector3 r, Vector3 n, float w, float reach)
        {
            float ax = Vector3.Dot(a - c, r), bx = Vector3.Dot(b - c, r);
            float az = Vector3.Dot(a - c, n), bz = Vector3.Dot(b - c, n);
            float d = TrenchDepthMetres;
            // The back face (z = 0, |x| < w).
            if (Mathf.Min(az, bz) <= reach && Mathf.Max(az, bz) >= -reach && Mathf.Min(ax, bx) <= w + reach && Mathf.Max(ax, bx) >= -w - reach) return true;
            // The sides (x = +-w, 0 < z < d).
            bool alongSides = Mathf.Min(az, bz) <= d + reach && Mathf.Max(az, bz) >= -reach;
            if (alongSides && Mathf.Min(ax, bx) <= w + reach && Mathf.Max(ax, bx) >= w - reach) return true;
            if (alongSides && Mathf.Min(ax, bx) <= -w + reach && Mathf.Max(ax, bx) >= -w - reach) return true;
            return false;
        }

        private bool NearBox(Vector3 a, Vector3 b, Vector3 c, Vector3 r, Vector3 n, float w, float reach)
        {
            float ax = Vector3.Dot(a - c, r), bx = Vector3.Dot(b - c, r);
            float az = Vector3.Dot(a - c, n), bz = Vector3.Dot(b - c, n);
            if (Mathf.Min(ax, bx) > w + reach || Mathf.Max(ax, bx) < -w - reach) return false;
            if (Mathf.Min(az, bz) > TrenchDepthMetres + reach || Mathf.Max(az, bz) < -reach) return false;
            return true;
        }

        // ------ The ants in the cut ------
        private void GatherAnts(AntColonySim sim, Matrix4x4 trayToWorld)
        {
            for (int i = 0; i < Slots; i++) antCounts[i] = 0;
            Vector3 c = cutCentre, r = cutRight, n = cutNormal;
            float w = cutWidth * 0.5f;
            float length = AntColonyRenderer.AntLengthMetres;
            shownCount = 0;
            queenOnFace = false;
            // The queen rests in the founding chamber while she's home (not out founding a new nest).
            bool queenOut = sim.Queen != null && sim.Queen.Active && !sim.Queen.Digging;
            if (!queenOut)
            {
                foreach (TunnelNetwork net in tunnels.Networks)
                {
                    if (net.FoundingChamber < 0 || net.Nodes[net.FoundingChamber].Broken) continue;
                    TunnelNode ch = net.Nodes[net.FoundingChamber];
                    TunnelNode next = net.Nodes[Mathf.Min(net.FoundingChamber + 1, net.Nodes.Count - 1)];
                    Vector3 mid = Vector3.Lerp(ch.P, next.P, 0.5f);
                    Vector3 shown, along;
                    if (OnFace(mid, (next.P - ch.P).normalized, ch.R, c, r, n, w, out shown, out along))
                    {
                        queenOnFace = true;
                        AddAnt(QueenSlot, trayToWorld * Basis(shown, Vector3.up, along, AntColonyRenderer.QueenLengthMetres), QueenFaceColour);
                    }
                    break;
                }
            }
            foreach (TunnelAnt a in tunnels.Ants)
            {
                Vector3 pos, fwd, centre;
                float radius;
                tunnels.AntPose(a, out pos, out fwd, out radius, out centre);
                Vector3 shown, along;
                if (!OnFace(centre, fwd, radius, c, r, n, w, out shown, out along)) continue;
                // Not on top of another ant already shown.
                if (Crowded(shown)) continue;
                int frame = (a.Pause > 0 ? 0 : (int)(a.WalkPhase / (length * 0.12f)) + a.Variant) % AntFrames;
                int slot = (a.Soldier ? AntFrames : 0) + frame;
                float scale = a.Soldier ? AntColonyRenderer.SoldierLengthMetres : length;
                AddAnt(slot, trayToWorld * Basis(shown, Vector3.up, along, scale), a.Soldier ? AntColonyRenderer.SoldierColour : AntColonyRenderer.ForagerColour);
            }
        }

        private Matrix4x4 xrayMatrix, worldToTray;

        // ------ The see-through tunnels behind the face ------
        private void GatherXray(Matrix4x4 trayToWorld)
        {
            tubeCount = ballCount = 0;
            queenXrayCount = 0;
            for (int f = 0; f < AntFrames; f++) xrayAntCounts[f] = 0;
            if (!ShowXray || xrayMaterial == null) return;
            if (antColoursPortal != Portaling)
            {
                antColoursPortal = Portaling;
                for (int i = 0; i < MaxPerSlot; i++) xrayAntColours[i] = Portaling ? PortalAntColour : XrayAntColour;
            }
            Vector3 c = cutCentre, r = cutRight, n = cutNormal;
            float w = cutWidth * 0.5f;
            foreach (TunnelNetwork net in tunnels.Networks)
            {
                // Which room each node belongs to (-1: plain tunnel), for the colours.
                if (roomOf.Length < net.Nodes.Count) roomOf = new int[Mathf.NextPowerOfTwo(net.Nodes.Count)];
                for (int i = 0; i < net.Nodes.Count; i++) roomOf[i] = -1;
                foreach (Room room in net.Rooms) { roomOf[room.A] = (int)room.Kind; roomOf[room.B] = (int)room.Kind; }
                for (int i = 0; i < net.Nodes.Count; i++)
                {
                    TunnelNode node = net.Nodes[i];
                    if (node.Broken) continue;
                    if (Shown(node.P, node.R, c, r, n, w) && ballCount < MaxXray)
                    {
                        ballColours[ballCount] = SectionColour(roomOf[i], true);
                        ballAt[ballCount++] = trayToWorld * Matrix4x4.TRS(node.P, Quaternion.identity, Vector3.one * node.R * 2f);
                    }
                    if (node.Parent < 0 || tubeCount >= MaxXray) continue;
                    TunnelNode parent = net.Nodes[node.Parent];
                    if (parent.Broken) continue;
                    if (!Shown(node.P, node.R, c, r, n, w) && !Shown(parent.P, parent.R, c, r, n, w)) continue;
                    Vector3 d = parent.P - node.P;
                    float len = d.magnitude;
                    if (len < 1e-5f) continue;
                    float radius = Mathf.Min(node.R, parent.R);
                    tubeColours[tubeCount] = SectionColour(roomOf[i] >= 0 && roomOf[i] == roomOf[node.Parent] ? roomOf[i] : -1, false);
                    tubeAt[tubeCount++] = trayToWorld * Matrix4x4.TRS((node.P + parent.P) * 0.5f, Quaternion.FromToRotation(Vector3.up, d / len),
                                                                       new Vector3(radius * 2f, len * 0.5f, radius * 2f));
                }
            }
            // The queen, at home in her chamber.
            queenXrayCount = 0;
            bool queenOut = (!Portaling && queenOnFace) || Mode.Sim.Queen != null && Mode.Sim.Queen.Active && !Mode.Sim.Queen.Digging;
            if (!queenOut)
            {
                foreach (TunnelNetwork net in tunnels.Networks)
                {
                    if (net.FoundingChamber < 0 || net.Nodes[net.FoundingChamber].Broken) continue;
                    TunnelNode ch = net.Nodes[net.FoundingChamber];
                    TunnelNode next = net.Nodes[Mathf.Min(net.FoundingChamber + 1, net.Nodes.Count - 1)];
                    Vector3 mid = Vector3.Lerp(ch.P, next.P, 0.5f) + Vector3.down * ch.R * 0.5f;
                    if (!Shown(mid, 0f, c, r, n, w)) break;
                    queenXrayAt[0] = trayToWorld * Basis(mid, Vector3.up, (next.P - ch.P).normalized, QueenScale);
                    queenXrayColour[0] = QueenXrayColour;
                    queenXrayCount = 1;
                    break;
                }
            }
            const float length = AntColonyRenderer.AntLengthMetres;
            int xrayAntsShown = 0;
            foreach (TunnelAnt a in tunnels.Ants)
            {
                Vector3 pos, fwd, centre;
                float radius;
                tunnels.AntPose(a, out pos, out fwd, out radius, out centre);
                if (!Shown(centre, 0f, c, r, n, w) || xrayAntsShown >= (Portaling ? MaxPortalAnts : MaxXrayAnts)) continue;
                xrayAntsShown++;
                int frame = (a.Pause > 0 ? 0 : (int)(a.WalkPhase / (length * 0.12f)) + a.Variant) % AntFrames;
                int k = xrayAntCounts[frame];
                if (k >= MaxPerSlot) continue;
                xrayAntAt[frame][k] = trayToWorld * Basis(pos, Vector3.up, fwd, length);
                xrayAntCounts[frame] = k + 1;
            }
        }

        // Colour-coded sections: plain tunnels orange, the queen's chamber purple, nurseries pale blue, pantries
        // green, resting rooms yellow. Joints a little fainter than tubes, so they don't bead up.
        public Color QueenRoomColour = new Color(0.85f, 0.35f, 1f, 1.5f);
        public Color NurseryColour = new Color(0.45f, 0.8f, 1f, 1.5f);
        public Color PantryColour = new Color(0.4f, 1f, 0.35f, 1.5f);
        public Color RestColour = new Color(1f, 0.9f, 0.3f, 1.3f);
        private int[] roomOf = new int[64];

        private Vector4 SectionColour(int kind, bool joint)
        {
            Color col = kind == (int)RoomKind.Queen ? QueenRoomColour : kind == (int)RoomKind.Nursery ? NurseryColour
                      : kind == (int)RoomKind.Pantry ? PantryColour : kind == (int)RoomKind.Rest ? RestColour : XrayTunnelColour;
            if (joint) col.a *= kind >= 0 ? 0.8f : 0.6f;
            return col;
        }

        // ------ What's in the rooms ------
        private void GatherRooms(AntColonySim sim, Matrix4x4 trayToWorld)
        {
            for (int i = 0; i < ItemSlots; i++) { itemCounts[i] = 0; xrayItemCounts[i] = 0; }
            if (tunnels.Networks.Count == 0) return;
            // The colony's own nest (the first) holds its eggs and stores.
            TunnelNetwork net = tunnels.Networks[0];
            int nurseries = net.Count(RoomKind.Nursery), pantries = net.Count(RoomKind.Pantry);
            int eggs = Mathf.Min(sim.EggCount, MaxEggsShown);
            // Before there's a nursery, the queen keeps her eggs with her.
            RoomKind eggRoom = nurseries > 0 ? RoomKind.Nursery : RoomKind.Queen;
            int eggRooms = Mathf.Max(1, nurseries);
            for (int i = 0; i < eggs; i++)
            {
                Room room = NthRoom(net, eggRoom, i % eggRooms);
                if (room != null) PlaceItem(net, room, i / eggRooms, 0, 0.0019f, EggColour, EggXray, trayToWorld);
            }
            // The colony's store (AntColonySim.Stored, oldest first): the newest MaxStoresShown of it.
            List<StoredFood> stores = sim.Stored;
            if (pantries > 0)
            {
                int first = Mathf.Max(0, stores.Count - MaxStoresShown);
                for (int i = first; i < stores.Count; i++)
                {
                    int type = stores[i].Type, k = i - first;
                    Room room = NthRoom(net, RoomKind.Pantry, k % pantries);
                    if (room == null) continue;
                    if (type < 0 || type >= FoodSource.Types)
                        PlaceItem(net, room, k / pantries, PreySlot, 0.006f, new Color(0.3f, 0.22f, 0.15f), new Color(0.35f, 0.25f, 0.15f, 1.4f), trayToWorld);
                    else
                        PlaceItem(net, room, k / pantries, 1 + type, FoodSource.IsLarge(type) ? 0.0048f : 0.0036f, FoodTint[type], FoodXray[type], trayToWorld);
                }
            }
        }

        private static Room NthRoom(TunnelNetwork net, RoomKind kind, int k)
        {
            foreach (Room r in net.Rooms)
            {
                if (r.Kind != kind || net.Nodes[r.A].Broken || net.Nodes[r.B].Broken) continue;
                if (k-- == 0) return r;
            }
            return null;
        }

        // The index-th thing in a room: spread along its floor in a low heap, shown on the face where the cut opens
        // the room, and see-through behind it.
        private void PlaceItem(TunnelNetwork net, Room room, int index, int slot, float size, Color colour, Color xrayColour, Matrix4x4 trayToWorld)
        {
            Vector3 a = net.Nodes[room.A].P, b = net.Nodes[room.B].P;
            float R = Mathf.Min(net.Nodes[room.A].R, net.Nodes[room.B].R);
            Vector3 axis = b - a;
            if (axis.sqrMagnitude < 1e-8f) return;
            Vector3 dir = axis.normalized;
            Vector3 side = Vector3.Cross(Vector3.up, dir);
            side = side.sqrMagnitude > 1e-6f ? side.normalized : Vector3.right;
            float t = Mathf.Lerp(-0.25f, 1.25f, Mathf.Repeat(index * 0.618034f + 0.21f, 1f));
            float across = (Mathf.Repeat(index * 0.3819f + 0.47f, 1f) - 0.5f) * 1.3f * R;
            // A heap: higher towards the middle of the floor, each piece a little up or down.
            float heap = 1f - Mathf.Abs(Mathf.Repeat(index * 0.618034f + 0.21f, 1f) * 2f - 1f);
            float jitter = Mathf.Repeat(index * 0.7548f + 0.13f, 1f);
            float lift = size * (0.35f + heap * Mathf.Min(1.6f, index / 10f) * jitter);
            Vector3 centre = a + axis * Mathf.Clamp01(t) + dir * (t - Mathf.Clamp01(t)) * R;
            float floor = Mathf.Sqrt(Mathf.Max(0f, R * R - across * across));
            Vector3 p = centre + side * across + Vector3.down * (floor * 0.9f) + Vector3.up * lift;
            Quaternion turn = Quaternion.Euler(index * 37f % 30f - 15f, index * 77f, index * 53f % 40f - 20f);
            Vector3 c = cutCentre, r = cutRight, n = cutNormal;
            float w = cutWidth * 0.5f;

            // On the face, if the cut opens this room.
            Vector3 shown, along, face;
            float behind, rs;
            if (!Portaling && OnFace(centre, dir, R, c, r, n, w, false, out shown, out along, out face, out behind, out rs))
            {
                Vector3 offset = side * across;
                offset -= face * Vector3.Dot(offset, face);
                if (offset.magnitude < rs * 0.8f && itemCounts[slot] < MaxItems)
                {
                    float floorHere = Mathf.Sqrt(Mathf.Max(0f, rs * rs - offset.sqrMagnitude));
                    Vector3 q = centre + face * behind + offset + Vector3.down * (floorHere * 0.88f) + Vector3.up * lift + face * 0.0014f;
                    int k = itemCounts[slot]++;
                    itemAt[slot][k] = trayToWorld * Matrix4x4.TRS(q, turn, Vector3.one * size);
                    itemColours[slot][k] = colour;
                }
            }
            // See-through behind it.
            if (xrayMaterial != null && ShowXray && Shown(p, 0f, c, r, n, w) && xrayItemCounts[slot] < MaxItems)
            {
                int k = xrayItemCounts[slot]++;
                xrayItemAt[slot][k] = trayToWorld * Matrix4x4.TRS(p, turn, Vector3.one * size);
                xrayItemColours[slot][k] = xrayColour;
            }
        }

        // Within reach of the see-through box behind the face.
        private bool Behind(Vector3 p, float reach, Vector3 c, Vector3 r, Vector3 n, float w)
        {
            float x = Vector3.Dot(p - c, r), z = -Vector3.Dot(p - c, n);
            return Mathf.Abs(x) < w + reach && z > -reach && z < XrayDepthMetres + reach;
        }

        private void AddAnt(int slot, Matrix4x4 m, Color colour)
        {
            int k = antCounts[slot];
            if (k >= MaxPerSlot) return;
            antMatrices[slot][k] = m;
            antColours[slot][k] = colour;
            antCounts[slot] = k + 1;
        }

        // How many ants the cut shows now (for checks).
        public int AntsShown
        {
            get { int t = 0; for (int i = 0; i < Slots; i++) t += antCounts[i]; return Cutting ? t : 0; }
        }

        public int SegmentsShown { get { return Cutting ? segmentCount : 0; } }

        // An ant in a tunnel that the face cuts through is shown on the face, on the floor of the hole the tunnel
        // leaves there, facing along the tunnel as it lies in the face. Tunnels that cross the face too steeply
        // (a hole too small for an ant lying along it) show none. `centre`: the tunnel's axis where the ant is.
        private bool OnFace(Vector3 centre, Vector3 fwd, float radius, Vector3 c, Vector3 r, Vector3 n, float w, out Vector3 shown, out Vector3 along)
        {
            Vector3 face;
            float behind, rs;
            return OnFace(centre, fwd, radius, c, r, n, w, true, out shown, out along, out face, out behind, out rs);
        }

        private bool OnFace(Vector3 centre, Vector3 fwd, float radius, Vector3 c, Vector3 r, Vector3 n, float w, bool record,
                            out Vector3 shown, out Vector3 along, out Vector3 face, out float behind, out float rs)
        {
            rs = 0f;
            float x = Vector3.Dot(centre - c, r), z = Vector3.Dot(centre - c, n);
            shown = centre;
            along = fwd;
            face = Vector3.zero;
            behind = 0f;
            // (Its axis may lie a little on the cut-away side and the face still opens it.)
            float reachOut = radius * 0.6f;
            if (Mathf.Abs(x) <= w && z <= reachOut) { face = n; behind = -z; }
            else if (z >= 0f && z <= TrenchDepthMetres && Mathf.Abs(x) > w - reachOut) { face = -r * Mathf.Sign(x); behind = Mathf.Abs(x) - w; }
            else return false;
            if (behind > radius * 2f) return false;
            float steep = Mathf.Abs(Vector3.Dot(fwd, face));
            // How far the axis is from the face where the ant's projection lands, and the hole's radius there.
            float off = Mathf.Abs(behind) * Mathf.Sqrt(Mathf.Max(0f, 1f - steep * steep));
            if (off > radius * 0.5f) return false;
            rs = Mathf.Sqrt(radius * radius - off * off);
            // Room along the hole for the ant's body.
            if (steep > 0.05f && rs / steep < 0.0054f) return false;
            Vector3 onFace = centre + face * behind;
            shown = onFace + Vector3.down * (rs * 0.85f) + face * 0.0012f;
            along = fwd - face * Vector3.Dot(fwd, face);
            if (along.sqrMagnitude < 1e-6f) return false;
            along.Normalize();
            if (record && shownCount < shownAt.Length) shownAt[shownCount++] = shown;
            return true;
        }

        private readonly Vector3[] shownAt = new Vector3[512];
        private int shownCount;

        private bool Crowded(Vector3 p)
        {
            // The last one in the list is p itself (OnFace just added it).
            for (int i = 0; i < shownCount - 1; i++)
                if ((shownAt[i] - p).sqrMagnitude < 0.0066f * 0.0066f) { shownCount--; return true; }
            return false;
        }

        private static Matrix4x4 Basis(Vector3 pos, Vector3 up, Vector3 forward, float scale)
        {
            Vector3 f = forward - up * Vector3.Dot(forward, up);
            if (f.sqrMagnitude < 1e-6f) f = Vector3.forward;
            f.Normalize();
            // Tilt with the tunnel's slope (pitch), keeping it upright otherwise.
            Vector3 along = forward.sqrMagnitude > 1e-6f ? forward.normalized : f;
            Vector3 right = Vector3.Cross(up, f).normalized;
            Vector3 u = Vector3.Cross(along, right).normalized;
            var m = new Matrix4x4();
            m.SetColumn(0, right * scale);
            m.SetColumn(1, u * scale);
            m.SetColumn(2, along * scale);
            m.SetColumn(3, new Vector4(pos.x, pos.y, pos.z, 1));
            return m;
        }

        // ------ Drawing ------
        private void DrawOnTray(SandboxVRCamera camera, CommandBuffer buffer)
        {
            if (Portaling && Tool != null && (Tool.IsHeld || Tool.Floating) && portalMaterial != null && Mode != null && Mode.VRCamera != null && Mode.VRCamera.Placement != null)
            {
                DrawPortal(buffer);
                return;
            }
            if (!Cutting || faceMaterial == null || Mode == null || Mode.VRCamera == null || Mode.VRCamera.Placement == null) return;
            Matrix4x4 trayToWorld = Mode.VRCamera.Placement.localToWorldMatrix;
            Vector4 light = LightDirection();
            faceBlock.SetVectorArray("_Seg", segments);
            faceBlock.SetFloat("_SegCount", segmentCount);
            faceBlock.SetVector("_LightDir", light);
            buffer.DrawMesh(faceMesh, trayToWorld, faceMaterial, 0, 0, faceBlock);

            for (int slot = 0; slot < Slots; slot++)
            {
                int count = antCounts[slot];
                if (count == 0) continue;
                Mesh mesh = slot == QueenSlot ? queenMesh : slot >= AntFrames ? antMeshes[1, slot - AntFrames] : antMeshes[0, slot];
                MaterialPropertyBlock block = antBlocks[slot];
                block.SetVectorArray("_Color", antColours[slot]);
                block.SetVector("_LightDir", light);
                buffer.DrawMeshInstanced(mesh, 0, antMaterial, 0, antMatrices[slot], count, block);
            }

            for (int i = 0; i < ItemSlots; i++)
            {
                if (itemCounts[i] == 0) continue;
                itemBlocks[i].SetVectorArray("_Color", itemColours[i]);
                itemBlocks[i].SetVector("_LightDir", light);
                buffer.DrawMeshInstanced(itemMeshes[i], 0, antMaterial, 0, itemAt[i], itemCounts[i], itemBlocks[i]);
            }

            if (xrayMaterial == null || (tubeCount == 0 && ballCount == 0)) return;
            buffer.SetGlobalFloat(XrayPortalId, 0f);
            DrawXray(buffer, light);
        }

        private static readonly int XrayPortalId = Shader.PropertyToID("_XrayPortal");

        private void DrawPortal(CommandBuffer buffer)
        {
            Vector2 pit = Mode.VRCamera.SandpitSizeMetres() * 0.5f;
            portalBlock.SetMatrix("_PortalWorldToTray", worldToTray);
            portalBlock.SetFloat("_PortalGround", portalGround);
            portalBlock.SetVector("_PortalPit", new Vector4(pit.x, pit.y, 0f, 0f));
            portalBlock.SetColor("_PortalSoil", PortalSoilColour);
            buffer.DrawMesh(quadMesh, portalQuad, portalMaterial, 0, 0, portalBlock);
            if (xrayMaterial == null) return;
            Vector4 light = LightDirection();
            buffer.SetGlobalFloat(XrayPortalId, 1f);
            DrawXray(buffer, light);
        }

        private void DrawXray(CommandBuffer buffer, Vector4 light)
        {
            buffer.SetGlobalMatrix(XrayMatrixId, xrayMatrix);
            buffer.SetGlobalFloat("_XrayGround", xrayGround);
            buffer.SetGlobalMatrix(XrayWorldToTrayId, worldToTray);
            buffer.SetGlobalVectorArray("_XrayTop", xrayTop);
            buffer.SetGlobalVectorArray("_CutSeg", segments);
            buffer.SetGlobalFloat("_CutSegCount", segmentCount);
            // The queen first: each pixel is drawn once, so she wins over the tubes around her.
            if (queenXrayCount > 0)
            {
                queenXrayBlock.SetVectorArray("_Color", queenXrayColour);
                queenXrayBlock.SetVector("_LightDir", light);
                buffer.DrawMeshInstanced(queenMesh, 0, xrayMaterial, 0, queenXrayAt, queenXrayCount, queenXrayBlock);
            }
            for (int i = 0; i < ItemSlots; i++)
            {
                if (xrayItemCounts[i] == 0) continue;
                xrayItemBlocks[i].SetVectorArray("_Color", xrayItemColours[i]);
                xrayItemBlocks[i].SetVector("_LightDir", light);
                buffer.DrawMeshInstanced(itemMeshes[i], 0, xrayMaterial, 0, xrayItemAt[i], xrayItemCounts[i], xrayItemBlocks[i]);
            }
            for (int f = 0; f < AntFrames; f++)
            {
                if (xrayAntCounts[f] == 0) continue;
                MaterialPropertyBlock b = xrayAntBlocks[f];
                b.SetVectorArray("_Color", xrayAntColours);
                b.SetVector("_LightDir", light);
                buffer.DrawMeshInstanced(antMeshes[0, f], 0, xrayMaterial, 0, xrayAntAt[f], xrayAntCounts[f], b);
            }
            tubeBlock.SetVectorArray("_Color", tubeColours);
            tubeBlock.SetVector("_LightDir", light);
            if (tubeCount > 0) buffer.DrawMeshInstanced(tubeMesh, 0, xrayMaterial, 0, tubeAt, tubeCount, tubeBlock);
            ballBlock.SetVectorArray("_Color", ballColours);
            ballBlock.SetVector("_LightDir", light);
            if (ballCount > 0) buffer.DrawMeshInstanced(ballMesh, 0, xrayMaterial, 0, ballAt, ballCount, ballBlock);
        }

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
    }
}
