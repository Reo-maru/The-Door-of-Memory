using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>実写を覆わない案内カードと、PC専用の操作画面を分ける。</summary>
[DefaultExecutionOrder(200)]
public sealed class PassthroughWelcomeUI : MonoBehaviour
{
    public DoorNavigatorController navigator;
    public TrackedDoorPortal portal;
    public MemoryGameManager game;
    public Canvas welcomeCanvas;
    public TMP_Text stage;
    public TMP_Text headsetCaption;
    public LoadingSafetyNotice loadingSafety = new LoadingSafetyNotice();
    public TMP_Text balloonExitLabel;
    public TMP_Text credits;
    [InspectorName("Questに出典を表示")]
    public bool showHeadsetCredits;
    public TMP_Text[] creditSources;
    public Image[] steps;
    public Canvas[] operatorCanvases;
    public GraphicRaycaster[] operatorRaycasters;
    public Camera operatorCamera;
    public DesktopOperatorPanel desktop;
    public bool showOperatorOnStart = true;
    [Tooltip("通常の案内UIを隠し、PCではF2でスタッフ操作を開きます。機器の復旧・安全案内は維持します。")]
    public bool characterOnlyPresentation;
    private bool VoiceOnlyWelcome => navigator != null && navigator.questConversation != null && portal != null && !portal.IsDesktopMode;
    public bool OperatorVisible { get; private set; }
    private bool LoadingOutside => navigator != null && portal != null && !portal.IsDesktopMode &&
        !portal.IsInsideMemory && !portal.CityReady && navigator.Session.Current == DoorConversationSession.Step.Loading;
    private bool DoorNeedsAttention => portal.DoorPositionCalibrated && portal.door != null &&
        portal.door.UsesQuestController && !portal.door.IsValid &&
        (!portal.door.HoldingControllerAngle || (portal.door.ShowControllerStandby &&
         !(portal.BalloonRide != null && portal.BalloonRide.IsBoarded)));
    public bool CanOfferLoadingSafety => LoadingOutside && portal.portalView != null && portal.portalView.isActiveAndEnabled &&
        loadingSafety.Available && portal.CanConverse && !portal.NeedsPlacementCheck && !portal.IsAdjustingDoor &&
        portal.PlacementMessage == null && !DoorNeedsAttention;
    public bool ShowingLoadingSafety => loadingSafety.Showing;
    public void ToggleLoadingSafety()
    {
        if (CanOfferLoadingSafety) loadingSafety.Toggle();
    }
    private bool wasInside;
    private string enteredPlace;
    private float arrivalCaptionUntil;
    private Transform labelledDoor;
    public string FlightControls => "右スティックで前後・左右・斜めに移動\n右トリガーを人差し指で引いたまま\nスティックを上に倒すと上昇、下に倒すと下降";
    public string ArrivalCaption => portal != null && portal.IsInsideMemory &&
        Time.unscaledTime < arrivalCaptionUntil ? enteredPlace : null;
    private static readonly Color Active = new Color(.44f, .91f, .8f);
    private static readonly Color Inactive = new Color(.2f, .3f, .35f, .65f);

    public const float CaptionMaxSize = .65f;
    private const float CaptionMinSize = .32f;

    public bool FitHeadsetCaption()
    {
        if (headsetCaption == null || (headsetCaption.enableAutoSizing &&
            headsetCaption.fontSizeMax <= CaptionMaxSize && headsetCaption.fontSizeMin <= headsetCaption.fontSizeMax)) return false;
        // Older Demo2 scenes stored 2.4 as a fixed world-space font size. Fix it
        // before the first visible frame, including when opening a recovered scene.
        headsetCaption.fontSize = CaptionMaxSize;
        headsetCaption.fontSizeMin = CaptionMinSize;
        headsetCaption.fontSizeMax = CaptionMaxSize;
        headsetCaption.enableAutoSizing = true;
        return true;
    }

