//
//  RealTerrain.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;

namespace ARSandbox.RealTerrain
{
    // Real places in the sandpit: search for a place (or pick a sample), and its real heights are downloaded and
    // become the sand, with satellite imagery (or the street map) draped over it. The simulations then run on it
    // like on any sand, and it can be dug and built on.
    //
    // Heights come from AWS Terrain Tiles, imagery from Sentinel-2 cloudless (EOX) or OpenStreetMap, places from
    // Nominatim (see MapTiles and PlaceSearch for the sources and their usage rules). Tiles are cached on the
    // device, so a place loads again without the internet.
    //
    // Not a mode: the main menu's "Real Places" button opens its page, and the terrain stays while simulations run.
    // "Back to Sand" puts the generated test terrain back. While a real place is loaded the sandbox's smoothing is
    // off (it would blur away the detail), and the terrain doesn't slump as a whole (only where it's dug).
    public class RealTerrain : MonoBehaviour
    {
        public static RealTerrain Instance { get; private set; }

        public SandboxVRCamera VRCamera;
        public DepthSource DepthSource;

        // Width of real ground across the tray (the "Area" slider picks one).
        public static readonly float[] AreaKmSteps = { 0.5f, 1f, 2f, 3f, 5f, 8f, 12f, 20f, 30f, 50f, 80f };
        public int AreaIndex = 4;
        // Height exaggeration over true scale ("Height" slider).
        public float Exaggeration = 2f;
        public const float MinExaggeration = 1f, MaxExaggeration = 100f;
        // The tallest the terrain may stand above its lowest point, metres in the tray. Exaggeration is lowered to
        // fit if needed (the status line says by how much).
        public float MaxReliefMetres = 0.25f;
        // Sand left under the lowest point, metres, so there's something to dig.
        public float BaseMetres = 0.02f;
        // The sea floor is flattened to this depth below sea level (the terrain tiles' sea depths are coarse, and
        // deep ocean would squash the land's relief flat).
        public float SeaFloorMetres = -40f;
        public bool Satellite = true;
        public bool ShowHeightMap = false;
        // Height-map samples per tray width the tiles are chosen for (about the sand grid's width).
        public const int TargetSamples = 512;
        public const int TerrainMaxTiles = 8, ImageMaxTiles = 6;   // per side
        public const int ImageSamplesPerHeight = 2;

        [Serializable]
        public struct SamplePlace
        {
            public string Name;
            public double Lat, Lon;
            public int AreaIndex;
            public float Exaggeration;
        }
        public SamplePlace[] Samples = DefaultSamples;
        // Shipped in the landmark pack (heights + satellite at their own area), so they load without the internet.
        public static readonly SamplePlace[] DefaultSamples =
        {
            new SamplePlace { Name = "Uluru", Lat = -25.3444, Lon = 131.0369, AreaIndex = 5, Exaggeration = 3f },
            new SamplePlace { Name = "Mount Fuji", Lat = 35.3606, Lon = 138.7274, AreaIndex = 8, Exaggeration = 1.5f },
            new SamplePlace { Name = "Grand Canyon", Lat = 36.0840, Lon = -112.1100, AreaIndex = 7, Exaggeration = 1.5f },
            new SamplePlace { Name = "Wilpena Pound", Lat = -31.5330, Lon = 138.6050, AreaIndex = 7, Exaggeration = 3f },
            new SamplePlace { Name = "Mount St Helens", Lat = 46.1912, Lon = -122.1944, AreaIndex = 6, Exaggeration = 2f },
            new SamplePlace { Name = "Three Sisters, Blue Mountains", Lat = -33.7320, Lon = 150.3120, AreaIndex = 5, Exaggeration = 2f },
            new SamplePlace { Name = "Matterhorn", Lat = 45.9763, Lon = 7.6586, AreaIndex = 5, Exaggeration = 1f },
            new SamplePlace { Name = "Tongariro", Lat = -39.1570, Lon = 175.6320, AreaIndex = 7, Exaggeration = 2f },
        };

        public bool Loaded { get; private set; }
        public bool Busy { get; private set; }
        public string PlaceName { get; private set; }
        public double Lat { get; private set; }
        public double Lon { get; private set; }
        public string Status { get; private set; }
        // The exaggeration actually used (lower than Exaggeration if the place was too tall for the tray).
        public float UsedExaggeration { get; private set; }
        public float AreaKm { get { return AreaKmSteps[Mathf.Clamp(AreaIndex, 0, AreaKmSteps.Length - 1)]; } }
        public event Action Changed;

