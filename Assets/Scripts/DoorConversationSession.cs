using System.Text;

/// <summary>行き先と情景がそろった時に一度だけ生成を依頼する。入場はドア側で判定する。</summary>
public sealed class DoorConversationSession
{
    public enum Step { Idle, Place, Memory, Confirm, Loading, Ready, Exploring, Returned }
    // Values are persisted in PichanVoiceLibrary.asset. Keep the November recordings compatible.
    public enum Cue { None = 0, AskPlace = 1, AskMemory = 2, Confirm = 3, ConfirmAgain = 4,
        Loading = 5, ReadyDoor = 6, ReadyDesktop = 7, Returned = 8, ReturnAgain = 9,
        Failed = 10, EnteredDoor = 11, EnteredDesktop = 12 }
    public Step Current { get; private set; }
    public Cue CurrentCue { get; private set; }
    public bool DesktopMode { get; set; }
    public bool VoiceOnlyGuidance { get; set; }
    public string Place { get; private set; } = "";
    public string Memory { get; private set; } = "";
    private const string IdlePrompt = "ドアのそばで、記憶の案内を始めましょう。";
    public const string OpeningPrompt = "行きたい場所と、そこで見たい情景を教えてください。例えば「大阪駅で、友達と見た雨の夕方」のように話せます。";
    public const string ReplyHint = "場所と情景がそろうと生成します。\n例：大阪駅で、友達と見た雨の夕方";
    public string Prompt { get; private set; } = IdlePrompt;
    public string SearchIssue { get; private set; }
    public bool ChoosingThemePark { get; private set; }
    public bool ExpectsReply => Current == Step.Place || Current == Step.Memory || Current == Step.Confirm || Current == Step.Returned;

    public void ResetForNextVisitor()
    {
        Current = Step.Idle;
        CurrentCue = Cue.None;
        Place = Memory = "";
        SearchIssue = null;
        ChoosingThemePark = false;
        Prompt = IdlePrompt;
    }

    public void Begin()
    {
        Place = Memory = "";
        SearchIssue = null;
        ChoosingThemePark = false;
        Current = Step.Place;
        CurrentCue = Cue.AskPlace;
        Prompt = OpeningPrompt;
    }

    // Set Loading before notifying the caller so duplicate recognition callbacks cannot start a second search.
    public bool Submit(string text)
    {
        text = (text ?? "").Trim();
        if (!ExpectsReply || text.Length == 0) return false;
        if (text.Length > 600) text = text.Substring(0, 600);
        string answer = Normalize(text);
        if (Current == Step.Returned)
        {
            if (answer == "もう一度") Ready();
            else if (answer == "別の場所") Begin();
            else { CurrentCue = Cue.ReturnAgain; Prompt = "同じ景色なら「もう一度」、新しく相談するなら「別の場所」と話してください。"; }
            return false;
        }
        if (answer == "やり直し" || answer == "違います" || answer == "いいえ")
        { Begin(); return false; }
        bool affirmative = answer == "はい" || answer == "お願いします" || answer == "はいお願いします" ||
            answer == "生成して" || answer == "再試行";
        if (affirmative)
        {
            if (Current != Step.Confirm) return false;
            Loading();
            return true;
        }
        if (answer.Length == 0 || JapanPlaceSearch.IsNonAnswer(text) || JapanPlaceSearch.LooksLikeQuestion(text))
            return false;
        if (ChoosingThemePark) text = JapanPlaceSearch.ShortThemeParkChoice(text) ?? text;
        bool choosePark = JapanPlaceSearch.NeedsThemeParkChoice(text);
        if (!choosePark && JapanPlaceSearch.TryPlaceAndScene(text, out string combinedPlace, out string scene))
        {
            if (!JapanPlaceSearch.NeedsThemeParkChoice(combinedPlace))
            { Loading(combinedPlace, scene); return true; }
            Memory = scene;
            choosePark = true;
        }
        if (choosePark)
        {
            ChoosingThemePark = true;
            Current = Step.Place;
            SearchIssue = null;
            Place = "";
            CurrentCue = Cue.None; // A specific park choice must not replay the generic place recording.
            Prompt = JapanPlaceSearch.ThemeParkChoicePrompt;
            return false;
        }

        bool namedPlace = JapanPlaceSearch.TryNamedDestination(text, out string place);
        if (Current == Step.Confirm && !namedPlace) return false;
        if (namedPlace || Current == Step.Place)
        {
            if (!namedPlace && JapanPlaceSearch.LooksLikeSceneDescription(text))
            {
                Memory = text;
                CurrentCue = Cue.None;
                Prompt = ChoosingThemePark ? JapanPlaceSearch.ThemeParkChoicePrompt :
                    "その情景を見たい場所を教えてください。駅名や市区町村名で話せます。";
                return false;
            }
            // A typed address or facility may only be resolvable by the nationwide online search.
            Place = namedPlace ? place : text.Substring(0, System.Math.Min(text.Length, 120));
            ChoosingThemePark = false;
            if (Memory.Length == 0)
            {
                Current = Step.Memory;
                CurrentCue = Cue.AskMemory;
                Prompt = Place + "ですね。そこで見たい情景を教えてください。時間帯、天気、思い出などを一つ話すと景色を作り始めます。";
                return false;
            }
        }
        else Memory = text;
        Loading();
        return true;
    }

    public void Loading(string place = null, string memory = null)
    {
        SearchIssue = null;
        ChoosingThemePark = false;
        if (place != null) Place = place;
        if (memory != null) Memory = memory;
        Current = Step.Loading; CurrentCue = Cue.Loading;
        Prompt = "ありがとうございます。景色を準備しています。ここで少しお待ちください。";
    }
    public void Ready()
    {
        Current = Step.Ready; CurrentCue = DesktopMode ? Cue.ReadyDesktop : Cue.ReadyDoor;
        Prompt = DesktopMode ? (VoiceOnlyGuidance ?
            "景色の準備ができました。Spaceキーで街へ入れます。Escキーでここへ戻れます。" :
            "景色の準備ができました。画面上の「街へ入る」を押してください。体験が終わったら「待機画面へ戻る」かEscで、ここへ戻れます。") :
            "景色の準備ができました。ドアを開けてくぐってください。";
    }
    public void Entered()
    {
        Current = Step.Exploring; CurrentCue = DesktopMode ? Cue.EnteredDesktop : Cue.EnteredDoor;
        if (DesktopMode) Prompt = "思い出の景色をお楽しみください。「待機画面へ戻る」かEscで戻れます。";
    }
    public void Returned() { Current = Step.Returned; CurrentCue = Cue.Returned; Prompt = "おかえりなさい。同じ景色へ行くなら「もう一度」、別の場所なら「別の場所」と話してください。"; }
    public void Failed(string issue = null)
    {
        SearchIssue = string.IsNullOrWhiteSpace(issue) ? "景色を準備できませんでした。" : issue;
        Current = Step.Confirm;
        CurrentCue = Cue.Failed;
        Prompt = SearchIssue + "\n場所名を言い直すと、同じ情景で探します。再試行は「はい」、最初から始めるには「やり直し」と話してください。";
    }
    public static string Normalize(string text)
    {
        var result = new StringBuilder();
        foreach (char c in text ?? "") if (!char.IsWhiteSpace(c) && !char.IsPunctuation(c)) result.Append(char.ToLowerInvariant(c));
        return result.ToString();
    }
}
