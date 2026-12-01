using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using CesiumForUnity;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Networking;

// Coordinates are (longitude, latitude). Heading is clockwise from true north in Cesium East-Up-North.
internal static class JapanArrivalView
{
    internal enum ViewTerrain { Standard, WaterfallTrail, WaterfallVicinity }

    internal readonly struct View
    {
        public readonly double2 Position, Target;
        public readonly float Heading;
        public readonly double Score;
        public readonly string Description;
        public readonly float BalloonHeight;
        internal readonly bool MappedFootpath;
        internal readonly ViewTerrain Terrain;

        public View(double2 position, double2 target, double score, string description, ViewTerrain terrain = ViewTerrain.Standard,
            float balloonHeight = 0, bool mappedFootpath = false)
        {
            Position = position;
            Target = target;
            Score = score;
            Description = description;
            BalloonHeight = balloonHeight;
            MappedFootpath = mappedFootpath;
            Terrain = terrain;
            double2 direction = (target - position) * MetersPerDegree(position.y);
            Heading = (float)((math.degrees(math.atan2(direction.x, direction.y)) + 360) % 360);
        }

        public double3 GroundPoint(double step = 0, double yawOffset = 0)
        {
            double2 scale = MetersPerDegree(Position.y);
            double distance = math.length((Target - Position) * scale);
            double angle = math.radians(Heading + yawOffset);
            double2 point = Position + new double2(math.sin(angle), math.cos(angle)) * math.min(step, distance * .72) / scale;
            return new double3(point.x, point.y, 0);
        }
    }

    [DataContract] private class Tile { [DataMember] public Feature[] features; }
    [DataContract] private class Feature { [DataMember] public Geometry geometry; [DataMember] public Road properties; }
    [DataContract] private class Geometry { [DataMember] public string type; [DataMember] public double[][] coordinates; }
    [DataContract] private class Road
    {
        [DataMember] public string type, state, rdCtg, tollSect, rnkWidth, motorway;
    }

    private const double SearchRadius = 210;
    // Six points test walkable approaches. The final point checks the building across the street.
    internal const int SamplesPerView = 7;
    private static readonly Dictionary<Vector2Int, Tile> tiles = new Dictionary<Vector2Int, Tile>();
    private static readonly MemoryMapTileCache roadTiles = new MemoryMapTileCache("gsi-road-centrelines-v1");
    private static readonly Queue<Vector2Int> cachedKeys = new Queue<Vector2Int>();
    private static readonly DataContractJsonSerializer reader = new DataContractJsonSerializer(typeof(Tile));
    private static Dictionary<string, List<(double2 origin, View view)>> stationApproaches;

    internal static bool IsKobeStation(JapanPlaceSearch.Place place) => place != null && place.Name == "神戸駅" &&
        place.Prefecture == "兵庫県" && math.length((new double2(place.Longitude, place.Latitude) -
        new double2(135.17822, 34.67922)) * MetersPerDegree(place.Latitude)) < 300;