        private const string PrefPrefix = "RealTerrain/";
        private UI_MenuManager menuManager;
        private GameObject page;
        private int loadVersion;
        private int sampleIndex = -1;
        private float savedBlur = -1, savedDsBlur = -1;

        // Last loaded heights (metres), FrameWidth x FrameHeight, to re-apply a new exaggeration without downloading.
        private float[] elevations;
        private Texture2D imageTexture;
        // Image uv = ImageOffset + ImageScale * sandpit uv.
        private Vector2 imageOffset, imageScale;
        private float reapplyAt = -1, reloadAt = -1, reimageAt = -1;

        // ------ Startup ------
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AddToScene()
        {
            if (FindFirstObjectByType<RealTerrain>(FindObjectsInactive.Include) != null) return;
            var menus = FindFirstObjectByType<UI_MenuManager>(FindObjectsInactive.Include);
            var vr = FindFirstObjectByType<SandboxVRCamera>(FindObjectsInactive.Include);
            if (menus == null || vr == null || vr.Sandbox == null || vr.Sandbox.DepthSource == null)
            {
                if (menus != null || vr != null)
                    Debug.LogWarning("[RealTerrain] Couldn't find the menus or sandbox; no real places");
                return;
            }
            var go = new GameObject("RealTerrain");
            go.transform.SetParent(vr.Sandbox.transform.parent, false);
            go.AddComponent<RealTerrain>().Build(menus, vr);
        }

        private void Build(UI_MenuManager menus, SandboxVRCamera vr)
        {
            Instance = this;
            menuManager = menus;
            VRCamera = vr;
            DepthSource = vr.Sandbox.DepthSource;
            AreaIndex = Mathf.Clamp(PlayerPrefs.GetInt(PrefPrefix + "AreaIndex", AreaIndex), 0, AreaKmSteps.Length - 1);
            Exaggeration = Mathf.Clamp(PlayerPrefs.GetFloat(PrefPrefix + "Exaggeration", Exaggeration), MinExaggeration, MaxExaggeration);
            Satellite = PlayerPrefs.GetInt(PrefPrefix + "Satellite", Satellite ? 1 : 0) == 1;
            ShowHeightMap = PlayerPrefs.GetInt(PrefPrefix + "ShowHeightMap", ShowHeightMap ? 1 : 0) == 1;
            Status = "Search for a place, or try a sample";
            if (!BuildMainMenuButton()) Debug.LogWarning("[RealTerrain] Couldn't add the Real Places button to the main menu");
            page = UI_RealTerrainMenu.Build(this, menus);

            string root = MapTiles.CacheRoot;
            Task.Run(() => MapTiles.PruneCache(root, 300));
        }

        // A copy of the Wind Simulation button, under it.
        private bool BuildMainMenuButton()
        {
            if (menuManager.UI_MainMenu == null) return false;
            Transform wind = Volcano.VolcanoMode.FindDeep(menuManager.UI_MainMenu.transform, "WindSimulationBtn");
            if (wind == null) return false;
            GameObject copy = Instantiate(wind.gameObject, wind.parent, false);
            copy.name = "RealPlacesBtn";
            copy.SetActive(true);
            copy.transform.SetSiblingIndex(wind.GetSiblingIndex() + 1);
            foreach (Text text in copy.GetComponentsInChildren<Text>(true)) text.text = "Real Places";
            Button button = copy.GetComponentInChildren<Button>(true);
            if (button == null) return false;
            button.onClick = new Button.ButtonClickedEvent();
            button.onClick.AddListener(Open);
            return true;
        }

        public void Open()
        {
            if (page != null) menuManager.OpenCustomMenu("Real Places", page);
        }

        private void OnDestroy()
        {
            Shader.SetGlobalFloat("_SandImageAmount", 0f);
            SandboxVRCamera.HideMapForImagery = false;
            SandboxVRCamera.ContoursOnImagery = false;
            SandboxVRCamera.LayerGroundScale = 0;
            SandboxVRCamera.LayerImageTint = 0;
            SandPhysics.FreezeSlopes = false;
            if (imageTexture != null) Destroy(imageTexture);
            if (Instance == this) Instance = null;
        }

