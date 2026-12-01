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

            // the settings menu: which rows show, the look controls, and screenshots of each tab
            var menu = FindFirstObjectByType<Michsky.UI.Reach.PauseMenuManager>(FindObjectsInactive.Include);
            if (menu != null)
            {
                menu.OpenPauseMenu();
                yield return new WaitForSecondsRealtime(1f);
                var managers = FindObjectsByType<Michsky.UI.Reach.PanelManager>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                managers.FirstOrDefault(m => m.panels.Any(p => p.panelName == "Settings"))?.OpenPanel("Settings");
                yield return new WaitForSecondsRealtime(1.5f);
                var tabs = managers.FirstOrDefault(m => m.panels.Any(p => p.panelName == "Controls"));
                if (tabs != null)
                    foreach (var tab in new[] { "Controls", "Account" })
                    {
                        tabs.OpenPanel(tab);
                        yield return new WaitForSecondsRealtime(1.5f);
                        var panel = tabs.panels.First(p => p.panelName == tab).panelObject;
                        var rows = panel.GetComponentsInChildren<Transform>(true).Where(t => t.parent != null && t.parent.name == "Layout Group").ToList();
                        r.AppendLine($"tab {tab} shown: {string.Join(", ", rows.Where(t => t.gameObject.activeSelf).Select(t => t.name))}");
                        r.AppendLine($"tab {tab} hidden: {string.Join(", ", rows.Where(t => !t.gameObject.activeSelf).Select(t => t.name))}");
                        foreach (var s in panel.GetComponentsInChildren<Michsky.UI.Reach.SliderManager>())
                            r.AppendLine($"slider {s.saveKey}: {s.mainSlider.value:0.00} in {s.mainSlider.minValue:0.0}-{s.mainSlider.maxValue:0.0}");
                        ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"settings_{tab}.png"));
                        yield return new WaitForSecondsRealtime(0.5f);
                    }
                menu.ClosePauseMenu();
            }
            r.AppendLine($"keys: inventory {Railbound.UI.PlayerKeys.ActionKeyLabel("Open Inventory", "none")}, interact {Railbound.UI.PlayerKeys.ActionKeyLabel("Interact", "none")}, map {Railbound.UI.PlayerKeys.Map}, seat {Railbound.UI.PlayerKeys.Seat}");

            // jump and landing: lift the player 4 m and let it fall
            int lands = Railbound.Feel.MovementFeel.Landings;
            var nt = Me.GetComponent<Unity.Netcode.Components.NetworkTransform>();
            var body = Me.GetComponent<Rigidbody>();
            yield return new WaitForSecondsRealtime(1f);
            Vector3 high = Me.transform.position + Vector3.up * 4f;
            if (nt != null && nt.IsSpawned && nt.CanCommitToTransform) nt.Teleport(high, Me.transform.rotation, Me.transform.localScale); else Me.transform.position = high;
            if (body != null) body.velocity = Vector3.zero;
            yield return new WaitForSecondsRealtime(3f);
            r.AppendLine($"fall from 4 m: landings {lands} -> {Railbound.Feel.MovementFeel.Landings}, jumps {Railbound.Feel.MovementFeel.Jumps}, alive {Me != null && !Me.GetComponent<JUHealth>().IsDead}");
            r.AppendLine($"movement clips: jump {Resources.Load<AudioClip>("Audio/Movement/Jump") != null}, land {Resources.Load<AudioClip>("Audio/Movement/Player_Land") != null}");

            // the Sonniss clips: all present, the match loops audible, one-shots start
            foreach (var clip in new[] { "ambience_meadow", "zone_hum", "zone_siren", "vehicle_explosion", "vehicle_debris", "car_door", "metal_hit", "melee_swing", "announcer_headshot", "announcer_objective" })
                r.AppendLine($"sound {clip}: {GameSfx.Clips(clip).Length} clip(s)");
            int started = GameSfx.Played;
            GameSfx.PlayAt("vehicle_explosion", Me.transform.position + Vector3.forward * 20f, 1f, 300f);
            GameSfx.Play2D("announcer_headshot");
            var me = Me.GetComponent<JUCharacterController>();
            me._DoPunch();
            yield return new WaitForSecondsRealtime(1f);
            r.AppendLine($"one-shots started {GameSfx.Played - started} (explosion, announcer, punch swing)");
            r.AppendLine($"soundscape: ambience {MatchSoundscape.AmbienceNow:0.00}, zone hum {MatchSoundscape.HumNow:0.00}, sirens {MatchSoundscape.Sirens}");

            // camera reactions: a hit, a shot, a bullet passing and an explosion nearby
            var cam = Camera.main;
            Railbound.Gameplay.HitFeedback.Report(Me.transform.position + Vector3.forward * 10f, true, 30f);
            yield return null;
            r.AppendLine($"damage lens: pulses {Railbound.Feel.DamageLens.Pulses}, weight {Railbound.Feel.DamageLens.WeightNow:0.00}");
            ScreenCapture.CaptureScreenshot(Path.Combine(dir, "damage_lens.png"));
            yield return new WaitForSecondsRealtime(1f);
            r.AppendLine($"damage lens after 1 s: weight {Railbound.Feel.DamageLens.WeightNow:0.00}");
            var held = me.WeaponInUseRightHand;
            int kicks = Railbound.Feel.CameraFeel.Kicks;
            if (held != null) held.Shot();
            yield return new WaitForSecondsRealtime(0.5f);
            r.AppendLine($"weapon kick: held {(held != null ? held.ItemName : "none")}, kicks {kicks} -> {Railbound.Feel.CameraFeel.Kicks}");
            int flybys = Railbound.Feel.CameraFeel.Flybys;
            var gun = held != null ? held : FindFirstObjectByType<JUTPS.WeaponSystem.Weapon>();
            if (gun != null && cam != null)
            {
                Vector3 side = cam.transform.position + cam.transform.right * 1.2f;
                BR.BRBulletVisual.Spawn(gun.BulletPrefab, side + cam.transform.forward * 40f, side - cam.transform.forward * 40f, Quaternion.LookRotation(-cam.transform.forward), Vector3.zero);
            }
            yield return new WaitForSecondsRealtime(0.8f);
            r.AppendLine($"flyby: {flybys} -> {Railbound.Feel.CameraFeel.Flybys}");

            // the CC0 clips: present, and in use by the guns, the footsteps and the voices
            foreach (var clip in new[] { "gun_pistol", "gun_smg", "gun_shotgun", "gun_sniper", "gun_distant", "bullet_whiz", "step_grass", "step_stone", "hurt", "death", "grenade_pin", "explosion_grenade" })
                r.AppendLine($"cc0 {clip}: {GameSfx.Clips(clip).Length} clip(s)");
            var steps = Me.GetComponentInChildren<JUTPS.FX.JUFootstep>(true);
            if (steps != null)
                foreach (var set in steps.FootstepAudioClips)
                    r.AppendLine($"footsteps {set.SurfaceTag}: {string.Join(", ", set.AudioClips.Where(a => a != null).Select(a => a.name))}");
            int voiced = GameSfx.Played;
            Me.GetComponent<JUHealth>().DoDamage(10f, Me.transform.position + Vector3.up);
            yield return new WaitForSecondsRealtime(0.5f);
            r.AppendLine($"hurt voice on 10 damage: {GameSfx.Played - voiced} sound(s)");

            // the parts the earlier rounds did not reach
            Vector3 ear = Camera.main != null ? Camera.main.transform.position : Me.transform.position;
            Vector3 fwd = Camera.main != null ? Camera.main.transform.forward : Vector3.forward;
            var dummy = AudioClip.Create("prefab_shot", 4800, 1, 48000, false);
            foreach (var gunName in new[] { "P226", "P226 Dual", "UMP", "Benelli M4", "M82", "UnknownGun" })
            {
                WeaponShotAudio.PlayShot(dummy, ear + fwd * 10f, 1f, gunName);
                string near = WeaponShotAudio.LastShot;
                float range = WeaponShotAudio.RangeFor(gunName);
                WeaponShotAudio.PlayShot(dummy, ear + fwd * range * 0.6f, 1f, gunName);
                r.AppendLine($"gun {gunName}: near {near} | far {WeaponShotAudio.LastShot}");
                yield return new WaitForSecondsRealtime(0.4f);
            }

            GameSfx.Recent.Clear();
            var blast = new GameObject("[Test] Explosion").AddComponent<JUTPS.PhysicsScripts.Explosion>();
            blast.transform.position = ear + fwd * 15f;
            blast.DamageCharacters = false;
            int shakes = Railbound.Feel.CameraFeel.Shakes;
            blast.Explode();
            yield return new WaitForSecondsRealtime(0.3f);
            r.AppendLine($"explosion: sounds [{string.Join(", ", GameSfx.Recent)}], shakes {shakes} -> {Railbound.Feel.CameraFeel.Shakes}");
            Destroy(blast.gameObject, 1f);

            GameSfx.Recent.Clear();
            GameSfx.PlayAt("grenade_pin", ear + fwd * 2f, 0.8f, 20f);
            r.AppendLine($"grenade pin (called directly, no grenade item exists in the project): [{string.Join(", ", GameSfx.Recent)}]");

            // a bot dies on this machine the way a kill from the local player does (the server decides)
            GameSfx.Recent.Clear();
            JUHealth victim = null; float bd = float.MaxValue;
            foreach (var b in FindObjectsByType<BR.BRNetBot>(FindObjectsSortMode.None))
            {
                var h = b.GetComponent<JUHealth>();
                if (h == null || h.IsDead) continue;
                float d = Vector3.Distance(b.transform.position, ear);
                if (d < bd) { bd = d; victim = h; }
            }
            if (victim != null)
            {
                Vector3 close = victim.transform.position + Vector3.up * 1.2f - fwd * 6f;
                if (Camera.main != null) Camera.main.transform.position = close;
                JUHealth.PendingAttacker = Me;
                victim.DoDamage(victim.Health + 5f, victim.transform.position + Vector3.up * 1.4f);
                JUHealth.PendingAttacker = null;
                float waited2 = 0f;
                while (waited2 < 4f && !victim.IsDead) { waited2 += 0.1f; yield return new WaitForSecondsRealtime(0.1f); }
                yield return new WaitForSecondsRealtime(0.3f);
                r.AppendLine($"bot death at {bd:0} m: dead={victim.IsDead} after {waited2:0.0} s, sounds [{string.Join(", ", GameSfx.Recent)}]");
            }
            else r.AppendLine("bot death: no living bot");

            // the player's own death
            GameSfx.Recent.Clear();
            var mine = Me.GetComponent<JUHealth>();
            string ownState = $"alive before {!mine.IsDead} (health {mine.Health:0}), voice hooked {Railbound.Feel.MovementFeel.HasVoice(Me)}";
            mine.DoDamage(9999f, Me.transform.position + Vector3.up);
            float waited3 = 0f;
            while (waited3 < 4f && !mine.IsDead) { waited3 += 0.1f; yield return new WaitForSecondsRealtime(0.1f); }
            yield return new WaitForSecondsRealtime(0.3f);
            r.AppendLine($"own death: {ownState}, dead={mine.IsDead} after {waited3:0.0} s, sounds [{string.Join(", ", GameSfx.Recent)}]");

            File.WriteAllText(Path.Combine(dir, "audio.txt"), r.ToString());
            Debug.Log("[AudioProbe] DONE\n" + r);
        }
    }
}
