using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;
using Reader = GsiBuildingFootprints.Reader;

// OpenFreeMap's versioned OpenMapTiles tiles carry OSM landcover, buildings, roads and water
// together. A park, an unclassified surface or an unrecognised tile is not evidence of grass.
internal static class JapanLandCover
{
    // Specific open surfaces take priority over broader woodland boundaries.
    internal enum Kind { None, Wood, Orchard, Scrub, Grass, Rock, Cherry }
    internal enum WaterKind : byte { None, River, Lake, Sea }
    const int Zoom = 14, Tiles = 1 << Zoom;
    const string Source = "https://tiles.openfreemap.org/planet";
    static readonly MemoryMapTileCache cache = new MemoryMapTileCache("openfreemap-landcover-v1");
    [Serializable] sealed class TileSource { public string[] tiles = Array.Empty<string>(); }
    static string tileTemplate;
    static float refreshAfter;

    internal sealed class Shape
    {
        public Kind kind;
        public Rect bounds;
        public Vector2[][] paths;
        public float halfWidth;
        internal bool building;
        internal bool hide3D;
        internal float renderHeight = float.NaN, renderMinHeight;
        internal byte roadSurface;
        internal bool carriageway;
        internal bool aboveGround;
        internal WaterKind waterKind;
        internal bool waterBlocker;
        internal bool water, snowParcel, groundPath;
        internal Rect tileBounds;

        public bool Covers(Vector2 point, float widthScale = 1f)
        {
            if (!bounds.Contains(point)) return false;
            bool within = false;
            foreach (var path in paths)
            {
                if (halfWidth > 0)
                {
                    for (int i = 1; i < path.Length; i++)
                    {
                        Vector2 segment = path[i] - path[i-1];
                        float t = Mathf.Clamp01(Vector2.Dot(point - path[i-1], segment) / Mathf.Max(.00001f, segment.sqrMagnitude));
                        float width = halfWidth * widthScale;
                        if ((point - path[i-1] - t * segment).sqrMagnitude <= width * width) return true;
                    }
                    continue;
                }
                // Even/odd parity includes disjoint outer rings and excludes their holes.
                var prev = path[path.Length-1];
                foreach (var next in path)
                {
                    if ((next.y > point.y) != (prev.y > point.y) &&
                        point.x < (prev.x - next.x) * (point.y - next.y) / (prev.y - next.y) + next.x) within = !within;
                    prev = next;
                }
            }
            return within;
        }
    }

    internal sealed class Map
    {
        const float Cell = 24f;
        sealed class CellShapes
        {
            public readonly List<Shape> surfaces = new List<Shape>();
            public readonly List<Shape> exclusions = new List<Shape>();
            public readonly List<Shape> roadSurfaces = new List<Shape>();
            public readonly List<Shape> snowParcels = new List<Shape>();
        }
        readonly Dictionary<Vector2Int, CellShapes> cells = new Dictionary<Vector2Int, CellShapes>();
        readonly List<Shape> roadShapes = new List<Shape>();
        readonly List<Shape> roadOccluders = new List<Shape>();
        readonly List<Shape> waterShapes = new List<Shape>();
        readonly List<Shape> waterBlockers = new List<Shape>();
        static int Index(float m) => Mathf.FloorToInt(m / Cell);
        internal void Add(List<Shape> tile)
        {
            foreach (var shape in tile)
            {
                if (shape.roadSurface != 0) roadShapes.Add(shape);
                if (shape.building || shape.water || shape.aboveGround) roadOccluders.Add(shape);
                if (shape.waterKind != WaterKind.None) waterShapes.Add(shape);
                if (shape.building || shape.aboveGround || shape.waterBlocker) waterBlockers.Add(shape);
                var b = shape.bounds;
                for (int x=Index(b.xMin); x<=Index(b.xMax); x++)
                for (int y=Index(b.yMin); y<=Index(b.yMax); y++)
                {
                    var cell = new Vector2Int(x,y);
                    if (!cells.TryGetValue(cell, out var group)) cells.Add(cell, group = new CellShapes());
                    if (shape.snowParcel) { group.snowParcels.Add(shape); continue; }
                    (shape.kind == Kind.None ? group.exclusions : group.surfaces).Add(shape);
                    if (shape.roadSurface != 0) group.roadSurfaces.Add(shape);
                }
            }
        }
        internal bool BlocksTree(Vector2 point)
        {
            if (!cells.TryGetValue(new Vector2Int(Index(point.x), Index(point.y)), out var cell)) return false;
            foreach (var shape in cell.exclusions)
                if (shape.Covers(point)) return true;
            return false;
        }

