using System;
using System.IO;
using System.Linq;
using CesiumForUnity;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Sceneの変更・バックアップはUnity Editor APIだけで行う。</summary>
public static class PlateauDemoBuilder
{
    private const string ScenePath = "Assets/Scenes/demo2.unity";
    private const string TestKey = "MemoryDemo.PlateauAcceptance";
    private const string BuildingsUrl = "https://api.plateauview.mlit.go.jp/datacatalog/3dtiles/13113-bldg-lod2-texture-2025/tileset.json";
    private const string TerrainUrl = "https://tile.plateauview.mlit.go.jp/terrain/layer.json";
    private static double deadline;
    private static bool testStarted;

    public static void BuildFromCommandLine()
    {
        EditorSceneManager.OpenScene(ScenePath);
        UsePlateau();
    }

    public static void BuildAndTestFromCommandLine()
    {
        BuildFromCommandLine();
        SessionState.SetBool(TestKey, true);
        EditorApplication.isPlaying = true;
    }

    private static DemoFlowController GetFlow()
    {
        var scene = SceneManager.GetActiveScene();
        if (scene.path != ScenePath || PrefabStageUtility.GetCurrentPrefabStage() != null)
            throw new InvalidOperationException("Demo2を開き、Prefab Modeを終了してください。");
        return scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<DemoFlowController>(true)).Single();
    }

    [MenuItem("Tools/Memory Demo/PLATEAU/Use Japan PLATEAU")]
    public static void UsePlateau()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Playを終了してください。");
        var flow = GetFlow();
        if (flow.mover.worldLoader != null) { MemorySceneSplitBuilder.SwitchMapSource(true); return; }
        var source = flow.GetComponent<PlateauDemoSource>();
        if (source == null)
        {
            // 復元コピーは初回のみ。既存のファイルやAPIキーを書き換えない。
            const string folder = "Assets/Scenes/MemoryDemoBackups";
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder("Assets/Scenes", "MemoryDemoBackups");
            string path = AssetDatabase.GenerateUniqueAssetPath(folder + "/demo2_BeforePlateau.unity");
            if (!EditorSceneManager.SaveScene(SceneManager.GetActiveScene(), path, true))
                throw new IOException("切替前シーンのバックアップに失敗しました。");
            source = Undo.AddComponent<PlateauDemoSource>(flow.gameObject);
            source.mover = flow.mover;
            source.flow = flow;
            source.originalSurface = flow.mover.surfaceTileset;
            source.originalCity = flow.cityTileset;
            source.originalPreferNearbyGround = flow.mover.preferNearbyGround;
        }
        if (source.originalSurface == null) throw new InvalidOperationException("復元用の元Tilesetがありません。");
        Undo.RecordObjects(new UnityEngine.Object[] { source, flow, flow.mover, source.originalSurface.gameObject }, "Use PLATEAU");
        if (source.plateauRoot == null)
        {
            var geo = source.originalSurface.GetComponentInParent<CesiumGeoreference>();
            if (geo == null) throw new InvalidOperationException("CesiumGeoreferenceがありません。");
            source.plateauRoot = new GameObject("PLATEAU Shibuya Demo");
            source.plateauRoot.SetActive(false);
            source.plateauRoot.transform.SetParent(geo.transform, false);
            Undo.RegisterCreatedObjectUndo(source.plateauRoot, "Create PLATEAU city");
            source.terrain = MakeTileset(source.plateauRoot.transform, "PLATEAU Terrain", TerrainUrl, 16, 256 * 1024 * 1024);
            source.buildings = MakeTileset(source.plateauRoot.transform, "PLATEAU Shibuya Buildings 2025 LOD2", BuildingsUrl, 8, 512 * 1024 * 1024);
            var ortho = source.terrain.gameObject.AddComponent<CesiumUrlTemplateRasterOverlay>();
            // Cesium Unityの{y}は南原点。XYZ配信には北原点の{reverseY}を使用。
            ortho.templateUrl = "https://cyberjapandata.gsi.go.jp/xyz/seamlessphoto/{z}/{x}/{reverseY}.jpg";
            ortho.projection = CesiumUrlTemplateRasterOverlayProjection.WebMercator;
            ortho.minimumLevel = 2;
            ortho.maximumLevel = 18;
            ortho.maximumSimultaneousTileLoads = 16;
            ortho.showCreditsOnScreen = true;
        }
        // 地形と建物はPLATEAU、写真は低ズームも配信する国土地理院を使用。
        // 広域の地形タイルにmin=10の写真を貼ると大量照会になるため避ける。
        Undo.RecordObject(source.buildings, "Set building detail");
        source.buildings.maximumScreenSpaceError = 8;
        source.buildings.forbidHoles = false;
        EditorUtility.SetDirty(source.buildings);
        var imagery = source.terrain.GetComponent<CesiumUrlTemplateRasterOverlay>();
        Undo.RecordObject(imagery, "Set supported imagery zoom");
        imagery.templateUrl = "https://cyberjapandata.gsi.go.jp/xyz/seamlessphoto/{z}/{x}/{reverseY}.jpg";
        imagery.minimumLevel = 2;
        imagery.maximumLevel = 18;
        imagery.maximumScreenSpaceError = 1;
        EditorUtility.SetDirty(imagery);
        if (source.attribution == null) source.attribution = CreateAttribution(flow);
        var placeholder = flow.mover.placeInput.placeholder as TMP_Text;
        if (placeholder != null)
        {
            if (!source.placeholderCaptured)
            {
                source.originalPlaceholder = placeholder.text;
                source.placeholderCaptured = true;
            }
            Undo.RecordObject(placeholder, "Show PLATEAU example");
            placeholder.text = "例：札幌駅、那覇市、渋谷スクランブル交差点";
            EditorUtility.SetDirty(placeholder);
        }
        Undo.RecordObjects(new UnityEngine.Object[] { source.plateauRoot, source.attribution }, "Show PLATEAU");
        source.originalSurface.gameObject.SetActive(false);
        source.plateauRoot.SetActive(true);
        source.attribution.SetActive(true);
        flow.mover.surfaceTileset = source.terrain;
        flow.mover.plateauSource = source;
        flow.mover.preferNearbyGround = false; // 建物を含まないDEMなので検索地点をそのまま使う。
        flow.cityTileset = source.buildings;
        Save(source);
        Validate();
        Debug.Log("[PLATEAU] Demo2 saved: Japan place search, PLATEAU buildings, terrain and aerial imagery.");
    }

    [MenuItem("Tools/Memory Demo/PLATEAU/Restore Google City")]
    public static void RestoreGoogle()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Playを終了してください。");
        if (GetFlow().mover.worldLoader != null) { MemorySceneSplitBuilder.SwitchMapSource(false); return; }
        var source = GetFlow().GetComponent<PlateauDemoSource>();
        if (source == null || source.originalSurface == null) throw new InvalidOperationException("復元用参照がありません。");
        Undo.RecordObjects(new UnityEngine.Object[] { source.mover, source.flow, source.originalSurface.gameObject,
            source.plateauRoot, source.attribution }, "Restore Google city");
        source.plateauRoot.SetActive(false);
        source.attribution.SetActive(false);
        source.originalSurface.gameObject.SetActive(true);
        source.mover.surfaceTileset = source.originalSurface;
        source.mover.preferNearbyGround = source.originalPreferNearbyGround;
        source.flow.cityTileset = source.originalCity;
        var placeholder = source.mover.placeInput.placeholder as TMP_Text;
        if (placeholder != null && source.placeholderCaptured)
        {
            Undo.RecordObject(placeholder, "Restore search example");
            placeholder.text = source.originalPlaceholder;
            EditorUtility.SetDirty(placeholder);
        }
        Save(source);
        Debug.Log("[PLATEAU] Original Google city restored. Existing credentials and settings retained.");
    }

    private static Cesium3DTileset MakeTileset(Transform parent, string name, string url, float error, long cache)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var tileset = go.AddComponent<Cesium3DTileset>();
        tileset.tilesetSource = CesiumDataSource.FromUrl;
        tileset.url = url;
        tileset.maximumScreenSpaceError = error;
        tileset.maximumSimultaneousTileLoads = 24;
        tileset.maximumCachedBytes = cache;
        tileset.createPhysicsMeshes = false;
        tileset.preloadSiblings = false;
        tileset.showCreditsOnScreen = true;
        return tileset;
    }

    private static GameObject CreateAttribution(DemoFlowController flow)
    {
        var canvas = flow.GetComponentInParent<Canvas>();
        var go = new GameObject("PLATEAU Attribution", typeof(RectTransform), typeof(TextMeshProUGUI));
        Undo.RegisterCreatedObjectUndo(go, "Create PLATEAU credit");
        go.transform.SetParent(canvas.transform, false);
        var rect = (RectTransform)go.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1, 0);
        rect.anchoredPosition = new Vector2(-24, 22);
        rect.sizeDelta = new Vector2(1120, 76);
        var text = go.GetComponent<TextMeshProUGUI>();
        text.font = flow.mover.statusText.font;
        text.fontSize = 17;
        text.alignment = TextAlignmentOptions.BottomRight;
        text.raycastTarget = false;
        text.color = new Color(0.88f, 0.9f, 0.94f);
        text.text = "建物・地形・航空写真：国土交通省 Project PLATEAU（加工）・国土地理院・Mapterhorn\n地名・駅：国土交通省「国土数値情報」（加工）・Wikidata・Geolonia\n施設検索：© OpenStreetMap contributors　www.openstreetmap.org/copyright";
        return go;
    }

    private static void Save(PlateauDemoSource source)
    {
        foreach (var item in new UnityEngine.Object[] { source, source.flow, source.mover }) EditorUtility.SetDirty(item);
        EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        if (!EditorSceneManager.SaveScene(SceneManager.GetActiveScene())) throw new IOException("Demo2を保存できませんでした。");
        AssetDatabase.SaveAssets();
    }

    [MenuItem("Tools/Memory Demo/PLATEAU/Validate PLATEAU Setup")]
    public static void Validate()
    {
        var flow = GetFlow();
        if (!Application.isPlaying && flow.mover.worldLoader != null) { MemorySceneSplitBuilder.Validate(); return; }
        var source = flow.GetComponent<PlateauDemoSource>();
        if (source == null || !source.IsPlateau || source.originalSurface.gameObject.activeInHierarchy ||
            flow.cityTileset != source.buildings || flow.mover.preferNearbyGround ||
            !source.terrain.isActiveAndEnabled || !source.buildings.isActiveAndEnabled ||
            source.attribution.GetComponent<TMP_Text>().raycastTarget ||
            !source.Contains(139.7005, 35.6595) || source.Contains(135.768, 35.011))
            throw new Exception("PLATEAUの参照・範囲・UIを確認してください。");
        MemoryGuideUIBuilder.Validate();
        Debug.Log("[PLATEAU] Setup validation passed: separate terrain/buildings, original disabled, Shibuya model preference, existing OnClick intact.");
    }

    // CLIから起動したときだけ、Domain Reloadを越えて実際の検索・表示を検証する。
    [InitializeOnLoadMethod]
    private static void ResumeTest()
    {
        if (!SessionState.GetBool(TestKey, false)) return;
        deadline = EditorApplication.timeSinceStartup + 150;
        testStarted = false;
        EditorApplication.update -= TestTick;
        EditorApplication.update += TestTick;
    }

    private static void TestTick()
    {
        if (!EditorApplication.isPlaying) return;
        if (!testStarted)
        {
            if (Time.time < 4) return;
            testStarted = true;
            MemoryGuideUIBuilder.TestAcceptance();
        }
        var flow = GetFlow();
        bool ready = flow.loadingScreen.IsReady && !flow.loadingScreen.IsCovered && !flow.mover.IsSearching;
        if (!ready && EditorApplication.timeSinceStartup < deadline) return;
        SessionState.SetBool(TestKey, false);
        EditorApplication.update -= TestTick;
        string result = ready ? "[PLATEAU] Live acceptance passed: search, ground height, visible buildings and terrain, loading reveal." :
            "[PLATEAU] Live acceptance FAILED: inspect status / source availability.";
        File.WriteAllText("Library/PlateauValidation.txt", result);
        if (ready) Debug.Log(result); else Debug.LogError(result);
    }
}
