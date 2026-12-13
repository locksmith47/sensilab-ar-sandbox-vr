// AntColonyCheck.cs - a driver for AutoCheck runs of Ant Colony mode. NOT part of the project: copy it into the
// checked copy's Assets (e.g. Assets/_AntColonyCheck/AntColonyCheck.cs) and set SANDBOX_ANTCHECK=1, then run
//   autocheck.ps1 -Mode capture -NoEdits -WarmupFrames 2700
// It turns the mode on, logs the colony (ants out, soldiers, food home, nests) and the main-thread cost of the
// simulation and of gathering the draws, adds a spider and a grasshopper next to the ants' trail, shows the scent
// trails, digs up the nest, and saves screenshots (the whole pit, the nest, the food, the spider, the trails and
// the page) to SANDBOX_ANTCHECK_OUT (default: the current folder).
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
using System.IO;
using UnityEngine;

namespace ARSandbox.AntColony
{
    public class AntColonyCheck : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (System.Environment.GetEnvironmentVariable("SANDBOX_ANTCHECK") != "1") return;
            new GameObject("AntColonyCheck").AddComponent<AntColonyCheck>();
        }

        int frame;
        AntColonyMode mode;
        string outDir;
        float maxTick, sumTick, maxBuild, sumBuild;
        int samples;

        void Start()
        {
            outDir = System.Environment.GetEnvironmentVariable("SANDBOX_ANTCHECK_OUT");
            if (string.IsNullOrEmpty(outDir)) outDir = Directory.GetCurrentDirectory();
            Directory.CreateDirectory(outDir);
        }

        void Update()
        {
            frame++;
            if (frame == 10)
            {
                mode = AntColonyMode.Instance != null ? AntColonyMode.Instance : FindFirstObjectByType<AntColonyMode>(FindObjectsInactive.Include);
                if (mode == null) { Debug.LogError("[AntColonyCheck] no AntColonyMode"); return; }
                mode.SetShowScent(false);
                mode.SetWaterLevel(0.25f);
                mode.Open();
                mode.StartCoroutine(Queen());
                Debug.Log("[AntColonyCheck] ant colony on: " + mode.isActiveAndEnabled + "; main-menu button " + FindInactive("AntColonyBtn") + "; page " + FindInactive("AntColonyMenu"));
            }
            if (mode == null || mode.Sim == null) return;
            var sim = mode.Sim;
            if (frame > 120)
            {
                maxTick = Mathf.Max(maxTick, mode.LastTickMs);
                maxBuild = Mathf.Max(maxBuild, mode.LastBuildMs);
                sumTick += mode.LastTickMs;
                sumBuild += mode.LastBuildMs;
                samples++;
            }
            if (frame % 144 == 0) Log();
            if (frame == 100) Shots("a0100_nest", Nest(), 0.2f);
            if (frame == 700) { Shots("a0700", Nest(), 0.35f); Shots("a0700_nest", Nest(), 0.15f); }
            if (frame == 900 && sim.Foragers.Count > 0) Shots("a0900_close", sim.Foragers[sim.Foragers.Count / 2].Pos, 0.07f);
            if (frame == 1000 && sim.Foragers.Count > 0) Shots("a1000_close", sim.Foragers[sim.Foragers.Count - 1].Pos, 0.12f);
            if (frame == 1100) Shots("a1100_food", Food(), 0.3f);
            if (frame == 1140) { Debug.Log("[AntColonyCheck] grew to " + (sim.OutCount + sim.InNestCount) + " ants, " + sim.EggCount + " eggs"); sim.SetPopulation(250, 25); }
            if (frame == 1150)
            {
                // A spider and a grasshopper where the ants walk (between the nest and the food).
                Vector2 a = Nest(), b = Food();
                sim.AddSpider(Vector2.Lerp(a, b, 0.5f) + new Vector2(8, 0));
                sim.AddGrasshopper(Vector2.Lerp(a, b, 0.3f) + new Vector2(-10, 6));
                Debug.Log("[AntColonyCheck] added a spider and a grasshopper");
            }
            if (frame > 1150 && frame % 90 == 0)
                foreach (var o in sim.Others)
                    if (o.Kind == AgentKind.Spider)
                        Debug.Log("[AntColonyCheck] spider " + (sim.Time - o.SpawnTime).ToString("F1") + " s: caught " + o.Kills + ", hp " + o.Health.ToString("F0")
                                  + (o.Alive ? "" : " (dead)") + (o.Meal != null ? ", eating" : sim.Time < o.FleeUntil ? ", running away" : sim.Time < o.HungryAt ? ", not hungry" : ", hungry") + ", walked " + (o.WalkPhase * 0.4f).ToString("F0") + " cm; soldiers out " + sim.FieldSoldiers);
            // Its first meal, and the first time it's driven off.
            if (frame > 1150 && frame < 2056)
                foreach (var o in sim.Others)
                {
                    if (o.Kind != AgentKind.Spider) continue;
                    if (o.Meal != null && !shotMeal) { shotMeal = true; Shots("meal_spider", o.Pos, 0.12f); Debug.Log("[AntColonyCheck] first catch at " + (sim.Time - o.SpawnTime).ToString("F1") + " s"); }
                    if (sim.Time < o.FleeUntil && !shotFlee) { shotFlee = true; Shots("flee_spider", o.Pos, 0.18f); Debug.Log("[AntColonyCheck] first driven off at " + (sim.Time - o.SpawnTime).ToString("F1") + " s"); }
                }
            // A hand on the sand by the ants: workers panic.
            if (frame == 1020) { scared = sim.Foragers.Count > 0 ? sim.Foragers[sim.Foragers.Count / 3].Pos : Nest(); sim.Scare(scared, 14f); }
            if (frame == 1045) Shots("a1045_panic", scared, 0.2f);
            if (frame == 1400) Shots("a1400_spider", SpiderPos(), 0.25f);
            if (frame == 1900) Shots("a1900_spider", SpiderPos(), 0.25f);
            if (frame == 1950) mode.SetShowScent(true);
            if (frame == 2000) { Shots("a2000_scent", Nest(), 0.5f); Overview("a2000_scent"); }
            // The same trails over the contour map, and from low down, where they used to cut into the sand.
            if (frame == 2010) mode.SetNaturalGround(false);
            if (frame == 2030) { Shots("a2030_scent_map", Nest(), 0.5f); mode.SetNaturalGround(true); }
            if (frame == 2050) { mode.SetShowScent(false); Overview("a2050"); Panel("a2050"); }
            // One drop on still water, to see how fast its ring spreads.
            if (frame == 1960)
            {
                deepWater = DeepestWater();
                Vector2 sz = mode.VRCamera.SandpitSizeMetres();
                mode.StirWaterAt(new Vector3(deepWater.x * AntColonySim.UnitMetres - sz.x / 2, 0, deepWater.y * AntColonySim.UnitMetres - sz.y / 2), 0.5f);
            }
            if (frame == 1978 || frame == 1996) Debug.Log("[AntColonyCheck] ring " + ((frame - 1960) / 72f).ToString("F2") + " s after the drop: crest " + (RingRadius(deepWater) * 100).ToString("F1") + " cm out");
            // A hand held over the sand by the nest, 20 cm up: food should drop from it.
            if (frame == 3110)
            {
                var trigger = FindFirstObjectByType<HandSimTrigger>();
                if (trigger == null) Debug.LogError("[AntColonyCheck] no HandSimTrigger");
                else
                {
                    Vector2 at = sim.Queen != null ? sim.Queen.Pos : Nest();
                    Vector2 toMiddle = new Vector2(sim.Width, sim.Height) * 0.5f - at;
                    for (int i = 0; i < 20 && sim.Blocked(at + toMiddle.normalized * 30); i++) toMiddle = Quaternion.Euler(0, 0, 18) * toMiddle;
                    at += toMiddle.normalized * 30;
                    handAt = at;
                    Vector2 sz = mode.VRCamera.SandpitSizeMetres();
                    trigger.DebugPalmWorld = mode.VRCamera.Placement.TransformPoint(new Vector3(at.x * AntColonySim.UnitMetres - sz.x / 2, sim.HeightAt(at) + 0.2f, at.y * AntColonySim.UnitMetres - sz.y / 2));
                    trigger.DebugHover = true;
                    foodsBefore = sim.Foods.Count;
                    Debug.Log("[AntColonyCheck] hand held over " + at + ", blocked " + sim.Blocked(at) + ", foods " + foodsBefore);
                }
            }
            if (frame == 3110 + 78) Shots("a3188_hand", handAt, 0.6f);
            if (frame == 3110 + 330)
            {
                var trigger = FindFirstObjectByType<HandSimTrigger>();
                if (trigger != null) trigger.DebugHover = false;
                Debug.Log("[AntColonyCheck] hand food: mode " + (trigger != null ? trigger.ActiveMode.ToString() : "-") + ", foods " + foodsBefore + " -> " + sim.Foods.Count + "; \"" + mode.Status.Replace("\n", " | ") + "\"");
                Shots("a3440_handfood", handAt, 0.35f);
            }
            // A finger drawn through the deepest water, then a close look at the ripples.
            if (frame >= 2056 && frame < 2086)
            {
                if (frame == 2056) deepWater = DeepestWater();
                Vector2 sz = mode.VRCamera.SandpitSizeMetres();
                float t = (frame - 2056) / 30f;
                Vector2 at = deepWater + new Vector2(Mathf.Lerp(-8f, 8f, t), Mathf.Sin(t * 6f) * 3f);
                mode.StirWaterAt(new Vector3(at.x * AntColonySim.UnitMetres - sz.x / 2, 0, at.y * AntColonySim.UnitMetres - sz.y / 2), 0.25f);
            }
            if (frame >= 2056 && frame <= 2092 && frame % 6 == 0)
                Debug.Log("[AntColonyCheck] ripples frame " + frame + ": active " + mode.Ripples.Active + ", drops " + mode.Ripples.DropsLastFrame + ", grid " + mode.Ripples.Width + "x" + mode.Ripples.Height);
            if (frame == 2072) { Shots("a2072_ripples", deepWater, 0.12f); DumpRipples("a2072_ripplefield"); }
            if (frame == 2092) { Shots("a2092_ripples", deepWater, 0.16f); DumpRipples("a2092_ripplefield"); }
            if (frame == 2100)
            {
                var ds = FindFirstObjectByType<DepthSource>();
                Vector2 n = Nest();
                Vector2 uv = new Vector2(n.x / sim.Width, n.y / sim.Height);
                for (int i = 0; i < 3; i++) ds.ApplyBrush(uv, 0.05f, -0.2f);
                Debug.Log("[AntColonyCheck] dug up the nest at uv " + uv);
            }
            if (frame == 2300) Shots("a2300_dug", sim.Queen != null ? sim.Queen.Pos : Nest(), 0.35f);
            // Every food, and an ant carrying each of the small ones.
            if (frame == 1500)
            {
                Vector2 n = Nest();
                for (int i = 0; i < FoodSource.Types; i++)
                {
                    sim.AddFood(n + new Vector2(-25f + i * 10f, -22f), i);
                    if (FoodSource.IsLarge(i)) sim.AddBerry(n + new Vector2(-25f + i * 10f, -30f), i);
                }
                for (int i = 1, k = 0; i < 4 && k < sim.Foragers.Count; k++)
                {
                    Agent a = sim.Foragers[k];
                    if (!a.Active || a.AttemptingLift || a.HasFood) continue;
                    a.Pos = n + new Vector2(-25f + i * 10f, -32f);
                    a.HasFood = true;
                    a.FoodType = i;
                    i++;
                }
            }
            if (frame == 1503) Shots("a1503_foods", Nest() + new Vector2(0, -26f), 0.28f);
            if (frame == 1900) Shots("a1900_foods", Nest() + new Vector2(0, -22f), 0.28f);
            if (frame == 2640) Panel("a2640");
            if (frame == 2660) PressButtons();
            if (frame == 2940) Panel("a2940_restarted");
            if (frame == 2400) { Vector2 at = sim.Queen != null ? sim.Queen.Pos : Nest(); sim.SetPopulation(sim.MaxForagers, 60); sim.CreateAnts(sim.MaxForagers, at, 0f); Debug.Log("[AntColonyCheck] stress: the whole colony out, by the queen"); }
            if (frame == 2650) { Log(); Overview("a2650"); }
            if (frame == 2700) { sumTick = sumBuild = maxTick = maxBuild = 0; samples = 0; }
            if (frame == 3100) { Log(); Shots("a3100_crowd", sim.Queen != null ? sim.Queen.Pos : Nest(), 0.4f); Overview("a3100"); }
        }

        bool shotMeal, shotFlee;
        Vector2 scared;
        // Presses every button of the page that this mode added, and says what each did.
        void PressButtons()
        {
            AntColonySim sim = mode.Sim;
            var page = FindFirstObjectByType<UI_AntColonyMenu>();
            foreach (var b in page.GetComponentsInChildren<UnityEngine.UI.Button>())
            {
                var label = b.GetComponentInChildren<UnityEngine.UI.Text>();
                string name = label != null ? label.text : b.name;
                if (name == "New Colony") continue;
                int foods = sim.Foods.Count, visitors = sim.Others.Count;
                b.onClick.Invoke();
                Debug.Log("[AntColonyCheck] pressed \"" + name + "\": food to drop " + FoodSource.Names[mode.FoodType] + ", piles " + foods + "->" + sim.Foods.Count
                          + (sim.Foods.Count > foods ? " (" + FoodSource.Names[sim.Foods[sim.Foods.Count - 1].Type] + ")" : "") + ", spiders, grasshoppers and fruit pieces " + visitors + "->" + sim.Others.Count);
            }
            mode.SetFoodType(FoodSource.Blueberries);     // (it's saved)
            mode.NewColonyButton();
            Debug.Log("[AntColonyCheck] New Colony: waiting " + mode.WaitingForQueen + ", " + (sim.OutCount + sim.InNestCount) + " ants, " + sim.Foods.Count + " foods");
            mode.NewColonyButton();
            Debug.Log("[AntColonyCheck] Place Queen for Me: waiting " + mode.WaitingForQueen + ", " + (sim.OutCount + sim.InNestCount) + " ants, " + sim.Foods.Count + " foods");
        }

        // The colony waits for a queen: a hand held over high ground sets her down.
        System.Collections.IEnumerator Queen()
        {
            while (mode.Sim == null || !mode.WaitingForQueen) yield return null;
            for (int i = 0; i < 20; i++) yield return null;
            Panel("waiting");
            var trigger = FindFirstObjectByType<HandSimTrigger>();
            Vector2 at = mode.Sim.HighGround();
            Vector2 size = mode.VRCamera.SandpitSizeMetres();
            trigger.DebugPalmWorld = mode.VRCamera.Placement.TransformPoint(new Vector3(at.x * AntColonySim.UnitMetres - size.x / 2, mode.Sim.HeightAt(at) + 0.2f, at.y * AntColonySim.UnitMetres - size.y / 2));
            trigger.DebugHover = true;
            int waited = 0;
            while (mode.WaitingForQueen && waited < 200) { waited++; yield return null; }
            Debug.Log("[AntColonyCheck] queen set down by hand: " + !mode.WaitingForQueen + " after " + waited + " frames, " + mode.Sim.Foods.Count + " foods");
            trigger.DebugHover = false;
            for (int i = 0; i < 30; i++) yield return null;
            Shots("queen", Nest(), 0.08f);
        }

        Vector2 deepWater, handAt;
        int foodsBefore;

        // Furthest out (metres, along +x) the surface stands off level by a tenth of its most.
        float RingRadius(Vector2 at)
        {
            var src = mode.Ripples.Texture as RenderTexture;
            if (src == null) return 0;
            RenderTexture before = RenderTexture.active;
            RenderTexture.active = src;
            var read = new Texture2D(src.width, src.height, TextureFormat.RGBAFloat, false, true);
            read.ReadPixels(new Rect(0, 0, src.width, src.height), 0, 0);
            RenderTexture.active = before;
            float cell = mode.Ripples.CellMetres, perUnit = AntColonySim.UnitMetres / cell;
            int cx = (int)(at.x * perUnit), cy = (int)(at.y * perUnit), best = 0;
            float most = 0;
            int reach = Mathf.Min(120, src.width - 1 - cx);
            for (int i = 0; i < reach; i++) most = Mathf.Max(most, Mathf.Abs(read.GetPixel(cx + i, cy).r));
            for (int i = 0; i < reach; i++) if (Mathf.Abs(read.GetPixel(cx + i, cy).r) > most * 0.1f) best = i;
            Destroy(read);
            return best * cell;
        }

        void DumpRipples(string name)
        {
            var src = mode.Ripples.Texture as RenderTexture;
            if (src == null) return;
            RenderTexture before = RenderTexture.active;
            RenderTexture.active = src;
            var read = new Texture2D(src.width, src.height, TextureFormat.RGBAFloat, false, true);
            read.ReadPixels(new Rect(0, 0, src.width, src.height), 0, 0);
            RenderTexture.active = before;
            Color[] px = read.GetPixels();
            for (int i = 0; i < px.Length; i++) { float v = 0.5f + px[i].r; px[i] = new Color(v, v, v, 1); }
            var img = new Texture2D(src.width, src.height, TextureFormat.RGBA32, false);
            img.SetPixels(px);
            img.Apply();
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(outDir, name + ".png"), img.EncodeToPNG());
            Destroy(img);
            Destroy(read);
            Texture2D mask = mode.Ripples.WetMask;
            int wetCount = 0;
            foreach (Color c in mask.GetPixels()) if (c.r > 0.5f) wetCount++;
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(outDir, name + "_wet.png"), mask.EncodeToPNG());
            float minV = 0, maxV = 0;
            foreach (Color c in px) { minV = Mathf.Min(minV, c.r - 0.5f); maxV = Mathf.Max(maxV, c.r - 0.5f); }
            Debug.Log("[AntColonyCheck] ripples " + name + ": wet cells " + wetCount + " of " + (mask.width * mask.height) + ", height range " + minV.ToString("F3") + ".." + maxV.ToString("F3"));
        }

        // The lowest point of the pit away from its edges (under the water).
        Vector2 DeepestWater()
        {
            var sim = mode.Sim;
            Vector2 best = new Vector2(sim.Width / 2, sim.Height / 2);
            float lowest = float.MaxValue;
            for (float y = 20; y < sim.Height - 20; y += 2)
                for (float x = 20; x < sim.Width - 20; x += 2)
                {
                    float h = sim.HeightAt(x, y);
                    if (h < lowest) { lowest = h; best = new Vector2(x, y); }
                }
            Debug.Log("[AntColonyCheck] deepest water at " + best + ", " + (sim.WaterHeight - lowest).ToString("F3") + " m deep");
            return best;
        }

        Vector2 Nest()
        {
            var sim = mode.Sim;
            foreach (var n in sim.Nests) return n.Pos;
            return new Vector2(sim.Width / 2, sim.Height / 2);
        }

        Vector2 Food()
        {
            var sim = mode.Sim;
            foreach (var f in sim.Foods) return f.Pos;
            return Nest();
        }

        Vector2 SpiderPos()
        {
            foreach (var o in mode.Sim.Others) if (o.Kind == AgentKind.Spider) return o.Pos;
            return Nest();
        }

        static bool FindInactive(string name)
        {
            foreach (var t in Resources.FindObjectsOfTypeAll<Transform>())
                if (t.name == name && t.gameObject.scene.IsValid()) return true;
            return false;
        }

        void Log()
        {
            var sim = mode.Sim;
            int spiders = 0, hoppers = 0, berries = 0, carried = 0;
            foreach (var o in sim.Others)
            {
                if (o.Kind == AgentKind.Spider) spiders++;
                else if (o.Kind == AgentKind.Grasshopper) hoppers++;
                else berries++;
                if (o.Lifters.Count > 0) carried++;
            }
            int nests = 0, broken = 0;
            foreach (var n in sim.Nests) { if (n.Destroyed) broken++; else nests++; }
            foreach (var o in sim.Others)
                if (o.Kind != AgentKind.Berry)
                    Debug.Log(string.Format("[AntColonyCheck]   {0} at ({1:F1},{2:F1}) dir {3:F0} goal {4:F0} alive {5} hp {6:F0} attacking {7} stop {8} blocked {9} lifters {10}",
                        o.Kind, o.Pos.x, o.Pos.y, o.Dir, o.GoalDir, o.Alive, o.Health, o.Attacking, o.StopTime, sim.Blocked(o.Pos), o.Lifters.Count));
            Debug.Log(string.Format("[AntColonyCheck] frame {0} t={1:F1}s sim t={2:F1}s: {3} ants out ({4} left), {5} soldiers, {6} dead, food home {7}, foods {8}, nests {9} (+{10} broken), queen {11}, spiders {12}, grasshoppers {13}, berries {14}, being carried {15}; water {16:F3} m (range {17:F3}..{18:F3}); tick {19:F2} ms (avg {20:F2}, max {21:F2}), draw build {22:F2} ms (avg {23:F2}, max {24:F2}); \"{25}\"",
                frame, Time.time, sim.Time, sim.FieldForagers, sim.ForagersLeft, sim.FieldSoldiers, sim.Dead.Count, sim.FoodCollected, sim.Foods.Count,
                nests, broken, sim.Queen != null, spiders, hoppers, berries, carried, sim.WaterHeight, sim.LowHeight, sim.HighHeight,
                mode.LastTickMs, samples > 0 ? sumTick / samples : 0, maxTick, mode.LastBuildMs, samples > 0 ? sumBuild / samples : 0, maxBuild,
                mode.Status.Replace("\n", " | ")));
        }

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
            if (cam == null || vr == null || vr.Placement == null) { Debug.LogWarning("[AntColonyCheck] no capture camera"); return; }
            Transform p = vr.Placement;
            Vector2 size = vr.SandpitSizeMetres();
            var sim = mode.Sim;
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
            if (cam == null || canvas == null) { Debug.LogWarning("[AntColonyCheck] no panel canvas found"); return; }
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
            Debug.Log("[AntColonyCheck] saved " + name + ".png");
        }
    }
}
