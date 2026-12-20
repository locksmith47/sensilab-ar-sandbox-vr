// AntHeadsetTrials.cs - a driver for AutoCheck runs that measures what was wrong in the headset: how much ants swivel as
// they walk, and whether big things get carried home past puddles. NOT part of the project: copy it into the checked
// copy's Assets (e.g. Assets/_XCheck), set SANDBOX_ANTHEADSET=1, and run
//   autocheck.ps1 -Mode capture -NoEdits -WarmupFrames 400
// Everything runs at full speed without drawing, on made-up sand, the same each time.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace ARSandbox.AntColony
{
    public class AntHeadsetTrials : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (System.Environment.GetEnvironmentVariable("SANDBOX_ANTHEADSET") == "1") new GameObject("AntHeadsetTrials").AddComponent<AntHeadsetTrials>();
        }

        IEnumerator Start()
        {
            for (int i = 0; i < 30; i++) yield return null;
            bool all = System.Environment.GetEnvironmentVariable("SANDBOX_ANTHEADSET_POND") != "1";
            if (all) yield return Swivel();
            if (all) yield return Carry("a dead spider on dry sand", 0);
            if (all) yield return Carry("a dead spider in or beside a puddle", 1);
            yield return Carry("a dead spider behind a long pond with a narrow gap", 2);
            Debug.Log("[AntHeadset] finished");
        }

        // Sand with small bumps and dips, and the water level set so that the lowest of them are puddles.
        AntColonySim Make(int seed, bool pond)
        {
            var vr = FindFirstObjectByType<SandboxVRCamera>();
            Random.InitState(seed);
            var sim = new AntColonySim(vr.SandpitSizeMetres());
            sim.RefreshHeights(vr.Sandbox.DepthSource, vr.HeightToMetres(1f), 0);
            float[] h = sim.HeightGrid;
            int w = sim.HeightGridWidth;
            float ox = seed * 3.7f, pondX = sim.Width * 0.5f, gapY = sim.Height * (0.2f + 0.6f * Random.value);
            for (int i = 0; i < h.Length; i++)
            {
                int x = i % w, y = i / w;
                h[i] = 0.05f + 0.016f * Mathf.PerlinNoise(x * 0.09f + ox, y * 0.09f + 11f) + 0.004f * Mathf.PerlinNoise(x * 0.3f + ox, y * 0.3f);
                if (pond) h[i] = 0.055f + 0.004f * Mathf.PerlinNoise(x * 0.3f + ox, y * 0.3f) - (Mathf.Abs(x - pondX) < 8f && Mathf.Abs(y - gapY) > 2.6f ? 0.02f : 0f);
            }
            sim.Freeze();
            sim.SetWaterLevel(pond ? 0.3f : 0.32f);
            sim.Reset();
            return sim;
        }

        IEnumerator Swivel()
        {
            float[] sum = new float[2], reversals = new float[2], big = new float[2];
            float ants = 0;
            for (int k = 0; k < 4; k++)
            {
                var sim = Make(k, false);
                sim.StartColony();
                sim.SetPopulation(300, 30);
                Vector2 at;
                for (int i = 0; i < 3; i++) if (sim.TrySpotByNest(25f, 50f, out at)) sim.AddFood(at, FoodSource.Sugar);
                for (int t = 0; t < 1500; t++) sim.Tick();
                var last = new Dictionary<Agent, Vector4>();
                for (int t = 0; t < 1000; t++)
                {
                    sim.Tick();
                    foreach (Agent a in sim.Foragers)
                    {
                        if (a.AttemptingLift) { last.Remove(a); continue; }
                        float shown = AntColonySim.DirDeg(a.Facing);
                        Vector4 l;
                        if (last.TryGetValue(a, out l))
                        {
                            float d0 = Mathf.DeltaAngle(l.x, a.Dir), d1 = Mathf.DeltaAngle(l.y, shown);
                            Count(0, d0, l.z); Count(1, d1, l.w);
                            ants++;
                            l.z = Mathf.Abs(d0) > 2f ? d0 : l.z; l.w = Mathf.Abs(d1) > 2f ? d1 : l.w;
                        }
                        l.x = a.Dir; l.y = shown;
                        last[a] = l;
                    }
                }
                sim.Scent.Release();
                yield return null;
            }
            for (int i = 0; i < 2; i++)
                Debug.Log("[AntHeadset] swivel, " + (i == 0 ? "the heading it walks" : "the way it's drawn") + ": turns " + (sum[i] / ants * 50f).ToString("F0") + " degrees a second, swings back the other way "
                          + (reversals[i] / ants * 50f).ToString("F1") + " times a second, jumps over 15 degrees in a step " + (big[i] / ants * 50f).ToString("F2") + " times a second");

            void Count(int i, float d, float before)
            {
                sum[i] += Mathf.Abs(d);
                if (Mathf.Abs(d) > 2f && d * before < 0f) reversals[i]++;
                if (Mathf.Abs(d) > 15f) big[i]++;
            }
        }

        IEnumerator Carry(string name, int where)
        {
            int runs = 0, home = 0;
            var seconds = new List<float>();
            string left = "";
            for (int k = 0; k < 80 && runs < 24; k++)
            {
                var sim = Make(100 + k, where == 2);
                Vector2 nest = Vector2.zero, at = Vector2.zero;
                bool ok = false;
                for (int i = 0; i < 300 && !ok; i++)
                {
                    nest = new Vector2(Random.Range(15f, sim.Width - 15f), Random.Range(15f, sim.Height - 15f));
                    ok = sim.CanNestAt(nest) && (where != 2 || nest.x < sim.Width * 0.5f - 20f);
                }
                if (!ok) { sim.Scent.Release(); continue; }
                ok = false;
                for (int i = 0; i < 2000 && !ok; i++)
                {
                    at = new Vector2(Random.Range(12f, sim.Width - 12f), Random.Range(12f, sim.Height - 12f));
                    float far = (at - nest).magnitude;
                    int wet = 0;
                    for (int a = 0; a < 12; a++) if (sim.Blocked(at + AntColonySim.Heading(a * 30f) * 4.5f)) wet++;
                    ok = where == 2 ? at.x > sim.Width * 0.5f + 14f && far < 90f : far > 20f && far < 50f && (where == 0 ? wet == 0 && !sim.Blocked(at) : wet >= 5);
                }
                if (!ok) { sim.Scent.Release(); continue; }
                sim.PlaceQueen(nest);
                sim.SetPopulation(300, 20);
                Agent spider = sim.AddSpider(at);
                spider.Alive = false;
                if (where == 2)     // its finders are put beside it, so that this times the carrying and not the finding
                {
                    for (int t = 0; t < 1000; t++) sim.Tick();
                    int put = 0;
                    foreach (Agent a in sim.Foragers)
                        if (put < 30 && !a.AttemptingLift) { a.Pos = at + AntColonySim.Heading(put * 12f) * 7f; a.Dir = put * 12f + 180f; put++; }
                }
                runs++;
                for (int t = 0; t < 9000 && !spider.LiftedToDestination; t++) sim.Tick();
                if (spider.LiftedToDestination) { home++; seconds.Add(sim.Time); }
                else left += " " + k + "(" + (spider.Pos - at).magnitude.ToString("F0") + " moved, " + (spider.Pos - nest).magnitude.ToString("F0") + " to go, weight " + spider.Weight.ToString("F0") + ", held by " + spider.Lifters.Count + (sim.Blocked(spider.Pos) ? ", in water" : "") + ")";
                sim.Scent.Release();
                if (k % 4 == 3) yield return null;
            }
            seconds.Sort();
            Debug.Log("[AntHeadset] " + name + ": " + home + " of " + runs + " carried home within 3 minutes" + (seconds.Count > 0 ? ", half within " + seconds[seconds.Count / 2].ToString("F0") + " s, all within " + seconds[seconds.Count - 1].ToString("F0") + " s" : "") + (left.Length > 0 ? " | not home:" + left : ""));
        }
    }
}
