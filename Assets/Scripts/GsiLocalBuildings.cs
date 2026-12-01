using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CesiumForUnity;
using Unity.Mathematics;
using UnityEngine;

// Supplies real local footprints where streamed PLATEAU buildings are absent.
public sealed class GsiLocalBuildings : MonoBehaviour
{
    const int TilesPerWorld = 65536, Grid = 27;
    internal const float Radius = 745;
    const float BuildingBin = 40;
    static readonly MemoryMapTileCache BuildingTiles = new MemoryMapTileCache("gsi-optimal-blda-v1");
    PlateauDemoSource source;
    GameObject content;
    Material material;
    readonly List<Mesh> meshes = new List<Mesh>();
    readonly List<MeshRenderer> plateauRenderers = new List<MeshRenderer>();
    readonly List<MappedBuildingPart> fallbackParts = new List<MappedBuildingPart>();
    Dictionary<MeshRenderer, MappedBuildingCoverage> previousCoverage = new Dictionary<MeshRenderer, MappedBuildingCoverage>();
    Dictionary<MeshRenderer, MappedBuildingCoverage> activeCoverage = new Dictionary<MeshRenderer, MappedBuildingCoverage>();
    readonly HashSet<Vector2Int> visibleCells = new HashSet<Vector2Int>();
    readonly List<GsiBuildingFootprints.Building> mapped = new List<GsiBuildingFootprints.Building>();
    readonly Dictionary<Vector2Int, List<GsiBuildingFootprints.Building>> buildingBins =
        new Dictionary<Vector2Int, List<GsiBuildingFootprints.Building>>();
    readonly List<Rect> missingFootprintTiles = new List<Rect>();
    readonly List<Rect> osmCoverage = new List<Rect>();
    readonly HashSet<MappedBuildingPart> dirtyParts = new HashSet<MappedBuildingPart>();
    double centerLon, centerLat;
    CesiumSampleHeightResult sampledTerrain;
    double terrainBase;
    MeijiOtorii shrineGate;
    Vector2 shrineGateCenter;
    Vector2 castleCenter, volcanoPeak;
    CancellationTokenSource roofSampling;
    bool hasStationFront;
    float nextCheck;
    public bool IsVisible { get; private set; }
    public bool FootprintsReady { get; private set; }
    public bool HasMappedBuildings => mapped.Count > 0;
    public int GsiBuildingCount { get; private set; }
    public int OsmBuildingCount { get; private set; }
    public int VisibleBuildingCount { get; private set; }
    public int MissingTileCount => missingFootprintTiles.Count;
    public int SurveyRoofCells => visibleCells.Count;
    public void Refocus(double lon, double lat)
    {
        if (source && LocalMeters(lon, lat).sqrMagnitude > 240 * 240)
            Load(source, lon, lat, hasStationFront);
    }


    internal bool HasVisibleBuildingIn(Camera camera, Plane[] frustum)
    {
        if (!IsVisible || !camera) return false;
        foreach (var part in fallbackParts)
        {
            var r = part.renderer;
            if (r && r.enabled && r.gameObject.activeInHierarchy && !r.forceRenderingOff &&
                (camera.cullingMask & (1 << r.gameObject.layer)) != 0 &&
                GeometryUtility.TestPlanesAABB(frustum, r.bounds))
                return true;
        }
        return false;
    }

    public bool IsAwaitingDetailAt(Vector3 worldPosition)
    {
        if (!IsVisible || !content || !content.activeInHierarchy) return false;
        Vector3 local = content.transform.InverseTransformPoint(worldPosition);
        if (Mathf.Abs(local.x) > Radius || Mathf.Abs(local.z) > Radius) return false;
        var point = new Vector2(local.x, local.z);
        foreach (var part in fallbackParts)
            if (part.renderer.enabled && part.tile.Contains(point))
            {
                // Wait only when a fallback actually occupies the immediate arrival block.
                if (!buildingBins.TryGetValue(Bin(point), out var near)) continue;
                foreach (var building in near)
                    if (!building.superseded && (building.center - point).sqrMagnitude < 45 * 45 &&
                        !visibleCells.Contains(MappedBuildingCoverage.Key(building.center))) return true;
            }
        return false;
    }

