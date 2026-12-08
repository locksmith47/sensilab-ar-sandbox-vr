//
//  SpadeTool.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using System.Collections.Generic;
using Oculus.Interaction;
using UnityEngine;

namespace ARSandbox
{
    // A small garden shovel. Pick it up by pinching it (Interaction SDK grab, set up by VRSetup) or by closing
    // your hand round the D-grip. It snaps into the hand as if held by the D-grip: the crossbar across the palm,
    // the shaft running on past your knuckles, the blade's hollow facing away from the palm (back of the hand
    // up = hollow up). It stays in your hand until you open your hand flat, so a loosened pinch doesn't drop it.
    // While held:
    //  - blade on its side or upside down and pushed through the sand: it shoves the sand ahead of it, like a
    //    bulldozer blade, so you can move large areas,
    //  - hollow up and pushed into the sand: it scoops sand up; lift it out to carry it, tip it to pour, or swing
    //    it fast to throw.
    // Until it is first picked up, and whenever it is let go near there, it stands beside the tray and moves
    // with it.
    [DefaultExecutionOrder(500)]   // after the grab has moved it, so the snap wins
    public class SpadeTool : MonoBehaviour
    {
        public SandPhysics Sand;
        // For the tracked hands, to snap the spade into the hand holding it.
        public HandSculpt Hands;
        // The blade: a box whose local X runs across the blade, local Y up towards the handle and local Z out of
        // its face. Its scale is the blade's size.
        public Transform Blade;
        // Colliders of the handle and shaft (where you grab it).
        public Collider[] GripColliders;

        [Header("Resting place, in the tray's local space")]
        public Vector3 DockPosition = new Vector3(0.62f, 0.38f, -0.3f);
        public Vector3 DockEuler = new Vector3(0f, 90f, 0f);
        // Let go within this distance of the resting place and it goes back there.
        public float RedockDistanceMetres = 0.25f;

        [Header("Held in the hand")]
        public bool SnapToHand = true;
        // The middle of the grip, in the spade's local space (set by VRSetup).
        public Vector3 GripLocalPosition = new Vector3(0f, 0.35f, 0f);
        // How far the grip sits off the palm, inside the closed fist.
        public float FistDepthMetres = 0.025f;
        // Untick to have the hollow face the palm side instead.
        public bool TroughFacesAwayFromPalm = true;
        // Extra turn of the held spade about the grip, to tune how it sits in the hand.
        public Vector3 HeldEulerOffset = Vector3.zero;
        // It stays held until the hand opens this wide (mean fingertip-to-palm distance, metres; a fist is
        // ~0.04, a flat hand ~0.09), or the hand is lost for longer than LostHandSeconds.
        public float ReleaseWhenOpenerThan = 0.08f;
        public float LostHandSeconds = 0.5f;
        // Close a hand (fingertips nearer the palm than this) with the grip in it to pick the spade up.
        public bool FistGrab = true;
        public float FistClosedBelow = 0.06f;
        public float FistGrabDistance = 0.07f;

        [Header("Digging")]
        // |blade face · up| below this: the blade is upright and pushes sand. Above: it scoops.
        [Range(0, 1)] public float PushBelowFaceUp = 0.5f;
        public float CapacityLitres = 0.6f;
        public float DigSpeedMetresPerSecond = 1.5f;
        public int SamplesAcross = 7;
        public int SamplesAlong = 6;
        // A loaded blade pours once tipped below this, and empties in this long upside down.
        [Range(-1, 1)] public float PourBelowFaceUp = 0.3f;
        public float PourSeconds = 0.6f;
        // Untick for a flat blade that carries sand on either face.
        public bool Trough = true;
        public float ThrowSpeed = 2.0f;

        public bool IsHeld { get; private set; }
        // Which hand holds it (valid while IsHeld).
        public bool HeldByLeft { get; private set; }

