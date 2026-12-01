using System;
using UnityEngine;

/// <summary>会話の意味ごとに録音を割り当てる。利用者の入力文との部分一致は使わない。</summary>
[CreateAssetMenu(menuName = "Memory Demo/Pichan Voice Library")]
public sealed class PichanVoiceLibrary : ScriptableObject
{
    [Serializable]
    public sealed class Line
    {
        public DoorConversationSession.Cue cue;
        public AudioClip[] clips;
        [TextArea(2, 6)] public string transcript;
    }

    public Line[] lines = Array.Empty<Line>();
    [Tooltip("未使用も含め、受領した23本を番号順に保管します。")]
    public AudioClip[] allRecordings = Array.Empty<AudioClip>();

    public AudioClip[] Resolve(DoorConversationSession.Cue cue)
    {
        if (cue == DoorConversationSession.Cue.None || lines == null) return null;
        foreach (var line in lines)
        {
            if (line == null || line.cue != cue || line.clips == null || line.clips.Length == 0) continue;
            foreach (var clip in line.clips) if (clip == null) return null;
            return line.clips;
        }
        return null;
    }
}
