using System;

/// <summary>外部APIを使わない日本語キーワード判定。実際の気象や回転数を推定するものではない。</summary>
public static class MemoryWindRules
{
    public static float Evaluate(string memory, MemoryMoodController.MoodStyle mood, float fallback, out string reason)
    {
        string text = (memory ?? "").Normalize();
        // 明示的な無風・室内を優先し、海などの語が同居しても風を出さない。
        if (Has(text, "無風", "風がない", "風はない", "風もない", "風がなかった", "風のない", "風を感じない",
            "風が吹かない", "室内", "部屋", "教室", "図書館", "家の中"))
        { reason = "無風・室内"; return 0; }
        if (Has(text, "台風", "嵐", "暴風", "強風", "強い風", "風が強", "風の強"))
        { reason = "強い風の記憶"; return 0.3f; }
        if (Has(text, "そよ風", "微風", "優しい風", "やさしい風", "穏やかな風", "おだやかな風"))
        { reason = "そよ風"; return 0.1f; }
        if (Has(text, "海辺", "海岸", "砂浜", "潮風", "浜辺", "ビーチ", "海に", "海で", "海へ", "海沿い"))
        { reason = "海辺の風"; return 0.25f; }
        if (Has(text, "山頂", "高原", "草原", "屋上", "橋の上"))
        { reason = "開けた場所の風"; return 0.22f; }
        if (Has(text, "公園", "木陰", "森林", "林の中", "森の中", "散歩"))
        { reason = "緑の中の風"; return 0.12f; }
        if (string.IsNullOrWhiteSpace(text)) { reason = "標準の風"; return fallback; }
        if (mood == MemoryMoodController.MoodStyle.Lonely) { reason = "静かな記憶"; return 0.08f; }
        if (mood == MemoryMoodController.MoodStyle.Bright) { reason = "明るい記憶"; return 0.18f; }
        reason = "懐かしい記憶";
        return 0.12f;
    }

    private static bool Has(string text, params string[] words)
    {
        foreach (string word in words) if (text.IndexOf(word, StringComparison.Ordinal) >= 0) return true;
        return false;
    }
}