    public void Load(PlateauDemoSource owner, double lon, double lat, bool reserveKobeFront)
    {
        Clear();
        source = owner;
        roofSampling = new CancellationTokenSource();
        centerLon = lon;
        centerLat = lat;
        castleCenter = LocalMeters(139.88085, 35.632077);
        volcanoPeak = LocalMeters(139.8845468, 35.6256963);

        hasStationFront = reserveKobeFront;
        StartCoroutine(Generate(lon, lat));
    }
    public void Clear()
    {
        StopAllCoroutines();
        roofSampling?.Cancel();
        roofSampling?.Dispose();
        roofSampling = null;
        if (content)
        {
            content.SetActive(false);
            Destroy(content);
        }
        foreach (var mesh in meshes)
            if (mesh)
                Destroy(mesh);
        meshes.Clear();
        content = null;
        shrineGate = null;
        plateauRenderers.Clear();
        fallbackParts.Clear();
        previousCoverage.Clear();
        activeCoverage.Clear();
        visibleCells.Clear();
        buildingBins.Clear();
        osmCoverage.Clear();
        dirtyParts.Clear();
        GsiBuildingCount = OsmBuildingCount = VisibleBuildingCount = 0;
        IsVisible = false;
        mapped.Clear();
        missingFootprintTiles.Clear();
        sampledTerrain = null;
        FootprintsReady = false;
    }
    void OnDisable() => Clear();
    void OnDestroy()
    {
        if (material)
            Destroy(material);
    }
    void Update()
    {
        if (!content || Time.unscaledTime < nextCheck)
            return;
        nextCheck = Time.unscaledTime + 1;
        UpdateVisibility();
    }
    void UpdateVisibility()
    {
        if (!source || !source.IsPlateau || !source.buildings)
        {
            content.SetActive(false);
            IsVisible = false;
            return;
        }
        content.SetActive(true);
        if (fallbackParts.Count == 0) return;
        var origin = content.transform;
        source.buildings.GetComponentsInChildren(false, plateauRenderers);
        bool changed = false;
        float frameStart = Time.realtimeSinceStartup;
        bool pending = false;
        int working = 0;
        foreach (var d in previousCoverage.Values) if (d.sampling != null && !d.sampling.IsCompleted) working++;
        foreach (var r in plateauRenderers)
        {
            if (!r.enabled || r.forceRenderingOff || r.bounds.SqrDistance(origin.position) > 2 * Radius * Radius ||
                !r.TryGetComponent<MeshFilter>(out var filter) || !filter.sharedMesh) continue;
            if (!previousCoverage.TryGetValue(r, out var detail) || detail.mesh != filter.sharedMesh)
            {
                if (working >= 2 || Time.realtimeSinceStartup - frameStart > .003f) { pending = true; continue; }
                detail = new MappedBuildingCoverage(filter.sharedMesh, origin.worldToLocalMatrix * r.localToWorldMatrix, Radius,
                    true, roofSampling.Token);
                if (detail.sampling != null) working++;
                changed = true;
            }
            if (!detail.published)
            {
                if (detail.sampling != null && !detail.sampling.IsCompleted) pending = true;
                else
                {
                    detail.published = true;
                    if (detail.sampling != null && detail.sampling.IsFaulted)
                        Debug.LogWarning("[GSI Buildings] Cannot project survey mesh: " + detail.sampling.Exception.GetBaseException().Message);
                    changed = true;
                }
            }
            activeCoverage.Add(r, detail);
        }
        if (pending) nextCheck = Time.unscaledTime + .10f;
        changed |= activeCoverage.Count != previousCoverage.Count;
        previousCoverage.Clear();
        (previousCoverage, activeCoverage) = (activeCoverage, previousCoverage);
        if (changed)
        {
            visibleCells.Clear();
            foreach (var d in previousCoverage.Values) if (d.published) visibleCells.UnionWith(d.cells);
            if (shrineGate)
            {
                int surveyed = 0;
                for (int i=-1;i<=1;i++)
                    if (visibleCells.Contains(MappedBuildingCoverage.Key(shrineGateCenter + new Vector2(-.26f,4f)*i))) surveyed++;
                shrineGate.gameObject.SetActive(surveyed < 2);
            }
        }
        if (!changed && dirtyParts.Count == 0) return;
        VisibleBuildingCount = 0;
        foreach (var part in fallbackParts)
        {
            if (changed || dirtyParts.Contains(part)) part.Apply(visibleCells);
            VisibleBuildingCount += part.Visible;
        }
        dirtyParts.Clear();
        IsVisible = VisibleBuildingCount > 0;
    }

