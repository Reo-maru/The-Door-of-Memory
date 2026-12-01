using System;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem.UI;
#endif

/// <summary>Tools > Memory Demo > Build PC Demo UI で実行します。</summary>
public static class DemoUIBuilder
{
    private const string RootName = "MemoryDemoUI";
    private const string DemoScenePath = "Assets/Scenes/demo2.unity";
    private static readonly Color Ink = new Color(0.91f, 0.94f, 0.97f);

    [MenuItem("Tools/Memory Demo/Build PC Demo UI")]
    public static void Build()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (PrefabStageUtility.GetCurrentPrefabStage() != null)
        {
            Debug.LogError("Prefab Modeを閉じて、デモ用シーンを開いてください。");
            return;
        }
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(DemoScenePath) == null)
        {
            Debug.LogError("対象シーンがありません: " + DemoScenePath);
            return;
        }
        Scene scene = SceneManager.GetActiveScene();
        if (scene.path != DemoScenePath)
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            scene = EditorSceneManager.OpenScene(DemoScenePath, OpenSceneMode.Single);
        }
        var existing = InScene<MemoryGameManager>(scene);
        if (existing.Length > 0 || scene.GetRootGameObjects().Any(x => x.name == RootName))
        {
            Debug.LogWarning("デモUIは生成済みです。再生成する場合は生成操作をUndoしてください。");
            if (existing.Length > 0) Selection.activeGameObject = existing[0].gameObject;
            return;
        }
        var movers = InScene<PlaceSearchMover>(scene)
            .Where(x => x.isActiveAndEnabled && x.flyToController != null).ToArray();
        var interpreters = InScene<MemoryTextInterpreter>(scene)
            .Where(x => x.isActiveAndEnabled).ToArray();
        if (movers.Length != 1 || interpreters.Length != 1)
        {
            Debug.LogError("Demo2に、Fly To Controller設定済みの有効なPlaceSearchMoverと、有効なMemoryTextInterpreterがそれぞれ1個必要です。");
            return;
        }
        var mover = movers[0];
        var interpreter = interpreters[0];
        if (!mover.isActiveAndEnabled || !interpreter.isActiveAndEnabled ||
            mover.flyToController == null || interpreter.timeController == null || interpreter.moodController == null)
        {
            Debug.LogError("検索・解析コンポーネントを有効にし、Fly To Controller / Time Controller / Mood Controller を設定してください。");
            return;
        }
        var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/Fonts/NotoSansJP-Medium SDF.asset");
        if (font == null)
        {
            Debug.LogError("Assets/Fonts/NotoSansJP-Medium SDF.asset に日本語TMPフォントを配置してください。");
            return;
        }
        var eventSystems = UnityEngine.Object.FindObjectsByType<EventSystem>(FindObjectsSortMode.None)
            .Where(x => x.isActiveAndEnabled).ToArray();
        if (eventSystems.Length > 1)
        {
            Debug.LogError("有効なEventSystemが複数あります。1個にしてから生成してください。");
            return;
        }
        if (eventSystems.Length == 1 && !HasPCInputModule(eventSystems[0]))
        {
            Debug.LogError("既存EventSystemに、現在のInput設定に対応したPC用Input Moduleを設定してください。");
            return;
        }

        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Build Memory Demo UI");
        try
        {
            var root = new GameObject(RootName, typeof(RectTransform), typeof(Canvas),
                typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(MemoryGameManager));
            SceneManager.MoveGameObjectToScene(root, scene);
            Undo.RegisterCreatedObjectUndo(root, "Create demo UI");
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;
            var scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            var panel = Rect("ControlPanel", root.transform, 48, 48, 600, 984);
            var background = panel.gameObject.AddComponent<Image>();
            background.color = new Color(0.035f, 0.06f, 0.10f, 0.94f);
            background.raycastTarget = false;
            Label("Title", panel, "記憶の扉", font, 42, 32, 32, 536, 72);
            Label("PlaceLabel", panel, "思い出の場所", font, 24, 32, 130, 536, 36);
            var place = Input("PlaceInput", panel, "例：京都駅", font, 32, 176, 536, 68, false);
            Label("MemoryLabel", panel, "その場所での記憶", font, 24, 32, 276, 536, 36);
            var memory = Input("MemoryInput", panel, "例：夕焼けを見た、懐かしい思い出", font, 32, 322, 536, 180, true);
            var search = Button("SearchButton", panel, "記憶の場所へ行く", font, 32, 534, 536, 76);
            var status = Label("StatusText", panel, "場所と記憶を入力してください", font, 22, 32, 636, 536, 132);
            var interpretation = Label("InterpretationText", panel, "", font, 20, 32, 784, 536, 64);
            var restart = Button("RestartButton", panel, "リスタート", font, 32, 884, 536, 64);

            var count = Label("FragmentCountText", root.transform, "記憶のかけら 0 / 3", font, 30, 0, 0, 580, 64);
            AnchorRight(count.rectTransform, 48, 48, 580, 64);
            count.alignment = TextAlignmentOptions.MidlineRight;
            var complete = Label("MemoryComplete", root.transform, "MEMORY COMPLETE", font, 40, 0, 0, 700, 90);
            AnchorRight(complete.rectTransform, 48, 128, 700, 90);
            complete.alignment = TextAlignmentOptions.MidlineRight;
            complete.color = new Color(0.95f, 0.81f, 0.48f);
            complete.gameObject.SetActive(false);

            var manager = root.GetComponent<MemoryGameManager>();
            manager.fragmentCountText = count;
            manager.completionDisplay = complete.gameObject;
            manager.statusText = status;
            Undo.RecordObjects(new UnityEngine.Object[] { mover, interpreter }, "Connect demo UI");
            place.text = mover.placeInput != null ? mover.placeInput.text : "";
            memory.text = interpreter.memoryInput != null ? interpreter.memoryInput.text : "";
            // 旧UIを残したまま非表示にします。生成操作のUndoで元に戻ります。
            HideOldUI(mover.placeInput);
            HideOldUI(mover.statusText);
            HideOldUI(interpreter.memoryInput);
            HideOldUI(interpreter.statusText);
            foreach (var oldButton in InScene<Button>(scene))
            {
                if (oldButton.transform.IsChildOf(root.transform)) continue;
                for (int i = 0; i < oldButton.onClick.GetPersistentEventCount(); i++)
                {
                    var target = oldButton.onClick.GetPersistentTarget(i);
                    if (target == mover || target == interpreter)
                    {
                        HideOldUI(oldButton);
                        break;
                    }
                }
            }
            mover.placeInput = place;
            mover.statusText = status;
            interpreter.memoryInput = memory;
            interpreter.statusText = interpretation;
            // Inspectorに保存される接続。既存の他のボタンは変更しません。
            UnityEventTools.AddPersistentListener(search.onClick, interpreter.ApplyFromText);
            UnityEventTools.AddPersistentListener(search.onClick, mover.SearchAndMove);
            UnityEventTools.AddPersistentListener(restart.onClick, manager.RestartDemo);
            PrefabUtility.RecordPrefabInstancePropertyModifications(mover);
            PrefabUtility.RecordPrefabInstancePropertyModifications(interpreter);
            EditorUtility.SetDirty(mover);
            EditorUtility.SetDirty(interpreter);
            if (eventSystems.Length == 0)
            {
                var events = new GameObject("DemoEventSystem", typeof(EventSystem));
                SceneManager.MoveGameObjectToScene(events, scene);
                Undo.RegisterCreatedObjectUndo(events, "Create EventSystem");
#if ENABLE_INPUT_SYSTEM
                Undo.AddComponent<InputSystemUIInputModule>(events);
#else
                Undo.AddComponent<StandaloneInputModule>(events);
#endif
            }
            EditorSceneManager.MarkSceneDirty(scene);
            Selection.activeGameObject = root;
            Undo.CollapseUndoOperations(group);
            Debug.Log("デモUIを生成しました。シーンを保存してください。取り消しはUndoで行えます。", root);
        }
        catch (Exception exception)
        {
            Undo.RevertAllDownToGroup(group);
            Debug.LogException(exception);
        }
    }

    private static T[] InScene<T>(Scene scene) where T : Component =>
        scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<T>(true)).ToArray();

    private static void HideOldUI(Component component)
    {
        if (component == null || !component.gameObject.activeSelf) return;
        // 同じオブジェクト上の既存ロジックまで無効化しないためのガード。
        if (component.GetComponent<PlaceSearchMover>() != null ||
            component.GetComponent<MemoryTextInterpreter>() != null) return;
        Undo.RecordObject(component.gameObject, "Hide previous UI");
        component.gameObject.SetActive(false);
        PrefabUtility.RecordPrefabInstancePropertyModifications(component.gameObject);
    }

    private static bool HasPCInputModule(EventSystem events)
    {
#if ENABLE_INPUT_SYSTEM
        if (events.GetComponents<InputSystemUIInputModule>().Any(x => x.isActiveAndEnabled)) return true;
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
        if (events.GetComponents<StandaloneInputModule>().Any(x => x.isActiveAndEnabled)) return true;
#endif
        return false;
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

    private static void AnchorRight(RectTransform rect, float right, float top, float w, float h)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one;
        rect.anchoredPosition = new Vector2(-right, -top);
        rect.sizeDelta = new Vector2(w, h);
    }

    private static void Stretch(RectTransform rect, float padding)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(padding, padding);
        rect.offsetMax = new Vector2(-padding, -padding);
    }

    private static TextMeshProUGUI Label(string name, Transform parent, string value,
        TMP_FontAsset font, float size, float x, float y, float w, float h)
    {
        var text = Rect(name, parent, x, y, w, h).gameObject.AddComponent<TextMeshProUGUI>();
        text.font = font;
        text.text = value;
        text.fontSize = size;
        text.color = Ink;
        text.raycastTarget = false;
        text.overflowMode = TextOverflowModes.Ellipsis;
        return text;
    }

    private static TMP_InputField Input(string name, Transform parent, string hint,
        TMP_FontAsset font, float x, float y, float w, float h, bool multiline)
    {
        var rect = Rect(name, parent, x, y, w, h);
        var image = rect.gameObject.AddComponent<Image>();
        image.color = new Color(0.13f, 0.18f, 0.24f);
        image.raycastTarget = true;
        var input = rect.gameObject.AddComponent<TMP_InputField>();
        var viewport = Rect("Text Area", rect, 0, 0, w, h);
        Stretch(viewport, 14);
        viewport.gameObject.AddComponent<RectMask2D>();
        var text = Label("Text", viewport, "", font, 25, 0, 0, w, h);
        Stretch(text.rectTransform, 0);
        text.richText = false;
        text.overflowMode = TextOverflowModes.Overflow;
        var placeholder = Label("Placeholder", viewport, hint, font, 23, 0, 0, w, h);
        Stretch(placeholder.rectTransform, 0);
        placeholder.color = new Color(0.6f, 0.66f, 0.73f);
        input.textViewport = viewport;
        input.textComponent = text;
        input.placeholder = placeholder;
        input.targetGraphic = image;
        input.lineType = multiline ? TMP_InputField.LineType.MultiLineNewline : TMP_InputField.LineType.SingleLine;
        input.characterLimit = multiline ? 1000 : 200;
        input.customCaretColor = true;
        input.caretColor = Ink;
        return input;
    }

    private static Button Button(string name, Transform parent, string caption,
        TMP_FontAsset font, float x, float y, float w, float h)
    {
        var rect = Rect(name, parent, x, y, w, h);
        var image = rect.gameObject.AddComponent<Image>();
        image.color = new Color(0.20f, 0.38f, 0.44f);
        image.raycastTarget = true;
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        var label = Label("Label", rect, caption, font, 27, 0, 0, w, h);
        Stretch(label.rectTransform, 8);
        label.alignment = TextAlignmentOptions.Center;
        return button;
    }
}
