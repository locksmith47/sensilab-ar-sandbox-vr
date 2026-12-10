//
//  HandSimTrigger.cs
//
//  Hold an open hand, palm down, over the sand to start the running simulation under it, as well as by touching
//  the panel's sandbox view:
//    Water: rain falls from the hand and adds water where it lands (either water simulation).
//    Fire:  lightning strikes from the hand and starts fires where it hits.
//    Wind:  orange dust streams down from the hand and is picked up by the wind.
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
        public float CloudBelowPalmMetres = 0.035f;
        public float CloudRadiusMetres = 0.05f;
        public Color RainCloudColour = new Color(0.86f, 0.89f, 0.93f, 0.55f);
        public Color StormCloudColour = new Color(0.32f, 0.33f, 0.38f, 0.7f);
        public Color DustCloudColour = new Color(0.85f, 0.6f, 0.3f, 0.45f);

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

        public enum Mode { None, Water, Fire, Wind, Garden, SphWater }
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
            public ParticleSystem Cloud;
            public float NextStrike, StrikeEnd, NextBoltShape;
            public Vector3 StrikePoint;
            public ParticleSystem Rain, Dust, Sparks;
            public LineRenderer Bolt, Branch;
        }

        private HandState left, right;
        private Material dotMaterial, lineMaterial, cloudMaterial;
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
            cloudMaterial = new Material(shader) { name = "Hand Effect Cloud" };
            cloudMaterial.SetFloat("_Shape", 0);
            cloudMaterial.SetFloat("_Core", 0.6f);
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
            SetEmitting(h.Rain, mode == Mode.Water || mode == Mode.Garden || mode == Mode.SphWater);
            SetEmitting(h.Dust, mode == Mode.Wind);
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
                    Aim(h.Rain, h.Palm, down, height, RainSpeed);
                    Touch(h, Jitter(h.Surface, RainRadiusMetres));
                    break;
                case Mode.Garden:
                    // Rain on the garden: wets the sand under the hand (no simulation to touch).
                    Aim(h.Rain, h.Palm, down, height, RainSpeed);
                    Gardening.GardeningMode.Instance.AddWater(Jitter(h.Surface, RainRadiusMetres), RainRadiusMetres * 1.5f, 2.5f * Time.deltaTime);
                    break;
                case Mode.SphWater:
                    // Rain into the SPH water: particles start just above the sand under the hand.
                    Aim(h.Rain, h.Palm, down, height, RainSpeed);
                    SphWater.SphWaterMode.Instance.AddRainWorld(h.Palm, h.Surface, RainRadiusMetres, Time.deltaTime, h.Left ? 0 : 1);
                    TouchFrames++;
                    break;
                case Mode.Wind:
                    Aim(h.Dust, h.Palm, down, height, DustSpeed);
                    Touch(h, Jitter(h.Surface, DustRadiusMetres));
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
        // Puffs under the palm, more and denser as the hold builds up, steady while it runs.
        private void UpdateCloud(HandState h, bool hovering)
        {
            if (h.Cloud == null) return;
            float charge = h.Active ? 1f : Mathf.Clamp01(h.HoverTime / HoldSeconds);
            bool show = hovering && charge > 0.02f && ActiveMode != Mode.None;
            var emission = h.Cloud.emission;
            emission.enabled = false;
            if (!show) return;
            Color colour = ActiveMode == Mode.Fire ? StormCloudColour : ActiveMode == Mode.Wind ? DustCloudColour : RainCloudColour;
            Vector3 up = Sand != null ? Sand.Up : Vector3.up;
            Vector3 centre = h.Palm - up * CloudBelowPalmMetres;
            Transform placement = Sand != null && Sand.SandboxVRCamera != null ? Sand.SandboxVRCamera.Placement : null;
            Vector3 right = placement != null ? placement.right : Vector3.right;
            Vector3 fwd = placement != null ? placement.forward : Vector3.forward;
            int puffs = Mathf.FloorToInt((12f + 30f * charge) * Time.deltaTime + Random.value);
            for (int i = 0; i < puffs; i++)
            {
                Vector2 r = Random.insideUnitCircle * CloudRadiusMetres * (0.5f + 0.5f * charge);
                var p = new ParticleSystem.EmitParams();
                p.position = centre + right * r.x + fwd * r.y + up * Random.Range(-0.008f, 0.008f);
                p.velocity = (Vector3)(Random.insideUnitSphere * 0.01f);
                p.startSize = Random.Range(0.03f, 0.05f) * (0.6f + 0.4f * charge);
                p.startLifetime = Random.Range(0.8f, 1.3f);
                Color c = colour;
                c.a *= Mathf.Lerp(0.55f, 1f, charge);
                p.startColor = c;
                h.Cloud.Emit(p, 1);
            }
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
            h.Cloud = MakeParticles(side + " Cloud", Color.white, 0.04f, 0f, 0f, 0.001f, 0, false, 0, 0.02f);
            var cloudMain = h.Cloud.main;
            cloudMain.maxParticles = 120;
            var cloudFade = h.Cloud.colorOverLifetime;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                      new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(1, 0.25f), new GradientAlphaKey(1, 0.6f), new GradientAlphaKey(0, 1) });
            cloudFade.color = g;
            var cloudRenderer = h.Cloud.GetComponent<ParticleSystemRenderer>();
            if (cloudRenderer != null && cloudMaterial != null) cloudRenderer.sharedMaterial = cloudMaterial;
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
