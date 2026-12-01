using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class PichanNavigatorBuilder
{
    private const string Folder = "Assets/Characters/PichanNavigator/";
    private const string ModelPath = Folder + "Pichan_Navigator.fbx";
    private const string PrefabPath = Folder + "Pichan_Navigator.prefab";

    [MenuItem("Tools/Memory Demo/Door/Setup Pichan Navigator Model")]
    public static void Setup()
    {
        var scene = SceneManager.GetActiveScene();
        if (EditorApplication.isPlayingOrWillChangePlaymode || scene.path != "Assets/Scenes/demo2.unity" || PrefabStageUtility.GetCurrentPrefabStage() != null)
            throw new InvalidOperationException("Demo2を開き、PlayとPrefab Modeを終了してください。");
        var navigator = scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<DoorNavigatorController>(true)).Single();
        string backup = "Assets/Scenes/MemoryDemoBackups/demo2_BeforePichan.unity";
        if (!File.Exists(backup) && !EditorSceneManager.SaveScene(scene, backup, true)) throw new Exception("バックアップに失敗しました。");
        AssetDatabase.ImportAsset(ModelPath, ImportAssetOptions.ForceSynchronousImport);
        var importer = (ModelImporter)AssetImporter.GetAtPath(ModelPath);
        importer.animationType = ModelImporterAnimationType.Generic;
        importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
        importer.importAnimation = true;
        importer.materialImportMode = ModelImporterMaterialImportMode.None;
        importer.isReadable = true;
        importer.skinWeights = ModelImporterSkinWeights.Standard;
        importer.importCameras = importer.importLights = false;
        importer.addCollider = false;
        var clips = importer.defaultClipAnimations;
        foreach (var clip in clips) { clip.loopTime = true; clip.loopPose = true; }
        importer.clipAnimations = clips;
        importer.SaveAndReimport();
        var texturePath = Folder + "Pichan_BaseColor.png";
        var textureImporter = (TextureImporter)AssetImporter.GetAtPath(texturePath);
        textureImporter.sRGBTexture = true; textureImporter.maxTextureSize = 4096;
        textureImporter.mipmapEnabled = true; textureImporter.textureCompression = TextureImporterCompression.CompressedHQ;
        textureImporter.SaveAndReimport();
        var material = AssetDatabase.LoadAssetAtPath<Material>(Folder + "Pichan_Passthrough.mat");
        if (material == null)
        {
            // 夜の街の照明設定でも、現実側の案内役の色を安定して表示する。
            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) throw new Exception("URP Unlit shaderがありません。");
            material = new Material(shader);
            AssetDatabase.CreateAsset(material, Folder + "Pichan_Passthrough.mat");
        }
        material.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath));
        material.SetColor("_BaseColor", Color.white);
        EditorUtility.SetDirty(material);
        var animations = AssetDatabase.LoadAllAssetsAtPath(ModelPath).OfType<AnimationClip>().Where(x => !x.name.StartsWith("__preview__")).ToArray();
        var idle = animations.Single(x => x.name.Contains("NavigatorIdle"));
        var talk = animations.Single(x => x.name.Contains("NavigatorTalk"));
        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(Folder + "Pichan_Navigator.controller");
        if (controller == null)
        {
            controller = AnimatorController.CreateAnimatorControllerAtPath(Folder + "Pichan_Navigator.controller");
            controller.AddParameter("Speaking", AnimatorControllerParameterType.Bool);
            var machine = controller.layers[0].stateMachine;
            var rest = machine.AddState("Idle"); rest.motion = idle;
            var speaking = machine.AddState("Talk"); speaking.motion = talk;
            machine.defaultState = rest;
            Transition(rest, speaking, AnimatorConditionMode.If);
            Transition(speaking, rest, AnimatorConditionMode.IfNot);
        }
        var root = new GameObject("Pichan Navigator");
        try
        {
            var model = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath));
            model.transform.SetParent(root.transform, false);
            var animator = model.GetComponent<Animator>();
            if (animator == null || animator.avatar == null || !animator.avatar.isValid) throw new Exception("Generic Avatarが不正です。");
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            var driver = root.AddComponent<PichanNavigatorAnimation>(); driver.animator = animator;
            foreach (var renderer in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                renderer.sharedMaterials = Enumerable.Repeat(material, renderer.sharedMaterials.Length).ToArray();
                renderer.quality = SkinQuality.Bone4;
                var bounds = renderer.sharedMesh.bounds;
                bounds.Expand(.9f);
                renderer.localBounds = bounds;
            }
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 5;
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        }
        finally { UnityEngine.Object.DestroyImmediate(root); }
        Undo.RecordObject(navigator, "Assign Pichan navigator");
        navigator.navigatorPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        EditorUtility.SetDirty(navigator);
        AssetDatabase.SaveAssets();
        Validate();
        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene)) throw new Exception("Demo2を保存できません。");
        Selection.activeGameObject = navigator.gameObject;
        Debug.Log("[Pichan] Navigator prefab assigned and Demo2 saved. Original Blender file untouched.");
    }

    private static void Transition(AnimatorState from, AnimatorState to, AnimatorConditionMode condition)
    {
        var transition = from.AddTransition(to);
        transition.hasExitTime = false; transition.hasFixedDuration = true; transition.duration = .25f;
        transition.AddCondition(condition, 0, "Speaking");
    }

    [MenuItem("Tools/Memory Demo/Door/Validate Pichan Navigator Model")]
    public static void Validate()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (prefab == null) throw new Exception("Pichan Prefabがありません。");
        var renderer = prefab.GetComponentInChildren<SkinnedMeshRenderer>();
        if (renderer == null || renderer.bones.Length < 20 || renderer.bones.Any(x => x == null) || renderer.sharedMesh.bindposes.Length != renderer.bones.Length)
            throw new Exception("ボーン・バインドポーズの参照が不正です。");
        var weights = renderer.sharedMesh.boneWeights;
        if (weights.Length != renderer.sharedMesh.vertexCount || weights.Any(w => Mathf.Abs(w.weight0+w.weight1+w.weight2+w.weight3-1) > .001f))
            throw new Exception("Unity側のスキニング重みが不正です。");
        var driver = prefab.GetComponent<PichanNavigatorAnimation>();
        if (driver == null || driver.animator == null || driver.animator.runtimeAnimatorController == null || !driver.animator.avatar.isValid)
            throw new Exception("アニメーション接続が不正です。");
        var navigator = SceneManager.GetActiveScene().GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<DoorNavigatorController>(true)).Single();
        if (navigator.navigatorPrefab != prefab) throw new Exception("Demo2にPrefabが接続されていません。");
        DoorNavigatorBuilder.Validate();
        Debug.Log("[Pichan] PASS: bone references / bind poses / normalized four-weight skinning / Animator / navigator connection. Vertices: " + weights.Length);
    }

    // 別のプレビューSceneだけでFBXの実際のスキニングを評価し、現行Sceneの照明やカメラを変更しない。
    [MenuItem("Tools/Memory Demo/Door/Render Pichan Rig Check")]
    public static void RenderCheck()
    {
        var preview = EditorSceneManager.NewPreviewScene();
        var root = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath), preview);
        var cameraObject = new GameObject("Pichan validation camera");
        SceneManager.MoveGameObjectToScene(cameraObject, preview);
        var camera = cameraObject.AddComponent<Camera>();
        camera.scene = preview; camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = new Color(.1f,.12f,.17f);
        camera.orthographic = true; camera.orthographicSize = .88f; camera.nearClipPlane = .01f; camera.farClipPlane = 20;
        camera.transform.position = new Vector3(0,.8f,4); camera.transform.LookAt(new Vector3(0,.8f,0));
        var rt = new RenderTexture(640,840,24); rt.Create(); camera.targetTexture = rt;
        var previous = RenderTexture.active;
        var mesh = new Mesh();
        try
        {
            var animator = root.GetComponentInChildren<Animator>(); animator.enabled = false;
            var clips = AssetDatabase.LoadAllAssetsAtPath(ModelPath).OfType<AnimationClip>().Where(x => !x.name.StartsWith("__preview__")).ToArray();
            Vector3[] idleVertices = null;
            foreach (string label in new[]{"NavigatorIdle","NavigatorTalk"})
            {
                var clip = clips.Single(x => x.name.Contains(label));
                clip.SampleAnimation(animator.gameObject,label=="NavigatorIdle"?0:.75f);
                var renderer = root.GetComponentInChildren<SkinnedMeshRenderer>();
                renderer.BakeMesh(mesh);
                var vertices = mesh.vertices;
                if (vertices.Any(v => !float.IsFinite(v.x) || !float.IsFinite(v.y) || !float.IsFinite(v.z))) throw new Exception("FBXの変形に異常値があります。");
                if (vertices.Any(v => !renderer.localBounds.Contains(v))) throw new Exception("動いたメッシュが描画範囲からはみ出しています。");
                float bottom = float.PositiveInfinity, top = float.NegativeInfinity;
                foreach (var vertex in vertices)
                {
                    float y = renderer.transform.TransformPoint(vertex).y;
                    bottom = Mathf.Min(bottom,y); top = Mathf.Max(top,y);
                }
                if (top-bottom < 1.4f || top-bottom > 1.8f || Mathf.Abs(bottom) > .05f)
                    throw new Exception("身長または足元の原点が不正です。");
                if (idleVertices == null) idleVertices = vertices;
                else if (!vertices.Where((v,i)=>(v-idleVertices[i]).sqrMagnitude > .00001f).Any()) throw new Exception("会話アニメーションがメッシュを動かしていません。");
                camera.Render(); RenderTexture.active = rt;
                var texture = new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
                texture.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0); texture.Apply();
                File.WriteAllBytes("ArtSource/PichanNavigator/Unity_"+label+".png",texture.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(texture);
                Debug.Log("[Pichan] Unity sampled " + label + " bounds: " + mesh.bounds);
            }
            animator.enabled = true; animator.Rebind(); animator.Update(0);
            if (!animator.GetCurrentAnimatorStateInfo(0).IsName("Idle")) throw new Exception("初期状態がIdleではありません。");
            animator.SetBool("Speaking",true); animator.Update(.01f); animator.Update(.3f); animator.Update(.01f);
            if (!animator.GetCurrentAnimatorStateInfo(0).IsName("Talk")) throw new Exception("Talkへ遷移できません。");
            animator.SetBool("Speaking",false); animator.Update(.01f); animator.Update(.3f); animator.Update(.01f);
            if (!animator.GetCurrentAnimatorStateInfo(0).IsName("Idle")) throw new Exception("Idleへ復帰できません。");
            Debug.Log("[Pichan] Animator Idle -> Talk -> Idle transitions PASS; height and ground origin PASS.");
        }
        finally
        {
            RenderTexture.active=previous; camera.targetTexture=null;
            rt.Release(); UnityEngine.Object.DestroyImmediate(rt); UnityEngine.Object.DestroyImmediate(mesh);
            EditorSceneManager.ClosePreviewScene(preview);
        }
        Debug.Log("[Pichan] Unity skin deformation and preview render PASS.");
    }

    public static void SetupBatch()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/demo2.unity"); Setup(); Validate(); RenderCheck();
        EditorSceneManager.OpenScene("Assets/Scenes/demo2.unity"); Validate();
        DoorNavigatorTests.Run(); TrackedDoorTests.Run();
    }
}
