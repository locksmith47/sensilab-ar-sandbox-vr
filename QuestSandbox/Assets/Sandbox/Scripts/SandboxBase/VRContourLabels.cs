//
//  VRContourLabels.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using System.Collections.Generic;
using UnityEngine;

namespace ARSandbox
{
    // The contour lines' height labels, drawn in the headset as crisp text that always faces you and stands just
    // above the sand, instead of being baked into the map texture (where they were blurry and often upside down).
    // TopographyLabelManager still finds where the labels go (and cuts the gaps in the contour lines); this draws
    // their text. Shown while the map is (not over plain sand, or over a real place's imagery).
    // Added at startup by SandboxVRCamera.
    public class VRContourLabels : MonoBehaviour
    {
        public SandboxVRCamera VRCamera;
        public TopographyLabelManager Manager;
        // Text height in metres at arm's length; grows a little further away so it stays readable.
        public float TextHeightMetres = 0.014f;
        public float FarTextHeightMetres = 0.026f;
        public float LiftMetres = 0.006f;
        public Color TextColour = new Color(0.08f, 0.07f, 0.06f, 1f);
        public Color HaloColour = new Color(1f, 1f, 0.95f, 0.95f);
        // The outline: four copies of the text in the halo colour, nudged this share of a line's height
        // diagonally (an even edge all round, where one scaled-up copy left the outline thin on some letters).
        public float OutlineShare = 0.06f;
        private static readonly Vector2[] OutlineDirections = { new Vector2(1, 1), new Vector2(-1, 1), new Vector2(1, -1), new Vector2(-1, -1) };

        private class Item
        {
            public GameObject Root;
            public TextMesh Front;
            public TextMesh[] Halos;
            public Vector3 SandboxPos;
            public string Text;
        }
        private readonly List<Item> items = new List<Item>();
        private Font font;
        private Material frontMaterial, haloMaterial;
        private float unitHeight = -1;   // a line's height at scale 1
        private bool dirty = true;

        // Set by a mode that draws dark ground (slime): the text turns white with a dark outline.
        public static bool OnDarkGround;
        private bool colouredForDark;
        private int colouredCount;
        private void ColourLabels()
        {
            if (colouredForDark == OnDarkGround && colouredCount == items.Count) return;
            colouredForDark = OnDarkGround;
            colouredCount = items.Count;
            foreach (Item it in items)
                foreach (TextMesh text in it.Root.GetComponentsInChildren<TextMesh>(true))
                    text.color = (text == it.Front) != OnDarkGround ? TextColour : HaloColour;
        }

        public static VRContourLabels Attach(SandboxVRCamera vr)
        {
            if (FindFirstObjectByType<VRContourLabels>() != null) return null;   // one set, whichever camera starts first
            var manager = FindFirstObjectByType<TopographyLabelManager>(FindObjectsInactive.Include);
            if (manager == null) return null;
            var shader = Resources.Load<Shader>("SandLook/ContourLabel");
            if (shader == null || !shader.isSupported)
            {
                Debug.LogWarning("[VRContourLabels] label shader missing; labels stay baked into the map");
                return null;
            }
            var go = new GameObject("VR Contour Labels");
            var labels = go.AddComponent<VRContourLabels>();
            labels.VRCamera = vr;
            labels.Manager = manager;
            labels.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            labels.font.RequestCharactersInTexture("0123456789-m ", 64, FontStyle.Bold);
            labels.frontMaterial = new Material(shader) { name = "Contour Label", mainTexture = labels.font.material.mainTexture };
            labels.frontMaterial.renderQueue = 3001;
            labels.haloMaterial = new Material(shader) { name = "Contour Label Halo", mainTexture = labels.font.material.mainTexture };
            labels.haloMaterial.renderQueue = 3000;
            TopographyLabel.HideBakedText = true;
            TopographyLabelManager.OnNewContourLabels += labels.MarkDirty;
            TopographyLabelManager.OnContourLabelsToggled += labels.OnToggled;
            Font.textureRebuilt += labels.OnFontRebuilt;
            return labels;
        }

        private void MarkDirty() { dirty = true; }
        private void OnToggled(bool on) { dirty = true; }
        private void OnFontRebuilt(Font f)
        {
            if (f != font) return;
            frontMaterial.mainTexture = font.material.mainTexture;
            haloMaterial.mainTexture = font.material.mainTexture;
            foreach (Item it in items) SetText(it, it.Text);
        }

        private void OnDestroy()
        {
            TopographyLabelManager.OnNewContourLabels -= MarkDirty;
            TopographyLabelManager.OnContourLabelsToggled -= OnToggled;
            Font.textureRebuilt -= OnFontRebuilt;
            TopographyLabel.HideBakedText = false;
            if (frontMaterial != null) Destroy(frontMaterial);
            if (haloMaterial != null) Destroy(haloMaterial);
        }

