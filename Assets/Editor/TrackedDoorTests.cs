using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;

/// <summary>実機・ネット接続・Scene変更を伴わないドア判定の回帰検証。</summary>
public static class TrackedDoorTests
{
    private static int assertions;
    [MenuItem("Tools/Memory Demo/Door/Run Door Logic Tests")]
    public static void Run()
    {
        assertions = 0;
        var detector = new DoorCrossingDetector();
        Check(Walk(detector, 0, true, 0, -.3f, -.1f, .05f, .2f) == 1, "normal enter");
        Check(Walk(detector, 0, true, 3, .3f, .1f, -.05f, -.2f) == -1, "normal return");
        Check(Walk(new DoorCrossingDetector(), 0, false, 0, -.3f, -.1f, .05f, .2f) == 0, "closed door");
        Check(Walk(new DoorCrossingDetector(), .8f, true, 0, -.3f, -.1f, .05f, .2f) == 0, "outside width");
        detector = new DoorCrossingDetector();
        Check(Walk(detector, 0, true, 0, -.3f, -.05f, .04f, -.03f, .02f, -.15f) == 0, "head sway");
        detector = new DoorCrossingDetector();
        Sample(detector, 0, -.3f, true, 0);
        Check(Sample(detector, 0, .3f, true, .1) == 0, "tracking jump ignored");
        detector = new DoorCrossingDetector();
        Sample(detector, 0, -.3f, true, 0);
        Check(Sample(detector, 0, .3f, true, .3) == 1, "walk across during short frame hitch");
        detector = new DoorCrossingDetector();
        Sample(detector, 0, -.3f, true, 0);
        Sample(detector, 0, -.1f, true, .1);
        Sample(detector, 0, .05f, true, .2);
        Check(Sample(detector, 0, .2f, false, .3) == 0, "door closed during crossing");
        detector = new DoorCrossingDetector();
        Walk(detector, 0, true, 0, -.3f, -.1f, .05f, .2f);
        Check(Walk(detector, 0, true, .4, .1f, -.05f, -.2f) == 0, "cooldown");
        detector.Reset();
        Check(Sample(detector, 0, -.2f, true, 5) == 0, "reconnect establishes baseline");
        Check(Sample(detector, 0, float.NaN, true, 6) == 0, "invalid head position");
        var retry = new DoorCrossingDetector();
        int Approach(float z, double time) =>
            retry.Sample(new Vector3(0, 1.65f, z), true, time, .45f, 2.1f, expectedDirection: 1);
        Approach(.21f, 0);
        Approach(.04f, .1);
        Check(Approach(-.16f, .2) == 0, "return to reality side after a missed entry does not count as an exit");
        Approach(-.04f, .3);
        Check(Approach(.16f, .4) == 1, "correct next entrance is immediately available");
        var closed = Quaternion.Euler(30, 40, 20);
        Check(Mathf.Abs(DoorPoseMath.TwistDegrees(closed, closed * Quaternion.AngleAxis(70, Vector3.up), Vector3.up) - 70) < .01f,
            "mount rotation cancels");
        Check(Mathf.Abs(DoorPoseMath.TwistDegrees(closed, closed * Quaternion.AngleAxis(-80, Vector3.up), Vector3.up) + 80) < .01f,
            "opposite hinge direction");
        Quaternion q = closed * Quaternion.AngleAxis(70, Vector3.up);
        Check(Mathf.Abs(DoorPoseMath.TwistDegrees(closed, new Quaternion(-q.x, -q.y, -q.z, -q.w), Vector3.up) - 70) < .01f,
            "quaternion sign equivalence");
        Check(DoorPoseMath.TryUnityRotation(0, -.5f, 0, .8660254f, out var converted) &&
            Quaternion.Angle(converted, Quaternion.Euler(0, 60, 0)) < .1f, "right-left handed conversion");
        Check(!DoorPoseMath.TryUnityRotation(0, 0, 0, 0, out _), "zero quaternion rejected");
        Vector3 local = DoorPoseMath.DoorLocalPoint(new Vector3(1, 1.65f, 1), new Vector3(1, 0, 1.5f), Quaternion.identity);
        Check((local - new Vector3(0, 1.65f, -.5f)).sqrMagnitude < .00001f, "tracking-local frame calculation");
        Check(T265DoorTracker.PacketIsTimely(9900, 10000, .5f), "fresh packet time");
        Check(!T265DoorTracker.PacketIsTimely(9000, 10000, .5f), "queued old packet rejected");
        Check(!T265DoorTracker.PacketIsTimely(11000, 10000, .5f), "future packet rejected");
        Check(!T265DoorTracker.PacketIsTimely(double.NaN, 10000, .5f), "invalid timestamp rejected");
        Check(!T265DoorTracker.TryDecode("{}", out _, out _), "missing packet fields");
        Check(!T265DoorTracker.TryDecode("broken", out _, out _), "malformed packet");
        Check(T265DoorTracker.TryDecode("{\"version\":1,\"session\":\"test\",\"sequence\":1,\"qx\":0,\"qy\":0,\"qz\":0,\"qw\":1,\"confidence\":3,\"sentUnixMs\":10000}", out _, out _), "bridge packet");
        TestQueuedPoses();
        Debug.Log("[TrackedDoorTests] PASS: " + assertions + " assertions. No device or scene modification.");
    }

