//
//  ToolGrabber.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using System.Collections.Generic;
using UnityEngine;

namespace ARSandbox
{
    // Decides which tool (HeldTool) each tracked hand picks up, so a hand takes one tool at a time:
    //  - up close: start a pinch, or close your hand, near a tool's grip and you get the tool nearest your hand
    //    (each tool used to decide for itself, so a fist by the shelf could take three at once),
    //  - from a distance: point at a tool (the hand's pointer ray, like the panel's ray) and pinch, and it flies into
    //    your hand.
    // The tool the hand would take is lit up, and a pointed-at tool gets a thin ray and a dot where it's aimed.
    // Letting go stays with each tool (open your hand flat). Made by the first tool that starts with hands.
    [DefaultExecutionOrder(490)]   // before the tools (500) move themselves into the hand
    public class ToolGrabber : MonoBehaviour
    {
        public static ToolGrabber Instance { get; private set; }

        public HandSculpt Hands;

        [Header("Up close")]
        // A fist grabs a grip within this of the middle of the closed fist (each tool's FistGrabDistance if bigger).
        public float FistReach = 0.07f;
        // A pinch grabs a grip within this of the pinch point (each tool's PinchGrabDistance if bigger).
        public float PinchReach = 0.04f;
        // Fingertips nearer the palm than this (mean, metres) count as a closed hand.
        public float FistClosedBelow = 0.06f;
        // Light up the tool a hand would grab while it is within this many reaches.
        public float HighlightReachScale = 1.5f;

        [Header("Pointing")]
        public bool RayGrabs = true;
        public float RayMaxMetres = 4f;
        // A tool within this angle of the ray counts as pointed at (the nearest to the ray wins).
        public float RayConeDegrees = 6f;
        // No ray while the hand is this close to a tool's grip (it grabs up close instead).
        public float RayOffWithinMetres = 0.12f;
        // How much the palm must face along the ray (-1..1) for the hand to point.
        [Range(-1, 1)] public float RayPalmFacing = 0f;
        public Color RayColour = new Color(1f, 1f, 1f, 0.55f);
        public Color HighlightColour = new Color(0.22f, 0.22f, 0.18f, 1f);

        private class HandGrab
        {
            public bool WasPinching, WasFist;
            public HeldTool Near;       // what a pinch or fist would take now
            public HeldTool Pointed;   // what the ray points at (when nothing is near)
            public Vector3 PointedAt;
            public Vector3 RayFrom;
            public LineRenderer Line;
            public Transform Dot;
        }
        private readonly HandGrab left = new HandGrab(), right = new HandGrab();

        private readonly HashSet<HeldTool> lit = new HashSet<HeldTool>();
        private readonly HashSet<HeldTool> litNow = new HashSet<HeldTool>();
        private readonly Dictionary<Renderer, Color> baseEmission = new Dictionary<Renderer, Color>();
        private readonly Dictionary<Renderer, Color> baseColour = new Dictionary<Renderer, Color>();
        private static readonly int ColourId = Shader.PropertyToID("_Color");
        private MaterialPropertyBlock block;
        private static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");

        private readonly List<Canvas> panels = new List<Canvas>();
        private float panelsFoundAt = -10f;

        public static ToolGrabber Ensure(HandSculpt hands)
        {
            if (Instance != null) return Instance;
            if (hands == null) return null;
            var go = new GameObject("ToolGrabber");
            Instance = go.AddComponent<ToolGrabber>();
            Instance.Hands = hands;
            return Instance;
        }

        // True while this hand is pointing at a tool or has one in reach (so a pinch there is a grab, not a brush).
        public static bool HasTarget(bool isLeft)
        {
            if (Instance == null) return false;
            HandGrab h = isLeft ? Instance.left : Instance.right;
            return h.Near != null || h.Pointed != null;
        }

