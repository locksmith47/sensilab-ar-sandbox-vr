//
//  WaterCritters.cs
//
//  A bit of life for the water simulation: tiny boats that float on the water and drift with its flow, and fish
//  that now and then leap out of deep pools in an arc and splash back in. Added to the WaterSimulation at runtime,
//  so the scene needn't change, and drawn on the tray (SandboxVRCamera.DrawOnTray) with a handful of instanced
//  draws: one each for boats, fish, splash drops and splash rings.
//
//  The water is droplet rigidbodies in sandbox space, so "where the water is" comes from binning the droplets into
//  a coarse grid a few times a second: per cell, how many droplets there are and their mean velocity across the
//  sand. Boats float where a cell is wet, take up the cells' flow, keep to the water (they bump back off the
//  shore), and are beached when the water drains away. A hand (pinch point or palm) close to a boat pushes it.
//  Fish jump only where a cell and most of its neighbours hold a good pile of droplets (a pool, not a trickle).
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ARSandbox.WaterSimulation
{
    public class WaterCritters : MonoBehaviour
    {
        public WaterSimulation Water;

        public bool ShowBoats = true;
        public bool ShowFish = true;

        // ------ Boats ------
        public int MaxBoats = 3;
        // Hull length on a 1 m tray (everything scales with the tray).
        public float BoatLengthMetres = 0.036f;
        // A new boat is put on the water this often while there are fewer than MaxBoats.
        public float BoatSpawnSeconds = 3f;
        // How much of the water's speed a boat takes up, and the most it goes (metres per second on a 1 m tray).
        [Range(0f, 2f)] public float FlowFollow = 0.9f;
        public float MaxBoatSpeedMetres = 0.15f;
        // A boat left high and dry this long sinks into the sand and a fresh one is launched.
        public float BeachedSeconds = 25f;
        // How hard a hand pushes a boat it comes near (metres per second at contact), and how near counts.
        public float HandPushMetres = 0.25f;
        public float HandReachMetres = 0.03f;

        // ------ Fish ------
        public float FishLengthMetres = 0.022f;
        // Seconds between jumps (random in this range) while there is a deep enough pool.
        public Vector2 FishIntervalSeconds = new Vector2(2.5f, 7f);
        public float FishJumpHeightMetres = 0.05f;
        public Vector2 FishJumpDistanceMetres = new Vector2(0.03f, 0.07f);
        public float FishJumpSeconds = 0.75f;
        // Droplets needed in a cell and its 8 neighbours for a fish to live there, and how many of those 9 cells
        // must be wet (so a fish never jumps out of a thin stream).
        public int FishMinDroplets = 14;
        public int FishMinWetCells = 7;
        public int MaxFishInAir = 2;

        // ------ Water grid ------
        public float GridCellMetres = 0.025f;
        public float GridUpdateHz = 15f;
        // Droplets around a boat (cell + neighbours) for it to count as afloat.
        public int FloatMinDroplets = 2;

        private const string ShaderPath = "WaterCritters/WaterCritter";
        private const int MaxInstances = 64;
        private const int OpaquePass = 0, FadePass = 1;

        private class Boat
        {
            public Vector2 Pos, Vel;            // sandbox units
            public float Heading;               // radians in sandbox x/y
            public float SurfaceZ;              // smoothed sand depth under the boat (sandbox z, larger = lower)
            public float Afloat;                // 0 beached .. 1 floating (eased)
            public float Grow;                  // 0..1, launch and sinking animation
            public float DryTime;
            public bool Sinking;
            public float Phase;
            public Color Colour;
        }

        private class Fish
        {
            public Vector3 Start, End;          // sandbox space, on the sand under the water
            public float T, Duration, Height;   // Height in world metres
            public float Phase;
            public Color Colour;
        }

        private class Drop
        {
            public Vector3 Pos, Vel;            // world
            public Vector3 Up;
            public float FloorAlong;            // stop once below this height along Up
            public float Age, Size;
        }

        private class Ring
        {
            public Vector3 SandboxPos;
            public float Age, Life, Radius;     // Radius in world metres at the end of its life
        }

        private readonly List<Boat> boats = new List<Boat>();
        private readonly List<Fish> fish = new List<Fish>();
        private readonly List<Drop> drops = new List<Drop>();
        private readonly List<Ring> rings = new List<Ring>();

        // Water grid (sandbox x/y).
        private int gridX, gridY;
        private float cellUnits;
        private Vector2 gridOrigin;
        private int[] cellCount;
        private Vector2[] cellFlow;
        private int[] nbCount;          // droplets in the cell and its neighbours
        private int[] nbWet;            // wet cells among the 9
        private readonly List<int> poolCells = new List<int>();
        private readonly List<int> wetCells = new List<int>();
        private int totalDroplets;
        private float nextGridTime;
        private float noWaterTime;

        private float nextBoatTime, nextFishTime;

        // Tray mapping, updated each frame.
        private SandboxVRCamera vrCamera;
        private Matrix4x4 sandboxToWorld, worldToSandbox;
        private Vector3 worldUp;
        private float unitMetres;       // world metres per sandbox unit across the sand
        private float trayScale;        // world metres per "tray metre" (1 unless the tray is scaled)
        private bool haveMapping;

        private HandSculpt hands;
        private bool handsSearched;
        private Transform keyLight;

        private Material material;
        private Mesh boatMesh, fishMesh, dropMesh, ringMesh;
        private MaterialPropertyBlock boatBlock, fishBlock, dropBlock, ringBlock;
        private Matrix4x4[] boatMatrices, fishMatrices, dropMatrices, ringMatrices;
        private Vector4[] boatColours, fishColours, dropColours, ringColours;
        private int boatDraws, fishDraws, dropDraws, ringDraws;
        private bool failed;

        private static readonly Color[] HullColours =
        {
            new Color(0.86f, 0.2f, 0.16f), new Color(0.98f, 0.78f, 0.18f), new Color(0.2f, 0.45f, 0.85f),
            new Color(0.95f, 0.95f, 0.92f), new Color(0.2f, 0.7f, 0.45f), new Color(0.95f, 0.5f, 0.15f),
        };
        private static readonly Color[] FishColours =
        {
            new Color(1f, 0.55f, 0.15f), new Color(0.75f, 0.8f, 0.85f), new Color(0.95f, 0.35f, 0.3f), new Color(0.95f, 0.85f, 0.3f),
        };

        private void OnEnable()
        {
            if (Water == null) Water = GetComponent<WaterSimulation>();
            SandboxVRCamera.DrawOnTray += DrawOnTray;
            nextBoatTime = Time.time + 1.5f;
            nextFishTime = Time.time + Random.Range(FishIntervalSeconds.x, FishIntervalSeconds.y);
        }

        private void OnDisable()
        {
            SandboxVRCamera.DrawOnTray -= DrawOnTray;
            boats.Clear();
            fish.Clear();
            drops.Clear();
            rings.Clear();
            boatDraws = fishDraws = dropDraws = ringDraws = 0;
        }

        private void OnDestroy()
        {
            if (material != null) Destroy(material);
            foreach (Mesh m in new[] { boatMesh, fishMesh, dropMesh, ringMesh }) if (m != null) Destroy(m);
        }

        private bool EnsureResources()
        {
            if (material != null) return true;
            if (failed) return false;
            Shader shader = Resources.Load<Shader>(ShaderPath);
            if (shader == null || !shader.isSupported || !SystemInfo.supportsInstancing)
            {
                Debug.LogWarning("[WaterCritters] Shader missing or instancing unsupported; no boats or fish");
                failed = true;
                return false;
            }
            material = new Material(shader) { name = "Water Critters", enableInstancing = true };
            boatMesh = WaterCritterMeshes.Boat();
            fishMesh = WaterCritterMeshes.Fish();
            dropMesh = WaterCritterMeshes.Drop();
            ringMesh = WaterCritterMeshes.Ring();
            boatBlock = new MaterialPropertyBlock();
            fishBlock = new MaterialPropertyBlock();
            dropBlock = new MaterialPropertyBlock();
            ringBlock = new MaterialPropertyBlock();
            boatMatrices = new Matrix4x4[MaxInstances];
            fishMatrices = new Matrix4x4[MaxInstances];
            dropMatrices = new Matrix4x4[MaxInstances];
            ringMatrices = new Matrix4x4[MaxInstances];
            boatColours = new Vector4[MaxInstances];
            fishColours = new Vector4[MaxInstances];
            dropColours = new Vector4[MaxInstances];
            ringColours = new Vector4[MaxInstances];
            return true;
        }

        private void LateUpdate()
        {
            boatDraws = fishDraws = dropDraws = ringDraws = 0;
            if (Water == null || Water.Sandbox == null || !Water.Sandbox.SandboxReady) return;
            if (!UpdateMapping() || !EnsureResources()) return;

            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            if (Time.time >= nextGridTime)
            {
                nextGridTime = Time.time + 1f / Mathf.Max(1f, GridUpdateHz);
                UpdateWaterGrid();
            }
            noWaterTime = totalDroplets > 0 ? 0f : noWaterTime + dt;

            UpdateBoats(dt);
            UpdateFish(dt);
            UpdateSplashes(dt);
            BuildInstances();
        }

        // ------ Tray mapping ------

        private bool UpdateMapping()
        {
            haveMapping = false;
            if (vrCamera == null)
            {
                vrCamera = FindFirstObjectByType<SandboxVRCamera>();
                if (vrCamera == null) return false;
            }
            if (!vrCamera.TryGetSandboxToWorld(out sandboxToWorld)) return false;
            worldToSandbox = sandboxToWorld.inverse;
            worldUp = sandboxToWorld.MultiplyVector(Vector3.back).normalized;
            unitMetres = sandboxToWorld.MultiplyVector(Vector3.right).magnitude;
            SandboxDescriptor d = Water.Sandbox.GetSandboxDescriptor();
            if (d == null || unitMetres <= 0f) return false;
            float widthUnits = d.MeshEnd.x - d.MeshStart.x;
            trayScale = vrCamera.SandpitWidthMetres > 0f ? unitMetres * widthUnits / vrCamera.SandpitWidthMetres : 1f;
            if (trayScale <= 0f || float.IsNaN(trayScale)) trayScale = 1f;
            haveMapping = true;
            return true;
        }

        private Vector3 ToWorld(Vector3 sandbox)
        {
            return sandboxToWorld.MultiplyPoint3x4(sandbox);
        }

        // Metres on a 1 m tray -> sandbox units across the sand.
        private float Units(float trayMetres)
        {
            return trayMetres * trayScale / unitMetres;
        }

        // ------ Water grid ------

        private void UpdateWaterGrid()
        {
            SandboxDescriptor d = Water.Sandbox.GetSandboxDescriptor();
            float units = Mathf.Max(1f, Units(GridCellMetres));
            int x = Mathf.Clamp(Mathf.CeilToInt((d.MeshEnd.x - d.MeshStart.x) / units), 2, 128);
            int y = Mathf.Clamp(Mathf.CeilToInt((d.MeshEnd.y - d.MeshStart.y) / units), 2, 128);
            if (cellCount == null || x != gridX || y != gridY)
            {
                gridX = x;
                gridY = y;
                cellCount = new int[x * y];
                cellFlow = new Vector2[x * y];
                nbCount = new int[x * y];
                nbWet = new int[x * y];
            }
            cellUnits = units;
            gridOrigin = new Vector2(d.MeshStart.x, d.MeshStart.y);
            System.Array.Clear(cellCount, 0, cellCount.Length);
            System.Array.Clear(cellFlow, 0, cellFlow.Length);

            totalDroplets = 0;
            List<WaterDroplet> droplets = Water.Droplets;
            if (droplets != null)
            {
                for (int i = 0; i < droplets.Count; i++)
                {
                    WaterDroplet droplet = droplets[i];
                    if (droplet == null) continue;
                    Vector3 p = droplet.transform.position;
                    int c = CellAt(new Vector2(p.x, p.y));
                    if (c < 0) continue;
                    cellCount[c]++;
                    Vector3 v = droplet.Velocity;
                    cellFlow[c] += new Vector2(v.x, v.y);
                    totalDroplets++;
                }
            }

            poolCells.Clear();
            wetCells.Clear();
            for (int cy = 0; cy < gridY; cy++)
            {
                for (int cx = 0; cx < gridX; cx++)
                {
                    int count = 0, wet = 0;
                    for (int oy = -1; oy <= 1; oy++)
                    {
                        int ny = cy + oy;
                        if (ny < 0 || ny >= gridY) continue;
                        for (int ox = -1; ox <= 1; ox++)
                        {
                            int nx = cx + ox;
                            if (nx < 0 || nx >= gridX) continue;
                            int n = cellCount[ny * gridX + nx];
                            count += n;
                            if (n > 0) wet++;
                        }
                    }
                    int i = cy * gridX + cx;
                    nbCount[i] = count;
                    nbWet[i] = wet;
                    if (cellCount[i] > 0 && count >= FloatMinDroplets * 3) wetCells.Add(i);
                    if (cellCount[i] > 0 && count >= FishMinDroplets && wet >= FishMinWetCells) poolCells.Add(i);
                }
            }
        }

        private int CellAt(Vector2 sandboxXY)
        {
            if (cellCount == null) return -1;
            int cx = Mathf.FloorToInt((sandboxXY.x - gridOrigin.x) / cellUnits);
            int cy = Mathf.FloorToInt((sandboxXY.y - gridOrigin.y) / cellUnits);
            if (cx < 0 || cy < 0 || cx >= gridX || cy >= gridY) return -1;
            return cy * gridX + cx;
        }

        private Vector2 CellCentre(int cell)
        {
            int cx = cell % gridX, cy = cell / gridX;
            return gridOrigin + new Vector2((cx + 0.5f) * cellUnits, (cy + 0.5f) * cellUnits);
        }

        private bool IsAfloat(Vector2 sandboxXY)
        {
            int c = CellAt(sandboxXY);
            return c >= 0 && nbCount[c] >= FloatMinDroplets && cellCount[c] > 0;
        }

        private bool IsPool(Vector2 sandboxXY)
        {
            int c = CellAt(sandboxXY);
            return c >= 0 && cellCount[c] > 0 && nbCount[c] >= FishMinDroplets && nbWet[c] >= FishMinWetCells;
        }

        // The water's flow at a point: droplet velocities in the cell and its neighbours, weighted by how many.
        private Vector2 FlowAt(Vector2 sandboxXY)
        {
            int c = CellAt(sandboxXY);
            if (c < 0) return Vector2.zero;
            int cx = c % gridX, cy = c / gridX;
            Vector2 sum = Vector2.zero;
            int n = 0;
            for (int oy = -1; oy <= 1; oy++)
            {
                int ny = cy + oy;
                if (ny < 0 || ny >= gridY) continue;
                for (int ox = -1; ox <= 1; ox++)
                {
                    int nx = cx + ox;
                    if (nx < 0 || nx >= gridX) continue;
                    int i = ny * gridX + nx;
                    // The middle counts double, so a boat follows its own patch of water most.
                    int w = (ox == 0 && oy == 0) ? 2 : 1;
                    sum += cellFlow[i] * w;
                    n += cellCount[i] * w;
                }
            }
            return n > 0 ? sum / n : Vector2.zero;
        }

        private float SandZ(Vector2 sandboxXY, float fallback)
        {
            float z = Water.Sandbox.GetDepthFromWorldPos(new Vector3(sandboxXY.x, sandboxXY.y, 0f));
            return z > 0f ? z : fallback;
        }

        // ------ Boats ------

        private void UpdateBoats(float dt)
        {
            if (!ShowBoats)
            {
                boats.Clear();
                return;
            }

            if (boats.Count < MaxBoats && wetCells.Count > 0 && Time.time >= nextBoatTime)
            {
                nextBoatTime = Time.time + BoatSpawnSeconds;
                LaunchBoat();
            }

            float maxSpeed = Units(MaxBoatSpeedMetres);
            float length = Units(BoatLengthMetres);
            SandboxDescriptor d = Water.Sandbox.GetSandboxDescriptor();
            Vector2 min = new Vector2(d.MeshStart.x, d.MeshStart.y) + Vector2.one * length * 0.5f;
            Vector2 max = new Vector2(d.MeshEnd.x, d.MeshEnd.y) - Vector2.one * length * 0.5f;

            for (int i = boats.Count - 1; i >= 0; i--)
            {
                Boat b = boats[i];
                bool afloat = IsAfloat(b.Pos);

                if (afloat)
                {
                    Vector2 target = FlowAt(b.Pos) * FlowFollow;
                    // A lazy wander so a boat on still water isn't frozen.
                    float wander = Mathf.PerlinNoise(b.Phase, Time.time * 0.15f) * Mathf.PI * 4f;
                    target += new Vector2(Mathf.Cos(wander), Mathf.Sin(wander)) * maxSpeed * 0.06f;
                    if (target.magnitude > maxSpeed) target = target.normalized * maxSpeed;
                    b.Vel = Vector2.Lerp(b.Vel, target, 1f - Mathf.Exp(-dt * 2.2f));
                    b.DryTime = 0f;
                }
                else
                {
                    b.Vel *= Mathf.Exp(-dt * 6f);   // aground: scrapes to a halt
                    b.DryTime += dt;
                }

                PushByHands(b, dt, length);

                // Keep apart from the other boats.
                for (int j = 0; j < boats.Count; j++)
                {
                    if (j == i) continue;
                    Vector2 away = b.Pos - boats[j].Pos;
                    float dist = away.magnitude;
                    if (dist < length && dist > 1e-4f) b.Vel += away / dist * (length - dist) * 4f * dt;
                }

                Vector2 next = b.Pos + b.Vel * dt;
                // Stay on the water: bump back off the shore rather than sail onto the sand.
                if (afloat && !IsAfloat(next))
                {
                    b.Vel = -b.Vel * 0.3f;
                    next = b.Pos;
                }
                if (next.x < min.x || next.x > max.x) { b.Vel.x = -b.Vel.x * 0.5f; next.x = Mathf.Clamp(next.x, min.x, max.x); }
                if (next.y < min.y || next.y > max.y) { b.Vel.y = -b.Vel.y * 0.5f; next.y = Mathf.Clamp(next.y, min.y, max.y); }
                b.Pos = next;

                float speed = b.Vel.magnitude;
                if (speed > maxSpeed * 0.04f)
                {
                    float want = Mathf.Atan2(b.Vel.y, b.Vel.x);
                    b.Heading += Mathf.DeltaAngle(b.Heading * Mathf.Rad2Deg, want * Mathf.Rad2Deg) * Mathf.Deg2Rad
                                 * (1f - Mathf.Exp(-dt * 3f));
                }

                b.SurfaceZ = Mathf.Lerp(b.SurfaceZ, SandZ(b.Pos, b.SurfaceZ), 1f - Mathf.Exp(-dt * 6f));
                b.Afloat = Mathf.MoveTowards(b.Afloat, afloat ? 1f : 0f, dt * 1.5f);

                if (!b.Sinking && (b.DryTime > BeachedSeconds || noWaterTime > 3f)) b.Sinking = true;
                b.Grow = Mathf.MoveTowards(b.Grow, b.Sinking ? 0f : 1f, dt * (b.Sinking ? 0.5f : 1.2f));
                if (b.Sinking && b.Grow <= 0f) boats.RemoveAt(i);
            }
        }

        private void LaunchBoat()
        {
            Vector2 pos = Vector2.zero;
            bool found = false;
            // Prefer a spot with room around it, away from the other boats.
            for (int attempt = 0; attempt < 8 && !found; attempt++)
            {
                List<int> source = poolCells.Count > 0 && attempt < 5 ? poolCells : wetCells;
                pos = CellCentre(source[Random.Range(0, source.Count)]);
                found = true;
                foreach (Boat other in boats)
                    if ((other.Pos - pos).magnitude < Units(BoatLengthMetres) * 2f) found = false;
            }
            if (!found) return;
            var b = new Boat
            {
                Pos = pos,
                Heading = Random.Range(0f, Mathf.PI * 2f),
                SurfaceZ = SandZ(pos, 0f),
                Afloat = 1f,
                Phase = Random.Range(0f, 100f),
                Colour = HullColours[Random.Range(0, HullColours.Length)],
            };
            boats.Add(b);
            AddRing(new Vector3(pos.x, pos.y, b.SurfaceZ), 0.025f, 0.8f);
        }

        private void PushByHands(Boat b, float dt, float length)
        {
            if (!handsSearched)
            {
                handsSearched = true;
                hands = FindFirstObjectByType<HandSculpt>();
            }
            if (hands == null) return;
            Vector3 boatWorld = ToWorld(new Vector3(b.Pos.x, b.Pos.y, b.SurfaceZ));
            float reach = HandReachMetres * trayScale;
            for (int h = 0; h < 2; h++)
            {
                bool left = h == 0;
                Vector3 pinch, fist, palmNormal, thumbSide, palm;
                if (hands.TryGetHandFrame(left, out pinch, out fist, out palmNormal, out thumbSide))
                    Push(b, pinch, boatWorld, reach, dt);
                if (hands.TryGetPalm(left, out palm, out palmNormal))
                    Push(b, palm, boatWorld, reach * 1.3f, dt);
            }
        }

        private void Push(Boat b, Vector3 handWorld, Vector3 boatWorld, float reach, float dt)
        {
            Vector3 offset = boatWorld - handWorld;
            float above = Vector3.Dot(offset, worldUp);
            if (above < -reach || above > reach * 0.5f) return;    // hand well above the boat, or under the tray
            Vector3 flat = offset - worldUp * above;
            float dist = flat.magnitude;
            if (dist > reach) return;
            Vector3 dirWorld = dist > 1e-4f ? flat / dist : Random.onUnitSphere;
            Vector3 dirSandbox = worldToSandbox.MultiplyVector(dirWorld);
            Vector2 dir = new Vector2(dirSandbox.x, dirSandbox.y);
            if (dir.sqrMagnitude < 1e-8f) return;
            dir.Normalize();
            float strength = Units(HandPushMetres) * (1f - dist / reach) * (b.Afloat > 0.5f ? 1f : 0.3f);
            b.Vel += dir * strength * dt * 8f;
        }

        // ------ Fish ------

        private void UpdateFish(float dt)
        {
            if (ShowFish && poolCells.Count > 0 && fish.Count < MaxFishInAir && Time.time >= nextFishTime)
            {
                nextFishTime = Time.time + Random.Range(FishIntervalSeconds.x, FishIntervalSeconds.y);
                JumpFish();
            }
            else if (poolCells.Count == 0 && Time.time >= nextFishTime)
            {
                // No pool yet: check again soon, so the first fish doesn't wait a whole interval.
                nextFishTime = Time.time + 1f;
            }

            for (int i = fish.Count - 1; i >= 0; i--)
            {
                Fish f = fish[i];
                f.T += dt / f.Duration;
                if (f.T >= 1f)
                {
                    Splash(f.End, true);
                    fish.RemoveAt(i);
                }
            }
        }

        private void JumpFish()
        {
            Vector2 start = CellCentre(poolCells[Random.Range(0, poolCells.Count)]);
            start += new Vector2(Random.Range(-0.4f, 0.4f), Random.Range(-0.4f, 0.4f)) * cellUnits;
            Vector2 end = start;
            for (int attempt = 0; attempt < 8; attempt++)
            {
                float a = Random.Range(0f, Mathf.PI * 2f);
                float dist = Units(Random.Range(FishJumpDistanceMetres.x, FishJumpDistanceMetres.y));
                Vector2 tryEnd = start + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * dist;
                if (IsPool(tryEnd) || (IsAfloat(tryEnd) && attempt >= 4))
                {
                    end = tryEnd;
                    break;
                }
            }
            if (end == start)
            {
                // Nowhere to land but where it came from: a little hop on the spot.
                float a = Random.Range(0f, Mathf.PI * 2f);
                end = start + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * Units(0.008f);
            }
            float startZ = SandZ(start, 0f), endZ = SandZ(end, startZ);
            var f = new Fish
            {
                Start = new Vector3(start.x, start.y, startZ),
                End = new Vector3(end.x, end.y, endZ),
                Duration = FishJumpSeconds * Random.Range(0.85f, 1.15f),
                Height = FishJumpHeightMetres * Random.Range(0.7f, 1.2f),
                Phase = Random.Range(0f, 10f),
                Colour = FishColours[Random.Range(0, FishColours.Length)],
            };
            fish.Add(f);
            Splash(f.Start, false);
        }

        // Where a fish is (world) part way through its jump.
        private Vector3 FishPosition(Fish f, float t)
        {
            Vector3 a = ToWorld(f.Start), b = ToWorld(f.End);
            return Vector3.Lerp(a, b, t) + worldUp * (f.Height * trayScale * 4f * t * (1f - t));
        }

        // ------ Splashes ------

        private void Splash(Vector3 sandboxPos, bool entry)
        {
            AddRing(sandboxPos, entry ? 0.03f : 0.022f, entry ? 0.9f : 0.7f);
            if (Water != null) Water.AddRipple(sandboxPos, entry ? 0.35f : 0.2f);

            Vector3 centre = ToWorld(sandboxPos);
            Vector3 side = Vector3.Cross(worldUp, Vector3.forward);
            if (side.sqrMagnitude < 1e-4f) side = Vector3.Cross(worldUp, Vector3.right);
            side.Normalize();
            Vector3 side2 = Vector3.Cross(worldUp, side);
            int count = entry ? 9 : 6;
            for (int i = 0; i < count; i++)
            {
                float a = (i + Random.value * 0.6f) * Mathf.PI * 2f / count;
                Vector3 radial = side * Mathf.Cos(a) + side2 * Mathf.Sin(a);
                drops.Add(new Drop
                {
                    Pos = centre + radial * 0.004f * trayScale,
                    Vel = (worldUp * Random.Range(0.25f, 0.5f) + radial * Random.Range(0.06f, 0.16f)) * trayScale,
                    Up = worldUp,
                    FloorAlong = Vector3.Dot(centre, worldUp),
                    Size = Random.Range(0.0025f, 0.0045f) * trayScale,
                });
            }
            while (drops.Count > MaxInstances) drops.RemoveAt(0);
        }

        private void AddRing(Vector3 sandboxPos, float radiusMetres, float life)
        {
            rings.Add(new Ring { SandboxPos = sandboxPos, Life = life, Radius = radiusMetres });
            while (rings.Count > MaxInstances) rings.RemoveAt(0);
        }

        private void UpdateSplashes(float dt)
        {
            const float gravity = 2.2f;   // tray metres / s^2: a slow, toy-like fall
            for (int i = drops.Count - 1; i >= 0; i--)
            {
                Drop d = drops[i];
                d.Age += dt;
                d.Vel -= d.Up * gravity * trayScale * dt;
                d.Pos += d.Vel * dt;
                if (d.Age > 1.5f || (Vector3.Dot(d.Pos, d.Up) < d.FloorAlong && Vector3.Dot(d.Vel, d.Up) < 0f)) drops.RemoveAt(i);
            }
            for (int i = rings.Count - 1; i >= 0; i--)
            {
                rings[i].Age += dt;
                if (rings[i].Age >= rings[i].Life) rings.RemoveAt(i);
            }
        }

        // ------ Drawing ------

        private void BuildInstances()
        {
            if (!haveMapping) return;
            float t = Time.time;

            foreach (Boat b in boats)
            {
                if (boatDraws >= MaxInstances) break;
                if (b.Grow <= 0.001f) continue;
                Vector3 pos = ToWorld(new Vector3(b.Pos.x, b.Pos.y, b.SurfaceZ));
                Vector3 forward = sandboxToWorld.MultiplyVector(new Vector3(Mathf.Cos(b.Heading), Mathf.Sin(b.Heading), 0f));
                forward = Vector3.ProjectOnPlane(forward, worldUp).normalized;
                if (forward.sqrMagnitude < 1e-6f) continue;
                Quaternion rot = Quaternion.LookRotation(forward, worldUp);
                // Bob and rock on the water; lean over when aground.
                float roll = Mathf.Lerp(14f, Mathf.Sin(t * 2.1f + b.Phase) * 6f, b.Afloat);
                float pitch = Mathf.Sin(t * 1.6f + b.Phase * 1.3f) * 4f * b.Afloat;
                rot = rot * Quaternion.Euler(pitch, 0f, roll);
                float length = BoatLengthMetres * trayScale;
                // The mesh's waterline is y = 0 and its keel at -0.12: afloat it sits in the water painted on the
                // sand, aground it rests on its keel. Sinking boats slide down into the sand as they shrink.
                float lift = Mathf.Lerp(0.12f, 0.02f, b.Afloat) * length + Mathf.Sin(t * 2.7f + b.Phase) * 0.0012f * trayScale * b.Afloat;
                if (b.Sinking) lift -= (1f - b.Grow) * 0.3f * length;
                float scale = length * Mathf.SmoothStep(0f, 1f, b.Grow);
                boatMatrices[boatDraws] = Matrix4x4.TRS(pos + worldUp * lift, rot, Vector3.one * scale);
                boatColours[boatDraws] = b.Colour;
                boatDraws++;
            }

            foreach (Fish f in fish)
            {
                if (fishDraws >= MaxInstances) break;
                float ft = Mathf.Clamp01(f.T);
                Vector3 pos = FishPosition(f, ft);
                Vector3 ahead = FishPosition(f, Mathf.Min(1f, ft + 0.02f)) - FishPosition(f, Mathf.Max(0f, ft - 0.02f));
                if (ahead.sqrMagnitude < 1e-10f) ahead = worldUp;
                Vector3 across = Vector3.Cross(ahead, worldUp);
                if (across.sqrMagnitude < 1e-10f) across = Vector3.Cross(ahead, Vector3.right);
                Quaternion rot = Quaternion.LookRotation(ahead.normalized, Vector3.Cross(across, ahead).normalized);
                rot = rot * Quaternion.Euler(0f, Mathf.Sin(t * 28f + f.Phase) * 14f, 0f);   // tail flick
                // Slips out of and back into the water rather than popping.
                float show = Mathf.Clamp01(Mathf.Min(ft, 1f - ft) / 0.08f);
                float scale = FishLengthMetres * trayScale * Mathf.Lerp(0.5f, 1f, show);
                fishMatrices[fishDraws] = Matrix4x4.TRS(pos, rot, Vector3.one * scale);
                fishColours[fishDraws] = f.Colour;
                fishDraws++;
            }

            foreach (Drop d in drops)
            {
                if (dropDraws >= MaxInstances) break;
                float s = d.Size * Mathf.Clamp01(1.4f - d.Age);
                dropMatrices[dropDraws] = Matrix4x4.TRS(d.Pos, Quaternion.identity, Vector3.one * s);
                dropColours[dropDraws] = new Color(0.82f, 0.92f, 1f, 1f);
                dropDraws++;
            }

            foreach (Ring r in rings)
            {
                if (ringDraws >= MaxInstances) break;
                float k = r.Age / r.Life;
                float radius = Mathf.Lerp(0.25f, 1f, 1f - (1f - k) * (1f - k)) * r.Radius * trayScale;
                Vector3 pos = ToWorld(r.SandboxPos) + worldUp * 0.0015f * trayScale;
                Quaternion rot = Quaternion.FromToRotation(Vector3.up, worldUp);
                ringMatrices[ringDraws] = Matrix4x4.TRS(pos, rot, new Vector3(radius, radius, radius));
                ringColours[ringDraws] = new Color(0.9f, 0.96f, 1f, 0.85f * (1f - k));
                ringDraws++;
            }
        }

        private void DrawOnTray(SandboxVRCamera trayCamera, CommandBuffer buffer)
        {
            if (!isActiveAndEnabled || material == null) return;
            Vector4 light = LightDirection();
            Draw(buffer, boatMesh, boatBlock, boatMatrices, boatColours, boatDraws, OpaquePass, light);
            Draw(buffer, fishMesh, fishBlock, fishMatrices, fishColours, fishDraws, OpaquePass, light);
            Draw(buffer, dropMesh, dropBlock, dropMatrices, dropColours, dropDraws, OpaquePass, light);
            Draw(buffer, ringMesh, ringBlock, ringMatrices, ringColours, ringDraws, FadePass, light);
        }

        private void Draw(CommandBuffer buffer, Mesh mesh, MaterialPropertyBlock block, Matrix4x4[] matrices, Vector4[] colours,
                          int count, int pass, Vector4 light)
        {
            if (count <= 0) return;
            block.SetVectorArray("_Color", colours);
            block.SetVector("_LightDir", light);
            buffer.DrawMeshInstanced(mesh, 0, material, pass, matrices, count, block);
        }

        // Towards the room's key light, like the sand and the fire plants.
        private Vector4 LightDirection()
        {
            if (SandboxVRCamera.LightDirectionOverride.sqrMagnitude > 0.5f) return SandboxVRCamera.LightDirectionOverride.normalized;
            if (keyLight == null)
            {
                GameObject go = GameObject.Find(VRRoomLayout.KeyLightName);
                if (go != null) keyLight = go.transform;
                else if (RenderSettings.sun != null) keyLight = RenderSettings.sun.transform;
            }
            Vector3 toLight = keyLight != null ? -keyLight.forward : (Quaternion.Euler(VRRoomLayout.DefaultKeyLightEuler) * Vector3.back);
            return toLight.normalized;
        }

        // For checks.
        public int BoatCount { get { return boats.Count; } }
        public int FishInAir { get { return fish.Count; } }
        public int PoolCellCount { get { return poolCells.Count; } }
        public int WetCellCount { get { return wetCells.Count; } }

        // For checks: throw a fish now, from the deepest pool there is (false if there's no pool).
        public bool JumpFishNow()
        {
            if (poolCells.Count == 0 || !haveMapping) return false;
            JumpFish();
            return true;
        }
    }

    // Small low-poly meshes for the water critters, flat shaded. Colour rgb is the base colour; alpha 1 means "tint
    // with the instance colour" (hull, fish body), 0 keeps the base colour (sail, deck, eyes).
    public static class WaterCritterMeshes
    {
        // About 1 unit long (+Z forward), waterline at y = 0, keel at y = -0.12.
        public static Mesh Boat()
        {
            var b = new Builder();
            Color hull = new Color(1, 1, 1, 1);
            Color deck = new Color(0.72f, 0.52f, 0.32f, 0);
            Color sail = new Color(0.97f, 0.96f, 0.9f, 0);
            Color mast = new Color(0.45f, 0.3f, 0.18f, 0);

            // Hull: deck outline at y = 0.1, narrower bottom at y = -0.12; pointed bow (+Z), square stern.
            Vector3[] top =
            {
                new Vector3(0f, 0.12f, 0.5f), new Vector3(0.16f, 0.1f, 0.25f), new Vector3(0.19f, 0.1f, -0.1f),
                new Vector3(0.15f, 0.1f, -0.42f), new Vector3(-0.15f, 0.1f, -0.42f), new Vector3(-0.19f, 0.1f, -0.1f),
                new Vector3(-0.16f, 0.1f, 0.25f),
            };
            Vector3[] bottom =
            {
                new Vector3(0f, -0.04f, 0.42f), new Vector3(0.08f, -0.12f, 0.2f), new Vector3(0.1f, -0.12f, -0.1f),
                new Vector3(0.08f, -0.1f, -0.38f), new Vector3(-0.08f, -0.1f, -0.38f), new Vector3(-0.1f, -0.12f, -0.1f),
                new Vector3(-0.08f, -0.12f, 0.2f),
            };
            int n = top.Length;
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                b.Quad(top[i], top[j], bottom[j], bottom[i], hull);
            }
            // Bottom and deck (fans).
            for (int i = 1; i < n - 1; i++)
            {
                b.Tri(bottom[0], bottom[i + 1], bottom[i], hull);
                b.Tri(top[0], top[i], top[i + 1], deck);
            }

            // Mast and a triangular sail, plus a small jib.
            Vector3 foot = new Vector3(0f, 0.1f, 0.05f);
            b.Box(foot + new Vector3(0, 0.33f, 0), new Vector3(0.025f, 0.66f, 0.025f), mast);
            Vector3 head = foot + new Vector3(0, 0.62f, 0);
            Vector3 boomEnd = new Vector3(0f, 0.16f, -0.36f);
            b.TwoSided(head, foot + new Vector3(0, 0.06f, -0.01f), boomEnd, sail);
            b.TwoSided(head + new Vector3(0, -0.08f, 0.01f), new Vector3(0f, 0.13f, 0.46f), foot + new Vector3(0, 0.08f, 0.02f), sail);
            return b.ToMesh("Water Boat");
        }

        // About 1 unit long (+Z forward), a fat diamond body with a forked tail and two dark eyes.
        public static Mesh Fish()
        {
            var b = new Builder();
            Color body = new Color(1, 1, 1, 1);
            Color belly = new Color(0.98f, 0.95f, 0.88f, 0);
            Color fin = new Color(0.85f, 0.85f, 0.85f, 1);
            Color eye = new Color(0.05f, 0.05f, 0.08f, 0);

            Vector3 nose = new Vector3(0, 0, 0.5f), tailJoin = new Vector3(0, 0, -0.25f);
            Vector3 top = new Vector3(0, 0.17f, 0.05f), bottom = new Vector3(0, -0.14f, 0.08f);
            Vector3 right = new Vector3(0.11f, 0.01f, 0.08f), left = new Vector3(-0.11f, 0.01f, 0.08f);
            // Front half.
            b.Tri(nose, top, right, body);
            b.Tri(nose, left, top, body);
            b.Tri(nose, right, bottom, belly);
            b.Tri(nose, bottom, left, belly);
            // Back half.
            b.Tri(tailJoin, right, top, body);
            b.Tri(tailJoin, top, left, body);
            b.Tri(tailJoin, bottom, right, belly);
            b.Tri(tailJoin, left, bottom, belly);
            // Tail fin and dorsal fin (thin, two-sided).
            b.TwoSided(tailJoin, new Vector3(0, 0.2f, -0.5f), new Vector3(0, 0.02f, -0.38f), fin);
            b.TwoSided(tailJoin, new Vector3(0, 0.02f, -0.38f), new Vector3(0, -0.17f, -0.48f), fin);
            b.TwoSided(top, new Vector3(0, 0.24f, -0.12f), new Vector3(0, 0.1f, -0.15f), fin);
            // Eyes.
            b.Box(new Vector3(0.075f, 0.05f, 0.3f), new Vector3(0.02f, 0.04f, 0.04f), eye);
            b.Box(new Vector3(-0.075f, 0.05f, 0.3f), new Vector3(0.02f, 0.04f, 0.04f), eye);
            return b.ToMesh("Water Fish");
        }

        // An octahedron 1 unit across.
        public static Mesh Drop()
        {
            var b = new Builder();
            Color c = new Color(1, 1, 1, 1);
            Vector3 u = Vector3.up * 0.5f, d = Vector3.down * 0.5f;
            Vector3[] r = { Vector3.right * 0.5f, Vector3.forward * 0.5f, Vector3.left * 0.5f, Vector3.back * 0.5f };
            for (int i = 0; i < 4; i++)
            {
                Vector3 a = r[i], e = r[(i + 1) % 4];
                b.Tri(u, e, a, c);
                b.Tri(d, a, e, c);
            }
            return b.ToMesh("Water Splash Drop");
        }

        // A flat ring in the XZ plane, outer radius 1, facing up.
        public static Mesh Ring()
        {
            var b = new Builder();
            Color c = new Color(1, 1, 1, 1);
            const int segments = 20;
            const float inner = 0.8f;
            for (int i = 0; i < segments; i++)
            {
                float a0 = i * Mathf.PI * 2f / segments, a1 = (i + 1) * Mathf.PI * 2f / segments;
                Vector3 o0 = new Vector3(Mathf.Cos(a0), 0, Mathf.Sin(a0)), o1 = new Vector3(Mathf.Cos(a1), 0, Mathf.Sin(a1));
                b.Quad(o0 * inner, o1 * inner, o1, o0, c);
            }
            return b.ToMesh("Water Splash Ring");
        }

        private class Builder
        {
            private readonly List<Vector3> verts = new List<Vector3>();
            private readonly List<Vector3> normals = new List<Vector3>();
            private readonly List<Color> colours = new List<Color>();
            private readonly List<int> tris = new List<int>();

            // Winding doesn't matter: the shader draws both faces and lights the side facing the light.
            public void Tri(Vector3 a, Vector3 b, Vector3 c, Color colour)
            {
                Vector3 n = Vector3.Cross(b - a, c - a).normalized;
                tris.Add(verts.Count); verts.Add(a); normals.Add(n); colours.Add(colour);
                tris.Add(verts.Count); verts.Add(b); normals.Add(n); colours.Add(colour);
                tris.Add(verts.Count); verts.Add(c); normals.Add(n); colours.Add(colour);
            }

            // Thin sheets (sail, fins): the shader draws both faces and lights whichever faces the light.
            public void TwoSided(Vector3 a, Vector3 b, Vector3 c, Color colour)
            {
                Tri(a, b, c, colour);
            }

            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color colour)
            {
                Tri(a, b, c, colour);
                Tri(a, c, d, colour);
            }

            public void Box(Vector3 centre, Vector3 size, Color colour)
            {
                Vector3 h = size * 0.5f;
                Vector3[] p = new Vector3[8];
                for (int i = 0; i < 8; i++)
                    p[i] = centre + new Vector3((i & 1) != 0 ? h.x : -h.x, (i & 2) != 0 ? h.y : -h.y, (i & 4) != 0 ? h.z : -h.z);
                Quad(p[0], p[2], p[3], p[1], colour);   // -z
                Quad(p[4], p[5], p[7], p[6], colour);   // +z
                Quad(p[0], p[4], p[6], p[2], colour);   // -x
                Quad(p[1], p[3], p[7], p[5], colour);   // +x
                Quad(p[2], p[6], p[7], p[3], colour);   // +y
                Quad(p[0], p[1], p[5], p[4], colour);   // -y
            }

            public Mesh ToMesh(string name)
            {
                var mesh = new Mesh { name = name };
                mesh.SetVertices(verts);
                mesh.SetNormals(normals);
                mesh.SetColors(colours);
                mesh.SetTriangles(tris, 0);
                mesh.RecalculateBounds();
                return mesh;
            }
        }
    }
}
