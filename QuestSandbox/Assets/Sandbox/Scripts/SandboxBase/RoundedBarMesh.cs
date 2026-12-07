// RoundedBarMesh.cs
// Builds a flat pill shape (a bar with fully rounded ends, like Meta's window move bar) filling the object's
// unit square (-0.5..0.5). The ends stay round under non-uniform scale because the mesh is rebuilt for the
// object's current width-to-height ratio whenever that changes.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).

using System.Collections.Generic;
using UnityEngine;

namespace ARSandbox
{
    [RequireComponent(typeof(MeshFilter))]
    public class RoundedBarMesh : MonoBehaviour
    {
        public int EndSegments = 12;

        private MeshFilter meshFilter;
        private Mesh mesh;
        private float builtAspect = -1f;

        private void Awake()
        {
            meshFilter = GetComponent<MeshFilter>();
            Rebuild();
        }

        private void LateUpdate()
        {
            Rebuild();
        }

        private void Rebuild()
        {
            Vector3 s = transform.lossyScale;
            float aspect = Mathf.Abs(s.y) > 1e-6f ? Mathf.Abs(s.x / s.y) : 1f;
            if (Mathf.Abs(aspect - builtAspect) < 0.001f) return;
            builtAspect = aspect;

            // In units of the bar's height: half width w, end radius 0.5. Then divide x by aspect for unit space.
            float halfWidth = Mathf.Max(aspect / 2f, 0.5f);
            float straight = halfWidth - 0.5f;
            var outline = new List<Vector2>();
            for (int i = 0; i <= EndSegments; i++)   // right end, bottom to top
            {
                float a = Mathf.Lerp(-90f, 90f, i / (float)EndSegments) * Mathf.Deg2Rad;
                outline.Add(new Vector2(straight + Mathf.Cos(a) * 0.5f, Mathf.Sin(a) * 0.5f));
            }
            for (int i = 0; i <= EndSegments; i++)   // left end, top to bottom
            {
                float a = Mathf.Lerp(90f, 270f, i / (float)EndSegments) * Mathf.Deg2Rad;
                outline.Add(new Vector2(-straight + Mathf.Cos(a) * 0.5f, Mathf.Sin(a) * 0.5f));
            }

            var vertices = new List<Vector3> { Vector3.zero };
            foreach (Vector2 p in outline) vertices.Add(new Vector3(p.x / aspect, p.y, 0f));
            var triangles = new List<int>();
            for (int i = 1; i <= outline.Count; i++)
                triangles.AddRange(new[] { 0, i, i % outline.Count + 1 });

            if (mesh == null) mesh = new Mesh { name = "RoundedBar" };
            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            meshFilter.sharedMesh = mesh;
        }
    }
}
