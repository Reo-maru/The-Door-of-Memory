using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text.RegularExpressions;
using UnityEngine;

// Address Base Registry town representative points. Require a municipality or ward
// prefix so that a common town name is never silently resolved to a distant address.
internal static class JapanTownAddresses
{
    private static readonly Dictionary<string, List<ZipArchiveEntry>> areas =
        new Dictionary<string, List<ZipArchiveEntry>>(StringComparer.Ordinal);
    private static readonly Regex ChomeNumber = new Regex(@"[一二三四五六七八九十]+(?=丁目)");
    private static ZipArchive archive;
    private static bool initialized;

    internal static List<JapanPlaceSearch.Place> Find(string key)
    {
        var matches = new List<JapanPlaceSearch.Place>();
        if (key.IndexOfAny(new[] { '市', '区', '町', '村' }) < 0) return matches;
        if (!initialized) LoadIndex();
        for (int length = key.Length - 1; length > 0; length--)
        {
            if (!areas.TryGetValue(key.Substring(0, length), out var cities)) continue;
            string town = NormalizeTown(key.Substring(length));
            foreach (var entry in cities)
            {
                string[] region = entry.FullName.Split('/');
                using (var reader = new StreamReader(entry.Open()))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        int tab = line.IndexOf('\t');
                        if (tab <= 0) continue;
                        string name = line.Substring(0, tab);
                        string normalized = NormalizeTown(name);
                        if (town != normalized && town != OmitAza(normalized)) continue;
                        string[] fields = line.Split('\t');
                        if (fields.Length != 3 ||
                            !double.TryParse(fields[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double lat) ||
                            !double.TryParse(fields[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double lon)) continue;
                        matches.Add(new JapanPlaceSearch.Place(name, region[0], region[1], "", lon, lat));
                    }
                }
            }
            // Once an explicit ward matches, never drop it and search an adjacent ward.
            break;
        }
        return matches;
    }

    private static void LoadIndex()
    {
        initialized = true;
        var asset = Resources.Load<TextAsset>("MemoryDoorJapan/towns");
        if (asset == null) return;
        archive = new ZipArchive(new MemoryStream(asset.bytes, false), ZipArchiveMode.Read);
        foreach (var entry in archive.Entries)
        {
            string[] names = entry.FullName.Split('/');
            if (names.Length != 2) continue;
            string pref = names[0], city = names[1];
            AddArea(pref, city, entry);
            int county = city.IndexOf('郡');
            if (county >= 0 && county < city.Length - 1)
                AddArea(pref, city.Substring(county + 1), entry);
            if (city.EndsWith("区", StringComparison.Ordinal))
            {
                int cityEnd = city.LastIndexOf('市');
                if (cityEnd >= 0 && cityEnd < city.Length - 1)
                {
                    AddArea(pref, city.Substring(0, cityEnd + 1), entry);
                    AddArea(pref, city.Substring(cityEnd + 1), entry);
                }
            }
        }
    }

    private static void AddArea(string prefecture, string city, ZipArchiveEntry entry)
    {
        foreach (string alias in new[] { city, prefecture + city })
        {
            if (!areas.TryGetValue(alias, out var list))
                areas.Add(alias, list = new List<ZipArchiveEntry>());
            list.Add(entry);
        }
    }

    private static string NormalizeTown(string value) => ChomeNumber.Replace(value, match =>
    {
        const string digits = "〇一二三四五六七八九";
        int units = 0, tens = 0;
        foreach (char c in match.Value)
        {
            if (c == '十') { tens = Math.Max(1, units) * 10; units = 0; }
            else units = units * 10 + digits.IndexOf(c);
        }
        return (tens + units).ToString(CultureInfo.InvariantCulture);
    });

    private static string OmitAza(string name)
    {
        if (name.StartsWith("大字", StringComparison.Ordinal)) return name.Substring(2);
        return name.StartsWith("字", StringComparison.Ordinal) ? name.Substring(1) : name;
    }
}
