using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>デモUIの進行管理。既存の検索・演出処理には介入しません。</summary>
public class MemoryGameManager : MonoBehaviour
{
    public const int RequiredFragments = 3;
    public TMP_Text fragmentCountText;
    public GameObject completionDisplay;
    public TMP_Text statusText;

    private readonly HashSet<MemoryFragment> collected = new HashSet<MemoryFragment>();
    private bool restarting;
    public int CollectedCount => collected.Count;
    public bool IsComplete => CollectedCount >= RequiredFragments;

    private void Awake() => RefreshUI();

    public bool TryCollect(MemoryFragment fragment)
    {
        if (fragment == null || restarting || IsComplete || !collected.Add(fragment))
            return false;
        RefreshUI();
        return true;
    }

    private void RefreshUI()
    {
        if (fragmentCountText != null)
            fragmentCountText.text = $"記憶のかけら {CollectedCount} / {RequiredFragments}";
        if (completionDisplay != null)
            completionDisplay.SetActive(IsComplete);
    }

    // シーン全体を再ロードし、入力・取得物・移動・演出を初期状態に戻します。
    public void RestartDemo()
    {
        if (restarting) return;
        Scene scene = gameObject.scene;
        if (string.IsNullOrEmpty(scene.path))
        {
            if (statusText != null) statusText.text = "先にシーンを保存してください";
            return;
        }
#if UNITY_EDITOR
        restarting = true;
        UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
            scene.path, new LoadSceneParameters(LoadSceneMode.Single));
#else
        if (!Application.CanStreamedLevelBeLoaded(scene.path))
        {
            if (statusText != null) statusText.text = "Build Profiles の Scene List にこのシーンを追加してください";
            return;
        }
        restarting = true;
        SceneManager.LoadScene(scene.path, LoadSceneMode.Single);
#endif
    }
}
