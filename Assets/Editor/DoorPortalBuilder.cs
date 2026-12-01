using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

public static class DoorPortalBuilder
{
    public const string RendererPath = "Assets/MemoryDoor/DoorPortalRenderer.asset";
    public static TrackedDoorPortal Portal => SceneManager.GetActiveScene().GetRootGameObjects()
        .SelectMany(x => x.GetComponentsInChildren<TrackedDoorPortal>(true)).Single();

    [MenuItem("Tools/Memory Demo/Door/Setup Opening Portal (T265)")]
    public static void Setup()
    {
        var scene = SceneManager.GetActiveScene();
        if (EditorApplication.isPlayingOrWillChangePlaymode || scene.path != "Assets/Scenes/demo2.unity" || PrefabStageUtility.GetCurrentPrefabStage() != null)
            throw new InvalidOperationException("Demo2を開き、Play / Prefab Modeを終了してください。");
        string backup = "Assets/Scenes/MemoryDemoBackups/demo2_BeforeOpeningPortal.unity";
        if (!File.Exists(backup) && !EditorSceneManager.SaveScene(scene, backup, true)) throw new Exception("バックアップに失敗しました。");
        var portal = Portal;
        int index = EnsureRenderer();
        Undo.RecordObject(portal, "Connect opening portal");
        var view = portal.headCamera.GetComponent<DoorPortalView>();
        if (view == null) view = Undo.AddComponent<DoorPortalView>(portal.headCamera.gameObject);
        Undo.RecordObject(view, "Configure portal view");
        view.portal = portal; portal.portalView = view;
        var hands = portal.trackingSpace.GetComponent<MemoryControllerHands>();
        if (hands == null) hands = Undo.AddComponent<MemoryControllerHands>(portal.trackingSpace.gameObject);
        Undo.RecordObject(hands, "Connect tracked controller hands");
        hands.portal = portal;
        EditorUtility.SetDirty(hands);
        Undo.RecordObject(portal.cityCamera, "Exclude visitor hands from city preview");
        portal.cityCamera.cullingMask &= ~MemoryControllerHands.HandMask;
        var data = portal.headCamera.GetUniversalAdditionalCameraData();
        Undo.RecordObject(data, "Use stereo aperture renderer");
        data.SetRenderer(index);
        if (view.guideCamera == null)
        {
            var go = new GameObject("Portal Guide Overlay Camera");
            Undo.RegisterCreatedObjectUndo(go, "Keep navigator over passthrough");
            go.transform.SetParent(portal.headCamera.transform, false);
            view.guideCamera = Undo.AddComponent<Camera>(go);
        }
        var guide = view.guideCamera;
        Undo.RecordObject(guide, "Configure guide camera");
        guide.enabled = false; guide.cullingMask = DoorPortalView.VisitorMask;
        guide.allowHDR = false;
        guide.nearClipPlane = portal.headCamera.nearClipPlane; guide.farClipPlane = portal.headCamera.farClipPlane;
        guide.fieldOfView = portal.headCamera.fieldOfView; guide.clearFlags = CameraClearFlags.Nothing;
        var overlay = guide.GetComponent<UniversalAdditionalCameraData>();
        if (overlay == null) overlay = Undo.AddComponent<UniversalAdditionalCameraData>(guide.gameObject);
        Undo.RecordObject(overlay, "Set guide overlay");
        overlay.SetRenderer(index); overlay.renderType = CameraRenderType.Overlay;
        var overlaySettings = new SerializedObject(overlay);
        overlaySettings.FindProperty("m_ClearDepth").boolValue = true;
        overlaySettings.ApplyModifiedProperties();
        overlay.renderPostProcessing = false; overlay.allowXRRendering = true;
        if (!data.cameraStack.Contains(guide)) data.cameraStack.Add(guide);
        EditorUtility.SetDirty(view); EditorUtility.SetDirty(portal); EditorUtility.SetDirty(data);
        EditorSceneManager.MarkSceneDirty(scene);
        AssetDatabase.SaveAssets();
        Validate();
        if (!EditorSceneManager.SaveScene(scene)) throw new Exception("Demo2を保存できませんでした。");
        Debug.Log("[DoorPortal] Opening portal saved. Existing PC mode and search wiring retained. Physical calibration is required on Windows.");
    }

