using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

/// <summary>Deck-local geometry. The floor is at y=0 and the near (-Z) edge contains the real doorway.</summary>
internal sealed class MemoryBalloonBasket
{
    private float tubeWidth;
    private readonly Surface floor, rails, panels, suspension;
    private readonly Material aluminium, wicker;
    private Vector3 lastSize;
    private float lastOpening, lastCenter;

    internal MemoryBalloonBasket(Transform parent, Material burnerMetal)
    {
        aluminium = new Material(burnerMetal) { name = "Basket aluminium" };
        aluminium.SetColor("_BaseColor", new Color(.64f, .68f, .70f));
        aluminium.SetFloat("_Metallic", .48f);
        aluminium.SetFloat("_Smoothness", .52f);
        wicker = new Material(burnerMetal) { name = "Basket wicker" };
        wicker.SetTexture("_BaseMap", Resources.Load<Texture2D>("MemoryBalloon/BasketReed"));
        wicker.SetColor("_BaseColor", Color.white);
        wicker.SetFloat("_Metallic", 0f);
        wicker.SetFloat("_Smoothness", .18f);

        floor = new Surface(parent, "Basket floor", Resources.Load<Material>("MemoryBalloon/BasketTimber"), .75f);
        rails = new Surface(parent, "Basket handrails", aluminium);
        panels = new Surface(parent, "Basket wall panels", wicker, .29f);
        suspension = new Surface(parent, "Basket suspension", burnerMetal);
    }

    internal void Fit(BalloonBasketLayout layout, float doorWidth)
    {
        Vector3 size = new Vector3(layout.Width, layout.RailHeight, layout.Depth);
        float opening = layout.OpeningWidth(doorWidth);
        float center = layout.OpeningCenter(doorWidth);
        if (size == lastSize && Mathf.Approximately(tubeWidth, layout.RailThickness) &&
            Mathf.Approximately(opening, lastOpening) && Mathf.Approximately(center, lastCenter)) return;
        tubeWidth = layout.RailThickness;
        lastSize = size;
        lastOpening = opening;
        lastCenter = center;

        float x = size.x * .5f, z = size.z * .5f, h = size.y;
        float leftJamb = center - opening * .5f, rightJamb = center + opening * .5f;
        BuildFloor(x, z);

        // The top of the aluminium and outer faces of the four rails are the physical reference surfaces.
        BuildSide(-x, x, z - tubeWidth * .5f, h, false);
        BuildSide(-x, leftJamb, -z + tubeWidth * .5f, h, false);
        BuildSide(rightJamb, x, -z + tubeWidth * .5f, h, false);
        BuildSide(-z + tubeWidth, z - tubeWidth, -x + tubeWidth * .5f, h, true);
        BuildSide(-z + tubeWidth, z - tubeWidth, x - tubeWidth * .5f, h, true);

        float edgeX = x - tubeWidth * .5f, edgeZ = z - tubeWidth * .5f;
        // Trim the jamb against its corner post when the opening is close to the end of a side.
        if (leftJamb > -x + tubeWidth)
            rails.Box(new Vector3(Mathf.Max(-x + tubeWidth, leftJamb - tubeWidth), tubeWidth, -z),
                new Vector3(leftJamb, h - tubeWidth, -z + tubeWidth));
        if (rightJamb < x - tubeWidth)
            rails.Box(new Vector3(rightJamb, tubeWidth, -z),
                new Vector3(Mathf.Min(x - tubeWidth, rightJamb + tubeWidth), h - tubeWidth, -z + tubeWidth));
        for (int ix = -1; ix <= 1; ix += 2)
        for (int iz = -1; iz <= 1; iz += 2)
        {
            AddPost(ix * edgeX, iz * edgeZ, h);
            Vector3 foot = new Vector3(ix * edgeX, h, iz * edgeZ);
            Vector3 shoulder = new Vector3(foot.x, Mathf.Max(h + .13f, 2.10f), foot.z);
            suspension.Tube(foot, shoulder, .016f);
            suspension.Tube(shoulder, new Vector3(ix * 1.04f, 2.62f, iz * .43f), .020f);
            suspension.Tube(shoulder, new Vector3(ix * .43f, 2.62f, iz * 1.04f), .020f);
            suspension.Tube(shoulder, new Vector3(ix * .68f, 2.14f, .25f), .016f);
        }
        floor.Upload(); rails.Upload(); panels.Upload(); suspension.Upload();
    }

