using System.Collections;
using CesiumForUnity;
using Unity.Mathematics;
using UnityEngine;

/// <summary>Stone paving on the mapped pedestrian apron of Kobe Station's north entrance.</summary>
public sealed class KobeStationPlaza : MonoBehaviour
{
    // From the entrance (local yaw 96°), in metres. Each row gives distance into the
    // plaza, left limit and right limit. The strips are inset from OSM way 532095248.
    private static readonly Vector3[] Rows =
    {
        new Vector3(.45f, -7.5f, 8.5f), new Vector3(3, -7.45f, 8.6f),
        new Vector3(6, -7.34f, 8.65f), new Vector3(8, -7.25f, 8.75f),
        new Vector3(11, -7.15f, 10.45f), new Vector3(14, -7.05f, 10.45f),
        new Vector3(17, -6.94f, 10.50f), new Vector3(20, -6.84f, 10.50f),
        new Vector3(22, -6.75f, 10.55f), new Vector3(24, -6.68f, 15.50f),
        new Vector3(26, -6.62f, 19.75f), new Vector3(29, -6.52f, 20.05f),
        new Vector3(32, -6.44f, 17.5f), new Vector3(34, -6.6f, 15.3f),
        new Vector3(35, -6.9f, 11.5f), new Vector3(36, -7.15f, 8.45f),
        new Vector3(37, -7.4f, 6.6f), new Vector3(38, -7.65f, 5.62f),
        new Vector3(40, -8.35f, 3.53f), new Vector3(42, -9.2f, 1.46f),
        new Vector3(44, -10.22f, -.62f)
    };
    private const int Columns = 46;
    private Mesh mesh;
    private Material material;

    internal static void Place(Transform front, Cesium3DTileset terrain, double entranceHeight)
    {
        if (terrain == null || !terrain.isActiveAndEnabled) return;
        var apron = new GameObject("神戸駅北口 歩行者広場の石舗装");
        apron.transform.SetParent(front, false);
        var plaza = apron.AddComponent<KobeStationPlaza>();
        plaza.StartCoroutine(plaza.FitToGround(terrain, entranceHeight));
    }

    private IEnumerator FitToGround(Cesium3DTileset terrain, double entranceHeight)
    {
        var sections = new System.Collections.Generic.List<Vector3> { Rows[0] };
        for (int row = 1; row < Rows.Length; row++)
        {
            int count = Mathf.CeilToInt((Rows[row].x - Rows[row - 1].x) / .6f);
            for (int step = 1; step <= count; step++)
                sections.Add(Vector3.Lerp(Rows[row - 1], Rows[row], step / (float)count));
        }
        var positions = new Vector3[sections.Count * Columns];
        var coordinates = new double3[positions.Length];
        var uvs = new Vector2[positions.Length];
        var geo = terrain.GetComponentInParent<CesiumGeoreference>();
        if (geo == null) yield break;
        for (int row = 0; row < sections.Count; row++)
        {
            for (int column = 0; column < Columns; column++)
            {
                int i = row * Columns + column;
                float x = Mathf.Lerp(sections[row].y, sections[row].z, column / (float)(Columns - 1));
                positions[i] = new Vector3(x, 0, -sections[row].x);
                uvs[i] = new Vector2(x, -sections[row].x);
                Vector3 unity = geo.transform.InverseTransformPoint(transform.TransformPoint(positions[i]));
                double3 ecef = geo.TransformUnityPositionToEarthCenteredEarthFixed(new double3(unity.x, unity.y, unity.z));
                coordinates[i] = geo.ellipsoid.CenteredFixedToLongitudeLatitudeHeight(ecef);
            }
        }
        var pending = terrain.SampleHeightMostDetailed(coordinates);
        while (!pending.IsCompleted) yield return null;
        if (pending.IsFaulted) { _ = pending.Exception; yield break; }
        if (pending.IsCanceled) yield break;
        var heights = pending.Result;
        var triangles = new System.Collections.Generic.List<int>();
        for (int i = 0; i < positions.Length; i++)
        {
            if (heights.sampleSuccess[i])
                positions[i].y = (float)(heights.longitudeLatitudeHeightPositions[i].z - entranceHeight) + .095f;
            if (i % Columns == 0 || i < Columns) continue;
            int a = i - Columns - 1, b = i - Columns, c = i - 1;
            if (!heights.sampleSuccess[a] || !heights.sampleSuccess[b] ||
                !heights.sampleSuccess[c] || !heights.sampleSuccess[i]) continue;
            triangles.Add(a); triangles.Add(b); triangles.Add(c);
            triangles.Add(b); triangles.Add(i); triangles.Add(c);
        }
        if (triangles.Count == 0) yield break;
        var shader = Resources.Load<Shader>("MemoryDoorJapan/KobeStationPaving");
        if (shader == null) yield break;
        mesh = new Mesh { name = "神戸駅北口 舗装面", vertices = positions, uv = uvs };
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        material = new Material(shader);
        material.SetTexture("_BaseMap", Resources.Load<Texture2D>("MemoryDoorJapan/KobePavingBaseColor"));
        material.SetTexture("_NormalMap", Resources.Load<Texture2D>("MemoryDoorJapan/KobePavingNormal"));
        material.SetTexture("_OcclusionRoughness", Resources.Load<Texture2D>("MemoryDoorJapan/KobePavingORM"));
        gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = gameObject.AddComponent<MeshRenderer>();
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.sharedMaterial = material;
    }

    private void OnDestroy()
    {
        if (mesh != null) Destroy(mesh);
        if (material != null) Destroy(material);
    }
}
