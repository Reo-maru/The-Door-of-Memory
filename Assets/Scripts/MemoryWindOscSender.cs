using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using UnityEngine;

/// <summary>景色とドアの状態から送風量を決め、OSCと展示用AF-3へ同じ要求値を渡す。</summary>
public sealed class MemoryWindOscSender : MonoBehaviour
{
    // OSC clients rely on the numeric values of the existing phases.
    public enum Phase { Idle, Loading, Exploring, Failed, Complete, Stopped, Ready }
    public PlaceSearchMover mover;
    public MemoryLoadingScreen loadingScreen;
    public MemoryGameManager gameManager;
    public MemoryTextInterpreter interpreter;
    [Tooltip("実物ドアの入退場を追跡します。")]
    public TrackedDoorPortal doorPortal;
    [Header("TouchDesigner OSC / IPv4")]
    public string destinationIp = "127.0.0.1";
    [Range(1024, 65535)] public int destinationPort = 9000;
    [Range(2, 30)] public float sendRate = 10;
    [Header("送風演出")]
    [InspectorName("再生中は一定風量"), Tooltip("待機中から帰還後までPCで指定した風量（初期値100%）で4台を運転します。")]
    public bool continuousFullWind;
    [Tooltip("ドアを通過した直後は最大風量。その後は気球の地上高に比例して送風します。")]
    public bool useBalloonAltitudeWind;
    [Min(0.1f), Tooltip("ドア通過時に最大風量を送る秒数。先に気球が入場時より0.5m上がると、高度に応じた風量に切り替わります。")]
    public float entryGustSeconds = 15f;
    [Tooltip("景色の生成完了から初回入場まで最大風量。街の中では目的地の現在風速を使います。")]
    public bool useDestinationWeather;
    [Min(0.1f), Tooltip("街の中で風量100%に対応する地上10mの風速（m/s）")]
    public float fullWindMetersPerSecond = 10f;
    [Tooltip("PC体験・実物ドア体験でAF-3を制御します。ENTTECをつないだWindows PCの設定で、同じ風量を送るDMXアドレスを選べます。")]
    public bool driveAf3;
    public bool stopWhenUnfocused = true;
    [Header("思い出の文章を使う演出（目的地の天気を使用しない場合）")]
    [Range(0, 1)] public float explorationStrength = 0.15f;
    [Range(0, 1)] public float maximumStrength = 0.3f;
    public bool interpretMemory = true;
    public bool UsesDestinationWeather => !continuousFullWind && !useBalloonAltitudeWind && useDestinationWeather;
    public Phase CurrentPhase { get; private set; }
    public float LastSentStrength { get; private set; }
    private const string OperatorPercentKey = "MemoryDoor.Exhibition.WindPercent";
    public static int SavedOperatorPercent => Mathf.Clamp(PlayerPrefs.GetInt(OperatorPercentKey, 100), 0, 100);
    public float OperatorLevel { get; private set; } = 1f;
    public string LastTransportError { get; private set; }
    public bool EmergencyStopped { get; private set; }
    public string OutputInhibitReason =>
        EmergencyStopped ? "緊急停止中" :
        paused ? "アプリ一時停止中" :
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPaused ? "Unityの再生を一時停止中" :
#endif
        stopWhenUnfocused && !WindFocused ? "Unityが非アクティブ" :
        OperatorLevel <= 0f ? "PCの風量設定が0%" : null;
    public string WindReason { get; private set; }
    public float MemoryStrength { get; private set; }
    public string WeatherStatus => weather.Status;
    public string DmxStatus
    {
        get
        {
            if (!driveAf3) return "AF-3出力が無効";
            if (doorPortal == null) return "ドア制御が未接続";
            if (doorPortal.desktopSimulation) return "実機出力なし（シミュレーション）";
            if (!hardwareSession) return "実機出力なし（テストまたは未再生）";
            if (connection == null || !connection.Remote) return dmx != null ? dmx.Status : "USB送風ブリッジ待機";
            if (!connection.HasRemoteEndpoint) return connection.Problem ?? "受信PCのIPv4設定待ち（送風停止）";
            if (LastTransportError != null) return "OSC送信失敗 " + connection.Host + ":" + connection.Port + " " + LastTransportError;
            return "OSC送信先 " + connection.Host + ":" + connection.Port + "（受信状態は受信PCで確認）";
        }
    }
    public const string Address = "/memory/wind/v1";

