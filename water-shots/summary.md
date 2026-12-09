# AutoCheck: OK

- Mode: capture, 0.8 min, exit 0
- Source: C:\src\sandbox-checks\water-critters\QuestSandbox (HEAD @ 9cfc176, 1 uncommitted files)
- Unity 6000.3.30f1, Direct3D11 / NVIDIA GeForce RTX 2080 SUPER, 1300 frames played
- Script errors: 0, script warnings in Assets: 2
- Shader errors: 0, shader warnings: 0 (see shaders.txt)
- Runtime errors: 0, runtime warnings: 3

## Sand slopes (degrees, steepest step to a neighbouring height sample; the slump should hold this near the angle of repose)
| When | Max | 99th pct | Mound max | Mound peak (m) | Pit depth (m) |
|---|---|---|---|---|---|
| before edits | 51.2 | 43.9 | 50.4 | 0.014 | -0.020 |

## Runtime log (errors and warnings, first 40, deduplicated)
- Warning: [GardeningMode] Couldn't find the mode selector, menus or bucket; no gardening mode (x1, first at frame 0)
- Warning: At GameObject <color=#3366ff><b>PlayerController</b></color>, component <b>FirstPersonLocomotor</b>. The ground could not be found below the locomotor for 10 meters. Velocity will be disabled.A) Add a ground collider under the character controller and/or adjust the CharacterController.LayerMask. (x1, first at frame 0)
- Warning: The referenced script (Unknown) on this Behaviour is missing! (x1, first at frame 3)

## Notes
- Shaders checked under Assets/Sandbox: 17 shaders, 8 compute shaders

## Screenshots
- C:\Users\lachs\AppData\Local\SandboxAutoCheck\runs\20261210-085121-capture\1_start_top.png
- C:\Users\lachs\AppData\Local\SandboxAutoCheck\runs\20261210-085121-capture\1_start_front.png
- C:\Users\lachs\AppData\Local\SandboxAutoCheck\runs\20261210-085121-capture\1_start_side.png
- C:\Users\lachs\AppData\Local\SandboxAutoCheck\runs\20261210-085121-capture\1_start_closeup.png
- C:\Users\lachs\AppData\Local\SandboxAutoCheck\runs\20261210-085121-capture\1_start_standing.png
