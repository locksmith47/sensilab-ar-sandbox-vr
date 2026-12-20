//
//  HandSimTrigger.cs
//
//  Hold an open hand, palm down, over the sand to start the running simulation under it, as well as by touching
//  the panel's sandbox view:
//    Water: rain falls from the hand and adds water where it lands (either water simulation).
//    Fire:  lightning strikes from the hand and starts fires where it hits.
//    Wind:  orange dust streams down from the hand and is picked up by the wind.
//    Slime: more of the species picked on the slime page falls from the hand, in its colour.
//    Ants:  food drops from the hand, a pile at a time, or a spider or a grasshopper if that's picked, or rain falls
//           (Rain picked) that brings the water up and soaks into the nest.
//  The hand has to be open, palm down, at least StartHoverMetres above the sand and held still there for
//  HoldSeconds, so reaching down to dig, scoop or carry sand doesn't set it off. While it is held, a cloud
//  fades in under the hand, so you can see it coming (and move away if you didn't mean it). Once going, it
//  follows the hand and stops when the hand drops below MinHoverMetres, closes or turns over.
//  Added at runtime by HandSculpt.
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using UnityEngine;

namespace ARSandbox
{
    public class HandSimTrigger : MonoBehaviour
    {
        public HandSculpt Hands;
        public HandInput HandInput;

        [Header("When a hand counts as hovering")]
        // Mean fingertip-to-palm distance (metres) for an open hand; HandSculpt reads about 0.09+ for a flat hand.
        public float OpenAbove = 0.08f;
        // How squarely the palm faces down (1 = straight down).
        [Range(0, 1)] public float PalmDownAbove = 0.6f;
        // Height of the palm above the sand surface under it: to start, and to keep going once started.
        public float StartHoverMetres = 0.12f;
        public float MinHoverMetres = 0.07f;
        public float MaxHoverMetres = 0.6f;
        // Held still (the palm slower than StillSpeed) this long to start. Moving drains the build-up twice as fast.
        public float HoldSeconds = 0.9f;
        public float StillSpeed = 0.12f;
        public float ReleaseSeconds = 0.15f;

        [Header("Cloud")]
        // Low-poly puffs under the palm that grow and thicken as the hold builds up.
        public float CloudBelowPalmMetres = 0.045f;
        public float CloudRadiusMetres = 0.055f;
        public int CloudPuffs = 7;
        public Color RainCloudColour = new Color(0.93f, 0.95f, 0.98f, 0.92f);
        public Color StormCloudColour = new Color(0.34f, 0.35f, 0.4f, 0.95f);
        public Color DustCloudColour = new Color(0.88f, 0.62f, 0.32f, 0.85f);
        public Color FoodCloudColour = new Color(0.97f, 0.85f, 0.55f, 0.9f);

        [Header("Effects")]
        public float RainRadiusMetres = 0.06f;
        public float RainSpeed = 2f;
        public Color RainColour = new Color(0.65f, 0.8f, 1f, 0.7f);
        public Color BoltColour = new Color(0.75f, 0.85f, 1f, 1f);
        public Vector2 StrikeEverySeconds = new Vector2(0.25f, 0.6f);
        public float StrikeSeconds = 0.15f;
        public float StrikeSpreadMetres = 0.03f;
        public float DustRadiusMetres = 0.05f;
        public float DustSpeed = 0.5f;
        public Color DustColour = new Color(1f, 0.55f, 0.12f, 0.9f);

        [Header("Testing")]
        // Pretend the right hand is open, palm down, at DebugPalmWorld (for scripted checks without a headset).
        public bool DebugHover = false;
        public Vector3 DebugPalmWorld;
        public bool DebugLog = false;
        // Gesture ticks sent and lightning strikes so far, for checking.
        public int TouchFrames { get; private set; }
        public int Strikes { get; private set; }

        public enum Mode { None, Water, Fire, Wind, Garden, SphWater, Slime, Ants }
        public Mode ActiveMode { get; private set; }

        private const int LeftTouchID = 100001, RightTouchID = 100002;

