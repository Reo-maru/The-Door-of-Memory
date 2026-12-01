#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
#define DEMO2_WINDOWS_AUDIO
#endif
using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Networking;
using UnityEngine.XR;
#if DEMO2_WINDOWS_AUDIO
using UnityEngine.Windows.Speech;
#endif

namespace MemoryDoor.Demo2
{
    [DefaultExecutionOrder(300), DisallowMultipleComponent]
    public sealed class Demo2Piichan : MonoBehaviour
    {
        [Serializable] public class RecordedLine
        {
            [Tooltip("クリップの中で実際に話している言葉")] public string transcript;
            [Tooltip("この返事に合う質問。複数は改行か | で区切る")] [TextArea] public string exampleQuestions;
            public AudioClip clip;

            public bool Matches(string question)
            {
                var key = Key(question);
                if (key.Length == 0) return false;
                foreach (var example in (exampleQuestions ?? "").Split('\n', '|'))
                    if (Key(example) == key) return true;
                return false;
            }
        }

        [Header("Demo2 のシーン内のオブジェクト")]
        public GameObject startUI;
        public GameObject piichan;
        public DoorNavigatorController navigator;
        [Tooltip("開始ボタンが呼んでいた初期化がある場合に登録します")] public UnityEvent onSceneReady = new UnityEvent();
        [Header("ピーちゃんの収録音声")]
        public RecordedLine[] recordings = new RecordedLine[0];
        public bool playOpeningLine = true;
        [Header("PC 上の会話サービス")]
        public string ollamaModel = "qwen2.5:3b";
        [Tooltip("VOICEVOX のスタイル ID")] public int speakerId = 3;
        [TextArea] public string character = "あなたは卒業制作の案内役、ピーちゃんです。相手が行きたい場所や思い出を聞き、その人の言葉に合わせて親しみやすい日本語で返します。雑談にも答えます。現実の扉を開けたり、映像を生成したりしたと断言しません。";
        [Header("動作確認")]
        [TextArea] public string testQuestion = "何を話せばいい？";
        [SerializeField] private string status;
        [SerializeField] private string lastQuestion;
        [SerializeField] private string lastReply;

#if UNITY_EDITOR_WIN
        private IEnumerator EnsureLocalService(string name, string url, System.Diagnostics.ProcessStartInfo start)
        {
            using (var ping = UnityWebRequest.Get(url))
            {
                ping.timeout = 2;
                yield return ping.SendWebRequest();
                if (ping.result == UnityWebRequest.Result.Success) yield break;
            }
            if (!System.IO.File.Exists(start.FileName))
            {
                Debug.LogWarning(name + " が見つかりません: " + start.FileName, this);
                yield break;
            }
            try
            {
                start.UseShellExecute = false;
                start.CreateNoWindow = true;
                start.WorkingDirectory = System.IO.Path.GetDirectoryName(start.FileName);
                using (System.Diagnostics.Process.Start(start)) { }
            }
            catch (Exception error) { Debug.LogWarning(name + " を起動できません: " + error.Message, this); }
        }

        private void StartEditorServices()
        {
            string folder = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "../Tools/Demo2Audio"));
            var ollama = new System.Diagnostics.ProcessStartInfo(System.IO.Path.Combine(folder, "ollama.exe"), "serve");
            ollama.UseShellExecute = false;
            ollama.EnvironmentVariables["OLLAMA_MODELS"] = System.IO.Path.Combine(folder, "models");
            ollama.EnvironmentVariables["OLLAMA_HOST"] = "127.0.0.1:11434";
            StartCoroutine(EnsureLocalService("Ollama", "http://127.0.0.1:11434/api/tags", ollama));
            var engine = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "VOICEVOX", "vv-engine", "run.exe");
            StartCoroutine(EnsureLocalService("VOICEVOX", Voicevox + "/version",
                new System.Diagnostics.ProcessStartInfo(engine, "--host 127.0.0.1 --port 50021")));
        }
#endif

        [Serializable] private class Message
        {
            public string role, content;
            public Message(string role, string content) { this.role = role; this.content = content; }
        }
        [Serializable] private class Request
        {
            public string model, format = "json";
            public bool stream = false;
            public Message[] messages;
        }
        [Serializable] private class Envelope { public Message message; }
        [Serializable] private class Answer { public int clip; public string reply, action, detail; }

        private const string Ollama = "http://127.0.0.1:11434/api/chat";
        private const string Voicevox = "http://127.0.0.1:50021";
        private readonly List<Message> history = new List<Message>();
        private const string Thinking = "返事を考えています";
        private static double SpeechClock => (double)System.Diagnostics.Stopwatch.GetTimestamp() /
            System.Diagnostics.Stopwatch.Frequency;