    static Vector2Int Bin(Vector2 p) => new Vector2Int(Mathf.FloorToInt(p.x / BuildingBin), Mathf.FloorToInt(p.y / BuildingBin));
    void IndexBuilding(GsiBuildingFootprints.Building building)
    {
        mapped.Add(building);
        var first = Bin(building.min - Vector2.one * 1.25f);
        var last = Bin(building.max + Vector2.one * 1.25f);
        for (int y = first.y; y <= last.y; y++)
        for (int x = first.x; x <= last.x; x++)
        {
            var key = new Vector2Int(x,y);
            if (!buildingBins.TryGetValue(key, out var group)) buildingBins.Add(key, group = new List<GsiBuildingFootprints.Building>());
            group.Add(building);
        }
    }
    bool HasBetterFootprintAt(Vector2 p, int rank)
    {
        if (buildingBins.TryGetValue(Bin(p), out var group))
            foreach (var b in group)
                if (b.Priority > rank && MappedBuildingCoverage.Contains(b, p)) return true;
        return false;
    }
    bool BakedRoofAt(Vector2 p, int _)
    {
        double lon = centerLon + p.x / (111319.4908 * Math.Cos(centerLat * Math.PI / 180));
        double lat = centerLat + p.y / 111319.4908;
        return source.mover.TryLocalFlightSurface(lon, lat, out double ground, out double roof, false) && roof > ground + 1.5;
    }

