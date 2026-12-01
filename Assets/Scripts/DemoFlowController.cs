using UnityEngine;
using UnityEngine.UI;
using System.Collections.Generic;

/// <summary>既存ボタンの2接続を維持し、場所検索の通知から案内を進行します。</summary>
public class DemoFlowController : MonoBehaviour
{
    public PlaceSearchMover mover;
    public MemoryTextInterpreter interpreter;
    public MemoryGuideController guide;
    public Button searchButton;
    public MemoryLoadingScreen loadingScreen;
    public Button showSceneButton;
    [Tooltip("建物と地面が別データの場合の建物Tileset。空欄なら従来のsurfaceTilesetを使用。")]
    public CesiumForUnity.Cesium3DTileset cityTileset;
    [Min(0)] public float minimumArrivalWait = 2;
    [Min(1)] public float maximumArrivalWait = 8;
    [Min(10), Tooltip("駅前を表示できないときに、同じ行き先の再試行を案内するまでの秒数")]
    public float stationRetryAfter = 60;
    private string memory;
    private MemoryEffectController.TimeStyle time;
    private MemoryMoodController.MoodStyle mood;
    private bool arrived;
    private float arrivedAt;
    private float stableSince = -1;
    private float nextPoll;
    private bool previousInteractable;
    private bool ownsButton;
    private float lastDiagnosticTime;
    private float sceneVisibleSince = -1;
    private bool slowNoticeShown;
    private readonly List<MeshRenderer> tileRenderers = new List<MeshRenderer>();
    private readonly Plane[] viewPlanes = new Plane[6];

    private void OnEnable()
    {
        SetRecoveryVisible(false);
        if (mover == null || guide == null || interpreter == null) return;
        mover.OnSearchStarted += SearchStarted;
        mover.OnPlaceFound += PlaceFound;
        mover.OnMoveStarted += MoveStarted;
        mover.OnMoveCompleted += MoveCompleted;
        mover.OnSearchFailed += Failed;
        guide.OnHidden += GuideHidden;
        if (loadingScreen != null) loadingScreen.OnTransitionFinished += ReleaseButton;
    }

    private void SearchStarted(string query)
    {
        memory = interpreter.memoryInput != null ? interpreter.memoryInput.text : "";
        time = interpreter.timeController.timeStyle;
        mood = interpreter.moodController.moodStyle;
        arrived = false;
        stableSince = -1;
        sceneVisibleSince = -1;
        slowNoticeShown = false;
        SetRecoveryVisible(false);
        lastDiagnosticTime = -100;
        if (searchButton != null && !ownsButton)
        {
            previousInteractable = searchButton.interactable;
            ownsButton = true;
            searchButton.interactable = false;
        }
        if (loadingScreen != null) loadingScreen.Begin(query);
        guide.Begin();
    }

    private void PlaceFound(string place)
    {
        guide.SetIntroduction(place, memory, time, mood);
        if (loadingScreen != null) loadingScreen.PlaceFound(place);
    }
    private void MoveStarted()
    {
        guide.SetLoading("記憶の場所へ移動しています…");
        if (loadingScreen != null) loadingScreen.Moving();
    }
    private void MoveCompleted()
    {
        arrived = true;
        arrivedAt = Time.unscaledTime;
        nextPoll = 0;
        guide.SetLoading("景色を整えています…");
    }

