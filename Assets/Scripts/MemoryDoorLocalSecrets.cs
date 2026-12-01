using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using CesiumForUnity;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;

/// <summary>未追跡のローカル設定から鍵を読む。SceneやCesiumの共有assetには書き戻さない。</summary>
public static class MemoryDoorLocalSecrets
{
    public const string FileName = "MemoryDoorSecrets.local.json";
    public const string GoogleEnvironmentVariable = "MEMORY_DOOR_GOOGLE_API_KEY";
    public const string CesiumEnvironmentVariable = "CESIUM_ION_ACCESS_TOKEN";
    public const string GoogleTilesEnvironmentVariable = "MEMORY_DOOR_GOOGLE_TILES_API_KEY";
    public const string GoogleStreetViewEnvironmentVariable = "MEMORY_DOOR_GOOGLE_STREETVIEW_API_KEY";
    public const string GoogleSpeechEnvironmentVariable = "MEMORY_DOOR_GOOGLE_SPEECH_API_KEY";

    [Serializable]
    public sealed class Credential
    {
        public string assetPath;
        public string objectId;
        public string hierarchy;
        public string componentType;
        public string property;
        public string value;
        public string serverUrl;
        public string apiUrl;
    }

    [Serializable]
    public sealed class Settings
    {
        public int version = 1;
        public string googlePlacesApiKey = "";
        public string googleTilesApiKey = "";
        public string googleStreetViewApiKey = "";
        public string googleSpeechApiKey = "";
        public string cesiumIonAccessToken = "";
        public List<Credential> credentials = new List<Credential>();
    }

    private static Settings settings;
    private static bool loaded;
    private static bool loading;
    private static int runGeneration;
    private static MemoryDoorLocalSecretsLoader loader;
    private static readonly Dictionary<CesiumIonServer, CesiumIonServer> runtimeServers =
        new Dictionary<CesiumIonServer, CesiumIonServer>();

    public static string StreamingFilePath => Path.Combine(Application.streamingAssetsPath, FileName);
    public static string PersistentFilePath => Path.Combine(Application.persistentDataPath, FileName);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void BeginRun()
    {
        runGeneration++;
        if (loader != null) UnityEngine.Object.Destroy(loader.gameObject);
        foreach (var server in runtimeServers.Values)
            DestroyRuntimeServer(server);
        settings = null; loaded = loading = false;
        runtimeServers.Clear();
        CesiumIonServer.serverForNewObjects = null;
        SceneManager.sceneLoaded -= SceneLoaded;
        SceneManager.sceneLoaded += SceneLoaded;
        TryReadLocalFile();
        if (loaded) ApplyLoadedScenes();
        var host = new GameObject("Memory Door Local Settings") { hideFlags = HideFlags.HideInHierarchy };
        UnityEngine.Object.DontDestroyOnLoad(host);
        loader = host.AddComponent<MemoryDoorLocalSecretsLoader>();
        loader.Initialize(runGeneration);
    }

    private static void TryReadLocalFile()
    {
        if (loaded) return;
        foreach (var path in new[] { PersistentFilePath, StreamingFilePath })
        {
            // Android StreamingAssets are inside an APK; EnsureLoaded uses UnityWebRequest there.
            if (path.Contains("://") || path.StartsWith("jar:", StringComparison.Ordinal)) continue;
            try
            {
                if (!File.Exists(path)) continue;
                ReadSettings(File.ReadAllText(path));
                return;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is ArgumentException)
            {
                Debug.LogWarning("[MemoryDoorSettings] ローカルAPI設定を読めません。JSONの形式とファイルのアクセス権を確認してください。");
            }
        }
        if (!StreamingFilePath.Contains("://") && !StreamingFilePath.StartsWith("jar:", StringComparison.Ordinal))
        { settings = new Settings(); loaded = true; }
    }

    private static void ReadSettings(string json)
    {
        settings = JsonUtility.FromJson<Settings>(json) ?? new Settings();
        if (settings.credentials == null) settings.credentials = new List<Credential>();
        loaded = true;
    }

    public static IEnumerator EnsureLoaded()
    {
        TryReadLocalFile();
        if (loaded) yield break;
        if (loading)
        {
            while (loading) yield return null;
            yield break;
        }
        loading = true;
        try
        {
            using (var request = UnityWebRequest.Get(StreamingFilePath))
            {
                request.timeout = 10;
                yield return request.SendWebRequest();
                if (request.result == UnityWebRequest.Result.Success)
                {
                    try { ReadSettings(request.downloadHandler.text); }
                    catch (ArgumentException)
                    { Debug.LogWarning("[MemoryDoorSettings] ローカルAPI設定のJSON形式を確認してください。"); }
                }
            }
        }
        finally
        {
            if (!loaded) { settings = new Settings(); loaded = true; }
            loading = false;
            ApplyLoadedScenes();
        }
    }