        private class HandState
        {
            public bool Left;
            public float HoverTime, LostTime;
            public bool Active, Touching;
            public Vector3 Palm, Surface;
            public Vector3 LastPalm;
            public bool HasLastPalm;
            public float Speed;
            public Transform Cloud;
            public Transform[] Puffs;
            public Vector3[] PuffOffsets;
            public float[] PuffSizes;
            public MeshRenderer[] PuffRenderers;
            public float CloudShown;   // 0..1, eased towards the build-up
            public float NextStrike, StrikeEnd, NextBoltShape;
            public Vector3 StrikePoint;
            public ParticleSystem Rain, Dust, Sparks;
            public LineRenderer Bolt, Branch;
        }

        private HandState left, right;
        private Material dotMaterial, lineMaterial, cloudMaterial;
        private Mesh puffMesh;
        private MaterialPropertyBlock cloudBlock;
        private WaterSimulation.WaterSimulation water;
        private FireSimulation.FireSimulation fire;
        private WindSimulation.WindSimulation wind;
        private float nextFind;

        private SandPhysics Sand { get { return Hands != null ? Hands.Sand : null; } }

        private void Start()
        {
            if (Hands == null) Hands = GetComponent<HandSculpt>();
            if (HandInput == null) HandInput = FindFirstObjectByType<HandInput>(FindObjectsInactive.Include);
            var shader = Resources.Load<Shader>("HandEffects/HandEffect");
            if (shader == null) shader = Shader.Find("Hidden/Sandbox/HandEffect");
            dotMaterial = new Material(shader) { name = "Hand Effect Dots" };
            dotMaterial.SetFloat("_Shape", 0);
            dotMaterial.SetFloat("_Core", 1.6f);
            var cloudShader = Resources.Load<Shader>("HandEffects/LowPolyCloud");
            if (cloudShader == null) cloudShader = Shader.Find("Hidden/Sandbox/LowPolyCloud");
            if (cloudShader != null) cloudMaterial = new Material(cloudShader) { name = "Hand Cloud" };
            puffMesh = LowPolyPuff();
            cloudBlock = new MaterialPropertyBlock();
            lineMaterial = new Material(shader) { name = "Hand Effect Bolt" };
            lineMaterial.SetFloat("_Shape", 1);
            lineMaterial.SetFloat("_Core", 2.5f);
            left = MakeHand(true);
            right = MakeHand(false);
        }

        private void OnDisable()
        {
            if (left != null) Stop(left);
            if (right != null) Stop(right);
            foreach (HandState h in new[] { left, right })
                if (h != null && h.Cloud != null) { h.CloudShown = 0; h.Cloud.gameObject.SetActive(false); }
        }

        private void Update()
        {
            if (left == null) return;
            ActiveMode = FindMode();
            UpdateHand(left);
            UpdateHand(right);
        }

        private Mode FindMode()
        {
            if (Time.time >= nextFind && (water == null || fire == null || wind == null))
            {
                nextFind = Time.time + 2f;
                if (water == null) water = FindFirstObjectByType<WaterSimulation.WaterSimulation>(FindObjectsInactive.Include);
                if (fire == null) fire = FindFirstObjectByType<FireSimulation.FireSimulation>(FindObjectsInactive.Include);
                if (wind == null) wind = FindFirstObjectByType<WindSimulation.WindSimulation>(FindObjectsInactive.Include);
            }
            if (water != null && water.isActiveAndEnabled) return Mode.Water;
            var sph = SphWater.SphWaterMode.Instance;
            if (sph != null && sph.isActiveAndEnabled) return Mode.SphWater;
            if (fire != null && fire.isActiveAndEnabled) return Mode.Fire;
            if (wind != null && wind.isActiveAndEnabled) return Mode.Wind;
            var garden = Gardening.GardeningMode.Instance;
            if (garden != null && garden.isActiveAndEnabled) return Mode.Garden;
            var slime = Slime.SlimeMode.Instance;
            if (slime != null && slime.isActiveAndEnabled) return Mode.Slime;
            var ants = AntColony.AntColonyMode.Instance;
            if (ants != null && ants.isActiveAndEnabled) return Mode.Ants;
            return Mode.None;
        }

