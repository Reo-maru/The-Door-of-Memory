using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using UnityEngine;
using UnityEngine.XR;

/// <summary>ドア板に固定したコントローラーまたはT265の姿勢から、蝶番まわりの角度を求める。</summary>
public sealed class T265DoorTracker : MonoBehaviour
{
    public enum DoorInput { T265, LeftQuestController }
    [Tooltip("ドア板に固定する機器。Play開始前に選択してください。")]
    public DoorInput trackingSource;
    private DoorInput activeSource;
    private bool sourceSelected;
    public bool UsesQuestController => (sourceSelected ? activeSource : trackingSource) == DoorInput.LeftQuestController;
    public bool UsesGravityAxis => UsesQuestController || useNativePose;
    public string TrackingLabel => UsesQuestController ? "Quest 左コントローラー" : "T265";

    [Serializable]
    public class PosePacket
    {
        public int version;
        public string session;
        public int sequence;
        public float qx, qy, qz, qw;
        public int confidence;
        public double sentUnixMs;
        public bool simulated;
    }

    [Range(1024, 65535)] public int port = 9010;
    [Range(.1f, 2)] public float timeoutSeconds = .5f;
    [Range(1, 3)] public int minimumConfidence = 2;
    [Tooltip("閉じた状態のセンサー座標でのヒンジ軸。開いた状態の校正で自動算出できます。")]
    public Vector3 sensorHingeAxis = Vector3.up;
    public Transform doorLeaf;
    [Tooltip("RealSense プラグインの姿勢を重力基準で読み、最初の安定姿勢を閉扉とする")]
    public bool useNativePose;
    public float virtualRotationSign = 1;
    [Tooltip("Editorでの人工UDPテスト専用。実機体験ではOFFにしてください。ビルドでは人工データを受け付けません。")]
    public bool allowSimulatedInput;
    public bool Calibrated { get; private set; }
    public bool AxisCalibrated { get; private set; }
    public bool HasFreshPose => hasPose && Time.realtimeSinceStartupAsDouble - receivedAt <= timeoutSeconds;
    public bool HasReliablePose => HasFreshPose && (UsesQuestController || Confidence >= minimumConfidence);
    public bool IsValid => HasReliablePose && Calibrated && AxisCalibrated;
    // A retained angle can be displayed, but cannot validate a crossing or a new calibration.
    public bool HoldingControllerAngle => UsesQuestController && Calibrated && AxisCalibrated && !HasFreshPose;
    public bool HasDisplayAngle => IsValid || HoldingControllerAngle;
    public bool ShowControllerStandby => HoldingControllerAngle && Time.realtimeSinceStartupAsDouble - receivedAt >= 1.0;
    public int Confidence { get; private set; }
    public int LatestSequence => sequence;
    public int ReceivePort { get; private set; }
    public float AngleDegrees { get; private set; }
    public string Status { get; private set; } = "T265未接続";
    public event Action CalibrationLost;

    private UdpClient socket;
    private string session;
    private int sequence = -1;
    private bool hasPose;
    private double receivedAt;
    private double lastSentUnixMs;
    private double lastReliableUnixMs;
    // A short confidence dip hides the leaf, but preserves the zero in the same native pose session.
    private float calibrationTimeout => UsesGravityAxis ? Mathf.Max(2f, timeoutSeconds) : timeoutSeconds;
    private Quaternion current, closed, leafClosed;
    private bool leafCaptured;
    private bool zeroFirstPose;
    private bool requireExplicitT265Zero;
    private InputDevice lastController;
    private bool haveControllerDevice, standbyReported;
    private string controllerSerial;

