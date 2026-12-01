using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

public class MemoryMoodController : MonoBehaviour
{
    public Volume memoryVolume;
    [Tooltip("PLATEAU版の建物補正。未設定または無効な場合は従来の感情表現を維持。")]
    public PlateauTextureAppearance textureAppearance;

    public enum MoodStyle
    {
        Nostalgic,
        Lonely,
        Bright
    }

    public MoodStyle moodStyle = MoodStyle.Nostalgic;

    private MoodStyle lastMoodStyle;

    private ColorAdjustments colorAdjustments;
    private WhiteBalance whiteBalance;
    private Vignette vignette;

    void Start()
    {
        if (memoryVolume == null)
        {
            Debug.LogWarning("MemoryVolumeが設定されていません");
            return;
        }

        VolumeProfile profile = memoryVolume.profile;

        profile.TryGet(out colorAdjustments);
        profile.TryGet(out whiteBalance);
        profile.TryGet(out vignette);

        EnableOverrides();

        lastMoodStyle = moodStyle;
        ApplyMood();
    }

    void Update()
    {
        if (moodStyle != lastMoodStyle)
        {
            ApplyMood();
            lastMoodStyle = moodStyle;
        }
    }

    void EnableOverrides()
    {
        if (colorAdjustments != null)
        {
            colorAdjustments.postExposure.overrideState = true;
            colorAdjustments.contrast.overrideState = true;
            colorAdjustments.saturation.overrideState = true;
        }

        if (whiteBalance != null)
        {
            whiteBalance.temperature.overrideState = true;
            whiteBalance.tint.overrideState = true;
        }

        if (vignette != null)
        {
            vignette.intensity.overrideState = true;
            vignette.smoothness.overrideState = true;
        }
    }

    public void ApplyMood()
    {
        if (colorAdjustments == null ||
            whiteBalance == null ||
            vignette == null)
        {
            return;
        }

        switch (moodStyle)
        {
            case MoodStyle.Nostalgic:

                colorAdjustments.postExposure.value = -0.2f;
                colorAdjustments.contrast.value = -5f;
                colorAdjustments.saturation.value = -15f;

                whiteBalance.temperature.value = 20f;
                whiteBalance.tint.value = 5f;

                vignette.intensity.value = 0.15f;
                vignette.smoothness.value = 0.3f;

                break;


            case MoodStyle.Lonely:

                colorAdjustments.postExposure.value = -0.5f;
                colorAdjustments.contrast.value = 10f;
                colorAdjustments.saturation.value = -35f;

                whiteBalance.temperature.value = -25f;
                whiteBalance.tint.value = -5f;

                vignette.intensity.value = 0.3f;
                vignette.smoothness.value = 0.4f;

                break;


            case MoodStyle.Bright:

                colorAdjustments.postExposure.value = 0.3f;
                colorAdjustments.contrast.value = 5f;
                colorAdjustments.saturation.value = 10f;

                whiteBalance.temperature.value = 5f;
                whiteBalance.tint.value = 0f;

                vignette.intensity.value = 0.05f;
                vignette.smoothness.value = 0.2f;

                break;
        }

        if (textureAppearance != null && textureAppearance.isActiveAndEnabled && textureAppearance.preserveMoodColors)
        {
            // 時間帯・色温度・周辺減光は残し、元写真の色を落としすぎない。
            if (colorAdjustments.saturation.value < 0) colorAdjustments.saturation.value *= 0.4f;
            colorAdjustments.contrast.value = Mathf.Max(8, colorAdjustments.contrast.value + 8);
        }
        Debug.Log("記憶の感情表現を変更：" + moodStyle);
    }

    public void SetNostalgic()
    {
        moodStyle = MoodStyle.Nostalgic;
        ApplyMood();
        lastMoodStyle = moodStyle;
    }

    public void SetLonely()
    {
        moodStyle = MoodStyle.Lonely;
        ApplyMood();
        lastMoodStyle = moodStyle;
    }

    public void SetBright()
    {
        moodStyle = MoodStyle.Bright;
        ApplyMood();
        lastMoodStyle = moodStyle;
    }
}