        // ------ Settings (from the page) ------
        public void SetAreaIndex(int index)
        {
            index = Mathf.Clamp(index, 0, AreaKmSteps.Length - 1);
            if (index == AreaIndex) return;
            AreaIndex = index;
            PlayerPrefs.SetInt(PrefPrefix + "AreaIndex", AreaIndex);
            PlayerPrefs.Save();
            if (Loaded || Busy) reloadAt = Time.unscaledTime + 0.8f;   // after the slider stops
            NotifyChanged();
        }

        public void SetExaggeration(float value)
        {
            Exaggeration = Mathf.Clamp(value, MinExaggeration, MaxExaggeration);
            PlayerPrefs.SetFloat(PrefPrefix + "Exaggeration", Exaggeration);
            PlayerPrefs.Save();
            if (Loaded) reapplyAt = Time.unscaledTime + 0.3f;
            NotifyChanged();
        }

        public void SetSatellite(bool on)
        {
            if (Satellite == on) return;
            Satellite = on;
            PlayerPrefs.SetInt(PrefPrefix + "Satellite", on ? 1 : 0);
            PlayerPrefs.Save();
            if (Loaded) reimageAt = Time.unscaledTime + 0.2f;
            NotifyChanged();
        }

        public void SetShowHeightMap(bool on)
        {
            ShowHeightMap = on;
            PlayerPrefs.SetInt(PrefPrefix + "ShowHeightMap", on ? 1 : 0);
            PlayerPrefs.Save();
            ApplyImagery();
            NotifyChanged();
        }

        private void NotifyChanged()
        {
            if (Changed != null) Changed();
        }

        private void Update()
        {
            float now = Time.unscaledTime;
            if (reloadAt > 0 && now >= reloadAt) { reloadAt = -1; reapplyAt = -1; reimageAt = -1; Load(PlaceName, Lat, Lon); }
            if (reapplyAt > 0 && now >= reapplyAt && !Busy) { reapplyAt = -1; ApplyHeights(); UpdateStatus(); }
            if (reimageAt > 0 && now >= reimageAt && !Busy) { reimageAt = -1; StartCoroutine(LoadImagery(loadVersion)); }

            // Keep the imagery on the tray as it moves.
            if (Loaded && imageTexture != null && VRCamera != null && VRCamera.Placement != null)
            {
                Vector2 size = VRCamera.SandpitSizeMetres();
                Matrix4x4 toSandpit = Matrix4x4.Translate(new Vector3(0.5f, 0f, 0.5f))
                                      * Matrix4x4.Scale(new Vector3(1f / size.x, 1f, 1f / size.y))
                                      * VRCamera.Placement.worldToLocalMatrix;
                Matrix4x4 toImage = Matrix4x4.Translate(new Vector3(imageOffset.x, 0f, imageOffset.y))
                                    * Matrix4x4.Scale(new Vector3(imageScale.x, 1f, imageScale.y));
                Shader.SetGlobalMatrix("_SandImageMatrix", toImage * toSandpit);
            }
        }

        // ------ Searching ------
        public void Search(string query)
        {
            if (string.IsNullOrWhiteSpace(query)) return;
            int version = ++loadVersion;
            Busy = true;
            Status = "Searching for " + query + "...";
            NotifyChanged();
            StartCoroutine(PlaceSearch.Search(query, (place, error) =>
            {
                if (version != loadVersion) return;
                Busy = false;
                if (place == null)
                {
                    Status = error;
                    NotifyChanged();
                    return;
                }
                Load(place.Value.Name, place.Value.Lat, place.Value.Lon);
            }));
        }

        public void NextSample()
        {
            if (Samples == null || Samples.Length == 0) return;
            sampleIndex = (sampleIndex + 1) % Samples.Length;
            LoadSample(sampleIndex);
        }

        public void LoadSample(int index)
        {
            SamplePlace s = Samples[Mathf.Clamp(index, 0, Samples.Length - 1)];
            AreaIndex = Mathf.Clamp(s.AreaIndex, 0, AreaKmSteps.Length - 1);
            Exaggeration = Mathf.Clamp(s.Exaggeration, MinExaggeration, MaxExaggeration);
            PlayerPrefs.SetInt(PrefPrefix + "AreaIndex", AreaIndex);
            PlayerPrefs.SetFloat(PrefPrefix + "Exaggeration", Exaggeration);
            PlayerPrefs.Save();
            Load(s.Name, s.Lat, s.Lon);
        }

        // ------ Loading ------
        public void Load(string name, double lat, double lon)
        {
            PlaceName = string.IsNullOrEmpty(name) ? string.Format("{0:F3}, {1:F3}", lat, lon) : name;
            Lat = lat;
            Lon = lon;
            reloadAt = reapplyAt = reimageAt = -1;
            StartCoroutine(LoadRoutine(++loadVersion));
        }

