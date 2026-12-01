using TMPro;
using UnityEngine;

public class MemoryTextInterpreter : MonoBehaviour
{
    [Header("入力")]
    public TMP_InputField memoryInput;

    [Header("演出")]
    public MemoryEffectController timeController;
    public MemoryMoodController moodController;
    public MemoryWeatherController weather;

    [Header("表示")]
    public TMP_Text statusText;

    public void ApplyFromText()
    {
        if (memoryInput == null)
        {
            Debug.LogWarning("MemoryInputが設定されていません");
            return;
        }

        string text = memoryInput.text;
        if (weather != null) weather.ApplyMemory(text);
        timeController.ApplyTimeFromMemory(text, startNewMemory: true);

        if (string.IsNullOrWhiteSpace(text))
        {
            Debug.Log("記憶文が空です");
            return;
        }

        string detectedTime = timeController.timeStyle.ToString();

        // --------------------------
        // 感情
        // --------------------------

        string detectedMood = "Nostalgic";

        if (
            text.Contains("寂しい") ||
            text.Contains("さみしい") ||
            text.Contains("孤独") ||
            text.Contains("切ない") ||
            text.Contains("悲しい")
        )
        {
            moodController.SetLonely();
            detectedMood = "Lonely";
        }
        else if (
            text.Contains("明るい") ||
            text.Contains("楽しい") ||
            text.Contains("嬉しい") ||
            text.Contains("幸せ")
        )
        {
            moodController.SetBright();
            detectedMood = "Bright";
        }
        else if (
            text.Contains("懐かしい") ||
            text.Contains("なつかしい") ||
            text.Contains("昔") ||
            text.Contains("思い出")
        )
        {
            moodController.SetNostalgic();
            detectedMood = "Nostalgic";
        }

        Debug.Log(
            $"記憶解析：Time={detectedTime} / Mood={detectedMood}"
        );

        if (statusText != null)
        {
            statusText.text =
                $"時間：{detectedTime}\n感情：{detectedMood}";
            if (weather != null) statusText.text += "\n情景：" + weather.SceneLabel;
        }
    }
}
