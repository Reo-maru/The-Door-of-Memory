using System;
using System.Collections;
using System.Linq;
using CesiumForUnity;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Demo2を保持したまま街を追加ロードし、保存できないシーン間参照を実行時に接続する。</summary>
public sealed class MemoryWorldLoader : MonoBehaviour
{
    public const string DefaultWorldPath = "Assets/Scenes/MemoryWorld.unity";
    public string worldScenePath = DefaultWorldPath;
    public CesiumGeoreference sharedCoordinates;
    public PlaceSearchMover mover;
    public DemoFlowController flow;
    public PlateauDemoSource source;
    public MemoryMoodController mood;
    public TrackedDoorPortal portal;
    public bool IsReady { get; private set; }
    public bool IsLoading { get; private set; }
    public string Status { get; private set; } = "街シーンの準備待ち";
    public MemoryWorldContent World { get; private set; }

    private void OnEnable() => SceneManager.sceneUnloaded += SceneUnloaded;
    private void Start() => RequestLoad();
    public void RequestLoad()
    {
        if (IsReady || IsLoading || !isActiveAndEnabled) return;
        StartCoroutine(Load());
    }
    private IEnumerator Load()
    {
        IsLoading = true; Status = "街シーンを裏で準備しています";
        var scene = SceneManager.GetSceneByPath(worldScenePath);
        if (!scene.isLoaded)
        {
            if (!Application.CanStreamedLevelBeLoaded(worldScenePath))
            { Fail("MemoryWorldがScene Listにありません。Scene Splitの設定を確認してください。"); yield break; }
            AsyncOperation operation = null;
            try { operation = SceneManager.LoadSceneAsync(worldScenePath, LoadSceneMode.Additive); }
            catch (Exception e) { Fail("街シーンの読み込みに失敗しました：" + e.GetType().Name); }
            if (operation == null) { if (IsLoading) Fail("街シーンを読み込めませんでした"); yield break; }
            while (!operation.isDone) yield return null;
            scene = SceneManager.GetSceneByPath(worldScenePath);
        }
        try
        {
            var worlds = scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<MemoryWorldContent>(true)).ToArray();
            if (worlds.Length != 1) throw new InvalidOperationException("MemoryWorldContent must be unique");
            Connect(worlds[0]);
            Status = "街シーン準備完了。場所と思い出を入力できます";
            IsLoading = false; IsReady = true;
            Debug.Log("[MemoryWorld] Additive scene connected. Demo2 remains active; city stays hidden until entry.");
        }
        catch (Exception e) { Fail("街シーンの接続に失敗しました：" + e.GetType().Name); }
    }

    private void Connect(MemoryWorldContent world)
    {
        if (sharedCoordinates == null || mover == null || flow == null || source == null || mood == null || portal == null ||
            world.georeference == null || world.cameraManager == null || world.surface == null || world.city == null)
            throw new InvalidOperationException("Missing scene connection");
        World = world;
        world.Connect(sharedCoordinates, portal.cityCamera);
        mover.surfaceTileset = world.surface;
        flow.cityTileset = world.city;
        source.originalSurface = world.originalSurface; source.originalCity = world.originalCity;
        source.plateauRoot = world.plateauRoot; source.terrain = world.terrain; source.buildings = world.buildings;
        mood.textureAppearance = world.appearance;
        mood.ApplyMood();
    }

    private void Fail(string message)
    {
        IsReady = IsLoading = false; Status = message;
        if (portal != null) portal.SuspendEntryForConversation();
        if (mover != null && mover.statusText != null) mover.statusText.text = message;
        Debug.LogError("[MemoryWorld] " + message);
    }
    private void SceneUnloaded(Scene scene)
    {
        if (scene.path != worldScenePath) return;
        IsReady = false; World = null; Status = "街シーンが閉じられました。次の検索時に読み直します";
        ClearConnections();
        if (portal != null) portal.SuspendEntryForConversation();
    }
    private void ClearConnections()
    {
        if (mover != null) mover.surfaceTileset = null;
        if (flow != null) flow.cityTileset = null;
        if (source != null)
        { source.originalSurface = source.originalCity = source.terrain = source.buildings = null; source.plateauRoot = null; }
        if (mood != null) mood.textureAppearance = null;
    }
    private void OnDisable()
    {
        SceneManager.sceneUnloaded -= SceneUnloaded;
        if (World != null) World.Disconnect();
        IsLoading = IsReady = false;
    }
}
