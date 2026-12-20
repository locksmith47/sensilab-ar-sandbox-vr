// AntDigCheck.cs - a driver for AutoCheck runs that digs an ant nest out. NOT part of the project: copy it into the
// checked copy's Assets (e.g. Assets/_XCheck/AntDigCheck.cs) and set SANDBOX_ANTDIG=1, then run
//   autocheck.ps1 -Mode capture -NoEdits -SetUpVR -WarmupFrames 4300
// A grown colony digs its extra entrances; a spider and a grasshopper are picked on the page and dropped from a hand;
// then the sand is dug away from a room, from the nest's own hill, and from the queen's chamber. Logs what happens and
// saves screenshots to SANDBOX_ANTDIG_OUT (default: the current folder).
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
using System.Collections;
using System.IO;
using UnityEngine;

namespace ARSandbox.AntColony
{
    public class AntDigCheck : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (System.Environment.GetEnvironmentVariable("SANDBOX_ANTDIG") == "1") new GameObject("AntDigCheck").AddComponent<AntDigCheck>();
        }

        AntColonyMode mode;
        AntNestCutaway cut;
        string outDir;
        AntColonySim Sim { get { return mode.Sim; } }

        static void Log(string s) { Debug.Log("[AntDig] frame " + Time.frameCount + ": " + s); }

        IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }

        IEnumerator Start()
        {
            outDir = System.Environment.GetEnvironmentVariable("SANDBOX_ANTDIG_OUT");
            if (string.IsNullOrEmpty(outDir)) outDir = Directory.GetCurrentDirectory();
            Directory.CreateDirectory(outDir);
            yield return Frames(10);
            mode = AntColonyMode.Instance != null ? AntColonyMode.Instance : FindFirstObjectByType<AntColonyMode>(FindObjectsInactive.Include);
            mode.SetShowScent(false);
            mode.SetNaturalGround(true);
            mode.SetWaterLevel(0.15f);
            mode.Open();
            cut = mode.GetComponent<AntNestCutaway>();
            while (mode.Sim == null || !mode.WaitingForQueen) yield return null;
            mode.PlaceQueenForMe();
            cut.Tunnels.DigPerSecond = 5f;
            yield return Frames(100);
            if (Sim.Queen != null) Shots("d0_queen", Sim.Queen.Pos, 0.09f);
            yield return Frames(150);
            Sim.SetPopulation(430, 43);
            yield return Frames(1100);

            // The extra entrances.
            Log(Sim.ForagersLeft + " foragers, " + cut.Tunnels.EntrancesDug + " entrances dug (wants " + cut.Tunnels.EntrancesWanted(Sim.ForagersLeft + Sim.SoldiersLeft) + "), ways in " + Sim.Nests.Count + "; \"" + mode.Status + "\"");
            Overview("d1");
            int k = 0;
            foreach (Nest n in Sim.Nests) if (n.Entrance) { Log("entrance at " + n.Pos + ", " + ((n.Pos - Sim.Nests[0].Pos).magnitude * 0.4f).ToString("F1") + " cm from the nest"); if (k++ < 2) Shots("d1_entrance" + k, n.Pos, 0.18f); }
            Underground();

            yield return Animals();

            // Down to a room off to one side.
            TunnelNetwork net = cut.Tunnels.Networks[0];
            Room room = null;
            foreach (RoomKind kind in new[] { RoomKind.Pantry, RoomKind.Nursery, RoomKind.Rest })
                foreach (Room r in net.Rooms)
                    if (room == null && r.Kind == kind && (cut.Tunnels.ToSim(net.Nodes[r.A].P) - net.Nest.Pos).magnitude > 13f) room = r;
            if (room == null) Log("no room far enough from the nest");
            else
            {
                Vector2 at = cut.Tunnels.ToSim(net.Nodes[room.A].P);
                float y = net.Nodes[room.A].P.y;
                int before = Sim.BurstCount, digs = 0;
                Vector2 beside = at + new Vector2(0f, -5f);     // so the side of the pit cuts through it
                while (Sim.HeightAt(at) > y + 0.002f && digs < 80) { Dig(beside, 0.035f, 0.05f); digs++; yield return Frames(12); if (Sim.BurstCount > before + 8 && digs % 4 == 0 && k < 6) Shots("d2_dig" + k++, at, 0.25f); }
                Log("dug down on a " + room.Kind + " in " + digs + " scoops: thrown out " + (Sim.BurstCount - before) + ", open pieces " + cut.Burrows.Segments + ", things in them " + cut.Burrows.Items);
                yield return Frames(6);
                Shots("d3_room", at, 0.25f); Shots("d3_roomclose", at, 0.1f); State();
                yield return Frames(300);
                Shots("d4_roomlater", at, 0.25f); Shots("d4_roomlaterclose", at, 0.1f); State();
                mode.SetNaturalGround(false);
                yield return Frames(5);
                Shots("d4_map", at, 0.2f);
                mode.SetNaturalGround(true);
            }

            // The hill off the nest.
            Vector2 nest = net.Nest.Pos;
            for (int i = 0; i < 40 && !net.Nest.Razed && !net.Nest.Destroyed; i++) { Dig(nest, 0.03f, 0.03f); yield return Frames(12); }
            Log("dug the hill off: razed " + net.Nest.Razed + ", wrecked " + net.Nest.Destroyed + "; \"" + mode.Status + "\"");
            yield return Frames(15);
            Shots("d5_hilloff", nest, 0.25f); State();
            yield return Frames(850);
            Log("left alone: razed " + net.Nest.Razed + ", moved " + ((net.Nest.Pos - nest).magnitude * 4f).ToString("F0") + " mm");
            Shots("d6_hillagain", net.Nest.Pos, 0.25f); State();

            // And down to the queen.
            Vector2 queen = cut.Tunnels.ToSim(net.Nodes[net.FoundingChamber].P);
            for (int i = 0; i < 120 && !net.Nest.Destroyed; i++) { Dig(queen, 0.04f, 0.05f); yield return Frames(8); if (i % 10 == 9 && i < 40) Shots("d7_down" + i, queen, 0.3f); }
            Log("dug to the queen: wrecked " + net.Nest.Destroyed + "; \"" + mode.Status + "\"");
            yield return Frames(25);
            Shots("d8_wrecked", queen, 0.3f); Shots("d8_wreckedclose", queen, 0.12f); State();
            yield return Frames(80);
            Shots("d8_wrecked2", queen, 0.35f); Overview("d8"); State();
            yield return Frames(500);
            Log("later: \"" + mode.Status + "\""); State();
            Log("finished");
        }

        void State()
        {
            int lost = 0;
            foreach (TunnelAnt a in cut.Tunnels.Ants) if (a.Net.Nodes[a.From].Broken || a.Net.Nodes[a.From].Cut) lost++;
            Log("out " + Sim.OutCount + ", in " + Sim.InNestCount + ", thrown out " + Sim.BurstCount + ", ways in " + Sim.Nests.Count + ", open pieces " + cut.Burrows.Segments + ", things " + cut.Burrows.Items
                + ", tunnel ants " + cut.Tunnels.Ants.Count + " (" + lost + " in dug-away tunnels), queen out " + (Sim.Queen != null) + "; tick " + mode.LastTickMs.ToString("F2") + " ms, build " + mode.LastBuildMs.ToString("F2") + " ms, tunnels " + cut.LastTunnelMs.ToString("F2") + " ms");
        }

        void Dig(Vector2 at, float radiusMetres, float amount)
        {
            var ds = FindFirstObjectByType<DepthSource>();
            Vector2 size = mode.VRCamera.SandpitSizeMetres();
            ds.ApplyBrush(new Vector2(at.x / Sim.Width, at.y / Sim.Height), radiusMetres / size.x, -amount);
        }

        // Picks each animal on the page and holds a hand over the sand.
        IEnumerator Animals()
        {
            var page = FindFirstObjectByType<UI_AntColonyMenu>();
            Panel("d1_food");
            var trigger = FindFirstObjectByType<HandSimTrigger>();
            foreach (string name in new[] { "Spider", "Grasshopper" })
            {
                foreach (var b in page.GetComponentsInChildren<UnityEngine.UI.Button>())
                {
                    var label = b.GetComponentInChildren<UnityEngine.UI.Text>();
                    if (label != null && label.text == name) b.onClick.Invoke();
                }
                yield return Frames(20);
                Panel("d1_" + name);
                Vector2 at;
                Sim.TrySpotByNest(35f, 60f, out at);
                Vector2 size = mode.VRCamera.SandpitSizeMetres();
                int foods = Sim.Foods.Count, others = Sim.Others.Count;
                trigger.DebugPalmWorld = mode.VRCamera.Placement.TransformPoint(new Vector3(at.x * 0.004f - size.x / 2, Sim.HeightAt(at) + 0.2f, at.y * 0.004f - size.y / 2));
                trigger.DebugHover = true;
                Agent dropped = null;
                int waited = 0;
                for (; waited < 700 && dropped == null; waited++)
                {
                    yield return null;
                    foreach (Agent o in Sim.Others) if (o.Kind.ToString() == name) dropped = o;
                }
                Log("hand held over " + at + " with " + name + " picked: " + (dropped == null ? "nothing" : dropped.Kind + " at " + dropped.Pos) + " after " + waited + " frames, piles of food " + foods + " -> " + Sim.Foods.Count + "; \"" + mode.Status + "\"");
                yield return Frames(14);
                Shots("d1_hand" + name, at, 0.5f);
                yield return Frames(60);
                Shots("d1_landed" + name, dropped != null ? dropped.Pos : at, 0.14f);
                trigger.DebugHover = false;
                yield return Frames(30);
            }
            mode.SetFoodType(FoodSource.Blueberries);
        }

        void Underground() { Log("underground: " + cut.Tunnels.Networks[0].Nodes.Count + " pieces, " + cut.Tunnels.Networks[0].Rooms.Count + " rooms"); }

        Camera Cam()
        {
            var camGo = GameObject.Find("AutoCheck Camera");
            return camGo != null ? camGo.GetComponent<Camera>() : null;
        }

        // Close-ups around a sim position: from the front at 35 degrees and from above.
        void Shots(string prefix, Vector2 simPos, float dist)
        {
            var cam = Cam();
            var vr = mode.VRCamera;
            if (cam == null || vr == null || vr.Placement == null) { Debug.LogWarning("[AntDig] no capture camera"); return; }
            Transform p = vr.Placement;
            Vector2 size = vr.SandpitSizeMetres();
            var sim = Sim;
            Vector3 local = new Vector3(simPos.x * AntColonySim.UnitMetres - size.x / 2, sim.HeightAt(simPos), simPos.y * AntColonySim.UnitMetres - size.y / 2);
            Vector3 c = p.TransformPoint(local);
            Vector3 up = p.up, fwd = p.forward;
            bool wasOrtho = cam.orthographic;
            float fov = cam.fieldOfView;
            cam.orthographic = false;
            cam.fieldOfView = 40f;
            Shot(cam, prefix + "_front", c + (-fwd * Mathf.Cos(40 * Mathf.Deg2Rad) + up * Mathf.Sin(40 * Mathf.Deg2Rad)) * dist, c, up);
            Shot(cam, prefix + "_above", c + up * dist - fwd * 0.05f, c, fwd);
            cam.orthographic = wasOrtho;
            cam.fieldOfView = fov;
        }

        // The whole pit from where someone would stand, and from straight above.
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
            Shot(cam, prefix + "_top", p.TransformPoint(new Vector3(0, 1.05f, -0.01f)), c, p.forward);
            cam.orthographic = wasOrtho;
            cam.fieldOfView = fov;
        }

        void Panel(string prefix)
        {
            var cam = Cam();
            var menus = FindFirstObjectByType<UI_MenuManager>();
            Canvas canvas = menus != null ? menus.GetComponentInParent<Canvas>() : null;
            if (cam == null || canvas == null) { Debug.LogWarning("[AntDig] no panel canvas found"); return; }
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
            Debug.Log("[AntDig] saved " + name + ".png");
        }
    }
}