#if DEMO2_WINDOWS_AUDIO
        private readonly Demo2MicCapture microphone = new Demo2MicCapture();
#endif
        private string voiceReceipt;
        private double receiptUntil;
        private bool ShowReceipt => voiceReceipt != null && !showError && (SpeechClock < receiptUntil || status == Thinking);
        private AudioSource voice;
#if DEMO2_WINDOWS_AUDIO
        private Demo2AudioOutput headset;
#endif
        private AudioClip generated;
#if UNITY_EDITOR_WIN
        private System.Diagnostics.Process coreProcess;
        private string coreWav;
#endif
        private UnityWebRequest currentRequest;
        private Coroutine conversationTurn;
        private bool busy, startedWithButton, wasStartPressed, wasTalkPressed, showError;
        private bool hadControllerInput, waitForReleasedButtons;
        public bool ConversationStarted => startedWithButton ||
            (navigator != null && navigator.Session.Current != DoorConversationSession.Step.Idle);
        public string Status => !ConversationStarted ? "右Bで会話を開始\n右Aを押しながら行き先と情景を話し、離すと送信します" :
            ShowReceipt ? "聞き取りました「" + voiceReceipt + "」" +
                (string.IsNullOrEmpty(status) ? "" : "\n" + status) :
            string.IsNullOrEmpty(status) ? "右Aを押しながら話し、離すと送信します" : status;
        public bool VoiceTurnInProgress => busy || utterance != null;
        public bool ShowInputStatus => !ConversationStarted || utterance != null || ShowReceipt || showError;
        public bool IsSpeaking
        {
            get
            {
#if DEMO2_WINDOWS_AUDIO
                return headset != null && headset.IsPlaying;
#else
                return voice != null && voice.isPlaying;
#endif
            }
        }
        private DictationTurn utterance;

        // One object per button hold. Late native callbacks cannot write into the next question.
        private sealed class DictationTurn
        {
            private readonly StringBuilder confirmed = new StringBuilder();
            private string transcript = "";
            private bool provisional;
            private double lastChange;
            public readonly double startedAt = SpeechClock;
            public DoorConversationSession.Step? stageAtPress;
            public bool released;
            public double releasedAt;
            public double nextMeterUpdate;
            public float peakDb = -96f;
            public bool capturing, localOnly, offlineStarted, offlineFinished;
            public string offlineError;
            public string acceptedText;
            public int receiptFrame;
            public volatile bool complete;
            public volatile string error;

            public string ReadText(out bool interim, out double changedAt)
            {
                lock (confirmed) { interim = provisional; changedAt = lastChange; return transcript; }
            }
#if DEMO2_WINDOWS_AUDIO
            public void OnResult(string text, ConfidenceLevel confidence)
            {
                if (string.IsNullOrWhiteSpace(text)) return;
                lock (confirmed)
                {
                    confirmed.Append(text);
                    transcript = confirmed.ToString();
                    provisional = false;
                    lastChange = SpeechClock;
                }
            }
            public void OnHypothesis(string text)
            {
                if (string.IsNullOrWhiteSpace(text)) return;
                lock (confirmed)
                {
                    string next = confirmed.ToString() + text;
                    if (transcript != next) lastChange = SpeechClock;
                    transcript = next;
                    provisional = true;
                }
            }
            public void OnError(string message, int code)
            {
                error = code == unchecked((int)0x80045509)
                    ? "Windowsの設定でオンライン音声認識をオンにしてください。PCの文字入力も使えます。"
                    : "Windows音声認識: " + message;
            }
            public void OnComplete(DictationCompletionCause cause)
            {
                if (cause != DictationCompletionCause.Complete && cause != DictationCompletionCause.Canceled &&
                    cause != DictationCompletionCause.PauseLimitExceeded && cause != DictationCompletionCause.TimeoutExceeded)
                    error = error ?? "音声認識が終了しました。右Aを押し直してください。 " + cause;
                complete = true;
            }
#endif
        }

#if DEMO2_WINDOWS_AUDIO
        private DictationRecognizer recognizer;
