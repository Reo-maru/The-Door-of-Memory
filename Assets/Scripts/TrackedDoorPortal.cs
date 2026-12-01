using System.Collections.Generic;
using CesiumForUnity;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.OpenXR;
using CommonUsages = UnityEngine.XR.CommonUsages;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>Questの追跡座標で実物のドア通過を判定。街のロード用カメラとは分離する。</summary>
public sealed class TrackedDoorPortal : MonoBehaviour
{
    public enum ExperienceMode { PhysicalDoor, Desktop }
    [Tooltip("Play前に選択。DesktopはQuest/T265なしでPCの入場ボタンを使います。")]
    public ExperienceMode experienceMode;
    public bool IsDesktopMode => hasStarted ? desktopMode : experienceMode == ExperienceMode.Desktop;
    private bool desktopMode;
    public T265DoorTracker door;
    public Transform xrOrigin;
    public Transform trackingSpace;
    public Camera headCamera;
    public Camera cityCamera;
    public Transform doorFrame;
    public ARCameraManager passthrough;
    public PlaceSearchMover mover;
    public MemoryLoadingScreen loadingScreen;
    public MemoryWindOscSender wind;
    public TMP_Text headsetStatus;
    public Transform returnMarker;
    public DoorPortalView portalView;
    public MemoryBalloonRide BalloonRide { get; private set; }
    [Tooltip("現実側から見てヒンジが右。2点位置校正で自動設定します。")]
    public bool hingeOnRight;
    [Tooltip("実物の扉が街側（ドア枠の+Z）へ開く場合はON。手前へ開く場合はOFF。")]
    public bool opensTowardCity = true;
    [Min(.3f)] public float doorWidth = .9f;
    [Min(1)] public float doorHeight = 2.1f;
    [Range(10, 100)] public float minimumOpenAngle = 40;
    [Range(.05f, .3f)] public float crossingMargin = .12f;
    [Tooltip("実機を使わないEditor検証専用。パススルーの実映像は表示できません。")]
    public bool desktopSimulation;
    [Tooltip("T265利用時に、Questの空間アンカーに固定枠を登録して交代時に復元します。Play前に選択します。")]
    public bool useDoorSpatialAnchor;
    private DoorSpatialAnchorTrial spatialTrial;
    public bool CanSaveDoorSpatialAnchor => spatialTrial != null && !spatialTrial.Busy && DoorPositionCalibrated &&
        !IsAdjustingDoor && !placementNeedsCheck && CanConverse && door.IsValid && Mathf.Abs(door.AngleDegrees) <= 5f;
    public bool CanRetryDoorSpatialAnchor => spatialTrial != null && spatialTrial.HasSavedAnchor &&
        !spatialTrial.Busy && !IsAdjustingDoor && !hingeCaptured && CanConverse;
    public string DoorSpatialAnchorStatus => spatialTrial?.Status ??
        "空間アンカーはT265・Questモードの再生中に利用できます。";
    public void SaveDoorSpatialAnchor()
    {
        if (CanSaveDoorSpatialAnchor) spatialTrial.Save();
    }
    public void RetryDoorSpatialAnchor()
    {
        if (!CanRetryDoorSpatialAnchor) return;
        InvalidateSpatialDoor();
        spatialTrial.Retry();
    }
    public bool IsInsideMemory { get; private set; }
    public bool HasVisitedMemory { get; private set; }
    public bool NeedsPlacementCheck => placementNeedsCheck;
    public event System.Action VisitorFinished;
    public bool CityReady { get; private set; }
    public bool DoorPositionCalibrated { get; private set; }
    public bool IsAdjustingDoor { get; private set; }
    private Transform adjustmentGuide;
    private Transform basketGuide;
    public bool AwaitingLatch => hingeCaptured;
    public Transform trackedLeafPanel;
    public bool DestinationAligned { get; private set; }
    public float LeafAngle => door == null ? 0 : door.AngleDegrees * RotationSign;
    private float RotationSign => door.UsesGravityAxis ? 1 : (hingeOnRight ? 1 : -1) * (opensTowardCity ? 1 : -1);
    public bool UsingT265Fallback => initialized && !IsDesktopMode && door != null && !door.UsesQuestController && !door.IsValid;
    private bool PhysicalDestinationReady => initialized && !IsAdjustingDoor && !IsDesktopMode && DestinationAligned && CityReady &&
        DoorPositionCalibrated && HeadTracked() && PassthroughReady() &&
        (IsInsideMemory || entryArmed) && !mover.IsSearching && loadingScreen.IsReady && !loadingScreen.IsCovered;
    public bool CanShowPortal => PhysicalDestinationReady && door != null &&
        (door.HasDisplayAngle || (IsInsideMemory && UsingT265Fallback));
    public string Status { get; private set; } = "初期化待ち";
    public bool CanConverse => initialized && !IsInsideMemory && (IsDesktopMode || HeadTracked() && PassthroughReady());
    internal bool CanTrackVisitorHands => initialized && isActiveAndEnabled && !IsDesktopMode && HeadTracked();

    // Probe centimetre-scale offsets in the current frame. Comparing two frames
    // here would also flag real head turns, steps and tracking-origin changes.
    public bool WaitingViewLosesPrecision
    {
        get
        {
            if (headCamera == null) return false;
            var headToWorld = headCamera.transform.localToWorldMatrix;
            const float halfSpan = .032f;
            return DistortsOffset(headToWorld, Vector3.right * halfSpan) ||
                   DistortsOffset(headToWorld, Vector3.up * halfSpan) ||
                   DistortsOffset(headToWorld, Vector3.forward * halfSpan);
        }
    }

    private static bool DistortsOffset(Matrix4x4 headToWorld, Vector3 offset)
    {
        const float toleranceMetres = .002f;
        Vector3 rendered = headToWorld.MultiplyPoint3x4(offset) - headToWorld.MultiplyPoint3x4(-offset);
        Vector3 expected = headToWorld.MultiplyVector(offset * 2f);
        return (rendered - expected).sqrMagnitude > toleranceMetres * toleranceMetres;
    }

    public bool CanEnterDesktopMemory => initialized && IsDesktopMode && !IsInsideMemory && CityReady &&
        mover != null && !mover.IsSearching && loadingScreen != null && loadingScreen.IsReady && !loadingScreen.IsCovered && !loadingScreen.IsBusy;

