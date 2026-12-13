//
//  AntColonyGraph.cs
//
//  The graph on the ant colony's page (UI_AntColonyMenu): ants out on the sand, ants in the nest and eggs, stacked,
//  from when the colony began (AntColonyHistory), with the numbers now above it. Drawn as a mesh, so it's as sharp
//  as the rest of the panel.
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using UnityEngine;
using UnityEngine.UI;

namespace ARSandbox.AntColony
{
    [RequireComponent(typeof(CanvasRenderer))]
    public class AntColonyGraph : MaskableGraphic
    {
        public static readonly Color OutColour = new Color(0.95f, 0.6f, 0.25f), NestColour = new Color(0.45f, 0.72f, 0.95f), EggColour = new Color(0.95f, 0.95f, 0.9f);
        private static readonly Color Back = new Color(0.1f, 0.12f, 0.15f, 1f), Line = new Color(1f, 1f, 1f, 0.14f);

        private AntColonyMode mode;
        private Text legend, top;
        private int drawn = -1;
        private float nextLook;

        public const float RowHeight = 140f, LegendHeight = 36f;

        // Adds the graph to `panel`: a copy of `row` (for its frame and width) with everything in it replaced.
        public static AntColonyGraph Add(Transform panel, Transform row, Text font, AntColonyMode mode)
        {
            GameObject holder = Instantiate(row.gameObject, panel, false);
            holder.name = "ColonyGraph";
            for (int i = holder.transform.childCount - 1; i >= 0; i--) DestroyImmediate(holder.transform.GetChild(i).gameObject);
            foreach (var group in holder.GetComponents<LayoutGroup>()) DestroyImmediate(group);
            var layout = holder.GetComponent<LayoutElement>();
            if (layout == null) layout = holder.AddComponent<LayoutElement>();
            layout.minHeight = layout.preferredHeight = RowHeight;
            layout.flexibleHeight = 0;
            var rect = (RectTransform)holder.transform;
            rect.sizeDelta = new Vector2(rect.sizeDelta.x, RowHeight);

            var go = new GameObject("Graph", typeof(RectTransform));
            go.layer = holder.layer;
            go.transform.SetParent(holder.transform, false);
            var graph = go.AddComponent<AntColonyGraph>();
            graph.mode = mode;
            graph.raycastTarget = false;
            Stretch(graph.rectTransform, 3f);
            graph.legend = Label(go.transform, font, "Legend", TextAnchor.UpperLeft);
            graph.top = Label(go.transform, font, "Most", TextAnchor.UpperRight);
            return graph;
        }

        private static void Stretch(RectTransform r, float inset)
        {
            r.anchorMin = Vector2.zero;
            r.anchorMax = Vector2.one;
            r.offsetMin = new Vector2(inset, inset);
            r.offsetMax = new Vector2(-inset, -inset);
        }

        private static Text Label(Transform parent, Text font, string name, TextAnchor anchor)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            var text = go.AddComponent<Text>();
            if (font != null) { text.font = font.font; text.fontSize = font.fontSize; }
            text.alignment = anchor;
            text.color = Color.white;
            text.supportRichText = true;
            text.raycastTarget = false;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            Stretch(text.rectTransform, 3f);
            return text;
        }

        private static string Hex(Color c) { return "#" + ColorUtility.ToHtmlStringRGB(c); }

        private void Update()
        {
            if (mode == null || Time.unscaledTime < nextLook) return;
            nextLook = Time.unscaledTime + 0.25f;
            AntColonyHistory h = mode.History;
            if (h.Version == drawn) return;
            drawn = h.Version;
            int last = h.Count - 1;
            legend.text = last < 0 ? "" : "<color=" + Hex(OutColour) + ">" + h.Out[last] + " out</color>  <color=" + Hex(NestColour) + ">" + h.InNest[last]
                                          + " in nest</color>  <color=" + Hex(EggColour) + ">" + h.Eggs[last] + " eggs</color>";
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = rectTransform.rect;
            Quad(vh, r.xMin, r.yMin, r.yMin, r.xMax, r.yMax, r.yMax, Back);
            if (mode == null) return;
            AntColonyHistory h = mode.History;
            float y0 = r.yMin + 2f, high = r.height - LegendHeight - 4f, x0 = r.xMin + 2f, wide = r.width - 4f;
            for (int i = 1; i <= 2; i++) { float y = y0 + high * i / 2f; Quad(vh, x0, y - 0.5f, y - 0.5f, x0 + wide, y + 0.5f, y + 0.5f, Line); }
            if (h.Count < 2) return;
            float scale = high / Mathf.Max(20, h.Most), step = wide / (h.Count - 1);
            for (int i = 0; i < h.Count - 1; i++)
            {
                float xa = x0 + i * step, xb = xa + step;
                float a1 = y0 + h.Out[i] * scale, b1 = y0 + h.Out[i + 1] * scale;
                float a2 = a1 + h.InNest[i] * scale, b2 = b1 + h.InNest[i + 1] * scale;
                float a3 = a2 + h.Eggs[i] * scale, b3 = b2 + h.Eggs[i + 1] * scale;
                Band(vh, xa, xb, y0, y0, a1, b1, OutColour);
                Band(vh, xa, xb, a1, b1, a2, b2, NestColour);
                Band(vh, xa, xb, a2, b2, a3, b3, EggColour);
            }
        }

        private static void Band(VertexHelper vh, float xa, float xb, float la, float lb, float ha, float hb, Color c)
        {
            if (ha - la < 0.01f && hb - lb < 0.01f) return;
            int v = vh.currentVertCount;
            vh.AddVert(new Vector3(xa, la), c, Vector2.zero);
            vh.AddVert(new Vector3(xa, ha), c, Vector2.zero);
            vh.AddVert(new Vector3(xb, hb), c, Vector2.zero);
            vh.AddVert(new Vector3(xb, lb), c, Vector2.zero);
            vh.AddTriangle(v, v + 1, v + 2);
            vh.AddTriangle(v, v + 2, v + 3);
        }

        private static void Quad(VertexHelper vh, float xa, float la, float lb, float xb, float ha, float hb, Color c)
        {
            Band(vh, xa, xb, la, lb, ha, hb, c);
        }
    }
}