    private static int EnsureRenderer()
    {
        var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
        if (renderer == null)
        {
            renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
            renderer.name = "Door Portal Renderer";
            renderer.renderingMode = RenderingMode.Forward;
            AssetDatabase.CreateAsset(renderer, RendererPath);
        }
        var feature = renderer.rendererFeatures.OfType<DoorPortalRendererFeature>().SingleOrDefault();
        if (feature == null)
        {
            feature = ScriptableObject.CreateInstance<DoorPortalRendererFeature>();
            feature.name = "T265 Door Aperture";
            AssetDatabase.AddObjectToAsset(feature, renderer);
            renderer.rendererFeatures.Add(feature);
        }
        feature.portalShader = Shader.Find("Memory/DoorPassthroughAperture");
        if (feature.portalShader == null) throw new Exception("DoorPassthroughAperture.shaderが見つかりません。");
        feature.Create(); feature.SetActive(true); renderer.SetDirty();
        EditorUtility.SetDirty(feature); EditorUtility.SetDirty(renderer);
        // Qualityを切り替えても同じカメラのrenderer indexを使用できるよう揃える。
        int index = -1;
        foreach (string path in new[] { "Assets/Settings/PC_RPAsset.asset", "Assets/Settings/Mobile_RPAsset.asset" })
        {
            var pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(path);
            var settings = new SerializedObject(pipeline);
            var list = settings.FindProperty("m_RendererDataList");
            int found = -1;
            for (int i = 0; i < list.arraySize; i++) if (list.GetArrayElementAtIndex(i).objectReferenceValue == renderer) found = i;
            if (found < 0)
            {
                found = list.arraySize;
                if (index >= 0 && found != index) throw new Exception("Quality間のRenderer設定を揃える必要があります。");
                list.arraySize++;
                list.GetArrayElementAtIndex(found).objectReferenceValue = renderer;
            }
            if (index >= 0 && found != index) throw new Exception("Quality間のPortal Renderer番号が異なります。");
            index = found;
            settings.ApplyModifiedProperties();
        }
        return index;
    }

    [MenuItem("Tools/Memory Demo/Door/Validate Opening Portal")]
    public static void Validate()
    {
        var p = Portal;
        var v = p.portalView;
        if (v == null || v.portal != p || v.gameObject != p.headCamera.gameObject || v.guideCamera == null)
            throw new Exception("Portal Viewの接続が不完全です。");
        var data = p.headCamera.GetUniversalAdditionalCameraData();
        var overlay = v.guideCamera.GetUniversalAdditionalCameraData();
        if (!data.cameraStack.Contains(v.guideCamera) || overlay.renderType != CameraRenderType.Overlay ||
            overlay.renderPostProcessing || !overlay.allowXRRendering || v.guideCamera.cullingMask != DoorPortalView.VisitorMask)
            throw new Exception("案内用XR Overlayの設定を確認してください。");
        var hands = p.trackingSpace.GetComponent<MemoryControllerHands>();
        if (hands == null || hands.portal != p || (p.cityCamera.cullingMask & MemoryControllerHands.HandMask) != 0)
            throw new Exception("Questの手モデルとカメラの接続を確認してください。");
        var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
        if (renderer == null || renderer.rendererFeatures.OfType<DoorPortalRendererFeature>().Count(x => x.isActive && x.portalShader != null) != 1)
            throw new Exception("Portal Rendererの設定を確認してください。");
        DesktopExperienceBuilder.Validate();
        Debug.Log("[DoorPortal] PASS: opening view / stereo guide overlay / original PC and search references.");
    }
}
