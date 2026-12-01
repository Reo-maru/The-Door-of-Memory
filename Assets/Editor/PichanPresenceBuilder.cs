using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>実物ドア展示を、操作パネルではなくナビゲーターとの会話で始める。</summary>
public static class PichanPresenceBuilder
{
    [MenuItem("Tools/Memory Demo/Door/Setup Pichan Only Exhibition")]
    public static void Setup()
    {
        var scene = SceneManager.GetActiveScene();
        if (EditorApplication.isPlayingOrWillChangePlaymode || scene.path != "Assets/Scenes/demo2.unity" ||
            scene.isDirty || PrefabStageUtility.GetCurrentPrefabStage() != null)
            throw new InvalidOperationException("Demo2を保存し、Play / Prefab Modeを終了してください。");
        var ui = DesktopExperienceBuilder.UI;
        var nav = ui.navigator;
        if (!ui.characterOnlyPresentation)
        {
            string backup = AssetDatabase.GenerateUniqueAssetPath("Assets/Scenes/MemoryDemoBackups/demo2_BeforePichanOnly.unity");
            if (!EditorSceneManager.SaveScene(scene, backup, true)) throw new Exception("変更前のDemo2を保存できません。");
        }
        Undo.IncrementCurrentGroup(); int group = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Show Pichan without participant UI");
        try
        {
            Undo.RecordObjects(new UnityEngine.Object[] { ui, nav, ui.portal, ui.welcomeCanvas,
                nav.dialogue, nav.microphoneStatus, ui.portal.headsetStatus, ui.headsetCaption.gameObject }, "Configure exhibition presentation");
            ui.characterOnlyPresentation = true; ui.showOperatorOnStart = false;
            ui.welcomeCanvas.enabled = false;
            ui.headsetCaption.gameObject.SetActive(false);
            nav.dialogue.enabled = nav.microphoneStatus.enabled = ui.portal.headsetStatus.enabled = false;
            nav.automaticStart = true; nav.handsFreeDesktop = true; nav.voiceOnlyGuidance = true;
            nav.maximumAutomaticVoiceRetries = 2;
            ui.portal.experienceMode = TrackedDoorPortal.ExperienceMode.PhysicalDoor;
            ui.portal.desktopSimulation = false;
            var presence = nav.GetComponent<PichanConversationPresence>();
            if (presence == null) presence = Undo.AddComponent<PichanConversationPresence>(nav.gameObject);
            Undo.RecordObject(presence, "Connect visitor facing"); presence.navigator = nav;
            var pc = ui.GetComponentInChildren<DesktopExperience>(true);
            Undo.RecordObjects(new UnityEngine.Object[] { pc.desktopToolbar, pc.portrait.gameObject }, "Hide PC toolbar in exhibition");
            pc.desktopToolbar.SetActive(false); pc.portrait.gameObject.SetActive(false);
            // 出典は街の画像側に残し、操作ボタンを隠しても読めるようにする。
            var creditRect = ui.desktop.previewCredits.rectTransform;
            Undo.SetTransformParent(creditRect, ui.desktop.previewCanvas.transform, "Keep map attribution with map");
            Undo.RecordObject(creditRect, "Position map attribution");
            creditRect.anchorMin = creditRect.anchorMax = creditRect.pivot = new Vector2(0, 1);
            creditRect.anchoredPosition = new Vector2(688, -976); creditRect.sizeDelta = new Vector2(1184, 90);
            Undo.RecordObjects(ui.operatorCanvases.Cast<UnityEngine.Object>().Concat(ui.operatorRaycasters)
                .Concat(new UnityEngine.Object[] { ui.operatorCamera, ui.desktop.controlsCanvas, ui.desktop.previewCanvas,
                    ui.desktop.controlsCanvas.GetComponent<UnityEngine.UI.GraphicRaycaster>() }).ToArray(), "Hide operator panels");
            ui.SetOperatorVisible(false);
            EditorUtility.SetDirty(ui); EditorUtility.SetDirty(nav); EditorUtility.SetDirty(ui.portal); EditorUtility.SetDirty(presence);
            EditorSceneManager.MarkSceneDirty(scene);
            Validate();
            if (!EditorSceneManager.SaveScene(scene)) throw new Exception("Demo2の保存に失敗しました。");
            Undo.CollapseUndoOperations(group);
            EditorSceneManager.OpenScene(scene.path, OpenSceneMode.Single);
            Validate();
            Debug.Log("[PichanPresence] Saved physical door exhibition. Pichan only; F2 opens staff controls. Hardware remains untested.");
        }
        catch { Undo.RevertAllDownToGroup(group); throw; }
    }

    [MenuItem("Tools/Memory Demo/Door/Validate Pichan Only Exhibition")]
    public static void Validate()
    {
        var ui = DesktopExperienceBuilder.UI; var nav = ui.navigator;
        if (!ui.characterOnlyPresentation || ui.showOperatorOnStart || ui.welcomeCanvas.enabled ||
            nav.dialogue.enabled || nav.microphoneStatus.enabled || ui.portal.headsetStatus.enabled || ui.headsetCaption.gameObject.activeSelf)
            throw new Exception("体験者用UIが残っています。");
        if (!nav.automaticStart || !nav.voiceOnlyGuidance || nav.GetComponent<PichanConversationPresence>()?.navigator != nav)
            throw new Exception("ぴーちゃんの会話・向きの接続が不足しています。");
        if (ui.operatorCanvases.Any(c => c.enabled) || ui.operatorRaycasters.Any(r => r.enabled) || ui.desktop.controlsCanvas.enabled ||
            ui.desktop.controlsCanvas.GetComponent<UnityEngine.UI.GraphicRaycaster>().enabled)
            throw new Exception("スタッフ用UIが初期表示されています。");
        if (ui.desktop.previewCredits.transform.parent != ui.desktop.previewCanvas.transform)
            throw new Exception("街の出典表示が未接続です。");
        if (EditorSceneManager.DetectCrossSceneReferences(SceneManager.GetActiveScene())) throw new Exception("シーン間の保存参照があります。");
        DesktopExperienceBuilder.Validate(); PichanVoiceBuilder.Validate(); DoorPortalBuilder.Validate();
        Debug.Log("[PichanPresence] PASS: hidden panels, visitor facing, voice-only prompts, original T265 and door wiring.");
    }
}
