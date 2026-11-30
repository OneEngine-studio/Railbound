using UnityEngine;
using UnityEngine.Audio;

namespace Railbound.Audio
{
    /// <summary>
    /// Makes the Master, Music, SFX and UI volume sliders apply to everything that plays. Almost no AudioSource was routed to the
    /// mixer the sliders drive, so the sliders did little. Every source without a mixer group gets one here (new sources within half
    /// a second; pooled sources call <see cref="Route"/> when they are made), the saved volumes are applied at start, and the
    /// vehicles (which use NWH's own mixer) get the same Master x SFX level.
    /// </summary>
    public sealed class AudioRouter : MonoBehaviour
    {
        private const float ScanInterval = 0.5f;
        private const float MusicMinSeconds = 20f;

        private static AudioMixer mixer;
        private static AudioMixerGroup music, sfx, ui;
        private float nextScan;
        private bool volumesApplied;

        /// <summary>Master x SFX as saved by the sliders (0..1), for audio outside the mixer.</summary>
        public static float EffectsLevel => Saved("MasterVolume") * Saved("SFXVolume");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Create()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return;   // dedicated server
            if (!Load()) return;
            var go = new GameObject("[Audio] Router");
            DontDestroyOnLoad(go);
            go.AddComponent<AudioRouter>();
        }

        private static bool Load()
        {
            if (mixer != null) return true;
            mixer = Resources.Load<AudioMixer>("Audio/_Mixer");
            if (mixer == null) { Debug.LogWarning("[AudioRouter] Resources/Audio/_Mixer is missing."); return false; }
            music = Group("Music");
            sfx = Group("SFX");
            ui = Group("UI");
            return true;
        }

        private static AudioMixerGroup Group(string name)
        {
            foreach (var g in mixer.FindMatchingGroups(name))
                if (g.name == name) return g;
            Debug.LogWarning($"[AudioRouter] The mixer has no '{name}' group.");
            return null;
        }

        private static float Saved(string key) => Mathf.Clamp01(PlayerPrefs.GetFloat("Slider_" + key, 1f));

        private static void ApplyVolume(string parameter, string key)
        {
            if (PlayerPrefs.HasKey("Slider_" + key)) mixer.SetFloat(parameter, Mathf.Log10(Mathf.Max(0.0001f, Saved(key))) * 20f);
        }

        /// <summary>Routes one source to its slider's group. Sources that already have a group keep it.</summary>
        public static void Route(AudioSource source)
        {
            if (source == null || source.outputAudioMixerGroup != null || !Load()) return;
            AudioMixerGroup target = sfx;
            if (source.gameObject.name.StartsWith("[UI]") || source.GetComponentInParent<Canvas>() != null) target = ui;
            else if (source.loop && source.spatialBlend < 0.5f && source.clip != null && source.clip.length >= MusicMinSeconds) target = music;
            if (target != null) source.outputAudioMixerGroup = target;
        }

        /// <summary>Routes a long looping effect (ambience, hum) to the SFX slider; <see cref="Route"/> would take it for music.</summary>
        public static void RouteEffect(AudioSource source)
        {
            if (source != null && Load() && sfx != null) source.outputAudioMixerGroup = sfx;
        }

        private void Update()
        {
            // the mixer ignores values set before the first frame
            if (!volumesApplied)
            {
                volumesApplied = true;
                ApplyVolume("Master", "MasterVolume");
                ApplyVolume("Music", "MusicVolume");
                ApplyVolume("SFX", "SFXVolume");
                ApplyVolume("UI", "UIVolume");
            }
            if (Time.unscaledTime < nextScan) return;
            nextScan = Time.unscaledTime + ScanInterval;
            foreach (var source in FindObjectsByType<AudioSource>(FindObjectsSortMode.None)) Route(source);
            float level = EffectsLevel;
            foreach (var vehicle in Railbound.Vehicles.RailboundVehicle.All)
                if (vehicle != null) vehicle.SetSoundLevel(level);
        }
    }
}
