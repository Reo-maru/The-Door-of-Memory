using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Net;
using System.Net.Sockets;
using System.Text;
using CesiumForUnity;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

public static class DoorPortalTests
{
    private static readonly List<string> checks = new List<string>();
    private static void Check(bool ok, string name)
    { if (!ok) throw new Exception("DoorPortal: " + name); checks.Add(name); }
    private static void Field(object obj, string name, object value) => obj.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(obj, value);
    private static void Property(object obj, string name, object value) => obj.GetType().GetProperty(name).SetValue(obj, value);
    private static void Call(object obj, string name, params object[] args) => obj.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(obj, args);

    [MenuItem("Tools/Memory Demo/Door/Run Opening Portal Tests And Preview")]
    public static void Run()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) throw new Exception("Playを終了してください。");
        checks.Clear();
        DoorPortalBuilder.Validate();
        WaitingRoomOriginShift();
        DesktopExperienceTests.Admission();
        Vector3 eye = new Vector3(0, 1.65f, -1);
        Check(!DoorPortalGeometry.ShowsCity(eye, Vector3.forward, .9f, 2.1f, false, 0), "closed leaf hides city");
        Check(DoorPortalGeometry.ShowsCity(eye, Vector3.forward, .9f, 2.1f, false, -90), "open leaf reveals city through doorway");
        Check(!DoorPortalGeometry.ShowsCity(eye, new Vector3(2, 0, 1), .9f, 2.1f, false, -90), "real wall stays passthrough");
        Check(!DoorPortalGeometry.ShowsCity(new Vector3(0, 1.65f, 1), Vector3.back, .9f, 2.1f, false, -90), "inside sees real return doorway");
        Check(DoorPortalGeometry.ShowsCity(new Vector3(0, 1.65f, 1), Vector3.forward, .9f, 2.1f, false, -90), "inside sees city ahead");
        Check(DoorPortalGeometry.ShowsCity(eye, Vector3.forward, .9f, 2.1f, true, 90), "right hinge opens correctly");
        Check(DoorPortalGeometry.ShowsCity(eye, Vector3.forward, .9f, 2.1f, false, 90), "inward swing opens correctly");
        TestUdpReceiver();
        TestRenderingAndAdmission();
        Directory.CreateDirectory("ArtSource/DoorPortal");
        File.WriteAllText("ArtSource/DoorPortal/Verification.txt", "PASS\n" + DateTime.Now.ToString("s") + "\n" + string.Join("\n", checks) +
            "\nPlus PC admission, navigator and door regression tests.\nSynthetic camera rendering only. Quest stereo / passthrough and physical T265 not tested.\n");
        Debug.Log("[DoorPortalTests] PASS: " + checks.Count + " checks + existing regressions. Preview images: ArtSource/DoorPortal. No physical device test.");
    }

    public static void WaitingRoomOriginShift()
    {
        var root = new GameObject("Waiting room origin test") { hideFlags = HideFlags.HideAndDontSave };
        try
        {
            var globe = root.AddComponent<CesiumGeoreference>();
            globe.Initialize();
            globe.SetOriginLongitudeLatitudeHeight(139.767, 35.681, 10);
            Transform Child(string name, Transform parent, Vector3 position)
            {
                var child = new GameObject(name).transform;
                child.SetParent(parent, false);
                child.localPosition = position;
                return child;
            }
            var portal = root.AddComponent<TrackedDoorPortal>();
            portal.xrOrigin = Child("XR Origin", root.transform, new Vector3(-43, 2, 29));
            var anchor = portal.xrOrigin.gameObject.AddComponent<CesiumGlobeAnchor>();
            portal.trackingSpace = Child("Camera Offset", portal.xrOrigin, Vector3.up * .13f);
            portal.headCamera = Child("Head", portal.trackingSpace, new Vector3(.3f, 1.67f, .4f)).gameObject.AddComponent<Camera>();
            portal.doorFrame = Child("Calibrated frame", portal.trackingSpace, new Vector3(.55f, 0, 1.8f));
            portal.doorFrame.localRotation = Quaternion.Euler(0, 23, 0);
            portal.cityCamera = Child("Destination", root.transform, new Vector3(1, 3, 2)).gameObject.AddComponent<Camera>();
            portal.cityCamera.transform.localRotation = Quaternion.Euler(0, 74, 0);
            portal.mover = root.AddComponent<PlaceSearchMover>();
            var localFrame = new Pose(portal.doorFrame.localPosition, portal.doorFrame.localRotation);
            var localHead = portal.headCamera.transform.localPosition;
            var visibleFrameOffset = portal.headCamera.transform.InverseTransformPoint(portal.doorFrame.position);
            var headTransform = portal.headCamera.transform;
            var savedHeadRotation = headTransform.localRotation;
            headTransform.SetLocalPositionAndRotation(localHead + Vector3.right * 1.3f, Quaternion.Euler(30, 145, -15));
            Check(!portal.WaitingViewLosesPrecision, "turning and moving the head in a room preserves precision");
            headTransform.SetLocalPositionAndRotation(localHead, savedHeadRotation);
            var roomPosition = portal.xrOrigin.localPosition;
            portal.xrOrigin.localPosition += Vector3.up * 1550000f;
            Check(portal.WaitingViewLosesPrecision, "large world coordinates are detected even perpendicular to the eyes");
            portal.xrOrigin.localPosition = roomPosition;
            Field(portal, "initialized", true);
            Property(portal, "DoorPositionCalibrated", true);
            void CheckWaiting(string stage)
            {
                var head = portal.headCamera.transform;
                float eyeSeparation = Vector3.Distance(head.TransformPoint(Vector3.left * .032f), head.TransformPoint(Vector3.right * .032f));
                Debug.Log($"[WaitingRoomOrigin] {stage} rootMagnitude={portal.xrOrigin.position.magnitude:F3}m IPD={eyeSeparation:F4}m");
                Check(portal.xrOrigin.position.magnitude < 100 && Mathf.Abs(eyeSeparation - .064f) < .0001f, stage + " preserves room-scale precision");
                Check(!portal.WaitingViewLosesPrecision, stage + " keeps the precision warning off");
                Check(!portal.CanShowPortal && portal.DoorPositionCalibrated && portal.doorFrame.localPosition == localFrame.position &&
                    portal.doorFrame.localRotation == localFrame.rotation && head.localPosition == localHead, stage + " preserves calibrated door and head");
                Check(Vector3.Distance(head.InverseTransformPoint(portal.doorFrame.position), visibleFrameOffset) < .0001f,
                    stage + " preserves the door's position relative to the visitor");
            }
            Call(portal, "SearchStarted", "那覇市");
            globe.SetOriginLongitudeLatitudeHeight(127.681, 26.212, 6);
            CheckWaiting("Tokyo to Naha");
            Call(portal, "SearchFailed", "interrupted");
            CheckWaiting("after failed search");
            Call(portal, "SearchStarted", "札幌市");
            globe.SetOriginLongitudeLatitudeHeight(141.355, 43.062, 20);
            CheckWaiting("Naha to Sapporo");
            Call(portal, "AlignDestinationToDoor");
            var floor = portal.cityCamera.transform.position - Vector3.up * (float)Math.Max(.5, portal.mover.heightOffset);
            Check(anchor.enabled && portal.DestinationAligned && Vector3.Distance(portal.doorFrame.position, floor) < .001f &&
                Quaternion.Angle(portal.doorFrame.rotation, portal.cityCamera.transform.rotation) < .05f, "completed destination restores anchored portal at the correct position and yaw");
            var anchoredLocation = anchor.positionGlobeFixed;
            globe.SetOriginLongitudeLatitudeHeight(141.356, 43.062, 20);
            Check(Unity.Mathematics.math.distance(anchoredLocation, anchor.positionGlobeFixed) < .001, "aligned portal stays at its geographic location");
            portal.ReturnToReality();
            Call(portal, "SearchStarted", "東京都");
            globe.SetOriginLongitudeLatitudeHeight(139.767, 35.681, 10);
            CheckWaiting("return and repeat search");
            var parkedLocation = anchor.localToGlobeFixedMatrix;
            Call(portal, "OnDisable");
            Check(anchor.enabled && Unity.Mathematics.math.distance(parkedLocation.c3.xyz, anchor.positionGlobeFixed) < .001,
                "disabling portal restores the original geographic anchor");
            Debug.Log("[WaitingRoomOrigin] PASS");
        }
        finally { Object.DestroyImmediate(root); }
    }

    private static void TestUdpReceiver()
    {
        var go = new GameObject("T265 local UDP verification") { hideFlags = HideFlags.HideAndDontSave }; go.SetActive(false);
        var receiver = go.AddComponent<T265DoorTracker>();
        using (var reservation = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
            receiver.port = ((IPEndPoint)reservation.Client.LocalEndPoint).Port;
        try
        {
            Call(receiver, "OnEnable");
            using (var sender = new UdpClient())
            {
                int sequence = 0;
                void Send(float angle, int confidence)
                {
                    float a = angle * Mathf.Deg2Rad * .5f;
                    var bytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(new T265DoorTracker.PosePacket
                    { version = 1, session = "udp-verification", sequence = sequence++, qy = -Mathf.Sin(a), qw = Mathf.Cos(a),
                      confidence = confidence, sentUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() }));
                    sender.Send(bytes, bytes.Length, new IPEndPoint(IPAddress.Loopback, receiver.port));
                    var sequenceField = typeof(T265DoorTracker).GetField("sequence", BindingFlags.Instance | BindingFlags.NonPublic);
                    for (int attempt = 0; attempt < 100; attempt++)
                    {
                        Call(receiver, "Update");
                        if ((int)sequenceField.GetValue(receiver) == sequence - 1) break;
                        System.Threading.Thread.Sleep(1);
                    }
                }
                Send(0, 3); Check(receiver.HasFreshPose, "Unity receives real loopback UDP packet"); receiver.CalibrateClosed();
                Send(70, 3); receiver.CalibrateOpenAxis(); Call(receiver, "Update");
                Check(receiver.IsValid && Mathf.Abs(receiver.AngleDegrees - 70) < .01f, "UDP pose drives calibrated 70 degree rotation: " + receiver.Status);
                Send(70, 0); Check(!receiver.IsValid, "UDP low-confidence packet disables door");
            }
        }
        finally { Call(receiver, "OnDisable"); Object.DestroyImmediate(go); }
    }

    private static void TestRenderingAndAdmission()
    {
        var root = new GameObject("Portal render verification (temporary)") { hideFlags = HideFlags.HideAndDontSave };
        var state = new GameObject("Inactive test state"); state.transform.SetParent(root.transform, false); state.SetActive(false);
        var target = new RenderTexture(512, 512, 24, RenderTextureFormat.ARGB32); target.Create();
        var image = new Texture2D(512, 512, TextureFormat.RGBA32, false);
        Material guideMaterial = null;
        var active = RenderTexture.active;
        try
        {
            var p = state.AddComponent<TrackedDoorPortal>(); p.desktopSimulation = true;
            p.mover = state.AddComponent<PlaceSearchMover>(); p.loadingScreen = state.AddComponent<MemoryLoadingScreen>();
            p.door = state.AddComponent<T265DoorTracker>(); p.door.timeoutSeconds = 2;
            p.doorFrame = new GameObject("Fixed frame").transform; p.doorFrame.SetParent(root.transform, false);
            p.trackingSpace = root.transform; p.xrOrigin = root.transform;
            p.doorWidth = .9f; p.doorHeight = 2.1f;
            var camera = new GameObject("Portal test camera", typeof(Camera)).GetComponent<Camera>(); camera.transform.SetParent(root.transform, false);
            p.headCamera = camera; camera.enabled = false; camera.targetTexture = target;
            camera.fieldOfView = 65; camera.nearClipPlane = .02f; camera.farClipPlane = 100;
            camera.cullingMask = 0; camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = new Color(.15f, .55f, .7f, 1);
            camera.allowHDR = false;
            int index = new SerializedObject(DoorPortalBuilder.Portal.headCamera.GetUniversalAdditionalCameraData()).FindProperty("m_RendererIndex").intValue;
            var data = camera.GetUniversalAdditionalCameraData(); data.SetRenderer(index); data.allowXRRendering = false; data.renderPostProcessing = false;
            Field(p, "headData", data);
            var view = camera.gameObject.AddComponent<DoorPortalView>(); view.portal = p; p.portalView = view;
            Call(view, "Awake");
            p.door.CalibrationLost += () => Call(p, "SensorLost");
            Field(p, "initialized", true); Field(p, "entryArmed", true);
            Property(p, "CityReady", true); Property(p, "DoorPositionCalibrated", true); Property(p, "DestinationAligned", true);
            Property(p.loadingScreen, "IsReady", true);
            int sequence = 0;
            void Pose(float degrees, bool simulated = false, string session = "render-test")
            {
                float radians = degrees * Mathf.Deg2Rad * .5f;
                Call(p.door, "Accept", JsonUtility.ToJson(new T265DoorTracker.PosePacket
                { version = 1, session = session, sequence = sequence++, qy = -Mathf.Sin(radians), qw = Mathf.Cos(radians),
                  confidence = 3, sentUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), simulated = simulated }));
            }
            Pose(0, true); Check(!p.door.HasFreshPose, "artificial UDP input rejected by default");
            Pose(0); p.door.CalibrateClosed(); Pose(70); p.door.CalibrateOpenAxis();
            Check(p.CanShowPortal, "calibrated ready physical portal available");
            Property(p, "CityReady", false); Check(!p.CanShowPortal, "loading hides all portal imagery"); Property(p, "CityReady", true);
            Property(p, "DoorPositionCalibrated", false); Check(!p.CanShowPortal, "uncalibrated frame hides portal"); Property(p, "DoorPositionCalibrated", true);
            p.experienceMode = TrackedDoorPortal.ExperienceMode.Desktop; Check(!view.UsesPortal, "desktop path does not apply aperture"); p.experienceMode = TrackedDoorPortal.ExperienceMode.PhysicalDoor;

            void Render(string name, Vector3 position, Quaternion rotation, float angle, bool ready = true)
            {
                Pose(angle); Call(p.door, "Update"); Property(p, "CityReady", ready);
                camera.transform.SetPositionAndRotation(position, rotation);
                // Camera.Render in Edit Mode does not run the production per-frame decision.
                Call(view, "LateUpdate");
                camera.cullingMask = 0;
                if (view.DrawingAperture)
                {
                    camera.clearFlags = CameraClearFlags.SolidColor;
                    camera.backgroundColor = new Color(.15f, .55f, .7f, 1);
                }
                camera.Render(); RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, 512, 512), 0, 0); image.Apply();
                Directory.CreateDirectory("ArtSource/DoorPortal");
                File.WriteAllBytes("ArtSource/DoorPortal/" + name + ".png", image.EncodeToPNG());
                int clear = 0, city = 0, mismatch = 0;
                for (int y = 12; y < 500; y += 13)
                for (int x = 12; x < 500; x += 13)
                {
                    var ray = camera.ViewportPointToRay(new Vector3((x + .5f) / 512, (y + .5f) / 512, 0));
                    bool expected = ready && DoorPortalGeometry.ShowsCity(position, ray.direction, p.doorWidth, p.doorHeight, p.hingeOnRight, p.LeafAngle);
                    bool actual = image.GetPixel(x, y).a > .5f;
                    if (actual) city++; else clear++;
                    if (expected != actual)
                    {
                        // 斜めの扉上端などのラスタ化境界は1画素の許容に限定する。
                        bool edge = false;
                        for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                            edge |= (image.GetPixel(x + dx, y + dy).a > .5f) == expected;
                        if (!edge) mismatch++;
                    }
                }
                Check(mismatch == 0, name + " GPU alpha agrees with geometric ray mask outside one-pixel boundaries");
                if (name.Contains("Open")) Check(city > 100 && clear > 100, name + " preserves both city and passthrough pixels");
                if (!ready || angle == 0) Check(city == 0, name + " reveals no city");
            }
            Render("Closed", new Vector3(0, 1.65f, -1.4f), Quaternion.identity, 0);
            Render("Opening45", new Vector3(0, 1.65f, -1.4f), Quaternion.identity, 45);
            Render("OpenLeftEye", new Vector3(-.032f, 1.65f, -1.4f), Quaternion.identity, 90);
            Render("OpenRightEye", new Vector3(.032f, 1.65f, -1.4f), Quaternion.identity, 90);
            p.hingeOnRight = true;
            Render("OpenRightHinge", new Vector3(0, 1.65f, -1.4f), Quaternion.identity, 90);
            p.hingeOnRight = false; p.opensTowardCity = false;
            Render("OpenInward", new Vector3(.25f, 1.5f, -1.5f), Quaternion.Euler(-5, -5, 0), 70);
            p.opensTowardCity = true;
            Render("ReturnDoorway", new Vector3(0, 1.65f, 1.4f), Quaternion.Euler(0, 180, 0), 90);
            Render("NotReady", new Vector3(0, 1.65f, -1.4f), Quaternion.identity, 90, false);
            var overlayCamera = new GameObject("Guide overlay test", typeof(Camera)).GetComponent<Camera>();
            overlayCamera.transform.SetParent(camera.transform, false);
            overlayCamera.cullingMask = 1 << 29; overlayCamera.nearClipPlane = .02f; overlayCamera.farClipPlane = 100;
            overlayCamera.fieldOfView = camera.fieldOfView; overlayCamera.allowHDR = false;
            var overlay = overlayCamera.GetUniversalAdditionalCameraData(); overlay.SetRenderer(index);
            overlay.renderType = CameraRenderType.Overlay; overlay.allowXRRendering = false; overlay.renderPostProcessing = false;
            data.cameraStack.Add(overlayCamera);
            var guide = GameObject.CreatePrimitive(PrimitiveType.Cube); guide.transform.SetParent(root.transform, false);
            guide.layer = 29; guide.transform.position = new Vector3(-.7f, 1.65f, 0); guide.transform.localScale = Vector3.one * .18f;
            guideMaterial = new Material(Shader.Find("Universal Render Pipeline/Unlit")); guideMaterial.SetColor("_BaseColor", Color.red);
            guide.GetComponent<Renderer>().sharedMaterial = guideMaterial;
            camera.Render(); RenderTexture.active = target;
            image.ReadPixels(new Rect(0, 0, 512, 512), 0, 0); image.Apply();
            int redPixels = 0; foreach (var pixel in image.GetPixels32()) if (pixel.r > 180 && pixel.g < 60 && pixel.a > 180) redPixels++;
            Check(redPixels > 100, "guide overlay remains visible outside portal during loading");
            File.WriteAllBytes("ArtSource/DoorPortal/GuideOverlay.png", image.EncodeToPNG());
            Property(p, "CityReady", true);
            p.cityCamera = new GameObject("Destination camera", typeof(Camera)).GetComponent<Camera>();
            p.cityCamera.transform.SetParent(state.transform, false);
            p.cityCamera.transform.SetPositionAndRotation(new Vector3(10, 1.65f, 20), Quaternion.Euler(0, 75, 0));
            var trackedHead = camera.transform.localPosition;
            Call(p, "AlignDestinationToDoor");
            Check(Vector3.Distance(p.doorFrame.position, new Vector3(10, 0, 20)) < .001f, "destination floor aligns with fixed doorway");
            Check(camera.transform.localPosition == trackedHead, "alignment preserves tracked head pose");
            Pose(90);
            var originBeforeEntry = root.transform.position;
            Call(p, "EnterMemory");
            Check(p.IsInsideMemory && root.transform.position == originBeforeEntry, "crossing enters without moving the previously previewed city");
            Pose(0, false, "reconnected");
            Call(p, "LateUpdate"); Call(view, "LateUpdate");
            Check(!p.door.Calibrated && !p.door.AxisCalibrated && p.UsingT265Fallback &&
                p.IsInsideMemory && view.ReturnWindowOnly && root.transform.position == originBeforeEntry,
                "loss of T265 calibration keeps the visitor in the aligned city with the fixed return doorway");
            p.ReturnToReality();
            Check(!p.IsInsideMemory && !p.CanShowPortal, "forced return clears city and disarms immediate reentry");
            // このテストはInitializeを呼んでいないため、通常のカメラ復元処理を走らせない。
            Field(p, "initialized", false);
        }
        finally
        {
            var p = state.GetComponent<TrackedDoorPortal>(); if (p != null) Field(p, "initialized", false);
            RenderTexture.active = active; Object.DestroyImmediate(image); Object.DestroyImmediate(root);
            if (guideMaterial != null) Object.DestroyImmediate(guideMaterial);
            target.Release(); Object.DestroyImmediate(target);
        }
    }
}
