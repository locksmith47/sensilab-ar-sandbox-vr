//
//  RakeTool.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using System.Collections.Generic;
using UnityEngine;

namespace ARSandbox
{
    // A small zen-garden rake (about 35 cm): a handle that slopes down to a crossbar with a row of tines under it.
    // It rests beside the tray's right wall, handle towards you. Pick it up like the trowel and bucket (pinch the
    // handle or close your hand round it, see HeldTool); it keeps the pose it had in your hand when you picked it
    // up, so take it as you'd hold a rake. While held:
    //  - tines in the sand: each tine cuts a groove and the sand it moves is heaped between the tines, so dragging
    //    it draws parallel lines,
    //  - turned over (tines up) and dragged: the flat back of the crossbar scrapes the sand smooth, pushing it
    //    ahead like the trowel's blade.
    //
    // It is built at startup from a copy of the bucket (which carries the pinch grab set up by VRSetup), so it needs
    // no Set Up VR rerun. A scene that already has a RakeTool keeps its own.
    public class RakeTool : HeldTool
    {
        [Header("Shape (built at startup)")]
        public int Tines = 7;
        public float TineSpacingMetres = 0.025f;
        public float TineLengthMetres = 0.03f;
        public float HandleLengthMetres = 0.26f;
        // How far the handle slopes down from your hand to the crossbar.
        [Range(0, 60)] public float HandleSlopeDegrees = 25f;
        public Color WoodColour = new Color(0.74f, 0.56f, 0.34f);
        public Color GripColour = new Color(0.36f, 0.24f, 0.14f);

        [Header("Raking")]
        // Each tine cuts with a ball this big (metres), only GrooveDepthMetres deep, so the groove is a shallow
        // dish whose sides are no steeper than the sand's angle of repose: deep, steep-sided grooves looked right
        // for a moment and then slumped flat.
        public float GrooveRadiusMetres = 0.014f;
        // How deep a groove gets, however deep the tine goes (from the sand just ahead of the tine).
        public float GrooveDepthMetres = 0.003f;
        // A moving tine that's in the sand, or within TouchToleranceMetres above it, cuts at least this deep, so on
        // uneven sand every tine leaves a line. There's nothing to feel in VR, so skimming the sand counts.
        public float MinGrooveDepthMetres = 0.002f;
        public float TouchToleranceMetres = 0.01f;
        // Where the cut sand goes: a mound this wide (share of the tine spacing) halfway to the next tine.
        [Range(0.1f, 0.5f)] public float RidgeWidth = 0.3f;
        public float DigSpeedMetresPerSecond = 1.5f;
        // Tines count as down while (tine direction · up) is below this.
        [Range(-1, 0)] public float TinesDownBelow = -0.3f;
        // Fast strokes are filled in with up to this many steps a frame, so the grooves don't break into dots.
        public int MaxStepsPerFrame = 4;

        [Header("At half resolution (Settings > Quest)")]
        // The sand is drawn with cells twice as wide then, which smoothed the fine grooves away. So the rake gets
        // fewer, wider-spaced tines (same crossbar) and wider, deeper grooves (same side slope).
        public float HalfResTineSpacingScale = 2f;
        public float HalfResGrooveScale = 2f;
        public float HalfResTouchToleranceMetres = 0.015f;

        [Header("Smoothing with the back")]
        public bool SmoothWhenFlipped = true;
        public int SmoothSamples = 7;
        public float SmoothRadiusMetres = 0.012f;

        // Local space: the end of the handle is the origin, local +Z runs forward towards the crossbar, the tines
        // point down local -Y and the crossbar runs along local X.
        private Vector3[] tipLocal;
        private Vector3 headLocal;
        private float headHalfWidth, headThickness;
        private Material tineMaterial;
        // The tines as built: for half resolution or not, and their spacing.
        private bool tinesForHalf;
        private float tineSpacing;

        private Vector3[] lastTips;
        private bool lastValid;
        private Vector3 lastHead;
        private Vector3 headVelocity;

