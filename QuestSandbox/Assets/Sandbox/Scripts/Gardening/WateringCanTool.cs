//
//  WateringCanTool.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using UnityEngine;

namespace ARSandbox.Gardening
{
    // A watering can that never runs dry. Pick it up by its handle or body (see HeldTool) and tip it forward:
    // once the spout points below level, water sprays from the rose, harder the further it's tipped. Where the
    // spray lands the sand gets wet (GardeningMode.AddWater), and flowers drink from it. The spray is a particle
    // system; where it lands is worked out once a frame by following the stream's arc to the sand.
    public class WateringCanTool : HeldTool
    {
        public GardeningMode Garden;
        public float BodyRadiusMetres = 0.055f;
        public float BodyHeightMetres = 0.12f;
        public float SpoutLengthMetres = 0.17f;
        public Color CanColour = new Color(0.25f, 0.55f, 0.45f);
        public Color WaterColour = new Color(0.65f, 0.82f, 1f, 0.75f);
        // Pours once the spout's direction drops below this (spout·up; it points 45° up when upright).
        [Range(-1, 1)] public float PourBelow = 0.05f;
        public float SprayMetresPerSecond = 0.8f;
        public float ParticlesPerSecond = 220f;
        // How much a second of full pouring wets the middle of the patch (1 = soaked), and the patch's radius.
        public float WetPerSecond = 1.5f;
        public float WetRadiusMetres = 0.045f;

        // 0..1 how hard it is pouring now; how many seconds of full pouring so far (for checks).
        public float Flow { get; private set; }
        public float PouredSeconds { get; private set; }
        public Vector3 LastLanding { get; private set; }

        private Vector3 spoutBaseLocal, spoutDirLocal, roseLocal;
        private ParticleSystem spray;

        public void BuildShape(Material baseMaterial)
        {
            DockPosition = new Vector3(-0.66f, 0f, 0.02f);
            DockEuler = new Vector3(0f, 90f, 0f);
            MassKg = 0.5f;
            Material metal = HeldToolBuilder.Tinted(baseMaterial, CanColour, 0.45f);
            Material dark = HeldToolBuilder.Tinted(baseMaterial, CanColour * 0.6f, 0.3f);
            float r = BodyRadiusMetres, h = BodyHeightMetres;
            var body = HeldToolBuilder.Part(transform, "CanBody", PrimitiveType.Cylinder, new Vector3(0f, h * 0.5f, 0f),
                Quaternion.identity, new Vector3(r * 2f, h * 0.5f, r * 2f), metal, true);
            HeldToolBuilder.Part(transform, "CanTop", PrimitiveType.Cylinder, new Vector3(0f, h, 0f), Quaternion.identity,
                new Vector3(r * 1.5f, 0.004f, r * 1.5f), dark, false);

            spoutDirLocal = new Vector3(0f, 0.7f, 0.714f).normalized;
            spoutBaseLocal = new Vector3(0f, h * 0.25f, r * 0.7f);
            HeldToolBuilder.Rod(transform, "CanSpout", spoutBaseLocal, spoutDirLocal, SpoutLengthMetres, 0.014f, metal, false);
            roseLocal = spoutBaseLocal + spoutDirLocal * SpoutLengthMetres;
            HeldToolBuilder.Rod(transform, "CanRose", roseLocal - spoutDirLocal * 0.006f, spoutDirLocal, 0.014f, 0.032f, dark, false);

            // The handle: up from the back, across the top, down to the front.
            Vector3 a = new Vector3(0f, h * 0.85f, -r * 0.9f), b = new Vector3(0f, h + 0.05f, -r * 0.45f);
            Vector3 c = new Vector3(0f, h + 0.05f, r * 0.35f), d = new Vector3(0f, h * 0.95f, r * 0.75f);
            HeldToolBuilder.Rod(transform, "CanHandleBack", a, b - a, (b - a).magnitude, 0.014f, dark, false);
            var top = HeldToolBuilder.Rod(transform, "CanHandle", b, c - b, (c - b).magnitude, 0.016f, dark, true);
            HeldToolBuilder.Rod(transform, "CanHandleFront", c, d - c, (d - c).magnitude, 0.014f, dark, false);
            GripColliders = new[] { body, top };
        }

