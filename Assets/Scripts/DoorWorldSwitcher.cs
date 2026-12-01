using UnityEngine;

public class DoorWorldSwitcher : MonoBehaviour
{
    [Header("切り替える対象")]
    public GameObject beforeWorld;
    public GameObject animeWorld;

    [Header("プレイヤー移動先")]
    public Transform teleportPoint;

    private bool hasEntered = false;

    private void Start()
    {
        if (beforeWorld != null) beforeWorld.SetActive(true);
        if (animeWorld != null) animeWorld.SetActive(false);
    }

    private void OnTriggerEnter(Collider other)
    {
        if (hasEntered) return;

        if (other.CompareTag("Player"))
        {
            hasEntered = true;
            EnterAnimeWorld(other.transform);
        }
    }

    private void EnterAnimeWorld(Transform player)
    {
        if (beforeWorld != null) beforeWorld.SetActive(false);
        if (animeWorld != null) animeWorld.SetActive(true);

        if (teleportPoint != null)
        {
            player.position = teleportPoint.position;
            player.rotation = teleportPoint.rotation;
        }

        Debug.Log("アニメ世界に入りました");
    }
}