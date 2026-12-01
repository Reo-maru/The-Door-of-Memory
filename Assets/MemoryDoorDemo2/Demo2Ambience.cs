#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
#define DEMO2_WINDOWS_AUDIO
#endif

using System;
using System.Text.RegularExpressions;
using UnityEngine;

namespace MemoryDoor.Demo2
{
    [DisallowMultipleComponent, RequireComponent(typeof(TrackedDoorPortal))]
    public sealed class Demo2Ambience : MonoBehaviour
    {
        [SerializeField] private AudioClip outdoorAmbience;
        [SerializeField] private AudioClip street;
        [SerializeField] private AudioClip station;
        [SerializeField] private AudioClip birds;
        [SerializeField] private AudioClip waterfall;
        [SerializeField] private AudioClip rain;
        [SerializeField] private MemoryWeatherController weather;
        [SerializeField, Range(0, 1)] private float volume = .7f;
        private static readonly Regex GreenSpace = new Regex("公園|庭園|植物園|森林|高原|鎮守の杜|明治神宮");
        private static readonly Regex UrbanStreet = new Regex("交差点|商店街|繁華街|大通り|スクランブル");
        private TrackedDoorPortal portal;
        private SpeakerLoop surroundings, rainfall;
        private AudioClip localSound;
        private string lastPlace;
        private bool inside, paused;

        private void Awake()
        {
            portal = GetComponent<TrackedDoorPortal>();
            surroundings = new SpeakerLoop(gameObject);
            rainfall = new SpeakerLoop(gameObject);
        }

        private void LateUpdate()
        {
            if (paused || !portal.isActiveAndEnabled || !portal.IsInsideMemory || !portal.mover || portal.mover.IsSearching)
            {
                if (inside) StopAmbience();
                return;
            }
            var mover = portal.mover;
            if (!inside || lastPlace != mover.DestinationName)
            {
                lastPlace = mover.DestinationName;
                localSound = SelectSound(mover);
            }
            inside = true;
            float wet = weather && weather.isActiveAndEnabled ? weather.Current.RainAmount : 0f;
            float altitude = portal.BalloonRide ? portal.BalloonRide.Altitude : 0f;
            float groundGain = Mathf.Lerp(1f, .55f, Mathf.InverseLerp(15f, 120f, altitude));
            surroundings.Update(localSound, volume * groundGain * (1f - wet * .32f));
            rainfall.Update(wet > 0f ? rain : null, volume * wet);
        }

        private AudioClip SelectSound(PlaceSearchMover mover)
        {
            string name = mover.DestinationName ?? "";
            if (mover.IsStationDestination || name.EndsWith("駅", StringComparison.Ordinal)) return station ? station : outdoorAmbience;
            if (mover.IsWaterfallDestination || name.EndsWith("滝", StringComparison.Ordinal) ||
                name.EndsWith("瀧", StringComparison.Ordinal)) return waterfall ? waterfall : outdoorAmbience;
            if (GreenSpace.IsMatch(name)) return birds ? birds : outdoorAmbience;
            if (!mover.IsNaturalDestination && (UrbanStreet.IsMatch(name) || mover.HasSurveyedBuildingsNearby ||
                (mover.IsMunicipalityDestination && (name.EndsWith("市", StringComparison.Ordinal) || name.EndsWith("区", StringComparison.Ordinal)))))
                return street ? street : outdoorAmbience;
            return outdoorAmbience;
        }

        private void StopAmbience()
        {
            inside = false;
            lastPlace = null;
            localSound = null;
            surroundings?.Stop();
            rainfall?.Stop();
        }

        private void OnApplicationPause(bool value)
        {
            paused = value;
            if (value) StopAmbience();
        }

#if UNITY_EDITOR
        private void OnEnable() => UnityEditor.EditorApplication.pauseStateChanged += EditorPaused;
        private void EditorPaused(UnityEditor.PauseState state)
        {
            if (state == UnityEditor.PauseState.Paused) StopAmbience();
        }
#endif
        private void OnDisable()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.pauseStateChanged -= EditorPaused;
#endif
            StopAmbience();
        }

        // One looping voice per layer. Change gain without reopening the endpoint each frame.
        private sealed class SpeakerLoop
        {
            private AudioClip playing;
            private float gain;
#if DEMO2_WINDOWS_AUDIO
            private readonly Demo2AudioOutput output = new Demo2AudioOutput(headset: false);
            private float checkAfter;
            private Demo2OutputRoute route;
            private string lastError;

            internal SpeakerLoop(GameObject _) { }
#else
            private readonly AudioSource output;
            internal SpeakerLoop(GameObject owner)
            {
                output = owner.AddComponent<AudioSource>();
                output.playOnAwake = false;
                output.loop = true;
                output.spatialBlend = 0;
            }
#endif
            internal void Update(AudioClip wanted, float targetGain)
            {
#if DEMO2_WINDOWS_AUDIO
                if (route != Demo2ExhibitAudio.AmbienceRoute)
                {
                    route = Demo2ExhibitAudio.AmbienceRoute;
                    playing = null;
                    gain = checkAfter = 0f;
                    lastError = null;
                }
#endif
                if (!playing && !wanted) return;
                bool changing = playing && playing != wanted;
                gain = Mathf.MoveTowards(gain, changing ? 0f : targetGain, Time.unscaledDeltaTime * .9f);
                if (changing && gain == 0f) Stop();
                if (!playing && !wanted) return;
#if DEMO2_WINDOWS_AUDIO
                float now = Time.unscaledTime;
                if (now >= checkAfter)
                {
                    checkAfter = now + 2f;
                    if (playing && !output.IsPlaying) playing = null;
                    if (!playing && wanted)
                    {
                        gain = 0f;
                        output.SetStereoGain(0f, 0f);
                        if (output.Play(wanted, loop: true)) { playing = wanted; lastError = null; }
                        else if (lastError != output.Error)
                        {
                            lastError = output.Error;
                            Debug.LogWarning("環境音の出力先を確認してください。 " + lastError);
                        }
                    }
                }
                if (playing) output.SetStereoGain(gain, gain);
#else
                if (!playing && wanted)
                {
                    gain = 0f;
                    output.volume = 0f;
                    output.clip = playing = wanted;
                    output.Play();
                }
                output.volume = gain;
#endif
            }

            internal void Stop()
            {
#if DEMO2_WINDOWS_AUDIO
                output.Dispose();
                checkAfter = 0f;
                lastError = null;
#else
                output.Stop();
                output.clip = null;
#endif
                playing = null;
                gain = 0f;
            }
        }
    }
}
