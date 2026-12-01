using System.Collections.Generic;
using CesiumForUnity;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>A stylized, terrain-anchored waterfall. Local +Z points downstream.</summary>
public sealed class WaterfallLandmark : MonoBehaviour
{
    internal const int SampleCount = 4 + WaterfallBanks.Columns * WaterfallBanks.Rows;
    private Mesh waterMesh, bankMesh;
    private Material waterMaterial, bankMaterial;

    private static float Run(JapanWaterfallSite site) =>
        site.HeightMeters * (site.IsStepped ? .73f : .16f);

    private static float BankDepth(JapanWaterfallSite site) => Mathf.Clamp(site.HeightMeters * .50f, 4f, 22f);
    private static float BasinLength(JapanWaterfallSite site) => Mathf.Clamp(site.WidthMeters * .8f + site.HeightMeters * .13f, 3f, 18f);

    // Each point contains progress along the channel, relative height, and fraction of run.
    // When individual drop heights are unreported, spacing of the documented tiers is approximate.
    private static Vector3[] CascadeProfile(JapanWaterfallSite site)
    {
        int count = site.DropCount;
        var points = new Vector3[count * 2];
        points[0] = new Vector3(0, 1, 0);
        float depth = 0, run = 0;
        for (int tier = 0; tier < count; tier++)
        {
            float fraction = site.DropHeightsMeters != null
                ? site.DropHeightsMeters[tier] / site.HeightMeters : 1f / count;
            depth += fraction;
            run += fraction * .58f;
            points[2 * tier + 1] = new Vector3(depth * .68f + run * .32f, 1 - depth, run);
            if (tier < count - 1)
            {
                run += .42f / (count - 1);
                points[2 * tier + 2] = new Vector3(depth * .68f + run * .32f, 1 - depth, run);
            }
        }
        points[points.Length - 1] = new Vector3(1, 0, 1);
        return points;
    }

    // Sample the lip, impact, upstream bank and downstream pool in the same query as the arrival.
    internal static void AddSamples(double3[] points, int start, JapanPlaceSearch.Place place)
    {
        var site = place.Waterfall;
        double angle = math.radians((double)site.DownstreamHeading);
        var scale = new double2(111320 * math.cos(math.radians(place.Latitude)), 111132);
        var flow = new double2(math.sin(angle), math.cos(angle));
        var degreesPerMeter = flow / scale;
        var lip = new double2(place.Longitude, place.Latitude);
        double run = Run(site);
        points[start] = new double3(lip, 0);
        points[start + 1] = new double3(lip + degreesPerMeter * run, 0);
        points[start + 2] = new double3(lip - degreesPerMeter * BankDepth(site), 0);
        points[start + 3] = new double3(lip + degreesPerMeter * (run + BasinLength(site)), 0);
        var banks = new WaterfallBanks(site, (float)run, BankDepth(site));
        var right = new double2(flow.y, -flow.x);
        for (int z = 0; z < WaterfallBanks.Rows; z++)
            for (int x = 0; x < WaterfallBanks.Columns; x++)
            {
                var offset = banks.SamplePoint(x,z);
                points[start + 4 + z * WaterfallBanks.Columns + x] =
                    new double3(lip + (flow * (run + offset.y) + right * offset.x) / scale, 0);
            }
    }

    internal static GameObject Place(Transform world, JapanPlaceSearch.Place place,
        CesiumSampleHeightResult terrain, int start, double3 viewpoint)
    {
        bool Valid(int index) => terrain.sampleSuccess[index] && math.isfinite(terrain.longitudeLatitudeHeightPositions[index].z);
        // Keep the landmark tied to a measured surface. The arrival point can be on a different cliff.
        if (!Valid(start + 1)) return null;
        double3 toe = terrain.longitudeLatitudeHeightPositions[start + 1];
        var shader = Resources.Load<Shader>("MemoryDoorJapan/Waterfall");
        if (!shader) return null;
        float RelativeHeight(int index) => Valid(index) ? (float)(terrain.longitudeLatitudeHeightPositions[index].z - toe.z) : 0f;
        var root = new GameObject(place.Name + " 水流としぶき");
        root.transform.SetParent(world, false);
        var anchor = root.AddComponent<CesiumGlobeAnchor>();
        anchor.longitudeLatitudeHeight = toe;
        anchor.rotationEastUpNorth = Quaternion.Euler(0, place.Waterfall.DownstreamHeading, 0);
        var site = place.Waterfall;
        var banks = new WaterfallBanks(site, Run(site), BankDepth(site));
        banks.Read(terrain, start + 4, toe.z);
        double2 viewOffset = (viewpoint.xy - toe.xy) * new double2(111320 * math.cos(math.radians(toe.y)), 111132);
        double yaw = math.radians((double)site.DownstreamHeading);
        var eye = new Vector2((float)(viewOffset.x * math.cos(yaw) - viewOffset.y * math.sin(yaw)),
            (float)(viewOffset.x * math.sin(yaw) + viewOffset.y * math.cos(yaw)));
        root.AddComponent<WaterfallLandmark>().Build(shader, site, banks, eye, (float)(viewpoint.z - toe.z),
            RelativeHeight(start), RelativeHeight(start + 3));
        return root;
    }

