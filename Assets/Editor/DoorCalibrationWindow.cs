using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public sealed class DoorCalibrationWindow : EditorWindow
{
    [MenuItem("Tools/Memory Door/Door Calibration")]
    public static void Open() => GetWindow<DoorCalibrationWindow>("ドア校正");
    [MenuItem("Tools/Memory Demo/Door/Open T265 Calibration Console")]
    private static void OpenExistingShortcut() => Open();
    private void OnInspectorUpdate() => Repaint();
    private Vector2 scroll;
    private void OnGUI()
    {
        scroll = EditorGUILayout.BeginScrollView(scroll);
        var p = SceneManager.GetActiveScene().GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<TrackedDoorPortal>(true)).FirstOrDefault();
        if (p == null || p.door == null) { EditorGUILayout.HelpBox("ドアを設定したDemo2を開いてください。", MessageType.Info); EditorGUILayout.EndScrollView(); return; }
        EditorGUILayout.LabelField("記憶の扉 / 実物ドアの設定", EditorStyles.boldLabel);
        if (!Application.isPlaying)
        {
            int source = EditorGUILayout.Popup("ドア角度の入力元", p.door.UsesQuestController ? 1 : 0,
                new[] { "T265", "Quest 左コントローラー" });
            if (source != (p.door.UsesQuestController ? 1 : 0))
            {
                Undo.RecordObject(p.door, "Select door tracking source");
                p.door.trackingSource = source == 1 ? T265DoorTracker.DoorInput.LeftQuestController : T265DoorTracker.DoorInput.T265;
                EditorSceneManager.MarkSceneDirty(p.gameObject.scene);
            }
            EditorGUILayout.HelpBox(p.door.UsesQuestController ?
                "左コントローラーをドア板に固定し、ドアを閉じてQuest Linkで再生します。入力元の変更はCtrl+Sでシーンに保存します。" :
                "T265をドア板に固定し、USBでPCに接続します。ドアを閉じてQuest Linkで再生します。入力元の変更はCtrl+Sでシーンに保存します。", MessageType.Info);
            EditorGUILayout.LabelField("再生中、右スティックを押し込むとドア枠を調整できます。", EditorStyles.wordWrappedLabel);
            EditorGUI.BeginChangeCheck();
            bool useAnchor = EditorGUILayout.Toggle("固定枠の空間アンカーを使う", p.useDoorSpatialAnchor);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(p, "Set door spatial anchor");
                p.useDoorSpatialAnchor = useAnchor;
                EditorSceneManager.MarkSceneDirty(p.gameObject.scene);
            }
            if (useAnchor)
                EditorGUILayout.HelpBox("初回はPlay中に実物の枠を校正し、この画面で「固定枠をアンカーに保存」を押してください。", MessageType.Info);
            if (GUILayout.Button("実物ドアモードに切り替えて保存")) DesktopExperienceBuilder.UsePhysicalMode();
            if (GUILayout.Button("PCだけの体験モードに切り替えて保存")) DesktopExperienceBuilder.Setup();
        }
        else if (p.IsDesktopMode)
            EditorGUILayout.HelpBox("実物ドアを校正するには、Playを止めて実物ドアモードへ切り替えてください。", MessageType.Info);
        else
        {
            EditorGUILayout.HelpBox((p.PlacementMessage ?? p.Status) + "\n" + p.door.Status, MessageType.Info);
            EditorGUILayout.LabelField("ドア角度の入力元", p.door.TrackingLabel);
            if (!p.door.UsesQuestController) EditorGUILayout.LabelField("T265 追跡信頼度", p.door.Confidence + " / 3");
            EditorGUILayout.LabelField("姿勢受信", p.door.HasFreshPose ? "受信中  #" + p.door.LatestSequence :
                p.door.HoldingControllerAngle ? "待機（角度と校正を保持）" : "初回の受信・再接続待ち");
            EditorGUILayout.LabelField("扉の角度", p.door.AngleDegrees.ToString("F1") + "°");
            EditorGUILayout.LabelField("街の準備", p.CityReady ? "完了" : "待機 / 読み込み中");
            EditorGUILayout.LabelField("ドア位置", p.HasRecoveryPreview ? "閉じた実物ドアとの照合待ち" : p.IsAdjustingDoor ? "スティックで調整中" :
                p.DoorPositionCalibrated ? "校正済み" : p.AwaitingLatch ? "蝶番を記録済み・戸先待ち" : "未校正");
            if (p.useDoorSpatialAnchor)
            {
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("空間アンカー（固定ドア枠）", EditorStyles.boldLabel);
                EditorGUILayout.HelpBox(p.DoorSpatialAnchorStatus, MessageType.Info);
                EditorGUILayout.LabelField("実物のドアを閉じ、仮想の両端と蝶番が実物の枠に合うことを確認して保存します。次の装着時は同じ枠を自動で探します。", EditorStyles.wordWrappedLabel);
                using (new EditorGUI.DisabledScope(!p.CanSaveDoorSpatialAnchor))
                    if (GUILayout.Button("固定枠をアンカーに保存")) p.SaveDoorSpatialAnchor();
                using (new EditorGUI.DisabledScope(!p.CanRetryDoorSpatialAnchor))
                    if (GUILayout.Button("保存した枠を再検出")) p.RetryDoorSpatialAnchor();
            }
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("右スティックでドア枠を合わせる", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "ドアを閉じて右スティックを押し込み、調整を始めます。\n" +
                "スティックを傾けると、見ている向きを基準に前後・左右へ移動します。\n" +
                "右グリップを握ると、左右で蝶番を軸に回転し、上下で枠を上げ下げできます。\n" +
                "右人差し指のトリガーを引くと、左右で幅、上下で高さを変更できます。そのまま押し込むと蝶番側（太い柱）が替わります。\n" +
                "枠が重なったら、現実側に立ち、トリガーを離して右スティックをもう一度押し込むと確定します。", MessageType.None);
            using (new EditorGUI.DisabledScope(p.IsInsideMemory))
            {
                if (p.HasRecoveryPreview)
                {
                    EditorGUILayout.HelpBox("Questを着けた人が、閉じた実物ドアと表示枠の両端・蝶番が合っていることを確認してください。", MessageType.Info);
                    if (GUILayout.Button("閉じたドアと枠が合ったので確定")) p.ToggleStickAlignment();
                    if (GUILayout.Button("ドア枠を手動で調整")) p.ToggleStickAlignment(true);
                }
                else if (GUILayout.Button(p.IsAdjustingDoor ? "ドア枠を確定" : "ドア枠の調整を開始"))
                    p.ToggleStickAlignment(forceManual: !p.IsAdjustingDoor);
                if (p.IsAdjustingDoor)
                {
                    EditorGUILayout.LabelField("枠の寸法", $"幅 {p.doorWidth:F2} m ／ 高さ {p.doorHeight:F2} m");
                    if (GUILayout.Button("蝶番側を入れ替える")) p.FlipAdjustmentHinge();
                }
            }
            EditorGUILayout.Space();
            using (new EditorGUI.DisabledScope(!p.door.HasFreshPose ||
                       (!p.door.UsesQuestController && p.door.Confidence < p.door.minimumConfidence)))
            {
                if (GUILayout.Button("1. 実物のドアを閉じて、角度を記録")) p.door.CalibrateClosed();
                if (!p.door.UsesGravityAxis && GUILayout.Button("ドアを20〜160°開き、ヒンジ軸を記録")) p.door.CalibrateOpenAxis();
            }
            using (new EditorGUI.DisabledScope(p.IsAdjustingDoor))
            {
                EditorGUILayout.HelpBox("2点で校正する場合は、ドアを閉じたまま、右コントローラーを蝶番側、戸先側の順に同じ高さに当て、PCで下のボタンを順に押してください。", MessageType.None);
                if (GUILayout.Button("蝶番側の位置を記録")) p.CaptureHinge();
                if (GUILayout.Button("戸先側の位置を記録")) p.CaptureLatch();
                EditorGUI.BeginChangeCheck();
                float height = EditorGUILayout.Slider("実物のドア高さ (m)", p.doorHeight, 1, 3);
                if (EditorGUI.EndChangeCheck()) p.doorHeight = height;
            }
            p.opensTowardCity = EditorGUILayout.Toggle("扉は向こう側へ開く", p.opensTowardCity);
            EditorGUILayout.LabelField("検出したヒンジ", p.hingeOnRight ? "現実側から見て右" : "現実側から見て左");
            EditorGUILayout.HelpBox("街が準備できたら、扉を開いて枠と開口を確認します。左右・開く向きが合わない状態では通過せず、校正をやり直してください。", MessageType.None);
            if (GUILayout.Button("現実側へ戻る / F8")) p.ReturnToReality();
        }
        EditorGUILayout.EndScrollView();
    }
}
