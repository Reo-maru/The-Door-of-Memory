using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

namespace MemoryDoor.Demo2
{
    // Values are shared with the Windows playback plug-in.
    internal enum Demo2OutputRoute { Ur242 = 0, Quest = 1, RealtekHeadphones = 2 }

    /// <summary>Plays a mono or stereo clip directly on the assigned Windows exhibition output.</summary>
    public sealed class Demo2AudioOutput : IDisposable
    {
        private const string Plugin = "MemoryDoorAudioRoutes";
        private readonly bool headset;
        private static readonly List<Demo2AudioOutput> active = new List<Demo2AudioOutput>();
        private static readonly string[] lastErrors = new string[2];
        private IntPtr player;
        private GCHandle pinnedSamples;
        private AudioClip cachedLoop;
        private float[] loopSamples;
        private float left = 1f, right = 1f;
        public string Error { get; private set; }

        public Demo2AudioOutput(bool headset) { this.headset = headset; }
        private int Route => headset ? 1 : 0;
        private float Master => headset ? Demo2ExhibitAudio.HeadsetLevel : Demo2ExhibitAudio.SpeakerLevel;

        internal static string LastError(bool headset) => lastErrors[headset ? 1 : 0];
        internal static bool HasActiveOutput(bool headset)
        {
            foreach (var output in active) if (output.headset == headset) return true;
            return false;
        }

        internal static void MasterChanged(bool headset)
        {
            for (int i = active.Count - 1; i >= 0; i--)
                if (active[i].headset == headset) active[i].ApplyGain();
        }

        internal static void AmbientRouteChanged()
        {
            lastErrors[0] = null;
            // Ambience loops reopen on the next update. A short test tone ends at the old endpoint.
            for (int i = active.Count - 1; i >= 0; i--)
                if (!active[i].headset) active[i].Stop();
        }

        internal static string DeviceStatus(bool headset)
        {
            string name = DeviceName(headset);
            int result = AudioRouteStatus(NativeRoute(headset));
            return result == 0 ? name + " 再生端子あり" : DescribeError(name, result);
        }

        private static Demo2OutputRoute NativeRoute(bool headset) =>
            headset ? Demo2OutputRoute.Quest : Demo2ExhibitAudio.AmbienceRoute;

        private static string DeviceName(bool headset) =>
            headset ? "Quest (Oculus Virtual Audio Device)" : Demo2ExhibitAudio.SpeakerRouteName;

        public bool IsPlaying
        {
            get
            {
                if (player == IntPtr.Zero) return false;
                int result = AudioPlaying(player);
                if (result == 0) return true;
                if (result < 0) SetError(result);
                Stop();
                return false;
            }
        }

        public bool Play(AudioClip clip, bool loop = false)
        {
            Stop();
            Error = null;
            if (clip == null || clip.samples <= 0 || (clip.channels != 1 && clip.channels != 2))
            {
                lastErrors[Route] = Error = "モノまたはステレオの音声クリップが必要です。";
                return false;
            }

            try
            {
                var samples = loop && clip == cachedLoop ? loopSamples : null;
                if (samples == null)
                {
                    samples = new float[checked(clip.samples * clip.channels)];
                    if (!clip.GetData(samples, 0))
                    {
                        lastErrors[Route] = Error = clip.name + " のPCMデータを読み込めません。";
                        return false;
                    }
                    if (loop) { cachedLoop = clip; loopSamples = samples; }
                }
                pinnedSamples = GCHandle.Alloc(samples, GCHandleType.Pinned);
                int result = AudioPlay(NativeRoute(headset), pinnedSamples.AddrOfPinnedObject(), clip.samples,
                    clip.channels, clip.frequency, loop ? 1 : 0, left * Master, right * Master, out player);
                if (result == 0)
                {
                    active.Add(this);
                    lastErrors[Route] = null;
                    return true;
                }
                SetError(result);
            }
            catch (Exception e) { lastErrors[Route] = Error = e.Message; }
            Stop();
            return false;
        }

        public void SetStereoGain(float left, float right)
        {
            left = Mathf.Clamp01(left);
            right = Mathf.Clamp01(right);
            if (Mathf.Approximately(this.left, left) && Mathf.Approximately(this.right, right)) return;
            this.left = left;
            this.right = right;
            if (player != IntPtr.Zero) ApplyGain();
        }

        private void ApplyGain()
        {
            int result = AudioGains(player, left * Master, right * Master);
            if (result < 0) { SetError(result); Stop(); }
        }

        private void SetError(int result) => lastErrors[Route] = Error = DescribeError(DeviceName(headset), result);

        private static string DescribeError(string device, int result)
        {
            return result == unchecked((int)0x80070490)
                ? device + " の再生端子が接続されていません。"
                : result == unchecked((int)0x80070034) ? device + " の再生端子が複数あります。Windows のサウンド設定を確認してください。"
                : device + " の再生エラー (0x" + result.ToString("X8") + ")";
        }

        public void Stop()
        {
            if (player != IntPtr.Zero)
            {
                active.Remove(this);
                AudioStop(player);
                player = IntPtr.Zero;
            }
            if (pinnedSamples.IsAllocated) pinnedSamples.Free();
        }

        public void Dispose()
        {
            Stop();
            cachedLoop = null;
            loopSamples = null;
        }

        [DllImport(Plugin, CallingConvention = CallingConvention.Cdecl)]
        private static extern int AudioRouteStatus(Demo2OutputRoute route);
        [DllImport(Plugin, CallingConvention = CallingConvention.Cdecl)]
        private static extern int AudioPlay(Demo2OutputRoute route, IntPtr samples, int frames, int channels, int rate,
            int loop, float left, float right, out IntPtr player);
        [DllImport(Plugin, CallingConvention = CallingConvention.Cdecl)]
        private static extern int AudioPlaying(IntPtr player);
        [DllImport(Plugin, CallingConvention = CallingConvention.Cdecl)]
        private static extern int AudioGains(IntPtr player, float left, float right);
        [DllImport(Plugin, CallingConvention = CallingConvention.Cdecl)]
        private static extern void AudioStop(IntPtr player);
    }
}
