using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using CesiumForUnity;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

// The Kyoto Station survey contains the actual PLATEAU features (including their facade UVs),
// the local ellipsoidal terrain, and a GSI orthophoto. All coordinates are east, up, north.
internal sealed class KyotoStationScenery : MonoBehaviour
{
    const string Folder = "MemoryDoorJapan/KyotoStation/";
    double longitude, latitude, eastPerDegree, northPerDegree;
    int radius, groundSpacing, roofSpacing;
    float[] elevations, rooftops;
    readonly List<Mesh> meshes = new List<Mesh>();
    readonly Dictionary<string, Material> materials = new Dictionary<string, Material>();
    internal Transform StationBuilding { get; private set; }

    internal static bool Matches(JapanPlaceSearch.Place place) =>
        place != null && place.Name == "京都駅" && place.Prefecture == "京都府" &&
        Math.Abs(place.Longitude - 135.75932) < .003 && Math.Abs(place.Latitude - 34.98517) < .003;

    internal static KyotoStationScenery Place(Transform world)
    {
        var survey = Resources.Load<TextAsset>(Folder + "Survey");
        var shader = Resources.Load<Shader>(Folder + "SurveyPhoto");
        if (!survey || !shader) return null;
        var go = new GameObject("京都駅 烏丸口・駅前広場（PLATEAU／国土地理院）");
        go.transform.SetParent(world, false);
        var area = go.AddComponent<KyotoStationScenery>();
        try
        {
            using (var bytes = new MemoryStream(survey.bytes, false))
            using (var zip = new GZipStream(bytes, CompressionMode.Decompress))
            using (var data = new BinaryReader(zip))
                area.Build(data, shader);
            return area;
        }
        catch (Exception e)
        {
            Debug.LogError("[Kyoto Station] Local survey could not be loaded: " + e.Message);
            go.SetActive(false);
            Destroy(go);
            return null;
        }
    }

    void Build(BinaryReader data, Shader shader)
    {
        longitude = data.ReadDouble(); latitude = data.ReadDouble();
        eastPerDegree = data.ReadDouble(); northPerDegree = data.ReadDouble();
        var anchor = gameObject.AddComponent<CesiumGlobeAnchor>();
        anchor.longitudeLatitudeHeight = new double3(longitude, latitude, data.ReadDouble());
        anchor.rotationEastUpNorth = quaternion.identity;
        radius = data.ReadInt32(); groundSpacing = data.ReadInt32(); roofSpacing = data.ReadInt32();
        int groups = data.ReadInt32();
        int n = 2 * radius / groundSpacing + 1;
        elevations = ReadGrid(data, n);
        rooftops = ReadGrid(data, 2 * radius / roofSpacing + 1);
        StationBuilding = new GameObject("京都駅 駅ビル").transform;
        StationBuilding.SetParent(transform, false);
        for (int i = 0; i < groups; i++)
        {
            string texture = data.ReadString();
            bool station = data.ReadBoolean();
            int vertices = data.ReadInt32(), indices = data.ReadInt32();
            var positions = new Vector3[vertices];
            var uvs = new Vector2[vertices];
            var triangles = new int[indices];
            for (int j = 0; j < vertices; j++)
            {
                positions[j] = new Vector3(data.ReadSingle(), data.ReadSingle(), data.ReadSingle());
                uvs[j] = new Vector2(data.ReadSingle(), data.ReadSingle());
            }
            for (int j = 0; j < indices; j++) triangles[j] = data.ReadInt32();
            Surface(station ? StationBuilding : transform, station ? "駅舎" : "駅周辺", shader, texture,
                positions, uvs, triangles);
        }
        var ground = new Vector3[n * n]; var groundUvs = new Vector2[n * n];
        var faces = new int[(n - 1) * (n - 1) * 6];
        for (int z = 0, index = 0; z < n; z++)
            for (int x = 0; x < n; x++)
            {
                int i = z * n + x;
                // Slightly above the matching online DEM so the two surfaces do not flicker.
                ground[i] = new Vector3(x * groundSpacing - radius, elevations[i] + .06f, z * groundSpacing - radius);
                groundUvs[i] = new Vector2((float)x / (n - 1), (float)z / (n - 1));
                if (x == n - 1 || z == n - 1) continue;
                faces[index++] = i; faces[index++] = i + n; faces[index++] = i + 1;
                faces[index++] = i + 1; faces[index++] = i + n; faces[index++] = i + n + 1;
            }
        var groundShader = Resources.Load<Shader>("MemoryDoorJapan/MappedGroundDetails");
        Surface(transform, "烏丸口周辺の地形・航空写真", groundShader ? groundShader : shader, "Plaza", ground, groundUvs, faces);
        if (groundShader) materials["Plaza"].EnableKeyword("_MAPPED_SURVEY_PHOTO");
    }

