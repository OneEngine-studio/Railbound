using System.Collections;
using System.IO;
using System.Linq;
using System.Text;
using JUTPS;
using JUTPS.CameraSystems;
using UnityEngine;

namespace Railbound.UI
{
    /// <summary>
    /// Test aid, client only: <c>-fxsurvey DIR</c>. Screenshots of what the effects look like now, to see what is missing: a weapon on the
    /// ground up close, bullets hitting the ground, a landing from a height, the storm wall from just inside it, and a vehicle driving
    /// off. DIR/fx.txt and DIR/fx_*.png.
    /// </summary>
    public class FxSurveyTestAid : MonoBehaviour
    {
        private string dir;
        private readonly StringBuilder r = new StringBuilder();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            string[] a = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++)
            {
                if (a[i] != "-fxsurvey" || Application.isBatchMode) continue;
                var go = new GameObject("[Test] FX Survey");
                DontDestroyOnLoad(go);
                go.AddComponent<FxSurveyTestAid>().dir = a[i + 1];
                return;
            }
        }

        private static JUCharacterController Me => Gameplay.LocalPlayer.Controller;

        private static void Put(Vector3 at, float yaw)
        {
            var pc = Me;
            var rot = Quaternion.Euler(0f, yaw, 0f);
            var nt = pc.GetComponent<Unity.Netcode.Components.NetworkTransform>();
            if (nt != null && nt.IsSpawned && nt.CanCommitToTransform) nt.Teleport(at, rot, pc.transform.localScale); else { pc.transform.position = at; pc.transform.rotation = rot; }
            var rb = pc.GetComponent<Rigidbody>(); if (rb != null) { rb.position = at; rb.rotation = rot; rb.velocity = Vector3.zero; }
        }

        private static void Look(float yaw, float pitch)
        {
            var cam = Object.FindFirstObjectByType<JUCameraController>();
            if (cam == null) return;
            cam.rotytarget = cam.rotY = yaw;
            cam.rotxtarget = cam.rotX = pitch;
        }

        private static float Ground(Vector3 p)
        {
            return Physics.Raycast(p + Vector3.up * 50f, Vector3.down, out var hit, 200f, ~0, QueryTriggerInteraction.Ignore) ? hit.point.y : p.y;
        }

        private IEnumerator Shot(string name)
        {
            ScreenCapture.CaptureScreenshot(Path.Combine(dir, "fx_" + name + ".png"));
            yield return new WaitForSecondsRealtime(0.4f);
        }

        private IEnumerator Start()
        {
            Directory.CreateDirectory(dir);
            float waited = 0f;
            while (waited < 240f && (Me == null || BR.BRMatchCoordinator.Instance == null || !BR.BRMatchCoordinator.Instance.IsMatchLive))
            { waited += 0.5f; yield return new WaitForSecondsRealtime(0.5f); }
            yield return new WaitForSecondsRealtime(4f);
            var pc = Me;

            // 1. a weapon on the ground, 3 m away
            var loot = FindObjectsByType<JUTPS.WeaponSystem.Weapon>(FindObjectsSortMode.None)
                .Where(w => w != null && w.gameObject.activeInHierarchy && w.GetComponentInParent<JUTPS.InventorySystem.JUInventory>() == null)
                .OrderBy(w => Vector3.Distance(w.transform.position, pc.transform.position)).FirstOrDefault();
            if (loot != null)
            {
                Vector3 from = loot.transform.position + new Vector3(0f, 0f, -3.2f);
                from.y = Ground(from) + 0.05f;
                Put(from, 0f); Look(0f, 14f);
                yield return new WaitForSecondsRealtime(1.5f);
                r.AppendLine($"loot: {loot.ItemName} at {loot.transform.position.ToString("F1")}, lights near it {FindObjectsByType<Light>(FindObjectsSortMode.None).Count(l => Vector3.Distance(l.transform.position, loot.transform.position) < 2f)}");
                yield return Shot("1_loot");
                Vector3 far = loot.transform.position + new Vector3(0f, 0f, -18f);
                far.y = Ground(far) + 0.05f;
                Put(far, 0f); Look(0f, 6f);
                yield return new WaitForSecondsRealtime(1.5f);
                r.AppendLine($"loot beams: {Feel.LootBeams.Count} in the world, {Feel.LootBeams.Drawn} drawn");
                yield return Shot("1b_loot_far");
            }

            // 2. bullets into the ground 7 m ahead
            var w = pc.WeaponInUseRightHand;
            if (w != null)
            {
                Vector3 p = pc.transform.position;
                Put(p, 90f); Look(90f, 28f);
                yield return new WaitForSecondsRealtime(1f);
                Vector3 target = pc.transform.position + pc.transform.forward * 7f; target.y = Ground(target);
                int before = FindObjectsByType<ParticleSystem>(FindObjectsSortMode.None).Length;
                for (int i = 0; i < 6; i++)
                {
                    if (w.BulletsAmounts <= 0) { w.BulletsAmounts = w.BulletsPerMagazine; }
                    pc.FiringMode = true; pc.FiringModeIK = true; pc.CurrentTimeToDisableFireMode = 0;
                    Vector3 muzzle = pc.transform.position + Vector3.up * 1.5f;
                    Vector3 aim = target + new Vector3(Random.Range(-0.6f, 0.6f), 0f, Random.Range(-0.6f, 0.6f));
                    w.SetWeaponOrientation(muzzle, (aim - muzzle).normalized);
                    w.UseItem();
                    yield return new WaitForSecondsRealtime(0.18f);
                }
                yield return Shot("2_impacts_now");
                yield return new WaitForSecondsRealtime(1.2f);
                r.AppendLine($"impacts: particle systems before {before}, after {FindObjectsByType<ParticleSystem>(FindObjectsSortMode.None).Length}; decal projectors {FindObjectsByType<UnityEngine.Rendering.HighDefinition.DecalProjector>(FindObjectsSortMode.None).Length}");
                yield return Shot("3_impacts_after");
            }

            // 3. a landing from 6 m
            {
                Vector3 p = pc.transform.position + Vector3.up * 6f;
                Put(p, 0f); Look(0f, 8f);
                float t = 0f;
                yield return new WaitForSecondsRealtime(0.2f);
                while (t < 3f && !pc.IsGrounded) { t += Time.unscaledDeltaTime; yield return null; }
                yield return new WaitForSecondsRealtime(0.08f);
                r.AppendLine($"landing after {t:0.00}s, landing puffs {Feel.GroundFx.Landings}");
                yield return Shot("4_landing");
                yield return new WaitForSecondsRealtime(0.3f);
                yield return Shot("4b_landing_later");
            }

            // 3b. calibration: rows of patches 6 m ahead. Top row alpha blended (dust), bottom row additive (glow); left to right the
            // colour is 0.02, 0.05, 0.1, 0.2, 0.4, 0.8 through _UnlitColor (white vertex colour), then 0.4 through vertex colour only.
            {
                var src = Feel.GroundFx.Source;
                r.AppendLine($"fx shader: {Feel.GroundFx.UsedShader}; wall material: {(src != null ? src.name + " / " + src.shader.name + " keywords " + string.Join(",", src.shaderKeywords) : "none")}");
                Look(pc.transform.eulerAngles.y, 0f);
                yield return new WaitForSecondsRealtime(0.5f);
                var cam = Camera.main;
                var made = new System.Collections.Generic.List<GameObject>();
                float[] levels = { 0.02f, 0.05f, 0.1f, 0.2f, 0.4f, 0.8f, -0.4f };
                for (int row = 0; row < 2; row++)
                    for (int i = 0; i < levels.Length; i++)
                    {
                        var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
                        Destroy(q.GetComponent<Collider>());
                        q.transform.position = cam.transform.position + cam.transform.forward * 6f + cam.transform.right * ((i - 3) * 0.75f) + cam.transform.up * (row == 0 ? 0.45f : -0.45f);
                        q.transform.rotation = Quaternion.LookRotation(cam.transform.forward);
                        q.transform.localScale = Vector3.one * 0.6f;
                        var m = Feel.GroundFx.MakeMaterial("Calib", row == 1, Texture2D.whiteTexture);
                        float lv = Mathf.Abs(levels[i]);
                        if (levels[i] > 0f) m.SetColor("_UnlitColor", new Color(lv, lv, lv, 0.5f));
                        var mesh = Instantiate(q.GetComponent<MeshFilter>().sharedMesh);
                        var cols = new Color[mesh.vertexCount];
                        for (int k = 0; k < cols.Length; k++) cols[k] = levels[i] > 0f ? Color.white : new Color(lv, lv, lv, 0.5f);
                        mesh.colors = cols;
                        q.GetComponent<MeshFilter>().sharedMesh = mesh;
                        q.GetComponent<MeshRenderer>().sharedMaterial = m;
                        made.Add(q);
                    }
                yield return new WaitForSecondsRealtime(0.3f);
                yield return Shot("4c_calibration");
                foreach (var q in made) Destroy(q);
            }

            // 4. the storm wall from 12 m inside it, looking out
            var zone = BR.BRZoneManager.Instance;
            if (zone != null)
            {
                Vector3 c = zone.CurrentCenter; float rad = zone.CurrentRadius;
                Vector3 dir2 = (pc.transform.position - c); dir2.y = 0f; if (dir2.sqrMagnitude < 1f) dir2 = Vector3.forward; dir2.Normalize();
                Vector3 at = c + dir2 * (rad - 12f); at.y = Ground(at) + 0.1f;
                float yaw = Quaternion.LookRotation(dir2).eulerAngles.y;
                Put(at, yaw); Look(yaw, 2f);
                yield return new WaitForSecondsRealtime(2f);
                r.AppendLine($"wall: radius {rad:0}, stood {Vector3.Distance(new Vector3(at.x, 0, at.z), new Vector3(c.x, 0, c.z)):0} m from the centre");
                yield return Shot("5_wall");
            }

            // 5. a vehicle driving off
            var v = Vehicles.RailboundVehicle.All.Where(x => x != null).OrderBy(x => Vector3.Distance(x.transform.position, pc.transform.position)).FirstOrDefault();
            if (v != null)
            {
                Vector3 spot = v.FindExitPoint(v.DriverSeat, pc.gameObject);
                Put(spot, pc.transform.eulerAngles.y);
                yield return new WaitForSecondsRealtime(1f);
                v.RequestEnter(pc.gameObject);
                float t0 = Time.realtimeSinceStartup;
                while ((v.SeatOf(pc.gameObject) != v.DriverSeat || !v.IsSimulating) && Time.realtimeSinceStartup - t0 < 10f) yield return null;
                Vehicles.VehicleTestAid.Throttle = 1f; Vehicles.VehicleTestAid.Steer = 0.25f;
                yield return new WaitForSecondsRealtime(3.5f);
                r.AppendLine($"vehicle {v.name}: seated {v.SeatOf(pc.gameObject) == v.DriverSeat}, speed {v.SpeedKmh:0} km/h, particle systems on it {v.GetComponentsInChildren<ParticleSystem>().Count(p => p.isPlaying)}");
                yield return Shot("6_vehicle");
                Vehicles.VehicleTestAid.Throttle = 0f; Vehicles.VehicleTestAid.Steer = 0f; Vehicles.VehicleTestAid.Brake = 1f;
                yield return new WaitForSecondsRealtime(1f);
                Vehicles.VehicleTestAid.Brake = 0f;
            }

            r.AppendLine($"ground fx: impacts {Feel.GroundFx.Impacts}, landings {Feel.GroundFx.Landings}, wheel puffs {Feel.GroundFx.WheelPuffs}");
            File.WriteAllText(Path.Combine(dir, "fx.txt"), r.ToString());
            Debug.Log("[FxSurvey] DONE\n" + r);
        }
    }
}