        private void UpdateHand(HandState h)
        {
            Vector3 palm = Vector3.zero, surface = Vector3.zero;
            float minHover = h.Active ? MinHoverMetres : StartHoverMetres;
            bool hovering = ActiveMode != Mode.None && HandInput != null && Hovering(h.Left, minHover, out palm, out surface);
            if (hovering)
            {
                // How fast the palm moves (smoothed): building up needs a still hand.
                float dt = Mathf.Max(Time.deltaTime, 1e-4f);
                float speed = h.HasLastPalm ? Vector3.Distance(palm, h.LastPalm) / dt : 0f;
                h.Speed = Mathf.Lerp(h.Speed, speed, Mathf.Clamp01(dt * 10f));
                h.LastPalm = palm;
                h.HasLastPalm = true;
                h.Palm = palm;
                h.Surface = surface;
                h.LostTime = 0;
                if (h.Active || h.Speed <= StillSpeed) h.HoverTime += Time.deltaTime;
                else h.HoverTime = Mathf.Max(0, h.HoverTime - 2f * Time.deltaTime);
                if (!h.Active && h.HoverTime >= HoldSeconds)
                {
                    h.Active = true;
                    h.NextStrike = Time.time;
                    if (DebugLog) Debug.Log("[HandSimTrigger] " + (h.Left ? "left" : "right") + " hand starts " + ActiveMode);
                }
            }
            else
            {
                h.HoverTime = 0;
                h.HasLastPalm = false;
                h.Speed = 0;
                if (h.Active)
                {
                    h.LostTime += Time.deltaTime;
                    if (h.LostTime >= ReleaseSeconds || ActiveMode == Mode.None) Stop(h);
                }
            }
            UpdateCloud(h, hovering);
            if (!h.Active) return;

            Mode mode = ActiveMode;
            bool antRain = mode == Mode.Ants && AntColony.AntColonyMode.Instance.RainFromHand;
            SetEmitting(h.Rain, mode == Mode.Water || mode == Mode.Garden || mode == Mode.SphWater || antRain);
            SetEmitting(h.Dust, mode == Mode.Wind || mode == Mode.Slime);
            if (mode == Mode.Wind || mode == Mode.Slime)
            {
                var dust = h.Dust.main;
                dust.startColor = mode == Mode.Slime ? Slime.SlimeMode.Instance.SelectedColour : DustColour;
            }
            if (mode != Mode.Fire)
            {
                h.Bolt.enabled = false;
                h.Branch.enabled = false;
            }
            float height = Vector3.Distance(h.Palm, h.Surface);
            Vector3 down = (h.Surface - h.Palm).normalized;
            switch (mode)
            {
                case Mode.Water:
                    Aim(h.Rain, h.Palm + down * CloudBelowPalmMetres, down, height - CloudBelowPalmMetres, RainSpeed);
                    Touch(h, Jitter(h.Surface, RainRadiusMetres));
                    break;
                case Mode.Garden:
                    // Rain on the garden: wets the sand under the hand (no simulation to touch).
                    Aim(h.Rain, h.Palm + down * CloudBelowPalmMetres, down, height - CloudBelowPalmMetres, RainSpeed);
                    Gardening.GardeningMode.Instance.AddWater(Jitter(h.Surface, RainRadiusMetres), RainRadiusMetres * 1.5f, 2.5f * Time.deltaTime);
                    break;
                case Mode.SphWater:
                    // Rain into the SPH water: particles start just above the sand under the hand.
                    Aim(h.Rain, h.Palm + down * CloudBelowPalmMetres, down, height - CloudBelowPalmMetres, RainSpeed);
                    SphWater.SphWaterMode.Instance.AddRainWorld(h.Palm, h.Surface, RainRadiusMetres, Time.deltaTime, h.Left ? 0 : 1);
                    TouchFrames++;
                    break;
                case Mode.Wind:
                    Aim(h.Dust, h.Palm, down, height, DustSpeed);
                    Touch(h, Jitter(h.Surface, DustRadiusMetres));
                    break;
                case Mode.Slime:
                    Aim(h.Dust, h.Palm + down * CloudBelowPalmMetres, down, height - CloudBelowPalmMetres, DustSpeed);
                    Slime.SlimeMode.Instance.AddSlimeWorld(h.Surface, DustRadiusMetres, Time.deltaTime);
                    TouchFrames++;
                    break;
                case Mode.Ants:
                    if (antRain)
                    {
                        Aim(h.Rain, h.Palm + down * CloudBelowPalmMetres, down, height - CloudBelowPalmMetres, RainSpeed);
                        AntColony.AntColonyMode.Instance.RainWorld(h.Surface, RainRadiusMetres, Time.deltaTime);
                    }
                    else AntColony.AntColonyMode.Instance.DropFoodWorld(h.Surface, height - CloudBelowPalmMetres, h.Left ? 0 : 1);
                    TouchFrames++;
                    break;
                case Mode.Fire:
                    Lightning(h);
                    break;
            }
        }

