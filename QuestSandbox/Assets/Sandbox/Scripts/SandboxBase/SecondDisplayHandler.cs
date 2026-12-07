//  
//  SecondDisplayHandler.cs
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

using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace ARSandbox
{
    public class SecondDisplayHandler : MonoBehaviour
    {
        public Camera MainCamera;
        public Camera UICamera;
        public Canvas UICanvas;

        public bool MockUsingSecondScreen = true;

        [Header("VR settings panel")]
        // When on, the settings UI that used to go to the second monitor is shown on a
        // world-space panel instead (for VR). Off by default so the desktop build is unchanged.
        public bool UseWorldSpacePanel = false;
        // Where the panel goes, e.g. an empty GameObject beside the sandpit. Its forward axis should
        // point away from the user (a world-space canvas faces along -forward).
        public Transform PanelAnchor;
        // Physical width of the panel. Height follows the canvas's 16:9 reference resolution.
        // Set at startup by VRRoomLayout (its defaults live in code).
        public float PanelWidthMetres = VRRoomLayout.DefaultPanelWidthMetres;
        // Resolution text is rasterised at, per canvas unit (one unit = one pixel of the 1920-wide layout).
        // Dynamic font textures have no mipmaps, so rasterising far finer than the headset shows the panel
        // (the old value was 4) makes glyphs shimmer and smear. About 1 to 2 suits a panel ~1 m away.
        [Range(1f, 4f)]
        public float PanelDynamicPixelsPerUnit = 1.5f;
        public static bool USING_ONLY_PROJECTOR { get; private set; }
        public static bool USING_SECOND_SCREEN { get; private set; }

        private void Start()
        {
            if (UseWorldSpacePanel)
            {
                SetUpWorldSpacePanel();
                return;
            }

            if (Display.displays.Length > 1)
            {
                Display.displays[1].Activate();
                USING_ONLY_PROJECTOR = false;
                USING_SECOND_SCREEN = true;

            }
            else if (MockUsingSecondScreen)
            {
                USING_ONLY_PROJECTOR = false;
                USING_SECOND_SCREEN = true;

            }
            else
            {
                MainCamera.targetDisplay = 0;

                // Hide the UI if no second screen found.
                UICamera.targetDisplay = 1;
                UICanvas.targetDisplay = 1;

                USING_ONLY_PROJECTOR = true;
                USING_SECOND_SCREEN = false;
            }
        }

        // The sandbox preview RawImages use an opaque Unlit/Texture material (fine in screen space, where depth
        // is ignored). In world space it draws in the opaque queue and writes depth, then the transparent
        // panel Image behind it draws over it on the same plane and z-fights. Swap any non-UI material on the
        // canvas's graphics back to the default UI material (null), which draws in hierarchy order.
        private void UseUIMaterialsInWorldSpace()
        {
            foreach (Graphic graphic in UICanvas.GetComponentsInChildren<Graphic>(true))
            {
                Material material = graphic.material;
                if (material == null || material == graphic.defaultMaterial) continue;
                if (material.shader != null && material.shader.name.StartsWith("UI/")) continue;
                graphic.material = null;
            }
        }

        private void SetUpWorldSpacePanel()
        {
            // The settings UI behaves as if a second screen exists (touch-style menus, no projector-only paths).
            USING_ONLY_PROJECTOR = false;
            USING_SECOND_SCREEN = true;

            // Panel size and placement, box colours and the key light, from VRRoomLayout's defaults.
            VRRoomLayout layout = FindFirstObjectByType<VRRoomLayout>();
            if (layout == null) layout = gameObject.AddComponent<VRRoomLayout>();
            layout.Apply(this);

            Vector2 referenceSize = new Vector2(1920, 1080);
            CanvasScaler scaler = UICanvas.GetComponent<CanvasScaler>();
            if (scaler != null)
            {
                referenceSize = scaler.referenceResolution;
                // CanvasScaler resizes screen-space canvases only; in world space it would fight our sizing.
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
                scaler.dynamicPixelsPerUnit = PanelDynamicPixelsPerUnit;
            }

            UICanvas.renderMode = RenderMode.WorldSpace;
            UseUIMaterialsInWorldSpace();
            UICanvas.worldCamera = Camera.main;

            RectTransform rect = UICanvas.GetComponent<RectTransform>();
            rect.sizeDelta = referenceSize;
            float scale = PanelWidthMetres / referenceSize.x;
            rect.localScale = new Vector3(scale, scale, scale);

            if (PanelAnchor != null)
            {
                rect.SetParent(PanelAnchor, false);
                rect.localPosition = Vector3.zero;
                rect.localRotation = Quaternion.identity;
            }
        }
    }
}