        private void Awake()
        {
            block = new MaterialPropertyBlock();
            left.Line = MakeLine("ToolRayLeft", out left.Dot);
            right.Line = MakeLine("ToolRayRight", out right.Dot);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void LateUpdate()
        {
            litNow.Clear();
            UpdateHand(true, left);
            UpdateHand(false, right);
            UpdateHighlights();
        }

        private void UpdateHand(bool isLeft, HandGrab h)
        {
            h.Near = null;
            h.Pointed = null;
            float openness;
            bool pinching;
            Vector3 pinch, fist, palmNormal, thumbSide;
            if (Hands == null || !Hands.TryGetGripState(isLeft, out openness, out pinching)
                || !Hands.TryGetHandFrame(isLeft, out pinch, out fist, out palmNormal, out thumbSide))
            {
                h.WasPinching = h.WasFist = false;
                ShowRay(h, false);
                return;
            }
            bool isFist = openness < FistClosedBelow;
            bool pinchStarted = pinching && !h.WasPinching;
            bool fistClosed = isFist && !h.WasFist;
            h.WasPinching = pinching;
            h.WasFist = isFist;

            // A hand holding something (a tool, or sand or water) doesn't pick up another.
            if (Hands.IsHoldingTool(isLeft) || Hands.IsCarryingSand(isLeft))
            {
                ShowRay(h, false);
                return;
            }

            // Up close: the tool whose grip is nearest, for a pinch at the pinch point or a fist round the grip.
            Vector3 fistPoint = fist + palmNormal * 0.025f;
            float nearestGrip;
            HeldTool byPinch = Nearest(pinch, true, 1f, out nearestGrip);
            float unused;
            HeldTool byFist = Nearest(fistPoint, false, 1f, out unused);
            // Light up the tool a pinch would take (a fist's if no pinch reaches), a little before it's in reach.
            float s;
            HeldTool hover = Nearest(pinch, true, HighlightReachScale, out s);
            if (hover == null) hover = Nearest(fistPoint, false, HighlightReachScale, out s);

            if (pinchStarted && byPinch != null)
            {
                byPinch.GrabBy(isLeft, false, Vector3.zero);
                ShowRay(h, false);
                return;
            }
            if (fistClosed && byFist != null)
            {
                byFist.GrabBy(isLeft, false, Vector3.zero);
                ShowRay(h, false);
                return;
            }
            h.Near = byPinch != null ? byPinch : byFist;
            if (hover != null)
            {
                litNow.Add(hover);
                if (h.Near == null) h.Near = hover;
                ShowRay(h, false);
                return;
            }

            // From a distance: the tool nearest the pointer ray.
            if (!RayGrabs || nearestGrip < RayOffWithinMetres || isFist || !Aim(isLeft, h, pinch, palmNormal))
            {
                ShowRay(h, false);
                return;
            }
            litNow.Add(h.Pointed);
            if (pinchStarted)
            {
                HeldTool tool = h.Pointed;
                tool.GrabBy(isLeft, true, h.PointedAt);
                h.Pointed = null;
                ShowRay(h, false);
                return;
            }
            ShowRay(h, true);
        }

        // The free tool whose grip is nearest `point` and within reach (times `reachScale`), by share of its reach.
        private HeldTool Nearest(Vector3 point, bool pinch, float reachScale, out float nearestMetres)
        {
            HeldTool best = null;
            float bestScore = float.MaxValue;
            nearestMetres = float.MaxValue;
            foreach (HeldTool tool in HeldTool.Active)
            {
                if (tool == null || !tool.CanBeGrabbed) continue;
                if (!pinch && !tool.FistGrab) continue;
                float d = tool.GripDistance(point);
                if (d < nearestMetres) nearestMetres = d;
                float reach = (pinch ? Mathf.Max(PinchReach, tool.PinchGrabDistance) : Mathf.Max(FistReach, tool.FistGrabDistance)) * reachScale;
                if (tool is Gardening.GardenPlant) reach = (pinch ? tool.PinchGrabDistance : tool.FistGrabDistance) * reachScale;
                if (d > reach) continue;
                float score = d / reach;
                if (score < bestScore) { bestScore = score; best = tool; }
            }
            return best;
        }

        // Points the hand's ray: the tool nearest it within the cone, unless the settings panel is in front.
        private bool Aim(bool isLeft, HandGrab h, Vector3 pinch, Vector3 palmNormal)
        {
            Vector3 origin, dir;
            if (!PointerRay(isLeft, pinch, out origin, out dir)) return false;
            // Only a hand held up and out with the palm turned away from you points (not one hanging at your side
            // or turned towards you).
            if (Vector3.Dot(palmNormal, dir) < RayPalmFacing) return false;
            Camera head = Camera.main;
            if (head != null && pinch.y < head.transform.position.y - 0.7f) return false;
            HeldTool best = null;
            float bestAngle = RayConeDegrees;
            Vector3 bestPoint = Vector3.zero;
            float bestDistance = 0f;
            foreach (HeldTool tool in HeldTool.Active)
            {
                if (tool == null || !tool.RayGrab || !tool.CanBeGrabbed || tool.GripColliders == null) continue;
                Vector3 centre = tool.transform.position;
                float along = Vector3.Dot(centre - origin, dir);
                if (along <= 0.05f || along > RayMaxMetres) continue;
                Vector3 onRay = origin + dir * along;
                Vector3 grip = tool.ClosestGripPoint(onRay);
                // Then the ray point nearest that grip point, and the grip point nearest that (closer to the ray).
                along = Mathf.Max(0.05f, Vector3.Dot(grip - origin, dir));
                grip = tool.ClosestGripPoint(origin + dir * along);
                Vector3 to = grip - origin;
                float angle = Vector3.Angle(dir, to);
                if (angle >= bestAngle) continue;
                bestAngle = angle;
                best = tool;
                bestPoint = grip;
                bestDistance = to.magnitude;
            }
            if (best == null || PanelInFront(origin, dir, bestDistance)) return false;
            h.Pointed = best;
            h.PointedAt = bestPoint;
            h.RayFrom = pinch;
            return true;
        }

        // The hand's pointer ray (OVRHand's pointer pose, as the panel's ray uses); from the shoulder through the
        // hand if that isn't available.
        private bool PointerRay(bool isLeft, Vector3 pinch, out Vector3 origin, out Vector3 dir)
        {
            origin = pinch;
            dir = Vector3.forward;
            OVRHand hand = isLeft ? Hands.LeftHand : Hands.RightHand;
            if (hand != null && hand.IsPointerPoseValid && hand.PointerPose != null)
            {
                dir = hand.PointerPose.forward;
                return true;
            }
            Camera head = Camera.main;
            if (head == null) return false;
            Vector3 flatRight = Vector3.ProjectOnPlane(head.transform.right, Vector3.up).normalized;
            Vector3 shoulder = head.transform.position + Vector3.down * 0.18f + flatRight * (isLeft ? -0.17f : 0.17f);
            dir = pinch - shoulder;
            if (dir.sqrMagnitude < 1e-4f) return false;
            dir.Normalize();
            return true;
        }

        // A world-space canvas (the settings panel) crossed by the ray before `distance`.
        private bool PanelInFront(Vector3 origin, Vector3 dir, float distance)
        {
            if (Time.time - panelsFoundAt > 2f)
            {
                panelsFoundAt = Time.time;
                panels.Clear();
                foreach (Canvas c in FindObjectsByType<Canvas>(FindObjectsSortMode.None))
                    if (c.isRootCanvas && c.renderMode == RenderMode.WorldSpace) panels.Add(c);
            }
            var corners = new Vector3[4];
            foreach (Canvas c in panels)
            {
                if (c == null || !c.isActiveAndEnabled) continue;
                var rect = c.transform as RectTransform;
                if (rect == null) continue;
                Plane plane = new Plane(rect.forward, rect.position);
                float enter;
                if (!plane.Raycast(new Ray(origin, dir), out enter) || enter >= distance) continue;
                Vector3 local = rect.InverseTransformPoint(origin + dir * enter);
                if (rect.rect.Contains(new Vector2(local.x, local.y))) return true;
            }
            return false;
        }

        // ------ Feedback ------
        private LineRenderer MakeLine(string name, out Transform dot)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var line = go.AddComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.positionCount = 2;
            line.startWidth = 0.003f;
            line.endWidth = 0.0015f;
            line.numCapVertices = 2;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            Shader shader = Shader.Find("Sprites/Default");
            if (shader == null) shader = Shader.Find("UI/Default");
            if (shader == null) shader = Shader.Find("Unlit/Color");
            var material = new Material(shader);
            material.color = RayColour;
            line.sharedMaterial = material;
            line.startColor = RayColour;
            line.endColor = new Color(RayColour.r, RayColour.g, RayColour.b, RayColour.a * 0.6f);
            line.enabled = false;

            GameObject sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sphere.name = name + "Dot";
            Destroy(sphere.GetComponent<Collider>());
            sphere.transform.SetParent(go.transform, false);
            sphere.transform.localScale = Vector3.one * 0.012f;
            var r = sphere.GetComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            sphere.SetActive(false);
            dot = sphere.transform;
            return line;
        }

