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
    //  - push an index fingertip below the sand surface to dig,
    //  - pinch (thumb + index) above the sandpit to pile sand up under the pinch.
    // Writes into DepthSource through ApplyBrush, so every simulation sees the change.
    public class HandSculpt : MonoBehaviour
    {
        public SandboxVRCamera SandboxVRCamera;
        public DepthSource DepthSource;
        public OVRHand LeftHand;
        public OVRHand RightHand;
        public OVRSkeleton LeftSkeleton;
        public OVRSkeleton RightSkeleton;

        [Header("Brush")]
        public float BrushRadiusMetres = 0.04f;
        // How much a fingertip 1 cm under the surface lowers the sand per second (normalised height units).
        public float DigRate = 0.6f;
        // How fast a pinch raises sand (normalised height per second).
        public float RaiseRate = 0.25f;
        // Pinches higher than this above the sand are ignored, so the panel and the room stay usable.
        public float MaxPinchHeightMetres = 0.25f;
        [Range(0, 1)]
        public float PinchThreshold = 0.8f;
        // Logs what each hand is doing every couple of seconds, to diagnose sculpting over Link.
        public bool DebugLog = true;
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
        }

        private void Update()
        {
            if (SandboxVRCamera == null || DepthSource == null || !DepthSource.StreamStarted()) return;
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

            SculptWith(LeftHand, LeftSkeleton, left, trayMoving, log ? "L" : null);
            SculptWith(RightHand, RightSkeleton, right, trayMoving, log ? "R" : null);
        }

        private void SculptWith(OVRHand hand, OVRSkeleton skeleton, HandState state, bool trayMoving, string logLabel)
        {
            if (hand == null || skeleton == null || !hand.IsTracked || !skeleton.IsDataValid)
            {
                if (logLabel != null)
                    Debug.Log("[HandSculpt] " + logLabel + ": hand=" + (hand != null) + " skeleton=" + (skeleton != null)
                              + " tracked=" + (hand != null && hand.IsTracked) + " skeletonValid=" + (skeleton != null && skeleton.IsDataValid)
                              + " bones=" + (skeleton != null && skeleton.Bones != null ? skeleton.Bones.Count : -1));
                return;
            }

            Transform indexTip = FindBone(skeleton, OVRSkeleton.BoneId.XRHand_IndexTip, OVRSkeleton.BoneId.Hand_IndexTip);
            if (indexTip == null)
            {
                if (logLabel != null) Debug.Log("[HandSculpt] " + logLabel + ": no IndexTip bone among " + skeleton.Bones.Count + " bones");
                return;
            }

            Vector2 size = SandboxVRCamera.SandpitSizeMetres();
            float radiusUV = BrushRadiusMetres / size.x;

            bool pinching = hand.GetFingerIsPinching(OVRHand.HandFinger.Index)
                            && hand.GetFingerPinchStrength(OVRHand.HandFinger.Index) >= PinchThreshold;
            Vector3 point = indexTip.position;
            if (pinching)
            {
                Transform thumbTip = FindBone(skeleton, OVRSkeleton.BoneId.XRHand_ThumbTip, OVRSkeleton.BoneId.Hand_ThumbTip);
                if (thumbTip != null) point = (indexTip.position + thumbTip.position) * 0.5f;
            }

            float aboveBed;
            Vector2 uv = SandboxVRCamera.WorldToSandpit(point, out aboveBed);
            // Only inside the tray: within its footprint and not below the sand bed (a hand under the tray
            // would otherwise read as deep in the sand and dig straight to the bottom).
            bool inside = uv.x >= 0 && uv.x <= 1 && uv.y >= 0 && uv.y <= 1 && aboveBed >= -BelowBedToleranceMetres;

            // Pinches that start outside the pit are grabs; skip the hand until the pinch ends plus a cooldown.
            if (pinching && !state.WasPinching) state.PinchIsGrab = !inside;
            if (!pinching && state.WasPinching && state.PinchIsGrab) state.IgnoreUntil = Time.time + GrabCooldownSeconds;
            state.WasPinching = pinching;
            if ((pinching && state.PinchIsGrab) || Time.time < state.IgnoreUntil || trayMoving)
            {
                if (logLabel != null) Debug.Log("[HandSculpt] " + logLabel + ": paused (grabbing or tray moving)");
                return;
            }

            if (!inside)
            {
                if (logLabel != null) Debug.Log("[HandSculpt] " + logLabel + ": tip " + indexTip.position.ToString("F3") + " outside sandpit, uv=" + uv.ToString("F2"));
                return;
            }

            float surface = SandboxVRCamera.HeightToMetres(DepthSource.GetHeight(uv));
            if (logLabel != null)
                Debug.Log("[HandSculpt] " + logLabel + ": tip=" + indexTip.position.ToString("F3") + " uv=" + uv.ToString("F2")
                          + " aboveBed=" + aboveBed.ToString("F3") + " surface=" + surface.ToString("F3") + " pinching=" + pinching);
            if (pinching)
            {
                if (aboveBed - surface <= MaxPinchHeightMetres)
                    DepthSource.ApplyBrush(uv, radiusUV, RaiseRate * Time.deltaTime);
            }
            else if (aboveBed < surface)
            {
                float penetrationCm = (surface - aboveBed) * 100f;
                DepthSource.ApplyBrush(uv, radiusUV, -DigRate * penetrationCm * Time.deltaTime);
            }
        }

        // BoneId values are shared between skeleton types (XRHand_IndexTip, Hand_Middle2 and others are
        // the same number), so pick the id for this skeleton's type and compare numbers, not names.
        private static Transform FindBone(OVRSkeleton skeleton, OVRSkeleton.BoneId openXRId, OVRSkeleton.BoneId legacyId)
        {
            var bones = skeleton.Bones;
            if (bones == null) return null;
            bool openXR = skeleton.GetSkeletonType().ToString().StartsWith("XR");
            int wanted = openXR ? (int)openXRId : (int)legacyId;
            for (int i = 0; i < bones.Count; i++)
            {
                if ((int)bones[i].Id == wanted) return bones[i].Transform;
            }
            return null;
        }
    }
}