        // ------ Building it from the bucket ------
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AddToScene()
        {
            if (FindFirstObjectByType<RakeTool>(FindObjectsInactive.Include) != null) return;
            BucketTool bucket = FindFirstObjectByType<BucketTool>(FindObjectsInactive.Include);
            if (bucket == null) return;
            Build(bucket);
        }

        public static RakeTool Build(BucketTool bucket)
        {
            GameObject source = bucket.gameObject;
            // Copy it inactive, so nothing on the copy (the bucket's own script, the grab) starts before it's a rake.
            bool wasActive = source.activeSelf;
            source.SetActive(false);
            GameObject go = Instantiate(source, source.transform.parent);
            source.SetActive(wasActive);
            go.name = "Rake";

            Material baseMaterial = null;
            foreach (Renderer r in source.GetComponentsInChildren<Renderer>(true))
                if (r.sharedMaterial != null && r.name.StartsWith("BucketWall")) { baseMaterial = r.sharedMaterial; break; }
            if (baseMaterial == null)
                foreach (Renderer r in source.GetComponentsInChildren<Renderer>(true))
                    if (r.sharedMaterial != null) { baseMaterial = r.sharedMaterial; break; }

            DestroyImmediate(go.GetComponent<BucketTool>());
            var parts = new List<GameObject>();
            foreach (Transform child in go.transform)
                if (child.name.StartsWith("Bucket")) parts.Add(child.gameObject);
            foreach (GameObject part in parts) DestroyImmediate(part);

            RakeTool rake = go.AddComponent<RakeTool>();
            rake.Sand = bucket.Sand;
            rake.Hands = bucket.Hands;
            // Beside the tray's right wall, past the trowel, handle towards you (-Z), crossbar away.
            rake.DockPosition = new Vector3(0.65f, 0.2f, -0.12f);
            rake.DockEuler = Vector3.zero;
            rake.MassKg = 0.25f;
            rake.BuildShape(baseMaterial);
            Transform tray = rake.Tray;
            if (tray != null)
                go.transform.SetPositionAndRotation(tray.TransformPoint(rake.DockPosition), tray.rotation * Quaternion.Euler(rake.DockEuler));
            go.SetActive(true);
            return rake;
        }

        private void BuildShape(Material baseMaterial)
        {
            float slope = HandleSlopeDegrees * Mathf.Deg2Rad;
            Vector3 along = new Vector3(0f, -Mathf.Sin(slope), Mathf.Cos(slope));
            Vector3 handleEnd = along * HandleLengthMetres;
            headThickness = 0.014f;
            headHalfWidth = (Tines - 1) * TineSpacingMetres * 0.5f + 0.01f;
            headLocal = handleEnd + new Vector3(0f, -0.004f, 0.004f);

            Material wood = Tinted(baseMaterial, WoodColour);
            Material grip = Tinted(baseMaterial, GripColour);
            var colliders = new List<Collider>();
            const float gripLength = 0.1f;
            colliders.Add(Rod("RakeGrip", along * (gripLength * 0.5f), along, gripLength, 0.026f, grip, true));
            colliders.Add(Rod("RakeHandle", along * ((gripLength + HandleLengthMetres) * 0.5f), along,
                HandleLengthMetres - gripLength, 0.016f, wood, true));
            colliders.Add(Part("RakeHead", PrimitiveType.Cube, headLocal, Quaternion.identity,
                new Vector3(headHalfWidth * 2f, headThickness, headThickness), wood, true));

            tineMaterial = wood;
            BuildTines(SimQuality.HalfResolution);
            GripColliders = colliders.ToArray();
        }