#endif

        private void Start()
        {
            if (navigator != null && navigator.portal.IsDesktopMode) { enabled = false; return; }
            if (piichan == null || !piichan.scene.IsValid() ||
                (startUI != null && (transform.IsChildOf(startUI.transform) || piichan.transform.IsChildOf(startUI.transform))))
            {
                Fail("Demo2 のピーちゃんを指定し、開始 UI の外にピーちゃんと会話オブジェクトを置いてください。");
                enabled = false;
                return;
            }
            if (startUI != null) startUI.SetActive(false);
            piichan.SetActive(true);
            var speaker = new GameObject("Piichan Voice");
            speaker.transform.SetParent(piichan.transform, false);
            speaker.transform.localPosition = Vector3.up * 1.1f;
            voice = speaker.AddComponent<AudioSource>();
            voice.playOnAwake = false;
            voice.spatialBlend = 1f;
            voice.minDistance = 1f;
#if DEMO2_WINDOWS_AUDIO
            headset = new Demo2AudioOutput(true);
#endif
#if UNITY_EDITOR_WIN
            StartEditorServices();
#endif
            status = null;
        }

        public void BeginExperience()
        {
            if (!Application.isPlaying || !isActiveAndEnabled || voice == null || ConversationStarted) return;
            startedWithButton = true;
            onSceneReady.Invoke();
            if (playOpeningLine && recordings.Length > 0 && recordings[0] != null && recordings[0].clip != null)
                conversationTurn = StartCoroutine(PlayOpening());
        }

        private IEnumerator PlayOpening()
        {
            busy = true;
            lastReply = recordings[0].transcript;
            history.Add(new Message("assistant", lastReply));
            yield return PlayVoice(recordings[0].clip);
            busy = false;
        }

        private IEnumerator PlayVoice(AudioClip clip)
        {
            status = "ピーちゃんが話しています";
#if DEMO2_WINDOWS_AUDIO
            UpdateHeadsetGains();
            if (!headset.Play(clip))
            {
                Fail("Questへ音声を送れません。 " + headset.Error);
                yield break;
            }
            while (headset.IsPlaying)
            {
                if (!voice || !voice.isActiveAndEnabled) { headset.Stop(); break; }
                UpdateHeadsetGains();
                yield return null;
            }
            if (!string.IsNullOrEmpty(headset.Error))
            {
                Fail("Questの音声出力が中断されました。 " + headset.Error);
                yield break;
            }
#else
            voice.clip = clip;
            voice.Play();
            while (voice.isPlaying) yield return null;
            voice.clip = null;
#endif
            status = null;
        }

#if DEMO2_WINDOWS_AUDIO
        private void UpdateHeadsetGains()
        {
            Camera camera = navigator != null && navigator.portal != null ? navigator.portal.headCamera : null;
            if (!camera) camera = Camera.main;
            Vector3 offset = camera ? voice.transform.position - camera.transform.position : Vector3.zero;
            float pan = camera ? Mathf.Clamp(Vector3.Dot(camera.transform.right, offset.normalized), -1f, 1f) : 0f;
            float distance = Mathf.Clamp(offset.magnitude, voice.minDistance, voice.maxDistance);
            float gain = (voice.mute ? 0f : voice.volume) * voice.minDistance / distance;
            headset.SetStereoGain(gain * Mathf.Sqrt((1f - pan) * .5f), gain * Mathf.Sqrt((1f + pan) * .5f));
        }
