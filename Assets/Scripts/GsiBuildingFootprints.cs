using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

// Reads polygon geometry and building type from GSI's BldA vector-tile layer.
internal static class GsiBuildingFootprints
{
    internal sealed class Building
    {
        public int code;
        public bool fromOsm, superseded;
        public float mappedHeight = float.NaN, minimumHeight;
        internal float RenderHeight => float.IsNaN(mappedHeight) ? GsiBuildingMesh.HeightForCode(code) : mappedHeight;
        // OpenMapTiles v3 uses 5 m when OSM supplies neither a height nor levels.
        internal int Priority => !fromOsm ? 1 : mappedHeight > 0 && (!Mathf.Approximately(mappedHeight, 5) || minimumHeight > 0) ? 2 : 0;
        public double roofEllipsoidHeight = double.NaN;
        public List<List<Vector2>> rings = new List<List<Vector2>>();
        public Vector2 center, min, max;
    }

    // Every nested reader is bounded by the protobuf length-delimited field it represents.
    internal struct Reader
    {
        readonly byte[] data;
        int at, end;
        public bool More => at < end;
        public Reader(byte[] bytes)
        {
            data = bytes;
            at = 0;
            end = bytes.Length;
        }
        int Byte() => at < end ? data[at++] : throw new InvalidDataException("Incomplete MVT");
        public ulong Number()
        {
            ulong value = 0;
            for (int shift = 0; shift < 64; shift += 7)
            {
                int b = Byte();
                value |= ((ulong)b & 127) << shift;
                if (b < 128)
                    return value;
            }
            throw new InvalidDataException("Invalid MVT number");
        }
        public Reader Slice()
        {
            int length = checked((int)Number());
            if (length > end - at)
                throw new InvalidDataException("Invalid MVT length");
            var slice = this;
            slice.end = at + length;
            at = slice.end;
            return slice;
        }
        public string Text() => Encoding.UTF8.GetString(data, at, end - at);
        public float Numeric(int tag)
        {
            switch (tag)
            {
                case 32: case 40: case 56: return unchecked((long)Number());
                case 48:
                    ulong n = Number(); return (long)(n >> 1) ^ -(long)(n & 1);
                case 21:
                    if (end - at < 4) throw new InvalidDataException("Missing float");
                    float f = BitConverter.ToSingle(data, at); at += 4; return f;
                case 25:
                    if (end - at < 8) throw new InvalidDataException("Missing double");
                    double d = BitConverter.ToDouble(data, at); at += 8; return (float)d;
                default: Skip(tag); return float.NaN;
            }
        }
        public void Skip(int tag)
        {
            switch (tag & 7)
            {
                case 0:
                    Number();
                    break;
                case 2:
                    Slice();
                    break;
                case 1:
                    for (int i = 0; i < 8; i++)
                        Byte();
                    break;
                case 5:
                    for (int i = 0; i < 4; i++)
                        Byte();
                    break;
                default:
                    throw new InvalidDataException("Unsupported MVT field");
            }
        }
    }

