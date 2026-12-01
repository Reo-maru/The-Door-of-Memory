using System;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public static class MemoryGuideUIBuilder
{
    private const string ScenePath = "Assets/Scenes/demo2.unity";

    [MenuItem("Tools/Memory Demo/Add Memory Guide")]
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
        var canvas = scene.GetRootGameObjects().Single(x => x.name == "MemoryDemoUI").GetComponent<Canvas>();
        if (canvas.GetComponentInChildren<MemoryGuideController>(true) != null)
        {
            Debug.Log("Memory Guideは追加済みです。重複生成しません。");
            return;
        }
        var search = canvas.GetComponentsInChildren<Button>(true).Single(x => x.name == "SearchButton");
        // 名前だけで対象を推測せず、現在のOnClickが参照する実体へ接続します。
        var targets = Enumerable.Range(0, search.onClick.GetPersistentEventCount())
            .Select(search.onClick.GetPersistentTarget).ToArray();
        var mover = targets.OfType<PlaceSearchMover>().Single();
        var interpreter = targets.OfType<MemoryTextInterpreter>().Single();
        if (interpreter.timeController == null || interpreter.moodController == null)
            throw new InvalidOperationException("既存の時間帯・感情の接続を確認してください。");
        var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/Fonts/NotoSansJP-Medium SDF.asset");
        if (font == null) throw new InvalidOperationException("日本語フォントがありません。");

        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Add Memory Guide");
        try
        {
            var root = new GameObject("MemoryGuide", typeof(RectTransform));
            root.transform.SetParent(canvas.transform, false);
            Undo.RegisterCreatedObjectUndo(root, "Create Memory Guide");
            Stretch((RectTransform)root.transform);
            var voice = root.AddComponent<MacTextToSpeech>();
            var guide = root.AddComponent<MemoryGuideController>();
            var flow = root.AddComponent<DemoFlowController>();

            var panel = Rect("AICharacterPanel", root.transform, 0, 0, 1040, 440);
            panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(1, 0);
            panel.anchoredPosition = new Vector2(-48, 150);
            var background = panel.gameObject.AddComponent<Image>();
            background.color = new Color(0.055f, 0.075f, 0.13f, 0.96f);
            background.raycastTarget = false;
            var groupUI = panel.gameObject.AddComponent<CanvasGroup>();
            groupUI.blocksRaycasts = false;
            groupUI.interactable = false;
            groupUI.alpha = 0;

            var avatar = Rect("Avatar", panel, 28, 30, 116, 116);
            var disc = avatar.gameObject.AddComponent<Image>();
            disc.sprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd");
            disc.color = new Color(0.34f, 0.53f, 0.65f);
            disc.raycastTarget = false;
            var head = Rect("Head", avatar, 38, 21, 40, 40).gameObject.AddComponent<Image>();
            head.sprite = disc.sprite;
            head.color = new Color(0.87f, 0.94f, 1);
            head.raycastTarget = false;
            var body = Rect("Body", avatar, 26, 65, 64, 30).gameObject.AddComponent<Image>();
            body.sprite = disc.sprite;
            body.color = head.color;
            body.raycastTarget = false;

            Text("CharacterName", panel, "Memory Guide", font, 31, 172, 26, 830, 52);
            var dialogue = Text("DialogueText", panel, "記憶を読み取っています…", font, 27, 172, 100, 830, 250);
            dialogue.enableAutoSizing = true;
            dialogue.fontSizeMin = 23;
            dialogue.fontSizeMax = 27;
            var loading = Text("LoadingText", panel, "景色を探しています…", font, 22, 172, 372, 830, 45);
            loading.color = new Color(0.66f, 0.82f, 0.93f);

            guide.panel = groupUI;
            guide.dialogueText = dialogue;
            guide.loadingText = loading;
            guide.speech = voice;
            flow.mover = mover;
            flow.interpreter = interpreter;
            flow.guide = guide;
            flow.searchButton = search;
            panel.gameObject.SetActive(false);
            EditorSceneManager.MarkSceneDirty(scene);
            Selection.activeGameObject = root;
            Undo.CollapseUndoOperations(group);
            Debug.Log("Memory Guideを追加しました。既存OnClickは変更していません。シーンを保存してください。");
        }
        catch
        {
            Undo.RevertAllDownToGroup(group);
            throw;
        }
    }

    [MenuItem("Tools/Memory Demo/Remove Memory Guide")]
    public static void Remove()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        var scene = SceneManager.GetActiveScene();
        if (scene.path != ScenePath) return;
        foreach (var guide in scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<MemoryGuideController>(true)))
            Undo.DestroyObjectImmediate(guide.gameObject);
        EditorSceneManager.MarkSceneDirty(scene);
    }

    [MenuItem("Tools/Memory Demo/Validate Memory Guide")]
    public static void Validate()
    {
        string text = MemoryGuideController.BuildDialogue("渋谷スクランブル交差点", "高校時代によく行った。夕方で少し寂しい思い出。",
            MemoryEffectController.TimeStyle.Sunset, MemoryMoodController.MoodStyle.Lonely);
        if (!text.Contains("高校時代") || !text.Contains("夕方") || !text.Contains("寂しい")) throw new Exception("セリフ生成が一致しません。");
        var scene = SceneManager.GetActiveScene();
        var flow = scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<DemoFlowController>(true)).Single();
        if (flow.searchButton.onClick.GetPersistentEventCount() != 2 ||
            flow.searchButton.onClick.GetPersistentTarget(0) != flow.interpreter ||
            flow.searchButton.onClick.GetPersistentTarget(1) != flow.mover)
            throw new Exception("既存検索ボタンの接続が変わっています。");
        if (flow.guide.panel.blocksRaycasts || flow.guide.panel.GetComponentsInChildren<Graphic>(true).Any(x => x.raycastTarget))
            throw new Exception("案内UIがRaycastを遮断しています。");
        Debug.Log("Memory Guide validation passed: Japanese template / existing OnClick / non-blocking UI.");
    }

    [MenuItem("Tools/Memory Demo/Test Guide Acceptance in Play Mode")]
    public static void TestAcceptance()
    {
        if (!EditorApplication.isPlaying || SceneManager.GetActiveScene().path != ScenePath)
            throw new InvalidOperationException("Demo2のPlay Modeで実行してください。");
        var flow = SceneManager.GetActiveScene().GetRootGameObjects()
            .SelectMany(x => x.GetComponentsInChildren<DemoFlowController>()).Single();
        flow.mover.placeInput.text = "渋谷スクランブル交差点";
        flow.interpreter.memoryInput.text = "高校時代によく行った。夕方で少し寂しい思い出。";
        Action completed = null;
        completed = () =>
        {
            if (flow.loadingScreen != null) flow.loadingScreen.OnTransitionFinished -= completed;
            else flow.guide.OnHidden -= completed;
            // Flowのイベント処理がボタンを戻した後の状態をチェックします。
            EditorApplication.delayCall += () =>
            {
                if (flow == null || !EditorApplication.isPlaying) return;
                var camera = flow.mover.flyToController.GetComponent<CesiumForUnity.CesiumCameraController>();
                bool passed = flow.interpreter.timeController.timeStyle == MemoryEffectController.TimeStyle.Sunset &&
                    flow.interpreter.moodController.moodStyle == MemoryMoodController.MoodStyle.Lonely &&
                    flow.guide.dialogueText.text == "それでは、記憶の中へ。" &&
                    !flow.guide.IsVisible && !flow.guide.panel.gameObject.activeSelf &&
                    flow.searchButton.interactable && !flow.mover.IsSearching &&
                    camera != null && camera.enableMovement && camera.enableRotation &&
                    (flow.loadingScreen == null || !flow.loadingScreen.IsCovered);
                if (passed) Debug.Log("Memory Guide acceptance passed: Sunset / Lonely / farewell / hidden panel / restored button and camera.");
                else Debug.LogError("Memory Guide acceptance did not complete successfully. Check status and network.");
            };
        };
        if (flow.loadingScreen != null) flow.loadingScreen.OnTransitionFinished += completed;
        else flow.guide.OnHidden += completed;
        flow.searchButton.onClick.Invoke();
        Debug.Log("Memory Guide acceptance test started through the existing SearchButton OnClick.");
    }

    private static RectTransform Rect(string name, Transform parent, float x, float y, float w, float h)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
        rect.anchoredPosition = new Vector2(x, -y);
        rect.sizeDelta = new Vector2(w, h);
        return rect;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    private static TextMeshProUGUI Text(string name, Transform parent, string value,
        TMP_FontAsset font, float size, float x, float y, float w, float h)
    {
        var text = Rect(name, parent, x, y, w, h).gameObject.AddComponent<TextMeshProUGUI>();
        text.font = font;
        text.fontSize = size;
        text.text = value;
        text.color = new Color(0.93f, 0.95f, 1);
        text.raycastTarget = false;
        text.richText = false;
        return text;
    }
}