        public struct Area
        {
            public int Zoom;
            public Vector2d Centre;      // global pixels at Zoom
            public double HalfW, HalfH;  // pixels at Zoom
            public int TileX0, TileY0, TilesX, TilesY;
        }

        // The tray's area in tile pixels at a zoom chosen so a tile pixel is about `metresPerSample` of ground.
        private Area AreaAt(double metresPerSample, int maxZoom, int maxTilesPerSide)
        {
            Vector2 size = VRCamera.SandpitSizeMetres();
            return AreaFor(Lat, Lon, AreaKm * 1000.0, size.y / size.x, metresPerSample, maxZoom, maxTilesPerSide);
        }

        // Also used by the landmark pack builder (Editor/LandmarkPackBuilder), so it fetches the same tiles.
        public static Area AreaFor(double lat, double lon, double widthM, double aspect, double metresPerSample,
                                   int maxZoom, int maxTilesPerSide)
        {
            double heightM = widthM * aspect;
            double zf = Math.Log(MapTiles.MetresPerPixel(lat, 0) / Math.Max(0.01, metresPerSample), 2);
            int z = Mathf.Clamp((int)Math.Round(zf), 0, maxZoom);
            Area a = new Area();
            while (true)
            {
                a.Zoom = z;
                a.Centre = MapTiles.LatLonToPixel(lat, lon, z);
                double mpp = MapTiles.MetresPerPixel(lat, z);
                a.HalfW = widthM / 2 / mpp;
                a.HalfH = heightM / 2 / mpp;
                a.TileX0 = (int)Math.Floor((a.Centre.x - a.HalfW) / MapTiles.TileSize);
                a.TileY0 = (int)Math.Floor((a.Centre.y - a.HalfH) / MapTiles.TileSize);
                a.TilesX = (int)Math.Floor((a.Centre.x + a.HalfW) / MapTiles.TileSize) - a.TileX0 + 1;
                a.TilesY = (int)Math.Floor((a.Centre.y + a.HalfH) / MapTiles.TileSize) - a.TileY0 + 1;
                if ((a.TilesX <= maxTilesPerSide && a.TilesY <= maxTilesPerSide) || z == 0) break;
                z--;
            }
            return a;
        }

        public static List<MapTiles.Request> Requests(MapTiles.Source source, Area a)
        {
            var list = new List<MapTiles.Request>();
            int n = 1 << a.Zoom;
            for (int ty = 0; ty < a.TilesY; ty++)
                for (int tx = 0; tx < a.TilesX; tx++)
                {
                    int y = a.TileY0 + ty;
                    if (y < 0 || y >= n) continue;
                    int x = ((a.TileX0 + tx) % n + n) % n;   // wraps round the date line
                    list.Add(new MapTiles.Request { Source = source, Z = a.Zoom, X = x, Y = y });
                }
            return list;
        }

