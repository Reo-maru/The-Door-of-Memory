using System;
using System.IO;
using System.Linq;
using CesiumForUnity;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class MemorySceneSplitBuilder
{
    public const string DemoPath = "Assets/Scenes/demo2.unity";
    public const string WorldPath = MemoryWorldLoader.DefaultWorldPath;
    public static T Find<T>(Scene scene) where T : Component => scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<T>(true)).Single();

    // 既存のPLATEAU/Google切替メニューも、分割後は街シーン側を書き換える。
    public static void SwitchMapSource(bool plateau)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) throw new Exception("Playを終了してください。");
        var demo = SceneManager.GetSceneByPath(DemoPath);
        var loader = Find<MemoryWorldLoader>(demo);
        var map = SceneManager.GetSceneByPath(WorldPath); bool opened = !map.isLoaded;
        if (opened) map = EditorSceneManager.OpenScene(WorldPath, OpenSceneMode.Additive);
        try
        {
            var world = Find<MemoryWorldContent>(map);
            if (world.originalSurface == null || world.plateauRoot == null) throw new Exception("配信元の復元参照がありません。");
            Undo.RecordObjects(new UnityEngine.Object[] { world, world.originalSurface.gameObject, world.plateauRoot, loader.mover }, "Switch split map source");
            world.originalSurface.gameObject.SetActive(!plateau); world.plateauRoot.SetActive(plateau);
            world.surface = plateau ? world.terrain : world.originalSurface;
            world.city = plateau ? world.buildings : world.originalCity != null ? world.originalCity : world.originalSurface;
            loader.mover.preferNearbyGround = plateau ? false : loader.source.originalPreferNearbyGround;
            if (loader.source.attribution != null)
            { Undo.RecordObject(loader.source.attribution, "Switch map credit"); loader.source.attribution.SetActive(plateau); }
            var placeholder = loader.mover.placeInput.placeholder as TMPro.TMP_Text;
            if (placeholder != null)
            { Undo.RecordObject(placeholder, "Switch map example"); placeholder.text = plateau ? "例：札幌駅、那覇市、渋谷スクランブル交差点" : loader.source.originalPlaceholder; }
            EditorSceneManager.MarkSceneDirty(map); EditorSceneManager.MarkSceneDirty(demo);
            if (!EditorSceneManager.SaveScene(map) || !EditorSceneManager.SaveScene(demo)) throw new Exception("配信元設定の保存に失敗しました。");
        }
        finally { if (opened) EditorSceneManager.CloseScene(map, true); SceneManager.SetActiveScene(demo); }
        Validate();
        Debug.Log("[SceneSplit] Map source saved: " + (plateau ? "PLATEAU" : "Original Google city"));
    }

    [MenuItem("Tools/Memory Demo/Scene Split/Setup Demo2 And MemoryWorld")]
    public static void Setup()
    {
        var scene = SceneManager.GetActiveScene();
        if (EditorApplication.isPlayingOrWillChangePlaymode || scene.path != DemoPath || PrefabStageUtility.GetCurrentPrefabStage() != null)
            throw new InvalidOperationException("Demo2を開き、Play / Prefab Modeを終了してください。");
        if (scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<MemoryWorldLoader>(true)).Any())
        { Validate(); Debug.Log("[SceneSplit] Already configured. No duplicate scenes or objects created."); return; }
        if (File.Exists(WorldPath)) throw new InvalidOperationException("既存のMemoryWorldがあるため上書きしません。");
        var portal = Find<TrackedDoorPortal>(scene);
        var source = Find<PlateauDemoSource>(scene);
        var flow = source.flow; var mover = source.mover;
        var mood = Find<MemoryMoodController>(scene);
        var worldGeo = portal.cityCamera.GetComponentInParent<CesiumGeoreference>();
        if (worldGeo == null || worldGeo.transform.parent != null || source.terrain == null || source.buildings == null ||
            mover.surfaceTileset == null || flow.cityTileset == null || !source.IsPlateau)
            throw new InvalidOperationException("PLATEAU版Demo2の地形・建物・座標参照を確認してください。");
        if (portal.cityCamera.transform.parent != worldGeo.transform || portal.xrOrigin.parent != worldGeo.transform)
            throw new InvalidOperationException("ロード用カメラとXR Originの親子関係を確認してください。");
        string backup = AssetDatabase.GenerateUniqueAssetPath("Assets/Scenes/MemoryDemoBackups/demo2_BeforeSceneSplit.unity");
        if (!EditorSceneManager.SaveScene(scene, backup, true)) throw new Exception("バックアップに失敗しました。");

        var world = worldGeo.gameObject.AddComponent<MemoryWorldContent>();
        world.georeference = worldGeo; world.cameraManager = worldGeo.GetComponent<CesiumCameraManager>();
        world.surface = mover.surfaceTileset; world.city = flow.cityTileset;
        world.originalSurface = source.originalSurface; world.originalCity = source.originalCity;
        world.plateauRoot = source.plateauRoot; world.terrain = source.terrain; world.buildings = source.buildings;
        world.appearance = mood.textureAppearance;

        var sharedObject = new GameObject("Experience Coordinates - cameras and physical door");
        SceneManager.MoveGameObjectToScene(sharedObject, scene);
        sharedObject.transform.SetPositionAndRotation(worldGeo.transform.position, worldGeo.transform.rotation);
        sharedObject.transform.localScale = worldGeo.transform.localScale;
        var shared = sharedObject.AddComponent<CesiumGeoreference>();
        EditorUtility.CopySerialized(worldGeo, shared);
        shared.Initialize(); shared.MoveOrigin();
        var cameras = sharedObject.AddComponent<CesiumCameraManager>();
        cameras.useMainCamera = true; cameras.additionalCameras.Add(portal.cityCamera);
        portal.cityCamera.transform.SetParent(sharedObject.transform, true);
        portal.xrOrigin.SetParent(sharedObject.transform, true);
        foreach (var anchor in sharedObject.GetComponentsInChildren<CesiumGlobeAnchor>(true)) anchor.Sync();
        world.cameraManager.additionalCameras.Clear(); // シーン間Camera参照はLoad完了後に設定。

        var loader = portal.gameObject.AddComponent<MemoryWorldLoader>();
        loader.sharedCoordinates = shared; loader.mover = mover; loader.flow = flow;
        loader.source = source; loader.mood = mood; loader.portal = portal;
        mover.worldLoader = loader;
        mover.surfaceTileset = null; flow.cityTileset = null;
        source.originalSurface = source.originalCity = source.terrain = source.buildings = null;
        source.plateauRoot = null; mood.textureAppearance = null;
        var ui = Find<PassthroughWelcomeUI>(scene);
        ui.desktop.cityPreview.enabled = false; ui.desktop.cityPreview.texture = null;

        var mapScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
        SceneManager.MoveGameObjectToScene(worldGeo.gameObject, mapScene);
        SceneManager.SetActiveScene(scene);
        if (EditorSceneManager.DetectCrossSceneReferences(scene) || EditorSceneManager.DetectCrossSceneReferences(mapScene))
            throw new InvalidOperationException("未処理のシーン間参照があります。バックアップ：" + backup);
        if (!EditorSceneManager.SaveScene(mapScene, WorldPath)) throw new Exception("MemoryWorldを保存できません。");
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(DemoPath, true), new EditorBuildSettingsScene(WorldPath, true) }
            .Concat(EditorBuildSettings.scenes.Where(s => s.path != DemoPath && s.path != WorldPath)).ToArray();
        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene)) throw new Exception("Demo2を保存できません。");
        EditorSceneManager.CloseScene(mapScene, true);
        AssetDatabase.SaveAssets();
        // 保存したものだけで復元できることを確認する。
        EditorSceneManager.OpenScene(DemoPath, OpenSceneMode.Single);
        Validate();
        Debug.Log("[SceneSplit] Saved and reloaded Demo2 + MemoryWorld. Backup: " + backup);
    }

    [MenuItem("Tools/Memory Demo/Scene Split/Validate Saved Scene Split")]
    public static void Validate()
    {
        var demo = SceneManager.GetSceneByPath(DemoPath);
        if (!demo.isLoaded) throw new Exception("Demo2を開いてください。");
        var loader = Find<MemoryWorldLoader>(demo);
        if (loader.sharedCoordinates == null || loader.portal == null || loader.mover == null || loader.flow == null || loader.source == null || loader.mood == null ||
            loader.mover.worldLoader != loader || loader.worldScenePath != WorldPath)
            throw new Exception("シーン接続の参照が不足しています。");
        if (loader.portal.xrOrigin.gameObject.scene != demo || loader.portal.cityCamera.gameObject.scene != demo ||
            demo.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<Cesium3DTileset>(true)).Any())
            throw new Exception("街と体験側の配置が分離されていません。");
        var included = EditorBuildSettings.scenes.Where(s => s.enabled).ToArray();
        if (included.Length < 2 || included[0].path != DemoPath || !included.Any(s => s.path == WorldPath))
            throw new Exception("Scene Listの先頭をDemo2にし、MemoryWorldも有効にしてください。");
        if (!Application.isPlaying)
        {
            if (loader.mover.surfaceTileset != null || loader.flow.cityTileset != null || loader.mood.textureAppearance != null ||
                EditorSceneManager.DetectCrossSceneReferences(demo)) throw new Exception("保存用Demo2にシーン間参照があります。");
            var worldScene = SceneManager.GetSceneByPath(WorldPath);
            bool opened = !worldScene.isLoaded;
            if (opened) worldScene = EditorSceneManager.OpenScene(WorldPath, OpenSceneMode.Additive);
            try
            {
                var content = Find<MemoryWorldContent>(worldScene);
                if (content.georeference == null || content.cameraManager == null || content.surface == null || content.city == null ||
                    content.terrain == null || content.buildings == null || content.appearance == null ||
                    content.cameraManager.additionalCameras.Count != 0 || EditorSceneManager.DetectCrossSceneReferences(worldScene))
                    throw new Exception("MemoryWorldの参照を確認してください。");
                if (worldScene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<Camera>(true)).Any())
                    throw new Exception("MemoryWorldに余分な体験カメラがあります。");
            }
            finally { if (opened) EditorSceneManager.CloseScene(worldScene, true); SceneManager.SetActiveScene(demo); }
        }
        DoorPortalBuilder.Validate();
        Debug.Log("[SceneSplit] PASS: saved scene isolation, no cross-scene references, persistent tracking, scene list and original UI.");
    }
}
