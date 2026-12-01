using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

public static class MemoryStreetlightBuilder
{
    private const string Folder = "Assets/MemoryDemoStreetlights";

    [MenuItem("Tools/Memory Demo/Add Night Streetlights")]
    public static void Build()
    {
        var scene = SceneManager.GetActiveScene();
        if (EditorApplication.isPlayingOrWillChangePlaymode || scene.path != "Assets/Scenes/demo2.unity" ||
            PrefabStageUtility.GetCurrentPrefabStage() != null)
            throw new InvalidOperationException("Demo2を開き、Play / Prefab Modeを終了してください。");
        var flow = scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<DemoFlowController>(true)).Single();
        if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets", "MemoryDemoStreetlights");
        string prefabPath = Folder + "/WarmStreetlight.prefab";
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (prefab == null)
        {
            var metal = Material("Charcoal", new Color(0.075f, 0.09f, 0.10f), false);
            var glow = Material("WarmGlass", new Color(1, 0.74f, 0.40f), true);
            var root = new GameObject("WarmStreetlight");
            try
            {
                Part(root, "Base", PrimitiveType.Cylinder, new Vector3(0, 0.12f, 0), new Vector3(0.38f, 0.12f, 0.38f), metal);
                Part(root, "Pole", PrimitiveType.Cylinder, new Vector3(0, 2.3f, 0), new Vector3(0.13f, 2.3f, 0.13f), metal);
                Part(root, "Arm", PrimitiveType.Cube, new Vector3(0, 4.55f, 0.45f), new Vector3(0.12f, 0.12f, 1), metal);
                Part(root, "Housing", PrimitiveType.Cube, new Vector3(0, 4.5f, 0.95f), new Vector3(0.52f, 0.14f, 0.8f), metal);
                Part(root, "Warm Lens", PrimitiveType.Cube, new Vector3(0, 4.415f, 0.95f), new Vector3(0.42f, 0.035f, 0.66f), glow);
                var lightObject = new GameObject("Warm Downlight", typeof(Light));
                lightObject.transform.SetParent(root.transform, false);
                lightObject.transform.localPosition = new Vector3(0, 4.35f, 0.95f);
                lightObject.transform.localRotation = Quaternion.Euler(90, 0, 0);
                var light = lightObject.GetComponent<Light>();
                light.type = LightType.Spot;
                light.color = new Color(1, 0.72f, 0.40f);
                light.intensity = 5;
                light.range = 14;
                light.spotAngle = 110;
                light.innerSpotAngle = 65;
                light.shadows = LightShadows.None;
                light.renderMode = LightRenderMode.ForcePixel;
                prefab = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }
        var controller = flow.GetComponent<MemoryStreetlightController>();
        if (controller == null) controller = Undo.AddComponent<MemoryStreetlightController>(flow.gameObject);
        Undo.RecordObject(controller, "Connect night streetlights");
        controller.mover = flow.mover;
        controller.timeController = flow.interpreter.timeController;
        controller.streetlightPrefab = prefab;
        EditorUtility.SetDirty(controller);
        PrefabUtility.RecordPrefabInstancePropertyModifications(controller);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
        Validate();
        Debug.Log("[Streetlights] Demo2 saved. Warm streetlights follow existing Night mode.");
    }

    private static Material Material(string name, Color color, bool emission)
    {
        string path = Folder + "/" + name + ".mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material != null) return material;
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) throw new Exception("URP Litが見つかりません。");
        material = new Material(shader) { name = name };
        material.SetColor("_BaseColor", color);
        material.SetFloat("_Smoothness", 0.45f);
        material.SetFloat("_Metallic", emission ? 0 : 0.65f);
        if (emission) { material.EnableKeyword("_EMISSION"); material.SetColor("_EmissionColor", color * 3); }
        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    private static void Part(GameObject root, string name, PrimitiveType shape, Vector3 position, Vector3 scale, Material material)
    {
        var part = GameObject.CreatePrimitive(shape);
        part.name = name;
        part.transform.SetParent(root.transform, false);
        part.transform.localPosition = position;
        part.transform.localScale = scale;
        UnityEngine.Object.DestroyImmediate(part.GetComponent<Collider>());
        var renderer = part.GetComponent<Renderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
    }

