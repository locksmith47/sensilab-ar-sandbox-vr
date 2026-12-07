// PanelMoveTransformer.cs
// Moving the settings panel by its bar, the way Meta's own OS windows move: the grabbed point stays on the hand,
// the panel turns to face the user (staying upright unless it is well above or below their head), and it keeps
// its apparent size as it is pushed away or pulled closer. Changes are incremental (scale is multiplied by the
// change in distance each frame), so a corner handle can resize the panel while it is being moved.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).

using Oculus.Interaction;
using UnityEngine;

namespace ARSandbox
{
    public class PanelMoveTransformer : MonoBehaviour, ITransformer
    {
        // The user's head; the main camera if empty.
        public Transform Center;
        // Apparent size is held between these distances from the head; outside them the physical size is held.
        public float MinScaleDistance = 0.3f;
        public float MaxScaleDistance = 4.5f;
        // Above this |sin(elevation)| the panel pitches to face the head; below it it stays upright.
        public float UprightLimit = 0.35f;
        public float UprightFade = 0.15f;
        // How quickly the panel follows the hand, per second (exponential). 0 = rigid.
        public float FollowSpeed = 14f;

        private IGrabbable grabbable;
        private Vector3 grabPointInTarget;
        private float lastRadius;

        public void Initialize(IGrabbable grabbable)
        {
            this.grabbable = grabbable;
        }

        public void BeginTransform()
        {
            if (Center == null && Camera.main != null) Center = Camera.main.transform;
            Transform target = grabbable.Transform;
            grabPointInTarget = target.InverseTransformPoint(grabbable.GrabPoints[0].position);
            lastRadius = Radius(target.position);
        }

        public void UpdateTransform()
        {
            Transform target = grabbable.Transform;
            if (Center == null) return;
            Vector3 hand = grabbable.GrabPoints[0].position;

            Vector3 prevPosition = target.position;
            Quaternion prevRotation = target.rotation;
            Vector3 prevScale = target.localScale;

            // Hold the apparent size: scale with the change in distance since last frame.
            float radius = Radius(target.position);
            target.localScale = prevScale * (radius / Mathf.Max(lastRadius, 0.001f));
            lastRadius = radius;

            // Face the head: forward points away from the user (a world-space canvas faces -forward).
            Vector3 dir = target.position - Center.position;
            if (dir.sqrMagnitude < 1e-6f) dir = Center.forward;
            dir.Normalize();
            float steep = Mathf.InverseLerp(UprightLimit, UprightLimit + UprightFade, Mathf.Abs(dir.y));
            dir.y *= Mathf.SmoothStep(0f, 1f, steep);
            if (dir.sqrMagnitude < 1e-6f) dir = Vector3.forward;
            target.rotation = Quaternion.LookRotation(dir.normalized, Vector3.up);

            // Put the grabbed point back on the hand.
            target.position += hand - target.TransformPoint(grabPointInTarget);

            if (FollowSpeed > 0f)
            {
                float t = Mathf.Exp(-FollowSpeed * Time.deltaTime);
                target.position = Vector3.Lerp(target.position, prevPosition, t);
                target.rotation = Quaternion.Slerp(target.rotation, prevRotation, t);
                target.localScale = Vector3.Lerp(target.localScale, prevScale, t);
            }
        }

        public void EndTransform() { }

        private float Radius(Vector3 position)
        {
            if (Center == null) return 1f;
            return Mathf.Clamp(Vector3.Distance(position, Center.position), MinScaleDistance, MaxScaleDistance);
        }
    }
}
