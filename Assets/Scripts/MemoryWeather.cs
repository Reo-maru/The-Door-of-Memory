using System;
using System.Text;
using System.Text.RegularExpressions;

// The value is shared by the ground and tree shaders. Unspecified keeps the source palette.
public enum MemoryFoliageSeason { Unspecified, Spring, Summer, Autumn, Winter }

internal static class MemoryFoliage
{
    static readonly Regex SeasonWords = new Regex(
        @"(?<spring>立春|早春|晩春|春(?:休み|先|休暇)|春(?=$|[\s、。！？のはにとでがをらめだでも]))|" +
        @"(?<summer>初夏|真夏|盛夏|晩夏|夏(?:休み|祭り|空)|夏(?=$|[\s、。！？のはにとでがをらめだでも]))|" +
        @"(?<autumn>初秋|晩秋|秋(?:晴れ|祭り)|秋(?=$|[\s、。！？のはにとでがをらめだでも]))|" +
        @"(?<winter>初冬|真冬|晩冬|冬(?:休み|空|景色|枯れ)|冬(?=$|[\s、。！？のはにとでがをらめだでも]))");
    static readonly Regex Negated = new Regex(@"^\s*(?:(?:で|じゃ)は?な|ではありま|抜き|なし|のない)");
    static readonly Regex DateWords = new Regex(@"(?<![0-9一二三四五六七八九十])(?<month>1[0-2]|0?[1-9]|十[一二]?|[一二三四五六七八九])月(?!島|山|台)");
    static readonly Regex RedLeaves = new Regex(@"(?:紅葉|黄葉)(?![一-龥々])");
    internal static string Normalize(string text) => (text ?? "").Normalize(NormalizationForm.FormKC);

    internal static int Month(string normalized)
    {
        var dates = DateWords.Matches(normalized);
        if (dates.Count == 0) return 0;
        string word=dates[dates.Count-1].Groups["month"].Value;
        if (int.TryParse(word,out int month)) return month;
        if (word[0]=='十') return word.Length==1 ? 10 : 10+"一二".IndexOf(word[1])+1;
        return "一二三四五六七八九".IndexOf(word[0])+1;
    }

    static MemoryFoliageSeason NamedSeason(string memory)
    {
        var season = MemoryFoliageSeason.Unspecified;
        foreach (Match word in SeasonWords.Matches(memory))
        {
            if (Negated.IsMatch(memory.Substring(word.Index + word.Length))) continue;
            if (word.Groups["spring"].Success) season = MemoryFoliageSeason.Spring;
            else if (word.Groups["summer"].Success) season = MemoryFoliageSeason.Summer;
            else if (word.Groups["autumn"].Success) season = MemoryFoliageSeason.Autumn;
            else season = MemoryFoliageSeason.Winter;
        }
        return season;
    }

    internal static bool HasTimeOfYear(string text)
    {
        var memory=Normalize(text);
        return NamedSeason(memory)!=MemoryFoliageSeason.Unspecified || Month(memory)!=0;
    }

    public static MemoryFoliageSeason Read(string memory)
    {
        if (string.IsNullOrWhiteSpace(memory)) return MemoryFoliageSeason.Unspecified;
        memory=Normalize(memory);
        var season=NamedSeason(memory);
        if (season!=MemoryFoliageSeason.Unspecified) return season;
        int month=Month(memory);
        if (month!=0) return month<3 || month==12 ? MemoryFoliageSeason.Winter :
            month<6 ? MemoryFoliageSeason.Spring : month<9 ? MemoryFoliageSeason.Summer : MemoryFoliageSeason.Autumn;
        if (MemorySeasonClimate.BloomInstruction(memory)>0 || memory.Contains("新緑")) return MemoryFoliageSeason.Spring;
        if (RedLeaves.IsMatch(memory)) return MemoryFoliageSeason.Autumn;
        if (MemorySeasonClimate.RequestsSnow(memory)) return MemoryFoliageSeason.Winter;
        if (memory.Contains("猛暑") || memory.Contains("炎天下") || memory.Contains("蝉しぐれ") || memory.Contains("蝉時雨"))
            return MemoryFoliageSeason.Summer;
        return MemoryFoliageSeason.Unspecified;
    }
}

// Weather in the visitor's memory. The fan still uses the destination's measured wind.
public struct MemoryWeather
{
    public enum Rainfall { None, Light, Steady, Heavy }
    public Rainfall Rain { get; private set; }
    public bool Thunder { get; private set; }
    private bool cloudy;
    public float RainAmount => Rain == Rainfall.Light ? .32f : Rain == Rainfall.Steady ? .68f : Rain == Rainfall.Heavy ? 1f : 0f;
    public float CloudCover => Thunder ? .96f : Rain == Rainfall.Heavy ? .94f : Rain == Rainfall.Steady ? .85f :
        Rain == Rainfall.Light ? .65f : cloudy ? .68f : 0f;
    public string Label => Thunder ? (Rain == Rainfall.None ? "雷" : "雷雨") :
        Rain == Rainfall.Light ? "小雨" : Rain == Rainfall.Steady ? "雨" : Rain == Rainfall.Heavy ? "大雨" : cloudy ? "曇り" : "晴れ";

