using System.Collections.Generic;
using JUTPS;
using Railbound.Audio;
using UnityEngine;

namespace Railbound.Feel
{
    /// <summary>
    /// Jump and landing sounds for every character near the camera (players and bots, from what is seen on this machine, so nothing
    /// is sent over the network), footsteps quieter when crouched or prone, and the local player's landing dip and sprint view.
    /// </summary>
    public sealed class MovementFeel : MonoBehaviour
    {
        private const float HearDistance = 45f;
        private const float GroundProbe = 0.45f;
        private const float MinAirSeconds = 0.18f;
        private const float JumpUpSpeed = 1.5f;
        private const float MinLandSpeed = 3f;
        private const float HardLandSpeed = 11f;
        private const float SprintSpeed = 5.5f;

        private sealed class Track
        {
            public JUCharacterController character;
            public AudioSource body;
            public float baseVolume, airTime, fallSpeed;
            public Vector3 last;
            public bool grounded = true, seen;
        }

        private readonly List<Track> tracks = new List<Track>();
        private readonly List<AudioSource> voices = new List<AudioSource>();
        private readonly RaycastHit[] hits = new RaycastHit[8];
        private AudioClip jumpClip, landClip;
        private float nextScan;
        private int nextVoice;

        /// <summary>Test aid: jumps and landings heard since start.</summary>
        public static int Jumps { get; private set; }
        public static int Landings { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Create()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return;   // dedicated server
            var go = new GameObject("[Feel] Movement");
            DontDestroyOnLoad(go);
            go.AddComponent<MovementFeel>();
        }

        private void Awake()
        {
            jumpClip = Resources.Load<AudioClip>("Audio/Movement/Jump");
            landClip = Resources.Load<AudioClip>("Audio/Movement/Player_Land");
            for (int i = 0; i < 8; i++)
            {
                var go = new GameObject("MoveVoice " + i);
                go.transform.SetParent(transform, false);
                var s = go.AddComponent<AudioSource>();
                s.playOnAwake = false;
                s.dopplerLevel = 0f;
                s.rolloffMode = AudioRolloffMode.Linear;
                s.minDistance = 2f;
                s.maxDistance = HearDistance;
                AudioRouter.Route(s);
                voices.Add(s);
            }
        }

        private void OnEnable() => JUTPS.WeaponSystem.Weapon.OnAnyShot += OnShot;
        private void OnDisable() => JUTPS.WeaponSystem.Weapon.OnAnyShot -= OnShot;

        private static void OnShot(JUTPS.WeaponSystem.Weapon weapon)
        {
            var me = JUGameManager.PlayerController;
            if (me != null && weapon != null && weapon.transform.IsChildOf(me.transform)) CameraFeel.Kick(KickFor(weapon.ItemName));
        }

        private static float KickFor(string weapon)
        {
            switch (weapon)
            {
                case "M82": return 1.6f;
                case "Benelli M4": return 1.2f;
                case "UMP": return 0.3f;
                default: return 0.55f;   // pistols and anything new
            }
        }

        private void LateUpdate()
        {
            if (Time.unscaledTime >= nextScan) { nextScan = Time.unscaledTime + 1f; Scan(); }
            var cam = Camera.main;
            float dt = Time.deltaTime;
            var me = JUGameManager.PlayerController;
            if (me == null) CameraFeel.SetSprinting(false);
            if (cam == null || dt <= 0f) return;

            foreach (var t in tracks)
            {
                var c = t.character;
                if (c == null) continue;
                bool local = c == me;
                Vector3 p = c.transform.position;
                Vector3 step = p - t.last;
                t.last = p;
                bool skip = !t.seen || c.IsDead || c.IsDriving || c.IsRagdolled || !c.gameObject.activeInHierarchy
                            || step.sqrMagnitude > 25f || (p - cam.transform.position).sqrMagnitude > HearDistance * HearDistance;
                t.seen = true;
                if (skip)
                {
                    t.grounded = true; t.airTime = 0f; t.fallSpeed = 0f;
                    if (local) CameraFeel.SetSprinting(false);
                    continue;
                }

                if (t.body != null) t.body.volume = t.baseVolume * (c.IsProne ? 0.25f : c.IsCrouched ? 0.45f : 1f);

                float up = step.y / dt;
                bool grounded = OnGround(c.transform, p);
                if (!grounded)
                {
                    if (t.grounded && up > JumpUpSpeed) { Play(jumpClip, p, 0.5f, local); Jumps++; }
                    t.airTime += dt;
                    t.fallSpeed = Mathf.Max(t.fallSpeed, -up);
                }
                else if (!t.grounded)
                {
                    if (t.airTime >= MinAirSeconds && t.fallSpeed >= MinLandSpeed)
                    {
                        float hard = Mathf.InverseLerp(MinLandSpeed, HardLandSpeed, t.fallSpeed);
                        Play(landClip, p, Mathf.Lerp(0.4f, 1f, hard), local);
                        if (local) CameraFeel.Land(Mathf.Lerp(0.35f, 1f, hard));
                        GroundFx.Landing(p, hard);
                        Landings++;
                    }
                    t.airTime = 0f; t.fallSpeed = 0f;
                }
                t.grounded = grounded;

                if (local) CameraFeel.SetSprinting(grounded && !c.IsCrouched && !c.IsProne && new Vector2(step.x, step.z).magnitude / dt > SprintSpeed);
            }
        }