        // The row of tines under the crossbar: Tines of them, or at half resolution fewer across the same width.
        private void BuildTines(bool half)
        {
            var old = new List<GameObject>();
            foreach (Transform child in transform)
                if (child.name.StartsWith("RakeTine")) old.Add(child.gameObject);
            foreach (GameObject g in old) Destroy(g);

            int count = Mathf.Max(1, Tines);
            float span = (count - 1) * TineSpacingMetres;
            tineSpacing = TineSpacingMetres;
            if (half && count > 2)
            {
                count = Mathf.Max(2, Mathf.RoundToInt(span / (TineSpacingMetres * Mathf.Max(1f, HalfResTineSpacingScale))) + 1);
                tineSpacing = span / (count - 1);
            }
            tinesForHalf = half;

            tipLocal = new Vector3[count];
            float rootY = headLocal.y - headThickness * 0.5f;
            float thickness = half ? 0.006f * Mathf.Max(1f, HalfResGrooveScale) * 0.75f : 0.006f;
            for (int i = 0; i < count; i++)
            {
                float x = (i - (count - 1) * 0.5f) * tineSpacing;
                Vector3 root = new Vector3(x, rootY, headLocal.z);
                Rod("RakeTine" + i, root + Vector3.down * (TineLengthMetres * 0.5f), Vector3.down, TineLengthMetres, thickness, tineMaterial, false);
                tipLocal[i] = root + Vector3.down * TineLengthMetres;
            }
            lastTips = new Vector3[count];
            lastValid = false;
        }

        private static Material Tinted(Material source, Color colour)
        {
            Material m = source != null ? new Material(source) : new Material(Shader.Find("Standard"));
            m.color = colour;
            if (m.HasProperty("_EmissionColor"))
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", colour * VRRoomLayout.DefaultBoxFill);
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0.15f);
            return m;
        }

        // A cylinder `length` long and `diameter` thick along `dir`, centred at `centre` (local space).
        private Collider Rod(string name, Vector3 centre, Vector3 dir, float length, float diameter, Material material, bool keepCollider)
        {
            return Part(name, PrimitiveType.Cylinder, centre, Quaternion.FromToRotation(Vector3.up, dir),
                new Vector3(diameter, length * 0.5f, diameter), material, keepCollider);
        }

        private Collider Part(string name, PrimitiveType shape, Vector3 position, Quaternion rotation, Vector3 scale,
            Material material, bool keepCollider)
        {
            GameObject part = GameObject.CreatePrimitive(shape);
            part.name = name;
            Collider collider = part.GetComponent<Collider>();
            if (!keepCollider)
            {
                DestroyImmediate(collider);
                collider = null;
            }
            part.transform.SetParent(transform, false);
            part.transform.localPosition = position;
            part.transform.localRotation = rotation;
            part.transform.localScale = scale;
            var renderer = part.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return collider;
        }

        // Where it touches the sand when let go: along the handle, the crossbar's corners and the tine tips.
        protected override Vector3[] BuildContactPoints()
        {
            if (tipLocal == null) return base.BuildContactPoints();
            var points = new List<Vector3>(tipLocal);
            float slope = HandleSlopeDegrees * Mathf.Deg2Rad;
            Vector3 along = new Vector3(0f, -Mathf.Sin(slope), Mathf.Cos(slope));
            for (int i = 0; i <= 3; i++) points.Add(along * (HandleLengthMetres * i / 3f));
            float h = headThickness * 0.5f;
            foreach (float side in new[] { -1f, 1f })
            {
                points.Add(headLocal + new Vector3(side * headHalfWidth, h, -h));
                points.Add(headLocal + new Vector3(side * headHalfWidth, h, h));
                points.Add(headLocal + new Vector3(side * headHalfWidth, -h, h));
                points.Add(headLocal + new Vector3(side * headHalfWidth, -h, -h));
            }
            return points.ToArray();
        }

        // ------ Raking ------
        protected override void ToolUpdate()
        {
            if (tipLocal != null && tinesForHalf != SimQuality.HalfResolution)
            {
                BuildTines(SimQuality.HalfResolution);
                RefreshContactPoints();
            }
            if (tipLocal == null || Sand == null || !Sand.Ready || !IsHeld)
            {
                lastValid = false;
                return;
            }
            Vector3 up = Sand.Up;
            Vector3 head = transform.TransformPoint(headLocal);
            float dt = Time.deltaTime;
            headVelocity = lastValid && dt > 0 ? (head - lastHead) / dt : Vector3.zero;
            lastHead = head;

            bool changed = false;
            float tinesUp = Vector3.Dot(-transform.up, up);
            if (tinesUp < TinesDownBelow) changed = Rake(up);
            else if (SmoothWhenFlipped && tinesUp > -TinesDownBelow) changed = Smooth(up);

            for (int i = 0; i < tipLocal.Length; i++) lastTips[i] = transform.TransformPoint(tipLocal[i]);
            lastValid = true;
            if (changed) Sand.RelaxAround(head, headHalfWidth + 0.04f);
        }

