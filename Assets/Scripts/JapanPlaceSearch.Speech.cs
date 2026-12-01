using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

internal static partial class JapanPlaceSearch
{
    private static readonly Regex ClauseBoundary = new Regex(
        @"(?:で(?:は|の)?(?!す|した|しょう|き|も)|[、，,。．.!！\s]+)[、，,。．.!！\s]*|(?<=です)(?=\S)");
    private static readonly Regex ModifierBoundary = new Regex("の");
    private static readonly Regex AttributiveEnding = new Regex(@"[るたないうぶむくぐ](?=[一-龯々ァ-ヺA-Z])");
    private static readonly char[] ClauseEdges = " \t\r\n　、，,。．.!！「」".ToCharArray();
    private static readonly Regex QuestionEnding = new Regex(
        @"(?:ですか|ますか|ましたか|ませんか|でしょうか|なのかな|かな|だろうか|なのか|だっけ|教えて(?:ください|ほしい)?|知りたい)(?:ね)?[。．！!\s]*$");
    private static readonly Regex QuestionWord = new Regex(
        @"(?:どんな|どのよう|どこに|どこです|いつです|どうして|なぜ|どうやって|何を|何が|何です|なにを|どっち)");
    private static readonly Regex SceneWords = new Regex(
        @"早朝|明け方|朝焼け|日の出|朝日|昼間|日中|夕方|夕暮れ|夕焼け|夕陽|夕日|日没|黄昏|夜景|深夜|夜中|夜明け|星空|月明かり|" +
        @"(?:朝|昼|夜|春|夏|秋|冬|雪|霧)(?:$|[はにのともでがを、。]|だった|です)|満開|桜並木|紅葉|新緑|雪景色|真っ白|花火|木漏れ日|波の音|風が|風の音|" +
        @"静か|賑やか|にぎやか|穏やか|懐かし|なつかし|楽しかっ|寂し|さびし|嬉し|うれし|鮮やか|薄暗|人通り|人混み|人ごみ|" +
        @"(?:友達|友だち|友人|家族|母|父|祖母|祖父|両親|子供|子ども)(?:と|が|に会)|高校時代|学生時代|子どもの頃|子供の頃|" +
        @"歩い[たて]|歩きまし|散歩(?:し|を)|遊ん[だで]|過ごし|待ち合わせ|眺め[たて]|咲い[たて]|咲いて|見上げ|走っ[たて]|輝い|光って|広がっ");
    private static readonly Regex FacilityName = new Regex(
        @"^[\p{L}\p{Nd}々ヶヵ・ー\- ]{1,75}(?:美術館|博物館|水族館|記念館|ミュージアム|タワー|時計台|公園|庭園|動物園|温泉|海岸|海水浴場|神社|神宮|大社|空港|商店街|展望台|交差点|灯台|高原|渓谷|ホテル|駅|滝|瀧|寺|城|湖|岬|島|浜|橋|山)$");
    private static readonly Regex UnnamedPlace = new Regex(@"^(?:どこかの?|何処かの?|近くの|あの|その|この|例の|有名な)|[をが]|(?:行った|通った|見たい|訪れた|のある|のない)");
    private static readonly Regex LocationLabel = new Regex(@"^(?:(?:行き先|場所|目的地)(?:は|[:：])\s*)");
    private static readonly Regex SceneLabel = new Regex(@"^(?:情景|思い出|天気|時間帯)(?:は|[:：])\s*");
    private static readonly Regex SceneGrammar = new Regex(
        @"[\p{L}々](?:が|を|には|に|から|へ)[\p{L}々]{2,}(?:る|た|う|す|む|ぶ|く|ぐ|つ|い|ます|です|景色|情景|風景|駅前)(?:[、。！!\s]|$)|" +
        @"[一-龯々][いな]([一-龯々ァ-ヺ]{1,})");
    private static readonly Regex NoScene = new Regex(
        @"^(?:はい|うん|いいえ|そこがいい|特になし|特にない|何でも|なんでも|わからない|わかりません|分かりません|おはよう(?:ございます)?|こんにちは|こんばんは|よろしく(?:お願いします)?|ありがとう(?:ございます)?|どうも|すみません|やり直し|取り消し|キャンセル)[。！!\s]*$|" +
        @"^(?:(?:そこ|その場所|あそこ|ここ|こちら|それ|景色|風景|情景|思い出)(?:で|に|へ|を|が)?\s*)?(?:もう一度|もういちど)?(?:見たい|見てみたい|行きたい|行ってみたい|生成して|作って|お願い)(?:です|します|ください|ほしい)?[。！!\s]*$|" +
        @"(?:思い出せ(?:ない|ません)|思いつ(?:かない|きません))(?:です|な|ね)?[。！!\s]*$|^(?:あの時の|あのときの|思い出の|記憶の)?(?:情景|景色|風景)(?:を|が)(?:一緒に|もう一度)?(?:探して|見たい|見てみたい)(?:です|ください)?[。！!\s]*$");