    internal static IEnumerator Find(JapanPlaceSearch.Place place, List<View> views, PlateauDemoSource source)
    {
        double2 target = new double2(place.Longitude, place.Latitude);
        if (place.IsWaterfall)
        {
            if (place.Waterfall != null)
            {
                foreach (var eye in place.Waterfall.Approaches)
                    views.Add(new View(eye, target, views.Count, place.Waterfall.ViewDescription, ViewTerrain.WaterfallTrail));
            }
            else
            {
                // The map identifies this waterfall but supplies no surveyed lip, direction or visitor platform.
                // Compare the surrounding relief for a virtual viewpoint instead of landing on the crest.
                double2 metres = MetersPerDegree(target.y);
                for (int side = 0; side < 8; side++)
                {
                    double angle = math.radians(side * 45);
                    double2 eye = target + 60 * new double2(math.sin(angle), math.cos(angle)) / metres;
                    views.Add(new View(eye, target, 0, "地形から選んだ視点から滝の位置を展望（水流の個別再現なし）", ViewTerrain.WaterfallVicinity));
                }
            }
            yield break;
        }
        if (place.ScenicViews != null)
        {
            views.AddRange(place.ScenicViews);
            yield break;
        }
        if (KyotoStationScenery.Matches(place))
        {
            // The bus terminal's covered platforms occlude the station at street level.
            // Start the basket over the Shio-koji sidewalk, looking across them at the glass facade.
            double2 front = new double2(135.75828, 34.98615);
            const string description = "京都駅烏丸口・塩小路通の上空から駅ビル正面";
            views.Add(new View(new double2(135.7585469,34.9872611), front, 0, description, balloonHeight: 23f));
            views.Add(new View(new double2(135.7598245,34.9872815), front, 1, description, balloonHeight: 23f));
            views.Add(new View(new double2(135.7589499,34.9873089), front, 2, description, balloonHeight: 23f));
            yield break;
        }
        if (IsKobeStation(place))
        {
            // Kobe City north plaza plan; OSM north entrance node 5156973996 and paved footway 836149471.
            double2 entrance = new double2(135.1779387, 34.6798000);
            views.Add(new View(new double2(135.1776063, 34.6798221), entrance, 0, "神戸駅北口広場から駅舎正面"));
            views.Add(new View(new double2(135.1777060, 34.6798150), entrance, 1, "神戸駅北口広場から駅舎正面"));
            views.Add(new View(new double2(135.1775290, 34.6798288), entrance, 2, "神戸駅北口広場から駅舎正面"));
            yield break;
        }
        if (place.Name == "大阪駅" && place.Prefecture == "大阪府")
        {
            // The south plaza keeps both the ground-floor station frontage and South Gate
            // Building in view. The basket starts above the bus shelters and can descend.
            var eye = new double2(135.49630, 34.70075);
            var southGate = new double2(135.49620, 34.70153);
            views.Add(new View(eye, southGate, 0, "大阪駅南側の広場上空からサウスゲートビルディング正面", balloonHeight: 24f));
            yield break;
        }
        // Mapped, outdoor approaches to two large complexes where the original representative point is indoors.
        // Sapporo south plaza footway 233454171, west concourse. Ishigaki municipal offices, northwest forecourt.
        if (place.Name == "札幌駅" && place.Prefecture == "北海道")
        {
            // South public sidewalk (OSM way 431632685), framing the central clock across the plaza.
            double2 clockFront = new double2(141.3507628,43.0677748);
            views.Add(new View(new double2(141.3501620,43.0665913), clockFront,-220,"札幌駅南口広場の向かいから駅舎中央の時計方向"));
            views.Add(new View(new double2(141.3503551,43.0665913), clockFront,-190,"札幌駅南口広場の向かいから駅舎中央の時計方向"));
            views.Add(new View(new double2(141.3499904,43.0665678), clockFront,-185,"札幌駅南口広場の向かいから駅舎中央の時計方向"));
            double2 westConcourse = new double2(141.3502640, 43.0677082);
            views.Add(new View(new double2(141.3504195,43.0670772), westConcourse, -100, "札幌駅南口広場から西コンコース"));
            views.Add(new View(new double2(141.3504571,43.0669518), westConcourse, -92, "札幌駅南口広場から西コンコース"));
            views.Add(new View(new double2(141.3507843,43.0670733), new double2(141.3507628,43.0677748), -88, "札幌駅南口広場から駅舎"));
        }
        if (place.Name == "金沢駅" && place.Prefecture == "石川県")
        {
            // City east plaza plan; Tsuzumi-mon (OSM 6201257217) from the public footway 695815531.
            double2 gate = new double2(136.6491133,36.5777825);
            views.Add(new View(new double2(136.6498858,36.5775714),gate,-150,"金沢駅兼六園口の向かいから鼓門の方向"));
            views.Add(new View(new double2(136.6499984,36.5775154),gate,-135,"金沢駅兼六園口の向かいから鼓門の方向"));
            views.Add(new View(new double2(136.6500092,36.5778041),gate,-125,"金沢駅兼六園口の向かいから鼓門の方向"));
        }
        if (place.Name == "高松駅" && place.Prefecture == "香川県")
        {
            // The northeast public path is covered. Stand on the adjacent outdoor circular mosaic
            // visible in GSI's orthophoto; the BldA layer confirms 35–55 m of clearance to the facade.
            double2 entrance = new double2(134.0470487,34.3509610);
            views.Add(new View(new double2(134.0473598,34.3512445),entrance,-165,"高松駅東口の円形広場から駅舎正面"));
            views.Add(new View(new double2(134.0474617,34.3513242),entrance,-155,"高松駅東口の円形広場から駅舎正面"));
            views.Add(new View(new double2(134.0473276,34.3512622),entrance,-145,"高松駅東口の円形広場から駅舎正面"));
            views.Add(new View(new double2(134.0474671,34.3507041),entrance,-100,"高松駅東口の広場から駅舎方向"));
        }
        if (place.Name == "熊本駅" && place.Prefecture == "熊本県")
        {
            // The Shinkansen-guchi footway (OSM way 489068320) faces the west entrance
            // (node 4813492541) across a longer open approach than the east tram plaza.
            double2 westEntrance = new double2(130.6882364,32.7902104);
            views.Add(new View(new double2(130.6873941,32.7902915),westEntrance,-240,"熊本駅新幹線口の屋外歩道から西口駅舎方向"));
            views.Add(new View(new double2(130.6876244,32.7903392),westEntrance,-205,"熊本駅新幹線口の屋外歩道から西口駅舎方向"));
            double2 entrance = new double2(130.6887567,32.7900119);
            views.Add(new View(new double2(130.6894541,32.7898000),entrance,-140,"熊本駅白川口の駅前広場から駅舎方向"));
            views.Add(new View(new double2(130.6894809,32.7897594),entrance,-135,"熊本駅白川口の駅前広場から駅舎方向"));
            views.Add(new View(new double2(130.6893897,32.7898676),entrance,-130,"熊本駅白川口の駅前広場から駅舎方向"));
        }
        if (place.IsMunicipality && place.Name == "石垣市" && place.Prefecture == "沖縄県")
        {
            double2 hall = new double2(124.1851133,24.3446481);
            views.Add(new View(new double2(124.1842765,24.3445063), hall, -100, "石垣市役所の北西側から庁舎"));
            views.Add(new View(new double2(124.1843408,24.3443548), hall, -90, "石垣市役所の北西側から庁舎"));
            views.Add(new View(new double2(124.1844481,24.3446774), hall, -80, "石垣市役所の北西側から庁舎"));
        }
        if (place.Name.EndsWith("駅",StringComparison.Ordinal)) AddStationApproaches(place, target, views);

        // If a surveyed entrance is obstructed at its preferred eye point, look for other public
        // approaches to that same entrance. A long platform's middle can be several blocks away.
        if (views.Count > 0) target = views[0].Target;

        double2 scale = MetersPerDegree(target.y);
        double2 span = SearchRadius / scale;
        var northWest = TileIndex(target.x - span.x, target.y + span.y);
        var southEast = TileIndex(target.x + span.x, target.y - span.y);
        var candidates = new List<View>();
        var requests = new Dictionary<Vector2Int, UnityWebRequest>();
        var staleTiles = new Dictionary<Vector2Int, Tile>();
        try
        {
            for (int x = northWest.x; x <= southEast.x; x++)
                for (int y = northWest.y; y <= southEast.y; y++)
                {
                    var key = new Vector2Int(x, y);
                    if (tiles.TryGetValue(key, out var cached))
                    {
                        AddRoads(cached, target, scale, place, candidates);
                        continue;
                    }
                    var bytes = roadTiles.Read(16, x, y, out bool fresh);
                    if (bytes != null)
                    {
                        var saved = ReadTile(bytes);
                        if (saved?.features == null) roadTiles.Remove(16, x, y);
                        else if (fresh)
                        {
                            RememberRoads(key, saved);
                            AddRoads(saved, target, scale, place, candidates);
                            continue;
                        }
                        else staleTiles[key] = saved;
                    }
                    var request = UnityWebRequest.Get($"https://cyberjapandata.gsi.go.jp/xyz/experimental_rdcl/16/{x}/{y}.geojson");
                    requests.Add(key, request);
                    request.timeout = 5;
                    request.SendWebRequest();
                }
            foreach (var entry in requests)
            {
                var request = entry.Value;
                while (!request.isDone) yield return null;
                Tile tile = null;
                if (request.result == UnityWebRequest.Result.Success)
                {
                    var bytes = request.downloadHandler.data;
                    tile = ReadTile(bytes);
                    if (tile?.features != null)
                    {
                        roadTiles.Store(16, entry.Key.x, entry.Key.y, bytes);
                        RememberRoads(entry.Key, tile);
                    }
                }
                if (tile?.features == null && !staleTiles.TryGetValue(entry.Key, out tile)) continue;
                AddRoads(tile, target, scale, place, candidates);
            }
        }
        finally { foreach (var request in requests.Values) request.Dispose(); }

        float mapDeadline = Time.realtimeSinceStartup + 8;
        while (!source.FootprintsReady && Time.realtimeSinceStartup < mapDeadline) yield return null;
        candidates.Sort((a, b) => a.Score.CompareTo(b.Score));
        // Reserve a wider approach on each side of a large station or town hall. A whole ring of
        // equally close points can lie below the same platform canopy or behind the same facade.
        var sectors = new bool[4];
        var shorterFootpaths = new List<View>(4);
        foreach (View candidate in candidates)
        {
            if (views.Exists(other => math.length((other.Position - candidate.Position) * scale) < 12)) continue;
            if (source.TryArrivalClearance(candidate.Position.x,candidate.Position.y,candidate.Heading,out float clearance) &&
                clearance < math.min(32, math.length((candidate.Position-target)*scale) * .72))
            {
                if (candidate.MappedFootpath && clearance >= 8 && shorterFootpaths.Count < 4 &&
                    !shorterFootpaths.Exists(v => math.length((v.Position-candidate.Position)*scale) < 16))
                    shorterFootpaths.Add(candidate);
                continue;
            }
            if (views.Count >= 12)
            {
                int sector = (int)((candidate.Heading + 45) % 360) / 90;
                if (sectors[sector] || math.length((candidate.Position-target)*scale) < 100) continue;
                sectors[sector] = true;
            }
            views.Add(candidate);
            if (views.Count >= 16) break;
        }
        views.AddRange(shorterFootpaths);
        if (views.Count == 0 && !place.Name.EndsWith("駅", StringComparison.Ordinal))
            views.Add(new View(target, target, 0, "現地の地図上の代表点"));
    }

