using System;
using System.Linq;
using CesiumForUnity;
using TMPro;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features.Interactions;
using UnityEngine.XR.OpenXR.Features.Meta;

public static class TrackedDoorBuilder
{
    [MenuItem("Tools/Memory Demo/Door/Setup Quest 3 T265 Door")]
    public static void Setup()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (EditorApplication.isPlayingOrWillChangePlaymode || scene.path != "Assets/Scenes/demo2.unity" ||
            PrefabStageUtility.GetCurrentPrefabStage() != null)
            throw new InvalidOperationException("Demo2を開き、PlayとPrefab Modeを終了してください。");
        var all = scene.GetRootGameObjects();
        var existing = all.SelectMany(x => x.GetComponentsInChildren<TrackedDoorPortal>(true)).FirstOrDefault();
        if (existing != null)
        {
            EnsureReturnMarker(existing);
            Validate();
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new Exception("Demo2の保存に失敗しました。");
            Selection.activeGameObject = existing.gameObject;
            return;
        }
        var flow = all.SelectMany(x => x.GetComponentsInChildren<DemoFlowController>(true)).Single();
        var origin = all.SelectMany(x => x.GetComponentsInChildren<XROrigin>(true)).Single();
        if (origin.Camera == null || origin.CameraFloorOffsetObject == null || flow.mover == null || flow.loadingScreen == null)
            throw new InvalidOperationException("XR Camera、Camera Offset、街の読み込み参照が必要です。");
        if (origin.Camera.transform.parent != origin.CameraFloorOffsetObject.transform ||
            origin.CameraFloorOffsetObject.transform.parent != origin.transform ||
            origin.transform.localScale != Vector3.one || origin.CameraFloorOffsetObject.transform.localScale != Vector3.one)
            throw new InvalidOperationException("XR Origin > Camera Offset > Main Cameraの構成とスケール1が必要です。");
        Camera cityCamera = flow.mover.flyToController.GetComponent<Camera>();
        var georeference = cityCamera.GetComponentInParent<CesiumGeoreference>();
        if (georeference == null || cityCamera == origin.Camera)
            throw new InvalidOperationException("街のロード用カメラとXRカメラを別々に指定してください。");
        const string folder = "Assets/Scenes/MemoryDemoBackups";
        if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder("Assets/Scenes", "MemoryDemoBackups");
        string backup = AssetDatabase.GenerateUniqueAssetPath(folder + "/demo2_BeforeT265Door.unity");
        if (!EditorSceneManager.SaveScene(scene, backup, true)) throw new Exception("シーンのバックアップに失敗しました。");
        int group = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Setup Quest 3 tracked door");
        var root = Create("MemoryTrackedDoor", null);
        var portal = Undo.AddComponent<TrackedDoorPortal>(root);
        var tracker = Undo.AddComponent<T265DoorTracker>(root);
        portal.door = tracker;
        portal.xrOrigin = origin.transform;
        portal.trackingSpace = origin.CameraFloorOffsetObject.transform;
        portal.headCamera = origin.Camera;
        portal.cityCamera = cityCamera;
        portal.mover = flow.mover;
        portal.loadingScreen = flow.loadingScreen;
        portal.passthrough = origin.Camera.GetComponent<ARCameraManager>();
        if (portal.passthrough == null) portal.passthrough = Undo.AddComponent<ARCameraManager>(origin.Camera.gameObject);
        Undo.RecordObjects(new UnityEngine.Object[] { origin, origin.gameObject, origin.Camera, cityCamera.gameObject }, "Configure tracked camera");
        origin.gameObject.SetActive(true);
        origin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Floor;
        origin.Camera.gameObject.tag = "MainCamera";
        cityCamera.gameObject.tag = "Untagged";
        origin.Camera.nearClipPlane = .05f;
        origin.Camera.farClipPlane = cityCamera.farClipPlane;
        var cameraManager = georeference.GetComponent<CesiumCameraManager>();
        if (cameraManager == null) cameraManager = Undo.AddComponent<CesiumCameraManager>(georeference.gameObject);
        Undo.RecordObject(cameraManager, "Keep destination loading camera");
        cameraManager.useMainCamera = true;
        if (!cameraManager.additionalCameras.Contains(cityCamera)) cameraManager.additionalCameras.Add(cityCamera);
        EditorUtility.SetDirty(cameraManager);
        // 地球原点が更新されてもXR Originが追従する。頭のTrackedPoseDriverには触れない。
        Undo.SetTransformParent(origin.transform, georeference.transform, "Anchor XR Origin to globe");
        if (origin.GetComponent<CesiumGlobeAnchor>() == null) Undo.AddComponent<CesiumGlobeAnchor>(origin.gameObject);
        var movement = origin.GetComponent<QuestSimpleMove>();
        if (movement != null) { Undo.RecordObject(movement, "Disable virtual locomotion near physical door"); movement.enabled = false; }
        var character = origin.GetComponent<CharacterController>();
        if (character != null) { Undo.RecordObject(character, "Disable unused virtual capsule"); character.enabled = false; }
        foreach (var listener in cityCamera.GetComponents<AudioListener>())
        { Undo.RecordObject(listener, "Use headset listener"); listener.enabled = false; }
        if (!all.SelectMany(x => x.GetComponentsInChildren<ARSession>(true)).Any())
            Undo.AddComponent<ARSession>(Create("Door AR Session", root.transform));
        var frame = Create("Physical Door Frame - calibrate in Play", portal.trackingSpace).transform;
        frame.localPosition = new Vector3(0, 0, 1.5f);
        portal.doorFrame = frame;
        var leaf = Create("Tracked Door Hinge", frame).transform;
        leaf.localPosition = new Vector3(-portal.doorWidth * .5f, 0, 0);
        tracker.doorLeaf = leaf;
        EnsureReturnMarker(portal);
        // 見えない3D接続点。実物と未校正の仮想ドアを重ねて表示しない。
        var label = Create("Door Headset Status", origin.Camera.transform);
        label.layer = 5;
        label.transform.localPosition = new Vector3(0, -.3f, 1.4f);
        var text = Undo.AddComponent<TextMeshPro>(label);
        text.text = "実物ドアの追跡・校正待ち";
        text.fontSize = 2.5f;
        text.alignment = TextAlignmentOptions.Center;
        text.rectTransform.sizeDelta = new Vector2(1.5f, .3f);
        // 既存の日本語フォント設定を引き継ぐ。
        if (flow.mover.statusText != null) text.font = flow.mover.statusText.font;
        portal.headsetStatus = text;
        var sender = flow.GetComponent<MemoryWindOscSender>();
        if (sender != null)
        { Undo.RecordObject(sender, "Connect door wind gate"); sender.doorPortal = portal; portal.wind = sender; }
        Undo.CollapseUndoOperations(group);
        EditorSceneManager.MarkSceneDirty(scene);
        Validate();
        if (!EditorSceneManager.SaveScene(scene)) throw new Exception("Demo2の保存に失敗しました。");
        Selection.activeGameObject = root;
        Debug.Log("[TrackedDoor] Demo2に追加しました。元のシーンのバックアップ：" + backup);
    }

    private static GameObject Create(string name, Transform parent)
    {
        var go = new GameObject(name);
        Undo.RegisterCreatedObjectUndo(go, "Create tracked door object");
        if (parent != null) go.transform.SetParent(parent, false);
        return go;
    }

    private static void EnsureReturnMarker(TrackedDoorPortal portal)
    {
        if (portal.returnMarker != null) return;
        const string folder = "Assets/MemoryDoor";
        if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder("Assets", "MemoryDoor");
        const string path = folder + "/ReturnDoorMarker.mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            material.SetColor("_BaseColor", new Color(.22f, .8f, .68f));
            AssetDatabase.CreateAsset(material, path);
        }
        var marker = Create("Return Door Marker", portal.doorFrame);
        Undo.RecordObject(portal, "Add return door marker");
        portal.returnMarker = marker.transform;
        for (int i = 0; i < 3; i++)
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Undo.RegisterCreatedObjectUndo(cube, "Create return frame post");
            cube.name = i == 2 ? "Top" : i == 0 ? "Left" : "Right";
            cube.transform.SetParent(marker.transform, false);
            UnityEngine.Object.DestroyImmediate(cube.GetComponent<Collider>());
            cube.GetComponent<Renderer>().sharedMaterial = material;
            cube.transform.localPosition = i == 2 ? new Vector3(0, portal.doorHeight, 0) :
                new Vector3((i == 0 ? -1 : 1) * portal.doorWidth * .5f, portal.doorHeight * .5f, 0);
            cube.transform.localScale = i == 2 ? new Vector3(portal.doorWidth, .035f, .035f) :
                new Vector3(.035f, portal.doorHeight, .035f);
        }
        marker.SetActive(false);
        EditorUtility.SetDirty(portal);
    }

    // 明示的なバッチ実行用。自動起動時にはSceneを変更しない。
    public static void SetupBatch()
    {
        TrackedDoorTests.Run();
        EditorSceneManager.OpenScene("Assets/Scenes/demo2.unity", OpenSceneMode.Single);
        Setup();
        EnableFeatures();
        EditorSceneManager.OpenScene("Assets/Scenes/demo2.unity", OpenSceneMode.Single);
        Validate();
        Debug.Log("[TrackedDoor] Saved scene reloaded and validated. Hardware test still required on Windows.");
    }

    [MenuItem("Tools/Memory Demo/Door/Enable Windows OpenXR Door Features")]
    public static void EnableFeatures()
    {
        var settings = OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Standalone);
        if (settings == null) throw new InvalidOperationException("XR Plug-in ManagementのStandaloneでOpenXRを有効にしてください。");
        Enable<ARSessionFeature>(settings);
        Enable<ARCameraFeature>(settings);
        Enable<OculusTouchControllerProfile>(settings);
        AssetDatabase.SaveAssets();
        Debug.Log("[TrackedDoor] StandaloneのSession・Passthrough・Touchプロファイルを有効にしました。Link設定はWindows側で確認してください。");
    }

    private static void Enable<T>(OpenXRSettings settings) where T : UnityEngine.XR.OpenXR.Features.OpenXRFeature
    {
        var feature = settings.GetFeature<T>();
        if (feature == null) throw new InvalidOperationException(typeof(T).Name + "がOpenXR設定にありません。");
        Undo.RecordObject(feature, "Enable Quest door feature");
        feature.enabled = true; EditorUtility.SetDirty(feature);
    }

    [MenuItem("Tools/Memory Demo/Door/Validate Door Setup")]
    public static void Validate()
    {
        var scene = SceneManager.GetActiveScene();
        var portal = scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<TrackedDoorPortal>(true)).Single();
        if (portal.door == null || portal.headCamera == null || portal.cityCamera == null || portal.passthrough == null ||
            portal.doorFrame == null || portal.trackingSpace == null || portal.mover == null || portal.loadingScreen == null ||
            !portal.doorFrame.IsChildOf(portal.trackingSpace) || !portal.headCamera.transform.IsChildOf(portal.trackingSpace))
            throw new InvalidOperationException("ドアの参照または追跡座標の親子関係が不正です。");
        if (portal.headCamera == portal.cityCamera) throw new InvalidOperationException("ロード用とHMDカメラが同一です。");
        var cameraManager = portal.cityCamera.GetComponentInParent<CesiumCameraManager>();
        if (cameraManager == null || !cameraManager.additionalCameras.Contains(portal.cityCamera))
            throw new InvalidOperationException("Cesiumの追加カメラに街のロード用カメラがありません。");
        MemoryGuideUIBuilder.Validate();
        Debug.Log("[TrackedDoor] シーン参照と既存UIの接続検証OK。実機検証ではありません。");
    }
}

[CustomEditor(typeof(TrackedDoorPortal))]
public sealed class TrackedDoorPortalEditor : Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
        var portal = (TrackedDoorPortal)target;
        if (!Application.isPlaying) return;
        EditorGUILayout.HelpBox(portal.Status, MessageType.Info);
        if (portal.door == null) return;
        EditorGUILayout.LabelField("ドア角度の入力元", portal.door.TrackingLabel);
        if (GUILayout.Button("閉じたドアを0°として記録")) portal.door.CalibrateClosed();
        if (!portal.door.UsesGravityAxis && GUILayout.Button("ドアを開いた状態でヒンジ軸を記録")) portal.door.CalibrateOpenAxis();
        if (GUILayout.Button("閉じたドアの蝶番側に右コントローラーを合わせて記録")) portal.CaptureHinge();
        if (GUILayout.Button("戸先側に右コントローラーを合わせて記録")) portal.CaptureLatch();
        if (GUILayout.Button("手動配置したドア位置を確定")) portal.ConfirmDoorPlacement();
        if (GUILayout.Button("現実側に戻る（F8）")) portal.ReturnToReality();
        Repaint();
    }
}