        internal bool NearGroundPath(Vector2 point,float distance)
        {
            // Line features are split into two-point segments during MVT decoding.
            for(int x=Index(point.x-distance);x<=Index(point.x+distance);x++)
            for(int y=Index(point.y-distance);y<=Index(point.y+distance);y++)
            {
                if(!cells.TryGetValue(new Vector2Int(x,y),out var cell)) continue;
                foreach (var shape in cell.exclusions)
                {
                    if(!shape.groundPath) continue;
                    var path=shape.paths[0];
                    var segment=path[1]-path[0];
                    var offset=point-path[0];
                    float t=Mathf.Clamp01(Vector2.Dot(offset,segment)/Mathf.Max(.0001f,segment.sqrMagnitude));
                    if((offset-segment*t).sqrMagnitude<=distance*distance) return true;
                }
            }
            return false;
        }

        public Kind At(float eastMeters, float northMeters)
        {
            if (!cells.TryGetValue(new Vector2Int(Index(eastMeters), Index(northMeters)), out var cell)) return Kind.None;
            var p = new Vector2(eastMeters, northMeters);
            var answer = Kind.None;
            foreach (var shape in cell.surfaces)
            {
                if (!shape.Covers(p)) continue;
                if ((int)shape.kind > (int)answer) answer = shape.kind;
            }
            if (answer != Kind.None)
                foreach (var blocked in cell.exclusions)
                    if (blocked.Covers(p)) return Kind.None;
            return answer;
        }

        // 255 is a mapped paved way, 180 a walkway/road of unknown material, 96 an open parcel.
        // Open parcels can carry snow without changing their summer surface material.
        public byte OpenSurfaceMask(float east, float north)
        {
            if (!cells.TryGetValue(new Vector2Int(Index(east),Index(north)), out var cell)) return 0;
            var p = new Vector2(east,north);
            byte mask = 0;
            foreach (var road in cell.roadSurfaces)
            {
                // The line is surveyed, its width is an estimate. Texture its centre only.
                if (road.Covers(p,.67f) && road.roadSurface > mask) mask = road.roadSurface;
                if (mask==255) break;
            }
            if (mask == 0)
                foreach (var parcel in cell.snowParcels)
                    if (parcel.Covers(p)) { mask = 96; break; }
            if (mask != 0)
                foreach (var feature in cell.exclusions)
                    if ((feature.water || feature.building || feature.aboveGround) && feature.Covers(p)) return 0;
            return mask;
        }

        // Tile bounds clip source buffers shared by neighbours; even/odd spans preserve islands.
        static void RasterizeShape(Shape shape, float radius, int size, bool roadInterior,
            List<float> crossings, System.Threading.CancellationToken cancellation, Action<int,float,float> plot)
        {
            float texel = 2*radius/size;
            int First(float m) => Mathf.Clamp(Mathf.CeilToInt((m+radius)/texel-.5f),0,size);
            float Metres(int i) => (i+.5f)*texel-radius;
            cancellation.ThrowIfCancellationRequested();
            var b=shape.bounds;
            int x0=First(b.xMin), x1=First(b.xMax), y0=First(b.yMin), y1=First(b.yMax);
            if(x0>=x1 || y0>=y1) return;
            if (shape.halfWidth<=0)
            {
                // Even/odd spans retain holes and disjoint rings, including courtyard buildings.
                for(int row=y0;row<y1;row++)
                {
                    float y=Metres(row);
                    crossings.Clear();
                    foreach(var path in shape.paths)
                    {
                        var last=path[path.Length-1];
                        foreach(var next in path)
                        {
                            if ((last.y>y)!=(next.y>y)) crossings.Add(last.x+(next.x-last.x)*(y-last.y)/(next.y-last.y));
                            last=next;
                        }
                    }
                    crossings.Sort();
                    for(int j=0;j+1<crossings.Count;j+=2)
                    {
                        int start=Math.Max(x0,First(crossings[j])), end=Math.Min(x1,First(crossings[j+1]));
                        for(int x=start;x<end;x++) plot(row*size+x,1,0);
                    }
                }
                return;
            }
            // All source polylines were split at their vertices when the tile was decoded.
            var a=shape.paths[0][0]; var line=shape.paths[0][1]-a;
            float invLength=1/Mathf.Max(.00001f,line.sqrMagnitude);
            float width=shape.halfWidth;
            if (roadInterior) width=width<=1.8f ? Mathf.Min(width*.82f,.8f) : width*.82f;
            float reach=width+(roadInterior ? texel*.5f : 0);
            for(int row=y0;row<y1;row++)
            {
                float y=Metres(row), dy=y-a.y;
                float t0=0,t1=1;
                if (Mathf.Abs(line.y)>.0001f)
                {
                    t0=Mathf.Clamp01((dy-reach)/line.y);
                    t1=Mathf.Clamp01((dy+reach)/line.y);
                }
                float xStart=a.x+t0*line.x, xEnd=a.x+t1*line.x;
                int start=Math.Max(x0,First(Math.Min(xStart,xEnd)-reach));
                int end=Math.Min(x1,First(Math.Max(xStart,xEnd)+reach));
                for(int x=start;x<end;x++)
                {
                    float dx=Metres(x)-a.x, t=Mathf.Clamp01((dx*line.x+dy*line.y)*invLength);
                    float ex=dx-t*line.x, ey=dy-t*line.y, squared=ex*ex+ey*ey;
                    if(squared>=reach*reach) continue;
                    float distance=Mathf.Sqrt(squared);
                    plot(row*size+x,(width-distance)/texel+.5f,Mathf.SmoothStep(0,1,Mathf.InverseLerp(.34f,1,distance/width)));
                }
            }
        }