    private readonly DoorCrossingDetector crossing = new DoorCrossingDetector();
    private readonly List<XRInputSubsystem> inputSubsystems = new List<XRInputSubsystem>();
    private readonly List<XRDisplaySubsystem> displaySubsystems = new List<XRDisplaySubsystem>();
    private bool initialized, arrived, hingeCaptured, hasStarted, entryArmed;
    private bool previewPlaced, reportedPassthrough;
    private bool paused, xrFocusLost, placementNeedsCheck, hasClosedMount, mustConfirmMount;
    private Pose closedMount, frameAtClosedMount, stableMount, recoveryFrame;
    private float closedFrameWidth, closedFrameHeight;
    private bool closedHingeOnRight;
    public bool HasRecoveryPreview { get; private set; }
    public bool CanConfirmFromClosedMount
    {
        get
        {
            if (!HasRecoveryPreview || mustConfirmMount || !door.Calibrated ||
                !door.TryGetControllerMountPose(out Pose measured) || !MountMatches(stableMount, measured))
                return false;
            // With an unchanged attachment and a physically closed leaf, re-localization
            // in a floor space can translate and turn the mount, but should not tip it.
            float yaw = DoorPoseMath.GravityTwistDegrees(closedMount.rotation, measured.rotation);
            Quaternion expected = Quaternion.AngleAxis(yaw, Vector3.up) * closedMount.rotation;
            return Quaternion.Angle(expected, measured.rotation) <= 2f;
        }
    }
    private double mountMatchSince = -1;
    private double unavailableSince = -1;
    private float initializedAt;
    private float nextSubsystemCheck;
    private float feedbackUntil;
    private string placementMessage;
    public string PlacementMessage => Time.unscaledTime < feedbackUntil ? placementMessage :
        IsAdjustingDoor ? "右スティックで移動　グリップ＋スティックで回転・上下　トリガーで寸法　押し込みで確定" :
        HasRecoveryPreview ? "閉じた実物のドアと黄色い枠が合えば右スティック押し込みで復帰\nずれていれば右トリガー＋押し込みで手動調整" :
        placementNeedsCheck && hasClosedMount ? "ドアを閉じ、固定した左コントローラーにQuestを向けてください\n右トリガー＋右スティック押し込みで手動調整" :
        placementNeedsCheck ? "ドアを閉じ、右スティックを押し込んで枠を合わせてください" : null;
    public bool WaitingForPassthrough => initialized && !IsDesktopMode && !PassthroughReady() &&
        Time.unscaledTime - initializedAt > 4f;
    private Vector3 hinge;
    private RenderTexture preview, previousTexture;
    private int previousMask;
    private CameraClearFlags previousClear;
    private Color previousBackground;
    private StereoTargetEyeMask previousStereo;
    private bool previousPost, previousCityXR, previousHeadHDR, previousPassthrough;
    private UniversalAdditionalCameraData headData, cityData;
    private CesiumCameraController desktopControl;
    private CesiumGlobeAnchor parkedRoomAnchor;
    private Unity.Mathematics.double4x4 parkedRoomGlobePose;
    private bool previousMovement, previousRotation;

    private void Start() { hasStarted = true; Initialize(); }
    private void OnEnable() { if (hasStarted) Initialize(); }

    private void Initialize()
    {
        desktopMode = experienceMode == ExperienceMode.Desktop;
        BalloonRide = GetComponent<MemoryBalloonRide>();
        if (door == null || xrOrigin == null || trackingSpace == null || headCamera == null || cityCamera == null ||
            doorFrame == null || mover == null || loadingScreen == null || passthrough == null)
        { Status = "ドア体験の参照が不足しています。Setupを実行してください"; enabled = false; return; }
        if (headCamera.transform.parent != trackingSpace || doorFrame.parent != trackingSpace)
        { Status = "頭とドア枠はCamera Offsetの直下に配置してください"; enabled = false; return; }
        initialized = true;
        initializedAt = Time.unscaledTime;
        previewPlaced = reportedPassthrough = false;
        paused = xrFocusLost = placementNeedsCheck = hasClosedMount = mustConfirmMount = HasRecoveryPreview = false;
        HasVisitedMemory = false;
        unavailableSince = -1;
        mountMatchSince = -1;
        CityReady = arrived = DoorPositionCalibrated = entryArmed = DestinationAligned = false;
        previousTexture = cityCamera.targetTexture;
        previousStereo = cityCamera.stereoTargetEye;
        previousMask = headCamera.cullingMask;
        previousClear = headCamera.clearFlags;
        previousBackground = headCamera.backgroundColor;
        previousHeadHDR = headCamera.allowHDR;
        previousPassthrough = passthrough.enabled;
        headData = headCamera.GetUniversalAdditionalCameraData();
        cityData = cityCamera.GetUniversalAdditionalCameraData();
        previousPost = headData.renderPostProcessing;
        previousCityXR = cityData.allowXRRendering;
        // Cesiumと既存の準備判定用カメラは生かす。表示先だけをオフスクリーンへ移す。
        preview = new RenderTexture(IsDesktopMode ? 1920 : 1024, IsDesktopMode ? 1080 : 1024, 24) { name = "Door City Loading Preview" };
        preview.Create(); cityCamera.targetTexture = preview;
        cityCamera.stereoTargetEye = StereoTargetEyeMask.None;
        cityData.allowXRRendering = false;
        desktopControl = cityCamera.GetComponent<CesiumCameraController>();
        if (desktopControl != null)
        {
            previousMovement = desktopControl.enableMovement; previousRotation = desktopControl.enableRotation;
            desktopControl.enableMovement = desktopControl.enableRotation = false;
        }
        passthrough.enabled = !IsDesktopMode;
        headCamera.allowHDR = false;
        mover.OnSearchStarted += SearchStarted;
        mover.OnMoveCompleted += Arrived;
        mover.OnSearchFailed += SearchFailed;
        loadingScreen.OnTransitionFinished += SceneRevealed;
        door.CalibrationLost += SensorLost;
        if (!IsDesktopMode) ObserveTrackingSubsystems();
        ReturnToReality();
        ParkWaitingRoom();
        if (useDoorSpatialAnchor && !IsDesktopMode && !door.UsesQuestController)
        {
            spatialTrial = new DoorSpatialAnchorTrial(this, new DoorSpatialAnchorBackend(xrOrigin, trackingSpace),
                DoorSpatialAnchorTrial.SettingsKey);
            placementNeedsCheck |= spatialTrial.WantsRestore;
        }
    }

    private void ParkWaitingRoom()
    {
        if (!initialized || parkedRoomAnchor != null || xrOrigin == null) return;
        var anchor = xrOrigin.GetComponent<CesiumGlobeAnchor>();
        if (anchor == null || !anchor.isActiveAndEnabled) return;
        // The city camera rebases Cesium while it travels. A room still anchored at
        // the previous city would render tiny eye and bone offsets millions of metres away.
        parkedRoomGlobePose = anchor.localToGlobeFixedMatrix;
        parkedRoomAnchor = anchor;
        anchor.enabled = false;
        xrOrigin.localPosition = Vector3.zero;
    }

    private void RestoreRoomGlobeAnchor()
    {
        if (parkedRoomAnchor == null) return;
        parkedRoomAnchor.enabled = true;
        parkedRoomAnchor.localToGlobeFixedMatrix = parkedRoomGlobePose;
        parkedRoomAnchor = null;
    }

