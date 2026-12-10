//
//  MapTiles.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;

namespace ARSandbox.RealTerrain
{
    // Web map tiles (the usual "slippy map" z/x/y scheme in Web Mercator, 256 px tiles), fetched over the internet
    // and kept in a cache on the device so the same place loads again without downloading anything.
    //
    // Sources (all free, no key):
    //  - Heights: AWS Terrain Tiles ("terrarium" PNGs, from Mapzen). Height in metres = R*256 + G + B/256 - 32768.
    //    https://registry.opendata.aws/terrain-tiles/  Attribution: Mapzen Terrain Tiles (SRTM, GMTED, ETOPO1,
    //    NED, and other sources; see the registry page).
    //  - Satellite: Sentinel-2 cloudless by EOX IT Services GmbH (https://s2maps.eu), contains modified Copernicus
    //    Sentinel data. Free for non-commercial use (CC BY-NC-SA 4.0) with attribution.
    //  - Street map: OpenStreetMap's standard tiles (© OpenStreetMap contributors). Their tile usage policy asks for
    //    a distinct User-Agent, no bulk or offline downloading, and tiles kept in a cache (at least 7 days);
    //    https://operations.osmfoundation.org/policies/tiles/
    public static class MapTiles
    {
        public const int TileSize = 256;
        // Identifies this app to the tile servers and Nominatim (they block generic library User-Agents). Add a
        // contact address or web page here if you share the app beyond your own headset.
        public static string UserAgent = "ARSandboxVR/1.0 (Unity; Quest sandbox app)";

        public enum Source { Terrain, Satellite, StreetMap }

        public static string Url(Source source, int z, int x, int y)
        {
            switch (source)
            {
                case Source.Terrain:
                    return "https://s3.amazonaws.com/elevation-tiles-prod/terrarium/" + z + "/" + x + "/" + y + ".png";
                case Source.Satellite:
                    return "https://tiles.maps.eox.at/wmts/1.0.0/s2cloudless-2024_3857/default/GoogleMapsCompatible/"
                           + z + "/" + y + "/" + x + ".jpg";
                default:
                    return "https://tile.openstreetmap.org/" + z + "/" + x + "/" + y + ".png";
            }
        }

        public static int MaxZoom(Source source)
        {
            switch (source)
            {
                case Source.Terrain: return 15;
                case Source.Satellite: return 15;   // 10 m imagery: ~4.8 m a pixel at z15 is already finer
                default: return 18;
            }
        }

        // How long a cached tile is used before it's downloaded again. OSM asks for at least 7 days.
        public static double CacheDays(Source source)
        {
            return source == Source.StreetMap ? 14 : 90;
        }

        public static string Attribution(Source source)
        {
            switch (source)
            {
                case Source.Terrain: return "Heights: Mapzen Terrain Tiles";
                case Source.Satellite: return "Sentinel-2 cloudless © EOX";
                default: return "© OpenStreetMap contributors";
            }
        }

        // ------ Web Mercator ------
        // Global pixel coordinates at zoom z (x east, y south), from latitude/longitude in degrees.
        public static Vector2d LatLonToPixel(double lat, double lon, int z)
        {
            double scale = TileSize * Math.Pow(2, z);
            lat = Math.Max(-85.05112878, Math.Min(85.05112878, lat));
            double x = (lon + 180.0) / 360.0 * scale;
            double sin = Math.Sin(lat * Math.PI / 180.0);
            double y = (0.5 - Math.Log((1 + sin) / (1 - sin)) / (4 * Math.PI)) * scale;
            return new Vector2d(x, y);
        }

        // Ground metres per pixel at zoom z and latitude lat.
        public static double MetresPerPixel(double lat, int z)
        {
            return 156543.03392804097 * Math.Cos(lat * Math.PI / 180.0) / Math.Pow(2, z);
        }

        // ------ Fetching ------
        private static string cacheRoot;
        public static string CacheRoot
        {
            get
            {
                if (cacheRoot == null) cacheRoot = Path.Combine(Application.persistentDataPath, "MapTiles");
                return cacheRoot;
            }
        }

