using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using CesiumForUnity;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

// The tint is sampled on Cesium's own terrain triangles. The separate meshes add relief at walking height.
public sealed class MappedGroundCover : MonoBehaviour
{
    const int Radius = 256, MaskSize = 256, BatchSize = 128;
    const int RoadRadius = 768, RoadPixels = 1024;
    static readonly int Mask = Shader.PropertyToID("_MemoryGroundMask");
    static readonly int WorldToMap = Shader.PropertyToID("_MemoryWorldToGroundUV");
    static readonly int Enabled = Shader.PropertyToID("_MemoryGroundMaskEnabled");
    static readonly int FrameEnabled = Shader.PropertyToID("_MemoryGroundFrameEnabled");
    static readonly int RoadMap = Shader.PropertyToID("_MemoryRoadMap");
    static readonly int RoadMapScale = Shader.PropertyToID("_MemoryRoadMapScale");
    static readonly int WaterMap = Shader.PropertyToID("_MemoryWaterMap");
    static readonly int WaterMapScale = Shader.PropertyToID("_MemoryWaterMapScale");
    static readonly int RoadFinish = Shader.PropertyToID("_MemoryRoadFinish");
    static readonly int RoadArtAvailable = Shader.PropertyToID("_MemoryRoadArtAvailable");

    Cesium3DTileset terrain;
    CesiumGeoreference geo;
    Texture2D mask;
    Texture2D roadMask, roadFinish, waterMask;
    Material detailMaterial;
    readonly List<Mesh> meshes = new List<Mesh>();
    Matrix4x4 previous;
    public int GrassPatches { get; private set; }
    public int RockPatches { get; private set; }
    public int TreeCount { get; private set; }
    public int CherryTreeCount { get; private set; }
    public int ShrubCount { get; private set; }

    internal static MappedGroundCover Load(PlateauDemoSource source, double lon, double lat)
    {
        var owner = source.terrain.GetComponentInParent<CesiumGeoreference>();
        if (!owner) return null;
        var go = new GameObject("地表分類・樹林・草地・露岩");
        go.transform.SetParent(owner.transform, false);
        var anchor = go.AddComponent<CesiumGlobeAnchor>();
        anchor.longitudeLatitudeHeight = new double3(lon, lat, 0);
        anchor.rotationEastUpNorth = quaternion.identity;
        var cover = go.AddComponent<MappedGroundCover>();
        cover.terrain = source.terrain;
        cover.geo = owner;
        if (source.mover && !source.mover.HasLocalDestinationGround)
            go.AddComponent<MappedAerialPhoto>().Load(lon,lat);
        cover.StartCoroutine(cover.Build(source, lon, lat));
        return cover;
    }