        // Open hand, palm down, over the sand and clear of it. palm/surface: the palm centre and the sand
        // surface point under it (world).
        private bool Hovering(bool isLeft, float minHover, out Vector3 palm, out Vector3 surface)
        {
            palm = surface = Vector3.zero;
            SandPhysics sand = Sand;
            if (sand == null || !sand.Ready) return false;
            Vector3 up = sand.Up;
            Vector3 normal;
            if (DebugHover)
            {
                if (isLeft) return false;
                palm = DebugPalmWorld;
                normal = -up;
            }
            else
            {
                if (Hands == null || Hands.IsHoldingTool(isLeft)) return false;
                float openness;
                bool pinching;
                if (!Hands.TryGetGripState(isLeft, out openness, out pinching) || pinching || openness < OpenAbove) return false;
                if (!Hands.TryGetPalm(isLeft, out palm, out normal)) return false;
            }
            if (Vector3.Dot(normal, -up) < PalmDownAbove) return false;
            Vector2 uv;
            float above, top;
            if (!sand.Probe(palm, out uv, out above, out top)) return false;
            float clearance = above - top;
            if (clearance < minHover || clearance > MaxHoverMetres) return false;
            surface = palm - up * clearance;
            return true;
        }

        private Vector3 Jitter(Vector3 surfacePoint, float radius)
        {
            SandPhysics sand = Sand;
            Vector2 r = Random.insideUnitCircle * radius;
            Transform placement = sand.SandboxVRCamera.Placement;
            Vector3 p = surfacePoint + placement.right * r.x + placement.forward * r.y;
            Vector2 uv;
            float above, top;
            if (sand.Probe(p, out uv, out above, out top, 100f)) p += sand.Up * (top - above);
            return p;
        }

        // Sends the point (world, on the sand) to the simulations as a touch.
        private void Touch(HandState h, Vector3 worldOnSand)
        {
            Matrix4x4 sandboxToWorld;
            if (!Sand.SandboxVRCamera.TryGetSandboxToWorld(out sandboxToWorld)) return;
            Vector3 sandboxPoint = sandboxToWorld.inverse.MultiplyPoint(worldOnSand);
            HandInput.OnSandboxTouch(h.Left ? LeftTouchID : RightTouchID, sandboxPoint);
            h.Touching = true;
            TouchFrames++;
        }

        private void EndTouch(HandState h)
        {
            if (!h.Touching) return;
            h.Touching = false;
            if (HandInput != null) HandInput.OnSandboxTouchEnd(h.Left ? LeftTouchID : RightTouchID);
        }

        private void Stop(HandState h)
        {
            h.Active = false;
            h.HoverTime = h.LostTime = 0;
            EndTouch(h);
            SetEmitting(h.Rain, false);
            SetEmitting(h.Dust, false);
            if (h.Bolt != null) h.Bolt.enabled = false;
            if (h.Branch != null) h.Branch.enabled = false;
        }

