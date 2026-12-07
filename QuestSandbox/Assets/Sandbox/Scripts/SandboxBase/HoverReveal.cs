// HoverReveal.cs
// Hides a grab handle's mesh until a hand, controller or ray hovers over (or grabs) it. The collider stays,
// so the handle can still be found by pointing at where it is.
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
        private readonly List<IInteractableView> views = new List<IInteractableView>();

        private void Start()
        {
            if (Target == null) Target = GetComponent<Renderer>();
            foreach (MonoBehaviour behaviour in GetComponentsInChildren<MonoBehaviour>(true))
                if (behaviour is IInteractableView view) views.Add(view);
        }

        private void Update()
        {
            if (Target == null) return;
            bool show = false;
            foreach (IInteractableView view in views)
                if (view.State == InteractableState.Hover || view.State == InteractableState.Select) show = true;
            Target.enabled = show;
        }
    }
}
