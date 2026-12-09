//
//  SunTool.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using UnityEngine;

namespace ARSandbox.Gardening
{
    // The garden's sun: a glowing ball you pick up (pinch it or close a hand round it) and leave hanging wherever
    // you let go of it; it moves with the tray. Flowers near it and under it get the most sun (see
    // GardeningMode.SunExposure), lean towards it, and the sand and flowers are lit from it. Reset Tools on the
    // panel puts it back on the shelf.
    public class SunTool : HeldTool
    {
        public GardeningMode Garden;
        public float RadiusMetres = 0.045f;
        public Color SunColour = new Color(1f, 0.82f, 0.32f);
        public Color GlowColour = new Color(1f, 0.75f, 0.3f, 0.55f);
        public float GlowMetres = 0.26f;

        private Vector3 home;
        private bool homeKnown;
        private Transform glow;

        public void BuildShape()
        {
            DockPosition = new Vector3(0.1f, 0.45f, 0.3f);
            DockEuler = Vector3.zero;
            PhysicsWhenFree = false;
            PinchGrab = true;
            PinchGrabDistance = 0.04f;
            FistGrabDistance = 0.08f;

            var ball = new GameObject("SunBall");
            ball.transform.SetParent(transform, false);
            var mesh = new Mesh { name = "Sun" };
            GardenPlantMesh.BuildBall(mesh, RadiusMetres, Color.white);
            ball.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = ball.AddComponent<MeshRenderer>();
            var m = new Material(Garden.PlantMaterial) { name = "Sun" };
            m.SetFloat("_Unlit", 1f);
            m.SetColor("_Color", SunColour);
            r.sharedMaterial = m;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var collider = ball.AddComponent<SphereCollider>();
            collider.radius = RadiusMetres * 1.2f;
            GripColliders = new Collider[] { collider };

            if (Garden.GlowMaterial != null)
            {
                var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
                quad.name = "SunGlow";
                DestroyImmediate(quad.GetComponent<Collider>());
                quad.transform.SetParent(transform, false);
                quad.transform.localScale = Vector3.one * GlowMetres;
                var gm = new Material(Garden.GlowMaterial) { name = "Sun Glow" };
                gm.SetColor("_Color", GlowColour);
                var qr = quad.GetComponent<MeshRenderer>();
                qr.sharedMaterial = gm;
                qr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                qr.enabled = false;   // not part of its shape (the shelf measures renderers); shown in Start
                glow = quad.transform;
            }
        }

        protected override void Start()
        {
            base.Start();
            if (glow != null) glow.GetComponent<MeshRenderer>().enabled = true;
        }

        // Stays where it's let go (moving with the tray).
        protected override bool DockOnRelease(Transform tray, Vector3 velocity)
        {
            if (!homeKnown) { home = DockPosition; homeKnown = true; }
            DockPosition = tray.InverseTransformPoint(transform.position);
            return true;
        }

        public void ResetPlace()
        {
            if (homeKnown) DockPosition = home;
            Respawn();
        }

        // Moves it (tray-local metres), as if carried there and let go (for checks).
        public void PlaceAt(Vector3 trayLocal)
        {
            if (!homeKnown) { home = DockPosition; homeKnown = true; }
            DockPosition = trayLocal;
        }

        protected override void ToolUpdate()
        {
            if (glow == null) return;
            Camera cam = Camera.main;
            if (cam != null) glow.rotation = Quaternion.LookRotation(glow.position - cam.transform.position);
        }
    }
}
