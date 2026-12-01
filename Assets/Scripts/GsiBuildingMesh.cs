using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

internal class GsiBuildingMesh
{
    readonly List<Vector3> vertices = new List<Vector3>();
    readonly List<Vector3> normals = new List<Vector3>();
    readonly List<Vector2> uv = new List<Vector2>();
    readonly List<Color32> style = new List<Color32>();
    readonly List<int> triangles = new List<int>();
    struct Edge
    {
        public Vector2 a, b;
        public float At(float x) => Mathf.LerpUnclamped(a.y, b.y, (x - a.x) / (b.x - a.x));
    }
    struct Crossing
    {
        public Edge edge;
        public float mid;
    }

    internal static float HeightForCode(int code)
    {
        switch (code)
        {
            case 3102: return 13;
            case 3103: return 32;
            case 3111: return 4;
            case 3112: return 8;
            default: return 6;
        }
    }

    public void Add(GsiBuildingFootprints.Building building, float ground, float baseLevel, Rect tile, bool castle = false)
    {
        float height = building.RenderHeight;
        bool canopy = building.code == 3111 || building.code == 3112;
        float top = ground + height, bottom = canopy ? top - .55f : baseLevel;
        if (building.minimumHeight > 0) bottom = ground + building.minimumHeight;
        // Footprint dimensions give each building a reproducible palette and window rhythm.
        Vector2 size = building.max - building.min;
        float roofRise = 0f;
        if (castle && building.fromOsm && height >= 16 && Mathf.Max(size.x, size.y) <= 18 &&
            building.rings.Count == 1 && CanTaperToCenter(building.rings[0], building.center))
        {
            // The map supplies the tower outline and top elevation. Taper its upper
            // section for the illustration, keeping the tip at that mapped elevation.
            roofRise = Mathf.Min(height * .30f, Mathf.Min(size.x, size.y) * 1.35f);
            top -= roofRise;
        }
        int shape = Mathf.RoundToInt(size.x * 2) * 73 + Mathf.RoundToInt(size.y * 2) * 337 + building.code * 37;
        byte palette = (byte)((shape ^ (shape >> 7)) & 255);
        bool slender = !canopy && height <= 8 && HasNarrowFootprint(building);
        // Keep the quarter-metre height for tall OSM buildings too. Blue's upper bits
        // describe the facade, and its lower six bits extend the height stored in alpha.
        int quarters = Mathf.Clamp(Mathf.RoundToInt(height * 4), 0, 16383);
        int heightHigh = quarters >> 8;
        byte heightLow = (byte)(quarters & 255);
        var wallStyle = new Color32(palette, 0, (byte)((castle ? 192 : canopy ? 128 : slender ? 64 : 0) | heightHigh), heightLow);
        var roofStyle = new Color32(palette, 255, (byte)((castle ? 192 : canopy ? 128 : 0) | heightHigh), heightLow);
        Vector2 roofDirection = Vector2.right;
        float longestWall = 0;
        var cuts = new SortedSet<float>();
        var edges = new List<Edge>();
        foreach (var ring in building.rings)
        {
            Vector2 a = ring[ring.Count - 1];
            foreach (Vector2 b in ring)
            {
                float length = Vector2.Distance(a, b);
                if (length > .01f)
                {
                    cuts.Add(a.x);
                    cuts.Add(b.x);
                    if (Mathf.Abs(b.x - a.x) > .001f)
                        edges.Add(new Edge { a = a, b = b });
                    // Clipped borders are shared by two tiles and are not real walls.
                    if (!OnBorder(a, b, tile))
                    {
                        if (length > longestWall)
                        {
                            longestWall = length;
                            roofDirection = (b - a) / length;
                            if (roofDirection.x < 0 || (roofDirection.x == 0 && roofDirection.y < 0))
                                roofDirection = -roofDirection;
                        }
                        var along = new Vector3(b.x - a.x, 0, b.y - a.y);
                        var normal = Vector3.Cross(along, Vector3.up).normalized;
                        Quad(new Vector3(a.x, bottom, a.y), new Vector3(b.x, bottom, b.y), new Vector3(b.x, top, b.y),
                             new Vector3(a.x, top, a.y), normal, new Vector2(0, bottom - ground),
                             new Vector2(length, bottom - ground), new Vector2(length, height - roofRise), new Vector2(0, height - roofRise),
                             wallStyle);
                        if (canopy && length > 2.8f)
                        {
                            int columns = Mathf.Max(1, Mathf.CeilToInt(length / 12f));
                            for (int k = 0; k < columns; k++)
                                Support(Vector2.Lerp(a, b, (k + .5f) / columns), baseLevel, bottom, wallStyle);
                        }
                    }
                }
                a = b;
            }
        }
        if (roofRise > 0)
        {
            AddTowerRoof(building.rings[0], building.center, top, top + roofRise, roofStyle);
            return;
        }
        // Even/odd scan conversion preserves concave roofs, courtyards, and multipolygons.
        // Align the roof's seams with a surveyed wall rather than geographic north.
        Vector2 acrossRoof = new Vector2(-roofDirection.y, roofDirection.x);
        Vector2 RoofUV(Vector3 vertex)
        {
            var point = new Vector2(vertex.x, vertex.z);
            return new Vector2(Vector2.Dot(point, roofDirection), Vector2.Dot(point, acrossRoof));
        }
        var crossings = new List<Crossing>();
        bool first = true;
        float left = 0;
        foreach (float right in cuts)
        {
            if (!first && right - left > .001f)
            {
                float mid = (left + right) * .5f;
                crossings.Clear();
                foreach (var edge in edges)
                    if ((edge.a.x < mid) != (edge.b.x < mid))
                        crossings.Add(new Crossing { edge = edge, mid = edge.At(mid) });
                crossings.Sort((m, n) => m.mid.CompareTo(n.mid));
                for (int i = 1; i < crossings.Count; i += 2)
                {
                    Edge lo = crossings[i - 1].edge, hi = crossings[i].edge;
                    var a = new Vector3(left, top, lo.At(left));
                    var b = new Vector3(left, top, hi.At(left));
                    var c = new Vector3(right, top, hi.At(right));
                    var d = new Vector3(right, top, lo.At(right));
                    Quad(a, b, c, d, Vector3.up, RoofUV(a), RoofUV(b), RoofUV(c), RoofUV(d), roofStyle);
                }
            }
            first = false;
            left = right;
        }
    }
    static bool CanTaperToCenter(List<Vector2> ring, Vector2 center)
    {
        bool left = false, right = false;
        var a = ring[ring.Count - 1];
        foreach (var b in ring)
        {
            float side = (b.x - a.x) * (center.y - a.y) - (b.y - a.y) * (center.x - a.x);
            left |= side > .001f;
            right |= side < -.001f;
            a = b;
        }
        return left != right;
    }