        // For checks without hands: drag the rake (tines down, crossbar across the stroke) from `from` to `to` (world
        // points for the middle of the tine tips) in `frames` steps, the tips `depth` metres under the sand
        // surface. Returns how many steps cut sand.
        public int SimulateStroke(Vector3 from, Vector3 to, int frames, float depth)
        {
            if (tipLocal == null || Sand == null || !Sand.Ready) return 0;
            Vector3 up = Sand.Up;
            Vector3 dir = Vector3.ProjectOnPlane(to - from, up).normalized;
            // Crossbar across the stroke, tines down, pulled: the handle points the way it's going. Tilted
            // sideways to follow the slope under the crossbar, as a hand would.
            Quaternion level = Quaternion.LookRotation(-dir, up);
            Vector3 crossbar = level * Vector3.right;
            Vector3 tipsMid = Vector3.zero;
            foreach (Vector3 t in tipLocal) tipsMid += t;
            tipsMid /= tipLocal.Length;
            lastValid = false;
            int moved = 0;
            for (int f = 0; f <= frames; f++)
            {
                Vector3 p = Vector3.Lerp(from, to, f / (float)Mathf.Max(1, frames));
                Vector2 uv;
                float above, surface;
                if (Sand.Probe(p, out uv, out above, out surface, 100f)) p += up * (surface - above - depth);
                float left, right, a;
                Quaternion rotation = level;
                if (Sand.Probe(p - crossbar * headHalfWidth, out uv, out a, out left, 100f)
                    && Sand.Probe(p + crossbar * headHalfWidth, out uv, out a, out right, 100f))
                {
                    Vector3 tilted = (crossbar * (2f * headHalfWidth) + up * (right - left)).normalized;
                    rotation = Quaternion.LookRotation(-dir, Vector3.Cross(-dir, tilted));
                }
                transform.SetPositionAndRotation(p - rotation * tipsMid, rotation);
                // Pressed down as a hand would: until the highest tine is `depth` in, or the lowest is in twice that
                // (or its whole length).
                float shallowest = float.MaxValue, deepest = float.MinValue;
                foreach (Vector3 t in tipLocal)
                {
                    float tipAbove, tipSurface;
                    // Ahead of the tine, where it hasn't cut yet (in its own groove this pressed deeper every step).
                    if (!Sand.Probe(transform.TransformPoint(t) + dir * 0.025f, out uv, out tipAbove, out tipSurface, 100f)) continue;
                    shallowest = Mathf.Min(shallowest, tipSurface - tipAbove);
                    deepest = Mathf.Max(deepest, tipSurface - tipAbove);
                }
                if (shallowest != float.MaxValue)
                {
                    float press = Mathf.Min(depth - shallowest, Mathf.Min(TineLengthMetres, depth * 2f) - deepest);
                    transform.position -= up * press;
                }
                if (Rake(up)) moved++;
                for (int i = 0; i < tipLocal.Length; i++) lastTips[i] = transform.TransformPoint(tipLocal[i]);
                lastValid = true;
            }
            lastValid = false;
            return moved;
        }