    private void Build(Shader shader, JapanWaterfallSite site, WaterfallBanks terrain, Vector2 eye, float eyeHeight,
        float lipGround, float outletGround)
    {
        float height = Mathf.Max(site.HeightMeters, lipGround + .55f);
        float run = Run(site), width = site.WidthMeters, basin = BasinLength(site);
        float impactRidge = Mathf.Clamp(height * .024f, .27f, 1.6f);
        float poolGrade = Mathf.Clamp(outletGround, -basin * .045f, basin * .025f);

        var cascade = site.IsStepped ? CascadeProfile(site) : null;
        // A free fall from a lip, or a run of individual drops and shallow interconnecting shelves.
        Vector2 Profile(float down)
        {
            if (cascade == null) return new Vector2((1 - down) * height, (Mathf.Sqrt(down) - 1) * run);
            for (int i = 1; i < cascade.Length; i++)
            {
                Vector3 before = cascade[i - 1], after = cascade[i];
                if (down > after.x) continue;
                Vector3 point = Vector3.Lerp(before, after, Mathf.InverseLerp(before.x, after.x, down));
                return new Vector2(point.y * height, (point.z - 1) * run);
            }
            return Vector2.zero;
        }

        // Taper the outcrop into the surrounding relief on three sides. The smooth terrain tiles
        // do not resolve a vertical rock face. This small rock study supports the visible water.
        var banks = new Surface();
        var sightline = new Vector3[25];
        for (int i=0; i<sightline.Length; i++)
        {
            float t = i / (sightline.Length - 1f);
            var p = Profile(1 - t);
            sightline[i] = new Vector3(site.IsStepped ? Mathf.Sin(t*5.2f)*width*.12f : 0, p.x, p.y);
        }
        float ClearSightline(float x, float y, float z)
        {
            // A viewing terrace may see across the gorge at an angle. Keep foreground shoulders
            // beneath the rays to each tier, without flattening the scarp behind the curtain.
            var point = new Vector2(x,z);
            foreach (var target in sightline)
            {
                var ray = new Vector2(target.x,target.z) - eye;
                float length = Mathf.Max(.1f,ray.magnitude);
                float along = Vector2.Dot(point-eye, ray) / (length*length);
                if (along < 0 || along > 1 - 1.1f/length) continue;
                float radius = Mathf.Max(2.1f, width * (.32f + .36f*along));
                float distance = Vector2.Distance(point, eye + along * ray);
                float weight = 1 - Mathf.SmoothStep(0,1,Mathf.InverseLerp(radius*.55f,radius,distance));
                float ceiling = Mathf.Lerp(eyeHeight, target.y, along) - 2;
                y = Mathf.Lerp(y, Mathf.Min(y, ceiling), weight);
            }
            return y;
        }
        Vector3 Cliff(float u, float v)
        {
            const float crest = .25f;
            float x = (u * 2 - 1) * terrain.Radius;
            float shoulder = Mathf.SmoothStep(0,1,Mathf.InverseLerp(width*.40f, width*.83f, Mathf.Abs(x)));
            var p = Profile(Mathf.Clamp01((v - crest) / (1 - crest)));
            float rock = Mathf.PerlinNoise(x * .22f + 4.1f, v * 9.3f);
            float spur = Mathf.PerlinNoise(x * .104f + 30f, .4f);
            float z = p.y - (.80f + rock * .55f) * impactRidge + shoulder * (spur - .38f) * terrain.Radius * .68f;
            float back = Mathf.Clamp01(1 - v / crest);
            z -= back * BankDepth(site) * 2.5f;
            float ground = terrain.Ground(x,z);
            float attachment = 1 - Mathf.SmoothStep(0,1,Mathf.InverseLerp(.63f, 1, Mathf.Abs(x) / terrain.Radius));
            attachment *= 1 - Mathf.SmoothStep(0, 1, back);
            float notch = shoulder * (.10f + spur * .17f + rock * .06f) * p.x;
            float y = Mathf.Lerp(ground - .8f, p.x + notch + (rock - .45f)*impactRidge - .10f, attachment);
            float foot = Mathf.SmoothStep(0,1,Mathf.InverseLerp(.84f,1,v));
            z += foot * 1.5f;
            y = Mathf.Lerp(y, Mathf.Min(y, terrain.Ground(x,z)) - Mathf.Clamp(height*.15f,2,8), foot);
            y = ClearSightline(x,y,z);
            return new Vector3(x, y, z);
        }
        banks.Grid(72, site.IsStepped ? 72 : 44, Cliff, 0);
        // The gravel bed below the impact stays in contact with the waterfall even where
        // the streamed terrain briefly renders a coarser level than the height samples.
        banks.Grid(40, 8, (u,v) =>
        {
            float a = u * Mathf.PI*2, irregular = .94f+.055f*Mathf.Sin(3*a)+.038f*Mathf.Cos(5*a);
            float x = Mathf.Cos(a)*v*irregular*(width*.97f+3);
            float z = basin*.37f + Mathf.Sin(a)*v*irregular*(basin*.83f+1.5f);
            float atPool = Mathf.Lerp(-.27f,poolGrade-.28f,Mathf.Clamp01(z/basin));
            float ground = terrain.Ground(x,z);
            float rim = Mathf.SmoothStep(0,1,Mathf.InverseLerp(.60f,1,v));
            float y = Mathf.Lerp(atPool, Mathf.Min(ground-.25f,atPool) - 3.1f, rim);
            return new Vector3(x,y,z);
        }, 6);
        terrain.Dress(banks, site, Cliff, eye, run);
        bankMaterial = new Material(shader) { name = "滝の岩盤", renderQueue = (int)RenderQueue.Geometry };
        bankMaterial.SetFloat("_Rock", 1); bankMaterial.SetFloat("_DepthWrite", 1);
        bankMesh = banks.Create("地形に接する岩盤", transform, bankMaterial);

        var water = new Surface();
        // Pool is drawn below the curtain, then translucent spray on top. All three share one draw.
        float streamLength = Mathf.Clamp(width * 3 + 14, 22, 45);
        for (float z = 2; z <= streamLength; z += 2)
            if (Mathf.Abs(terrain.Ground(0,z) - terrain.Ground(0,z-2)) > 1f ||
                Mathf.Abs(terrain.Ground(0,z) - poolGrade) > 1.5f + z*.15f)
            { streamLength = z-2; break; }
        if (streamLength > basin)
            water.Grid(16, 40, (u,v) =>
        {
            float z = v * streamLength;
            float bend = Mathf.Sin(z * .14f) * width * .11f + Mathf.Sin(z * .055f) * width * .17f;
            float x = bend + (u - .5f) * width * (1.19f + .19f*Mathf.Sin(z*.24f));
            return new Vector3(x, terrain.Ground(x,z)+.25f, z);
        }, 8);
        water.Grid(8, 10, (u, v) => new Vector3((u - .5f) * (width * 1.7f + basin * .6f),
            Mathf.Lerp(.22f, poolGrade + .18f, v), (v - .12f) * basin * 1.13f), 1);
        // The feeder channel meets the curtain exactly at its lip.
        water.Grid(12, 12, (u,v) =>
        {
            float x = (u - .5f) * width * Mathf.Lerp(.72f,.86f,v);
            var p = Cliff(.5f + x / (terrain.Radius*2), .13f + .12f*v);
            return p + Vector3.up * .33f + Vector3.forward * (impactRidge * v);
        }, 7);
        water.Grid(14, site.IsStepped ? 60 : 32, (u, v) =>
        {
            var profile = Profile(1 - v);
            float spread = Mathf.Lerp(1.12f, .86f, v);
            float x = (u - .5f) * width * spread;
            float bend = site.IsStepped ? Mathf.Sin(v * 5.2f) * width * .12f : 0f;
            float z = profile.y + impactRidge * (.48f * Mathf.Sin(u * 4.7f) + .18f * Mathf.Cos(u * 12.5f + v * 5f));
            return new Vector3(x + bend, profile.x + .27f, z);
        }, 0);
        // Crossed, low-opacity spray plumes stand in the moving air at the impact line.
        for (int i = 0; i < 11; i++)
        {
            int plume = i;
            float x = ((i + .5f) / 11 - .5f) * width * .99f;
            float radius = Mathf.Clamp(width * .16f + height * .028f, .6f, 3.4f) * (site.IsStepped ? .52f : 1);
            float angle = i * 2.4f;
            var side = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
            water.Grid(1, 1, (u, v) => new Vector3(x, .15f, .4f + impactRidge * Mathf.Sin(plume * 1.7f))
                + side * ((u - .5f) * radius * 2.4f)
                + Vector3.up * (v * radius * (1.45f + .25f * Mathf.Sin(plume))), 2, i * .73f);
        }
        waterMaterial = new Material(shader) { name = "流水・波紋・飛沫" };
        waterMesh = water.Create("流水と滝つぼ", transform, waterMaterial);
    }

