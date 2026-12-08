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
        private readonly int kAddDelta, kSetHeights, kFlux, kApply, kToDepth, kClearUnsettled;
        private RenderTexture heightsRT, fluxRT, fluxDiagRT, movingRT;
        private ComputeBuffer deltaBuffer, unsettledBuffer;
        private bool unsettledPending;
        private int unsettledFrame = -1;

        // False until a check on the GPU finds no sand steeper than the angle of repose (beyond a tolerance)
        // after the last edit.
        public bool Settled { get; private set; }
        // Share of the step undisturbed sand holds beyond the limit, and the per-spot spread of the limit.
        public float Inertia, Variability;
        // When only slumping changed the sand, write the depth frame out at most this often (seconds).
        public float MinPublishSeconds;
        private bool depthDirty;
        private float lastPublish = -100f;
        // The largest excess step (normalised height) the last check found.
        public float LastUnsettled { get; private set; }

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
            heightsRT = MakeRT(RenderTextureFormat.RFloat, "Sand Heights");
            fluxRT = MakeRT(RenderTextureFormat.ARGBFloat, "Sand Flux");
            fluxDiagRT = MakeRT(RenderTextureFormat.ARGBFloat, "Sand Flux Diagonal");
            movingRT = MakeRT(RenderTextureFormat.RFloat, "Sand Moving");
            unsettledBuffer = new ComputeBuffer(1, sizeof(uint));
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
            if (y < dirtyY0) dirtyY0 = y;
            if (y + 1 > dirtyY1) dirtyY1 = y + 1;
        }

        // The whole height field was replaced (new terrain): upload it as it is.
        public void ReplaceAll()
        {
            fullUpload = true;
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

            if (fullUpload)
            {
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
                changed = true;
            }

            if (slump && maxStep01 > 0)
            {
                shader.SetFloat("MaxStep", maxStep01);
                shader.SetFloat("Rate", rate);
                shader.SetFloat("Tolerance", tolerance01);
                shader.SetFloat("Inertia", Mathf.Max(0, Inertia));
                shader.SetFloat("Variability", Mathf.Clamp(Variability, 0, 0.9f));
                shader.SetTexture(kFlux, "Moving", movingRT);
                shader.SetTexture(kApply, "Moving", movingRT);
                shader.SetTexture(kFlux, "Heights", heightsRT);
                shader.SetTexture(kFlux, "Fluxes", fluxRT);
                shader.SetTexture(kFlux, "FluxesDiag", fluxDiagRT);
                shader.SetBuffer(kFlux, "Unsettled", unsettledBuffer);
                shader.SetTexture(kApply, "Heights", heightsRT);
                shader.SetTexture(kApply, "Fluxes", fluxRT);
                shader.SetTexture(kApply, "FluxesDiag", fluxDiagRT);
                shader.SetBuffer(kClearUnsettled, "Unsettled", unsettledBuffer);
                // Measure how unsettled it is on the last pass of the frame (if the last measurement is back).
                bool measure = !unsettledPending;
                for (int it = 0; it < iterations; it++)
                {
                    bool last = it == iterations - 1;
                    if (last && measure) shader.Dispatch(kClearUnsettled, 1, 1, 1);
                    shader.SetInt("TrackExcess", last && measure ? 1 : 0);
                    shader.Dispatch(kFlux, groupsX, groupsY, 1);
                    shader.Dispatch(kApply, groupsX, groupsY, 1);
                }
                if (measure) RequestUnsettled();
                changed = true;
            }

            // Edits and new terrains go out at once; slump-only changes at most every MinPublishSeconds, and
            // whatever is left once slumping stops.
            bool edited = changed;
            if (slump && maxStep01 > 0) depthDirty = true;
            bool publish = edited || (depthDirty && (!slump || Time.unscaledTime - lastPublish >= MinPublishSeconds));
            changed = publish;
            if (publish)
            {
                depthDirty = false;
                lastPublish = Time.unscaledTime;
                shader.SetFloat("NearDepth", nearDepth);
                shader.SetFloat("FarDepth", farDepth);
                shader.SetTexture(kToDepth, "Heights", heightsRT);
                shader.SetTexture(kToDepth, "Depths", DepthTexture);
                shader.Dispatch(kToDepth, groupsX, groupsY, 1);
                if (!readbackPending) RequestReadback(heights);
            }
            frame++;
            return changed;
        }

        private void RequestUnsettled()
        {
            unsettledPending = true;
            int taken = frame;
            AsyncGPUReadback.Request(unsettledBuffer, request =>
            {
                unsettledPending = false;
                if (request.hasError || unsettledBuffer == null) return;
                uint bits = request.GetData<uint>()[0];
                LastUnsettled = System.BitConverter.ToSingle(System.BitConverter.GetBytes(bits), 0);
                // Only counts if nothing was edited after this measurement was taken.
                if (taken >= unsettledFrame) Settled = bits == 0;
            });
        }

        private void RequestReadback(float[] heights)
        {
            readbackPending = true;
            int taken = frame;
            RenderTexture rt = heightsRT;
            AsyncGPUReadback.Request(rt, 0, request =>
            {
                readbackPending = false;
                if (request.hasError || rt != heightsRT || taken < ignoreReadbacksBefore) return;
                NativeArray<float> data = request.GetData<float>();
                if (data.Length != heights.Length) return;
                data.CopyTo(heights);
                // Add back what was edited after the readback was taken: uploads since, and edits not uploaded.
                DropHistoryUpTo(taken);
                foreach (Upload u in history)
                {
                    int start = u.Y0 * width;
                    for (int k = 0; k < u.Count; k++) heights[start + k] += u.Rows[k];
                }
                if (dirtyY1 > dirtyY0)
                {
                    for (int k = dirtyY0 * width; k < dirtyY1 * width; k++) heights[k] += delta[k];
                }
            });
        }
    }
}
