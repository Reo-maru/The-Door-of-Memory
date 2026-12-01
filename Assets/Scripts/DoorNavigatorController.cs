using TMPro;
using UnityEngine;

/// <summary>現実側の会話と既存検索を接続。世界の切り替えはTrackedDoorPortalだけが担当。</summary>
public sealed class DoorNavigatorController : MonoBehaviour
{
    public TrackedDoorPortal portal;
    public DemoFlowController flow;
    public DoorNavigatorVoice voice;
    public Transform presentation;
    public Transform modelSlot;
    [Tooltip("用意した人型Prefab。足元原点、身長をメートル単位に調整してください。")]
    public GameObject navigatorPrefab;
    public TMP_Text dialogue;
    public TMP_Text microphoneStatus;
    [Tooltip("ドアの現実側に配置するマイク位置（ドア枠のローカル座標）。")]
    public Vector3 microphonePosition = new Vector3(-.9f, 0, -.7f);
    [Min(.3f)] public float conversationRadius = 1.6f;
    public bool automaticStart = true;
    public bool handsFreeDesktop;
    public bool voiceOnlyGuidance;
    [Range(0, 3)] public int maximumAutomaticVoiceRetries = 2;
    public MemoryDoor.Demo2.Demo2Piichan questConversation;
    public DoorConversationSession Session { get; } = new DoorConversationSession();
    public string Status { get; private set; } = "現実側で待機中";
    public bool CanChangeWeather => started && flow.interpreter.weather != null && !flow.mover.IsSearching &&
        (portal.IsInsideMemory || (portal.CityReady && Session.Current == DoorConversationSession.Step.Ready));
    public bool TryChangeWeather(string text) => CanChangeWeather && flow.interpreter.weather.TryChange(text);
    private bool started, wasInside, wasReady, waitingToListen, pausedForDistance;
    private float listenAfter;
    private string failure;
    private bool desktopMicrophoneEnabled;
    private int automaticVoiceRetries;

