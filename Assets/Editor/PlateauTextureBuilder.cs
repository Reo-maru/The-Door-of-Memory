using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

public static class PlateauTextureBuilder
{
    private static PlateauDemoSource Source() => SceneManager.GetActiveScene().GetRootGameObjects()
        .SelectMany(x => x.GetComponentsInChildren<PlateauDemoSource>(true)).Single();

    [MenuItem("Tools/Memory Demo/PLATEAU/Improve Texture Appearance")]
    public static void Build()
    {
        var scene = SceneManager.GetActiveScene();
        if (EditorApplication.isPlayingOrWillChangePlaymode || scene.path != "Assets/Scenes/demo2.unity" ||
            PrefabStageUtility.GetCurrentPrefabStage() != null)
            throw new InvalidOperationException("Demo2のPlay / Prefab Modeを終了してください。");
        var source = Source();
        var appearance = source.buildings.GetComponent<PlateauTextureAppearance>();
        if (appearance == null)
        {
            const string folder = "Assets/Scenes/MemoryDemoBackups";
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder("Assets/Scenes", "MemoryDemoBackups");
            if (!EditorSceneManager.SaveScene(scene,
                AssetDatabase.GenerateUniqueAssetPath(folder + "/demo2_BeforeTextureTuning.unity"), true))
                throw new Exception("バックアップを保存できませんでした。");
            appearance = Undo.AddComponent<PlateauTextureAppearance>(source.buildings.gameObject);
        }
        var mood = source.flow.interpreter.moodController;
        Undo.RecordObject(mood, "Preserve PLATEAU texture colors");
        mood.textureAppearance = appearance;
        EditorUtility.SetDirty(appearance);
        EditorUtility.SetDirty(mood);
        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene)) throw new Exception("Demo2を保存できませんでした。");
        Debug.Log("[PLATEAU Texture] Saved photographic surface response, fallback facade materials and texture filtering.");
    }

    [MenuItem("Tools/Memory Demo/PLATEAU/Compare Texture Before After in Play Mode")]
    public static void Compare()
    {
        if (!EditorApplication.isPlaying) throw new Exception("街の表示後にPlay中で実行してください。");
        var source = Source();
        var appearance = source.buildings.GetComponent<PlateauTextureAppearance>();
        appearance.enabled = !appearance.enabled;
        source.flow.interpreter.moodController.ApplyMood();
        Debug.Log("[PLATEAU Texture] Comparison: " + (appearance.enabled ? "AFTER" : "BEFORE"));
        Inspect();
    }

    [MenuItem("Tools/Memory Demo/PLATEAU/Inspect Texture Appearance in Play Mode")]
    public static void Inspect()
    {
        if (!EditorApplication.isPlaying) throw new Exception("Play中に実行してください。");
        var source = Source();
        var appearance = source.buildings.GetComponent<PlateauTextureAppearance>();
        var materials = source.buildings.GetComponentsInChildren<MeshRenderer>(true)
            .SelectMany(x => x.sharedMaterials).Where(x => x != null).Distinct().ToArray();
        var pbr = materials.Where(x => x.HasProperty("_metallicRoughnessFactor")).ToArray();
        var textured = pbr.Where(x => x.HasProperty("_baseColorTexture") && x.GetTexture("_baseColorTexture") != null &&
            x.GetTexture("_baseColorTexture").width > 4).ToArray();
        if (pbr.Length == 0 || textured.Length == 0) throw new Exception("建物の画像がまだ読み込まれていません。");
        bool correct = !appearance.enabled || pbr.All(appearance.HasExpectedSurface);
        bool filtered = !appearance.enabled || textured.All(x => x.GetTexture("_baseColorTexture").anisoLevel == appearance.textureAnisotropy);
        var mood = source.flow.interpreter.moodController;
        mood.memoryVolume.profile.TryGet<ColorAdjustments>(out var color);
        Debug.Log($"[PLATEAU Texture] enabled={appearance.enabled}, materials={pbr.Length}, textured={textured.Length}, " +
            $"PBR={correct}, filtering={filtered}, contrast={color.contrast.value}, saturation={color.saturation.value}, " +
            $"sample factor={textured[0].GetVector("_metallicRoughnessFactor")}, image={textured[0].GetTexture("_baseColorTexture").width}px");
        if (!correct || !filtered) throw new Exception("建物マテリアルへの補正が未適用です。");
    }
}
