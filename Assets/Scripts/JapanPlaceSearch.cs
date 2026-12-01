using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>Resolve a confirmed destination, first against the bundled Japanese gazetteer.</summary>
internal static partial class JapanPlaceSearch
{
    internal sealed class Place
    {
        public readonly string Name, Prefecture, Municipality, District;
        internal readonly string SearchName;
        public readonly double Longitude, Latitude;
        public readonly bool IsMunicipality, IsWaterfall;
        public readonly JapanWaterfallSite Waterfall;
        internal readonly string[] StationOperators;
        internal JapanArrivalView.View[] ScenicViews { get; set; }

        public Place(string name, string prefecture, string municipality, string district, double longitude, double latitude,
            bool isMunicipality = false, string[] stationOperators = null, JapanWaterfallSite waterfall = null,
            bool mappedWaterfall = false)
        {
            Name = name;
            SearchName = Compact(name);
            Prefecture = prefecture ?? "";
            Municipality = municipality ?? "";
            District = district ?? "";
            Longitude = longitude;
            Latitude = latitude;
            IsMunicipality = isMunicipality;
            StationOperators = stationOperators;
            Waterfall = waterfall;
            IsWaterfall = waterfall != null || mappedWaterfall;
        }

        public string Area => Prefecture + (Municipality == Prefecture ? "" : Municipality) + District;
    }

    [Serializable] private class Response { public Feature[] features; }
    [Serializable] private class Feature { public Geometry geometry; public Properties properties; }
    [Serializable] private class Geometry { public double[] coordinates; }
    [Serializable] private class Properties { public string name, state, city, county, district, countrycode, osm_key, osm_value; }

    private static List<Place> gazetteer;
    private static readonly Regex RegionBoundary = new Regex(
        @"^(北海道|東京都|京都府|大阪府|.{2,3}県)(?:の|\s)*(?=\S)");
    private static readonly Regex CityBoundary = new Regex(
        @"(^|\s)([^\s]{1,12}?(?:市|区|町|村))の(?=\S)");

    internal const string WaterfallPrompt = "どの滝を見てみたいですか？　たとえば「兵庫県豊岡市の八反の滝」のように、地域と滝の名前を教えてください。";
    internal static bool NeedsWaterfallName(string transcript)
    {
        string query = Compact(Clean(transcript)).Replace('瀧', '滝');
        return query == "滝" || query == "どこかの滝" || query == "近くの滝";
    }

    internal static IEnumerator Find(string query, Action<Place> found, Action<string> failed)
    {
        string text = Clean(query);
        string key = Compact(text);
        if (NeedsThemeParkChoice(text))
        {
            failed(ThemeParkChoicePrompt);
            yield break;
        }
        if (NeedsWaterfallName(text))
        {
            failed(WaterfallPrompt);
            yield break;
        }
        if (key.Length == 0)
        {
            failed("日本の地名、駅名、施設名を入力してください");
            yield break;
        }
        List<Place> matches = LocalMatches(key);
        if (matches.Count == 0)
        {
            // A compound can be a POI's official name (札幌市時計台) or an unspaced address (京都市清水寺).
            string networkQuery = CityBoundary.Replace(RegionBoundary.Replace(text, "$1 "), "$1$2 ").Trim();
            string segmented = SeparateMunicipality(networkQuery);
            var queries = new List<string> { text };
            if (!queries.Contains(networkQuery)) queries.Add(networkQuery);
            if (!queries.Contains(segmented)) queries.Add(segmented);
            bool waterfallName = key.EndsWith("滝", StringComparison.Ordinal) || key.EndsWith("瀧", StringComparison.Ordinal);
            if (waterfallName)
            {
                // A regional Photon query can return only the lookout. Search the bare feature name as well;
                // Match still enforces the original prefecture and municipality.
                string bareName = segmented.Substring(segmented.LastIndexOf(' ') + 1).TrimStart('の');
                if (bareName.Length > 1 && !queries.Contains(bareName)) queries.Insert(0, bareName);
            }
            foreach (string search in queries)
            {
                string connectionIssue = null;
                var candidates = new List<Place>();
                yield return SearchFacilities(search, candidates, message => connectionIssue = message);
                if (connectionIssue != null)
                {
                    if (matches.Count > 0) break;
                    failed(connectionIssue);
                    yield break;
                }
                var exact = Match(key, candidates);
                // A natural feature and a nearby sign, lookout or shop can carry the same name.
                if (waterfallName && exact.Exists(candidate => candidate.IsWaterfall))
                {
                    matches = exact.FindAll(candidate => candidate.IsWaterfall);
                    break;
                }
                if (matches.Count == 0) matches = exact;
                if (matches.Count > 0 && !waterfallName) break;
            }
        }
        if (matches.Count == 1) { found(matches[0]); yield break; }
        if (matches.Count == 0)
        {
            failed("「" + text + "」が見つかりません。都道府県や市区町村を加えるか、近くの駅名でお試しください");
            yield break;
        }
        var hints = new List<string>();
        foreach (Place candidate in matches)
        {
            bool sharedArea = candidate.StationOperators != null &&
                matches.Exists(other => other != candidate && other.Area == candidate.Area && other.Name == candidate.Name);
            string label = candidate.Area + (sharedArea ? StationAlias(candidate.StationOperators[0]) : "") +
                (candidate.Area.EndsWith(candidate.Name, StringComparison.Ordinal) ? "" : candidate.Name);
            if (!hints.Contains(label)) hints.Add(label);
            if (hints.Count == 3) break;
        }
        failed("「" + text + "」は複数あります。地域を加えて指定してください。例：" + string.Join("、", hints));
    }

