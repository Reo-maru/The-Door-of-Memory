using CesiumForUnity;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.XR.ARFoundation;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>PC専用の入退場・ナビゲーター表示・短距離の散策。実機ドアモードでは作動しない。</summary>
[DefaultExecutionOrder(220)]
public sealed class DesktopExperience : MonoBehaviour
{
    public PassthroughWelcomeUI welcome;
    public GameObject desktopToolbar;
    public Button enterButton, leaveButton;
    public TMP_Text enterLabel, stateLabel;
    public Camera portraitCamera;
    public RawImage portrait;
    [Min(.1f)] public float moveSpeed = 1.8f;
    [Min(1)] public float walkRadius = 20;
    [Range(.02f,.5f)] public float lookSensitivity = .12f;
    public bool CanNavigate => started && Portal.IsDesktopMode && Portal.IsInsideMemory &&
        !welcome.OperatorVisible && !Portal.mover.IsSearching && !Portal.loadingScreen.IsCovered;
    private TrackedDoorPortal Portal => welcome.portal;
    private bool configured, started, wasInside, previousHead, previousTracker, previousCount;
    private ARSession arSession;
    private bool previousAR;
    private RenderTexture portraitTexture;
    private Vector2 walkOffset;
    private float yaw, pitch;

    private void Awake()
    {
        if(welcome==null)return;
        configured=Portal.IsDesktopMode;
        desktopToolbar.SetActive(configured);portrait.gameObject.SetActive(configured);
        portraitCamera.enabled=false;
        if(!configured)return;
        // 機器を探し続けなくてもPC体験を開始できる。設定はPlay終了時に復元する。
        previousHead=Portal.headCamera.enabled;Portal.headCamera.enabled=false;
        previousTracker=Portal.door.enabled;Portal.door.enabled=false;
        arSession=Portal.GetComponentInChildren<ARSession>(true);
        if(arSession!=null){previousAR=arSession.enabled;arSession.enabled=false;}
        previousCount=welcome.game.fragmentCountText.enabled;welcome.game.fragmentCountText.enabled=false;
    }

    private void Start()
    {
        if(!configured)return;
        portraitTexture=new RenderTexture(320,448,24,RenderTextureFormat.ARGB32){name="PC Navigator Portrait"};
        portraitTexture.Create();portraitCamera.targetTexture=portraitTexture;portrait.texture=portraitTexture;
        welcome.desktop.returnButton.GetComponentInChildren<TMP_Text>().text="待機画面へ戻る";
        welcome.desktop.retryButton.GetComponentInChildren<TMP_Text>().text="マイクで返答";
        welcome.SetOperatorVisible(!welcome.characterOnlyPresentation || welcome.showOperatorOnStart);
        started=true;
    }

    public void EnterCity()
    {
        if(!started || !Portal.TryEnterDesktopMemory())return;
        walkOffset=Vector2.zero;
        var angles=Portal.cityCamera.transform.eulerAngles;
        yaw=angles.y;pitch=Mathf.Clamp(Mathf.DeltaAngle(0,angles.x),-65,65);
        welcome.SetOperatorVisible(false);
    }

    public void ReturnToWaiting()
    {
        if(!started || !Portal.IsDesktopMode)return;
        Portal.ReturnToReality();welcome.SetOperatorVisible(!welcome.characterOnlyPresentation);
    }

    public void AdvanceWithoutPanel()
    {
        if (!started || !welcome.characterOnlyPresentation || welcome.OperatorVisible || Portal.IsInsideMemory) return;
        if (Portal.CanEnterDesktopMemory) EnterCity();
        else if (welcome.navigator.Session.Current == DoorConversationSession.Step.Idle) welcome.navigator.BeginConversation();
        else if (welcome.navigator.Session.ExpectsReply) welcome.navigator.RetryMicrophone();
    }

    private void Update()
    {
        if(!started)return;
#if ENABLE_INPUT_SYSTEM
        var keyboard=Keyboard.current;var mouse=Mouse.current;
        if(keyboard!=null && keyboard.escapeKey.wasPressedThisFrame && Portal.IsInsideMemory){ReturnToWaiting();return;}
        if(keyboard!=null && keyboard.spaceKey.wasPressedThisFrame && !Portal.IsInsideMemory) AdvanceWithoutPanel();
        Vector2 move=keyboard==null ? Vector2.zero : new Vector2(
            (keyboard.dKey.isPressed||keyboard.rightArrowKey.isPressed?1:0)-(keyboard.aKey.isPressed||keyboard.leftArrowKey.isPressed?1:0),
            (keyboard.wKey.isPressed||keyboard.upArrowKey.isPressed?1:0)-(keyboard.sKey.isPressed||keyboard.downArrowKey.isPressed?1:0));
        Vector2 look=mouse!=null && mouse.rightButton.isPressed ? mouse.delta.ReadValue() : Vector2.zero;
        float climb=keyboard==null ? 0 : (keyboard.spaceKey.isPressed?1:0)-(keyboard.cKey.isPressed?1:0);
#else
        if(Input.GetKeyDown(KeyCode.Escape)&&Portal.IsInsideMemory){ReturnToWaiting();return;}
        if(Input.GetKeyDown(KeyCode.Space)&&!Portal.IsInsideMemory)AdvanceWithoutPanel();
        Vector2 move=new Vector2(Input.GetAxisRaw("Horizontal"),Input.GetAxisRaw("Vertical"));
        Vector2 look=Input.GetMouseButton(1)?new Vector2(Input.GetAxis("Mouse X"),Input.GetAxis("Mouse Y"))*10:Vector2.zero;
        float climb=(Input.GetKey(KeyCode.Space)?1:0)-(Input.GetKey(KeyCode.C)?1:0);
#endif
        if(!Application.isFocused || EventSystem.current!=null && EventSystem.current.IsPointerOverGameObject())return;
        ApplyNavigation(move,look,climb,Time.unscaledDeltaTime);
    }

