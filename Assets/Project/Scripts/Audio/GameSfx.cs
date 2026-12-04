using System.Collections.Generic;
using UnityEngine;

namespace Railbound.Audio
{
    /// <summary>
    /// One-shot game sounds from Resources/Audio/Sonniss (see SOURCES.md there: those files may only exist in a private
    /// repository) or Resources/Audio/CC0. A missing clip is simply not played, so the game also builds without them.
    /// </summary>
    public static class GameSfx
    {
        // licensed clips first, then Creative Commons 0 ones
        private static readonly string[] Folders = { "Audio/Sonniss/", "Audio/CC0/", "Audio/Drop/" };
        private const int Voices = 12;

        private static readonly Dictionary<string, AudioClip[]> cache = new Dictionary<string, AudioClip[]>();
        private static readonly List<AudioSource> pool = new List<AudioSource>();
        private static Transform root;
        private static int next;

        /// <summary>Test aid: how many sounds were started.</summary>
        public static int Played { get; private set; }
        /// <summary>Test aid: the last sounds started, as "name=clip".</summary>
        public static readonly List<string> Recent = new List<string>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            cache.Clear();
            pool.Clear();
            root = null;
            next = 0;
            Played = 0;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void HookExplosions()
        {
            JUTPS.PhysicsScripts.Explosion.Exploded -= OnExplosion;
            JUTPS.PhysicsScripts.Explosion.Exploded += OnExplosion;
        }

        private static void OnExplosion(JUTPS.PhysicsScripts.Explosion e)
        {
            if (e == null) return;
            PlayAt("explosion_grenade", e.transform.position, 1f, 280f);
            Railbound.Feel.CameraFeel.Shake(e.transform.position, 30f);
        }

        private static bool Silent => SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null;

        /// <summary>The clip of that name, or the numbered variants (name_1, name_2, ...); empty when there is none.</summary>
        public static AudioClip[] Clips(string name)
        {
            if (cache.TryGetValue(name, out var found)) return found;
            var list = new List<AudioClip>();
            foreach (var folder in Folders)
            {
                var single = Resources.Load<AudioClip>(folder + name);
                if (single != null) list.Add(single);
                for (int i = 1; ; i++)
                {
                    var variant = Resources.Load<AudioClip>(folder + name + "_" + i);
                    if (variant == null) break;
                    list.Add(variant);
                }
                if (list.Count > 0) break;
            }
            return cache[name] = list.ToArray();
        }

        public static AudioClip Clip(string name)
        {
            var clips = Clips(name);
            return clips.Length > 0 ? clips[Random.Range(0, clips.Length)] : null;
        }

        /// <summary>A sound heard by this player only (announcer, warnings).</summary>
        public static bool Play2D(string name, float volume = 1f) => Note(name, Start(Clip(name), Vector3.zero, volume, 0f, 1f));

        /// <summary>A clip loaded elsewhere, heard by this player only.</summary>
        public static bool PlayClip2D(AudioClip clip, float volume = 1f) => Note(clip != null ? clip.name : "?", Start(clip, Vector3.zero, volume, 0f, 1f));

        /// <summary>A sound in the world, silent beyond <paramref name="range"/> metres.</summary>
        public static bool PlayAt(string name, Vector3 position, float volume, float range)
        {
            // out of earshot: no voice spent on it (it would only cut off a sound that can be heard)
            var listener = Camera.main;
            if (listener != null && (listener.transform.position - position).sqrMagnitude > range * range) return false;
            return Note(name, Start(Clip(name), position, volume, 1f, range));
        }

        private static bool Note(string name, bool started)
        {
            if (started && pool.Count > 0)
            {
                var s = pool[(next + Voices - 1) % Voices < pool.Count ? (next + Voices - 1) % Voices : pool.Count - 1];
                Recent.Add(name + "=" + (s.clip != null ? s.clip.name : "?") + (s.isPlaying ? "" : "(not playing)"));
                if (Recent.Count > 40) Recent.RemoveAt(0);
            }
            return started;
        }

        private static bool Start(AudioClip clip, Vector3 position, float volume, float spatial, float range)
        {
            if (clip == null || Silent) return false;
            if (root == null)
            {
                var go = new GameObject("[Audio] Game Sfx");
                Object.DontDestroyOnLoad(go);
                root = go.transform;
                pool.Clear();
            }
            if (pool.Count < Voices)
            {
                var go = new GameObject("SfxVoice " + pool.Count);
                go.transform.SetParent(root, false);
                var made = go.AddComponent<AudioSource>();
                made.playOnAwake = false;
                made.dopplerLevel = 0f;
                made.rolloffMode = AudioRolloffMode.Linear;
                AudioRouter.Route(made);
                pool.Add(made);
                next = pool.Count - 1;
            }
            var s = pool[next];
            next = (next + 1) % Voices;
            s.transform.position = position;
            s.spatialBlend = spatial;
            s.minDistance = Mathf.Max(1f, range * 0.08f);
            s.maxDistance = Mathf.Max(2f, range);
            s.volume = volume;
            s.pitch = spatial > 0f ? Random.Range(0.95f, 1.05f) : 1f;
            s.clip = clip;
            s.Play();
            Played++;
            return true;
        }
    }
}
