//
//  HeldTool.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using System.Collections.Generic;
using Oculus.Interaction;
using UnityEngine;

namespace ARSandbox
{
    // Something you pick up from beside the tray (the trowel, the bucket). Pick it up by pinching it (Interaction
    // SDK grab, set up by VRSetup) or by closing your hand round its grip. It then stays in that hand until you
    // open your hand flat (so a loosened pinch doesn't drop it), following the hand: either in a fixed pose
    // (PlaceInHand, overridden by the trowel) or as it was when picked up. Until it is first picked up, and
    // whenever it is let go near there, it stands at its resting place beside the tray and moves with it.
    [DefaultExecutionOrder(500)]   // after the grab has moved it, so the hold wins
    public abstract class HeldTool : MonoBehaviour
    {
        public SandPhysics Sand;
        // The tracked hands, to hold the tool.
        public HandSculpt Hands;
        // Colliders of the part you hold.
        public Collider[] GripColliders;

        [Header("Resting place, in the tray's local space")]
        public Vector3 DockPosition = new Vector3(0.62f, 0.17f, -0.3f);
        public Vector3 DockEuler = new Vector3(0f, 90f, 0f);
        // Let go within this distance of the resting place and it goes back there.
        public float RedockDistanceMetres = 0.25f;

        [Header("Holding")]
        // It stays held until the hand opens this wide (mean fingertip-to-palm distance, metres; a fist is
        // ~0.04, a flat hand ~0.09), or the hand is lost for longer than LostHandSeconds.
        public float ReleaseWhenOpenerThan = 0.08f;
        public float LostHandSeconds = 0.5f;
        // Close a hand (fingertips nearer the palm than this) with the grip in it to pick it up.
        public bool FistGrab = true;
        public float FistClosedBelow = 0.06f;
        public float FistGrabDistance = 0.07f;
        // How far a held grip sits off the palm, inside the closed fist.
        public float FistDepthMetres = 0.025f;

        public bool IsHeld { get; private set; }
        // Which hand holds it (valid while IsHeld).
        public bool HeldByLeft { get; private set; }

        protected Transform Tray
        {
            get { return Sand != null && Sand.SandboxVRCamera != null ? Sand.SandboxVRCamera.Placement : null; }
        }

        private readonly List<IInteractableView> views = new List<IInteractableView>();
        private bool docked = true;
        private bool wasHeld;
        private float handLostAt = -1f;
        private float releasedAt = -10f;
        private bool leftWasFist, rightWasFist;
        // The tool's pose in the hand's frame, for tools that keep the pose they were picked up in.
        private Vector3 heldOffset;
        private Quaternion heldRotation = Quaternion.identity;

        protected virtual void Start()
        {
            foreach (MonoBehaviour behaviour in GetComponentsInChildren<MonoBehaviour>(true))
                if (behaviour is IInteractableView view) views.Add(view);
            if (GripColliders == null || GripColliders.Length == 0) GripColliders = GetComponentsInChildren<Collider>(true);
            if (Hands == null) Hands = FindFirstObjectByType<HandSculpt>(FindObjectsInactive.Include);
        }

        public bool IsNearGrip(Vector3 point, float distance)
        {
            return GripDistanceSqr(point) <= distance * distance;
        }

        // Moves the tool with the hand that holds it, docks it when let go, then calls ToolUpdate.
        private void LateUpdate()
        {
            bool justPicked = UpdateHold();
            Transform tray = Tray;
            if (IsHeld)
            {
                docked = false;
                if (justPicked) RememberPoseInHand();
                PlaceInHand();
            }
            if (wasHeld && !IsHeld)
            {
                OnLetGo();
                if (tray != null)
                {
                    float fromHome = Vector3.Distance(transform.position, tray.TransformPoint(DockPosition));
                    if (fromHome < RedockDistanceMetres || fromHome > 4f) docked = true;
                }
            }
            wasHeld = IsHeld;

            if (docked && tray != null)
                transform.SetPositionAndRotation(tray.TransformPoint(DockPosition), tray.rotation * Quaternion.Euler(DockEuler));

            ToolUpdate();
        }

        // The tool's own work, every frame after it has been moved.
        protected abstract void ToolUpdate();
        // Just let go of.
        protected virtual void OnLetGo() { }

        // A hand frame: position at the fist, axes from the hand (forward = towards the fingers, up = back of
        // the hand).
        protected bool TryGetHandPose(bool left, out Vector3 position, out Quaternion rotation)
        {
            position = Vector3.zero;
            rotation = Quaternion.identity;
            Vector3 pinch, fist, palmNormal, thumbSide, fingers;
            if (Hands == null || !Hands.TryGetHandFrame(left, out pinch, out fist, out palmNormal, out thumbSide, out fingers)) return false;
            Vector3 up = Vector3.ProjectOnPlane(-palmNormal, fingers);
            if (up.sqrMagnitude < 1e-6f) return false;
            position = fist;
            rotation = Quaternion.LookRotation(fingers, up.normalized);
            return true;
        }

        private void RememberPoseInHand()
        {
            Vector3 handPos;
            Quaternion handRot;
            if (!TryGetHandPose(HeldByLeft, out handPos, out handRot)) return;
            Quaternion inv = Quaternion.Inverse(handRot);
            heldOffset = inv * (transform.position - handPos);
            heldRotation = inv * transform.rotation;
        }

        // Default: keep the pose it had in the hand when picked up.
        protected virtual void PlaceInHand()
        {
            Vector3 handPos;
            Quaternion handRot;
            if (!TryGetHandPose(HeldByLeft, out handPos, out handRot)) return;
            transform.SetPositionAndRotation(handPos + handRot * heldOffset, handRot * heldRotation);
        }

        // Picked up by a pinch grab or a fist round the grip; held until that hand opens flat or is lost.
        // True on the frame it is picked up.
        private bool UpdateHold()
        {
            bool grabbed = false;
            foreach (IInteractableView view in views)
                if (view.State == InteractableState.Select) { grabbed = true; break; }

            if (Hands == null)
            {
                bool was = IsHeld;
                IsHeld = grabbed;
                if (IsHeld && !was) HeldByLeft = PickHoldingHand();
                return IsHeld && !was;
            }

            bool picked = false;
            bool leftFist = IsFist(true), rightFist = IsFist(false);
            if (!IsHeld)
            {
                if (grabbed)
                {
                    IsHeld = picked = true;
                    HeldByLeft = PickHoldingHand();
                }
                else if (FistGrab && Time.time - releasedAt > 0.4f)
                {
                    // A hand that has just closed with the grip in it.
                    if (leftFist && !leftWasFist && FistAtGrip(true)) { IsHeld = picked = true; HeldByLeft = true; }
                    else if (rightFist && !rightWasFist && FistAtGrip(false)) { IsHeld = picked = true; HeldByLeft = false; }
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
            return picked;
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

        // The hand whose pinch is nearest the grip when it's picked up.
        private bool PickHoldingHand()
        {
            if (Hands == null) return false;
            Vector3 pinch, fist, normal, thumbSide;
            float left = Hands.TryGetHandFrame(true, out pinch, out fist, out normal, out thumbSide) ? GripDistanceSqr(pinch) : float.MaxValue;
            float right = Hands.TryGetHandFrame(false, out pinch, out fist, out normal, out thumbSide) ? GripDistanceSqr(pinch) : float.MaxValue;
            return left < right;
        }

        private float GripDistanceSqr(Vector3 point)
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
    }
}
