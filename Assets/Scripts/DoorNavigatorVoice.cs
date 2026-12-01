using System;
using System.Collections;
using System.Text;
using UnityEngine;
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
using System.Diagnostics;
using UnityEngine.Windows.Speech;
#endif

/// <summary>Windowsの既定マイクによる1ターンの認識。読み上げ中は録音しない。</summary>
public sealed class DoorNavigatorVoice : MonoBehaviour
{
    public static bool SupportsRecognition => Application.platform == RuntimePlatform.WindowsEditor || Application.platform == RuntimePlatform.WindowsPlayer;
    public bool speechEnabled = true;
    [Tooltip("録音のない台詞は従来のWindows読み上げで案内します。Quest専用会話は別の音声ルートを維持します。")]
    public PichanVoiceLibrary recordings;
    public AudioSource recordedSource;
    [Min(5)] public float maximumListenSeconds = 30;
    public bool IsListening { get; private set; }
    public string Status { get; private set; } = "マイク待機中";
    public bool LastFailureCanRetry { get; private set; }
    public event Action<string> Recognized;
    public event Action<string> Failed;
    private float startedAt;
    private string transcript = "";
    private bool completed;
    private string error;
    private int turn;
    private Coroutine recordingRoutine;
    private bool playingRecording;
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
    private DictationRecognizer recognizer;
    private Process speech;
    private float speechStarted;
#endif
    public bool IsSpeaking
    {
        get
        {
            if (playingRecording) return true;
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
            try { return speech != null && !speech.HasExited; } catch { return false; }
#else
            return false;
#endif
        }
    }

    public void Listen()
    {
        if (IsListening || IsSpeaking) return;
        LastFailureCanRetry = false;
        transcript = ""; error = null; completed = false;
        int thisTurn = ++turn;
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
        try
        {
            if (recognizer == null)
            {
                recognizer = new DictationRecognizer(ConfidenceLevel.Medium);
                recognizer.InitialSilenceTimeoutSeconds = 12;
                recognizer.AutoSilenceTimeoutSeconds = 2;
                recognizer.DictationResult += (text, _) => { if (IsListening && thisTurn == turn && transcript.Length < 600) transcript += text; };
                recognizer.DictationComplete += _ => { if (IsListening && thisTurn == turn) completed = true; };
                recognizer.DictationError += (_, __) => { if (IsListening && thisTurn == turn) error = "音声認識を開始・継続できません。Windowsの日本語音声、マイク、音声認識の設定を確認してください。"; };
            }
            startedAt = Time.unscaledTime; IsListening = true;
            Status = "聞いています。話し終えたら少し間を空けてください。";
            recognizer.Start();
        }
        catch (Exception) { CancelListening(); Fail("Windows音声認識を利用できません。設定を確認し、再試行または文字入力を使ってください。"); }
#else
        Fail("マイク会話はWindows用です。このPCでは画面の文字入力から返答してください。");
#endif
    }

    private void Update()
    {
        if (IsListening && (completed || error != null || Time.unscaledTime - startedAt >= maximumListenSeconds))
        {
            string result = transcript.Trim(), failure = error;
            CancelListening();
            if (failure != null) Fail(failure);
            else if (result.Length == 0) Fail("聞き取れませんでした。「マイク再試行」で、もう一度話してください。", true);
            else { Status = "受け取りました"; Recognized?.Invoke(result); }
        }
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
        if (speech != null && !IsSpeaking)
        {
            if (speech.ExitCode != 0)
            {
                Status = speech.ExitCode == 2 ? "Questの音声出力が見つかりません。字幕で案内します。"
                    : "読み上げを利用できないため字幕で案内します。";
                UnityEngine.Debug.LogWarning(Status, this);
            }
            StopSpeech();
        }
        else if (speech != null && Time.unscaledTime - speechStarted > 60) StopSpeech();
#endif
    }

    private void Fail(string message, bool retryable = false)
    { LastFailureCanRetry = retryable; Status = message; Failed?.Invoke(message); }
    public void CancelListening()
    {
        IsListening = false; completed = false; turn++;
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
        try { if (recognizer != null && recognizer.Status == SpeechSystemStatus.Running) recognizer.Stop(); } catch (Exception) { }
        recognizer?.Dispose(); recognizer = null;
#endif
    }

    public void Speak(string text) => Speak(text, false);

    internal void Speak(string text, bool useQuestOutput) => Speak(text, null, null, useQuestOutput);

