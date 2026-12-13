// RoundedTrayMesh.cs
// Draws the sandbox tray as one mesh with rounded outer corners: outer walls, top rim, inner walls, floor and
// underside. The inside stays square so it lines up with the (square) terrain. The original wall and base boxes
// keep their colliders (for grabbing) but stop drawing. Added at startup by VRRoomLayout.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).

using System.Collections.Generic;
using UnityEngine;

namespace ARSandbox
{
    public class RoundedTrayMesh : MonoBehaviour
    {
        public const string ShellName = "SandpitShell";
        public static readonly string[] BoxNames =
            { "SandpitBase", "SandpitWallLeft", "SandpitWallRight", "SandpitWallFront", "SandpitWallBack" };

        // Inside half-size of the tray (the sand area), wall thickness and heights, in the tray's local metres.
        public float InnerHalfX = 0.5f;
        public float InnerHalfZ = 0.5f;
        public float Thickness = 0.03f;
        public float Bottom = -0.06f;
        public float Top = 0.2f;
        public int CornerSegments = 10;
        // What the shell is drawn with, once built.
        public Material TrayMaterial { get; private set; }

        private readonly List<Vector3> vertices = new List<Vector3>();
        private readonly List<Vector3> normals = new List<Vector3>();
        private readonly List<int> triangles = new List<int>();

        // Reads the tray's size from the wall and base boxes VRSetup made. False if they aren't there.
        public bool MeasureFromBoxes()
        {
            Transform left = transform.Find("SandpitWallLeft"), front = transform.Find("SandpitWallFront");
            Transform floor = transform.Find("SandpitBase");
            if (left == null || front == null || floor == null) return false;
            Thickness = left.localScale.x;
            InnerHalfX = Mathf.Abs(left.localPosition.x) - Thickness / 2f;
            InnerHalfZ = Mathf.Abs(front.localPosition.z) - front.localScale.z / 2f;
            Top = left.localPosition.y + left.localScale.y / 2f;
            Bottom = floor.localPosition.y - floor.localScale.y / 2f;
            return true;
        }

        // Builds (or rebuilds) the shell under this transform and hides the boxes' renderers.
        public GameObject Build(Material material)
        {
            Transform existing = transform.Find(ShellName);
            GameObject shell = existing != null ? existing.gameObject : new GameObject(ShellName);
            shell.transform.SetParent(transform, false);
            shell.layer = gameObject.layer;
            var filter = shell.GetComponent<MeshFilter>();
            if (filter == null) filter = shell.AddComponent<MeshFilter>();
            var renderer = shell.GetComponent<MeshRenderer>();
            if (renderer == null) renderer = shell.AddComponent<MeshRenderer>();
            filter.sharedMesh = BuildMesh();
            renderer.sharedMaterial = material;
            TrayMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            foreach (string name in BoxNames)
            {
                Transform box = transform.Find(name);
                if (box == null) continue;
                var boxRenderer = box.GetComponent<Renderer>();
                if (boxRenderer != null) boxRenderer.enabled = false;
            }
            return shell;
        }

        private Mesh BuildMesh()
        {
            vertices.Clear();
            normals.Clear();
            triangles.Clear();

            // Outline: for each corner (counter-clockwise from +x,+z), the inner corner point and an arc of
            // radius Thickness around it. Inner points repeat along an arc, which keeps the index pairs aligned.
            var inner = new List<Vector3>();
            var outer = new List<Vector3>();
            var outward = new List<Vector3>();
            float[] sx = { 1f, -1f, -1f, 1f };
            float[] sz = { 1f, 1f, -1f, -1f };
            for (int k = 0; k < 4; k++)
            {
                Vector3 c = new Vector3(sx[k] * InnerHalfX, 0f, sz[k] * InnerHalfZ);
                for (int i = 0; i <= CornerSegments; i++)
                {
                    float a = (90f * k + 90f * i / CornerSegments) * Mathf.Deg2Rad;
                    Vector3 n = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    inner.Add(c);
                    outer.Add(c + n * Thickness);
                    outward.Add(n);
                }
            }
            int count = outer.Count;
            Vector3 up = Vector3.up;
            for (int i = 0; i < count; i++)
            {
                int j = (i + 1) % count;
                Vector3 ob_i = outer[i] + up * Bottom, ot_i = outer[i] + up * Top;
                Vector3 ob_j = outer[j] + up * Bottom, ot_j = outer[j] + up * Top;
                Vector3 it_i = inner[i] + up * Top, it_j = inner[j] + up * Top;
                Vector3 if_i = inner[i], if_j = inner[j];   // sand bed level (y = 0)

                // Outer wall, smooth round the corners.
                Quad(ob_i, ot_i, ot_j, ob_j, outward[i], outward[i], outward[j], outward[j]);
                // Top rim.
                Quad(it_i, ot_i, ot_j, it_j, up, up, up, up);
                // Inner wall (flat faces; the corner arcs collapse to nothing on the inside).
                Vector3 inwardFace = -FaceNormal(inner, i, j, outward);
                Quad(if_i, it_i, it_j, if_j, inwardFace, inwardFace, inwardFace, inwardFace);
                // Underside, fanned from the centre.
                Tri(new Vector3(0f, Bottom, 0f), ob_i, ob_j, -up, -up, -up);
                // Floor at the sand bed, fanned from the centre (normally hidden by the terrain).
                Tri(Vector3.zero, if_i, if_j, up, up, up);
            }

            var mesh = new Mesh { name = "RoundedTray" };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        // Outward normal of the inner wall face between two outline points: the side the arc is on.
        private static Vector3 FaceNormal(List<Vector3> inner, int i, int j, List<Vector3> outward)
        {
            Vector3 n = outward[i] + outward[j];
            // Snap to the nearest axis so the flat inner walls get flat normals.
            return Mathf.Abs(n.x) >= Mathf.Abs(n.z) ? new Vector3(Mathf.Sign(n.x), 0f, 0f) : new Vector3(0f, 0f, Mathf.Sign(n.z));
        }

        private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 na, Vector3 nb, Vector3 nc, Vector3 nd)
        {
            Tri(a, b, c, na, nb, nc);
            Tri(a, c, d, na, nc, nd);
        }

        // Adds a triangle wound so it faces along the given normals (degenerate triangles are skipped).
        private void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 na, Vector3 nb, Vector3 nc)
        {
            Vector3 cross = Vector3.Cross(b - a, c - a);
            if (cross.sqrMagnitude < 1e-12f) return;
            if (Vector3.Dot(cross, na + nb + nc) < 0f)
            {
                (b, c) = (c, b);
                (nb, nc) = (nc, nb);
            }
            int start = vertices.Count;
            vertices.Add(a); vertices.Add(b); vertices.Add(c);
            normals.Add(na); normals.Add(nb); normals.Add(nc);
            triangles.Add(start); triangles.Add(start + 1); triangles.Add(start + 2);
        }
    }
}
