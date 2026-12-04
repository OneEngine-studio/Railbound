using System.Collections;
using System.IO;
using System.Linq;
using System.Text;
using JUTPS;
using UnityEngine;

namespace Railbound.UI
{
    /// <summary>
    /// Test aid, client only: <c>-pingtest DIR</c>. In a live match: pings the ground ahead, the nearest bot, the nearest loot and the
    /// nearest vehicle (rays straight at them from the camera, or from just above for loot), checks the three-ping limit and that
    /// pinging the same spot again removes it, and saves the screen and the full map with the markers. DIR/pings.txt.
    /// </summary>
    public class PingTestAid : MonoBehaviour
    {
        private string dir;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            string[] a = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++)
            {
                if (a[i] != "-pingtest" || Application.isBatchMode) continue;
                var go = new GameObject("[Test] Pings");
                DontDestroyOnLoad(go);
                go.AddComponent<PingTestAid>().dir = a[i + 1];
                return;
            }
        }

        private static string Describe(PingSystem.Ping p) => p == null ? "none (removed or nothing hit)" : $"{p.Kind} '{p.Label}' at {p.Position.ToString("F0")}";

        private IEnumerator Start()
        {
            Directory.CreateDirectory(dir);
            var r = new StringBuilder();
            float waited = 0f;
            while (waited < 240f && (Gameplay.LocalPlayer.Controller == null || BR.BRMatchCoordinator.Instance == null || !BR.BRMatchCoordinator.Instance.IsMatchLive || PingSystem.Instance == null))
            { waited += 0.5f; yield return new WaitForSecondsRealtime(0.5f); }
            yield return new WaitForSecondsRealtime(5f);
            var pings = PingSystem.Instance;
            var pc = Gameplay.LocalPlayer.Controller;
            var cam = Camera.main;
            r.AppendLine($"ping key {PingSystem.Key}");

            // the ground 25 m ahead
            Vector3 ahead = pc.transform.position + pc.transform.forward * 25f;
            var p1 = pings.PingRay(new Ray(cam.transform.position, (ahead - cam.transform.position).normalized));
            r.AppendLine("ground: " + Describe(p1));

            // the nearest living bot, straight at its chest
            var bot = FindObjectsByType<BR.BRNetBot>(FindObjectsSortMode.None).Select(b => b.GetComponent<JUHealth>()).Where(h => h != null && !h.IsDead)
                .OrderBy(h => Vector3.Distance(h.transform.position, pc.transform.position)).FirstOrDefault();
            if (bot != null)
            {
                Vector3 chest = bot.transform.position + Vector3.up * 1.3f;
                Vector3 from = chest - (chest - cam.transform.position).normalized * 4f;   // from 4 m short of it: nothing in between
                var p2 = pings.PingRay(new Ray(from, (chest - from).normalized));
                r.AppendLine($"bot {Vector3.Distance(bot.transform.position, pc.transform.position):0} m away: " + Describe(p2));
            }

            // the nearest loot, from just above it
            var loot = FindObjectsByType<JUTPS.ItemSystem.JUItem>(FindObjectsSortMode.None)
                .Where(i => i != null && i.gameObject.activeInHierarchy && i.GetComponentInParent<JUTPS.InventorySystem.JUInventory>() == null && i.GetComponentInChildren<Collider>() != null)
                .OrderBy(i => Vector3.Distance(i.transform.position, pc.transform.position)).FirstOrDefault();
            if (loot != null)
            {
                var col = loot.GetComponentInChildren<Collider>();
                Vector3 c = col.bounds.center;
                var p3 = pings.PingRay(new Ray(c + Vector3.up * 1.5f, Vector3.down));
                r.AppendLine($"loot '{loot.ItemName}' {Vector3.Distance(loot.transform.position, pc.transform.position):0} m away: " + Describe(p3));
            }
            yield return new WaitForSecondsRealtime(0.5f);
            r.AppendLine($"pings now {pings.Pings.Count}: {string.Join(", ", pings.Pings.Select(p => p.Kind.ToString()))}");

            // a fourth: the vehicle; the oldest goes
            var vehicle = Vehicles.RailboundVehicle.All.Where(v => v != null).OrderBy(v => Vector3.Distance(v.transform.position, pc.transform.position)).FirstOrDefault();
            if (vehicle != null)
            {
                Vector3 vc = vehicle.transform.TransformPoint(vehicle.LocalBounds.center);
                Vector3 from = vc + Vector3.up * 4f;
                var p4 = pings.PingRay(new Ray(from, Vector3.down));
                r.AppendLine($"vehicle {Vector3.Distance(vehicle.transform.position, pc.transform.position):0} m away: " + Describe(p4));
            }
            r.AppendLine($"after a fourth ping: {pings.Pings.Count} kept: {string.Join(", ", pings.Pings.Select(p => p.Kind.ToString()))}");
            yield return new WaitForSecondsRealtime(0.6f);
            r.AppendLine("marker positions: " + pings.MarkerPositions());
            ScreenCapture.CaptureScreenshot(Path.Combine(dir, "pings_screen.png"));
            yield return new WaitForSecondsRealtime(0.5f);

            var map = Map1MiniMapController.Instance;
            if (map != null)
            {
                map.SetFullMap(true);
                yield return new WaitForSecondsRealtime(1.2f);
                map.ZoomAt(pc.transform.position, 3f);
                yield return new WaitForSecondsRealtime(0.4f);
                ScreenCapture.CaptureScreenshot(Path.Combine(dir, "pings_map.png"));
                yield return new WaitForSecondsRealtime(0.5f);
                map.SetFullMap(false);
                yield return new WaitForSecondsRealtime(0.6f);
            }

            // the same spot again: off
            var last = pings.Pings.LastOrDefault(p => p.Kind == PingSystem.Kind.Location) ?? pings.Pings.LastOrDefault();
            int before = pings.Pings.Count;
            if (last != null)
            {
                Vector3 target = last.Position;
                Vector3 from = target + Vector3.up * 3f;
                pings.PingRay(new Ray(from, Vector3.down));
            }
            r.AppendLine($"same spot again: {before} -> {pings.Pings.Count}");

            File.WriteAllText(Path.Combine(dir, "pings.txt"), r.ToString());
            Debug.Log("[PingTest] DONE\n" + r);
        }
    }
}
