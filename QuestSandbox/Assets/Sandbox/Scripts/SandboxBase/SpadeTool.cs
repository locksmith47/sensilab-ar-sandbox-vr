//
//  SpadeTool.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using System.Collections.Generic;
using Oculus.Interaction;
using UnityEngine;

namespace ARSandbox
{
    // A spade you pinch to pick up (Interaction SDK grab, set up by VRSetup). While held:
    //  - blade upright (face pointing sideways) and pushed through the sand: it shoves the sand ahead of it,
    //    like a bulldozer blade, so you can move large areas,
    //  - blade flat (face up) and pushed into the sand: it scoops sand up; lift it out to carry it, tip it to
    //    pour, or swing it fast to throw.
    // Until it is first picked up, and whenever it is let go near there, it stands beside the tray and moves
    // with it.
    public class SpadeTool : MonoBehaviour
    {
        public SandPhysics Sand;
        // The blade: a box whose local X runs across the blade, local Y up towards the handle and local Z out of
        // its face. Its scale is the blade's size.
        public Transform Blade;
        // Colliders of the handle and shaft (where you grab it).
        public Collider[] GripColliders;

        [Header("Resting place, in the tray's local space")]
        public Vector3 DockPosition = new Vector3(0.62f, 0.19f, -0.3f);
        public Vector3 DockEuler = new Vector3(0f, 90f, 0f);
        // Let go within this distance of the resting place and it goes back there.
        public float RedockDistanceMetres = 0.25f;

        [Header("Digging")]
        // |blade face · up| below this: the blade is upright and pushes sand. Above: it scoops.
        [Range(0, 1)] public float PushBelowFaceUp = 0.5f;
        public float CapacityLitres = 0.6f;
        public float DigSpeedMetresPerSecond = 1.5f;
        public int SamplesAcross = 7;
        public int SamplesAlong = 6;
        // A loaded blade pours once tipped below this, and empties in this long upside down.
        [Range(-1, 1)] public float PourBelowFaceUp = 0.3f;
        public float PourSeconds = 0.6f;
        public float ThrowSpeed = 2.0f;

        public bool IsHeld { get; private set; }

        private readonly List<IInteractableView> views = new List<IInteractableView>();
        private readonly SandLoad load = new SandLoad();
        private bool docked = true;
        private bool wasHeld;
        private float loadSide = 1f;   // which face of the blade the load sits on

        private void Start()
        {
            foreach (MonoBehaviour behaviour in GetComponentsInChildren<MonoBehaviour>(true))
                if (behaviour is IInteractableView view) views.Add(view);
            if (GripColliders == null || GripColliders.Length == 0) GripColliders = GetComponentsInChildren<Collider>(true);
        }

        public bool IsNearGrip(Vector3 point, float distance)
        {
            if (GripColliders == null) return false;
            float d2 = distance * distance;
            foreach (Collider c in GripColliders)
            {
                if (c == null || !c.enabled) continue;
                if ((c.ClosestPoint(point) - point).sqrMagnitude <= d2) return true;
            }
            return false;
        }

        private void LateUpdate()
        {
            IsHeld = false;
            foreach (IInteractableView view in views)
                if (view.State == InteractableState.Select) { IsHeld = true; break; }

            Transform tray = Sand != null && Sand.SandboxVRCamera != null ? Sand.SandboxVRCamera.Placement : null;
            if (IsHeld) docked = false;
            if (wasHeld && !IsHeld)
            {
                // Let go: anything on the blade falls (or flies, mid-swing), and it goes home if it was let go
                // near home or somewhere silly.
                if (Sand != null && Blade != null) load.ReleaseAll(Sand, Blade.position, load.Velocity);
                if (tray != null)
                {
                    Vector3 home = tray.TransformPoint(DockPosition);
                    float fromHome = Vector3.Distance(transform.position, home);
                    if (fromHome < RedockDistanceMetres || fromHome > 4f) docked = true;
                }
            }
            wasHeld = IsHeld;

            if (docked && tray != null)
            {
                transform.SetPositionAndRotation(tray.TransformPoint(DockPosition), tray.rotation * Quaternion.Euler(DockEuler));
            }
            if (Blade == null || Sand == null || !Sand.Ready)
            {
                load.LoseTracking();
                return;
            }

            if (!IsHeld)
            {
                load.LoseTracking();
                return;
            }
            load.CapacityUnits = CapacityLitres * Sand.UnitsPerLitre;
            load.Track(Blade.position);

            Vector3 up = Sand.Up;
            Vector3 face = Blade.forward;
            float faceUp = Vector3.Dot(face, up);
            bool pushing = Mathf.Abs(faceUp) < PushBelowFaceUp;
            if (load.Units <= 0 && !pushing) loadSide = faceUp >= 0 ? 1f : -1f;
            Vector3 loadUp = face * loadSide;

            Dig(pushing, face, loadUp);

            Vector3 bladeSize = Blade.lossyScale;
            Vector3 origin = Blade.position + loadUp * (bladeSize.z * 0.5f);
            load.Update(Sand, origin, loadUp, PourBelowFaceUp, PourSeconds, ThrowSpeed, Mathf.Min(bladeSize.x, bladeSize.y));
        }

        private void Dig(bool pushing, Vector3 face, Vector3 loadUp)
        {
            int across = Mathf.Max(2, SamplesAcross), along = Mathf.Max(2, SamplesAlong);
            Vector3 size = Blade.lossyScale;
            float spacing = Mathf.Max(size.x / (across - 1), size.y / (along - 1));
            bool changed = false;
            float radius = Mathf.Max(0.01f, spacing * 0.75f);
            float maxStep = DigSpeedMetresPerSecond * Time.deltaTime;

            Vector3 velocity = Vector3.ProjectOnPlane(load.Velocity, Sand.Up);
            Vector3 pushDir;
            if (pushing)
            {
                // Sand goes off the side of the blade that is moving forward (or wherever it's moving, if edgeways).
                Vector3 faceFlat = Vector3.ProjectOnPlane(face, Sand.Up).normalized;
                float forward = Vector3.Dot(velocity, faceFlat);
                pushDir = Mathf.Abs(forward) > 0.03f ? faceFlat * Mathf.Sign(forward) : (velocity.magnitude > 0.05f ? velocity.normalized : Vector3.zero);
            }
            else
            {
                pushDir = velocity.magnitude > 0.05f ? velocity.normalized : Vector3.zero;
            }

            for (int i = 0; i < across; i++)
            {
                for (int j = 0; j < along; j++)
                {
                    Vector3 local = new Vector3(i / (float)(across - 1) - 0.5f, j / (float)(along - 1) - 0.5f, 0f);
                    Vector3 p = Blade.TransformPoint(local);
                    // Scooping: the ball sits on the loaded face, so the cut stops at the blade.
                    if (!pushing) p += loadUp * (radius * 0.8f);
                    float removed = Sand.CarveAt(p, radius, maxStep, relax: false);
                    if (removed <= 0) continue;
                    changed = true;
                    if (!pushing) removed = load.Add(removed);
                    if (removed > 0)
                    {
                        // Just past the blade, so the next frame's cut pushes it along again.
                        Vector3 at = pushing && pushDir != Vector3.zero ? p + pushDir * (size.z * 0.5f) : p;
                        Sand.PushAside(at, radius, removed, pushDir, relax: false);
                    }
                }
            }
            // One slide-down pass over the whole blade and the sand pushed off it.
            if (changed) Sand.RelaxAround(Blade.position, Mathf.Max(size.x, size.y) * 0.5f + radius * 4f);
        }
    }
}