        protected override void Start()
        {
            base.Start();
            spray = MakeSpray();
        }

        protected override void ToolUpdate()
        {
            Flow = 0f;
            if (IsHeld && Sand != null && Sand.Ready && Garden != null)
            {
                Vector3 dir = transform.TransformDirection(spoutDirLocal);
                Flow = Mathf.Clamp01(Mathf.InverseLerp(PourBelow, PourBelow - 0.5f, Vector3.Dot(dir, Sand.Up)));
            }
            if (Flow <= 0f)
            {
                SetEmitting(false);
                return;
            }
            Pour(Flow, Time.deltaTime);
        }

        // Pours at `flow` (0..1) for dt seconds from where it is now (also for checks).
        public void Pour(float flow, float dt)
        {
            Vector3 dir = transform.TransformDirection(spoutDirLocal);
            Vector3 rose = transform.TransformPoint(roseLocal);
            Vector3 velocity = dir * SprayMetresPerSecond;
            float flight;
            Vector3 landing;
            bool lands = Trajectory(rose, velocity, out landing, out flight);
            if (spray != null)
            {
                spray.transform.SetPositionAndRotation(rose, Quaternion.LookRotation(dir));
                var main = spray.main;
                main.startLifetime = Mathf.Clamp(flight, 0.05f, 1.5f);
                var emission = spray.emission;
                emission.rateOverTime = ParticlesPerSecond * flow;
                SetEmitting(true);
            }
            PouredSeconds += flow * dt;
            if (!lands) return;
            LastLanding = landing;
            // The rose spreads it: a few splashes round where the middle of the stream lands.
            Vector3 side = Vector3.Cross(Sand.Up, dir).normalized;
            Vector3 ahead = Vector3.Cross(side, Sand.Up);
            for (int k = 0; k < 3; k++)
            {
                Vector2 j = Random.insideUnitCircle * WetRadiusMetres * 0.5f;
                Garden.AddWater(landing + side * j.x + ahead * j.y, WetRadiusMetres, WetPerSecond * flow * dt / 3f);
            }
        }

        // Follows the arc from `from` at `velocity` to the sand. False if it misses the pit (lands nowhere).
        private bool Trajectory(Vector3 from, Vector3 velocity, out Vector3 landing, out float flight)
        {
            const float step = 0.015f;
            Vector3 p = from, v = velocity, g = Physics.gravity;
            landing = from;
            for (flight = 0f; flight < 1.5f; flight += step)
            {
                v += g * step;
                p += v * step;
                Vector2 uv;
                float above, surface;
                if (Sand.Probe(p, out uv, out above, out surface, 0.05f) && above <= surface)
                {
                    landing = p + Sand.Up * (surface - above);
                    return true;
                }
                if (Vector3.Dot(p - from, Sand.Up) < -1f) break;
            }
            return false;
        }

        private void SetEmitting(bool on)
        {
            if (spray == null) return;
            if (on && !spray.isEmitting) spray.Play();
            else if (!on && spray.isEmitting) spray.Stop(false, ParticleSystemStopBehavior.StopEmitting);
        }

        protected override void OnDisable()
        {
            base.OnDisable();
            Flow = 0;
            if (spray != null) spray.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }

        private ParticleSystem MakeSpray()
        {
            var go = new GameObject("Watering Can Spray");
            go.transform.SetParent(Garden != null ? Garden.transform : transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startSpeed = new ParticleSystem.MinMaxCurve(SprayMetresPerSecond * 0.9f, SprayMetresPerSecond * 1.1f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.004f, 0.007f);
            main.startColor = WaterColour;
            main.startLifetime = 0.5f;
            main.gravityModifier = 1f;
            main.maxParticles = 500;
            var emission = ps.emission;
            emission.rateOverTime = 0f;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 9f;
            shape.radius = 0.01f;
            var fade = new Gradient();
            fade.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                         new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(1, 0.8f), new GradientAlphaKey(0, 1) });
            var colourOverLife = ps.colorOverLifetime;
            colourOverLife.enabled = true;
            colourOverLife.color = fade;
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = Garden != null ? Garden.GlowMaterial : null;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.renderMode = ParticleSystemRenderMode.Stretch;
            renderer.velocityScale = 0.025f;
            renderer.lengthScale = 1f;
            return ps;
        }
    }
}
