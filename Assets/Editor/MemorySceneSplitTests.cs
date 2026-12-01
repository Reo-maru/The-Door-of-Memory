using System;
using System.IO;
using CesiumForUnity;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

public static class MemorySceneSplitTests
{
    [MenuItem("Tools/Memory Demo/Scene Split/Run Coordinate And Scene Tests")]
    public static void Run()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) throw new Exception("Playを終了してください。");
        MemorySceneSplitBuilder.Validate();
        var root = new GameObject("Temporary scene coordinate verification") { hideFlags = HideFlags.HideAndDontSave };
        int count = 0;
        void Check(bool value, string message) { if (!value) throw new Exception(message); count++; }
        try
        {
            var shared = new GameObject("Shared coordinates").AddComponent<CesiumGeoreference>(); shared.transform.SetParent(root.transform);
            var world = new GameObject("World coordinates").AddComponent<CesiumGeoreference>(); world.transform.SetParent(root.transform);
            var camera = new GameObject("Disabled loading camera").AddComponent<Camera>(); camera.enabled = false; camera.transform.SetParent(shared.transform);
            var content = world.gameObject.AddComponent<MemoryWorldContent>(); content.georeference = world;
            content.cameraManager = world.gameObject.AddComponent<CesiumCameraManager>();
            shared.SetOriginLongitudeLatitudeHeight(139.7005, 35.6595, 30);
            content.Connect(shared, camera);
            double3 fixedPosition = shared.ellipsoid.LongitudeLatitudeHeightToCenteredFixed(new double3(139.7006, 35.6596, 35));
            double3 Local(CesiumGeoreference g) => g.TransformEarthCenteredEarthFixedPositionToUnity(fixedPosition);
            Check(math.distance(Local(shared), Local(world)) < .000001, "initial map and shared coordinates differ");
            shared.SetOriginLongitudeLatitudeHeight(139.701, 35.66, 100);
            Check(math.distance(Local(shared), Local(world)) < .000001, "floating origin shift was not propagated");
            Check(content.cameraManager.additionalCameras.Count == 1 && content.cameraManager.additionalCameras[0] == camera, "loading camera not bound");
            content.Connect(shared, camera);
            Check(content.cameraManager.additionalCameras.Count == 1, "duplicate camera after reconnect");
            content.Disconnect(); double old = world.ecefX;
            shared.SetOriginLongitudeLatitudeHeight(140, 36, 100);
            Check(world.ecefX == old, "world retained an event subscription after disconnect");
            content.Connect(shared, camera);
            Check(math.distance(Local(shared), Local(world)) < .000001, "reconnect did not restore alignment");
            content.Disconnect();
        }
        finally { UnityEngine.Object.DestroyImmediate(root); }
        Directory.CreateDirectory("ArtSource/SceneSplit");
        File.WriteAllText("ArtSource/SceneSplit/Verification.txt", "PASS\nSaved Demo2 / MemoryWorld isolation and original UI validated.\n" +
            count + " coordinate / floating-origin / subscription / reconnect checks passed.\nRuntime round trip report: ArtSource/PCExperience/LiveVerification.txt\n");
        Debug.Log("[SceneSplitTests] PASS: " + count + " coordinate checks and saved scene validation.");
    }
}