    IEnumerator Generate(double lon, double lat)
    {
        if (!source.terrain)
            yield break;
        var geo = source.terrain.GetComponentInParent<CesiumGeoreference>();
        if (!geo)
            yield break;
        double radians = lat * Math.PI / 180;
        double cx = (lon + 180) / 360 * TilesPerWorld;
        double cy = (1 - Math.Log(Math.Tan(radians) + 1 / Math.Cos(radians)) / Math.PI) * .5 * TilesPerWorld;
        float tileMeters = (float)(40075016.68558 * Math.Cos(radians) / TilesPerWorld);
        double DegreesX(float meters) => lon + meters / tileMeters / TilesPerWorld * 360;
        double DegreesY(float meters) =>
            Math.Atan(Math.Sinh(Math.PI * (1 - 2 * (cy - meters / tileMeters) / TilesPerWorld))) * 180 / Math.PI;
        var grid = new double3[Grid * Grid];
        float step = Radius * 2 / (Grid - 1);
        for (int row = 0; row < Grid; row++)
            for (int col = 0; col < Grid; col++)
                grid[row * Grid + col] = new double3(DegreesX(-Radius + col * step), DegreesY(-Radius + row * step), 0);
        int middle = (Grid * Grid) / 2, datum = middle;
        CesiumSampleHeightResult h = null;
        for (int attempt = 0; attempt < 2 && h == null; attempt++)
        {
            var heights = source.terrain.SampleHeightMostDetailed(grid);
            // Keep a slow request alive until the station can offer a retry; discard it on destination change.
            while (!heights.IsCompleted) yield return null;
            if (!heights.IsCanceled && !heights.IsFaulted)
            {
                var result = heights.Result;
                if (source.mover && source.mover.HasLocalDestinationGround)
                    for (int i = 0; i < grid.Length; i++)
                        if (source.mover.TryLocalFlightSurface(grid[i].x, grid[i].y, out double ground, out _, false))
                        {
                            result.longitudeLatitudeHeightPositions[i] = new double3(grid[i].x, grid[i].y, ground);
                            result.sampleSuccess[i] = true;
                        }
                if (!result.sampleSuccess[middle])
                {
                    int nearest = int.MaxValue;
                    for (int i = 0; i < result.sampleSuccess.Length; i++)
                    {
                        if (!result.sampleSuccess[i]) continue;
                        int dx = i % Grid - Grid / 2, dz = i / Grid - Grid / 2, distance = dx*dx + dz*dz;
                        if (distance < nearest) { datum = i; nearest = distance; }
                    }
                }
                if (result.sampleSuccess[datum]) h = result;
            }
            if (h == null && attempt == 0) yield return new WaitForSecondsRealtime(1f);
        }
        if (h == null) yield break;
        // The ENU origin is only a vertical datum. Its own DEM sample can be absent on water
        // while neighbouring streets and buildings still have surveyed elevations.
        double baseHeight = h.longitudeLatitudeHeightPositions[datum].z;
        sampledTerrain = h;
        terrainBase = baseHeight;
        content = new GameObject("国土地理院 建物外形（推定高さ）");
        content.transform.SetParent(geo.transform, false);
        var anchor = content.AddComponent<CesiumGlobeAnchor>();
        anchor.longitudeLatitudeHeight = new double3(lon, lat, baseHeight);
        anchor.rotationEastUpNorth = quaternion.identity;
        if (!material)
        {
            var facade = Resources.Load<Material>("MemoryDoorJapan/BuildingSurfaceMaterial");
            if (!facade)
            {
                Debug.LogWarning("[GSI Buildings] Facade material missing");
                yield break;
            }
            material = new Material(facade);
        }
        var entrance = LocalMeters(135.1779387, 34.6798000);
        bool hasEntranceHeight = TryHeight(entrance, out float entranceHeight);
        material.SetVector("_StationCut", new Vector4(entrance.x, entranceHeight, entrance.y, hasStationFront && hasEntranceHeight ? 1 : 0));
        shrineGateCenter = LocalMeters(MeijiOtorii.Longitude, MeijiOtorii.Latitude);
        if (Mathf.Abs(shrineGateCenter.x) <= Radius && Mathf.Abs(shrineGateCenter.y) <= Radius &&
            TryHeight(shrineGateCenter, out float gateGround))
            shrineGate = MeijiOtorii.Place(content.transform, shrineGateCenter, gateGround);
        StartCoroutine(LoadOsm(lon, lat));
        var tiles = new List<Vector2Int>();
        int firstX = (int)Math.Floor(cx - Radius / tileMeters), lastX = (int)Math.Floor(cx + Radius / tileMeters);
        int firstY = (int)Math.Floor(cy - Radius / tileMeters), lastY = (int)Math.Floor(cy + Radius / tileMeters);
        for (int y = firstY; y <= lastY; y++)
            for (int x = firstX; x <= lastX; x++)
                tiles.Add(new Vector2Int(x, y));
        var point = new Vector2((float)(cx - firstX), (float)(cy - firstY));
        float Distance(Vector2Int t) => (new Vector2(t.x - firstX + .5f, t.y - firstY + .5f) - point).sqrMagnitude;
        tiles.Sort((a, b) => Distance(a).CompareTo(Distance(b)));
        Rect BoundsOf(Vector2Int tile) => new Rect((float)(tile.x - cx) * tileMeters, (float)(cy - tile.y - 1) * tileMeters,
                                    tileMeters, tileMeters);
        foreach (var tile in tiles) missingFootprintTiles.Add(BoundsOf(tile));
        int initialCount = tiles.Count;
        for (int tileIndex = 0; tileIndex < tiles.Count; tileIndex++)
        {
            var tile = tiles[tileIndex];
            Rect bounds = BoundsOf(tile);
            List<GsiBuildingFootprints.Building> footprints = null;
            yield return FetchFootprints(tile, cx, cy, tileMeters, result => footprints = result);
            if (footprints == null)
            {
                if (tileIndex < initialCount) tiles.Add(tile);
                continue;
            }
            yield return BuildPart(footprints, bounds, "GSI " + tile.x + "/" + tile.y, false);
            missingFootprintTiles.Remove(bounds);
            if (bounds.Contains(Vector2.zero)) FootprintsReady = true;
        }
        FootprintsReady = true;
        Debug.Log($"[GSI Buildings] GSI={GsiBuildingCount} OSM={OsmBuildingCount} visible={VisibleBuildingCount} " +
                  $"meshes={meshes.Count} missingGSI={missingFootprintTiles.Count} radius={Radius} at {lat}, {lon}");
    }

