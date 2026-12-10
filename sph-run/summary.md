# AutoCheck: OK

- Mode: capture, 0.4 min, exit 0
- Source: C:\src\sandbox-checks\sph\QuestSandbox (HEAD @ d81f628, 1 uncommitted files)
- Unity 6000.3.30f1, Direct3D11 / NVIDIA GeForce RTX 2080 SUPER, 1300 frames played
- Script errors: 0, script warnings in Assets: 0
- Shader errors: 0, shader warnings: 0 (see shaders.txt)
- Runtime errors: 0, runtime warnings: 2

## Sand slopes (degrees, steepest step to a neighbouring height sample; the slump should hold this near the angle of repose)
| When | Max | 99th pct | Mound max | Mound peak (m) | Pit depth (m) |
|---|---|---|---|---|---|
| before edits | 47.2 | 39.6 | 46.2 | 0.074 | -0.020 |

## Runtime log (errors and warnings, first 40, deduplicated)
- Warning: [GardeningMode] Couldn't find the mode selector, menus or bucket; no gardening mode (x1, first at frame 0)
- Warning: At GameObject <color=#3366ff><b>PlayerController</b></color>, component <b>FirstPersonLocomotor</b>. The ground could not be found below the locomotor for 10 meters. Velocity will be disabled.A) Add a ground collider under the character controller and/or adjust the CharacterController.LayerMask. (x1, first at frame 0)

## Notes
- Shaders checked under Assets/Sandbox: 18 shaders, 9 compute shaders

## Screenshots
- C:\src\sandbox-checks\sph-run\1_start_top.png
- C:\src\sandbox-checks\sph-run\1_start_front.png
- C:\src\sandbox-checks\sph-run\1_start_side.png
- C:\src\sandbox-checks\sph-run\1_start_closeup.png
- C:\src\sandbox-checks\sph-run\1_start_standing.png