        private TextMesh MakeText(Transform parent, string name, Material material, Color colour)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var text = go.AddComponent<TextMesh>();
            text.font = font;
            text.fontSize = 64;
            text.characterSize = 1f;
            text.anchor = TextAnchor.MiddleCenter;
            text.alignment = TextAlignment.Center;
            text.color = colour;
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return text;
        }

        private Item NewItem()
        {
            var root = new GameObject("Label");
            root.transform.SetParent(transform, false);
            var it = new Item { Root = root, Halos = new TextMesh[OutlineDirections.Length] };
            for (int h = 0; h < it.Halos.Length; h++)
            {
                it.Halos[h] = MakeText(root.transform, "Outline", haloMaterial, HaloColour);
                it.Halos[h].fontStyle = FontStyle.Bold;
            }
            it.Front = MakeText(root.transform, "Text", frontMaterial, TextColour);
            it.Front.fontStyle = FontStyle.Bold;
            PlaceOutline(it);
            return it;
        }

        // The outline copies sit just behind the text, offset by OutlineShare of a line (once a line is measured).
        private void PlaceOutline(Item it)
        {
            float step = unitHeight > 0 ? unitHeight * OutlineShare : 0f;
            for (int h = 0; h < it.Halos.Length; h++)
                it.Halos[h].transform.localPosition = new Vector3(OutlineDirections[h].x * step, OutlineDirections[h].y * step, 0.0005f);
        }

        private static void SetText(Item it, string text)
        {
            it.Front.text = text;
            foreach (TextMesh halo in it.Halos) halo.text = text;
        }

        private bool MapShowing
        {
            get
            {
                if (VRCamera == null || !VRCamera.isActiveAndEnabled) return false;
                if (SandboxVRCamera.ContoursOnImagery && VRCamera.ShowSand) return true;
                bool sandOnly = VRCamera.ShowSand && (VRCamera.SandOnly || SandboxVRCamera.ForceSandOnly || SandboxVRCamera.HideMapForImagery);
                return !sandOnly && (!VRCamera.ShowSand || VRCamera.MapOverlayOpacity > 0.15f);
            }
        }

        private void LateUpdate()
        {
            Matrix4x4 sandboxToWorld;
            bool show = Manager != null && Manager.ContourLabelsEnabled && MapShowing
                        && VRCamera.TryGetSandboxToWorld(out sandboxToWorld);
            if (!show)
            {
                foreach (Item it in items) if (it.Root.activeSelf) it.Root.SetActive(false);
                dirty = true;   // so they come back when the map does, not only when the sand next changes
                return;
            }
            VRCamera.TryGetSandboxToWorld(out sandboxToWorld);

            if (dirty)
            {
                dirty = false;
                var labels = Manager.Labels;
                int n = labels != null ? labels.Count : 0;
                while (items.Count < n) items.Add(NewItem());
                for (int i = 0; i < items.Count; i++)
                {
                    Item it = items[i];
                    bool use = i < n && labels[i] != null && !string.IsNullOrEmpty(labels[i].Text);
                    it.Root.SetActive(use);
                    if (!use) continue;
                    it.SandboxPos = labels[i].transform.position;
                    if (it.Text != labels[i].Text)
                    {
                        it.Text = labels[i].Text;
                        SetText(it, it.Text);
                    }
                }
                if (unitHeight < 0 && n > 0)
                {
                    // A line's height at scale 1, measured once.
                    Item it = items[0];
                    it.Root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                    it.Root.transform.localScale = Vector3.one;
                    unitHeight = Mathf.Max(1e-4f, it.Front.GetComponent<MeshRenderer>().bounds.size.y);
                    foreach (Item each in items) PlaceOutline(each);
                }
            }

            ColourLabels();
            Camera cam = VRCamera.Camera;
            if (cam == null || unitHeight < 0) return;
            Vector3 eye = cam.transform.position;
            Vector3 camUp = cam.transform.up;
            Vector3 up = VRCamera.Placement.up;
            foreach (Item it in items)
            {
                if (!it.Root.activeSelf) continue;
                Vector3 surface = sandboxToWorld.MultiplyPoint3x4(it.SandboxPos);
                float distance = Vector3.Distance(surface, eye);
                float height = Mathf.Lerp(TextHeightMetres, FarTextHeightMetres, Mathf.InverseLerp(0.4f, 1.6f, distance));
                // Lift the text clear of the sand and bring it a little towards you, so the slope it sits on
                // doesn't cut off its lower half (on steep ground it left just a streak).
                Vector3 pos = surface + up * (LiftMetres + height * 0.5f);
                pos += (eye - pos).normalized * (height * 1.2f);
                Vector3 toLabel = pos - eye;
                it.Root.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(toLabel, camUp));
                it.Root.transform.localScale = Vector3.one * (height / unitHeight);
            }
        }
    }
}
