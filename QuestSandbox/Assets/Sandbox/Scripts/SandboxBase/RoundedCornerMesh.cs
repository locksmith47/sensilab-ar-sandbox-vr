// RoundedCornerMesh.cs
// Builds a flat rounded "L" (like the corners of Meta's OS windows) for a settings-panel corner handle, in the
// handle's unit space (-0.5..0.5), with its arms running along the panel's edges from the corner. Generated at
// startup, so no modelled asset is needed.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).

using System.Collections.Generic;
using UnityEngine;

namespace ARSandbox
{
    [RequireComponent(typeof(MeshFilter))]
    public class RoundedCornerMesh : MonoBehaviour
    {
        // Which way the arms run: +1/-1 in x (towards the panel's centre) and in y.
        public float ArmDirectionX = 1f;
        public float ArmDirectionY = -1f;
        // In unit space: arm length from the corner, corner radius, and strip width.
        public float Length = 1f;
        public float Radius = 0.4f;
        public float Width = 0.2f;
        public int ArcSegments = 10;

        private void Awake()
        {
            GetComponent<MeshFilter>().sharedMesh = Build();
        }

        public Mesh Build()
        {
            // Centre line of the L with the outer corner at the origin, arms along +x and -y.
            float inset = Width / 2f;
            var path = new List<Vector2> { new Vector2(inset, -Length) };
            float r = Mathf.Max(Radius - inset, 0.01f);
            Vector2 c = new Vector2(inset + r, -inset - r);
            for (int i = 0; i <= ArcSegments; i++)
            {
                float a = Mathf.Lerp(180f, 90f, i / (float)ArcSegments) * Mathf.Deg2Rad;
                path.Add(c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r);
            }
            path.Add(new Vector2(Length, -inset));

            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            for (int i = 0; i < path.Count; i++)
            {
                Vector2 tangent = (path[Mathf.Min(i + 1, path.Count - 1)] - path[Mathf.Max(i - 1, 0)]).normalized;
                Vector2 normal = new Vector2(-tangent.y, tangent.x) * inset;
                foreach (Vector2 p in new[] { path[i] + normal, path[i] - normal })
                {
                    // Centre the L's box on the handle, then point the arms the requested way.
                    Vector2 q = p - new Vector2(Length / 2f, -Length / 2f);
                    vertices.Add(new Vector3(q.x * ArmDirectionX, -q.y * ArmDirectionY, 0f));
                }
                if (i > 0)
                {
                    int v = i * 2;
                    triangles.AddRange(new[] { v - 2, v - 1, v, v, v - 1, v + 1 });
                }
            }
            var mesh = new Mesh { name = "RoundedCorner" };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