    internal static float CameraPitch(JapanPlaceSearch.Place place)
    {
        if (KyotoStationScenery.Matches(place)) return -2;
        if (place.Waterfall != null) return place.Waterfall.HeightMeters >= 20 ? -7 : -2;
        // Only the non-tracked city camera receives this architectural framing. Door alignment copies yaw only.
        if (place.Name == "札幌駅" && place.Prefecture == "北海道") return -12;
        return place.Name.EndsWith("駅", StringComparison.Ordinal) ? -7 : -3;
    }

    private static void AddStationApproaches(JapanPlaceSearch.Place place, double2 target, List<View> views)
    {
        if (stationApproaches == null)
        {
            stationApproaches = new Dictionary<string, List<(double2, View)>>();
            var file = Resources.Load<TextAsset>("MemoryDoorJapan/stationApproaches");
            if (file == null) return;
            foreach (string row in file.text.Split('\n'))
            {
                var fields = row.TrimEnd('\r').Split('\t');
                if (fields.Length != 9 || !Coordinate(fields[2], fields[3], out var center) ||
                    !Coordinate(fields[4],fields[5],out var eye) || !Coordinate(fields[6],fields[7],out var focus)) continue;
                string key = fields[0] + "\t" + fields[1];
                if (!stationApproaches.TryGetValue(key, out var entries))
                    stationApproaches.Add(key, entries = new List<(double2, View)>());
                entries.Add((center, new View(eye, focus, -65 + entries.Count, fields[8])));
            }
        }
        if (stationApproaches.TryGetValue(place.Name + "\t" + place.Prefecture, out var station))
            foreach (var entry in station)
                if (math.length((entry.origin - target) * MetersPerDegree(target.y)) <= 350) views.Add(entry.view);

        bool Coordinate(string lonText, string latText, out double2 point)
        {
            point = default;
            if (!double.TryParse(lonText, NumberStyles.Float, CultureInfo.InvariantCulture, out double lon) ||
                !double.TryParse(latText, NumberStyles.Float, CultureInfo.InvariantCulture, out double lat) ||
                lon < 122 || lon > 155 || lat < 20 || lat > 46) return false;
            point = new double2(lon,lat);
            return true;
        }
    }

