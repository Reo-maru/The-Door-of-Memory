using UnityEngine;
using UnityEngine.UI;

public class MemoryDoorExperienceManager : MonoBehaviour
{
    public enum ExperienceState
    {
        WaitingForVoice,   // 音声入力待ち
        Listening,         // 音声入力中
        SearchingPlace,    // 場所検索中
        WaitingForDoor,    // ドアを開ける待ち
        InsideMemory,      // 記憶の場所の中
        Returning          // 戻り中
    }

    [Header("現在の状態")]
    public ExperienceState currentState = ExperienceState.WaitingForVoice;

    [Header("音声認識")]
    public VoicePlaceRecognizer voiceRecognizer;

    [Header("Street View")]
    public GoogleStreetViewLoader streetViewLoader;

    [Header("UI表示")]
    public Text statusText;

    [Header("表示する世界")]
    public GameObject waitingWorld;
    public GameObject memoryWorld;

    [Header("移動先")]
    public Transform startPoint;
    public Transform memoryPoint;

    [Header("体験者")]
    public Transform player;

    private string currentPlaceName = "";

    void Start()
    {
        ResetExperience();
    }

    void Update()
    {
        // Vキー：音声入力開始
        if (Input.GetKeyDown(KeyCode.V))
        {
            StartVoiceInput();
        }

        // Enterキー：仮でドアを開けて通った扱い
        if (Input.GetKeyDown(KeyCode.Return))
        {
            EnterDoor();
        }

        // Backspaceキー：仮で戻る扱い
        if (Input.GetKeyDown(KeyCode.Backspace))
        {
            ReturnThroughDoor();
        }

        // Rキー：リセット
        if (Input.GetKeyDown(KeyCode.R))
        {
            ResetExperience();
        }
    }

    public void StartVoiceInput()
    {
        if (currentState != ExperienceState.WaitingForVoice)
        {
            return;
        }

        currentState = ExperienceState.Listening;

        if (statusText != null)
        {
            statusText.text = "行きたい場所を話してください";
        }

        if (voiceRecognizer != null)
        {
            voiceRecognizer.StartVoiceInput();
        }
        else
        {
            Debug.LogError("VoiceRecognizer が設定されていません");
        }
    }

    public void OnPlaceRecognized(string placeName)
    {
        currentPlaceName = placeName;

        currentState = ExperienceState.SearchingPlace;

        if (statusText != null)
        {
            statusText.text = "記憶を検索中：" + currentPlaceName;
        }
    }

    public void OnPlaceLoaded(string placeName)
    {
        currentPlaceName = placeName;

        currentState = ExperienceState.WaitingForDoor;

        if (statusText != null)
        {
            statusText.text = "扉を開けてください：" + currentPlaceName;
        }
    }

    public void EnterDoor()
    {
        if (currentState != ExperienceState.WaitingForDoor)
        {
            return;
        }

        currentState = ExperienceState.InsideMemory;

        if (waitingWorld != null)
        {
            waitingWorld.SetActive(false);
        }

        if (memoryWorld != null)
        {
            memoryWorld.SetActive(true);
        }

        if (player != null && memoryPoint != null)
        {
            player.position = memoryPoint.position;
            player.rotation = memoryPoint.rotation;
        }

        if (statusText != null)
        {
            statusText.text = "現在地：" + currentPlaceName;
        }

        Debug.Log("記憶の場所に入りました：" + currentPlaceName);
    }

    public void ReturnThroughDoor()
    {
        if (currentState != ExperienceState.InsideMemory)
        {
            return;
        }

        currentState = ExperienceState.Returning;

        if (statusText != null)
        {
            statusText.text = "元の場所へ戻ります";
        }

        ResetExperience();
    }

    public void ResetExperience()
    {
        currentState = ExperienceState.WaitingForVoice;
        currentPlaceName = "";

        if (waitingWorld != null)
        {
            waitingWorld.SetActive(true);
        }

        if (memoryWorld != null)
        {
            memoryWorld.SetActive(false);
        }

        if (player != null && startPoint != null)
        {
            player.position = startPoint.position;
            player.rotation = startPoint.rotation;
        }

        if (statusText != null)
        {
            statusText.text = "行きたい場所を話してください";
        }

        Debug.Log("体験をリセットしました");
    }
}