    internal sealed class Surface
    {
        private readonly List<Vector3> positions = new List<Vector3>();
        private readonly List<Vector2> uvs = new List<Vector2>(), kinds = new List<Vector2>();
        private readonly List<int> triangles = new List<int>();

        public void Branch(Vector3 from, Vector3 to, float bottom, float top, float seed)
        {
            var axis = (to - from).normalized;
            var side = Vector3.Cross(axis, Vector3.forward).normalized;
            var other = Vector3.Cross(axis, side);
            Grid(6, 1, (u,v) =>
            {
                float angle = u * Mathf.PI * 2;
                return Vector3.Lerp(from, to, v) + Mathf.Lerp(bottom, top, v) *
                    (side * Mathf.Cos(angle) + other * Mathf.Sin(angle));
            }, 4, seed);
        }

        public void Clump(Vector3 center, Vector3 size, float kind, float seed)
        {
            Grid(7, 4, (u,v) =>
            {
                float a = -u * Mathf.PI * 2, latitude = (v - .5f) * Mathf.PI;
                float x = Mathf.Cos(latitude) * Mathf.Sin(a), z = Mathf.Cos(latitude) * Mathf.Cos(a);
                float lump = .83f + .31f * Mathf.PerlinNoise(seed + x * 2.4f, z * 2.4f + v);
                return center + Vector3.Scale(new Vector3(x, Mathf.Sin(latitude), z), size) * lump;
            }, kind, seed);
        }

