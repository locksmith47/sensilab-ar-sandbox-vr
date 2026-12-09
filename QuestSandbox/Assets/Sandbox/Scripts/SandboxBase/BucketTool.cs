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
    // Sandcastle mould: turn it upside down close to the sand and the packed sand stays in. Put the rim down on the
    // sand and lift it straight off, and it leaves a castle the shape of the bucket's inside (battlements round the
    // top, a tower in the middle) that stands for a while, then slowly slumps. The bucket is empty until it's
    // turned upright again (it never runs out).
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

        [Header("Sandcastle mould")]
        public bool Mould = true;
        // Counts as upside down while the opening points down at least this much (opening·up below minus this).
        [Range(0, 1)] public float MouldFacingDown = 0.7f;
        // Upside down within this height (rim above the sand) the packed sand stays in instead of pouring.
        public float HoldNearSandMetres = 0.12f;
        // The rim is down on the sand within this height; lifting it this far off makes the castle.
        public float PlantGapMetres = 0.012f;
        public float LiftGapMetres = 0.025f;
        // The castle holds its shape this long, then softens over SlumpSeconds and slumps.
        public float StandSeconds = 5f;
        public float SlumpSeconds = 40f;
        [Header("Castle shape (metres)")]
        public int Battlements = 6;
        public float BattlementHeight = 0.025f;
        public float WallThickness = 0.016f;
        // The courtyard inside the walls sits this far under the top, round a tower this wide.
        public float CourtyardDepth = 0.035f;
        public float TowerRadius = 0.022f;

        // Full of packed sand (false after a castle, until it's turned upright).
        public bool Full { get; private set; } = true;
        // Upside down with the rim on the sand.
        public bool Planted { get; private set; }
        public int CastlesMade { get; private set; }
        private Vector3 plantedAt;
        private Renderer[] sandRenderers;

        [Header("Handle")]
        // The bail is rebuilt at startup as one smooth tube through a Catmull-Rom curve (VRSetup made it from
        // straight bars).
        public bool SmoothHandle = true;
        public float HandleThicknessMetres = 0.0035f;
        // Height of the arch above the rim, as a share of the rim radius.
        [Range(0.3f, 1.5f)] public float HandleRise = 0.95f;

        [Header("Body")]
        // The body is rebuilt at startup as one round, tapered shell with a rolled rim (VRSetup made it from a
        // ring of flat panels, which looked blocky).
        public bool SmoothBody = true;
        public int BodySegments = 48;
        public float WallMetres = 0.004f;
        // Bottom radius as a share of the rim radius.
        [Range(0.5f, 1f)] public float BottomScale = 0.8f;

        protected override void Start()
        {
            if (SmoothHandle) BuildSmoothHandle();
            if (SmoothBody) BuildSmoothBody();
            base.Start();
        }

        private bool smoothBodyBuilt;

        private void BuildSmoothBody()
        {
            if (Mouth == null || transform.Find("BucketBody") != null) return;
            Material plastic = null, sandMaterial = null;
            foreach (Transform child in transform)
            {
                bool panel = child.name.StartsWith("BucketWall") || child.name == "BucketBase";
                bool fill = child.name == "BucketSand";
                if (!panel && !fill) continue;
                var r = child.GetComponent<Renderer>();
                if (r != null)
                {
                    if (panel && plastic == null) plastic = r.sharedMaterial;
                    if (fill) sandMaterial = r.sharedMaterial;
                }
                child.gameObject.SetActive(false);   // kept (not destroyed) in case anything looks them up
            }
            if (plastic == null) return;
            float h = Mouth.localPosition.y, rt = RimRadiusMetres, rb = rt * BottomScale, w = WallMetres;
            // Profile (radius, height): outside from the bottom centre up to a rolled rim, then down the inside.
            Vector2[] profile =
            {
                new Vector2(0f, 0f),
                new Vector2(rb - 0.004f, 0f),
                new Vector2(rb, 0.004f),
                new Vector2(rt, h - 0.008f),
                new Vector2(rt + 0.003f, h - 0.005f),
                new Vector2(rt + 0.003f, h - 0.001f),
                new Vector2(rt - w * 0.5f, h + 0.001f),
                new Vector2(rt - w, h - 0.004f),
                new Vector2(rb - w, w + 0.002f),
                new Vector2(0f, w + 0.002f),
            };
            MakePart("BucketBody", Lathe(profile, BodySegments, "Bucket Body"), plastic);
            // The sand inside, 1.5 cm under the rim: a round disc.
            if (sandMaterial != null)
            {
                float y = h - 0.015f;
                float r = Mathf.Lerp(rb, rt, y / h) - w;
                MakePart("BucketSandDisc", Lathe(new[] { new Vector2(r, y), new Vector2(0f, y + 0.0001f) }, BodySegments, "Bucket Sand"),
                         sandMaterial);
            }
            smoothBodyBuilt = true;
        }

        private void MakePart(string name, Mesh mesh, Material material)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        // Spins a (radius, height) profile round the Y axis. Each profile segment gets its own normals (crisp
        // edges along the profile), smooth all the way round.
        private static Mesh Lathe(Vector2[] profile, int segments, string name)
        {
            var vertices = new System.Collections.Generic.List<Vector3>();
            var normals = new System.Collections.Generic.List<Vector3>();
            var triangles = new System.Collections.Generic.List<int>();
            for (int k = 0; k < profile.Length - 1; k++)
            {
                Vector2 a = profile[k], b = profile[k + 1];
                Vector2 d = b - a;
                Vector2 n2 = new Vector2(d.y, -d.x).normalized;   // (radial, up), outward for this profile order
                int start = vertices.Count;
                for (int s = 0; s <= segments; s++)
                {
                    float angle = s * Mathf.PI * 2f / segments;
                    Vector3 radial = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                    Vector3 n = (radial * n2.x + Vector3.up * n2.y).normalized;
                    vertices.Add(radial * a.x + Vector3.up * a.y);
                    normals.Add(n);
                    vertices.Add(radial * b.x + Vector3.up * b.y);
                    normals.Add(n);
                }
                for (int s = 0; s < segments; s++)
                {
                    int i0 = start + s * 2, i1 = i0 + 1, i2 = i0 + 2, i3 = i0 + 3;
                    // Wind each quad so it faces along its normal.
                    Vector3 face = Vector3.Cross(vertices[i1] - vertices[i0], vertices[i2] - vertices[i0]);
                    Vector3 mid = (normals[i0] + normals[i2]) * 0.5f;
                    if (Vector3.Dot(face, mid) >= 0f)
                    {
                        triangles.Add(i0); triangles.Add(i1); triangles.Add(i2);
                        triangles.Add(i2); triangles.Add(i1); triangles.Add(i3);
                    }
                    else
                    {
                        triangles.Add(i0); triangles.Add(i2); triangles.Add(i1);
                        triangles.Add(i2); triangles.Add(i3); triangles.Add(i1);
                    }
                }
            }
            var mesh = new Mesh { name = name };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        // Round contact points (the default box corners would stand it on corners outside its round base): rings at
        // the base and the rim, plus the top of the handle.
        protected override Vector3[] BuildContactPoints()
        {
            if (!smoothBodyBuilt || Mouth == null) return base.BuildContactPoints();
            float h = Mouth.localPosition.y, rt = RimRadiusMetres + 0.003f, rb = RimRadiusMetres * BottomScale;
            var points = new System.Collections.Generic.List<Vector3>();
            const int ring = 12;
            for (int i = 0; i < ring; i++)
            {
                float a = i * Mathf.PI * 2f / ring;
                var dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                points.Add(dir * rb);
                points.Add(dir * rt + Vector3.up * h);
            }
            points.Add(Vector3.zero);
            points.Add(Vector3.up * (h + RimRadiusMetres * HandleRise));
            return points.ToArray();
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
                Planted = false;
                return;
            }
            StepMould();
        }

        // One frame of the held bucket at its current pose: mould, then pour. Public so a scripted check can move
        // the bucket itself (with this component switched off) and run the same logic.
        public void StepMould()
        {
            if (Mouth == null || Sand == null || !Sand.Ready) return;
            Vector3 up = Sand.Up;
            Vector3 opening = Mouth.up;
            Vector3 velocity = hasLast && Time.deltaTime > 0 ? (Mouth.position - lastMouth) / Time.deltaTime : Vector3.zero;
            lastMouth = Mouth.position;
            hasLast = true;

            float tilt = Vector3.Dot(opening, up);
            // Turned upright again: full (it never runs out).
            if (!Full && tilt >= PourBelow) SetFull(true);
            if (Mould && Full && MouldStep(tilt)) { pending = 0; return; }
            if (!Full || tilt >= PourBelow) return;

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

        // The mould, for a full bucket. True when the sand stays in this frame (no pouring).
        private bool MouldStep(float tilt)
        {
            Vector2 uv;
            float above, surface;
            bool over = Sand.Probe(Mouth.position, out uv, out above, out surface, 0.2f);
            float scale = TrayScale();
            float gap = over ? (above - surface) * scale : float.MaxValue;   // rim above the sand, world metres
            bool upsideDown = tilt < -MouldFacingDown;

            if (Planted)
            {
                // Tipped off the sand before lifting: no castle, it just pours from here.
                if (!over || tilt > -0.5f) { Planted = false; return false; }
                if (gap > LiftGapMetres)
                {
                    Planted = false;
                    MakeCastle(plantedAt, Mouth.forward);
                    SetFull(false);
                    return true;
                }
                if (gap <= PlantGapMetres) plantedAt = Mouth.position;
                return true;
            }
            if (upsideDown && over && gap <= PlantGapMetres)
            {
                Planted = true;
                plantedAt = Mouth.position;
                return true;
            }
            // Upside down near the sand (on its way down to it, or lifted off without planting): packed sand stays in.
            return over && tilt < -0.4f && gap < HoldNearSandMetres;
        }

        private float TrayScale()
        {
            Transform placement = Sand.SandboxVRCamera.Placement;
            return placement != null ? Mathf.Max(1e-4f, placement.lossyScale.x) : 1f;
        }

        // Leave a castle the shape of the bucket's inside, its base on the sand under rimCentre (a world point).
        // `facing` turns the battlements with the bucket. Returns the volume added (DepthSource units).
        public float MakeCastle(Vector3 rimCentre, Vector3 facing)
        {
            if (Sand == null || !Sand.Ready || Mouth == null) return 0;
            Vector2 uv;
            float above, surface;
            if (!Sand.Probe(rimCentre, out uv, out above, out surface, 10f)) return 0;
            DepthSource ds = Sand.DepthSource;
            SandboxVRCamera vr = Sand.SandboxVRCamera;
            float width = vr.SandpitSizeMetres().x;
            // Bucket sizes in the tray's metres (the tray can be scaled; the bucket isn't).
            float toTray = transform.lossyScale.y / TrayScale();
            float h = Mouth.localPosition.y * toTray;
            float floor = (WallMetres + 0.002f) * toTray;
            float rimR = (RimRadiusMetres - WallMetres) * toTray;
            float topR = (RimRadiusMetres * BottomScale - WallMetres) * toTray;
            float height = h - floor;
            float wall = WallThickness * toTray, merlon = BattlementHeight * toTray;
            float courtyard = CourtyardDepth * toTray, tower = TowerRadius * toTray;

            // Base: the average sand height under the middle of the footprint.
            float baseSum = 0;
            int baseCount = 0;
            for (int k = 0; k < 9; k++)
            {
                float a = k * Mathf.PI * 2f / 8f, r = k == 8 ? 0 : rimR * 0.6f;
                Vector2 at = uv + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r / width;
                baseSum += vr.HeightToMetres(ds.GetHeight(at));
                baseCount++;
            }
            float baseMetres = baseSum / baseCount;
            float mpu = Sand.MetresPerUnit;

            // Which way the battlements face, as an angle in the tray's plane.
            Vector3 local = vr.Placement.InverseTransformDirection(facing);
            float turn = Mathf.Atan2(local.z, local.x);
            int merlons = Mathf.Max(3, Battlements);

            System.Func<float, float, float> shape = (dxUv, dyUv) =>
            {
                float dx = dxUv * width, dy = dyUv * width;   // tray metres
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                if (d > rimR) return -1f;
                // Tapered sides: narrower towards the top, like the bucket's inside upside down.
                float z = d <= topR ? height : height * (rimR - d) / Mathf.Max(1e-5f, rimR - topR);
                if (z >= height - courtyard)
                {
                    if (d < tower) z = height;                                  // the tower in the middle
                    else if (d > topR - wall)                                   // the wall round the top
                    {
                        float a = (Mathf.Atan2(dy, dx) - turn) / (Mathf.PI * 2f) * merlons;
                        bool gapHere = a - Mathf.Floor(a) >= 0.5f;
                        z = Mathf.Min(z, gapHere ? height - merlon : height);
                    }
                    else z = height - courtyard;                                // the courtyard
                }
                return (baseMetres + z) / mpu;
            };
            float added = ds.RaiseTo(uv, rimR / width, shape);
            ds.Pack(uv, (rimR + 0.004f * toTray) / width, StandSeconds, SlumpSeconds, Sand.ReposeAngleDegrees);
            CastlesMade++;
            return added;
        }

        // Shows or hides the sand inside.
        private void SetFull(bool full)
        {
            Full = full;
            if (sandRenderers == null)
            {
                var list = new System.Collections.Generic.List<Renderer>();
                foreach (Transform child in transform)
                    if (child.name == "BucketSand" || child.name == "BucketSandDisc")
                    {
                        var r = child.GetComponent<Renderer>();
                        if (r != null) list.Add(r);
                    }
                sandRenderers = list.ToArray();
            }
            foreach (Renderer r in sandRenderers)
                if (r != null) r.enabled = full;
        }
    }
}