#endif

        private void Update()
        {
            var right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            var head = InputDevices.GetDeviceAtXRNode(XRNode.Head);
            bool worn = !head.TryGetFeatureValue(CommonUsages.userPresence, out bool present) || present;
            if (worn && right.TryGetFeatureValue(CommonUsages.primaryButton, out bool talk) &&
                right.TryGetFeatureValue(CommonUsages.secondaryButton, out bool start))
            {
                hadControllerInput = true;
                HandleButtons(start, talk);
            }
            else if (hadControllerInput)
            {
                hadControllerInput = false;
                SuspendControllerInput();
            }
            PollSpeech();
        }

        private void SuspendControllerInput()
        {
            if (utterance != null) { ClearSpeech(); status = voiceReceipt = null; }
            wasTalkPressed = wasStartPressed = false;
            waitForReleasedButtons = true;
        }

        private void OnApplicationPause(bool paused) { if (paused) SuspendControllerInput(); }
        private void OnApplicationFocus(bool focused) { if (!focused) SuspendControllerInput(); }

        private void HandleButtons(bool start, bool talk)
        {
            // After standby, a button may still report its old held value.
            if (waitForReleasedButtons)
            {
                if (start || talk) return;
                waitForReleasedButtons = false;
            }
            if (start && !wasStartPressed) BeginExperience();
            if (talk && !wasTalkPressed) Listen();
            if (!talk && wasTalkPressed) ReleaseTalk();
            wasStartPressed = start;
            wasTalkPressed = talk;
        }

        [ContextMenu("マイク入力を開始")]
        public void Listen()
        {
            if (!Application.isPlaying || !isActiveAndEnabled || !ConversationStarted || VoiceTurnInProgress || voice == null) return;
            showError = false;
            voiceReceipt = null;
#if DEMO2_WINDOWS_AUDIO
            utterance = new DictationTurn { stageAtPress = navigator?.Session.Current };
            utterance.capturing = microphone.Begin();
            status = "右Aを押したまま話してください";
            // The exhibit interface can feed local dictation directly. Opening an additional
            // Windows online recognizer here can stall the Unity thread while it disconnects.
            utterance.localOnly = utterance.capturing && microphone.LocalRecognitionAvailable &&
                microphone.Device.IndexOf("UR242", StringComparison.OrdinalIgnoreCase) >= 0;
            if (utterance.localOnly) return;
            try
            {
                recognizer = new DictationRecognizer();
                recognizer.InitialSilenceTimeoutSeconds = 30f;
                recognizer.AutoSilenceTimeoutSeconds = 30f;
                recognizer.DictationResult += utterance.OnResult;
                recognizer.DictationHypothesis += utterance.OnHypothesis;
                recognizer.DictationError += utterance.OnError;
                recognizer.DictationComplete += utterance.OnComplete;
                recognizer.Start();
            }
            catch (Exception error)
            {
                utterance.error = "Windowsの音声認識を開始できません。 " + error.Message;
                if (!utterance.capturing)
                {
                    string detail = utterance.error;
                    ClearSpeech();
                    Fail(detail);
                }
            }
#else
            Fail("Windows の Unity Editor または Windows Player で再生してください。");
#endif
        }

        [ContextMenu("マイク入力を終了して送信")]
        private void ReleaseTalk()
        {
            if (utterance == null || utterance.released) return;
            utterance.released = true;
            utterance.releasedAt = SpeechClock;
#if DEMO2_WINDOWS_AUDIO
            if (utterance.capturing)
            {
                microphone.End();
                utterance.peakDb = Mathf.Max(utterance.peakDb, microphone.PeakDb);
            }
            // Stop the microphone now; the last result can still arrive before DictationComplete.
            try
            {
                if (recognizer != null && !utterance.complete && recognizer.Status == SpeechSystemStatus.Running)
                    recognizer.Stop();
            }
            catch (Exception error) { utterance.error = "Windowsの音声認識を終了できません。 " + error.Message; }
            if (utterance.capturing && microphone.HeardInput && string.IsNullOrWhiteSpace(utterance.ReadText(out _, out _)))
            {
                utterance.offlineStarted = microphone.TryBeginTranscription();
                if (!utterance.offlineStarted) utterance.offlineError = microphone.Error;
            }
#endif
            status = "音声認識の結果を待っています";
        }

        private void PollSpeech()
        {
            var turn = utterance;
            if (turn == null) return;
            if (turn.stageAtPress.HasValue && turn.stageAtPress != navigator?.Session.Current)
            { ClearSpeech(); status = voiceReceipt = null; return; }
            if (turn.acceptedText != null)
            {
                // The headset and operator captions run in LateUpdate. Let both render the
                // receipt before cleaning up recognizers or routing a destination / reply.
                if (Time.frameCount == turn.receiptFrame) return;
                string accepted = turn.acceptedText;
                ClearSpeech();
                StartReply(accepted);
                return;
            }
            double now = SpeechClock;
            string text = turn.ReadText(out bool interim, out double lastChange);
#if DEMO2_WINDOWS_AUDIO
            if (!turn.released)
            {
                if (turn.capturing)
                {
                    microphone.Tick();
                    turn.peakDb = Mathf.Max(turn.peakDb, microphone.PeakDb);
                }
                if (now < turn.nextMeterUpdate) return;
                turn.nextMeterUpdate = now + .08;
                status = text.Length > 0 ? "聞き取り中「" + Preview(text) + "」\n右Aを離して送信" :
                    turn.capturing ? (microphone.HeardInput ? "マイク入力あり" : "マイク入力待ち") +
                        "  " + microphone.PeakDb.ToString("F0") + " dBFS\n右Aを離して送信" :
                    turn.error ?? (turn.complete ? "右Aを離してください" : "右Aを押したまま話してください");
                return;
            }
#endif
            if (!turn.released) return;
            double wait = now - turn.releasedAt;
            if (text.Length > 0)
            {
                status = "聞き取り中「" + Preview(text) + "」";
                // Trailing words may still arrive after Stop, particularly when the text was a hypothesis.
                double settle = interim ? .35 : .20;
                if (turn.complete || (wait >= settle && now - lastChange >= settle) || wait >= .8)
                    SubmitSpeech(turn, text, "Windows", wait);
                return;
            }
#if DEMO2_WINDOWS_AUDIO
            if (turn.offlineStarted && !turn.offlineFinished)
            {
                if (microphone.TryGetTranscription(out string offlineText, out string error))
                {
                    turn.offlineFinished = true;
                    turn.offlineError = error;
                    if (!string.IsNullOrWhiteSpace(offlineText))
                    {
                        SubmitSpeech(turn, offlineText.Trim(), "local", wait);
                        return;
                    }
                }
                else if (wait < 35)
                {
                    status = "マイク入力あり・音声を文字にしています";
                    return;
                }
                else
                {
                    turn.offlineFinished = true;
                    turn.offlineError = "日本語の文字起こしがタイムアウトしました。";
                }
            }
#endif
            if (!turn.localOnly && !turn.complete && turn.error == null && wait < 2)
            {
                status = "音声認識の結果を待っています";
                return;
            }
            string reason = turn.error ?? "聞き取れませんでした。";
#if DEMO2_WINDOWS_AUDIO
            if (turn.capturing)
                reason = microphone.HeardInput ? "マイク入力はありましたが、言葉を聞き取れませんでした。" :
                    "マイクの入力レベルが上がりませんでした。";
            else if (!string.IsNullOrEmpty(microphone.Error)) reason = microphone.Error;
            if (!string.IsNullOrEmpty(turn.offlineError)) reason += " " + turn.offlineError;
#endif
            LogSpeech(turn, "empty", 0, wait);
            ClearSpeech();
            Fail(reason + " 右Aを押しながら、もう一度話してください。");
        }

        private static string Preview(string text)
        {
            string tail = text.Length > 48 ? "…" + text.Substring(text.Length - 48) : text;
            return tail.Replace('<', '＜').Replace('>', '＞');
        }

        private void SubmitSpeech(DictationTurn turn, string text, string engine, double wait)
        {
            LogSpeech(turn, engine, text.Length, wait);
            turn.acceptedText = text;
            turn.receiptFrame = Time.frameCount;
            voiceReceipt = Preview(text);
            status = Thinking;
            receiptUntil = SpeechClock + 2.5;
        }

        private void LogSpeech(DictationTurn turn, string engine, int characters, double wait)
        {
#if DEMO2_WINDOWS_AUDIO
            Debug.Log($"[MemoryDoor Voice] device={microphone.Device} heard={microphone.HeardInput} " +
                $"peak={turn.peakDb:F0}dBFS hold={turn.releasedAt-turn.startedAt:F2}s " +
                $"releaseToResult={wait:F2}s engine={engine} chars={characters}", this);
#endif
        }

        private void ClearSpeech()
        {
#if DEMO2_WINDOWS_AUDIO
            microphone.Clear();
            if (recognizer != null)
            {
                recognizer.DictationResult -= utterance.OnResult;
                recognizer.DictationHypothesis -= utterance.OnHypothesis;
                recognizer.DictationError -= utterance.OnError;
                recognizer.DictationComplete -= utterance.OnComplete;
                try { if (recognizer.Status == SpeechSystemStatus.Running && !utterance.released) recognizer.Stop(); }
                finally { recognizer.Dispose(); recognizer = null; }
            }
#endif
            utterance = null;
        }

        [ContextMenu("テスト用の質問を送る")]
        public void TestQuestion() { Ask(testQuestion); }

        public void Ask(string question)
        {
            if (!Application.isPlaying || !isActiveAndEnabled || voice == null || busy || string.IsNullOrWhiteSpace(question)) return;
            ClearSpeech();
            voiceReceipt = null;
            StartReply(question.Trim());
        }

        private void StartReply(string question)
        {
            showError = false;
            busy = true;
            conversationTurn = StartCoroutine(Respond(question));
        }

        private static string Key(string s) { return (s ?? "").Trim().TrimEnd('。','！','？','!','?').Trim(); }

        private int DirectMatch(string question)
        {
            for (int i = 0; i < recordings.Length; i++)
            {
                var line = recordings[i];
                if (line == null || line.clip == null || string.IsNullOrWhiteSpace(line.transcript)) continue;
                if (line.Matches(question)) return i;
            }
            return -1;
        }

        private string SubmitGuideAnswer(string input, ref int recording)
        {
            navigator.SubmitTranscript(input);
            var session = navigator.Session;
            switch (session.Current)
            {
                case DoorConversationSession.Step.Place: recording = session.ChoosingThemePark ? -1 : 0; break;
                case DoorConversationSession.Step.Memory: recording = 1; break;
                case DoorConversationSession.Step.Loading:
                    // If the visitor's memory has its own recorded response, keep it.
                    if (recording < 0) recording = 3;
                    break;
                default: recording = -1; break;
            }
            if (recording >= recordings.Length || (recording >= 0 && recordings[recording]?.clip == null))
                recording = -1;
            return session.Prompt;
        }

        private string RouteGuideInput(string input, ref int recording)
        {
            if (navigator == null || !navigator.Session.ExpectsReply) return "";
            var stage = navigator.Session.Current;
            string answer = DoorConversationSession.Normalize(input);
            if (stage == DoorConversationSession.Step.Returned)
            {
                return answer == "別の場所" || answer == "もう一度" ? SubmitGuideAnswer(input, ref recording) : "";
            }
            switch (answer)
            {
                case "はい": case "お願いします": case "はいお願いします": case "生成して": case "再試行":
                case "いいえ": case "やり直し": case "違います":
                    return SubmitGuideAnswer(input, ref recording);
            }
            if (JapanPlaceSearch.LooksLikeQuestion(input) || JapanPlaceSearch.IsNonAnswer(input)) return "";
            if (JapanPlaceSearch.NeedsThemeParkChoice(input) ||
                (navigator.Session.ChoosingThemePark && JapanPlaceSearch.ShortThemeParkChoice(input) != null))
                return SubmitGuideAnswer(input, ref recording);
            if (stage == DoorConversationSession.Step.Place && JapanPlaceSearch.NeedsWaterfallName(input))
                return JapanPlaceSearch.WaterfallPrompt;
            if (JapanPlaceSearch.TryPlaceAndScene(input, out _, out _) || JapanPlaceSearch.TryNamedDestination(input, out _) ||
                (stage != DoorConversationSession.Step.Confirm && JapanPlaceSearch.LooksLikeSceneDescription(input)))
                return SubmitGuideAnswer(input, ref recording);
            return "";
        }

        private IEnumerator Respond(string question)
        {
            try
            {
                lastQuestion = question;
                status = Thinking;
                int index = DirectMatch(question);
                if (index < 0 && navigator != null && navigator.TryChangeWeather(question))
                {
                    lastReply = "情景：" + navigator.flow.interpreter.weather.SceneLabel;
                    status = lastReply;
                    yield break;
                }
                string reply = RouteGuideInput(question, ref index);
                if (index < 0 && reply.Length == 0)
                {
                    var stageWhenAsked = navigator?.Session.Current;
                    string placeWhenAsked = navigator?.Session.Place;
                    string sceneWhenAsked = navigator?.Session.Memory;
                    var prompt = new StringBuilder(character);
                    prompt.Append("\n会話の文脈を読んで返答する。ぴったりの登録音声があれば {\"clip\":番号,\"reply\":\"\"}、なければ {\"clip\":0,\"reply\":\"自然な返事を日本語で1〜2文\"} のJSONだけを出す。登録音声一覧：");
                    for (int i = 0; i < recordings.Length; i++)
                    {
                        var item = recordings[i];
                        if (item != null && item.clip != null && !string.IsNullOrWhiteSpace(item.transcript))
                            prompt.AppendFormat("\n{0}. {1} （質問例 {2}）", i + 1, item.transcript, item.exampleQuestions);
                    }
                    if (navigator != null)
                    {
                        prompt.Append("\n現在の案内段階は " + navigator.Session.Current + "。");
                        prompt.Append("雑談や質問には普通に答え、actionとdetailを空にする。Place段階で本人が希望した行き先のみaction=place、detailは本人の発言から地名をそのまま引用する。Memory段階で具体的な情景や思い出を答えた場合のみaction=memory。");
                    }
                    var messages = new List<Message> { new Message("system", prompt.ToString()) };
                    messages.AddRange(history);
                    messages.Add(new Message("user", question));
                    var request = new Request { model = ollamaModel, messages = messages.ToArray() };
                    using (var http = Post(Ollama, JsonUtility.ToJson(request)))
                    {
                        yield return Send(http);
                        if (!Ok(http, "Ollama")) yield break;
                        Answer answer = ParseAnswer(http.downloadHandler.text);
                        if (answer == null) { Fail("Ollama の応答を読み取れません。もう一度 A で話してください。"); yield break; }
                        if (answer.clip > 0 && answer.clip <= recordings.Length)
                        {
                            var line = recordings[answer.clip - 1];
                            if (line != null && line.clip != null && !string.IsNullOrWhiteSpace(line.transcript)) index = answer.clip - 1;
                        }
                        reply = (answer.reply ?? "").Trim();
                        if (navigator != null && navigator.Session.Current == stageWhenAsked &&
                            navigator.Session.Place == placeWhenAsked && navigator.Session.Memory == sceneWhenAsked &&
                            !JapanPlaceSearch.LooksLikeQuestion(question) && !JapanPlaceSearch.IsNonAnswer(question))
                        {
                            var stage = navigator.Session.Current;
                            // Only send a name spoken by the visitor. Leave unsupported place guesses in conversation.
                            string namedPlace = (answer.detail ?? "").Trim();
                            if (stage == DoorConversationSession.Step.Place && answer.action == "place" &&
                                namedPlace.Length > 0 && question.IndexOf(namedPlace, StringComparison.Ordinal) >= 0)
                            {
                                index = -1;
                                reply = SubmitGuideAnswer(namedPlace, ref index);
                            }
                            else if (stage == DoorConversationSession.Step.Memory && answer.action == "memory")
                            {
                                index = -1;
                                reply = SubmitGuideAnswer(question, ref index);
                            }
                        }
                    }
                }
                AudioClip chosen;
                if (index >= 0)
                {
                    chosen = recordings[index].clip;
                    reply = recordings[index].transcript;
                }
                else
                {
                    if (reply.Length == 0) { Fail("返事が空でした。A で聞き直せます。"); yield break; }
                    if (reply.Length > 300) reply = reply.Substring(0, 300);
                    yield return Synthesize(reply);
                    chosen = generated;
                }
                if (chosen == null) { Fail("返事の音声を読み込めません。"); yield break; }
                lastReply = reply;
                history.Add(new Message("user", question));
                history.Add(new Message("assistant", reply));
                if (history.Count > 12) history.RemoveRange(0, 2);
                yield return PlayVoice(chosen);
            }
            finally
            {
                currentRequest = null;
                if (voice != null) voice.clip = null;
                if (generated != null) { Destroy(generated); generated = null; }
                busy = false;
            }
        }

        private IEnumerator Synthesize(string reply)
        {
            string queryUrl = Voicevox + "/audio_query?speaker=" + speakerId + "&text=" + UnityWebRequest.EscapeURL(reply);
            string query = null;
            using (var http = Post(queryUrl, ""))
            {
                yield return Send(http);
                if (http.result == UnityWebRequest.Result.Success) query = http.downloadHandler.text;
            }
            if (query != null)
            {
                var url = Voicevox + "/synthesis?speaker=" + speakerId;
                using (var http = Post(url, query, new DownloadHandlerAudioClip(url, AudioType.WAV)))
                {
                    yield return Send(http);
                    if (http.result == UnityWebRequest.Result.Success) generated = DownloadHandlerAudioClip.GetContent(http);
                }
            }
#if UNITY_EDITOR_WIN
            if (!generated) yield return SynthesizeWithInstalledCore(reply);
#endif
        }