        // ------ The cloud ------
        // Low-poly puffs under the palm: they grow and thicken as the hold builds up (so you can see it coming),
        // stay while it runs, and shrink away when the hand moves off.
        private void UpdateCloud(HandState h, bool hovering)
        {
            if (h.Cloud == null) return;
            float charge = h.Active ? 1f : Mathf.Clamp01(h.HoverTime / HoldSeconds);
            float target = hovering && ActiveMode != Mode.None ? charge : 0f;
            h.CloudShown = Mathf.MoveTowards(h.CloudShown, target, Time.deltaTime * (target > h.CloudShown ? 4f : 2.5f));
            bool show = h.CloudShown > 0.01f;
            if (h.Cloud.gameObject.activeSelf != show) h.Cloud.gameObject.SetActive(show);
            if (!show) return;

            Vector3 up = Sand != null ? Sand.Up : Vector3.up;
            Transform placement = Sand != null && Sand.SandboxVRCamera != null ? Sand.SandboxVRCamera.Placement : null;
            Quaternion frame = placement != null ? placement.rotation : Quaternion.identity;
            h.Cloud.SetPositionAndRotation(h.Palm - up * CloudBelowPalmMetres, frame);
            Color colour = ActiveMode == Mode.Fire ? StormCloudColour : ActiveMode == Mode.Wind ? DustCloudColour
                          : ActiveMode == Mode.Ants && !AntColony.AntColonyMode.Instance.RainFromHand ? FoodCloudColour : RainCloudColour;
            if (ActiveMode == Mode.Slime)
            {
                colour = Slime.SlimeMode.Instance.SelectedColour;
                colour.a = DustCloudColour.a;
            }
            float shown = h.CloudShown;
            float grow = Mathf.SmoothStep(0f, 1f, shown);
            colour.a *= Mathf.Lerp(0.6f, 1f, shown);
            cloudBlock.SetColor("_Color", colour);
            float t = Time.time;
            for (int i = 0; i < h.Puffs.Length; i++)
            {
                // Each puff swells in turn, and drifts a little.
                float own = Mathf.Clamp01(grow * 1.4f - i * 0.4f / h.Puffs.Length);
                Vector3 drift = new Vector3(Mathf.Sin(t * 0.9f + i * 1.7f), Mathf.Sin(t * 1.3f + i), Mathf.Cos(t * 0.7f + i * 2.3f)) * 0.004f;
                h.Puffs[i].localPosition = h.PuffOffsets[i] * Mathf.Lerp(0.6f, 1f, grow) + drift;
                h.Puffs[i].localScale = Vector3.one * h.PuffSizes[i] * own;
                h.Puffs[i].localRotation = Quaternion.Euler(i * 37f + t * 6f, i * 53f, i * 19f);
                h.PuffRenderers[i].SetPropertyBlock(cloudBlock);
            }
        }

        private void MakeCloud(HandState h, string side)
        {
            var root = new GameObject(side + " Cloud").transform;
            root.SetParent(transform, false);
            int n = Mathf.Max(3, CloudPuffs);
            h.Cloud = root;
            h.Puffs = new Transform[n];
            h.PuffOffsets = new Vector3[n];
            h.PuffSizes = new float[n];
            h.PuffRenderers = new MeshRenderer[n];
            var random = new System.Random(h.Left ? 11 : 23);
            for (int i = 0; i < n; i++)
            {
                var puff = new GameObject("Puff " + i);
                puff.transform.SetParent(root, false);
                puff.AddComponent<MeshFilter>().sharedMesh = puffMesh;
                var renderer = puff.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = cloudMaterial;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                // A flattish heap: the biggest puffs in the middle, smaller ones round the edge and on top.
                float a = i * Mathf.PI * 2f / n + (float)random.NextDouble() * 0.6f;
                float r = i == 0 ? 0f : CloudRadiusMetres * (0.45f + 0.45f * (float)random.NextDouble());
                h.PuffOffsets[i] = new Vector3(Mathf.Cos(a) * r, (float)random.NextDouble() * 0.015f + (i == 0 ? 0.008f : 0f), Mathf.Sin(a) * r);
                h.PuffSizes[i] = (i == 0 ? 0.075f : 0.045f + 0.02f * (float)random.NextDouble());
                h.Puffs[i] = puff.transform;
                h.PuffRenderers[i] = renderer;
            }
            root.gameObject.SetActive(false);
        }

