//  
//  HandSculpt.cs
//
//	Copyright 2021 SensiLab, Monash University <sensilab@monash.edu>
//
//  This file is part of sensilab-ar-sandbox.
//
//  sensilab-ar-sandbox is free software: you can redistribute it and/or modify
//  it under the terms of the GNU General Public License as published by
//  the Free Software Foundation, either version 3 of the License, or
//  (at your option) any later version.
// 
//  sensilab-ar-sandbox is distributed in the hope that it will be useful,
//  but WITHOUT ANY WARRANTY; without even the implied warranty of
//  MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
//  GNU General Public License for more details.
// 
//  You should have received a copy of the GNU General Public License
//  along with sensilab-ar-sandbox.  If not, see <https://www.gnu.org/licenses/>.
//


using UnityEngine;

namespace ARSandbox
{
    // Sculpt the sand with tracked hands:
    //  - fingertips and the palm push into the sand and shove it aside (it piles up ahead of the hand, or in a rim
    //    around it when pressed straight down),
    //  - a hand in the sand with the palm facing up scoops sand up instead; lift it out to carry it,
    //  - tip the hand over to pour the sand out, or flick it to throw it; it lands back on the height map,
    //  - pinch (thumb + index) above the sandpit to pile sand up under the pinch.
    // Writes into DepthSource, so every simulation sees the change. Moving sand keeps its volume (SandPhysics).
    public class HandSculpt : MonoBehaviour
    {
        public SandboxVRCamera SandboxVRCamera;
        public DepthSource DepthSource;
        public SandPhysics Sand;
        // The trowel (kept for older scenes; every HeldTool in the scene is found at runtime).
        public SpadeTool Spade;
        public OVRHand LeftHand;
        public OVRHand RightHand;
        public OVRSkeleton LeftSkeleton;
        public OVRSkeleton RightSkeleton;

        [Header("Pinch to add sand")]
        public float BrushRadiusMetres = 0.04f;
        // How fast a pinch raises sand (normalised height per second).
        // (0.0625 since the height range grew 4x, so it raises as fast in metres as before.)
        public float RaiseRate = 0.0625f;
        // Pinches higher than this above the sand are ignored, so the panel and the room stay usable.
        public float MaxPinchHeightMetres = 0.25f;
        [Range(0, 1)]
        public float PinchThreshold = 0.8f;

        [Header("Hands in the sand")]
        // Whole hand: every finger joint, the gaps between them and the palm push sand. Off: only the fingertips
        // and the palm centre (the first version). Also switchable in Sandbox Settings, and saved.
        public bool WholeHand = true;
        public float FingerRadiusMetres = 0.011f;
        public float PalmRadiusMetres = 0.035f;
        // How fast a hand can sink into the sand.
        public float DigSpeedMetresPerSecond = 0.8f;
        // A hand in the sand collects it when the palm faces at least this much up (1 = straight up, 0 = sideways).
        [Range(-1, 1)] public float ScoopPalmUp = 0.35f;
        public float HandCapacityLitres = 0.25f;
        // Carried sand starts pouring once the palm tips below this, and empties in this long upside down.
        [Range(-1, 1)] public float PourPalmUp = 0.1f;
        public float PourSeconds = 0.5f;
        // A hand moving faster than this throws what it holds.
        public float ThrowSpeed = 1.6f;
        // Where carried sand sits, from the wrist (0) to the middle finger's middle joint (1). 0.75 is just past the
        // knuckles, in the cup of the fingers.
        [Range(0, 1)] public float CarryAlongHand = 0.75f;
        // If carried sand pours when the palm faces up, the palm direction is the wrong way round: tick this.
        public bool InvertPalmNormal = false;

        // Logs what each hand is doing every couple of seconds, to diagnose sculpting over Link.
        public bool DebugLog = false;
        private float nextLogTime;

        // Grabbing the tray or panel must not sculpt. While the tray is moving or being resized, and for this
        // long after, nothing sculpts (the sand would otherwise rise into the fingers and dig). A pinch that
        // starts outside the sandpit (a handle, the panel bar) is ignored until it opens, and for this long after.
        public float GrabCooldownSeconds = 0.3f;
        // How far below the sand bed a fingertip may be and still count as in the tray.
        public float BelowBedToleranceMetres = 0.02f;
        private Matrix4x4 lastPlacement;
        private float placementStillAt;
        private readonly HandState left = new HandState(), right = new HandState();