    private void Update()
    {
        // 案内が時間切れで閉じても、街の監視は到着後から継続します。
        if (!arrived || Time.unscaledTime < nextPoll) return;
        nextPoll = Time.unscaledTime + 0.5f;
        float elapsed = Time.unscaledTime - arrivedAt;
        float progress = 0;
        // 現在の視野の推定値。100%を街全体のロード完了とは扱いません。
        try
        {
            if (mover.surfaceTileset != null) progress = mover.surfaceTileset.ComputeLoadProgress();
            if (!mover.IsNaturalDestination && cityTileset != null)
                progress = Mathf.Min(progress, cityTileset.ComputeLoadProgress());
        }
        catch { /* 視野内の実メッシュも調べるため、この値だけでは失敗にしません。 */ }
        var source = mover.plateauSource;
        bool station = mover.IsStationDestination;
        float softLimit = Mathf.Max(minimumArrivalWait, maximumArrivalWait);
        bool emptyArea = source != null && source.FootprintsReady && !source.HasMappedBuildings;
        bool allowTerrainOnly = !station && source != null && source.IsPlateau &&
            (mover.IsNaturalDestination || (emptyArea && elapsed >= softLimit) ||
             elapsed >= Mathf.Max(45, softLimit));
        // The detailed height survey can see facades before the renderer has streamed them.
        // At those sites keep the low-LOD roofs behind the loading screen until the arrival block is drawn.
        bool awaitingDetail = mover.HasSurveyedBuildingsNearby && source != null && mover.flyToController != null &&
            source.IsAwaitingDetailAt(mover.flyToController.transform.position);
        var camera = mover.flyToController != null ? mover.flyToController.GetComponent<Camera>() : null;
        bool visible = false;
        if (camera && camera.isActiveAndEnabled)
        {
            GeometryUtility.CalculateFrustumPlanes(camera, viewPlanes);
            bool terrain = mover.surfaceTileset && mover.surfaceTileset.isActiveAndEnabled &&
                HasVisibleGeometry(mover.surfaceTileset.transform, camera);
            bool city = cityTileset && cityTileset.isActiveAndEnabled && HasVisibleGeometry(cityTileset.transform, camera);
            bool localCity = source && source.HasVisibleLocalBuildings(camera, viewPlanes);
            if (station && mover.StationBuildingView != null)
                visible = (terrain || mover.HasLocalDestinationGround) && HasVisibleGeometry(mover.StationBuildingView, camera);
            else
                visible = terrain && (allowTerrainOnly ||
                    ((city || localCity || (!station && cityTileset == null)) && (!awaitingDetail || (station && elapsed >= softLimit))));
        }
        if (visible) { if (sceneVisibleSince < 0) sceneVisibleSince = Time.unscaledTime; }
        else sceneVisibleSince = -1;
        if (loadingScreen != null && Time.unscaledTime - lastDiagnosticTime >= 5)
        {
            lastDiagnosticTime = Time.unscaledTime;
            Debug.Log($"[MemoryLoading] Current view load: {progress:F1}% / arrival wait: {elapsed:F1}s / visible city: {visible}", this);
        }
        if (loadingScreen != null) loadingScreen.ReportLoad(progress);
        if (progress >= 95f && !float.IsInfinity(progress))
        {
            if (stableSince < 0) stableSince = Time.unscaledTime;
        }
        else stableSince = -1;
        float progressStable = stableSince < 0 ? 0 : Time.unscaledTime - stableSince;
        float visibleStable = sceneVisibleSince < 0 ? 0 : Time.unscaledTime - sceneVisibleSince;
        bool stable = ShouldReveal(elapsed, minimumArrivalWait, maximumArrivalWait, progressStable, visibleStable);
        if (stable || (!station && loadingScreen == null && elapsed >= maximumArrivalWait))
        {
            arrived = false;
            if (loadingScreen != null) loadingScreen.MarkReady();
            // 景色が準備済みなら、長い音声案内も任意にスキップできます。
            SetRecoveryVisible(true);
            Debug.Log($"[MemoryLoading] Scene ready: visible geometry / load {progress:F1}% / {elapsed:F1}s", this);
            if (guide.IsVisible) guide.FinishWhenReady();
            else if (loadingScreen != null) loadingScreen.FinishGuide();
        }
        else if (elapsed >= Mathf.Max(minimumArrivalWait, maximumArrivalWait))
        {
            if (station && !visible)
            {
                SetRecoveryVisible(false);
                if (elapsed >= Mathf.Max(softLimit, stationRetryAfter))
                    mover.Fail(mover.DestinationName + "の駅前を表示できませんでした。通信を確認して、同じ駅をもう一度お試しください。");
                else if (loadingScreen != null)
                    loadingScreen.ReportStationWait(mover.DestinationName);
                return;
            }
            SetRecoveryVisible(true);
            if (loadingScreen != null) loadingScreen.ReportSlowLoad();
            if (!slowNoticeShown && !visible && elapsed >= 45)
            {
                slowNoticeShown = true;
                guide.ShowFailure("街を読み込み中です。「現在の景色を表示」または別の場所で再試行できます");
                ReleaseButton();
            }
        }
    }

