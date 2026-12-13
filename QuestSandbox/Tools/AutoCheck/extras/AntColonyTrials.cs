// AntColonyTrials.cs - a driver for AutoCheck runs that balances Ant Colony mode's spider. NOT part of the project:
// copy it into the checked copy's Assets (e.g. Assets/_XCheck/AntColonyTrials.cs), set SANDBOX_ANTTRIALS=1, and run
//   autocheck.ps1 -Mode capture -NoEdits -WarmupFrames 600
// For each group of settings it runs colonies on the sand in the pit at full speed (no drawing), drops a spider near
// the ants' trail in each once 150 or so are out, and logs how two minutes of it goes.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
using System.Collections;
using UnityEngine;

namespace ARSandbox.AntColony
{
    public class AntColonyTrials : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (System.Environment.GetEnvironmentVariable("SANDBOX_ANTTRIALS") == "1") new GameObject("AntColonyTrials").AddComponent<AntColonyTrials>();
        }

        IEnumerator Start()
        {
            for (int i = 0; i < 30; i++) yield return null;
            // health, flees from, flee speed, shaken, soldier bite, notice, lose
            yield return Trial("grown colony", s => { s.StartForagers = 400; s.StartSoldiers = 40; });
            yield return Trial("young colony", s => { s.StartForagers = 60; s.StartSoldiers = 6; });
            yield return Grow("fed", 3);
            yield return Grow("only the first two piles", 0);
            yield return FirstMinute();
            yield return CarryHome("young colonies, 2 blueberry piles", 0, 2, 120f);
            yield return CarryHome("grown colonies, 4 blueberry piles and sugar", 300, 4, 180f);
            yield return LongTrails();
            Debug.Log("[AntColonyTrials] finished");
        }

        // When new colonies, placed anywhere a queen can go, bring home their first food, and how much in the first minute.
        IEnumerator FirstMinute()
        {
            var vr = FindFirstObjectByType<SandboxVRCamera>();
            var firsts = new System.Collections.Generic.List<float>();
            var inMinute = new System.Collections.Generic.List<int>();
            for (int k = 0; k < 40; k++)
            {
                Random.InitState(500 + k);
                var sim = new AntColonySim(vr.SandpitSizeMetres());
                sim.RefreshHeights(vr.Sandbox.DepthSource, vr.HeightToMetres(1f), 0);
                sim.Freeze();
                sim.SetWaterLevel(0.25f);
                sim.Reset();
                Vector2 at = sim.HighGround();
                for (int i = 0; i < 200 && k > 0; i++)
                {
                    at = new Vector2(Random.Range(0f, sim.Width), Random.Range(0f, sim.Height));
                    if (sim.CanNestAt(at)) break;
                }
                sim.PlaceQueen(at);
                AntColonyMode.FirstFood(sim, FoodSource.Blueberries);
                float first = -1;
                for (int t = 1; t <= 3000; t++)
                {
                    sim.Tick();
                    if (first < 0 && sim.FoodCollected > 0) first = t * AntColonySim.TickSeconds;
                }
                firsts.Add(first < 0 ? 999 : first);
                if (sim.FoodCollected < 3)
                {
                    Vector2 spot;
                    string foods = "";
                    foreach (FoodSource f in sim.Foods) foods += " " + (f.Pos - at).magnitude.ToString("0") + " away (" + f.Left + " left)";
                    Debug.Log("[AntColonyTrials] slow start " + k + " at " + at + ": " + sim.OutCount + " out, " + sim.Dead.Count + " dead, nests " + sim.Nests.Count + ", room by the nest " + sim.TrySpotByNest(18f, 30f, out spot) + ", food" + foods);
                }
                inMinute.Add(sim.FoodCollected);
                sim.Scent.Release();
                if (k % 5 == 4) yield return null;
            }
            firsts.Sort();
            inMinute.Sort();
            Debug.Log("[AntColonyTrials] first minute, 40 colonies: first food home (s, 999 = none) " + string.Join(" ", firsts.ConvertAll(f => f.ToString("0"))) + " | brought home in the minute " + string.Join(" ", inMinute));
        }

        // Young colonies with nothing but blueberries: how straight the pieces go home, once enough ants have one.
        class Trip { public Vector2 From, Last; public float Start, Moved, End = -1; }

        IEnumerator CarryHome(string name, int ants, int piles, float length)
        {
            var vr = FindFirstObjectByType<SandboxVRCamera>();
            var ratios = new System.Collections.Generic.List<float>();
            var seconds = new System.Collections.Generic.List<float>();
            int trips = 0, home = 0, lost = 0;
            for (int k = 0; k < 40; k++)
            {
                Random.InitState(900 + k);
                var sim = new AntColonySim(vr.SandpitSizeMetres());
                sim.RefreshHeights(vr.Sandbox.DepthSource, vr.HeightToMetres(1f), 0);
                sim.Freeze();
                sim.SetWaterLevel(0.25f);
                sim.Reset();
                Vector2 at = sim.HighGround();
                for (int i = 0; i < 200 && k > 0; i++)
                {
                    at = new Vector2(Random.Range(0f, sim.Width), Random.Range(0f, sim.Height));
                    if (sim.CanNestAt(at)) break;
                }
                sim.PlaceQueen(at);
                Vector2 spot;
                if (ants > 0) sim.SetPopulation(ants, ants / 10);
                for (int i = 0; i < piles; i++) if (sim.TrySpotByNest(25f, 45f, out spot)) sim.AddFood(spot, FoodSource.Blueberries);
                if (ants > 0 && sim.TrySpotByNest(25f, 45f, out spot)) sim.AddFood(spot, FoodSource.Sugar);
                var all = new System.Collections.Generic.Dictionary<Agent, Trip>();
                for (int t = 1; t <= length * 50; t++)
                {
                    sim.Tick();
                    foreach (Agent b in sim.Others)
                    {
                        if (b.Kind != AgentKind.Berry) continue;
                        Trip trip;
                        if (!all.TryGetValue(b, out trip))
                        {
                            if (b.WeightSupported < b.Weight) continue;
                            all[b] = trip = new Trip { From = b.Pos, Last = b.Pos, Start = sim.Time };
                        }
                        if (trip.End >= 0) continue;
                        trip.Moved += (b.Pos - trip.Last).magnitude;
                        trip.Last = b.Pos;
                        if (b.LiftedToDestination) trip.End = sim.Time;
                    }
                }
                foreach (Trip trip in all.Values)
                {
                    if (trip.End < 0 && sim.Time - trip.Start < 40f) continue;     // only just set off
                    trips++;
                    if (trip.End < 0) { lost++; continue; }
                    home++;
                    ratios.Add(trip.Moved / Mathf.Max(5f, (trip.From - at).magnitude));
                    seconds.Add(trip.End - trip.Start);
                }
                sim.Scent.Release();
                if (k % 5 == 4) yield return null;
            }
            ratios.Sort();
            seconds.Sort();
            System.Func<System.Collections.Generic.List<float>, float, string> at2 = (l, f) => l.Count == 0 ? "-" : l[Mathf.Min(l.Count - 1, (int)(l.Count * f))].ToString("0.0");
            Debug.Log("[AntColonyTrials] carrying home, 40 " + name + ", " + length + " s: " + trips + " pieces, " + home + " got home, " + lost + " still out after 40 s; way walked / straight line: half under "
                      + at2(ratios, 0.5f) + ", 90% under " + at2(ratios, 0.9f) + ", worst " + at2(ratios, 1f) + "; seconds: half under " + at2(seconds, 0.5f) + ", 90% under " + at2(seconds, 0.9f) + ", worst " + at2(seconds, 1f));
        }

        // A grown colony and one pile of sugar, further and further off: when the first comes home, and how much in 5 minutes.
        IEnumerator LongTrails()
        {
            var vr = FindFirstObjectByType<SandboxVRCamera>();
            foreach (float far in new[] { 50f, 100f, 150f, 200f })
            {
                string firsts = "", amounts = "";
                int runs = 0;
                for (int k = 0; k < 60 && runs < 10; k++)
                {
                    Random.InitState(1300 + k);
                    var sim = new AntColonySim(vr.SandpitSizeMetres());
                    sim.RefreshHeights(vr.Sandbox.DepthSource, vr.HeightToMetres(1f), 0);
                    sim.Freeze();
                    sim.SetWaterLevel(0f);
                    sim.Reset();
                    Vector2 at = new Vector2(Random.Range(15f, sim.Width - 15f), Random.Range(15f, sim.Height - 15f));
                    if (!sim.CanNestAt(at)) { sim.Scent.Release(); continue; }
                    sim.PlaceQueen(at);
                    Vector2 spot;
                    if (!sim.TrySpotByNest(far - 8f, far + 8f, out spot)) { sim.Scent.Release(); continue; }
                    sim.AddFood(spot, FoodSource.Sugar);
                    sim.SetPopulation(300, 20);
                    float first = -1;
                    for (int t = 1; t <= 15000; t++)
                    {
                        sim.Tick();
                        if (first < 0 && sim.FoodCollected > 0) first = sim.Time;
                    }
                    firsts += " " + first.ToString("0");
                    amounts += " " + sim.FoodCollected;
                    runs++;
                    sim.Scent.Release();
                    yield return null;
                }
                Debug.Log("[AntColonyTrials] sugar " + (far * AntColonySim.UnitMetres * 100f).ToString("0") + " cm away, pit " + vr.SandpitSizeMetres() + " m: first home (s)" + firsts + " | home in 5 minutes (of 250)" + amounts);
            }
        }

        // The piles still there and how far off, and fruit pieces nobody is carrying.
        static string Left(AntColonySim sim)
        {
            string s = "";
            foreach (FoodSource f in sim.Foods) s += " " + FoodSource.Names[f.Type] + " " + f.Left + " at " + (sim.Nests.Count > 0 ? (f.Pos - sim.Nests[0].Pos).magnitude : 0).ToString("0");
            foreach (Agent a in sim.Others) if (a.Kind == AgentKind.Berry && a.WeightSupported < a.Weight) s += " loose(" + a.WeightSupported + "/" + a.Weight.ToString("0.0") + " at " + (sim.Nests.Count > 0 ? (a.Pos - sim.Nests[0].Pos).magnitude : 0).ToString("0") + ")";
            return s;
        }

        // How a new colony grows over ten minutes, with the food kept up to `piles` piles.
        IEnumerator Grow(string name, int piles)
        {
            var vr = FindFirstObjectByType<SandboxVRCamera>();
            for (int k = 0; k < 16; k++)
            {
                Random.InitState(200 + k);
                var sim = new AntColonySim(vr.SandpitSizeMetres());
                sim.RefreshHeights(vr.Sandbox.DepthSource, vr.HeightToMetres(1f), 0);
                sim.Freeze();
                sim.SetWaterLevel(0.2f);
                sim.StartColony();
                Vector2 at;
                AntColonyMode.FirstFood(sim, FoodSource.Blueberries);
                string line = "";
                for (int t = 1; t <= 30000; t++)
                {
                    sim.Tick();
                    if (t % 500 == 0 && sim.Foods.Count < piles && sim.TryRandomSpot(20f, 25f, out at, 90f)) sim.AddFood(at, Random.Range(0, FoodSource.Types));
                    if (t % 3000 == 0) line += " " + sim.OutCount + "+" + sim.InNestCount + "e" + sim.EggCount + "s" + sim.Stored.Count;
                    if (t % 6000 == 0) yield return null;
                }
                Debug.Log("[AntColonyTrials] growing, " + name + ", out+in nest each minute:" + line + " | food home " + sim.FoodCollected + " | left:" + Left(sim));
                sim.Scent.Release();
            }
        }

        IEnumerator Trial(string name, System.Action<AntColonySim> settings, int runs = 12)
        {
            var vr = FindFirstObjectByType<SandboxVRCamera>();
            float caught = 0, soldiersKilled = 0, fleeing = 0, eating = 0, alive = 0, deathTime = 0, hp = 0, firstMeal = 0;
            int deaths = 0, starved = 0;
            string each = "";
            for (int k = 0; k < runs; k++)
            {
                Random.InitState(100 + k);
                var sim = new AntColonySim(vr.SandpitSizeMetres());
                settings(sim);
                sim.RefreshHeights(vr.Sandbox.DepthSource, vr.HeightToMetres(1f), 0);
                sim.Freeze();
                sim.SetWaterLevel(0.25f);
                sim.StartColony();
                Vector2 nest = sim.OperatingNest().Pos, food;
                if (sim.TryRandomSpot(20f, 35f, out food, 90f)) sim.AddFood(food, FoodSource.Seeds);
                for (int t = 0; t < 900; t++) sim.Tick();
                Vector2 at = Vector2.Lerp(nest, food, 0.5f) + Random.insideUnitCircle * 25f;
                for (int i = 0; i < 50 && sim.Blocked(at); i++) at = nest + Random.insideUnitCircle * 60f;
                Agent spider = sim.AddSpider(at);
                float born = sim.Time;
                bool ate = false;
                int ticks = 0;
                for (; ticks < 6000 && spider.Alive; ticks++)
                {
                    sim.Tick();
                    if (sim.Time < spider.FleeUntil) fleeing++;
                    if (spider.Meal != null) { eating++; if (!ate) { ate = true; firstMeal += sim.Time - born; } }
                }
                alive += ticks;
                caught += spider.Kills;
                soldiersKilled += Mathf.Max(0, sim.StartSoldiers - sim.SoldiersLeft);
                if (!spider.Alive) { deaths++; deathTime += sim.Time - born; } else hp += spider.Health;
                if (!ate) starved++;
                each += " " + spider.Kills + (spider.Alive ? "" : "x" + (sim.Time - born).ToString("F0"));
                sim.Scent.Release();
                yield return null;
            }
            Debug.Log("[AntColonyTrials] " + name + ": caught " + (caught / runs).ToString("F1") + " (" + (soldiersKilled / runs).ToString("F1") + " soldiers lost), never ate " + starved + "/" + runs
                      + ", first meal " + (firstMeal / Mathf.Max(1, runs - starved)).ToString("F0") + " s, died " + deaths + "/" + runs + " after " + (deathTime / Mathf.Max(1, deaths)).ToString("F0")
                      + " s, hp of the rest " + (hp / Mathf.Max(1, runs - deaths)).ToString("F0") + ", fleeing " + (100 * fleeing / alive).ToString("F0") + "%, eating " + (100 * eating / alive).ToString("F0") + "% |" + each);
        }
    }
}