    [MenuItem("Tools/Memory Demo/Validate Night Streetlights")]
    public static void Validate()
    {
        var c = SceneManager.GetActiveScene().GetRootGameObjects()
            .SelectMany(x => x.GetComponentsInChildren<MemoryStreetlightController>(true)).Single();
        if (c.mover == null || c.timeController == null || c.streetlightPrefab == null ||
            c.streetlightPrefab.GetComponentsInChildren<Light>().Length != 1 ||
            c.streetlightPrefab.GetComponentsInChildren<Collider>().Length != 0)
            throw new Exception("街灯の参照・Prefab設定が不正です。");
        if (!MemoryStreetlightController.IsSuitableHeight(11, 10, 2.5) ||
            MemoryStreetlightController.IsSuitableHeight(25, 10, 2.5) ||
            MemoryStreetlightController.IsSuitableHeight(double.NaN, 10, 2.5) ||
            MemoryStreetlightController.IsSuitableHeight(double.PositiveInfinity, 10, 2.5))
            throw new Exception("街灯の配置高さ判定が不正です。");
        Debug.Log("[Streetlights] Validation passed: connections / prefab / height filters.");
    }

    [MenuItem("Tools/Memory Demo/Test Night Streetlights in Play Mode")]
    public static void TestNight()
    {
        if (!EditorApplication.isPlaying) throw new Exception("Play中に実行してください。");
        var flow = SceneManager.GetActiveScene().GetRootGameObjects()
            .SelectMany(x => x.GetComponentsInChildren<DemoFlowController>()).Single();
        flow.mover.placeInput.text = "渋谷スクランブル交差点";
        flow.interpreter.memoryInput.text = "夜に友達と歩いた懐かしい思い出";
        flow.searchButton.onClick.Invoke();
    }

    [MenuItem("Tools/Memory Demo/Check Streetlights Day Night in Play Mode")]
    public static void CheckDayNight()
    {
        if (!EditorApplication.isPlaying) throw new Exception("Play中に実行してください。");
        var c = SceneManager.GetActiveScene().GetRootGameObjects()
            .SelectMany(x => x.GetComponentsInChildren<MemoryStreetlightController>()).Single();
        if (c.LampCount == 0 || c.IsPlacing || !c.IsLit) throw new Exception("夜の街灯が配置されるまで待ってください。");
        int count = c.LampCount;
        c.timeController.SetDay();
        // delayCallはMonoBehaviour.Updateより先に呼ばれる場合がある。
        // 実際のPlayフレームが進んでから、昼の消灯と夜の復元を検証する。
        int frame = Time.frameCount;
        bool checkingNight = false;
        double deadline = EditorApplication.timeSinceStartup + 8;
        EditorApplication.CallbackFunction check = null;
        check = () =>
        {
            if (c == null || !EditorApplication.isPlaying || EditorApplication.timeSinceStartup > deadline)
            {
                EditorApplication.update -= check;
                if (c != null && EditorApplication.isPlaying)
                {
                    c.timeController.SetNight();
                    Debug.LogError("[Streetlights] Day/Night check timed out. Unpause Play Mode.");
                }
                return;
            }
            if (Time.frameCount < frame + 2) return;
            if (!checkingNight)
            {
                bool unlit = !c.IsLit;
                c.timeController.SetNight();
                if (!unlit)
                {
                    EditorApplication.update -= check;
                    Debug.LogError("[Streetlights] Day did not disable lamps.");
                    return;
                }
                checkingNight = true;
                frame = Time.frameCount;
                return;
            }
            EditorApplication.update -= check;
            if (!c.IsLit || c.LampCount != count) Debug.LogError("[Streetlights] Night restore failed.");
            else Debug.Log("[Streetlights] Day/Night check passed: lights off by day / restored at night / no duplicates.");
        };
        EditorApplication.update += check;
    }
}
