# AutoCheck: OK

- Mode: capture, 0.5 min, exit 0
- Source: C:\src\sandbox-checks\mould\QuestSandbox (HEAD @ 9b3d1e4, 0 uncommitted files)
- Unity 6000.3.30f1, Direct3D11 / NVIDIA GeForce RTX 2080 SUPER, 4568 frames played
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
- Shaders checked under Assets/Sandbox: 12 shaders, 6 compute shaders
- Ran Sandbox > Set Up VR in the shadow copy first
- Mould: Castle spot uv (0.50, 0.42), sand 0.075 m above the bed; bucket full True
- Mould: Rim on the sand: planted True, clumps poured on the way down 0
- Mould: Lifted 16 cm: castles made 1, bucket full False, clumps poured while moulding 0
- Mould: 3_castle_00s: peak 0.123 m above the sand, steepest 87 deg, 95% under 83 deg, 1790 cells over 60 deg
- Mould: 3_castle_04s: peak 0.123 m above the sand, steepest 88 deg, 95% under 83 deg, 1954 cells over 60 deg
- Mould: 3_castle_12s: peak 0.123 m above the sand, steepest 88 deg, 95% under 83 deg, 2507 cells over 60 deg
- Mould: 3_castle_20s: peak 0.123 m above the sand, steepest 88 deg, 95% under 80 deg, 2902 cells over 60 deg
- Mould: 3_castle_28s: peak 0.123 m above the sand, steepest 85 deg, 95% under 70 deg, 1995 cells over 60 deg
- Mould: 3_castle_36s: peak 0.123 m above the sand, steepest 69 deg, 95% under 57 deg, 305 cells over 60 deg
- Mould: 3_castle_48s: peak 0.094 m above the sand, steepest 51 deg, 95% under 44 deg, 0 cells over 60 deg
- Mould: 3_castle_60s: peak 0.094 m above the sand, steepest 51 deg, 95% under 44 deg, 0 cells over 60 deg
- Mould: Before refilling: full False
- Mould: Turned upright: full True
- Mould: Tipped 125 deg, 35 cm above the sand for 40 frames: clumps in flight 31 (were 0)

## Screenshots
- C:\src\sandbox-checks\mould-out2\1_start_top.png
- C:\src\sandbox-checks\mould-out2\1_start_front.png
- C:\src\sandbox-checks\mould-out2\1_start_side.png
- C:\src\sandbox-checks\mould-out2\1_start_closeup.png
- C:\src\sandbox-checks\mould-out2\1_start_standing.png
- C:\src\sandbox-checks\mould-out2\1_planted_closeup.png
- C:\src\sandbox-checks\mould-out2\2_lifted_closeup.png
- C:\src\sandbox-checks\mould-out2\3_castle_00s_closeup.png
- C:\src\sandbox-checks\mould-out2\3_castle_00s_low.png
- C:\src\sandbox-checks\mould-out2\3_castle_00s_top.png
- C:\src\sandbox-checks\mould-out2\3_castle_00s_map.png
- C:\src\sandbox-checks\mould-out2\3_castle_00s_standing.png
- C:\src\sandbox-checks\mould-out2\3_castle_04s_closeup.png
- C:\src\sandbox-checks\mould-out2\3_castle_04s_low.png
- C:\src\sandbox-checks\mould-out2\3_castle_12s_closeup.png
- C:\src\sandbox-checks\mould-out2\3_castle_12s_low.png
- C:\src\sandbox-checks\mould-out2\3_castle_20s_closeup.png
- C:\src\sandbox-checks\mould-out2\3_castle_20s_low.png
- C:\src\sandbox-checks\mould-out2\3_castle_28s_closeup.png
- C:\src\sandbox-checks\mould-out2\3_castle_28s_low.png
- C:\src\sandbox-checks\mould-out2\3_castle_36s_closeup.png
- C:\src\sandbox-checks\mould-out2\3_castle_36s_low.png
- C:\src\sandbox-checks\mould-out2\3_castle_48s_closeup.png
- C:\src\sandbox-checks\mould-out2\3_castle_48s_low.png
- C:\src\sandbox-checks\mould-out2\3_castle_60s_closeup.png
- C:\src\sandbox-checks\mould-out2\3_castle_60s_low.png
- C:\src\sandbox-checks\mould-out2\3_castle_60s_top.png