    IEnumerator LoadOsm(double lon, double lat)
    {
        var tiles = new Queue<List<JapanLandCover.Shape>>();
        bool done = false;
        IEnumerator Fetch()
        {
            yield return JapanLandCover.Fetch(lon, lat, Radius, null, shapes => tiles.Enqueue(shapes));
            done = true;
        }
        StartCoroutine(Fetch());
        while (!done || tiles.Count > 0)
        {
            if (tiles.Count == 0) { yield return null; continue; }
            var shapes = tiles.Dequeue();
            var token = roofSampling.Token;
            var build = Task.Run(() =>
            {
                var footprints = new List<GsiBuildingFootprints.Building>();
                var groups = new Dictionary<Vector2Int,List<GsiBuildingFootprints.Building>>();
                Rect clip = default;
                foreach (var shape in shapes)
                {
                    token.ThrowIfCancellationRequested();
                    if (shape.tileBounds.width > 0) clip = shape.tileBounds;
                    if (shape.building) GsiBuildingFootprints.FromOpenMapTiles(shape, footprints);
                }
                // A z14 tile may contain thousands of homes. Cull and upload a few blocks at a time.
                foreach (var b in footprints)
                {
                    var key = new Vector2Int(Mathf.FloorToInt(b.center.x / 250), Mathf.FloorToInt(b.center.y / 250));
                    if (!groups.TryGetValue(key,out var group)) groups.Add(key,group = new List<GsiBuildingFootprints.Building>());
                    group.Add(b);
                }
                return (clip, groups);
            }, token);
            while (!build.IsCompleted) yield return null;
            if (build.IsFaulted) { Debug.LogWarning("[GSI Buildings] OSM footprints: " + build.Exception.GetBaseException().Message); continue; }
            if (build.IsCanceled) yield break;
            var (bounds, regions) = build.Result;
            if (bounds.width <= 0 || bounds.height <= 0) continue;
            var keys = new List<Vector2Int>(regions.Keys);
            float Distance(Vector2Int k) => (new Vector2(k.x+.5f,k.y+.5f)).sqrMagnitude;
            keys.Sort((a,b) => Distance(a).CompareTo(Distance(b)));
            foreach (var key in keys)
                yield return BuildPart(regions[key], bounds, "OpenStreetMap 建物 " + key, true);
            osmCoverage.Add(bounds);
            if (bounds.Contains(Vector2.zero)) FootprintsReady = true;
        }
        Debug.Log($"[GSI Buildings] OpenStreetMap footprints={OsmBuildingCount} tiles={osmCoverage.Count} visible={VisibleBuildingCount}");
    }

