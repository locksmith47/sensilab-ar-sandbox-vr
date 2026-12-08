//
//  BucketTool.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using UnityEngine;

namespace ARSandbox
{
    // A bucket of sand that never runs out. Pick it up like the trowel (see HeldTool); it keeps the pose it had
    // in your hand when you picked it up. Tip it over and sand pours from the low side of the rim, faster the
    // further it's tipped, and lands on the tray like any other poured sand.
    public class BucketTool : HeldTool
    {
        // The bucket's opening: a transform at the middle of the rim, local +Y pointing out of the bucket.
        public Transform Mouth;
        public float RimRadiusMetres = 0.07f;
        // Starts pouring once the opening tips below this (opening·up; 1 = upright, 0 = on its side).
        [Range(-1, 1)] public float PourBelow = 0.35f;
        // Litres a second when upside down.
        public float MaxLitresPerSecond = 1.2f;

        private float pending;
        private Vector3 lastMouth;
        private bool hasLast;

        [Header("Handle")]
        // The bail is rebuilt at startup as one smooth tube through a Catmull-Rom curve (VRSetup made it from
        // straight bars).
        public bool SmoothHandle = true;
        public float HandleThicknessMetres = 0.0035f;
        // Height of the arch above the rim, as a share of the rim radius.
        [Range(0.3f, 1.5f)] public float HandleRise = 0.95f;

        protected override void Start()
        {
            if (SmoothHandle) BuildSmoothHandle();
            base.Start();
        }

        private void BuildSmoothHandle()
        {
            if (Mouth == null || transform.Find("BucketHandle") != null) return;
            Material material = null;
            var bars = new System.Collections.Generic.List<GameObject>();
            foreach (Transform child in transform)
                if (child.name.StartsWith("BucketBail"))
                {
                    bars.Add(child.gameObject);
                    var r = child.GetComponent<Renderer>();
                    if (material == null && r != null) material = r.sharedMaterial;
                }
            if (bars.Count == 0) return;
            foreach (GameObject bar in bars)
            {
                bar.SetActive(false);
                Destroy(bar);
            }

            // Control points in the bucket's local space: from lugs just outside the rim, up and over in a
            // rounded arch. Catmull-Rom passes through every point, so the curve meets the lugs.
            float rim = Mouth.localPosition.y, r0 = RimRadiusMetres + 0.006f, rise = RimRadiusMetres * HandleRise;
            Vector3[] knots =
            {
                new Vector3(-r0, rim - 0.03f, 0f),
                new Vector3(-r0, rim - 0.012f, 0f),
                new Vector3(-r0 * 0.97f, rim + rise * 0.45f, 0f),
                new Vector3(-r0 * 0.7f, rim + rise * 0.85f, 0f),
                new Vector3(0f, rim + rise, 0f),
                new Vector3(r0 * 0.7f, rim + rise * 0.85f, 0f),
                new Vector3(r0 * 0.97f, rim + rise * 0.45f, 0f),
                new Vector3(r0, rim - 0.012f, 0f),
                new Vector3(r0, rim - 0.03f, 0f),
            };
            const int perSpan = 10;
            var path = new System.Collections.Generic.List<Vector3>();
            for (int k = 1; k < knots.Length - 2; k++)
                for (int i = 0; i < perSpan || (k == knots.Length - 3 && i == perSpan); i++)
                    path.Add(CatmullRom(knots[k - 1], knots[k], knots[k + 1], knots[k + 2], i / (float)perSpan));

            var go = new GameObject("BucketHandle");
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = Tube(path, HandleThicknessMetres, 10);
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            // Lugs where it meets the bucket.
            foreach (float side in new[] { -1f, 1f })
            {
                var lug = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                lug.name = "BucketHandleLug";
                Destroy(lug.GetComponent<Collider>());
                lug.transform.SetParent(go.transform, false);
                lug.transform.localPosition = knots[side < 0 ? 1 : knots.Length - 2];
                lug.transform.localScale = Vector3.one * HandleThicknessMetres * 3.2f;
                lug.GetComponent<Renderer>().sharedMaterial = material;
            }
        }

        private static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
        {
            float t2 = t * t, t3 = t2 * t;
            return 0.5f * (2f * p1 + (p2 - p0) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (3f * p1 - p0 - 3f * p2 + p3) * t3);
        }

        // A round tube of `radius` along `path`.
        private static Mesh Tube(System.Collections.Generic.List<Vector3> path, float radius, int sides)
        {
            var vertices = new System.Collections.Generic.List<Vector3>();
            var normals = new System.Collections.Generic.List<Vector3>();
            var triangles = new System.Collections.Generic.List<int>();
            Vector3 reference = Vector3.forward;
            for (int i = 0; i < path.Count; i++)
            {
                Vector3 tangent = (path[Mathf.Min(i + 1, path.Count - 1)] - path[Mathf.Max(i - 1, 0)]).normalized;
                Vector3 side = Vector3.Cross(tangent, reference).normalized;
                if (side.sqrMagnitude < 0.5f) side = Vector3.Cross(tangent, Vector3.up).normalized;
                Vector3 up = Vector3.Cross(side, tangent);
                for (int s = 0; s < sides; s++)
                {
                    float a = s * Mathf.PI * 2f / sides;
                    Vector3 n = side * Mathf.Cos(a) + up * Mathf.Sin(a);
                    vertices.Add(path[i] + n * radius);
                    normals.Add(n);
                }
            }
            for (int i = 0; i < path.Count - 1; i++)
                for (int s = 0; s < sides; s++)
                {
                    int a = i * sides + s, b = i * sides + (s + 1) % sides;
                    int c = a + sides, d = b + sides;
                    triangles.Add(a); triangles.Add(c); triangles.Add(b);
                    triangles.Add(b); triangles.Add(c); triangles.Add(d);
                }
            var mesh = new Mesh { name = "Bucket Handle" };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        protected override void ToolUpdate()
        {
            if (Mouth == null || Sand == null || !Sand.Ready || !IsHeld)
            {
                hasLast = false;
                pending = 0;
                return;
            }
            Vector3 up = Sand.Up;
            Vector3 opening = Mouth.up;
            Vector3 velocity = hasLast && Time.deltaTime > 0 ? (Mouth.position - lastMouth) / Time.deltaTime : Vector3.zero;
            lastMouth = Mouth.position;
            hasLast = true;

            float tilt = Vector3.Dot(opening, up);
            if (tilt >= PourBelow) return;

            // The lowest point of the rim, where sand spills over.
            Vector3 downAcross = Vector3.ProjectOnPlane(-up, opening);
            Vector3 lip = Mouth.position + (downAcross.sqrMagnitude > 1e-6f ? downAcross.normalized * RimRadiusMetres : Vector3.zero);

            float rate = Mathf.Clamp01((PourBelow - tilt) / (PourBelow + 1f));
            pending += MaxLitresPerSecond * rate * Time.deltaTime * Sand.UnitsPerLitre;
            float clumpUnits = Sand.ClumpLitres * 0.5f * Sand.UnitsPerLitre;
            int guard = 0;
            while (pending >= clumpUnits && guard++ < 8)
            {
                Vector3 spill = lip + Random.insideUnitSphere * 0.012f;
                Sand.Launch(spill, velocity + opening * 0.2f + Random.insideUnitSphere * 0.06f, clumpUnits);
                pending -= clumpUnits;
            }
        }
    }
}