        // R is coverage, G is carriageway coverage, B is its shoulder weight, A is known paving.
        // Premultiplication keeps the fields meaningful when the road map is mip-filtered.
        internal Color32[] RoadPixels(float radius, int size, System.Threading.CancellationToken cancellation)
        {
            var pixels = new Color32[size*size];
            var crossings = new List<float>();
            void Rasterize(Shape shape, bool erase)
            {
                void Plot(int index, float coverage, float shoulder)
                {
                    if(erase) {pixels[index]=default; return;}
                    var p=pixels[index];
                    byte weight=(byte)Mathf.RoundToInt(255*Mathf.Clamp01(coverage));
                    if (weight==0) return;
                    p.r=Math.Max(p.r,weight);
                    if (shape.roadSurface==255) p.a=Math.Max(p.a,weight);
                    if (shape.carriageway)
                    {
                        byte edge=(byte)Mathf.RoundToInt(255*shoulder);
                        // The interior wins where two streets meet.
                        p.b=p.g==0 ? edge : Math.Min(p.b,edge);
                        p.g=Math.Max(p.g,weight);
                    }
                    pixels[index]=p;
                }
                RasterizeShape(shape,radius,size,!erase,crossings,cancellation,Plot);
            }
            foreach(var shape in roadShapes) Rasterize(shape,false);
            foreach(var shape in roadOccluders) Rasterize(shape,true);
            for(int i=0;i<pixels.Length;i++) pixels[i].b=(byte)((pixels[i].b*pixels[i].g+127)/255);
            return pixels;
        }

        // River centrelines follow the digitized channel. Use their direction across the bank polygon
        // when available. An unmeasured river still receives ripples without an inferred current.
        internal Color32[] WaterPixels(float radius, int size, System.Threading.CancellationToken cancellation)
        {
            if (waterShapes.Count == 0) return null;
            var pixels = new Color32[size*size];
            var crossings = new List<float>();
            var channels = waterShapes.FindAll(shape => shape.waterKind == WaterKind.River && shape.halfWidth > 0);
            void Draw(Shape shape, Vector2 direction, bool line)
            {
                // G encodes river, lake and sea. BA encode the local east/north channel direction.
                var water = new Color32(255, (byte)(shape.waterKind == WaterKind.Sea ? 255 :
                    shape.waterKind == WaterKind.Lake ? 128 : 0),
                    (byte)Mathf.RoundToInt((direction.x*.5f+.5f)*255),
                    (byte)Mathf.RoundToInt((direction.y*.5f+.5f)*255));
                RasterizeShape(shape,radius,size,false,crossings,cancellation,(index, coverage, shoulder) =>
                {
                    if (line && pixels[index].r != 0 && pixels[index].g != 0) return;
                    pixels[index]=water;
                });
            }
            foreach (var shape in waterShapes)
            {
                if (shape.halfWidth > 0) continue;
                Vector2 direction=Vector2.zero;
                if (shape.waterKind == WaterKind.River)
                {
                    float best=float.PositiveInfinity;
                    foreach (var channel in channels)
                    {
                        if (!shape.bounds.Overlaps(channel.bounds)) continue;
                        var segment=channel.paths[0];
                        var mid=(segment[0]+segment[1])*.5f;
                        float distance=(mid-shape.bounds.center).sqrMagnitude;
                        if (distance>=best || !shape.Covers(mid)) continue;
                        best=distance;
                        direction=(segment[1]-segment[0]).normalized;
                    }
                }
                Draw(shape,direction,false);
            }
            foreach (var channel in channels)
                Draw(channel,(channel.paths[0][1]-channel.paths[0][0]).normalized,true);
            foreach (var blocker in waterBlockers)
                RasterizeShape(blocker,radius,size,false,crossings,cancellation,(index,coverage,shoulder)=>pixels[index]=default);
            return pixels;
        }
    }

