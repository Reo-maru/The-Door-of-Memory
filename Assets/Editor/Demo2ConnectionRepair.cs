using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>既存の配置を維持して、保存済みDemo2の再読込とボタンの参照だけを点検・修復する。</summary>
public static class Demo2ConnectionRepair
{
    private const string ScenePath = "Assets/Scenes/demo2.unity";
    private const string ReportPath = "Outputs/Repair_2026-12-01/ConnectionAudit.txt";

    private sealed class Binding
    {
        public UnityEngine.Object owner;
        public string property, label;
        public Button button, referencedButton;
        public UnityAction[] calls;
        public bool Matches => button != null && referencedButton == button &&
            button.onClick.GetPersistentEventCount() == calls.Length &&
            calls.Select((call, i) => button.onClick.GetPersistentTarget(i) == (UnityEngine.Object)call.Target &&
                button.onClick.GetPersistentMethodName(i) == call.Method.Name &&
                button.onClick.GetPersistentListenerState(i) != UnityEventCallState.Off).All(ok => ok);
    }

    private static void Guard(bool requireSaved)
    {
        var scene = SceneManager.GetActiveScene();
        if (EditorApplication.isPlayingOrWillChangePlaymode || scene.path != ScenePath || PrefabStageUtility.GetCurrentPrefabStage() != null)
            throw new InvalidOperationException("Demo2を開き、Play / Prefab Modeを終了してください。");
        if (requireSaved && scene.isDirty)
            throw new InvalidOperationException("未保存の編集があります。保存または取り消してから実行してください。");
    }

