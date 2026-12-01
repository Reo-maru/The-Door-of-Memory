using System;
using System.Collections;
using CesiumForUnity;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>街だけを不透明な幕で隠し、案内終了と準備完了を待って景色を公開します。</summary>
public class MemoryLoadingScreen : MonoBehaviour
{
    public CanvasGroup screen;
    public CanvasGroup artwork;
    public TMP_Text destinationText;
    public TMP_Text stageText;
    public TMP_Text hintText;
    public Image progressFill;
    public RectTransform leftDoor;
    public RectTransform rightDoor;
    public RectTransform[] motes;
    public CesiumCameraController cameraController;
    [Min(0.2f)] public float revealSeconds = 2.2f;
    public event Action OnTransitionFinished;
    public bool IsBusy { get; private set; }
    public bool IsCovered { get; private set; }
    public bool IsReady { get; private set; }
    public bool IsRevealing { get; private set; }
    private bool failed;
    private bool cameraCaptured;
    private bool previousMovement;
    private bool previousRotation;
    private Vector2[] moteOrigins;
    private Vector2 leftOrigin;
    private Vector2 rightOrigin;
    private float targetProgress;
    private float displayedProgress;

    private void Awake()
    {
        leftOrigin = leftDoor.anchoredPosition;
        rightOrigin = rightDoor.anchoredPosition;
        moteOrigins = new Vector2[motes.Length];
        for (int i = 0; i < motes.Length; i++) moteOrigins[i] = motes[i].anchoredPosition;
        Cover();
        destinationText.text = "まだ見ぬ、あの日の景色へ。";
        stageText.text = "場所と記憶を入力して、扉をひらく";
        hintText.text = "あなたの思い出が、次の旅の行き先になる。";
        progressFill.fillAmount = 0;
    }

    public void Begin(string query)
    {
        StopAllCoroutines();
        Cover();
        IsBusy = true;
        IsReady = IsRevealing = failed = false;
        artwork.alpha = 1;
        leftDoor.anchoredPosition = leftOrigin;
        rightDoor.anchoredPosition = rightOrigin;
        displayedProgress = 0;
        targetProgress = 0.12f;
        destinationText.text = query;
        stageText.text = "01  /  記憶の場所を探しています";
        hintText.text = "目を閉じる前に、あの日の空を思い出して。";
    }

    private void Cover()
    {
        screen.gameObject.SetActive(true);
        screen.alpha = 1;
        screen.blocksRaycasts = false;
        screen.interactable = false;
        IsCovered = true;
        if (!cameraCaptured && cameraController != null)
        {
            previousMovement = cameraController.enableMovement;
            previousRotation = cameraController.enableRotation;
            cameraCaptured = true;
        }
    }

    public void PlaceFound(string place)
    {
        destinationText.text = place;
        targetProgress = 0.3f;
        stageText.text = "02  /  思い出の輪郭をたどっています";
    }

    public void Moving()
    {
        targetProgress = 0.5f;
        stageText.text = "03  /  記憶の扉の向こうへ";
    }

    public void ReportLoad(float progress)
    {
        if (failed || IsReady) return;
        // 全ロードの正確な百分率ではなく、工程の進み具合として表示します。
        targetProgress = float.IsNaN(progress) || float.IsInfinity(progress) ? 0.55f :
            Mathf.Lerp(0.55f, 0.94f, Mathf.Clamp01(progress / 100f));
        stageText.text = "04  /  街の光と輪郭を整えています";
        hintText.text = "もう少しで、思い出の景色がひらきます。";
    }

    public void MarkReady()
    {
        failed = false;
        IsReady = true;
        targetProgress = 1;
        stageText.text = "記憶の扉が、ひらきます";
        hintText.text = "それでは、記憶の中へ。";
    }

    public void ReportSlowLoad()
    {
        stageText.text = "街の読み込みを続けています";
        hintText.text = "お待ちいただくか、左の「現在の景色を表示」で進めます。";
    }

    public void ReportStationWait(string place)
    {
        stageText.text = place + "の駅前を読み込んでいます";
        hintText.text = "駅前の建物が見えたら、ドアが開きます。";
    }

    public void ShowProblem(string message)
    {
        if (IsRevealing) StopAllCoroutines();
        IsRevealing = IsReady = false;
        failed = true;
        Cover();
        stageText.text = "景色の準備を、もう一度";
        hintText.text = message;
        targetProgress = 0;
    }

    public void FinishGuide()
    {
        if (IsRevealing) return;
        if (IsReady && !failed) StartCoroutine(Reveal());
        else
        {
            if (!failed) ShowProblem("準備が完了しませんでした");
            IsBusy = false;
            OnTransitionFinished?.Invoke();
        }
    }

    private IEnumerator Reveal()
    {
        IsRevealing = true;
        float start = Time.unscaledTime;
        float duration = Mathf.Max(0.2f, revealSeconds);
        while (Time.unscaledTime - start < duration)
        {
            float t = Mathf.Clamp01((Time.unscaledTime - start) / duration);
            float ease = t * t * (3 - 2 * t);
            leftDoor.anchoredPosition = leftOrigin + Vector2.left * (65 * ease);
            rightDoor.anchoredPosition = rightOrigin + Vector2.right * (65 * ease);
            artwork.alpha = 1 - Mathf.Clamp01(t * 2);
            screen.alpha = 1 - ease;
            yield return null;
        }
        screen.alpha = 0;
        screen.gameObject.SetActive(false);
        IsCovered = IsBusy = IsRevealing = false;
        RestoreCamera();
        Debug.Log("[MemoryLoading] Reveal completed; scene visible and camera restored.", this);
        OnTransitionFinished?.Invoke();
    }

    private void LateUpdate()
    {
        if (!IsCovered) return;
        // カメラを無効化しない。Cesiumの視野とストリーミングは裏で維持します。
        // FlyTo完了が入力をONへ戻す場合も、幕が開くまでは視点を固定します。
        if (cameraController != null)
        {
            if (cameraController.enableMovement) cameraController.enableMovement = false;
            if (cameraController.enableRotation) cameraController.enableRotation = false;
        }
        displayedProgress = Mathf.MoveTowards(displayedProgress, targetProgress, Time.unscaledDeltaTime * 0.45f);
        progressFill.fillAmount = displayedProgress;
        for (int i = 0; i < motes.Length; i++)
        {
            float t = Time.unscaledTime * (0.15f + i % 3 * 0.03f) + i * 1.71f;
            motes[i].anchoredPosition = moteOrigins[i] + new Vector2(Mathf.Sin(t) * 10, Mathf.Cos(t * 0.7f) * 16);
        }
    }

    private void RestoreCamera()
    {
        if (cameraCaptured && cameraController != null)
        {
            cameraController.enableMovement = previousMovement;
            cameraController.enableRotation = previousRotation;
        }
        cameraCaptured = false;
    }

    private void OnDisable()
    {
        StopAllCoroutines();
        RestoreCamera();
        IsBusy = IsCovered = IsRevealing = false;
        if (screen != null) screen.alpha = 0;
    }
}
