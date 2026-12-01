using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

// The ministry's master index links hundreds of independent 3D Tiles datasets.
// Keep the external tilesets in their native coordinates, with their original URLs and LOD.
internal static class PlateauDistrictCatalog
{
    const double EarthRadius = 6371000d;
    const double SearchRadius = 3000d;
    const string OsakaKita2025 = "/cf/c419c0-bee1-4810-b9ae-529bafd07124/";
    [Serializable] class Asset { public string version = "1.0"; }
    [Serializable] class Bounds { public double[] region; }
    [Serializable] class Content { public string uri; }
    [Serializable] class District { public Bounds boundingVolume; public double geometricError; public Content content; }
    [Serializable] class Root
    {
        public Bounds boundingVolume;
        public double geometricError = 50000;
        public string refine = "ADD";
        public District[] children;
    }
    [Serializable] class Index
    {
        public Asset asset = new Asset();
        public double geometricError = 50000;
        public Root root;
    }

    static District[] districts;
    internal static bool Read(string json)
    {
        if (string.IsNullOrEmpty(json)) return false;
        try
        {
            var all = JsonUtility.FromJson<Index>(json)?.root?.children;
            if (all == null || all.Length == 0) return false;
            var valid = Array.FindAll(all, d => d?.boundingVolume?.region?.Length == 6 &&
                Uri.TryCreate(d.content?.uri, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps);
            if (valid.Length == 0) return false;
            districts = valid;
            return true;
        }
        catch (ArgumentException) { return false; }
    }

    internal static string Near(double lon, double lat, string fallback)
    {
        if (districts == null)
        {
            var bundled = Resources.Load<TextAsset>("MemoryDoorJapan/PlateauDistrictCatalog");
            if (!bundled || !Read(bundled.text)) return fallback;
        }
        double lonRad = lon * Math.PI / 180;
        double latRad = lat * Math.PI / 180;
        double eastScale = EarthRadius * Math.Cos(latRad);
        double osakaEast = (lon - 135.494985) * Math.PI / 180 * eastScale;
        double osakaNorth = (lat - 34.702495) * Math.PI / 180 * EarthRadius;
        bool nearOsakaStation = osakaEast * osakaEast + osakaNorth * osakaNorth < 1200d * 1200d;
        var near = new List<District>();
        var combined = new[] { double.MaxValue, double.MaxValue, double.MinValue, double.MinValue, double.MaxValue, double.MinValue };
        foreach (var district in districts)
        {
            var region = district.boundingVolume.region;
            double east = Math.Max(0, Math.Max(region[0] - lonRad, lonRad - region[2])) * eastScale;
            double north = Math.Max(0, Math.Max(region[1] - latRad, latRad - region[3])) * EarthRadius;
            if (east * east + north * north > SearchRadius * SearchRadius) continue;
            var selected = district;
            if (nearOsakaStation && district.content.uri.Contains(OsakaKita2025))
            {
                // These five published leaf tiles contain the lower storeys at JR Osaka.
                // The regional root also retains the original branches outside the station.
                var local = Path.Combine(Application.streamingAssetsPath, "MemoryDoorOsaka/Kita.json");
                if (File.Exists(local))
                    selected = new District { boundingVolume = district.boundingVolume, geometricError = 50000,
                        content = new Content { uri = new Uri(local).AbsoluteUri } };
            }
            near.Add(selected);
            combined[0] = Math.Min(combined[0], region[0]);
            combined[1] = Math.Min(combined[1], region[1]);
            combined[2] = Math.Max(combined[2], region[2]);
            combined[3] = Math.Max(combined[3], region[3]);
            combined[4] = Math.Min(combined[4], region[4]);
            combined[5] = Math.Max(combined[5], region[5]);
        }
        if (near.Count == 0) return fallback;
        if (near.Count == 1) return near[0].content.uri;
        try
        {
            var filtered = new Index { root = new Root { boundingVolume = new Bounds { region = combined }, children = near.ToArray() } };
            var json = JsonUtility.ToJson(filtered);
            var dir = Path.Combine(Application.temporaryCachePath, "PlateauDistricts");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, Hash128.Compute(json) + ".json");
            if (!File.Exists(path))
            {
                var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllText(temporary, json);
                    try { File.Move(temporary, path); }
                    catch (IOException) when (File.Exists(path)) { }
                }
                finally { if (File.Exists(temporary)) File.Delete(temporary); }
            }
            return new Uri(path).AbsoluteUri;
        }
        catch (IOException) { return fallback; }
        catch (UnauthorizedAccessException) { return fallback; }
    }
}
