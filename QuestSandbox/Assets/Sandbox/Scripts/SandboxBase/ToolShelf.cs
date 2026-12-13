//
//  ToolShelf.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using System.Collections.Generic;
using UnityEngine;

namespace ARSandbox
{
    // A wooden shelf along the outside of the tray's right wall that all the held tools rest on (their resting
    // place, where they go back to when let go near it or when they fall off the tray). From the near end: trowel,
    // rake, bucket, then the garden's seed packet, watering can and sun (shown only in gardening mode) and the ant
    // nest cutaway frame (ant colony mode only). Long tools
    // lie across it; the rest stand on it. Built at startup and moves with the tray, so no Set Up VR rerun.
    public class ToolShelf : MonoBehaviour
    {
        public float DepthMetres = 0.3f;
        public float ThicknessMetres = 0.02f;
        // Height of the shelf's top above the sand bed, and its gap from the tray's wall.
        public float TopMetres = 0.06f;
        public float GapMetres = 0.015f;
        public float SpacingMetres = 0.035f;
        public Color WoodColour = new Color(0.62f, 0.45f, 0.28f);

        // Order along the shelf, nearest the user first (type names, so the garden's tools needn't be known here).
        private static readonly string[] Order = { "SpadeTool", "RakeTool", "BucketTool", "SeedPacketTool", "WateringCanTool", "SunTool", "AntCutawayTool" };
        // Kept standing up; anything else longer than LieDownLongerThan lies down.
        private static readonly string[] Upright = { "BucketTool", "SeedPacketTool", "WateringCanTool", "SunTool", "AntCutawayTool" };
        private const float LieDownLongerThan = 0.2f;

