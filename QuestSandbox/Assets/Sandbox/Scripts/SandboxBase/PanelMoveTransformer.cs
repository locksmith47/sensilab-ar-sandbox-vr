// PanelMoveTransformer.cs
// Moving the settings panel by its bar, the way Meta's own OS windows move: the panel keeps facing the user and
// keeps its apparent size as it is pushed away or pulled closer. Wraps the Interaction SDK's OSPanelTransformer,
// whose apparent size is a fixed setting, and resets that setting to the panel's current size at the start of
// each move, so a size chosen with the corner handles is kept.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).

using Oculus.Interaction;
using UnityEngine;

namespace ARSandbox
{
    public class PanelMoveTransformer : MonoBehaviour, ITransformer
    {
        public OSPanelTransformer Inner;
        // The canvas: its scale sets the apparent size.
        public Transform Panel;
        // The user's head; the main camera if empty.
        public Transform Center;

        private IGrabbable grabbable;

        public void Initialize(IGrabbable grabbable)
        {
            this.grabbable = grabbable;
            EnsureInner();
            Inner.Initialize(grabbable);
        }

        private void EnsureInner()
        {
            if (Inner == null) Inner = GetComponent<OSPanelTransformer>();
            if (Inner == null) Inner = gameObject.AddComponent<OSPanelTransformer>();
            if (Center == null && Camera.main != null) Center = Camera.main.transform;
            Inner.InjectAllOSPanelTransformer(Center, Panel);
        }

        public void BeginTransform()
        {
            EnsureInner();
            if (Center != null && Panel != null)
            {
                float radius = Vector3.Distance(grabbable.Transform.position, Center.position);
                radius = Mathf.Clamp(radius, Inner.MinScaleDistance, Inner.MaxScaleDistance);
                Inner.UnitsPerMeter = Panel.lossyScale.y / Mathf.Max(radius, 0.001f);
            }
            Inner.BeginTransform();
        }

        public void UpdateTransform()
        {
            Inner.UpdateTransform();
        }

        public void EndTransform()
        {
            Inner.EndTransform();
        }
    }
}
