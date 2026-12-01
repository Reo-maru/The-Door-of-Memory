using System;
using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using System.Collections.Generic;

public static class PassthroughWelcomeBuilder
{
    private const string OperatorLayer = "MemoryOperatorUI";
    [MenuItem("Tools/Memory Demo/Door/Setup Passthrough Welcome UI")]
    public static void Setup()
    {
        var scene = SceneManager.GetActiveScene();
        if (EditorApplication.isPlayingOrWillChangePlaymode || scene.path != "Assets/Scenes/demo2.unity" || PrefabStageUtility.GetCurrentPrefabStage()!=null)
            throw new InvalidOperationException("Demo2を開き、Play / Prefab Modeを終了してください。");
        var roots=scene.GetRootGameObjects();
        var old=roots.SelectMany(x=>x.GetComponentsInChildren<PassthroughWelcomeUI>(true)).FirstOrDefault();
        if (old != null)
        {
            if (old.headsetCaption != null) Undo.RecordObject(old.headsetCaption, "Fit Quest caption");
            bool changed = old.FitHeadsetCaption();
            Undo.RecordObject(old, "Set loading safety film");
            changed |= AssignSafetyMedia(old);
            if (old.balloonExitLabel == null)
            {
                Undo.RecordObject(old, "Add balloon exit label");
                AddBalloonExitLabel(old);
                changed = true;
            }
            if (changed)
            {
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene)) throw new Exception("Demo2を保存できません。");
            }
            Validate(); Selection.activeGameObject=old.gameObject; return;
        }
        var navigator=roots.SelectMany(x=>x.GetComponentsInChildren<DoorNavigatorController>(true)).Single();
        var portal=navigator.portal;
        var game=roots.SelectMany(x=>x.GetComponentsInChildren<MemoryGameManager>(true)).Single();
        var canvases=roots.SelectMany(x=>x.GetComponentsInChildren<Canvas>(true)).Where(x=>x.isRootCanvas).ToArray();
        string backup="Assets/Scenes/MemoryDemoBackups/demo2_BeforePassthroughUI.unity";
        if (!File.Exists(backup) && !EditorSceneManager.SaveScene(scene,backup,true)) throw new Exception("バックアップできません。");
        int layer=EnsureLayer();
        Undo.IncrementCurrentGroup(); int group=Undo.GetCurrentGroup(); Undo.SetCurrentGroupName("Setup passthrough welcome UI");
        try
        {
            var controller=Create("Passthrough Welcome UI",portal.transform);
            var ui=Undo.AddComponent<PassthroughWelcomeUI>(controller);
            ui.portal=portal;ui.navigator=navigator;ui.game=game;
            ui.showOperatorOnStart=false; // PC Controls追加前の基本配置。
            ui.creditSources=canvases.SelectMany(x=>x.GetComponentsInChildren<TMP_Text>(true)).Where(x=>x.name.Contains("Attribution") || x.name.Contains("Credit")).ToArray();
            ui.operatorCanvases=canvases;
            ui.operatorRaycasters=canvases.SelectMany(x=>x.GetComponentsInChildren<GraphicRaycaster>(true)).ToArray();
            var camera=Undo.AddComponent<Camera>(Create("Operator Camera - PC only",controller.transform));
            camera.enabled=false;camera.cullingMask=1<<layer;camera.clearFlags=CameraClearFlags.SolidColor;
            camera.backgroundColor=new Color(.015f,.025f,.04f,1);camera.depth=100;
            camera.stereoTargetEye=StereoTargetEyeMask.None;camera.nearClipPlane=.1f;camera.farClipPlane=10;
            camera.transform.position=new Vector3(0,-1000,0);
            var cameraData=Undo.AddComponent<UniversalAdditionalCameraData>(camera.gameObject);
            cameraData.allowXRRendering=false;cameraData.renderPostProcessing=false;
            ui.operatorCamera=camera;
            foreach (var canvas in canvases)
            {
                Undo.RecordObject(canvas,"Route legacy UI to PC camera");
                canvas.renderMode=RenderMode.ScreenSpaceCamera;canvas.worldCamera=camera;canvas.planeDistance=1;canvas.enabled=false;
                foreach (Transform child in canvas.GetComponentsInChildren<Transform>(true))
                { Undo.RecordObject(child.gameObject,"Separate PC UI layer");child.gameObject.layer=layer; }
            }
            foreach (var r in ui.operatorRaycasters) { Undo.RecordObject(r,"Hide operator interaction initially");r.enabled=false; }
            Undo.RecordObjects(new UnityEngine.Object[]{portal.headCamera,portal.cityCamera},"Exclude operator layer from world cameras");
            portal.headCamera.cullingMask &= ~(1<<layer);portal.cityCamera.cullingMask &= ~(1<<layer);
            var font=navigator.dialogue.font;
            // 現行の会話表示は参照だけ差し替え、音声・会話ロジックは維持する。
            Undo.RecordObjects(new UnityEngine.Object[]{navigator,navigator.dialogue.gameObject,navigator.microphoneStatus.gameObject,portal.headsetStatus.gameObject},"Replace legacy floating captions");
            navigator.dialogue.gameObject.SetActive(false);navigator.microphoneStatus.gameObject.SetActive(false);portal.headsetStatus.gameObject.SetActive(false);
            var card=Create("Passthrough Welcome Card",navigator.presentation,typeof(RectTransform),typeof(Canvas));
            var rect=(RectTransform)card.transform;rect.sizeDelta=new Vector2(900,760);
            rect.localScale=Vector3.one*.001f;rect.localPosition=new Vector3(1.05f,1.35f,-.55f);
            var canvasWorld=card.GetComponent<Canvas>();canvasWorld.renderMode=RenderMode.WorldSpace;canvasWorld.worldCamera=portal.headCamera;
            ui.welcomeCanvas=canvasWorld;
            Box("Glass",rect,0,0,900,760,new Color(.022f,.045f,.065f,.82f));
            Box("Accent",rect,0,0,5,760,new Color(.45f,.92f,.8f));
            Text("Kicker",rect,"MEMORY / JOURNEY",font,20,45,30,810,35,new Color(.55f,.82f,.76f));
            Text("Title",rect,"記憶の扉",font,60,42,78,810,90,Color.white);
            Text("Welcome",rect,"現実から、あの日の景色へ。",font,26,45,180,810,45,new Color(.78f,.86f,.88f));
            ui.steps=new Image[4];
            for (int i=0;i<4;i++) ui.steps[i]=Box("Step "+i,rect,45+i*204,245,186,4,new Color(.25f,.4f,.4f));
            ui.stage=Text("Stage",rect,PassthroughWelcomeUI.StageText(DoorConversationSession.Step.Place),font,25,45,274,810,45,new Color(.5f,.95f,.82f));
            navigator.dialogue=Text("Dialogue",rect,"こんにちは。記憶の案内役です。\nマイクのそばで、お話ししましょう。",font,32,45,340,810,220,Color.white);
            navigator.dialogue.enableAutoSizing=true;navigator.dialogue.fontSizeMin=22;navigator.dialogue.fontSizeMax=32;
            Box("Divider",rect,45,590,810,1,new Color(.6f,.8f,.8f,.2f));
            navigator.microphoneStatus=Text("Microphone",rect,"マイクのそばでお待ちください",font,23,45,616,810,50,new Color(.63f,.85f,.81f));
            Text("Hint",rect,"話す   →   景色を待つ   →   ドアをくぐる",font,20,45,696,810,35,new Color(.72f,.77f,.81f));
            ui.headsetCaption=WorldText("Experience Caption",portal.headCamera.transform,font,new Vector3(0,-.34f,1.6f),new Vector2(1.4f,.18f),PassthroughWelcomeUI.CaptionMaxSize);
            ui.FitHeadsetCaption();
            AssignSafetyMedia(ui);
            AddBalloonExitLabel(ui);
            ui.credits=WorldText("World Attribution",portal.headCamera.transform,font,new Vector3(0,-.49f,1.6f),new Vector2(1.4f,.16f),1.2f);
            ui.credits.gameObject.SetActive(false);
            EditorUtility.SetDirty(navigator);EditorSceneManager.MarkSceneDirty(scene);
            Validate();AssetDatabase.SaveAssets();
            if (!EditorSceneManager.SaveScene(scene)) throw new Exception("Demo2を保存できません。");
            Undo.CollapseUndoOperations(group);Selection.activeGameObject=controller;
            Debug.Log("[PassthroughUI] Demo2 saved. Welcome card + PC-only F2 controls configured.");
        }
        catch { Undo.RevertAllDownToGroup(group);throw; }
    }
    private static bool AssignSafetyMedia(PassthroughWelcomeUI ui)
    {
        var notice = ui.loadingSafety;
        bool changed = false;
        if (notice.clip == null)
        {
            notice.clip = AssetDatabase.LoadAssetAtPath<UnityEngine.Video.VideoClip>("Assets/MemoryDoorDemo2/LoadingSafety.mp4");
            changed |= notice.clip != null;
        }
        if (notice.poster == null)
        {
            notice.poster = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/MemoryDoorDemo2/LoadingSafetyPoster.png");
            changed |= notice.poster != null;
        }
        return changed;
    }

    private static int EnsureLayer()
    {
        int existing=LayerMask.NameToLayer(OperatorLayer);if(existing>=0)return existing;
        var settings=new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
        var layers=settings.FindProperty("layers");
        for(int i=31;i>=8;i--)if(string.IsNullOrEmpty(layers.GetArrayElementAtIndex(i).stringValue))
        { Undo.RecordObject(settings.targetObject,"Add operator UI layer");layers.GetArrayElementAtIndex(i).stringValue=OperatorLayer;settings.ApplyModifiedProperties();return i; }
        throw new Exception("PC操作UI用の空きレイヤーがありません。");
    }
    private static void AddBalloonExitLabel(PassthroughWelcomeUI ui)
    {
        var portal = ui.portal;
        var label = WorldText("Balloon Exit Label", portal.doorFrame, ui.headsetCaption.font,
            new Vector3(0f, portal.doorHeight + .1f, .04f), new Vector2(.65f, .19f), 1.35f);
        label.text = "帰り口";
        label.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
        label.gameObject.layer = portal.returnMarker.gameObject.layer;
        label.gameObject.SetActive(false);
        ui.balloonExitLabel = label;
    }
    private static GameObject Create(string name,Transform parent,params Type[] components)
    {
        var go=new GameObject(name,components){layer=5};Undo.RegisterCreatedObjectUndo(go,"Create passthrough UI");go.transform.SetParent(parent,false);return go;
    }
    private static RectTransform Rect(string name,Transform parent,float x,float y,float w,float h)
    {
        var r=(RectTransform)Create(name,parent,typeof(RectTransform)).transform;
        r.anchorMin=r.anchorMax=r.pivot=new Vector2(0,1);r.anchoredPosition=new Vector2(x,-y);r.sizeDelta=new Vector2(w,h);return r;
    }
    private static Image Box(string name,Transform parent,float x,float y,float w,float h,Color color)
    { var image=Undo.AddComponent<Image>(Rect(name,parent,x,y,w,h).gameObject);image.color=color;image.raycastTarget=false;return image; }
    private static TMP_Text Text(string name,Transform parent,string value,TMP_FontAsset font,float size,float x,float y,float w,float h,Color color)
    {
        var t=Undo.AddComponent<TextMeshProUGUI>(Rect(name,parent,x,y,w,h).gameObject);
        t.font=font;t.fontSize=size;t.color=color;t.text=value;t.richText=false;t.raycastTarget=false;return t;
    }
    private static TMP_Text WorldText(string name,Transform parent,TMP_FontAsset font,Vector3 position,Vector2 size,float fontSize)
    {
        var t=Undo.AddComponent<TextMeshPro>(Create(name,parent));t.font=font;t.fontSize=fontSize;t.rectTransform.sizeDelta=size;
        t.transform.localPosition=position;t.alignment=TextAlignmentOptions.Center;t.richText=false;t.raycastTarget=false;return t;
    }
    [MenuItem("Tools/Memory Demo/Door/Validate Passthrough Welcome UI")]
    public static void Validate()
    {
        var roots=SceneManager.GetActiveScene().GetRootGameObjects();
        var ui=roots.SelectMany(x=>x.GetComponentsInChildren<PassthroughWelcomeUI>(true)).Single();
        int mask=1<<LayerMask.NameToLayer(OperatorLayer);
        if(ui.welcomeCanvas.renderMode!=RenderMode.WorldSpace || ui.welcomeCanvas.GetComponentsInChildren<Graphic>(true).Any(x=>x.raycastTarget))throw new Exception("案内カードが視界または入力を遮断します。");
        if(ui.operatorCamera.stereoTargetEye!=StereoTargetEyeMask.None || ui.operatorCamera.GetUniversalAdditionalCameraData().allowXRRendering ||
           (ui.portal.headCamera.cullingMask&mask)!=0 || (ui.portal.cityCamera.cullingMask&mask)!=0)throw new Exception("PC操作UIがXRへ混入する設定です。");
        if(ui.operatorCanvases.Any(c=>c.renderMode!=RenderMode.ScreenSpaceCamera || c.worldCamera!=ui.operatorCamera || c.enabled!=ui.showOperatorOnStart))throw new Exception("PC操作UIの初期表示設定が不正です。");
        if(roots.SelectMany(x=>x.GetComponentsInChildren<Canvas>(true)).Any(c=>c.renderMode==RenderMode.ScreenSpaceOverlay))throw new Exception("全画面Overlayが残っています。");
        if(!ui.game.gameObject.activeInHierarchy || !ui.navigator.flow.isActiveAndEnabled || !ui.portal.loadingScreen.isActiveAndEnabled)throw new Exception("既存の進行処理が停止しています。");
        DoorNavigatorBuilder.Validate();TrackedDoorBuilder.Validate();PichanNavigatorBuilder.Validate();
        Debug.Log("[PassthroughUI] PASS: no overlays / world-space card / PC-only camera / nonblocking graphics / preserved flow and model.");
    }

    [MenuItem("Tools/Memory Demo/Door/Test And Preview Passthrough UI")]
    public static void TestAndPreview()
    {
        if(EditorApplication.isPlayingOrWillChangePlaymode)throw new Exception("Playを終了してください。");
        Validate();
        var ui=SceneManager.GetActiveScene().GetRootGameObjects().SelectMany(x=>x.GetComponentsInChildren<PassthroughWelcomeUI>(true)).Single();
        var previousTarget=ui.operatorCamera.targetTexture;
        var operatorPreview=new RenderTexture(ui.operatorCamera.pixelWidth,ui.operatorCamera.pixelHeight,24);
        operatorPreview.Create();
        try
        {
            ui.SetOperatorVisible(true);
            if(!ui.operatorCamera.enabled || ui.operatorCanvases.Any(c=>!c.enabled) || ui.operatorRaycasters.Any(r=>!r.enabled))throw new Exception("PC操作画面を開けません。");
            Canvas.ForceUpdateCanvases();
            ui.operatorCamera.targetTexture=operatorPreview;
            ui.operatorCamera.Render();
            var oldActive=RenderTexture.active;RenderTexture.active=operatorPreview;
            var operatorImage=new Texture2D(operatorPreview.width,operatorPreview.height,TextureFormat.RGB24,false);
            operatorImage.ReadPixels(new Rect(0,0,operatorPreview.width,operatorPreview.height),0,0);operatorImage.Apply();
            Directory.CreateDirectory("ArtSource/PassthroughUI");File.WriteAllBytes("ArtSource/PassthroughUI/OperatorPreview.png",operatorImage.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(operatorImage);RenderTexture.active=oldActive;
            var button=ui.navigator.flow.searchButton;
            var buttonRect=(RectTransform)button.transform;
            var point=RectTransformUtility.WorldToScreenPoint(ui.operatorCamera,buttonRect.TransformPoint(buttonRect.rect.center));
            var hits=new List<RaycastResult>();
            var eventSystem=SceneManager.GetActiveScene().GetRootGameObjects().SelectMany(x=>x.GetComponentsInChildren<EventSystem>(true)).Single();
            foreach(var raycaster in ui.operatorRaycasters)raycaster.Raycast(new PointerEventData(eventSystem){position=point},hits);
            hits=hits.OrderByDescending(h=>h.sortingOrder).ThenByDescending(h=>h.depth).ToList();
            if(hits.Count==0 || !hits[0].gameObject.transform.IsChildOf(button.transform))
                throw new Exception("PC検索ボタンRaycast: hits="+string.Join(",",hits.Select(h=>h.gameObject.name))+" point="+point+" depth="+button.GetComponent<Graphic>().depth+" culled="+button.GetComponent<Graphic>().canvasRenderer.cull);
            Debug.Log("[PassthroughUI] PC search button raycast PASS; no click or search performed.");
        }
        finally { ui.operatorCamera.targetTexture=previousTarget;operatorPreview.Release();UnityEngine.Object.DestroyImmediate(operatorPreview);ui.SetOperatorVisible(false); }
        bool displayAvailable = ui.portal.IsDesktopMode ? !ui.characterOnlyPresentation || ui.portal.IsInsideMemory :
            !ui.characterOnlyPresentation && ui.navigator.questConversation == null;
        if(ui.operatorCamera.enabled!=(ui.desktop!=null&&displayAvailable) || ui.operatorCanvases.Any(c=>c.enabled) || ui.operatorRaycasters.Any(r=>r.enabled))throw new Exception("PC操作画面を閉じられません。");
        ui.SetOperatorVisible(ui.showOperatorOnStart);
        if(PassthroughWelcomeUI.StepIndex(DoorConversationSession.Step.Place)!=0 || PassthroughWelcomeUI.StepIndex(DoorConversationSession.Step.Memory)!=1 ||
           PassthroughWelcomeUI.StepIndex(DoorConversationSession.Step.Loading)!=2 || PassthroughWelcomeUI.StepIndex(DoorConversationSession.Step.Ready)!=3)
            throw new Exception("進行段階が不正です。");
        DoorNavigatorTests.Run();TrackedDoorTests.Run();
        var preview=EditorSceneManager.NewPreviewScene();
        RenderTexture rt=null;var previous=RenderTexture.active;
        try
        {
            var presentation=UnityEngine.Object.Instantiate(ui.navigator.presentation.gameObject);
            SceneManager.MoveGameObjectToScene(presentation,preview);
            presentation.transform.SetPositionAndRotation(Vector3.zero,Quaternion.identity);presentation.SetActive(true);
            var slot=presentation.GetComponentsInChildren<Transform>(true).Single(x=>x.name==ui.navigator.modelSlot.name);
            var model=(GameObject)PrefabUtility.InstantiatePrefab(ui.navigator.navigatorPrefab,preview);
            model.transform.SetParent(slot,false);
            var animator=model.GetComponentInChildren<Animator>();animator.enabled=false;
            var idle=animator.runtimeAnimatorController.animationClips.First(x=>x.name.Contains("NavigatorIdle"));
            idle.SampleAnimation(animator.gameObject,0);
            var go=new GameObject("Passthrough UI preview camera");SceneManager.MoveGameObjectToScene(go,preview);
            var camera=go.AddComponent<Camera>();camera.scene=preview;camera.clearFlags=CameraClearFlags.SolidColor;
            camera.allowHDR=false;
            camera.backgroundColor=new Color(.03f,.05f,.06f,0);camera.cullingMask=1<<5;camera.orthographic=true;camera.orthographicSize=1.05f;
            camera.transform.position=new Vector3(.1f,1,-3);camera.transform.LookAt(new Vector3(.1f,1,0));
            foreach(var canvas in presentation.GetComponentsInChildren<Canvas>(true)){canvas.enabled=true;canvas.worldCamera=camera;}
            foreach(var text in presentation.GetComponentsInChildren<TMP_Text>(true))text.ForceMeshUpdate(true);
            Canvas.ForceUpdateCanvases();
            rt=new RenderTexture(1440,900,24,RenderTextureFormat.ARGB32);rt.Create();camera.targetTexture=rt;
            camera.Render();RenderTexture.active=rt;
            var image=new Texture2D(rt.width,rt.height,TextureFormat.RGBA32,false);image.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);image.Apply();
            Directory.CreateDirectory("ArtSource/PassthroughUI");File.WriteAllBytes("ArtSource/PassthroughUI/WelcomePreview.png",image.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(image);camera.targetTexture=null;
        }
        finally
        {
            RenderTexture.active=previous;if(rt!=null){rt.Release();UnityEngine.Object.DestroyImmediate(rt);}
            EditorSceneManager.ClosePreviewScene(preview);
        }
        EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
        Debug.Log("[PassthroughUI] PASS: operator toggle / four stages / existing 44 assertions / preview render. Real passthrough needs Quest.");
    }
}

[CustomEditor(typeof(PassthroughWelcomeUI))]
public sealed class PassthroughWelcomeUIEditor:Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
        if(Application.isPlaying && GUILayout.Button("PC操作画面を開く／閉じる（F2）"))
        { var ui=(PassthroughWelcomeUI)target;ui.SetOperatorVisible(!ui.OperatorVisible); }
    }
}