        private class HandState
        {
            public bool WasPinching;
            public bool PinchIsGrab;      // this pinch began outside the sandpit, so it is a grab, not a brush
            public float IgnoreUntil;
            public readonly SandLoad Load = new SandLoad();
            public Vector3 LastPalm;
        }

        // Bones used, as (OpenXR id, legacy id). BoneId values are shared between skeleton types, see FindBone.
        private static readonly OVRSkeleton.BoneId[,] BoneIds =
        {
            { OVRSkeleton.BoneId.XRHand_Wrist, OVRSkeleton.BoneId.Hand_WristRoot },
            { OVRSkeleton.BoneId.XRHand_IndexProximal, OVRSkeleton.BoneId.Hand_Index1 },
            { OVRSkeleton.BoneId.XRHand_MiddleProximal, OVRSkeleton.BoneId.Hand_Middle1 },
            { OVRSkeleton.BoneId.XRHand_LittleProximal, OVRSkeleton.BoneId.Hand_Pinky1 },
            { OVRSkeleton.BoneId.XRHand_ThumbTip, OVRSkeleton.BoneId.Hand_ThumbTip },
            { OVRSkeleton.BoneId.XRHand_IndexTip, OVRSkeleton.BoneId.Hand_IndexTip },
            { OVRSkeleton.BoneId.XRHand_MiddleTip, OVRSkeleton.BoneId.Hand_MiddleTip },
            { OVRSkeleton.BoneId.XRHand_RingTip, OVRSkeleton.BoneId.Hand_RingTip },
            { OVRSkeleton.BoneId.XRHand_LittleTip, OVRSkeleton.BoneId.Hand_PinkyTip },
            { OVRSkeleton.BoneId.XRHand_ThumbProximal, OVRSkeleton.BoneId.Hand_Thumb2 },
            { OVRSkeleton.BoneId.XRHand_ThumbDistal, OVRSkeleton.BoneId.Hand_Thumb3 },
            { OVRSkeleton.BoneId.XRHand_IndexIntermediate, OVRSkeleton.BoneId.Hand_Index2 },
            { OVRSkeleton.BoneId.XRHand_IndexDistal, OVRSkeleton.BoneId.Hand_Index3 },
            { OVRSkeleton.BoneId.XRHand_MiddleIntermediate, OVRSkeleton.BoneId.Hand_Middle2 },
            { OVRSkeleton.BoneId.XRHand_MiddleDistal, OVRSkeleton.BoneId.Hand_Middle3 },
            { OVRSkeleton.BoneId.XRHand_RingProximal, OVRSkeleton.BoneId.Hand_Ring1 },
            { OVRSkeleton.BoneId.XRHand_RingIntermediate, OVRSkeleton.BoneId.Hand_Ring2 },
            { OVRSkeleton.BoneId.XRHand_RingDistal, OVRSkeleton.BoneId.Hand_Ring3 },
            { OVRSkeleton.BoneId.XRHand_LittleIntermediate, OVRSkeleton.BoneId.Hand_Pinky2 },
            { OVRSkeleton.BoneId.XRHand_LittleDistal, OVRSkeleton.BoneId.Hand_Pinky3 },
        };
        private const int Wrist = 0, IndexProximal = 1, MiddleProximal = 2, LittleProximal = 3, ThumbTip = 4, IndexTip = 5;
        private const int FirstTip = 4, LastTip = 8, MiddleIntermediate = 13;
        // Each finger from its first knuckle in the hand to its tip (indices into bones).
        private static readonly int[][] FingerChains =
        {
            new[] { 9, 10, 4 },          // thumb
            new[] { 1, 11, 12, 5 },      // index
            new[] { 2, 13, 14, 6 },      // middle
            new[] { 15, 16, 17, 7 },     // ring
            new[] { 3, 18, 19, 8 },      // little
        };
        private readonly Transform[] bones = new Transform[20];
        private const string WholeHandKey = "Hands/WholeHand";

        private void Awake()
        {
            WholeHand = PlayerPrefs.GetInt(WholeHandKey, WholeHand ? 1 : 0) == 1;
        }

        public void SetWholeHand(bool on)
        {
            WholeHand = on;
            PlayerPrefs.SetInt(WholeHandKey, on ? 1 : 0);
            PlayerPrefs.Save();
        }

