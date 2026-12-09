//
//  SpadeTool.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using UnityEngine;

namespace ARSandbox
{
    // A pot-plant hand trowel (about 30 cm). Held like a real one (see HeldTool for picking up and letting go):
    // the handle across the palm in your fist, the blade out past your thumb, its hollow facing away from the
    // palm (back of the hand up = hollow up). While held:
    //  - blade on its side or upside down and pushed through the sand: it shoves the sand ahead of it,
    //  - hollow up and pushed into the sand: it scoops sand up; lift it out to carry it, tip it to pour, or swing
    //    it fast to throw.
    public class SpadeTool : HeldTool
    {
        // The blade: a box whose local X runs across the blade, local Y up towards the handle and local Z out of
        // its hollow. Its scale is the blade's size.
        public Transform Blade;

        [Header("In the hand")]
        public bool SnapToHand = true;
        // The middle of the handle, in the trowel's local space (set by VRSetup).
        public Vector3 GripLocalPosition = new Vector3(0f, 0.1f, 0.02f);
        // Untick to have the hollow face the palm side instead.
        public bool TroughFacesAwayFromPalm = true;
        // Extra turn of the held trowel about the handle, to tune how it sits in the hand.
        public Vector3 HeldEulerOffset = Vector3.zero;

        [Header("Digging")]
        // Blade face · up below this: the blade is on its side or upside down and pushes sand. Above: it scoops.
        [Range(0, 1)] public float PushBelowFaceUp = 0.5f;
        public float CapacityLitres = 0.15f;
        public float DigSpeedMetresPerSecond = 1.5f;
        public int SamplesAcross = 6;
        public int SamplesAlong = 6;
        // A loaded blade pours once tipped below this, and empties in this long upside down.
        [Range(-1, 1)] public float PourBelowFaceUp = 0.3f;
        public float PourSeconds = 0.5f;
        public float ThrowSpeed = 2.0f;

        private readonly SandLoad load = new SandLoad();

        // Lachlan: a plain capsule for the sand contacts (steadier than box corners on the blade and handle).
        public bool CapsuleContacts = true;
        protected override Vector3[] BuildContactPoints()
        {
            return CapsuleContacts ? CapsuleContactPoints() : base.BuildContactPoints();
        }

        protected override void OnLetGo()
        {
            // Anything on the blade falls (or flies, mid-swing).
            if (Sand != null && Blade != null) load.ReleaseAll(Sand, Blade.position, load.Velocity);
        }

        // Handle across the palm in the fist, blade out past the thumb.
        protected override void PlaceInHand()
        {
            if (!SnapToHand)
            {
                base.PlaceInHand();
                return;
            }
            if (Hands == null) return;
            Vector3 pinch, fist, palmNormal, thumbSide;
            if (!Hands.TryGetHandFrame(HeldByLeft, out pinch, out fist, out palmNormal, out thumbSide)) return;
            // Local -Y runs from the handle to the blade's tip, local +Z out of the blade's hollow.
            Vector3 up = -thumbSide;
            Vector3 face = Vector3.ProjectOnPlane(TroughFacesAwayFromPalm ? -palmNormal : palmNormal, up);
            if (face.sqrMagnitude < 1e-6f) return;
            Quaternion rotation = Quaternion.LookRotation(face.normalized, up) * Quaternion.Euler(HeldEulerOffset);
            Vector3 grip = fist + palmNormal * FistDepthMetres;
            transform.SetPositionAndRotation(grip - rotation * Vector3.Scale(GripLocalPosition, transform.lossyScale), rotation);
        }

        protected override void ToolUpdate()
        {
            if (Blade == null || Sand == null || !Sand.Ready || !IsHeld)
            {
                load.LoseTracking();
                return;
            }
            load.CapacityUnits = CapacityLitres * Sand.UnitsPerLitre;
            load.Track(Blade.position);

            Vector3 face = Blade.forward;
            float faceUp = Vector3.Dot(face, Sand.Up);
            // Only scoops hollow up; on its side or upside down, it pushes like a blade.
            bool pushing = faceUp < PushBelowFaceUp;
            Vector3 loadUp = face;

            Dig(pushing, face, loadUp);

            Vector3 bladeSize = Blade.lossyScale;
            Vector3 origin = Blade.position + loadUp * (bladeSize.z * 0.5f);
            load.Update(Sand, origin, loadUp, PourBelowFaceUp, PourSeconds, ThrowSpeed, Mathf.Min(bladeSize.x, bladeSize.y));
        }

        private void Dig(bool pushing, Vector3 face, Vector3 loadUp)
        {
            int across = Mathf.Max(2, SamplesAcross), along = Mathf.Max(2, SamplesAlong);
            Vector3 size = Blade.lossyScale;
            float spacing = Mathf.Max(size.x / (across - 1), size.y / (along - 1));
            bool changed = false;
            float radius = Mathf.Max(0.01f, spacing * 0.75f);
            float maxStep = DigSpeedMetresPerSecond * Time.deltaTime;

            Vector3 velocity = Vector3.ProjectOnPlane(load.Velocity, Sand.Up);
            Vector3 pushDir;
            if (pushing)
            {
                // Sand goes off the side of the blade that is moving forward (or wherever it's moving, if edgeways).
                Vector3 faceFlat = Vector3.ProjectOnPlane(face, Sand.Up).normalized;
                float forward = Vector3.Dot(velocity, faceFlat);
                pushDir = Mathf.Abs(forward) > 0.03f ? faceFlat * Mathf.Sign(forward) : (velocity.magnitude > 0.05f ? velocity.normalized : Vector3.zero);
            }
            else
            {
                pushDir = velocity.magnitude > 0.05f ? velocity.normalized : Vector3.zero;
            }

            for (int i = 0; i < across; i++)
            {
                for (int j = 0; j < along; j++)
                {
                    Vector3 local = new Vector3(i / (float)(across - 1) - 0.5f, j / (float)(along - 1) - 0.5f, 0f);
                    Vector3 p = Blade.TransformPoint(local);
                    // Scooping: the ball sits on the loaded face, so the cut stops at the blade.
                    if (!pushing) p += loadUp * (radius * 0.8f);
                    float removed = Sand.CarveAt(p, radius, maxStep, relax: false);
                    if (removed <= 0) continue;
                    changed = true;
                    if (!pushing) removed = load.Add(removed);
                    if (removed > 0)
                    {
                        // Just past the blade, so the next frame's cut pushes it along again.
                        Vector3 at = pushing && pushDir != Vector3.zero ? p + pushDir * (size.z * 0.5f) : p;
                        Sand.PushAside(at, radius, removed, pushDir, relax: false, pushSpeed: velocity.magnitude);
                    }
                }
            }
            // One slide-down pass over the whole blade and the sand pushed off it.
            if (changed) Sand.RelaxAround(Blade.position, Mathf.Max(size.x, size.y) * 0.5f + radius * 4f);
        }
    }
}
