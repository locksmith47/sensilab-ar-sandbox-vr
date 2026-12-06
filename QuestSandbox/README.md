# QuestSandbox (Unity 6.3)

This is the Quest 3 version of the AR Sandbox. It's being ported from the Unity 2017 project in the repo root, which stays there for reference until the port is done.

## Current state

- The Kinect is gone. `DepthSource` (on the scene's `KinectManager` GameObject) supplies the depth frame. It has three modes:
  - **MockDepthFile** (default) replays `MockData/DepthData.txt`.
  - **HeightMapTexture** reads a greyscale height map, where white is highest. The texture must have Read/Write enabled.
  - **Flat** gives a flat sand bed.
- `DepthSource.ApplyBrush(uv, radius, amount)` raises or lowers the sand at runtime. The VR sculpting tools will call it.
- Projector calibration is turned off. The sandbox uses the whole frame, and the depth range comes from `DepthSource.NearDepth` and `FarDepth`.
- Still on the built-in render pipeline with no XR. The first goal is for it to compile and run on the desktop in Unity 6.3. URP, OpenXR and the Meta SDK come next.

## Opening it

1. In Unity Hub, go to **Projects > Add > Add project from disk** and pick this `QuestSandbox` folder. Open it with **6000.3.x**.
2. Unity creates `Packages/` and the rest of `ProjectSettings/`. If the API Updater asks to update scripts, accept.
3. Open `Assets/Sandbox/Scenes/SandboxScene.unity` and press Play. You should see the mock sand frame with contour lines.
4. Commit the generated `Packages/` and `ProjectSettings/` folders. `Library/` is git-ignored.

If anything fails to compile, copy the Console errors back to the thread.

## Next steps (from the plan)

1. Install URP and convert the materials and shaders.
2. Install OpenXR and the Meta XR SDK (Core and Interaction), then run Meta's Project Setup Tool for Android/Quest.
3. Replace the top-down projector cameras with a 3D sandpit mesh inside the Blender frame.
4. Add hand sculpting through `DepthSource.ApplyBrush`, a world-space settings panel, and passthrough.