    public static IEnumerator Fetch(double lon, double lat, float radiusMeters, Action<Map> receive,
        Action<List<Shape>> receiveBuildingTile = null)
    {
        double r = lat * Math.PI / 180;
        double cx = (lon + 180) / 360 * Tiles;
        double cy = (1 - Math.Log(Math.Tan(r) + 1 / Math.Cos(r)) / Math.PI) * .5 * Tiles;
        float tileMeters = (float)(40075016.68558 * Math.Cos(r) / Tiles);
        float radius = Mathf.Clamp(radiusMeters, 1, 850);
        double span = radius/tileMeters;
        var map = receive != null ? new Map() : null;
        bool available = false;
        var wanted = new List<Vector2Int>();
        for (int y=(int)Math.Floor(cy-span); y<=(int)Math.Floor(cy+span); y++)
        for (int x=(int)Math.Floor(cx-span); x<=(int)Math.Floor(cx+span); x++)
            wanted.Add(new Vector2Int(x,y));
        double Distance(Vector2Int t) => (t.x + .5 - cx)*(t.x + .5 - cx) + (t.y + .5 - cy)*(t.y + .5 - cy);
        wanted.Sort((a,b) => Distance(a).CompareTo(Distance(b)));
        foreach (var wantedTile in wanted)
        {
            int x = wantedTile.x, y = wantedTile.y;
            var cached = cache.Read(Zoom, x, y, out bool fresh);
            List<Shape> tile = null;
            if (cached != null && fresh)
            {
                yield return DecodeAsync(cached, x-cx, y-cy, tileMeters, radius, v => tile=v);
                if (tile == null) { cache.Remove(Zoom,x,y); cached=null; }
            }
            if (tile == null)
            {
                // The exhibition can ship a real tile with its source and date. Use its
                // geographic key so a first visit also works without a network round trip.
                var packaged = Resources.Load<TextAsset>($"MemoryDoorJapan/LandCover/{Zoom}-{x}-{y}");
                if (packaged != null)
                    yield return DecodeAsync(packaged.bytes, x-cx, y-cy, tileMeters, radius, v => tile=v);
            }
            if (tile == null)
            {
                if (Time.realtimeSinceStartup >= refreshAfter)
                {
                    using (var info = Request(Source))
                    {
                        yield return info.SendWebRequest();
                        if (info.result == UnityWebRequest.Result.Success)
                        {
                            try
                            {
                                var urls = JsonUtility.FromJson<TileSource>(info.downloadHandler.text)?.tiles;
                                if (urls != null && urls.Length > 0 && urls[0].StartsWith(Source + "/", StringComparison.Ordinal)
                                    && urls[0].Contains("{z}/{x}/{y}")) tileTemplate = urls[0];
                            }
                            catch (ArgumentException) { }
                        }
                        refreshAfter = Time.realtimeSinceStartup + (tileTemplate != null ? 3600f : 15f);
                    }
                }
                if (tileTemplate != null)
                {
                    string url = tileTemplate.Replace("{z}", "14").Replace("{x}", x.ToString()).Replace("{y}", y.ToString());
                    using (var request = Request(url))
                    {
                        yield return request.SendWebRequest();
                        if (request.result == UnityWebRequest.Result.Success)
                        {
                            var bytes = request.downloadHandler.data;
                            yield return DecodeAsync(bytes, x-cx, y-cy, tileMeters, radius, v => tile=v);
                            if (tile != null) cache.Store(Zoom,x,y,bytes);
                        }
                        else if (request.responseCode == 404) refreshAfter = 0;
                    }
                }
                if (tile == null && cached != null)
                {
                    yield return DecodeAsync(cached, x-cx, y-cy, tileMeters, radius, v => tile=v);
                    if (tile == null) cache.Remove(Zoom,x,y);
                }
            }
            if (tile == null) continue;
            if (map != null)
            {
                var index = Task.Run(() => map.Add(tile));
                while (!index.IsCompleted) yield return null;
                if (index.IsFaulted)
                {
                    Debug.LogWarning("[LandCover] " + index.Exception.GetBaseException().Message);
                    yield break;
                }
            }
            receiveBuildingTile?.Invoke(tile);
            available = true;
        }
        receive?.Invoke(available ? map : null);
    }

