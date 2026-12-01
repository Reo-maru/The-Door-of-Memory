using System;
using MemoryDoor.Demo2;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// This panel is a sibling of the conversation panel on the PC camera's own canvas.
public sealed class PcExhibitOutputPanel : MonoBehaviour
{
    private static readonly Color Background = new Color(.027f, .056f, .077f);
    private static readonly Color Control = new Color(.10f, .23f, .28f);
    private static readonly Color Accent = new Color(.47f, .88f, .79f);
    private Demo2ExhibitAudio audioOutput;
    private MemoryWindOscSender wind;
    private TMP_FontAsset font;
    private CanvasGroup conversation;
    private Slider speaker, headset, fan;
    private TMP_Text speakerValue, headsetValue, fanValue, speakerStatus, headsetStatus, fanStatus, stopLabel;
    private float refreshAt;

    public static PcExhibitOutputPanel Create(DesktopOperatorPanel pc)
    {
        var original = (RectTransform)pc.conversationPanel.transform;
        var rect = Element(original.parent, "音・風の調整", 0, 0, 1, 1);
        rect.anchorMin = original.anchorMin;
        rect.anchorMax = original.anchorMax;
        rect.pivot = original.pivot;
        rect.sizeDelta = original.sizeDelta;
        rect.anchoredPosition = original.anchoredPosition;
        var page = rect.gameObject.AddComponent<PcExhibitOutputPanel>();
        page.font = pc.stage.font;
        page.wind = pc.welcome.portal.wind;
        if (!pc.TryGetComponent(out page.audioOutput)) page.audioOutput = pc.gameObject.AddComponent<Demo2ExhibitAudio>();
        if (!pc.conversationPanel.TryGetComponent(out page.conversation))
            page.conversation = pc.conversationPanel.AddComponent<CanvasGroup>();
        rect.gameObject.AddComponent<Image>().color = Background;
        page.AddButton(original, "音・風の調整", 641, 17, 288, page.Open);
        page.Label(rect, "音・風の調整", 36, 23, 760, 55, 35);
        page.AddButton(rect, "会話に戻る", 880, 20, 268, page.Close);
        page.speaker = page.AddRow("環境音", 108, out page.speakerValue, out page.speakerStatus,
            value => Demo2ExhibitAudio.SpeakerLevel = value);
        page.AddButton(rect, "出力先を切替", 814, 98, 334, page.SwitchAmbienceOutput);
        page.AddButton(rect, "環境音の確認音", 814, 166, 334, page.audioOutput.TestSpeakers);
        page.headset = page.AddRow("ピーちゃんの声　Quest", 329, out page.headsetValue, out page.headsetStatus,
            value => Demo2ExhibitAudio.HeadsetLevel = value);
        page.AddButton(rect, "Quest 確認音", 814, 387, 334, page.audioOutput.TestHeadset);
        page.fan = page.AddRow("サーキュレーター　4台共通", 550, out page.fanValue, out page.fanStatus,
            value => { if (page.wind) page.wind.SetOperatorLevel(value); });
        var stop = page.AddButton(rect, "送風を停止", 814, 608, 334, page.ToggleWind);
        stop.interactable = page.fan.interactable = page.wind != null;
        page.stopLabel = stop.GetComponentInChildren<TMP_Text>();
        page.gameObject.SetActive(false);
        return page;
    }

    private void Open()
    {
        conversation.interactable = conversation.blocksRaycasts = false;
        gameObject.SetActive(true);
        Refresh();
    }

    public void Close()
    {
        if (gameObject.activeSelf) gameObject.SetActive(false);
    }

    private void OnDisable()
    {
        if (conversation) conversation.interactable = conversation.blocksRaycasts = true;
        if (audioOutput) audioOutput.StopTests();
    }

    private void ToggleWind()
    {
        if (!wind) return;
        if (wind.EmergencyStopped) wind.ResetWindStop(); else wind.StopWind();
        Refresh();
    }

    private void SwitchAmbienceOutput()
    {
        Demo2ExhibitAudio.UseRealtekHeadphones = !Demo2ExhibitAudio.UseRealtekHeadphones;
        Refresh();
    }

    private void Update()
    {
        if (Time.unscaledTime >= refreshAt) Refresh();
    }