    internal static bool TrySpokenPlace(string transcript, out string name)
    {
        name = Clean(transcript);
        return name.Length > 0 && !NeedsWaterfallName(name) && LocalMatches(Compact(name)).Count > 0;
    }

    internal static bool TryWeatherPlace(string text, out string place, out string weather)
    {
        place = weather = null;
        if (string.IsNullOrEmpty(text) || text.Length > 160 || !MemoryWeather.TryRead(text, default, out _)) return false;
        // Only split when the remainder is a confirmed Japanese place. Keep names such as 雨晴駅 intact.
        foreach (Match split in Regex.Matches(text, @"(?:では?|の)?[、，,。\s]+|では?|の"))
        {
            string left = text.Substring(0, split.Index).Trim();
            string right = text.Substring(split.Index + split.Length).Trim();
            if (left.Length == 0 || right.Length == 0) continue;
            if (MemoryWeather.TryRead(left, default, out _) && !ForeignParkQualifier(left, right) &&
                TrySpokenPlace(right, out place)) weather = left;
            else if (MemoryWeather.TryRead(right, default, out _) && TrySpokenPlace(left, out place)) weather = right;
            if (weather != null) return true;
        }
        return false;
    }

    private static List<Place> LocalMatches(string key)
    {
        if (gazetteer == null) gazetteer = LoadGazetteer();
        key = CanonicalParkQuery(key);
        var matches = Match(key, gazetteer);
        // A spoken city such as 「札幌」 usually omits the official suffix.
        if (matches.Count != 0) return matches;
        matches = Match(key, gazetteer, shortMunicipalityNames: true);
        return matches.Count != 0 ? matches : JapanTownAddresses.Find(key);
    }