#if UNITY_EDITOR_WIN
        private IEnumerator SynthesizeWithInstalledCore(string reply)
        {
            var folder = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "VOICEVOX", "vv-engine");
            var exe = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "../Tools/Demo2Audio/VoicevoxSynthesize.exe"));
            coreWav = System.IO.Path.Combine(Application.temporaryCachePath, "pichan-" + Guid.NewGuid().ToString("N") + ".wav");
            var options = new System.Diagnostics.ProcessStartInfo(exe, speakerId + " \"" + coreWav + "\"") {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = folder, RedirectStandardInput = true
            };
            options.EnvironmentVariables["PATH"] = folder + System.IO.Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");
            try
            {
                coreProcess = System.Diagnostics.Process.Start(options);
                var input = Encoding.UTF8.GetBytes(reply);
                coreProcess.StandardInput.BaseStream.Write(input, 0, input.Length);
                coreProcess.StandardInput.Close();
            }
            catch (Exception ex) { Fail("VOICEVOX Core を起動できません: " + ex.Message); CleanupCore(); }
            if (coreProcess == null) yield break;
            try
            {
                float deadline = Time.realtimeSinceStartup + 90f;
                while (!coreProcess.HasExited && Time.realtimeSinceStartup < deadline) yield return null;
                if (!coreProcess.HasExited || coreProcess.ExitCode != 0 || !System.IO.File.Exists(coreWav)) yield break;
                using (var audio = UnityWebRequestMultimedia.GetAudioClip(new Uri(coreWav).AbsoluteUri, AudioType.WAV))
                {
                    yield return Send(audio);
                    if (audio.result == UnityWebRequest.Result.Success) generated = DownloadHandlerAudioClip.GetContent(audio);
                }
            }
            finally { CleanupCore(); }
        }

        private void CleanupCore()
        {
            if (coreProcess != null)
            {
                try { if (!coreProcess.HasExited) { coreProcess.Kill(); coreProcess.WaitForExit(250); } }
                catch (InvalidOperationException) { }
                finally { coreProcess.Dispose(); coreProcess = null; }
            }
            if (coreWav != null)
            {
                try { System.IO.File.Delete(coreWav); } catch (System.IO.IOException) { }
                coreWav = null;
            }
        }