    internal static bool IsNonAnswer(string text) =>
        string.IsNullOrWhiteSpace(text) || NoScene.IsMatch(text.Trim(ClauseEdges));

    internal const string ThemeParkChoicePrompt = "東京ディズニーランドと東京ディズニーシーのどちらに行きたいですか？";

    internal static bool NeedsThemeParkChoice(string text)
    {
        switch (Compact(LocationLabel.Replace(Clean(text), "")))
        {
            case "ディズニー": case "でぃずにー": case "東京ディズニー":
            case "ディズニーリゾート": case "東京ディズニーリゾート": return true;
            default: return false;
        }
    }

    // Short answers only acquire a destination while the visitor is choosing between these two parks.
    internal static string ShortThemeParkChoice(string text)
    {
        switch (Compact(Clean(text)))
        {
            case "ランド": case "らんど": return "東京ディズニーランド";
            case "シー": case "しー": return "東京ディズニーシー";
            default: return null;
        }
    }

    private static bool IsNamedFacility(string name) =>
        FacilityName.IsMatch(name) && !UnnamedPlace.IsMatch(name) && !HasScenery(name);

    // Keep overseas park qualifiers attached when a weather clause also contains の.
    private static readonly Regex ForeignParkRegion = new Regex(
        @"(?:パリ|フランス|香港|上海|中国|米国|アメリカ|カリフォルニア|アナハイム|フロリダ|オーランド|ハリウッド|シンガポール|北京)(?:の)?$");
    private static bool ForeignParkQualifier(string prefix, string name) =>
        ParkSuffix.IsMatch(Compact(name)) && ForeignParkRegion.IsMatch(prefix);

    // A named, unlisted facility is still subject to Find's nationwide exact-match checks.
    internal static bool TryNamedDestination(string text, out string place)
    {
        place = null;
        if (IsNonAnswer(text) || LooksLikeQuestion(text) || text.Length > 120) return false;
        string candidate = LocationLabel.Replace(Clean(text), "");
        if (!TrySpokenPlace(candidate, out _) && !IsNamedFacility(candidate)) return false;
        place = candidate;
        return true;
    }

    internal static bool LooksLikeQuestion(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        // 「雨の夕方にしてもらえますか？」 is a scenery instruction.
        if (Regex.IsMatch(text, @"(?:生成|再現)して(?:もらえ|くれ)ますか[？?。！!\s]*$|にして(?:もらえ|くれ)ますか[？?。！!\s]*$"))
            return false;
        return text.IndexOfAny(new[] { '?', '？' }) >= 0 || QuestionEnding.IsMatch(text) || QuestionWord.IsMatch(text);
    }