    public void Speak(string text, AudioClip[] clips, string spokenContinuation = null)
        => Speak(text, clips, spokenContinuation, false);

    internal void Speak(string text, AudioClip[] clips, string spokenContinuation, bool useQuestOutput)
    {
        CancelListening(); StopSpeech();
        if (!speechEnabled || string.IsNullOrWhiteSpace(text)) return;
        if (clips != null && clips.Length > 0 && recordedSource != null && isActiveAndEnabled)
        {
            bool valid = true;
            foreach (var clip in clips) if (clip == null) valid = false;
            if (valid)
            {
                playingRecording = true;
                recordingRoutine = StartCoroutine(PlayRecordings(clips, spokenContinuation, useQuestOutput));
                return;
            }
        }
        SpeakSynthesized(text, useQuestOutput);
    }

    private IEnumerator PlayRecordings(AudioClip[] clips, string continuation, bool useQuestOutput)
    {
        foreach (var clip in clips)
        {
            if (clip.loadState == AudioDataLoadState.Unloaded) clip.LoadAudioData();
            float deadline = Time.realtimeSinceStartup + 10;
            while (clip.loadState == AudioDataLoadState.Loading && Time.realtimeSinceStartup < deadline)
                yield return null;
            if (clip.loadState != AudioDataLoadState.Loaded || recordedSource == null)
            {
                Status = "案内音声を読み込めないため字幕で案内します。";
                break;
            }
            recordedSource.clip = clip;
            recordedSource.Play();
            // Keep microphone exclusion through the start frame and between clips.
            yield return null;
            while (recordedSource != null && recordedSource.isPlaying) yield return null;
        }
        if (recordedSource != null) recordedSource.clip = null;
        playingRecording = false; recordingRoutine = null;
        if (!string.IsNullOrWhiteSpace(continuation)) SpeakSynthesized(continuation, useQuestOutput);
    }

    private void SpeakSynthesized(string text, bool useQuestOutput)
    {
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
        try
        {
            // スクリプトは固定。発話文はBase64のデータとして標準入力へ渡し、コードに連結しない。
            const string readText = "$t=[System.Text.Encoding]::UTF8.GetString([Convert]::FromBase64String([Console]::ReadLine())); ";
            const string defaultSpeech = "Add-Type -AssemblyName System.Speech; $v=New-Object System.Speech.Synthesis.SpeechSynthesizer; try { $v.SelectVoiceByHints([System.Speech.Synthesis.VoiceGender]::NotSet,[System.Speech.Synthesis.VoiceAge]::NotSet,0,[System.Globalization.CultureInfo]::GetCultureInfo('ja-JP')); $v.Speak($t) } finally { $v.Dispose() }";
            const string questSpeech = @"
$ErrorActionPreference = 'Stop'
$v = New-Object -ComObject SAPI.SpVoice
$devices = @($v.GetAudioOutputs() | Where-Object { $_.GetDescription().EndsWith('(Oculus Virtual Audio Device)', [StringComparison]::OrdinalIgnoreCase) })
if ($devices.Count -ne 1) { exit 2 }
$v.AudioOutput = $devices[0]
$japanese = $v.GetVoices('Language=411')
if ($japanese.Count -eq 0) { exit 3 }
$v.Voice = $japanese.Item(0)
$null = $v.Speak($t, 16)
";
            string script = readText + (useQuestOutput ? questSpeech : defaultSpeech);
            var info = new ProcessStartInfo
            {
                FileName = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe"),
                Arguments = "-NoProfile -NonInteractive -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(script)),
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            speech = Process.Start(info);
            speech.BeginOutputReadLine(); speech.BeginErrorReadLine();
            speech.StandardInput.WriteLine(Convert.ToBase64String(Encoding.UTF8.GetBytes(text)));
            speech.StandardInput.Close(); speechStarted = Time.unscaledTime;
        }
        catch (Exception) { StopSpeech(); Status = "読み上げを利用できないため字幕で案内します。"; }
#endif
    }

    public void StopSpeech()
    {
        if (recordingRoutine != null) StopCoroutine(recordingRoutine);
        recordingRoutine = null; playingRecording = false;
        if (recordedSource != null) { recordedSource.Stop(); recordedSource.clip = null; }
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
        if (speech == null) return;
        try { if (!speech.HasExited) speech.Kill(); } catch (Exception) { }
        finally { speech.Dispose(); speech = null; }
#endif
    }
    private void OnDisable()
    {
        CancelListening(); StopSpeech();
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
        recognizer?.Dispose(); recognizer = null;
#endif
    }
}
