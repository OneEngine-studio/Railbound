using System.Collections;
using System.IO;
using System.Linq;
using System.Text;
using JUTPS;
using JUTPS.WeaponSystem;
using UnityEngine;

namespace Railbound.UI
{
    /// <summary>
    /// Test aid, client only: <c>-lootcardtest DIR</c>. Walks up to the nearest ground weapon that is not carried, then to one that is
    /// (if any), then to a grenade, and writes what the loot card shows each time (DIR/lootcard.txt) with a screenshot of each.
    /// </summary>
    public class LootCardTestAid : MonoBehaviour
    {
        private string dir;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            string[] a = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++)
            {
                if (a[i] != "-lootcardtest" || Application.isBatchMode) continue;
                var go = new GameObject("[Test] Loot Card");
                DontDestroyOnLoad(go);
                go.AddComponent<LootCardTestAid>().dir = a[i + 1];
                return;
            }
        }

        private IEnumerator Start()
        {
            Directory.CreateDirectory(dir);
            var r = new StringBuilder();
            float waited = 0f;
            while (waited < 240f && (Gameplay.LocalPlayer.Controller == null || BR.BRMatchCoordinator.Instance == null || !BR.BRMatchCoordinator.Instance.IsMatchLive))
            { waited += 0.5f; yield return new WaitForSecondsRealtime(0.5f); }
            yield return new WaitForSecondsRealtime(4f);
            var pc = Gameplay.LocalPlayer.Controller;
            var inv = pc.Inventory;
            r.AppendLine($"holding {(pc.WeaponInUseRightHand != null ? pc.WeaponInUseRightHand.ItemName : "nothing")}; card before: {(LootCardHUD.Instance != null ? LootCardHUD.Instance.Describe() : "no card")}");

            bool Carried(JUTPS.ItemSystem.JUItem it) => inv.AllHoldableItems.Any(h => h != null && h.Unlocked && h.ItemName == it.ItemName);
            JUTPS.ItemSystem.JUItem[] Ground() => FindObjectsByType<JUTPS.ItemSystem.JUItem>(FindObjectsSortMode.None)
                .Where(i => i != null && i.gameObject.activeInHierarchy && i.GetComponentInParent<JUTPS.InventorySystem.JUInventory>() == null && i.GetComponentInChildren<Collider>() != null)
                .OrderBy(i => Vector3.Distance(i.transform.position, pc.transform.position)).ToArray();

            var picks = new (string what, JUTPS.ItemSystem.JUItem item)[]
            {
                ("a weapon not carried", Ground().FirstOrDefault(i => i is Weapon && !Carried(i))),
                ("a weapon carried", Ground().FirstOrDefault(i => i is Weapon && Carried(i))),
                ("a grenade", Ground().FirstOrDefault(i => i is JUTPS.ItemSystem.ThrowableItem)),
            };
            int n = 0;
            foreach (var (what, it) in picks)
            {
                n++;
                if (it == null) { r.AppendLine($"{what}: none on the map"); continue; }
                Vector3 spot = it.transform.position - pc.transform.TransformVector(inv.CheckerOffset);
                spot.y = it.transform.position.y + 0.05f;
                var nt = pc.GetComponent<Unity.Netcode.Components.NetworkTransform>();
                if (nt != null && nt.IsSpawned && nt.CanCommitToTransform) nt.Teleport(spot, pc.transform.rotation, pc.transform.localScale); else pc.transform.position = spot;
                var rb = pc.GetComponent<Rigidbody>(); if (rb != null) { rb.position = spot; rb.velocity = Vector3.zero; }
                yield return new WaitForSecondsRealtime(1.2f);
                r.AppendLine($"{what} ({it.ItemName}): offered {(inv.ItemToPickUp != null ? inv.ItemToPickUp.ItemName : "nothing")}; card: {LootCardHUD.Instance.Describe()}");
                ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"card_{n}.png"));
                yield return new WaitForSecondsRealtime(0.6f);
            }
            File.WriteAllText(Path.Combine(dir, "lootcard.txt"), r.ToString());
            Debug.Log("[LootCardTest] DONE\n" + r);
        }
    }
}