        private void ShowRay(HandGrab h, bool show)
        {
            if (h.Line == null) return;
            h.Line.enabled = show;
            h.Dot.gameObject.SetActive(show);
            if (!show) return;
            h.Line.SetPosition(0, h.RayFrom);
            h.Line.SetPosition(1, h.PointedAt);
            h.Dot.position = h.PointedAt;
        }

        // Brightens the tools a hand would take (emission added through a property block, so shared materials and
        // other tools are untouched), and puts the others back.
        private void UpdateHighlights()
        {
            foreach (HeldTool tool in lit)
                if (tool != null && !litNow.Contains(tool)) SetLit(tool, false);
            foreach (HeldTool tool in litNow)
                if (tool != null && !lit.Contains(tool)) SetLit(tool, true);
            lit.Clear();
            foreach (HeldTool tool in litNow) lit.Add(tool);
        }

        private void SetLit(HeldTool tool, bool on)
        {
            foreach (Renderer r in tool.GetComponentsInChildren<Renderer>())
            {
                if (r is LineRenderer || r.sharedMaterial == null) continue;
                Material m = r.sharedMaterial;
                bool emits = m.HasProperty(EmissionId) && m.IsKeywordEnabled("_EMISSION");
                if (!emits && !m.HasProperty(ColourId)) continue;
                r.GetPropertyBlock(block);
                if (on)
                {
                    // Emission where the material has it on; otherwise a lighter tint.
                    if (emits)
                    {
                        Color emission;
                        if (!baseEmission.TryGetValue(r, out emission)) baseEmission[r] = emission = m.GetColor(EmissionId);
                        block.SetColor(EmissionId, emission + HighlightColour);
                    }
                    else
                    {
                        Color colour;
                        if (!baseColour.TryGetValue(r, out colour)) baseColour[r] = colour = m.GetColor(ColourId);
                        block.SetColor(ColourId, Color.Lerp(colour, Color.white, 0.3f));
                    }
                }
                else block.Clear();
                r.SetPropertyBlock(block);
            }
        }
    }
}
