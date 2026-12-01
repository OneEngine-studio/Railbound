using System.Collections;
using System.IO;
using System.Linq;
using System.Text;
using JUTPS;
using JUTPS.ItemSystem;
using Railbound.Vehicles;
using UnityEngine;

namespace Railbound.Audio
{
    /// <summary>
    /// Test aid, client only: <c>-vehicleaudio DIR</c>. In a live match, through the real game paths: get into the nearest vehicle
    /// (door), drop it onto the ground (crash shake), get out (door), shoot it with a real bullet (metal hit), wreck it (explosion
    /// and shake); then lists every throwable item in the match and throws one if the player has any (pin, then its explosion).
    /// Writes DIR/vehicle_grenade.txt.
    /// </summary>
    public class VehicleGrenadeAudioTestAid : MonoBehaviour
    {
        private string dir;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            string[] a = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++)
            {
                if (a[i] != "-vehicleaudio" || Application.isBatchMode) continue;
                var go = new GameObject("[Test] Vehicle and grenade audio");
                DontDestroyOnLoad(go);
                go.AddComponent<VehicleGrenadeAudioTestAid>().dir = a[i + 1];
                return;
            }
        }

        private static GameObject Me => JUGameManager.PlayerController != null ? JUGameManager.PlayerController.gameObject : null;
        private static string Heard() => string.Join(", ", GameSfx.Recent);

        private static void Move(GameObject who, Vector3 to)
        {
            var nt = who.GetComponent<Unity.Netcode.Components.NetworkTransform>();
            if (nt != null && nt.IsSpawned && nt.CanCommitToTransform) nt.Teleport(to, who.transform.rotation, who.transform.localScale); else who.transform.position = to;
            var rb = who.GetComponent<Rigidbody>(); if (rb != null && !rb.isKinematic) { rb.position = to; rb.velocity = Vector3.zero; }
        }

        private IEnumerator Start()
        {
            Directory.CreateDirectory(dir);
            float waited = 0f;
            while (waited < 240f && (Me == null || RailboundVehicle.All.Count == 0 || BR.BRMatchCoordinator.Instance == null || !BR.BRMatchCoordinator.Instance.IsMatchLive))
            { waited += 0.5f; yield return new WaitForSecondsRealtime(0.5f); }
            yield return new WaitForSecondsRealtime(4f);
            var r = new StringBuilder();

            // ---------------- vehicle
            RailboundVehicle v = RailboundVehicle.All.Where(c => c != null && !c.HasDriver && !c.IsWrecked).OrderBy(c => Vector3.Distance(c.transform.position, Me.transform.position)).FirstOrDefault();
            if (v == null) r.AppendLine("vehicle: none free");
            else
            {
                var me = Me;
                Move(me, v.FindExitPoint(v.DriverSeat, me));
                yield return new WaitForSecondsRealtime(1.5f);
                GameSfx.Recent.Clear();
                v.RequestEnter(me);
                float t = 0f;
                while ((v.SeatOf(me) != v.DriverSeat || !v.IsSimulating) && t < 10f) { t += Time.deltaTime; yield return null; }
                yield return new WaitForSecondsRealtime(0.5f);
                r.AppendLine($"vehicle {v.DisplayName}: seated={v.SeatOf(me) == v.DriverSeat} | enter: [{Heard()}]");

                // a hard landing: dropped from 9 m onto the ground
                int shakes = Feel.CameraFeel.Shakes;
                float hp = v.Health01;
                v.Body.velocity = Vector3.zero; v.Body.angularVelocity = Vector3.zero;
                v.Body.position = v.Body.position + Vector3.up * 9f;
                yield return new WaitForSecondsRealtime(3f);
                r.AppendLine($"crash from 9 m: camera shakes {shakes} -> {Feel.CameraFeel.Shakes}, health {hp:0.00} -> {v.Health01:0.00}");

                GameSfx.Recent.Clear();
                v.RequestExit(me);
                t = 0f;
                while (v.SeatOf(me) >= 0 && t < 6f) { t += Time.deltaTime; yield return null; }
                yield return new WaitForSecondsRealtime(0.8f);
                r.AppendLine($"exit: seated={v.SeatOf(me) >= 0} | [{Heard()}]");

                // a real bullet from 6 m, as the player's own shots hit a vehicle
                GameSfx.Recent.Clear();
                var gun = me.GetComponent<JUCharacterController>().WeaponInUseRightHand ?? me.GetComponentInChildren<JUTPS.WeaponSystem.Weapon>(true);
                Vector3 centre = v.Body.worldCenterOfMass;
                Vector3 from = centre + Vector3.up * 5f;   // from above: nothing (the player) in between
                if (gun != null && gun.BulletPrefab != null)
                {
                    var b = Instantiate(gun.BulletPrefab, from, Quaternion.LookRotation(centre - from));
                    var bullet = b.GetComponent<JUTPS.WeaponSystem.Bullet>();
                    if (bullet != null) bullet.BulletVelocity = Mathf.Max(bullet.BulletVelocity, 120f);
                }
                yield return new WaitForSecondsRealtime(1f);
                r.AppendLine($"bullet on the vehicle ({(gun != null ? gun.ItemName : "no gun")}): [{Heard()}], health {v.Health01:0.00}");

                // wrecked: the server decides, every machine shows it
                GameSfx.Recent.Clear();
                shakes = Feel.CameraFeel.Shakes;
                Move(me, centre + (me.transform.position - centre).normalized * 25f);
                yield return new WaitForSecondsRealtime(0.5f);
                // the server takes at most 400 a report and 1200 a second from one client (anti-cheat): report in steps
                string steps = "";
                t = 0f;
                for (int i = 0; i < 12 && !v.IsWrecked; i++)
                {
                    v.ReportDamage(400f, me, RailboundVehicle.DamageCause.Explosion);
                    yield return new WaitForSecondsRealtime(0.6f);
                    t += 0.6f;
                    steps += $" {v.Health01:0.00}";
                }
                yield return new WaitForSecondsRealtime(0.5f);
                r.AppendLine($"health after each report:{steps}");
                yield return new WaitForSecondsRealtime(0.5f);
                r.AppendLine($"wrecked={v.IsWrecked} after {t:0.0} s at {Vector3.Distance(Camera.main.transform.position, centre):0} m: [{Heard()}], camera shakes {shakes} -> {Feel.CameraFeel.Shakes}");
            }

            // ---------------- grenades
            var throwables = FindObjectsByType<ThrowableItem>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            var inv = Me.GetComponent<JUTPS.InventorySystem.JUInventory>();
            var mine = throwables.Where(x => x.transform.IsChildOf(Me.transform)).ToArray();
            r.AppendLine($"throwables in the match: {throwables.Length} ({string.Join(", ", throwables.Select(x => x.ItemName + (x.transform.IsChildOf(Me.transform) ? "[player, unlocked=" + x.Unlocked + ", qty=" + x.ItemQuantity + "]" : "")).Distinct().Take(12))})");
            var grenade = mine.FirstOrDefault(x => x.Unlocked && x.ItemQuantity > 0) ?? mine.FirstOrDefault();
            if (grenade != null && inv != null)
            {
                if (!grenade.Unlocked || grenade.ItemQuantity <= 0) { grenade.Unlocked = true; grenade.ItemQuantity = Mathf.Max(1, grenade.ItemQuantity); }
                var pc = Me.GetComponent<JUCharacterController>();
                pc.SwitchToItem(grenade.ItemSwitchID);
                yield return new WaitForSecondsRealtime(1.5f);
                GameSfx.Recent.Clear();
                int shakes = Feel.CameraFeel.Shakes;
                grenade.UseItem();
                yield return new WaitForSecondsRealtime(7f);
                r.AppendLine($"thrown {grenade.ItemName}: [{Heard()}], camera shakes {shakes} -> {Feel.CameraFeel.Shakes}, held now {(pc.HoldableItemInUseRightHand != null ? pc.HoldableItemInUseRightHand.ItemName : "none")}");
            }
            else r.AppendLine("the player carries no throwable item");

            File.WriteAllText(Path.Combine(dir, "vehicle_grenade.txt"), r.ToString());
            Debug.Log("[VehicleGrenadeAudio] DONE\n" + r);
        }
    }
}
