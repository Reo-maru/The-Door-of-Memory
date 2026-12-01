using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>音声Importerと会話の接続をEditor APIで設定。Scene/Prefabのテキスト編集は行わない。</summary>
public static class PichanVoiceBuilder
{
    public const string LibraryPath = "Assets/Audio/PichanVoice/PichanVoiceLibrary.asset";
    private const string MappingPath = "ArtSource/PichanVoice/CueMapping.json";
    [Serializable] private sealed class Mapping { public Entry[] lines; }
    [Serializable] private sealed class Entry { public string cue; public int[] recordings; public string transcript; }

    [MenuItem("Tools/Memory Demo/Voice/Setup Recorded Pichan Voice")]
    public static void Setup()
    {
        var scene = SceneManager.GetActiveScene();
        if (EditorApplication.isPlayingOrWillChangePlaymode || scene.path != "Assets/Scenes/demo2.unity" ||
            PrefabStageUtility.GetCurrentPrefabStage() != null || scene.isDirty)
            throw new InvalidOperationException("Demo2を保存し、Play / Prefab Modeを終了してください。");
        var nav = scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<DoorNavigatorController>(true)).Single();
        if (nav.voice.recordings != null && nav.voice.recordedSource != null) { Validate(); return; }
        if (!File.Exists(MappingPath)) throw new FileNotFoundException("台詞の割当表がありません。", MappingPath);
        var mapping = JsonUtility.FromJson<Mapping>(File.ReadAllText(MappingPath));
        var clips = new AudioClip[23];
        for (int i = 0; i < clips.Length; i++)
        {
            string path = "Assets/Audio/PichanVoice/Pichan_" + (i + 1).ToString("00") + ".wav";
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = AssetImporter.GetAtPath(path) as AudioImporter;
            if (importer == null) throw new Exception("録音がありません: " + path);
            var settings = importer.defaultSampleSettings;
            settings.loadType = AudioClipLoadType.DecompressOnLoad;
            settings.compressionFormat = AudioCompressionFormat.PCM;
            settings.sampleRateSetting = AudioSampleRateSetting.PreserveSampleRate;
            settings.preloadAudioData = true;
            importer.defaultSampleSettings = settings;
            importer.forceToMono = true; importer.loadInBackground = false;
            importer.SaveAndReimport();
            clips[i] = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
            if (clips[i] == null) throw new Exception("音声を読み込めません: " + path);
        }
        var lines = mapping.lines.Select(entry => new PichanVoiceLibrary.Line
        {
            cue = (DoorConversationSession.Cue)Enum.Parse(typeof(DoorConversationSession.Cue), entry.cue),
            clips = entry.recordings.Select(n => clips[n - 1]).ToArray(),
            transcript = entry.transcript
        }).ToArray();
        if (lines.Select(x => x.cue).Distinct().Count() != lines.Length) throw new Exception("音声の役割が重複しています。");
        string backup = AssetDatabase.GenerateUniqueAssetPath("Assets/Scenes/MemoryDemoBackups/demo2_BeforeRecordedVoice.unity");
        if (!EditorSceneManager.SaveScene(scene, backup, true)) throw new Exception("音声接続前のバックアップを保存できません。");
        Undo.IncrementCurrentGroup(); int group = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Connect recorded Pichan voice");
        try
        {
            var library = AssetDatabase.LoadAssetAtPath<PichanVoiceLibrary>(LibraryPath);
            if (library == null)
            {
                library = ScriptableObject.CreateInstance<PichanVoiceLibrary>();
                library.lines = lines; library.allRecordings = clips;
                AssetDatabase.CreateAsset(library, LibraryPath);
            }
            Undo.RecordObject(nav.voice, "Assign recorded voice");
            nav.voice.recordings = library;
            var source = nav.voice.recordedSource;
            if (source == null) source = Undo.AddComponent<AudioSource>(nav.voice.gameObject);
            Undo.RecordObject(source, "Configure navigator audio");
            source.playOnAwake = false; source.loop = false;
            source.spatialBlend = 0; source.dopplerLevel = 0;
            source.volume = 1; source.pitch = 1;
            source.ignoreListenerPause = true; source.bypassReverbZones = true;
            nav.voice.recordedSource = source;
            EditorUtility.SetDirty(nav.voice); EditorUtility.SetDirty(source); EditorUtility.SetDirty(library);
            AssetDatabase.SaveAssets();
            Validate();
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new Exception("Demo2を保存できません。");
            Undo.CollapseUndoOperations(group);
            EditorSceneManager.OpenScene(scene.path, OpenSceneMode.Single);
            Validate();
            Debug.Log("[PichanVoice] Recorded prompts connected, saved and reloaded. Original search and door flow preserved.");
        }
        catch { Undo.RevertAllDownToGroup(group); throw; }
    }

    [MenuItem("Tools/Memory Demo/Voice/Validate Recorded Pichan Voice")]
    public static void Validate()
    {
        var scene = SceneManager.GetActiveScene();
        var nav = scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<DoorNavigatorController>(true)).Single();
        var voice = nav.voice; var library = voice.recordings; var source = voice.recordedSource;
        if (library == null || source == null || library.allRecordings.Length != 23 || library.allRecordings.Any(x => x == null))
            throw new Exception("23本の音声またはAudioSourceが接続されていません。");
        if (source.gameObject != voice.gameObject || source.playOnAwake || source.loop || source.spatialBlend != 0)
            throw new Exception("録音音声の再生設定が不正です。");
        if (library.Resolve(DoorConversationSession.Cue.AskPlace) == null || library.Resolve(DoorConversationSession.Cue.AskMemory) == null)
            throw new Exception("場所・思い出の質問音声が未接続です。");
        if (EditorSceneManager.DetectCrossSceneReferences(scene)) throw new Exception("音声追加でシーンを跨ぐ参照ができています。");
        DoorNavigatorBuilder.Validate();
        Debug.Log("[PichanVoice] 23 audio assets, saved references and existing search buttons: PASS.");
    }
}
