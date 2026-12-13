//
//  AntCutawayTool.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using UnityEngine;

namespace ARSandbox.AntColony
{
    // The nest cutaway frame (ant colony mode only): an open metal frame with a handle on top. Pick it up from the
    // tool shelf (pinch, fist or ray, like the other tools) and push it into the sand: the sand on your side of it
    // While you hold it, it's a portal: look through the window and you see down into the ground, the tunnels,
    // chambers (colour-coded), ants and stores glowing through dark soil (AntNestCutaway). Let go of it in the air
    // and it stays there, as it was held, still a portal (like the garden's sun), so you can walk round and look
    // through it. Let go with its bottom pushed into the sand and it stands there upright, on the bed, facing the
    // way you held it, and cuts the sand away on your side to show a cross-section. Let go by the shelf (or start a
    // New Colony) and it goes back on the shelf.
    public class AntCutawayTool : HeldTool
    {
        public AntNestCutaway Cutaway;
        public float WidthMetres = 0.22f;
        public float HeightMetres = 0.17f;
        public float RodMetres = 0.006f;
        public Color FrameColour = new Color(0.55f, 0.58f, 0.62f);
        // Let go this close to its place on the shelf, it goes back there.
        public float ShelfSnapMetres = 0.15f;
        public Color HandleColour = new Color(0.85f, 0.45f, 0.15f);

        // Standing in the sand where it was let go (rather than on the shelf).
        public bool Placed { get; private set; }
        // Left in the air where it was let go, as a portal.
        public bool Floating { get; private set; }

        private Vector3 home, homeEuler;
        private bool homeKnown;

        // The middle of the frame's bottom edge (world).
        public Vector3 FootWorld { get { return transform.TransformPoint(new Vector3(0f, -HeightMetres * 0.5f, 0f)); } }

        public void BuildShape(Material toolMaterial)
        {
            PhysicsWhenFree = false;
            PinchGrab = true;
            PinchGrabDistance = 0.05f;
            FistGrabDistance = 0.08f;
            DockEuler = Vector3.zero;

            Material frame = Gardening.HeldToolBuilder.Tinted(toolMaterial, FrameColour, 0.5f);
            Material handle = Gardening.HeldToolBuilder.Tinted(toolMaterial, HandleColour, 0.2f);
            float w = WidthMetres * 0.5f, h = HeightMetres * 0.5f, t = RodMetres;
            // The frame: two uprights and a top bar, and a thin edge along the bottom.
            Gardening.HeldToolBuilder.Part(transform, "CutawayLeft", PrimitiveType.Cube, new Vector3(-w, 0f, 0f), Quaternion.identity,
                                           new Vector3(t, HeightMetres, t), frame, false);
            Gardening.HeldToolBuilder.Part(transform, "CutawayRight", PrimitiveType.Cube, new Vector3(w, 0f, 0f), Quaternion.identity,
                                           new Vector3(t, HeightMetres, t), frame, false);
            Gardening.HeldToolBuilder.Part(transform, "CutawayTop", PrimitiveType.Cube, new Vector3(0f, h, 0f), Quaternion.identity,
                                           new Vector3(WidthMetres + t, t, t), frame, false);
            Gardening.HeldToolBuilder.Part(transform, "CutawayBottom", PrimitiveType.Cube, new Vector3(0f, -h, 0f), Quaternion.identity,
                                           new Vector3(WidthMetres + t, t * 0.5f, t * 0.6f), frame, false);
            // The handle: a bar on two posts above the top.
            Gardening.HeldToolBuilder.Part(transform, "CutawayPostL", PrimitiveType.Cube, new Vector3(-0.04f, h + 0.02f, 0f), Quaternion.identity,
                                           new Vector3(t, 0.04f, t), frame, false);
            Gardening.HeldToolBuilder.Part(transform, "CutawayPostR", PrimitiveType.Cube, new Vector3(0.04f, h + 0.02f, 0f), Quaternion.identity,
                                           new Vector3(t, 0.04f, t), frame, false);
            Collider grip = Gardening.HeldToolBuilder.Rod(transform, "CutawayHandle", new Vector3(-0.055f, h + 0.04f, 0f), Vector3.right, 0.11f, 0.02f, handle, true);
            GripColliders = new[] { grip };
        }

        protected override void Start()
        {
            base.Start();
            if (!homeKnown) { home = DockPosition; homeEuler = DockEuler; homeKnown = true; }
        }

        // Pushed into the sand, it stands there upright on the bed (a cut); anywhere else it stays where it was let go.
        protected override bool DockOnRelease(Transform tray, Vector3 velocity)
        {
            if (!homeKnown) { home = DockPosition; homeEuler = DockEuler; homeKnown = true; }
            Vector3 local = tray.InverseTransformPoint(transform.position);
            Vector3 foot = tray.InverseTransformPoint(FootWorld);
            Vector2 half = Sand != null && Sand.SandboxVRCamera != null ? Sand.SandboxVRCamera.SandpitSizeMetres() * 0.5f : new Vector2(0.5f, 0.4f);
            bool overPit = Mathf.Abs(local.x) < half.x && Mathf.Abs(local.z) < half.y;
            bool inSand = overPit && Cutaway != null && foot.y < Cutaway.SandHeightAtLocal(foot) + 0.004f;
            // Let go by its place on the shelf: back there.
            if (!inSand && (local - home).magnitude < ShelfSnapMetres) { ResetPlace(); return true; }
            if (!inSand)
            {
                DockPosition = local;
                DockEuler = (Quaternion.Inverse(tray.rotation) * transform.rotation).eulerAngles;
                Placed = false;
                Floating = true;
                return true;
            }
            {
                Vector3 right = tray.InverseTransformDirection(transform.right);
                right.y = 0;
                float yaw = right.sqrMagnitude > 1e-4f ? -Mathf.Atan2(right.z, right.x) * Mathf.Rad2Deg : 0f;
                PlaceAt(new Vector3(local.x, local.z, yaw));
            }
            return true;
        }

        // Stands it in the sand at tray-local (x, z) turned `yaw` degrees (for checks too): xzYaw = (x, z, yaw).
        public void PlaceAt(Vector3 xzYaw)
        {
            if (!homeKnown) { home = DockPosition; homeEuler = DockEuler; homeKnown = true; }
            DockPosition = new Vector3(xzYaw.x, HeightMetres * 0.5f, xzYaw.y);
            DockEuler = new Vector3(0f, xzYaw.z, 0f);
            Placed = true;
            Floating = false;
        }

        // Back on the shelf.
        public void ResetPlace()
        {
            if (homeKnown) { DockPosition = home; DockEuler = homeEuler; }
            Placed = false;
            Floating = false;
            Respawn();
        }

        protected override void OnOutOfReach() { ResetPlace(); }

        protected override void ToolUpdate()
        {
            if (Cutaway != null) Cutaway.UpdateCut();
        }
    }
}
