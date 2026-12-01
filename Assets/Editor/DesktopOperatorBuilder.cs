using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>既存の検索入力を残し、PC専用の会話操作をEditor APIで追加する。</summary>
public static class DesktopOperatorBuilder
{
    private static readonly Color Ink = new Color(.9f,.95f,.96f);
    private static readonly Color Accent = new Color(.45f,.92f,.8f);
    private static PassthroughWelcomeUI FindUI() => SceneManager.GetActiveScene().GetRootGameObjects()
        .SelectMany(r=>r.GetComponentsInChildren<PassthroughWelcomeUI>(true)).Single();

    [MenuItem("Tools/Memory Demo/Door/Setup PC Operator Controls")]
    public static void Setup()
    {
        var scene=SceneManager.GetActiveScene();
        if(EditorApplication.isPlayingOrWillChangePlaymode || scene.path!="Assets/Scenes/demo2.unity" || PrefabStageUtility.GetCurrentPrefabStage()!=null)
            throw new InvalidOperationException("Demo2を開き、Play / Prefab Modeを終了してください。");
        var ui=FindUI();
        if(ui.desktop!=null)
        {
            EnsureDoorFrontButtons(ui.desktop);
            RefreshLayout(ui);ui.SetOperatorVisible(ui.showOperatorOnStart);Validate();
            EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);
            Selection.activeGameObject=ui.desktop.gameObject;return;
        }
        string backup="Assets/Scenes/MemoryDemoBackups/demo2_BeforePCControls.unity";
        if(!File.Exists(backup) && !EditorSceneManager.SaveScene(scene,backup,true))throw new Exception("バックアップできません。");
        Undo.IncrementCurrentGroup();int group=Undo.GetCurrentGroup();Undo.SetCurrentGroupName("Add PC operator controls");
        try
        {
            int layer=LayerMask.NameToLayer("MemoryOperatorUI");
            if(layer<0)throw new Exception("PC用レイヤーがありません。");
            var font=ui.navigator.dialogue.font;
            var canvas=MakeCanvas("PC Conversation Controls",ui.transform,ui.operatorCamera,110,layer);
            var desktop=Undo.AddComponent<DesktopOperatorPanel>(canvas.gameObject);
            desktop.welcome=ui;desktop.controlsCanvas=canvas;
            var preview=MakeCanvas("PC City Preview",ui.transform,ui.operatorCamera,98,layer);
            // このCanvasは入力を受けず、既存ローディング幕と検索パネルの後ろに描画。
            Undo.DestroyObjectImmediate(preview.GetComponent<GraphicRaycaster>());
            desktop.previewCanvas=preview;
            var imageRect=Rect("City image",preview.transform,0,0,1920,1080,layer);
            imageRect.anchorMin=Vector2.zero;imageRect.anchorMax=Vector2.one;imageRect.offsetMin=imageRect.offsetMax=Vector2.zero;
            desktop.cityPreview=Undo.AddComponent<RawImage>(imageRect.gameObject);
            desktop.cityPreview.raycastTarget=false;desktop.cityPreview.enabled=false;
            desktop.previewAspect=Undo.AddComponent<AspectRatioFitter>(imageRect.gameObject);
            desktop.previewAspect.aspectMode=AspectRatioFitter.AspectMode.FitInParent;desktop.previewAspect.aspectRatio=1;
            var hint=Label("Preview hint",canvas.transform,"PC操作から会話や場所検索をはじめてください",font,22,688,978,1184,62,Ink,layer);
            hint.alignment=TextAlignmentOptions.Center;desktop.previewHint=hint;
            var toggle=Button("Toggle PC panel",canvas.transform,"景色を大きく表示  /  F2",font,688,48,480,64,layer);
            desktop.toggleLabel=toggle.GetComponentInChildren<TMP_Text>();
            UnityEventTools.AddPersistentListener(toggle.onClick,desktop.TogglePanel);
            EnsureDoorFrontButtons(desktop);

            var panel=Rect("Conversation panel",canvas.transform,688,140,1184,820,layer);
            desktop.conversationPanel=panel.gameObject;
            Box("Background",panel,0,0,1184,820,new Color(.025f,.05f,.075f,1),layer);
            Box("Accent",panel,0,0,5,820,Accent,layer);
            Label("Kicker",panel,"PC OPERATOR  /  記憶の案内役",font,22,36,26,1112,40,Accent,layer);
            desktop.stage=Label("Stage",panel,PassthroughWelcomeUI.StageText(DoorConversationSession.Step.Place),font,32,36,78,1112,54,Ink,layer);
            desktop.prompt=Label("Prompt",panel,DoorConversationSession.OpeningPrompt,font,27,36,146,1112,154,Ink,layer);
            desktop.prompt.enableAutoSizing=true;desktop.prompt.fontSizeMin=20;desktop.prompt.fontSizeMax=27;
            desktop.beginButton=Button("Begin conversation",panel,"会話をはじめる",font,36,316,350,64,layer);
            desktop.retryButton=Button("Retry microphone",panel,"マイクを再試行",font,410,316,350,64,layer);
            desktop.returnButton=Button("Return to reality",panel,"現実へ戻す",font,784,316,364,64,layer);
            UnityEventTools.AddPersistentListener(desktop.beginButton.onClick,desktop.BeginConversation);
            UnityEventTools.AddPersistentListener(desktop.retryButton.onClick,desktop.RetryMicrophone);
            UnityEventTools.AddPersistentListener(desktop.returnButton.onClick,desktop.ReturnToReality);
            Label("Reply label",panel,"文字で返答する",font,23,36,404,1112,36,Accent,layer);
            desktop.replyInput=Input(panel,font,36,450,1112,100,layer);
            desktop.sendButton=Button("Send reply",panel,"返答を送る",font,828,570,320,64,layer);
            UnityEventTools.AddPersistentListener(desktop.sendButton.onClick,desktop.SendReply);
            Label("Reply hint",panel,DoorConversationSession.ReplyHint,font,21,36,570,760,64,new Color(.65f,.76f,.8f),layer);
            Box("Divider",panel,36,660,1112,1,new Color(.4f,.7f,.7f,.3f),layer);
            desktop.voiceStatus=Label("Voice status",panel,"文字での返答は、マイクやQuestが未接続でも使えます。",font,20,36,680,1112,64,Ink,layer);
            desktop.equipmentStatus=Label("Equipment status",panel,"ドア・Quest：Play中に接続状態を表示します。",font,19,36,752,1112,50,new Color(.7f,.8f,.84f),layer);

            Undo.RecordObject(ui,"Enable PC controls on startup");ui.desktop=desktop;ui.showOperatorOnStart=true;
            RefreshLayout(ui);
            Undo.RecordObjects(ui.operatorCanvases.Cast<UnityEngine.Object>().Concat(ui.operatorRaycasters).Append(ui.operatorCamera).ToArray(),"Show PC controls");
            ui.SetOperatorVisible(true);
            foreach(var rect in new[]{canvas.GetComponent<RectTransform>(),preview.GetComponent<RectTransform>()})Undo.RecordObject(rect,"PC canvas sizing");
            EditorUtility.SetDirty(ui);EditorSceneManager.MarkSceneDirty(scene);
            Validate();
            if(!EditorSceneManager.SaveScene(scene))throw new Exception("Demo2を保存できません。");
            Undo.CollapseUndoOperations(group);Selection.activeGameObject=desktop.gameObject;
            Debug.Log("[DesktopOperator] Demo2 saved: mouse controls / typed conversation / PC-only city preview.");
        }
        catch { Undo.RevertAllDownToGroup(group);throw; }
    }

    private static void EnsureDoorFrontButtons(DesktopOperatorPanel panel)
    {
        var canvas = panel.controlsCanvas;
        var font = panel.toggleLabel.font;
        if (panel.frontResetButton != null && panel.frontConfirmButton != null) return;
        Undo.RecordObject(panel, "Add PC door alignment controls");
        if (panel.frontResetButton == null)
        {
            panel.frontResetButton = Button("Reset door front", canvas.transform, "ドアの正面リセット", font,
                1188, 48, 320, 64, canvas.gameObject.layer);
            UnityEventTools.AddPersistentListener(panel.frontResetButton.onClick, panel.ResetDoorFront);
        }
        if (panel.frontConfirmButton == null)
        {
            panel.frontConfirmButton = Button("Confirm closed door", canvas.transform, "閉扉と枠を確認して確定", font,
                1528, 48, 344, 64, canvas.gameObject.layer);
            UnityEventTools.AddPersistentListener(panel.frontConfirmButton.onClick, panel.ConfirmDoorFront);
            panel.frontConfirmButton.gameObject.SetActive(false);
        }
    }

    private static void RefreshLayout(PassthroughWelcomeUI ui)
    {
        var pc=ui.desktop;
        foreach(var canvas in ui.operatorCanvases.Concat(new[]{pc.controlsCanvas,pc.previewCanvas}))
        {
            var scaler=canvas.GetComponent<CanvasScaler>();if(scaler==null)continue;
            Undo.RecordObject(scaler,"Fit PC UI to any window");scaler.screenMatchMode=CanvasScaler.ScreenMatchMode.Expand;
        }
        Undo.RecordObject(pc.previewHint.rectTransform,"Move preview hint");
        pc.previewHint.rectTransform.anchoredPosition=new Vector2(688,-140);pc.previewHint.rectTransform.sizeDelta=new Vector2(1184,70);
        if(pc.previewCredits==null)
        {
            Undo.RecordObject(pc,"Add preview attribution");
            pc.previewCredits=Label("Preview attribution",pc.controlsCanvas.transform,"",ui.navigator.dialogue.font,18,688,976,1184,90,new Color(.78f,.83f,.86f),LayerMask.NameToLayer("MemoryOperatorUI"));
            pc.previewCredits.alignment=TextAlignmentOptions.BottomRight;pc.previewCredits.gameObject.SetActive(false);
        }
        EditorUtility.SetDirty(pc);
    }

    private static Canvas MakeCanvas(string name,Transform parent,Camera camera,int order,int layer)
    {
        var rect=Rect(name,parent,0,0,1920,1080,layer);
        var canvas=Undo.AddComponent<Canvas>(rect.gameObject);
        canvas.renderMode=RenderMode.ScreenSpaceCamera;canvas.worldCamera=camera;canvas.planeDistance=1;canvas.sortingOrder=order;
        var scaler=Undo.AddComponent<CanvasScaler>(rect.gameObject);scaler.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution=new Vector2(1920,1080);scaler.matchWidthOrHeight=.5f;
        Undo.AddComponent<GraphicRaycaster>(rect.gameObject);return canvas;
    }
    private static RectTransform Rect(string name,Transform parent,float x,float y,float w,float h,int layer)
    {
        var go=new GameObject(name,typeof(RectTransform)){layer=layer};Undo.RegisterCreatedObjectUndo(go,"Create PC controls");go.transform.SetParent(parent,false);
        var rect=(RectTransform)go.transform;rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(0,1);
        rect.anchoredPosition=new Vector2(x,-y);rect.sizeDelta=new Vector2(w,h);return rect;
    }
    private static Image Box(string name,Transform parent,float x,float y,float w,float h,Color color,int layer)
    { var i=Undo.AddComponent<Image>(Rect(name,parent,x,y,w,h,layer).gameObject);i.color=color;i.raycastTarget=false;return i; }
    private static TMP_Text Label(string name,Transform parent,string value,TMP_FontAsset font,float size,float x,float y,float w,float h,Color color,int layer)
    {
        var t=Undo.AddComponent<TextMeshProUGUI>(Rect(name,parent,x,y,w,h,layer).gameObject);
        t.font=font;t.fontSize=size;t.text=value;t.color=color;t.richText=false;t.raycastTarget=false;
        t.overflowMode=TextOverflowModes.Ellipsis;return t;
    }
    private static Button Button(string name,Transform parent,string caption,TMP_FontAsset font,float x,float y,float w,float h,int layer)
    {
        var image=Box(name,parent,x,y,w,h,new Color(.16f,.35f,.4f),layer);image.raycastTarget=true;
        var b=Undo.AddComponent<Button>(image.gameObject);b.targetGraphic=image;
        var t=Label("Label",image.transform,caption,font,24,8,8,w-16,h-16,Ink,layer);t.alignment=TextAlignmentOptions.Center;
        var colors=b.colors;colors.disabledColor=new Color(.45f,.5f,.53f,.7f);b.colors=colors;return b;
    }
    private static TMP_InputField Input(Transform parent,TMP_FontAsset font,float x,float y,float w,float h,int layer)
    {
        var image=Box("Reply input",parent,x,y,w,h,new Color(.1f,.17f,.23f),layer);image.raycastTarget=true;
        var input=Undo.AddComponent<TMP_InputField>(image.gameObject);
        var viewport=Rect("Text area",image.transform,16,12,w-32,h-24,layer);Undo.AddComponent<RectMask2D>(viewport.gameObject);
        var t=Label("Text",viewport,"",font,26,0,0,w-32,h-24,Ink,layer);t.overflowMode=TextOverflowModes.Overflow;
        var placeholder=Label("Placeholder",viewport,"ここに返答を入力してください",font,25,0,0,w-32,h-24,new Color(.55f,.65f,.7f),layer);
        input.textViewport=viewport;input.textComponent=t;input.placeholder=placeholder;input.targetGraphic=image;
        input.lineType=TMP_InputField.LineType.MultiLineNewline;input.characterLimit=1000;input.richText=false;
        input.customCaretColor=true;input.caretColor=Ink;return input;
    }

    [MenuItem("Tools/Memory Demo/Door/Validate PC Operator Controls")]
    public static void Validate()
    {
        var ui=FindUI();var pc=ui.desktop;
        if(pc==null || pc.welcome!=ui || pc.previewCredits==null)throw new Exception("PC操作画面の参照を確認してください。");
        foreach(var canvas in new[]{pc.controlsCanvas,pc.previewCanvas})
        {
            if(canvas.renderMode!=RenderMode.ScreenSpaceCamera || canvas.worldCamera!=ui.operatorCamera || (ui.showOperatorOnStart && !canvas.enabled))
                throw new Exception("PC専用カメラの接続不良です。");
            if(canvas.GetComponent<CanvasScaler>().referenceResolution!=new Vector2(1920,1080))throw new Exception("Canvas基準解像度が不正です。");
            if(canvas.GetComponentsInChildren<Transform>(true).Any(t=>t.gameObject.layer!=LayerMask.NameToLayer("MemoryOperatorUI")))
                throw new Exception("PC UIがXR用レイヤーへ混入しています。");
        }
        CheckListener(pc.beginButton,pc,nameof(DesktopOperatorPanel.BeginConversation));
        CheckListener(pc.retryButton,pc,nameof(DesktopOperatorPanel.RetryMicrophone));
        CheckListener(pc.sendButton,pc,nameof(DesktopOperatorPanel.SendReply));
        CheckListener(pc.returnButton,pc,nameof(DesktopOperatorPanel.ReturnToReality));
        CheckListener(pc.frontResetButton,pc,nameof(DesktopOperatorPanel.ResetDoorFront));
        CheckListener(pc.frontConfirmButton,pc,nameof(DesktopOperatorPanel.ConfirmDoorFront));
        CheckListener(pc.toggleLabel.GetComponentInParent<Button>(),pc,nameof(DesktopOperatorPanel.TogglePanel));
        if(pc.replyInput.lineType!=TMP_InputField.LineType.MultiLineNewline || pc.replyInput.onSubmit.GetPersistentEventCount()!=0)
            throw new Exception("IME確定で誤送信する設定です。");
        PassthroughWelcomeBuilder.Validate();
        Debug.Log("[DesktopOperator] PASS: PC startup / all button connections / IME-safe input / XR separation.");
    }
    private static void CheckListener(Button button,UnityEngine.Object target,string method)
    {
        if(button==null || button.onClick.GetPersistentEventCount()!=1 || button.onClick.GetPersistentTarget(0)!=target || button.onClick.GetPersistentMethodName(0)!=method)
            throw new Exception("ボタン接続不良: "+method);
    }

    [MenuItem("Tools/Memory Demo/Door/Test And Preview PC Controls")]
    public static void TestAndPreview()
    {
        if(EditorApplication.isPlayingOrWillChangePlaymode)throw new Exception("Playを終了してください。");
        Validate();var ui=FindUI();var pc=ui.desktop;
        var eventSystem=SceneManager.GetActiveScene().GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<EventSystem>(true)).Single();
        var raycasters=ui.operatorRaycasters.Concat(new[]{pc.controlsCanvas.GetComponent<GraphicRaycaster>()}).ToArray();
        var previousTarget=ui.operatorCamera.targetTexture;var previousActive=RenderTexture.active;
        int checkedTargets=0;
        Directory.CreateDirectory("ArtSource/PassthroughUI");
        foreach(var size in new[]{new Vector2Int(1920,1080),new Vector2Int(1280,720),new Vector2Int(1280,1024)})
        {
            var rt=new RenderTexture(size.x,size.y,24);rt.Create();
            try
            {
                ui.SetOperatorVisible(true);ui.operatorCamera.targetTexture=rt;
                Canvas.ForceUpdateCanvases();ui.operatorCamera.Render();
                var targets=new Component[]{ui.navigator.flow.searchButton,ui.navigator.flow.mover.placeInput,ui.navigator.flow.interpreter.memoryInput,
                    ui.game.GetComponentsInChildren<Button>(true).Single(b=>b.name=="RestartButton"),pc.beginButton,pc.retryButton,pc.returnButton,pc.sendButton,pc.replyInput,
                    pc.toggleLabel.GetComponentInParent<Button>()};
                foreach(var target in targets){AssertHit(target);checkedTargets++;}
                SaveImage(rt,"ArtSource/PassthroughUI/PCControls_"+size.x+"x"+size.y+".png");
                ui.SetOperatorVisible(false);Canvas.ForceUpdateCanvases();ui.operatorCamera.Render();
                if(!ui.operatorCamera.enabled || !pc.controlsCanvas.enabled || pc.conversationPanel.activeSelf || ui.operatorCanvases.Any(c=>c.enabled))
                    throw new Exception("PC操作を閉じた後の表示が不正です。");
                AssertHit(pc.toggleLabel.GetComponentInParent<Button>());checkedTargets++;
                if(size.x==1920)SaveImage(rt,"ArtSource/PassthroughUI/PCControls_Collapsed.png");
            }
            finally { ui.operatorCamera.targetTexture=previousTarget;RenderTexture.active=previousActive;rt.Release();UnityEngine.Object.DestroyImmediate(rt);ui.SetOperatorVisible(ui.showOperatorOnStart); }
        }
        DoorNavigatorTests.Run();TrackedDoorTests.Run();
        EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
        Debug.Log("[DesktopOperator] PASS: "+checkedTargets+" raycasts at 1920x1080, 1280x720 and 1280x1024 / mouse reopen / 44 existing assertions. No search or speech performed.");

        void AssertHit(Component target)
        {
            var rect=(RectTransform)target.transform;
            var point=RectTransformUtility.WorldToScreenPoint(ui.operatorCamera,rect.TransformPoint(rect.rect.center));
            if(point.x<0 || point.y<0 || point.x>ui.operatorCamera.pixelWidth || point.y>ui.operatorCamera.pixelHeight)throw new Exception("画面外の操作: "+target.name);
            var hits=new List<RaycastResult>();
            foreach(var r in raycasters)if(r.isActiveAndEnabled)r.Raycast(new PointerEventData(eventSystem){position=point},hits);
            hits=hits.OrderByDescending(h=>h.sortingOrder).ThenByDescending(h=>h.depth).ToList();
            if(hits.Count==0 || !hits[0].gameObject.transform.IsChildOf(target.transform))throw new Exception("UIが入力を遮断: "+target.name+" hits="+string.Join(",",hits.Select(h=>h.gameObject.name)));
        }
    }
    private static void SaveImage(RenderTexture rt,string path)
    {
        var previous=RenderTexture.active;RenderTexture.active=rt;
        var image=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
        try { image.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);image.Apply();File.WriteAllBytes(path,image.EncodeToPNG()); }
        finally { UnityEngine.Object.DestroyImmediate(image);RenderTexture.active=previous; }
    }

    [MenuItem("Tools/Memory Demo/Door/Test PC Conversation In Play Mode")]
    public static void TestConversationInPlay()
    {
        if(!EditorApplication.isPlaying)throw new Exception("Demo2をPlayしてから実行してください。");
        var ui=FindUI();var pc=ui.desktop;var nav=ui.navigator;
        if(nav.Session.Current!=DoorConversationSession.Step.Idle || nav.flow.mover.IsSearching || ui.portal.IsInsideMemory)
            throw new Exception("体験中には実行できません。Play直後の待機状態で実行してください。");
        int count=0;
        void Check(bool ok,string label){if(!ok)throw new Exception("PC runtime test: "+label);count++;}
        Check(ui.OperatorVisible && pc.conversationPanel.activeInHierarchy,"startup controls");
        pc.beginButton.onClick.Invoke();
        Check(nav.Session.Current==DoorConversationSession.Step.Place && pc.replyInput.interactable,"start button and input activation");
        pc.replyInput.text="渋谷";
        pc.replyInput.onSubmit.Invoke(pc.replyInput.text);
        Check(nav.Session.Current==DoorConversationSession.Step.Place,"IME / input submit never advances");
        pc.sendButton.onClick.Invoke();
        Check(nav.Session.Current==DoorConversationSession.Step.Memory && nav.Session.Place=="渋谷" && pc.replyInput.text=="","typed place");
        pc.sendButton.onClick.Invoke();
        Check(nav.Session.Current==DoorConversationSession.Step.Memory,"duplicate click with empty reply");
        pc.replyInput.text="はい";pc.sendButton.onClick.Invoke();
        Check(nav.Session.Current==DoorConversationSession.Step.Memory && !nav.flow.mover.IsSearching,"acknowledgement does not supply scenery");
        // This operator UI check runs without search or fan output; the desktop round trip covers a real search.
        var searchButton = nav.flow.searchButton;
        bool wasInteractable = searchButton.interactable;
        try
        {
            searchButton.interactable = false;
            pc.replyInput.text="友達と夕方に歩いた";pc.sendButton.onClick.Invoke();
            Check(nav.Session.SearchIssue!=null && nav.Session.Memory=="友達と夕方に歩いた","scenery reaches the generation path and preserves retry data");
        }
        finally { searchButton.interactable = wasInteractable; }
        pc.replyInput.text="やり直し";pc.sendButton.onClick.Invoke();
        Check(nav.Session.Current==DoorConversationSession.Step.Place && nav.Session.Place=="","restart conversation");
        var toggle=pc.toggleLabel.GetComponentInParent<Button>();toggle.onClick.Invoke();
        Check(!ui.OperatorVisible && pc.controlsCanvas.enabled && ui.operatorCamera.enabled,"mouse collapse keeps launcher");
        toggle.onClick.Invoke();Check(ui.OperatorVisible && pc.conversationPanel.activeInHierarchy,"mouse reopen");
        Debug.Log("[DesktopOperatorRuntime] PASS: "+count+" integration assertions using saved UI listeners; no search performed. Stop Play to discard test answers.");
    }
}
