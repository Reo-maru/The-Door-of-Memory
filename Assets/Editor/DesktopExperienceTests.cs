using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.SceneManagement;

public static class DesktopExperienceTests
{
    private const string Key="Memory.PCExperience.LiveCheck";
    private static int phase, searches;
    private static double deadline, phaseAt;
    private static string failure;
    private static bool previousSpeech;
    private static PlaceSearchMover subscribedMover;
    private static readonly List<string> checks=new List<string>();

    [MenuItem("Tools/Memory Demo/PC Experience/Run PC Admission Tests")]
    public static void Admission()
    {
        int count=0;var go=new GameObject("PC admission test"){hideFlags=HideFlags.HideAndDontSave};go.SetActive(false);
        void Check(bool result,string name){if(!result)throw new Exception("PC admission: "+name);count++;}
        try
        {
            var p=go.AddComponent<TrackedDoorPortal>();p.mover=go.AddComponent<PlaceSearchMover>();p.loadingScreen=go.AddComponent<MemoryLoadingScreen>();
            p.experienceMode=TrackedDoorPortal.ExperienceMode.Desktop;
            Check(!p.TryEnterDesktopMemory(),"uninitialized blocked");
            Field(p,"initialized",true);
            Check(!p.TryEnterDesktopMemory(),"not ready blocked");
            Property(p,"CityReady",true);Property(p.loadingScreen,"IsReady",true);
            Property(p.loadingScreen,"IsCovered",true);Check(!p.TryEnterDesktopMemory(),"covered blocked");Property(p.loadingScreen,"IsCovered",false);
            Property(p.loadingScreen,"IsBusy",true);Check(!p.TryEnterDesktopMemory(),"busy blocked");Property(p.loadingScreen,"IsBusy",false);
            Field(p.mover,"searching",true);Check(!p.TryEnterDesktopMemory(),"searching blocked");Field(p.mover,"searching",false);
            p.experienceMode=TrackedDoorPortal.ExperienceMode.PhysicalDoor;Check(!p.TryEnterDesktopMemory(),"physical mode cannot use PC entry");
            p.experienceMode=TrackedDoorPortal.ExperienceMode.Desktop;
            Check(p.TryEnterDesktopMemory()&&p.IsInsideMemory,"ready PC enters without headset or sensor");
            Check(!p.TryEnterDesktopMemory(),"duplicate entry ignored");
            Field(p,"initialized",false);p.ReturnToReality();Check(!p.IsInsideMemory,"return clears entry state");
            p.SuspendEntryForConversation();Check(!p.CityReady,"new conversation invalidates previous city");
            var s=new DoorConversationSession{DesktopMode=true};s.Ready();Check(s.Prompt.Contains("街へ入る")&&!s.Prompt.Contains("くぐって"),"PC instructions");
            s.DesktopMode=false;s.Ready();Check(s.Prompt.Contains("くぐって"),"physical instructions preserved");
        }
        finally{UnityEngine.Object.DestroyImmediate(go);}
        DoorNavigatorTests.Run();TrackedDoorTests.Run();Debug.Log("[PCAdmission] PASS: "+count+" admission checks plus navigator and tracked-door regressions.");
    }
    private static void Field(object obj,string name,object value)=>obj.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).SetValue(obj,value);
    private static void Property(object obj,string name,object value)=>obj.GetType().GetProperty(name).SetValue(obj,value);

    [MenuItem("Tools/Memory Demo/PC Experience/Run Live PC Round Trip")]
    public static void StartLive()
    {
        var ui=DesktopExperienceBuilder.UI;
        if(EditorApplication.isPlayingOrWillChangePlaymode || !ui.portal.IsDesktopMode || ui.gameObject.scene.isDirty)
            throw new Exception("Demo2をPCモードで保存し、Playを終了して実行してください。");
        Admission();DesktopExperienceBuilder.Validate();
        SessionState.SetBool(Key,true);Resume();EditorApplication.isPlaying=true;
    }
    [InitializeOnLoadMethod]
    private static void Resume()
    {
        if(!SessionState.GetBool(Key,false))return;
        phase=searches=0;failure=null;checks.Clear();deadline=EditorApplication.timeSinceStartup+180;
        EditorApplication.update-=Tick;EditorApplication.update+=Tick;
    }
    private static void OnSearch(string _){searches++;}
    private static void OnFailed(string text){failure=text;}
    private static void Check(bool ok,string label){if(!ok)throw new Exception(label);checks.Add(label);}
    private static void Reply(DesktopOperatorPanel pc,string value){pc.replyInput.text=value;pc.sendButton.onClick.Invoke();}
    private static void Tick()
    {
        if(!SessionState.GetBool(Key,false))return;
        if(!EditorApplication.isPlaying)return;
        if(Time.time<2)return;
        try
        {
            var ui=DesktopExperienceBuilder.UI;var pc=ui.desktop;var nav=ui.navigator;var portal=ui.portal;
            var experience=ui.GetComponentInChildren<DesktopExperience>(true);
            if(failure!=null)throw new Exception(failure);
            if(EditorApplication.timeSinceStartup>deadline)throw new Exception("Timeout: "+nav.Session.Current+" / "+portal.mover.statusText.text);
            switch(phase)
            {
                case 0:
                    var loader=portal.mover.worldLoader;
                    if(loader!=null)
                    {
                        if(!loader.IsReady)return;
                        Check(SceneManager.GetActiveScene().path==MemorySceneSplitBuilder.DemoPath,"Demo2 remains the active scene");
                        Check(loader.World.gameObject.scene.path==MemoryWorldLoader.DefaultWorldPath,"map belongs to additive MemoryWorld");
                        Check(portal.xrOrigin.gameObject.scene.path==MemorySceneSplitBuilder.DemoPath,"headset and calibrated door stay in Demo2");
                        Check(portal.mover.surfaceTileset==loader.World.surface&&loader.flow.cityTileset==loader.World.city,"map references connected after load");
                        Check(!pc.cityPreview.enabled,"initial PC screen hides map");
                    }
                    Check(portal.IsDesktopMode&&!portal.IsInsideMemory&&
                        ui.OperatorVisible==(!ui.characterOnlyPresentation||ui.showOperatorOnStart),"PC waiting screen on startup");
                    Check(!portal.door.enabled&&!portal.headCamera.enabled&&!portal.passthrough.enabled,"no Quest / T265 required");
                    Check(experience.portrait.texture!=null&&experience.portraitCamera.enabled,"navigator portrait available");
                    Check(!portal.TryEnterDesktopMemory(),"early entry refused");
                    if(ui.characterOnlyPresentation&&!ui.OperatorVisible)
                    {
                        Check(!ui.welcomeCanvas.enabled&&!pc.controlsCanvas.enabled&&!ui.operatorCamera.enabled,
                            "character-only waiting hides participant panels");
                        Check(!pc.controlsCanvas.GetComponent<GraphicRaycaster>().enabled&&ui.operatorRaycasters.All(r=>!r.enabled),
                            "hidden controls cannot intercept pointer input");
                        Check(experience.portraitCamera.targetTexture==null&&!experience.portrait.enabled,
                            "full-size Pichan appears while staff panel is closed");
                    }
                    Capture(ui,"Waiting");ui.SetOperatorVisible(true);
                    Raycasts(ui,experience.enterButton,experience.leaveButton,pc.beginButton,pc.replyInput,pc.sendButton);
                    previousSpeech=nav.voice.speechEnabled;nav.voice.speechEnabled=false;
                    subscribedMover=portal.mover;subscribedMover.OnSearchStarted+=OnSearch;subscribedMover.OnSearchFailed+=OnFailed;
                    pc.beginButton.onClick.Invoke();Reply(pc,"渋谷スクランブル交差点");
                    Check(nav.Session.Current==DoorConversationSession.Step.Memory&&searches==0,"place alone waits for scenery");
                    Reply(pc,"友達と晴れた昼の街を歩いた、楽しい思い出");
                    Check(nav.Session.Current==DoorConversationSession.Step.Loading&&searches==1,"scenery starts the search once");
                    Check(!portal.TryEnterDesktopMemory(),"entry refused during loading");
                    phase=1;Debug.Log("[PCRoundTrip] Searching Shibuya through saved navigator buttons.");break;
                case 1:
                    if(!portal.CanEnterDesktopMemory)return;
                    Check(!portal.IsInsideMemory,"ready does not auto-enter");
                    Check(!pc.cityPreview.enabled,"ready map remains hidden before entry");
                    if(ui.characterOnlyPresentation){ui.SetOperatorVisible(false);experience.AdvanceWithoutPanel();}
                    else experience.enterButton.onClick.Invoke();
                    Check(portal.IsInsideMemory&&!ui.OperatorVisible,"PC input enters prepared city");
                    phase=2;phaseAt=EditorApplication.timeSinceStartup;break;
                case 2:
                    if(EditorApplication.timeSinceStartup-phaseAt<2)return;
                    Check(portal.IsInsideMemory&&nav.Session.Current==DoorConversationSession.Step.Exploring,"missing devices do not cancel PC entry");
                    Check(pc.cityPreview.enabled&&!experience.portrait.enabled,"city replaces navigator");
                    phase=20;
                    break;
                case 20:
                    var ride=portal.BalloonRide;
                    bool flying=ride!=null && ride.IsBoarded;
                    if (flying && ride.Altitude<4f)
                    {
                        experience.ApplyNavigation(Vector2.zero,Vector2.zero,1f,.1f);
                        return;
                    }
                    var cityCamera=portal.cityCamera.transform;
                    var before=cityCamera.position;
                    experience.ApplyNavigation(Vector2.one.normalized,Vector2.zero,.1f);
                    Vector3 delta=Vector3.ProjectOnPlane(cityCamera.position-before,Vector3.up);
                    // The elevation provider may still be streaming the first safe cell.
                    if (flying && delta.sqrMagnitude<.0001f) return;
                    Vector3 ahead=Vector3.ProjectOnPlane(cityCamera.forward,Vector3.up).normalized;
                    Check(Vector3.Dot(delta,ahead)>.005f && Vector3.Dot(delta,Vector3.Cross(Vector3.up,ahead))>.005f,
                        "PC navigation moves diagonally in the camera's horizontal plane");
                    if (flying)
                    {
                        Check(ride.ReturnDoorMarker && ride.ReturnDoorMarker.gameObject.activeInHierarchy,"airborne PC return marker remains visible");
                        Check(ui.balloonExitLabel && ui.balloonExitLabel.gameObject.activeInHierarchy &&
                            ui.balloonExitLabel.transform.parent==ride.ReturnDoorMarker.parent,"return sign follows the PC basket");
                    }
                    else Check(Mathf.Abs(before.y-cityCamera.position.y)<.01f,"walking preserves arrival eye height");
                    if(portal.mover.worldLoader!=null)
                    {
                        var connection=portal.mover.worldLoader;
                        var shared=connection.sharedCoordinates;var world=connection.World.georeference;
                        Check(Math.Abs(shared.ecefX-world.ecefX)<.000001&&Math.Abs(shared.ecefY-world.ecefY)<.000001&&Math.Abs(shared.ecefZ-world.ecefZ)<.000001,"city and door coordinates remain synchronized after flight");
                    }
                    ui.SetOperatorVisible(true);before=portal.cityCamera.transform.position;
                    experience.ApplyNavigation(Vector2.up,Vector2.one,.1f);
                    Check(before==portal.cityCamera.transform.position,"UI entry pauses navigation");ui.SetOperatorVisible(false);
                    Capture(ui,"City");if(ui.characterOnlyPresentation)ui.SetOperatorVisible(true);
                    Raycasts(ui,experience.leaveButton,pc.toggleLabel.GetComponentInParent<Button>());
                    experience.leaveButton.onClick.Invoke();phase=3;phaseAt=EditorApplication.timeSinceStartup;break;
                case 3:
                    if(EditorApplication.timeSinceStartup-phaseAt<1)return;
                    Check(!portal.IsInsideMemory&&ui.OperatorVisible==!ui.characterOnlyPresentation&&nav.Session.Current==DoorConversationSession.Step.Returned,"return button restores waiting conversation");
                    Check(!pc.cityPreview.enabled&&experience.portraitCamera.enabled,"return hides city and restores model");
                    Capture(ui,"Returned");
                    experience.enterButton.onClick.Invoke();Check(portal.IsInsideMemory&&searches==1,"re-entry reuses prepared city");
                    experience.ReturnToWaiting();phase=4;phaseAt=EditorApplication.timeSinceStartup;break;
                case 4:
                    if(EditorApplication.timeSinceStartup-phaseAt<.5)return;
                    pc.beginButton.onClick.Invoke();Check(!portal.CityReady&&!portal.TryEnterDesktopMemory(),"new conversation blocks stale city entry");
                    if(portal.mover.worldLoader==null){Finish(true,"Live round trip completed.");break;}
                    if(subscribedMover!=null){subscribedMover.OnSearchStarted-=OnSearch;subscribedMover.OnSearchFailed-=OnFailed;subscribedMover=null;}
                    nav.voice.speechEnabled=previousSpeech;
                    phase=5;phaseAt=EditorApplication.timeSinceStartup;ui.game.RestartDemo();break;
                case 5:
                    if(EditorApplication.timeSinceStartup-phaseAt<2||portal.mover.worldLoader==null||!portal.mover.worldLoader.IsReady)return;
                    var initialStep=nav.handsFreeDesktop&&DoorNavigatorVoice.SupportsRecognition ? DoorConversationSession.Step.Place : DoorConversationSession.Step.Idle;
                    Check(!portal.CityReady&&!portal.IsInsideMemory&&nav.Session.Current==initialStep,"restart returns to fresh waiting conversation");
                    int count=0;for(int i=0;i<SceneManager.sceneCount;i++)if(SceneManager.GetSceneAt(i).path==MemoryWorldLoader.DefaultWorldPath)count++;
                    Check(count==1,"restart loads exactly one map scene");
                    Check(!pc.cityPreview.enabled&&ui.OperatorVisible==(!ui.characterOnlyPresentation||ui.showOperatorOnStart),"restart hides map and restores waiting presentation");
                    Finish(true,"Live round trip and additive scene restart completed.");break;
            }
        }
        catch(Exception e){Finish(false,e.Message);}
    }
    private static void Finish(bool success,string message)
    {
        SessionState.SetBool(Key,false);EditorApplication.update-=Tick;
        if(subscribedMover!=null){subscribedMover.OnSearchStarted-=OnSearch;subscribedMover.OnSearchFailed-=OnFailed;subscribedMover=null;}
        var ui=DesktopExperienceBuilder.UI;ui.portal.ReturnToReality();ui.navigator.voice.speechEnabled=previousSpeech;
        Directory.CreateDirectory("ArtSource/PCExperience");
        File.WriteAllText("ArtSource/PCExperience/LiveVerification.txt",(success?"PASS":"FAIL")+"\n"+message+"\nSearches: "+searches+"\n"+string.Join("\n",checks));
        if(success)Debug.Log("[PCRoundTrip] PASS: "+checks.Count+" checks. Conversation -> real search -> city -> return -> re-entry. Test input discarded on stop.");
        else Debug.LogError("[PCRoundTrip] FAILED: "+message);
        EditorApplication.isPlaying=false;
    }
    private static void Raycasts(PassthroughWelcomeUI ui,params Component[] targets)
    {
        Canvas.ForceUpdateCanvases();ui.operatorCamera.Render();
        var eventSystem=UnityEngine.Object.FindFirstObjectByType<EventSystem>();
        foreach(var target in targets)
        {
            var rect=(RectTransform)target.transform;var point=RectTransformUtility.WorldToScreenPoint(ui.operatorCamera,rect.TransformPoint(rect.rect.center));
            var hits=new List<RaycastResult>();eventSystem.RaycastAll(new PointerEventData(eventSystem){position=point},hits);
            Check(hits.Count>0&&hits[0].gameObject.transform.IsChildOf(target.transform),"raycast "+target.name);
        }
    }
    private static void Capture(PassthroughWelcomeUI ui,string name)
    {
        Directory.CreateDirectory("ArtSource/PCExperience");
        var camera=ui.operatorCamera.enabled?ui.operatorCamera:ui.GetComponentInChildren<DesktopExperience>(true).portraitCamera;
        var target=camera.targetTexture;var active=RenderTexture.active;
        var rt=new RenderTexture(1920,1080,24);rt.Create();
        var image=new Texture2D(1920,1080,TextureFormat.RGB24,false);
        try
        {
            camera.targetTexture=rt;Canvas.ForceUpdateCanvases();camera.Render();RenderTexture.active=rt;
            image.ReadPixels(new Rect(0,0,1920,1080),0,0);image.Apply();File.WriteAllBytes("ArtSource/PCExperience/"+name+".png",image.EncodeToPNG());
        }
        finally{camera.targetTexture=target;RenderTexture.active=active;UnityEngine.Object.DestroyImmediate(image);rt.Release();UnityEngine.Object.DestroyImmediate(rt);}
    }
}
