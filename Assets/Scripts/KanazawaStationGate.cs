using System.Collections.Generic;
using CesiumForUnity;
using Unity.Mathematics;
using UnityEngine;

// Exterior study of the Tsuzumi-mon at Kanazawa's east exit. Dimensions are from the city's plaza plan.
public sealed class KanazawaStationGate : MonoBehaviour
{
    internal static readonly double2 Location = new double2(136.6491133, 36.5777825);
    private readonly List<Vector3> vertices = new List<Vector3>();
    private readonly List<int>[] faces = { new List<int>(), new List<int>(), new List<int>() };
    private Mesh mesh;
    private Material[] materials;

    internal static GameObject Place(Transform world, double height)
    {
        var gate = new GameObject("金沢駅 兼六園口 鼓門");
        gate.transform.SetParent(world, false);
        var anchor = gate.AddComponent<CesiumGlobeAnchor>();
        anchor.longitudeLatitudeHeight = new double3(Location.x, Location.y, height);
        anchor.rotationEastUpNorth = Quaternion.Euler(0, 287, 0);
        gate.AddComponent<KanazawaStationGate>().Build();
        return gate;
    }

    private void Build()
    {
        foreach (float x in new[] { -5.85f, 5.85f })
        {
            // A ring of twisted timbers pinches at mid-height and spreads into the roof.
            for (int i = 0; i < 24; i++)
            {
                float angle = i * Mathf.PI / 12;
                Vector3 At(float y, float radius, float twist) =>
                    new Vector3(x + radius * Mathf.Cos(angle + twist), y, radius * Mathf.Sin(angle + twist));
                var foot = At(.04f, 2.10f, -.46f);
                var waist = At(4.5f, 1.11f, .18f);
                var shoulder = At(8.35f, 2.00f, .55f);
                var crown = At(11.45f, 3.57f, .89f);
                Beam(foot, waist, .30f, .34f, i % 2);
                Beam(waist, shoulder, .31f, .36f, i % 2);
                Beam(shoulder, crown, .34f, .43f, i % 2);
            }
        }
        for (int i = -8; i <= 8; i++)
            Beam(new Vector3(i * 1.23f, 11.05f, -2.95f), new Vector3(i * 1.23f, 11.05f, 2.95f), .27f, .75f, 0);
        for (int i = -4; i <= 4; i++)
            Beam(new Vector3(-10.7f, 11.47f, i * .70f), new Vector3(10.7f, 11.47f, i * .70f), .32f, .62f, 1);

        // A 24 m copper-clad roof with a shallow rise at its eaves and a crowned cross-section.
        for (int x = -12; x < 12; x++)
        for (int z = -4; z < 4; z++)
        {
            Vector3 Roof(float across, float deep) => new Vector3(across,
                12.26f + .70f * across * across / 144 + .74f * (1 - deep * deep / 16), deep);
            var a = Roof(x, z); var b = Roof(x, z + 1); var c = Roof(x + 1, z + 1); var d = Roof(x + 1, z);
            Quad(a, b, c, d, 2);
            var trim = Vector3.down * .50f;
            Quad(d + trim, c + trim, b + trim, a + trim, 0);
            if (x == -12) Quad(a, a + trim, b + trim, b, 1);
            if (x == 11) Quad(c, c + trim, d + trim, d, 1);
            if (z == -4) Quad(d, d + trim, a + trim, a, 1);
            if (z == 3) Quad(b, b + trim, c + trim, c, 1);
        }
        mesh = new Mesh { name = "鼓門 木組みと銅屋根", subMeshCount = faces.Length };
        mesh.SetVertices(vertices);
        for (int i = 0; i < faces.Length; i++) mesh.SetTriangles(faces[i], i);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        materials = new Material[3];
        var colors = new[] { new Color(.59f,.235f,.13f), new Color(.43f,.14f,.082f), new Color(.40f,.43f,.41f) };
        for (int i = 0; i < colors.Length; i++)
        {
            materials[i] = new Material(shader);
            materials[i].SetColor("_BaseColor", colors[i]);
            // The roof is patinated copper. Its broader reflection separates it from the matte timbers.
            materials[i].SetFloat("_Metallic", i == 2 ? .44f : 0f);
            materials[i].SetFloat("_Smoothness", i == 2 ? .51f : .16f);
        }
        gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
        gameObject.AddComponent<MeshRenderer>().sharedMaterials = materials;
    }

    private void Beam(Vector3 start, Vector3 end, float width, float height, int surface)
    {
        Vector3 axis = (end - start).normalized;
        Vector3 basis = Mathf.Abs(axis.y) > .90f ? Vector3.forward : Vector3.up;
        Vector3 right = Vector3.Cross(axis, basis).normalized * (width * .5f);
        Vector3 up = Vector3.Cross(right.normalized, axis) * (height * .5f);
        var a = start - right - up; var b = start - right + up;
        var c = start + right + up; var d = start + right - up;
        Vector3 span = end - start;
        Quad(a, b, c, d, surface);
        Quad(d + span, c + span, b + span, a + span, surface);
        Quad(b, a, a + span, b + span, surface);
        Quad(c, b, b + span, c + span, surface);
        Quad(d, c, c + span, d + span, surface);
        Quad(a, d, d + span, a + span, surface);
    }

    private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, int surface)
    {
        int i = vertices.Count;
        vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
        var triangles = faces[surface];
        triangles.Add(i); triangles.Add(i + 1); triangles.Add(i + 2);
        triangles.Add(i); triangles.Add(i + 2); triangles.Add(i + 3);
    }

    private void OnDestroy()
    {
        if (mesh) Destroy(mesh);
        if (materials != null) foreach (var material in materials) if (material) Destroy(material);
    }
}
