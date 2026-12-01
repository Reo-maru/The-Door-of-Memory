using UnityEngine;
using UnityEngine.Video;

[System.Serializable]
public sealed class LoadingSafetyNotice
{
    public VideoClip clip;
    public Texture2D poster;

    private VideoPlayer player;
    private bool requested, manuallyDismissed, playbackStarted, decodeFailed;
    private double unstableSince = -1;

    public bool Available => poster != null;
    public bool Showing { get; private set; }

    public void Toggle()
    {
        requested = !requested;
        manuallyDismissed = !requested;
    }

    public Texture Update(GameObject host, bool loading, bool canShow, bool losesPrecision, double now)
    {
        if (!loading)
        {
            requested = manuallyDismissed = false;
        }
        if (!loading || !canShow || !losesPrecision)
            unstableSince = -1;
        else
        {
            if (unstableSince < 0) unstableSince = now;
            if (!manuallyDismissed && now - unstableSince >= .75) requested = true;
        }

        Showing = loading && canShow && requested && Available;
        if (!Showing)
        {
            StopPlayback();
            return null;
        }
        if (clip != null && !playbackStarted)
        {
            if (player == null)
            {
                player = host.AddComponent<VideoPlayer>();
                player.playOnAwake = false;
                player.renderMode = VideoRenderMode.APIOnly;
                player.audioOutputMode = VideoAudioOutputMode.None;
                player.timeUpdateMode = VideoTimeUpdateMode.UnscaledGameTime;
                player.isLooping = true;
                player.errorReceived += DecodeError;
            }
            playbackStarted = true;
            player.clip = clip;
            player.Play();
        }
        if (!decodeFailed && player != null && player.isPrepared && player.frame >= 0 && player.texture != null)
            return player.texture;
        return poster;
    }

    private void DecodeError(VideoPlayer source, string message)
    {
        decodeFailed = true;
        Debug.LogWarning("安全案内を静止画で表示しています。 " + message, source);
    }

    private void StopPlayback()
    {
        if (playbackStarted && player != null) player.Stop();
        playbackStarted = decodeFailed = false;
    }

    public void Reset()
    {
        requested = manuallyDismissed = Showing = false;
        unstableSince = -1;
        StopPlayback();
    }

    public void Dispose()
    {
        Reset();
        if (player == null) return;
        player.errorReceived -= DecodeError;
        Object.Destroy(player);
        player = null;
    }
}