    public void ApplyNavigation(Vector2 move,Vector2 look,float seconds)
        => ApplyNavigation(move,look,0,seconds);

    public void ApplyNavigation(Vector2 move,Vector2 look,float climb,float seconds)
    {
        if(!CanNavigate)return;
        var selected=EventSystem.current!=null?EventSystem.current.currentSelectedGameObject:null;
        if(selected!=null && selected.GetComponent<TMP_InputField>()!=null)return;
        yaw+=look.x*lookSensitivity;pitch=Mathf.Clamp(pitch-look.y*lookSensitivity,-65,65);
        var camera=Portal.cityCamera.transform;
        camera.rotation=Quaternion.Euler(pitch,yaw,0);
        if(Portal.BalloonRide && Portal.BalloonRide.IsBoarded)
        {
            Portal.BalloonRide.ApplyFlightInput(move,climb,seconds);
            return;
        }
        Vector3 forward=Quaternion.Euler(0,yaw,0)*Vector3.forward;
        Vector3 right=Quaternion.Euler(0,yaw,0)*Vector3.right;
        move=Vector2.ClampMagnitude(move,1);
        Vector3 step=(forward*move.y+right*move.x)*moveSpeed*Mathf.Clamp(seconds,0,.1f);
        Vector2 next=Vector2.ClampMagnitude(walkOffset+new Vector2(step.x,step.z),walkRadius);
        Vector2 delta=next-walkOffset;walkOffset=next;
        // 検索で取得した目線の高さを保つ簡易散策。地形・建物への衝突判定は行わない。
        camera.position+=new Vector3(delta.x,0,delta.y);
        var anchor=camera.GetComponent<CesiumGlobeAnchor>();if(anchor!=null)anchor.Sync();
    }

    private void LateUpdate()
    {
        if(!started)return;
        bool inside=Portal.IsInsideMemory;
        if(wasInside&&!inside)welcome.SetOperatorVisible(!welcome.characterOnlyPresentation);
        wasInside=inside;
        enterButton.interactable=Portal.CanEnterDesktopMemory;
        enterLabel.text=inside?"街を体験中":Portal.CityReady?"街へ入る":"街の準備待ち";
        leaveButton.interactable=inside;
        stateLabel.text=inside && Portal.BalloonRide && Portal.BalloonRide.IsBoarded ?
            "気球で遊覧中　高度 "+Mathf.RoundToInt(Portal.BalloonRide.Altitude)+" m" :
            inside ? (welcome.game.IsComplete?"MEMORY COMPLETE":"記憶のかけら "+welcome.game.CollectedCount+" / 3") : "PC体験モード  ·  Quest / T265 不要";
        bool fullPortrait = welcome.characterOnlyPresentation && !welcome.OperatorVisible && !inside;
        portraitCamera.enabled = !inside && (welcome.OperatorVisible || fullPortrait);
        portrait.enabled = !inside && welcome.OperatorVisible;
        portraitCamera.targetTexture = fullPortrait ? null : portraitTexture;
        if(portraitCamera.enabled)
        {
            var slot=welcome.navigator.modelSlot;
            Vector3 target=slot.position+Portal.doorFrame.up*.82f;
            portraitCamera.transform.position=target-Portal.doorFrame.forward*2.4f;
            portraitCamera.transform.rotation=Quaternion.LookRotation(target-portraitCamera.transform.position,Portal.doorFrame.up);
        }
    }

    private void OnApplicationFocus(bool focus)
    {
        if(!focus && started && Portal.IsInsideMemory && !welcome.characterOnlyPresentation)welcome.SetOperatorVisible(true);
    }
    private void OnDisable()
    {
        if(!configured || welcome==null)return;
        if(Portal!=null)
        {
            Portal.ReturnToReality();
            if(Portal.headCamera!=null)Portal.headCamera.enabled=previousHead;
            if(Portal.door!=null)Portal.door.enabled=previousTracker;
        }
        if(arSession!=null)arSession.enabled=previousAR;
        if(welcome.game!=null && welcome.game.fragmentCountText!=null)welcome.game.fragmentCountText.enabled=previousCount;
        if(portraitCamera!=null){portraitCamera.enabled=false;portraitCamera.targetTexture=null;}
        if(portrait!=null)portrait.texture=null;
        if(portraitTexture!=null){portraitTexture.Release();Destroy(portraitTexture);}
        started=false;
    }
}