        // Each tine cuts a groove; what it cuts is heaped halfway to its neighbours, so ridges rise between grooves.
        private bool Rake(Vector3 up)
        {
            bool half = tinesForHalf;
            float scale = half ? Mathf.Max(1f, HalfResGrooveScale) : 1f;
            float radius = Mathf.Max(GrooveRadiusMetres * scale, Sand.PixelMetres * 2f);
            float maxDepth = Mathf.Min(GrooveDepthMetres * scale, radius * 0.5f);
            float minDepth = Mathf.Min(MinGrooveDepthMetres * scale, maxDepth);
            float touch = half ? HalfResTouchToleranceMetres : TouchToleranceMetres;
            // Half the width of the groove at its full depth.
            float halfWidth = Mathf.Sqrt(Mathf.Max(1e-8f, 2f * radius * maxDepth - maxDepth * maxDepth));
            float maxStep = DigSpeedMetresPerSecond * Time.deltaTime;
            Vector3 across = Vector3.ProjectOnPlane(transform.right, up);
            across = across.sqrMagnitude > 1e-6f ? across.normalized * (tineSpacing * 0.5f) : Vector3.zero;
            float ridgeRadius = tineSpacing * RidgeWidth;

            // Steps along the stroke since last frame, from the tine that moved furthest.
            int steps = 1;
            if (lastValid)
            {
                float furthest = 0;
                for (int i = 0; i < tipLocal.Length; i++)
                    furthest = Mathf.Max(furthest, (transform.TransformPoint(tipLocal[i]) - lastTips[i]).magnitude);
                steps = Mathf.Clamp(Mathf.CeilToInt(furthest / (halfWidth * 0.8f)), 1, Mathf.Max(1, MaxStepsPerFrame));
            }

            bool changed = false;
            for (int i = 0; i < tipLocal.Length; i++)
            {
                Vector3 tip = transform.TransformPoint(tipLocal[i]);
                Vector3 from = lastValid ? lastTips[i] : tip;
                // Which way the tine is going: the sand just ahead of it (past what this tine cuts) is the surface
                // the groove's depth is measured from. Measured in its own groove, it went deeper every step.
                Vector3 move = Vector3.ProjectOnPlane(tip - from, up);
                bool moving = move.magnitude > 0.002f;
                Vector3 ahead = moving ? move.normalized * (halfWidth + 0.003f) : Vector3.zero;
                for (int s = 1; s <= steps; s++)
                {
                    Vector3 p = Vector3.Lerp(from, tip, s / (float)steps);
                    Vector2 uv;
                    float above, surface;
                    if (!Sand.Probe(p + ahead, out uv, out above, out surface)) continue;
                    float inSand = surface - above;
                    if (inSand < -touch) continue;
                    // A still tine only cuts what's above its tip (nothing, once it's made its dip).
                    float depth = moving ? Mathf.Clamp(inSand, minDepth, maxDepth) : Mathf.Min(inSand, maxDepth);
                    if (depth <= 0f) continue;
                    // The ball's bottom `depth` under the sand ahead.
                    Vector3 bottom = p + up * (inSand - depth);
                    float removed = Sand.CarveAt(bottom + up * radius, radius, maxStep, relax: false);
                    if (removed <= 0) continue;
                    changed = true;
                    Sand.DepositAt(p + across, ridgeRadius, removed * 0.5f, 0f, relax: false);
                    Sand.DepositAt(p - across, ridgeRadius, removed * 0.5f, 0f, relax: false);
                }
            }
            return changed;
        }

        // Turned over: the back of the crossbar scrapes down to its own height and shoves the sand ahead.
        private bool Smooth(Vector3 up)
        {
            float radius = SmoothRadiusMetres;
            float maxStep = DigSpeedMetresPerSecond * Time.deltaTime;
            Vector3 velocity = Vector3.ProjectOnPlane(headVelocity, up);
            Vector3 pushDir = velocity.magnitude > 0.03f ? velocity.normalized : Vector3.zero;
            // The crossbar's top face, now facing down.
            float faceY = headLocal.y + headThickness * 0.5f;
            int samples = Mathf.Max(2, SmoothSamples);
            bool changed = false;
            for (int k = 0; k < samples; k++)
            {
                float x = Mathf.Lerp(-headHalfWidth, headHalfWidth, k / (float)(samples - 1));
                Vector3 p = transform.TransformPoint(new Vector3(x, faceY, headLocal.z));
                float removed = Sand.CarveAt(p + up * radius, radius, maxStep, relax: false);
                if (removed <= 0) continue;
                changed = true;
                Vector3 at = pushDir != Vector3.zero ? p + pushDir * radius : p;
                Sand.PushAside(at, radius, removed, pushDir, relax: false, pushSpeed: velocity.magnitude);
            }
            return changed;
        }
    }
}