        private void Start()
        {
            // Scenes set up before SandPhysics existed: make one, so hands still dig (the spade needs Set Up VR).
            if (Sand == null && SandboxVRCamera != null && DepthSource != null)
            {
                Sand = gameObject.AddComponent<SandPhysics>();
                Sand.SandboxVRCamera = SandboxVRCamera;
                Sand.DepthSource = DepthSource;
            }
            // Open hand held over the sand starts the running simulation (rain, lightning, wind dust).
            if (GetComponent<HandSimTrigger>() == null)
            {
                var trigger = gameObject.AddComponent<HandSimTrigger>();
                trigger.Hands = this;
            }
        }

        private void Update()
        {
            if (SandboxVRCamera == null || DepthSource == null || !DepthSource.StreamStarted()) return;
            if (Sand == null || !Sand.Ready) return;
            bool log = DebugLog && Time.time >= nextLogTime;
            if (log) nextLogTime = Time.time + 2f;

            Transform placement = SandboxVRCamera.Placement;
            if (placement != null)
            {
                Matrix4x4 m = placement.localToWorldMatrix;
                if (m != lastPlacement) placementStillAt = Time.time + GrabCooldownSeconds;
                lastPlacement = m;
            }
            bool trayMoving = Time.time < placementStillAt;

            SculptWith(LeftHand, LeftSkeleton, left, true, trayMoving, log ? "L" : null);
            SculptWith(RightHand, RightSkeleton, right, false, trayMoving, log ? "R" : null);
        }

