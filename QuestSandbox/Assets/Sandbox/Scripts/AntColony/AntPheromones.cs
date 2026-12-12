//
//  AntPheromones.cs
//
//  The ant colony's scent map, ported from the projector sandbox's PheromoneHandler. Each cell holds three
//  scents, each with a strength (0..255, what the ant laid) and a life (255 when laid, fading by DecayPerStep
//  every decay step, a tenth of a second): Alarm (0, laid by frightened ants and the queen; soldiers follow it),
//  Food (1, laid by ants carrying food home; foragers follow it out) and Home (2, laid by ants heading out; ants
//  follow it back). An ant looks at the 5 x 5 cells around it, only the half in front (the look maps).
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using UnityEngine;

namespace ARSandbox.AntColony
{
    public struct ScentResult
    {
        public float Highest;   // strength of the strongest cell ahead (-1 if none)
        public float Life;      // its life (how fresh it is)
        public float Dx, Dy;    // its offset in cells
    }

    public class AntPheromones
    {
        public const int Alarm = 0, Food = 1, Home = 2;

        // Rows are y (from -2), columns x (from -2), as in the original.
        private static readonly int[,] left = { { 1, 1, 0, 0, 0 }, { 1, 1, 0, 0, 0 }, { 1, 1, 0, 0, 0 }, { 1, 1, 0, 0, 0 }, { 1, 1, 0, 0, 0 } };
        private static readonly int[,] downLeft = { { 1, 1, 1, 1, 0 }, { 1, 1, 1, 0, 0 }, { 1, 1, 0, 0, 0 }, { 1, 0, 0, 0, 0 }, { 0, 0, 0, 0, 0 } };
        private static readonly int[,] upLeft = { { 0, 0, 0, 0, 0 }, { 1, 0, 0, 0, 0 }, { 1, 1, 0, 0, 0 }, { 1, 1, 1, 0, 0 }, { 1, 1, 1, 1, 0 } };
        private static readonly int[,] right = { { 0, 0, 0, 1, 1 }, { 0, 0, 0, 1, 1 }, { 0, 0, 0, 1, 1 }, { 0, 0, 0, 1, 1 }, { 0, 0, 0, 1, 1 } };
        private static readonly int[,] downRight = { { 0, 1, 1, 1, 1 }, { 0, 0, 1, 1, 1 }, { 0, 0, 0, 1, 1 }, { 0, 0, 0, 0, 1 }, { 0, 0, 0, 0, 0 } };
        private static readonly int[,] upRight = { { 0, 0, 0, 0, 0 }, { 0, 0, 0, 0, 1 }, { 0, 0, 0, 1, 1 }, { 0, 0, 1, 1, 1 }, { 0, 1, 1, 1, 1 } };
        private static readonly int[,] down = { { 1, 1, 1, 1, 1 }, { 1, 1, 1, 1, 1 }, { 0, 0, 0, 0, 0 }, { 0, 0, 0, 0, 0 }, { 0, 0, 0, 0, 0 } };
        private static readonly int[,] up = { { 0, 0, 0, 0, 0 }, { 0, 0, 0, 0, 0 }, { 0, 0, 0, 0, 0 }, { 1, 1, 1, 1, 1 }, { 1, 1, 1, 1, 1 } };

        public float DecayPerStep = 1.2f;

        public int Width { get; private set; }
        public int Height { get; private set; }

        // [(y * Width + x) * 3 + type]
        private float[] strength;
        private float[] life;
        private byte[] pixels;
        private Texture2D texture;
        private bool textureDirty;

        public AntPheromones(int width, int height)
        {
            Width = Mathf.Max(4, width);
            Height = Mathf.Max(4, height);
            strength = new float[Width * Height * 3];
            life = new float[Width * Height * 3];
        }

        public void Clear()
        {
            System.Array.Clear(strength, 0, strength.Length);
            System.Array.Clear(life, 0, life.Length);
            textureDirty = true;
        }

        public void ClearCell(int x, int y)
        {
            int i = (y * Width + x) * 3;
            strength[i] = strength[i + 1] = strength[i + 2] = 0;
            life[i] = life[i + 1] = life[i + 2] = 0;
        }

        // Every scent ages; dead ones are cleared.
        public void Decay()
        {
            int n = strength.Length;
            float d = DecayPerStep;
            for (int i = 0; i < n; i++)
            {
                float l = life[i];
                if (l <= 0)
                {
                    if (strength[i] != 0) strength[i] = 0;
                    life[i] = 0;
                }
                else life[i] = l - d;
            }
            textureDirty = true;
        }