    IEnumerator Build(PlateauDemoSource source, double lon, double lat)
    {
        JapanLandCover.Map map = null;
        yield return JapanLandCover.Fetch(lon, lat, RoadRadius, result => map = result);
        if (map == null || !terrain) yield break;
        StartCoroutine(BuildSurfaceMap(map, false));
        StartCoroutine(BuildSurfaceMap(map, true));

        var pixels = new Color32[MaskSize * MaskSize];
        bool any = false;
        for (int row = 0; row < MaskSize; row++)
        {
            for (int col = 0; col < MaskSize; col++)
            {
                float east = ((col + .5f) / MaskSize * 2 - 1) * Radius;
                float north = ((row + .5f) / MaskSize * 2 - 1) * Radius;
                var kind = map.At(east, north);
                if (kind == JapanLandCover.Kind.None)
                {
                    byte surface = map.OpenSurfaceMask(east,north);
                    if (surface != 0)
                    {
                        pixels[row * MaskSize + col] = new Color32(0, 0, 0, surface);
                        any = true;
                    }
                    continue;
                }
                pixels[row * MaskSize + col] = kind == JapanLandCover.Kind.Grass
                    ? new Color32(255, 0, 0, 0) : kind == JapanLandCover.Kind.Rock
                    ? new Color32(0, 255, 0, 0) : new Color32(0, 0, 255, 0);
                any = true;
            }
            if (row % 4 == 3) yield return null;
        }
        if (any)
        {
            mask = new Texture2D(MaskSize, MaskSize, TextureFormat.RGBA32, true, true)
            {
                name = "Mapped lawn, rock and woodland", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear
            };
            mask.SetPixels32(pixels);
            mask.Apply(true, true);
            Shader.SetGlobalTexture(Mask, mask);
            Shader.SetGlobalFloat(Enabled, 1f);
        }

        // The arrival uses the same native terrain service. Give its viewpoint samples priority.
        while (source && source.mover && source.mover.IsSearching) yield return null;
        if (!source || !terrain || !source.IsPlateau) yield break;
        var shared = Resources.Load<Material>("MemoryDoorJapan/MappedVegetation");
        if (!shared) yield break;
        detailMaterial = new Material(shared);
        var sites = new List<(Vector2 point, JapanLandCover.Kind kind, int seed)>();
        yield return JapanLandCover.PlanDetails(map,lon,lat,Radius,sites);
        MappedCherryTrees.Place(map,lon,lat,Radius,sites);
        sites.Sort((a, b) => a.point.sqrMagnitude.CompareTo(b.point.sqrMagnitude));
        bool surveyed = source.mover.HasLocalDestinationGround;
        var regional = new PlateauGroundHeights();
        Coroutine loading = null;
        bool publicTerrain=terrain.url == PlateauGroundHeights.Service + "layer.json";
        if (!surveyed && publicTerrain)
            loading = StartCoroutine(regional.Fetch(lon,lat,Radius));
        var positions = new double3[sites.Count];
        for (int i=0; i<sites.Count; i++)
        {
            var p=sites[i].point;
            var local=geo.transform.InverseTransformPoint(transform.TransformPoint(new Vector3(p.x,0,p.y)));
            var ecef=geo.TransformUnityPositionToEarthCenteredEarthFixed(new double3(local.x,local.y,local.z));
            positions[i]=geo.ellipsoid.CenteredFixedToLongitudeLatitudeHeight(ecef);
        }

        var unresolved = new List<int>();
        for (int i=0;i<sites.Count;i++) unresolved.Add(i);
        for (int pass=0;pass<2 && unresolved.Count>0;pass++)
        {
            if (pass==1 && publicTerrain)
            {
                if (loading==null) loading=StartCoroutine(regional.Fetch(lon,lat,Radius));
                yield return loading;
            }
            var remaining = new List<int>();
            for (int offset=0;offset<unresolved.Count;offset+=BatchSize)
            {
                var details=new MappedGroundDetails();
                for (int j=offset;j<Math.Min(offset+BatchSize,unresolved.Count);j++)
                {
                    int i=unresolved[j];
                    var pos=positions[i];
                    if (surveyed && source.mover.TryLocalFlightSurface(pos.x,pos.y,out double ground,out double roof))
                    {
                        if (math.isfinite(roof)) continue;
                        pos.z=ground;
                    }
                    else
                    {
                        // Consult the actual PLATEAU triangle first. Coarse cached heights
                        // are usable only where the measured cell is consistently flat.
                        if (!regional.TryHeight(pos.x,pos.y,out double height) &&
                            (pass==0 || !source.TryGroundHeight(pos.x,pos.y,out height)))
                        { remaining.Add(i); continue; }
                        pos.z=height;
                    }
                    AddGrounded(details,pos,sites[i]);
                }
                Publish(details);
                yield return null;
            }
            unresolved=remaining;
        }

        // For an unserved tile or a different terrain source, keep independent successful
        // chunks. The native API cannot cancel a stalled request; bound those too.
        int stalled=0;
        for (int pass=0;pass<2 && unresolved.Count>0 && stalled<2;pass++)
        {
            var retry=new List<int>();
            int sampleBatch=pass==0 ? 20 : 6;
            int offset=0;
            while (offset<unresolved.Count)
            {
                if (!terrain || !terrain.isActiveAndEnabled) {stalled=2; break;}
                int count=Math.Min(sampleBatch,unresolved.Count-offset);
                var coords=new double3[count];
                for (int j=0;j<count;j++) coords[j]=positions[unresolved[offset+j]];
                var sample=terrain.SampleHeightMostDetailed(coords);
                float deadline=Time.realtimeSinceStartup+5f;
                while (!sample.IsCompleted && Time.realtimeSinceStartup<deadline) yield return null;
                var result=sample.Status==TaskStatus.RanToCompletion ? sample.Result : null;
                if (!sample.IsCompleted) stalled++;
                var details=new MappedGroundDetails();
                for(int j=0;j<count;j++)
                {
                    int i=unresolved[offset+j];
                    var pos=coords[j];
                    if (result!=null && result.sampleSuccess[j]) pos=result.longitudeLatitudeHeightPositions[j];
                    else if (source.TryGroundHeight(pos.x,pos.y,out double h)) pos.z=h;
                    else {retry.Add(i); continue;}
                    AddGrounded(details,pos,sites[i]);
                }
                Publish(details);
                offset+=count;
                yield return null;
                if (!sample.IsCompleted) break;
            }
            for (;offset<unresolved.Count;offset++) retry.Add(unresolved[offset]);
            unresolved=retry;
        }
        int missing=0;
        for (int offset=0;offset<unresolved.Count;offset+=BatchSize)
        {
            var details=new MappedGroundDetails();
            for (int j=offset;j<Math.Min(offset+BatchSize,unresolved.Count);j++)
            {
                int i=unresolved[j];
                var pos=positions[i];
                if (!source.TryGroundHeight(pos.x,pos.y,out double h)) {missing++; continue;}
                pos.z=h;
                AddGrounded(details,pos,sites[i]);
            }
            Publish(details);
            yield return null;
        }
        Debug.Log($"[LandCover] Trees: {TreeCount}, shrubs: {ShrubCount}, grass clusters: {GrassPatches}, rock outcrops: {RockPatches}, missing heights: {missing}, cherry trees: {CherryTreeCount}");
    }

