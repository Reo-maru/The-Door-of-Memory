using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>PCのマウス・文字入力を、既存のナビゲーターと検索へ接続する。</summary>
[DefaultExecutionOrder(210)]
public sealed class DesktopOperatorPanel : MonoBehaviour
{
    public PassthroughWelcomeUI welcome;
    public Canvas controlsCanvas;
    public Canvas previewCanvas;
    public GameObject conversationPanel;
    public TMP_Text toggleLabel, stage, prompt, voiceStatus, equipmentStatus, previewHint, previewCredits;
    public TMP_InputField replyInput;
    public Button beginButton, retryButton, sendButton, returnButton;
    public Button frontResetButton, frontConfirmButton;
    public RawImage cityPreview;
    public AspectRatioFitter previewAspect;
    public Button RecoveryButton { get; private set; }
    private Button closedMountButton, visualMatchButton;
    private Button safetyButton;
    private TMP_Text safetyButtonLabel;
    private bool recoveryPanelOffered, openedForRecovery;
    private string weatherFeedback;
    private PcExhibitOutputPanel outputs;
    private DoorNavigatorController Navigator => welcome != null ? welcome.navigator : null;
    private MemoryDoor.Demo2.Demo2Piichan QuestGuide => Navigator != null && !Navigator.portal.IsDesktopMode
        ? Navigator.questConversation : null;
    private bool VoiceBusy => QuestGuide != null && QuestGuide.VoiceTurnInProgress;
    private bool CanReply => Application.isPlaying && Navigator != null && Navigator.isActiveAndEnabled &&
        !Navigator.portal.IsInsideMemory && Navigator.Session.ExpectsReply;
    private bool CanAskGuide => QuestGuide != null && QuestGuide.ConversationStarted && QuestGuide.isActiveAndEnabled &&
        !Navigator.portal.IsInsideMemory && !Navigator.flow.mover.IsSearching;

    private void Start()
    {
        if (welcome != null && welcome.portal != null && controlsCanvas && conversationPanel)
            outputs = PcExhibitOutputPanel.Create(this);
        bool physical = welcome != null && welcome.portal != null && !welcome.portal.IsDesktopMode;
        if (frontResetButton) frontResetButton.gameObject.SetActive(physical);
        if (frontConfirmButton) frontConfirmButton.gameObject.SetActive(false);
        if (QuestGuide != null) retryButton.GetComponentInChildren<TMP_Text>(true).text = "ピーちゃんに質問";
        if (welcome == null || welcome.portal == null || welcome.portal.IsDesktopMode) return;
        // Recovery takes the start button's place until the operator clears the physical door.
        // Separate click targets also discard a held mouse press if tracking changes underneath it.
        closedMountButton = CreateRecoveryButton("閉扉と固定を確認して復帰", true);
        visualMatchButton = CreateRecoveryButton("閉扉と枠を確認して復帰", false);
        safetyButton = CreateContextButton("安全案内を表示  /  F3");
        safetyButton.onClick.AddListener(welcome.ToggleLoadingSafety);
        safetyButtonLabel = safetyButton.GetComponentInChildren<TMP_Text>(true);
        returnButton.GetComponentInChildren<TMP_Text>(true).text = "体験終了・次の方へ";
    }

    private Button CreateRecoveryButton(string caption, bool confirmsMount)
    {
        var button = CreateContextButton(caption);
        button.onClick.AddListener(() => ConfirmDoorRecovery(button, confirmsMount));
        return button;
    }

    private Button CreateContextButton(string caption)
    {
        var button = Instantiate(beginButton, beginButton.transform.parent, false);
        button.name = caption;
        button.onClick = new Button.ButtonClickedEvent();
        button.interactable = true;
        button.GetComponentInChildren<TMP_Text>(true).text = caption;
        button.gameObject.SetActive(false);
        return button;
    }

    private void OnEnable()
    {
        if (welcome != null && welcome.portal != null) welcome.portal.VisitorFinished += ClearDraft;
    }

    private void OnDisable()
    {
        if (welcome != null && welcome.portal != null) welcome.portal.VisitorFinished -= ClearDraft;
    }

    private void ClearDraft()
    {
        if (replyInput != null) replyInput.SetTextWithoutNotify("");
        weatherFeedback = null;
    }

    public void SetDisplay(bool available, bool expanded)
    {
        if ((!available || !expanded) && outputs) outputs.Close();
        controlsCanvas.enabled = available && (!welcome.characterOnlyPresentation || expanded);
        var raycaster = controlsCanvas.GetComponent<GraphicRaycaster>();
        if (raycaster != null) raycaster.enabled = controlsCanvas.enabled;
        previewCanvas.enabled = available;
        conversationPanel.SetActive(expanded);
        previewHint.gameObject.SetActive(!expanded && !welcome.characterOnlyPresentation);
        if (previewCredits != null) previewCredits.gameObject.SetActive(available && !expanded && cityPreview.enabled);
        toggleLabel.text = expanded ? (welcome.portal.IsDesktopMode ? "入力パネルを閉じる  /  F2" : "景色を大きく表示  /  F2") : "PC操作を開く  /  F2";
        if (!expanded && EventSystem.current != null)
            EventSystem.current.SetSelectedGameObject(null);
    }