    private UdpClient client;
    private readonly DestinationWindWeather weather = new DestinationWindWeather();
    private MemoryWindDmxBridge dmx;
    private MemoryFanConnection connection;
    private bool hardwareSession;
    private string session;
    private int sequence;
    private bool arrived;
    private bool paused;
    private bool focused = true;
    private bool saveLevelPending;
    private double saveLevelAfter;
#if UNITY_EDITOR
    private bool operatorWindowFocused;
    public void SetOperatorWindowFocus(bool value)
    {
        if (operatorWindowFocused == value) return;
        operatorWindowFocused = value;
        if (isActiveAndEnabled && !WindFocused && stopWhenUnfocused) Send(true);
    }
    private bool WindFocused => UnityEditorInternal.InternalEditorUtility.isApplicationActive && (focused || operatorWindowFocused);
#else
    private bool WindFocused => focused;
#endif
    private double entryGustUntil = -1;
    private float entryAltitude;
    private double nextSend;
    private double retryAfter;

    private void OnEnable()
    {
        session = Guid.NewGuid().ToString("N");
        sequence = 0;
        arrived = paused = EmergencyStopped = false;
        OperatorLevel = SavedOperatorPercent / 100f;
        focused = Application.isFocused;
        CurrentPhase = Phase.Idle;
        entryGustUntil = -1;
        nextSend = retryAfter = 0;
        connection = driveAf3 ? MemoryFanConnection.Load() : null;
        hardwareSession = Application.isPlaying && !Application.isBatchMode && doorPortal != null &&
            !doorPortal.desktopSimulation &&
            Environment.GetEnvironmentVariable("MEMORYDOOR_DISABLE_DMX") != "1";
        if (driveAf3 && hardwareSession && !connection.Remote)
            dmx = new MemoryWindDmxBridge();
        MemoryStrength = explorationStrength;
        WindReason = "入力待ち";
        if (mover != null)
        {
            mover.OnSearchStarted += SearchStarted;
            mover.OnMoveCompleted += Arrived;
            mover.OnSearchFailed += Failed;
        }
        if (loadingScreen != null) loadingScreen.OnTransitionFinished += Revealed;
        // A zero identifies a new sender session to deployed OSC receivers after a quick Play restart.
        Send(true);
        if (continuousFullWind) Send();
    }

    private void SearchStarted(string _)
    {
        arrived = false;
        entryGustUntil = -1;
        CurrentPhase = Phase.Loading;
        if (continuousFullWind || useBalloonAltitudeWind || useDestinationWeather)
        {
            WindReason = "生成中";
            weather.Clear();
            Send(!continuousFullWind);
            return;
        }
        string reason = "固定風量";
        MemoryStrength = interpretMemory && interpreter != null
            ? MemoryWindRules.Evaluate(interpreter.memoryInput != null ? interpreter.memoryInput.text : "",
                interpreter.moodController != null ? interpreter.moodController.moodStyle : MemoryMoodController.MoodStyle.Nostalgic,
                explorationStrength, out reason)
            : explorationStrength;
        WindReason = reason;
        Debug.Log($"[MemoryWind] 記憶の風: {WindReason} / 要求={MemoryStrength:F2} / 上限={maximumStrength:F2}", this);
        Send(true);
    }
    private void Arrived() { arrived = true; }
    private void Failed(string _)
    {
        arrived = false;
        entryGustUntil = -1;
        WindReason = "生成失敗";
        weather.Clear();
        CurrentPhase = Phase.Failed;
        Send(!continuousFullWind);
    }
    private void Revealed()
    {
        // エラー終了も同じイベントを出すため、幕と到着状態を両方確認。
        if (CurrentPhase == Phase.Loading && arrived && loadingScreen != null && !loadingScreen.IsCovered && loadingScreen.IsReady)
            CurrentPhase = useBalloonAltitudeWind || useDestinationWeather ? Phase.Ready : Phase.Exploring;
        Send();
    }

    private void Update()
    {
        if (saveLevelPending && Time.realtimeSinceStartupAsDouble >= saveLevelAfter) FlushOperatorLevel();
        if (!continuousFullWind && gameManager != null && gameManager.IsComplete && CurrentPhase != Phase.Complete)
        {
            CurrentPhase = Phase.Complete;
            weather.Clear();
            Send(true);
        }
        if (Time.realtimeSinceStartupAsDouble < nextSend) return;
        nextSend = Time.realtimeSinceStartupAsDouble + 1.0 / Mathf.Clamp(sendRate, 2, 30);
        Send();
    }