    internal static bool LooksLikeSceneDescription(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || LooksLikeQuestion(text) || !HasScenery(text)) return false;
        // The full official name takes precedence over accidental scenery words inside it.
        return !TrySpokenPlace(text, out _);
    }

    private static bool HasScenery(string text)
    {
        if (NoScene.IsMatch(text)) return false;
        return SceneWords.IsMatch(text) || SceneGrammar.IsMatch(text) ||
            MemoryFoliage.Read(text) != MemoryFoliageSeason.Unspecified || MemoryWeather.TryRead(text, default, out _);
    }

    internal static bool TryPlaceAndScene(string utterance, out string place, out string scene)
    {
        place = scene = null;
        if (string.IsNullOrWhiteSpace(utterance) || utterance.Length > 600 || LooksLikeQuestion(utterance))
            return false;
        string text = utterance.Trim(ClauseEdges);
        if (TrySpokenPlace(text, out _)) return false;
        var knownPlaces = new Dictionary<string, bool>(StringComparer.Ordinal);

        // Prefer a clause break to splitting an address at の. If both sides are compound,
        // keep the longest valid location, including its prefecture, city or rail operator.
        if (SplitScene(text, ClauseBoundary, knownPlaces, out place, out scene)) return true;
        // 「雨が降る神戸駅」「桜が咲いていた上野公園」 have no particle before the place.
        // Require the entire suffix to match a known place to avoid cutting into a proper name.
        foreach (Match end in AttributiveEnding.Matches(text))
        {
            int index = end.Index + end.Length;
            string candidate = Clean(text.Substring(index));
            if (!KnownPlace(candidate, knownPlaces)) continue;
            string prefix = text.Substring(0, index);
            if (!HasScenery(prefix) || ForeignParkQualifier(prefix, candidate)) continue;
            place = candidate;
            scene = prefix;
            return true;
        }
        if (SplitScene(text, ModifierBoundary, knownPlaces, out place, out scene)) return true;

        // 「雨の夕方、神戸駅で友達と歩いた」 has scenery on BOTH sides of the location.
        var lead = ClauseBoundary.Match(text);
        if (lead.Success)
        {
            string first = text.Substring(0, lead.Index).Trim(ClauseEdges);
            if (first.Length > 0 && HasScenery(first) &&
                SplitScene(text.Substring(lead.Index + lead.Length), ClauseBoundary, knownPlaces, out place, out string tail))
            {
                scene = first + "、" + tail;
                return true;
            }
        }
        return false;
    }

    private static bool SplitScene(string text, Regex boundary, Dictionary<string,bool> knownPlaces,
        out string bestPlace, out string bestScene)
    {
        bestPlace = bestScene = null;
        foreach (Match split in boundary.Matches(text))
        {
            string left = text.Substring(0, split.Index).Trim(ClauseEdges);
            string right = text.Substring(split.Index + split.Length).Trim(ClauseEdges);
            if (left.Length == 0 || right.Length == 0) continue;
            ConsiderPlaceAndScene(left, right, boundary == ClauseBoundary, knownPlaces, ref bestPlace, ref bestScene);
            if (!ForeignParkQualifier(left, right))
                ConsiderPlaceAndScene(right, left, false, knownPlaces, ref bestPlace, ref bestScene);
        }
        return bestPlace != null;
    }

    private static bool KnownPlace(string text, Dictionary<string,bool> cache)
    {
        if (text.Length > 120 || text.IndexOfAny(new[] { '、', '，', ',', '。', '.', '\r', '\n' }) >= 0) return false;
        if (!cache.TryGetValue(text, out bool matches))
        {
            matches = NeedsThemeParkChoice(text) || TrySpokenPlace(text, out _);
            cache.Add(text, matches);
        }
        return matches;
    }

    private static void ConsiderPlaceAndScene(string location, string description, bool explicitBreak,
        Dictionary<string,bool> knownPlaces, ref string bestPlace, ref string bestScene)
    {
        if (location.Length > 120) return;
        string name = LocationLabel.Replace(Clean(location), "");
        if (name.Length == 0 || (bestPlace != null && name.Length <= bestPlace.Length) || NeedsWaterfallName(name)) return;
        description = SceneLabel.Replace(description, "").Trim(ClauseEdges);
        if (description.Length == 0 || NoScene.IsMatch(description)) return;
        bool descriptive = HasScenery(description);
        if (!descriptive && (!explicitBreak || description.Length < 2 ||
            !Regex.IsMatch(description, @"[一-龯々ァ-ヺ]{2,}"))) return;
        if (!KnownPlace(name, knownPlaces))
        {
            // Named facilities outside the bundled gazetteer go through Find's normal exact
            // match and ambiguity checks. Never turn an unrecognized clause into a coordinate.
            if (!IsNamedFacility(name)) return;
        }
        if (KnownPlace(description, knownPlaces) || (!descriptive && FacilityName.IsMatch(Clean(description)))) return;
        bestPlace = name;
        bestScene = description;
    }
}
