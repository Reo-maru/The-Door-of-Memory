using System;
using System.Collections;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

public class VoicePlaceRecognizer : MonoBehaviour
{
    [Header("Google Speech API Key")]
    public string apiKey = "";

    [Header("Street View Loader")]
    public GoogleStreetViewLoader streetViewLoader;
    [Header("体験管理")]
    public MemoryDoorExperienceManager experienceManager;
    [Header("UI表示")]
    public Text statusText;

    [Header("録音設定")]
    public int recordingSeconds = 3;
    public int sampleRate = 44100;

    private AudioClip recordedClip;
    private bool isRecording = false;

    void Update()
    {
        // Vキーで音声入力開始
        if (Input.GetKeyDown(KeyCode.V))
        {
            StartVoiceInput();
        }
    }

    public void StartVoiceInput()
    {
        if (isRecording) return;

        if (Microphone.devices.Length == 0)
        {
            Debug.LogError("マイクが見つかりません");

            if (statusText != null)
            {
                statusText.text = "マイクが見つかりません";
            }

            return;
        }

        StartCoroutine(RecordAndRecognize());
    }

    IEnumerator RecordAndRecognize()
    {
        isRecording = true;

        if (statusText != null)
        {
            statusText.text = "行きたい場所を話してください";
        }

        string micName = Microphone.devices[0];

        Debug.Log("使用マイク: " + micName);

        recordedClip = Microphone.Start(micName, false, recordingSeconds, sampleRate);

        yield return new WaitForSeconds(recordingSeconds);

        Microphone.End(micName);

        Debug.Log("録音周波数: " + recordedClip.frequency);
        Debug.Log("録音チャンネル数: " + recordedClip.channels);
        Debug.Log("録音サンプル数: " + recordedClip.samples);

        if (statusText != null)
        {
            statusText.text = "音声を認識中...";
        }

        byte[] wavData = WavUtility.FromAudioClip(recordedClip);
        string base64Audio = Convert.ToBase64String(wavData);

        yield return StartCoroutine(SendToGoogleSpeech(base64Audio));

        isRecording = false;
    }

    IEnumerator SendToGoogleSpeech(string base64Audio)
    {
        yield return MemoryDoorLocalSecrets.EnsureLoaded();
        string resolvedApiKey = MemoryDoorLocalSecrets.GoogleApiKeyFor(this, apiKey);
        if (string.IsNullOrWhiteSpace(resolvedApiKey))
        {
            Debug.LogError("Google Speech API Key が空です");

            if (statusText != null)
            {
                statusText.text = "APIキーが設定されていません";
            }

            yield break;
        }

        string url = "https://speech.googleapis.com/v1/speech:recognize?key=" + UnityWebRequest.EscapeURL(resolvedApiKey);

        string json =
            "{"
            + "\"config\":{"
            + "\"encoding\":\"LINEAR16\","
            + "\"sampleRateHertz\":" + recordedClip.frequency + ","
            + "\"languageCode\":\"ja-JP\","
            + "\"enableAutomaticPunctuation\":false"
            + "},"
            + "\"audio\":{"
            + "\"content\":\"" + base64Audio + "\""
            + "}"
            + "}";

        byte[] bodyRaw = Encoding.UTF8.GetBytes(json);

        UnityWebRequest request = new UnityWebRequest(url, "POST");
        request.uploadHandler = new UploadHandlerRaw(bodyRaw);
        request.downloadHandler = new DownloadHandlerBuffer();
        request.SetRequestHeader("Content-Type", "application/json");

        yield return request.SendWebRequest();

        if (request.result != UnityWebRequest.Result.Success)
        {
            Debug.LogError("音声認識失敗: HTTP " + request.responseCode);

            if (statusText != null)
            {
                statusText.text = "音声認識に失敗しました";
            }

            yield break;
        }

        string response = request.downloadHandler.text;
        Debug.Log("Google Speech レスポンス: " + response);

        string transcript = ExtractTranscript(response);

        if (string.IsNullOrEmpty(transcript))
        {
            if (statusText != null)
            {
                statusText.text = "場所を聞き取れませんでした";
            }

            Debug.LogWarning("認識結果が空でした");
            yield break;
        }

        transcript = transcript.Trim();

        if (statusText != null)
        {
            statusText.text = "検索中：" + transcript;
        }

        Debug.Log("認識された場所: " + transcript);

        if (streetViewLoader != null)
        {
            streetViewLoader.LoadFromVoiceText(transcript);
        }
        else
        {
            Debug.LogError("Street View Loader が設定されていません");

            if (statusText != null)
            {
                statusText.text = "Street View Loaderが未設定です";
            }
        }
    }

    string ExtractTranscript(string json)
    {
        try
        {
            SpeechResponse response = JsonUtility.FromJson<SpeechResponse>(json);

            if (response.results != null &&
                response.results.Length > 0 &&
                response.results[0].alternatives != null &&
                response.results[0].alternatives.Length > 0)
            {
                return response.results[0].alternatives[0].transcript;
            }
        }
        catch (Exception e)
        {
            Debug.LogError("音声認識結果の解析に失敗: " + e.Message);
        }

        return "";
    }

    [Serializable]
    public class SpeechResponse
    {
        public SpeechResult[] results;
    }

    [Serializable]
    public class SpeechResult
    {
        public SpeechAlternative[] alternatives;
    }

    [Serializable]
    public class SpeechAlternative
    {
        public string transcript;
        public float confidence;
    }
}
