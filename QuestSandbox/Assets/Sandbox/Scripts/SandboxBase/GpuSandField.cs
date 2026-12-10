//
//  GpuSandField.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace ARSandbox
{
    // The sand height field on the GPU, for DepthSource. The hands and tools still edit DepthSource's CPU heights
    // (they need the volumes they move); each frame those changes are uploaded as deltas, the GPU lets steep
    // sand slump to the angle of repose (several passes a frame, Resources/SandLook/SandSlump.compute), and
    // writes the depth frame the sandbox processes, so it never goes through the CPU. The CPU heights are kept
    // in step with an async readback: when one arrives, the edits made since it was taken are added back on top.
    public class GpuSandField
    {
        public RenderTexture DepthTexture { get; private set; }

        private readonly ComputeShader shader;
        private readonly int width, height;
        private readonly int kAddDelta, kSetHeights, kFlux, kApply, kToDepth, kClearUnsettled, kPack;
        private RenderTexture heightsRT, fluxRT, fluxDiagRT, movingRT, firmRT;
        private ComputeBuffer deltaBuffer, unsettledBuffer;
        private bool unsettledPending;
        private int unsettledFrame = -1;

        // False until a check on the GPU finds no sand steeper than the angle of repose (beyond a tolerance)
        // after the last edit.
        public bool Settled { get; private set; }
        // Share of the step undisturbed sand holds beyond the limit, and the per-spot spread of the limit.
        public float Inertia, Variability;
        // When only slumping changed the sand, write the depth frame out at most this often (seconds).
        public float MinPublishSeconds;       // sliding sand
        public float MinEditPublishSeconds;   // digging (0 = every frame)
        private bool depthDirty, editPending;
        private float lastPublish = -100f;
        // The largest excess step (normalised height) the last check found.
        public float LastUnsettled { get; private set; }

        // Where sand may be sliding (slump passes only run here), where the depth frame is out of date, and
        // where the CPU copy is: all in cells, empty when width or height is 0. Sliding sand moves at most one
        // cell a pass, so the slump area grows by the passes run until a GPU check says where it really is.
        private RectInt slumpRect, depthRect, readbackRect, editRect;
        public RectInt SlumpRect { get { return slumpRect; } }
        private const int EditMargin = 3;
        // How far the slump area grows each frame between GPU checks. A slide front moves far slower than one
        // cell a pass; sand piling at the border shows up in the next check and widens the area from there.
        private const int GrowPerFrame = 2;

        private static RectInt Union(RectInt a, RectInt b)
        {
            if (a.width <= 0 || a.height <= 0) return b;
            if (b.width <= 0 || b.height <= 0) return a;
            int x0 = Mathf.Min(a.xMin, b.xMin), y0 = Mathf.Min(a.yMin, b.yMin);
            int x1 = Mathf.Max(a.xMax, b.xMax), y1 = Mathf.Max(a.yMax, b.yMax);
            return new RectInt(x0, y0, x1 - x0, y1 - y0);
        }

        private RectInt Grow(RectInt r, int by)
        {
            if (r.width <= 0 || r.height <= 0) return r;
            int x0 = Mathf.Max(0, r.xMin - by), y0 = Mathf.Max(0, r.yMin - by);
            int x1 = Mathf.Min(width, r.xMax + by), y1 = Mathf.Min(height, r.yMax + by);
            return new RectInt(x0, y0, Mathf.Max(0, x1 - x0), Mathf.Max(0, y1 - y0));
        }

        private RectInt Full { get { return new RectInt(0, 0, width, height); } }

        // Packed sand (Pack): where it is and until when, so slumping keeps running there while it softens.
        private struct Packed { public RectInt Rect; public float Until; }
        private readonly List<Packed> packed = new List<Packed>();
        // Seconds over which packed sand softens back to loose (the last stretch before its time is up), loose
        // sand's angle of repose, and the steepest angle packed sand holds before it starts to soften.
        public float FirmRampSeconds = 40f;
        public float FirmLooseDegrees = 40f;
        public float FirmMaxDegrees = 88f;
        // Seconds slumping carries on after packed sand is loose again, for the last of it to settle.
        private const float AfterPackSeconds = 4f;
        // True while packed sand is softening somewhere (slumping has to keep running).
        public bool Packing { get { return packed.Count > 0; } }
        private bool fullUploadKeepsShape;

        // Edits since the last upload, and the rows they touch.
        private readonly float[] delta;
        private int dirtyY0 = int.MaxValue, dirtyY1 = -1;
        private bool fullUpload;

        // Uploaded edits that a readback in flight won't include yet.
        private class Upload
        {
            public int Frame, Y0, Y1, Count;
            public float[] Rows;   // may be longer than Count (reused)
        }
        private readonly List<Upload> history = new List<Upload>();
        // Reused row buffers for history (allocating one per edited frame made garbage, and GC hitches).
        private readonly List<float[]> spareRows = new List<float[]>();

        private float[] TakeRows(int count)
        {
            for (int i = spareRows.Count - 1; i >= 0; i--)
            {
                if (spareRows[i].Length < count) continue;
                float[] rows = spareRows[i];
                spareRows.RemoveAt(i);
                return rows;
            }
            // Round up to 16 rows so buffers fit later edits of a different size.
            int rowsUp = ((count + width * 16 - 1) / (width * 16)) * width * 16;
            return new float[Mathf.Max(count, rowsUp)];
        }

        private void ReturnRows(Upload u)
        {
            if (u.Rows != null && spareRows.Count < 32) spareRows.Add(u.Rows);
            u.Rows = null;
        }

        private void DropHistoryUpTo(int taken)
        {
            for (int i = history.Count - 1; i >= 0; i--)
            {
                if (history[i].Frame > taken) continue;
                ReturnRows(history[i]);
                history.RemoveAt(i);
            }
        }
        private int frame;
        private int ignoreReadbacksBefore;
        private bool readbackPending;

        public static bool Supported
        {
            get { return SystemInfo.supportsComputeShaders && SystemInfo.supportsAsyncGPUReadback; }
        }

        public GpuSandField(ComputeShader shader, int width, int height)
        {
            this.shader = shader;
            this.width = width;
            this.height = height;
            delta = new float[width * height];
            kAddDelta = shader.FindKernel("AddDelta");
            kSetHeights = shader.FindKernel("SetHeights");
            kFlux = shader.FindKernel("Flux");
            kApply = shader.FindKernel("Apply");
            kToDepth = shader.FindKernel("ToDepth");
            kClearUnsettled = shader.FindKernel("ClearUnsettled");
            kPack = shader.FindKernel("Pack");
            heightsRT = MakeRT(RenderTextureFormat.RFloat, "Sand Heights");
            fluxRT = MakeRT(RenderTextureFormat.ARGBFloat, "Sand Flux");
            fluxDiagRT = MakeRT(RenderTextureFormat.ARGBFloat, "Sand Flux Diagonal");
            movingRT = MakeRT(RenderTextureFormat.RFloat, "Sand Moving");
            firmRT = MakeRT(RenderTextureFormat.RFloat, "Sand Packed Until");
            ClearPacked();
            unsettledBuffer = new ComputeBuffer(5, sizeof(uint));
            // RHalf like the sandbox's own depth textures: linear filtering of 32-bit float isn't guaranteed on
            // mobile GPUs.
            DepthTexture = MakeRT(RenderTextureFormat.RHalf, "Sand Depth Frame");
            DepthTexture.filterMode = FilterMode.Bilinear;
            deltaBuffer = new ComputeBuffer(width * height, sizeof(float));
            shader.SetInt("Width", width);
            shader.SetInt("Height", height);
        }

        private RenderTexture MakeRT(RenderTextureFormat format, string name)
        {
            var rt = new RenderTexture(width, height, 0, format, RenderTextureReadWrite.Linear)
            {
                enableRandomWrite = true,
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                name = name,
            };
            rt.Create();
            return rt;
        }

        public void Release()
        {
            if (heightsRT != null) heightsRT.Release();
            if (fluxRT != null) fluxRT.Release();
            if (fluxDiagRT != null) fluxDiagRT.Release();
            if (movingRT != null) movingRT.Release();
            movingRT = null;
            if (firmRT != null) firmRT.Release();
            firmRT = null;
            if (unsettledBuffer != null) unsettledBuffer.Release();
            fluxDiagRT = null;
            unsettledBuffer = null;
            if (DepthTexture != null) DepthTexture.Release();
            if (deltaBuffer != null) deltaBuffer.Release();
            heightsRT = fluxRT = null;
            DepthTexture = null;
            deltaBuffer = null;
        }

        // A CPU edit of cell i by d (DepthSource has already changed its own copy).
        public void Record(int i, float d)
        {
            delta[i] += d;
            Settled = false;
            unsettledFrame = frame;
            int y = i / width;
            int x = i - y * width;
            editRect = Union(editRect, new RectInt(x, y, 1, 1));
            if (y < dirtyY0) dirtyY0 = y;
            if (y + 1 > dirtyY1) dirtyY1 = y + 1;
        }

        // The whole height field was replaced (new terrain): upload it as it is. keepShape: don't slump the new
        // terrain as a whole (real-world terrain, steeper than sand in places); it only slides where it's edited.
        public void ReplaceAll(bool keepShape = false)
        {
            fullUpload = true;
            fullUploadKeepsShape = keepShape;
            Settled = false;
            unsettledFrame = frame;
        }

        // Nothing packed (a new render texture's contents aren't guaranteed to be zero).
        private void ClearPacked()
        {
            packed.Clear();
            if (firmRT == null) return;
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = firmRT;
            GL.Clear(false, true, Color.clear);
            RenderTexture.active = previous;
        }

        // Pack the sand within radiusCells of (cx, cy) (cells): it holds steep, up to vertical, until `until`
        // (Time.time), softening over the last FirmRampSeconds before that, then it's loose sand again.
        public void Pack(float cx, float cy, float radiusCells, float until)
        {
            if (firmRT == null) return;
            int x0 = Mathf.Max(0, Mathf.FloorToInt(cx - radiusCells)), y0 = Mathf.Max(0, Mathf.FloorToInt(cy - radiusCells));
            int x1 = Mathf.Min(width, Mathf.CeilToInt(cx + radiusCells) + 1), y1 = Mathf.Min(height, Mathf.CeilToInt(cy + radiusCells) + 1);
            if (x1 <= x0 || y1 <= y0) return;
            var rect = new RectInt(x0, y0, x1 - x0, y1 - y0);
            shader.SetInts("RectMin", rect.xMin, rect.yMin);
            shader.SetInts("RectSize", rect.width, rect.height);
            shader.SetFloats("PackCentre", cx, cy);
            shader.SetFloat("PackRadius", radiusCells);
            shader.SetFloat("PackUntil", until);
            shader.SetTexture(kPack, "FirmUntil", firmRT);
            shader.Dispatch(kPack, (rect.width + 7) / 8, (rect.height + 7) / 8, 1);
            // Slides off it spread a little way round it.
            packed.Add(new Packed { Rect = Grow(rect, 12), Until = until });
            Settled = false;
            unsettledFrame = frame;
        }

        // Once a frame, after the edits: upload them, slump, write the depth frame, and read the heights back.
        // Returns true if the depth frame changed.
        public bool Step(float[] heights, bool slump, int iterations, float maxStep01, float rate,
                         float tolerance01, float nearDepth, float farDepth)
        {
            if (deltaBuffer == null) return false;
            int groupsX = (width + 7) / 8, groupsY = (height + 7) / 8;
            bool changed = false;
            bool newTerrain = false;

            if (fullUpload)
            {
                newTerrain = true;
                fullUpload = false;
                deltaBuffer.SetData(heights);
                shader.SetBuffer(kSetHeights, "Delta", deltaBuffer);
                shader.SetTexture(kSetHeights, "Heights", heightsRT);
                shader.SetTexture(kSetHeights, "Moving", movingRT);
                shader.Dispatch(kSetHeights, groupsX, groupsY, 1);
                System.Array.Clear(delta, 0, delta.Length);
                dirtyY0 = int.MaxValue;
                dirtyY1 = -1;
                foreach (Upload u in history) ReturnRows(u);
                history.Clear();
                ignoreReadbacksBefore = frame + 1;   // older readbacks hold the old terrain
                ClearPacked();   // a new terrain has no sandcastles
                slumpRect = depthRect = readbackRect = editsSinceMeasure = Full;
                if (fullUploadKeepsShape) slumpRect = editsSinceMeasure = new RectInt();
                editRect = new RectInt();
                changed = true;
            }
            else if (dirtyY1 > dirtyY0)
            {
                int start = dirtyY0 * width, count = (dirtyY1 - dirtyY0) * width;
                deltaBuffer.SetData(delta, start, start, count);
                shader.SetInt("RowStart", dirtyY0);
                shader.SetInt("RowCount", dirtyY1 - dirtyY0);
                shader.SetBuffer(kAddDelta, "Delta", deltaBuffer);
                shader.SetTexture(kAddDelta, "Heights", heightsRT);
                shader.SetTexture(kAddDelta, "Moving", movingRT);
                shader.Dispatch(kAddDelta, groupsX, (dirtyY1 - dirtyY0 + 7) / 8, 1);
                // Kept until a readback taken after this upload arrives.
                var rows = TakeRows(count);
                System.Array.Copy(delta, start, rows, 0, count);
                history.Add(new Upload { Frame = frame, Y0 = dirtyY0, Y1 = dirtyY1, Rows = rows, Count = count });
                System.Array.Clear(delta, start, count);
                dirtyY0 = int.MaxValue;
                dirtyY1 = -1;
                RectInt editedRect = Grow(editRect, EditMargin);
                editsSinceMeasure = Union(editsSinceMeasure, editedRect);
                slumpRect = Union(slumpRect, editedRect);
                depthRect = Union(depthRect, editedRect);
                editRect = new RectInt();
                changed = true;
            }

            // Packed sand that's softening: keep slumping over it (it can start to slide any time).
            for (int i = packed.Count - 1; i >= 0; i--)
            {
                if (Time.time > packed[i].Until + AfterPackSeconds) { packed.RemoveAt(i); continue; }
                if (slump) slumpRect = Union(slumpRect, packed[i].Rect);
            }
            // Slumping stopped (settled, or DepthSource's time limit): forget the area; the next edit starts a new one.
            if (!slump) slumpRect = new RectInt();
            // Nowhere left where sand could be sliding (and no check on its way): settled.
            if (slump && (slumpRect.width <= 0 || slumpRect.height <= 0) && !unsettledPending) Settled = true;

            // Uploaded edits this frame (before the slump below also counts as a change).
            bool edited = changed;
            if (slump && maxStep01 > 0 && slumpRect.width > 0 && slumpRect.height > 0)
            {
                lastIterations = iterations;
                slumpRect = Grow(slumpRect, GrowPerFrame);
                shader.SetInts("RectMin", slumpRect.xMin, slumpRect.yMin);
                shader.SetInts("RectSize", slumpRect.width, slumpRect.height);
                int fluxX = (slumpRect.width + 7) / 8, fluxY = (slumpRect.height + 7) / 8;
                int applyX = (slumpRect.width + 2 + 7) / 8, applyY = (slumpRect.height + 2 + 7) / 8;
                RectInt touched = Grow(slumpRect, 1);
                depthRect = Union(depthRect, touched);
                readbackRect = Union(readbackRect, touched);
                shader.SetFloat("MaxStep", maxStep01);
                shader.SetFloat("Rate", rate);
                shader.SetFloat("Tolerance", tolerance01);
                shader.SetFloat("Inertia", Mathf.Max(0, Inertia));
                shader.SetFloat("Variability", Mathf.Clamp(Variability, 0, 0.9f));
                shader.SetFloat("Now", Time.time);
                shader.SetFloat("FirmRamp", Mathf.Max(0.01f, FirmRampSeconds));
                shader.SetFloat("FirmLooseTan", Mathf.Tan(Mathf.Clamp(FirmLooseDegrees, 5f, 85f) * Mathf.Deg2Rad));
                shader.SetFloat("FirmMaxTan", Mathf.Tan(Mathf.Clamp(FirmMaxDegrees, FirmLooseDegrees, 89.5f) * Mathf.Deg2Rad));
                shader.SetTexture(kFlux, "FirmUntil", firmRT);
                shader.SetTexture(kFlux, "Moving", movingRT);
                shader.SetTexture(kApply, "Moving", movingRT);
                shader.SetTexture(kFlux, "Heights", heightsRT);
                shader.SetTexture(kFlux, "Fluxes", fluxRT);
                shader.SetTexture(kFlux, "FluxesDiag", fluxDiagRT);
                shader.SetBuffer(kFlux, "Unsettled", unsettledBuffer);
                shader.SetBuffer(kApply, "Unsettled", unsettledBuffer);
                shader.SetTexture(kApply, "Heights", heightsRT);
                shader.SetTexture(kApply, "Fluxes", fluxRT);
                shader.SetTexture(kApply, "FluxesDiag", fluxDiagRT);
                shader.SetBuffer(kClearUnsettled, "Unsettled", unsettledBuffer);
                // Measure how unsettled it is on the last pass of the frame (if the last measurement is back).
                // Sand spilling over the rectangle's edge is noted on every pass of a measured frame (it can pile up
                // there a little each pass); the steepness check only on the last.
                bool measure = !unsettledPending;
                if (measure) shader.Dispatch(kClearUnsettled, 1, 1, 1);
                shader.SetInt("TrackSpill", measure ? 1 : 0);
                for (int it = 0; it < iterations; it++)
                {
                    bool last = it == iterations - 1;
                    shader.SetInt("TrackExcess", last && measure ? 1 : 0);
                    shader.Dispatch(kFlux, fluxX, fluxY, 1);
                    shader.Dispatch(kApply, applyX, applyY, 1);
                }
                if (measure) RequestUnsettled();
                changed = true;
            }

            // A new terrain goes out at once. Edits and sliding go out at most every MinPublishSeconds (each publish
            // reprocesses the whole sandbox and rebuilds its mesh on the GPU, so not every frame), and whatever is
            // left once both stop. Before, a frame with slumping counted as edited, so it published every frame.
            // Digging goes out at the dig rate (every frame by default, so it feels immediate); sliding alone at the
            // slower slide rate.
            if (edited) editPending = true;
            if (edited || (slump && maxStep01 > 0)) depthDirty = true;
            float sincePublish = Time.unscaledTime - lastPublish;
            bool publish = newTerrain || (editPending && sincePublish >= MinEditPublishSeconds)
                           || (depthDirty && sincePublish >= MinPublishSeconds);
            changed = publish;
            if (publish)
            {
                depthDirty = false;
                editPending = false;
                lastPublish = Time.unscaledTime;
                shader.SetFloat("NearDepth", nearDepth);
                shader.SetFloat("FarDepth", farDepth);
                shader.SetTexture(kToDepth, "Heights", heightsRT);
                shader.SetTexture(kToDepth, "Depths", DepthTexture);
                if (depthRect.width > 0 && depthRect.height > 0)
                {
                    shader.SetInts("RectMin", depthRect.xMin, depthRect.yMin);
                    shader.SetInts("RectSize", depthRect.width, depthRect.height);
                    shader.Dispatch(kToDepth, (depthRect.width + 7) / 8, (depthRect.height + 7) / 8, 1);
                    depthRect = new RectInt();
                }
            }
            // The CPU copy follows the GPU (one readback in flight at a time; what changes meanwhile waits).
            if (!readbackPending && readbackRect.width > 0 && readbackRect.height > 0) RequestReadback(heights);
            frame++;
            return changed;
        }

        private int lastIterations = 1;
        // Edits uploaded since the last measurement was requested (so a late measurement doesn't drop them).
        private RectInt editsSinceMeasure;

        private void RequestUnsettled()
        {
            unsettledPending = true;
            editsSinceMeasure = new RectInt();
            int taken = frame;
            AsyncGPUReadback.Request(unsettledBuffer, request =>
            {
                unsettledPending = false;
                if (request.hasError || unsettledBuffer == null) return;
                NativeArray<uint> data = request.GetData<uint>();
                uint bits = data[0];
                LastUnsettled = System.BitConverter.ToSingle(System.BitConverter.GetBytes(bits), 0);
                // Only counts if nothing was edited after this measurement was taken.
                if (taken >= unsettledFrame) Settled = bits == 0;
                // Where sand was still sliding then; it can have moved one cell a pass since (and edits since
                // then are in editRect or were added to slumpRect after `taken`).
                int lag = Mathf.Max(1, frame - taken + 1) * GrowPerFrame + EditMargin;
                RectInt sliding = bits == 0 || data[1] > data[3] ? new RectInt()
                    : new RectInt((int)data[1], (int)data[2], (int)(data[3] - data[1] + 1), (int)(data[4] - data[2] + 1));
                RectInt shrunk = Grow(sliding, lag);
                slumpRect = Union(shrunk, Grow(editsSinceMeasure, lag));
            });
        }

        // Reads back the part of the heights that changed on the GPU (readbackRect) into the CPU copy, then adds
        // the edits made since on top.
        private void RequestReadback(float[] heights)
        {
            readbackPending = true;
            int taken = frame;
            RectInt region = readbackRect;
            readbackRect = new RectInt();
            RenderTexture rt = heightsRT;
            AsyncGPUReadback.Request(rt, 0, region.xMin, region.width, region.yMin, region.height, 0, 1, request =>
            {
                readbackPending = false;
                if (request.hasError || rt != heightsRT || taken < ignoreReadbacksBefore)
                {
                    // Lost: read that part again next time.
                    if (rt == heightsRT && taken >= ignoreReadbacksBefore) readbackRect = Union(readbackRect, region);
                    return;
                }
                NativeArray<float> data = request.GetData<float>();
                if (data.Length != region.width * region.height) return;
                for (int row = 0; row < region.height; row++)
                    NativeArray<float>.Copy(data, row * region.width, heights, (region.yMin + row) * width + region.xMin, region.width);
                // Add back what was edited after the readback was taken: uploads since, and edits not uploaded.
                DropHistoryUpTo(taken);
                foreach (Upload u in history)
                {
                    int y0 = Mathf.Max(u.Y0, region.yMin), y1 = Mathf.Min(u.Y1, region.yMax);
                    for (int y = y0; y < y1; y++)
                    {
                        int rowStart = (y - u.Y0) * width;
                        for (int x = region.xMin; x < region.xMax; x++) heights[y * width + x] += u.Rows[rowStart + x];
                    }
                }
                if (dirtyY1 > dirtyY0)
                {
                    int y0 = Mathf.Max(dirtyY0, region.yMin), y1 = Mathf.Min(dirtyY1, region.yMax);
                    for (int y = y0; y < y1; y++)
                        for (int x = region.xMin; x < region.xMax; x++) heights[y * width + x] += delta[y * width + x];
                }
            });
        }
    }
}
