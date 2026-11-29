using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using JUTPS;
using Unity.Netcode;
using UnityEngine;

namespace Railbound.Audio
{
    /// <summary>
    /// Test aid, client only: <c>-audioprobe DIR</c>. In a live match it writes DIR/audio.txt: how the audio sources are routed to the
    /// mixer, the saved volumes against the mixer's, other players' body sound settings, the footstep surface at points around the
    /// player, the surface found on a bot's body, and that opening the pause leaves time running.
    /// </summary>
    public class AudioProbeTestAid : MonoBehaviour
    {
        private string dir;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            string[] a = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++)
            {
                if (a[i] != "-audioprobe" || Application.isBatchMode) continue;
                var go = new GameObject("[Test] Audio probe");
                DontDestroyOnLoad(go);
                go.AddComponent<AudioProbeTestAid>().dir = a[i + 1];
                return;
            }
        }

        private static GameObject Me => JUGameManager.PlayerController != null ? JUGameManager.PlayerController.gameObject : null;

        private IEnumerator Start()
        {
            Directory.CreateDirectory(dir);
            float waited = 0f;
            while (waited < 240f && (Me == null || BR.BRMatchCoordinator.Instance == null || !BR.BRMatchCoordinator.Instance.IsMatchLive))
            { waited += 0.5f; yield return new WaitForSecondsRealtime(0.5f); }
            yield return new WaitForSecondsRealtime(12f);   // a second client has time to join
            var r = new StringBuilder();

            var sources = FindObjectsByType<AudioSource>(FindObjectsSortMode.None);
            r.AppendLine($"sources {sources.Length}, without a mixer group {sources.Count(s => s.outputAudioMixerGroup == null)}");
            foreach (var g in sources.Where(s => s.outputAudioMixerGroup != null).GroupBy(s => s.outputAudioMixerGroup.audioMixer.name + "/" + s.outputAudioMixerGroup.name))
                r.AppendLine($"  group {g.Key}: {g.Count()}");

            var mixer = Resources.Load<UnityEngine.Audio.AudioMixer>("Audio/_Mixer");
            foreach (var (param, key) in new[] { ("Master", "MasterVolume"), ("Music", "MusicVolume"), ("SFX", "SFXVolume"), ("UI", "UIVolume") })
            {
                float db = float.NaN;
                if (mixer != null) mixer.GetFloat(param, out db);
                r.AppendLine($"volume {param}: saved {(PlayerPrefs.HasKey("Slider_" + key) ? PlayerPrefs.GetFloat("Slider_" + key).ToString("0.00") : "none")}, mixer {db:0.0} dB");
            }

            foreach (var p in FindObjectsByType<JUNetworkPlayer>(FindObjectsSortMode.None))
            {
                var s = p.GetComponent<AudioSource>();
                if (s != null) r.AppendLine($"player {p.name} owner={p.IsOwner}: spatialBlend {s.spatialBlend:0.0}, {s.rolloffMode} {s.minDistance:0}-{s.maxDistance:0} m");
            }

            var tags = new Dictionary<string, int>();
            Vector3 centre = Me.transform.position;
            for (int x = -10; x <= 10; x++)
                for (int z = -10; z <= 10; z++)
                {
                    Vector3 from = centre + new Vector3(x * 15f, 150f, z * 15f);
                    if (!Physics.Raycast(from, Vector3.down, out var hit, 400f, ~0, QueryTriggerInteraction.Ignore)) continue;
                    string key = (hit.collider is TerrainCollider ? "terrain " : "object ") + SurfaceProbe.TagFor(hit.collider, hit.point);
                    tags.TryGetValue(key, out int n); tags[key] = n + 1;
                }
            foreach (var t in tags) r.AppendLine($"surface {t.Key}: {t.Value}");

            var bot = FindObjectsByType<BR.BRNetBot>(FindObjectsSortMode.None).FirstOrDefault(b => b.GetComponent<JUHealth>() != null && !b.GetComponent<JUHealth>().IsDead);
            if (bot != null)
            {
                var found = Physics.OverlapSphere(bot.transform.position + Vector3.up * 1.2f, 0.15f, ~0, QueryTriggerInteraction.Collide).Select(c => c.tag).Distinct();
                r.AppendLine($"bot chest collider tags: {string.Join(", ", found)}");
            }

            float before = Time.timeScale;
            JUPauseGame.SetPaused(true);
            yield return new WaitForSecondsRealtime(1f);
            r.AppendLine($"pause: paused={JUPauseGame.IsPaused} timeScale before {before:0.00} while paused {Time.timeScale:0.00}");
            JUPauseGame.SetPaused(false);

            File.WriteAllText(Path.Combine(dir, "audio.txt"), r.ToString());
            Debug.Log("[AudioProbe] DONE\n" + r);
        }
    }
}