    private static void TestQueuedPoses()
    {
        var go = new GameObject("Door packet regression (temporary)") { hideFlags = HideFlags.HideAndDontSave };
        go.SetActive(false); // UDPポートを開かずに、受信後の実際の処理を検証する。
        try
        {
            var tracker = go.AddComponent<T265DoorTracker>();
            MethodInfo accept = typeof(T265DoorTracker).GetMethod("Accept", BindingFlags.Instance | BindingFlags.NonPublic);
            int seq = 0;
            Action<double, int, float> receive = (sent, confidence, y) =>
            {
                var packet = new T265DoorTracker.PosePacket { version = 1, session = "test", sequence = seq++,
                    qy = y, qw = Mathf.Sqrt(1 - y * y), confidence = confidence, sentUnixMs = sent };
                accept.Invoke(tracker, new object[] { JsonUtility.ToJson(packet) });
            };
            double now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            receive(now, 3, 0); tracker.CalibrateClosed();
            receive(now, 3, -.5f); tracker.CalibrateOpenAxis();
            Check(tracker.IsValid, "two-point pose calibration");
            // Unityが1秒止まり、同じ送信元の連続したパケットが溜まった状況を再現。
            typeof(T265DoorTracker).GetField("receivedAt", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(tracker, Time.realtimeSinceStartupAsDouble - 1);
            typeof(T265DoorTracker).GetField("lastSentUnixMs", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(tracker, now - 1000);
            for (int i = 1; i <= 60; i++) receive(now - 1000 + i * (1000.0 / 60), 3, -.5f);
            Check(tracker.IsValid, "continuous source survives Unity frame stall");
            typeof(T265DoorTracker).GetField("lastSentUnixMs", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(tracker, now - 1000);
            receive(now, 3, -.5f);
            Check(!tracker.Calibrated, "real source gap invalidates calibration");
            tracker.CalibrateClosed();
            receive(now, 1, -.5f);
            Check(!tracker.Calibrated, "confidence loss invalidates calibration");
        }
        finally { UnityEngine.Object.DestroyImmediate(go); }
    }
    private static int Walk(DoorCrossingDetector d, float x, bool open, double time, params float[] z)
    {
        int result = 0;
        foreach (float depth in z) { result += Sample(d, x, depth, open, time); time += .1; }
        return result;
    }
    private static int Sample(DoorCrossingDetector d, float x, float z, bool open, double time) =>
        d.Sample(new Vector3(x, 1.65f, z), open, time, .45f, 2.1f);
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("Door regression failed: " + name);
        assertions++;
    }
}
