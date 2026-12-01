using UnityEngine;

public class ReturnTriggerWorldSwitcher : MonoBehaviour
{
    [Header("最初の世界")]
    public GameObject waitingWorld;

    [Header("気球の世界")]
    public GameObject balloonWorld;

    [Header("戻れるようになるまでの秒数")]
    public float enableDelay = 1.0f;

    private float startTime;

    void OnEnable()
    {
        startTime = Time.time;
    }

    private void OnTriggerEnter(Collider other)
    {
        if (Time.time - startTime < enableDelay)
        {
            Debug.Log("まだ戻りTriggerは無効です");
            return;
        }

        Debug.Log("戻るTriggerに入りました：" + other.name);

        if (!other.CompareTag("Player"))
        {
            return;
        }

        ReturnToWaitingWorld();
    }

    void ReturnToWaitingWorld()
    {
        if (waitingWorld != null)
        {
            waitingWorld.SetActive(true);
        }

        if (balloonWorld != null)
        {
            balloonWorld.SetActive(false);
        }

        Debug.Log("最初の世界に戻りました");
    }
}