        private IEnumerator LoadRoutine(int version)
        {
            Busy = true;
            Status = "Loading " + PlaceName + "...";
            NotifyChanged();
            while (!DepthSource.StreamStarted()) yield return null;
            Func<bool> cancelled = () => version != loadVersion;

            // Heights.
            Point frame = DepthSource.GetFrameSize();
            Area a = AreaAt(AreaKm * 1000.0 / TargetSamples, MapTiles.MaxZoom(MapTiles.Source.Terrain), TerrainMaxTiles);
            List<MapTiles.Request> tiles = Requests(MapTiles.Source.Terrain, a);
            yield return MapTiles.FetchAll(tiles, 4, cancelled);
            if (cancelled()) yield break;

            int mw = a.TilesX * MapTiles.TileSize, mh = a.TilesY * MapTiles.TileSize;
            var mosaic = new float[mw * mh];
            int missing = 0;
            var decode = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            int n = 1 << a.Zoom;
            foreach (MapTiles.Request r in tiles)
            {
                int tx = (((r.X - a.TileX0) % n) + n) % n, ty = r.Y - a.TileY0;
                if (r.Data == null || !decode.LoadImage(r.Data) || decode.width != MapTiles.TileSize)
                {
                    missing++;
                    continue;
                }
                Color32[] px = decode.GetPixels32();   // bottom row first
                for (int y = 0; y < MapTiles.TileSize; y++)
                {
                    int src = (MapTiles.TileSize - 1 - y) * MapTiles.TileSize;
                    int dst = (ty * MapTiles.TileSize + y) * mw + tx * MapTiles.TileSize;
                    for (int x = 0; x < MapTiles.TileSize; x++)
                    {
                        Color32 c = px[src + x];
                        mosaic[dst + x] = c.r * 256f + c.g + c.b / 256f - 32768f;
                    }
                }
                yield return null;   // spread the decoding over frames
                if (cancelled()) { Destroy(decode); yield break; }
            }
            Destroy(decode);
            if (missing == tiles.Count)
            {
                Busy = false;
                string error = null;
                foreach (var r in tiles) if (r.Error != null) { error = r.Error; break; }
                Status = "Couldn't download " + PlaceName + (error != null ? " (" + error + ")" : "") + ". Is the headset online?";
                Debug.LogWarning("[RealTerrain] " + Status);
                NotifyChanged();
                yield break;
            }

            // Resample onto the sand grid (off the main thread).
            int fw = frame.x, fh = frame.y;
            float seaFloor = SeaFloorMetres;
            double ox = a.Centre.x - a.HalfW - a.TileX0 * MapTiles.TileSize;
            double oy = a.Centre.y + a.HalfH - a.TileY0 * MapTiles.TileSize;   // the sandpit's v = 0 edge (south)
            double sx = 2 * a.HalfW / fw, sy = 2 * a.HalfH / fh;
            float[] grid = new float[fw * fh];
            Task task = Task.Run(() =>
            {
                for (int y = 0; y < fh; y++)
                {
                    double my = oy - (y + 0.5) * sy - 0.5;
                    for (int x = 0; x < fw; x++)
                    {
                        double mx = ox + (x + 0.5) * sx - 0.5;
                        grid[y * fw + x] = Mathf.Max(seaFloor, Bilinear(mosaic, mw, mh, mx, my));
                    }
                }
            });
            while (!task.IsCompleted) yield return null;
            if (task.IsFaulted) { Debug.LogException(task.Exception); Busy = false; yield break; }
            if (cancelled()) yield break;

            elevations = grid;
            Loaded = true;
            ApplyHeights();
            SetSmoothing(false);
            if (missing > 0) Debug.LogWarning("[RealTerrain] " + missing + " of " + tiles.Count + " height tiles missing");
            Debug.Log(string.Format("[RealTerrain] {0} ({1:F4}, {2:F4}): {3} km, height tiles z{4} {5}x{6} ({7} cached, {8} from the pack)",
                PlaceName, Lat, Lon, AreaKm, a.Zoom, a.TilesX, a.TilesY, tiles.FindAll(t => t.FromCache).Count, tiles.FindAll(t => t.FromPack).Count));

            yield return LoadImagery(version);
        }

        // Bilinear sample of a row-major mosaic (y down) at pixel-centre coordinates.
        private static float Bilinear(float[] m, int w, int h, double x, double y)
        {
            x = Math.Max(0, Math.Min(w - 1.001, x));
            y = Math.Max(0, Math.Min(h - 1.001, y));
            int x0 = (int)x, y0 = (int)y;
            float fx = (float)(x - x0), fy = (float)(y - y0);
            int i = y0 * w + x0;
            float top = m[i] + (m[i + 1] - m[i]) * fx;
            float bottom = m[i + w] + (m[i + w + 1] - m[i + w]) * fx;
            return top + (bottom - top) * fy;
        }