        private bool OnGround(Transform self, Vector3 position)
        {
            int n = Physics.RaycastNonAlloc(position + Vector3.up * 0.2f, Vector3.down, hits, 0.2f + GroundProbe, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
                if (!hits[i].collider.transform.IsChildOf(self)) return true;
            return false;
        }

        private void Play(AudioClip clip, Vector3 position, float volume, bool own)
        {
            if (clip == null) return;
            var s = voices[nextVoice];
            nextVoice = (nextVoice + 1) % voices.Count;
            s.transform.position = position;
            s.spatialBlend = own ? 0f : 1f;
            s.volume = own ? volume * 0.7f : volume;
            s.pitch = Random.Range(0.94f, 1.06f);
            s.clip = clip;
            s.Play();
        }

        private const float VoiceRange = 35f;

        // the characters' grass and stone sets get the recorded steps (the stock ones stay where there is none)
        private static void UseFootsteps(JUCharacterController c)
        {
            foreach (var steps in c.GetComponentsInChildren<JUTPS.FX.JUFootstep>(true))
            {
                if (steps.FootstepAudioClips == null) continue;
                foreach (var set in steps.FootstepAudioClips)
                {
                    var clips = set.SurfaceTag == "Grass" ? GameSfx.Clips("step_grass") : set.SurfaceTag == "Stone" ? GameSfx.Clips("step_stone") : null;
                    if (clips != null && clips.Length > 0) set.AudioClips = new List<AudioClip>(clips);
                }
            }
        }

        private static readonly HashSet<JUCharacterController> voiced = new HashSet<JUCharacterController>();

        /// <summary>Test aid: the character's hurt and death voices are hooked.</summary>
        public static bool HasVoice(GameObject go) => go != null && voiced.Contains(go.GetComponent<JUCharacterController>());

        private void HookVoice(JUCharacterController c)
        {
            voiced.Add(c);
            var health = c.GetComponent<JUHealth>();
            if (health == null) return;
            float quietUntil = 0f;
            health.OnTakeDamage += (damage, at) =>
            {
                if (health == null || health.IsDead || damage < 4f || Time.time < quietUntil) return;
                quietUntil = Time.time + 0.6f;
                Voice(c, "hurt", 0.75f);
            };
            health.OnDeath.AddListener(() => Voice(c, "death", 0.9f));
        }

        private static void Voice(JUCharacterController c, string sound, float volume)
        {
            if (c == null) return;
            if (c == JUGameManager.PlayerController) { GameSfx.Play2D(sound, volume * 0.8f); return; }
            GameSfx.PlayAt(sound, c.transform.position + Vector3.up * 1.6f, volume, VoiceRange);
        }

        private void Scan()
        {
            tracks.RemoveAll(t => t.character == null);
            foreach (var c in FindObjectsByType<JUCharacterController>(FindObjectsSortMode.None))
            {
                if (tracks.Exists(t => t.character == c)) continue;
                var source = c.GetComponent<AudioSource>();
                var swinger = c;   // punches this machine starts (its own player and, offline, any character)
                c.AnimatorTriggerSet += trigger =>
                {
                    if (swinger != null && trigger == swinger.AnimatorParameters.Punch)
                        GameSfx.PlayAt("melee_swing", swinger.transform.position + Vector3.up, 0.7f, 25f);
                };
                UseFootsteps(c);
                HookVoice(c);
                tracks.Add(new Track { character = c, body = source, baseVolume = source != null ? source.volume : 1f, last = c.transform.position });
            }
        }
    }
}
