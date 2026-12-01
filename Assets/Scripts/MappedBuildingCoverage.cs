using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;

// Project the visible measured roof triangles onto a fine grid in the destination's ENU frame.
// All triangles in this tileset belong to the building layer. Vertical walls have no horizontal area.
internal sealed class MappedBuildingCoverage
{
    const float Cell = 2f;
    internal readonly Mesh mesh;
    internal readonly HashSet<Vector2Int> cells = new HashSet<Vector2Int>();
    internal static Vector2Int Key(Vector2 p) => new Vector2Int(Mathf.FloorToInt(p.x / Cell), Mathf.FloorToInt(p.y / Cell));

    internal Task sampling;
    internal bool published;
    internal MappedBuildingCoverage(Mesh mesh, Matrix4x4 toSite, float radius, bool background = false,
        CancellationToken cancel = default)
    {
        this.mesh = mesh;
        if (!mesh || !mesh.HasVertexAttribute(VertexAttribute.Position) ||
            mesh.GetVertexAttributeFormat(VertexAttribute.Position) != VertexAttributeFormat.Float32 ||
            mesh.GetVertexAttributeDimension(VertexAttribute.Position) != 3) return;
        int stream = mesh.GetVertexAttributeStream(VertexAttribute.Position);
        int stride = mesh.GetVertexBufferStride(stream), offset = mesh.GetVertexAttributeOffset(VertexAttribute.Position);
        if ((stride & 3) != 0 || (offset & 3) != 0) return;
        float[] buffer;
        ushort[] indices16 = null;
        uint[] indices32 = null;
        SubMeshDescriptor[] subMeshes;
        int vertexCount = mesh.vertexCount;
        // Snapshot on the render thread. CPU rasterization uses only managed arrays, so unloading
        // the Cesium tile or switching destination cannot invalidate a buffer in use by a worker.
#if UNITY_EDITOR
        using (var data = UnityEditor.MeshUtility.AcquireReadOnlyMeshData(mesh))
#else
        if (!mesh.isReadable) return;
        using (var data = Mesh.AcquireReadOnlyMeshData(mesh))
#endif
        {
            var d = data[0];
            buffer = d.GetVertexData<float>(stream).ToArray();
            if (d.indexFormat == IndexFormat.UInt32) indices32 = d.GetIndexData<uint>().ToArray();
            else indices16 = d.GetIndexData<ushort>().ToArray();
            subMeshes = new SubMeshDescriptor[d.subMeshCount];
            for (int i = 0; i < subMeshes.Length; i++) subMeshes[i] = d.GetSubMesh(i);
        }
        void Project()
        {
            var projected = new Vector2[vertexCount];
            for (int i = 0, p = offset / 4; i < projected.Length; i++, p += stride / 4)
            {
                var v = toSite.MultiplyPoint3x4(new Vector3(buffer[p], buffer[p + 1], buffer[p + 2]));
                projected[i] = new Vector2(v.x, v.z);
            }
            foreach (var sub in subMeshes)
            {
                if (sub.topology != MeshTopology.Triangles) continue;
                int Index(int i) => sub.baseVertex + (indices32 != null ? (int)indices32[i] : indices16[i]);
                for (int i = sub.indexStart, end = i + sub.indexCount; i + 2 < end; i += 3)
                {
                    if ((i & 255) == 0 && cancel.IsCancellationRequested) return;
                    Raster(projected[Index(i)], projected[Index(i + 1)], projected[Index(i + 2)], radius);
                }
            }
        }
        if (background) sampling = Task.Run(Project, cancel);
        else Project();
    }

    static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
    void Raster(Vector2 a, Vector2 b, Vector2 c, float radius)
    {
        float area = Cross(b - a, c - a);
        if (Mathf.Abs(area) < .015f) return;
        var min = Vector2.Max(Vector2.Min(a, Vector2.Min(b, c)), -Vector2.one * radius);
        var max = Vector2.Min(Vector2.Max(a, Vector2.Max(b, c)), Vector2.one * radius);
        var first = Key(min);
        var last = Key(max);
        if (area < 0) (b, c) = (c, b);
        for (int z = first.y; z <= last.y; z++)
        for (int x = first.x; x <= last.x; x++)
        {
            var p = new Vector2((x + .5f) * Cell, (z + .5f) * Cell);
            if (Cross(b - a, p - a) >= -.01f && Cross(c - b, p - b) >= -.01f && Cross(a - c, p - c) >= -.01f)
                cells.Add(new Vector2Int(x, z));
        }
    }

