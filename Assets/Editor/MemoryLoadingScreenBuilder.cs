using System;
using System.Collections.Generic;
using System.Collections;
using System.Linq;
using CesiumForUnity;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.Events;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public static class MemoryLoadingScreenBuilder
{
    private static readonly Color Gold = new Color(0.83f, 0.70f, 0.43f, 1);
    private static readonly Color Cream = new Color(0.96f, 0.93f, 0.84f, 1);
    private const string ScenePath = "Assets/Scenes/demo2.unity";
    private static EditorApplication.CallbackFunction recoveryCheckTick;

    [MenuItem("Tools/Memory Demo/Add Cinematic Loading Screen")]
    public static void Build()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || PrefabStageUtility.GetCurrentPrefabStage() != null)
            throw new InvalidOperationException("Play / Prefab Modeを終了してください。");
        var scene = SceneManager.GetActiveScene();
        if (scene.path != ScenePath)
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            scene = EditorSceneManager.OpenScene(ScenePath);
        }
        var flow = scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<DemoFlowController>(true)).Single();
        if (flow.loadingScreen != null)
        {
            ConfigureRecovery(flow);
            Selection.activeGameObject = flow.loadingScreen.gameObject;
            Debug.Log("既存の待機画面を更新しました。シーンを保存してください。");
            return;
        }
        var font = flow.guide.dialogueText.font;
        var demoCanvas = flow.GetComponentInParent<Canvas>();
        var camera = flow.mover.flyToController.GetComponent<CesiumCameraController>();
        if (font == null || camera == null || demoCanvas == null) throw new Exception("既存UIとカメラの参照を確認してください。");
        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Create Cinematic Loading Screen");
        try
        {
            var root = new GameObject("MemoryLoadingScreen", typeof(RectTransform), typeof(Canvas),
                typeof(CanvasScaler), typeof(MemoryLoadingScreen));
            SceneManager.MoveGameObjectToScene(root, scene);
            Undo.RegisterCreatedObjectUndo(root, "Create loading screen");
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            // 既存の操作UIより後ろ、3Dの街より手前。GraphicRaycasterは追加しません。
            canvas.sortingOrder = demoCanvas.sortingOrder - 1;
            var scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            var loading = root.GetComponent<MemoryLoadingScreen>();
            var veil = Box("OpaqueVeil", root.transform, 0, 0, 1920, 1080, new Color(0.025f, 0.04f, 0.075f, 1));
            Stretch(veil.rectTransform);
            loading.screen = veil.gameObject.AddComponent<CanvasGroup>();
            loading.screen.blocksRaycasts = false;
            loading.screen.interactable = false;

            var artwork = Rect("PortalArtwork", veil.transform, 0, 0, 1920, 1080);
            Stretch(artwork);
            loading.artwork = artwork.gameObject.AddComponent<CanvasGroup>();
            loading.artwork.blocksRaycasts = false;
            loading.artwork.interactable = false;

            var content = Rect("RightComposition", artwork, 0, 0, 1040, 1080);
            content.anchorMin = content.anchorMax = content.pivot = new Vector2(1, 1);
            content.anchoredPosition = new Vector2(-48, 0);
            Text("Eyebrow", content, "M E M O R Y   /   J O U R N E Y", font, 20, 0, 105, 1040, 32, Gold);
            loading.destinationText = Text("Destination", content, "まだ見ぬ、あの日の景色へ。", font, 38, 20, 155, 1000, 66, Cream);
            loading.destinationText.enableAutoSizing = true;
            loading.destinationText.fontSizeMin = 26;
            loading.destinationText.fontSizeMax = 38;
            var portal = Rect("Door", content, 395, 245, 250, 300);
            // 幅の異なる半透明の線を重ね、軽量な光の縁取りを作ります。
            Outline("OuterHalo", portal, -15, -15, 280, 330, 12, new Color(Gold.r, Gold.g, Gold.b, 0.035f));
            Outline("OuterFrame", portal, -7, -7, 264, 314, 1, new Color(Gold.r, Gold.g, Gold.b, 0.25f));
            Outline("MainFrame", portal, 0, 0, 250, 300, 2, Gold);
            Outline("InnerFrame", portal, 10, 10, 230, 280, 1, new Color(Gold.r, Gold.g, Gold.b, 0.35f));
            loading.leftDoor = Box("LeftDoor", portal, 12, 12, 112, 276, new Color(0.075f, 0.10f, 0.14f, 1)).rectTransform;
            loading.rightDoor = Box("RightDoor", portal, 126, 12, 112, 276, new Color(0.055f, 0.075f, 0.12f, 1)).rectTransform;
            Box("SeamGlow", portal, 119, 14, 12, 273, new Color(1, 0.85f, 0.53f, 0.08f));
            Box("Seam", portal, 124, 14, 2, 273, new Color(1, 0.9f, 0.67f));
            Box("Threshold", portal, -90, 315, 430, 1, new Color(Gold.r, Gold.g, Gold.b, 0.27f));
            Box("ThresholdInner", portal, -25, 321, 300, 1, new Color(Gold.r, Gold.g, Gold.b, 0.10f));

            var motes = new List<RectTransform>();
            for (int i = 0; i < 24; i++)
            {
                float x = 120 + ((i * 137) % 800);
                float y = 235 + ((i * 83) % 340);
                if (x > 380 && x < 660) x += 200;
                float size = i % 5 == 0 ? 4 : 2;
                motes.Add(Box("LightMote" + i, content, x, y, size, size,
                    new Color(Gold.r, Gold.g, Gold.b, i % 3 == 0 ? 0.7f : 0.25f)).rectTransform);
            }
            loading.motes = motes.ToArray();
            loading.stageText = Text("StageText", content, "場所と記憶を入力して、扉をひらく", font, 23, 0, 590, 1040, 36, Cream);
            loading.hintText = Text("HintText", content, "あなたの思い出が、次の旅の行き先になる。", font, 18, 0, 636, 1040, 36,
                new Color(0.60f, 0.66f, 0.74f));
            Box("ProgressTrack", content, 330, 688, 380, 2, new Color(1, 1, 1, 0.10f));
            loading.progressFill = Box("ProgressFill", content, 330, 688, 380, 2, Gold);
            loading.progressFill.type = Image.Type.Filled;
            loading.progressFill.fillMethod = Image.FillMethod.Horizontal;
            loading.progressFill.fillOrigin = 0;
            loading.progressFill.fillAmount = 0;
            // 塗りつぶしのためのUnity組み込み画像。外部素材は不要。
            loading.progressFill.sprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");
            loading.cameraController = camera;

            Undo.RecordObject(flow, "Connect loading transition");
            flow.loadingScreen = loading;
            flow.minimumArrivalWait = 3;
            flow.maximumArrivalWait = 12;
            EditorUtility.SetDirty(flow);
            PrefabUtility.RecordPrefabInstancePropertyModifications(flow);

            // 案内は待機画面の下部へ。既存参照・音声・OnClickはそのままです。
            Undo.RegisterFullObjectHierarchyUndo(flow.guide.panel.gameObject, "Fit guide below portal");
            var guideRect = (RectTransform)flow.guide.panel.transform;
            guideRect.sizeDelta = new Vector2(1040, 280);
            guideRect.anchoredPosition = new Vector2(-48, 55);
            SetRect(flow.guide.panel.transform.Find("Avatar") as RectTransform, 28, 24, 116, 116);
            SetRect(flow.guide.panel.transform.Find("CharacterName") as RectTransform, 172, 20, 830, 40);
            SetRect(flow.guide.dialogueText.rectTransform, 172, 74, 830, 160);
            SetRect(flow.guide.loadingText.rectTransform, 172, 235, 830, 36);
            ConfigureRecovery(flow);
            EditorSceneManager.MarkSceneDirty(scene);
            Selection.activeGameObject = root;
            Undo.CollapseUndoOperations(group);
            Debug.Log("待機画面を追加しました。背景を隠し、街の準備と案内完了後にフェードして公開します。シーンを保存してください。");
        }
        catch { Undo.RevertAllDownToGroup(group); throw; }
    }

    [MenuItem("Tools/Memory Demo/Apply Loading Recovery")]
    public static void ApplyRecovery()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode ||
            SceneManager.GetActiveScene().path != ScenePath)
            throw new InvalidOperationException("demo2を開き、Playを止めてください。");
        var flow = SceneManager.GetActiveScene().GetRootGameObjects()
            .SelectMany(x => x.GetComponentsInChildren<DemoFlowController>(true)).Single();
        if (flow.loadingScreen == null) throw new Exception("先に待機画面を追加してください。");
        ConfigureRecovery(flow);
        EditorSceneManager.SaveScene(flow.gameObject.scene);
        Validate();
        ValidateReadiness();
        Debug.Log("[MemoryLoading] Recovery applied and demo2 saved: soft wait 12s / manual reveal available.");
    }

    private static void ConfigureRecovery(DemoFlowController flow)
    {
        Undo.RecordObject(flow, "Configure loading recovery");
        flow.minimumArrivalWait = 3;
        flow.maximumArrivalWait = 12;
        if (flow.showSceneButton == null)
        {
            var canvas = flow.GetComponentInParent<Canvas>();
            var background = Box("ShowCurrentSceneButton", canvas.transform, 80, 868, 560, 54,
                new Color(0.16f, 0.22f, 0.28f, 1));
            Undo.RegisterCreatedObjectUndo(background.gameObject, "Add loading recovery button");
            background.raycastTarget = true;
            var button = background.gameObject.AddComponent<Button>();
            button.targetGraphic = background;
            var label = Text("Label", button.transform, "現在の景色を表示", flow.guide.dialogueText.font,
                24, 0, 0, 560, 54, Cream);
            label.raycastTarget = false;
            UnityEventTools.AddPersistentListener(button.onClick, flow.ShowCurrentView);
            flow.showSceneButton = button;
        }
        PrefabUtility.RecordPrefabInstancePropertyModifications(flow);
        EditorUtility.SetDirty(flow);
        EditorSceneManager.MarkSceneDirty(flow.gameObject.scene);
    }

    [MenuItem("Tools/Memory Demo/Validate Loading Readiness")]
    public static void ValidateReadiness()
    {
        if (DemoFlowController.ShouldReveal(2, 3, 12, 2, 2) ||
            DemoFlowController.ShouldReveal(60, 3, 12, 60, 0) ||
            DemoFlowController.ShouldReveal(12, 3, 12, 0, 1) ||
            DemoFlowController.ShouldReveal(8, 3, 12, 0, 5) ||
            !DemoFlowController.ShouldReveal(5, 3, 12, 2, 2) ||
            !DemoFlowController.ShouldReveal(12, 3, 12, 0, 2) ||
            !DemoFlowController.ShouldReveal(90, 3, 12, 0, 2))
            throw new Exception("読み込み判定の回帰テストが失敗しました。");
        Debug.Log("[MemoryLoading] Readiness regression passed (7 cases): minimum wait / empty view / unstable geometry / partial load / late arrival.");
    }

    [MenuItem("Tools/Memory Demo/Test Loading Recovery in Play Mode")]
    public static void TestRecovery()
    {
        if (!EditorApplication.isPlaying || SceneManager.GetActiveScene().path != ScenePath || recoveryCheckTick != null)
            throw new InvalidOperationException("demo2のPlay中、他のテストが動作していない状態で実行してください。");
        var flow = SceneManager.GetActiveScene().GetRootGameObjects()
            .SelectMany(x => x.GetComponentsInChildren<DemoFlowController>()).Single();
        if (flow.mover.IsSearching || flow.loadingScreen.IsCovered)
            throw new InvalidOperationException("一度検索して、街の表示が完了してから実行してください。");
        IEnumerator routine = RecoveryChecks(flow);
        recoveryCheckTick = () =>
        {
            try { if (EditorApplication.isPlaying && routine.MoveNext()) return; }
            catch (Exception e) { Debug.LogException(e); }
            (routine as IDisposable)?.Dispose();
            EditorApplication.update -= recoveryCheckTick;
            recoveryCheckTick = null;
        };
        EditorApplication.update += recoveryCheckTick;
    }

    private static IEnumerator RecoveryChecks(DemoFlowController flow)
    {
        var tiles = flow.mover.surfaceTileset;
        float minimum = flow.minimumArrivalWait, maximum = flow.maximumArrivalWait;
        try
        {
            flow.minimumArrivalWait = 0;
            flow.maximumArrivalWait = 0.5f;
            flow.mover.surfaceTileset = null; // 通信で街データが未到着の状態を再現
            flow.SendMessage("SearchStarted", "復帰テスト");
            flow.SendMessage("MoveCompleted");
            double deadline = EditorApplication.timeSinceStartup + 2;
            while (EditorApplication.timeSinceStartup < deadline) yield return null;
            Require(flow.loadingScreen.IsCovered && flow.showSceneButton.gameObject.activeSelf,
                "街データ未到着時に暗幕と手動表示ボタンが必要です。");
            flow.showSceneButton.onClick.Invoke();
            deadline = EditorApplication.timeSinceStartup + 5;
            while (flow.loadingScreen.IsCovered && EditorApplication.timeSinceStartup < deadline) yield return null;
            Require(!flow.loadingScreen.IsCovered && !flow.guide.IsVisible && flow.searchButton.interactable &&
                flow.loadingScreen.cameraController.enableMovement && flow.loadingScreen.cameraController.enableRotation,
                "手動表示後の暗幕・入力復帰が失敗しました。");
            Debug.Log("[MemoryLoading] Manual recovery passed: missing data / actual button OnClick / veil removed / controls restored.");

            flow.SendMessage("SearchStarted", "遅れて届く街のテスト");
            flow.SendMessage("MoveCompleted");
            flow.guide.StopAllCoroutines();
            flow.guide.HideImmediately();
            flow.SendMessage("GuideHidden");
            deadline = EditorApplication.timeSinceStartup + 1;
            while (EditorApplication.timeSinceStartup < deadline) yield return null;
            Require(flow.loadingScreen.IsCovered, "街データなしで自動公開してはいけません。");
            flow.mover.surfaceTileset = tiles;
            deadline = EditorApplication.timeSinceStartup + 8;
            while (flow.loadingScreen.IsCovered && EditorApplication.timeSinceStartup < deadline) yield return null;
            Require(!flow.loadingScreen.IsCovered && flow.searchButton.interactable &&
                !flow.showSceneButton.gameObject.activeSelf, "案内終了後に届いた街を表示できませんでした。");
            Debug.Log("[MemoryLoading] Late arrival recovery passed: guide already hidden / polling continued / automatic reveal.");

            flow.SendMessage("SearchStarted", "失敗からの復帰テスト");
            flow.SendMessage("Failed", "テスト用の検索失敗");
            flow.showSceneButton.onClick.Invoke();
            deadline = EditorApplication.timeSinceStartup + 5;
            while (flow.loadingScreen.IsCovered && EditorApplication.timeSinceStartup < deadline) yield return null;
            Require(!flow.loadingScreen.IsCovered && flow.searchButton.interactable,
                "検索失敗後に現在位置の景色を表示できませんでした。");
            Debug.Log("[MemoryLoading] Failure recovery passed: failed search / manual reveal of current location.");
        }
        finally
        {
            if (flow != null)
            {
                flow.minimumArrivalWait = minimum;
                flow.maximumArrivalWait = maximum;
                flow.mover.surfaceTileset = tiles;
                flow.guide.StopAllCoroutines();
                flow.guide.HideImmediately();
                if (flow.loadingScreen.IsCovered)
                {
                    flow.showSceneButton.gameObject.SetActive(true);
                    flow.showSceneButton.onClick.Invoke();
                }
            }
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception("[MemoryLoading] Regression failed: " + message);
    }

    [MenuItem("Tools/Memory Demo/Validate Cinematic Loading Screen")]
    public static void Validate()
    {
        var flow = SceneManager.GetActiveScene().GetRootGameObjects()
            .SelectMany(x => x.GetComponentsInChildren<DemoFlowController>(true)).Single();
        var loading = flow.loadingScreen;
        if (loading == null || loading.screen.GetComponent<Image>().color.a < 1)
            throw new Exception("不透明な待機背景がありません。");
        if (loading.GetComponent<Canvas>().sortingOrder >= flow.GetComponentInParent<Canvas>().sortingOrder)
            throw new Exception("操作UIより手前に待機背景があります。");
        if (loading.GetComponent<GraphicRaycaster>() != null || loading.screen.blocksRaycasts ||
            loading.GetComponentsInChildren<Graphic>(true).Any(x => x.raycastTarget))
            throw new Exception("待機画面が入力を遮っています。");
        if (flow.showSceneButton == null || !flow.showSceneButton.targetGraphic.raycastTarget ||
            flow.showSceneButton.onClick.GetPersistentEventCount() != 1 ||
            flow.showSceneButton.onClick.GetPersistentTarget(0) != flow ||
            flow.showSceneButton.onClick.GetPersistentMethodName(0) != nameof(DemoFlowController.ShowCurrentView))
            throw new Exception("暗幕を閉じるボタンの接続がありません。");
        Debug.Log("[MemoryLoading] Validation passed: opaque background / controls above / no raycast blocking.");
    }

    private static RectTransform Rect(string name, Transform parent, float x, float y, float w, float h)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
        SetRect(rect, x, y, w, h);
        return rect;
    }

    private static void SetRect(RectTransform rect, float x, float y, float w, float h)
    {
        if (rect == null) return;
        rect.anchoredPosition = new Vector2(x, -y);
        rect.sizeDelta = new Vector2(w, h);
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    private static Image Box(string name, Transform parent, float x, float y, float w, float h, Color color)
    {
        var image = Rect(name, parent, x, y, w, h).gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    private static void Outline(string name, Transform parent, float x, float y, float w, float h, float line, Color color)
    {
        var rect = Rect(name, parent, x, y, w, h);
        Box("Top", rect, 0, 0, w, line, color);
        Box("Left", rect, 0, 0, line, h, color);
        Box("Right", rect, w - line, 0, line, h, color);
        Box("Bottom", rect, 0, h - line, w, line, color);
    }

    private static TextMeshProUGUI Text(string name, Transform parent, string value, TMP_FontAsset font,
        float size, float x, float y, float w, float h, Color color)
    {
        var text = Rect(name, parent, x, y, w, h).gameObject.AddComponent<TextMeshProUGUI>();
        text.text = value;
        text.font = font;
        text.fontSize = size;
        text.alignment = TextAlignmentOptions.Center;
        text.color = color;
        text.raycastTarget = false;
        text.richText = false;
        return text;
    }
}