    public void TogglePanel()
    {
        openedForRecovery = false;
        welcome.SetOperatorVisible(!welcome.OperatorVisible);
    }

    public void ResetDoorFront()
    {
        if (Application.isPlaying && welcome && welcome.portal) welcome.portal.PreviewDoorInFront();
    }

    public void ConfirmDoorFront()
    {
        if (Application.isPlaying && welcome && welcome.portal && welcome.portal.IsAdjustingDoor)
            welcome.portal.ToggleStickAlignment();
    }

    private void ConfirmDoorRecovery(Button pressedButton, bool confirmsMount)
    {
        var portal = welcome.portal;
        if (!Application.isPlaying || !welcome.OperatorVisible || !portal.NeedsPlacementCheck ||
            !portal.HasRecoveryPreview || pressedButton != RecoveryButton) return;
        if (confirmsMount && !portal.CanConfirmFromClosedMount) return;
        portal.ToggleStickAlignment();
    }

    private void UpdateRecoveryControls(TrackedDoorPortal portal)
    {
        if (closedMountButton == null) return;
        bool preview = portal.HasRecoveryPreview;
        if (preview && !recoveryPanelOffered)
        {
            recoveryPanelOffered = true;
            if (!welcome.OperatorVisible)
            {
                openedForRecovery = true;
                welcome.SetOperatorVisible(true);
            }
        }
        else if (!portal.NeedsPlacementCheck)
        {
            recoveryPanelOffered = false;
            if (openedForRecovery) welcome.SetOperatorVisible(false);
            openedForRecovery = false;
        }
        RecoveryButton = preview ? (portal.CanConfirmFromClosedMount ? closedMountButton : visualMatchButton) : null;
        closedMountButton.gameObject.SetActive(RecoveryButton == closedMountButton);
        visualMatchButton.gameObject.SetActive(RecoveryButton == visualMatchButton);
        bool offerSafety = !preview && welcome.CanOfferLoadingSafety;
        safetyButton.gameObject.SetActive(offerSafety);
        if (offerSafety) safetyButtonLabel.text = welcome.ShowingLoadingSafety ? "安全案内を閉じる  /  F3" : "安全案内を表示  /  F3";
        beginButton.gameObject.SetActive(!preview && !offerSafety);
    }

    public void BeginConversation()
    {
        if (!Application.isPlaying || Navigator == null || !beginButton.interactable || VoiceBusy) return;
        if (QuestGuide != null && !QuestGuide.ConversationStarted) QuestGuide.BeginExperience();
        else Navigator.BeginConversation();
        ClearDraft();
        replyInput.interactable = CanReply;
        if (Navigator.Session.ExpectsReply) replyInput.ActivateInputField();
    }

    public void SendReply()
    {
        if (VoiceBusy || string.IsNullOrWhiteSpace(replyInput.text)) return;
        if (Navigator != null && Navigator.CanChangeWeather)
        {
            if (!Navigator.TryChangeWeather(replyInput.text))
            {
                weatherFeedback = "「春にして」「雪を降らせて」「晴れに戻して」のように入力してください。";
                return;
            }
            weatherFeedback = null;
            replyInput.SetTextWithoutNotify("");
            return;
        }
        if (!CanReply) return;
        // Enterでは送信しない。日本語IMEの変換確定で検索が走ることを防ぐ。
        Navigator.SubmitTranscript(replyInput.text.Trim());
        replyInput.SetTextWithoutNotify("");
        replyInput.interactable = CanReply;
        if (Navigator.Session.ExpectsReply) replyInput.ActivateInputField();
    }

    public void RetryMicrophone()
    {
        // This saved button also serves the PC operator when the headset owns the microphone.
        if (QuestGuide != null)
        {
            if (!CanAskGuide || VoiceBusy || string.IsNullOrWhiteSpace(replyInput.text)) return;
            QuestGuide.Ask(replyInput.text.Trim());
            replyInput.SetTextWithoutNotify("");
            return;
        }
        if (CanReply) Navigator.RetryMicrophone();
    }

    public void ReturnToReality()
    {
        if (!Application.isPlaying || Navigator == null) return;
        var portal = Navigator.portal;
        if (portal.IsDesktopMode) portal.ReturnToReality();
        else if (portal.HasVisitedMemory) portal.FinishVisitor();
    }