    private static string SeparateMunicipality(string text)
    {
        string[] words = text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < words.Length; i++)
        {
            string longest = "";
            foreach (Place p in gazetteer)
            {
                if (p.IsMunicipality && p.Name.Length > longest.Length && words[i].Length > p.Name.Length &&
                    words[i].StartsWith(p.Name, StringComparison.Ordinal)) longest = p.Name;
            }
            if (longest.Length > 0) words[i] = longest + " " + words[i].Substring(longest.Length).TrimStart('の');
        }
        return string.Join(" ", words);
    }

    // Keep any geographic qualifier for Match to validate. Longer names such as hotels and stations stay intact.
    private static readonly Regex ParkSuffix = new Regex(
        @"(?:ユニバーサル[・]?スタジオ[・]?ジャパン|ユニバ|USJ|(?:東京)?(?:ディズニー|でぃずにー)(?:ランド|らんど|シー|しー)|TDL|TDS)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static string CanonicalParkQuery(string key)
    {
        var park = ParkSuffix.Match(key);
        if (!park.Success) return key;
        var alias = park.Value.ToUpperInvariant();
        var name = alias.StartsWith("ユニ", StringComparison.Ordinal) || alias == "USJ" ? "ユニバーサル・スタジオ・ジャパン" :
            alias == "TDL" || alias.EndsWith("ランド", StringComparison.Ordinal) || alias.EndsWith("らんど", StringComparison.Ordinal)
                ? "東京ディズニーランド" : "東京ディズニーシー";
        return key.Substring(0, park.Index) + name;
    }

    private static IEnumerator SearchFacilities(string query, List<Place> candidates, Action<string> failed)
    {
        string url = "https://photon.komoot.io/api/?countrycode=JP&limit=10&q=" + UnityWebRequest.EscapeURL(query);
        using (var request = UnityWebRequest.Get(url))
        {
            request.timeout = 12;
            yield return request.SendWebRequest();
            if (request.result != UnityWebRequest.Result.Success)
            {
                failed("全国の施設検索に接続できませんでした。通信を確認するか、最寄りの駅名・市区町村名でお試しください");
                yield break;
            }
            try
            {
                var response = JsonUtility.FromJson<Response>(request.downloadHandler.text);
                if (response?.features != null)
                {
                    foreach (Feature item in response.features)
                    {
                        var info = item?.properties;
                        var point = item?.geometry?.coordinates;
                        if (point == null || point.Length < 2 || string.IsNullOrEmpty(info?.name) ||
                            !string.Equals(info.countrycode, "JP", StringComparison.OrdinalIgnoreCase)) continue;
                        candidates.Add(new Place(info.name, info.state, info.city ?? info.county, info.district, point[0], point[1],
                            mappedWaterfall: info.osm_key == "waterway" && info.osm_value == "waterfall"));
                    }
                }
            }
            catch (ArgumentException)
            {
                failed("施設検索の応答を読み取れませんでした。時間をおいてお試しください");
                yield break;
            }
        }
    }

    private static List<Place> LoadGazetteer()
    {
        var places = new List<Place>();
        JapanScenicViews.AddPlaces(places);
        // The original exhibition's pedestrian crossing, retained even while offline.
        places.Add(new Place("渋谷スクランブル交差点", "東京都", "渋谷区", "", 139.70055, 35.65950));
        JapanWaterfallSite.AddPlaces(places);
        var file = Resources.Load<TextAsset>("MemoryDoorJapan/places");
        if (file == null) return places;
        foreach (string line in file.text.Split('\n'))
        {
            var fields = line.TrimEnd('\r').Split('\t');
            if (fields.Length < 6 ||
                !double.TryParse(fields[3], NumberStyles.Float, CultureInfo.InvariantCulture, out double lat) ||
                !double.TryParse(fields[4], NumberStyles.Float, CultureInfo.InvariantCulture, out double lon)) continue;
            string[] operators = fields.Length > 6 ? fields[6].Split('|') : null;
            var place = new Place(fields[0], fields[1], fields[2], "", lon, lat, fields[5] == "municipality", operators);
            JapanScenicViews.SetMappedApproaches(place);
            places.Add(place);
        }
        return places;
    }

    private static List<Place> Match(string key, List<Place> places, bool shortMunicipalityNames = false)
    {
        var matches = new List<Place>();
        foreach (Place place in places)
        {
            if (shortMunicipalityNames && !place.IsMunicipality) continue;
            string name = place.SearchName;
            if (place.IsWaterfall && place.Waterfall == null && !key.EndsWith(name, StringComparison.Ordinal))
            {
                // Map labels use both 華厳滝 and 華厳の滝. Only a confirmed natural feature gets this spelling rule.
                if (name.EndsWith("の滝", StringComparison.Ordinal)) name = name.Substring(0, name.Length - 2) + "滝";
                else if (name.EndsWith("滝", StringComparison.Ordinal)) name = name.Substring(0, name.Length - 1) + "の滝";
            }
            if (place.Waterfall != null && !shortMunicipalityNames)
            {
                // Match the longest alias first so an area prefix can never be confused with part of the name.
                string longest = key.EndsWith(name, StringComparison.Ordinal) ? name : "";
                foreach (string alias in place.Waterfall.Aliases)
                    if (alias.Length > longest.Length && key.EndsWith(alias, StringComparison.Ordinal)) longest = alias;
                name = longest;
            }
            if (shortMunicipalityNames)
            {
                name = RegionRoot(name);
                if (name.Length < 2) continue;
            }
            else if (place.IsMunicipality && name.EndsWith("区", StringComparison.Ordinal) &&
                !key.EndsWith(name, StringComparison.Ordinal))
            {
                // E.g. 「中央区」 is shared by Tokyo and several designated cities.
                int cityEnd = name.LastIndexOf('市');
                if (cityEnd >= 0 && cityEnd + 1 < name.Length) name = name.Substring(cityEnd + 1);
            }
            if (name.Length == 0 || !key.EndsWith(name, StringComparison.Ordinal)) continue;
            if (key.Length != name.Length)
            {
                string region = key.Substring(0, key.Length - name.Length).TrimEnd('の');
                if (!RegionMatches(region, place) && !StationOperatorMatches(region, place)) continue;
            }
            // Station platforms, entrances and interchange records can refer to the same site.
            int sameSite = matches.FindIndex(other => other.Name == place.Name && other.Prefecture == place.Prefecture &&
                Math.Abs(other.Latitude - place.Latitude) < .007 && Math.Abs(other.Longitude - place.Longitude) < .008 &&
                (place.StationOperators == null || other.StationOperators == null ||
                 Array.Exists(place.StationOperators, op => op != "JR" && Array.IndexOf(other.StationOperators, op) >= 0)));
            if (sameSite < 0) matches.Add(place);
            else if (place.IsWaterfall && !matches[sameSite].IsWaterfall) matches[sameSite] = place;
            else if (place.StationOperators != null && matches[sameSite].StationOperators != null &&
                     place.StationOperators.Length > matches[sameSite].StationOperators.Length)
                matches[sameSite] = place; // Main interchange, e.g. Tokyo station instead of the outlying Keiyo platforms.
        }
        return matches;
    }

    private static bool StationOperatorMatches(string prefix, Place place)
    {
        if (place.StationOperators == null) return false;
        foreach (string op in place.StationOperators)
        {
            string prefixOperator = prefix.EndsWith(op, StringComparison.OrdinalIgnoreCase) ? op : StationAlias(op);
            if (!prefix.EndsWith(prefixOperator, StringComparison.OrdinalIgnoreCase)) continue;
            string area = prefix.Substring(0, prefix.Length - prefixOperator.Length).TrimEnd('の');
            if (area.Length == 0 || RegionMatches(area, place)) return true;
        }
        return false;
    }

    private static string StationAlias(string op)
    {
        switch (op)
        {
            case "近畿日本鉄道": return "近鉄";
            case "名古屋鉄道": return "名鉄";
            case "京浜急行電鉄": return "京急";
            case "東京地下鉄": return "東京メトロ";
            case "東京都": return "都営";
        }
        foreach (string suffix in new[] { "電気鉄道", "電鉄" })
            if (op.Length > suffix.Length && op.EndsWith(suffix, StringComparison.Ordinal))
                return op.Substring(0, op.Length - suffix.Length);
        return op;
    }

    private static bool RegionMatches(string region, Place place)
    {
        region = region.Replace("県の", "県").Replace("都の", "都").Replace("府の", "府").Replace("道の", "道")
            .Replace("市の", "市").Replace("区の", "区").Replace("町の", "町").Replace("村の", "村");
        string pref = Compact(place.Prefecture);
        string city = Compact(place.Municipality);
        string district = Compact(place.District);
        string shortPref = RegionRoot(pref);
        string fullName = region + Compact(place.Name);
        if (fullName == city || fullName == pref + city || fullName == pref + city + district) return true;
        int countyEnd = city.IndexOf('郡');
        if (countyEnd >= 0 && countyEnd + 1 < city.Length)
        {
            string town = city.Substring(countyEnd + 1);
            if (region == town || region == pref + town || region == shortPref + town) return true;
        }
        // Administrative-area data can combine a designated city and its ward.
        int cityEnd = city.LastIndexOf('市');
        if (cityEnd > 0 && cityEnd + 1 < city.Length)
        {
            string mainCity = city.Substring(0, cityEnd + 1);
            string ward = city.Substring(cityEnd + 1);
            if (region == mainCity || region == RegionRoot(mainCity) || region == ward ||
                region == pref + mainCity || region == shortPref + mainCity) return true;
        }
        string shortCity = RegionRoot(city);
        return region == pref || region == shortPref || region == city || region == shortCity ||
            region == district || region == pref + city || region == shortPref + city ||
            region == pref + shortCity || region == city + district || region == pref + city + district;
    }

    private static string RegionRoot(string area)
    {
        if (area.Length > 1 && "都府県市区町村".IndexOf(area[area.Length - 1]) >= 0)
            return area.Substring(0, area.Length - 1);
        return area;
    }

    private static string Clean(string value)
    {
        string text = (value ?? "").Normalize(NormalizationForm.FormKC).Trim(' ', '　', '「', '」', '。', '！', '!');
        foreach (string ending in new[] { "にもう一度行きたいです", "に行ってみたいです", "を見てみたいです",
            "に行きたいです", "へ行きたいです", "でお願いします", "をお願いします", "がいいです",
            "を見たいです", "が見たいです", "を見てみたい", "に行ってみたい", "に行きたい", "へ行きたい",
            "を見たい", "が見たい", "です" })
        {
            if (!text.EndsWith(ending, StringComparison.Ordinal)) continue;
            text = text.Substring(0, text.Length - ending.Length).Trim();
            break;
        }
        return text;
    }

    private static string Compact(string text) =>
        (text ?? "").Normalize(NormalizationForm.FormKC).Replace(" ", "").Replace("　", "").Trim();
}
