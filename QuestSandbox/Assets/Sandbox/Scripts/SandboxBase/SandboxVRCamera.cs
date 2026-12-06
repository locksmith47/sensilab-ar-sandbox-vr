//  
//  SandboxVRCamera.cs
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
using UnityEngine.Rendering;

namespace ARSandbox
{
    // Draws the sandbox terrain for a VR (or any perspective) camera, placed in the room at Placement
    // instead of in the projector's sandbox space. The other sandbox cameras (data, contour, projector)
    // keep working in sandbox space; this only changes where this camera sees the terrain.
    //
    // Uses CommandBuffers on camera events, which only exist in the built-in render pipeline. Set the
    // OpenXR render mode to Multi-pass: the sandbox shaders are not single-pass-instanced aware yet.
    [RequireComponent(typeof(Camera))]
    public class SandboxVRCamera : MonoBehaviour
    {
        public Sandbox Sandbox;
        // The sandpit's centre at sand-bed level, in the room. Local +Z runs along the sandbox's long-side "up"
        // direction (data Y), local +Y is up.
        public Transform Placement;
        // Width of the sandpit's long side in metres.
        public float SandpitWidthMetres = 1.0f;
        // Height scale relative to the horizontal scale. 1 = true proportions of the depth data.
        public float VerticalExaggeration = 0.5f;

        private Camera vrCamera;
        private CommandBuffer drawSandboxBuffer;
        private MaterialPropertyBlock propertyBlock;

        private void Start()
        {
            vrCamera = GetComponent<Camera>();
            drawSandboxBuffer = new CommandBuffer();
            drawSandboxBuffer.name = "Draw Sandbox (VR)";
            vrCamera.AddCommandBuffer(CameraEvent.AfterForwardOpaque, drawSandboxBuffer);
            propertyBlock = new MaterialPropertyBlock();
        }
        private void OnDestroy()
        {
            if (vrCamera != null && drawSandboxBuffer != null)
                vrCamera.RemoveCommandBuffer(CameraEvent.AfterForwardOpaque, drawSandboxBuffer);
        }

        private void OnPreRender()
        {
            if (drawSandboxBuffer == null) return;
            drawSandboxBuffer.Clear();
            if (Sandbox == null || !Sandbox.SandboxReady || Placement == null) return;

            Material material;
            int totalVerts;
            Sandbox.GetSandboxProceduralMaterials(out material, out totalVerts);

            propertyBlock.SetMatrix("Mat_Object2World", Placement.localToWorldMatrix * SandboxToPlacement());
            drawSandboxBuffer.DrawProcedural(Matrix4x4.identity, material, 0, MeshTopology.Triangles, totalVerts, 1, propertyBlock);
        }

        // Maps sandbox space (X/Y = data pixels * MESH_XY_STRIDE, Z = depth * MESH_Z_SCALE, larger Z = lower)
        // to Placement's local space in metres: centred on X/Z, sand bed (FarDepth) at Y = 0, up = +Y.
        private Matrix4x4 SandboxToPlacement()
        {
            Point frame = Sandbox.DepthSource.GetFrameSize();
            float width = frame.x * Sandbox.MESH_XY_STRIDE.x;
            float height = frame.y * Sandbox.MESH_XY_STRIDE.y;
            float zBase = Sandbox.DepthSource.FarDepth * Sandbox.MESH_Z_SCALE;

            float s = SandpitWidthMetres / width;
            float sz = s * VerticalExaggeration;

            Matrix4x4 m = Matrix4x4.zero;
            m.m00 = s;   m.m03 = -width / 2 * s;      // x -> x
            m.m12 = -sz; m.m13 = zBase * sz;          // -z -> y
            m.m21 = s;   m.m23 = -height / 2 * s;     // y -> z
            m.m33 = 1;
            return m;
        }
    }
}
