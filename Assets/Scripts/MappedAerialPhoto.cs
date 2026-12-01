using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Networking;

// A ground photograph is anchored in metres, independently of the Cesium terrain mesh's current LOD.
public sealed class MappedAerialPhoto : MonoBehaviour
{
    const int Side = 4, TileSize = 256;
    static readonly MemoryMapTileCache BaseCache = new MemoryMapTileCache("gsi-seamlessphoto");
    static readonly MemoryMapTileCache DetailCache = new MemoryMapTileCache("plateau-ortho-2023");
    PhotoPatch ground, detail;

    public int LoadedTiles => ground?.Count ?? 0;
    public int DetailLoadedTiles => detail?.Count ?? 0;

    sealed class PhotoPatch
    {
        public readonly int Zoom, FirstX, FirstY;
        public readonly Queue<Vector2Int> Tiles;
        public readonly bool Detailed;
        public readonly MemoryMapTileCache Cache;
        readonly int photo, worldToUv, enabled;
        readonly Matrix4x4 uv;
        Matrix4x4 previous;
        Texture2D atlas;
        float nextUpload;
        bool dirty, published;
        public int Count;

        public PhotoPatch(double lon, double lat, bool detailed)
        {
            Detailed = detailed;
            Zoom = detailed ? 19 : 18;
            Cache = detailed ? DetailCache : BaseCache;
            photo = Shader.PropertyToID(detailed ? "_MemoryDetailPhoto" : "_MemoryNearPhoto");
            worldToUv = Shader.PropertyToID(detailed ? "_MemoryWorldToDetailPhotoUV" : "_MemoryWorldToPhotoUV");
            enabled = Shader.PropertyToID(detailed ? "_MemoryDetailPhotoEnabled" : "_MemoryPhotoEnabled");
            int n = 1 << Zoom;
            double rad = lat * Math.PI / 180;
            double x = (lon + 180) / 360 * n;
            double y = (.5 - Math.Log(Math.Tan(Math.PI / 4 + rad / 2)) / (2 * Math.PI)) * n;
            FirstX = (int)Math.Round(x) - Side / 2;
            FirstY = (int)Math.Round(y) - Side / 2;
            float width = (float)(Side * 40075016.68558 * Math.Cos(rad) / n);
            uv = Matrix4x4.TRS(new Vector3((float)(x - FirstX) / Side, 0, (float)(FirstY + Side - y) / Side),
                Quaternion.identity, new Vector3(1 / width, 1, 1 / width));
            var order = new List<Vector2Int>(Side * Side);
            for (int j = FirstY; j < FirstY + Side; j++)
                for (int i = FirstX; i < FirstX + Side; i++) order.Add(new Vector2Int(i, j));
            double Distance(Vector2Int t) => (t.x + .5 - x) * (t.x + .5 - x) + (t.y + .5 - y) * (t.y + .5 - y);
            order.Sort((a, b) => Distance(a).CompareTo(Distance(b)));
            Tiles = new Queue<Vector2Int>(order);
        }

        public bool Place(Vector2Int tile, byte[] bytes)
        {
            if (bytes == null || bytes.Length < 8) return false;
            if (Detailed ? !(bytes[0] == 137 && bytes[1] == 80 && bytes[2] == 78 && bytes[3] == 71)
                         : !(bytes[0] == 255 && bytes[1] == 216)) return false;
            var image = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!ImageConversion.LoadImage(image, bytes) || image.width != TileSize || image.height != TileSize)
                    return false;
                var pixels = image.GetPixels32();
                if (Detailed && !Array.Exists(pixels, pixel => pixel.a > 0)) return false;
                if (!atlas)
                {
                    int size = Side * TileSize;
                    atlas = new Texture2D(size, size, TextureFormat.RGBA32, true) {
                        name = Detailed ? "PLATEAU-Ortho・高精細航空写真" : "国土地理院・到着地点の航空写真",
                        wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 8
                    };
                    atlas.SetPixels32(new Color32[size * size]);
                }
                atlas.SetPixels32((tile.x - FirstX) * TileSize, (FirstY + Side - 1 - tile.y) * TileSize, TileSize, TileSize, pixels);
                dirty = true;
                return true;
            }
            finally { Destroy(image); }
        }

        public void Publish(Matrix4x4 frame)
        {
            if (dirty && Time.unscaledTime >= nextUpload)
            {
                atlas.Apply(true, false);
                dirty = false;
                nextUpload = Time.unscaledTime + .35f;
            }
            if (!atlas || (!published && dirty)) return;
            if (!published || frame != previous)
            {
                Shader.SetGlobalTexture(photo, atlas);
                Shader.SetGlobalMatrix(worldToUv, uv * frame);
                Shader.SetGlobalFloat(enabled, 1);
                previous = frame;
                published = true;
            }
        }

        public void Hide()
        {
            if (published) Shader.SetGlobalFloat(enabled, 0);
            published = false;
        }

        public void Release() { if (atlas) Destroy(atlas); }
    }

    internal void Load(double lon, double lat)
    {
        ground = new PhotoPatch(lon, lat, false);
        detail = new PhotoPatch(lon, lat, true);
        for (int i = 0; i < 3; i++) StartCoroutine(FetchRemaining(ground, true));
        StartCoroutine(FetchDetail());
    }

    IEnumerator FetchDetail()
    {
        // This layer only covers selected municipalities. Probe once at the arrival point.
        // A missing tile or a failed connection never delays the national imagery.
        yield return FetchTile(detail, detail.Tiles.Dequeue(), true);
        bool online = detail.Count > 0;
        if (online) StartCoroutine(FetchRemaining(detail, true));
        yield return FetchRemaining(detail, online);
    }

    IEnumerator FetchRemaining(PhotoPatch patch, bool online)
    {
        while (patch.Tiles.Count > 0)
            yield return FetchTile(patch, patch.Tiles.Dequeue(), online);
    }

    IEnumerator FetchTile(PhotoPatch patch, Vector2Int tile, bool online)
    {
        var cached = patch.Cache.Read(patch.Zoom, tile.x, tile.y, out bool fresh);
        bool placed = cached != null && patch.Place(tile, cached);
        if (cached != null && !placed) patch.Cache.Remove(patch.Zoom, tile.x, tile.y);
        if (online && (!placed || !fresh))
        {
            string path = $"{patch.Zoom}/{tile.x}/{tile.y}";
            string url = patch.Detailed
                ? "https://tile.plateauview.mlit.go.jp/tiles/plateau-ortho-2023/" + path + ".png"
                : "https://cyberjapandata.gsi.go.jp/xyz/seamlessphoto/" + path + ".jpg";
            using (var request = UnityWebRequest.Get(url))
            {
                request.timeout = 5;
                yield return request.SendWebRequest();
                if (request.result == UnityWebRequest.Result.Success && patch.Place(tile, request.downloadHandler.data))
                {
                    patch.Cache.Store(patch.Zoom, tile.x, tile.y, request.downloadHandler.data);
                    placed = true;
                }
            }
        }
        if (placed) patch.Count++;
        yield return null;
    }

    void LateUpdate()
    {
        var frame = transform.worldToLocalMatrix;
        ground?.Publish(frame);
        detail?.Publish(frame);
    }

    void OnDisable() { ground?.Hide(); detail?.Hide(); }
    void OnDestroy() { ground?.Release(); detail?.Release(); }
}