        // An icosahedron split once (80 faces), with every face's own normal so it looks faceted. 1 across.
        private static Mesh LowPolyPuff()
        {
            float t = (1f + Mathf.Sqrt(5f)) / 2f;
            var v = new System.Collections.Generic.List<Vector3>
            {
                new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0),
                new Vector3(0, -1, t), new Vector3(0, 1, t), new Vector3(0, -1, -t), new Vector3(0, 1, -t),
                new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1),
            };
            int[] f =
            {
                0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8,
                3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1,
            };
            var tris = new System.Collections.Generic.List<Vector3>();
            for (int i = 0; i < f.Length; i += 3)
            {
                Vector3 a = v[f[i]].normalized, b = v[f[i + 1]].normalized, c = v[f[i + 2]].normalized;
                Vector3 ab = (a + b).normalized, bc = (b + c).normalized, ca = (c + a).normalized;
                tris.AddRange(new[] { a, ab, ca, b, bc, ab, c, ca, bc, ab, bc, ca });
            }
            var vertices = new Vector3[tris.Count];
            var normals = new Vector3[tris.Count];
            var indices = new int[tris.Count];
            for (int i = 0; i < tris.Count; i += 3)
            {
                // A little lumpy, so it doesn't read as a ball.
                Vector3 p0 = tris[i] * Lump(tris[i]), p1 = tris[i + 1] * Lump(tris[i + 1]), p2 = tris[i + 2] * Lump(tris[i + 2]);
                Vector3 n = Vector3.Cross(p1 - p0, p2 - p0).normalized;
                vertices[i] = p0 * 0.5f; vertices[i + 1] = p1 * 0.5f; vertices[i + 2] = p2 * 0.5f;
                normals[i] = normals[i + 1] = normals[i + 2] = n;
                indices[i] = i; indices[i + 1] = i + 1; indices[i + 2] = i + 2;
            }
            var mesh = new Mesh { name = "Low Poly Puff", vertices = vertices, normals = normals, triangles = indices };
            mesh.RecalculateBounds();
            return mesh;
        }

        private static float Lump(Vector3 p)
        {
            return 0.88f + 0.12f * Mathf.Sin(p.x * 5.1f + 1.3f) * Mathf.Sin(p.y * 4.3f + 0.7f) * Mathf.Sin(p.z * 3.7f + 2.1f) + 0.06f * p.y;
        }

        // ------ Lightning ------
        private void Lightning(HandState h)
        {
            float now = Time.time;
            if (now >= h.NextStrike)
            {
                h.StrikePoint = Jitter(h.Surface, StrikeSpreadMetres);
                h.StrikeEnd = now + StrikeSeconds;
                h.NextStrike = now + Random.Range(StrikeEverySeconds.x, StrikeEverySeconds.y);
                h.NextBoltShape = 0;
                Strikes++;
                if (h.Sparks != null)
                {
                    h.Sparks.transform.position = h.StrikePoint;
                    h.Sparks.transform.rotation = Quaternion.LookRotation(Sand.Up);
                    h.Sparks.Emit(18);
                }
            }
            bool striking = now < h.StrikeEnd;
            h.Bolt.enabled = striking;
            h.Branch.enabled = striking && h.Branch.positionCount > 1;
            if (striking)
            {
                if (now >= h.NextBoltShape)
                {
                    h.NextBoltShape = now + 0.04f;
                    ShapeBolt(h);
                }
                Touch(h, h.StrikePoint);
            }
            else
            {
                EndTouch(h);
            }
        }

        private void ShapeBolt(HandState h)
        {
            Vector3 from = h.Palm + (h.Surface - h.Palm).normalized * 0.02f;
            Vector3 to = h.StrikePoint;
            Vector3 along = to - from;
            float length = along.magnitude;
            Vector3 side = Vector3.Cross(along, Random.onUnitSphere).normalized;
            Vector3 side2 = Vector3.Cross(along.normalized, side);
            const int points = 16;
            h.Bolt.positionCount = points;
            Vector3 mid = from;
            int branchFrom = Random.Range(4, 10);
            for (int i = 0; i < points; i++)
            {
                float t = i / (float)(points - 1);
                float wobble = (i == 0 || i == points - 1) ? 0 : length * 0.08f * Mathf.Sin(t * Mathf.PI);
                Vector3 p = from + along * t + side * Random.Range(-wobble, wobble) + side2 * Random.Range(-wobble, wobble);
                h.Bolt.SetPosition(i, p);
                if (i == branchFrom) mid = p;
            }
            // A short fork off the main bolt.
            const int branchPoints = 6;
            h.Branch.positionCount = branchPoints;
            Vector3 dir = (along.normalized + side * Random.Range(-0.9f, 0.9f)).normalized;
            float branchLength = length * Random.Range(0.15f, 0.3f);
            for (int i = 0; i < branchPoints; i++)
            {
                float t = i / (float)(branchPoints - 1);
                Vector3 p = mid + dir * branchLength * t + Random.insideUnitSphere * branchLength * 0.08f * (i == 0 ? 0 : 1);
                h.Branch.SetPosition(i, p);
            }
        }

        // ------ Particles ------
        private static void SetEmitting(ParticleSystem ps, bool on)
        {
            if (ps == null) return;
            if (on && !ps.isEmitting) ps.Play();
            else if (!on && ps.isEmitting) ps.Stop(false, ParticleSystemStopBehavior.StopEmitting);
        }

        // Points the emitter down from the palm and makes particles live about as long as the fall to the sand.
        private static void Aim(ParticleSystem ps, Vector3 palm, Vector3 down, float height, float speed)
        {
            ps.transform.position = palm;
            ps.transform.rotation = Quaternion.LookRotation(down);
            var main = ps.main;
            main.startLifetime = Mathf.Clamp(height / Mathf.Max(0.05f, speed), 0.05f, 2f);
        }

        private HandState MakeHand(bool isLeft)
        {
            var h = new HandState { Left = isLeft };
            string side = isLeft ? "Left" : "Right";
            h.Rain = MakeParticles(side + " Rain", RainColour, 0.006f, RainSpeed, 3f, RainRadiusMetres, 700, true, 0, 0);
            h.Dust = MakeParticles(side + " Wind Dust", DustColour, 0.009f, DustSpeed, 30f, DustRadiusMetres * 0.6f, 90, false, 0, 0.25f);
            h.Sparks = MakeParticles(side + " Lightning Sparks", new Color(1f, 0.8f, 0.45f, 1f), 0.006f, 0.7f, 70f, 0.005f, 0, false, 1f, 0);
            var sparksMain = h.Sparks.main;
            sparksMain.startLifetime = 0.35f;
            MakeCloud(h, side);
            h.Bolt = MakeLine(side + " Lightning", 0.007f, 0.003f);
            h.Branch = MakeLine(side + " Lightning Fork", 0.004f, 0.001f);
            return h;
        }

        private ParticleSystem MakeParticles(string name, Color colour, float size, float speed, float coneDegrees,
                                             float radius, float rate, bool streak, float gravity, float noise)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.85f, speed * 1.1f);
            main.startSize = new ParticleSystem.MinMaxCurve(size * 0.7f, size * 1.2f);
            main.startColor = colour;
            main.startLifetime = 0.5f;
            main.gravityModifier = gravity;
            main.maxParticles = 600;
            var emission = ps.emission;
            emission.rateOverTime = rate;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = coneDegrees;
            shape.radius = Mathf.Max(0.001f, radius);
            if (noise > 0)
            {
                var n = ps.noise;
                n.enabled = true;
                n.strength = noise;
                n.frequency = 2f;
            }
            var colourOverLife = ps.colorOverLifetime;
            colourOverLife.enabled = true;
            var fade = new Gradient();
            fade.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                         new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(1, 0.75f), new GradientAlphaKey(0, 1) });
            colourOverLife.color = fade;
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = dotMaterial;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            if (streak)
            {
                renderer.renderMode = ParticleSystemRenderMode.Stretch;
                renderer.velocityScale = 0.025f;
                renderer.lengthScale = 1f;
            }
            // Bursts only (sparks): keep it playing so Emit() particles move.
            if (rate <= 0) ps.Play();
            return ps;
        }

        private LineRenderer MakeLine(string name, float startWidth, float endWidth)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var line = go.AddComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.sharedMaterial = lineMaterial;
            line.startWidth = startWidth;
            line.endWidth = endWidth;
            line.startColor = BoltColour;
            line.endColor = BoltColour;
            line.numCapVertices = 2;
            line.textureMode = LineTextureMode.Stretch;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.positionCount = 0;
            line.enabled = false;
            return line;
        }
    }
}