        private void SculptWith(OVRHand hand, OVRSkeleton skeleton, HandState state, bool isLeft, bool trayMoving, string logLabel)
        {
            if (hand == null || skeleton == null || !hand.IsTracked || !skeleton.IsDataValid || !FindBones(skeleton))
            {
                // Lost the hand: whatever it held falls where it was.
                if (state.Load.Units > 0) state.Load.ReleaseAll(Sand, state.LastPalm, Vector3.zero);
                state.Load.LoseTracking();
                if (logLabel != null)
                    Debug.Log("[HandSculpt] " + logLabel + ": hand=" + (hand != null) + " skeleton=" + (skeleton != null)
                              + " tracked=" + (hand != null && hand.IsTracked) + " skeletonValid=" + (skeleton != null && skeleton.IsDataValid)
                              + " bones=" + (skeleton != null && skeleton.Bones != null ? skeleton.Bones.Count : -1));
                return;
            }

            Vector3 wrist = bones[Wrist].position;
            Vector3 palm = Vector3.Lerp(wrist, bones[MiddleProximal].position, 0.55f);
            Vector3 palmNormal = PalmNormal(isLeft);
            float palmUp = Vector3.Dot(palmNormal, Sand.Up);
            // Carried sand sits in the cup of the fingers, not on the heel of the hand.
            Vector3 carry = Vector3.Lerp(wrist, bones[MiddleIntermediate].position, CarryAlongHand);
            state.LastPalm = carry;

            // Carried sand: follows the hand, pours when tipped, flies when thrown. Runs even while grabbing.
            state.Load.CapacityUnits = HandCapacityLitres * Sand.UnitsPerLitre;
            state.Load.Track(carry);
            state.Load.Update(Sand, carry + palmNormal * 0.01f, palmNormal, PourPalmUp, PourSeconds, ThrowSpeed, 0.08f);

            // A hand in the water (or holding some) works the water, not the sand.
            if (WaterOwnsHand != null && state.Load.Units <= 0 && WaterOwnsHand(isLeft))
            {
                if (logLabel != null) Debug.Log("[HandSculpt] " + logLabel + ": in the water, leaving the sand alone");
                return;
            }

            bool pinching = hand.GetFingerIsPinching(OVRHand.HandFinger.Index)
                            && hand.GetFingerPinchStrength(OVRHand.HandFinger.Index) >= PinchThreshold;
            Vector3 indexTip = bones[IndexTip].position;
            Vector3 point = pinching ? (indexTip + bones[ThumbTip].position) * 0.5f : indexTip;

            float aboveBed;
            Vector2 uv = SandboxVRCamera.WorldToSandpit(point, out aboveBed);
            // Only inside the tray: within its footprint and not below the sand bed (a hand under the tray
            // would otherwise read as deep in the sand and dig straight to the bottom).
            bool inside = uv.x >= 0 && uv.x <= 1 && uv.y >= 0 && uv.y <= 1 && aboveBed >= -BelowBedToleranceMetres;

            // Pinches that start outside the pit, or at the spade's handle, are grabs; skip the hand until the
            // pinch ends plus a cooldown. A hand holding the spade doesn't sculpt either.
            if (pinching && !state.WasPinching) state.PinchIsGrab = !inside || NearToolGrip(point, 0.06f) || ToolGrabber.HasTarget(isLeft);
            if (!pinching && state.WasPinching && state.PinchIsGrab) state.IgnoreUntil = Time.time + GrabCooldownSeconds;
            state.WasPinching = pinching;
            bool holdingSpade = HoldingTool(isLeft);
            if ((pinching && state.PinchIsGrab) || holdingSpade || Time.time < state.IgnoreUntil || trayMoving)
            {
                if (logLabel != null) Debug.Log("[HandSculpt] " + logLabel + ": paused (grabbing or tray moving)");
                return;
            }

            if (logLabel != null)
                Debug.Log("[HandSculpt] " + logLabel + ": tip=" + indexTip.ToString("F3") + " uv=" + uv.ToString("F2")
                          + " aboveBed=" + aboveBed.ToString("F3") + " palmUp=" + palmUp.ToString("F2")
                          + " carrying=" + (state.Load.Units / Sand.UnitsPerLitre).ToString("F3") + " L pinching=" + pinching);

            // Pinch above the sand: pile sand up (not while carrying, so a cupped hand doesn't grow sand).
            if (pinching && inside && state.Load.Units <= 0)
            {
                float surface = SandboxVRCamera.HeightToMetres(DepthSource.GetHeight(uv));
                if (aboveBed >= surface)
                {
                    if (aboveBed - surface <= MaxPinchHeightMetres)
                    {
                        DepthSource.ApplyBrush(uv, BrushRadiusMetres / SandboxVRCamera.SandpitSizeMetres().x, RaiseRate * Time.deltaTime);
                        // Raised sand slides down like poured sand, so pinching can't build needle-thin spires.
                        Sand.RelaxAround(point, BrushRadiusMetres * 2f);
                    }
                    return;
                }
            }

            // Hand in the sand: every fingertip and the palm push into it. Palm up, the sand is collected (up to
            // what a hand holds); otherwise it is shoved ahead of the hand, or into a rim around it.
            bool collect = palmUp >= ScoopPalmUp;
            float maxStep = DigSpeedMetresPerSecond * Time.deltaTime;
            Vector3 move = Vector3.ProjectOnPlane(state.Load.Velocity, Sand.Up);
            Vector3 moveDir = move.magnitude > 0.05f ? move.normalized : Vector3.zero;
            moveSpeed = move.magnitude;
            bool changed = Dig(state, palm, PalmRadiusMetres, maxStep, collect, moveDir);
            if (WholeHand)
            {
                // The rest of the palm, towards the index and little knuckles and the base of the thumb.
                changed |= Dig(state, Vector3.Lerp(wrist, bones[IndexProximal].position, 0.7f), PalmRadiusMetres * 0.7f, maxStep, collect, moveDir);
                changed |= Dig(state, Vector3.Lerp(wrist, bones[LittleProximal].position, 0.7f), PalmRadiusMetres * 0.7f, maxStep, collect, moveDir);
                changed |= Dig(state, Vector3.Lerp(wrist, bones[9].position, 0.6f), PalmRadiusMetres * 0.6f, maxStep, collect, moveDir);
                // Every joint of every finger, and halfway along each bone, so the whole finger pushes.
                foreach (int[] chain in FingerChains)
                {
                    for (int i = 0; i < chain.Length; i++)
                    {
                        Vector3 joint = bones[chain[i]].position;
                        changed |= Dig(state, joint, FingerRadiusMetres, maxStep, collect, moveDir);
                        if (i + 1 < chain.Length)
                            changed |= Dig(state, (joint + bones[chain[i + 1]].position) * 0.5f, FingerRadiusMetres, maxStep, collect, moveDir);
                    }
                }
            }
            else
            {
                for (int b = FirstTip; b <= LastTip; b++)
                    changed |= Dig(state, bones[b].position, FingerRadiusMetres, maxStep, collect, moveDir);
            }
            // One slide-down pass for the whole hand, rather than one per contact point.
            if (changed) Sand.RelaxAround(palm, 0.14f);
        }

