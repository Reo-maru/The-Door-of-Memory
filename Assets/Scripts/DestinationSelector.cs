using UnityEngine;

public class DestinationSelector : MonoBehaviour
{
    public enum Destination
    {
        OsakaCastle,
        Shibuya
    }

    [Header("目的地World")]
    public GameObject osakaCastleWorld;
    public GameObject shibuyaWorld;

    [Header("目的地全体")]
    public GameObject destinationWorld;

    [Header("現在選ばれている目的地")]
    public Destination selectedDestination = Destination.OsakaCastle;

    private void Start()
    {
        HideAll();
        Debug.Log("初期目的地：大阪城");
    }

    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.Alpha1) ||
            Input.GetKeyDown(KeyCode.Keypad1))
        {
            SelectOsakaCastle();
        }

        if (Input.GetKeyDown(KeyCode.Alpha2) ||
            Input.GetKeyDown(KeyCode.Keypad2))
        {
            SelectShibuya();
        }
    }

    public void SelectOsakaCastle()
    {
        selectedDestination = Destination.OsakaCastle;
        ShowSelectedDestination();
        Debug.Log("目的地を大阪城に切り替えました");
    }

    public void SelectShibuya()
    {
        selectedDestination = Destination.Shibuya;
        ShowSelectedDestination();
        Debug.Log("目的地を渋谷に切り替えました");
    }

    public void ShowSelectedDestination()
    {
        HideAll();

        if (selectedDestination == Destination.OsakaCastle)
        {
            if (osakaCastleWorld != null)
            {
                osakaCastleWorld.SetActive(true);
            }
        }

        if (selectedDestination == Destination.Shibuya)
        {
            if (shibuyaWorld != null)
            {
                shibuyaWorld.SetActive(true);
            }
        }
    }

    public void HideAll()
    {
        if (osakaCastleWorld != null)
        {
            osakaCastleWorld.SetActive(false);
        }

        if (shibuyaWorld != null)
        {
            shibuyaWorld.SetActive(false);
        }
    }
}