        private IEnumerator LoadImagery(int version)
        {
            Func<bool> cancelled = () => version != loadVersion;
            Busy = true;
            MapTiles.Source source = Satellite ? MapTiles.Source.Satellite : MapTiles.Source.StreetMap;
            Status = "Loading " + (Satellite ? "satellite imagery" : "the street map") + " of " + PlaceName + "...";
            NotifyChanged();

            // About two image pixels per sand sample, within ImageMaxTiles a side.
            Area a = AreaAt(AreaKm * 1000.0 / (TargetSamples * ImageSamplesPerHeight), MapTiles.MaxZoom(source), ImageMaxTiles);
            List<MapTiles.Request> tiles = Requests(source, a);
            yield return MapTiles.FetchAll(tiles, source == MapTiles.Source.StreetMap ? 2 : 4, cancelled);
            if (cancelled()) yield break;

            int mw = a.TilesX * MapTiles.TileSize, mh = a.TilesY * MapTiles.TileSize;
            var texture = new Texture2D(mw, mh, TextureFormat.RGBA32, true) { name = "Real Terrain Imagery" };
            var fill = new Color32[MapTiles.TileSize * MapTiles.TileSize];
            for (int i = 0; i < fill.Length; i++) fill[i] = new Color32(128, 128, 120, 255);
            var decode = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            int n = 1 << a.Zoom, loaded = 0;
            string error = null;
            foreach (MapTiles.Request r in tiles)
            {
                int tx = (((r.X - a.TileX0) % n) + n) % n, ty = r.Y - a.TileY0;
                // Texture rows go up from the bottom (south): the first tile row is at the top.
                int px = tx * MapTiles.TileSize, py = (a.TilesY - 1 - ty) * MapTiles.TileSize;
                bool ok = r.Data != null && decode.LoadImage(r.Data) && decode.width == MapTiles.TileSize
                          && decode.height == MapTiles.TileSize;
                if (ok)
                {
                    if (decode.format != TextureFormat.RGBA32)
                    {
                        // LoadImage gives RGB24 for JPEGs.
                        Color32[] c = decode.GetPixels32();
                        texture.SetPixels32(px, py, MapTiles.TileSize, MapTiles.TileSize, c);
                    }
                    else texture.SetPixels32(px, py, MapTiles.TileSize, MapTiles.TileSize, decode.GetPixels32());
                    loaded++;
                }
                else
                {
                    texture.SetPixels32(px, py, MapTiles.TileSize, MapTiles.TileSize, fill);
                    if (r.Error != null) error = r.Error;
                }
                yield return null;
                if (cancelled()) { Destroy(decode); Destroy(texture); yield break; }
            }
            Destroy(decode);
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Trilinear;
            texture.anisoLevel = 8;
            texture.Apply(true, true);   // no CPU copy kept

            if (imageTexture != null) Destroy(imageTexture);
            imageTexture = loaded > 0 ? texture : null;
            if (loaded == 0) Destroy(texture);

            // Image uv of the sandpit's corners.
            double left = a.Centre.x - a.HalfW - a.TileX0 * MapTiles.TileSize;
            double bottom = a.TileY0 * MapTiles.TileSize + mh - (a.Centre.y + a.HalfH);   // from the texture's bottom
            imageOffset = new Vector2((float)(left / mw), (float)(bottom / mh));
            imageScale = new Vector2((float)(2 * a.HalfW / mw), (float)(2 * a.HalfH / mh));
            ApplyImagery();
            Busy = false;
            Debug.Log(string.Format("[RealTerrain] {0}: {1} tiles z{2} {3}x{4}, {5} loaded ({6} cached, {8} from the pack){7}",
                PlaceName, source, a.Zoom, a.TilesX, a.TilesY, loaded, tiles.FindAll(t => t.FromCache).Count,
                error != null ? ", error " + error : "", tiles.FindAll(t => t.FromPack).Count));
            UpdateStatus(loaded == 0 ? "no imagery" + (error != null ? " (" + error + ")" : "") : null);
        }

        // Heights from the elevations, the area and the exaggeration.
        private void ApplyHeights()
        {
            if (elevations == null) return;
            float min = float.MaxValue, max = float.MinValue;
            foreach (float e in elevations)
            {
                if (e < min) min = e;
                if (e > max) max = e;
            }
            float metresPerUnit = VRCamera.HeightToMetres(1f);
            float trayPerGround = VRCamera.SandpitWidthMetres / (AreaKm * 1000f);   // true scale
            float relief = (max - min) * trayPerGround * Exaggeration;
            float fit = relief > MaxReliefMetres ? MaxReliefMetres / relief : 1f;
            UsedExaggeration = Exaggeration * fit;
            float scale = trayPerGround * UsedExaggeration / metresPerUnit;
            // Contours at round real heights: a round interval (about ContourTarget lines over the place), and the
            // bed at a multiple of it, so every line (k intervals above the bed) is a round height. Labels in metres.
            float depthRange = DepthSource.FarDepth - DepthSource.NearDepth;   // mm-like units per height 1
            float unitsPerMetre = scale * depthRange;
            float interval = NiceInterval(Mathf.Max(MinContourUnits / unitsPerMetre, (max - min) / ContourTarget));
            float bedElevation = Mathf.Floor((min - BaseMetres / metresPerUnit / scale) / interval) * interval;
            float base01 = (min - bedElevation) * scale;
            SetContours(interval * unitsPerMetre, bedElevation, interval);
            // Stretched a long way (flat places), the height data's noise (a few metres) becomes spikes: take it out,
            // more the more it's stretched. Real landforms that tall are wider than a few samples, so they stay.
            float noiseInTray = DataNoiseMetres * trayPerGround * UsedExaggeration;
            float[] source = elevations;
            Point frame = DepthSource.GetFrameSize();
            if (noiseInTray > NoiseVisibleMetres && frame.x * frame.y == elevations.Length)
            {
                source = Median3(elevations, frame.x, frame.y);
                // A Gaussian up to NoiseBlurMetres of ground (the data's noise is blobs a few of its 30-90 m
                // samples wide), growing with how far the noise shows above NoiseVisibleMetres.
                float t = Mathf.Clamp01((noiseInTray / NoiseVisibleMetres - 1f) / 4f);
                float sigmaPx = t * NoiseBlurMetres / (AreaKm * 1000f / frame.x);
                if (sigmaPx > 0.5f) source = Gaussian(source, frame.x, frame.y, Mathf.Min(sigmaPx, 12f));
                lastDenoise = Mathf.RoundToInt(sigmaPx * AreaKm * 1000f / frame.x);
            }
            else lastDenoise = 0;
            var heights = new float[elevations.Length];
            for (int i = 0; i < heights.Length; i++) heights[i] = base01 + (source[i] - min) * scale;
            DepthSource.LoadHeights(heights, true);
            SandboxVRCamera.LayerGroundScale = trayPerGround * UsedExaggeration;
            lowestMetres = min;
            highestMetres = max;
        }
        private float lowestMetres, highestMetres;