        private readonly List<IInteractableView> views = new List<IInteractableView>();
        private readonly SandLoad load = new SandLoad();
        private bool docked = true;
        private bool wasHeld;
        private float handLostAt = -1f;
        private float releasedAt = -10f;
        private bool leftWasFist, rightWasFist;
        private float loadSide = 1f;   // which face of the blade the load sits on

        private void Start()
        {
            foreach (MonoBehaviour behaviour in GetComponentsInChildren<MonoBehaviour>(true))
                if (behaviour is IInteractableView view) views.Add(view);
            if (GripColliders == null || GripColliders.Length == 0) GripColliders = GetComponentsInChildren<Collider>(true);
            if (Hands == null) Hands = FindFirstObjectByType<HandSculpt>(FindObjectsInactive.Include);
        }

        public bool IsNearGrip(Vector3 point, float distance)
        {
            if (GripColliders == null) return false;
            float d2 = distance * distance;
            foreach (Collider c in GripColliders)
            {
                if (c == null || !c.enabled) continue;
                if ((c.ClosestPoint(point) - point).sqrMagnitude <= d2) return true;
            }
            return false;
        }

        private void LateUpdate()
        {
            UpdateHold();

            Transform tray = Sand != null && Sand.SandboxVRCamera != null ? Sand.SandboxVRCamera.Placement : null;
            if (IsHeld) docked = false;
            if (IsHeld && SnapToHand) SnapIntoHand();
            if (wasHeld && !IsHeld)
            {
                // Let go: anything on the blade falls (or flies, mid-swing), and it goes home if it was let go
                // near home or somewhere silly.
                if (Sand != null && Blade != null) load.ReleaseAll(Sand, Blade.position, load.Velocity);
                if (tray != null)
                {
                    Vector3 home = tray.TransformPoint(DockPosition);
                    float fromHome = Vector3.Distance(transform.position, home);
                    if (fromHome < RedockDistanceMetres || fromHome > 4f) docked = true;
                }
            }
            wasHeld = IsHeld;

            if (docked && tray != null)
            {
                transform.SetPositionAndRotation(tray.TransformPoint(DockPosition), tray.rotation * Quaternion.Euler(DockEuler));
            }
            if (Blade == null || Sand == null || !Sand.Ready)
            {
                load.LoseTracking();
                return;
            }

            if (!IsHeld)
            {
                load.LoseTracking();
                return;
            }
            load.CapacityUnits = CapacityLitres * Sand.UnitsPerLitre;
            load.Track(Blade.position);

            Vector3 up = Sand.Up;
            Vector3 face = Blade.forward;
            float faceUp = Vector3.Dot(face, up);
            // A trough only scoops with its open side up; upside down, its back pushes like a blade.
            bool pushing = Trough ? faceUp < PushBelowFaceUp : Mathf.Abs(faceUp) < PushBelowFaceUp;
            if (Trough) loadSide = 1f;
            else if (load.Units <= 0 && !pushing) loadSide = faceUp >= 0 ? 1f : -1f;
            Vector3 loadUp = face * loadSide;

            Dig(pushing, face, loadUp);

            Vector3 bladeSize = Blade.lossyScale;
            Vector3 origin = Blade.position + loadUp * (bladeSize.z * 0.5f);
            load.Update(Sand, origin, loadUp, PourBelowFaceUp, PourSeconds, ThrowSpeed, Mathf.Min(bladeSize.x, bladeSize.y));
        }

