//
//  DepthSource.cs
//
//	Copyright 2021 SensiLab, Monash University <sensilab@monash.edu>
//
//  This file is part of sensilab-ar-sandbox.
//
//  sensilab-ar-sandbox is free software: you can redistribute it and/or modify
//  it under the terms of the GNU General Public License as published by
//  the Free Software Foundation, either version 3 of the License, or
//  (at your option) any later version.
//
//  sensilab-ar-sandbox is distributed in the hope that it will be useful,
//  but WITHOUT ANY WARRANTY; without even the implied warranty of
//  MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
//  GNU General Public License for more details.
//
//  You should have received a copy of the GNU General Public License
//  along with sensilab-ar-sandbox.  If not, see <https://www.gnu.org/licenses/>.
//

using UnityEngine;
using UnityEngine.Serialization;
using System.Collections;
using System.IO;

namespace ARSandbox
{
    // Replaces the Kinect. Produces a depth frame (in Kinect-style millimetres, larger = further away = lower sand)
    // from a mock recording, a height map texture or a flat bed, and lets the heights be edited at runtime.
    // This file keeps the GUID of the old KinectManager.cs so existing scene references survive.
    public class DepthSource : MonoBehaviour
    {
        public enum SourceMode
        {
            MockDepthFile,      // Replays a recorded Kinect frame (MockData/DepthData.txt).
            HeightMapTexture,   // Reads a greyscale height map. White = highest. Texture must have Read/Write enabled.
            Flat,               // Flat sand bed at FlatHeight.
            PerlinNoise         // Generated test terrain (fractal Perlin noise), see the Perlin settings.
        }

        // The recorded Kinect frame is always 512 x 424.
        public const int KINECT_WIDTH = 512;
        public const int KINECT_HEIGHT = 424;

        public SourceMode Mode = SourceMode.MockDepthFile;

        // Grid size for every mode except MockDepthFile. Square by default.
        public int FrameWidth = 512;
        public int FrameHeight = 512;

        [FormerlySerializedAs("SavedData")]
        public TextAsset MockDepthData;
        public Texture2D HeightMap;
        [Range(0, 1)]
        public float FlatHeight = 0.5f;

        // Depth (mm) given to the highest and lowest heights. These also become the sandbox's min/max depth.
        [Header("Perlin test terrain")]
        public int PerlinSeed = 1;
        // Feature size: higher = more, smaller hills.
        public float PerlinScale = 3f;
        [Range(1, 6)]
        public int PerlinOctaves = 4;
        // Output height range (0..1) the noise is mapped into.
        [Range(0, 1)] public float PerlinMinHeight = 0.15f;
        [Range(0, 1)] public float PerlinMaxHeight = 0.85f;

        // 0 = only send a frame when the heights change.
        public float ResendRateHz = 0;

        public float NearDepth = 1100;
        public float FarDepth = 1400;

        public delegate void OnDataStarted_Delegate();
        public static event OnDataStarted_Delegate OnDataStarted;

        private ushort[] depthData;
        private float[] heights;    // 0..1, row-major, FRAME_WIDTH x FRAME_HEIGHT. Source of truth for HeightMap and Flat modes.
        private bool dataReady = false;
        private bool newData = false;

        private int FRAME_WIDTH;
        private int FRAME_HEIGHT;

        void Awake()
        {
            bool mock = Mode == SourceMode.MockDepthFile && MockDepthData != null;
            FRAME_WIDTH = mock ? KINECT_WIDTH : Mathf.Max(16, FrameWidth);
            FRAME_HEIGHT = mock ? KINECT_HEIGHT : Mathf.Max(16, FrameHeight);
            depthData = new ushort[FRAME_WIDTH * FRAME_HEIGHT];
            heights = new float[FRAME_WIDTH * FRAME_HEIGHT];
        }

        void Start()
        {

            if (Mode == SourceMode.MockDepthFile && MockDepthData != null)
            {
                LoadMockDepthData();
                HeightsFromDepth();
            }
            else if (Mode == SourceMode.HeightMapTexture && HeightMap != null)
            {
                LoadHeightMap(HeightMap);
            }
            else if (Mode == SourceMode.PerlinNoise)
            {
                GeneratePerlin(PerlinSeed);
            }
            else
            {
                if (Mode != SourceMode.Flat)
                    Debug.LogWarning("DepthSource: no data assigned for " + Mode + ", using a flat bed.");
                SetFlat(FlatHeight);
            }

            StartCoroutine(StartStream());
        }

        private IEnumerator StartStream()
        {
            // Wait a frame so every listener has subscribed in Start().
            yield return null;
            newData = true;
            dataReady = true;
            if (OnDataStarted != null) OnDataStarted();

            // Optionally re-send the frame like the Kinect did (only needed with Sandbox.SmoothInput on, so
            // its temporal filter settles). Otherwise the sandbox only reprocesses when the heights change.
            while (ResendRateHz > 0)
            {
                yield return new WaitForSeconds(1 / ResendRateHz);
                newData = true;
            }
        }

        // ------ API used by the sandbox (same shape as the old KinectManager) ------
        public Point GetFrameSize()
        {
            return new Point(FRAME_WIDTH, FRAME_HEIGHT);
        }
        public ushort[] GetCurrentData()
        {
            newData = false;
            return depthData;
        }
        public bool StreamStarted()
        {
            return dataReady;
        }
        public bool NewDataReady()
        {
            return newData;
        }