    IEnumerator BuildPart(List<GsiBuildingFootprints.Building> footprints, Rect bounds, string name, bool osm)
    {
        var meshData = new GsiBuildingMesh();
        var entries = new List<MappedBuildingPart.Entry>();
        Vector2 min = Vector2.one * float.PositiveInfinity, max = -min;
        bool baked = source.mover && source.mover.HasLocalDestinationGround;
        for (int i = 0; i < footprints.Count; i++)
        {
            var building = footprints[i];
            if (IsSurveyedVolcanoMass(building)) continue;
            if (TryHeight(building.center, out float ground))
            {
                if (shrineGate && MeijiOtorii.IsOutline(building, shrineGateCenter))
                {
                    building.mappedHeight = 12;
                    building.roofEllipsoidHeight = terrainBase + shrineGate.transform.localPosition.y + 12;
                    IndexBuilding(building);
                    continue;
                }
                int first = meshData.Indices.Count;
                building.roofEllipsoidHeight = terrainBase + ground + building.RenderHeight;
                float low = ground;
                foreach (var ring in building.rings)
                    foreach (var vertex in ring)
                        if (TryHeight(vertex, out float z)) low = Mathf.Min(low, z);
                // OSM way 217727348 encloses the castle's 36 x 37 m footprint.
                // The mapped parts inside it carry their own 20, 30, 35 and 51 m heights.
                Vector2 castleOffset = building.center - castleCenter;
                Vector2 extent = building.max - building.min;
                bool castle = Mathf.Abs(castleOffset.x) < 16 && Mathf.Abs(castleOffset.y) < 18 &&
                    extent.x < 40 && extent.y < 40;
                meshData.Add(building, ground, low - 4, bounds, castle);
                int length = meshData.Indices.Count - first;
                if (length > 0)
                {
                    entries.Add(new MappedBuildingPart.Entry(building, first, length));
                    min = Vector2.Min(min, building.min); max = Vector2.Max(max, building.max);
                    IndexBuilding(building);
                    if (osm) OsmBuildingCount++; else GsiBuildingCount++;
                }
            }
            if ((i & 47) == 47) yield return null;
        }
        var mesh = meshData.Create(true);
        if (!mesh) yield break;
        meshes.Add(mesh);
        var obj = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
        obj.transform.SetParent(content.transform, false);
        obj.GetComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = obj.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        Rect footprintBounds = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        var part = new MappedBuildingPart(renderer, footprintBounds, mesh, meshData.Indices, entries);
        fallbackParts.Add(part);
        dirtyParts.Add(part);
        if (baked) part.CheckMappedOverlap(BakedRoofAt, footprintBounds, 3);
        part.CheckMappedOverlap(HasBetterFootprintAt, footprintBounds, 2);
        foreach (var existing in fallbackParts)
            if (existing != part && existing.tile.Overlaps(footprintBounds) &&
                existing.CheckMappedOverlap(HasBetterFootprintAt, footprintBounds, osm ? 2 : 1)) dirtyParts.Add(existing);
        UpdateVisibility();
    }

    bool IsSurveyedVolcanoMass(GsiBuildingFootprints.Building building)
    {
        Vector2 p = building.center - volcanoPeak;
        if (Mathf.Abs(p.x) > 100 || p.y < -35 || p.y > 160) return false;
        Vector2 size = building.max - building.min;
        // The terrain already models Mount Prometheus. The 51 m OSM inner way 1292315031
        // and two GSI BldA envelopes of the landform would extrude it a second time.
        // Match those particular footprints and keep the smaller waterfront structures.
        if (building.fromOsm)
            return (p - new Vector2(-49, 10)).sqrMagnitude < 12*12 &&
                building.RenderHeight >= 45 && size.x < 36 && size.y < 58;
        return size.x > 100 && size.y > 65 &&
            ((p - new Vector2(9, -8)).sqrMagnitude < 28*28 || (p - new Vector2(6, 101)).sqrMagnitude < 28*28);
    }

    static IEnumerator FetchFootprints(Vector2Int tile, double cx, double cy, float meters,
        Action<List<GsiBuildingFootprints.Building>> done)
    {
        List<GsiBuildingFootprints.Building> Decode(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return null;
            try { return GsiBuildingFootprints.Read(bytes, tile.x - cx, tile.y - cy, meters, Radius); }
            catch (Exception e) { Debug.LogWarning("[GSI Buildings] Unreadable " + tile + ": " + e.Message); return null; }
        }

        byte[] cached = BuildingTiles.Read(16, tile.x, tile.y, out bool fresh);
        var saved = Decode(cached);
        if (cached != null && saved == null) BuildingTiles.Remove(16, tile.x, tile.y);
        if (fresh && saved != null) { done(saved); yield break; }
        byte[] downloaded = null;
        yield return JapanGsiBuildingTiles.Fetch(tile.x, tile.y, bytes => downloaded = bytes);
        var live = Decode(downloaded);
        if (live != null) BuildingTiles.Store(16, tile.x, tile.y, downloaded);
        done(live ?? saved);
    }