    public static string GoogleApiKeyFor(Component owner, string serializedValue)
    {
        var environment = GoogleEnvironmentFor(owner);
        if (!string.IsNullOrWhiteSpace(environment)) return environment.Trim();
        if (!string.IsNullOrWhiteSpace(serializedValue)) return serializedValue.Trim();
        TryReadLocalFile();
        var exact = ComponentCredential(owner, "apiKey");
        string fallback = owner is GoogleStreetViewLoader ? settings?.googleStreetViewApiKey :
            owner is VoicePlaceRecognizer ? settings?.googleSpeechApiKey : settings?.googlePlacesApiKey;
        return (!string.IsNullOrEmpty(exact) ? exact : fallback ?? "").Trim();
    }

    public static string GoogleEnvironmentFor(Component owner)
    {
        string variable = owner is GoogleStreetViewLoader ? GoogleStreetViewEnvironmentVariable :
            owner is VoicePlaceRecognizer ? GoogleSpeechEnvironmentVariable :
            owner is Cesium3DTileset ? GoogleTilesEnvironmentVariable : GoogleEnvironmentVariable;
        string value = Environment.GetEnvironmentVariable(variable);
        return !string.IsNullOrWhiteSpace(value) ? value : Environment.GetEnvironmentVariable(GoogleEnvironmentVariable);
    }

    public static bool IsGoogleTilesUrl(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        uri.Host.Equals("tile.googleapis.com", StringComparison.OrdinalIgnoreCase);

    public static string GoogleTilesKey(string url)
    {
        if (!IsGoogleTilesUrl(url)) return "";
        var uri = new Uri(url);
        foreach (string item in uri.Query.TrimStart('?').Split('&'))
        {
            int separator = item.IndexOf('=');
            if (separator < 0 || !Uri.UnescapeDataString(item.Substring(0, separator)).Equals("key", StringComparison.OrdinalIgnoreCase)) continue;
            return Uri.UnescapeDataString(item.Substring(separator + 1));
        }
        return "";
    }

    public static string WithoutGoogleTilesKey(string url)
    {
        if (!IsGoogleTilesUrl(url)) return url;
        var uri = new UriBuilder(url);
        var kept = new List<string>();
        foreach (string item in uri.Query.TrimStart('?').Split('&'))
        {
            if (string.IsNullOrEmpty(item)) continue;
            int separator = item.IndexOf('=');
            string name = separator < 0 ? item : item.Substring(0, separator);
            if (!Uri.UnescapeDataString(name).Equals("key", StringComparison.OrdinalIgnoreCase)) kept.Add(item);
        }
        uri.Query = string.Join("&", kept);
        return uri.Uri.AbsoluteUri;
    }

    public static string GoogleTilesUrlFor(Cesium3DTileset tileset)
    {
        string url = tileset.url;
        if (!IsGoogleTilesUrl(url)) return url;
        TryReadLocalFile();
        string key = GoogleEnvironmentFor(tileset);
        if (string.IsNullOrWhiteSpace(key)) key = GoogleTilesKey(url);
        if (string.IsNullOrWhiteSpace(key)) key = GoogleTilesKey(ComponentCredential(tileset, "_url"));
        if (string.IsNullOrWhiteSpace(key)) key = settings?.googleTilesApiKey;
        if (string.IsNullOrWhiteSpace(key)) return WithoutGoogleTilesKey(url);
        var result = new UriBuilder(WithoutGoogleTilesKey(url));
        string query = result.Query.TrimStart('?');
        result.Query = (query.Length == 0 ? "" : query + "&") + "key=" + Uri.EscapeDataString(key.Trim());
        return result.Uri.AbsoluteUri;
    }

    private static string ComponentCredential(Component owner, string property)
    {
        if (owner == null || settings?.credentials == null) return "";
        string path = owner.gameObject.scene.path, hierarchy = Hierarchy(owner.transform);
        foreach (var item in settings.credentials)
            if (item != null && item.assetPath == path && item.hierarchy == hierarchy &&
                item.componentType == owner.GetType().FullName && item.property == property)
                return item.value ?? "";
        return "";
    }

    public static string Hierarchy(Transform transform)
    {
        var parts = new Stack<string>();
        for (var current = transform; current != null; current = current.parent)
            parts.Push(current.name + "[" + current.GetSiblingIndex() + "]");
        return string.Join("/", parts);
    }

    private static CesiumIonServer RuntimeServer(CesiumIonServer original)
    {
        if (original == null) return null;
        if (runtimeServers.TryGetValue(original, out var existing)) return existing;
        // Objects already assigned a runtime copy need no second copy.
        if (runtimeServers.ContainsValue(original)) return original;
        string token = Environment.GetEnvironmentVariable(CesiumEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(token))
        {
            token = original.defaultIonAccessToken;
            if (string.IsNullOrWhiteSpace(token) && settings?.credentials != null)
                foreach (var item in settings.credentials)
                    if (item != null && item.property == "defaultIonAccessToken" &&
                        item.serverUrl == original.serverUrl && item.apiUrl == original.apiUrl &&
                        !string.IsNullOrWhiteSpace(item.value)) { token = item.value; break; }
            if (string.IsNullOrWhiteSpace(token) && original.serverUrl == "https://ion.cesium.com")
                token = settings?.cesiumIonAccessToken;
        }
        if (string.IsNullOrWhiteSpace(token)) return original;
        var clone = UnityEngine.Object.Instantiate(original);
        clone.name = original.name + " (Local Runtime)";
        clone.hideFlags = HideFlags.DontSave;
        clone.defaultIonAccessToken = token.Trim();
        clone.defaultIonAccessTokenId = "";
        runtimeServers.Add(original, clone);
        return clone;
    }

    private static void SceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (loaded) ApplyScene(scene);
    }

