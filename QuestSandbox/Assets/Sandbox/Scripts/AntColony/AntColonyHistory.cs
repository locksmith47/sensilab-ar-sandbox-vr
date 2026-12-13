//
//  AntColonyHistory.cs
//
//  How many ants have been out, in the nest, and eggs, since the colony began: what the page's graph draws. It keeps
//  a fixed number of samples; when they run out, every other one is dropped and the rest are taken half as often, so
//  it always goes back to the start.
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

namespace ARSandbox.AntColony
{
    public class AntColonyHistory
    {
        public const int Capacity = 240;
        private const float FirstInterval = 0.5f;

        public readonly int[] Out = new int[Capacity], InNest = new int[Capacity], Eggs = new int[Capacity];
        public int Count { get; private set; }
        public int Most { get; private set; }       // the biggest out + in the nest + eggs so far
        public int Version { get; private set; }    // goes up with every change
        public float Interval { get; private set; } // seconds between samples
        private float next;

        public AntColonyHistory() { Clear(); }

        public void Clear()
        {
            Count = 0;
            Most = 0;
            Interval = FirstInterval;
            next = float.MinValue;
            Version++;
        }

        public void Sample(AntColonySim sim)
        {
            if (sim.Time < next) return;
            if (Count == Capacity)
            {
                for (int i = 0; i < Capacity / 2; i++)
                {
                    Out[i] = Out[i * 2 + 1];
                    InNest[i] = InNest[i * 2 + 1];
                    Eggs[i] = Eggs[i * 2 + 1];
                }
                Count = Capacity / 2;
                Interval *= 2f;
            }
            next = sim.Time + Interval;
            Out[Count] = sim.OutCount;
            InNest[Count] = sim.InNestCount;
            Eggs[Count] = sim.EggCount;
            int all = Out[Count] + InNest[Count] + Eggs[Count];
            if (all > Most) Most = all;
            Count++;
            Version++;
        }
    }
}
