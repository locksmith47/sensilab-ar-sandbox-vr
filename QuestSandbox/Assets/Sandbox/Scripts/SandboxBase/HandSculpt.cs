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
        // Pinches that start at the spade's handle are grabs, and a hand holding the spade doesn't sculpt.
        public SpadeTool Spade;
        public OVRHand LeftHand;
        public OVRHand RightHand;
        public OVRSkeleton LeftSkeleton;
        public OVRSkeleton RightSkeleton;

        [Header("Pinch to add sand")]
        public float BrushRadiusMetres = 0.04f;
        // How fast a pinch raises sand (normalised height per second).
        public float RaiseRate = 0.25f;
        // Pinches higher than this above the sand are ignored, so the panel and the room stay usable.
        public float MaxPinchHeightMetres = 0.25f;
        [Range(0, 1)]
        public float PinchThreshold = 0.8f;

        [Header("Hands in the sand")]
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
        };
        private const int Wrist = 0, IndexProximal = 1, MiddleProximal = 2, LittleProximal = 3, ThumbTip = 4, IndexTip = 5;
        private const int FirstTip = 4, LastTip = 8;
        private readonly Transform[] bones = new Transform[9];

        private void Start()
        {
            // Scenes set up before SandPhysics existed: make one, so hands still dig (the spade needs Set Up VR).
            if (Sand == null && SandboxVRCamera != null && DepthSource != null)
            {
                Sand = gameObject.AddComponent<SandPhysics>();
                Sand.SandboxVRCamera = SandboxVRCamera;
                Sand.DepthSource = DepthSource;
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

            // Palm centre and the direction the palm faces, from the wrist and the knuckles. For a right hand,
            // (index knuckle - wrist) x (little knuckle - wrist) points out of the back of the hand.
            Vector3 wrist = bones[Wrist].position;
            Vector3 palm = Vector3.Lerp(wrist, bones[MiddleProximal].position, 0.55f);
            Vector3 palmNormal = Vector3.Cross(bones[IndexProximal].position - wrist, bones[LittleProximal].position - wrist).normalized;
            if (!isLeft) palmNormal = -palmNormal;
            if (InvertPalmNormal) palmNormal = -palmNormal;
            float palmUp = Vector3.Dot(palmNormal, Sand.Up);
            state.LastPalm = palm;

            // Carried sand: follows the palm, pours when tipped, flies when thrown. Runs even while grabbing.
            state.Load.CapacityUnits = HandCapacityLitres * Sand.UnitsPerLitre;
            state.Load.Track(palm);
            state.Load.Update(Sand, palm + palmNormal * 0.01f, palmNormal, PourPalmUp, PourSeconds, ThrowSpeed, 0.09f);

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
            if (pinching && !state.WasPinching) state.PinchIsGrab = !inside || (Spade != null && Spade.IsNearGrip(point, 0.06f));
            if (!pinching && state.WasPinching && state.PinchIsGrab) state.IgnoreUntil = Time.time + GrabCooldownSeconds;
            state.WasPinching = pinching;
            bool holdingSpade = Spade != null && Spade.IsHeld && Spade.IsNearGrip(point, 0.12f);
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
                        DepthSource.ApplyBrush(uv, BrushRadiusMetres / SandboxVRCamera.SandpitSizeMetres().x, RaiseRate * Time.deltaTime);
                    return;
                }
            }

            // Hand in the sand: every fingertip and the palm push into it. Palm up, the sand is collected (up to
            // what a hand holds); otherwise it is shoved ahead of the hand, or into a rim around it.
            bool collect = palmUp >= ScoopPalmUp;
            float maxStep = DigSpeedMetresPerSecond * Time.deltaTime;
            Vector3 move = Vector3.ProjectOnPlane(state.Load.Velocity, Sand.Up);
            Vector3 moveDir = move.magnitude > 0.05f ? move.normalized : Vector3.zero;
            Dig(state, palm, PalmRadiusMetres, maxStep, collect, moveDir);
            for (int b = FirstTip; b <= LastTip; b++)
                Dig(state, bones[b].position, FingerRadiusMetres, maxStep, collect, moveDir);
        }

        private void Dig(HandState state, Vector3 at, float radius, float maxStep, bool collect, Vector3 moveDir)
        {
            float removed = Sand.CarveAt(at, radius, maxStep);
            if (removed <= 0) return;
            if (collect) removed = state.Load.Add(removed);
            Sand.PushAside(at, radius, removed, moveDir);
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
