//
//  PlaceSearch.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.Networking;

namespace ARSandbox.RealTerrain
{
    // Finds a place by name with OpenStreetMap's Nominatim geocoder (free, no key). Its usage policy: at most one
    // request a second, an identifying User-Agent, results cached, no autocomplete-as-you-type.
    // https://operations.osmfoundation.org/policies/nominatim/
    public static class PlaceSearch
    {
        public struct Place
        {
            public string Name;
            public double Lat, Lon;
            // Rough size of the place (from its bounding box), metres; 0 if unknown.
            public double SizeMetres;
        }

        [Serializable] private class Item
        {
            public string lat, lon, name, display_name;
            public string[] boundingbox;
        }
        [Serializable] private class Wrapper { public Item[] items; }

        private static float lastRequestTime = -10f;
        private static readonly Dictionary<string, Place?> cache = new Dictionary<string, Place?>();

        // Calls done with the best match, or null (and an error message) if nothing was found.
        public static IEnumerator Search(string query, Action<Place?, string> done)
        {
            query = (query ?? "").Trim();
            if (query.Length == 0) { done(null, "Type a place to search for"); yield break; }
            string key = query.ToLowerInvariant();
            if (cache.TryGetValue(key, out Place? cached)) { done(cached, cached == null ? "No place called \"" + query + "\" found" : null); yield break; }

            // One request a second at most.
            while (Time.realtimeSinceStartup - lastRequestTime < 1.1f) yield return null;
            lastRequestTime = Time.realtimeSinceStartup;

            string url = "https://nominatim.openstreetmap.org/search?format=jsonv2&limit=1&q=" + UnityWebRequest.EscapeURL(query);
            using (UnityWebRequest web = UnityWebRequest.Get(url))
            {
                web.SetRequestHeader("User-Agent", MapTiles.UserAgent);
                web.SetRequestHeader("Accept-Language", "en");
                web.timeout = 15;
                yield return web.SendWebRequest();
                if (web.result != UnityWebRequest.Result.Success)
                {
                    done(null, "Search failed (" + (web.responseCode > 0 ? "HTTP " + web.responseCode : web.error) + ")");
                    yield break;
                }
                Place? place = Parse(web.downloadHandler.text, query);
                cache[key] = place;
                done(place, place == null ? "No place called \"" + query + "\" found" : null);
            }
        }

        private static Place? Parse(string json, string query)
        {
            Wrapper w;
            try { w = JsonUtility.FromJson<Wrapper>("{\"items\":" + json + "}"); }
            catch (Exception e) { Debug.LogWarning("[PlaceSearch] bad reply: " + e.Message); return null; }
            if (w == null || w.items == null || w.items.Length == 0) return null;
            Item it = w.items[0];
            double lat, lon;
            if (!double.TryParse(it.lat, NumberStyles.Float, CultureInfo.InvariantCulture, out lat)
                || !double.TryParse(it.lon, NumberStyles.Float, CultureInfo.InvariantCulture, out lon)) return null;
            var place = new Place { Lat = lat, Lon = lon, Name = !string.IsNullOrEmpty(it.name) ? it.name : query };
            // boundingbox: [south, north, west, east]
            if (it.boundingbox != null && it.boundingbox.Length == 4)
            {
                double s, n, wst, e;
                if (double.TryParse(it.boundingbox[0], NumberStyles.Float, CultureInfo.InvariantCulture, out s)
                    && double.TryParse(it.boundingbox[1], NumberStyles.Float, CultureInfo.InvariantCulture, out n)
                    && double.TryParse(it.boundingbox[2], NumberStyles.Float, CultureInfo.InvariantCulture, out wst)
                    && double.TryParse(it.boundingbox[3], NumberStyles.Float, CultureInfo.InvariantCulture, out e))
                {
                    double ns = (n - s) * 111320.0;
                    double ew = (e - wst) * 111320.0 * Math.Cos(lat * Math.PI / 180.0);
                    place.SizeMetres = Math.Max(ns, ew);
                }
            }
            return place;
        }
    }
}