        public Vector3 ShelfCentreLocal { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AddToScene()
        {
            if (FindFirstObjectByType<ToolShelf>(FindObjectsInactive.Include) != null) return;
            var sand = FindFirstObjectByType<SandPhysics>(FindObjectsInactive.Include);
            if (sand == null || sand.SandboxVRCamera == null || sand.SandboxVRCamera.Placement == null) return;
            var go = new GameObject("ToolShelf");
            go.transform.SetParent(sand.SandboxVRCamera.Placement, false);
            go.AddComponent<ToolShelf>();
        }

        // Start: after every AfterSceneLoad builder (rake, garden) has made its tools.
        private void Start()
        {
            var shell = FindFirstObjectByType<RoundedTrayMesh>(FindObjectsInactive.Include);
            float wallOut = shell != null ? shell.InnerHalfX + shell.Thickness : 0.53f;
            float halfZ = shell != null ? shell.InnerHalfZ + shell.Thickness : 0.53f;

            var tools = new List<HeldTool>();
            foreach (HeldTool t in FindObjectsByType<HeldTool>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (System.Array.IndexOf(Order, t.GetType().Name) >= 0) tools.Add(t);
            tools.Sort((a, b) => System.Array.IndexOf(Order, a.GetType().Name).CompareTo(System.Array.IndexOf(Order, b.GetType().Name)));

            // Lay them out: each one's footprint along the shelf (local Z) from its bounds once turned.
            float x = wallOut + GapMetres + DepthMetres * 0.5f;
            var rotations = new Quaternion[tools.Count];
            var bounds = new Bounds[tools.Count];
            float total = 0;
            for (int i = 0; i < tools.Count; i++)
            {
                Bounds local = LocalBounds(tools[i]);
                rotations[i] = RestingRotation(tools[i], local);
                bounds[i] = Turned(local, rotations[i]);
                total += bounds[i].size.z + (i > 0 ? SpacingMetres : 0f);
            }
            float length = Mathf.Max(total + 0.08f, 2f * halfZ);
            float z = -total * 0.5f;
            for (int i = 0; i < tools.Count; i++)
            {
                Bounds b = bounds[i];
                // Bottom of its bounds on the shelf top, middle of its bounds over the slot.
                Vector3 slot = new Vector3(x, TopMetres, z + b.size.z * 0.5f);
                tools[i].DockPosition = slot - new Vector3(b.center.x, b.min.y, b.center.z);
                tools[i].DockEuler = rotations[i].eulerAngles;
                tools[i].RedockDistanceMetres = Mathf.Max(tools[i].RedockDistanceMetres, 0.2f);
                z += b.size.z + SpacingMetres;
            }

            ShelfCentreLocal = new Vector3(x, TopMetres - ThicknessMetres * 0.5f, 0f);
            BuildShelf(x, length, tools.Count > 0 ? tools[0] : null);
        }

        // Upright tools turn so their longer side runs across the shelf; long ones lie across it, longest side
        // across, thinnest side up.
        private static Quaternion RestingRotation(HeldTool tool, Bounds b)
        {
            Vector3 s = b.size;
            if (System.Array.IndexOf(Upright, tool.GetType().Name) >= 0 || Mathf.Max(s.x, s.y, s.z) <= LieDownLongerThan)
                return s.z > s.x ? Quaternion.Euler(0f, 90f, 0f) : Quaternion.identity;
            Vector3[] axes = { Vector3.right, Vector3.up, Vector3.forward };
            int longest = s.x >= s.y && s.x >= s.z ? 0 : s.y >= s.z ? 1 : 2;
            int thinnest = s.x <= s.y && s.x <= s.z ? 0 : s.y <= s.z ? 1 : 2;
            if (thinnest == longest) thinnest = (longest + 1) % 3;
            Vector3 up = axes[thinnest];
            // The rake rests on its tines (its local -Y), so its local Y stays up rather than down.
            return Quaternion.LookRotation(Vector3.right, Vector3.up) * Quaternion.Inverse(Quaternion.LookRotation(axes[longest], up));
        }

        private static Bounds Turned(Bounds b, Quaternion r)
        {
            bool any = false;
            Bounds result = new Bounds();
            for (int c = 0; c < 8; c++)
            {
                Vector3 corner = new Vector3((c & 1) == 0 ? b.min.x : b.max.x, (c & 2) == 0 ? b.min.y : b.max.y, (c & 4) == 0 ? b.min.z : b.max.z);
                Vector3 p = r * corner;
                if (!any) { result = new Bounds(p, Vector3.zero); any = true; }
                else result.Encapsulate(p);
            }
            return result;
        }

        // The tool's shape (enabled renderers on objects switched on under it), in its own space; counts objects
        // under a parent that's off (the garden's tools before the mode starts).
        private static Bounds LocalBounds(HeldTool tool)
        {
            bool any = false;
            Bounds bounds = new Bounds();
            Transform root = tool.transform;
            foreach (MeshFilter filter in tool.GetComponentsInChildren<MeshFilter>(true))
            {
                var renderer = filter.GetComponent<Renderer>();
                if (filter.sharedMesh == null || renderer == null || !renderer.enabled || !OnUnder(filter.transform, root)) continue;
                Bounds b = filter.sharedMesh.bounds;
                for (int c = 0; c < 8; c++)
                {
                    Vector3 corner = new Vector3((c & 1) == 0 ? b.min.x : b.max.x, (c & 2) == 0 ? b.min.y : b.max.y, (c & 4) == 0 ? b.min.z : b.max.z);
                    Vector3 local = root.InverseTransformPoint(filter.transform.TransformPoint(corner));
                    if (!any) { bounds = new Bounds(local, Vector3.zero); any = true; }
                    else bounds.Encapsulate(local);
                }
            }
            if (!any) bounds = new Bounds(Vector3.zero, Vector3.one * 0.08f);
            return bounds;
        }

        private static bool OnUnder(Transform t, Transform root)
        {
            for (; t != null && t != root; t = t.parent)
                if (!t.gameObject.activeSelf) return false;
            return true;
        }

        private void BuildShelf(float x, float length, HeldTool anyTool)
        {
            Material baseMaterial = null;
            if (anyTool != null)
                foreach (Renderer r in anyTool.GetComponentsInChildren<Renderer>(true))
                    if (r.sharedMaterial != null) { baseMaterial = r.sharedMaterial; break; }
            Material wood = baseMaterial != null ? new Material(baseMaterial) : new Material(Shader.Find("Standard"));
            wood.name = "Shelf Wood";
            wood.color = WoodColour;
            if (wood.HasProperty("_EmissionColor"))
            {
                wood.EnableKeyword("_EMISSION");
                wood.SetColor("_EmissionColor", WoodColour * VRRoomLayout.DefaultBoxFill);
                wood.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }
            if (wood.HasProperty("_Glossiness")) wood.SetFloat("_Glossiness", 0.1f);

            float y = TopMetres - ThicknessMetres * 0.5f;
            Board("ShelfBoard", new Vector3(x, y, 0f), new Vector3(DepthMetres, ThicknessMetres, length), wood);
            // A lip along the outer edge, and brackets back to the tray wall.
            Board("ShelfLip", new Vector3(x + DepthMetres * 0.5f - 0.006f, TopMetres + 0.012f, 0f), new Vector3(0.012f, 0.024f, length), wood);
            float inner = x - DepthMetres * 0.5f;
            foreach (float side in new[] { -1f, 1f })
            {
                float bz = side * (length * 0.5f - 0.06f);
                Board("ShelfBracketUp", new Vector3(inner + 0.01f, y - 0.07f, bz), new Vector3(0.02f, 0.14f, 0.025f), wood);
                var brace = Board("ShelfBrace", new Vector3(inner + DepthMetres * 0.3f, y - 0.06f, bz), new Vector3(0.02f, DepthMetres * 0.62f, 0.02f), wood);
                brace.localRotation = Quaternion.Euler(0f, 0f, 55f);
            }
        }

        private Transform Board(string name, Vector3 position, Vector3 size, Material material)
        {
            GameObject board = GameObject.CreatePrimitive(PrimitiveType.Cube);
            board.name = name;
            Destroy(board.GetComponent<Collider>());
            board.transform.SetParent(transform, false);
            board.transform.localPosition = position;
            board.transform.localScale = size;
            var renderer = board.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return board.transform;
        }
    }
}