    bool TryHeight(Vector2 p, out float elevation)
    {
        var h = sampledTerrain;
        float step = Radius * 2 / (Grid - 1);
        elevation = 0;
        if (h == null) return false;
        float x = Mathf.Clamp((p.x + Radius) / step, 0, Grid - 1.0001f),
              y = Mathf.Clamp((p.y + Radius) / step, 0, Grid - 1.0001f);
        int col = (int)x, row = (int)y, a = row * Grid + col;
        int b = a + 1, c = a + Grid, d = c + 1;
        if (!h.sampleSuccess[a] || !h.sampleSuccess[b] || !h.sampleSuccess[c] || !h.sampleSuccess[d])
        {
            // Weight the remaining neighbouring DEM samples at a coastline or survey edge.
            double sum = 0, weight = 0;
            void Add(int index, float w)
            {
                if (h.sampleSuccess[index] && w > 0) { sum += h.longitudeLatitudeHeightPositions[index].z * w; weight += w; }
            }
            float u = x - col, v = y - row;
            Add(a, (1-u)*(1-v)); Add(b, u*(1-v)); Add(c, (1-u)*v); Add(d, u*v);
            if (weight < .1) return false;
            elevation = (float)(sum/weight - terrainBase);
            return float.IsFinite(elevation);
        }
        double low =
            math.lerp(h.longitudeLatitudeHeightPositions[a].z, h.longitudeLatitudeHeightPositions[b].z, x - col);
        double high =
            math.lerp(h.longitudeLatitudeHeightPositions[c].z, h.longitudeLatitudeHeightPositions[d].z, x - col);
        elevation = (float)(math.lerp(low, high, y - row) - terrainBase);
        return !float.IsNaN(elevation) && !float.IsInfinity(elevation);
    }
    Vector2 LocalMeters(double lon, double lat)
    {
        return new Vector2((float)((lon - centerLon) * 111319.4908 * Math.Cos(centerLat * Math.PI / 180)),
                           (float)((lat - centerLat) * 111319.4908));
    }
    internal bool TryGroundHeight(double longitude, double latitude, out double ellipsoidHeight)
    {
        ellipsoidHeight = 0;
        var p = LocalMeters(longitude, latitude);
        if (sampledTerrain == null || Mathf.Abs(p.x) >= Radius || Mathf.Abs(p.y) >= Radius) return false;
        float scale = (Grid - 1) / (2 * Radius);
        int x = Mathf.Clamp(Mathf.FloorToInt((p.x + Radius) * scale), 0, Grid - 2);
        int z = Mathf.Clamp(Mathf.FloorToInt((p.y + Radius) * scale), 0, Grid - 2);
        double min = double.PositiveInfinity, max = double.NegativeInfinity;
        for (int dz = 0; dz < 2; dz++)
        for (int dx = 0; dx < 2; dx++)
        {
            int i = (z + dz)*Grid + x + dx;
            if (!sampledTerrain.sampleSuccess[i]) return false;
            double height = sampledTerrain.longitudeLatitudeHeightPositions[i].z;
            min = Math.Min(min, height); max = Math.Max(max, height);
        }
        // Ground details need sub-metre contact. Keep a coarse terrain patch off ridges and sea cliffs.
        if (max - min > 1.5 || !TryHeight(p, out float relative)) return false;
        ellipsoidHeight = terrainBase + relative;
        return true;
    }
    public bool TryArrivalClearance(double lon, double lat, float heading, out float meters)
    {
        meters = 100;
        if (!FootprintsReady || mapped.Count == 0)
            return false;
        Vector2 eye = LocalMeters(lon, lat);
        if (Mathf.Abs(eye.x) > Radius - 100 || Mathf.Abs(eye.y) > Radius - 100)
            return false;
        float angle = heading * Mathf.Deg2Rad;
        var ray = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle));
        var side = new Vector2(ray.y, -ray.x) * 1.5f;
        Vector2 end = eye + ray * 100, extent = new Vector2(Mathf.Abs(side.x), Mathf.Abs(side.y));
        Vector2 min = Vector2.Min(eye, end) - extent, max = Vector2.Max(eye, end) + extent;
        foreach (var building in mapped)
        {
            if (building.superseded || min.x > building.max.x || min.y > building.max.y || max.x < building.min.x || max.y < building.min.y)
                continue;
            for (int index = -1; index <= 1; index++)
            {
                Vector2 start = eye + side * index;
                bool inside = false;
                foreach (var ring in building.rings)
                {
                    Vector2 a = ring[ring.Count - 1];
                    foreach (var b in ring)
                    {
                        if ((a.y > start.y) != (b.y > start.y) &&
                            start.x < (b.x - a.x) * (start.y - a.y) / (b.y - a.y) + a.x)
                            inside = !inside;
                        Vector2 edge = b - a, delta = a - start;
                        float denominator = Cross(ray, edge);
                        if (Mathf.Abs(denominator) > .00001f)
                        {
                            float distance = Cross(delta, edge) / denominator, u = Cross(delta, ray) / denominator;
                            if (u >= 0 && u <= 1 && distance >= 0)
                                meters = Mathf.Min(meters, distance);
                        }
                        a = b;
                    }
                }
                if (inside)
                {
                    meters = 0;
                    return true;
                }
            }
        }
        return true;
    }
    // Use the same roof elevations as the fallback mesh. The sample footprint includes the basket's width.
    public bool TryBalloonSurface(double lon, double lat, out double ground, out double roof)
    {
        ground=0;
        roof=double.NegativeInfinity;
        Vector2 p = LocalMeters(lon, lat);
        if (!FootprintsReady || Mathf.Abs(p.x)>Radius || Mathf.Abs(p.y)>Radius || !TryHeight(p,out float h)) return false;
        const float clearance = 1.25f;
        var footprint = new Rect(p.x-clearance, p.y-clearance, 2*clearance, 2*clearance);
        // A coarse footprint height must never override a taller, visible surveyed roof.
        var first = MappedBuildingCoverage.Key(footprint.min);
        var last = MappedBuildingCoverage.Key(footprint.max);
        for (int z = first.y; z <= last.y; z++)
        for (int x = first.x; x <= last.x; x++)
            if (visibleCells.Contains(new Vector2Int(x, z))) return false;
        foreach (var missing in missingFootprintTiles)
            if (missing.Overlaps(footprint))
            {
                bool mappedTile = false;
                foreach (var tile in osmCoverage)
                    if (tile.Contains(p)) { mappedTile = true; break; }
                if (!mappedTile) return false;
            }
        ground=terrainBase+h;
        if (shrineGate && shrineGate.gameObject.activeSelf && MeijiOtorii.BelowBeam(p-shrineGateCenter,clearance))
            roof = terrainBase + shrineGate.transform.localPosition.y + 12;
        if (!buildingBins.TryGetValue(Bin(p), out var candidates)) return true;
        foreach (var building in candidates)
        {
            if (building.superseded || p.x < building.min.x-clearance ||
                p.x > building.max.x+clearance || p.y < building.min.y-clearance || p.y > building.max.y+clearance) continue;
            bool inside = false, nearEdge = false;
            foreach (var ring in building.rings)
            {
                var a = ring[ring.Count-1];
                foreach (var b in ring)
                {
                    if ((a.y > p.y) != (b.y > p.y) && p.x < (b.x-a.x)*(p.y-a.y)/(b.y-a.y)+a.x)
                        inside = !inside;
                    Vector2 edge = b-a;
                    float along = Mathf.Clamp01(Vector2.Dot(p-a,edge)/Mathf.Max(.00001f,edge.sqrMagnitude));
                    if ((p-a-edge*along).sqrMagnitude <= clearance*clearance) nearEdge = true;
                    a = b;
                }
            }
            if (inside || nearEdge)
            {
                double top = double.IsNaN(building.roofEllipsoidHeight) ?
                    ground + building.RenderHeight : building.roofEllipsoidHeight;
                roof = Math.Max(roof, top);
            }
        }
        return true;
    }
    static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
}
