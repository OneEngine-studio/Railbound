using System.Collections;
using System.IO;
using System.Linq;
using System.Text;
using JUTPS;
using UnityEngine;

namespace Railbound.UI
{
    /// <summary>
    /// Test aid, client only: <c>-combathud DIR</c>. In a live match it shows the crosshair in its states (idle, after shots, while
    /// moving, aiming, each weapon the player can hold) and lands real bullets on a bot, body and head, saving a close crop of the
    /// screen centre each time and DIR/combathud.txt.
    /// </summary>
    public class CombatHudTestAid : MonoBehaviour
    {
        private string dir;
        private readonly StringBuilder r = new StringBuilder();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            string[] a = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++)
            {
                if (a[i] != "-combathud" || Application.isBatchMode) continue;
                var go = new GameObject("[Test] Combat HUD");
                DontDestroyOnLoad(go);
                go.AddComponent<CombatHudTestAid>().dir = a[i + 1];
                return;
            }
        }

        private static JUCharacterController Me => Gameplay.LocalPlayer.Controller;

        private IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            var full = ScreenCapture.CaptureScreenshotAsTexture();
            int s = Mathf.Min(full.width, full.height) / 4;
            var crop = new Texture2D(s, s, TextureFormat.RGB24, false);
            crop.SetPixels(full.GetPixels(full.width / 2 - s / 2, full.height / 2 - s / 2, s, s));
            crop.Apply();
            File.WriteAllBytes(Path.Combine(dir, name + ".png"), crop.EncodeToPNG());
            Destroy(full); Destroy(crop);
            r.AppendLine($"{name}: shown={CombatCrosshair.Shown} style={CombatCrosshair.StyleNow} gap={CombatCrosshair.GapNow:0.0}px");
        }

        private IEnumerator Start()
        {
            Directory.CreateDirectory(dir);
            float waited = 0f;
            while (waited < 240f && (Me == null || BR.BRMatchCoordinator.Instance == null || !BR.BRMatchCoordinator.Instance.IsMatchLive))
            { waited += 0.5f; yield return new WaitForSecondsRealtime(0.5f); }
            yield return new WaitForSecondsRealtime(4f);
            var pc = Me;
            r.AppendLine($"crosshair object: {CombatCrosshair.Instance != null}, stock hidden: {JUTPS.UI.Crosshair.Instance == null || JUTPS.UI.Crosshair.Instance.Crosshairs.All(i => i == null || !i.enabled)}");

            // every gun the player has: unlock it for the test, hold it, idle / after 4 shots / aiming
            var inv = pc.GetComponent<JUTPS.InventorySystem.JUInventory>();
            var guns = inv.HoldableItensRightHand.OfType<JUTPS.WeaponSystem.Weapon>().GroupBy(w => w.ItemName).Select(g => g.First()).ToList();
            r.AppendLine("guns: " + string.Join(", ", guns.Select(g => g.ItemName)));
            foreach (var gun in guns)
            {
                gun.Unlocked = true;
                gun.ItemQuantity = Mathf.Max(1, gun.ItemQuantity);   // JU puts away an item it has none of
                gun.BulletsAmounts = Mathf.Max(gun.BulletsAmounts, gun.BulletsPerMagazine);
                // wait out a reload or a busy state, then switch (JU ignores a switch while reloading)
                float w = 0f;
                while ((pc.IsReloading || pc.IsRolling) && w < 4f) { w += 0.1f; yield return new WaitForSecondsRealtime(0.1f); }
                pc.SwitchToItem(gun.ItemSwitchID);
                yield return new WaitForSecondsRealtime(1.2f);
                r.AppendLine($"switch to {gun.ItemName} (id {gun.ItemSwitchID}, unlocked {gun.Unlocked}, waited {w:0.0} s): holding {(pc.HoldableItemInUseRightHand != null ? pc.HoldableItemInUseRightHand.ItemName : "nothing")}, reloading {pc.IsReloading}, inventory id {inv.CurrentRightHandItemID}");
                string n = gun.ItemName.Replace(" ", "");
                yield return Shot(n + "_idle");
                for (int i = 0; i < 4; i++) { gun.CanUseItem = true; gun.Shot(); yield return new WaitForSecondsRealtime(0.07f); }
                yield return Shot(n + "_fired");
                yield return new WaitForSecondsRealtime(1.5f);
                pc.IsAiming = true;
                yield return new WaitForSecondsRealtime(0.5f);
                yield return Shot(n + "_aim");
                pc.IsAiming = false;
                yield return new WaitForSecondsRealtime(0.4f);
            }

            // moving: carried sideways at running speed
            var held = guns.FirstOrDefault(g => g.ItemName == "P226") ?? guns.FirstOrDefault();
            if (held != null) { pc.SwitchToItem(held.ItemSwitchID); yield return new WaitForSecondsRealtime(1f); }
            var nt = pc.GetComponent<Unity.Netcode.Components.NetworkTransform>();
            for (int f = 0; f < 40; f++)
            {
                Vector3 to = pc.transform.position + pc.transform.right * (7f * Time.deltaTime);
                if (nt != null && nt.IsSpawned && nt.CanCommitToTransform) nt.Teleport(to, pc.transform.rotation, pc.transform.localScale); else pc.transform.position = to;
                yield return null;
            }
            yield return Shot("P226_moving");

            // a reload: the ring every 0.25 s until the magazine is in
            if (held != null)
            {
                held.BulletsAmounts = 1;
                held.TotalBullets = Mathf.Max(held.TotalBullets, held.BulletsPerMagazine * 2);
                pc._ReloadWeaponRightHandWeapon();
                string fills = "";
                float rt = 0f;
                int shots = 0;
                while (rt < 5f)
                {
                    yield return new WaitForSecondsRealtime(0.25f);
                    rt += 0.25f;
                    fills += $" {rt:0.00}s:{(CombatCrosshair.ReloadShown ? CombatCrosshair.ReloadNow.ToString("0.00") : "-")}";
                    if (shots < 2 && CombatCrosshair.ReloadShown && CombatCrosshair.ReloadNow > (shots == 0 ? 0.25f : 0.55f)) yield return Shot("reload_" + shots++);
                    if (!pc.IsReloading) break;
                }
                r.AppendLine($"reload ring:{fills} | magazine {held.BulletsAmounts}/{held.BulletsPerMagazine}");
            }

            // settings: green, large, damage numbers on (as the Controls page saves them)
            PlayerPrefs.SetInt("HorizontalSelector_" + CrosshairSettings.ColorKey, 1);
            PlayerPrefs.SetInt("HorizontalSelector_" + CrosshairSettings.SizeKey, 2);
            PlayerPrefs.SetString("Switch_" + CrosshairSettings.NumbersKey, "true");
            CrosshairSettings.Reload();
            yield return new WaitForSecondsRealtime(0.3f);
            yield return Shot("settings_green_large");
            int numbersBefore = CombatCrosshair.NumbersShown;

            // real hits on the nearest bot: a bullet at the chest, then at the head
            JUHealth bot = null; float bd = float.MaxValue;
            foreach (var b in FindObjectsByType<BR.BRNetBot>(FindObjectsSortMode.None))
            {
                var h = b.GetComponent<JUHealth>();
                if (h == null || h.IsDead) continue;
                float d = Vector3.Distance(b.transform.position, pc.transform.position);
                if (d < bd) { bd = d; bot = h; }
            }
            if (bot != null && held != null)
            {
                var anim = bot.GetComponent<Animator>();
                foreach (var (part, bone) in new[] { ("body", HumanBodyBones.Chest), ("head", HumanBodyBones.Head) })
                {
                    int body = CombatCrosshair.BodyMarkers, head = CombatCrosshair.HeadMarkers;
                    var t = anim != null ? anim.GetBoneTransform(bone) : null;
                    Vector3 aim = t != null ? t.position : bot.transform.position + Vector3.up * (part == "head" ? 1.65f : 1.25f);
                    Vector3 from = aim + bot.transform.forward * 3f;
                    var shot = Instantiate(held.BulletPrefab, from, Quaternion.LookRotation(aim - from));
                    var bullet = shot.GetComponent<JUTPS.WeaponSystem.Bullet>();
                    if (bullet != null) { bullet.BulletVelocity = Mathf.Max(bullet.BulletVelocity, 150f); bullet.SetOwner(pc.gameObject); }
                    yield return new WaitForSecondsRealtime(0.06f);
                    yield return Shot("hit_" + part);
                    yield return new WaitForSecondsRealtime(0.6f);
                    r.AppendLine($"real {part} hit on a bot {bd:0} m away: body markers {body} -> {CombatCrosshair.BodyMarkers}, head markers {head} -> {CombatCrosshair.HeadMarkers}, bot health {bot.Health:0}");
                }
            }
            else r.AppendLine("hits: no bot or gun");
            r.AppendLine($"damage numbers shown on the hits: {CombatCrosshair.NumbersShown - numbersBefore}");
            PlayerPrefs.DeleteKey("HorizontalSelector_" + CrosshairSettings.ColorKey);
            PlayerPrefs.DeleteKey("HorizontalSelector_" + CrosshairSettings.SizeKey);
            PlayerPrefs.DeleteKey("Switch_" + CrosshairSettings.NumbersKey);
            CrosshairSettings.Reload();

            // the Controls page with the new rows
            var menu = FindFirstObjectByType<Michsky.UI.Reach.PauseMenuManager>(FindObjectsInactive.Include);
            if (menu != null)
            {
                menu.OpenPauseMenu();
                yield return new WaitForSecondsRealtime(1f);
                var managers = FindObjectsByType<Michsky.UI.Reach.PanelManager>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                managers.FirstOrDefault(m => m.panels.Any(p => p.panelName == "Settings"))?.OpenPanel("Settings");
                yield return new WaitForSecondsRealtime(1.2f);
                var tabs = managers.FirstOrDefault(m => m.panels.Any(p => p.panelName == "Controls"));
                if (tabs != null)
                {
                    tabs.OpenPanel("Controls");
                    yield return new WaitForSecondsRealtime(1.2f);
                    var panel = tabs.panels.First(p => p.panelName == "Controls").panelObject;
                    var rows = panel.GetComponentsInChildren<Transform>(true).Where(t => t.parent != null && t.parent.name == "Layout Group" && t.gameObject.activeSelf).Select(t => t.name).Take(9);
                    r.AppendLine("controls page, first rows: " + string.Join(", ", rows));
                    var selectors = panel.GetComponentsInChildren<Michsky.UI.Reach.HorizontalSelector>().Where(h => h.saveKey.StartsWith("Crosshair")).Select(h => h.saveKey + "=" + h.label.text);
                    r.AppendLine("crosshair selectors: " + string.Join(", ", selectors));
                    // hovering a new row shows its own description
                    var hover = panel.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "Damage Numbers");
                    var element = hover != null ? hover.GetComponentInChildren<Michsky.UI.Reach.SettingsElement>() : null;
                    if (element != null) element.onHover.Invoke();
                    yield return new WaitForSecondsRealtime(0.6f);
                    var described = FindObjectsByType<TMPro.TextMeshProUGUI>(FindObjectsSortMode.None).Where(t => t != null && t.text != null && t.text.Contains("damage each of your hits")).Select(t => t.name).FirstOrDefault();
                    r.AppendLine($"hover on Damage Numbers: description shown = {described != null}");
                    yield return new WaitForEndOfFrame();
                    ScreenCapture.CaptureScreenshot(Path.Combine(dir, "settings_controls.png"));
                    yield return new WaitForSecondsRealtime(0.5f);
                }
                menu.ClosePauseMenu();
            }

            // the kill feed: a real kill of a bot by this player (the server decides and sends weapon and headshot), then sample rows
            JUHealth target = null; bd = float.MaxValue;
            foreach (var b in FindObjectsByType<BR.BRNetBot>(FindObjectsSortMode.None))
            {
                var h = b.GetComponent<JUHealth>();
                if (h == null || h.IsDead) continue;
                float d = Vector3.Distance(b.transform.position, pc.transform.position);
                if (d < bd) { bd = d; target = h; }
            }
            BR.BRKillInfo? seen = null;
            System.Action<BR.BRKillInfo> watch = k => { if (k.KillerIsLocal) seen = k; };
            BR.BRMatchCoordinator.KillOccurred += watch;
            if (target != null && held != null)
            {
                var anim = target.GetComponent<Animator>();
                var headBone = anim != null ? anim.GetBoneTransform(HumanBodyBones.Head) : null;
                for (int i = 0; i < 12 && !target.IsDead && seen == null; i++)
                {
                    Vector3 aim = headBone != null ? headBone.position : target.transform.position + Vector3.up * 1.65f;
                    Vector3 from = aim + target.transform.forward * 2f;
                    var shot = Instantiate(held.BulletPrefab, from, Quaternion.LookRotation(aim - from));
                    var bullet = shot.GetComponent<JUTPS.WeaponSystem.Bullet>();
                    if (bullet != null) { bullet.BulletVelocity = Mathf.Max(bullet.BulletVelocity, 150f); bullet.SetOwner(pc.gameObject); }
                    yield return new WaitForSecondsRealtime(0.4f);
                }
                float kw = 0f;
                while (seen == null && kw < 3f) { kw += 0.1f; yield return new WaitForSecondsRealtime(0.1f); }
            }
            BR.BRMatchCoordinator.KillOccurred -= watch;
            r.AppendLine(seen.HasValue ? $"real kill: {seen.Value.Killer} > {seen.Value.Victim}, weapon '{seen.Value.Weapon}', headshot {seen.Value.Headshot}" : "real kill: none reported");
            foreach (var row in new[] {
                new BR.BRKillInfo { Killer = "Raven", Victim = "Ghost", Weapon = "m82", Headshot = true },
                new BR.BRKillInfo { Killer = "Ghost", Victim = "Nova", Weapon = "ump" },
                new BR.BRKillInfo { Killer = "Nova", Victim = "Blaze", Weapon = "vehicle" },
                new BR.BRKillInfo { Killer = "THE STORM", Victim = "Echo", Weapon = "" },
                new BR.BRKillInfo { Killer = "Raven", Victim = "Wolf", Weapon = "benelli" } })
            { BR.BRMatchHUD.TestFeedRow(row); yield return new WaitForSecondsRealtime(0.15f); }
            yield return new WaitForSecondsRealtime(0.8f);
            yield return new WaitForEndOfFrame();
            var full = ScreenCapture.CaptureScreenshotAsTexture();
            int fw = full.width * 30 / 100, fh = full.height * 36 / 100;
            var feedCrop = new Texture2D(fw, fh, TextureFormat.RGB24, false);
            feedCrop.SetPixels(full.GetPixels(full.width - fw, full.height - fh, fw, fh));
            feedCrop.Apply();
            File.WriteAllBytes(Path.Combine(dir, "killfeed.png"), feedCrop.EncodeToPNG());
            Destroy(full); Destroy(feedCrop);

            File.WriteAllText(Path.Combine(dir, "combathud.txt"), r.ToString());
            Debug.Log("[CombatHud] DONE\n" + r);
        }
    }
}