    internal static void EndRun(int generation)
    {
        if (generation != runGeneration) return;
        SceneManager.sceneLoaded -= SceneLoaded;
        CesiumIonServer.serverForNewObjects = null;
        foreach (var server in runtimeServers.Values)
            DestroyRuntimeServer(server);
        runtimeServers.Clear();
        settings = null; loaded = loading = false;
        loader = null;
    }

    private static void DestroyRuntimeServer(CesiumIonServer server)
    {
        if (server == null) return;
        if (Application.isPlaying) UnityEngine.Object.Destroy(server);
        else UnityEngine.Object.DestroyImmediate(server);
    }

    /// <summary>Sceneの早期Awakeから呼ぶ。設定がAPK内で非同期読込中ならfalseを返す。</summary>
    public static bool PrepareScene(Scene scene)
    {
        TryReadLocalFile();
        if (!loaded) return false;
        ApplyScene(scene);
        return true;
    }

    private static void ApplyLoadedScenes()
    {
        if (!Application.isPlaying || !loaded) return;
        // This setter changes only a static runtime reference, never a serialized asset.
        CesiumIonServer.serverForNewObjects = RuntimeServer(CesiumIonServer.defaultServer);
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            if (scene.isLoaded) ApplyScene(scene);
        }
    }

    private static void ApplyScene(Scene scene)
    {
        if (!scene.IsValid()) return;
        foreach (var root in scene.GetRootGameObjects())
        {
            foreach (var tileset in root.GetComponentsInChildren<Cesium3DTileset>(true))
            {
                string url = GoogleTilesUrlFor(tileset);
                if (url != tileset.url) tileset.url = url;
                var server = RuntimeServer(tileset.ionServer);
                if (server != null && server != tileset.ionServer) tileset.ionServer = server;
                var token = ComponentCredential(tileset, "_ionAccessToken");
                if (string.IsNullOrEmpty(tileset.ionAccessToken) && !string.IsNullOrEmpty(token)) tileset.ionAccessToken = token;
            }
            foreach (var overlay in root.GetComponentsInChildren<CesiumIonRasterOverlay>(true))
            {
                var server = RuntimeServer(overlay.ionServer);
                if (server != null && server != overlay.ionServer) overlay.ionServer = server;
                var token = ComponentCredential(overlay, "_ionAccessToken");
                if (string.IsNullOrEmpty(overlay.ionAccessToken) && !string.IsNullOrEmpty(token)) overlay.ionAccessToken = token;
            }
            foreach (var overlay in root.GetComponentsInChildren<CesiumGeoJsonDocumentRasterOverlay>(true))
            {
                var server = RuntimeServer(overlay.ionServer);
                if (server != null && server != overlay.ionServer) overlay.ionServer = server;
                var token = ComponentCredential(overlay, "_ionAccessToken");
                if (string.IsNullOrEmpty(overlay.ionAccessToken) && !string.IsNullOrEmpty(token)) overlay.ionAccessToken = token;
            }
        }
    }
}

internal sealed class MemoryDoorLocalSecretsLoader : MonoBehaviour
{
    private int generation;
    internal void Initialize(int value) => generation = value;
    private IEnumerator Start()
    {
        yield return MemoryDoorLocalSecrets.EnsureLoaded();
    }
    private void OnDestroy() => MemoryDoorLocalSecrets.EndRun(generation);
}