    private void BuildFloor(float x, float z)
    {
        floor.Box(new Vector3(-x, -.075f, -z), new Vector3(x, -.035f, z));
        int boards = Mathf.Max(1, Mathf.RoundToInt(2 * x / .18f));
        for (int i = 0; i < boards; ++i)
        {
            float min = Mathf.Lerp(-x, x, (float)i / boards) + (i == 0 ? 0 : .0015f);
            float max = Mathf.Lerp(-x, x, (float)(i + 1) / boards) - (i == boards - 1 ? 0 : .0015f);
            floor.Box(new Vector3(min, -.035f, -z), new Vector3(max, 0f, z));
        }
    }

    private void AddPost(float x, float z, float height)
    {
        float r = tubeWidth * .5f;
        rails.Box(new Vector3(x-r, tubeWidth, z-r), new Vector3(x+r, height-tubeWidth, z+r));
    }

    private void BuildSide(float start, float end, float cross, float height, bool alongZ)
    {
        if (end <= start) return;
        SideBox(rails, start, end, cross, height - tubeWidth, height, tubeWidth, alongZ);
        SideBox(rails, start, end, cross, 0f, tubeWidth, tubeWidth, alongZ);
        float inset = alongZ ? 0f : tubeWidth;
        if (end - start > 2f * inset)
            SideBox(panels, start + inset, end - inset, cross, tubeWidth, height - tubeWidth, Mathf.Min(.022f, tubeWidth), alongZ);
    }

    private static void SideBox(Surface surface, float start, float end, float cross, float bottom, float top,
        float thickness, bool alongZ)
    {
        float left = cross - thickness * .5f, right = cross + thickness * .5f;
        Vector3 min = alongZ ? new Vector3(left, bottom, start) : new Vector3(start, bottom, left);
        Vector3 max = alongZ ? new Vector3(right, top, end) : new Vector3(end, top, right);
        surface.Box(min, max);
    }

    internal void Dispose()
    {
        floor.Dispose(); rails.Dispose(); panels.Dispose(); suspension.Dispose();
        Object.Destroy(aluminium);
        Object.Destroy(wicker);
    }

    // Four meshes keep each material in a single draw per camera; calibration rebuilds them in place.
    private sealed class Surface
    {
        private readonly Mesh mesh;
        private readonly float tileSize;
        private readonly List<Vector3> vertices = new List<Vector3>();
        private readonly List<Vector2> uvs = new List<Vector2>();
        private readonly List<int> indices = new List<int>();

        internal Surface(Transform parent, string name, Material material, float tileSize = 1f)
        {
            this.tileSize = tileSize;
            var node = new GameObject(name);
            node.transform.SetParent(parent, false);
            mesh = new Mesh { name = name };
            node.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = node.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
        }

        internal void Box(Vector3 min, Vector3 max)
        {
            Vector3 right = Vector3.right * (max.x - min.x);
            Vector3 up = Vector3.up * (max.y - min.y);
            Vector3 forward = Vector3.forward * (max.z - min.z);
            Quad(min, up, right);
            Quad(max, -right, -up);
            Quad(min, forward, up);
            Quad(max, -up, -forward);
            Quad(min, right, forward);
            Quad(max, -forward, -right);
        }

        private void Quad(Vector3 origin, Vector3 u, Vector3 v)
        {
            int i = vertices.Count;
            Vector3 normal = Vector3.Cross(u, v);
            bool onDeck = Mathf.Abs(normal.y) > 0;
            bool acrossZ = Mathf.Abs(normal.x) > 0;
            void Vertex(Vector3 p)
            {
                vertices.Add(p);
                uvs.Add(new Vector2(acrossZ ? p.z : p.x, onDeck ? p.z : p.y) / tileSize);
            }
            Vertex(origin); Vertex(origin + u); Vertex(origin + u + v); Vertex(origin + v);
            indices.Add(i); indices.Add(i+1); indices.Add(i+2);
            indices.Add(i); indices.Add(i+2); indices.Add(i+3);
        }

        internal void Tube(Vector3 a, Vector3 b, float radius)
        {
            BalloonRideVisuals.Tube(vertices, indices, a, b, radius);
        }

        internal void Upload()
        {
            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetTriangles(indices, 0);
            if (uvs.Count > 0) mesh.SetUVs(0, uvs);
            mesh.RecalculateNormals();
            vertices.Clear(); indices.Clear(); uvs.Clear();
        }

        internal void Dispose() => Object.Destroy(mesh);
    }
}
