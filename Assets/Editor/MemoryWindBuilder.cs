using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class MemoryWindBuilder
{
    [MenuItem("Tools/Memory Demo/Wind/Add TouchDesigner OSC Link")]
    public static void Build()
    {
        var scene = SceneManager.GetActiveScene();
        if (EditorApplication.isPlayingOrWillChangePlaymode || scene.path != "Assets/Scenes/demo2.unity" ||
            PrefabStageUtility.GetCurrentPrefabStage() != null)
            throw new InvalidOperationException("Demo2を開き、Play / Prefab Modeを終了してください。");
        var flow = scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<DemoFlowController>(true)).Single();
        var manager = scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<MemoryGameManager>(true)).Single();
        if (flow.loadingScreen == null || flow.mover == null) throw new Exception("街の表示完了の接続がありません。");
        var sender = flow.GetComponent<MemoryWindOscSender>();
        if (sender == null)
        {
            const string folder = "Assets/Scenes/MemoryDemoBackups";
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder("Assets/Scenes", "MemoryDemoBackups");
            if (!EditorSceneManager.SaveScene(scene, AssetDatabase.GenerateUniqueAssetPath(folder + "/demo2_BeforeWind.unity"), true))
                throw new Exception("シーンのバックアップに失敗しました。");
            sender = Undo.AddComponent<MemoryWindOscSender>(flow.gameObject);
        }
        Undo.RecordObject(sender, "Connect TouchDesigner wind");
        sender.mover = flow.mover;
        sender.loadingScreen = flow.loadingScreen;
        sender.gameManager = manager;
        sender.interpreter = flow.interpreter;
        EditorUtility.SetDirty(sender);
        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene)) throw new Exception("Demo2の保存に失敗しました。");
        Selection.activeGameObject = sender.gameObject;
        Validate();
        Debug.Log("[MemoryWind] Demo2にOSC接続を保存しました。TouchDesigner側の実機出力は初期OFFです。");
    }

    [MenuItem("Tools/Memory Demo/Wind/Validate OSC Link")]
    public static void Validate()
    {
        var scene = SceneManager.GetActiveScene();
        var sender = scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<MemoryWindOscSender>(true)).Single();
        if (sender.mover == null || sender.loadingScreen == null || sender.gameManager == null || sender.interpreter == null)
            throw new Exception("OSCのイベント接続が不足しています。");
        MemoryGuideUIBuilder.Validate();
        TestMemoryRules();
        Debug.Log("[MemoryWind] 接続検証OK。既存検索ボタンの2接続を維持しています。");
    }

    [MenuItem("Tools/Memory Demo/Wind/Test Memory Wind Rules")]
    public static void TestMemoryRules()
    {
        Check("海辺で友達と遊んだ", MemoryMoodController.MoodStyle.Bright, 0.25f);
        Check("そよ風が吹く海岸", MemoryMoodController.MoodStyle.Nostalgic, 0.1f);
        Check("台風で風が強かった", MemoryMoodController.MoodStyle.Lonely, 0.3f);
        Check("海辺の部屋で過ごした", MemoryMoodController.MoodStyle.Bright, 0);
        Check("海岸だが風がなかった", MemoryMoodController.MoodStyle.Nostalgic, 0);
        Check("寂しい思い出", MemoryMoodController.MoodStyle.Lonely, 0.08f);
        Check("楽しい思い出", MemoryMoodController.MoodStyle.Bright, 0.18f);
        Check("懐かしい思い出", MemoryMoodController.MoodStyle.Nostalgic, 0.12f);
        Check("", MemoryMoodController.MoodStyle.Nostalgic, 0.15f);
        Debug.Log("[MemoryWind] Memory rules: 9 cases passed.");
    }

    private static void Check(string text, MemoryMoodController.MoodStyle mood, float expected)
    {
        float actual = MemoryWindRules.Evaluate(text, mood, 0.15f, out _);
        if (Mathf.Abs(actual - expected) > 0.001f) throw new Exception("風のキーワード判定が一致しません。");
    }
}

[CustomEditor(typeof(MemoryWindOscSender))]
public class MemoryWindOscSenderEditor : Editor
{
    public override void OnInspectorGUI()
    {
        var sender = (MemoryWindOscSender)target;
        serializedObject.Update();
        if (sender.continuousFullWind)
            DrawPropertiesExcluding(serializedObject, "m_Script", "useBalloonAltitudeWind", "entryGustSeconds",
                "useDestinationWeather", "fullWindMetersPerSecond", "explorationStrength", "maximumStrength", "interpretMemory");
        else if (sender.useBalloonAltitudeWind)
            DrawPropertiesExcluding(serializedObject, "m_Script", "useDestinationWeather", "fullWindMetersPerSecond",
                "explorationStrength", "maximumStrength", "interpretMemory");
        else if (sender.useDestinationWeather)
            DrawPropertiesExcluding(serializedObject, "m_Script", "entryGustSeconds", "explorationStrength", "maximumStrength", "interpretMemory");
        else
            DrawPropertiesExcluding(serializedObject, "m_Script", "entryGustSeconds", "fullWindMetersPerSecond");
        serializedObject.ApplyModifiedProperties();
        if (!Application.isPlaying) return;
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Phase", sender.CurrentPhase.ToString());
        if (sender.continuousFullWind)
            EditorGUILayout.LabelField("送風演出", sender.WindReason ?? "");
        else if (sender.useBalloonAltitudeWind)
            EditorGUILayout.LabelField("ドア・気球の風", sender.WindReason ?? "");
        else if (sender.useDestinationWeather)
            EditorGUILayout.LabelField("行き先の風", sender.WeatherStatus, EditorStyles.wordWrappedLabel);
        else
            EditorGUILayout.LabelField("記憶の判定", sender.WindReason ?? "");
        EditorGUILayout.LabelField("風量要求", sender.LastSentStrength.ToString("P0"));
        if (sender.OutputInhibitReason != null)
            EditorGUILayout.LabelField("出力停止理由", sender.OutputInhibitReason);
        if (sender.driveAf3) EditorGUILayout.LabelField("AF-3", sender.DmxStatus, EditorStyles.wordWrappedLabel);
        EditorGUILayout.LabelField("OSC送信エラー", sender.LastTransportError ?? "なし（受信確認ではありません）");
        if (GUILayout.Button("風を停止（ソフトウェア停止）")) sender.StopWind();
        using (new EditorGUI.DisabledScope(!sender.EmergencyStopped))
            if (GUILayout.Button("停止を解除")) sender.ResetWindStop();
        Repaint();
    }
}
