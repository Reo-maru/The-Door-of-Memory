using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CesiumForUnity;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>鍵を退避してから、UnityのシリアライズAPIだけで共有用Scene/assetを保存する。</summary>
public static class MemoryDoorSecretsMigration
{
    private const string BackupRoot = "Outputs/Repair_2026-12-01/Before/SecretsMigration";
    private static readonly string[] SceneProperties = { "apiKey", "_ionAccessToken", "_url" };

    [MenuItem("Tools/Memory Demo/Project/Move API Keys To Local Settings")]
    public static void Migrate()
    {
        Guard();
        var setup = EditorSceneManager.GetSceneManagerSetup();
        var settings = ReadExistingSettings();
        var found = new List<MemoryDoorLocalSecrets.Credential>();
        string[] scenes = AssetDatabase.FindAssets("t:Scene", new[] { "Assets" })
            .Select(AssetDatabase.GUIDToAssetPath).ToArray();
        var changedScenes = new HashSet<string>();
        string[] servers = AssetDatabase.FindAssets("t:CesiumIonServer", new[] { "Assets" })
            .Select(AssetDatabase.GUIDToAssetPath).ToArray();
        string[] legacy = AssetDatabase.FindAssets("t:CesiumRuntimeSettings", new[] { "Assets" })
            .Select(AssetDatabase.GUIDToAssetPath).ToArray();
        try
        {
            // First collect every value. No scene/asset is changed before the JSON is written and verified.
            foreach (string path in scenes) VisitScene(path, (scene, components) =>
            {
                int before = found.Count;
                foreach (var component in components) Collect(component, path, found);
                foreach (var tileset in components.OfType<Cesium3DTileset>())
                    if (NeedsIonAuthentication(tileset) && tileset.updateInEditor)
                        found.Add(new MemoryDoorLocalSecrets.Credential {
                            assetPath = path, objectId = GlobalObjectId.GetGlobalObjectIdSlow(tileset).ToString(),
                            hierarchy = MemoryDoorLocalSecrets.Hierarchy(tileset.transform), componentType = tileset.GetType().FullName,
                            property = "_updateInEditor", value = "true"
                        });
                if (found.Count > before || NeedsEarlyBinder(scene, components)) changedScenes.Add(path);
            });
            foreach (string path in servers.Concat(legacy))
                Collect(AssetDatabase.LoadMainAssetAtPath(path), path, found);
            if (found.Count == 0 && changedScenes.Count == 0)
            {
                Validate();
                Debug.Log("[MemoryDoorSecrets] No serialized credentials to migrate.");
                return;
            }
            foreach (var item in found)
            {
                settings.credentials.RemoveAll(old => old != null && old.assetPath == item.assetPath &&
                    old.objectId == item.objectId && old.property == item.property);
                settings.credentials.Add(item);
                if (item.property == "apiKey" && item.componentType == typeof(PlaceSearchMover).FullName &&
                    (string.IsNullOrEmpty(settings.googlePlacesApiKey) ||
                    item.assetPath == "Assets/Scenes/demo2.unity")) settings.googlePlacesApiKey = item.value;
                if (item.property == "apiKey" && item.componentType == typeof(GoogleStreetViewLoader).FullName)
                    settings.googleStreetViewApiKey = item.value;
                if (item.property == "apiKey" && item.componentType == typeof(VoicePlaceRecognizer).FullName)
                    settings.googleSpeechApiKey = item.value;
                if (item.property == "_url" && (string.IsNullOrEmpty(settings.googleTilesApiKey) ||
                    item.assetPath == "Assets/Scenes/MemoryWorld.unity" || item.assetPath == "Assets/Scenes/demo2.unity"))
                    settings.googleTilesApiKey = MemoryDoorLocalSecrets.GoogleTilesKey(item.value);
                if (item.property == "defaultIonAccessToken" && item.serverUrl == "https://ion.cesium.com")
                    settings.cesiumIonAccessToken = item.value;
            }
            foreach (string path in found.Select(x => x.assetPath).Concat(changedScenes).Distinct()) Backup(path);
            SaveLocalSettings(settings, found);
            foreach (string path in changedScenes) VisitScene(path, (scene, components) =>
            {
                bool changed = false;
                foreach (var component in components) changed |= Clear(component);
                foreach (var tileset in components.OfType<Cesium3DTileset>())
                    if (NeedsIonAuthentication(tileset) && tileset.updateInEditor)
                    {
                        var serialized = new SerializedObject(tileset);
                        serialized.FindProperty("_updateInEditor").boolValue = false;
                        serialized.ApplyModifiedPropertiesWithoutUndo();
                        changed = true;
                    }
                if (NeedsEarlyBinder(scene, components))
                {
                    var binder = new GameObject("Memory Door Local Credentials");
                    SceneManager.MoveGameObjectToScene(binder, scene);
                    binder.AddComponent<MemoryDoorSceneCredentials>();
                    changed = true;
                }
                if (changed)
                {
                    EditorSceneManager.MarkSceneDirty(scene);
                    if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Sceneを保存できません: " + path);
                }
            });
            foreach (string path in servers.Concat(legacy)) Clear(AssetDatabase.LoadMainAssetAtPath(path));
            AssetDatabase.SaveAssets();
            Validate();
            Debug.Log("[MemoryDoorSecrets] PASS: " + found.Count(x => x.property != "_updateInEditor") + " credential fields moved to local settings. " +
                "Scene/assets are sanitized; backup saved. Secret values were not logged.");
        }
        finally { EditorSceneManager.RestoreSceneManagerSetup(setup); }
    }