    IEnumerator BuildSurfaceMap(JapanLandCover.Map map, bool water)
    {
        if (!water && !roadFinish) yield break;
        var token = destroyCancellationToken;
        // The decoded map is immutable here. Rasterise away from the XR frame loop.
        var task = Task.Run(() => water ? map.WaterPixels(RoadRadius,RoadPixels,token) :
            map.RoadPixels(RoadRadius,RoadPixels,token), token);
        while (!task.IsCompleted) yield return null;
        if (task.IsFaulted)
        {
            Debug.LogWarning((water ? "[WaterSurface] " : "[RoadSurface] ") + task.Exception.GetBaseException().Message, this);
            yield break;
        }
        if (task.IsCanceled || task.Result == null) yield break;
        var surface = new Texture2D(RoadPixels, RoadPixels, TextureFormat.RGBA32, true, true) {
            name = water ? "Mapped rivers and sea" : "Mapped street surfaces",
            wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear
        };
        surface.SetPixelData(task.Result, 0);
        surface.Apply(true, true);
        if (water) waterMask = surface;
        else roadMask = surface;
        if (isActiveAndEnabled) BindSurfaceMaps();
    }

    void BindSurfaceMaps()
    {
        if (roadMask) Shader.SetGlobalTexture(RoadMap, roadMask);
        if (waterMask) Shader.SetGlobalTexture(WaterMap, waterMask);
        Shader.SetGlobalFloat(RoadMapScale, roadMask ? 1f / (2 * RoadRadius) : 0f);
        Shader.SetGlobalFloat(WaterMapScale, waterMask ? 1f / (2 * RoadRadius) : 0f);
    }

    void AddGrounded(MappedGroundDetails details,double3 position,(Vector2 point,JapanLandCover.Kind kind,int seed) site)
    {
        if (!math.all(math.isfinite(position))) return;
        var ecef=geo.ellipsoid.LongitudeLatitudeHeightToCenteredFixed(position);
        var local=geo.TransformEarthCenteredEarthFixedPositionToUnity(ecef);
        var root=transform.InverseTransformPoint(geo.transform.TransformPoint((Vector3)(float3)local));
        if (site.kind==JapanLandCover.Kind.Grass) { details.AddGrass(root,site.seed); GrassPatches++; }
        else if (site.kind==JapanLandCover.Kind.Rock) { details.AddRock(root,site.seed); RockPatches++; }
        else
        {
            details.AddTree(root,site.seed,site.kind,site.point.sqrMagnitude<=65f*65f);
            if (site.kind==JapanLandCover.Kind.Cherry) CherryTreeCount++;
            if (site.kind==JapanLandCover.Kind.Scrub) ShrubCount++; else TreeCount++;
        }
    }

    void Publish(MappedGroundDetails details)
    {
        var mesh=details.ToMesh();
        if (!mesh) return;
        meshes.Add(mesh);
        var chunk=new GameObject("地表の植生・露岩",typeof(MeshFilter),typeof(MeshRenderer));
        chunk.transform.SetParent(transform,false);
        chunk.GetComponent<MeshFilter>().sharedMesh=mesh;
        var renderer=chunk.GetComponent<MeshRenderer>();
        renderer.sharedMaterial=detailMaterial;
        renderer.shadowCastingMode=ShadowCastingMode.Off;
    }

    void UpdateProjection()
    {
        // Remap local east/north in metres to the centres of the coverage texture's texels.
        previous = transform.worldToLocalMatrix;
        var uv = Matrix4x4.TRS(new Vector3(.5f, 0f, .5f), Quaternion.identity,
            new Vector3(1f / (2 * Radius), 1f, 1f / (2 * Radius)));
        Shader.SetGlobalMatrix(WorldToMap, uv * previous);
    }
    void OnEnable()
    {
        // Buildings can stream in before the land-use mask. Anchor their facade details
        // to this destination straight away, even if the land-use request fails.
        UpdateProjection();
        Shader.SetGlobalFloat(FrameEnabled, 1f);
        if (mask) Shader.SetGlobalTexture(Mask, mask);
        Shader.SetGlobalFloat(Enabled, mask ? 1f : 0f);
        if (!roadFinish) roadFinish = Resources.Load<Texture2D>("MemoryDoorJapan/RoadFinish");
        if (roadFinish) Shader.SetGlobalTexture(RoadFinish, roadFinish);
        Shader.SetGlobalFloat(RoadArtAvailable, roadFinish ? 1f : 0f);
        BindSurfaceMaps();
    }
    void LateUpdate()
    {
        if (transform.worldToLocalMatrix != previous) UpdateProjection();
    }
    void OnDisable()
    {
        Shader.SetGlobalFloat(Enabled, 0f);
        Shader.SetGlobalFloat(FrameEnabled, 0f);
        Shader.SetGlobalFloat(RoadMapScale, 0f);
        Shader.SetGlobalFloat(WaterMapScale, 0f);
        Shader.SetGlobalFloat(RoadArtAvailable, 0f);
    }
    void OnDestroy()
    {
        if (mask) Destroy(mask);
        if (roadMask) Destroy(roadMask);
        if (waterMask) Destroy(waterMask);
        if (detailMaterial) Destroy(detailMaterial);
        foreach (var mesh in meshes) if (mesh) Destroy(mesh);
    }
}