    private void OnEnable()
    {
        FitHeadsetCaption();
        SetOperatorVisible(showOperatorOnStart);
    }
    private void Update()
    {
#if ENABLE_INPUT_SYSTEM
        bool toggle = Keyboard.current != null && Keyboard.current.f2Key.wasPressedThisFrame;
        bool safetyKey = Keyboard.current != null && Keyboard.current.f3Key.wasPressedThisFrame;
#else
        bool toggle = Input.GetKeyDown(KeyCode.F2);
        bool safetyKey = Input.GetKeyDown(KeyCode.F3);
#endif
        if (safetyKey) ToggleLoadingSafety();
        if (toggle)
        {
            if (desktop != null) desktop.TogglePanel();
            else SetOperatorVisible(!OperatorVisible);
        }
    }
    private void LateUpdate()
    {
        if (portal == null || navigator == null) return;
        UpdateExitLabel(portal.BalloonRide != null ? portal.BalloonRide.ReturnDoorMarker : null);
        if (portal.IsInsideMemory && !wasInside && portal.mover != null)
        {
            string place = portal.mover.DestinationName;
            string area = portal.mover.DestinationArea;
            enteredPlace = string.IsNullOrEmpty(place) ? null :
                string.IsNullOrEmpty(area) || area == place ? place :
                area.EndsWith(place, System.StringComparison.Ordinal) ? area : place + "　／　" + area;
            arrivalCaptionUntil = Time.unscaledTime + 4.5f;
        }
        wasInside = portal.IsInsideMemory;
        int progress = StepIndex(navigator.Session.Current);
        if (stage != null) stage.text = StageText(navigator.Session.Current);
        for (int i=0; i<steps.Length; i++) if (steps[i] != null) steps[i].color = i <= progress ? Active : Inactive;
        bool modelOnly = characterOnlyPresentation || VoiceOnlyWelcome;
        if (welcomeCanvas != null) welcomeCanvas.enabled = !modelOnly && !portal.IsInsideMemory && !portal.IsDesktopMode;
        if (characterOnlyPresentation)
        {
            if (navigator.dialogue != null) navigator.dialogue.enabled = false;
            if (navigator.microphoneStatus != null) navigator.microphoneStatus.enabled = false;
            if (portal.headsetStatus != null) portal.headsetStatus.enabled = false;
        }
        bool missingPassthrough = VoiceOnlyWelcome && portal.WaitingForPassthrough;
        bool showSearchIssue = navigator.Session.Current == DoorConversationSession.Step.Confirm &&
            !string.IsNullOrEmpty(navigator.Session.SearchIssue);
        bool doorNeedsAttention = DoorNeedsAttention;
        string placement = portal.NeedsPlacementCheck
            ? (portal.HasRecoveryPreview ? "係員がドアの位置を確認しています。そのままお待ちください。" : "ドアの位置を確認しています。")
            : portal.PlacementMessage;
        var guide = navigator.questConversation;
        bool showVoiceInput = VoiceOnlyWelcome && guide.ShowInputStatus && (!portal.IsInsideMemory || guide.ConversationStarted);
        string entryStatus = VoiceOnlyWelcome && !portal.IsInsideMemory
            ? portal.CityReady ? portal.Status : navigator.Session.Current == DoorConversationSession.Step.Loading ? "景色を準備しています" : null
            : null;
        if (portal.CityReady && portal.CanConverse && portal.DoorPositionCalibrated && portal.UsingT265Fallback)
            entryStatus = "実物のドアを開け、手前から枠の中央を通ってください。";
        bool canShowSafety = CanOfferLoadingSafety;
        var safetyFrame = loadingSafety.Update(gameObject, LoadingOutside, canShowSafety,
            canShowSafety && portal.WaitingViewLosesPrecision, Time.realtimeSinceStartupAsDouble);
        if (portal.portalView != null) portal.portalView.LoadingSafetyFrame = safetyFrame;
        if (headsetCaption != null) headsetCaption.gameObject.SetActive(!ShowingLoadingSafety && !portal.IsDesktopMode &&
            (!modelOnly || portal.IsInsideMemory || missingPassthrough || placement != null || doorNeedsAttention || showSearchIssue || showVoiceInput || entryStatus != null));
        if (headsetCaption != null)
        {
            headsetCaption.text = placement ?? (showSearchIssue ? navigator.Session.Prompt : missingPassthrough ? "実景映像を待っています。PC の Meta Horizon Link でパススルーを有効にし、Link を再接続してください。" : showVoiceInput ? guide.Status : doorNeedsAttention ? portal.door.Status : entryStatus != null ? entryStatus : portal.IsInsideMemory ?
                InsideCaption() :
                !portal.CanConverse || !portal.DoorPositionCalibrated || !(portal.door.IsValid || portal.UsingT265Fallback) ?
                "体験の準備中です。そのままお待ちください。" :
                portal.CityReady ? "準備ができました。ドアを開けてくぐってください。" : "");
        }
        if (credits != null)
        {
            bool show = showHeadsetCredits && portal.IsInsideMemory && !portal.IsDesktopMode;
            credits.gameObject.SetActive(show);
            if (show)
            {
                credits.text = string.Join("\n", creditSources.Where(t => t != null).Select(t => t.text));
                if (portal.wind != null && portal.wind.UsesDestinationWeather)
                    credits.text += "\n気象データ：Open-Meteo (CC BY 4.0)";
            }
        }
    }

