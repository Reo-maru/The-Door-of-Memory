using System.Collections.Generic;
using System.Threading.Tasks;
using CesiumForUnity;
using Unity.Mathematics;
using UnityEngine;

// Elevations are sampled in small overlapping patches ahead of the basket. The grid follows the
// geographic launch anchor when Cesium rebases the scene, so previously checked cells stay valid.
internal sealed class MemoryBalloonClearance
{
    const float Spacing = 4f;
    readonly Transform launch;
    readonly PlaceSearchMover destination;
    readonly CesiumGeoreference geo;
    readonly Cesium3DTileset terrain, buildings;
    readonly GsiLocalBuildings localBuildings;
    readonly double originHeight;
    readonly Dictionary<Vector2Int, float> heights = new Dictionary<Vector2Int, float>();
    readonly List<Vector2Int> sampling = new List<Vector2Int>();
    Task<CesiumSampleHeightResult> groundTask, roofTask;
    Vector2Int lastCenter, lastPrefetch;
    float retryAt;
    bool requested, prefetched;
    readonly float fallbackAt;

    internal MemoryBalloonClearance(PlaceSearchMover mover, Transform launch, CesiumGeoreference geo)
    {
        this.launch = launch;
        destination = mover;
        this.geo = geo;
        fallbackAt = Time.unscaledTime + 3f;
        terrain = mover.surfaceTileset;
        var source = mover.plateauSource;
        if (source != null && source.IsPlateau)
        {
            buildings = source.buildings;
            localBuildings = source.GetComponent<GsiLocalBuildings>();
        }
        if (geo) originHeight = Coordinates(Vector3.zero).z;
    }

    double3 Coordinates(Vector3 local)
    {
        var v = geo.transform.InverseTransformPoint(launch.TransformPoint(local));
        var ecef = geo.TransformUnityPositionToEarthCenteredEarthFixed(new double3(v.x,v.y,v.z));
        return geo.ellipsoid.CenteredFixedToLongitudeLatitudeHeight(ecef);
    }

    internal bool TryFloor(Vector3 offset, out float floor)
    {
        floor = 0;
        if (!geo) return false;
        if (destination.HasLocalDestinationGround)
        {
            var point = Coordinates(offset);
            if (destination.TryLocalFlightSurface(point.x, point.y, out double land, out double top))
            {
                floor = Mathf.Max(-destination.ArrivalBalloonHeight, (float)(math.max(land, top) - originHeight) + .15f);
                return true;
            }
        }
        if (!terrain || !terrain.isActiveAndEnabled) return false;
        Collect();
        // The locally rendered footprints can be tested at the basket itself. The four corners of
        // a streaming cell can touch a roof on the opposite side of a narrow street.
        if (localBuildings && localBuildings.IsVisible)
        {
            var point = Coordinates(offset);
            if (localBuildings.TryBalloonSurface(point.x,point.y,out double ground,out double roof))
            {
                floor = Mathf.Max(0,(float)(math.max(ground,roof)-originHeight)+.15f);
                return true;
            }
        }
        var cell = new Vector2Int(Mathf.FloorToInt(offset.x/Spacing), Mathf.FloorToInt(offset.z/Spacing));
        bool known = true;
        for (int dx=0; dx<=1; dx++)
        for (int dz=0; dz<=1; dz++)
        {
            var key = cell + new Vector2Int(dx,dz);
            if (heights.TryGetValue(key,out float value))
                floor = Mathf.Max(floor,value);
            else known=false;
        }
        bool sampled = known;
        if (!sampled && Time.unscaledTime >= fallbackAt && localBuildings && localBuildings.FootprintsReady)
        {
            // A corner of a 4 m grid cell can lie on a roof across the street while the
            // basket itself is in a mapped open plaza. Keep any detailed floor already known.
            var llh = Coordinates(offset);
            if (localBuildings.TryBalloonSurface(llh.x,llh.y,out double ground,out double roof) && !math.isfinite(roof))
            {
                floor = Mathf.Max(floor,(float)(ground-originHeight)+.15f);
                known = true;
            }
        }
        if (groundTask == null)
        {
            var shift = cell-lastPrefetch;
            if (!sampled && (!requested || cell != lastCenter || Time.unscaledTime >= retryAt))
                Request(cell, true);
            else if (sampled && (!prefetched || Mathf.Abs(shift.x)>=2 || Mathf.Abs(shift.y)>=2))
                Request(cell, false);
        }
        return known;
    }

    void Request(Vector2Int center, bool currentCellOnly)
    {
        sampling.Clear();
        var points = new List<double3>();
        int first = currentCellOnly ? 0 : -3;
        int last = currentCellOnly ? 1 : 4;
        for (int x=first; x<=last; x++)
        for (int z=first; z<=last; z++)
        {
            var key = center + new Vector2Int(x,z);
            if (heights.ContainsKey(key)) continue;
            sampling.Add(key);
            points.Add(Coordinates(new Vector3(key.x*Spacing,0,key.y*Spacing)));
        }
        requested=true;
        lastCenter=center;
        if (!currentCellOnly) { prefetched = true; lastPrefetch = center; }
        retryAt=Time.unscaledTime+2f;
        if (points.Count==0) return;
        var array=points.ToArray();
        groundTask=terrain.SampleHeightMostDetailed(array);
        roofTask=buildings && buildings.isActiveAndEnabled ? buildings.SampleHeightMostDetailed(array) : null;
    }

    void Collect()
    {
        if (groundTask==null || !groundTask.IsCompleted || (roofTask!=null && !roofTask.IsCompleted)) return;
        var ground=groundTask.Status==TaskStatus.RanToCompletion ? groundTask.Result : null;
        var roof=roofTask!=null && roofTask.Status==TaskStatus.RanToCompletion ? roofTask.Result : null;
        if (ground!=null && (roofTask==null || roof!=null))
        {
            for (int i=0; i<sampling.Count; i++)
            {
                if (!ground.sampleSuccess[i]) continue;
                var pos=ground.longitudeLatitudeHeightPositions[i];
                double highest=pos.z;
                if (roof!=null && roof.sampleSuccess[i])
                    highest=math.max(highest,roof.longitudeLatitudeHeightPositions[i].z);
                if (localBuildings && localBuildings.IsVisible &&
                    localBuildings.TryBalloonSurface(pos.x,pos.y,out _,out double mappedRoof))
                    highest=math.max(highest,mappedRoof);
                if (math.isfinite(highest))
                    heights[sampling[i]] = (float)(highest-originHeight) + .15f;
            }
        }
        groundTask=null;
        roofTask=null;
    }
}
