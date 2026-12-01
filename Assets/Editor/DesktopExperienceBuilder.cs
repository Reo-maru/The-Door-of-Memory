using System;
using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public static class DesktopExperienceBuilder
{
    public static PassthroughWelcomeUI UI => SceneManager.GetActiveScene().GetRootGameObjects()
        .SelectMany(r=>r.GetComponentsInChildren<PassthroughWelcomeUI>(true)).Single();
    private static void Guard()
    {
        if(EditorApplication.isPlayingOrWillChangePlaymode || SceneManager.GetActiveScene().path!="Assets/Scenes/demo2.unity" || PrefabStageUtility.GetCurrentPrefabStage()!=null)
            throw new InvalidOperationException("Demo2を開き、Play / Prefab Modeを終了してください。");
    }
    [MenuItem("Tools/Memory Demo/PC Experience/Setup PC Experience Mode")]
    public static void Setup()
    {
        Guard();var ui=UI;var scene=SceneManager.GetActiveScene();
        string backup="Assets/Scenes/MemoryDemoBackups/demo2_BeforePCExperience.unity";
        if(!File.Exists(backup) && !EditorSceneManager.SaveScene(scene,backup,true))throw new Exception("バックアップできません。");
        var existing=ui.GetComponentInChildren<DesktopExperience>(true);
        if(existing!=null){Polish(existing);SetMode(TrackedDoorPortal.ExperienceMode.Desktop);Validate();return;}
        Undo.IncrementCurrentGroup();int group=Undo.GetCurrentGroup();Undo.SetCurrentGroupName("Create PC experience");
        try
        {
            var root=new GameObject("PC Experience");Undo.RegisterCreatedObjectUndo(root,"PC experience");root.transform.SetParent(ui.transform,false);
            var pc=Undo.AddComponent<DesktopExperience>(root);pc.welcome=ui;
            int layer=LayerMask.NameToLayer("MemoryOperatorUI");var font=ui.navigator.dialogue.font;
            var toolbar=Rect("PC Experience Toolbar",ui.desktop.controlsCanvas.transform,0,0,1920,1080,layer);
            pc.desktopToolbar=toolbar.gameObject;
            pc.enterButton=Button("Enter city",toolbar,"街の準備待ち",font,1200,48,316,64,layer);
            pc.enterLabel=pc.enterButton.GetComponentInChildren<TMP_Text>();
            pc.leaveButton=Button("Return to waiting",toolbar,"待機画面へ戻る / Esc",font,1532,48,340,64,layer);
            pc.stateLabel=Label("PC mode status",toolbar,"PC体験モード  ·  Quest / T265 不要",font,20,688,114,1184,26,layer);
            UnityEventTools.AddPersistentListener(pc.enterButton.onClick,pc.EnterCity);
            UnityEventTools.AddPersistentListener(pc.leaveButton.onClick,pc.ReturnToWaiting);
            var imageRect=Rect("Navigator portrait",ui.desktop.conversationPanel.transform,932,24,216,280,layer);
            pc.portrait=Undo.AddComponent<RawImage>(imageRect.gameObject);pc.portrait.raycastTarget=false;
            var fit=Undo.AddComponent<AspectRatioFitter>(imageRect.gameObject);fit.aspectMode=AspectRatioFitter.AspectMode.WidthControlsHeight;fit.aspectRatio=320f/448;
            var cameraObject=new GameObject("PC Navigator Camera");Undo.RegisterCreatedObjectUndo(cameraObject,"PC navigator camera");cameraObject.transform.SetParent(root.transform,false);
            var camera=Undo.AddComponent<Camera>(cameraObject);camera.enabled=false;camera.orthographic=true;camera.orthographicSize=.87f;
            camera.nearClipPlane=.1f;camera.farClipPlane=4;camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.clear;
            camera.cullingMask=1<<5;camera.stereoTargetEye=StereoTargetEyeMask.None;camera.allowHDR=false;
            var data=Undo.AddComponent<UniversalAdditionalCameraData>(cameraObject);data.allowXRRendering=false;data.renderPostProcessing=false;
            pc.portraitCamera=camera;
            Polish(pc);
            foreach(var text in new[]{ui.desktop.stage,ui.desktop.prompt})
            {Undo.RecordObject(text.rectTransform,"Make room for navigator");text.rectTransform.sizeDelta=new Vector2(860,text.rectTransform.sizeDelta.y);}
            Undo.RecordObject(ui.portal,"Choose desktop experience");ui.portal.experienceMode=TrackedDoorPortal.ExperienceMode.Desktop;
            Undo.RecordObject(ui,"Show waiting UI at startup");ui.showOperatorOnStart=true;ui.SetOperatorVisible(true);
            // 初期表示では街へ入れず、待機画面から始まる。
            pc.enterButton.interactable=pc.leaveButton.interactable=false;
            EditorSceneManager.MarkSceneDirty(scene);Validate();
            EditorSceneManager.SaveScene(scene);Undo.CollapseUndoOperations(group);Selection.activeGameObject=root;
            Debug.Log("[PCExperience] Demo2 saved in PC mode. Quest/T265 not required; physical mode is preserved.");
        }
        catch{Undo.RevertAllDownToGroup(group);throw;}
    }
    private static void Polish(DesktopExperience pc)
    {
        Undo.RecordObject(pc.portrait.rectTransform,"Fit navigator portrait");
        pc.portrait.rectTransform.anchoredPosition=new Vector2(956,-24);
        pc.portrait.rectTransform.sizeDelta=new Vector2(192,268.8f);
    }
    [MenuItem("Tools/Memory Demo/PC Experience/Use Physical Quest And T265 Mode")]
    public static void UsePhysicalMode(){Guard();SetMode(TrackedDoorPortal.ExperienceMode.PhysicalDoor);}
    private static void SetMode(TrackedDoorPortal.ExperienceMode mode)
    {
        var ui=UI;Undo.RecordObject(ui.portal,"Choose experience mode");ui.portal.experienceMode=mode;
        var pc=ui.GetComponentInChildren<DesktopExperience>(true);
        if(pc!=null)
        {
            Undo.RecordObjects(new UnityEngine.Object[]{pc.desktopToolbar,pc.portrait.gameObject},"Show PC experience controls");
            pc.desktopToolbar.SetActive(mode==TrackedDoorPortal.ExperienceMode.Desktop);pc.portrait.gameObject.SetActive(mode==TrackedDoorPortal.ExperienceMode.Desktop);
        }
        EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
        Debug.Log("[PCExperience] Mode saved: "+mode+". Start Play to use it.");
    }
    private static RectTransform Rect(string name,Transform parent,float x,float y,float w,float h,int layer)
    {
        var go=new GameObject(name,typeof(RectTransform)){layer=layer};Undo.RegisterCreatedObjectUndo(go,"PC experience UI");go.transform.SetParent(parent,false);
        var r=(RectTransform)go.transform;r.anchorMin=r.anchorMax=r.pivot=new Vector2(0,1);r.anchoredPosition=new Vector2(x,-y);r.sizeDelta=new Vector2(w,h);return r;
    }
    private static TMP_Text Label(string name,Transform parent,string value,TMP_FontAsset font,float size,float x,float y,float w,float h,int layer)
    {
        var t=Undo.AddComponent<TextMeshProUGUI>(Rect(name,parent,x,y,w,h,layer).gameObject);t.font=font;t.fontSize=size;t.text=value;
        t.color=new Color(.75f,.9f,.88f);t.raycastTarget=false;t.richText=false;return t;
    }
    private static Button Button(string name,Transform parent,string caption,TMP_FontAsset font,float x,float y,float w,float h,int layer)
    {
        var r=Rect(name,parent,x,y,w,h,layer);var image=Undo.AddComponent<Image>(r.gameObject);image.color=new Color(.12f,.39f,.35f);
        var b=Undo.AddComponent<Button>(r.gameObject);b.targetGraphic=image;
        var t=Label("Label",r,caption,font,23,8,8,w-16,h-16,layer);t.alignment=TextAlignmentOptions.Center;
        return b;
    }
    [MenuItem("Tools/Memory Demo/PC Experience/Validate PC Experience")]
    public static void Validate()
    {
        var ui=UI;var pc=ui.GetComponentInChildren<DesktopExperience>(true);
        if(pc==null||pc.welcome!=ui||pc.portraitCamera==null||pc.portrait==null||pc.portrait.raycastTarget)throw new Exception("PC体験の参照を確認してください。");
        if(pc.portraitCamera.stereoTargetEye!=StereoTargetEyeMask.None || pc.portraitCamera.GetUniversalAdditionalCameraData().allowXRRendering)throw new Exception("PCモデル表示がXRへ混入しています。");
        if(pc.enterButton.onClick.GetPersistentTarget(0)!=pc||pc.enterButton.onClick.GetPersistentMethodName(0)!=nameof(DesktopExperience.EnterCity)||
           pc.leaveButton.onClick.GetPersistentTarget(0)!=pc||pc.leaveButton.onClick.GetPersistentMethodName(0)!=nameof(DesktopExperience.ReturnToWaiting))throw new Exception("PC入退場ボタンの接続不良です。");
        DesktopOperatorBuilder.Validate();
        Debug.Log("[PCExperience] PASS: mode / navigator portrait / entry and return listeners / original XR and search wiring.");
    }
}
