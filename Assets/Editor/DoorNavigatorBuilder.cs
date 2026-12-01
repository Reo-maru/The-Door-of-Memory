using System;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class DoorNavigatorBuilder
{
    [MenuItem("Tools/Memory Demo/Door/Setup Door Navigator")]
    public static void Setup()
    {
        var scene = SceneManager.GetActiveScene();
        if (EditorApplication.isPlayingOrWillChangePlaymode || scene.path != "Assets/Scenes/demo2.unity" || PrefabStageUtility.GetCurrentPrefabStage() != null)
            throw new InvalidOperationException("Demo2を開き、Play / Prefab Modeを終了してください。");
        TrackedDoorBuilder.Validate();
        var all = scene.GetRootGameObjects();
        var existing = all.SelectMany(x => x.GetComponentsInChildren<DoorNavigatorController>(true)).FirstOrDefault();
        if (existing != null) { Validate(); Selection.activeGameObject = existing.gameObject; return; }
        var portal = all.SelectMany(x => x.GetComponentsInChildren<TrackedDoorPortal>(true)).Single();
        var flow = all.SelectMany(x => x.GetComponentsInChildren<DemoFlowController>(true)).Single();
        string backup = AssetDatabase.GenerateUniqueAssetPath("Assets/Scenes/MemoryDemoBackups/demo2_BeforeNavigator.unity");
        if (!EditorSceneManager.SaveScene(scene, backup, true)) throw new Exception("バックアップを保存できません。");
        Undo.IncrementCurrentGroup();
        int undo = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Setup door navigator");
        try
        {
            var root = Create("Door Navigator Controller", portal.transform);
            var navigator = Undo.AddComponent<DoorNavigatorController>(root);
            navigator.portal = portal; navigator.flow = flow;
            navigator.voice = Undo.AddComponent<DoorNavigatorVoice>(root);
            // 表示物だけを校正済みドア座標へ追従させる。Controllerは表示と一緒に無効化しない。
            navigator.presentation = Create("Reality Navigator Presentation", portal.doorFrame).transform;
            navigator.modelSlot = Create("Navigator Model Slot - assign prefab on controller", navigator.presentation).transform;
            navigator.modelSlot.localPosition = new Vector3(-.9f, 0, -.25f);
            navigator.modelSlot.localRotation = Quaternion.Euler(0, 180, 0);
            var font = portal.headsetStatus.font;
            navigator.dialogue = Label("Navigator Dialogue", navigator.presentation, font, new Vector3(-.9f, 1.9f, -.3f), new Vector2(1.65f, .7f), 2.8f);
            navigator.dialogue.text = "こんにちは。記憶の案内役です。ドアのそばでお話ししましょう。";
            navigator.microphoneStatus = Label("Microphone Status", navigator.presentation, font, new Vector3(-.9f, 1.38f, -.3f), new Vector2(1.6f, .28f), 2f);
            navigator.microphoneStatus.text = "接続・ドア位置の校正待ち";
            navigator.microphoneStatus.color = new Color(.55f, 1, .85f);
            // ナビゲーター専用の声へ一本化。旧ガイドの文字案内・終了通知はそのまま使う。
            if (flow.guide.speech != null)
            { Undo.RecordObject(flow.guide.speech, "Use navigator voice"); flow.guide.speech.speechEnabled = false; }
            Validate();
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new Exception("Demo2の保存に失敗しました。");
            Undo.CollapseUndoOperations(undo);
            Selection.activeGameObject = root;
            Debug.Log("[DoorNavigator] Demo2に会話とモデル配置先を追加。モデル未指定・Windows音声は実機確認が必要です。");
        }
        catch { Undo.RevertAllDownToGroup(undo); throw; }
    }

    private static GameObject Create(string name, Transform parent)
    {
        var go = new GameObject(name) { layer = 5 };
        Undo.RegisterCreatedObjectUndo(go, "Create navigator object");
        go.transform.SetParent(parent, false);
        return go;
    }
    private static TMP_Text Label(string name, Transform parent, TMP_FontAsset font, Vector3 position, Vector2 size, float fontSize)
    {
        var go = Create(name, parent);
        go.transform.localPosition = position;
        var label = Undo.AddComponent<TextMeshPro>(go);
        label.font = font; label.fontSize = fontSize;
        label.rectTransform.sizeDelta = size;
        label.alignment = TextAlignmentOptions.Center;
        label.richText = false; label.raycastTarget = false;
        label.enableAutoSizing = true; label.fontSizeMin = 1.4f; label.fontSizeMax = fontSize;
        return label;
    }
    [MenuItem("Tools/Memory Demo/Door/Validate Door Navigator")]
    public static void Validate()
    {
        var n = SceneManager.GetActiveScene().GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<DoorNavigatorController>(true)).Single();
        if (n.portal == null || n.flow == null || n.voice == null || n.presentation == null || n.modelSlot == null ||
            n.dialogue == null || n.microphoneStatus == null || n.presentation.parent != n.portal.doorFrame ||
            n.modelSlot.parent != n.presentation || n.transform.IsChildOf(n.presentation) ||
            n.flow.mover.placeInput == null || n.flow.interpreter.memoryInput == null)
            throw new Exception("Navigatorの接続または表示の親子関係が不正です。");
        if (n.presentation.GetComponentsInChildren<Transform>(true).Any(x => x.gameObject.layer != 5))
            throw new Exception("現実側のナビゲーターはUIレイヤーを使用してください。");
        MemoryGuideUIBuilder.Validate();
        Debug.Log("[DoorNavigator] References, passthrough layer, existing search listeners: PASS.");
    }
    public static void SetupBatch()
    {
        DoorNavigatorTests.Run(); TrackedDoorTests.Run();
        EditorSceneManager.OpenScene("Assets/Scenes/demo2.unity", OpenSceneMode.Single);
        Setup();
        EditorSceneManager.OpenScene("Assets/Scenes/demo2.unity", OpenSceneMode.Single);
        Validate(); TrackedDoorBuilder.Validate();
        // 2回目が二重生成しないことも確認する。
        Setup();
        Debug.Log("[DoorNavigator] Saved/reloaded and idempotent setup PASS. Windows hardware not tested.");
    }

    [MenuItem("Tools/Memory Demo/Door/Test Saved Navigator Setup")]
    public static void TestSavedSetup()
    {
        var scene = SceneManager.GetActiveScene();
        if (EditorApplication.isPlayingOrWillChangePlaymode || scene.path != "Assets/Scenes/demo2.unity" || scene.isDirty)
            throw new InvalidOperationException("Demo2を保存し、Playを終了してから実行してください。未保存の変更は破棄しません。");
        SetupBatch();
    }
}

[CustomEditor(typeof(DoorNavigatorController))]
public sealed class DoorNavigatorControllerEditor : Editor
{
    private string transcript = "";
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
        var n = (DoorNavigatorController)target;
        if (n.navigatorPrefab == null) EditorGUILayout.HelpBox("人型モデルは未指定です。Navigator Prefabへ用意したPrefabを割り当てます。字幕だけでも会話の確認はできます。", MessageType.Info);
        if (!Application.isPlaying) return;
        EditorGUILayout.HelpBox(n.Session.Prompt + "\n" + n.Status, MessageType.Info);
        if (GUILayout.Button("新しい会話を開始")) n.BeginConversation();
        if (GUILayout.Button("マイク再試行")) n.RetryMicrophone();
        EditorGUILayout.LabelField("認識結果の代わりに文字で確認（Macでも利用可能）");
        transcript = EditorGUILayout.TextArea(transcript, GUILayout.MinHeight(45));
        if (GUILayout.Button("この返答を渡す")) { n.SubmitTranscript(transcript); transcript = ""; }
        Repaint();
    }
}