    [ContextMenu("Stop Wind (latched)")]
    public void StopWind() { EmergencyStopped = true; Send(true); }

    [ContextMenu("Reset Wind Stop")]
    public void ResetWindStop() { EmergencyStopped = false; Send(); }

    public static void PresetOperatorPercent(int percent)
    {
        PlayerPrefs.SetInt(OperatorPercentKey, Mathf.Clamp(percent, 0, 100));
        PlayerPrefs.Save();
    }

    public void SetOperatorLevel(float level)
    {
        if (float.IsNaN(level) || float.IsInfinity(level)) return;
        int percent = Mathf.RoundToInt(Mathf.Clamp01(level) * 100f);
        float next = percent / 100f;
        if (OperatorLevel == next) return;
        OperatorLevel = next;
        PlayerPrefs.SetInt(OperatorPercentKey, percent);
        saveLevelPending = true;
        saveLevelAfter = Time.realtimeSinceStartupAsDouble + 0.6;
        if (isActiveAndEnabled && Application.isPlaying) Send();
    }

    private void FlushOperatorLevel()
    {
        if (!saveLevelPending) return;
        PlayerPrefs.Save();
        saveLevelPending = false;
    }

    public void RefreshDoorState()
    {
        if (!isActiveAndEnabled) return;
        if (!continuousFullWind && useBalloonAltitudeWind)
        {
            if (doorPortal == null || !doorPortal.IsInsideMemory)
                entryGustUntil = -1;
            else if (entryGustUntil < 0)
            {
                entryAltitude = doorPortal.BalloonRide != null ? doorPortal.BalloonRide.Altitude : 0f;
                entryGustUntil = Time.realtimeSinceStartupAsDouble + Mathf.Max(0.1f, entryGustSeconds);
            }
        }
        Send();
    }

    private void OnApplicationFocus(bool value) { focused = value; if (!WindFocused && stopWhenUnfocused) Send(true); }
    private void OnApplicationPause(bool value) { paused = value; if (value) Send(true); }
    private void OnApplicationQuit() { EmergencyStopped = true; Send(true); }

    private float BalloonStrength()
    {
        if (CurrentPhase == Phase.Failed || doorPortal == null || !doorPortal.isActiveAndEnabled ||
            !doorPortal.CityReady || !loadingScreen.IsReady) return 0;
        if (!doorPortal.IsInsideMemory)
        {
            CurrentPhase = doorPortal.HasVisitedMemory ? Phase.Idle : Phase.Ready;
            WindReason = "入場待ち";
            return 0;
        }
        CurrentPhase = Phase.Exploring;
        var ride = doorPortal.BalloonRide;
        if (entryGustUntil > 0)
        {
            bool climbed = ride != null && ride.IsBoarded && ride.Altitude >= entryAltitude + 0.5f;
            if (!climbed && Time.realtimeSinceStartupAsDouble < entryGustUntil)
            {
                WindReason = "ドア通過";
                return 1f;
            }
            // Keep the visit marked after the gust ends, including when the balloon descends.
            entryGustUntil = 0;
        }
        WindReason = "気球の地上高";
        return ride != null && ride.isActiveAndEnabled && ride.IsBoarded && ride.maxAltitude > 0f
            ? Mathf.Clamp01(ride.Altitude / ride.maxAltitude) : 0f;
    }

    private float DestinationStrength()
    {
        if (doorPortal == null || !doorPortal.isActiveAndEnabled) return 0;
        if (!doorPortal.IsInsideMemory && CurrentPhase == Phase.Exploring)
        {
            CurrentPhase = Phase.Idle;
            weather.Clear();
        }
        if (!doorPortal.CityReady || !loadingScreen.IsReady) return 0;
        if (!doorPortal.IsInsideMemory)
        {
            // The ready prompt and the PC entry button use CityReady. Returning from
            // a visit leaves the city available for re-entry, but ends the full wind.
            if (doorPortal.HasVisitedMemory) return 0;
            CurrentPhase = Phase.Ready;
            return doorPortal.IsDesktopMode || doorPortal.CanConverse ? 1f : 0f;
        }
        CurrentPhase = Phase.Exploring;
        if (mover == null || !mover.TryGetDestinationCoordinates(out double lat, out double lon)) return 0;
        weather.Update(lat, lon);
        return weather.HasWind ? Mathf.Clamp01(weather.MetersPerSecond / Mathf.Max(.1f, fullWindMetersPerSecond)) : 0f;
    }