    private void ObserveTrackingSubsystems()
    {
        // Link can initialize after this component, especially when entering Play before wearing the headset.
        if (inputSubsystems.Count == 0)
        {
            SubsystemManager.GetSubsystems(inputSubsystems);
            foreach (var subsystem in inputSubsystems) subsystem.trackingOriginUpdated += OriginChanged;
        }
        if (displaySubsystems.Count == 0)
        {
            SubsystemManager.GetSubsystems(displaySubsystems);
            foreach (var subsystem in displaySubsystems) subsystem.displayFocusChanged += DisplayFocusChanged;
        }
        nextSubsystemCheck = Time.unscaledTime + 1f;
    }

    private void DisplayFocusChanged(bool focused)
    {
        if (focused && xrFocusLost) CheckSuspendedVisit();
        xrFocusLost = !focused;
        PollVisitorPresence();
        if (xrFocusLost) RequestPlacementCheck();
    }

    private void SearchStarted(string _) => SuspendEntryForConversation();
    private void Arrived() { arrived = true; }
    private void SearchFailed(string _) { CityReady = arrived = DestinationAligned = false; ReturnToReality(); }
    private void SceneRevealed()
    {
        CityReady = arrived && loadingScreen.IsReady && !loadingScreen.IsCovered;
        crossing.Reset();
        if (CityReady && !IsDesktopMode && !IsInsideMemory)
            entryArmed = DoorPositionCalibrated && HeadTracked() && HeadInDoorSpace().z < -crossingMargin;
    }
    private void SensorLost()
    {
        // A new T265 coordinate system invalidates the leaf angle only. The fixed
        // frame and the headset are both in Quest space, including during a crossing.
        if (IsDesktopMode || !door.UsesQuestController) return;
        // Link can give the same controller a new handle. Confirm the mount before reusing it.
        mustConfirmMount = true;
        RequestPlacementCheck();
    }

    private void OriginChanged(XRInputSubsystem _)
    {
        RequestPlacementCheck();
    }

    private void RequestPlacementCheck()
    {
        if (!initialized || IsDesktopMode) return;
        spatialTrial?.OnTrackingInterrupted();
        if (IsAdjustingDoor && hasClosedMount)
        {
            // Discard the unconfirmed edit. Reacquisition starts from the last accepted frame.
            doorFrame.SetLocalPositionAndRotation(frameAtClosedMount.position, frameAtClosedMount.rotation);
            doorWidth = closedFrameWidth;
            doorHeight = closedFrameHeight;
            hingeOnRight = closedHingeOnRight;
            RefreshDoorGeometry();
        }
        placementNeedsCheck |= DoorPositionCalibrated || IsAdjustingDoor;
        EndStickAdjustment();
        DoorPositionCalibrated = DestinationAligned = hingeCaptured = false;
        mountMatchSince = -1;
        feedbackUntil = 0;
        // Keep the last frame in tracking space; head pose on reacquisition is not a door reference.
        ReturnToReality();
    }

    private void RememberClosedMount(Pose measured)
    {
        closedMount = measured;
        frameAtClosedMount = new Pose(doorFrame.localPosition, doorFrame.localRotation);
        closedFrameWidth = doorWidth;
        closedFrameHeight = doorHeight;
        closedHingeOnRight = hingeOnRight;
        hasClosedMount = true;
        mustConfirmMount = false;
    }

    private void CalibrateAtClosedDoor(Pose? confirmedMount = null)
    {
        door.CalibrateClosed();
        hasClosedMount = false;
        if (!door.Calibrated) return;
        if (confirmedMount.HasValue) RememberClosedMount(confirmedMount.Value);
        else if (door.TryGetControllerMountPose(out Pose measured)) RememberClosedMount(measured);
    }

    private static bool MountMatches(Pose reference, Pose measured) =>
        Vector3.Distance(reference.position, measured.position) <= .02f &&
        Quaternion.Angle(reference.rotation, measured.rotation) <= 2f;

    private void CheckClosedMount(Pose measured)
    {
        if (!hasClosedMount) return;
        double now = Time.realtimeSinceStartupAsDouble;
        if (mountMatchSince < 0 || !MountMatches(stableMount, measured))
        {
            EndStickAdjustment();
            stableMount = measured;
            mountMatchSince = now;
            return;
        }
        if (now - mountMatchSince < .4) return;
        if (!mustConfirmMount && door.Calibrated && MountMatches(closedMount, measured))
        {
            doorFrame.SetLocalPositionAndRotation(frameAtClosedMount.position, frameAtClosedMount.rotation);
            EndStickAdjustment();
            placementNeedsCheck = false;
            DoorPositionCalibrated = true;
            crossing.Reset();
            ReportPlacement("閉じたドアの位置を確認しました");
            return;
        }
        if (HasRecoveryPreview || !EnsureAdjustmentGuide()) return;
        // A stable open door can look like a change of tracking origin. Display a proposal
        // without moving the actual doorway, re-zeroing its angle, or arming entry.
        stableMount = measured;
        recoveryFrame = FrameFromClosedMount(measured);
        adjustmentGuide.SetPositionAndRotation(trackingSpace.TransformPoint(recoveryFrame.position),
            trackingSpace.rotation * recoveryFrame.rotation);
        TintRecoveryGuide(true);
        adjustmentGuide.gameObject.SetActive(true);
        HasRecoveryPreview = true;
        feedbackUntil = 0;
    }

    private Pose FrameFromClosedMount(Pose measured)
    {
        float yaw = DoorPoseMath.GravityTwistDegrees(closedMount.rotation, measured.rotation);
        Quaternion rotation = Quaternion.AngleAxis(yaw, Vector3.up);
        return new Pose(
            measured.position + rotation * (frameAtClosedMount.position - closedMount.position),
            rotation * frameAtClosedMount.rotation);
    }

