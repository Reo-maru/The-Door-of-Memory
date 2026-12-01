using UnityEngine;

public class DoorTriggerWorldSwitcher : MonoBehaviour
{
    [Header("切り替える空間")]
    public GameObject waitingWorld;
    public GameObject destinationWorld;

    [Header("戻るキー")]
    public KeyCode resetKey = KeyCode.R;

    private bool isDestinationActive = false;

    private void Start()
    {
        ShowWaitingWorld();
    }

    private void Update()
    {
        if (Input.GetKeyDown(resetKey))
        {
            ShowWaitingWorld();
        }
    }

    private void OnTriggerEnter(Collider other)
    {
        Debug.Log(
            "ドアTrigger接触：" +
            other.name +
            " / Tag：" +
            other.tag
        );

        if (isDestinationActive)
        {
            return;
        }

        if (!other.CompareTag("Player"))
        {
            return;
        }

        ShowDestinationWorld();
    }

    private void ShowDestinationWorld()
    {
        isDestinationActive = true;

        if (waitingWorld != null)
        {
            waitingWorld.SetActive(false);
        }

        if (destinationWorld != null)
        {
            destinationWorld.SetActive(true);
        }

        Debug.Log("選択した目的地へ切り替えました");
    }

    public void ShowWaitingWorld()
    {
        isDestinationActive = false;

        if (waitingWorld != null)
        {
            waitingWorld.SetActive(true);
        }

        if (destinationWorld != null)
        {
            destinationWorld.SetActive(false);
        }

        Debug.Log("最初の部屋へ戻りました");
    }
}