    // 推定率の変動で完成を待ち続けない。空の視野を時間だけで成功にはしません。
    public static bool ShouldReveal(float elapsed, float minimum, float softLimit,
        float progressStableSeconds, float visibleStableSeconds)
    {
        return elapsed >= minimum && visibleStableSeconds >= 2 &&
            (progressStableSeconds >= 2 || elapsed >= Mathf.Max(minimum, softLimit));
    }

    private bool HasVisibleGeometry(Transform root, Camera camera)
    {
        if (!root || !root.gameObject.activeInHierarchy) return false;
        tileRenderers.Clear();
        root.GetComponentsInChildren(false, tileRenderers);
        foreach (var renderer in tileRenderers)
        {
            // 遠方の地球だけ・非表示LOD・Sceneビューだけに見えるタイルは除外。
            if (!renderer.enabled || renderer.forceRenderingOff ||
                (camera.cullingMask & (1 << renderer.gameObject.layer)) == 0) continue;
            if (renderer.bounds.SqrDistance(camera.transform.position) > 500f * 500f) continue;
            if (GeometryUtility.TestPlanesAABB(viewPlanes, renderer.bounds)) return true;
        }
        return false;
    }

    public void ShowCurrentView()
    {
        if (loadingScreen == null || !loadingScreen.IsCovered || showSceneButton == null ||
            !showSceneButton.gameObject.activeSelf) return;
        if (mover.IsStationDestination && !loadingScreen.IsReady && sceneVisibleSince < 0) return;
        arrived = false;
        guide.StopAllCoroutines();
        guide.HideImmediately();
        loadingScreen.MarkReady();
        loadingScreen.FinishGuide();
        SetRecoveryVisible(false);
    }

    private void SetRecoveryVisible(bool visible)
    {
        if (showSceneButton != null) showSceneButton.gameObject.SetActive(visible);
    }

    private void Failed(string message)
    {
        arrived = false;
        if (loadingScreen != null) loadingScreen.ShowProblem(message);
        guide.ShowFailure(message);
        // The next utterance can qualify an ambiguous place while the error text is still visible.
        ReleaseButton();
        SetRecoveryVisible(!mover.IsStationDestination);
    }

    private void GuideHidden()
    {
        if (arrived)
        {
            // 案内の表示上限と街の準備は独立。遅れて届いた街も自動公開する。
            bool stationWaiting = mover.IsStationDestination && sceneVisibleSince < 0;
            SetRecoveryVisible(!stationWaiting);
            if (loadingScreen != null)
            {
                if (stationWaiting) loadingScreen.ReportStationWait(mover.DestinationName);
                else loadingScreen.ReportSlowLoad();
            }
            ReleaseButton();
            return;
        }
        if (loadingScreen != null && loadingScreen.IsBusy)
        {
            loadingScreen.FinishGuide();
            return;
        }
        ReleaseButton();
    }

    private void ReleaseButton()
    {
        if (loadingScreen == null || !loadingScreen.IsCovered) SetRecoveryVisible(false);
        if (ownsButton && searchButton != null) searchButton.interactable = previousInteractable;
        ownsButton = false;
    }

    private void OnDisable()
    {
        if (mover != null)
        {
            mover.OnSearchStarted -= SearchStarted;
            mover.OnPlaceFound -= PlaceFound;
            mover.OnMoveStarted -= MoveStarted;
            mover.OnMoveCompleted -= MoveCompleted;
            mover.OnSearchFailed -= Failed;
        }
        if (guide != null) { guide.OnHidden -= GuideHidden; guide.HideImmediately(); }
        if (loadingScreen != null) loadingScreen.OnTransitionFinished -= ReleaseButton;
        ReleaseButton();
    }
}