    // A world-aligned lattice keeps the same forest when revisiting from a slightly
    // different viewpoint. Only the density of small or distant detail changes.
    internal static IEnumerator PlanDetails(Map map, double lon, double lat, float radius,
        List<(Vector2 point, Kind kind, int seed)> sites)
    {
        const double rad = Math.PI/180, earth = 6378137, step = 7;
        double band = Math.Cos(Math.Round(lat)*rad);
        double originX = earth*band*lon*rad, originY = earth*band*Math.Log(Math.Tan(Math.PI/4+lat*rad/2));
        double toLocal = Math.Cos(lat*rad)/band;
        double span = radius/toLocal;
        int minX=(int)Math.Ceiling((originX-span)/step), maxX=(int)Math.Floor((originX+span)/step);
        int minY=(int)Math.Ceiling((originY-span)/step), maxY=(int)Math.Floor((originY+span)/step);
        for (int y=minY; y<=maxY; y++)
        {
            for (int x=minX; x<=maxX; x++)
            {
                uint hash;
                unchecked
                {
                    hash=(uint)x*0x85ebca6bu ^ (uint)y*0xc2b2ae35u;
                    hash ^= hash>>16; hash*=0x7feb352du; hash^=hash>>15; hash*=0x846ca68bu; hash^=hash>>16;
                }
                // Fruit trees are kept in recognisable planted rows. Search again after
                // jittering in case the point crosses a footpath or a polygon boundary.
                float east=(float)((x*step-originX)*toLocal), north=(float)((y*step-originY)*toLocal);
                var centre=map.At(east,north);
                float jitter = centre==Kind.Orchard ? .48f : 4.8f;
                var p = new Vector2(east + ((hash & 1023)/1023f-.5f)*jitter,
                                    north + (((hash>>10) & 1023)/1023f-.5f)*jitter);
                var kind=map.At(p.x,p.y);
                if (kind==Kind.None) continue;
                bool near=p.sqrMagnitude<=105f*105f;
                bool woody=kind==Kind.Wood || kind==Kind.Orchard;
                if (woody)
                {
                    // Trunks within a woodland polygon are illustrative; leave the
                    // balloon's boarding space and its immediate sightline clear.
                    if (p.sqrMagnitude < 12f*12f) continue;
                    if ((x&1)!=(y&1) || (!near && (x&1)!=0)) continue;
                }
                else if (!near && hash%3!=0) continue;
                float clearance=kind==Kind.Wood ? 4.5f : kind==Kind.Orchard ? 2.1f : 1.35f;
                if (map.At(p.x-clearance,p.y)!=kind || map.At(p.x+clearance,p.y)!=kind ||
                    map.At(p.x,p.y-clearance)!=kind || map.At(p.x,p.y+clearance)!=kind) continue;
                sites.Add((p,kind,(int)(hash & 0x7fffffffu)));
            }
            if ((y-minY)%4==3) yield return null;
        }
    }

    static UnityWebRequest Request(string url)
    {
        var r = UnityWebRequest.Get(url);
        r.SetRequestHeader("User-Agent", "MemoryDoor/1.0 (Unity; map exhibition)");
        r.timeout = 5;
        return r;
    }

    static IEnumerator DecodeAsync(byte[] bytes, double dx, double dy, float metres, float radius, Action<List<Shape>> done)
    {
        var task = Task.Run(() => Decode(bytes,dx,dy,metres,radius));
        while (!task.IsCompleted) yield return null;
        if (task.IsFaulted) { Debug.LogWarning("[Landcover] " + task.Exception.GetBaseException().Message); yield break; }
        done(task.Result);
    }