    private static readonly Regex Words = new Regex(
        @"(?<clear>雨上がり|雨あがり|快晴|晴天|青空|晴れ|はれ|雲ひとつない)|(?<cloud>曇[りるっ]?|雨雲|雲の多い|雲が多い|(?<!ぬ)くもり|くもっ)|" +
        @"(?<storm>雷雨|らいう|雷を伴う大雨)|(?<thunder>稲妻|いなずま|稲光|雷鳴|雷(?![一-龥々])|かみなり)|" +
        @"(?<light>小雨|霧雨|こさめ|きりさめ|弱い雨|少しだけ雨|[ぱパ][らラ][ぱパ][らラ](?:の)?雨)|" +
        @"(?<heavy>土砂降り|どしゃ降り|どしゃぶり|豪雨|大雨|強い雨|激しい雨|ざあざあ降り)|" +
        @"(?<rain>夕立|通り雨|雨天|雨模様|雨降り|雨(?![一-龥々])|あめ(?=$|[をがになのは]))");
    private static readonly Regex Negative = new Regex(
        @"^\s*(?:は|を|も|が|の|に)?\s*(?:もう)?(?:止め|止ま|止ん|やめ|やま|やん|止ませ|やませ|なし|無し|抜き|いらな|要らな|不要|消[しす]|外[しす]|切[っる]|オフ|降ら(?:せ|さ)?(?:ない|ず)|降って(?:いない|いません)|鳴ら(?:さ)?(?:ない|ず)|出(?:さ)?ない|ではな|じゃな|のない|ない)");
    private static readonly Regex Join = new Regex(@"^\s*(?:と|や|も|、)?\s*$");
    private static readonly Regex Question = new Regex(@"(何|なぜ|どうして|いつ|予報|確率|ですか|ますか|[?？])");
    private static readonly Regex Request = new Regex(@"((?<!どう)して|させて|せて|鳴らして|お願い|ください|できますか|もらえ|ほしい|欲しい|戻して|やめて|止めて)");

    public static bool TryRead(string text, MemoryWeather previous, out MemoryWeather result)
        => TryRead(text,previous,out result,out _);

    internal static bool TryRead(string text, MemoryWeather previous, out MemoryWeather result, out int suppressSnowAt)
    {
        result = previous;
        suppressSnowAt = -1;
        if (string.IsNullOrWhiteSpace(text)) return false;
        if (text.Length > 600) text = text.Substring(0, 600);
        if (Question.IsMatch(text) && !Request.IsMatch(text)) return false;
        var words = Words.Matches(text);
        if (words.Count == 0) return false;
        bool mentionsThunder = false;
        foreach (Match word in words)
            mentionsThunder |= word.Groups["storm"].Success || word.Groups["thunder"].Success;
        int clearSkyAt=-1, precipitationAt=-1;
        for (int i = 0; i < words.Count; i++)
        {
            var word = words[i];
            int end = word.Index + word.Length;
            int next = i + 1 < words.Count ? words[i + 1].Index : text.Length;
            string modifier = text.Substring(end, next - end);
            bool off = Negative.IsMatch(modifier);
            // 「雨と雷を止めて」 applies the same verb to both nouns.
            if (!off && i + 1 < words.Count && Join.IsMatch(modifier))
            {
                var paired = words[i+1];
                off = Negative.IsMatch(text.Substring(paired.Index + paired.Length));
            }
            if (word.Groups["clear"].Success || word.Groups["cloud"].Success)
            {
                if (!off)
                {
                    result = new MemoryWeather { cloudy = word.Groups["cloud"].Success };
                    clearSkyAt = word.Groups["clear"].Success ? word.Index : -1;
                }
            }
            else if (word.Groups["thunder"].Success)
            {
                result.Thunder = !off;
                if (modifier.TrimStart().StartsWith("だけ", StringComparison.Ordinal)) result.Rain = Rainfall.None;
            }
            else if (word.Groups["storm"].Success)
            {
                result.Thunder = !off;
                result.Rain = off ? Rainfall.None : Rainfall.Heavy;
            }
            else
            {
                if (!off && !mentionsThunder) result.Thunder = false;
                result.Rain = off ? Rainfall.None : word.Groups["light"].Success ? Rainfall.Light :
                    word.Groups["heavy"].Success ? Rainfall.Heavy : Rainfall.Steady;
            }
            if (!off && (result.Rain != Rainfall.None || result.Thunder))
            {
                precipitationAt = word.Index;
                clearSkyAt = -1;
            }
        }
        suppressSnowAt = result.Rain != Rainfall.None || result.Thunder ? precipitationAt : clearSkyAt;
        if ((result.Rain != Rainfall.None || result.Thunder) &&
            MemorySeasonClimate.RequestsFallingSnowAfter(text, suppressSnowAt))
            result = default;
        return true;
    }
}
