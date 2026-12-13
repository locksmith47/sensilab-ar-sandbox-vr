// AntCutawayCheck.cs - a driver for AutoCheck runs of the ant nest cutaway. NOT part of the project: copy it into
// the checked copy's Assets (e.g. Assets/_AntCutawayCheck/AntCutawayCheck.cs) and set SANDBOX_CUTCHECK=1, then run
//   autocheck.ps1 -Mode capture -NoEdits -SetUpVR -WarmupFrames 3900
// (-SetUpVR: the committed scene has no bucket, and the cutaway frame is a copy of it.) It turns Ant Colony mode
// on, lets the colony dig for a while, logs the tunnels (nests, nodes, chambers, ants at home and in the tunnels,
// costs), then stands the cutaway frame in the sand next to the nest and saves screenshots of the cut from the
// open side, close up, from where you'd stand, and from the other side (the cut should flip), plus the shelf and
// the panel. Then it digs the sand down onto a tunnel away from the nest and checks a new hole opens there, and
// that the foragers can use it. Screenshots go to SANDBOX_CUTCHECK_OUT (default: the current folder).
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
using System.IO;
using UnityEngine;

namespace ARSandbox.AntColony
{
    public class AntCutawayCheck : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (System.Environment.GetEnvironmentVariable("SANDBOX_CUTCHECK") != "1") return;
            new GameObject("AntCutawayCheck").AddComponent<AntCutawayCheck>();
        }

        int frame;
        AntColonyMode mode;
        AntNestCutaway cut;
        string outDir;
        float maxTunnel, maxCut, sumTunnel, sumCut;
        int samples;
        Vector2 digAt;
        Vector3 digNode;
        int holesBefore, digTries;
        bool digging, queenPlaced;
        // SANDBOX_CUTCHECK_LONG=1: a grown nest instead of the usual checks. Feeds the colony (food close to the nest
        // every few seconds) and takes pictures through the nest at the end (run with -WarmupFrames 15000).
        readonly bool longRun = System.Environment.GetEnvironmentVariable("SANDBOX_CUTCHECK_LONG") == "1";
        int lookAgainAt = -1;

        void Start()
        {
            outDir = System.Environment.GetEnvironmentVariable("SANDBOX_CUTCHECK_OUT");
            if (string.IsNullOrEmpty(outDir)) outDir = Directory.GetCurrentDirectory();
            Directory.CreateDirectory(outDir);
        }

        void Update()
        {
            frame++;
            if (frame == 10)
            {
                mode = AntColonyMode.Instance != null ? AntColonyMode.Instance : FindFirstObjectByType<AntColonyMode>(FindObjectsInactive.Include);
                if (mode == null) { Debug.LogError("[CutCheck] no AntColonyMode"); return; }
                mode.SetShowScent(false);
                mode.SetWaterLevel(0.15f);
                mode.Open();
                cut = mode.GetComponent<AntNestCutaway>();
                Debug.Log("[CutCheck] ant colony on: " + mode.isActiveAndEnabled + "; cutaway " + (cut != null) + "; frame tool " + (cut != null && cut.Tool != null));
            }
            if (mode == null || mode.Sim == null || cut == null) return;
            var sim = mode.Sim;
            // The colony waits for a queen to be set down: put her on the high ground.
            if (!queenPlaced && sim.HeightsReady && frame > 20) { queenPlaced = true; mode.PlaceQueenForMe(); Debug.Log("[CutCheck] queen placed at frame " + frame); }
            // The frame turns on the frame after it's placed: look from its front again once it has.
            if (frame == lookAgainAt) LookFrom(false);
            if (frame > 200)
            {
                maxTunnel = Mathf.Max(maxTunnel, cut.LastTunnelMs);
                maxCut = Mathf.Max(maxCut, cut.LastCutMs);
                sumTunnel += cut.LastTunnelMs;
                sumCut += cut.LastCutMs;
                samples++;
            }
            if (frame % 360 == 0) Log();
            if (longRun) { LongRun(); return; }
            if (frame == 400) { Overview("c0400"); Shelf("c0400"); }
            if (cut.Tool == null) { if (frame == 400) Debug.LogError("[CutCheck] no cutaway frame (no bucket in the scene? run with -SetUpVR)"); return; }

            // Stand the frame through the founding chamber, side on to the near edge, and look from the near side.
            if (frame == 1500) PlaceThroughChamber();
            if (frame == 1510) { CutShots("c1510"); Log(); }
            if (frame == 1700) { CutShots("c1700"); Overview("c1700"); Panel("c1700"); }
            // From the far side: the open side should follow.
            if (frame == 1800) LookFrom(true);
            if (frame == 1810) { CutShots("c1810_far", true); Log(); LookFrom(false); }
            // Turned 90 degrees, through the chamber again.
            if (frame == 1900) PlaceThroughChamber(90f);
            if (frame == 1910) CutShots("c1910_turned");

            // Held: a portal. Hold it over the nest, tilted, and look through it.
            if (frame == 2000) { cut.Tool.DebugPickUp(false); HoldPortal(0.12f, 0.3f); }
            if (frame == 2003) { Debug.Log("[CutCheck] held over the nest: portal " + cut.Portaling + ", cutting " + cut.Cutting); PortalShots("c2003_portal", 0.12f, 0.3f); Log(); }
            if (frame == 2006) HoldPortal(0.07f, 0.22f);
            if (frame == 2009) PortalShots("c2009_portalclose", 0.07f, 0.22f);
            if (frame == 2012) HoldPortal(0.12f, 0.3f, 70f);
            if (frame == 2015) PortalShots("c2015_portalside", 0.12f, 0.3f, 70f);
            // Let go in the air: it stays there, still a portal.
            if (frame == 2020) cut.Tool.DebugLetGo();
            if (frame == 2024) { Debug.Log("[CutCheck] let go in the air: floating " + cut.Tool.Floating + ", placed " + cut.Tool.Placed + ", portal " + cut.Portaling); PortalShots("c2024_portalleft", 0.12f, 0.3f, 70f); }
            if (frame == 2026) AntNestCutaway.ViewFromOverride = null;
            if (frame == 2030) Debug.Log("[CutCheck] after letting go: placed " + cut.Tool.Placed + ", cutting " + cut.Cutting);

            // Dig down onto a tunnel away from the nest: a hole should open there.
            if (frame == 2090) cut.Tool.ResetPlace();   // out of the way of the hole pictures
            if (frame == 2100) StartDig();
            if (digging && frame > 2100 && frame % 15 == 0) DigStep();
            if (frame == 2900) { Log(); HoleShots("c2900_hole"); }
            if (frame == 3400) { Log(); HoleShots("c3400_hole"); LogHoleUse(); }
            if (frame == 3420) PlaceThroughChamber();
            if (frame == 3430) { CutShots("c3430"); Overview("c3430"); }
            // Through the nursery and the pantry.
            if (frame == 3600) PlaceThroughRoom(RoomKind.Nursery);
            if (frame == 3610) CutShots("c3610_nursery");
            if (frame == 3700) PlaceThroughRoom(RoomKind.Pantry);
            if (frame == 3710) CutShots("c3710_pantry");
            if (frame == 3800)
            {
                cut.Tool.ResetPlace();
                Debug.Log("[CutCheck] frame back to the shelf: cutting " + cut.Cutting);
            }
            if (frame == 3810) { Overview("c3810_reset"); Log(); }
        }

        void LongRun()
        {
            var sim = mode.Sim;
            if (frame > 100 && frame < 13000 && frame % 300 == 0 && sim.Foods.Count < 6 && sim.Nests.Count > 0)
            {
                Vector2 nest = sim.Nests[0].Pos;
                for (int i = 0; i < 20; i++)
                {
                    Vector2 p = nest + Random.insideUnitCircle.normalized * Random.Range(18f, 35f);
                    if (p.x < 10 || p.y < 10 || p.x > sim.Width - 10 || p.y > sim.Height - 10 || sim.Blocked(p)) continue;
                    sim.AddFood(p, Random.Range(0, FoodSource.Types));
                    break;
                }
            }
            if (frame == 13400) { cut.Tool.DebugPickUp(false); HoldPortal(0.13f, 0.32f); }
            if (frame == 13403) { PortalShots("L13403_portal", 0.13f, 0.32f); Log(); }
            if (frame == 13406) HoldPortal(0.13f, 0.32f, 120f);
            if (frame == 13409) PortalShots("L13409_portalturned", 0.13f, 0.32f, 120f);
            if (frame == 13420) { cut.Tool.DebugLetGo(); AntNestCutaway.ViewFromOverride = null; }
            if (frame == 13500) PlaceThroughChamber();
            if (frame == 13510) { CutShots("L13510_queen"); Overview("L13510"); Log(); }
            if (frame == 13600) PlaceThroughChamber(90f);
            if (frame == 13610) CutShots("L13610_queen_turned");
            if (frame == 13700) PlaceThroughRoom(RoomKind.Nursery);
            if (frame == 13710) CutShots("L13710_nursery");
            if (frame == 13800) PlaceThroughRoom(RoomKind.Pantry);
            if (frame == 13810) CutShots("L13810_pantry");
            // Across the middle of the whole nest, and further out.
            if (frame == 13900) PlaceAcrossNest(0f, 0f);
            if (frame == 13910) CutShots("L13910_across");
            if (frame == 14000) PlaceAcrossNest(90f, 0f);
            if (frame == 14010) CutShots("L14010_across_turned");
            if (frame == 14100) PlaceAcrossNest(0f, 0.05f);
            if (frame == 14110) { CutShots("L14110_further"); Log(); }
        }

        // Through the middle of all the tunnels, offset `along` metres (towards the viewer's side).
        void PlaceAcrossNest(float yaw, float offset)
        {
            var net = Network();
            if (net == null) return;
            Vector3 mid = Vector3.zero;
            foreach (var node in net.Nodes) mid += node.P;
            mid /= net.Nodes.Count;
            Vector3 normal = Quaternion.Euler(0, yaw, 0) * Vector3.back;
            Vector3 at = mid + normal * offset;
            cut.Tool.PlaceAt(new Vector3(at.x, at.z, yaw));
            lookAgainAt = frame + 3;
            Debug.Log("[CutCheck] frame across the nest at (" + at.x.ToString("F3") + ", " + at.z.ToString("F3") + ") yaw " + yaw);
        }

        // ------ Placing the frame ------
        TunnelNetwork Network()
        {
            foreach (var n in cut.Tunnels.Networks) return n;
            return null;
        }

        Vector3 ChamberLocal()
        {
            var net = Network();
            if (net == null || net.FoundingChamber < 0) return Vector3.zero;
            return Vector3.Lerp(net.Nodes[net.FoundingChamber].P, net.Nodes[net.FoundingChamber + 1].P, 0.5f);
        }

        void PlaceThroughChamber(float yaw = 0f)
        {
            Vector3 c = ChamberLocal();
            // A little behind the chamber's middle, so the cut goes through it.
            Vector3 normal = Quaternion.Euler(0, yaw, 0) * Vector3.back;
            Vector3 at = c - normal * 0.002f;
            cut.Tool.PlaceAt(new Vector3(at.x, at.z, yaw));
            lookAgainAt = frame + 3;
            Debug.Log("[CutCheck] frame placed at (" + at.x.ToString("F3") + ", " + at.z.ToString("F3") + ") yaw " + yaw + " through the founding chamber at height " + c.y.ToString("F3"));
        }

        // The portal: the frame held `up` metres over the queen's chamber, the eye `back` metres further out along
        // the line of sight from the side `yaw` degrees round, looking down through it at the chamber.
        Vector3 PortalEye(float up, float back, float yaw, out Vector3 target, out Vector3 window)
        {
            Transform p = mode.VRCamera.Placement;
            target = p.TransformPoint(ChamberLocal());
            Vector3 outward = p.TransformDirection(Quaternion.Euler(0, yaw, 0) * new Vector3(0f, 0f, -1f));
            Vector3 dir = (outward * 0.8f + p.up).normalized;
            window = target + dir * (up / Mathf.Max(0.2f, Vector3.Dot(dir, p.up)));
            return window + dir * back;
        }

        void HoldPortal(float up, float back, float yaw = 0f)
        {
            Vector3 target, window;
            Vector3 eye = PortalEye(up, back, yaw, out target, out window);
            Transform tool = cut.Tool.transform;
            tool.position = window;
            tool.rotation = Quaternion.LookRotation((target - eye).normalized, mode.VRCamera.Placement.up);
            AntNestCutaway.ViewFromOverride = eye;
        }

        void PortalShots(string prefix, float up, float back, float yaw = 0f)
        {
            var cam = Cam();
            if (cam == null) return;
            Vector3 target, window;
            Vector3 eye = PortalEye(up, back, yaw, out target, out window);
            Transform p = mode.VRCamera.Placement;
            float fov = cam.fieldOfView;
            bool ortho = cam.orthographic;
            cam.orthographic = false;
            cam.fieldOfView = 50f;
            Shot(cam, prefix, eye, target, p.up);
            // From a little to one side and further back, to see the frame in the hand and the sand around it.
            Shot(cam, prefix + "_wide", eye + (eye - target).normalized * 0.15f + p.TransformDirection(Vector3.right) * 0.05f, target, p.up);
            cam.fieldOfView = fov;
            cam.orthographic = ortho;
        }

        // Look (for the open side) from in front of the frame (or behind it).
        void LookFrom(bool far)
        {
            Transform t = cut.Tool.transform;
            Vector3 front = -t.forward;   // the frame's local -Z
            AntNestCutaway.ViewFromOverride = t.position + (far ? -front : front) * 0.6f + mode.VRCamera.Placement.up * 0.4f;
        }

        void PlaceThroughRoom(RoomKind kind)
        {
            var net = Network();
            if (net == null) return;
            foreach (var room in net.Rooms)
            {
                if (room.Kind != kind) continue;
                Vector3 c = Vector3.Lerp(net.Nodes[room.A].P, net.Nodes[room.B].P, 0.5f);
                Vector3 axis = net.Nodes[room.B].P - net.Nodes[room.A].P;
                // The frame along the room, so the cut runs down its length.
                float yaw = -Mathf.Atan2(axis.z, axis.x) * Mathf.Rad2Deg;
                cut.Tool.PlaceAt(new Vector3(c.x, c.z, yaw));
                lookAgainAt = frame + 3;
                Debug.Log("[CutCheck] frame placed through the " + kind + " at (" + c.x.ToString("F3") + ", " + c.z.ToString("F3") + ")");
                return;
            }
            Debug.LogWarning("[CutCheck] no " + kind + " room yet");
        }

        // ------ Digging ------
        void StartDig()
        {
            var net = Network();
            if (net == null) { Debug.LogWarning("[CutCheck] no tunnels to dig to"); return; }
            // The node furthest from the nest that is still whole, not too deep.
            float best = 0;
            Vector3 nest = cut.Tunnels.ToLocal(net.Nest.Pos, 0);
            foreach (var node in net.Nodes)
            {
                if (node.Broken || node.Chamber) continue;
                float surface = sim().HeightAt(cut.Tunnels.ToSim(node.P));
                if (surface - node.P.y > 0.04f) continue;
                float d = new Vector2(node.P.x - nest.x, node.P.z - nest.z).magnitude;
                if (d > best) { best = d; digNode = node.P; }
            }
            if (best <= 0) { Debug.LogWarning("[CutCheck] no tunnel node to dig to"); return; }
            digAt = cut.Tunnels.ToSim(digNode);
            holesBefore = cut.Tunnels.HolesOpened;
            digging = true;
            Debug.Log("[CutCheck] digging down to a tunnel " + (best * 100).ToString("F1") + " cm from the nest, at height " + digNode.y.ToString("F3") + " under " + (sim().HeightAt(digAt) - digNode.y).ToString("F3") + " m of sand");
        }

        AntColonySim sim() { return mode.Sim; }

        void DigStep()
        {
            var s = sim();
            float surface = s.HeightAt(digAt);
            if (cut.Tunnels.HolesOpened > holesBefore || digTries > 40)
            {
                digging = false;
                Debug.Log("[CutCheck] dug " + digTries + " times: surface " + surface.ToString("F3") + " vs tunnel " + digNode.y.ToString("F3") + "; holes opened " + holesBefore + " -> " + cut.Tunnels.HolesOpened + ", nests now " + s.Nests.Count);
                return;
            }
            if (surface < digNode.y + 0.002f) return;   // waiting for the hole check
            var ds = FindFirstObjectByType<DepthSource>();
            ds.ApplyBrush(new Vector2(digAt.x / s.Width, digAt.y / s.Height), 0.02f, -0.03f);
            digTries++;
        }

        void LogHoleUse()
        {
            var s = sim();
            int nearHoles = 0;
            foreach (var net in cut.Tunnels.Networks)
                foreach (var h in net.Holes)
                    foreach (var a in s.Foragers)
                        if ((a.Pos - h.Pos).sqrMagnitude < 15f * 15f) nearHoles++;
            Debug.Log("[CutCheck] foragers within 6 cm of an opened hole: " + nearHoles);
        }

        // ------ Logging ------
        void Log()
        {
            var t = cut.Tunnels;
            int nodes = 0, chambers = 0, broken = 0, holes = 0;
            float deepest = 0;
            foreach (var n in t.Networks)
            {
                holes += n.Holes.Count;
                foreach (var node in n.Nodes)
                {
                    nodes++;
                    if (node.Chamber) chambers++;
                    if (node.Broken) broken++;
                    deepest = Mathf.Max(deepest, n.SurfaceAtNest - node.P.y);
                }
            }
            var sim = mode.Sim;
            string rooms = "";
            foreach (var n in t.Networks) foreach (var r in n.Rooms) rooms += r.Kind + " ";
            Debug.Log("[CutCheck] rooms: " + rooms + "; eggs " + sim.EggCount + ", food store " + sim.FoodStore.ToString("F1") + ", stored " + sim.Stored.Count + "; queen out " + (sim.Queen != null) + "; colony " + sim.InNestCount + " in, " + sim.OutCount + " out");
            Debug.Log(string.Format("[CutCheck] frame {0} sim t={1:F1}s: {2} networks, {3} nodes ({4} chamber nodes, {5} dug away), deepest {6:F1} cm, holes {7} (opened {8}); at home {9}, in tunnels {10}; ants out {11}; nests in sim {12}; cutting {13}, segments shown {14}, ants shown {15}; tunnel ms {16:F3} (avg {17:F3}, max {18:F3}), cut ms {19:F3} (avg {20:F3}, max {21:F3}); sim tick {22:F2} ms",
                frame, sim.Time, t.Networks.Count, nodes, chambers, broken, deepest * 100, holes, t.HolesOpened, t.AntsAtHome, t.Ants.Count, sim.FieldForagers, sim.Nests.Count,
                cut.Cutting, cut.SegmentsShown, cut.AntsShown, cut.LastTunnelMs, samples > 0 ? sumTunnel / samples : 0, maxTunnel, cut.LastCutMs, samples > 0 ? sumCut / samples : 0, maxCut, mode.LastTickMs));
        }

        // ------ Pictures ------
        Camera Cam()
        {
            var camGo = GameObject.Find("AutoCheck Camera");
            return camGo != null ? camGo.GetComponent<Camera>() : null;
        }

        void CutShots(string prefix, bool far = false)
        {
            var cam = Cam();
            if (cam == null) { Debug.LogWarning("[CutCheck] no capture camera"); return; }
            Transform t = cut.Tool.transform;
            Transform p = mode.VRCamera.Placement;
            Vector3 front = (far ? t.forward : -t.forward);
            Vector3 foot = cut.Tool.FootWorld + p.up * 0.035f;
            float fov = cam.fieldOfView;
            bool ortho = cam.orthographic;
            cam.orthographic = false;
            cam.fieldOfView = 40f;
            Shot(cam, prefix + "_cut", foot + front * 0.32f + p.up * 0.22f, foot, p.up);
            Shot(cam, prefix + "_cutclose", foot + front * 0.16f + p.up * 0.07f, foot, p.up);
            Shot(cam, prefix + "_cutangle", foot + (front + t.right * 0.7f).normalized * 0.3f + p.up * 0.25f, foot, p.up);
            cam.fieldOfView = fov;
            cam.orthographic = ortho;
        }

        void HoleShots(string prefix)
        {
            var cam = Cam();
            if (cam == null) return;
            Transform p = mode.VRCamera.Placement;
            Vector3 at = p.TransformPoint(cut.Tunnels.ToLocal(digAt, sim().HeightAt(digAt)));
            float fov = cam.fieldOfView;
            bool ortho = cam.orthographic;
            cam.orthographic = false;
            cam.fieldOfView = 40f;
            Shot(cam, prefix + "_front", at - p.forward * 0.18f + p.up * 0.16f, at, p.up);
            Shot(cam, prefix + "_above", at + p.up * 0.25f - p.forward * 0.03f, at, p.forward);
            cam.fieldOfView = fov;
            cam.orthographic = ortho;
        }

        void Overview(string prefix)
        {
            var cam = Cam();
            var vr = mode.VRCamera;
            if (cam == null || vr == null || vr.Placement == null) return;
            Transform p = vr.Placement;
            Vector2 size = vr.SandpitSizeMetres();
            bool wasOrtho = cam.orthographic;
            float fov = cam.fieldOfView;
            cam.orthographic = false;
            cam.fieldOfView = 60f;
            Vector3 c = p.TransformPoint(new Vector3(0, 0.03f, 0));
            Shot(cam, prefix + "_standing", p.TransformPoint(new Vector3(0, 0.75f, -size.y * 0.5f - 0.4f)), c, p.up);
            cam.orthographic = wasOrtho;
            cam.fieldOfView = fov;
        }

        void Shelf(string prefix)
        {
            var cam = Cam();
            var shelf = FindFirstObjectByType<ToolShelf>();
            if (cam == null || shelf == null) return;
            Transform p = mode.VRCamera.Placement;
            Vector3 c = shelf.transform.TransformPoint(shelf.ShelfCentreLocal);
            float fov = cam.fieldOfView;
            cam.fieldOfView = 55f;
            Shot(cam, prefix + "_shelf", c + p.right * 0.7f + p.up * 0.45f, c + p.up * 0.08f, p.up);
            cam.fieldOfView = fov;
        }

        void Panel(string prefix)
        {
            var cam = Cam();
            var menus = FindFirstObjectByType<UI_MenuManager>();
            Canvas canvas = menus != null ? menus.GetComponentInParent<Canvas>() : null;
            if (cam == null || canvas == null) { Debug.LogWarning("[CutCheck] no panel canvas found"); return; }
            canvas = canvas.rootCanvas;
            Transform t = canvas.transform;
            Vector3[] corners = new Vector3[4];
            ((RectTransform)t).GetWorldCorners(corners);
            Vector3 mid = (corners[0] + corners[2]) * 0.5f;
            float height = Vector3.Distance(corners[0], corners[1]);
            float dist = height * 0.5f / Mathf.Tan(22.5f * Mathf.Deg2Rad) * 1.15f;
            bool wasOrtho = cam.orthographic;
            float fov = cam.fieldOfView;
            cam.orthographic = false;
            cam.fieldOfView = 45f;
            Shot(cam, prefix + "_panel", mid - t.forward * dist, mid, t.up);
            cam.orthographic = wasOrtho;
            cam.fieldOfView = fov;
        }

        void Shot(Camera cam, string name, Vector3 pos, Vector3 target, Vector3 up)
        {
            cam.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(target - pos, up));
            const int w = 1280, h = 800;
            var rt = RenderTexture.GetTemporary(w, h, 24, RenderTextureFormat.ARGB32);
            rt.antiAliasing = 4;
            var old = cam.targetTexture;
            var oldEye = cam.stereoTargetEye;
            cam.stereoTargetEye = StereoTargetEyeMask.None;
            cam.targetTexture = rt;
            cam.Render();
            cam.targetTexture = old;
            cam.stereoTargetEye = oldEye;
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            File.WriteAllBytes(Path.Combine(outDir, name + ".png"), tex.EncodeToPNG());
            Destroy(tex);
            Debug.Log("[CutCheck] saved " + name + ".png");
        }
    }
}