    private static bool NeedsEarlyBinder(Scene scene, Component[] components) =>
        components.Any(x => x is Cesium3DTileset || x is CesiumIonRasterOverlay || x is CesiumGeoJsonDocumentRasterOverlay) &&
        !scene.GetRootGameObjects().Any(x => x.GetComponentInChildren<MemoryDoorSceneCredentials>(true) != null);

    private static bool NeedsIonAuthentication(Cesium3DTileset tileset) =>
        tileset.tilesetSource == CesiumDataSource.FromCesiumIon || MemoryDoorLocalSecrets.IsGoogleTilesUrl(tileset.url) ||
        tileset.GetComponentsInChildren<CesiumIonRasterOverlay>(true).Any(x => x.enabled) ||
        tileset.GetComponentsInChildren<CesiumGeoJsonDocumentRasterOverlay>(true)
            .Any(x => x.enabled && x.source == CesiumGeoJsonDocumentRasterOverlaySource.FromCesiumIon);

    [MenuItem("Tools/Memory Demo/Project/Verify Local API Settings In Play")]
    public static void VerifyInPlay()
    {
        if (!EditorApplication.isPlaying) throw new InvalidOperationException("Play開始後に実行してください。");
        var local = ReadExistingSettings();
        if (File.Exists(MemoryDoorLocalSecrets.PersistentFilePath))
            local = JsonUtility.FromJson<MemoryDoorLocalSecrets.Settings>(File.ReadAllText(MemoryDoorLocalSecrets.PersistentFilePath)) ?? new MemoryDoorLocalSecrets.Settings();
        int google = 0, cesium = 0, googleTiles = 0;
        var googleOwners = UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include)
            .Where(x => x is PlaceSearchMover || x is GoogleStreetViewLoader || x is VoicePlaceRecognizer);
        foreach (var mover in googleOwners)
        {
            if (!mover.gameObject.scene.IsValid()) continue;
            string expected = MemoryDoorLocalSecrets.GoogleEnvironmentFor(mover);
            if (string.IsNullOrWhiteSpace(expected))
            {
                string fallback = mover is GoogleStreetViewLoader ? local.googleStreetViewApiKey :
                    mover is VoicePlaceRecognizer ? local.googleSpeechApiKey : local.googlePlacesApiKey;
                expected = local.credentials?.FirstOrDefault(x => x != null && x.assetPath == mover.gameObject.scene.path &&
                    x.hierarchy == MemoryDoorLocalSecrets.Hierarchy(mover.transform) && x.componentType == mover.GetType().FullName &&
                    x.property == "apiKey")?.value ?? fallback;
            }
            string serialized = new SerializedObject(mover).FindProperty("apiKey").stringValue;
            if (!string.IsNullOrEmpty(serialized)) throw new InvalidOperationException("SceneのGoogleキー欄が空になっていません。");
            if (MemoryDoorLocalSecrets.GoogleApiKeyFor(mover, "") != (expected ?? "").Trim())
                throw new InvalidOperationException("Googleローカルキーの解決が元の値と一致しません。");
            if (!string.IsNullOrWhiteSpace(expected)) google++;
        }
        foreach (var tileset in UnityEngine.Object.FindObjectsByType<Cesium3DTileset>(FindObjectsInactive.Include))
        {
            if (!tileset.gameObject.scene.IsValid()) continue;
            if (MemoryDoorLocalSecrets.IsGoogleTilesUrl(tileset.url))
            {
                string expectedTiles = MemoryDoorLocalSecrets.GoogleEnvironmentFor(tileset);
                if (string.IsNullOrWhiteSpace(expectedTiles))
                {
                    string original = local.credentials?.FirstOrDefault(x => x != null && x.assetPath == tileset.gameObject.scene.path &&
                        x.hierarchy == MemoryDoorLocalSecrets.Hierarchy(tileset.transform) && x.property == "_url")?.value;
                    expectedTiles = MemoryDoorLocalSecrets.GoogleTilesKey(original);
                    if (string.IsNullOrWhiteSpace(expectedTiles)) expectedTiles = local.googleTilesApiKey;
                }
                if (MemoryDoorLocalSecrets.GoogleTilesKey(tileset.url) != (expectedTiles ?? "").Trim())
                    throw new InvalidOperationException("Google Tilesのローカルキーがruntime URLに接続されていません。");
                if (!string.IsNullOrWhiteSpace(expectedTiles)) googleTiles++;
            }
            var server = tileset.ionServer;
            string expected = Environment.GetEnvironmentVariable(MemoryDoorLocalSecrets.CesiumEnvironmentVariable);
            if (string.IsNullOrWhiteSpace(expected))
                expected = local.credentials?.FirstOrDefault(x => x != null && x.property == "defaultIonAccessToken" &&
                    x.serverUrl == server.serverUrl && x.apiUrl == server.apiUrl)?.value ?? local.cesiumIonAccessToken;
            if (string.IsNullOrWhiteSpace(expected)) continue;
            if (EditorUtility.IsPersistent(server) || server.defaultIonAccessToken != expected.Trim())
                throw new InvalidOperationException("Cesiumのローカルキーが一時serverに接続されていません。");
            cesium++;
        }
        foreach (string path in AssetDatabase.FindAssets("t:CesiumIonServer", new[] { "Assets" }).Select(AssetDatabase.GUIDToAssetPath))
        {
            var original = AssetDatabase.LoadAssetAtPath<CesiumIonServer>(path);
            if (!string.IsNullOrEmpty(original.defaultIonAccessToken) || !string.IsNullOrEmpty(original.defaultIonAccessTokenId))
                throw new InvalidOperationException("Cesiumの共有assetにキーが書き戻されています。");
        }
        int hosts = UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include)
            .Count(x => x != null && x.GetType().Name == "MemoryDoorLocalSecretsLoader");
        if (hosts != 1) throw new InvalidOperationException("ローカル設定の常駐ホスト数が不正です: " + hosts);
        Debug.Log("[MemoryDoorSecrets] PLAY PASS: Google keys resolved=" + google + ", Google Tiles URLs=" + googleTiles + ", Cesium runtime servers=" + cesium +
            ", hosts=" + hosts + ". Original assets remain blank; values were not logged.");
    }

    [MenuItem("Tools/Memory Demo/Project/Validate Local API Settings")]
    public static void Validate()
    {
        Guard();
        var setup = EditorSceneManager.GetSceneManagerSetup();
        var remaining = new List<MemoryDoorLocalSecrets.Credential>();
        try
        {
            foreach (string path in AssetDatabase.FindAssets("t:Scene", new[] { "Assets" })
                .Select(AssetDatabase.GUIDToAssetPath).Where(HasSerializedSceneSecret))
                VisitScene(path, (scene, components) =>
                {
                    foreach (var component in components) Collect(component, path, remaining);
                });
            foreach (string path in AssetDatabase.FindAssets("t:CesiumIonServer", new[] { "Assets" })
                .Concat(AssetDatabase.FindAssets("t:CesiumRuntimeSettings", new[] { "Assets" }))
                .Select(AssetDatabase.GUIDToAssetPath)) Collect(AssetDatabase.LoadMainAssetAtPath(path), path, remaining);
            if (remaining.Count != 0)
                throw new InvalidOperationException("共有Scene/assetにAPI設定が残っています。件数: " + remaining.Count);
            if (File.Exists(MemoryDoorLocalSecrets.StreamingFilePath))
            {
                var settings = ReadExistingSettings();
                if (settings.version != 1) throw new InvalidOperationException("ローカルAPI設定のversionを確認してください。");
            }
            Debug.Log("[MemoryDoorSecrets] PASS: no credential values remain in serialized scene/server fields.");
        }
        finally { EditorSceneManager.RestoreSceneManagerSetup(setup); }
    }

    private static void Guard()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || PrefabStageUtility.GetCurrentPrefabStage() != null)
            throw new InvalidOperationException("PlayとPrefab Modeを終了してから実行してください。");
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            if (scene.isDirty || string.IsNullOrEmpty(scene.path))
                throw new InvalidOperationException("開いているSceneを保存してから実行してください。未保存の変更は処理しません。");
        }
    }

    private static void VisitScene(string path, Action<Scene, Component[]> visit)
    {
        var scene = SceneManager.GetSceneByPath(path);
        bool opened = !scene.IsValid() || !scene.isLoaded;
        if (opened) scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
        try
        {
            var components = scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<Component>(true))
                .Where(IsCredentialOwner).ToArray();
            visit(scene, components);
        }
        finally { if (opened && scene.IsValid()) EditorSceneManager.CloseScene(scene, true); }
    }

    private static bool IsCredentialOwner(Component component) => component is PlaceSearchMover ||
        component is GoogleStreetViewLoader || component is VoicePlaceRecognizer ||
        component is Cesium3DTileset || component is CesiumIonRasterOverlay || component is CesiumGeoJsonDocumentRasterOverlay;

    // Reading the serialized text avoids opening scenes that cannot contain these fields.
    // All modifications below still use SerializedObject + EditorSceneManager.
    private static bool HasSerializedSceneSecret(string path)
    {
        foreach (string line in File.ReadLines(path))
        {
            string trimmed = line.TrimStart();
            foreach (string property in SceneProperties)
                if (trimmed.StartsWith(property + ":", StringComparison.Ordinal))
                {
                    string value = trimmed.Substring(property.Length + 1).Trim();
                    if (property == "_url")
                    {
                        if (!string.IsNullOrWhiteSpace(MemoryDoorLocalSecrets.GoogleTilesKey(value.Trim('"')))) return true;
                    }
                    else if (value.Length > 0 && value != "\"\"" && value != "''") return true;
                }
        }
        return false;
    }

    private static string[] Properties(UnityEngine.Object target)
    {
        if (target is PlaceSearchMover || target is GoogleStreetViewLoader || target is VoicePlaceRecognizer) return new[] { "apiKey" };
        if (target is Cesium3DTileset) return new[] { "_ionAccessToken", "_url" };
        if (target is CesiumIonRasterOverlay || target is CesiumGeoJsonDocumentRasterOverlay)
            return new[] { "_ionAccessToken" };
        if (target is CesiumIonServer) return new[] { "defaultIonAccessToken", "defaultIonAccessTokenId" };
        if (target != null && target.GetType().Name == "CesiumRuntimeSettings")
            return new[] { "_defaultIonAccessToken", "_defaultIonAccessTokenID" };
        return Array.Empty<string>();
    }

    private static void Collect(UnityEngine.Object target, string path, List<MemoryDoorLocalSecrets.Credential> result)
    {
        if (target == null) return;
        var serialized = new SerializedObject(target);
        foreach (string name in Properties(target))
        {
            var property = serialized.FindProperty(name);
            if (property == null || property.propertyType != SerializedPropertyType.String || string.IsNullOrWhiteSpace(property.stringValue)) continue;
            if (name == "_url" && string.IsNullOrWhiteSpace(MemoryDoorLocalSecrets.GoogleTilesKey(property.stringValue))) continue;
            var server = target as CesiumIonServer;
            result.Add(new MemoryDoorLocalSecrets.Credential {
                assetPath = path, objectId = GlobalObjectId.GetGlobalObjectIdSlow(target).ToString(),
                hierarchy = target is Component component ? MemoryDoorLocalSecrets.Hierarchy(component.transform) : "",
                componentType = target.GetType().FullName, property = name, value = property.stringValue,
                serverUrl = server != null ? server.serverUrl : "", apiUrl = server != null ? server.apiUrl : ""
            });
        }
    }

    private static bool Clear(UnityEngine.Object target)
    {
        if (target == null) return false;
        bool changed = false;
        var serialized = new SerializedObject(target);
        foreach (string name in Properties(target))
        {
            var property = serialized.FindProperty(name);
            if (property == null || property.propertyType != SerializedPropertyType.String || string.IsNullOrEmpty(property.stringValue)) continue;
            if (name == "_url")
            {
                if (string.IsNullOrWhiteSpace(MemoryDoorLocalSecrets.GoogleTilesKey(property.stringValue))) continue;
                property.stringValue = MemoryDoorLocalSecrets.WithoutGoogleTilesKey(property.stringValue);
            }
            else property.stringValue = "";
            changed = true;
        }
        if (changed)
        {
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(target);
        }
        return changed;
    }

    private static MemoryDoorLocalSecrets.Settings ReadExistingSettings()
    {
        if (!File.Exists(MemoryDoorLocalSecrets.StreamingFilePath)) return new MemoryDoorLocalSecrets.Settings();
        MemoryDoorLocalSecrets.Settings settings;
        try { settings = JsonUtility.FromJson<MemoryDoorLocalSecrets.Settings>(File.ReadAllText(MemoryDoorLocalSecrets.StreamingFilePath)); }
        catch (Exception) { throw new InvalidOperationException("既存のローカルAPI設定を読めないため中止しました。値は上書きしていません。"); }
        if (settings == null || settings.version != 1) throw new InvalidOperationException("既存のローカルAPI設定のversionを確認してください。");
        if (settings.credentials == null) settings.credentials = new List<MemoryDoorLocalSecrets.Credential>();
        return settings;
    }

    private static void Backup(string path)
    {
        string destination = Path.Combine(BackupRoot, path);
        Directory.CreateDirectory(Path.GetDirectoryName(destination));
        if (!File.Exists(destination)) File.Copy(path, destination);
        if (File.Exists(path + ".meta") && !File.Exists(destination + ".meta")) File.Copy(path + ".meta", destination + ".meta");
    }

    private static void SaveLocalSettings(MemoryDoorLocalSecrets.Settings settings, List<MemoryDoorLocalSecrets.Credential> found)
    {
        string path = MemoryDoorLocalSecrets.StreamingFilePath;
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        if (File.Exists(path))
        {
            Directory.CreateDirectory(BackupRoot);
            File.Copy(path, Path.Combine(BackupRoot, "PreviousLocalSettings_" + DateTime.Now.ToString("yyyyMMdd_HHmmssfff") + ".json"));
        }
        Directory.CreateDirectory(BackupRoot);
        string temporary = Path.Combine(BackupRoot, "PendingLocalSettings_" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(temporary, JsonUtility.ToJson(settings, true));
        var check = JsonUtility.FromJson<MemoryDoorLocalSecrets.Settings>(File.ReadAllText(temporary));
        foreach (var item in found)
            if (check?.credentials == null || !check.credentials.Any(saved => saved != null && saved.assetPath == item.assetPath &&
                saved.objectId == item.objectId && saved.property == item.property && saved.value == item.value))
                throw new IOException("ローカルAPI設定の検証に失敗したためSceneは変更していません。");
        if (File.Exists(path)) File.Replace(temporary, path, null);
        else File.Move(temporary, path);
        AssetDatabase.ImportAsset("Assets/StreamingAssets/" + MemoryDoorLocalSecrets.FileName);
    }
}