        private static string CachePath(Source source, int z, int x, int y)
        {
            string ext = source == Source.Satellite ? ".jpg" : ".png";
            return Path.Combine(CacheRoot, source.ToString(), z.ToString(), x.ToString(), y + ext);
        }

        public class Request
        {
            public Source Source;
            public int Z, X, Y;
            public byte[] Data;      // null: missing (404, offline...)
            public bool FromCache;
            public bool FromPack;
            public string Error;
        }

        // Downloads (or reads from the cache) every tile in `requests`, at most `parallel` at a time.
        public static IEnumerator FetchAll(List<Request> requests, int parallel, Func<bool> cancelled)
        {
            int next = 0, running = 0;
            while (next < requests.Count || running > 0)
            {
                if (cancelled != null && cancelled()) yield break;
                while (running < parallel && next < requests.Count)
                {
                    Request r = requests[next++];
                    running++;
                    CoroutineHost.Run(Fetch(r, () => running--));
                }
                yield return null;
            }
        }

        // Tiles shipped with the app (the landmark pack: the sample places at their own area), in
        // Resources/RealTerrainPack/<Source>/<z>/<x>/<y>.bytes. Built by Sandbox > Real Places > Build Landmark Pack.
        public const string PackFolder = "RealTerrainPack";
        public static string PackResourcePath(Source source, int z, int x, int y)
        {
            return PackFolder + "/" + source + "/" + z + "/" + x + "/" + y;
        }

        private static IEnumerator Fetch(Request r, Action done)
        {
            var packed = Resources.Load<TextAsset>(PackResourcePath(r.Source, r.Z, r.X, r.Y));
            if (packed != null)
            {
                r.Data = packed.bytes;
                r.FromCache = true;
                r.FromPack = true;
                Resources.UnloadAsset(packed);
                done();
                yield break;
            }
            string path = CachePath(r.Source, r.Z, r.X, r.Y);
            try
            {
                if (File.Exists(path) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(path)).TotalDays < CacheDays(r.Source))
                {
                    r.Data = File.ReadAllBytes(path);
                    r.FromCache = true;
                }
            }
            catch (Exception e) { Debug.LogWarning("[MapTiles] cache read failed: " + e.Message); }
            if (r.Data != null) { done(); yield break; }

            using (UnityWebRequest web = UnityWebRequest.Get(Url(r.Source, r.Z, r.X, r.Y)))
            {
                web.SetRequestHeader("User-Agent", UserAgent);
                web.timeout = 20;
                yield return web.SendWebRequest();
                if (web.result == UnityWebRequest.Result.Success && web.downloadHandler.data != null
                    && web.downloadHandler.data.Length > 0)
                {
                    r.Data = web.downloadHandler.data;
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(path));
                        File.WriteAllBytes(path, r.Data);
                    }
                    catch (Exception e) { Debug.LogWarning("[MapTiles] cache write failed: " + e.Message); }
                }
                else
                {
                    r.Error = web.responseCode > 0 ? "HTTP " + web.responseCode : web.error;
                    // An old cached copy beats nothing (offline).
                    try { if (File.Exists(path)) { r.Data = File.ReadAllBytes(path); r.FromCache = true; } }
                    catch (Exception) { }
                }
            }
            done();
        }

        // Deletes the oldest cached tiles once the cache is over maxMegabytes. Run off the main thread.
        public static void PruneCache(string root, long maxMegabytes)
        {
            try
            {
                if (!Directory.Exists(root)) return;
                var files = new List<FileInfo>();
                long total = 0;
                foreach (string f in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
                {
                    var info = new FileInfo(f);
                    files.Add(info);
                    total += info.Length;
                }
                long max = maxMegabytes * 1024 * 1024;
                if (total <= max) return;
                files.Sort((a, b) => a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc));
                foreach (FileInfo f in files)
                {
                    if (total <= max * 3 / 4) break;
                    total -= f.Length;
                    f.Delete();
                }
            }
            catch (Exception e) { Debug.LogWarning("[MapTiles] cache prune failed: " + e.Message); }
        }
    }

    // Double precision 2D point (Web Mercator pixel coordinates at high zoom overflow float precision).
    public struct Vector2d
    {
        public double x, y;
        public Vector2d(double x, double y) { this.x = x; this.y = y; }
    }
}