        private float moveSpeed;   // the hand's sideways speed, for sand spilling over it

        private bool Dig(HandState state, Vector3 at, float radius, float maxStep, bool collect, Vector3 moveDir)
        {
            float removed = Sand.CarveAt(at, radius, maxStep, relax: false);
            if (removed <= 0) return false;
            if (collect) removed = state.Load.Add(removed);
            Sand.PushAside(at, radius, removed, moveDir, relax: false, pushSpeed: moveSpeed);
            return true;
        }

        // Tools beside the tray (trowel, bucket) and the garden's flowers: a pinch at one is a grab, and a hand
        // holding one doesn't sculpt. HeldTool keeps the list of active ones.
        private static System.Collections.Generic.List<HeldTool> Tools { get { return HeldTool.Active; } }

        private bool NearToolGrip(Vector3 point, float distance)
        {
            foreach (HeldTool tool in Tools)
                if (tool != null && tool.IsNearGrip(point, distance)) return true;
            return false;
        }

        private bool HoldingTool(bool isLeft)
        {
            foreach (HeldTool tool in Tools)
                if (tool != null && tool.IsHeld && tool.HeldByLeft == isLeft) return true;
            return false;
        }

        // The direction the palm faces, from the wrist and the knuckles (bones must be found first). For a right
        // hand, (index knuckle - wrist) x (little knuckle - wrist) points out of the back of the hand.
        private Vector3 PalmNormal(bool isLeft)
        {
            Vector3 wrist = bones[Wrist].position;
            Vector3 n = Vector3.Cross(bones[IndexProximal].position - wrist, bones[LittleProximal].position - wrist).normalized;
            if (!isLeft) n = -n;
            if (InvertPalmNormal) n = -n;
            return n;
        }

        // Where a tracked hand is, for holding things (the spade). pinch: between thumb and index tips. fist: the
        // middle of a closed fist (on the palm side of the knuckles). thumbSide: across the hand, little finger
        // to index knuckle. False if the hand isn't tracked.
        public bool TryGetHandFrame(bool left, out Vector3 pinch, out Vector3 fist, out Vector3 palmNormal, out Vector3 thumbSide)
        {
            Vector3 fingers;
            return TryGetHandFrame(left, out pinch, out fist, out palmNormal, out thumbSide, out fingers);
        }

        // fingers: from the wrist towards the knuckles (the way the hand points).
        public bool TryGetHandFrame(bool left, out Vector3 pinch, out Vector3 fist, out Vector3 palmNormal, out Vector3 thumbSide, out Vector3 fingers)
        {
            // Asked for by every tool and flower each frame: worked out once a frame per hand.
            FrameCache c = left ? leftFrame : rightFrame;
            if (c.Frame != Time.frameCount)
            {
                c.Frame = Time.frameCount;
                c.Valid = ComputeHandFrame(left, out c.Pinch, out c.Fist, out c.PalmNormal, out c.ThumbSide, out c.Fingers);
            }
            pinch = c.Pinch; fist = c.Fist; palmNormal = c.PalmNormal; thumbSide = c.ThumbSide; fingers = c.Fingers;
            return c.Valid;
        }

        private class FrameCache
        {
            public int Frame = -1;
            public bool Valid;
            public Vector3 Pinch, Fist, PalmNormal, ThumbSide, Fingers;
            public int GripFrame = -1;
            public bool GripValid, Pinching;
            public float Openness;
        }
        private readonly FrameCache leftFrame = new FrameCache(), rightFrame = new FrameCache();

        private bool ComputeHandFrame(bool left, out Vector3 pinch, out Vector3 fist, out Vector3 palmNormal, out Vector3 thumbSide, out Vector3 fingers)
        {
            pinch = fist = palmNormal = thumbSide = fingers = Vector3.zero;
            OVRHand hand = left ? LeftHand : RightHand;
            OVRSkeleton skeleton = left ? LeftSkeleton : RightSkeleton;
            if (hand == null || skeleton == null || !hand.IsTracked || !skeleton.IsDataValid || !FindBones(skeleton)) return false;
            Vector3 wrist = bones[Wrist].position;
            palmNormal = PalmNormal(left);
            pinch = (bones[IndexTip].position + bones[ThumbTip].position) * 0.5f;
            fist = Vector3.Lerp(wrist, bones[MiddleProximal].position, 0.9f);
            thumbSide = (bones[IndexProximal].position - bones[LittleProximal].position).normalized;
            fingers = (bones[MiddleProximal].position - wrist).normalized;
            return true;
        }