    void AddTowerRoof(List<Vector2> ring, Vector2 center, float eaves, float tip, Color32 color)
    {
        Vector3 apex = new Vector3(center.x, tip, center.y);
        Vector2 a = ring[ring.Count - 1];
        foreach (var b in ring)
        {
            if ((a - b).sqrMagnitude > .0001f)
            {
                var p = new Vector3(a.x, eaves, a.y);
                var q = new Vector3(b.x, eaves, b.y);
                var normal = Vector3.Cross(q - p, apex - p).normalized;
                if (normal.y < 0) { (p, q) = (q, p); normal = -normal; }
                int first = vertices.Count;
                vertices.Add(p); vertices.Add(q); vertices.Add(apex);
                uv.Add(new Vector2(p.x,p.z)); uv.Add(new Vector2(q.x,q.z)); uv.Add(center);
                for (int j = 0; j < 3; j++) { normals.Add(normal); style.Add(color); triangles.Add(first + j); }
            }
            a = b;
        }
    }
    static bool HasNarrowFootprint(GsiBuildingFootprints.Building building)
    {
        // A diagonal passage can have a wide bounding box. Use the area and perimeter
        // of the largest exterior ring to estimate the width independently of its angle.
        float span = (building.max - building.min).magnitude;
        if (span < 20f) return false;
        double largestAreaTwice = 0, perimeter = 0;
        foreach (var ring in building.rings)
        {
            if (ring.Count < 3) continue;
            double areaTwice = 0, length = 0;
            Vector2 a = ring[ring.Count - 1];
            foreach (var b in ring)
            {
                areaTwice += (double)a.x * b.y - (double)b.x * a.y;
                length += Vector2.Distance(a, b);
                a = b;
            }
            areaTwice = System.Math.Abs(areaTwice);
            if (areaTwice <= largestAreaTwice) continue;
            largestAreaTwice = areaTwice;
            perimeter = length;
        }
        if (perimeter == 0) return false;
        double width = largestAreaTwice / perimeter;
        return width <= 3.2 && span >= 7 * width;
    }

    void Support(Vector2 p, float bottom, float top, Color32 color)
    {
        const float width = .13f;
        Vector3 corner = new Vector3(p.x - width, bottom, p.y - width);
        Vector3 up = Vector3.up * (top - bottom);
        Vector3 right = Vector3.right * (width * 2), forward = Vector3.forward * (width * 2);
        void Side(Vector3 a, Vector3 b, Vector3 n) =>
            Quad(a, b, b + up, a + up, n, Vector2.zero, Vector2.right, Vector2.one, Vector2.up, color);
        Side(corner, corner + forward, Vector3.left);
        Side(corner + forward, corner + forward + right, Vector3.forward);
        Side(corner + forward + right, corner + right, Vector3.right);
        Side(corner + right, corner, Vector3.back);
    }
    static bool OnBorder(Vector2 a, Vector2 b, Rect tile)
    {
        bool Both(float a1, float b1, float limit) => Mathf.Abs(a1 - limit) < .003f && Mathf.Abs(b1 - limit) < .003f;
        return Both(a.x, b.x, tile.xMin) || Both(a.x, b.x, tile.xMax) || Both(a.y, b.y, tile.yMin) ||
               Both(a.y, b.y, tile.yMax);
    }
    void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal, Vector2 ta, Vector2 tb, Vector2 tc,
              Vector2 td, Color32 color)
    {
        int n = vertices.Count;
        vertices.Add(a);
        vertices.Add(b);
        vertices.Add(c);
        vertices.Add(d);
        uv.Add(ta);
        uv.Add(tb);
        uv.Add(tc);
        uv.Add(td);
        for (int i = 0; i < 4; i++)
        {
            normals.Add(normal);
            style.Add(color);
        }
        triangles.Add(n);
        triangles.Add(n + 1);
        triangles.Add(n + 2);
        triangles.Add(n);
        triangles.Add(n + 2);
        triangles.Add(n + 3);
    }
    internal List<int> Indices => triangles;
    public Mesh Create(bool keepIndicesWritable = false)
    {
        if (vertices.Count == 0)
            return null;
        var mesh = new Mesh { name = "GSI footprint buildings",
                              indexFormat = vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uv);
        mesh.SetColors(style);
        mesh.SetTriangles(triangles, 0);
        if (!keepIndicesWritable) mesh.UploadMeshData(true);
        return mesh;
    }
}
