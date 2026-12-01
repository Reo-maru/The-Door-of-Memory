using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>録音の読込、会話接続、割込、マイク排他と会話アニメーションをPlayで検証。</summary>
public static class PichanVoiceTests
{
    private const string Key = "Memory.PichanVoice.LiveTest";
    private static int phase;
    private static double deadline, phaseAt;
    private static readonly List<string> checks = new List<string>();
    private static AudioClip[] sequence;
    private static bool reachedSecond, hadOutput;
    private static readonly float[] output = new float[512];

    [MenuItem("Tools/Memory Demo/Voice/Run Recorded Voice Tests")]
    public static void Run()
    {
        var scene = SceneManager.GetActiveScene();
        if (EditorApplication.isPlayingOrWillChangePlaymode || scene.path != "Assets/Scenes/demo2.unity" || scene.isDirty)
            throw new InvalidOperationException("Demo2を保存し、Playを終了してから実行してください。");
        DoorNavigatorTests.Run();
        PichanVoiceBuilder.Validate();
        SessionState.SetBool(Key, true);
        Resume();
        EditorApplication.isPlaying = true;
    }

    [InitializeOnLoadMethod]
    private static void Resume()
    {
        if (!SessionState.GetBool(Key, false)) return;
        phase = 0; reachedSecond = hadOutput = false; checks.Clear();
        deadline = EditorApplication.timeSinceStartup + 80;
        EditorApplication.update -= Tick; EditorApplication.update += Tick;
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
        checks.Add(message);
    }

    private static void Tick()
    {
        if (!SessionState.GetBool(Key, false) || !EditorApplication.isPlaying || Time.time < 2) return;
        try
        {
            if (EditorApplication.timeSinceStartup > deadline) throw new Exception("Recorded voice test timeout.");
            var nav = UnityEngine.Object.FindFirstObjectByType<DoorNavigatorController>();
            var voice = nav.voice;
            switch (phase)
            {
                case 0:
                    Check(nav.portal.IsDesktopMode, "PC voice does not require Quest or T265");
                    Check(UnityEngine.Object.FindObjectsByType<AudioListener>(FindObjectsSortMode.None).Count(x => x.isActiveAndEnabled) == 1,
                        "exactly one active audio listener");
                    foreach (var clip in voice.recordings.allRecordings)
                    {
                        if (clip.loadState == AudioDataLoadState.Unloaded) clip.LoadAudioData();
                        Check(clip.loadState == AudioDataLoadState.Loaded && clip.length > 0 && clip.channels == 1,
                            clip.name + " decoded mono audio");
                    }
                    if(nav.handsFreeDesktop && DoorNavigatorVoice.SupportsRecognition)
                        Check(nav.Session.Current==DoorConversationSession.Step.Place,"Windows hands-free startup asks for a place");
                    else Check(!voice.IsSpeaking && !voice.recordedSource.isPlaying, "startup does not autoplay voice");
                    nav.BeginConversation();
                    Check(voice.IsSpeaking && voice.recordedSource.clip == voice.recordings.Resolve(nav.Session.CurrentCue)[0],
                        "conversation button starts supplied recording");
                    voice.Listen();
                    Check(!voice.IsListening, "microphone cannot start during recorded speech");
                    phase = 1; phaseAt = EditorApplication.timeSinceStartup;
                    break;
                case 1:
                    voice.recordedSource.GetOutputData(output, 0);
                    hadOutput |= output.Any(x => Math.Abs(x) > .00001f);
                    if (EditorApplication.timeSinceStartup - phaseAt < 1.2) return;
                    Check(voice.IsSpeaking, "recorded speech keeps speaking state across frames");
                    var animation = nav.modelSlot.GetComponentInChildren<PichanNavigatorAnimation>();
                    Check(animation != null && animation.animator.GetBool("Speaking"), "navigator animation follows recorded voice");
                    Check(hadOutput, "audio source produces nonzero samples");
                    nav.SubmitTranscript("渋谷スクランブル交差点");
                    Check(nav.Session.Current == DoorConversationSession.Step.Memory && voice.IsSpeaking &&
                        voice.recordedSource.clip == voice.recordings.Resolve(nav.Session.CurrentCue)[0],
                        "reply interrupts old prompt and plays memory question");
                    Check(voice.GetComponents<AudioSource>().Length == 1, "one source prevents overlapping recordings");
                    voice.StopSpeech();
                    Check(!voice.IsSpeaking && !voice.recordedSource.isPlaying && voice.recordedSource.clip == null,
                        "cancel stops audio and speaking state");
                    voice.speechEnabled = false;
                    voice.Speak("無音設定", voice.recordings.allRecordings.Take(1).ToArray());
                    Check(!voice.IsSpeaking && !voice.recordedSource.isPlaying, "speech toggle also silences recordings");
                    voice.speechEnabled = true;
                    sequence = voice.recordings.allRecordings.Skip(2).Take(2).ToArray();
                    voice.Speak("連続再生テスト", sequence);
                    phase = 2; phaseAt = EditorApplication.timeSinceStartup;
                    break;
                case 2:
                    if (voice.recordedSource.clip == sequence[1]) reachedSecond = true;
                    if (voice.IsSpeaking) return;
                    Check(reachedSecond, "multi-clip prompt reaches second recording");
                    Check(EditorApplication.timeSinceStartup - phaseAt >= sequence.Sum(x => (double)x.length) - .2,
                        "speaking state lasts until complete sequence finishes");
                    Check(!voice.recordedSource.isPlaying && voice.recordedSource.clip == null, "natural completion clears source");
                    voice.Speak("中断テスト", sequence);
                    voice.enabled = false;
                    Check(!voice.IsSpeaking && !voice.recordedSource.isPlaying, "disable stops recording and microphone");
                    voice.enabled = true;
                    Finish(true, "Recorded playback, interruption, microphone exclusion and animation verified.");
                    break;
            }
        }
        catch (Exception e) { Finish(false, e.Message); }
    }

    private static void Finish(bool success, string message)
    {
        SessionState.SetBool(Key, false); EditorApplication.update -= Tick;
        var nav = UnityEngine.Object.FindFirstObjectByType<DoorNavigatorController>();
        if (nav != null) { nav.voice.StopSpeech(); nav.voice.enabled = true; nav.voice.speechEnabled = true; }
        Directory.CreateDirectory("ArtSource/PichanVoice");
        File.WriteAllText("ArtSource/PichanVoice/Verification.txt",
            (success ? "PASS" : "FAIL") + "\n" + DateTime.Now.ToString("s") + "\n" + message + "\n" + string.Join("\n", checks));
        if (success) Debug.Log("[PichanVoiceTests] PASS: " + checks.Count + " checks.");
        else Debug.LogError("[PichanVoiceTests] FAIL: " + message);
        EditorApplication.isPlaying = false;
    }
}