        // ------ Height editing ------
        public void LoadHeightMap(Texture2D texture)
        {
            for (int y = 0; y < FRAME_HEIGHT; y++)
            {
                float v = (y + 0.5f) / FRAME_HEIGHT;
                for (int x = 0; x < FRAME_WIDTH; x++)
                {
                    float u = (x + 0.5f) / FRAME_WIDTH;
                    heights[y * FRAME_WIDTH + x] = texture.GetPixelBilinear(u, v).r;
                }
            }
            DepthFromHeights(0, 0, FRAME_WIDTH, FRAME_HEIGHT);
        }
        // Fractal Perlin noise terrain. Call again with a new seed to regenerate at runtime.
        public void GeneratePerlin(int seed)
        {
            System.Random random = new System.Random(seed);
            Vector2[] offsets = new Vector2[PerlinOctaves];
            for (int o = 0; o < PerlinOctaves; o++)
                offsets[o] = new Vector2((float)random.NextDouble() * 1000f, (float)random.NextDouble() * 1000f);

            // Square cells: scale both axes by the longer side.
            float side = Mathf.Max(FRAME_WIDTH, FRAME_HEIGHT);
            float min = float.MaxValue, max = float.MinValue;
            for (int y = 0; y < FRAME_HEIGHT; y++)
            {
                for (int x = 0; x < FRAME_WIDTH; x++)
                {
                    float value = 0, amplitude = 1, frequency = PerlinScale;
                    for (int o = 0; o < PerlinOctaves; o++)
                    {
                        value += amplitude * Mathf.PerlinNoise(x / side * frequency + offsets[o].x,
                                                               y / side * frequency + offsets[o].y);
                        amplitude *= 0.5f;
                        frequency *= 2f;
                    }
                    heights[y * FRAME_WIDTH + x] = value;
                    if (value < min) min = value;
                    if (value > max) max = value;
                }
            }
            float range = Mathf.Max(1e-5f, max - min);
            for (int i = 0; i < heights.Length; i++)
                heights[i] = Mathf.Lerp(PerlinMinHeight, PerlinMaxHeight, (heights[i] - min) / range);
            DepthFromHeights(0, 0, FRAME_WIDTH, FRAME_HEIGHT);
        }
        public void SetFlat(float height)
        {
            for (int i = 0; i < heights.Length; i++) heights[i] = height;
            DepthFromHeights(0, 0, FRAME_WIDTH, FRAME_HEIGHT);
        }
        public float GetHeight(Vector2 uv)
        {
            int x = Mathf.Clamp((int)(uv.x * FRAME_WIDTH), 0, FRAME_WIDTH - 1);
            int y = Mathf.Clamp((int)(uv.y * FRAME_HEIGHT), 0, FRAME_HEIGHT - 1);
            return heights[y * FRAME_WIDTH + x];
        }

        // Raise (amount > 0) or lower (amount < 0) the sand around uv (0..1 across the sandbox).
        // radius is in uv units along the frame's width; falloff is smooth. Used by the VR sculpting tools.
        public void ApplyBrush(Vector2 uv, float radius, float amount)
        {
            float radiusPx = Mathf.Max(1, radius * FRAME_WIDTH);
            float cx = uv.x * FRAME_WIDTH;
            float cy = uv.y * FRAME_HEIGHT;
            int x0 = Mathf.Max(0, Mathf.FloorToInt(cx - radiusPx));
            int x1 = Mathf.Min(FRAME_WIDTH, Mathf.CeilToInt(cx + radiusPx) + 1);
            int y0 = Mathf.Max(0, Mathf.FloorToInt(cy - radiusPx));
            int y1 = Mathf.Min(FRAME_HEIGHT, Mathf.CeilToInt(cy + radiusPx) + 1);
            if (x0 >= x1 || y0 >= y1) return;

            for (int y = y0; y < y1; y++)
            {
                for (int x = x0; x < x1; x++)
                {
                    float dx = (x + 0.5f - cx) / radiusPx;
                    float dy = (y + 0.5f - cy) / radiusPx;
                    float d2 = dx * dx + dy * dy;
                    if (d2 >= 1) continue;
                    float falloff = (1 - d2) * (1 - d2);
                    int i = y * FRAME_WIDTH + x;
                    heights[i] = Mathf.Clamp01(heights[i] + amount * falloff);
                }
            }
            DepthFromHeights(x0, y0, x1, y1);
        }

        private void DepthFromHeights(int x0, int y0, int x1, int y1)
        {
            for (int y = y0; y < y1; y++)
            {
                for (int x = x0; x < x1; x++)
                {
                    int i = y * FRAME_WIDTH + x;
                    depthData[i] = (ushort)Mathf.RoundToInt(Mathf.Lerp(FarDepth, NearDepth, heights[i]));
                }
            }
            newData = true;
        }
        private void HeightsFromDepth()
        {
            for (int i = 0; i < heights.Length; i++)
            {
                heights[i] = Mathf.Clamp01(Mathf.InverseLerp(FarDepth, NearDepth, depthData[i]));
            }
        }

        private void LoadMockDepthData()
        {
            using (Stream s = new MemoryStream(MockDepthData.bytes))
            {
                using (BinaryReader br = new BinaryReader(s))
                {
                    int length = br.ReadInt32();
                    if (length != depthData.Length)
                    {
                        Debug.LogWarning("DepthSource: mock data has " + length + " samples, expected " + depthData.Length);
                    }
                    for (int i = 0; i < length && i < depthData.Length; i++)
                    {
                        depthData[i] = br.ReadUInt16();
                    }
                }
            }
        }
    }
}