        // Lay scent: replaces what's there if it is weaker, or now and then when it is old.
        public void Lay(int x, int y, int type, float amount)
        {
            if ((uint)x >= (uint)Width || (uint)y >= (uint)Height) return;
            int i = (y * Width + x) * 3 + type;
            if (strength[i] <= amount || Random.value * 0.25f > life[i] / 255f)
            {
                strength[i] = amount;
                life[i] = 255f;
            }
        }

        private static int[,] LookMap(float dir)
        {
            if (dir < -135 - 22.5f) return left;
            if (dir < -90 - 22.5f) return downLeft;
            if (dir < -45 - 22.5f) return down;
            if (dir < 0 - 22.5f) return downRight;
            if (dir < 45 - 22.5f) return right;
            if (dir < 90 - 22.5f) return upRight;
            if (dir < 135 - 22.5f) return up;
            if (dir < 180 - 22.5f) return upLeft;
            return left;
        }

        // The strongest scent of a type in the cells ahead of an ant heading `dir` degrees.
        public ScentResult Strongest(int x, int y, int type, float dir)
        {
            int[,] map = LookMap(dir);
            ScentResult r = new ScentResult { Highest = -1 };
            for (int xi = 0; xi < 5; xi++)
            {
                int xd = x + xi - 2;
                if (xd < 0 || xd >= Width - 1) continue;
                for (int yi = 0; yi < 5; yi++)
                {
                    if (map[yi, xi] == 0) continue;
                    int yd = y + yi - 2;
                    if (yd < 0 || yd >= Height - 1) continue;
                    int i = (yd * Width + xd) * 3 + type;
                    if (strength[i] > r.Highest)
                    {
                        r.Highest = strength[i];
                        r.Life = life[i];
                        r.Dx = xi - 2;
                        r.Dy = yi - 2;
                    }
                }
            }
            return r;
        }

        // One of the four freshest cells of a type ahead (soldiers sniffing for alarm), picked at random.
        private readonly ScentResult[] top = new ScentResult[4];
        public ScentResult Freshest(int x, int y, int type, float dir)
        {
            int[,] map = LookMap(dir);
            int found = 0;
            for (int xi = 0; xi < 5; xi++)
            {
                int xd = x + xi - 2;
                if (xd < 0 || xd >= Width - 1) continue;
                for (int yi = 0; yi < 5; yi++)
                {
                    if (map[yi, xi] == 0) continue;
                    int yd = y + yi - 2;
                    if (yd < 0 || yd >= Height - 1) continue;
                    int i = (yd * Width + xd) * 3 + type;
                    float score = strength[i] * 0.8f + life[i] * 0.2f;
                    if (score <= 0) continue;
                    var c = new ScentResult { Highest = score, Life = life[i], Dx = xi - 2, Dy = yi - 2 };
                    // Insert into the sorted top four.
                    int k = Mathf.Min(found, top.Length - 1);
                    if (found >= top.Length && score <= top[k].Highest) continue;
                    while (k > 0 && top[k - 1].Highest < score) { top[k] = top[k - 1]; k--; }
                    top[k] = c;
                    if (found < top.Length) found++;
                }
            }
            if (found == 0) return new ScentResult();
            return top[Random.Range(0, found)];
        }

        // ------ Showing the scent on the sand ------
        // R = food trail, G = alarm, B = home trail; alpha unused.
        public Texture2D Texture
        {
            get
            {
                if (texture == null)
                {
                    texture = new Texture2D(Width, Height, TextureFormat.RGBA32, false, true)
                    {
                        name = "Ant Scent", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
                    };
                    pixels = new byte[Width * Height * 4];
                    textureDirty = true;
                }
                if (textureDirty)
                {
                    textureDirty = false;
                    int cells = Width * Height;
                    for (int c = 0; c < cells; c++)
                    {
                        int i = c * 3, p = c * 4;
                        pixels[p] = (byte)Mathf.Clamp(strength[i + Food] * life[i + Food] / 255f, 0, 255);
                        pixels[p + 1] = (byte)Mathf.Clamp(strength[i + Alarm] * life[i + Alarm] / 255f, 0, 255);
                        pixels[p + 2] = (byte)Mathf.Clamp(strength[i + Home] * life[i + Home] / 255f, 0, 255);
                        pixels[p + 3] = 255;
                    }
                    texture.LoadRawTextureData(pixels);
                    texture.Apply(false, false);
                }
                return texture;
            }
        }

        public void Release()
        {
            if (texture != null) Object.Destroy(texture);
            texture = null;
        }
    }
}