    private static Tile ReadTile(byte[] bytes)
    {
        if (bytes == null || bytes.Length == 0) return null;
        try { using (var stream = new MemoryStream(bytes, false)) return (Tile)reader.ReadObject(stream); }
        catch (SerializationException) { return null; }
        catch (System.Xml.XmlException) { return null; }
        catch (System.Reflection.TargetInvocationException) { return null; }
    }

    private static void RememberRoads(Vector2Int key, Tile tile)
    {
        if (tiles.ContainsKey(key)) return;
        if (cachedKeys.Count >= 20) tiles.Remove(cachedKeys.Dequeue());
        tiles.Add(key, tile);
        cachedKeys.Enqueue(key);
    }

    private static void AddRoads(Tile tile, double2 target, double2 scale, JapanPlaceSearch.Place place, List<View> views)
    {
        if (tile.features == null) return;
        bool station = place.Name.EndsWith("駅", StringComparison.Ordinal);
        double desired = station ? 76 : 58;
        foreach (Feature feature in tile.features)
        {
            var road = feature?.properties;
            var line = feature?.geometry;
            if (road == null || road.state != "通常部" || road.motorway == "1" || road.tollSect == "有料" ||
                road.rdCtg == "高速自動車国道" || line?.type != "LineString" || line.coordinates == null) continue;
            for (int i = 1; i < line.coordinates.Length; i++)
            {
                var from = line.coordinates[i - 1];
                var to = line.coordinates[i];
                if (from == null || from.Length < 2 || to == null || to.Length < 2) continue;
                double2 a = (new double2(from[0], from[1]) - target) * scale;
                double2 b = (new double2(to[0], to[1]) - target) * scale;
                double2 delta = b - a;
                double length = math.length(delta);
                if (length < .1) continue;
                double2 tangent = delta / length;
                double nearest = math.clamp(-math.dot(a, tangent), 0, length);
                if (math.length(a + nearest * tangent) > SearchRadius) continue;
                AddPoint(a + nearest * tangent);
                // A long road passing through a plaza may have no vertex at a useful viewing distance.
                if (math.length(a + nearest * tangent) < desired)
                {
                    AddPoint(a + math.clamp(nearest - desired, 0, length) * tangent);
                    AddPoint(a + math.clamp(nearest + desired, 0, length) * tangent);
                }

                void AddPoint(double2 point)
                {
                    double distance = math.length(point);
                    if (distance < 14 || distance > SearchRadius) return;
                    double score = math.abs(distance - desired) + math.abs(math.dot(point / distance, tangent)) * 9;
                    if (road.type == "庭園路" || road.type == "徒歩道") score -= 9;
                    if (road.rnkWidth == "19.5m以上" || road.rdCtg == "国道") score += 10;
                    string description = place.IsMunicipality ? "中心地付近の道路から市街地" : station ? "駅周辺の道路から駅方向" : "近くの道路から目的地方向";
                    bool landmarkPath = !station && !place.IsMunicipality && (road.type == "徒歩道" || road.type == "庭園路");
                    views.Add(new View(target + point / scale, target, score, description, mappedFootpath: landmarkPath));
                }
            }
        }
    }