    private static List<Binding> Bindings()
    {
        var ui = DesktopExperienceBuilder.UI; var pc = ui.desktop;
        var experience = ui.GetComponentInChildren<DesktopExperience>(true);
        if (pc == null || experience == null || ui.navigator == null || ui.navigator.flow == null)
            throw new InvalidOperationException("既存のPC操作・ナビゲーター参照が不足しています。全体再生成は行いません。");
        var all = SceneManager.GetActiveScene().GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Button>(true)).ToArray();
        var bindings = new List<Binding>();
        void Add(UnityEngine.Object owner, string property, string fallbackName, params UnityAction[] calls)
        {
            var serialized = new SerializedObject(owner);
            var field = serialized.FindProperty(property);
            if (field == null) throw new InvalidOperationException("ボタン参照フィールドがありません: " + property);
            var current = field.objectReferenceValue as Button;
            var found = current;
            if (found == null)
            {
                var candidates = all.Where(b => b.name == fallbackName).ToArray();
                if (candidates.Length == 1) found = candidates[0];
            }
            bindings.Add(new Binding { owner = owner, property = property, label = owner.GetType().Name + "." + property,
                button = found, referencedButton = current, calls = calls });
        }
        Add(pc, nameof(pc.beginButton), "Begin conversation", pc.BeginConversation);
        Add(pc, nameof(pc.retryButton), "Retry microphone", pc.RetryMicrophone);
        Add(pc, nameof(pc.sendButton), "Send reply", pc.SendReply);
        Add(pc, nameof(pc.returnButton), "Return to reality", pc.ReturnToReality);
        Add(pc, nameof(pc.frontResetButton), "Reset door front", pc.ResetDoorFront);
        Add(pc, nameof(pc.frontConfirmButton), "Confirm closed door", pc.ConfirmDoorFront);
        var toggle = pc.toggleLabel != null ? pc.toggleLabel.GetComponentInParent<Button>() : null;
        bindings.Add(new Binding { label = "DesktopOperatorPanel.TogglePanel", button = toggle, referencedButton = toggle,
            calls = new UnityAction[] { pc.TogglePanel } });
        Add(experience, nameof(experience.enterButton), "Enter city", experience.EnterCity);
        Add(experience, nameof(experience.leaveButton), "Return to waiting", experience.ReturnToWaiting);
        var flow = ui.navigator.flow;
        Add(flow, nameof(flow.searchButton), "SearchButton", flow.interpreter.ApplyFromText, flow.mover.SearchAndMove);
        Add(flow, nameof(flow.showSceneButton), "Show current view", flow.ShowCurrentView);
        return bindings;
    }

    [MenuItem("Tools/Memory Demo/Repair/Audit Existing Demo2 Connections")]
    public static void Audit()
    {
        Guard(false);
        var report = new StringBuilder("Demo2 button connections (current Editor scene)\n");
        int issues = 0;
        foreach (var b in Bindings())
        {
            bool matches = b.Matches;
            if (!matches) issues++;
            report.AppendLine((matches ? "PASS " : "CHECK ") + b.label +
                " | field=" + (b.referencedButton != null ? b.referencedButton.name : "null") +
                " | existing object=" + (b.button != null ? b.button.name : "not found"));
            if (b.button == null) continue;
            for (int i = 0; i < b.button.onClick.GetPersistentEventCount(); i++)
            {
                var target = b.button.onClick.GetPersistentTarget(i);
                report.AppendLine("  " + i + ": " + (target != null ? target.GetType().Name : "null") + "." +
                    b.button.onClick.GetPersistentMethodName(i) + " / " + b.button.onClick.GetPersistentListenerState(i));
            }
        }
        Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
        File.WriteAllText(ReportPath, report.ToString());
        Debug.Log("[Demo2Connections] " + (issues == 0 ? "PASS" : "CHECK") + ": " + issues + " mismatches. " + ReportPath);
    }

    [MenuItem("Tools/Memory Demo/Repair/Reload Saved Demo2 And Audit")]
    public static void ReloadSaved()
    {
        Guard(true);
        EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        Audit();
        Debug.Log("[Demo2Connections] Reloaded the saved scene through EditorSceneManager. No scene file rewritten.");
    }

    [MenuItem("Tools/Memory Demo/Repair/Repair Existing Demo2 Button Connections")]
    public static void Repair()
    {
        Guard(true);
        // External copies may be newer than an Editor that has remained open for days.
        // Never save an older in-memory scene over the user's current file.
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        var changes = Bindings().Where(b => !b.Matches).ToArray();
        foreach (var b in changes)
        {
            if (b.button == null) throw new InvalidOperationException("既存のボタンが見つかりません: " + b.label);
            for (int i = 0; i < b.button.onClick.GetPersistentEventCount(); i++)
            {
                var target = b.button.onClick.GetPersistentTarget(i);
                string method = b.button.onClick.GetPersistentMethodName(i);
                if (target != null && !b.calls.Any(c => (UnityEngine.Object)c.Target == target && c.Method.Name == method))
                    throw new InvalidOperationException("独自のボタン接続を保持しました。個別確認が必要です: " + b.label + " / " + method);
            }
        }
        if (changes.Length == 0) { Audit(); Debug.Log("[Demo2Connections] Reload resolved the scene state; no repair or save needed."); return; }
        string backup = AssetDatabase.GenerateUniqueAssetPath("Assets/Scenes/MemoryDemoBackups/demo2_BeforeConnectionRepair_20261201.unity");
        if (!EditorSceneManager.SaveScene(scene, backup, true)) throw new IOException("変更前シーンを保存できません。");
        Undo.IncrementCurrentGroup(); int group = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Repair existing Demo2 button connections");
        try
        {
            foreach (var b in changes)
            {
                if (b.owner != null && b.referencedButton != b.button)
                {
                    Undo.RecordObject(b.owner, "Reconnect button field");
                    var serialized = new SerializedObject(b.owner);
                    serialized.FindProperty(b.property).objectReferenceValue = b.button;
                    serialized.ApplyModifiedProperties();
                }
                Undo.RecordObject(b.button, "Repair persistent button calls");
                for (int i = b.button.onClick.GetPersistentEventCount() - 1; i >= 0; i--)
                    UnityEventTools.RemovePersistentListener(b.button.onClick, i);
                foreach (var call in b.calls) UnityEventTools.AddPersistentListener(b.button.onClick, call);
                EditorUtility.SetDirty(b.button);
            }
            if (Bindings().Any(b => !b.Matches)) throw new InvalidOperationException("ボタンの修復後検証に失敗しました。");
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Demo2を保存できません。");
            Undo.CollapseUndoOperations(group);
            Audit();
            Debug.Log("[Demo2Connections] Repaired " + changes.Length + " existing button bindings. Layout, Quest and balloon settings retained.");
        }
        catch { Undo.RevertAllDownToGroup(group); throw; }
    }
}