        // Picked up by a pinch grab or a fist round the grip; held until that hand opens flat or is lost.
        private void UpdateHold()
        {
            bool grabbed = false;
            foreach (IInteractableView view in views)
                if (view.State == InteractableState.Select) { grabbed = true; break; }

            if (Hands == null)
            {
                IsHeld = grabbed;
                if (IsHeld && !wasHeld) HeldByLeft = PickHoldingHand();
                return;
            }

            bool leftFist = IsFist(true), rightFist = IsFist(false);
            if (!IsHeld)
            {
                if (grabbed)
                {
                    IsHeld = true;
                    HeldByLeft = PickHoldingHand();
                }
                else if (FistGrab && Time.time - releasedAt > 0.4f)
                {
                    // A hand that has just closed with the grip in it.
                    if (leftFist && !leftWasFist && FistAtGrip(true)) { IsHeld = true; HeldByLeft = true; }
                    else if (rightFist && !rightWasFist && FistAtGrip(false)) { IsHeld = true; HeldByLeft = false; }
                }
                handLostAt = -1f;
            }
            else
            {
                float openness;
                bool pinching;
                if (Hands.TryGetGripState(HeldByLeft, out openness, out pinching))
                {
                    handLostAt = -1f;
                    if (!grabbed && !pinching && openness > ReleaseWhenOpenerThan) Release();
                }
                else
                {
                    if (handLostAt < 0) handLostAt = Time.time;
                    else if (Time.time - handLostAt > LostHandSeconds) Release();
                }
            }
            leftWasFist = leftFist;
            rightWasFist = rightFist;
        }

        private void Release()
        {
            IsHeld = false;
            releasedAt = Time.time;
            handLostAt = -1f;
        }

        private bool IsFist(bool left)
        {
            float openness;
            bool pinching;
            return Hands.TryGetGripState(left, out openness, out pinching) && openness < FistClosedBelow;
        }

        private bool FistAtGrip(bool left)
        {
            Vector3 pinch, fist, palmNormal, thumbSide;
            if (!Hands.TryGetHandFrame(left, out pinch, out fist, out palmNormal, out thumbSide)) return false;
            return IsNearGrip(fist + palmNormal * FistDepthMetres, FistGrabDistance);
        }

        // The hand whose pinch is nearest the handle when it's picked up.
        private bool PickHoldingHand()
        {
            if (Hands == null) return false;
            Vector3 pinch, fist, normal, thumbSide;
            float left = Hands.TryGetHandFrame(true, out pinch, out fist, out normal, out thumbSide) ? GripDistance(pinch) : float.MaxValue;
            float right = Hands.TryGetHandFrame(false, out pinch, out fist, out normal, out thumbSide) ? GripDistance(pinch) : float.MaxValue;
            return left < right;
        }

        private float GripDistance(Vector3 point)
        {
            float best = float.MaxValue;
            if (GripColliders == null) return best;
            foreach (Collider c in GripColliders)
            {
                if (c == null || !c.enabled) continue;
                best = Mathf.Min(best, (c.ClosestPoint(point) - point).sqrMagnitude);
            }
            return best;
        }

        // Puts the D-grip in the holding hand's fist: crossbar across the palm, shaft on past the knuckles.
        private void SnapIntoHand()
        {
            if (Hands == null) return;
            Vector3 pinch, fist, palmNormal, thumbSide, fingers;
            if (!Hands.TryGetHandFrame(HeldByLeft, out pinch, out fist, out palmNormal, out thumbSide, out fingers)) return;
            // Local -Y runs from the grip to the blade's tip, local +Z out of the blade's hollow.
            Vector3 up = -fingers;
            Vector3 face = Vector3.ProjectOnPlane(TroughFacesAwayFromPalm ? -palmNormal : palmNormal, up);
            if (face.sqrMagnitude < 1e-6f) return;
            Quaternion rotation = Quaternion.LookRotation(face.normalized, up) * Quaternion.Euler(HeldEulerOffset);
            Vector3 grip = fist + palmNormal * FistDepthMetres;
            transform.SetPositionAndRotation(grip - rotation * Vector3.Scale(GripLocalPosition, transform.lossyScale), rotation);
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
                        Sand.PushAside(at, radius, removed, pushDir, relax: false);
                    }
                }
            }
            // One slide-down pass over the whole blade and the sand pushed off it.
            if (changed) Sand.RelaxAround(Blade.position, Mathf.Max(size.x, size.y) * 0.5f + radius * 4f);
        }
    }
}