    private void Start()
    {
        if (portal == null || flow == null || voice == null || presentation == null || modelSlot == null ||
            flow.mover == null || flow.interpreter == null || flow.searchButton == null)
        { Debug.LogError("Navigatorの参照が不足しています。Setup Door Navigatorを実行してください。", this); enabled = false; return; }
        if (navigatorPrefab != null || (questConversation != null && questConversation.piichan != null))
        {
            var model = questConversation != null && questConversation.piichan != null
                ? questConversation.piichan : Instantiate(navigatorPrefab, modelSlot, false);
            var animation = model.GetComponentInChildren<PichanNavigatorAnimation>(true);
            if (animation != null) { animation.Bind(voice, Session); animation.questVoice = questConversation; }
            foreach (Transform child in model.GetComponentsInChildren<Transform>(true)) child.gameObject.layer = 5;
            foreach (var collider in model.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
            foreach (var body in model.GetComponentsInChildren<Rigidbody>(true)) { body.isKinematic = true; body.useGravity = false; }
        }
        Session.DesktopMode = portal.IsDesktopMode;
        Session.VoiceOnlyGuidance = voiceOnlyGuidance;
        desktopMicrophoneEnabled = handsFreeDesktop && DoorNavigatorVoice.SupportsRecognition;
        started = true;
        Subscribe(); ShowPrompt(false);
    }

    private void OnEnable() { if (started) Subscribe(); }
    private void Subscribe()
    {
        portal.VisitorFinished += ResetForNextVisitor;
        voice.Recognized += VoiceRecognized; voice.Failed += VoiceFailed;
        flow.mover.OnSearchStarted += SearchStarted;
        flow.mover.OnSearchFailed += SearchFailed;
    }

    private void ResetForNextVisitor()
    {
        Session.ResetForNextVisitor();
        if (questConversation != null) questConversation.ResetForNextVisitor();
        wasInside = wasReady = pausedForDistance = desktopMicrophoneEnabled = false;
        desktopMicrophoneEnabled = handsFreeDesktop && DoorNavigatorVoice.SupportsRecognition;
        automaticVoiceRetries = 0;
        if (flow.mover.placeInput != null) flow.mover.placeInput.SetTextWithoutNotify("");
        if (flow.mover.statusText != null) flow.mover.statusText.text = "";
        if (flow.interpreter.memoryInput != null) flow.interpreter.memoryInput.SetTextWithoutNotify("");
        if (flow.interpreter.statusText != null) flow.interpreter.statusText.text = "";
        ShowPrompt(false);
        SetStatus("次の方の会話開始を待っています");
    }

    private void Update()
    {
        if (!started) return;
        bool inside = portal.IsInsideMemory;
        presentation.gameObject.SetActive(!inside);
        if (inside != wasInside)
        {
            wasInside = inside;
            if (inside) { Session.Entered(); CancelTurn(); }
            else if (Session.Current == DoorConversationSession.Step.Exploring)
            { Session.Returned(); ShowPrompt(true); }
        }
        if (portal.CityReady && !wasReady && !inside) { Session.Ready(); ShowPrompt(true); }
        wasReady = portal.CityReady;
        if (inside) return;
        if (questConversation != null && !portal.IsDesktopMode) return;
        bool near = NearMicrophone();
        if (!near)
        {
            if (voice.IsListening || waitingToListen || voice.IsSpeaking) { CancelTurn(); pausedForDistance = Session.ExpectsReply; }
            SetStatus("ドア付近のマイクへお越しください。"); return;
        }
        if (automaticStart && (!portal.IsDesktopMode || desktopMicrophoneEnabled && handsFreeDesktop) &&
            Session.Current == DoorConversationSession.Step.Idle) BeginConversation();
        if (pausedForDistance) { pausedForDistance = false; ShowPrompt(true); }
        // 音声出力の終了後にも間を空けて、ナビゲーター自身の声を認識しない。
        if (voice.IsSpeaking) listenAfter = Time.unscaledTime + .7f;
        if (waitingToListen && Time.unscaledTime >= listenAfter && !voice.IsSpeaking)
        { waitingToListen = false; voice.Listen(); }
        SetStatus(failure ?? (voice.IsSpeaking ? "案内中…" : voice.IsListening ? voice.Status :
            portal.IsDesktopMode && !desktopMicrophoneEnabled ? "文字で返答してください。Windowsではマイクでの返答も選べます。" :
            Session.ExpectsReply ? "お話を伺います" : "マイク待機中"));
    }

    private bool NearMicrophone()
    {
        if (portal.IsDesktopMode) return portal.CanConverse;
        if (!portal.CanConverse || !portal.DoorPositionCalibrated) return false;
        Vector3 head = DoorPoseMath.DoorLocalPoint(portal.headCamera.transform.localPosition,
            portal.doorFrame.localPosition, portal.doorFrame.localRotation);
        Vector3 delta = head - microphonePosition; delta.y = 0;
        return head.z < 0 && delta.sqrMagnitude <= conversationRadius * conversationRadius;
    }

    public void BeginConversation()
    {
        if (!started || portal.IsInsideMemory || flow.mover.IsSearching ||
            (portal.loadingScreen != null && portal.loadingScreen.IsBusy)) return;
        portal.SuspendEntryForConversation(); wasReady = false;
        automaticVoiceRetries = 0;
        Session.Begin(); ShowPrompt(true);
    }

    public void SubmitTranscript(string text)
    {
        if (!started || portal.IsInsideMemory || !Session.ExpectsReply || string.IsNullOrWhiteSpace(text)) return;
        CancelTurn(); failure = null;
        automaticVoiceRetries = 0;
        bool search = Session.Submit(text);
        if (Session.Current == DoorConversationSession.Step.Place)
        { portal.SuspendEntryForConversation(); wasReady = false; }
        if (!search) { ShowPrompt(true); return; }
        if (!flow.searchButton.interactable || flow.mover.IsSearching)
        { Session.Failed(); ShowPrompt(true); return; }
        flow.mover.placeInput.text = Session.Place;
        flow.interpreter.memoryInput.text = Session.Memory;
        // 既存のApplyFromText -> SearchAndMoveをそのまま1回だけ実行する。
        flow.searchButton.onClick.Invoke();
        if (!flow.mover.IsSearching && !portal.CityReady && Session.SearchIssue == null)
        { Session.Failed(); ShowPrompt(true); }
    }

    private void SearchStarted(string query)
    { Session.Loading(query, flow.interpreter.memoryInput.text); wasReady = false; ShowPrompt(true); }
    private void SearchFailed(string reason) { Session.Failed(reason); ShowPrompt(true); }
    private void VoiceRecognized(string text) { if (NearMicrophone()) SubmitTranscript(text); }
    private void VoiceFailed(string message)
    {
        waitingToListen = false;
        if (voiceOnlyGuidance && voice.LastFailureCanRetry && Session.ExpectsReply && NearMicrophone() &&
            automaticVoiceRetries < maximumAutomaticVoiceRetries)
        {
            automaticVoiceRetries++;
            ShowPrompt(true);
            return;
        }
        failure = message; SetStatus(message);
    }
    public void RetryMicrophone()
    {
        if (!started || !Session.ExpectsReply || portal.IsInsideMemory) return;
        if (portal.IsDesktopMode) desktopMicrophoneEnabled = true;
        automaticVoiceRetries = 0;
        failure = null; ShowPrompt(true);
    }
    private void ShowPrompt(bool speak)
    {
        CancelTurn(); failure = null;
        if (dialogue != null) dialogue.text = Session.Prompt;
        if (questConversation != null && !portal.IsDesktopMode) return;
        if (speak) voice.Speak(Session.Prompt,
            voice.recordings != null ? voice.recordings.Resolve(Session.CurrentCue) : null,
            voiceOnlyGuidance ? SpokenContinuation(Session.CurrentCue) : null,
            questConversation != null && !portal.IsDesktopMode);
        waitingToListen = speak && Session.ExpectsReply && (!portal.IsDesktopMode || desktopMicrophoneEnabled);
        listenAfter = Time.unscaledTime + Mathf.Clamp(Session.Prompt.Length * .045f, 2, 12);
    }
    public static string SpokenContinuation(DoorConversationSession.Cue cue)
    {
        switch (cue)
        {
            case DoorConversationSession.Cue.AskPlace:
                return "場所と、そこで見たい情景をまとめて話しても構いません。";
            case DoorConversationSession.Cue.AskMemory:
                return "時間帯、天気、思い出などを一つ教えてください。";
            case DoorConversationSession.Cue.ReadyDoor:
                return "ドアを開けて、ゆっくりくぐってください。戻るときは緑の枠から同じドアを通ってください。";
            case DoorConversationSession.Cue.ReadyDesktop:
                return "スペースキーで街へ入れます。エスケープキーでここへ戻れます。";
            case DoorConversationSession.Cue.Returned:
                return "同じ景色へ行くなら、もう一度。別の場所なら、別の場所、と話してください。";
            default: return null;
        }
    }
    private void SetStatus(string text) { Status = text; if (microphoneStatus != null) microphoneStatus.text = text; }
    private void CancelTurn() { waitingToListen = false; if (voice != null) { voice.CancelListening(); voice.StopSpeech(); } }
    private void OnDisable()
    {
        if (!started) return;
        CancelTurn(); if (presentation != null) presentation.gameObject.SetActive(false);
        if (portal != null) portal.VisitorFinished -= ResetForNextVisitor;
        if (voice != null) { voice.Recognized -= VoiceRecognized; voice.Failed -= VoiceFailed; }
        if (flow != null && flow.mover != null) { flow.mover.OnSearchStarted -= SearchStarted; flow.mover.OnSearchFailed -= SearchFailed; }
    }
}
