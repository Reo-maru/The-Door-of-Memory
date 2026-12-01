using System;
using System.Linq;
using CesiumForUnity;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Demo2専用。Sceneの変更はEditor APIとUndo経由で行います。</summary>
public static class DemoCitySetup
{
    private const string ScenePath = "Assets/Scenes/demo2.unity";

    [MenuItem("Tools/Memory Demo/Test Kyoto Station in Play Mode")]
    public static void TestKyotoStation()
    {
        if (!EditorApplication.isPlaying || SceneManager.GetActiveScene().path != ScenePath)
            throw new InvalidOperationException("Demo2をPlay Modeにしてから実行してください。");
        var mover = SceneManager.GetActiveScene().GetRootGameObjects()
            .SelectMany(x => x.GetComponentsInChildren<PlaceSearchMover>())
            .Single(x => x.flyToController != null && x.placeInput != null);
        mover.placeInput.text = "京都駅";
        mover.SearchAndMove();
    }

    [MenuItem("Tools/Memory Demo/Apply Eye Level and City Quality")]
    public static void Apply()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || PrefabStageUtility.GetCurrentPrefabStage() != null)
            throw new InvalidOperationException("Play Mode / Prefab Modeを終了してください。");
        Scene scene = SceneManager.GetActiveScene();
        if (scene.path != ScenePath)
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            scene = EditorSceneManager.OpenScene(ScenePath);
        }
        var movers = scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<PlaceSearchMover>(true))
            .Where(x => x.isActiveAndEnabled && x.flyToController != null && x.surfaceTileset != null).ToArray();
        if (movers.Length != 1) throw new InvalidOperationException("設定済みのPlaceSearchMoverを1個にしてください。");
        var mover = movers[0];
        var tiles = mover.surfaceTileset;
        var georeference = tiles.GetComponentInParent<CesiumGeoreference>();
        var anchor = mover.flyToController.GetComponentInParent<CesiumGlobeAnchor>();
        var camera = mover.flyToController.GetComponent<Camera>();
        if (georeference == null || anchor == null || camera == null || camera.transform != anchor.transform)
            throw new InvalidOperationException("移動カメラとGlobeAnchorが同じGameObjectにあるDemo2の構成が必要です。");
        var cameraManager = georeference.GetComponent<CesiumCameraManager>();
        if (cameraManager == null) throw new InvalidOperationException("CesiumCameraManagerがありません。");

        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Tune Demo2 Eye Level and City");
        try
        {
            Undo.RegisterFullObjectHierarchyUndo(georeference.gameObject, "Normalize real-world scale");
            Undo.RecordObject(mover, "Set eye height");
            double3 cameraPosition = anchor.longitudeLatitudeHeight;
            georeference.transform.localScale = Vector3.one;
            // 全タイルセットを同じメートル縮尺に。無効なTerrainは有効化しません。
            foreach (var child in georeference.GetComponentsInChildren<Cesium3DTileset>(true))
                child.transform.localScale = Vector3.one;
            camera.transform.localScale = Vector3.one;
            anchor.longitudeLatitudeHeight = cameraPosition;
            mover.heightOffset = 1.65;
            mover.pitchAtDestination = 0;
            mover.preferNearbyGround = true;
            mover.groundSearchRadius = 40;
            mover.heightQueryTimeout = 30;
            mover.flyToController.flyToDuration = 3;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 20000;
            camera.fieldOfView = 60;
            if (camera.GetComponent<DemoCameraInputSupport>() == null)
                Undo.AddComponent<DemoCameraInputSupport>(camera.gameObject);
            cameraManager.useMainCamera = true;
            cameraManager.useSceneViewCameraInEditor = false;

            // public setterを連続使用すると毎回タイルを再生成するため、一括適用します。
            var settings = new SerializedObject(tiles);
            settings.FindProperty("_maximumScreenSpaceError").floatValue = 16;
            settings.FindProperty("_maximumSimultaneousTileLoads").intValue = 32;
            settings.FindProperty("_maximumCachedBytes").longValue =
                SystemInfo.systemMemorySize >= 16000 ? 1024L * 1024 * 1024 : 512L * 1024 * 1024;
            settings.FindProperty("_preloadAncestors").boolValue = true;
            settings.FindProperty("_preloadSiblings").boolValue = false;
            settings.FindProperty("_enableFrustumCulling").boolValue = true;
            settings.FindProperty("_enableFogCulling").boolValue = true;
            settings.FindProperty("_forbidHoles").boolValue = false;
            settings.FindProperty("_loadingDescendantLimit").intValue = 20;
            // 既存の昼・夕方・夜のライティング演出との互換性を維持します。
            settings.ApplyModifiedProperties();
            tiles.RecreateTileset();
            foreach (var component in georeference.GetComponentsInChildren<Component>(true))
            {
                if (component == null) continue;
                EditorUtility.SetDirty(component);
                PrefabUtility.RecordPrefabInstancePropertyModifications(component);
            }
            EditorUtility.SetDirty(mover);
            PrefabUtility.RecordPrefabInstancePropertyModifications(mover);
            EditorSceneManager.MarkSceneDirty(scene);
            Undo.CollapseUndoOperations(group);
            Selection.activeGameObject = mover.gameObject;
            Debug.Log("Demo2調整済み：目線1.65m / 水平 / 実寸縮尺 / SSE16 / 同時ロード32。シーンを保存してください。");
        }
        catch
        {
            Undo.RevertAllDownToGroup(group);
            throw;
        }
    }

    [MenuItem("Tools/Memory Demo/Validate Ground Selection")]
    public static void ValidateGroundSelection()
    {
        Check(new[] { 52.0, 12.0, 12.5 }, new[] { true, true, true }, 1, "屋上を避ける");
        Check(new[] { 12.8, 12.0, 12.2 }, new[] { true, true, true }, 0, "近い候補を優先");
        Check(new[] { 0.0, 12.0 }, new[] { false, true }, 1, "失敗値を除外");
        Check(new[] { double.NaN, double.NegativeInfinity, 12.0 }, new[] { true, true, true }, 2, "不正値を除外");
        Check(new[] { 0.0, 0.0 }, new[] { false, false }, -1, "全失敗では移動しない");
        Check(new[] { -30.0, -32.0 }, new[] { true, true }, 1, "負の楕円体高度");
        Debug.Log("Ground selection: 6 checks passed.");
    }

    private static void Check(double[] heights, bool[] success, int expected, string name)
    {
        var result = new CesiumSampleHeightResult
        {
            longitudeLatitudeHeightPositions = heights.Select(h => new double3(139, 35, h)).ToArray(),
            sampleSuccess = success
        };
        if (PlaceSearchMover.SelectGroundCandidate(result) != expected)
            throw new Exception("Ground selection failed: " + name);
    }
}
