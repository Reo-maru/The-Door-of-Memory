using UnityEngine;

/// <summary>3Dトリガーで取得するかけら。外部イベントから Collect() も呼べます。</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(SphereCollider))]
public class MemoryFragment : MonoBehaviour
{
    public MemoryGameManager gameManager;
    [Tooltip("プレイヤーのルート。設定するとタグより優先されます。")]
    public Transform collectorRoot;
    public string collectorTag = "Player";
    private bool collected;

    private void Reset()
    {
        GetComponent<SphereCollider>().isTrigger = true;
    }

    private void OnTriggerEnter(Collider other)
    {
        bool matches = collectorRoot != null
            ? other.transform == collectorRoot || other.transform.IsChildOf(collectorRoot)
            : HasCollectorTag(other.transform);
        if (matches) Collect();
    }

    private bool HasCollectorTag(Transform candidate)
    {
        // 子Colliderを持つプレイヤーも判定します。
        while (candidate != null)
        {
            if (candidate.CompareTag(collectorTag)) return true;
            candidate = candidate.parent;
        }
        return false;
    }

    [ContextMenu("Collect (Play Mode)")]
    public void Collect()
    {
        if (!Application.isPlaying || collected) return;
        if (gameManager == null)
        {
            foreach (var manager in FindObjectsByType<MemoryGameManager>(FindObjectsSortMode.None))
            {
                if (manager.gameObject.scene != gameObject.scene) continue;
                if (gameManager != null)
                {
                    Debug.LogError("MemoryGameManager が複数あります。Inspectorで指定してください。", this);
                    gameManager = null;
                    return;
                }
                gameManager = manager;
            }
        }
        if (gameManager == null || !gameManager.TryCollect(this)) return;
        collected = true;
        gameObject.SetActive(false);
    }
}