    internal static List<Shape> Decode(byte[] bytes, double dx, double dy, float metres, float radius)
    {
        const int limit = 12 * 1024 * 1024;
        if (bytes == null || bytes.Length == 0 || bytes.Length > limit) throw new InvalidDataException("Invalid vector tile size");
        if (bytes.Length >= 2 && bytes[0] == 31 && bytes[1] == 139)
        {
            using (var input = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress))
            using (var output = new MemoryStream())
            {
                var buffer = new byte[8192];
                int n;
                while ((n=input.Read(buffer,0,buffer.Length))>0)
                {
                    if (output.Length+n>limit) throw new InvalidDataException("Oversize vector tile");
                    output.Write(buffer,0,n);
                }
                bytes = output.ToArray();
            }
        }
        var outShapes = new List<Shape>();
        var tile = new Reader(bytes);
        bool hasLayer = false;
        while (tile.More)
        {
            int tag = (int)tile.Number();
            if (tag != 26) { tile.Skip(tag); continue; }
            var layer = tile.Slice();
            var scan = layer;
            string name = null;
            while (scan.More)
            {
                int field = (int)scan.Number();
                if (field == 10) { name = scan.Slice().Text(); break; }
                scan.Skip(field);
            }
            if (string.IsNullOrEmpty(name)) throw new InvalidDataException("Vector layer has no name");
            hasLayer = true;
            if (name != "landcover" && name != "landuse" && name != "water" && name != "building" && name != "transportation" && name != "waterway") continue;
            var keys = new List<string>();
            var values = new List<string>();
            var numbers = new List<float>();
            var features = new List<Reader>();
            int extent = 4096;
            while (layer.More)
            {
                int field = (int)layer.Number();
                switch (field)
                {
                    case 18: features.Add(layer.Slice()); break;
                    case 26: keys.Add(layer.Slice().Text()); break;
                    case 34:
                        var v = layer.Slice(); string s = null; float number = float.NaN;
                        while (v.More)
                        {
                            int f=(int)v.Number();
                            if (f==10) s=v.Slice().Text();
                            else number=v.Numeric(f);
                        }
                        values.Add(s);
                        numbers.Add(number);
                        break;
                    case 40: extent=checked((int)layer.Number()); break;
                    default: layer.Skip(field); break;
                }
            }
            if (extent <= 0) throw new InvalidDataException("Invalid tile extent");
            int classKey=keys.IndexOf("class"), subKey=keys.IndexOf("subclass"), brunnelKey=keys.IndexOf("brunnel");
            int intermittentKey=keys.IndexOf("intermittent");
            int heightKey=keys.IndexOf("render_height"), minHeightKey=keys.IndexOf("render_min_height"), hideKey=keys.IndexOf("hide_3d");
            int surfaceKey=keys.IndexOf("surface"), indoorKey=keys.IndexOf("indoor"), layerKey=keys.IndexOf("layer"), widthKey=keys.IndexOf("width");
            foreach (var feature in features)
            {
                var f=feature;
                int type=0;
                string cls=null, sub=null, brunnel=null, surface=null;
                float height=float.NaN, minHeight=0, measuredWidth=float.NaN; bool hide3D=false;
                bool indoorOrRaised=false, intermittent=false;
                Reader geom=default;
                while (f.More)
                {
                    int field=(int)f.Number();
                    if (field==18)
                    {
                        var tags=f.Slice();
                        while (tags.More)
                        {
                            int k=checked((int)tags.Number()), v=checked((int)tags.Number());
                            if (v >= values.Count) throw new InvalidDataException("Bad vector tile tag");
                            if (k==classKey) cls=values[v];
                            else if (k==subKey) sub=values[v];
                            else if (k==brunnelKey) brunnel=values[v];
                            else if (k==intermittentKey) intermittent=numbers[v]==1 || values[v]=="yes" || values[v]=="true" || values[v]=="1";
                            else if (name=="building" && k==heightKey) height=numbers[v];
                            else if (name=="building" && k==minHeightKey && !float.IsNaN(numbers[v])) minHeight=Mathf.Max(0,numbers[v]);
                            else if (name=="building" && k==hideKey) hide3D=numbers[v]==1 || values[v]=="true";
                            else if (k==surfaceKey) surface=values[v];
                            else if (name=="transportation" && k==widthKey)
                            {
                                measuredWidth=numbers[v];
                                if (float.IsNaN(measuredWidth) && float.TryParse(values[v],
                                    System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float parsed))
                                    measuredWidth=parsed;
                            }
                            else if (name=="transportation" && k==indoorKey)
                                indoorOrRaised |= numbers[v]==1 || values[v]=="yes" || values[v]=="true" || values[v]=="1";
                            else if (name=="transportation" && k==layerKey)
                                indoorOrRaised |= !float.IsNaN(numbers[v]) ? numbers[v]!=0 : !string.IsNullOrEmpty(values[v]) && values[v]!="0";
                        }
                    }
                    else if (field==24) type=(int)f.Number();
                    else if (field==34) geom=f.Slice();
                    else f.Skip(field);
                }
                if (brunnel=="tunnel" || (type!=2 && type!=3)) continue;
                Kind cover = Kind.None;
                if (name=="landuse" && (type != 3 || !SnowParcel(cls))) continue;
                if (name=="landcover")
                {
                    if (type!=3) continue;
                    if (cls=="grass" && (sub=="grass" || sub=="grassland" || sub=="meadow")) cover=Kind.Grass;
                    else if (cls=="rock" && (sub=="bare_rock" || sub=="scree")) cover=Kind.Rock;
                    else if (cls=="wood" && (sub=="forest" || sub=="wood")) cover=Kind.Wood;
                    else if (cls=="farmland" && sub=="orchard") cover=Kind.Orchard;
                    else if (cls=="grass" && (sub=="scrub" || sub=="shrubbery")) cover=Kind.Scrub;
                    // Broad park/garden/golf categories frequently overlap more specific lawns.
                    else if (cls=="grass") continue;
                }
                else if (type==2 && name!="transportation" && name!="waterway") continue;
                float width = type==2 ? HalfWidth(name,cls) : 0f;
                if (width<0) continue;
                if (type==2 && name=="transportation" && measuredWidth>0 && measuredWidth<=80)
                    width=measuredWidth*.5f;
                int before = outShapes.Count;
                ReadGeometry(geom,dx,dy,metres,extent,radius,width,cover,outShapes);
                if (name=="landuse" && before<outShapes.Count)
                    outShapes[before].snowParcel=true;
                if (name == "building" && type == 3 && before < outShapes.Count)
                {
                    var shape=outShapes[before];
                    shape.building=true; shape.hide3D=hide3D;
                    shape.renderHeight=height; shape.renderMinHeight=minHeight;
                }
                bool outdoorWay = name=="transportation" && !indoorOrRaised && string.IsNullOrEmpty(brunnel)
                    && cls!="rail" && cls!="transit" && cls!="pier" && cls!="bridge";
                // A surveyed footway need not have a surface tag. Use only a neutral grain
                // there, so unrecorded paving types and street markings are never invented.
                bool carriageway = cls=="motorway" || cls=="trunk" || cls=="primary" || cls=="secondary" ||
                    cls=="tertiary" || cls=="minor" || cls=="service" || cls=="busway";
                bool street = carriageway || cls=="pedestrian" || cls=="path" && (sub=="footway" || sub=="pedestrian");
                bool knownPavement = surface=="paved" || surface=="asphalt" || surface=="concrete" ||
                    surface=="paving_stones" || surface=="sett" || surface=="cobblestone";
                bool roadClass = street || cls=="path" || cls=="track";
                byte roadSurface = !outdoorWay || !roadClass ? (byte)0 : knownPavement ? (byte)255 :
                    string.IsNullOrEmpty(surface) && street ? (byte)180 : (byte)0;
                bool groundPath=name=="transportation" && type==2 && cls=="path" && !indoorOrRaised && string.IsNullOrEmpty(brunnel);
                bool aboveGround = name=="transportation" && (indoorOrRaised || brunnel=="bridge");
                bool waterBlocker = name=="transportation" && (street || cls=="pier" || cls=="bridge" || cls=="rail" || cls=="transit");
                WaterKind waterKind = WaterKind.None;
                if (!intermittent && name=="water" && type==3)
                    waterKind = cls=="ocean" || cls=="sea" || cls=="bay" ? WaterKind.Sea :
                        cls=="river" || cls=="canal" ? WaterKind.River :
                        cls=="lake" || cls=="pond" || cls=="reservoir" ? WaterKind.Lake : WaterKind.None;
                else if (!intermittent && name=="waterway" && type==2 && (cls=="river" || cls=="canal" || cls=="stream"))
                    waterKind = WaterKind.River;
                if (roadSurface!=0 || groundPath || aboveGround || waterBlocker || name=="water" || name=="waterway")
                    for (int i=before; i<outShapes.Count; i++)
                    {
                        outShapes[i].roadSurface=roadSurface;
                        outShapes[i].aboveGround=aboveGround;
                        outShapes[i].carriageway=carriageway && type==2 &&
                            (string.IsNullOrEmpty(surface) || surface=="asphalt" || surface=="paved");
                        outShapes[i].water=name=="water" || name=="waterway";
                        outShapes[i].waterKind=waterKind;
                        outShapes[i].waterBlocker=waterBlocker;
                        outShapes[i].groundPath=groundPath;
                    }
            }
        }
        if (!hasLayer) throw new InvalidDataException("Missing vector tile layers");
        return outShapes;
    }

    static bool SnowParcel(string landUse)
    {
        switch (landUse)
        {
            case "residential": case "commercial": case "retail": case "industrial":
            case "park": case "cemetery": case "school": case "college": case "university":
            case "railway": case "pitch": case "stadium": case "farmland": return true;
            default: return false;
        }
    }

    static float HalfWidth(string layer, string road)
    {
        if (layer=="waterway") return road=="river" ? 6f : 2f;
        switch (road)
        {
            case "motorway": case "trunk": return 9f;
            case "primary": case "secondary": case "tertiary": return 6f;
            case "minor": case "service": case "transit": case "rail": case "busway": return 3.5f;
            case "path": case "track": case "pier": return 1.8f;
            case "aerialway": case "ferry": return -1f;
            default: return 2.5f;
        }
    }

    static void ReadGeometry(Reader geom, double dx, double dy, float metres, int extent, float radius,
        float width, Kind kind, List<Shape> result)
    {
        var parts=new List<Vector2[]>();
        List<Vector2> path=null;
        var min=Vector2.one*float.PositiveInfinity; var max=-min;
        int x=0, y=0;
        while (geom.More)
        {
            int cmd=checked((int)geom.Number()), op=cmd&7, count=cmd>>3;
            if (op==7) continue;
            if ((op!=1 && op!=2) || count<1) throw new InvalidDataException("Invalid vector geometry");
            for (int i=0; i<count; i++)
            {
                if (op==1)
                {
                    if (path!=null && path.Count >= (width>0 ? 2 : 3)) parts.Add(path.ToArray());
                    path=new List<Vector2>();
                }
                if (path==null) throw new InvalidDataException("Missing vector origin");
                x=checked(x+Signed(geom.Number())); y=checked(y+Signed(geom.Number()));
                var p=new Vector2((float)(dx+(double)x/extent)*metres, -(float)(dy+(double)y/extent)*metres);
                path.Add(p); min=Vector2.Min(min,p); max=Vector2.Max(max,p);
            }
        }
        if (path!=null && path.Count >= (width>0 ? 2 : 3)) parts.Add(path.ToArray());
        if (parts.Count==0) return;
        // Limit the query index to the requested region and the tile proper (neighbours repeat buffers).
        var clip = Rect.MinMaxRect(Mathf.Max(-radius,(float)dx*metres), Mathf.Max(-radius,-(float)(dy+1)*metres),
            Mathf.Min(radius,(float)(dx+1)*metres), Mathf.Min(radius,-(float)dy*metres));
        Rect Bounds(Vector2 a, Vector2 b) => Rect.MinMaxRect(Mathf.Max(clip.xMin,a.x-width),Mathf.Max(clip.yMin,a.y-width),
            Mathf.Min(clip.xMax,b.x+width),Mathf.Min(clip.yMax,b.y+width));
        var bounds=Bounds(min,max);
        if (bounds.width<=0 || bounds.height<=0) return;
        if (width==0)
        {
            result.Add(new Shape { paths=parts.ToArray(), bounds=bounds, kind=kind, tileBounds=clip });
            return;
        }
        // At z14 one feature can contain an entire street network. Index each nearby
        // segment so grass blades are not tested against thousands of distant street vertices.
        foreach (var line in parts)
        for (int i=1; i<line.Length; i++)
        {
            var a=line[i-1]; var b=line[i];
            var segment=Bounds(Vector2.Min(a,b),Vector2.Max(a,b));
            if (segment.width>0 && segment.height>0)
                result.Add(new Shape { paths=new[] {new[] {a,b}}, bounds=segment, halfWidth=width });
        }
    }
    static int Signed(ulong n) => checked((int)(n>>1)) ^ -(int)(n&1);
}
