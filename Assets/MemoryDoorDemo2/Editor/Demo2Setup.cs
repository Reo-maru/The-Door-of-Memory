using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace MemoryDoor.Demo2.Editor
{
    public sealed class Demo2Setup : EditorWindow
    {
        private const string Folder = "Assets/MemoryDoorDemo2";
        [SerializeField] private GameObject startUI, model, hinge;
        [SerializeField] private bool passthrough = true;
        private string message = "";
        [Serializable] private class Catalog { public Entry[] entries; }
        [Serializable] private class Entry { public string file, transcript, examples; }

        [MenuItem("Tools/Memory Door/Demo2 Setup")]
        private static void Open() { GetWindow<Demo2Setup>("Demo2 設定"); }

        private void OnEnable()
        {
            var scene = SceneManager.GetActiveScene();
            if (!scene.isLoaded) return;
            var installed = InScene<Demo2Piichan>(scene);
            if (!installed) return;
            startUI = installed.startUI;
            model = installed.piichan;
            var portal = InScene<TrackedDoorPortal>(scene);
            if (portal && portal.door && portal.door.doorLeaf) hinge = portal.door.doorLeaf.gameObject;
        }

        private void OnGUI()
        {
            EditorGUILayout.LabelField("Demo2 の初期表示とピーちゃん", EditorStyles.boldLabel);
            var scene = SceneManager.GetActiveScene();
            if (!string.Equals(scene.name, "demo2", StringComparison.OrdinalIgnoreCase) || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorGUILayout.HelpBox("再生を停止して、Demo2 シーンを開いてください。", MessageType.Info);
                return;
            }
            startUI = (GameObject)EditorGUILayout.ObjectField("隠す開始 UI", startUI, typeof(GameObject), true);
            model = (GameObject)EditorGUILayout.ObjectField("ピーちゃん（モデル）", model, typeof(GameObject), true);
            hinge = (GameObject)EditorGUILayout.ObjectField("ドアの蝶番（任意）", hinge, typeof(GameObject), true);
            passthrough = EditorGUILayout.Toggle("Meta パススルーを設定", passthrough);
            if (GUILayout.Button("Demo2 に適用")) Apply(scene);
            if (message.Length > 0) EditorGUILayout.HelpBox(message, MessageType.Info);
        }

        private static T InScene<T>(Scene scene) where T : Component
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                var component = root.GetComponentInChildren<T>(true);
                if (component != null) return component;
            }
            return null;
        }

        private static Type FindType(string name)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                var type = assembly.GetType(name, false);
                if (type != null) return type;
            }
            return null;
        }

        private void Apply(Scene scene)
        {
            if (!model || !startUI || startUI.scene != scene || (hinge && hinge.scene != scene))
            { message = "開始 UI とピーちゃんを指定してください。UI と蝶番には Demo2 のシーン内のオブジェクトを選びます。"; return; }
            bool prefab = EditorUtility.IsPersistent(model);
            if (!prefab && model.scene != scene) { message = "Demo2 内のモデルか Project の Prefab を指定してください。"; return; }
            var setup = InScene<Demo2Piichan>(scene);
            if ((!prefab && model.transform.IsChildOf(startUI.transform)) ||
                (hinge && hinge.transform.IsChildOf(startUI.transform)) || startUI.GetComponentInChildren<Camera>(true) ||
                (setup && setup.transform.IsChildOf(startUI.transform)))
            { message = "UI パネルだけを選択し、カメラ・ドア・ピーちゃん・会話オブジェクトをその外に置いてください。"; return; }
            if (prefab)
            {
                var placed = PrefabUtility.InstantiatePrefab(model) as GameObject;
                if (!placed) { message = "モデルを Hierarchy に配置してから指定してください。"; return; }
                Undo.RegisterCreatedObjectUndo(placed, "Place Piichan");
                model = placed;
            }
            if (model.transform.parent && !model.transform.parent.gameObject.activeInHierarchy)
            { message = "ピーちゃんを有効な親に移してから適用してください。"; return; }
            if (setup == null)
            {
                var obj = new GameObject("Demo2 ピーちゃん会話");
                Undo.RegisterCreatedObjectUndo(obj, "Create Piichan conversation");
                setup = Undo.AddComponent<Demo2Piichan>(obj);
            }
            Undo.RecordObject(setup, "Configure Piichan");
            setup.startUI = startUI;
            setup.piichan = model;
            if (setup.recordings == null || setup.recordings.Length == 0) setup.recordings = LoadLines();
            Undo.RecordObject(startUI, "Hide start UI"); startUI.SetActive(false);
            Undo.RecordObject(model, "Show Piichan"); model.SetActive(true);
            PrefabUtility.RecordPrefabInstancePropertyModifications(startUI);
            PrefabUtility.RecordPrefabInstancePropertyModifications(model);
            message = "開始 UI を隠し、ピーちゃんを表示しました。音声 " + setup.recordings.Length + " 件。";
            var portal = InScene<TrackedDoorPortal>(scene);
            if (hinge && portal && portal.door && hinge.transform == portal.door.doorLeaf)
            {
                var sensor = hinge.GetComponent<Demo2DoorTracker>();
                if (!sensor) sensor = Undo.AddComponent<Demo2DoorTracker>(hinge);
                Undo.RecordObject(sensor, "Connect RealSense");
                sensor.receiver = portal.door;
                Undo.RecordObject(portal.door, "Use native tracking");
                portal.door.useNativePose = true;
            }
            if (portal && portal.door)
                message += portal.door.UsesQuestController ? " ドア角度は左コントローラーで追跡します。" :
                    " T265 の接続設定は Tools > Memory Door > Enable T265 (Windows) で確認できます。";
            if (passthrough && portal && portal.passthrough)
                TrackedDoorBuilder.EnableFeatures();
            else if (passthrough) message += " " + ConfigurePassthrough(scene);
            EditorUtility.SetDirty(setup);
            EditorSceneManager.MarkSceneDirty(scene);
            Selection.activeGameObject = setup.gameObject;
            message += " シーンを Ctrl+S で保存してください。";
        }

        private static Demo2Piichan.RecordedLine[] LoadLines()
        {
            var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(Folder + "/Voice/catalog.json");
            if (!asset) return new Demo2Piichan.RecordedLine[0];
            var entries = JsonUtility.FromJson<Catalog>(asset.text).entries;
            return entries.Select(e => new Demo2Piichan.RecordedLine {
                transcript = e.transcript, exampleQuestions = e.examples,
                clip = AssetDatabase.LoadAssetAtPath<AudioClip>(Folder + "/Voice/" + e.file)
            }).ToArray();
        }

        private static string ConfigurePassthrough(Scene scene)
        {
            var managerType = FindType("OVRManager");
            var layerType = FindType("OVRPassthroughLayer");
            if (managerType == null || layerType == null) return "Meta XR Core SDK の Camera Rig と Passthrough Building Block を追加してください。";
            var all = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Component>(true)).Where(c => c != null).ToArray();
            var manager = all.FirstOrDefault(c => managerType.IsInstanceOfType(c) && c.gameObject.activeInHierarchy);
            if (!manager) return "有効な Meta Camera Rig が見つかりません。Passthrough Building Block の設定を確認してください。";
            var flag = managerType.GetField("isInsightPassthroughEnabled");
            var mode = layerType.GetField("overlayType");
            if (flag == null || mode == null) return "この SDK では Passthrough Building Block を手動で設定してください。";
            Undo.RecordObject(manager, "Enable passthrough"); flag.SetValue(manager, true);
            var layer = all.FirstOrDefault(c => layerType.IsInstanceOfType(c) && c.gameObject.activeInHierarchy);
            if (!layer) layer = Undo.AddComponent(manager.gameObject, layerType);
            Undo.RecordObject(layer, "Set passthrough underlay");
            mode.SetValue(layer, Enum.Parse(mode.FieldType, "Underlay"));
            var hidden = layerType.GetField("hidden"); if (hidden != null) hidden.SetValue(layer, false);
            var surface = layerType.GetField("projectionSurfaceType");
            if (surface != null) surface.SetValue(layer, Enum.Parse(surface.FieldType, "Reconstructed"));
            if (layer is Behaviour) ((Behaviour)layer).enabled = true;
            PrefabUtility.RecordPrefabInstancePropertyModifications(manager);
            PrefabUtility.RecordPrefabInstancePropertyModifications(layer);
            var rigType = FindType("OVRCameraRig");
            var rig = all.FirstOrDefault(c => rigType != null && rigType.IsInstanceOfType(c) && c.gameObject.activeInHierarchy);
            var cameras = rig ? rig.GetComponentsInChildren<Camera>(true) : new Camera[0];
            int changed = 0;
            foreach (var camera in cameras.Where(c => c.CompareTag("MainCamera") || c.name.Contains("EyeAnchor")))
            {
                Undo.RecordObject(camera, "Transparent XR background");
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.clear;
                PrefabUtility.RecordPrefabInstancePropertyModifications(camera);
                changed++;
            }
            return changed > 0 ? "パススルーを Underlay に設定しました。" : "Underlay を設定しました。XR カメラの背景色を透明（A=0）にしてください。";
        }

        [MenuItem("Tools/Memory Door/Enable T265 (Windows)")]
        private static void EnableT265()
        {
            if (FindType("Intel.RealSense.Pipeline") == null)
            {
                EditorUtility.DisplayDialog("T265", "Intel.RealSense.unitypackage v2.50.0 の Plugins を読み込んでから再実行してください。", "OK");
                return;
            }
            if (EditorUserBuildSettings.selectedBuildTargetGroup != BuildTargetGroup.Standalone)
            {
                EditorUtility.DisplayDialog("T265", "ビルド対象を Windows Standalone に切り替えてください。", "OK"); return;
            }
            var group = BuildTargetGroup.Standalone;
            var old = PlayerSettings.GetScriptingDefineSymbolsForGroup(group);
            var flags = old.Split(';').Where(s => !string.IsNullOrEmpty(s)).ToList();
            if (!flags.Contains("MEMORYDOOR_T265")) { flags.Add("MEMORYDOOR_T265"); PlayerSettings.SetScriptingDefineSymbolsForGroup(group, string.Join(";", flags.ToArray())); }
            Debug.Log("Demo2: Windows T265 を有効にしました。");
        }
    }
}
