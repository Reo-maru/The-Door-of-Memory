using System;
using UnityEngine;

namespace MemoryDoor.Demo2
{
    [DisallowMultipleComponent]
    public sealed class Demo2ExhibitAudio : MonoBehaviour
    {
        private const string SpeakerKey = "MemoryDoor.Demo2.Exhibit.SpeakerLevel";
        private const string HeadsetKey = "MemoryDoor.Demo2.Exhibit.HeadsetLevel";
        private const string RouteKey = "MemoryDoor.Demo2.Exhibit.RealtekHeadphones";
        private static bool? realtekHeadphones;
        private static float speaker = -1f, headset = -1f;
        private static bool savePending;
        private static double saveAfter;
        private double checkAfter = -1, testEnds;
        private string speakerDevice, headsetDevice;
        private Demo2AudioOutput test;
        private AudioClip testClip;
        private bool testingHeadset;
        private Demo2OutputRoute lastCheckedRoute;

        public static bool UseRealtekHeadphones
        {
            get
            {
                if (!realtekHeadphones.HasValue) realtekHeadphones = PlayerPrefs.GetInt(RouteKey, 1) != 0;
                return realtekHeadphones.Value;
            }
            set
            {
                if (UseRealtekHeadphones == value) return;
                realtekHeadphones = value;
                PlayerPrefs.SetInt(RouteKey, value ? 1 : 0);
                PlayerPrefs.Save();
                Demo2AudioOutput.AmbientRouteChanged();
            }
        }

        internal static Demo2OutputRoute AmbienceRoute => UseRealtekHeadphones ? Demo2OutputRoute.RealtekHeadphones : Demo2OutputRoute.Ur242;
        public static string SpeakerRouteName => UseRealtekHeadphones ? "ヘッドフォン (Realtek(R) Audio)" : "Steinberg UR242";

        public static float SpeakerLevel
        {
            get => speaker >= 0f ? speaker : (speaker = Mathf.Clamp01(PlayerPrefs.GetFloat(SpeakerKey, 1f)));
            set => SetLevel(false, value);
        }

        public static float HeadsetLevel
        {
            get => headset >= 0f ? headset : (headset = Mathf.Clamp01(PlayerPrefs.GetFloat(HeadsetKey, 1f)));
            set => SetLevel(true, value);
        }

        private static void SetLevel(bool isHeadset, float value)
        {
            value = Mathf.Clamp01(value);
            if (Mathf.Approximately(value, isHeadset ? HeadsetLevel : SpeakerLevel)) return;
            if (isHeadset) headset = value;
            else speaker = value;
            PlayerPrefs.SetFloat(isHeadset ? HeadsetKey : SpeakerKey, value);
            savePending = true;
            saveAfter = Time.realtimeSinceStartupAsDouble + .4;
            Demo2AudioOutput.MasterChanged(isHeadset);
        }

        public string SpeakerStatus => Status(false);
        public string HeadsetStatus => Status(true);

        private string Status(bool isHeadset)
        {
            if (Time.realtimeSinceStartupAsDouble >= checkAfter || lastCheckedRoute != AmbienceRoute)
            {
                lastCheckedRoute = AmbienceRoute;
                checkAfter = Time.realtimeSinceStartupAsDouble + 4;
                RefreshDevices();
            }
            string device = isHeadset ? headsetDevice : speakerDevice;
            string error = Demo2AudioOutput.LastError(isHeadset);
            if (!string.IsNullOrEmpty(error)) return device + " ／ 直近の再生エラー " + error;
            if ((isHeadset ? HeadsetLevel : SpeakerLevel) <= 0f) return device + " ／ 音量 0%";
            if (test != null && testingHeadset == isHeadset && test.IsPlaying) return device + " ／ 確認音を再生中";
            return device + (Demo2AudioOutput.HasActiveOutput(isHeadset) ? " ／ 再生中" : " ／ 待機中");
        }

        public void TestSpeakers() => StartTest(false);
        public void TestHeadset() => StartTest(true);

        private void StartTest(bool isHeadset)
        {
            StopTests();
            if (!isActiveAndEnabled) return;
            const int rate = 24000, frames = 14400;
            var samples = new float[frames];
            for (int i = 0; i < frames; i++)
            {
                float t = i / (float)rate;
                float phase = t < .3f ? t : t - .3f;
                float envelope = Mathf.Clamp01(phase / .02f) * Mathf.Clamp01((.23f - phase) / .04f);
                samples[i] = .14f * envelope * Mathf.Sin(2 * Mathf.PI * (t < .3f ? 440f : 660f) * phase);
            }
            testClip = AudioClip.Create("Demo2 確認音", frames, 1, rate, false);
            testClip.SetData(samples, 0);
            testingHeadset = isHeadset;
            test = new Demo2AudioOutput(isHeadset);
            if (!test.Play(testClip)) { StopTests(); return; }
            testEnds = Time.realtimeSinceStartupAsDouble + testClip.length + .25;
        }

        public void StopTests()
        {
            test?.Dispose();
            test = null;
            if (testClip) Destroy(testClip);
            testClip = null;
        }

        private void Update()
        {
            if (savePending && Time.realtimeSinceStartupAsDouble >= saveAfter) SaveLevels();
            if (test != null && (!test.IsPlaying || Time.realtimeSinceStartupAsDouble >= testEnds)) StopTests();
        }

        private static void SaveLevels()
        {
            if (!savePending) return;
            PlayerPrefs.Save();
            savePending = false;
        }

        private void OnDisable()
        {
            StopTests();
            SaveLevels();
        }

        private void RefreshDevices()
        {
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
            try
            {
                speakerDevice = Demo2AudioOutput.DeviceStatus(false);
                headsetDevice = Demo2AudioOutput.DeviceStatus(true);
            }
            catch (Exception e)
            {
                speakerDevice = headsetDevice = "Windows の再生端子を取得できません " + e.Message;
            }
#else
            speakerDevice = headsetDevice = "Windows PC で再生端子を確認してください";
#endif
        }

    }
}
