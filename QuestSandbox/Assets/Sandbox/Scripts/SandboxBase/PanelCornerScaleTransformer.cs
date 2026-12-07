// PanelCornerScaleTransformer.cs
// Resizing the settings panel from a corner handle. The panel's move bar is the fixed point: the panel scales
// uniformly by how the hand's distance from the bar (in the panel's plane) changes, and the bar stays where it
// is. Facing is never changed. Changes are incremental, so the panel can be moved by its bar at the same time.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).

using Oculus.Interaction;
using UnityEngine;

namespace ARSandbox
{
    public class PanelCornerScaleTransformer : MonoBehaviour, ITransformer
    {
        // The move bar: the point that stays put while resizing.
        public Transform Bar;
        // Limits on the moved object's (the panel anchor's) uniform scale.
        public float MinScale = 0.3f;
        public float MaxScale = 3f;

        private IGrabbable grabbable;
        private float lastDistance;

        public void Initialize(IGrabbable grabbable)
        {
            this.grabbable = grabbable;
        }

        public void BeginTransform()
        {
            lastDistance = Distance();
        }

        public void UpdateTransform()
        {
            Transform target = grabbable.Transform;
            float distance = Distance();
            float factor = distance / Mathf.Max(lastDistance, 0.01f);
            lastDistance = distance;

            Vector3 pivot = Bar != null ? Bar.position : target.position;
            Vector3 pivotInTarget = target.InverseTransformPoint(pivot);
            float scale = Mathf.Clamp(target.localScale.x * factor, MinScale, MaxScale);
            target.localScale = target.localScale * (scale / target.localScale.x);
            target.position += pivot - target.TransformPoint(pivotInTarget);
        }

        public void EndTransform() { }

        private float Distance()
        {
            Transform target = grabbable.Transform;
            Vector3 pivot = Bar != null ? Bar.position : target.position;
            Vector3 offset = Vector3.ProjectOnPlane(grabbable.GrabPoints[0].position - pivot, target.forward);
            return Mathf.Max(offset.magnitude, 0.01f);
        }
    }
}