    internal static bool Contains(GsiBuildingFootprints.Building b, Vector2 p)
    {
        if (p.x < b.min.x || p.y < b.min.y || p.x > b.max.x || p.y > b.max.y) return false;
        bool inside = false;
        foreach (var ring in b.rings)
        {
            var prev = ring[ring.Count - 1];
            foreach (var v in ring)
            {
                if ((prev.y > p.y) != (v.y > p.y) && p.x < (v.x - prev.x) * (p.y - prev.y) / (v.y - prev.y) + prev.x)
                    inside = !inside;
                prev = v;
            }
        }
        return inside;
    }
}

// Each tile keeps one draw call and changes only the index ranges for buildings replaced by actual survey meshes.
internal sealed class MappedBuildingPart
{
    internal sealed class Entry
    {
        internal int start, length;
        internal bool shown = true;
        internal bool replaced;
        internal readonly GsiBuildingFootprints.Building building;
        internal readonly List<Vector2> points = new List<Vector2>(9);
        internal readonly List<Vector2Int> probes = new List<Vector2Int>(9);
        internal Entry(GsiBuildingFootprints.Building building, int start, int length)
        {
            this.start = start;
            this.length = length;
            this.building = building;
            for (int y = 0; y < 3; y++)
            for (int x = 0; x < 3; x++)
            {
                var p = new Vector2(Mathf.Lerp(building.min.x, building.max.x, (x + .5f) / 3),
                    Mathf.Lerp(building.min.y, building.max.y, (y + .5f) / 3));
                if (MappedBuildingCoverage.Contains(building, p)) points.Add(p);
            }
            // A narrow or strongly concave footprint may miss every regular probe.
            // Leave such a shape visible unless an actual interior point can be found.
            if (points.Count == 0)
                foreach (var ring in building.rings)
                {
                    var a = ring[ring.Count - 1];
                    foreach (var b in ring)
                    {
                        var mid = (a + b) * .5f;
                        var normal = Vector2.Perpendicular(b - a).normalized * .1f;
                        var p = MappedBuildingCoverage.Contains(building, mid + normal) ? mid + normal : mid - normal;
                        if (MappedBuildingCoverage.Contains(building, p)) { points.Add(p); break; }
                        a = b;
                    }
                    if (points.Count != 0) break;
                }
            foreach (var p in points) probes.Add(MappedBuildingCoverage.Key(p));
        }
    }
    internal readonly MeshRenderer renderer;
    internal readonly Rect tile;
    internal int Visible { get; private set; }
    readonly List<Entry> entries;
    readonly List<int> indices;
    int[] filtered;
    readonly Mesh mesh;
    internal MappedBuildingPart(MeshRenderer renderer, Rect tile, Mesh mesh, List<int> indices, List<Entry> entries)
    {
        this.renderer = renderer; this.tile = tile; this.mesh = mesh; this.indices = indices; this.entries = entries;
        Visible = entries.Count;
    }
    internal bool CheckMappedOverlap(System.Func<Vector2, int, bool> mapped, Rect changed, int highestRank)
    {
        bool changedAny = false;
        foreach (var entry in entries)
        {
            var b = entry.building;
            if (entry.replaced || b.Priority >= highestRank || b.max.x < changed.xMin || b.min.x > changed.xMax ||
                b.max.y < changed.yMin || b.min.y > changed.yMax) continue;
            int votes = 0, needed = entry.points.Count / 2 + 1;
            foreach (var p in entry.points)
                if (mapped(p, b.Priority) && ++votes >= needed)
                {
                    entry.replaced = true;
                    b.superseded = true;
                    changedAny = true;
                    break;
                }
        }
        return changedAny;
    }

    internal void Apply(HashSet<Vector2Int> covered)
    {
        bool changed = false;
        int visible = 0;
        foreach (var entry in entries)
        {
            int hits = 0;
            foreach (var key in entry.probes) if (covered.Contains(key)) hits++;
            bool show = !entry.replaced && (hits == 0 || hits * 2 < entry.probes.Count);
            changed |= show != entry.shown;
            entry.shown = show;
            if (show) visible++;
        }
        Visible = visible;
        renderer.enabled = visible > 0;
        if (!changed || visible == 0) return;
        if (visible == entries.Count) { mesh.SetTriangles(indices, 0, false); return; }
        if (filtered == null) filtered = new int[indices.Count];
        int n = 0;
        foreach (var entry in entries)
            if (entry.shown) { indices.CopyTo(entry.start, filtered, n, entry.length); n += entry.length; }
        mesh.SetTriangles(filtered, 0, n, 0, false);
    }
}
