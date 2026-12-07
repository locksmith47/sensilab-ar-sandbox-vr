// PanelCornerScaleTransformer.cs
// Resizing the settings panel from a corner handle: scales uniformly about the panel's centre by how far the
// hand moves from that centre in the panel's plane. The panel's position and facing don't change.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).

using Oculus.Interaction;
using UnityEngine;

namespace ARSandbox
{
    public class PanelCornerScaleTransformer : MonoBehaviour, ITransformer
    {
        // The canvas, whose rect centre is the scaling centre.
        public RectTransform Panel;
        // Limits on the moved object's (the panel anchor's) uniform scale.
        public float MinScale = 0.4f;
        public float MaxScale = 3f;

        private IGrabbable grabbable;
        private Vector3 centre;
        private Vector3 centreInTarget;
        private Quaternion rotation;
        private Vector3 startScale;
        private float startDistance;

        public void Initialize(IGrabbable grabbable)
        {
            this.grabbable = grabbable;
        }

        public void BeginTransform()
        {
            Transform target = grabbable.Transform;
            rotation = target.rotation;
            startScale = target.localScale;
            centre = Panel != null ? Panel.TransformPoint(Panel.rect.center) : target.position;
            centreInTarget = target.InverseTransformPoint(centre);
            startDistance = Mathf.Max(DistanceInPlane(grabbable.GrabPoints[0].position), 0.01f);
        }

        public void UpdateTransform()
        {
            Transform target = grabbable.Transform;
            float factor = DistanceInPlane(grabbable.GrabPoints[0].position) / startDistance;
            float scale = Mathf.Clamp(startScale.x * factor, MinScale, MaxScale);
            target.localScale = startScale * (scale / startScale.x);
            target.rotation = rotation;
            // Keep the panel centre where it was.
            target.position += centre - target.TransformPoint(centreInTarget);
        }

        public void EndTransform() { }

        private float DistanceInPlane(Vector3 point)
        {
            return Vector3.ProjectOnPlane(point - centre, rotation * Vector3.forward).magnitude;
        }
    }
}