    private void Send(bool forceStop = false)
    {
        float requested = 0;
        if (!forceStop && continuousFullWind && CurrentPhase != Phase.Stopped)
        {
            // Deployed OSC receivers enable the motor only in the Ready and Exploring wind phases.
            CurrentPhase = doorPortal != null && doorPortal.IsInsideMemory ? Phase.Exploring : Phase.Ready;
            WindReason = OperatorLevel >= 1f ? "常時最大風量" : "PCで設定した一定風量";
            requested = 1f;
        }
        else if (!forceStop && CurrentPhase != Phase.Stopped && CurrentPhase != Phase.Complete &&
            (gameManager == null || !gameManager.IsComplete) && loadingScreen != null && !loadingScreen.IsCovered)
        {
            if (useBalloonAltitudeWind) requested = BalloonStrength();
            else if (UsesDestinationWeather) requested = DestinationStrength();
            else if (CurrentPhase == Phase.Exploring && (doorPortal == null || (doorPortal.isActiveAndEnabled && doorPortal.IsInsideMemory)))
                requested = Mathf.Min(MemoryStrength, maximumStrength);
        }
        float strength = OutputInhibitReason == null &&
            !float.IsNaN(requested) && !float.IsInfinity(requested) ? Mathf.Clamp01(requested) * OperatorLevel : 0f;
        bool active = strength > 0;
        LastSentStrength = strength;
        dmx?.Send(strength);
        bool remote = connection != null && connection.Remote;
        if (remote && (!connection.HasRemoteEndpoint || !hardwareSession)) return;
        if (Time.realtimeSinceStartupAsDouble < retryAfter) return;
        try
        {
            if (client == null)
            {
                string host = remote ? connection.Host : destinationIp;
                int port = remote ? connection.Port : destinationPort;
                if (!IPAddress.TryParse(host, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork ||
                    port < 1024 || port > 65535)
                    throw new ArgumentException("送信先はIPv4アドレスと1024〜65535のポートで指定してください。");
                client = new UdpClient(AddressFamily.InterNetwork);
                client.Connect(ip, port);
            }
            var data = Encode(session, sequence++, (int)CurrentPhase, active, strength);
            client.Send(data, data.Length);
            LastTransportError = null;
        }
        catch (Exception e) when (e is SocketException || e is ArgumentException || e is ObjectDisposedException)
        {
            LastTransportError = e.GetType().Name;
            Debug.LogWarning("[MemoryWind] OSC送信先を確認してください。街の体験は継続します。 " + LastTransportError, this);
            client?.Close();
            client = null;
            retryAfter = Time.realtimeSinceStartupAsDouble + 3;
        }
    }

    // OSC 1.0: 4バイト境界の文字列、ネットワークバイト順のint32/float32。
    public static byte[] Encode(string session, int sequence, int phase, bool active, float strength)
    {
        using (var stream = new MemoryStream())
        {
            WriteString(stream, Address);
            WriteString(stream, ",siiif");
            WriteString(stream, session);
            WriteNumber(stream, BitConverter.GetBytes(sequence));
            WriteNumber(stream, BitConverter.GetBytes(phase));
            WriteNumber(stream, BitConverter.GetBytes(active ? 1 : 0));
            WriteNumber(stream, BitConverter.GetBytes(strength));
            return stream.ToArray();
        }
    }
    private static void WriteString(Stream stream, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        stream.Write(bytes, 0, bytes.Length);
        stream.WriteByte(0);
        while (stream.Position % 4 != 0) stream.WriteByte(0);
    }
    private static void WriteNumber(Stream stream, byte[] bytes)
    {
        if (BitConverter.IsLittleEndian) Array.Reverse(bytes);
        stream.Write(bytes, 0, bytes.Length);
    }

    private void OnDisable()
    {
        FlushOperatorLevel();
#if UNITY_EDITOR
        operatorWindowFocused = false;
#endif
        if (mover != null)
        {
            mover.OnSearchStarted -= SearchStarted;
            mover.OnMoveCompleted -= Arrived;
            mover.OnSearchFailed -= Failed;
        }
        if (loadingScreen != null) loadingScreen.OnTransitionFinished -= Revealed;
        CurrentPhase = Phase.Stopped;
        // UDPは到達保証がない。停止パケットに加え受信側のタイムアウトも必須。
        Send(true);
        weather.Clear();
        dmx?.Dispose();
        dmx = null;
        client?.Close();
        client = null;
    }
}
