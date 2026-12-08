//
//  BucketTool.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using UnityEngine;

namespace ARSandbox
{
    // A bucket of sand that never runs out. Pick it up like the trowel (see HeldTool); it keeps the pose it had
    // in your hand when you picked it up. Tip it over and sand pours from the low side of the rim, faster the
    // further it's tipped, and lands on the tray like any other poured sand.
    public class BucketTool : HeldTool
    {
        // The bucket's opening: a transform at the middle of the rim, local +Y pointing out of the bucket.
        public Transform Mouth;
        public float RimRadiusMetres = 0.07f;
        // Starts pouring once the opening tips below this (opening·up; 1 = upright, 0 = on its side).
        [Range(-1, 1)] public float PourBelow = 0.35f;
        // Litres a second when upside down.
        public float MaxLitresPerSecond = 1.2f;

        private float pending;
        private Vector3 lastMouth;
        private bool hasLast;

        protected override void ToolUpdate()
        {
            if (Mouth == null || Sand == null || !Sand.Ready || !IsHeld)
            {
                hasLast = false;
                pending = 0;
                return;
            }
            Vector3 up = Sand.Up;
            Vector3 opening = Mouth.up;
            Vector3 velocity = hasLast && Time.deltaTime > 0 ? (Mouth.position - lastMouth) / Time.deltaTime : Vector3.zero;
            lastMouth = Mouth.position;
            hasLast = true;

            float tilt = Vector3.Dot(opening, up);
            if (tilt >= PourBelow) return;

            // The lowest point of the rim, where sand spills over.
            Vector3 downAcross = Vector3.ProjectOnPlane(-up, opening);
            Vector3 lip = Mouth.position + (downAcross.sqrMagnitude > 1e-6f ? downAcross.normalized * RimRadiusMetres : Vector3.zero);

            float rate = Mathf.Clamp01((PourBelow - tilt) / (PourBelow + 1f));
            pending += MaxLitresPerSecond * rate * Time.deltaTime * Sand.UnitsPerLitre;
            float clumpUnits = Sand.ClumpLitres * 0.5f * Sand.UnitsPerLitre;
            int guard = 0;
            while (pending >= clumpUnits && guard++ < 8)
            {
                Vector3 spill = lip + Random.insideUnitSphere * 0.012f;
                Sand.Launch(spill, velocity + opening * 0.2f + Random.insideUnitSphere * 0.06f, clumpUnits);
                pending -= clumpUnits;
            }
        }
    }
}
