using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

internal static class JapanGsiBuildingTiles
{
    const string Base = "https://cyberjapandata.gsi.go.jp/xyz/optimal_bvmap-v1/";
    const string Archive = Base + "optimal_bvmap-v1.pmtiles";
    const int Limit = 2 * 1024 * 1024;
    struct Entry
    {
        public long id, offset;
        public int run, length;
    }
    static Entry[] root;
    static readonly Dictionary<long, Entry[]> leaves = new Dictionary<long, Entry[]>();
    static long leafBase, tileBase;
    static bool directoryGzip, tileGzip;
    static string etag;
    static float retryAt;

    public static IEnumerator Fetch(int x, int y, Action<byte[]> result)
    {
        byte[] tile = null;
        if (Time.realtimeSinceStartup >= retryAt)
        {
            yield return Latest(TileId(x, y), value => tile = value);
            if (tile != null)
            {
                result(tile);
                yield break;
            }
        }
        string url = $"{Base}16/{x}/{y}.pbf";
        using (var request = UnityWebRequest.Get(url))
        {
            request.timeout = 4;
            yield return request.SendWebRequest();
            result(request.result == UnityWebRequest.Result.Success ? request.downloadHandler.data : null);
        }
    }

    static IEnumerator Latest(long id, Action<byte[]> result)
    {
        byte[] chunk = null;
        if (root == null)
        {
            yield return Range(0, 16384, bytes => chunk = bytes);
            if (chunk == null || !ReadHeader(chunk))
            {
                Backoff();
                yield break;
            }
        }
        var directory = root;
        for (int depth = 0; depth <= 3; depth++)
        {
            int low = 0, high = directory.Length;
            while (low < high)
            {
                int mid = (low + high) / 2;
                if (directory[mid].id <= id)
                    low = mid + 1;
                else
                    high = mid;
            }
            if (low == 0)
                yield break;
            var e = directory[low - 1];
            if (e.run != 0 && id - e.id >= e.run)
                yield break;
            long start = (e.run == 0 ? leafBase : tileBase) + e.offset;
            if (e.run == 0 && leaves.TryGetValue(start, out directory))
                continue;
            chunk = null;
            yield return Range(start, e.length, bytes => chunk = bytes);
            if (chunk == null)
            {
                Backoff();
                yield break;
            }
            try
            {
                byte[] raw = Unpack(chunk, 0, chunk.Length, e.run == 0 ? directoryGzip : tileGzip);
                if (e.run != 0)
                {
                    result(raw);
                    yield break;
                }
                directory = DecodeDirectory(raw);
                if (leaves.Count >= 16)
                    leaves.Clear();
                leaves[start] = directory;
            }
            catch (Exception)
            {
                Backoff();
                yield break;
            }
        }
    }
    static void Backoff()
    {
        // Archive replacement can invalidate cached offsets; retry with a fresh header.
        root = null;
        leaves.Clear();
        etag = null;
        retryAt = Time.realtimeSinceStartup + 60;
    }
    static bool ReadHeader(byte[] bytes)
    {
        try
        {
            if (bytes.Length < 127 || Encoding.ASCII.GetString(bytes, 0, 7) != "PMTiles" || bytes[7] != 3 ||
                bytes[97] < 1 || bytes[97] > 2 || bytes[98] < 1 || bytes[98] > 2 || bytes[99] != 1 || bytes[101] < 16)
                return false;
            int offset = checked((int)BitConverter.ToInt64(bytes, 8)),
                len = checked((int)BitConverter.ToInt64(bytes, 16));
            leafBase = BitConverter.ToInt64(bytes, 40);
            tileBase = BitConverter.ToInt64(bytes, 56);
            directoryGzip = bytes[97] == 2;
            tileGzip = bytes[98] == 2;
            root = DecodeDirectory(Unpack(bytes, offset, len, directoryGzip));
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
    static IEnumerator Range(long start, int length, Action<byte[]> done)
    {
        if (start < 0 || length < 1 || length > Limit)
            yield break;
        using (var req = UnityWebRequest.Get(Archive))
        {
            req.SetRequestHeader("Range", $"bytes={start}-{start+length-1}");
            req.timeout = 5;
            var op = req.SendWebRequest();
            while (!op.isDone)
            {
                if (req.downloadedBytes > (ulong)length + 8192)
                {
                    req.Abort();
                    yield break;
                }
                yield return null;
            }
            if (req.result != UnityWebRequest.Result.Success || req.responseCode != 206)
                yield break;
            var tag = req.GetResponseHeader("ETag");
            if (start > 0 && etag != null && tag != null && tag != etag)
                yield break;
            if (start == 0)
                etag = tag;
            byte[] data = req.downloadHandler.data;
            if (data.Length == length)
                done(data);
        }
    }
    static byte[] Unpack(byte[] bytes, int offset, int length, bool gzip)
    {
        using (var raw = new MemoryStream(bytes, offset, length)) using (var output = new MemoryStream())
        {
            if (!gzip)
            {
                raw.CopyTo(output);
                return output.ToArray();
            }
            using (var zip = new GZipStream(raw, CompressionMode.Decompress))
            {
                byte[] buffer = new byte[8192];
                int count;
                while ((count = zip.Read(buffer, 0, buffer.Length)) != 0)
                {
                    if (output.Length + count > Limit * 4L)
                        throw new InvalidDataException();
                    output.Write(buffer, 0, count);
                }
                return output.ToArray();
            }
        }
    }
    static Entry[] DecodeDirectory(byte[] bytes)
    {
        int at = 0;
        long Number()
        {
            long v = 0;
            for (int i = 0; i < 63; i += 7)
            {
                byte b = bytes[at++];
                v |= (long)(b & 127) << i;
                if (b < 128)
                    return v;
            }
            throw new InvalidDataException();
        }
        int count = checked((int)Number());
        if (count < 1 || count > bytes.Length / 4)
            throw new InvalidDataException();
        var entries = new Entry[count];
        long id = 0;
        for (int i = 0; i < count; i++)
            entries[i].id = id = checked(id + Number());
        for (int i = 0; i < count; i++)
            entries[i].run = checked((int)Number());
        for (int i = 0; i < count; i++)
            entries[i].length = checked((int)Number());
        long end = 0;
        for (int i = 0; i < count; i++)
        {
            long position = Number();
            entries[i].offset = position == 0 && i > 0 ? end : position - 1;
            end = checked(entries[i].offset + entries[i].length);
        }
        return entries;
    }
    // PMTiles v3 Hilbert tile ID at zoom 16.
    static long TileId(int x, int y)
    {
        long distance = ((1L << 32) - 1) / 3;
        for (int s = 1 << 15; s > 0; s >>= 1)
        {
            int rx = (x & s) == 0 ? 0 : 1, ry = (y & s) == 0 ? 0 : 1;
            distance += (long)s * s * ((3 * rx) ^ ry);
            if (ry != 0)
                continue;
            if (rx != 0)
            {
                x = s - 1 - x;
                y = s - 1 - y;
            }
            int swap = x;
            x = y;
            y = swap;
        }
        return distance;
    }
}
