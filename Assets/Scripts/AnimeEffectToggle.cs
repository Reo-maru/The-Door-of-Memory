using UnityEngine;
using UnityEngine.UI;

public class AnimeEffectToggle : MonoBehaviour
{
    [Header("アニメ調マテリアル")]
    public Material animeMaterial;

    [Header("UI表示")]
    public Text modeText;

    private bool isAnime = true;

    void Start()
    {
        SetAnime(true);
    }

    void Update()
    {
        if (Input.GetKeyDown(KeyCode.Space))
        {
            isAnime = !isAnime;
            SetAnime(isAnime);
        }
    }

    void SetAnime(bool enabled)
    {
        if (animeMaterial == null) return;

        animeMaterial.SetFloat("_Intensity", enabled ? 0.85f : 0f);

        if (modeText != null)
        {
            modeText.text = enabled ? "現在：アニメ化された記憶" : "現在：現実映像";
        }

        Debug.Log(enabled ? "Anime Effect ON" : "Anime Effect OFF");
    }
}