    internal static void AddSamples(double3[] points, int offset, View view)
    {
        points[offset] = view.GroundPoint();
        points[offset+1] = view.GroundPoint(6);
        points[offset+2] = view.GroundPoint(17);
        points[offset+3] = view.GroundPoint(32);
        points[offset+4] = view.GroundPoint(20,-20);
        points[offset+5] = view.GroundPoint(20,20);
        double bearing = math.radians(view.Heading);
        double2 forward = new double2(math.sin(bearing), math.cos(bearing));
        points[offset+6] = view.Terrain == ViewTerrain.Standard
            ? new double3(view.Position + 60 * forward / MetersPerDegree(view.Position.y), 0)
            : points[offset];
    }

    internal static int Select(List<View> views, CesiumSampleHeightResult terrain, CesiumSampleHeightResult roofs, PlateauDemoSource source)
    {
        int best = -1;
        double bestScore = double.PositiveInfinity;
        int nearFacade = -1;
        double nearScore = double.PositiveInfinity;
        for (int i = 0; i < views.Count; i++)
        {
            int eye = i * SamplesPerView, ahead = eye + 1;
            if (!Valid(terrain, eye)) continue;
            var view = views[i];
            if (view.Terrain != ViewTerrain.Standard)
            {
                if (UnderBuilding(eye)) continue;
                double ground = terrain.longitudeLatitudeHeightPositions[eye].z;
                double reliefScore = view.Score;
                if (view.Terrain == ViewTerrain.WaterfallVicinity) reliefScore += ground * .4;
                // The trail often descends steeply to the plunge pool. Only penalize uphill obstructions.
                for (int sample = 1; sample <= 3; sample++)
                    if (Valid(terrain, eye + sample))
                        reliefScore += math.max(0, terrain.longitudeLatitudeHeightPositions[eye + sample].z - ground - 2 - sample);
                if (reliefScore < bestScore) { best = i; bestScore = reliefScore; }
                continue;
            }
            float lift = view.BalloonHeight;
            if (UnderBuilding(eye,lift) || UnderBuilding(ahead,lift)) continue;
            if (Valid(terrain, ahead) && math.abs(terrain.longitudeLatitudeHeightPositions[eye].z -
                terrain.longitudeLatitudeHeightPositions[ahead].z) > 3) continue;
            double distance = math.length((view.Target-view.Position)*MetersPerDegree(view.Position.y));
            double needed = math.min(32, distance*.72);
            bool measured = source.TryArrivalClearance(view.Position.x,view.Position.y,view.Heading,out float clearance);
            // A mapped pedestrian path may legitimately face the landmark's facade at close range.
            // Keep it as a second choice only when both the eye and the first 8 m are open and level.
            if (view.MappedFootpath && measured && clearance >= 8 && Valid(terrain,ahead) &&
                math.abs(terrain.longitudeLatitudeHeightPositions[eye].z-terrain.longitudeLatitudeHeightPositions[ahead].z) < 1.5)
            {
                double pathScore = view.Score + math.max(0, 32-clearance);
                if (pathScore < nearScore) { nearFacade=i; nearScore=pathScore; }
            }
            if (UnderBuilding(eye+2,lift) || (measured && clearance < math.max(4, needed))) continue;
            bool leftBlocked = UnderBuilding(eye+4,lift), rightBlocked = UnderBuilding(eye+5,lift);
            if (leftBlocked && rightBlocked || UnderBuilding(eye+3,lift)) continue;
            double penalty = (leftBlocked || rightBlocked) ? 30 : 0;
            foreach (float side in new[] {-23f,23f})
                if (source.TryArrivalClearance(view.Position.x,view.Position.y,view.Heading+side,out float sideClear) && sideClear < math.min(20,needed))
                    penalty += 30;
            double score = view.Score + penalty;
            if (score < bestScore) { best=i; bestScore=score; }
        }
        return best >= 0 ? best : nearFacade;

        bool UnderBuilding(int index, float lift = 0) => Valid(terrain, index) && Valid(roofs, index) &&
            roofs.longitudeLatitudeHeightPositions[index].z - terrain.longitudeLatitudeHeightPositions[index].z > 2.2 + lift;
    }

    private static bool Valid(CesiumSampleHeightResult result, int index) => result?.sampleSuccess != null &&
        result.longitudeLatitudeHeightPositions != null && index < result.sampleSuccess.Length &&
        index < result.longitudeLatitudeHeightPositions.Length && result.sampleSuccess[index] &&
        math.isfinite(result.longitudeLatitudeHeightPositions[index].z);

    private static double2 MetersPerDegree(double latitude) => new double2(111320 * math.cos(math.radians(latitude)), 111132);

    private static Vector2Int TileIndex(double longitude, double latitude)
    {
        double radians = math.radians(latitude);
        return new Vector2Int((int)math.floor((longitude + 180) / 360 * 65536),
            (int)math.floor((1 - math.log(math.tan(radians) + 1 / math.cos(radians)) / math.PI_DBL) * 32768));
    }
}