    private bool HeadTracked()
    {
        if (paused || xrFocusLost) return false;
        if (desktopSimulation) return Application.isEditor;
        var device = InputDevices.GetDeviceAtXRNode(XRNode.Head);
        return device.isValid && (!device.TryGetFeatureValue(CommonUsages.userPresence, out bool worn) || worn) &&
            device.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) && tracked &&
            device.TryGetFeatureValue(CommonUsages.trackingState, out InputTrackingState state) &&
            (state & InputTrackingState.Position) != 0;
    }

    private bool PassthroughReady() => desktopSimulation && Application.isEditor ||
        passthrough != null && passthrough.subsystem != null && passthrough.subsystem.running;

    private void PollVisitorPresence()
    {
        if (!HasVisitedMemory || desktopSimulation) return;
        if (OpenXRRuntime.IsExtensionEnabled("XR_EXT_user_presence"))
        {
            ObserveVisitorPresence(OpenXRUtility.IsUserPresent, false, Time.realtimeSinceStartupAsDouble);
            return;
        }
        // Without a wear sensor, userPresence can report session focus. An open Quest menu
        // alone must not clear the visitor's destination.
        var head = InputDevices.GetDeviceAtXRNode(XRNode.Head);
        bool inactive = paused || xrFocusLost ||
            (head.TryGetFeatureValue(CommonUsages.userPresence, out bool present) && !present);
        bool positioned = head.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) && tracked &&
            head.TryGetFeatureValue(CommonUsages.trackingState, out InputTrackingState state) &&
            (state & InputTrackingState.Position) != 0;
        ObserveVisitorPresence(null, inactive && !positioned, Time.realtimeSinceStartupAsDouble);
    }

    private void ObserveVisitorPresence(bool? worn, bool inactiveWithoutPose, double now)
    {
        if (!HasVisitedMemory) return;
        if (worn == false) { FinishVisitor(); return; }
        if (worn == true || !inactiveWithoutPose) { unavailableSince = -1; return; }
        if (unavailableSince < 0) unavailableSince = now;
        if (now - unavailableSince >= 3.0) FinishVisitor();
    }

    private void CheckSuspendedVisit()
    {
        // When the player stopped ticking during standby, finish the previously observed
        // joint loss of presentation and pose before the fresh wake-up sample clears it.
        if (unavailableSince >= 0)
            ObserveVisitorPresence(null, true, Time.realtimeSinceStartupAsDouble);
    }

    private void LateUpdate()
    {
        if (!initialized) return;
        UpdateReturnMarker();
        if (trackedLeafPanel != null)
            trackedLeafPanel.gameObject.SetActive(!IsDesktopMode && !IsAdjustingDoor && DoorPositionCalibrated &&
                door.HasDisplayAngle && !(BalloonRide && BalloonRide.IsBoarded));
#if ENABLE_INPUT_SYSTEM
        if (Keyboard.current != null && Keyboard.current.f8Key.wasPressedThisFrame) ReturnToReality();
#else
        if (Input.GetKeyDown(KeyCode.F8)) ReturnToReality();
#endif
        // 既存のローディング演出によるロック解除後も、物理ドア体験中は飛行操作しない。
        if (desktopControl != null) desktopControl.enableMovement = desktopControl.enableRotation = false;
        if (IsDesktopMode)
        {
            SetStatus(IsInsideMemory ? "PC体験中 — 待機画面へ戻る / Esc" : CityReady ? "準備完了 — 街へ入るボタンで出発できます" : "PC待機室 — ナビゲーターと会話してください");
            return;
        }
        if ((inputSubsystems.Count == 0 || displaySubsystems.Count == 0) && Time.unscaledTime >= nextSubsystemCheck)
            ObserveTrackingSubsystems();
        PollVisitorPresence();
        bool headTracked = HeadTracked();
        if (headTracked && !placementNeedsCheck && !IsAdjustingDoor && !previewPlaced && !DoorPositionCalibrated && !hingeCaptured)
        {
            // Room-scale tracking may start several metres away from the saved XR origin.
            Vector3 forward = Vector3.ProjectOnPlane(headCamera.transform.localRotation * Vector3.forward, Vector3.up);
            if (forward.sqrMagnitude > .01f)
            {
                var heading = Quaternion.LookRotation(forward, Vector3.up);
                var floor = Vector3.ProjectOnPlane(headCamera.transform.localPosition, Vector3.up);
                doorFrame.SetLocalPositionAndRotation(floor + heading * new Vector3(.55f, 0, 1.8f), heading);
                previewPlaced = true;
            }
        }
        if (!headTracked)
        {
            RequestPlacementCheck(); SetStatus("Questの装着と位置追跡を待っています"); return;
        }
        if (!PassthroughReady())
        { RequestPlacementCheck(); SetStatus("パススルー未起動。WindowsのQuest Link設定を確認してください"); return; }
        if (!reportedPassthrough)
        {
            reportedPassthrough = true;
            Debug.Log("[MemoryDoor] Quest passthrough camera subsystem running.", this);
        }
        if (IsAdjustingDoor)
        {
            UpdateBasketGuide();
            SetStatus(PlacementMessage);
            return;
        }
        spatialTrial?.Tick(Time.realtimeSinceStartupAsDouble);
        if (placementNeedsCheck)
        {
            if (door.TryGetControllerMountPose(out Pose mount)) CheckClosedMount(mount);
            else if (mountMatchSince >= 0)
            {
                mountMatchSince = -1;
                EndStickAdjustment();
            }
            if (placementNeedsCheck) SetStatus(spatialTrial != null && spatialTrial.WantsRestore ?
                "ドアの位置を確認しています。そのままお待ちください。" : PlacementMessage);
            return;
        }
        if (DoorPositionCalibrated && door.HoldingControllerAngle)
        {
            // The view stays put during standby. A new entry always requires a fresh, open-door sample.
            if (IsInsideMemory)
            {
                if (crossing.Sample(HeadInDoorSpace(), true, Time.realtimeSinceStartupAsDouble,
                        doorWidth * .5f, doorHeight, crossingMargin, expectedDirection: -1) < 0)
                    ReturnToReality();
            }
            else crossing.Reset();
            if (door.ShowControllerStandby) SetStatus(door.Status);
            return;
        }
        bool usingFrame = UsingT265Fallback;
        if (!door.IsValid && !usingFrame)
        { ReturnToReality(); SetStatus(door.Status); return; }
        if (!DoorPositionCalibrated)
        { ReturnToReality(); SetStatus("ドア枠の位置合わせが必要です。閉じた実物ドアの手前で、右スティックを押し込んで枠を合わせてください。"); return; }
        if (portalView != null && CityReady && !DestinationAligned) AlignDestinationToDoor();
        if (door.IsValid && door.doorLeaf != null)
        {
            door.virtualRotationSign = RotationSign;
            door.doorLeaf.localPosition = new Vector3((hingeOnRight ? 1 : -1) * doorWidth * .5f, 0, 0);
            door.doorLeaf.localRotation = Quaternion.Euler(0, LeafAngle, 0);
        }
        // During a T265 outage the real door remains visible on approach. A crossing
        // still needs consecutive, in-bounds Quest positions on opposite sides of the fixed frame.
        bool canPass = usingFrame || Mathf.Abs(door.AngleDegrees) >= minimumOpenAngle;
        // doorFrameもheadも同じtrackingSpace配下。Cesiumの飛行や原点移動は通過にならない。
        Vector3 point = HeadInDoorSpace();
        if (!IsInsideMemory && point.z < -crossingMargin) entryArmed = true;
        int direction = crossing.Sample(point, canPass && (IsInsideMemory || (CityReady && entryArmed)), Time.realtimeSinceStartupAsDouble,
            doorWidth * .5f, doorHeight, crossingMargin, expectedDirection: IsInsideMemory ? -1 : 1);
        if (direction < 0 && IsInsideMemory) ReturnToReality();
        else if (direction > 0 && !IsInsideMemory && CityReady && entryArmed) EnterMemory();
        // A crossing outside the opening, before reveal, or with the door closed did not board.
        // Require a new approach from the physical side; do not teleport a visitor already across.
        if (!IsInsideMemory && point.z > crossingMargin) entryArmed = false;
        string state = IsInsideMemory ? "記憶の街 — 同じドアから戻れます" :
            CityReady ? (!entryArmed ? "ドア枠より少し手前（現実側）に戻ってから、枠の中央を通ってください" :
                usingFrame ? "景色の準備ができました。実物のドアを開き、枠の中央を通ってください" :
                !canPass ? $"景色の準備ができました。ドアを{minimumOpenAngle:F0}°以上開けてください" :
                "ドアが開きました。実物のドア枠の中央を通ってください") :
            "現実側 — ドア付近のナビゲーターと話して、景色を準備します";
        string angleStatus = !usingFrame ? "ドア " + door.AngleDegrees.ToString("F0") + "°" :
            !door.HasReliablePose ? "T265の角度待ち・Questでドア枠の通過を検出中" :
            !door.Calibrated ? "T265受信中・閉じた角度の記録待ち（枠での体験は継続）" :
            "T265受信中・蝶番軸の記録待ち（枠での体験は継続）";
        SetStatus(state + "\n" + angleStatus);
    }

    private void SetStatus(string message)
    {
        Status = message;
        if (headsetStatus != null) headsetStatus.text = desktopSimulation ? "EDITOR SIMULATION\n" + message : message;
    }

    private Vector3 HeadInDoorSpace() => DoorPoseMath.DoorLocalPoint(
        headCamera.transform.localPosition, doorFrame.localPosition, doorFrame.localRotation);

    private void UpdateReturnMarker()
    {
        if (returnMarker == null) return;
        // The calibrated door and headset share tracking space, including while the basket flies.
        bool show = IsInsideMemory && !IsDesktopMode;
        if (returnMarker.gameObject.activeSelf != show) returnMarker.gameObject.SetActive(show);
        if (show) FitReturnMarker(returnMarker, doorWidth);
    }

    internal void FitReturnMarker(Transform marker, float width) => SizeFramePosts(marker, false, width);

    private void SizeFramePosts(Transform marker, bool indicateHinge, float width)
    {
        if (marker == null || marker.childCount != 3) return;
        for (int i = 0; i < 2; i++)
        {
            var post = marker.GetChild(i);
            post.localPosition = new Vector3((i == 0 ? -1 : 1) * width * .5f, doorHeight * .5f, 0);
            float thickness = indicateHinge && (i == 1) == hingeOnRight ? .085f : .035f;
            post.localScale = new Vector3(thickness, doorHeight, thickness);
        }
        marker.GetChild(2).localPosition = new Vector3(0, doorHeight, 0);
        marker.GetChild(2).localScale = new Vector3(width, .035f, .035f);
    }

    private void EnterMemory()
    {
        if (IsDesktopMode) return;
        if (!initialized || !CityReady || !DoorPositionCalibrated || !entryArmed ||
            (!UsingT265Fallback && !door.IsValid) || !HeadTracked() || !PassthroughReady()) return;
        // ポータル表示時は、準備完了時に固定枠を街へ合わせてある。通過時には動かさない。
        if (portalView != null)
        {
            if (!PhysicalDestinationReady) return;
            IsInsideMemory = HasVisitedMemory = true;
            if (BalloonRide) BalloonRide.Board(this);
            UpdateReturnMarker();
            wind?.RefreshDoorState();
            return;
        }
        // ポータル未設置の旧Scene用の互換処理。
        RestoreRoomGlobeAnchor();
        Quaternion headInOriginRotation = trackingSpace.localRotation * headCamera.transform.localRotation;
        Quaternion targetRotation = Quaternion.AngleAxis(cityCamera.transform.eulerAngles.y - headInOriginRotation.eulerAngles.y, Vector3.up);
        Vector3 headInOriginPosition = trackingSpace.localPosition + trackingSpace.localRotation * headCamera.transform.localPosition;
        var anchor = xrOrigin.GetComponent<CesiumGlobeAnchor>();
        bool adjust = anchor != null && anchor.adjustOrientationForGlobeWhenMoving;
        if (anchor != null) anchor.adjustOrientationForGlobeWhenMoving = false;
        xrOrigin.SetPositionAndRotation(cityCamera.transform.position - targetRotation * headInOriginPosition, targetRotation);
        if (anchor != null) { anchor.Sync(); anchor.adjustOrientationForGlobeWhenMoving = adjust; }
        IsInsideMemory = HasVisitedMemory = true;
        if (BalloonRide) BalloonRide.Board(this);
        UpdateReturnMarker();
        headCamera.cullingMask = previousMask;
        headCamera.clearFlags = CameraClearFlags.Skybox;
        headCamera.backgroundColor = new Color(0, 0, 0, 1);
        headData.renderPostProcessing = previousPost;
        // 下のパススルー層は起動したまま。街を不透明に描き、帰還時に即座に現実を表示する。
        wind?.RefreshDoorState();
    }

    private void AlignDestinationToDoor()
    {
        RestoreRoomGlobeAnchor();
        Quaternion localFrameRotation = trackingSpace.localRotation * doorFrame.localRotation;
        Quaternion targetRotation = Quaternion.AngleAxis(cityCamera.transform.eulerAngles.y - localFrameRotation.eulerAngles.y, Vector3.up);
        Vector3 localFramePosition = trackingSpace.localPosition + trackingSpace.localRotation * doorFrame.localPosition;
        Vector3 destinationFloor = cityCamera.transform.position - Vector3.up * (float)System.Math.Max(.5, mover.heightOffset);
        var anchor = xrOrigin.GetComponent<CesiumGlobeAnchor>();
        bool adjust = anchor != null && anchor.adjustOrientationForGlobeWhenMoving;
        if (anchor != null) anchor.adjustOrientationForGlobeWhenMoving = false;
        xrOrigin.SetPositionAndRotation(destinationFloor - targetRotation * localFramePosition, targetRotation);
        if (anchor != null) { anchor.Sync(); anchor.adjustOrientationForGlobeWhenMoving = adjust; }
        DestinationAligned = true;
    }

    // 実物ドアの判定を迂回できるのは、Play前にDesktopを選んだ場合だけ。
    public bool TryEnterDesktopMemory()
    {
        if (!CanEnterDesktopMemory) return false;
        IsInsideMemory = HasVisitedMemory = true;
        if (BalloonRide) BalloonRide.Board(this);
        crossing.Reset();
        UpdateReturnMarker();
        wind?.RefreshDoorState();
        return true;
    }

    public void ReturnToReality()
    {
        bool wasInside = IsInsideMemory;
        if (BalloonRide) BalloonRide.Leave();
        entryArmed = false;
        IsInsideMemory = false; crossing.Reset();
        UpdateReturnMarker();
        if (!initialized) return;
        if (headCamera != null)
        {
            headCamera.cullingMask = DoorPortalView.VisitorMask;
            headCamera.clearFlags = CameraClearFlags.SolidColor;
            headCamera.backgroundColor = Color.clear;
        }
        if (headData != null) headData.renderPostProcessing = false;
        if (wasInside) wind?.RefreshDoorState();
    }

    public void SuspendEntryForConversation()
    {
        // 別の場所について話し始めた後、前回の街へ誤って入らないようにする。
        HasVisitedMemory = false;
        unavailableSince = -1;
        CityReady = arrived = DestinationAligned = false;
        ReturnToReality();
        ParkWaitingRoom();
    }

    public void FinishVisitor()
    {
        if (!initialized || IsDesktopMode || !HasVisitedMemory) return;
        HasVisitedMemory = false;
        unavailableSince = -1;
        CityReady = arrived = DestinationAligned = false;
        RequestPlacementCheck();
        ParkWaitingRoom();
        VisitorFinished?.Invoke();
    }

    private bool EnsureAdjustmentGuide()
    {
        if (!returnMarker) return false;
        if (adjustmentGuide) return true;
        adjustmentGuide = Instantiate(returnMarker, doorFrame, false);
        adjustmentGuide.name = "Door Alignment Guide";
        foreach (var part in adjustmentGuide.GetComponentsInChildren<Transform>(true))
            part.gameObject.layer = 5;
        SizeFramePosts(adjustmentGuide, true, doorWidth);
        return true;
    }

    // Keep this guide separate from the three-post door outline, which is also used for tracking recovery.
    private void UpdateBasketGuide()
    {
        if (!BalloonRide || !BalloonRide.isActiveAndEnabled || BalloonRide.basket == null ||
            !adjustmentGuide || adjustmentGuide.childCount != 3)
        {
            if (basketGuide) basketGuide.gameObject.SetActive(false);
            return;
        }
        if (!basketGuide)
        {
            basketGuide = new GameObject("Basket Alignment Guide").transform;
            basketGuide.SetParent(doorFrame, false);
            basketGuide.gameObject.layer = adjustmentGuide.gameObject.layer;
            var bar = adjustmentGuide.GetChild(2);
            foreach (var name in new[] { "Front left rail", "Front right rail", "Back rail", "Left rail", "Right rail",
                "Front left post", "Front right post", "Back left post", "Back right post" })
                Instantiate(bar, basketGuide, false).name = name;
        }

        var layout = BalloonRide.basket;
        // Manual confirmation orients the street side away from the operator at the closed doorway.
        Pose pose = layout.PoseFromDoor(doorFrame, doorWidth, HeadInDoorSpace().z > crossingMargin);
        basketGuide.SetPositionAndRotation(pose.position, pose.rotation);
        float halfWidth = (layout.Width - layout.RailThickness) * .5f;
        float halfDepth = (layout.Depth - layout.RailThickness) * .5f;
        float height = layout.RailHeight - layout.RailThickness * .5f;
        float opening = layout.OpeningCenter(doorWidth);
        float halfOpening = layout.OpeningWidth(doorWidth) * .5f;
        var frontLeft = new Vector3(-halfWidth, height, -halfDepth);
        var frontRight = new Vector3(halfWidth, height, -halfDepth);
        var backLeft = new Vector3(-halfWidth, height, halfDepth);
        var backRight = new Vector3(halfWidth, height, halfDepth);
        SetGuideBar(0, frontLeft, new Vector3(opening - halfOpening, height, -halfDepth));
        SetGuideBar(1, new Vector3(opening + halfOpening, height, -halfDepth), frontRight);
        SetGuideBar(2, backLeft, backRight);
        SetGuideBar(3, frontLeft, backLeft);
        SetGuideBar(4, frontRight, backRight);
        SetGuideBar(5, frontLeft - Vector3.up * height, frontLeft);
        SetGuideBar(6, frontRight - Vector3.up * height, frontRight);
        SetGuideBar(7, backLeft - Vector3.up * height, backLeft);
        SetGuideBar(8, backRight - Vector3.up * height, backRight);
        if (!basketGuide.gameObject.activeSelf) basketGuide.gameObject.SetActive(true);
    }

    private void SetGuideBar(int index, Vector3 start, Vector3 end)
    {
        // Draw the member centreline thinly so the physical rail is still visible on both sides.
        const float lineWidth = .014f;
        var bar = basketGuide.GetChild(index);
        bar.localPosition = (start + end) * .5f;
        Vector3 delta = end - start;
        bar.localScale = new Vector3(Mathf.Max(lineWidth, Mathf.Abs(delta.x)),
            Mathf.Max(lineWidth, Mathf.Abs(delta.y)), Mathf.Max(lineWidth, Mathf.Abs(delta.z)));
    }

    private void TintRecoveryGuide(bool previewing)
    {
        MaterialPropertyBlock tint = null;
        if (previewing)
        {
            tint = new MaterialPropertyBlock();
            tint.SetColor("_BaseColor", new Color(1f, .72f, .05f));
            tint.SetColor("_EmissionColor", new Color(.8f, .48f, .015f));
        }
        foreach (var part in adjustmentGuide.GetComponentsInChildren<Renderer>(true))
            part.SetPropertyBlock(tint);
    }

    public void ToggleStickAlignment() => ToggleStickAlignment(false);

    public void PreviewDoorInFront()
    {
        if (!initialized || IsDesktopMode || IsInsideMemory) return;
        if (!HeadTracked() || !PassthroughReady())
        { ReportPlacement("Questを装着し、閉じたドアの中央を向いてください"); return; }
        Vector3 forward = Vector3.ProjectOnPlane(headCamera.transform.localRotation * Vector3.forward, Vector3.up);
        if (forward.sqrMagnitude < .01f)
        { ReportPlacement("床や天井から目線を戻し、ドアの中央を向いてください"); return; }
        if (!EnsureAdjustmentGuide()) { ReportPlacement("校正用の枠が設定されていません"); return; }
        // A headset gives a heading but cannot measure the distance to a physical door.
        // Offer a floor-level draft and keep crossing/angle calibration disabled until confirmed.
        Vector3 centre = headCamera.transform.localPosition + forward.normalized * 1.5f;
        centre.y = doorFrame.localPosition.y;
        doorFrame.SetLocalPositionAndRotation(centre, Quaternion.LookRotation(forward, Vector3.up));
        BeginStickAdjustment();
        ReportPlacement("正面1.5 mに仮の枠を表示しました。実物の閉じたドアに合わせてから確定してください");
    }

    public void ToggleStickAlignment(bool forceManual)
    {
        if (!initialized || IsDesktopMode || IsInsideMemory) return;
        if (!HeadTracked() || !PassthroughReady())
        { ReportPlacement("Questを装着し、実景と位置追跡が戻ってから右スティックを押し込んでください"); return; }
        if (!IsAdjustingDoor)
        {
            if (!EnsureAdjustmentGuide()) { ReportPlacement("校正用の枠が設定されていません"); return; }
            if (!forceManual && placementNeedsCheck && hasClosedMount)
            {
                if (!HasRecoveryPreview || !door.TryGetControllerMountPose(out Pose measured) || !MountMatches(stableMount, measured))
                {
                    ReportPlacement("ドアを閉じ、左コントローラーを見て黄色い確認枠を待ってください\n右トリガー＋右スティック押し込みで手動調整");
                    return;
                }
                // Commit the outline the operator actually saw. Take the new closed-door zero
                // from this same, still-matching sample in the current tracking coordinates.
                if (!TryConfirmPlacement("閉じたドアの手前に立ち、枠が合うのを見てもう一度押してください", recoveryFrame)) return;
                EndStickAdjustment();
                CalibrateAtClosedDoor(measured);
                ReportPlacement("閉じたドアに位置と角度を合わせました");
                return;
            }
            if (placementNeedsCheck && hasClosedMount && door.TryGetControllerMountPose(out Pose mount))
            {
                Pose candidate = FrameFromClosedMount(mount);
                doorFrame.SetLocalPositionAndRotation(candidate.position, candidate.rotation);
            }
            else if (!placementNeedsCheck && !previewPlaced && !DoorPositionCalibrated)
            {
                var forward = Vector3.ProjectOnPlane(headCamera.transform.localRotation * Vector3.forward, Vector3.up);
                if (forward.sqrMagnitude < .001f) { ReportPlacement("正面を見て右スティックを押し込んでください"); return; }
                var floor = Vector3.ProjectOnPlane(headCamera.transform.localPosition, Vector3.up);
                doorFrame.SetLocalPositionAndRotation(floor + forward.normalized * 1.5f, Quaternion.LookRotation(forward, Vector3.up));
            }
            BeginStickAdjustment();
            ReportPlacement("太い柱を蝶番に合わせてください。右スティックで移動、グリップを握って回転できます");
            return;
        }
        if (door.UsesQuestController && !door.HasFreshPose)
        { ReportPlacement(door.TrackingLabel + "の追跡を待ち、ドアを閉じてから確定してください"); return; }
        // Like the two B samples, the wearer's side defines the reality side of the frame.
        // Reversing both axes keeps the two posts and the physical hinge in place.
        if (HeadInDoorSpace().z > crossingMargin)
        {
            doorFrame.localRotation *= Quaternion.Euler(0f, 180f, 0f);
            hingeOnRight = !hingeOnRight;
            RefreshDoorGeometry();
        }
        if (!TryConfirmPlacement("実物ドアの手前に一歩下がり、右スティックを押し込んでください")) return;
        if (door.UsesGravityAxis && door.HasReliablePose) CalibrateAtClosedDoor();
        EndStickAdjustment();
        ReportPlacement(ClosedCalibrationMessage());
    }

    private void BeginStickAdjustment()
    {
        spatialTrial?.ManualAdjustment();
        EndStickAdjustment();
        previewPlaced = IsAdjustingDoor = true;
        placementNeedsCheck = DoorPositionCalibrated = hingeCaptured = DestinationAligned = false;
        ReturnToReality();
        RefreshDoorGeometry();
        adjustmentGuide.gameObject.SetActive(true);
        UpdateBasketGuide();
    }

    public void AdjustWithStick(Vector2 axis, bool grip, bool trigger, float deltaTime)
    {
        if (!IsAdjustingDoor || !HeadTracked() || !PassthroughReady()) return;
        const float deadZone = .18f;
        float magnitude = axis.magnitude;
        if (!DoorPoseMath.Finite(magnitude) || magnitude <= deadZone) return;
        // Preserve fine movement just outside the dead zone and limit large steps after a stalled frame.
        Vector2 movement = axis.normalized * Mathf.InverseLerp(deadZone, 1f, magnitude) * Mathf.Clamp(deltaTime, 0f, .05f);
        if (grip || trigger)
        {
            float side = hingeOnRight ? 1f : -1f;
            Vector3 hingeAtFloor = doorFrame.localPosition + doorFrame.localRotation * Vector3.right * (side * doorWidth * .5f);
            if (trigger)
            {
                doorWidth = Mathf.Clamp(doorWidth + movement.x * .45f, .4f, 2f);
                doorHeight = Mathf.Clamp(doorHeight + movement.y * .45f, 1f, 3f);
            }
            else
            {
                doorFrame.localRotation = Quaternion.AngleAxis(movement.x * 50f, Vector3.up) * doorFrame.localRotation;
                hingeAtFloor.y += movement.y * .45f;
            }
            doorFrame.localPosition = hingeAtFloor - doorFrame.localRotation * Vector3.right * (side * doorWidth * .5f);
            RefreshDoorGeometry();
        }
        else
        {
            var forward = Vector3.ProjectOnPlane(headCamera.transform.localRotation * Vector3.forward, Vector3.up);
            if (forward.sqrMagnitude < .001f) return;
            forward.Normalize();
            var right = Vector3.Cross(Vector3.up, forward);
            doorFrame.localPosition += (right * movement.x + forward * movement.y) * .65f;
        }
    }

    public void FlipAdjustmentHinge()
    {
        if (!IsAdjustingDoor) return;
        hingeOnRight = !hingeOnRight;
        RefreshDoorGeometry();
        ReportPlacement("蝶番側を入れ替えました。太い柱を実物の蝶番に合わせてください");
    }

    private void EndStickAdjustment()
    {
        IsAdjustingDoor = false;
        if (HasRecoveryPreview && adjustmentGuide)
        {
            TintRecoveryGuide(false);
            adjustmentGuide.SetLocalPositionAndRotation(returnMarker.localPosition, returnMarker.localRotation);
        }
        HasRecoveryPreview = false;
        if (adjustmentGuide != null) adjustmentGuide.gameObject.SetActive(false);
        if (basketGuide) basketGuide.gameObject.SetActive(false);
    }

    public void ConfirmDoorPlacement()
    {
        if (!initialized || !HeadTracked()) { ReportPlacement("Questの位置追跡を待ってから位置を記録してください"); return; }
        if (placementNeedsCheck || IsAdjustingDoor) { ToggleStickAlignment(); return; }
        if (TryConfirmPlacement("ドアから一歩離れて現実側に立ち、ドア位置をもう一度確定してください") &&
            door.UsesQuestController && door.IsValid && Mathf.Abs(door.AngleDegrees) <= 2f &&
            door.TryGetControllerMountPose(out Pose mount))
            RememberClosedMount(mount);
    }

    private bool TryConfirmPlacement(string retryMessage, Pose? proposedFrame = null)
    {
        Pose frame = proposedFrame ?? new Pose(doorFrame.localPosition, doorFrame.localRotation);
        if (DoorPoseMath.DoorLocalPoint(headCamera.transform.localPosition, frame.position, frame.rotation).z >= -crossingMargin)
        { if (retryMessage != null) ReportPlacement(retryMessage); return false; }
        if (proposedFrame.HasValue) doorFrame.SetLocalPositionAndRotation(frame.position, frame.rotation);
        placementNeedsCheck = hasClosedMount = false;
        DoorPositionCalibrated = previewPlaced = entryArmed = true; DestinationAligned = false; crossing.Reset();
        if (!door.UsesQuestController && !door.IsValid) door.RequireExplicitT265Zero();
        return true;
    }

    internal void InvalidateSpatialDoor()
    {
        RequestPlacementCheck();
        placementNeedsCheck = true;
    }

    internal bool ApplySpatialDoor(Pose frame, float width, float height, bool hingeRight, bool towardCity)
    {
        if (!initialized || IsDesktopMode || IsInsideMemory || IsAdjustingDoor || hingeCaptured || !placementNeedsCheck ||
            !HeadTracked() || !PassthroughReady())
            return false;
        if (!TryConfirmPlacement(null, frame)) return false;
        // Only the stationary frame is recovered. The door's measured angle and T265 zero are independent.
        doorWidth = width;
        doorHeight = height;
        hingeOnRight = hingeRight;
        opensTowardCity = towardCity;
        RefreshDoorGeometry();
        ReportPlacement("保存した固定枠の位置を確認しました。");
        return true;
    }

    private string ClosedCalibrationMessage() =>
        UsingT265Fallback ? "ドア枠を確定しました。T265の角度がなくても、実物のドアを開いて通れます" :
        door.UsesQuestController && !hasClosedMount ?
            "位置合わせ完了。復帰用の左位置を記録できませんでした。ドアを閉じ、左を見て右スティックで再度位置合わせしてください" :
            "位置合わせ完了。ドアを開いてみてください";

    private void ReportPlacement(string message)
    {
        placementMessage = message;
        feedbackUntil = Time.unscaledTime + 4f;
        SetStatus(message);
    }

    public void CaptureHinge()
    {
        if (IsAdjustingDoor) return;
        var device = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        if (!device.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) || !tracked ||
            !device.TryGetFeatureValue(CommonUsages.devicePosition, out hinge))
        { ReportPlacement("右コントローラーを追跡できません"); return; }
        spatialTrial?.ManualAdjustment();
        EndStickAdjustment();
        hingeCaptured = true; placementNeedsCheck = hasClosedMount = DoorPositionCalibrated = DestinationAligned = false; ReturnToReality();
        ReportPlacement("蝶番を記録しました。閉じたドアの反対側の端で、PCの「戸先側の位置を記録」を押してください");
    }

    public void CaptureLatch()
    {
        if (IsAdjustingDoor) return;
        var device = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        if (!hingeCaptured || !device.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) || !tracked ||
            !device.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 latch))
        { ReportPlacement("ヒンジの記録と右コントローラーの追跡を確認してください"); return; }
        if (door != null && door.UsesQuestController && !door.HasFreshPose)
        { ReportPlacement("左コントローラーが見える向きでドアを閉じ、PCの「戸先側の位置を記録」をもう一度押してください"); return; }
        Vector3 span = Vector3.ProjectOnPlane(latch - hinge, Vector3.up);
        if (span.magnitude < .4f || span.magnitude > 2f)
        { ReportPlacement("ドア幅を取得できません。閉じたドアの戸先で、PCの「戸先側の位置を記録」を押してください"); return; }
        Vector3 center = (hinge + latch) * .5f; center.y = 0; // Floor原点が実際の床であることが前提。
        Vector3 normal = Vector3.Cross(span.normalized, Vector3.up);
        Vector3 head = headCamera.transform.localPosition;
        if (Vector3.Dot(head - center, normal) > 0) normal = -normal;
        doorFrame.localPosition = center;
        doorFrame.localRotation = Quaternion.LookRotation(normal, Vector3.up);
        doorWidth = span.magnitude;
        hingeOnRight = (Quaternion.Inverse(doorFrame.localRotation) * (hinge - center)).x > 0;
        RefreshDoorGeometry();
        ConfirmDoorPlacement();
        if (DoorPositionCalibrated)
        {
            hingeCaptured = false;
            // Both samples are taken on the closed door. Also restore a lost sensor zero.
            if (door != null && door.UsesGravityAxis && door.HasFreshPose && (door.UsesQuestController || door.Confidence >= door.minimumConfidence))
                CalibrateAtClosedDoor();
            ReportPlacement(ClosedCalibrationMessage());
        }
    }

    private void RefreshDoorGeometry()
    {
        if (door != null && door.doorLeaf != null)
            door.doorLeaf.localPosition = new Vector3((hingeOnRight ? 1 : -1) * doorWidth * .5f, 0, 0);
        if (trackedLeafPanel != null)
        {
            trackedLeafPanel.localPosition = new Vector3((hingeOnRight ? -1 : 1) * doorWidth * .5f, doorHeight * .5f, 0);
            trackedLeafPanel.localScale = new Vector3(doorWidth, doorHeight, .025f);
        }
        SizeFramePosts(adjustmentGuide, true, doorWidth);
    }

    private void OnApplicationPause(bool value)
    {
        if (!value && paused) CheckSuspendedVisit();
        paused = value;
        PollVisitorPresence();
        if (value) RequestPlacementCheck();
    }
    private void OnDisable()
    {
        spatialTrial?.Dispose();
        spatialTrial = null;
        EndStickAdjustment();
        if (adjustmentGuide != null) Destroy(adjustmentGuide.gameObject);
        adjustmentGuide = null;
        if (basketGuide) Destroy(basketGuide.gameObject);
        basketGuide = null;
        if (!initialized) return;
        ReturnToReality();
        RestoreRoomGlobeAnchor();
        if (mover != null) { mover.OnSearchStarted -= SearchStarted; mover.OnMoveCompleted -= Arrived; mover.OnSearchFailed -= SearchFailed; }
        if (loadingScreen != null) loadingScreen.OnTransitionFinished -= SceneRevealed;
        if (door != null) door.CalibrationLost -= SensorLost;
        foreach (var subsystem in inputSubsystems) subsystem.trackingOriginUpdated -= OriginChanged;
        foreach (var subsystem in displaySubsystems) subsystem.displayFocusChanged -= DisplayFocusChanged;
        inputSubsystems.Clear();
        displaySubsystems.Clear();
        if (headCamera != null)
        {
            headCamera.cullingMask = previousMask; headCamera.clearFlags = previousClear;
            headCamera.backgroundColor = previousBackground; headCamera.allowHDR = previousHeadHDR;
        }
        if (headData != null) headData.renderPostProcessing = previousPost;
        if (passthrough != null) passthrough.enabled = previousPassthrough;
        if (cityCamera != null) { cityCamera.targetTexture = previousTexture; cityCamera.stereoTargetEye = previousStereo; }
        if (cityData != null) cityData.allowXRRendering = previousCityXR;
        if (desktopControl != null) { desktopControl.enableMovement = previousMovement; desktopControl.enableRotation = previousRotation; }
        if (preview != null) { preview.Release(); Destroy(preview); }
        initialized = false;
    }
}
