// HoverReveal.cs
// Visibility of a settings-panel corner handle. Hidden normally; shown faintly while any of the panel's handles
// (the move bar or another corner) is hovered or grabbed, so the corners can be seen while working the panel;
// shown solid while this corner itself is hovered or grabbed. The collider stays, so a hidden corner can still
// be found by pointing at where it is.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).

using System.Collections.Generic;
using Oculus.Interaction;
using UnityEngine;

namespace ARSandbox
{
    public class HoverReveal : MonoBehaviour
    {
        public Renderer Target;
        // The panel's other handles (move bar, other corners).
        public GameObject[] Group;
        public Color Colour = Color.white;
        [Range(0, 1)] public float GroupAlpha = 0.35f;
        [Range(0, 1)] public float ActiveAlpha = 0.95f;

        private readonly List<IInteractableView> own = new List<IInteractableView>();
        private readonly List<IInteractableView> group = new List<IInteractableView>();
        private Material material;

        private void Start()
        {
            if (Target == null) Target = GetComponent<Renderer>();
            if (Target != null) material = Target.material;
            Collect(gameObject, own);
            if (Group != null)
                foreach (GameObject go in Group)
                    if (go != null && go != gameObject) Collect(go, group);
        }

        private static void Collect(GameObject go, List<IInteractableView> into)
        {
            foreach (MonoBehaviour behaviour in go.GetComponentsInChildren<MonoBehaviour>(true))
                if (behaviour is IInteractableView view) into.Add(view);
        }

        private static bool Active(List<IInteractableView> views)
        {
            foreach (IInteractableView view in views)
                if (view.State == InteractableState.Hover || view.State == InteractableState.Select) return true;
            return false;
        }

        private void Update()
        {
            if (Target == null) return;
            float alpha = Active(own) ? ActiveAlpha : Active(group) ? GroupAlpha : 0f;
            Target.enabled = alpha > 0f;
            if (material != null && alpha > 0f) material.color = new Color(Colour.r, Colour.g, Colour.b, alpha);
        }
    }
}
