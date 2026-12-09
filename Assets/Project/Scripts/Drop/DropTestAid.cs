using System.Collections;
using System.IO;
using System.Text;
using JUTPS;
using JUTPS.CameraSystems;
using Railbound.BR;
using UnityEngine;

namespace Railbound.Drop
{
    /// <summary>
    /// Test aid, client with a screen: <c>-droptest DIR [early|late|never|dive|open|leave]</c>. Plays the local player's drop:
    ///  * early: jumps 1 s after the doors open, falls neutral, the parachute opens itself;
    ///  * late: jumps 2 s into the last call;  never: stays aboard (auto-eject at the doors' close, auto parachute);
    ///  * dive: jumps early and dives (W held), then steers the canopy;  open: jumps early and opens the parachute by hand at 200 m;
    ///  * leave: like early, then leaves the match after landing and lists the sounds still playing in the lobby.
    /// Writes DIR/droptest.txt (phases, times, heights, speeds, the HUD's texts, checks marked PASS / FAIL) and DIR/*.png.
    /// </summary>
    public class DropTestAid : MonoBehaviour
    {
        private string dir, mode = "early";
        private readonly StringBuilder r = new StringBuilder();
        private int fails, exceptions, dropErrors;
        private float t0;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            string[] a = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++)
            {
                if (a[i] != "-droptest" || Application.isBatchMode) continue;
                var go = new GameObject("[Test] Drop");
                DontDestroyOnLoad(go);
                var aid = go.AddComponent<DropTestAid>();
                aid.dir = a[i + 1];
                if (i + 2 < a.Length && !a[i + 2].StartsWith("-")) aid.mode = a[i + 2].ToLowerInvariant();
                return;
            }
        }

        private void OnEnable() { Application.logMessageReceived += OnLog; }
        private void OnDisable() { Application.logMessageReceived -= OnLog; }

        private void OnLog(string msg, string stack, LogType type)
        {
            if (type == LogType.Exception) { exceptions++; if (exceptions <= 8) Line("! exception: " + First(msg) + " @ " + First(stack)); }
            else if (type == LogType.Error && msg.Contains("[Drop]")) { dropErrors++; Line("! drop error: " + First(msg)); }
            else if (msg.StartsWith("[Drop]")) Line("log: " + First(msg));
        }

        private static string First(string s) { if (string.IsNullOrEmpty(s)) return ""; int n = s.IndexOf('\n'); s = n >= 0 ? s.Substring(0, n) : s; return s.Length > 220 ? s.Substring(0, 220) : s; }
        // every drop of the local player's health, with where it happened (finds what hurts people in the drop)
        private float lastHp = -1f;
        private readonly System.Collections.Generic.HashSet<DropRider> seenOthersInAir = new System.Collections.Generic.HashSet<DropRider>();
        private readonly System.Collections.Generic.HashSet<DropRider> seenOthersCanopy = new System.Collections.Generic.HashSet<DropRider>();
        private void Update()
        {
            var rider = DropRider.Local;
            var h = rider != null ? rider.GetComponent<JUHealth>() : null;
            if (h == null) return;
            foreach (var x in DropRider.All)
            {
                if (x == null || x.IsBot || x == rider) continue;
                if (x.InAir) seenOthersInAir.Add(x);
                if (x.Phase == DropPhase.Parachute && x.CanopyShown) seenOthersCanopy.Add(x);
            }
            if (lastHp >= 0f && h.Health < lastHp - 0.01f) Line($"health {lastHp:F0} -> {h.Health:F0} ({rider.Phase}, {rider.transform.position:F0}, {rider.HeightAboveGround:F0} m up)");
            lastHp = h.Health;
        }

        private void Line(string s) { r.AppendLine($"[{Time.realtimeSinceStartup - t0,6:F1}] {s}"); }
        private void Check(bool ok, string what) { if (!ok) fails++; Line((ok ? "PASS " : "FAIL ") + what); }

        private void Shot(string name)
        {
            ScreenCapture.CaptureScreenshot(Path.Combine(dir, name + ".png"));
            Line("screenshot " + name);
        }

        private string State(DropRider rider)
        {
            if (rider == null) return "no rider";
            var cam = Camera.main;
            return $"phase {rider.Phase}, pos {rider.transform.position:F0}, body {rider.transform.eulerAngles:F0}, height {rider.HeightAboveGround:F0} m, v {rider.Velocity:F1} ({rider.Velocity.magnitude:F1} m/s), " +
                   $"camera {(DropCamera.FirstPerson ? "first person" : DropCamera.Active ? "drop" : DropCamera.Landing ? "pulling out" : "tps")} at {(cam != null ? Vector3.Distance(cam.transform.position, rider.transform.position) : -1f):F1} m " +
                   $"({Railbound.Gameplay.FirstPersonHead.CameraDistance:F2} m from the head, head {(Railbound.Gameplay.FirstPersonHead.Hidden ? "hidden" : "shown")}), fov {(cam != null ? cam.fieldOfView : 0f):F0}, banner '{DropHud.BannerShown}'";
        }

        private IEnumerator Start()
        {
            t0 = Time.realtimeSinceStartup;
            Directory.CreateDirectory(dir);
            Line($"drop test, mode {mode}");

            // ---- into the match
            float t = 0f;
            while (t < 300f && (BRMatchCoordinator.Instance == null || BRMatchCoordinator.Instance.State < BRMatchState.Warmup)) { t += 0.5f; yield return new WaitForSecondsRealtime(0.5f); }
            if (BRMatchCoordinator.Instance == null) { Line("never got into a match"); fails++; Done(); yield break; }
            Line("warmup; waiting for the battle");
            yield return new WaitForSecondsRealtime(2f);
            Shot("0_warmup");
            t = 0f;
            while (t < 120f && !BRMatchCoordinator.Instance.IsMatchLive) { t += 0.1f; yield return new WaitForSecondsRealtime(0.1f); }
            Check(BRMatchCoordinator.Instance.IsMatchLive, "the battle started");
            var director = DropDirector.Instance;
            Check(director != null, "a drop director next to the coordinator");
            if (director == null) { Done(); yield break; }

            // ---- the route reaches this client
            t = 0f;
            while (t < 5f && !director.Route.IsValid) { t += 0.05f; yield return new WaitForSecondsRealtime(0.05f); }
            var route = director.Route;
            Check(route.IsValid, "the route reached the client: " + route);
            if (!route.IsValid) { Done(); yield break; }
            Check(!BRMatchCoordinator.Instance.ZoneMayRun, "the storm waits for the drop");

            // ---- aboard
            DropRider rider = null;
            t = 0f;
            while (t < 6f) { rider = DropRider.Local; if (rider != null && rider.Phase == DropPhase.Aboard) break; t += 0.05f; yield return new WaitForSecondsRealtime(0.05f); }
            Check(rider != null && rider.Phase == DropPhase.Aboard, $"the local player boarded within {t:F1} s");
            if (rider == null) { Done(); yield break; }
            var cc = rider.GetComponent<JUCharacterController>();
            var health = rider.GetComponent<JUHealth>();
            float hpBefore = health != null ? health.Health : -1f;
            yield return new WaitForSecondsRealtime(0.6f);
            Line("aboard: " + State(rider));
            Check(DropCamera.Active, "the drop camera drives the view aboard");
            Check(director.Plane != null, "the plane is shown");
            Check(Vector3.Distance(rider.transform.position, route.PlaneAt(DropDirector.Now)) < 25f, "the player rides inside the plane");
            Check(DropHud.BannerShown.Length > 0, "the flight banner shows: " + DropHud.BannerShown);
            var map = Railbound.UI.Map1MiniMapController.Instance;
            if (map != null) Check(map.RouteShown, "the route is on the map");
            int aboardBots = 0, bots = 0;
            foreach (var x in DropRider.All) if (x != null && x.IsBot) { bots++; if (x.Phase == DropPhase.Aboard) aboardBots++; }
            Line($"bots aboard {aboardBots} / {bots}");
            Shot("1_aboard");

            // map screenshot of the route
            if (map != null)
            {
                map.SetFullMap(true);
                yield return new WaitForSecondsRealtime(0.6f);
                Shot("1b_map");
                map.SetFullMap(false);
            }

            // ---- doors
            while (!route.DoorsAreOpen(DropDirector.Now) && rider.Phase == DropPhase.Aboard) yield return null;
            yield return new WaitForSecondsRealtime(0.4f);
            if (director.Plane != null) Check(director.Plane.GreenLight && director.Plane.RampOpen > 0.5f, $"doors open: green light {director.Plane.GreenLight}, ramp {director.Plane.RampOpen:F2}");
            Check(DropHud.BannerShown == "JUMP", "the banner says JUMP: " + DropHud.BannerShown);
            Shot("2_doors_open");

            // ---- the jump
            double jumpWanted = 0;
            if (mode == "late")
            {
                while (route.Elapsed(DropDirector.Now) < route.DoorsClose - DropTuning.LastCallSeconds + 2f && rider.Phase == DropPhase.Aboard) yield return null;
                Line("last call: " + State(rider));
                Check(DropHud.BannerShown.StartsWith("LAST CALL"), "the banner says LAST CALL: " + DropHud.BannerShown);
                Shot("2b_last_call");
            }
            else if (mode != "never") yield return new WaitForSecondsRealtime(1f);
            if (mode != "never")
            {
                jumpWanted = DropDirector.Now;
                DropRider.TestJump = true;
                yield return null; yield return null;
                DropRider.TestJump = false;
            }
            t = 0f;
            float limit = mode == "never" ? route.DoorsClose + 5f : 2f;
            while (t < limit && rider.Phase == DropPhase.Aboard) { t += Time.unscaledDeltaTime; yield return null; }
            Check(rider.Phase == DropPhase.Freefall, "in freefall: " + rider.Phase);
            if (mode == "never") Check(rider.WasAutoEjected, "auto-ejected at the doors' close");
            else Check(rider.JumpedAt > 0 && rider.JumpedAt - jumpWanted < 0.5, $"jumped {rider.JumpedAt - jumpWanted:F2} s after the key");
            float jumpHeight = rider.HeightAboveGround;

            // ---- freefall
            if (mode == "dive") DropRider.TestMove = new Vector2(0f, 1f);
            yield return new WaitForSecondsRealtime(0.4f);
            Line("leaving the plane: " + State(rider));
            Shot("2c_swoop");
            yield return new WaitForSecondsRealtime(1.6f);
            Line("freefall: " + State(rider));
            Check(DropCamera.FirstPerson, "first person in freefall");
            Check(Railbound.Gameplay.FirstPersonHead.CameraDistance >= 0f && Railbound.Gameplay.FirstPersonHead.CameraDistance < 0.3f, $"the camera is in the eyes ({Railbound.Gameplay.FirstPersonHead.CameraDistance:F2} m from the head)");
            Check(Railbound.Gameplay.FirstPersonHead.Hidden, "the own head is hidden in first person");
            Check(DropCamera.DepthOfFieldOff, "no depth-of-field blur in the air");
            Check(DropHud.AltitudeShown, "the altitude bar shows");
            Check(DropHud.DeployPromptShown, "DEPLOY prompt shows");
            Check(health == null || health.Health >= hpBefore - 0.01f, "no damage from the jump");
            Shot("3_freefall");
            float maxFall = 0f;
            double fallStart = DropDirector.Now;
            while (rider.Phase == DropPhase.Freefall && DropDirector.Now - fallStart < 60)
            {
                maxFall = Mathf.Max(maxFall, -rider.Velocity.y);
                if (mode == "open" && rider.HeightAboveGround < 200f) { DropRider.TestDeploy = true; yield return null; yield return null; DropRider.TestDeploy = false; }
                yield return null;
            }
            DropRider.TestMove = null;
            Line($"freefall over: fell {jumpHeight:F0} m start, top fall speed {maxFall:F1} m/s; chute at {rider.ChuteOpenedHeight:F0} m ({(rider.ChuteWasAuto ? "auto" : "by hand")})");
            Check(rider.Phase == DropPhase.Parachute, "the parachute opened: " + rider.Phase);
            if (mode == "dive") Check(maxFall > DropTuning.FallNeutral + 4f, $"diving falls faster ({maxFall:F1} m/s)");
            if (mode == "open") Check(!rider.ChuteWasAuto && rider.ChuteOpenedHeight > 150f, $"opened by hand at {rider.ChuteOpenedHeight:F0} m");
            else Check(rider.ChuteWasAuto && rider.ChuteOpenedHeight > DropTuning.AutoDeployHeight - 8f && rider.ChuteOpenedHeight < DropTuning.AutoDeployHeight + 40f, $"opened itself at {DropTuning.AutoDeployHeight} m or a little higher after a dive ({rider.ChuteOpenedHeight:F0} m)");

            // ---- parachute
            yield return new WaitForSecondsRealtime(1.2f);
            Line("canopy: " + State(rider));
            Check(DropCamera.FirstPerson && Railbound.Gameplay.FirstPersonHead.Hidden, "first person under the canopy, head hidden");
            Check(DropHud.SteerPromptShown, "STEER prompt shows");
            Check(-rider.Velocity.y < DropTuning.ChuteFallForward + 2f, $"the canopy slows the fall ({-rider.Velocity.y:F1} m/s)");
            Shot("4_canopy");
            DropCamera.TestPitch = 80f;   // looking straight down: own body and pack must not fill the view
            yield return new WaitForSecondsRealtime(0.4f);
            Line($"looking down: own body hidden {DropRider.OwnBodyHidden}");
            Check(DropRider.OwnBodyHidden, "first person under the canopy: own body and pack only cast shadows");
            Shot("4c_canopy_down");
            DropCamera.TestPitch = 14f;
            if (mode == "dive") DropRider.TestMove = new Vector2(0.7f, 0.6f);
            double chuteStart = DropDirector.Now;
            while (rider.Phase == DropPhase.Parachute && DropDirector.Now - chuteStart < 40) yield return null;
            DropRider.TestMove = null;

            // ---- landed
            Check(rider.Phase == DropPhase.Landed, "landed: " + rider.Phase);
            Line($"landed {rider.LandedAt - rider.JumpedAt:F1} s after the jump at {rider.transform.position:F0}: " + rider.LastNote);
            yield return new WaitForSecondsRealtime(0.45f);
            Line("touchdown: " + State(rider));
            Check(DropCamera.Landing && !DropCamera.Active, "the camera pulls back into third person");
            Shot("4b_touchdown");
            yield return new WaitForSecondsRealtime(1.4f);
            Line("on the ground: " + State(rider));
            // the folded canopy must be down on the ground by now, not hanging over the player's head and across the view
            {
                float headY = rider.transform.position.y + 1.7f, highest = float.MinValue; int canopies = 0;
                foreach (var fold in FindObjectsByType<Railbound.Drop.DropCanopyCollapse>(FindObjectsSortMode.None))
                {
                    if ((fold.transform.position - rider.transform.position).sqrMagnitude > 30f * 30f) continue;   // someone else's
                    foreach (var r in fold.GetComponentsInChildren<Renderer>()) if (r.enabled) { highest = Mathf.Max(highest, r.bounds.max.y); canopies++; }
                }
                Line(canopies == 0 ? "canopy: already gone" : $"canopy: its top is {highest - headY:F2} m above the head");
                Check(canopies == 0 || highest < headY, "the canopy is down on the ground 1.9 s after landing");
            }
            Vector3 p = rider.transform.position;
            float fromCentre = Vector2.Distance(new Vector2(p.x, p.z), new Vector2(route.MapCenter.x, route.MapCenter.z));
            Check(fromCentre <= route.MapRadius + 5f, $"landed inside the map ({fromCentre:F0} m from the centre, radius {route.MapRadius:F0})");
            Check(health == null || (health.Health >= hpBefore - 0.01f && !health.IsDead), $"alive and unhurt ({(health != null ? health.Health : 0f):F0} / {hpBefore:F0})");
            Check(!DropCamera.Active && !DropCamera.Landing, "JU's camera is back");
            Check(!Railbound.Gameplay.FirstPersonHead.Hidden && Railbound.Gameplay.FirstPersonHead.CameraDistance > 1.2f, $"third person again, head shown ({Railbound.Gameplay.FirstPersonHead.CameraDistance:F1} m from the head)");
            if (cc != null && Camera.main != null)
            {
                float yawOff = Mathf.Abs(Mathf.DeltaAngle(Camera.main.transform.eulerAngles.y, FindFirstObjectByType<TPSCameraController>() is TPSCameraController tc ? tc.rotytarget : Camera.main.transform.eulerAngles.y));
                Check(yawOff < 5f, $"the third-person camera faces where the player looked ({yawOff:F1} deg off)");
            }
            var tps = FindFirstObjectByType<TPSCameraController>();
            Check(tps != null && tps.enabled, "the third-person camera is on");
            var rb = rider.GetComponent<Rigidbody>();
            Check(rb != null && !rb.isKinematic && rb.useGravity, "physics is back");
            Check(cc != null && !cc.DisableAllMove && cc.CanMove && cc.CanRotate, "the player can move");
            Check(DropTerrainCheck(p), "standing on the ground");
            Check(!DropHud.AltitudeShown && !DropHud.SteerPromptShown && DropHud.BannerShown == "", "the drop HUD is gone");
            Shot("5_landed");

            // ---- bots
            t = 0f;
            while (t < 75f)
            {
                int flying = 0;
                foreach (var x in DropRider.All) if (x != null && x.IsBot && x.Dropping) flying++;
                if (flying == 0) break;
                t += 1f; yield return new WaitForSecondsRealtime(1f);
            }
            int landed = 0, none = 0, still = 0, outside = 0;
            foreach (var x in DropRider.All)
            {
                if (x == null || !x.IsBot) continue;
                if (x.Phase == DropPhase.Landed) landed++; else if (x.Phase == DropPhase.None) none++; else still++;
                Vector3 bp = x.transform.position;
                if (Vector2.Distance(new Vector2(bp.x, bp.z), new Vector2(route.MapCenter.x, route.MapCenter.z)) > route.MapRadius + 5f) outside++;
            }
            Line($"bots: {landed} landed, {still} still in the air, {none} never boarded, {outside} outside the map ({t:F0} s after the local landing)");
            Check(still == 0 && landed > 0, "every bot landed");
            // other real players (a second test client): their phase arrives through their own network variable
            int others = 0, othersLanded = 0, othersSeenInAir = seenOthersInAir.Count;
            foreach (var x in DropRider.All)
            {
                if (x == null || x.IsBot || x == rider) continue;
                others++;
                if (x.Phase == DropPhase.Landed) othersLanded++;
                Line($"other player {x.name}: {x.Phase} at {x.transform.position:F0}, canopy seen {seenOthersCanopy.Contains(x)}");
            }
            if (others > 0)
            {
                Check(othersLanded == others, $"the other players landed here too ({othersLanded} / {others})");
                Check(othersSeenInAir > 0, $"the other players were seen in the air ({othersSeenInAir})");
            }
            Check(outside == 0, "no bot outside the map");
            t = 0f;
            while (t < 30f && !BRMatchCoordinator.Instance.ZoneMayRun) { t += 0.5f; yield return new WaitForSecondsRealtime(0.5f); }
            Check(BRMatchCoordinator.Instance.ZoneMayRun, "the storm may start after the drop");
            while (route.Elapsed(DropDirector.Now) < route.Remove + 1f) yield return new WaitForSecondsRealtime(0.5f);
            Check(director.Plane == null, $"the plane was removed after it flew off ({route.Remove:F0} s)");
            Shot("6_after");

            if (mode == "leave")
            {
                BRMatchCoordinator.Instance.LeaveMatch();
                t = 0f;
                while (t < 60f && Railbound.UI.RailboundYellowHUDController.Instance == null) { t += 0.25f; yield return new WaitForSecondsRealtime(0.25f); }
                yield return new WaitForSecondsRealtime(2f);
                var sb = new StringBuilder(); int n = 0, dropSounds = 0;
                foreach (var s in FindObjectsByType<AudioSource>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                {
                    if (s == null || !s.isPlaying || s.volume <= 0.001f) continue;
                    n++;
                    string clip = s.clip != null ? s.clip.name : "-";
                    if (clip.StartsWith("plane_") || clip.StartsWith("chute_") || clip.StartsWith("drop_") || clip.StartsWith("ramp_")) dropSounds++;
                    sb.Append($"\n    {s.transform.root.name}/{s.name} clip={clip} vol={s.volume:0.00}");
                }
                Line($"lobby after {t:F1} s, playing {n}:{sb}");
                Check(dropSounds == 0, "no drop sound carries into the lobby");
                Shot("7_lobby");
            }
            Done();
        }

        private static bool DropTerrainCheck(Vector3 p)
        {
            if (Physics.Raycast(p + Vector3.up * 1.5f, Vector3.down, out var hit, 6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) return hit.distance < 2.2f;
            return DropDirector.TerrainHeight(p, out float h) && Mathf.Abs(p.y - h) < 1.5f;
        }

        private void Done()
        {
            Line(fails == 0 && exceptions == 0 && dropErrors == 0 ? "RESULT: ALL PASS" : $"RESULT: {fails} failed, {exceptions} exceptions, {dropErrors} drop errors");
            File.WriteAllText(Path.Combine(dir, "droptest.txt"), r.ToString());
            Debug.Log("[DropTest] DONE\n" + r);
        }
    }
}