        // The palm centre and the way it faces (for hovering a hand over the sand). False if not tracked.
        public bool TryGetPalm(bool left, out Vector3 palm, out Vector3 palmNormal)
        {
            palm = palmNormal = Vector3.zero;
            OVRHand hand = left ? LeftHand : RightHand;
            OVRSkeleton skeleton = left ? LeftSkeleton : RightSkeleton;
            if (hand == null || skeleton == null || !hand.IsTracked || !skeleton.IsDataValid || !FindBones(skeleton)) return false;
            palm = Vector3.Lerp(bones[Wrist].position, bones[MiddleProximal].position, 0.55f);
            palmNormal = PalmNormal(left);
            return true;
        }

        // Every bone this script tracks on a hand (wrist, knuckles, finger joints and tips), world, for things the
        // hand pushes (the SPH water). False (and empty) if the hand isn't tracked.
        public bool TryGetJoints(bool left, System.Collections.Generic.List<Vector3> joints)
        {
            joints.Clear();
            OVRHand hand = left ? LeftHand : RightHand;
            OVRSkeleton skeleton = left ? LeftSkeleton : RightSkeleton;
            if (hand == null || skeleton == null || !hand.IsTracked || !skeleton.IsDataValid || !FindBones(skeleton)) return false;
            foreach (Transform bone in bones)
                if (bone != null) joints.Add(bone.position);
            return true;
        }

        // Set by the SPH water while it runs: true when a hand is working the water (in it, or holding some), and
        // then this leaves the sand alone so scooping water doesn't grab sand too.
        public static System.Func<bool, bool> WaterOwnsHand;

        // Whether a hand is carrying sand (so it can't also hold water).
        public bool IsCarryingSand(bool left)
        {
            HandState state = left ? this.left : this.right;
            return state != null && state.Load.Units > 0;
        }

        public bool IsHoldingTool(bool left)
        {
            return HoldingTool(left);
        }

        // How open a tracked hand is: the mean distance (metres) from the four fingertips to the palm centre.
        // About 0.03-0.05 for a fist, 0.09+ for a flat hand. Also whether it's pinching. False if not tracked.
        public bool TryGetGripState(bool left, out float openness, out bool pinching)
        {
            FrameCache c = left ? leftFrame : rightFrame;
            if (c.GripFrame != Time.frameCount)
            {
                c.GripFrame = Time.frameCount;
                c.GripValid = ComputeGripState(left, out c.Openness, out c.Pinching);
            }
            openness = c.Openness;
            pinching = c.Pinching;
            return c.GripValid;
        }

        private bool ComputeGripState(bool left, out float openness, out bool pinching)
        {
            openness = 0;
            pinching = false;
            OVRHand hand = left ? LeftHand : RightHand;
            OVRSkeleton skeleton = left ? LeftSkeleton : RightSkeleton;
            if (hand == null || skeleton == null || !hand.IsTracked || !skeleton.IsDataValid || !FindBones(skeleton)) return false;
            Vector3 palm = Vector3.Lerp(bones[Wrist].position, bones[MiddleProximal].position, 0.55f);
            for (int b = IndexTip; b <= LastTip; b++) openness += Vector3.Distance(bones[b].position, palm);
            openness /= (LastTip - IndexTip + 1);
            pinching = hand.GetFingerIsPinching(OVRHand.HandFinger.Index);
            return true;
        }

        private bool FindBones(OVRSkeleton skeleton)
        {
            var list = skeleton.Bones;
            if (list == null) return false;
            bool openXR = skeleton.GetSkeletonType().ToString().StartsWith("XR");
            for (int b = 0; b < bones.Length; b++)
            {
                bones[b] = FindBone(list, (int)BoneIds[b, openXR ? 0 : 1]);
                if (bones[b] == null) return false;
            }
            return true;
        }

        // BoneId values are shared between skeleton types (XRHand_IndexTip, Hand_Middle2 and others are
        // the same number), so pick the id for this skeleton's type and compare numbers, not names.
        private static Transform FindBone(System.Collections.Generic.IList<OVRBone> list, int wanted)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if ((int)list[i].Id == wanted) return list[i].Transform;
            }
            return null;
        }
    }
}
