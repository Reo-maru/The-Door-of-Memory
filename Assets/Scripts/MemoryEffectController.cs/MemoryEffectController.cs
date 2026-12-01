using UnityEngine;

public class MemoryEffectController : MonoBehaviour
{
    [Header("Lighting")]
    public Light sun;

    public enum TimeStyle
    {
        Day,
        Sunset,
        Night
    }

    [Header("時間帯")]
    public TimeStyle timeStyle = TimeStyle.Day;

    private TimeStyle lastTimeStyle;
    private Light weatherSun;
    private Color clearSunColor;
    private float clearIntensity, clearShadowStrength, cloudCover;
    private Quaternion clearRotation;
    private float summerSun, summerElevation;

    void Start()
    {
        lastTimeStyle = timeStyle;
        ApplyEffect();
    }

    void Update()
    {
        // InspectorでTime Styleが変更されたら自動反映
        if (timeStyle != lastTimeStyle)
        {
            ApplyEffect();
            lastTimeStyle = timeStyle;
        }
    }

    public void ApplyEffect()
    {
        Shader.SetGlobalFloat("_MemoryTimeOfDay", (float)timeStyle);
        if (sun == null)
        {
            Debug.LogWarning("Directional Lightが設定されていません");
            return;
        }

        bool illustrated = RenderSettings.skybox != null && RenderSettings.skybox.shader.name == "Memory/Illustrated Sky";
        if (weatherSun != sun)
        {
            weatherSun = sun;
            clearShadowStrength = sun.shadowStrength;
        }
        switch (timeStyle)
        {
            case TimeStyle.Day:
                sun.transform.rotation =
                    Quaternion.Euler(illustrated ? 38f : 50f, illustrated ? 68f : -30f, 0f);

                sun.intensity = illustrated ? 1.22f : 1.0f;
                if (illustrated) sun.color = new Color(1f, .96f, .89f);
                RenderSettings.ambientIntensity = 1.0f;
                break;


            case TimeStyle.Sunset:
                sun.transform.rotation =
                    Quaternion.Euler(10f, illustrated ? 68f : -30f, 0f);

                sun.intensity = 0.45f;
                if (illustrated) sun.color = new Color(1f, .73f, .53f);
                RenderSettings.ambientIntensity = 0.55f;
                break;


            case TimeStyle.Night:
                sun.transform.rotation =
                    Quaternion.Euler(-10f, -30f, 0f);

                sun.intensity = 0.08f;
                if (illustrated) sun.color = new Color(.64f, .76f, 1f);
                RenderSettings.ambientIntensity = 0.15f;
                break;
        }

        clearIntensity = sun.intensity;
        clearSunColor = sun.color;
        clearRotation = sun.transform.rotation;
        ApplyCloudLight();
        Debug.Log("時間帯を変更しました：" + timeStyle);
    }

    public void SetWeatherCloudCover(float cover)
    {
        if (Mathf.Approximately(cloudCover, cover)) return;
        cloudCover = cover;
        if (weatherSun && weatherSun == sun) ApplyCloudLight();
    }

    public void SetSeasonalSun(float strength, float elevation)
    {
        if (Mathf.Approximately(summerSun, strength) && Mathf.Approximately(summerElevation, elevation)) return;
        summerSun = Mathf.Clamp01(strength);
        summerElevation = elevation;
        if (weatherSun && weatherSun == sun) ApplyCloudLight();
    }

    public void ApplyTimeFromMemory(string text, bool startNewMemory = false)
    {
        text = text ?? "";
        if (text.Contains("夜")) SetNight();
        else if (text.Contains("夕方") || text.Contains("夕暮れ") || text.Contains("夕焼け") || text.Contains("日没"))
            SetSunset();
        else if (startNewMemory || text.Contains("昼") || text.Contains("日中") || text.Contains("朝"))
            SetDay();
    }

    private void ApplyCloudLight()
    {
        float daylight = timeStyle == TimeStyle.Day ? summerSun : 0f;
        float direct = daylight * (1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(cloudCover * 1.4f)));
        // In the east/up/north city frame a midday sun to the south casts shadows northward.
        sun.transform.rotation = daylight > 0f ? Quaternion.Euler(summerElevation, 0f, 0f) : clearRotation;
        sun.shadowStrength = Mathf.Lerp(clearShadowStrength, 1f, direct) * (1f - .83f * cloudCover);
        sun.intensity = clearIntensity * (1f + .52f * direct) * (1f - .42f * cloudCover);
        var sunlight = Color.Lerp(clearSunColor, new Color(1f, .985f, .94f), direct);
        sun.color = Color.Lerp(sunlight, new Color(.82f, .87f, 1f), cloudCover * .58f);
        Shader.SetGlobalFloat("_MemorySummerSun", direct);
        Shader.SetGlobalVector("_MemorySummerSunDirection", -sun.transform.forward);
    }

    // 後からAIやUIから直接呼ぶための関数
    public void SetDay()
    {
        timeStyle = TimeStyle.Day;
        ApplyEffect();
        lastTimeStyle = timeStyle;
    }

    public void SetSunset()
    {
        timeStyle = TimeStyle.Sunset;
        ApplyEffect();
        lastTimeStyle = timeStyle;
    }

    public void SetNight()
    {
        timeStyle = TimeStyle.Night;
        ApplyEffect();
        lastTimeStyle = timeStyle;
    }
}
