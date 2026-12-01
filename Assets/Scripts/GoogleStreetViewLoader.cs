using System.Collections;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

public class GoogleStreetViewLoader : MonoBehaviour
{
    [Header("表示先 UI")]
    public RawImage targetImage;

    [Header("表示先 3D")]
    public Renderer targetRenderer;

    [Header("Google API Key")]
    public string apiKey = "";

    [Header("Street View設定")]
    public string location = "Nara Park, Nara";
    public string displayName = "奈良公園";

    public int width = 640;
    public int height = 640;
    public int heading = 90;
    public int pitch = 0;
    public int fov = 90;

    [Header("UI表示")]
    public Text statusText;

    [Header("体験管理")]
    public MemoryDoorExperienceManager experienceManager;

    void Start()
    {
        LoadStreetView();
    }

    void Update()
    {
        if (Input.GetKeyDown(KeyCode.Alpha1))
        {
            location = "Nara Park, Nara";
            displayName = "奈良公園";
            heading = 90;
            LoadStreetView();
        }

        if (Input.GetKeyDown(KeyCode.Alpha2))
        {
            location = "Shibuya Crossing, Tokyo";
            displayName = "渋谷";
            heading = 0;
            LoadStreetView();
        }

        if (Input.GetKeyDown(KeyCode.Alpha3))
        {
            location = "Enoshima, Kanagawa";
            displayName = "海の見える場所";
            heading = 120;
            LoadStreetView();
        }
    }

    public void LoadFromVoiceText(string voiceText)
    {
        if (string.IsNullOrWhiteSpace(voiceText))
        {
            Debug.LogWarning("音声テキストが空です");
            return;
        }

        location = voiceText;
        displayName = voiceText;
        LoadStreetView();
    }

    public void LoadStreetView()
    {
        StartCoroutine(LoadStreetViewCoroutine());
    }

    IEnumerator LoadStreetViewCoroutine()
    {
        yield return MemoryDoorLocalSecrets.EnsureLoaded();
        string resolvedApiKey = MemoryDoorLocalSecrets.GoogleApiKeyFor(this, apiKey);
        if (string.IsNullOrWhiteSpace(resolvedApiKey))
        {
            if (statusText != null) statusText.text = "Street ViewのAPIキーをローカル設定に設定してください";
            yield break;
        }
        string url =
            "https://maps.googleapis.com/maps/api/streetview" +
            "?size=" + width + "x" + height +
            "&location=" + UnityWebRequest.EscapeURL(location) +
            "&heading=" + heading +
            "&pitch=" + pitch +
            "&fov=" + fov +
            "&key=" + UnityWebRequest.EscapeURL(resolvedApiKey);

        if (statusText != null)
        {
            statusText.text = "記憶を検索中：" + displayName;
        }

        UnityWebRequest request = UnityWebRequestTexture.GetTexture(url);
        yield return request.SendWebRequest();

        if (request.result != UnityWebRequest.Result.Success)
        {
            Debug.LogError("Street View取得失敗: HTTP " + request.responseCode);

            if (statusText != null)
            {
                statusText.text = "取得失敗：" + request.error;
            }

            yield break;
        }

        Texture2D texture = DownloadHandlerTexture.GetContent(request);

        if (targetImage != null)
        {
            targetImage.texture = texture;
        }

        if (targetRenderer != null)
        {
            targetRenderer.material.mainTexture = texture;
        }

        if (statusText != null)
        {
            statusText.text = "扉を開けてください：" + displayName;
        }

        Debug.Log("Street View取得成功: " + displayName);

        if (experienceManager != null)
        {
            experienceManager.OnPlaceLoaded(displayName);
        }
    }
}