        // Ground height in metres at a point of the height map (0..1 across, in the frame's own row order), for
        // checks that compare contour labels with the real heights under them. NaN with no place loaded.
        public float ElevationAt(Vector2 uv)
        {
            Point frame = DepthSource.GetFrameSize();
            if (elevations == null || frame.x * frame.y != elevations.Length) return float.NaN;
            int x = Mathf.Clamp(Mathf.FloorToInt(uv.x * frame.x), 0, frame.x - 1);
            int y = Mathf.Clamp(Mathf.FloorToInt(uv.y * frame.y), 0, frame.y - 1);
            return elevations[y * frame.x + x];
        }

        // ------ Contours in real metres ------
        public float ContourTarget = 10f;      // about this many contour lines over a place
        public float MinContourUnits = 10f;    // contour spacing at least this (sandbox depth mm), so lines don't crowd
        private float savedContourSpacing = -1;
        private TopographyLabelManager labelManager;

        private static float NiceInterval(float metres)
        {
            float[] steps = { 1, 2, 2.5f, 5 };
            float p = Mathf.Pow(10, Mathf.Floor(Mathf.Log10(Mathf.Max(0.1f, metres))));
            foreach (float s in steps) if (s * p >= metres) return s * p;
            return 10 * p;
        }

        // Major contours every `units` of sandbox depth from the bed, labelled bed + k * interval metres.
        private void SetContours(float units, float bedElevation, float interval)
        {
            Sandbox sandbox = VRCamera.Sandbox;
            if (savedContourSpacing < 0) savedContourSpacing = sandbox.MajorContourSpacing;
            sandbox.UI_ChangeMajorContourSpacing(units * 2f);   // the slider's value is twice the spacing
            TopographyLabel.TextOverride = k =>
            {
                float metres = bedElevation + k * interval;
                return (interval < 1f ? metres.ToString("0.0") : metres.ToString("0")) + " m";
            };
            RefreshLabels();
        }

        private void RestoreContours()
        {
            TopographyLabel.TextOverride = null;
            if (savedContourSpacing > 0) VRCamera.Sandbox.UI_ChangeMajorContourSpacing(savedContourSpacing * 2f);
            savedContourSpacing = -1;
            RefreshLabels();
        }

        private void RefreshLabels()
        {
            if (labelManager == null) labelManager = FindFirstObjectByType<TopographyLabelManager>(FindObjectsInactive.Include);
            if (labelManager == null || !VRCamera.Sandbox.SandboxReady) return;
            labelManager.UpdateMaxElevationLevel();
            labelManager.RefreshLabelText();
        }
        private int lastDenoise;
        // Typical noise in the terrain tiles' heights (SRTM is a few metres), and the size in the tray, metres, at
        // which it starts to show as spikes.
        public float DataNoiseMetres = 3f;
        public float NoiseVisibleMetres = 0.002f;
        public float NoiseBlurMetres = 70f;