    public static List<Building> Read(byte[] data, double x0, double y0, float tileMeters, float radius)
    {
        var output = new List<Building>();
        var tile = new Reader(data);
        while (tile.More)
        {
            int tag = (int)tile.Number();
            if (tag != 26)
            {
                tile.Skip(tag);
                continue;
            }
            var layer = tile.Slice();
            var scan = layer;
            bool buildings = false;
            while (scan.More)
            {
                int field = (int)scan.Number();
                if (field == 10)
                {
                    buildings = scan.Slice().Text() == "BldA";
                    break;
                }
                scan.Skip(field);
            }
            if (!buildings)
                continue;
            var features = new List<Reader>();
            var keys = new List<string>();
            var values = new List<int>();
            int extent = 4096;
            while (layer.More)
            {
                int field = (int)layer.Number();
                switch (field)
                {
                    case 18:
                        features.Add(layer.Slice());
                        break;
                    case 26:
                        keys.Add(layer.Slice().Text());
                        break;
                    case 34:
                        var v = layer.Slice();
                        int value = 0;
                        while (v.More)
                        {
                            int t = (int)v.Number();
                            if (t == 32 || t == 40)
                                value = (int)v.Number();
                            else
                                v.Skip(t);
                        }
                        values.Add(value);
                        break;
                    case 40:
                        extent = checked((int)layer.Number());
                        break;
                    default:
                        layer.Skip(field);
                        break;
                }
            }
            if (extent < 1)
                continue;
            int codeKey = keys.IndexOf("vt_code");
            foreach (var feature in features)
            {
                Reader f = feature, geometry = default;
                int type = 0, code = 0;
                while (f.More)
                {
                    int field = (int)f.Number();
                    switch (field)
                    {
                        case 18:
                            var tags = f.Slice();
                            while (tags.More)
                            {
                                int k = (int)tags.Number(), v = (int)tags.Number();
                                if (k == codeKey && v >= 0 && v < values.Count)
                                    code = values[v];
                            }
                            break;
                        case 24:
                            type = (int)f.Number();
                            break;
                        case 34:
                            geometry = f.Slice();
                            break;
                        default:
                            f.Skip(field);
                            break;
                    }
                }
                if (type != 3)
                    continue;
                var b = new Building { code = code };
                List<Vector2> ring = null;
                int x = 0, y = 0;
                Vector2 min = Vector2.one * float.PositiveInfinity, max = Vector2.one * float.NegativeInfinity;
                while (geometry.More)
                {
                    int command = checked((int)geometry.Number());
                    int op = command & 7, count = command >> 3;
                    if (op == 7)
                        continue;
                    if (op != 1 && op != 2)
                        throw new InvalidDataException("Unexpected polygon command");
                    for (int i = 0; i < count; i++)
                    {
                        if (op == 1)
                        {
                            ring = new List<Vector2>();
                            b.rings.Add(ring);
                        }
                        if (ring == null)
                            throw new InvalidDataException("Missing polygon origin");
                        x += Signed(geometry.Number());
                        y += Signed(geometry.Number());
                        ring.Add(new Vector2(x, y));
                    }
                }
                // Adjacent tiles repeat geometry in a buffer. Clip in tile space so a roof is drawn once.
                for (int r = b.rings.Count - 1; r >= 0; r--)
                {
                    var clipped = b.rings[r];
                    for (int side = 0; side < 4 && clipped.Count > 0; side++)
                        clipped = Clip(clipped, side, extent);
                    if (clipped.Count < 3)
                    {
                        b.rings.RemoveAt(r);
                        continue;
                    }
                    for (int i = 0; i < clipped.Count; i++)
                    {
                        var local = new Vector2((float)(x0 + clipped[i].x / extent) * tileMeters,
                                                -(float)(y0 + clipped[i].y / extent) * tileMeters);
                        clipped[i] = local;
                        min = Vector2.Min(min, local);
                        max = Vector2.Max(max, local);
                    }
                    b.rings[r] = clipped;
                }
                if (b.rings.Count == 0)
                    continue;
                b.min = min;
                b.max = max;
                b.center = (min + max) * .5f;
                if (min.x <= radius && min.y <= radius && max.x >= -radius && max.y >= -radius)
                    output.Add(b);
            }
        }
        return output;
    }
    // OpenMapTiles can merge many independent roofs into a single feature. Separate
    // outer rings from their holes before matching them against the GSI survey.
    internal static void FromOpenMapTiles(JapanLandCover.Shape shape, List<Building> result)
    {
        if (shape.hide3D || shape.renderHeight <= 0 || shape.renderHeight <= shape.renderMinHeight) return;
        Building building = null;
        float outerSign = 0;
        void Finish()
        {
            if (building == null || building.rings.Count == 0 || building.max.x - building.min.x < .05f ||
                building.max.y - building.min.y < .05f) return;
            building.center = (building.min + building.max) * .5f;
            result.Add(building);
        }
        foreach (var path in shape.paths)
        {
            float area = 0;
            var prev = path[path.Length - 1];
            foreach (var p in path) { area += (prev.x - p.x) * (prev.y + p.y); prev = p; }
            if (Mathf.Abs(area) < .01f) continue;
            float sign = Mathf.Sign(area);
            if (outerSign == 0) outerSign = sign;
            bool outer = sign == outerSign;
            if (outer) { Finish(); building = null; }
            else if (building == null) continue;
            var ring = new List<Vector2>(path);
            for (int side = 0; side < 4 && ring.Count > 0; side++)
                ring = Clip(ring, side, shape.bounds);
            if (ring.Count < 3) continue;
            if (outer) building = new Building { code = 3101, fromOsm = true, mappedHeight=shape.renderHeight,
                minimumHeight=shape.renderMinHeight, min = ring[0], max = ring[0] };
            foreach (var p in ring)
            {
                building.min = Vector2.Min(building.min, p);
                building.max = Vector2.Max(building.max, p);
            }
            building.rings.Add(ring);
        }
        Finish();
    }
    static int Signed(ulong value) => (int)(value >> 1) ^ -(int)(value & 1);
    static List<Vector2> Clip(List<Vector2> ring, int side, int extent) =>
        Clip(ring, side, new Rect(0, 0, extent, extent));
    static List<Vector2> Clip(List<Vector2> ring, int side, Rect bounds)
    {
        float Distance(Vector2 p)
        {
            switch (side)
            {
                case 0:
                    return p.x - bounds.xMin;
                case 1:
                    return bounds.xMax - p.x;
                case 2:
                    return p.y - bounds.yMin;
                default:
                    return bounds.yMax - p.y;
            }
        }
        bool allInside = true;
        foreach (var p in ring)
            if (Distance(p) < 0)
            {
                allInside = false;
                break;
            }
        if (allInside)
            return ring;
        var result = new List<Vector2>();
        Vector2 a = ring[ring.Count - 1];
        float da = Distance(a);
        foreach (var b in ring)
        {
            float db = Distance(b);
            if ((da < 0) != (db < 0))
                result.Add(Vector2.LerpUnclamped(a, b, da / (da - db)));
            if (db >= 0)
                result.Add(b);
            a = b;
            da = db;
        }
        return result;
    }
}
