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
    [DefaultExecutionOrder(1000)]   // LateUpdate after the hands and tools have edited the sand this frame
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
        public float FlatHeight = 0.125f;

        // Depth (mm) given to the highest and lowest heights. These also become the sandbox's min/max depth.
        [Header("Perlin test terrain")]
        public int PerlinSeed = 1;
        // Feature size: higher = more, smaller hills.
        public float PerlinScale = 3f;
        [Range(1, 6)]
        public int PerlinOctaves = 4;
        // Output height range (0..1) the noise is mapped into.
        // VR: the height range is 4x the original (1200 mm of depth, up to ~60 cm of sand in the tray), so the
        // starting terrain uses the bottom of it and there's room to pile sand high.
        [Range(0, 1)] public float PerlinMinHeight = 0.0375f;
        [Range(0, 1)] public float PerlinMaxHeight = 0.2125f;

        // 0 = only send a frame when the heights change.
        public float ResendRateHz = 0;

        public float NearDepth = 200;

        [Header("Sand on the GPU")]
        // Keep the height field on the GPU (GpuSandField): steep sand slumps there, several passes a frame, and
        // the depth frame goes straight to the sandbox. Off (or no compute support): all on the CPU, as before.
        public bool UseGpu = true;
        // Each pass moves sand one pixel, so a tall spike needs many passes to spread into a wide cone. Each pass
        // is two GPU dispatches with a barrier between, which is costly on Quest (renamed from SlumpPassesPerFrame,
        // 24, so saved scenes pick up the new default).
        public int SlumpPasses = 8;
        // Share of the excess moved to each of the 8 neighbours per pass; the total is capped at half the largest
        // excess, so it's stable well above 1/8 (renamed from SlumpFlowRate, 0.12, which needed 3x the passes).
        [Range(0.02f, 0.5f)] public float SlumpRate = 0.35f;
        // Slumping runs after an edit until the GPU finds no step steeper than the angle of repose by more than
        // this share of it (for at least SlumpMinSeconds, at most SlumpMaxSeconds). Renamed from SlumpTolerance
        // (0.05) so saved scenes pick up the new default: the last few percent took seconds of full-rate updates.
        [Range(0.01f, 0.5f)] public float SettleTolerance = 0.15f;
        public float SlumpMinSeconds = 0.5f;
        public float SlumpMaxSeconds = 6f;
        // Each sandbox update (mesh, contours, previews) reprocesses the whole sandbox on the GPU.
        // Renamed from SlumpUpdateHz. Digging updates the sandbox at DigUpdateHz (0 = every frame, so it feels
        // immediate); sand that only slides afterwards at SlideUpdateHz ("Slide updates" slider, saved).
        public float DigUpdateHz = 0f;
        public float SlideUpdateHz = 30f;
        public const float MinSlideUpdateHz = 5f, MaxSlideUpdateHz = 72f;
        private const string SlideUpdateKey = "Sand/SlideUpdateHz";
        public void SetSlideUpdateHz(float hz)
        {
            SlideUpdateHz = Mathf.Clamp(hz, MinSlideUpdateHz, MaxSlideUpdateHz);
            PlayerPrefs.SetFloat(SlideUpdateKey, SlideUpdateHz);
            PlayerPrefs.Save();
        }
        private float lastEditTime = -100f;
        // Sliding sand right now (for the performance readout).
        public bool Slumping { get; private set; }
        // Largest step between neighbouring pixels (normalised height) that sand holds. Set by SandPhysics from
        // its angle of repose; 0 = no slumping.
        [System.NonSerialized] public float SlumpMaxStep01 = 0;
        // Set by SandPhysics too: how much steeper than the limit undisturbed sand holds (share of the step), and
        // how much the limit varies from spot to spot (GPU only).
        [System.NonSerialized] public float SlumpInertia = 0;
        [System.NonSerialized] public float SlumpVariability = 0;
        private GpuSandField gpu;
        private float slumpUntil;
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
            SlideUpdateHz = Mathf.Clamp(PlayerPrefs.GetFloat(SlideUpdateKey, SlideUpdateHz), MinSlideUpdateHz, MaxSlideUpdateHz);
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

            if (UseGpu && GpuSandField.Supported)
            {
                var cs = Resources.Load<ComputeShader>("SandLook/SandSlump");
                if (cs != null)
                {
                    gpu = new GpuSandField(cs, FRAME_WIDTH, FRAME_HEIGHT);
                    gpu.ReplaceAll();
                    slumpUntil = Time.time + SlumpMinSeconds;
                    gpu.Step(heights, false, 0, 0, SlumpRate, 0, NearDepth, FarDepth);
                }
                else Debug.LogWarning("DepthSource: SandLook/SandSlump compute shader missing; sand stays on the CPU.");
            }

            StartCoroutine(StartStream());
        }

        private void LateUpdate()
        {
            // A new terrain that slumps (generated sand) is taken as the starting surface once it has settled,
            // or the slump itself would show as dug.
            if (referenceAfterSettle && (gpu == null || (gpu.Settled && !Slumping)))
            {
                referenceAfterSettle = false;
                referenceDirty = true;
            }
            UpdateReference();
            if (gpu == null) return;
            // Packed sand (a sandcastle) softens over a minute or so: slumping keeps running while it does.
            bool slump = (Time.time < slumpUntil || !gpu.Settled || gpu.Packing) && SlumpMaxStep01 > 0
                         && (Time.time - lastEditTime < Mathf.Max(SlumpMinSeconds, SlumpMaxSeconds) || gpu.Packing);
            Slumping = slump;
            gpu.Inertia = SlumpInertia;
            gpu.Variability = SlumpVariability;
            gpu.MinPublishSeconds = SlideUpdateHz > 0 ? 1f / SlideUpdateHz : 0f;
            gpu.MinEditPublishSeconds = DigUpdateHz > 0 ? 1f / DigUpdateHz : 0f;
            if (gpu.Step(heights, slump, SlumpPasses, SlumpMaxStep01, SlumpRate,
                         SlumpMaxStep01 * SettleTolerance, NearDepth, FarDepth))
                newData = true;
        }

        private void OnDestroy()
        {
            if (gpu != null) gpu.Release();
            gpu = null;
            if (referenceTexture != null) Destroy(referenceTexture);
        }

        // The surface as it was when the whole terrain was last replaced (a new terrain, a real place), heights 0..1,
        // so the sand shader can tell how deep it's been dug (dirt and rock layers show underneath).
        public Texture2D ReferenceTexture { get { return referenceTexture; } }
        private Texture2D referenceTexture;
        private bool referenceDirty = true;
        private bool referenceAfterSettle = true;
        private void UpdateReference()
        {
            if (!referenceDirty) return;
            referenceDirty = false;
            if (referenceTexture == null)
            {
                referenceTexture = new Texture2D(FRAME_WIDTH, FRAME_HEIGHT, TextureFormat.RFloat, false, true)
                {
                    name = "Sand Reference Surface", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear
                };
            }
            referenceTexture.SetPixelData(heights, 0);
            referenceTexture.Apply(false, false);
        }

        // The depth frame as a GPU texture (depth mm / 65535, like an R16 frame), when the sand is on the GPU.
        // Null: use GetCurrentData.
        public Texture GpuDepthTexture { get { return gpu != null ? gpu.DepthTexture : null; } }
        // Steep sand is slumped everywhere on the GPU, so local CPU relaxing isn't needed.
        public bool GpuSlump { get { return gpu != null; } }
        public void ConsumeNewData() { newData = false; }

        // A CPU edit of one cell, passed on to the GPU copy.
        private void Add(int i, float d)
        {
            if (d == 0) return;
            heights[i] += d;
            if (gpu != null) gpu.Record(i, d);
            lastEditTime = Time.time;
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
        // A whole new terrain (heights 0..1, row-major FrameWidth x FrameHeight, row 0 at the sandpit's -Z edge).
        // keepShape: the GPU sand doesn't slump it as a whole, only where it's dug or built on afterwards (real
        // terrain has slopes steeper than loose sand holds).
        public void LoadHeights(float[] newHeights, bool keepShape)
        {
            if (newHeights == null || newHeights.Length != heights.Length)
            {
                Debug.LogWarning("DepthSource.LoadHeights: expected " + heights.Length + " heights");
                return;
            }
            for (int i = 0; i < heights.Length; i++) heights[i] = Mathf.Clamp01(newHeights[i]);
            keepShapeOnReplace = keepShape;
            DepthFromHeights(0, 0, FRAME_WIDTH, FRAME_HEIGHT);
            keepShapeOnReplace = false;
        }
        private bool keepShapeOnReplace;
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
                    Add(i, Mathf.Clamp01(heights[i] + amount * falloff) - heights[i]);
                }
            }
            DepthFromHeights(x0, y0, x1, y1);
        }

        // ------ Volume-keeping sand edits (hand scooping, the spade, thrown sand) ------
        // Volumes are in "height units": the sum of normalised height over the pixels changed.
        // radius is in uv units along the frame's width, like ApplyBrush.

        // Cut a spherical dent: lower the sand to floor01 at uv, rising to floor01 + radius01 at the edge of the
        // radius (a bowl the shape of a ball of radius radius01). Each pixel drops at most maxStep01. Returns the
        // volume removed, so the caller can carry it or put it down elsewhere.
        public float Carve(Vector2 uv, float radius, float floor01, float radius01, float maxStep01)
        {
            int x0, y0, x1, y1;
            float cx, cy, radiusPx;
            if (!BrushBounds(uv, radius, 0, out cx, out cy, out radiusPx, out x0, out y0, out x1, out y1)) return 0;
            float removed = 0;
            for (int y = y0; y < y1; y++)
            {
                for (int x = x0; x < x1; x++)
                {
                    float dx = (x + 0.5f - cx) / radiusPx;
                    float dy = (y + 0.5f - cy) / radiusPx;
                    float d2 = dx * dx + dy * dy;
                    if (d2 >= 1) continue;
                    float allowed = floor01 + (1 - Mathf.Sqrt(1 - d2)) * radius01;
                    int i = y * FRAME_WIDTH + x;
                    float cut = Mathf.Min(heights[i] - Mathf.Max(0, allowed), maxStep01);
                    if (cut <= 0) continue;
                    Add(i, -cut);
                    removed += cut;
                }
            }
            if (removed > 0) DepthFromHeights(x0, y0, x1, y1);
            return removed;
        }

        // Comb the sand like a rake drawn from `fromUv` to `toUv` (the middle of its tine row; uv units). Across the
        // stroke (acrossUv, pointing from the first tine to the last), cells within halfSpan of the middle are set
        // to the sand just ahead of the rake (`ahead` past toUv, so untouched, and the same result however often a
        // cell is combed: no digging deeper and deeper) plus a wave, lowest under each tine (the first at
        // firstTine from the middle, then every `spacing`) and highest halfway between, `amplitude01` either way.
        // The wave averages out, so about as much sand is moved up as down. Only where the rake (tip heights
        // tipFirst01 / tipLast01 at its two ends) is within touch01 of the sand. Lengths in uv units along the
        // width. Returns true if any sand changed.
        public bool Comb(Vector2 fromUv, Vector2 toUv, Vector2 acrossUv, float halfSpan, float firstTine, float spacing,
                         float ahead, float amplitude01, float tipFirst01, float tipLast01, float touch01, float maxStep01)
        {
            Vector2 a = new Vector2(fromUv.x * FRAME_WIDTH, fromUv.y * FRAME_HEIGHT);
            Vector2 b = new Vector2(toUv.x * FRAME_WIDTH, toUv.y * FRAME_HEIGHT);
            Vector2 dir = b - a;
            float length = dir.magnitude;
            if (length < 0.5f) return false;
            dir /= length;
            Vector2 across = new Vector2(acrossUv.x * FRAME_WIDTH, acrossUv.y * FRAME_HEIGHT);
            // Across the stroke, square to it; tines seen at a slant are closer together.
            across -= dir * Vector2.Dot(across, dir);
            float sin = across.magnitude / Mathf.Max(1e-6f, new Vector2(acrossUv.x * FRAME_WIDTH, acrossUv.y * FRAME_HEIGHT).magnitude);
            if (sin < 0.3f) return false;   // dragged sideways: no lines
            across.Normalize();
            float halfPx = halfSpan * FRAME_WIDTH * sin, firstPx = firstTine * FRAME_WIDTH * sin;
            float spacingPx = Mathf.Max(1f, spacing * FRAME_WIDTH * sin), aheadPx = ahead * FRAME_WIDTH;
            float edgePx = Mathf.Max(1f, spacingPx * 0.5f);

            Vector2 lo = Vector2.Min(Vector2.Min(a - across * halfPx, a + across * halfPx), Vector2.Min(b - across * halfPx, b + across * halfPx));
            Vector2 hi = Vector2.Max(Vector2.Max(a - across * halfPx, a + across * halfPx), Vector2.Max(b - across * halfPx, b + across * halfPx));
            int x0 = Mathf.Max(0, Mathf.FloorToInt(lo.x)), y0 = Mathf.Max(0, Mathf.FloorToInt(lo.y));
            int x1 = Mathf.Min(FRAME_WIDTH, Mathf.CeilToInt(hi.x) + 1), y1 = Mathf.Min(FRAME_HEIGHT, Mathf.CeilToInt(hi.y) + 1);
            if (x0 >= x1 || y0 >= y1) return false;

            bool changed = false;
            Vector2 aheadOf = b + dir * aheadPx;
            for (int y = y0; y < y1; y++)
            {
                for (int x = x0; x < x1; x++)
                {
                    Vector2 rel = new Vector2(x + 0.5f, y + 0.5f) - a;
                    float t = Vector2.Dot(rel, dir);
                    if (t < 0f || t >= length) continue;
                    float c = Vector2.Dot(rel, across);
                    if (Mathf.Abs(c) > halfPx) continue;
                    // The untouched sand ahead of the rake at this point across it, at two distances, carried back
                    // along that slope to this cell (the height ahead as it was lowered the sand on a downhill stroke).
                    Vector2 q1 = aheadOf + across * c, q2 = q1 + dir * aheadPx;
                    float h1 = HeightAtPixel(q1), h2 = HeightAtPixel(q2);
                    float back = (length - t + aheadPx) / aheadPx;
                    float reference = h1 - (h2 - h1) * back;
                    float tip = Mathf.Lerp(tipFirst01, tipLast01, Mathf.Clamp01((c - firstPx) / Mathf.Max(1e-3f, -2f * firstPx)));
                    if (reference - tip < -touch01) continue;
                    float edge = Mathf.Clamp01((halfPx - Mathf.Abs(c)) / edgePx);
                    float wave = -Mathf.Cos((c - firstPx) / spacingPx * 2f * Mathf.PI);
                    float target = Mathf.Clamp01(reference + amplitude01 * wave * edge);
                    int i = y * FRAME_WIDTH + x;
                    float delta = Mathf.Clamp(target - heights[i], -maxStep01, maxStep01);
                    if (Mathf.Abs(delta) < 1e-6f) continue;
                    Add(i, delta);
                    changed = true;
                }
            }
            if (changed) DepthFromHeights(x0, y0, x1, y1);
            return changed;
        }

        private float HeightAtPixel(Vector2 p)
        {
            int x = Mathf.Clamp((int)p.x, 0, FRAME_WIDTH - 1), y = Mathf.Clamp((int)p.y, 0, FRAME_HEIGHT - 1);
            return heights[y * FRAME_WIDTH + x];
        }

        // Add `volume` of sand around uv in a smooth mound (or, with innerRadius > 0, a ring from innerRadius to
        // radius, like the rim pushed up around a hand pressed into sand). Returns the volume that didn't fit
        // (where the sand reached the top of the range).
        public float Deposit(Vector2 uv, float radius, float volume, float innerRadius = 0)
        {
            if (volume <= 0) return 0;
            int x0, y0, x1, y1;
            float cx, cy, radiusPx;
            if (!BrushBounds(uv, radius, 0, out cx, out cy, out radiusPx, out x0, out y0, out x1, out y1)) return volume;
            float inner = Mathf.Clamp01(innerRadius / Mathf.Max(1e-6f, radius));

            float total = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                float scale = pass == 0 ? 0 : volume / total;
                for (int y = y0; y < y1; y++)
                {
                    for (int x = x0; x < x1; x++)
                    {
                        float w = DepositWeight(x, y, cx, cy, radiusPx, inner);
                        if (w <= 0) continue;
                        if (pass == 0) { total += w; continue; }
                        int i = y * FRAME_WIDTH + x;
                        float before = heights[i];
                        Add(i, Mathf.Min(1, before + w * scale) - before);
                        volume -= heights[i] - before;
                    }
                }
                if (pass == 0 && total <= 0) return volume;
            }
            DepthFromHeights(x0, y0, x1, y1);
            return Mathf.Max(0, volume);
        }

        private static float DepositWeight(int x, int y, float cx, float cy, float radiusPx, float inner)
        {
            float dx = (x + 0.5f - cx) / radiusPx;
            float dy = (y + 0.5f - cy) / radiusPx;
            float d = Mathf.Sqrt(dx * dx + dy * dy);
            if (d >= 1) return 0;
            if (inner <= 0) { float d2 = d * d; return (1 - d2) * (1 - d2); }
            // Ring: a bump peaking halfway between inner and outer.
            if (d <= inner) return 0;
            float t = (d - inner) / (1 - inner);
            return Mathf.Sin(t * Mathf.PI);
        }

        // Raise the sand around uv to a shape: target(dx, dy) gives the height (0..1) wanted at an offset from uv
        // (in uv units along the frame's width, like radius), or a negative number for none. Sand already higher
        // stays. Only within radius. Returns the volume added.
        public float RaiseTo(Vector2 uv, float radius, System.Func<float, float, float> target)
        {
            int x0, y0, x1, y1;
            float cx, cy, radiusPx;
            if (!BrushBounds(uv, radius, 0, out cx, out cy, out radiusPx, out x0, out y0, out x1, out y1)) return 0;
            float added = 0;
            for (int y = y0; y < y1; y++)
            {
                for (int x = x0; x < x1; x++)
                {
                    float dx = (x + 0.5f - cx) / FRAME_WIDTH, dy = (y + 0.5f - cy) / FRAME_WIDTH;
                    if (dx * dx + dy * dy > radius * radius) continue;
                    float want = target(dx, dy);
                    if (want < 0) continue;
                    int i = y * FRAME_WIDTH + x;
                    float up = Mathf.Min(1f, want) - heights[i];
                    if (up <= 0) continue;
                    Add(i, up);
                    added += up;
                }
            }
            if (added > 0) DepthFromHeights(x0, y0, x1, y1);
            return added;
        }

        // Pack the sand within radius of uv (uv units along the width), like damp sand out of a mould: it holds
        // steep, up to vertical, for holdSeconds, then softens back to loose sand over rampSeconds and slumps.
        // Only with the sand on the GPU (the CPU fallback has no packed sand; it slumps straight away).
        // looseDegrees: the angle of repose it softens to.
        public void Pack(Vector2 uv, float radius, float holdSeconds, float rampSeconds, float looseDegrees = 40f)
        {
            if (gpu == null) return;
            gpu.FirmRampSeconds = Mathf.Max(0.01f, rampSeconds);
            gpu.FirmLooseDegrees = looseDegrees;
            gpu.Pack(uv.x * FRAME_WIDTH, uv.y * FRAME_HEIGHT, radius * FRAME_WIDTH, Time.time + holdSeconds + rampSeconds);
            slumpUntil = Time.time + SlumpMinSeconds;
        }

        // Let sand slide downhill around uv until no step between neighbouring pixels is more than maxStep01
        // (the angle of repose). Moves sand, never adds or removes it. Runs over the radius plus a margin.
        public void Relax(Vector2 uv, float radius, float maxStep01, int iterations)
        {
            int x0, y0, x1, y1;
            float cx, cy, radiusPx;
            if (iterations <= 0 || maxStep01 <= 0 || gpu != null) return;
            if (!BrushBounds(uv, radius, 4, out cx, out cy, out radiusPx, out x0, out y0, out x1, out y1)) return;
            bool changed = false;
            for (int it = 0; it < iterations; it++)
            {
                for (int y = y0; y < y1; y++)
                {
                    for (int x = x0; x < x1; x++)
                    {
                        int i = y * FRAME_WIDTH + x;
                        if (x + 1 < x1) changed |= Slide(i, i + 1, maxStep01);
                        if (y + 1 < y1) changed |= Slide(i, i + FRAME_WIDTH, maxStep01);
                    }
                }
            }
            if (changed) DepthFromHeights(x0, y0, x1, y1);
        }

        // One slide-downhill pass over rows y0..y1-1 across the whole width (and into row y1), for the slow
        // slump that runs over the whole height map a band at a time. True if any sand moved.
        public bool RelaxRows(int y0, int y1, float maxStep01)
        {
            if (maxStep01 <= 0 || gpu != null) return false;
            y0 = Mathf.Clamp(y0, 0, FRAME_HEIGHT);
            y1 = Mathf.Clamp(y1, y0, FRAME_HEIGHT);
            bool changed = false;
            for (int y = y0; y < y1; y++)
            {
                for (int x = 0; x < FRAME_WIDTH; x++)
                {
                    int i = y * FRAME_WIDTH + x;
                    if (x + 1 < FRAME_WIDTH) changed |= Slide(i, i + 1, maxStep01);
                    if (y + 1 < FRAME_HEIGHT) changed |= Slide(i, i + FRAME_WIDTH, maxStep01);
                }
            }
            if (changed) DepthFromHeights(0, y0, FRAME_WIDTH, Mathf.Min(FRAME_HEIGHT, y1 + 1));
            return changed;
        }

        private bool Slide(int a, int b, float maxStep01)
        {
            float diff = heights[a] - heights[b];
            float excess = Mathf.Abs(diff) - maxStep01;
            if (excess <= 0) return false;
            // Move a quarter of the excess: stable with four neighbours each pulling at once.
            float move = excess * 0.25f * Mathf.Sign(diff);
            Add(a, -move);
            Add(b, move);
            return true;
        }

        private bool BrushBounds(Vector2 uv, float radius, int marginPx, out float cx, out float cy, out float radiusPx,
                                 out int x0, out int y0, out int x1, out int y1)
        {
            radiusPx = Mathf.Max(1, radius * FRAME_WIDTH);
            cx = uv.x * FRAME_WIDTH;
            cy = uv.y * FRAME_HEIGHT;
            x0 = Mathf.Max(0, Mathf.FloorToInt(cx - radiusPx) - marginPx);
            x1 = Mathf.Min(FRAME_WIDTH, Mathf.CeilToInt(cx + radiusPx) + 1 + marginPx);
            y0 = Mathf.Max(0, Mathf.FloorToInt(cy - radiusPx) - marginPx);
            y1 = Mathf.Min(FRAME_HEIGHT, Mathf.CeilToInt(cy + radiusPx) + 1 + marginPx);
            return x0 < x1 && y0 < y1;
        }

        private void DepthFromHeights(int x0, int y0, int x1, int y1)
        {
            if (x0 == 0 && y0 == 0 && x1 == FRAME_WIDTH && y1 == FRAME_HEIGHT)
            {
                referenceDirty = true;
                referenceAfterSettle = !keepShapeOnReplace;
            }
            if (gpu != null)
            {
                // Edits reach the GPU through Add; a whole new terrain is uploaded as it is. Either way the
                // sand settles from here.
                if (x0 == 0 && y0 == 0 && x1 == FRAME_WIDTH && y1 == FRAME_HEIGHT) gpu.ReplaceAll(keepShapeOnReplace);
                slumpUntil = Time.time + SlumpMinSeconds;
                lastEditTime = Time.time;
                return;
            }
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