    private void LateUpdate()
    {
        var nav = Navigator;
        if (nav == null) return;
        var portal = nav.portal;
        UpdateRecoveryControls(portal);
        bool inside = portal.IsInsideMemory;
        if (frontResetButton) frontResetButton.interactable = !inside;
        if (frontConfirmButton) frontConfirmButton.gameObject.SetActive(!portal.IsDesktopMode && portal.IsAdjustingDoor);
        bool flying = inside && portal.BalloonRide != null && portal.BalloonRide.IsBoarded;
        bool busy = nav.flow.mover.IsSearching || (portal.loadingScreen != null && portal.loadingScreen.IsBusy);
        stage.text = flying ? "気球で遊覧中" :
            inside && welcome.game != null && welcome.game.IsComplete ? "MEMORY COMPLETE" : PassthroughWelcomeUI.StageText(nav.Session.Current);
        prompt.text = nav.Session.Current == DoorConversationSession.Step.Idle ?
            "「会話をはじめる」を押して、行きたい場所と見たい情景を送ってください。" : nav.Session.Prompt;
        if (flying)
            prompt.text = portal.BalloonRide.HorizontalFlightHint ?? (portal.IsDesktopMode
                ? "WASD・矢印キーは同時押しで斜め移動。Spaceで上昇、Cで下降、Escで帰還。"
                : welcome.FlightControls + "\n緑の枠の実物ドアを開けて戻るか、右スティックを押し込んでください。");
        if (!portal.IsDesktopMode && !inside && portal.CityReady)
            prompt.text = portal.Status;
        if(nav.Session.Current == DoorConversationSession.Step.Loading && portal.loadingScreen != null)
            prompt.text += "\n" + portal.loadingScreen.stageText.text;
        if (portal.HasRecoveryPreview)
        {
            stage.text = "係員によるドア位置の確認";
            prompt.text = RecoveryButton == closedMountButton
                ? "係員が実物のドアが完全に閉じていることを目で確かめてください。\n左コントローラーの取り付け位置と向きが初回校正のままであれば、下の復帰ボタンを押してください。"
                : "閉じた実物ドアと左コントローラーの取り付けを確認してください。\n黄色い枠が実物の両端・蝶番に合えば、下の復帰ボタンを押してください。";
        }
        voiceStatus.text = QuestGuide != null
            ? QuestGuide.Status + "\n行き先・思い出は「返答を送る」、自由な会話は「ピーちゃんに質問」で送信します。"
            : "音声：" + nav.Status + "\n文字での返答は、マイクやQuestが未接続でも使えます。";
        if (nav.CanChangeWeather && (QuestGuide == null || !QuestGuide.ShowInputStatus))
            voiceStatus.text = weatherFeedback ?? ("情景：" + nav.flow.interpreter.weather.SceneLabel +
                "　「小雨にして」「雷雨にして」「晴れに戻して」と入力して送信できます。");
        equipmentStatus.text = (portal.IsDesktopMode ? "PCモード：" : "ドア・Quest：") + portal.Status;
        if (portal.HasRecoveryPreview)
            equipmentStatus.text = RecoveryButton == closedMountButton
                ? "装着者はドアの手前（現実側）でお待ちください。"
                : "装着者がドアの手前にいる状態で確認します。PCから実景が見えない場合は、係員がQuestを装着してください。";
        beginButton.interactable = nav.isActiveAndEnabled && !inside && !busy && !VoiceBusy;
        bool hasText = !string.IsNullOrWhiteSpace(replyInput.text);
        retryButton.interactable = QuestGuide != null ? CanAskGuide && hasText && !VoiceBusy && !busy :
            CanReply && DoorNavigatorVoice.SupportsRecognition && portal.CanConverse && (portal.IsDesktopMode || portal.DoorPositionCalibrated);
        replyInput.interactable = CanReply || nav.CanChangeWeather || (CanAskGuide && !busy);
        sendButton.interactable = (CanReply || nav.CanChangeWeather) && hasText && !VoiceBusy;
        returnButton.interactable = portal.IsDesktopMode ? inside : portal.HasVisitedMemory;

        // 読み込み途中の街はPCにも出さず、既存の公開完了を待つ。
        var texture = portal.cityCamera != null ? portal.cityCamera.targetTexture : null;
        bool showPreview = portal.CityReady && inside && portal.loadingScreen != null && !portal.loadingScreen.IsCovered && texture != null;
        cityPreview.texture = showPreview ? texture : null;
        cityPreview.enabled = showPreview;
        if (previewCredits != null)
        {
            previewCredits.gameObject.SetActive(showPreview && !welcome.OperatorVisible);
            if (previewCredits.gameObject.activeSelf)
            {
                string text = "";
                foreach (var source in welcome.creditSources)
                    if (source != null) text += (text.Length > 0 ? "\n" : "") + source.text;
                previewCredits.text = text;
            }
        }
        if (showPreview) previewAspect.aspectRatio = (float)texture.width / Mathf.Max(1, texture.height);
        string controls = flying
            ? "WASD / 矢印で移動　Spaceで上昇　Cで下降　右ドラッグで見回す　Escで戻る"
            : "WASD / 矢印で移動　右ドラッグで見回す　Escで戻る";
        previewHint.text = showPreview ? (welcome.ArrivalCaption ?? (portal.IsDesktopMode ? controls : "PCの景色プレビュー")) :
            busy ? "景色を準備しています。PC操作から進行を確認できます。" :
            portal.IsDesktopMode && portal.CityReady ? "準備ができました。「街へ入る」から出発してください。" :
            portal.CityReady ? portal.Status :
            "待機中  ·  PC操作から会話や場所検索をはじめてください";
    }
}