    private string InsideCaption()
    {
        if (portal.BalloonRide != null && portal.BalloonRide.IsBoarded)
        {
            if (!string.IsNullOrEmpty(portal.BalloonRide.HorizontalFlightHint)) return portal.BalloonRide.HorizontalFlightHint;
            if (ArrivalCaption != null) return ArrivalCaption;
            if (Time.unscaledTime < arrivalCaptionUntil + 5f) return FlightControls;
            if (Time.unscaledTime < arrivalCaptionUntil + 10f)
                return "帰りは緑の枠のドアを開けて通ってください。\n右スティックの押し込みでも戻れます。";
            return "";
        }
        if (ArrivalCaption != null) return ArrivalCaption;
        return game != null && game.IsComplete ? "MEMORY COMPLETE  —  緑の枠から現実へ" :
            "記憶のかけら " + (game != null ? game.CollectedCount : 0) + " / 3    ·    緑の枠から戻れます";
    }

    private void UpdateExitLabel(Transform marker)
    {
        if (balloonExitLabel == null) return;
        if (marker != labelledDoor)
        {
            // The PC basket and the tracked doorway each have a different moving parent.
            var label = balloonExitLabel.transform;
            label.SetParent(marker != null ? marker.parent : portal.doorFrame, false);
            if (marker != null)
            {
                label.SetLocalPositionAndRotation(
                    marker.localPosition + marker.localRotation * new Vector3(0f, portal.doorHeight + .1f, .04f),
                    marker.localRotation * Quaternion.Euler(0f, 180f, 0f));
                label.gameObject.layer = marker.gameObject.layer;
            }
            labelledDoor = marker;
        }
        bool visible = marker != null && marker.gameObject.activeInHierarchy;
        if (balloonExitLabel.gameObject.activeSelf != visible) balloonExitLabel.gameObject.SetActive(visible);
    }

    public void SetOperatorVisible(bool visible)
    {
        OperatorVisible = visible;
        foreach (var canvas in operatorCanvases) if (canvas != null) canvas.enabled = visible;
        foreach (var raycaster in operatorRaycasters) if (raycaster != null) raycaster.enabled = visible;
        // PCの開閉ボタンと景色プレビューは、パネルを閉じても使えるよう残す。
        bool available = visible || (!characterOnlyPresentation && !VoiceOnlyWelcome) ||
            (portal != null && portal.IsDesktopMode && portal.IsInsideMemory);
        if (operatorCamera != null) operatorCamera.enabled = visible || (desktop != null && available);
        if (desktop != null) desktop.SetDisplay(available, visible);
    }
    public static int StepIndex(DoorConversationSession.Step step) =>
        step == DoorConversationSession.Step.Memory ? 1 :
        step == DoorConversationSession.Step.Confirm || step == DoorConversationSession.Step.Loading ? 2 :
        step == DoorConversationSession.Step.Ready || step == DoorConversationSession.Step.Exploring || step == DoorConversationSession.Step.Returned ? 3 : 0;
    public static string StageText(DoorConversationSession.Step step) =>
        step == DoorConversationSession.Step.Memory ? "02  見たい情景を教えてください" :
        step == DoorConversationSession.Step.Confirm ? "場所の確認・再試行" :
        step == DoorConversationSession.Step.Loading ? "03  記憶の景色を準備しています" :
        step == DoorConversationSession.Step.Ready ? "04  扉の向こうへ" :
        step == DoorConversationSession.Step.Exploring ? "04  記憶の街を体験中" :
        step == DoorConversationSession.Step.Returned ? "おかえりなさい" : "01  行き先と情景を教えてください";
    private void OnDisable()
    {
        loadingSafety.Reset();
        if (portal != null && portal.portalView != null) portal.portalView.LoadingSafetyFrame = null;
        UpdateExitLabel(null);
        SetOperatorVisible(false);
        if (desktop != null) desktop.SetDisplay(false, false);
        if (operatorCamera != null) operatorCamera.enabled = false;
    }
    private void OnDestroy() => loadingSafety.Dispose();
}
