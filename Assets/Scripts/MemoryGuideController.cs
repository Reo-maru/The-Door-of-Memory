using System;
using System.Collections;
using TMPro;
using UnityEngine;

/// <summary>LLMや外部画像に依存しない案内役。タイプ表示・TTS・終了時間を管理。</summary>
public class MemoryGuideController : MonoBehaviour
{
    public CanvasGroup panel;
    public TMP_Text dialogueText;
    public TMP_Text loadingText;
    public MacTextToSpeech speech;
    [Min(0.001f)] public float characterInterval = 0.035f;
    [Min(0)] public float minimumDisplaySeconds = 6f;
    [Min(1)] public float maximumDisplaySeconds = 75f;
    [Min(0.05f)] public float fadeSeconds = 0.6f;

    public event Action OnHidden;
    public bool IsVisible { get; private set; }
    private bool ready;
    private string failure;
    private string introduction;
    private float startedAt;

    private void Awake() => HideImmediately();

    public void Begin()
    {
        StopAllCoroutines();
        if (speech != null) speech.StopSpeech();
        ready = false;
        failure = null;
        introduction = null;
        startedAt = Time.unscaledTime;
        IsVisible = true;
        panel.gameObject.SetActive(true);
        panel.alpha = 1;
        panel.blocksRaycasts = false;
        panel.interactable = false;
        dialogueText.richText = false;
        dialogueText.text = "記憶を読み取っています…";
        dialogueText.maxVisibleCharacters = int.MaxValue;
        SetLoading("場所を探しています…");
        StartCoroutine(Present());
    }

    public void SetIntroduction(string place, string memory, MemoryEffectController.TimeStyle time, MemoryMoodController.MoodStyle mood)
    {
        introduction = BuildDialogue(place, memory, time, mood);
    }

    public void SetLoading(string message)
    {
        if (loadingText != null) loadingText.text = message;
    }

    public void FinishWhenReady() => ready = true;
    public void ShowFailure(string message) => failure = message;

    private IEnumerator Present()
    {
        while (introduction == null && failure == null && !Expired) yield return null;
        if (failure == null && introduction != null)
        {
            if (speech != null) speech.Speak(introduction);
            yield return Typewrite(introduction);
            while (failure == null && !Expired &&
                (!ready || Time.unscaledTime - startedAt < minimumDisplaySeconds ||
                 (speech != null && speech.IsSpeaking))) yield return null;
        }

        bool success = failure == null && ready;
        string closing = success ? "それでは、記憶の中へ。" :
            "景色の準備に時間がかかっています。入力や通信を確認して、もう一度試してみましょう。";
        if (failure != null) SetLoading(failure);
        else if (success) SetLoading("街を探索できます");
        else SetLoading("待ち時間の上限に達しました。必要ならリスタートしてください");
        if (speech != null) speech.Speak(closing);
        yield return Typewrite(closing, true);
        float closingDeadline = Time.unscaledTime + 8;
        float readableUntil = Time.unscaledTime + 2;
        while (Time.unscaledTime < closingDeadline &&
            (Time.unscaledTime < readableUntil || (speech != null && speech.IsSpeaking))) yield return null;
        float fadeStart = Time.unscaledTime;
        while (Time.unscaledTime - fadeStart < fadeSeconds)
        {
            panel.alpha = 1 - Mathf.Clamp01((Time.unscaledTime - fadeStart) / Mathf.Max(0.05f, fadeSeconds));
            yield return null;
        }
        HideImmediately();
        OnHidden?.Invoke();
    }

    private bool Expired => Time.unscaledTime - startedAt >= maximumDisplaySeconds;

    private IEnumerator Typewrite(string text, bool closing = false)
    {
        dialogueText.text = text;
        dialogueText.maxVisibleCharacters = 0;
        dialogueText.ForceMeshUpdate();
        int length = dialogueText.textInfo.characterCount;
        float start = Time.unscaledTime;
        // 終了文も最大6秒で表示し、Inspectorの設定にかかわらず無限待ちを避けます。
        float interval = closing ? Mathf.Min(characterInterval, 6f / Mathf.Max(1, length)) : characterInterval;
        while (dialogueText.maxVisibleCharacters < length)
        {
            if (!closing && (failure != null || Expired)) yield break;
            dialogueText.maxVisibleCharacters = Mathf.Min(length,
                (int)((Time.unscaledTime - start) / Mathf.Max(0.001f, interval)) + 1);
            yield return null;
        }
    }

    public void HideImmediately()
    {
        IsVisible = false;
        if (speech != null) speech.StopSpeech();
        if (panel == null) return;
        panel.alpha = 0;
        panel.blocksRaycasts = false;
        panel.interactable = false;
        panel.gameObject.SetActive(false);
    }

    private void OnDisable()
    {
        StopAllCoroutines();
        HideImmediately();
    }

    public static string BuildDialogue(string place, string memory, MemoryEffectController.TimeStyle time, MemoryMoodController.MoodStyle mood)
    {
        place = string.IsNullOrWhiteSpace(place) ? "その場所" : place.Trim();
        if (place.Length > 45) place = place.Substring(0, 45) + "…";
        memory = memory ?? "";
        string recollection = memory.Contains("高校") ? "高校時代の思い出が残っている場所なんですね。" :
            memory.Contains("大学") ? "大学時代の思い出が残っている場所なんですね。" :
            memory.Contains("子供") || memory.Contains("子ども") || memory.Contains("幼い") ? "小さな頃の思い出が残っている場所なんですね。" :
            memory.Contains("友達") || memory.Contains("友人") ? "友人と過ごした時間が残っている場所なんですね。" :
            memory.Contains("家族") ? "家族との思い出が残っている場所なんですね。" :
            string.IsNullOrWhiteSpace(memory) ? "どんな景色に出会えるでしょうか。" : "その場所での思い出を、景色と一緒にたどってみましょう。";
        string timeText = time == MemoryEffectController.TimeStyle.Sunset ? "夕方" :
            time == MemoryEffectController.TimeStyle.Night ? "夜" : "昼間";
        string moodText = mood == MemoryMoodController.MoodStyle.Lonely ? "少し寂しい" :
            mood == MemoryMoodController.MoodStyle.Bright ? "明るく楽しい" : "懐かしい";
        return place + "ですね。\n" + recollection + "\n" + timeText + "の、" + moodText +
            "記憶……。\nそれでは、その記憶の景色を探しに行ってみましょう。";
    }
}
