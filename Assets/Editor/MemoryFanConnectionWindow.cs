using System;
using System.IO;
using UnityEditor;
using UnityEngine;

public sealed class MemoryFanConnectionWindow : EditorWindow
{
    private bool remote;
    private string host;
    private int port;
    private string message;
    private MemoryWindOscSender sender;

    [MenuItem("Tools/Memory Door/サーキュレーター接続設定")]
    public static void Open()
    {
        var window = GetWindow<MemoryFanConnectionWindow>("サーキュレーター接続設定");
        window.minSize = new Vector2(450, 300);
        window.Show();
    }

    private void OnEnable()
    {
        var settings = MemoryFanConnection.Load();
        remote = settings.Remote;
        host = settings.Host;
        port = settings.Port;
        message = settings.Problem;
    }

    private void OnInspectorUpdate()
    {
        if (EditorApplication.isPlaying) Repaint();
    }

    private void OnFocus()
    {
        if (!EditorApplication.isPlaying) return;
        if (sender == null) sender = UnityEngine.Object.FindFirstObjectByType<MemoryWindOscSender>();
        if (sender != null) sender.SetOperatorWindowFocus(true);
    }

    private void OnLostFocus() { if (sender != null) sender.SetOperatorWindowFocus(false); }
    private void OnDisable() { OnLostFocus(); }

    private void OnGUI()
    {
        bool playing = EditorApplication.isPlayingOrWillChangePlaymode;
        string problem = null;
        using (new EditorGUI.DisabledScope(playing))
        {
            EditorGUI.BeginChangeCheck();
            remote = EditorGUILayout.Popup("ENTTECをつなぐPC", remote ? 1 : 0,
                new[] { "このUnity PC（USB）", "別のWindows PC（OSC）" }) == 1;
            if (remote)
            {
                host = EditorGUILayout.TextField("受信PCのIPv4", host);
                port = EditorGUILayout.IntField("受信PCのUDPポート", port);
                problem = MemoryFanConnection.ValidateRemote(host, port);
            }
            if (EditorGUI.EndChangeCheck()) message = null;
            if (remote && string.IsNullOrWhiteSpace(host))
                EditorGUILayout.HelpBox("受信PCのIPv4が空欄の間は、サーキュレーターへの送信を休止します。", MessageType.Info);
            if (problem != null) EditorGUILayout.HelpBox(problem, MessageType.Warning);
            using (new EditorGUI.DisabledScope(problem != null))
                if (GUILayout.Button("このPCに保存"))
                {
                    try
                    {
                        MemoryFanConnection.Save(remote, host, port);
                        message = "保存しました。次のPlayから適用します。";
                    }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException ||
                                              e is ArgumentException || e is System.Security.SecurityException)
                    {
                        message = "保存できませんでした。 " + e.Message;
                    }
                }
        }
        if (EditorApplication.isPlaying)
        {
            if (sender == null) sender = UnityEngine.Object.FindFirstObjectByType<MemoryWindOscSender>();
            if (sender != null)
            {
                EditorGUILayout.Space();
                sender.SetOperatorWindowFocus(focusedWindow == this);
                EditorGUI.BeginChangeCheck();
                int percent = EditorGUILayout.IntSlider("風量（4台共通・%）", Mathf.RoundToInt(sender.OperatorLevel * 100f), 0, 100);
                if (EditorGUI.EndChangeCheck()) sender.SetOperatorLevel(percent / 100f);
                EditorGUILayout.LabelField("風量指令", sender.LastSentStrength.ToString("P0"));
                EditorGUILayout.LabelField("送風演出", sender.WindReason, EditorStyles.wordWrappedLabel);
                EditorGUILayout.LabelField("出力先", sender.DmxStatus, EditorStyles.wordWrappedLabel);
                if (!string.IsNullOrEmpty(sender.OutputInhibitReason))
                    EditorGUILayout.HelpBox(sender.OutputInhibitReason, MessageType.Info);
                if (sender.EmergencyStopped)
                {
                    if (GUILayout.Button("送風を再開")) sender.ResetWindStop();
                }
                else if (GUILayout.Button("風を停止")) sender.StopWind();
            }
            else EditorGUILayout.HelpBox("再生中のシーンに送風用コンポーネントが見つかりません。", MessageType.Warning);
        }
        else if (!playing)
        {
            EditorGUI.BeginChangeCheck();
            int percent = EditorGUILayout.DelayedIntField("次回の風量（4台共通・%）", MemoryWindOscSender.SavedOperatorPercent);
            if (EditorGUI.EndChangeCheck()) MemoryWindOscSender.PresetOperatorPercent(percent);
        }
        if (!string.IsNullOrEmpty(message)) EditorGUILayout.HelpBox(message, MessageType.Info);
    }
}
