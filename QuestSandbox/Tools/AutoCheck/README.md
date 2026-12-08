# AutoCheck

A self-check for the QuestSandbox Unity project that runs without a headset and without touching the Unity editor you have open. Claude uses it (over Remote Control on the PC) to catch compile errors and look at the sandpit before you test on the Quest 3.

```powershell
powershell -ExecutionPolicy Bypass -File QuestSandbox\Tools\AutoCheck\autocheck.ps1 -Mode compile
powershell -ExecutionPolicy Bypass -File QuestSandbox\Tools\AutoCheck\autocheck.ps1 -Mode capture
```

## What it does

1. Mirrors `Assets`, `Packages` and `ProjectSettings` from the project, as they are on disk (uncommitted changes included), into a shadow copy at `%LOCALAPPDATA%\SandboxAutoCheck\shadow\QuestSandbox`. The shadow copy has its own `Library`, so this works while the editor has the real project open. The first run imports the whole project (about 3 minutes on this PC); later runs only reimport what changed.
2. Copies `AutoCheck.cs` into the shadow copy's `Assets/_AutoCheck/Editor`. It isn't in the project's own Assets, so it works on any branch and never appears in your editor.
3. Runs Unity in batch mode (with the GPU, for Android, like the editor) and calls `ARSandbox.AutoCheck.AutoCheckRunner.Run`.
   - **compile**: script errors and warnings from the log, and `ShaderUtil` errors and warnings for every shader and compute shader under `Assets/Sandbox`.
   - **capture**: the same, then it opens `SandboxVR`, enters Play mode with XR initialisation switched off and time stepped at 1/72 s a frame, and:
     - after `-WarmupFrames` (120), records slopes and takes screenshots (`1_start_*`);
     - raises a tall steep mound at uv (0.3, 0.5) and digs a pit at (0.7, 0.5) through `DepthSource.ApplyBrush`, then takes `2_edited_*`;
     - after `-SettleFrames` (300) takes `3_settled_*` and records slopes again, so you can see the sand slump to the angle of repose.
   - Each set has `top` (orthographic), `front` (40°), `side` (30°), `closeup` (low over the mound, for contour lines) and `standing` (eyes 0.8 m above the sand, 0.45 m back from the near edge, 90° field of view).
4. Writes `summary.md`, `result.json`, `compile.txt`, `shaders.txt`, `unity.log` and the PNGs to `%LOCALAPPDATA%\SandboxAutoCheck\runs\<time>-<mode>` (or `-OutDir`).

Exit code: 0 ok, 1 runtime errors logged in Play mode, 2 shader errors, 3 harness failure or timeout, 4 script compile errors.

## Options

| Option | Default | |
|---|---|---|
| `-Mode` | `capture` | `compile` or `capture` |
| `-ProjectPath` | this script's `QuestSandbox` | Check another checkout |
| `-OutDir` | timestamped run folder | |
| `-Scene` | `Assets/Sandbox/Scenes/SandboxVR.unity` | |
| `-WarmupFrames`, `-SettleFrames` | 120, 300 | At 72 frames a second |
| `-NoEdits` | off | Skip the mound and pit |
| `-XR` | off | Leave XR initialisation on |
| `-Size` | `1600x900` | Screenshot size |
| `-TimeoutMinutes` | 60 | Unity is killed after this |

## Limits

- No headset or XR runtime: hand tracking, passthrough and the Quest's GPU aren't tested. The screenshots are from the PC GPU (DX11) with the built-in pipeline.
- It checks what's on disk. Unsaved changes in the open editor aren't included.
- If a branch doesn't have this folder, run the script from a copy of it and pass `-ProjectPath`.