    private void Refresh()
    {
        refreshAt = Time.unscaledTime + .25f;
        ShowLevel(speaker, speakerValue, Demo2ExhibitAudio.SpeakerLevel);
        ShowLevel(headset, headsetValue, Demo2ExhibitAudio.HeadsetLevel);
        ShowLevel(fan, fanValue, wind ? wind.OperatorLevel : 0f);
        speakerStatus.text = audioOutput.SpeakerStatus;
        headsetStatus.text = audioOutput.HeadsetStatus;
        if (!wind) { fanStatus.text = "ドアの送風装置が未割り当て"; return; }
        stopLabel.text = wind.EmergencyStopped ? "送風を再開" : "送風を停止";
        fanStatus.text = $"指令 {Mathf.RoundToInt(100 * wind.LastSentStrength)}%　{wind.OutputInhibitReason}\n{wind.DmxStatus}";
    }

    private static void ShowLevel(Slider slider, TMP_Text percent, float value)
    {
        int amount = Mathf.RoundToInt(value * 100);
        slider.SetValueWithoutNotify(amount);
        percent.text = amount + "%";
    }

    private Slider AddRow(string name, int y, out TMP_Text percent, out TMP_Text status, Action<float> change)
    {
        Label(transform, name, 36, y, 860, 48, 30);
        var readout = Label(transform, "", 647, y, 120, 48, 30);
        readout.alignment = TextAlignmentOptions.Right;
        percent = readout;
        var hit = Element(transform, name + " 音量・風量", 36, y + 56, 738, 62);
        hit.gameObject.AddComponent<Image>().color = Control;
        var slider = hit.gameObject.AddComponent<Slider>();
        slider.maxValue = 100;
        slider.wholeNumbers = true;
        var bar = Element(hit, "可動範囲", 0, 0, 1, 1);
        bar.anchorMin = Vector2.zero;
        bar.anchorMax = Vector2.one;
        bar.offsetMin = new Vector2(13, 0);
        bar.offsetMax = new Vector2(-13, 0);
        var fill = Element(bar, "レベル", 0, 0, 1, 1);
        fill.anchorMin = Vector2.zero;
        fill.anchorMax = Vector2.one;
        fill.offsetMin = new Vector2(0, 25);
        fill.offsetMax = new Vector2(0, -25);
        fill.gameObject.AddComponent<Image>().color = Accent;
        var knob = Element(bar, "つまみ", 0, 0, 26, 44);
        knob.pivot = new Vector2(.5f, .5f);
        knob.anchorMin = knob.anchorMax = Vector2.zero;
        knob.offsetMin = new Vector2(-13, 9);
        knob.offsetMax = new Vector2(13, -9);
        slider.handleRect = knob;
        slider.fillRect = fill;
        slider.targetGraphic = knob.gameObject.AddComponent<Image>();
        slider.onValueChanged.AddListener(n => { readout.text = n + "%"; change(n * .01f); });
        status = Label(transform, "", 36, y + 125, 1112, 82, 23);
        status.enableAutoSizing = true;
        status.fontSizeMin = 19;
        status.fontSizeMax = 23;
        return slider;
    }

    private Button AddButton(Transform parent, string title, int x, int y, int width, Action action)
    {
        var rect = Element(parent, title, x, y, width, 60);
        var button = rect.gameObject.AddComponent<Button>();
        var face = rect.gameObject.AddComponent<Image>();
        face.color = Control;
        button.targetGraphic = face;
        var caption = Label(rect, title, 4, 0, width - 8, 60, 25);
        caption.alignment = TextAlignmentOptions.Center;
        button.onClick.AddListener(() => action());
        return button;
    }

    private TMP_Text Label(Transform parent, string title, int x, int y, int width, int height, int size)
    {
        var rect = Element(parent, title.Length == 0 ? "表示値" : title, x, y, width, height);
        var label = rect.gameObject.AddComponent<TextMeshProUGUI>();
        label.font = font;
        label.fontSize = size;
        label.text = title;
        label.raycastTarget = false;
        label.alignment = TextAlignmentOptions.MidlineLeft;
        return label;
    }

    private static RectTransform Element(Transform parent, string name, int x, int y, int width, int height)
    {
        var obj = new GameObject(name, typeof(RectTransform)) { layer = parent.gameObject.layer };
        var rect = (RectTransform)obj.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
        rect.anchoredPosition = new Vector2(x, -y);
        rect.sizeDelta = new Vector2(width, height);
        return rect;
    }
}
