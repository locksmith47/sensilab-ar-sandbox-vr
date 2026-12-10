//
//  LandmarkPackBuilder.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using System.Collections.Generic;
using System.IO;
using System.Threading;
using UnityEditor;
using UnityEngine;
using UnityEngine.Networking;
using ARSandbox.RealTerrain;

namespace ARSandbox.EditorTools
{
    // Sandbox > Real Places > Build Landmark Pack: downloads the height and satellite tiles for Real Places' sample
    // places (at each one's own area, exactly the tiles the app asks for) into
    // Assets/Sandbox/Resources/RealTerrainPack, so they ship in the build and load without the internet.
    // Street-map tiles are left out: OpenStreetMap's tile policy doesn't allow prefetching them.
    // Batch mode: -executeMethod ARSandbox.EditorTools.LandmarkPackBuilder.BuildBatch
    public static class LandmarkPackBuilder
    {
        private const string PackDir = "Assets/Sandbox/Resources/" + MapTiles.PackFolder;

        [MenuItem("Sandbox/Real Places/Build Landmark Pack")]
        public static void BuildMenu()
        {
            string report;
            bool ok = Build(out report);
            EditorUtility.DisplayDialog("Landmark pack", report, "OK");
            if (!ok) Debug.LogError("[LandmarkPack] " + report);
        }

        public static void BuildBatch()
        {
            string report;
            bool ok = Build(out report);
            Debug.Log("[LandmarkPack] " + report);
            EditorApplication.Exit(ok ? 0 : 1);
        }

        private static bool Build(out string report)
        {
            if (Directory.Exists(PackDir)) AssetDatabase.DeleteAsset(PackDir);
            Directory.CreateDirectory(PackDir);
            var wanted = new HashSet<string>();
            var requests = new List<MapTiles.Request>();
            foreach (RealTerrain.SamplePlace s in RealTerrain.DefaultSamples)
            {
                double widthM = RealTerrain.AreaKmSteps[Mathf.Clamp(s.AreaIndex, 0, RealTerrain.AreaKmSteps.Length - 1)] * 1000.0;
                var terrain = RealTerrain.AreaFor(s.Lat, s.Lon, widthM, 1.0, widthM / RealTerrain.TargetSamples,
                                                  MapTiles.MaxZoom(MapTiles.Source.Terrain), RealTerrain.TerrainMaxTiles);
                var image = RealTerrain.AreaFor(s.Lat, s.Lon, widthM, 1.0,
                                                widthM / (RealTerrain.TargetSamples * RealTerrain.ImageSamplesPerHeight),
                                                MapTiles.MaxZoom(MapTiles.Source.Satellite), RealTerrain.ImageMaxTiles);
                var list = RealTerrain.Requests(MapTiles.Source.Terrain, terrain);
                list.AddRange(RealTerrain.Requests(MapTiles.Source.Satellite, image));
                foreach (var r in list)
                    if (wanted.Add(MapTiles.PackResourcePath(r.Source, r.Z, r.X, r.Y))) requests.Add(r);
                Debug.Log(string.Format("[LandmarkPack] {0}: heights z{1} {2}x{3}, satellite z{4} {5}x{6}",
                    s.Name, terrain.Zoom, terrain.TilesX, terrain.TilesY, image.Zoom, image.TilesX, image.TilesY));
            }

            long bytes = 0;
            int failed = 0;
            for (int i = 0; i < requests.Count; i++)
            {
                var r = requests[i];
                EditorUtility.DisplayProgressBar("Landmark pack", r.Source + " " + r.Z + "/" + r.X + "/" + r.Y, i / (float)requests.Count);
                byte[] data = Download(MapTiles.Url(r.Source, r.Z, r.X, r.Y));
                if (data == null) { failed++; continue; }
                string path = Path.Combine(PackDir, r.Source.ToString(), r.Z.ToString(), r.X.ToString(), r.Y + ".bytes");
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(path, data);
                bytes += data.Length;
                Thread.Sleep(50);   // gently
            }
            EditorUtility.ClearProgressBar();
            AssetDatabase.Refresh();
            report = string.Format("{0} tiles ({1:F1} MB) for {2} places; {3} failed", requests.Count - failed,
                                   bytes / 1048576.0, RealTerrain.DefaultSamples.Length, failed);
            return failed == 0;
        }

        private static byte[] Download(string url)
        {
            using (var web = UnityWebRequest.Get(url))
            {
                web.SetRequestHeader("User-Agent", MapTiles.UserAgent);
                web.timeout = 30;
                var op = web.SendWebRequest();
                while (!op.isDone) Thread.Sleep(10);
                if (web.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogWarning("[LandmarkPack] " + url + ": " + web.error);
                    return null;
                }
                return web.downloadHandler.data;
            }
        }
    }
}