    static float[] ReadGrid(BinaryReader data, int side)
    {
        var values = new float[side * side];
        for (int i = 0; i < values.Length; i++) values[i] = data.ReadSingle();
        return values;
    }

    void Surface(Transform parent, string title, Shader shader, string texture,
        Vector3[] vertices, Vector2[] uvs, int[] triangles)
    {
        var mesh = new Mesh { name = title, indexFormat = vertices.Length > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
        mesh.vertices = vertices; mesh.uv = uvs; mesh.triangles = triangles; mesh.RecalculateNormals();
        mesh.UploadMeshData(true);
        meshes.Add(mesh);
        if (!materials.TryGetValue(texture, out var material))
        {
            material = new Material(shader) { name = title };
            if (texture.Length != 0)
            {
                var atlas = Resources.Load<Texture2D>(Folder + texture);
                if (!atlas) throw new InvalidDataException(texture);
                material.SetTexture("_BaseMap", atlas);
                // The rectified north elevation is already exposed for the building's shaded side.
                if (texture == "KarasumaFront") material.SetFloat("_ShadowLift", .18f);
            }
            else material.SetColor("_BaseColor", new Color(.76f,.76f,.76f));
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", .16f);
            materials.Add(texture, material);
        }
        var go = new GameObject(title, typeof(MeshFilter), typeof(MeshRenderer));
        go.transform.SetParent(parent, false);
        go.GetComponent<MeshFilter>().sharedMesh = mesh;
        go.GetComponent<MeshRenderer>().sharedMaterial = material;
    }

    internal bool Sample(double lon, double lat, out double ground, out double roof, bool basket)
    {
        ground = 0; roof = double.NegativeInfinity;
        double x = (lon - longitude) * eastPerDegree + radius, z = (lat - latitude) * northPerDegree + radius;
        if (x < 0 || z < 0 || x >= 2 * radius || z >= 2 * radius) return false;
        int n = 2 * radius / groundSpacing + 1;
        double gx = x / groundSpacing, gz = z / groundSpacing;
        int ix = (int)gx, iz = (int)gz, cell = iz * n + ix;
        ground = math.lerp(math.lerp((double)elevations[cell], elevations[cell + 1], gx - ix),
            math.lerp((double)elevations[cell+n], elevations[cell+n+1], gx - ix), gz - iz) + .06;
        int rn = 2 * radius / roofSpacing + 1;
        ix = (int)Math.Round(x / roofSpacing); iz = (int)Math.Round(z / roofSpacing);
        int margin = basket ? 1 : 0;
        for (int j = Math.Max(0,iz-margin); j <= Math.Min(rn-1,iz+margin); j++)
            for (int i = Math.Max(0,ix-margin); i <= Math.Min(rn-1,ix+margin); i++)
            {
                float height = rooftops[j * rn + i];
                if (height > -999) roof = Math.Max(roof, height);
            }
        return true;
    }

    internal CesiumSampleHeightResult Sample(double3[] points, bool buildings)
    {
        var result = new CesiumSampleHeightResult {
            longitudeLatitudeHeightPositions = (double3[])points.Clone(), sampleSuccess = new bool[points.Length]
        };
        for (int i = 0; i < points.Length; i++)
        {
            if (!Sample(points[i].x,points[i].y,out double ground,out double roof,false)) continue;
            if (buildings && !math.isfinite(roof)) continue;
            result.sampleSuccess[i] = true;
            result.longitudeLatitudeHeightPositions[i].z = buildings ? roof : ground;
        }
        return result;
    }

    void OnDestroy()
    {
        foreach (var mesh in meshes) if (mesh) Destroy(mesh);
        foreach (var material in materials.Values) if (material) Destroy(material);
    }
}
