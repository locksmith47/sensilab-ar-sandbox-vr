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
    // whenever it is let go gently near there, it stands at its resting place beside the tray and moves with it.
    // Let go anywhere else (or thrown), it is a physics object: it flies with the hand's speed and spin, lands and
    // tumbles on the sand and the tray's rim, and goes back to its resting place if it falls off the tray.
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
        // Also pick it up by starting a pinch with the pinch point this close to the grip. With hand tracking every
        // tool takes pinches this way (ToolGrabber picks the one nearest each hand); PinchGrab only matters without it.
        public bool PinchGrab = false;
        public float PinchGrabDistance = 0.04f;
        // Point at it from a distance and pinch to pull it into the hand (ToolGrabber).
        public bool RayGrab = true;
        // How long a tool pulled in by a ray takes to fly to the hand.
        public float RayFlySeconds = 0.25f;

        [Header("Physics when let go")]
        public bool PhysicsWhenFree = true;
        public float MassKg = 0.4f;
        // Multiplies the hand's speed when thrown.
        public float ThrowScale = 1f;
        // Let go slower than this near the resting place and it goes back there instead of falling.
        public float RedockBelowSpeed = 0.6f;
        // Back to the resting place once it falls this far below the tray's bottom, or gets this far from the tray.
        public float RespawnBelowMetres = 0.4f;
        public float RespawnBeyondMetres = 3f;
        [Range(0, 1)] public float Bounce = 0.15f;
        [Range(0, 2)] public float Friction = 0.7f;
        // Penetration allowed before it is pushed back out.
        public float ContactSlopMetres = 0.002f;
        // Sinking deeper than the slop is undone by a push-out speed (this share of the depth per step, at most
        // MaxPushOutSpeed), not by moving it: moving the body each step broke its interpolation and it jittered.
        [Range(0, 1)] public float PushOutRate = 0.2f;
        public float MaxPushOutSpeed = 0.4f;
        // On the sand (two or more points touching): extra spin and slide damping (per second), and it stops
        // dead once slower than these for 0.4 s.
        public float RestingSpinDamping = 6f;
        public float RestingSlideDamping = 2f;
        public float RestBelowSpeed = 0.25f;
        public float RestBelowSpin = 6f;

        public bool IsHeld { get; private set; }
        // Flying or lying where it landed (not held, not at its resting place).
        public bool IsFree { get; private set; }
        public int Respawns { get; private set; }
        // Which hand holds it (valid while IsHeld).
        public bool HeldByLeft { get; private set; }
        // At its resting place (or, for a flower, planted).
        public bool IsDocked { get { return docked; } }

        // The tools in the scene that are active, for HandSculpt (a pinch at one is a grab, not a brush). Kept here
        // because flowers come and go at runtime.
        public static readonly List<HeldTool> Active = new List<HeldTool>();
        protected virtual void OnEnable() { if (!Active.Contains(this)) Active.Add(this); }
        protected virtual void OnDisable() { Active.Remove(this); }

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
        private bool leftWasPinching, rightWasPinching;
        // The tool's pose in the hand's frame, for tools that keep the pose they were picked up in.
        private Vector3 heldOffset;
        private Quaternion heldRotation = Quaternion.identity;

        private Rigidbody body;
        private Vector3[] contactPoints;   // local space, round the tool's shape
        private RoundedTrayMesh trayShell;
        // Recent held poses, for the throw.
        private const int PoseHistory = 8;
        private readonly Vector3[] pastPositions = new Vector3[PoseHistory];
        private readonly Quaternion[] pastRotations = new Quaternion[PoseHistory];
        private readonly float[] pastTimes = new float[PoseHistory];
        private int poseCount, poseNext;

        protected virtual void Start()
        {
            foreach (MonoBehaviour behaviour in GetComponentsInChildren<MonoBehaviour>(true))
                if (behaviour is IInteractableView view) views.Add(view);
            if (GripColliders == null || GripColliders.Length == 0) GripColliders = GetComponentsInChildren<Collider>(true);
            if (Hands == null) Hands = FindFirstObjectByType<HandSculpt>(FindObjectsInactive.Include);
            body = GetComponent<Rigidbody>();
            if (body == null) body = gameObject.AddComponent<Rigidbody>();
            body.mass = MassKg;
            body.linearDamping = 0.05f;
            body.angularDamping = 0.4f;
            body.collisionDetectionMode = CollisionDetectionMode.Discrete;
            // Contacts with the sand and the tray are worked out here (the sand isn't a collider in the room),
            // so it ignores other colliders (the tray's grab boxes, the panel, hands).
            body.detectCollisions = false;
            SetKinematic(true);
            contactPoints = BuildContactPoints();
            trayShell = FindFirstObjectByType<RoundedTrayMesh>(FindObjectsInactive.Include);
            if (Hands != null && ToolGrabber.Ensure(Hands) != null)
            {
                // ToolGrabber decides every hand grab, one tool per hand. The Interaction SDK's own pinch grab (on
                // the tools copied from the bucket) picked tools on its own as well, so one pinch could take two.
                foreach (IInteractableView view in views)
                    if (view is MonoBehaviour behaviour) behaviour.enabled = false;
                views.Clear();
            }
        }

        public bool IsNearGrip(Vector3 point, float distance)
        {
            return GripDistanceSqr(point) <= distance * distance;
        }

        // How far `point` is from the grip (metres).
        public float GripDistance(Vector3 point)
        {
            float d = GripDistanceSqr(point);
            return d == float.MaxValue ? float.MaxValue : Mathf.Sqrt(d);
        }

        // The point on the grip nearest `point`.
        public Vector3 ClosestGripPoint(Vector3 point)
        {
            float best = float.MaxValue;
            Vector3 closest = transform.position;
            if (GripColliders == null) return closest;
            foreach (Collider c in GripColliders)
            {
                if (c == null || !c.enabled) continue;
                Vector3 p = c.ClosestPoint(point);
                float d = (p - point).sqrMagnitude;
                if (d < best) { best = d; closest = p; }
            }
            return closest;
        }

        // Free to be picked up now: not held, shown, and not just let go of.
        public bool CanBeGrabbed
        {
            get { return !IsHeld && !debugHeld && isActiveAndEnabled && Time.time - releasedAt > 0.4f; }
        }

        // Picked up by ToolGrabber this frame. `rayGrip`: for a grab from a distance, the point on the grip that
        // goes to the pinch (the tool then flies to the hand).
        private bool grabPending, grabByRay;
        private Vector3 rayGripLocal;
        public void GrabBy(bool left, bool byRay, Vector3 rayGrip)
        {
            if (!CanBeGrabbed) return;
            IsHeld = true;
            HeldByLeft = left;
            grabPending = true;
            grabByRay = byRay;
            // Held by its main grip (the first grip collider, such as the rake's handle end), wherever it was pointed at.
            Collider main = GripColliders != null && GripColliders.Length > 0 ? GripColliders[0] : null;
            if (byRay && main != null && main.enabled) rayGrip = main.ClosestPoint(rayGrip);
            rayGripLocal = transform.InverseTransformPoint(rayGrip);
            handLostAt = -1f;
        }

        // Flying in from a ray grab.
        private float flyStart = -1f;
        private Vector3 flyFromPosition;
        private Quaternion flyFromRotation;

        // Moves the tool with the hand that holds it, docks it when let go, then calls ToolUpdate.
        private void LateUpdate()
        {
            bool justPicked = debugHeld ? false : UpdateHold();
            Transform tray = Tray;
            if (IsHeld)
            {
                docked = false;
                IsFree = false;
                IsResting = false;
                SetKinematic(true);
                if (justPicked)
                {
                    if (grabByRay)
                    {
                        RememberRayPoseInHand();
                        flyStart = Time.time;
                        flyFromPosition = transform.position;
                        flyFromRotation = transform.rotation;
                    }
                    else
                    {
                        RememberPoseInHand();
                        flyStart = -1f;
                    }
                    grabByRay = false;
                    poseCount = 0;
                }
                if (!debugHeld)
                {
                    PlaceInHand();
                    FlyIn();
                }
                RecordPose();
            }
            if (wasHeld && !IsHeld)
            {
                OnLetGo();
                Vector3 velocity, spin;
                ReleaseVelocity(out velocity, out spin);
                bool redock = !PhysicsWhenFree;
                if (tray != null) redock |= DockOnRelease(tray, velocity);
                if (redock || tray == null) docked = true;
                else SetFree(velocity * ThrowScale, spin);
            }
            wasHeld = IsHeld;

            if (IsFree && tray != null && OutOfReach(tray)) OnOutOfReach();

            if (docked && tray != null)
            {
                SetKinematic(true);
                transform.SetPositionAndRotation(tray.TransformPoint(DockPosition), tray.rotation * Quaternion.Euler(DockEuler));
            }

            ToolUpdate();
        }

        // The tool's own work, every frame after it has been moved.
        protected abstract void ToolUpdate();
        // Just let go of.
        protected virtual void OnLetGo() { }

        // Let go (at `velocity`): true to go back to its resting place instead of flying. Default: let go gently
        // near the resting place, or very far from it. A subclass may move DockPosition here (the sun stays where
        // it's let go; a flower is replanted where it's put down).
        protected virtual bool DockOnRelease(Transform tray, Vector3 velocity)
        {
            float fromHome = Vector3.Distance(transform.position, tray.TransformPoint(DockPosition));
            if (fromHome < RedockDistanceMetres && velocity.magnitude < RedockBelowSpeed) return true;
            return fromHome > 4f;
        }

        // Fell off the tray or went too far: back to its resting place by default.
        protected virtual void OnOutOfReach() { Respawn(); }

        // Knocked loose from its resting place (a flower dug up): flies from where it is at `velocity`.
        protected void Free(Vector3 velocity, Vector3 spin)
        {
            if (IsHeld) return;
            contactPoints = BuildContactPoints();
            SetFree(velocity, spin);
        }

        // Back to the resting place now (a flower planted, or tools reset from the panel).
        protected void Dock()
        {
            IsFree = false;
            IsResting = false;
            docked = true;
            SetKinematic(true);
        }

        // The contact points again, after the shape has changed (a flower that has grown).
        protected void RefreshContactPoints()
        {
            contactPoints = BuildContactPoints();
        }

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

        // Pulled in by a ray: the grip point that was pointed at goes to the pinch, turned as it was relative to the hand.
        private void RememberRayPoseInHand()
        {
            Vector3 handPos, pinch, fist, palmNormal, thumbSide;
            Quaternion handRot;
            if (!TryGetHandPose(HeldByLeft, out handPos, out handRot)) return;
            if (!Hands.TryGetHandFrame(HeldByLeft, out pinch, out fist, out palmNormal, out thumbSide)) pinch = handPos;
            Quaternion inv = Quaternion.Inverse(handRot);
            Vector3 gripOffset = transform.position - transform.TransformPoint(rayGripLocal);
            heldOffset = inv * (pinch + gripOffset - handPos);
            heldRotation = inv * transform.rotation;
        }

        // Eases from where it was when pulled by a ray to where the hand holds it.
        private void FlyIn()
        {
            if (flyStart < 0f) return;
            float t = RayFlySeconds > 0f ? (Time.time - flyStart) / RayFlySeconds : 1f;
            if (t >= 1f) { flyStart = -1f; return; }
            t = t * t * (3f - 2f * t);
            transform.SetPositionAndRotation(Vector3.Lerp(flyFromPosition, transform.position, t),
                                             Quaternion.Slerp(flyFromRotation, transform.rotation, t));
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
            if (ToolGrabber.Instance != null)
            {
                // ToolGrabber picks it up (GrabBy); this only lets go.
                picked = grabPending;
                grabPending = false;
                if (IsHeld && !picked) KeepOrRelease(grabbed);
                return picked;
            }
            bool leftFist = IsFist(true), rightFist = IsFist(false);
            bool leftPinch = PinchGrab && IsPinching(true), rightPinch = PinchGrab && IsPinching(false);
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
                if (!IsHeld && PinchGrab && Time.time - releasedAt > 0.4f)
                {
                    // A pinch that has just started at the grip.
                    if (leftPinch && !leftWasPinching && PinchAtGrip(true)) { IsHeld = picked = true; HeldByLeft = true; }
                    else if (rightPinch && !rightWasPinching && PinchAtGrip(false)) { IsHeld = picked = true; HeldByLeft = false; }
                }
                handLostAt = -1f;
            }
            else KeepOrRelease(grabbed);
            leftWasFist = leftFist;
            rightWasFist = rightFist;
            leftWasPinching = leftPinch;
            rightWasPinching = rightPinch;
            return picked;
        }

        // Held until the hand opens flat (and isn't pinching) or is lost for a moment.
        private void KeepOrRelease(bool grabbed)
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

        private bool IsPinching(bool left)
        {
            float openness;
            bool pinching;
            return Hands.TryGetGripState(left, out openness, out pinching) && pinching;
        }

        private bool PinchAtGrip(bool left)
        {
            Vector3 pinch, fist, palmNormal, thumbSide;
            if (!Hands.TryGetHandFrame(left, out pinch, out fist, out palmNormal, out thumbSide)) return false;
            return IsNearGrip(pinch, PinchGrabDistance);
        }

        // For scripted checks without hands: held as if grabbed, but left where the script puts it (its throw
        // speed comes from how the script moves it).
        private bool debugHeld;
        public void DebugPickUp(bool left)
        {
            if (IsHeld) return;
            IsHeld = true;
            HeldByLeft = left;
            debugHeld = true;
        }

        // Lets go as if the hand opened (for scripted checks).
        public void DebugLetGo()
        {
            debugHeld = false;
            if (IsHeld) Release();
        }

        private void Release()
        {
            IsHeld = false;
            flyStart = -1f;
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

        // ------ Physics when free ------
        private void SetKinematic(bool kinematic)
        {
            if (body == null || body.isKinematic == kinematic) return;
            if (!kinematic)
            {
                body.isKinematic = false;
                body.interpolation = RigidbodyInterpolation.Interpolate;
            }
            else
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
                body.isKinematic = true;
                // Moved by setting its transform while kinematic; interpolation would fight that.
                body.interpolation = RigidbodyInterpolation.None;
            }
            body.useGravity = !kinematic;
        }

        private void SetFree(Vector3 velocity, Vector3 spin)
        {
            if (body == null) { docked = true; return; }
            IsFree = true;
            IsResting = false;
            stillFor = 0;
            docked = false;
            body.position = transform.position;
            body.rotation = transform.rotation;
            SetKinematic(false);
            body.linearVelocity = velocity;
            body.angularVelocity = spin;
            body.WakeUp();
        }

        public void Respawn()
        {
            IsFree = false;
            IsResting = false;
            docked = true;
            Respawns++;
            SetKinematic(true);
        }

        private bool OutOfReach(Transform tray)
        {
            Vector3 local = tray.InverseTransformPoint(transform.position);
            float bottom = trayShell != null ? trayShell.Bottom : 0f;
            if (local.y < bottom - RespawnBelowMetres) return true;
            return new Vector2(local.x, local.z).magnitude > RespawnBeyondMetres;
        }

        private void RecordPose()
        {
            pastPositions[poseNext] = transform.position;
            pastRotations[poseNext] = transform.rotation;
            pastTimes[poseNext] = Time.time;
            poseNext = (poseNext + 1) % PoseHistory;
            poseCount = Mathf.Min(poseCount + 1, PoseHistory);
        }

        // The hand's speed and spin over the last ~0.08 s it held the tool.
        private void ReleaseVelocity(out Vector3 velocity, out Vector3 spin)
        {
            velocity = spin = Vector3.zero;
            if (poseCount < 2) return;
            int newest = (poseNext - 1 + PoseHistory) % PoseHistory;
            int oldest = newest;
            for (int k = 1; k < poseCount; k++)
            {
                int i = (newest - k + PoseHistory) % PoseHistory;
                oldest = i;
                if (pastTimes[newest] - pastTimes[i] >= 0.08f) break;
            }
            float dt = pastTimes[newest] - pastTimes[oldest];
            if (dt <= 1e-4f) return;
            velocity = (pastPositions[newest] - pastPositions[oldest]) / dt;
            Quaternion turn = pastRotations[newest] * Quaternion.Inverse(pastRotations[oldest]);
            float angle;
            Vector3 axis;
            turn.ToAngleAxis(out angle, out axis);
            if (angle > 180f) angle -= 360f;
            if (!float.IsNaN(axis.x) && Mathf.Abs(angle) > 0.01f) spin = axis.normalized * (angle * Mathf.Deg2Rad / dt);
            if (spin.magnitude > 30f) spin = spin.normalized * 30f;
        }

        // Points round the tool's shape (corners and face middles of its rendered bounds), in local space.
        protected virtual Vector3[] BuildContactPoints()
        {
            Bounds bounds = LocalRenderBounds();
            var points = new List<Vector3>();
            Vector3 min = bounds.min, max = bounds.max, mid = bounds.center;
            for (int c = 0; c < 8; c++)
                points.Add(new Vector3((c & 1) == 0 ? min.x : max.x, (c & 2) == 0 ? min.y : max.y, (c & 4) == 0 ? min.z : max.z));
            points.Add(new Vector3(min.x, mid.y, mid.z)); points.Add(new Vector3(max.x, mid.y, mid.z));
            points.Add(new Vector3(mid.x, min.y, mid.z)); points.Add(new Vector3(mid.x, max.y, mid.z));
            points.Add(new Vector3(mid.x, mid.y, min.z)); points.Add(new Vector3(mid.x, mid.y, max.z));
            return points.ToArray();
        }

        // A capsule round the tool's rendered bounds, along their longest side: rings of points along it plus
        // its two ends. Fewer sharp corners to catch on, so it settles more steadily.
        protected Vector3[] CapsuleContactPoints(float radiusScale = 1f, int stations = 5, int around = 8)
        {
            Bounds bounds = LocalRenderBounds();
            Vector3 size = bounds.size;
            int axis = size.x >= size.y && size.x >= size.z ? 0 : size.y >= size.z ? 1 : 2;
            Vector3 along = Vector3.zero; along[axis] = 1f;
            Vector3 u = Vector3.zero; u[(axis + 1) % 3] = 1f;
            Vector3 v = Vector3.zero; v[(axis + 2) % 3] = 1f;
            float radius = 0.25f * (size[(axis + 1) % 3] + size[(axis + 2) % 3]) * radiusScale;
            float half = Mathf.Max(0f, size[axis] * 0.5f - radius);
            var points = new List<Vector3>();
            for (int i = 0; i < stations; i++)
            {
                Vector3 centre = bounds.center + along * Mathf.Lerp(-half, half, stations > 1 ? i / (float)(stations - 1) : 0.5f);
                for (int k = 0; k < around; k++)
                {
                    float a = k * Mathf.PI * 2f / around;
                    points.Add(centre + (u * Mathf.Cos(a) + v * Mathf.Sin(a)) * radius);
                }
            }
            points.Add(bounds.center + along * (half + radius));
            points.Add(bounds.center - along * (half + radius));
            return points.ToArray();
        }

        private Bounds LocalRenderBounds()
        {
            bool any = false;
            Bounds bounds = new Bounds();
            foreach (MeshFilter filter in GetComponentsInChildren<MeshFilter>(true))
            {
                var renderer = filter.GetComponent<Renderer>();
                if (filter.sharedMesh == null || renderer == null || !renderer.enabled || !filter.gameObject.activeInHierarchy) continue;
                Bounds b = filter.sharedMesh.bounds;
                for (int c = 0; c < 8; c++)
                {
                    Vector3 corner = new Vector3((c & 1) == 0 ? b.min.x : b.max.x, (c & 2) == 0 ? b.min.y : b.max.y, (c & 4) == 0 ? b.min.z : b.max.z);
                    Vector3 local = transform.InverseTransformPoint(filter.transform.TransformPoint(corner));
                    if (!any) { bounds = new Bounds(local, Vector3.zero); any = true; }
                    else bounds.Encapsulate(local);
                }
            }
            if (!any) bounds = new Bounds(Vector3.zero, Vector3.one * 0.05f);
            return bounds;
        }

        // Lying still: frozen (kinematic) until the sand under it goes.
        public bool IsResting { get; private set; }
        private float stillFor;

        private void FixedUpdate()
        {
            if (!IsFree || body == null || contactPoints == null || Sand == null || !Sand.Ready) return;
            if (IsResting)
            {
                CheckRest();
                return;
            }
            if (body.isKinematic) return;
            float dt = Time.fixedDeltaTime;
            int touching = 0;
            Vector3 gravityStep = Physics.gravity * dt;
            float deepest = 0;
            Vector3 deepestNormal = Vector3.zero;
            // A few rounds of impulses over the touching points (velocities updated as we go), so several
            // contacts share the load instead of each pushing as if alone.
            for (int round = 0; round < 3; round++)
            {
                foreach (Vector3 lp in contactPoints)
                {
                    Vector3 p = body.position + body.rotation * lp;
                    Vector3 n;
                    float depth;
                    if (!Penetration(p, out n, out depth) || depth < -ContactSlopMetres) continue;
                    if (round == 0)
                    {
                        touching++;
                        if (depth > deepest) { deepest = depth; deepestNormal = n; }
                    }
                    Vector3 r = p - body.worldCenterOfMass;
                    Vector3 v = body.linearVelocity + Vector3.Cross(body.angularVelocity, r);
                    // Speed into the surface after this step's gravity, which the engine adds next.
                    float vn = Vector3.Dot(v + gravityStep, n);
                    float pushOut = depth > ContactSlopMetres
                        ? Mathf.Min(MaxPushOutSpeed, (depth - ContactSlopMetres) * PushOutRate / dt) : 0f;
                    if (vn >= pushOut) continue;
                    float target = Mathf.Max(vn < -0.5f ? -Bounce * vn : 0f, pushOut);
                    float jn = (target - vn) / EffectiveInverseMass(r, n);
                    ApplyImpulse(n * jn, r);
                    // Friction: stop sliding, up to Friction x the push.
                    v = body.linearVelocity + Vector3.Cross(body.angularVelocity, r);
                    Vector3 vt = v - n * Vector3.Dot(v, n);
                    float speed = vt.magnitude;
                    if (speed < 1e-5f) continue;
                    Vector3 t = vt / speed;
                    float jt = Mathf.Min(speed / EffectiveInverseMass(r, t), Friction * jn);
                    ApplyImpulse(-t * jt, r);
                }
            }
            // No moving it out directly here: a contact point over a slope can read deep for one step, and the jump
            // showed as a hop. The push-out speed above does it smoothly (a resting tool rises with poured sand in
            // CheckRest).

            // Lying on the sand: rolling resistance, so it doesn't rock on its corners for ever.
            if (touching >= 2)
            {
                body.angularVelocity *= Mathf.Exp(-RestingSpinDamping * dt);
                body.linearVelocity *= Mathf.Exp(-RestingSlideDamping * dt);
            }
            // Slow on two or more contacts for a moment: let it lie still.
            if (touching >= 2 && body.linearVelocity.magnitude < RestBelowSpeed && body.angularVelocity.magnitude < RestBelowSpin)
            {
                stillFor += dt;
                if (stillFor > 0.4f)
                {
                    IsResting = true;
                    restDepth = -1f;
                    SetKinematic(true);
                }
            }
            else stillFor = 0;
        }

        // While resting: wake if fewer than two points still touch (sand dug away under it); rise with sand
        // poured under it.
        private void CheckRest()
        {
            int touching = 0;
            float deepest = 0;
            Vector3 deepestNormal = Vector3.zero;
            Vector3 up = Sand.Up;
            Vector3 com = body.worldCenterOfMass;
            Vector3 centroid = Vector3.zero;
            touchingPoints.Clear();
            foreach (Vector3 lp in contactPoints)
            {
                Vector3 n;
                float depth;
                Vector3 p = transform.TransformPoint(lp);
                if (!Penetration(p, out n, out depth) || depth < -0.004f) continue;
                touching++;
                Vector3 flat = Vector3.ProjectOnPlane(p - com, up);
                touchingPoints.Add(flat);
                centroid += flat;
                if (depth > deepest) { deepest = depth; deepestNormal = n; }
            }
            if (touching < 2 || !Supported(centroid / Mathf.Max(1, touching)))
            {
                Wake();
                return;
            }
            // Rise with sand poured under it: only by how much deeper it sits than when it came to rest (lifting it
            // by its whole depth made it pop up ~1.5 cm the moment it settled).
            if (restDepth < 0f) restDepth = deepest;
            if (deepest > restDepth + 0.01f) transform.position += deepestNormal * (deepest - restDepth);
        }
        private float restDepth = -1f;

        private readonly List<Vector3> touchingPoints = new List<Vector3>();

        // Whether the touching points (flattened, relative to the centre of mass) hold it up: some touch on the
        // far side of the centre of mass from where most of them are. Otherwise (say the sand under its middle was
        // dug away and it's hanging off one end) it should tip over.
        private bool Supported(Vector3 centroid)
        {
            if (centroid.magnitude < 0.01f) return true;
            Vector3 towards = centroid.normalized;
            foreach (Vector3 p in touchingPoints)
                if (Vector3.Dot(p, towards) < -0.005f) return true;
            return false;
        }

        private void Wake()
        {
            IsResting = false;
            stillFor = 0;
            SetKinematic(false);
            body.WakeUp();
        }

        private float EffectiveInverseMass(Vector3 r, Vector3 n)
        {
            Vector3 rn = Vector3.Cross(r, n);
            return 1f / body.mass + Vector3.Dot(n, Vector3.Cross(InverseInertia(rn), r));
        }

        private void ApplyImpulse(Vector3 impulse, Vector3 r)
        {
            body.linearVelocity += impulse / body.mass;
            body.angularVelocity += InverseInertia(Vector3.Cross(r, impulse));
        }

        private Vector3 InverseInertia(Vector3 torque)
        {
            Quaternion q = body.rotation * body.inertiaTensorRotation;
            Vector3 l = Quaternion.Inverse(q) * torque;
            Vector3 i = body.inertiaTensor;
            l = new Vector3(i.x > 1e-8f ? l.x / i.x : 0, i.y > 1e-8f ? l.y / i.y : 0, i.z > 1e-8f ? l.z / i.z : 0);
            return q * l;
        }

        // How far `p` is inside the sand or the tray, and the way out. False if it's clear of both.
        private bool Penetration(Vector3 p, out Vector3 normal, out float depth)
        {
            normal = Sand.Up;
            depth = 0;
            Vector2 uv;
            float above, surface;
            if (Sand.Probe(p, out uv, out above, out surface, 10f))
            {
                depth = surface - above;
                return true;
            }
            if (trayShell == null) return false;
            Transform shell = trayShell.transform;
            Vector3 l = shell.InverseTransformPoint(p);
            float inX = trayShell.InnerHalfX, inZ = trayShell.InnerHalfZ, wall = trayShell.Thickness;
            float ax = Mathf.Abs(l.x), az = Mathf.Abs(l.z);
            if (ax > inX + wall || az > inZ + wall || l.y < trayShell.Bottom || l.y > trayShell.Top + 0.01f) return false;
            bool inside = ax < inX && az < inZ;
            if (inside) return false;   // over the pit but off the sand map: nothing to hit
            float toTop = trayShell.Top - l.y;
            if (toTop < 0.03f)
            {
                normal = shell.up;
                depth = toTop;
                return true;
            }
            // In the wall's side: out through the nearest face.
            float outX = inX + wall - ax, outZ = inZ + wall - az;
            float inFaceX = ax > inX ? ax - inX : float.MaxValue, inFaceZ = az > inZ ? az - inZ : float.MaxValue;
            float best = Mathf.Min(Mathf.Min(outX, outZ), Mathf.Min(inFaceX, inFaceZ));
            Vector3 dir;
            if (best == outX) dir = new Vector3(Mathf.Sign(l.x), 0, 0);
            else if (best == outZ) dir = new Vector3(0, 0, Mathf.Sign(l.z));
            else if (best == inFaceX) dir = new Vector3(-Mathf.Sign(l.x), 0, 0);
            else dir = new Vector3(0, 0, -Mathf.Sign(l.z));
            normal = shell.TransformDirection(dir).normalized;
            depth = best;
            return true;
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