    private void OnEnable()
    {
        session = null; sequence = -1; lastReliableUnixMs = lastSentUnixMs = 0; hasPose = Calibrated = AxisCalibrated = false;
        if (!leafCaptured && doorLeaf != null) { leafClosed = doorLeaf.localRotation; leafCaptured = true; }
        activeSource = trackingSource;
        sourceSelected = true;
        zeroFirstPose = UsesGravityAxis && (UsesQuestController || !requireExplicitT265Zero);
        if (UsesQuestController)
        {
            haveControllerDevice = standbyReported = false;
            controllerSerial = null;
            Status = "ドアを閉じて左コントローラーの追跡を待ってください";
            return;
        }
        try
        {
            // The child bridge gets this receiver's endpoint. Manual UDP bridges retain their configured port.
            socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, useNativePose ? 0 : port));
            ReceivePort = ((IPEndPoint)socket.Client.LocalEndPoint).Port;
        }
        catch (Exception e) when (e is SocketException || e is ArgumentOutOfRangeException)
        { Status = "T265受信ポートを開けません：" + e.GetType().Name; }
    }

    private void Update()
    {
        if (UsesQuestController)
        {
            ReadLeftController();
            return;
        }
        try
        {
            // メインスレッドで非ブロッキング。大量受信でもフレームを占有しない。
            for (int i = 0; socket != null && socket.Available > 0 && i < 256; i++)
            {
                IPEndPoint peer = new IPEndPoint(IPAddress.Any, 0);
                byte[] bytes = socket.Receive(ref peer);
                if (IPAddress.IsLoopback(peer.Address) && bytes.Length <= 1024)
                    Accept(Encoding.UTF8.GetString(bytes));
            }
        }
        catch (SocketException) { Invalidate("T265通信エラー。閉じた状態で再校正してください"); }
        if (!HasFreshPose)
        {
            // 大きなフレーム停止の滞留分を処理中なら、古い姿勢は使わず校正だけを保持する。
            if (socket != null && socket.Available > 0) Status = "T265の最新データを待っています";
            else if (!hasPose || Time.realtimeSinceStartupAsDouble - receivedAt > calibrationTimeout)
                Invalidate("T265未接続／受信停止。接続後に閉じた状態で校正してください");
            else Status = "T265の最新姿勢を待っています";
            return;
        }
        ApplyTrackedRotation();
    }

    private void ReadLeftController()
    {
        var device = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
        if (!device.isValid && haveControllerDevice && lastController.isValid)
            device = lastController;
        bool isController = device.isValid && (device.characteristics & InputDeviceCharacteristics.Controller) != 0;
        bool replaced = false;
        if (isController && (!haveControllerDevice || !lastController.Equals(device)))
        {
            // Link can register the same hardware with a new handle after a disconnect.
            string serial = device.serialNumber;
            bool sameHardware = !string.IsNullOrWhiteSpace(serial) && serial != "0" &&
                !string.Equals(serial, "unknown", StringComparison.OrdinalIgnoreCase) && serial == controllerSerial;
            replaced = haveControllerDevice && !sameHardware;
            lastController = device;
            controllerSerial = serial;
            haveControllerDevice = true;
        }
        Quaternion rotation = Quaternion.identity;
        // Only orientation is needed for a door leaf. Positional tracking may drop separately.
        bool tracked = isController && device.TryGetFeatureValue(CommonUsages.trackingState, out InputTrackingState state) &&
            (state & InputTrackingState.Rotation) != 0 && device.TryGetFeatureValue(CommonUsages.deviceRotation, out rotation);
        UpdateControllerPose(tracked, replaced, rotation);
    }

    internal void UpdateControllerPose(bool tracked, bool deviceChanged, Quaternion rotation)
    {
        double now = Time.realtimeSinceStartupAsDouble;
        if (deviceChanged)
            InvalidateControllerMount();
        float norm = Quaternion.Dot(rotation, rotation);
        if (!tracked || !DoorPoseMath.Finite(norm) || norm < .5f || norm > 1.5f)
        {
            hasPose = false;
            Status = HoldingControllerAngle ? "左コントローラー待機中。角度を保持しています。追跡が戻ると自動で再開します" :
                "左コントローラーの回転追跡を待っています";
            if (ShowControllerStandby && !standbyReported)
            {
                standbyReported = true;
                Debug.Log("[MemoryDoor] 左コントローラーの回転入力が中断。閉扉の校正を保持します", this);
            }
            return;
        }
        if (standbyReported)
        {
            Debug.Log($"[MemoryDoor] 左コントローラーの回転入力が復帰（{now - receivedAt:F1}秒）。閉扉の校正を継続します", this);
            standbyReported = false;
        }
        current = rotation.normalized;
        receivedAt = now;
        hasPose = true;
        sequence++;
        if (zeroFirstPose) CalibrateClosed();
        if (!Calibrated)
        {
            Status = "ドアを閉じ、右スティックを押し込んで枠を合わせ直してください";
            return;
        }
        ApplyTrackedRotation();
    }

    internal bool TryGetControllerMountPose(out Pose pose)
    {
        pose = Pose.identity;
        if (!UsesQuestController || !HasFreshPose || !lastController.isValid ||
            !lastController.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) || !tracked ||
            !lastController.TryGetFeatureValue(CommonUsages.trackingState, out InputTrackingState state) ||
            (state & InputTrackingState.Position) == 0 ||
            !lastController.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 position) ||
            !DoorPoseMath.Finite(position.x) || !DoorPoseMath.Finite(position.y) || !DoorPoseMath.Finite(position.z))
            return false;
        pose = new Pose(position, current);
        return true;
    }

    private void InvalidateControllerMount()
    {
        if (!UsesQuestController) return;
        hasPose = false;
        standbyReported = false;
        zeroFirstPose = sequence < 0;
        Invalidate("左コントローラーが再接続されました。閉じたドアで位置と角度を確認してください");
    }

    private void ApplyTrackedRotation()
    {
        if (!IsValid) return;
        AngleDegrees = UsesGravityAxis ? DoorPoseMath.GravityTwistDegrees(closed, current)
            : DoorPoseMath.TwistDegrees(closed, current, sensorHingeAxis);
        if (doorLeaf != null)
            doorLeaf.localRotation = leafClosed * Quaternion.AngleAxis(AngleDegrees * virtualRotationSign, Vector3.up);
        Status = TrackingLabel + "追跡中：" + AngleDegrees.ToString("F1") + "°";
    }

    public static bool TryDecode(string json, out PosePacket packet, out Quaternion rotation)
    {
        packet = null; rotation = Quaternion.identity;
        try { packet = JsonUtility.FromJson<PosePacket>(json); }
        catch (ArgumentException) { return false; }
        return packet != null && packet.version == 1 && !string.IsNullOrEmpty(packet.session) &&
            packet.session.Length <= 64 && packet.sequence >= 0 && packet.confidence >= 0 && packet.confidence <= 3 &&
            packet.sentUnixMs > 0 && !double.IsNaN(packet.sentUnixMs) && !double.IsInfinity(packet.sentUnixMs) &&
            DoorPoseMath.TryUnityRotation(packet.qx, packet.qy, packet.qz, packet.qw, out rotation);
    }

    private void Accept(string json)
    {
        if (!TryDecode(json, out var packet, out var rotation)) return;
        if (packet.simulated && !(Application.isEditor && allowSimulatedInput)) return;
        double nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (packet.sentUnixMs > nowMs + 100) return;
        if (session != packet.session)
        {
            session = packet.session; sequence = -1; lastReliableUnixMs = lastSentUnixMs = 0;
            AxisCalibrated = false;
            Invalidate("T265接続。ドアを閉じて校正してください");
        }
        if (packet.sequence <= sequence) return;
        // 古いキューも送信間隔の確認には使う。Unityの描画停止をセンサー切断と混同しない。
        if (SourceHasGap(lastSentUnixMs, packet.sentUnixMs, calibrationTimeout))
            Invalidate("T265送信が途切れました。再校正が必要です");
        sequence = packet.sequence;
        lastSentUnixMs = packet.sentUnixMs;
        bool reliable = packet.confidence >= minimumConfidence;
        if (useNativePose && lastReliableUnixMs > 0 && packet.sentUnixMs - lastReliableUnixMs > calibrationTimeout * 1000)
            Invalidate("T265の追跡が途切れました。閉じたドアで再校正してください");
        if (!reliable && !useNativePose) Invalidate("T265追跡が不安定です。閉じた状態で再校正してください");
        if (reliable) lastReliableUnixMs = packet.sentUnixMs;
        // 古い姿勢自体を仮想ドアへ反映することはない。
        if (!PacketIsTimely(packet.sentUnixMs, nowMs, timeoutSeconds)) return;
        receivedAt = Time.realtimeSinceStartupAsDouble;
        current = rotation; hasPose = true; Confidence = packet.confidence;
        if (!reliable && useNativePose) Status = "T265受信中・追跡精度の回復待ち";
        if (reliable && useNativePose && !Calibrated && !zeroFirstPose)
            Status = "T265受信中。ドアを閉じて 0° を記録してください";
        if (zeroFirstPose && Confidence >= minimumConfidence)
        {
            CalibrateClosed();
            zeroFirstPose = false;
        }
    }

    public static bool SourceHasGap(double previousMs, double sentMs, float timeout) =>
        previousMs > 0 && (sentMs - previousMs > timeout * 1000 || sentMs < previousMs - 100);

    public static bool PacketIsTimely(double sentMs, double nowMs, float timeout)
    {
        double age = nowMs - sentMs;
        return sentMs > 0 && !double.IsNaN(age) && !double.IsInfinity(age) && age >= -100 && age <= timeout * 1000;
    }

    private void Invalidate(string reason)
    {
        bool wasCalibrated = Calibrated;
        Calibrated = false; Status = reason;
        if (wasCalibrated) CalibrationLost?.Invoke();
    }

    // After the fixed frame has been commissioned without a signal, or the T265 has
    // already been used, a newly arriving first sample may belong to an open door.
    internal void RequireExplicitT265Zero()
    {
        requireExplicitT265Zero = true;
        zeroFirstPose = false;
    }

    [ContextMenu("Calibrate Closed Door")]
    public void CalibrateClosed()
    {
        if (!HasReliablePose)
        { Status = TrackingLabel + "の姿勢を取得できません"; return; }
        closed = current; Calibrated = true; AngleDegrees = 0;
        if (UsesGravityAxis) AxisCalibrated = true;
        if (UsesQuestController) zeroFirstPose = false;
        else RequireExplicitT265Zero();
        Debug.Log($"[MemoryDoor] {TrackingLabel} closed zero captured: sample={sequence}.", this);
        if (doorLeaf != null) doorLeaf.localRotation = leafClosed;
        Status = AxisCalibrated ? "閉じた角度を校正しました" : "閉じた角度を記録。次に開いた状態でヒンジ軸を校正してください";
    }

    [ContextMenu("Calibrate Open Door Axis")]
    public void CalibrateOpenAxis()
    {
        if (UsesGravityAxis) return;
        if (!HasFreshPose || !Calibrated || Confidence < minimumConfidence) return;
        Quaternion relative = Quaternion.Inverse(closed) * current;
        if (relative.w < 0) relative = new Quaternion(-relative.x, -relative.y, -relative.z, -relative.w);
        relative.ToAngleAxis(out float angle, out Vector3 axis);
        if (angle < 20 || angle > 160 || !DoorPoseMath.Finite(axis.x))
        { Status = "ドアを20〜160°開いて軸を校正してください"; return; }
        sensorHingeAxis = axis.normalized;
        AxisCalibrated = true;
        Status = "ヒンジ軸を校正しました";
    }

    private void OnApplicationPause(bool paused)
    {
        // The USB bridge keeps sampling when Link loses focus. Session, timestamps and
        // confidence decide whether the native closed pose is still usable on resume.
        if (paused && UsesQuestController) hasPose = false;
        else if (paused && !useNativePose) Invalidate("一時停止。再校正してください");
    }
    private void OnDisable()
    {
        socket?.Close(); socket = null; ReceivePort = 0;
        Invalidate(TrackingLabel + "追跡停止"); hasPose = false; sourceSelected = false;
        if (leafCaptured && doorLeaf != null) doorLeaf.localRotation = leafClosed;
    }
}
