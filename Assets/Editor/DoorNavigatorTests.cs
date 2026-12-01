using System;
using UnityEditor;
using UnityEngine;

public static class DoorNavigatorTests
{
    [MenuItem("Tools/Memory Demo/Door/Run Navigator Tests")]
    public static void Run()
    {
        int count = 0;
        Action<bool, string> check = (ok, name) => { if (!ok) throw new Exception("Navigator test failed: " + name); count++; };
        var s = new DoorConversationSession();
        check((int)DoorConversationSession.Cue.AskPlace == 1 && (int)DoorConversationSession.Cue.AskMemory == 2 &&
            (int)DoorConversationSession.Cue.Loading == 5 && (int)DoorConversationSession.Cue.ReadyDoor == 6 &&
            (int)DoorConversationSession.Cue.ReadyDesktop == 7 && (int)DoorConversationSession.Cue.Returned == 8 &&
            (int)DoorConversationSession.Cue.EnteredDoor == 11 && (int)DoorConversationSession.Cue.EnteredDesktop == 12,
            "serialized recording cue IDs remain compatible");
        check(!s.Submit("はい") && !s.ExpectsReply, "idle ignores stray voice");
        s.Begin();
        check(s.CurrentCue == DoorConversationSession.Cue.AskPlace, "opening has place recording");
        check(!s.Submit(" ") && s.Current == DoorConversationSession.Step.Place, "empty voice ignored");
        check(!s.Submit("渋谷") && s.Current == DoorConversationSession.Step.Memory, "place alone never searches");
        check(s.CurrentCue == DoorConversationSession.Cue.AskMemory, "place reply selects memory recording");
        check(!s.Submit("はい。") && !s.Submit("特になし") && !s.Submit("こんにちは") &&
            !s.Submit("何を探しているの？") && s.Current == DoorConversationSession.Step.Memory, "a place still needs scenery");
        check(s.Submit("友達と夕方に歩いた") && s.Current == DoorConversationSession.Step.Loading, "second answer starts generation");
        check(s.CurrentCue == DoorConversationSession.Cue.Loading, "scenery starts loading recording without an extra confirmation");
        check(!s.Submit("はい") && s.Place == "渋谷" && s.Memory.Contains("夕方"), "duplicate result never searches twice");
        s.Ready();
        check(!s.ExpectsReply && s.Current != DoorConversationSession.Step.Exploring, "load completion does not enter world");
        s.Entered(); check(!s.Submit("別の場所"), "city voice ignored");
        s.Returned(); s.Submit("もう一度。");
        check(s.Current == DoorConversationSession.Step.Ready, "return reuses city without new search");
        s.Returned(); s.Submit("別の場所");
        check(s.Current == DoorConversationSession.Step.Place && s.Place == "", "new conversation clears old answers");
        s.Submit("京都"); s.Submit("やり直し");
        check(s.Current == DoorConversationSession.Step.Place, "correction restarts questions");
        check(s.Submit("大阪駅で、雨の夕方に友達と歩いた") && s.Place == "大阪駅" && s.Memory == "雨の夕方に友達と歩いた", "single utterance preserves both fields");
        s.Begin();
        check(!s.Submit("友達と歩いた雨の夕方") && s.Current == DoorConversationSession.Step.Place &&
            s.Submit("大阪駅") && s.Memory == "友達と歩いた雨の夕方", "scene first asks for the location");
        s.Failed();
        check(s.Submit("お願いします"), "failed search supports explicit retry");
        s.Failed("同名の駅が複数あります");
        check(s.Submit("兵庫県神戸市の神戸駅") && s.Place == "兵庫県神戸市の神戸駅" && s.Memory == "友達と歩いた雨の夕方", "qualified retry keeps the scenery");
        s.Loading("PCからの場所", "PCからの思い出"); s.Failed();
        check(s.Place == "PCからの場所" && s.Memory == "PCからの思い出", "operator search retains retry context");
        s.Returned(); s.Submit("うーん");
        check(s.Current == DoorConversationSession.Step.Returned, "ambiguous return answer keeps previous destination");
        check(s.CurrentCue == DoorConversationSession.Cue.ReturnAgain, "return clarification has distinct cue");
        s.Begin(); s.Submit("ディズニー");
        check(s.ChoosingThemePark && s.CurrentCue == DoorConversationSession.Cue.None,
            "specific park choice uses its actual prompt instead of a generic recording");
        s.Begin(); s.Submit("友達と歩いた雨の夕方");
        check(s.CurrentCue == DoorConversationSession.Cue.None && s.Memory.Length > 0,
            "scene-first clarification keeps scenery and speaks the actual question");
        s.Failed("同名の駅が複数あります");
        check(s.CurrentCue == DoorConversationSession.Cue.Failed && s.Prompt.Contains("同名の駅"), "failure preserves specific spoken reason");
        s.DesktopMode = s.VoiceOnlyGuidance = true; s.Ready();
        check(s.CurrentCue == DoorConversationSession.Cue.ReadyDesktop && s.Prompt.Contains("Space"),
            "hidden PC controls have keyboard entry instructions");
        s.ResetForNextVisitor();
        check(s.CurrentCue == DoorConversationSession.Cue.None && s.Place == "" && s.Memory == "",
            "next visitor cannot inherit old recordings or destination");
        var go = new GameObject("Navigator portal regression") { hideFlags = HideFlags.HideAndDontSave };
        go.SetActive(false);
        try
        {
            var portal = go.AddComponent<TrackedDoorPortal>();
            typeof(TrackedDoorPortal).GetProperty("CityReady").SetValue(portal, true);
            portal.SuspendEntryForConversation();
            check(!portal.CityReady && !portal.IsInsideMemory, "new conversation blocks stale city entry");
        }
        finally { UnityEngine.Object.DestroyImmediate(go); }
        Debug.Log("[DoorNavigatorTests] PASS: " + count + " assertions. No microphone or search started.");
    }
}
