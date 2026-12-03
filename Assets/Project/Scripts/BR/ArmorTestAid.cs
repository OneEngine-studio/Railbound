using System.Collections;
using System.IO;
using System.Linq;
using System.Text;
using JUTPS;
using Railbound.Gameplay;
using Unity.Netcode;
using UnityEngine;

namespace Railbound.BR
{
    /// <summary>
    /// Test aid: <c>-armortest DIR</c> on the client, <c>-armortest</c> on the server.
    ///  * Client: walks onto the two nearest armor plates (armor 0 -> 50 -> 100, checked against the server's count), onto a third
    ///    (it must stay on the ground: armor full), saves the screen, then watches what the server's test hits do to its armor and
    ///    health, and breaks the armor of the bot the server armored (hits reported like real bullets), counting the blue markers.
    ///  * Server: once a player wears full armor, armors the bot nearest to them, then hits the player as that bot (30, then 80: the
    ///    armor takes it all, then breaks and health takes the rest), then without an attacker (5, like the storm: health only).
    /// DIR/armor.txt and DIR/armor_full.png, DIR/armor_hit.png.
    /// </summary>
    public class ArmorTestAid : MonoBehaviour
    {
        private string dir;
        private bool server;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            string[] a = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] != "-armortest") continue;
                bool isServer = Application.isBatchMode;
                if (!isServer && i + 1 >= a.Length) return;
                var go = new GameObject("[Test] Armor");
                DontDestroyOnLoad(go);
                var t = go.AddComponent<ArmorTestAid>();
                t.server = isServer;
                t.dir = isServer ? "" : a[i + 1];
                return;
            }
        }

        private IEnumerator Start()
        {
            if (server) { yield return ServerSide(); yield break; }
            yield return ClientSide();
        }

        // ------------------------------------------------------------------ server
        private IEnumerator ServerSide()
        {
            JUHealth player = null;
            float full = 0f;
            while (true)
            {
                yield return new WaitForSeconds(0.5f);
                var co = BRMatchCoordinator.Instance;
                if (co == null || !co.IsMatchLive) continue;
                player = Object.FindObjectsByType<JUNetworkPlayer>(FindObjectsSortMode.None).Select(p => p.GetComponent<JUHealth>()).FirstOrDefault(h => h != null && !h.IsDead);
                var armor = player != null ? player.GetComponent<BodyArmor>() : null;
                full = armor != null && armor.IsFull ? full + 0.5f : 0f;
                if (full >= 9f) break;   // after the client has stood on a third plate with full armor
            }
            var bot = Object.FindObjectsByType<BRNetBot>(FindObjectsSortMode.None).Select(b => b.GetComponent<JUHealth>()).Where(h => h != null && !h.IsDead)
                .OrderBy(h => Vector3.Distance(h.transform.position, player.transform.position)).FirstOrDefault();
            if (bot == null) { Debug.Log("[ArmorTest server] no bot"); yield break; }
            BodyArmor.GetOrAdd(bot.gameObject).Set(BodyArmor.Max);
            Debug.Log($"[ArmorTest server] armored bot {bot.name}; player {player.name} armor {player.GetComponent<BodyArmor>().Armor:0} health {player.Health:0}");
            yield return new WaitForSeconds(2f);
            foreach (float dmg in new[] { 30f, 80f })
            {
                JUHealth.PendingAttacker = bot.gameObject;
                player.DoDamage(dmg);
                JUHealth.PendingAttacker = null;
                Debug.Log($"[ArmorTest server] bot hit player for {dmg:0}: armor {player.GetComponent<BodyArmor>().Armor:0} health {player.Health:0}");
                yield return new WaitForSeconds(2.5f);
            }
            player.DoDamage(5f);
            Debug.Log($"[ArmorTest server] no attacker, 5: armor {player.GetComponent<BodyArmor>().Armor:0} health {player.Health:0}");

            // a bot walks onto a plate
            yield return new WaitForSeconds(2f);
            var plates = Object.FindObjectsByType<ArmorPlatePickup>(FindObjectsSortMode.None).Where(p => p.gameObject.activeInHierarchy && !p.IsPickedUp && p.LootId < 100000).ToList();
            var walker = Object.FindObjectsByType<BRNetBot>(FindObjectsSortMode.None).Select(b => b.GetComponent<JUHealth>())
                .Where(h => h != null && !h.IsDead && h.GetComponent<BodyArmor>() == null && h != bot).FirstOrDefault();
            var target = walker != null ? plates.OrderBy(p => Vector3.Distance(p.transform.position, walker.transform.position)).FirstOrDefault() : null;
            if (walker != null && target != null)
            {
                Vector3 spot = target.transform.position + Vector3.up * 0.1f;
                walker.transform.position = spot;
                var wrb = walker.GetComponent<Rigidbody>(); if (wrb != null) { wrb.position = spot; wrb.velocity = Vector3.zero; }
                yield return new WaitForSeconds(1.5f);
                var worn = walker.GetComponent<BodyArmor>();
                Debug.Log($"[ArmorTest server] bot {walker.name} on plate {target.LootId}: its armor {(worn != null ? worn.Armor : 0f):0}, plate {(target == null || !target.gameObject.activeInHierarchy || target.IsPickedUp ? "taken" : "still there")}");
            }
            else Debug.Log("[ArmorTest server] no bot or plate for the bot pickup");
        }

        // ------------------------------------------------------------------ client
        private IEnumerator ClientSide()
        {
            Directory.CreateDirectory(dir);
            var r = new StringBuilder();
            float waited = 0f;
            while (waited < 240f && (Gameplay.LocalPlayer.Controller == null || BRMatchCoordinator.Instance == null || !BRMatchCoordinator.Instance.IsMatchLive))
            { waited += 0.5f; yield return new WaitForSecondsRealtime(0.5f); }
            yield return new WaitForSecondsRealtime(4f);
            var pc = Gameplay.LocalPlayer.Controller;
            var net = pc.GetComponent<BRNetHealth>();
            var setup = Object.FindFirstObjectByType<BRMatchSetup>();
            var plates = Object.FindObjectsByType<ArmorPlatePickup>(FindObjectsSortMode.None).Where(p => p.gameObject.activeInHierarchy).ToList();
            r.AppendLine($"plates placed {(setup != null ? setup.ArmorPlaced : -1)}, in the world {plates.Count}, with loot ids {plates.Count(p => p.LootId >= 0)}");
            r.AppendLine($"armor bar visible {(Railbound.UI.ArmorBarHUD.Instance != null && Railbound.UI.ArmorBarHUD.Instance.Visible)}");
            var sample = plates.FirstOrDefault();
            if (sample != null)
            {
                var rb = sample.GetComponent<Rigidbody>();
                r.AppendLine($"a plate rests at {sample.transform.position.ToString("F1")}, speed {(rb != null ? rb.velocity.magnitude : -1f):0.00}, up {Vector3.Dot(sample.transform.up, Vector3.up):0.00}");
            }

            for (int n = 1; n <= 3; n++)
            {
                var plate = Object.FindObjectsByType<ArmorPlatePickup>(FindObjectsSortMode.None).Where(p => p.gameObject.activeInHierarchy && !p.IsPickedUp)
                    .OrderBy(p => Vector3.Distance(p.transform.position, pc.transform.position)).FirstOrDefault();
                if (plate == null) { r.AppendLine($"plate {n}: none left"); break; }
                float dist = Vector3.Distance(plate.transform.position, pc.transform.position);
                Vector3 spot = plate.transform.position + Vector3.up * 0.1f;
                var nt = pc.GetComponent<Unity.Netcode.Components.NetworkTransform>();
                if (nt != null && nt.IsSpawned && nt.CanCommitToTransform) nt.Teleport(spot, pc.transform.rotation, pc.transform.localScale); else pc.transform.position = spot;
                var body = pc.GetComponent<Rigidbody>(); if (body != null) { body.position = spot; body.velocity = Vector3.zero; }
                yield return new WaitForSecondsRealtime(2.5f);
                var worn = pc.GetComponent<BodyArmor>();
                bool still = plate != null && plate.gameObject.activeInHierarchy && !plate.IsPickedUp;
                r.AppendLine($"plate {n} ({dist:0} m away): armor here {(worn != null ? worn.Armor : 0f):0}, server {(net != null ? net.ServerArmor : -1f):0}, plate {(still ? "still on the ground" : "taken")}");
                if (n == 3)
                {
                    var marker = Object.FindObjectsByType<TMPro.TextMeshProUGUI>(FindObjectsSortMode.None).FirstOrDefault(t => t.text == "ARMOR FULL");
                    r.AppendLine($"marker over the third plate says ARMOR FULL: {marker != null}");
                    ScreenCapture.CaptureScreenshot(Path.Combine(dir, "armor_full.png"));
                }
            }
            yield return new WaitForSecondsRealtime(1f);

            // the server's hits on this player (and the armored bot)
            var health = pc.GetComponent<JUHealth>();
            var mine = pc.GetComponent<BodyArmor>();
            float lastA = mine != null ? mine.Armor : 0f, lastH = health.Health;
            JUHealth armoredBot = null;
            bool shotHit = false;
            int markersBefore = Railbound.UI.CombatCrosshair.ArmorMarkers, breaksBefore = Railbound.UI.CombatCrosshair.ArmorBreaks;
            float t = 0f, nextShot = 0f;
            int shots = 0;
            while (t < 40f)
            {
                t += 0.25f;
                yield return new WaitForSecondsRealtime(0.25f);
                float a = mine != null ? mine.Armor : 0f, h = health.Health;
                if (Mathf.Abs(a - lastA) > 0.5f || Mathf.Abs(h - lastH) > 0.5f)
                {
                    r.AppendLine($"t={t:0.0}: armor {lastA:0} -> {a:0}, health {lastH:0} -> {h:0}, bar shows {(Railbound.UI.ArmorBarHUD.Instance != null ? Railbound.UI.ArmorBarHUD.Instance.Shown : -1f):0}");
                    if (!shotHit && a > 0f && a < BodyArmor.Max) { shotHit = true; ScreenCapture.CaptureScreenshot(Path.Combine(dir, "armor_hit.png")); }
                    lastA = a; lastH = h;
                }
                if (armoredBot == null)
                {
                    armoredBot = Object.FindObjectsByType<BRNetBot>(FindObjectsSortMode.None).Select(b => b.GetComponent<JUHealth>())
                        .FirstOrDefault(b => b != null && !b.IsDead && b.GetComponent<BodyArmor>() != null && b.GetComponent<BodyArmor>().Armor > 0f);
                    if (armoredBot != null) r.AppendLine($"t={t:0.0}: the server armored bot {armoredBot.name}: armor {armoredBot.GetComponent<BodyArmor>().Armor:0}");
                }
                else if (shots < 7 && t >= nextShot && !armoredBot.IsDead)
                {
                    // hit it like a bullet of this player would (the server applies it, armor first)
                    nextShot = t + 2f;
                    shots++;
                    var ba = armoredBot.GetComponent<BodyArmor>();
                    float before = ba.Armor, hBefore = armoredBot.Health;
                    JUHealth.PendingAttacker = pc.gameObject;
                    armoredBot.DoDamage(45f, armoredBot.transform.position + Vector3.up * 1.2f);
                    JUTPS.FX.HitMarkerEffect.HitCheck(armoredBot.tag, armoredBot.transform.position + Vector3.up * 1.2f, 45f);
                    JUHealth.PendingAttacker = null;
                    yield return new WaitForSecondsRealtime(1.6f);
                    t += 1.6f;
                    r.AppendLine($"t={t:0.0}: shot {shots} at the armored bot: its armor {before:0} -> {ba.Armor:0}, health {hBefore:0} -> {armoredBot.Health:0} (tag {armoredBot.tag})");
                }
                if (lastH <= 85.5f && shots >= 3 && armoredBot != null && armoredBot.IsDead) break;
            }
            // the dead armored bot dropped a plate (announced by the server): take it
            if (armoredBot != null && armoredBot.IsDead)
            {
                yield return new WaitForSecondsRealtime(2f);
                var drop = Object.FindObjectsByType<ArmorPlatePickup>(FindObjectsSortMode.None).Where(p => p.gameObject.activeInHierarchy && p.LootId >= 100000)
                    .OrderBy(p => Vector3.Distance(p.transform.position, armoredBot.transform.position)).FirstOrDefault();
                r.AppendLine($"plate dropped by the armored bot: {(drop != null ? $"id {drop.LootId}, {Vector3.Distance(drop.transform.position, armoredBot.transform.position):0.0} m from the body" : "none")}");
                if (drop != null)
                {
                    float before = mine != null ? mine.Armor : 0f;
                    Vector3 spot = drop.transform.position + Vector3.up * 0.1f;
                    var nt = pc.GetComponent<Unity.Netcode.Components.NetworkTransform>();
                    if (nt != null && nt.IsSpawned && nt.CanCommitToTransform) nt.Teleport(spot, pc.transform.rotation, pc.transform.localScale); else pc.transform.position = spot;
                    var body = pc.GetComponent<Rigidbody>(); if (body != null) { body.position = spot; body.velocity = Vector3.zero; }
                    yield return new WaitForSecondsRealtime(2.5f);
                    r.AppendLine($"took the dropped plate: armor {before:0} -> {(mine != null ? mine.Armor : 0f):0}, server {(net != null ? net.ServerArmor : -1f):0}");
                }
            }
            yield return new WaitForSecondsRealtime(3f);
            r.AppendLine($"blue armor markers {Railbound.UI.CombatCrosshair.ArmorMarkers - markersBefore}, armor breaks shown {Railbound.UI.CombatCrosshair.ArmorBreaks - breaksBefore}");
            File.WriteAllText(Path.Combine(dir, "armor.txt"), r.ToString());
            Debug.Log("[ArmorTest] DONE\n" + r);
        }
    }
}