        public void Grid(int columns, int rows, System.Func<float,float,Vector3> position, float kind, float seed = 0)
        {
            int start = positions.Count;
            for (int row = 0; row <= rows; row++)
                for (int column = 0; column <= columns; column++)
                {
                    var uv = new Vector2(column / (float)columns, row / (float)rows);
                    positions.Add(position(uv.x, uv.y)); uvs.Add(uv); kinds.Add(new Vector2(kind, seed));
                    if (row == 0 || column == 0) continue;
                    int i = start + row * (columns + 1) + column, a = i - columns - 2;
                    triangles.Add(a); triangles.Add(i - 1); triangles.Add(i);
                    triangles.Add(a); triangles.Add(i); triangles.Add(a + 1);
                }
        }

        public Mesh Create(string name, Transform parent, Material material)
        {
            var part = new GameObject(name);
            part.transform.SetParent(parent, false);
            var mesh = new Mesh { name = name };
            if (positions.Count > 65535) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(positions); mesh.SetUVs(0, uvs); mesh.SetUVs(1, kinds);
            mesh.SetTriangles(triangles, 0); mesh.RecalculateNormals(); mesh.RecalculateBounds();
            mesh.bounds = new Bounds(mesh.bounds.center, mesh.bounds.size + Vector3.one * 2);
            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = part.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.sharedMaterial = material;
            return mesh;
        }
    }

    private void OnDestroy()
    {
        if (waterMesh) Destroy(waterMesh);
        if (bankMesh) Destroy(bankMesh);
        if (waterMaterial) Destroy(waterMaterial);
        if (bankMaterial) Destroy(bankMaterial);
    }
}
