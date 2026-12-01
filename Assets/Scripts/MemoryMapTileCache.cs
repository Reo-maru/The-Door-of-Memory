using System;
using System.IO;
using System.Linq;
using UnityEngine;

// Online map tiles can be reused across visits and Editor restarts. Only the caller knows
// the format, so it stores successful responses and evicts entries that its decoder rejects.
internal sealed class MemoryMapTileCache
{
    const int MaxTileBytes = 4 * 1024 * 1024;
    const long MaxBytes = 48L * 1024 * 1024;
    const int MaxFiles = 256;
    readonly string dataset;
    public MemoryMapTileCache(string dataset) { this.dataset = dataset; }

    string TilePath(int zoom, int x, int y) => Path.Combine(Application.persistentDataPath,
        "MemoryDoorMapCache", dataset, zoom + "-" + x + "-" + y + ".tile");

    public byte[] Read(int zoom, int x, int y, out bool fresh)
    {
        fresh = false;
        var path = TilePath(zoom, x, y);
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists) return null;
            var age = DateTime.UtcNow - file.LastWriteTimeUtc;
            if (file.Length <= 0 || file.Length > MaxTileBytes || age.TotalDays > 90) return null;
            byte[] bytes = File.ReadAllBytes(path);
            fresh = age.TotalDays <= 7;
            return bytes;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    public void Remove(int zoom, int x, int y)
    {
        TryDelete(TilePath(zoom, x, y));
    }

    public void Store(int zoom, int x, int y, byte[] data)
    {
        if (data == null || data.Length == 0 || data.Length > MaxTileBytes) return;
        string path = TilePath(zoom, x, y);
        string staging = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var dir = Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(staging, data);
            if (File.Exists(path)) File.Replace(staging, path, null);
            else File.Move(staging, path);
            long size = 0;
            int count = 0;
            foreach (var tile in dir.GetFiles("*.tile").OrderByDescending(f => f.LastWriteTimeUtc))
            {
                size += tile.Length;
                if (++count > MaxFiles || size > MaxBytes) TryDelete(tile.FullName);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        finally { TryDelete(staging); }
    }

    static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
