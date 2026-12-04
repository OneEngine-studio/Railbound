using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Railbound.Audio
{
    /// <summary>
    /// The audio engine's start-up settings and the end of a scene's sound.
    ///
    /// Start-up: a 512-sample DSP buffer (the project's 1024 added about 20 ms more between an action and its sound) and 64 real
    /// voices (32 stole sounds in a busy fight: a shot or footstep cut off mid-way).
    ///
    /// Scene end: the game's pooled sound objects (one-shots, gunshots including ones scheduled for later by the speed of sound,
    /// pickups, movement, the match soundscape) live across scenes, so a sound still ringing when a match ended carried on in the
    /// lobby. When a scene unloads, every sound still playing from those objects fades out over 0.15 s (no click) and stops. The
    /// interface sounds and the elimination sound (which closes itself) are left alone.
    /// </summary>
    public class AudioLifecycle : MonoBehaviour
    {
        private const float FadeSeconds = 0.15f;
        private static AudioLifecycle instance;

        /// <summary>Test aid: sounds stopped at the last scene change.</summary>
        public static int LastStopped { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Boot()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return;   // dedicated server: no audio
            var config = AudioSettings.GetConfiguration();
            if (config.dspBufferSize != 512 || config.numRealVoices < 64)
            {
                config.dspBufferSize = 512;
                config.numRealVoices = Mathf.Max(64, config.numRealVoices);
                if (!AudioSettings.Reset(config)) Debug.LogWarning("[Audio] Could not apply the 512-sample buffer and 64 voices.");
            }
            var c = AudioSettings.GetConfiguration();
            Debug.Log($"[Audio] DSP buffer {c.dspBufferSize}, real voices {c.numRealVoices}, sample rate {c.sampleRate}.");

            var go = new GameObject("[Audio] Lifecycle");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<AudioLifecycle>();
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            SceneManager.sceneUnloaded += OnSceneUnloaded;
        }

        private static void OnSceneUnloaded(Scene scene)
        {
            if (instance != null) instance.StartCoroutine(instance.Silence());
        }

        // the objects kept across scenes (DontDestroyOnLoad): their sounds belong to the scene that just ended
        private IEnumerator Silence()
        {
            var fading = new List<(AudioSource source, float from)>();
            foreach (var root in gameObject.scene.GetRootGameObjects())
            {
                if (root == null || root.name.StartsWith("[UI]") || root.name.StartsWith("[Intro]")) continue;   // interface sounds and the studio intro go on
                foreach (var s in root.GetComponentsInChildren<AudioSource>(true))
                {
                    if (s == null || !s.isPlaying) continue;
                    if (s.GetComponentInParent<Railbound.Gameplay.DeathAudio>() != null) continue;   // closes itself (quickly, in the lobby)
                    fading.Add((s, s.volume));
                }
            }
            LastStopped = fading.Count;
            if (fading.Count == 0) yield break;
            float t = 0f;
            while (t < FadeSeconds)
            {
                t += Time.unscaledDeltaTime;
                float k = 1f - Mathf.Clamp01(t / FadeSeconds);
                foreach (var (s, from) in fading) if (s != null) s.volume = from * k;
                yield return null;
            }
            foreach (var (s, _) in fading) if (s != null) { s.Stop(); s.volume = 0f; }   // each pool sets its volume again when it next plays
            Debug.Log($"[Audio] Scene ended: {fading.Count} sound(s) faded out.");
        }
    }
}
