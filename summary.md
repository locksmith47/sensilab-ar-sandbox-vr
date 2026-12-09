# AutoCheck: OK

- Mode: capture, 0.6 min, exit 0
- Source: C:\src\sandbox-checks\garden\QuestSandbox (HEAD @ 228499d, 0 uncommitted files)
- Unity 6000.3.30f1, Direct3D11 / NVIDIA GeForce RTX 2080 SUPER, 833 frames played
- Script errors: 0, script warnings in Assets: 2
- Shader errors: 0, shader warnings: 0 (see shaders.txt)
- Runtime errors: 0, runtime warnings: 1

## Sand slopes (degrees, steepest step to a neighbouring height sample; the slump should hold this near the angle of repose)
| When | Max | 99th pct | Mound max | Mound peak (m) | Pit depth (m) |
|---|---|---|---|---|---|
| before edits | 47.2 | 39.6 | 46.2 | 0.074 | -0.020 |

## Runtime log (errors and warnings, first 40, deduplicated)
- Warning: At GameObject <color=#3366ff><b>PlayerController</b></color>, component <b>FirstPersonLocomotor</b>. The ground could not be found below the locomotor for 10 meters. Velocity will be disabled.A) Add a ground collider under the character controller and/or adjust the CharacterController.LayerMask. (x1, first at frame 0)

## Notes
- Shaders checked under Assets/Sandbox: 13 shaders, 6 compute shaders
- Ran Sandbox > Set Up VR in the shadow copy first
- Garden: Gardening opened; active True, sand only True
- Garden: Seeds dropped 5, planted 5, flowers 16
- Garden: Can flow 0.96, landing uv (0.55, 0.78), wet at landing 0.35
- Garden: Can poured 2.7 s at full; mean wetness 0.042
- Garden: Dug flower: planted False, loose True, uprootings 1
- Garden: Thrown flower, frame 303: held False, free True, resting False, uv (0.66, 0.60), height 0.306
- Garden: Thrown flower, frame 330: held False, free True, resting False, uv (0.45, 0.58), height 0.155
- Garden: Replanted flower: planted True at uv (0.86, 0.40)
- Garden: Thrown flower, frame 400: held False, free True, resting True, uv (0.49, 0.56), height 0.076
- Garden: Thrown flower, frame 460: held False, free True, resting True, uv (0.49, 0.56), height 0.076
- Garden: Sown seeds after watering, sun at 0.42 m, ~6 s at 4x: seedling (2.6, water 0.94, sun 1.00) seedling (2.7, water 0.94, sun 1.00) seedling (2.7, water 0.94, sun 1.00) seedling (2.7, water 0.94, sun 1.00) seedling (2.6, water 0.94, sun 1.00) 

## Screenshots
- C:\src\sandbox-checks\out-garden-3\1_start_top.png
- C:\src\sandbox-checks\out-garden-3\1_start_front.png
- C:\src\sandbox-checks\out-garden-3\1_start_side.png
- C:\src\sandbox-checks\out-garden-3\1_start_closeup.png
- C:\src\sandbox-checks\out-garden-3\1_start_standing.png
- C:\src\sandbox-checks\out-garden-3\5_watering.png
- C:\src\sandbox-checks\out-garden-3\6_lineup.png
- C:\src\sandbox-checks\out-garden-3\6_compare.png
- C:\src\sandbox-checks\out-garden-3\6_sown.png
- C:\src\sandbox-checks\out-garden-3\6_standing.png
- C:\src\sandbox-checks\out-garden-3\6_shelf.png
- C:\src\sandbox-checks\out-garden-3\6_overview.png