        private static float[] Median3(float[] src, int w, int h)
        {
            var dst = new float[src.Length];
            var v = new float[9];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int n = 0;
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int yy = Mathf.Clamp(y + dy, 0, h - 1);
                        for (int dx = -1; dx <= 1; dx++)
                            v[n++] = src[yy * w + Mathf.Clamp(x + dx, 0, w - 1)];
                    }
                    System.Array.Sort(v);
                    dst[y * w + x] = v[4];
                }
            return dst;
        }

        private static float[] Gaussian(float[] src, int w, int h, float sigma)
        {
            int r = Mathf.CeilToInt(sigma * 2.5f);
            var k = new float[2 * r + 1];
            float sum = 0;
            for (int i = -r; i <= r; i++) { k[i + r] = Mathf.Exp(-i * i / (2 * sigma * sigma)); sum += k[i + r]; }
            for (int i = 0; i < k.Length; i++) k[i] /= sum;
            var tmp = new float[src.Length];
            var dst = new float[src.Length];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float v = 0;
                    for (int i = -r; i <= r; i++) v += k[i + r] * src[y * w + Mathf.Clamp(x + i, 0, w - 1)];
                    tmp[y * w + x] = v;
                }
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float v = 0;
                    for (int i = -r; i <= r; i++) v += k[i + r] * tmp[Mathf.Clamp(y + i, 0, h - 1) * w + x];
                    dst[y * w + x] = v;
                }
            return dst;
        }

        private void ApplyImagery()
        {
            bool on = Loaded && imageTexture != null;
            if (on) Shader.SetGlobalTexture("_SandImageTex", imageTexture);
            Shader.SetGlobalFloat("_SandImageAmount", on ? 1f : 0f);
            // The image stays; "Contour lines" adds just the lines (and labels) over it, no height colours.
            SandboxVRCamera.HideMapForImagery = on;
            SandboxVRCamera.ContoursOnImagery = on && ShowHeightMap;
            // A photo's colours hint at the soil (red desert, pale salt); a street map's don't.
            SandboxVRCamera.LayerImageTint = on && Satellite ? 1f : 0f;
        }

        private void UpdateStatus(string problem = null)
        {
            if (!Loaded) return;
            string ex = UsedExaggeration < Exaggeration - 0.05f
                ? string.Format("{0:0.#}x (fitted)", UsedExaggeration)
                : string.Format("{0:0.#}x", UsedExaggeration);
            string credit = imageTexture != null ? MapTiles.Attribution(Satellite ? MapTiles.Source.Satellite : MapTiles.Source.StreetMap)
                                                 : MapTiles.Attribution(MapTiles.Source.Terrain);
            if (lastDenoise > 0) Debug.Log("[RealTerrain] " + PlaceName + " at " + UsedExaggeration.ToString("0.#") + "x: noise smoothed over ~" + lastDenoise + " m");
            Status = string.Format("{0}: {1} km, {2}, {3:0}-{4:0} m{5}\n{6}", PlaceName, AreaKm.ToString("0.#"), ex,
                                   lowestMetres, highestMetres, problem != null ? ", " + problem : "", credit);
            NotifyChanged();
        }

        // ------ Back to sand ------
        public void BackToSand()
        {
            loadVersion++;
            Busy = false;
            Loaded = false;
            elevations = null;
            if (imageTexture != null) Destroy(imageTexture);
            imageTexture = null;
            ApplyImagery();
            SandboxVRCamera.LayerGroundScale = 0;
            RestoreContours();
            SetSmoothing(true);
            DepthSource.GeneratePerlin(DepthSource.PerlinSeed);
            Status = "Search for a place, or try a sample";
            NotifyChanged();
        }

        // The sandbox blurs the height map (it hid the Kinect's noise, and smooths sculpted sand); real terrain
        // keeps its detail.
        private void SetSmoothing(bool on)
        {
            Sandbox sandbox = VRCamera.Sandbox;
            if (!on)
            {
                if (savedBlur < 0)
                {
                    savedBlur = sandbox.BlurSigma;
                    savedDsBlur = sandbox.DownsampledBlurSigma;
                }
                sandbox.BlurSigma = 0;
                sandbox.DownsampledBlurSigma = 0;
                SandPhysics.FreezeSlopes = true;
            }
            else if (savedBlur >= 0)
            {
                sandbox.BlurSigma = savedBlur;
                sandbox.DownsampledBlurSigma = savedDsBlur;
                savedBlur = savedDsBlur = -1;
            }
            if (on) SandPhysics.FreezeSlopes = false;
        }
    }
}