#endif

        private static Answer ParseAnswer(string body)
        {
            try
            {
                var result = JsonUtility.FromJson<Envelope>(body);
                if (result == null || result.message == null || string.IsNullOrEmpty(result.message.content)) return null;
                return JsonUtility.FromJson<Answer>(result.message.content);
            }
            catch (ArgumentException) { return null; }
        }

        private static UnityWebRequest Post(string url, string json, DownloadHandler download = null)
        {
            var http = new UnityWebRequest(url, "POST", download ?? new DownloadHandlerBuffer(),
                new UploadHandlerRaw(Encoding.UTF8.GetBytes(json)));
            http.SetRequestHeader("Content-Type", "application/json");
            http.timeout = 90;
            return http;
        }

        private IEnumerator Send(UnityWebRequest request)
        {
            currentRequest = request;
            yield return request.SendWebRequest();
            currentRequest = null;
        }

        private bool Ok(UnityWebRequest http, string service)
        {
            if (http.responseCode >= 200 && http.responseCode < 300 && string.IsNullOrEmpty(http.error)) return true;
            Fail(service + " に接続できません。PC 側の起動・設定を確認してください。 " + http.error);
            return false;
        }

        private void Fail(string message) { showError = true; status = message; Debug.LogWarning("ピーちゃん: " + message, this); }

        public void ResetForNextVisitor()
        {
            CancelConversationTurn();
            history.Clear();
            lastQuestion = lastReply = status = voiceReceipt = null;
            startedWithButton = showError = false;
        }

        private void CancelConversationTurn()
        {
            SuspendControllerInput();
#if DEMO2_WINDOWS_AUDIO
            headset?.Stop();
#endif
            if (currentRequest != null) currentRequest.Abort();
            if (conversationTurn != null) StopCoroutine(conversationTurn);
            conversationTurn = null;
#if UNITY_EDITOR_WIN
            CleanupCore();
#endif
            currentRequest = null;
            if (voice != null) { voice.Stop(); voice.clip = null; }
            if (generated != null) { Destroy(generated); generated = null; }
            busy = false;
        }

        private void OnDisable()
        {
            CancelConversationTurn();
            StopAllCoroutines();
        }

        private void OnDestroy()
        {
#if DEMO2_WINDOWS_AUDIO
            headset?.Dispose();
#endif
            if (voice != null) Destroy(voice.gameObject);
        }
    }
}
