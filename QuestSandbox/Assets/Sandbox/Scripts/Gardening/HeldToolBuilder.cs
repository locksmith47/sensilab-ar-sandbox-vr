//
//  HeldToolBuilder.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using System.Collections.Generic;
using UnityEngine;

namespace ARSandbox.Gardening
{
    // Makes new held tools at runtime the way the rake is made: a copy of the bucket (which carries the pinch grab
    // set up by VRSetup) with the bucket's script and parts taken off, so no Set Up VR rerun is needed. The caller
    // adds the new tool's parts (Part, Rod) and colliders.
    public static class HeldToolBuilder
    {
        public static T CloneBucket<T>(BucketTool bucket, string name, Transform parent) where T : HeldTool
        {
            GameObject source = bucket.gameObject;
            // Copy it inactive, so nothing on the copy (the bucket's own script, the grab) starts before it's ready.
            bool wasActive = source.activeSelf;
            source.SetActive(false);
            GameObject go = Object.Instantiate(source, parent != null ? parent : source.transform.parent);
            source.SetActive(wasActive);
            go.name = name;

            Object.DestroyImmediate(go.GetComponent<BucketTool>());
            var parts = new List<GameObject>();
            foreach (Transform child in go.transform)
                if (child.name.StartsWith("Bucket")) parts.Add(child.gameObject);
            foreach (GameObject part in parts) Object.DestroyImmediate(part);

            T tool = go.AddComponent<T>();
            tool.Sand = bucket.Sand;
            tool.Hands = bucket.Hands;
            go.SetActive(true);   // still hidden while its parent (the mode) is off
            return tool;
        }

        public static Material Tinted(Material source, Color colour, float gloss = 0.15f)
        {
            Material m = source != null ? new Material(source) : new Material(Shader.Find("Standard"));
            m.color = colour;
            if (m.HasProperty("_EmissionColor"))
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", colour * VRRoomLayout.DefaultBoxFill);
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", gloss);
            return m;
        }

        // A primitive part of `owner` (local space). Keeps its collider only if asked.
        public static Collider Part(Transform owner, string name, PrimitiveType shape, Vector3 position, Quaternion rotation,
                                    Vector3 scale, Material material, bool keepCollider)
        {
            GameObject part = GameObject.CreatePrimitive(shape);
            part.name = name;
            Collider collider = part.GetComponent<Collider>();
            if (!keepCollider)
            {
                Object.DestroyImmediate(collider);
                collider = null;
            }
            part.transform.SetParent(owner, false);
            part.transform.localPosition = position;
            part.transform.localRotation = rotation;
            part.transform.localScale = scale;
            var renderer = part.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return collider;
        }

        // A cylinder `length` long and `diameter` thick from `from` along `dir` (local space).
        public static Collider Rod(Transform owner, string name, Vector3 from, Vector3 dir, float length, float diameter,
                                   Material material, bool keepCollider)
        {
            dir = dir.normalized;
            return Part(owner, name, PrimitiveType.Cylinder, from + dir * (length * 0.5f), Quaternion.FromToRotation(Vector3.up, dir),
                        new Vector3(diameter, length * 0.5f, diameter), material, keepCollider);
        }
    }
}
