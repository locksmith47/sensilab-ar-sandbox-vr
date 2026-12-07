// HoverReveal.cs
// Fades a settings-panel handle (move bar or corner) between three opacities: idle; "group" while any of the
// panel's other handles is hovered or grabbed, so the handles can be seen while working the panel; and active
// while this handle itself is hovered or grabbed. Opacity eases rather than jumping. The collider stays, so a
// faint or hidden handle can still be found by pointing at where it is.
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
        [Range(0, 1)] public float IdleAlpha = 0f;
        [Range(0, 1)] public float GroupAlpha = 0.35f;
        [Range(0, 1)] public float ActiveAlpha = 0.95f;
        // How quickly opacity eases toward its target, per second (exponential).
        public float FadeSpeed = 10f;

        private readonly List<IInteractableView> own = new List<IInteractableView>();
        private readonly List<IInteractableView> group = new List<IInteractableView>();
        private Material material;
        private float alpha;

        private void Start()
        {
            if (Target == null) Target = GetComponent<Renderer>();
            if (Target != null) material = Target.material;
            Collect(gameObject, own);
            if (Group != null)
                foreach (GameObject go in Group)
                    if (go != null && go != gameObject) Collect(go, group);
            alpha = IdleAlpha;
            Apply();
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
            float target = Active(own) ? ActiveAlpha : Active(group) ? Mathf.Max(GroupAlpha, IdleAlpha) : IdleAlpha;
            alpha = Mathf.Lerp(alpha, target, 1f - Mathf.Exp(-FadeSpeed * Time.deltaTime));
            if (Mathf.Abs(alpha - target) < 0.002f) alpha = target;
            Apply();
        }

        private void Apply()
        {
            if (Target == null) return;
            Target.enabled = alpha > 0.002f;
            if (material != null && Target.enabled) material.color = new Color(Colour.r, Colour.g, Colour.b, alpha);
        }
    }
}
