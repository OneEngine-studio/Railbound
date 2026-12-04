using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using JUTPS;
using JUTPS.CameraSystems;
using JUTPS.InventorySystem;
using JUTPS.ItemSystem;
using JUTPS.WeaponSystem;
using UnityEngine;

namespace Railbound.Gameplay
{
    /// <summary>
    /// Test aid, only with <c>-fpstest DIR [act|watch]</c> on a client in a match. It starts once the local player has landed from the drop.
    ///  act (default):
    ///   * loot: every item lying in the world is on the ground (none hanging in the air), grenades included;
    ///   * sights: with every weapon that has sights, looking down them hides the own head (the camera was inside it), and lowering
    ///     them shows it again;
    ///   * dual pistols: the P226 Dual picked up from the ground the way a player does gives both hands a pistol, and the left one stays;
    ///     then the player holds them up (fire mode) for a while, for a second client to look at.
    ///  watch: for a minute, every copy of another machine's character (players and bots) seen holding the P226 Dual must have the left
    ///   pistol in the left hand too.
    /// Results and screenshots go to DIR (fpstest.txt), and "[FpsTest] DONE" is logged.
    /// </summary>
    [DefaultExecutionOrder(32000)]
    public class FpsTestAid : MonoBehaviour
    {
        private string dir, mode;
        private float t0;
        private int fails, passes;
        private readonly StringBuilder report = new StringBuilder();
        private JUCharacterController pc;
        private TPSCameraController tps;
        private bool driving, aimDown;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            string[] a = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++)
            {
                if (a[i] != "-fpstest" || Application.isBatchMode || FindFirstObjectByType<FpsTestAid>() != null) continue;
                var go = new GameObject("[Test] First Person");
                DontDestroyOnLoad(go);
                var t = go.AddComponent<FpsTestAid>();
                t.dir = a[i + 1];
                t.mode = i + 2 < a.Length && !a[i + 2].StartsWith("-") ? a[i + 2].ToLowerInvariant() : "act";
                return;
            }
        }

        private void Line(string s)
        {
            string l = $"[{Time.realtimeSinceStartup - t0,6:F1}] {s}";
            report.AppendLine(l);
            Debug.Log("[FpsTest] " + l);
        }

        private void Check(bool ok, string what) { if (ok) passes++; else fails++; Line((ok ? "PASS " : "FAIL ") + what); }

        private void Shot(string name) { ScreenCapture.CaptureScreenshot(Path.Combine(dir, name + ".png")); Line("screenshot " + name); }

        private void Done()
        {
            driving = false;
            if (pc != null) pc.UseDefaultControllerInput = true;
            Line(fails == 0 ? "RESULT: ALL PASS" : $"RESULT: {fails} FAIL, {passes} pass");
            try { File.WriteAllText(Path.Combine(dir, "fpstest.txt"), report.ToString()); } catch (System.Exception e) { Debug.LogWarning("[FpsTest] " + e.Message); }
            Debug.Log("[FpsTest] DONE");
        }

        private IEnumerator Start()
        {
            t0 = Time.realtimeSinceStartup;
            Directory.CreateDirectory(dir);
            Line("first person test, mode " + mode);
            // after the drop: the local player stands on the ground
            float t = 0f;
            while (t < 400f)
            {
                pc = LocalPlayer.Controller;
                var coord = Railbound.BR.BRMatchCoordinator.Instance;
                var rider = Railbound.Drop.DropRider.Local;
                if (pc != null && coord != null && coord.IsMatchLive && rider != null && rider.Phase == Railbound.Drop.DropPhase.Landed && pc.IsGrounded) break;
                t += 0.5f; yield return new WaitForSecondsRealtime(0.5f);
            }
            if (pc == null || t >= 400f) { Line("never landed in a match"); fails++; Done(); yield break; }
            yield return new WaitForSecondsRealtime(2f);   // the camera is back in third person
            tps = FindFirstObjectByType<TPSCameraController>();
            if (mode == "watch") yield return Watch();
            else
            {
                LootOnGround();
                yield return Sights();
                yield return Dual();
            }
            Done();
        }

        // ------------------------------------------------------------------ loot
        private void LootOnGround()
        {
            int items = 0, grenades = 0, floating = 0;
            var worst = new List<string>();
            // every item on the ground: the guns, grenades and melee weapons, and the rest of the synced loot (ammo, medkits, plates)
            var seen = new HashSet<GameObject>();
            var all = new List<(GameObject go, string name, bool grenade)>();
            foreach (var it in FindObjectsByType<JUItem>(FindObjectsSortMode.None))
                if (it != null && it.GetComponentInParent<JUInventory>() == null && seen.Add(it.gameObject)) all.Add((it.gameObject, it.ItemName, it is ThrowableItem));
            foreach (var go in Railbound.BR.BRLootSync.AllItems())
                if (go != null && seen.Add(go)) all.Add((go, go.name.Replace("(Clone)", "").Trim(), false));
            foreach (var (go, name, grenade) in all)
            {
                if (!go.activeInHierarchy) continue;
                if (go.transform.position.y < -1000f) continue;   // models kept out of sight far below the map
                // only the parts that are drawn: a hidden part's bounds are empty at the world origin and stretched the shape to (0,0,0)
                var rends = new List<Renderer>();
                foreach (var r in go.GetComponentsInChildren<Renderer>()) if (r.enabled && r.gameObject.activeInHierarchy && r.bounds.size.sqrMagnitude > 1e-6f) rends.Add(r);
                if (rends.Count == 0) continue;
                Bounds b = rends[0].bounds; foreach (var r in rends) b.Encapsulate(r.bounds);
                items++;
                if (grenade) grenades++;
                float gap = GapBelow(go.transform, b);
                if (gap > 0.35f) { floating++; worst.Add($"{name} at {go.transform.position:F1} {gap:F1} m up | {Describe(go, b)}"); }
            }
            Line($"loot lying in the world: {items} ({grenades} grenades)");
            foreach (var w in worst) Line("  in the air: " + w);
            Check(grenades > 0, "the map's grenades are out on the map");
            Check(floating == 0, $"no loot hangs in the air ({floating} of {items})");
        }

        // what a floating item is: where it hangs in the scene, its physics, its shape, and what is under it
        private static string Describe(GameObject go, Bounds b)
        {
            var sb = new StringBuilder();
            sb.Append($"'{go.name}' under '{(go.transform.parent != null ? go.transform.parent.name : "-")}'");
            var rb = go.GetComponent<Rigidbody>();
            sb.Append(rb == null ? ", no body" : $", kinematic {rb.isKinematic} gravity {rb.useGravity} asleep {rb.IsSleeping()} v {rb.velocity.magnitude:F2} constraints {rb.constraints}");
            var cols = go.GetComponentsInChildren<Collider>();
            foreach (var c in cols) sb.Append($", {c.GetType().Name} {(c.enabled ? "on" : "off")}{(c.isTrigger ? " trigger" : "")} y {c.bounds.min.y:F2}..{c.bounds.max.y:F2}");
            sb.Append($", model y {b.min.y:F2}..{b.max.y:F2} size {b.size.x:F1}x{b.size.y:F1}x{b.size.z:F1}");
            if (Physics.Raycast(new Vector3(go.transform.position.x, b.min.y - 0.01f, go.transform.position.z), Vector3.down, out RaycastHit h, 80f, ~0, QueryTriggerInteraction.Ignore))
                sb.Append($", below: '{h.collider.name}' {h.distance:F2} m");
            else sb.Append(", below: nothing");
            sb.Append($", synced {System.Linq.Enumerable.Contains(Railbound.BR.BRLootSync.AllItems(), go)}");
            return sb.ToString();
        }

        private static float GapBelow(Transform item, Bounds b)
        {
            // the first solid surface under the item (the nearest hit, not the lowest one: the ray goes on through the terrain)
            float nearest = float.MaxValue, groundY = 0f;
            Vector3 from = new Vector3(b.center.x, b.max.y + 0.2f, b.center.z);
            foreach (var h in Physics.RaycastAll(from, Vector3.down, 80f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (h.collider == null || h.collider.transform.IsChildOf(item)) continue;
                if (h.collider.GetComponentInParent<JUItem>() != null || h.collider.GetComponentInParent<JUHealth>() != null) continue;
                if (h.collider.attachedRigidbody != null && !h.collider.attachedRigidbody.isKinematic) continue;
                if (h.distance < nearest) { nearest = h.distance; groundY = h.point.y; }
            }
            return nearest == float.MaxValue ? 99f : b.min.y - groundY;
        }

        // ------------------------------------------------------------------ sights
        private IEnumerator Sights()
        {
            var inv = pc.Inventory;
            if (inv == null || tps == null) { Check(false, "an inventory and a third-person camera"); yield break; }
            var tried = new HashSet<string>();
            pc.UseDefaultControllerInput = false;
            driving = true;
            foreach (var item in inv.HoldableItensRightHand)
            {
                if (!(item is Weapon w) || w.AimMode == Weapon.WeaponAimMode.None || w.ForceDualWielding || !tried.Add(w.ItemName)) continue;
                w.Unlocked = true; if (w.ItemQuantity <= 0) w.ItemQuantity = 1;
                for (int i = 0; i < 12 && pc.WeaponInUseRightHand != w; i++) { pc.SwitchToItem(w.ItemSwitchID); yield return new WaitForSecondsRealtime(0.4f); }
                aimDown = true;
                float t = 0f;
                while (t < 3f && !tps.ScopeActive) { t += Time.unscaledDeltaTime; yield return null; }
                yield return new WaitForSecondsRealtime(0.8f);
                Line($"{w.ItemName} ({w.AimMode}): in the sights {tps.ScopeActive}, camera {FirstPersonHead.CameraDistance:F2} m from the head, head hidden {FirstPersonHead.Hidden}");
                Check(tps.ScopeActive && FirstPersonHead.Hidden, $"{w.ItemName}: the own head is hidden in the sights");
                Shot("sights_" + w.ItemName.Replace(' ', '_'));
                aimDown = false;
                yield return new WaitForSecondsRealtime(1.2f);
                Check(!FirstPersonHead.Hidden, $"{w.ItemName}: the head is back with the sights down ({FirstPersonHead.CameraDistance:F2} m)");
                if (tried.Count >= 4) break;
            }
            Check(tried.Count > 0, $"weapons with sights tried: {tried.Count}");
            driving = false;
            pc.UseDefaultControllerInput = true;
        }

        // ------------------------------------------------------------------ dual pistols, picked up like a player does
        private IEnumerator Dual()
        {
            var inv = pc.Inventory;
            JUHoldableItem right = null;
            foreach (var it in inv.HoldableItensRightHand) if (it != null && it.ItemName == "P226 Dual") { right = it; break; }
            if (right == null || right.DualItemToWielding == null) { Check(false, "the character has the P226 Dual and its left-hand partner"); yield break; }
            var left = right.DualItemToWielding;
            // as if never carried (the lobby loadout can unlock it), so the pickup itself must unlock both hands
            if (pc.HoldableItemInUseRightHand == right) pc.SwitchToItem(-1);
            right.Unlocked = false; right.ItemQuantity = 0; left.Unlocked = false; left.ItemQuantity = 0;
            yield return new WaitForSecondsRealtime(0.5f);

            Weapon loot = null; float best = float.MaxValue;
            foreach (var w in FindObjectsByType<Weapon>(FindObjectsSortMode.None))
            {
                if (w == null || w.ItemName != "P226 Dual" || !w.gameObject.activeInHierarchy || w.GetComponentInParent<JUInventory>() != null) continue;
                float d = Vector3.Distance(w.transform.position, pc.transform.position);
                if (d < best) { best = d; loot = w; }
            }
            Check(loot != null, $"a P226 Dual lies on the map ({(loot != null ? best.ToString("F0") + " m away" : "none")})");
            if (loot == null) yield break;
            // the loot is brought to the player's feet (where the pickup check looks), so the player and the camera stay put
            Vector3 at = pc.transform.position + pc.transform.TransformVector(inv.CheckerOffset) + Vector3.up * 0.1f;
            var lrb = loot.GetComponent<Rigidbody>();
            loot.transform.position = at;
            if (lrb != null) { lrb.position = at; lrb.velocity = Vector3.zero; }
            float t = 0f;
            while (t < 3f && (inv.ItemToPickUp == null || inv.ItemToPickUp.ItemName != "P226 Dual")) { t += 0.1f; yield return new WaitForSecondsRealtime(0.1f); }
            Check(inv.ItemToPickUp != null && inv.ItemToPickUp.ItemName == "P226 Dual", "the P226 Dual is offered for pickup");
            if (inv.ItemToPickUp == null) yield break;
            JUInventory.PickUpNearbyItem(inv);
            yield return new WaitForSecondsRealtime(0.5f);
            Check(right.Unlocked && left.Unlocked && left.ItemQuantity > 0, $"picking it up unlocks both hands (right {right.Unlocked}, left {left.Unlocked} x{left.ItemQuantity})");
            for (int i = 0; i < 12 && pc.HoldableItemInUseRightHand != right; i++) { pc.SwitchToItem(right.ItemSwitchID); yield return new WaitForSecondsRealtime(0.4f); }
            yield return new WaitForSecondsRealtime(2f);   // the inventory drops a locked item at once: it must still be there
            Check(pc.HoldableItemInUseLeftHand == left && left.gameObject.activeInHierarchy, $"a pistol in each hand after 2 s (left: {(pc.HoldableItemInUseLeftHand != null ? pc.HoldableItemInUseLeftHand.name : "empty")})");

            // weapons up, and a look from the side
            pc.UseDefaultControllerInput = false;
            driving = true; aimDown = false;
            yield return new WaitForSecondsRealtime(1.5f);
            var anim = pc.anim;
            var lh = anim != null ? anim.GetBoneTransform(HumanBodyBones.LeftHand) : null;
            var rh = anim != null ? anim.GetBoneTransform(HumanBodyBones.RightHand) : null;
            float leftGap = lh != null ? Vector3.Distance(lh.position, left.transform.position) : -1f;
            float rightGap = rh != null ? Vector3.Distance(rh.position, right.transform.position) : -1f;
            float handsApart = lh != null && rh != null ? Vector3.Distance(lh.position, rh.position) : -1f;
            Line($"dual up: left IK {pc.LeftHandWeightIK:F2}, right IK {pc.RightHandWeightIK:F2}; hand to its pistol left {leftGap:F2} m right {rightGap:F2} m; hands {handsApart:F2} m apart");
            if (DualAim(pc, right, left, out float ownR, out float ownL, out bool ownSides))
            {
                Line($"own dual: barrels off the forearm by right {ownR:F0} deg, left {ownL:F0} deg; side by side and parallel: {ownSides} ({DualAimDetail(pc, right, left)})");
                Check(ownR < MaxOffArm && ownL < MaxOffArm && ownSides, "both own pistols point along the arms, side by side and parallel");
            }
            Check(leftGap >= 0f && leftGap < 0.25f && rightGap < 0.25f, "each hand holds its own pistol");
            Check(handsApart > 0.15f, "the left hand is not on the right pistol");
            Shot("dual_tps");
            yield return SideShot("dual_side", pc.transform);
            // hold them up for a while, for a second client to look at
            float hold = 0f;
            while (hold < 30f && pc != null && !pc.IsDead) { hold += 0.5f; yield return new WaitForSecondsRealtime(0.5f); }
            driving = false;
            pc.UseDefaultControllerInput = true;
        }

        private IEnumerator SideShot(string name, Transform target)
        {
            var main = Camera.main;
            if (main == null || target == null) yield break;
            var cam = main.transform;
            // every camera driver off, held still for a few frames (no motion blur from the cut)
            var drivers = new List<Behaviour>();
            foreach (var d in FindObjectsByType<JUCameraController>(FindObjectsSortMode.None)) if (d.enabled) { d.enabled = false; drivers.Add(d); }
            // aimed at the hands from in front and above (grass and bushes stand between a low camera and the hands)
            var anim = target.GetComponent<Animator>();
            Transform lh = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.LeftHand) : null;
            Transform rh = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.RightHand) : null;
            for (int i = 0; i < 14; i++)
            {
                Vector3 hands = lh != null && rh != null ? (lh.position + rh.position) * 0.5f : target.position + Vector3.up * 1.3f;   // it may be walking
                if (i < 8) cam.position = hands + target.forward * 1.1f - target.right * 0.35f + Vector3.up * 0.75f;
                else cam.position = hands + target.forward * 0.25f + target.right * 0.2f + Vector3.up * 1.1f;   // from above
                cam.LookAt(hands);
                if (i == 6) Shot(name);
                if (i == 12) Shot(name + "_top");
                yield return null;
            }
            foreach (var d in drivers) if (d != null) d.enabled = true;
        }

        /// <summary>
        /// How a character holds a pair, independent of where its body faces: each pistol's barrel (its shooting point's forward)
        /// against its own forearm (a pistol held the wrong way round points across or up the arm), the two barrels against each
        /// other, and whether the right pistol is to the right of the left one.
        /// </summary>
        private const float MaxOffArm = 65f, MaxBarrelSpread = 60f;
        public static string DualAimDetail(JUCharacterController c, JUHoldableItem right, JUHoldableItem left)
        {
            Transform rs = right is Weapon rw && rw.Shoot_Position != null ? rw.Shoot_Position : right.transform;
            Transform ls = left is Weapon lw && lw.Shoot_Position != null ? lw.Shoot_Position : left.transform;
            return $"barrels {Vector3.Angle(rs.forward, ls.forward):F0} deg apart, right pistol {Vector3.Dot(right.transform.position - left.transform.position, c.transform.right):F2} m to the right of the left one";
        }

        private static bool DualAim(JUCharacterController c, JUHoldableItem right, JUHoldableItem left, out float rightOff, out float leftOff, out bool sides)
        {
            rightOff = leftOff = 180f; sides = false;
            if (c == null || right == null || left == null || c.anim == null || !c.anim.isHuman) return false;
            Transform rh = c.anim.GetBoneTransform(HumanBodyBones.RightHand), ra = c.anim.GetBoneTransform(HumanBodyBones.RightLowerArm);
            Transform lh = c.anim.GetBoneTransform(HumanBodyBones.LeftHand), la = c.anim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            if (rh == null || ra == null || lh == null || la == null) return false;
            Transform rs = right is Weapon rw && rw.Shoot_Position != null ? rw.Shoot_Position : right.transform;
            Transform ls = left is Weapon lw && lw.Shoot_Position != null ? lw.Shoot_Position : left.transform;
            rightOff = Vector3.Angle(rs.forward, rh.position - ra.position);
            leftOff = Vector3.Angle(ls.forward, lh.position - la.position);
            // the two-handed pose turns the barrels in towards each other; a pistol the wrong way round is ~90 degrees off its arm
            sides = Vector3.Dot(right.transform.position - left.transform.position, c.transform.right) > 0f
                    && Vector3.Angle(rs.forward, ls.forward) < MaxBarrelSpread;
            return true;
        }

        private void Update()
        {
            if (!driving || pc == null) return;
            pc.IsAiming = aimDown;
            pc.FiringMode = true;
            pc.FiringModeIK = true;
            pc.CurrentTimeToDisableFireMode = 0f;
            pc.SetMoveInput(0f, 0f);
            if (tps != null && tps.mCamera != null) pc.LookAtPosition = tps.mCamera.transform.position + tps.mCamera.transform.forward * 50f;
        }

        // ------------------------------------------------------------------ the copies of other machines' characters
        private IEnumerator Watch()
        {
            var seen = new Dictionary<JUCharacterController, int>();
            var good = new Dictionary<JUCharacterController, int>();
            var leftSeen = new Dictionary<JUCharacterController, string>();
            var bestAim = new Dictionary<JUCharacterController, (float score, float right, float left, bool sides)>();   // its best-held look
            var gap = new Dictionary<JUCharacterController, float>();   // how much the left pistol sits further from its hand than the right one
            JUCharacterController shotOf = null;
            bool shotTaken = false;
            float t = 0f;
            while (t < 70f)
            {
                foreach (var c in FindObjectsByType<JUCharacterController>(FindObjectsSortMode.None))
                {
                    if (c == null || !c.IsRemotePuppet || c.IsDead || c.Inventory == null) continue;
                    var r = c.Inventory.HoldableItemInUseInRightHand;
                    if (r == null || r.ItemName != "P226 Dual") continue;
                    var l = c.Inventory.HoldableItemInUseInLeftHand;
                    seen[c] = (seen.TryGetValue(c, out int n) ? n : 0) + 1;
                    if (l != null && l == r.DualItemToWielding && l.gameObject.activeInHierarchy)
                    {
                        good[c] = (good.TryGetValue(c, out int g) ? g : 0) + 1;
                        if (DualAim(c, r, l, out float ro, out float lo, out bool sd))
                        {
                            float score = Mathf.Max(ro, lo) + (sd ? 0f : 1000f);
                            if (!bestAim.TryGetValue(c, out var prev) || score < prev.score) bestAim[c] = (score, ro, lo, sd);
                        }
                        var lh = c.anim != null ? c.anim.GetBoneTransform(HumanBodyBones.LeftHand) : null;
                        var rh = c.anim != null ? c.anim.GetBoneTransform(HumanBodyBones.RightHand) : null;
                        if (lh != null && rh != null)
                        {
                            float dl = Vector3.Distance(lh.position, l.transform.position), dr = Vector3.Distance(rh.position, r.transform.position);
                            gap[c] = Mathf.Max(gap.TryGetValue(c, out float old) ? old : 0f, Mathf.Abs(dl - dr));
                        }
                    }
                    else leftSeen[c] = l == null ? "empty" : $"{l.name} (active {l.gameObject.activeInHierarchy}, unlocked {l.Unlocked}, partner {l == r.DualItemToWielding})";
                    // the picture is taken when one has its pistols up (or of anyone holding them, late on)
                    bool up = c.FiringMode && DualAim(c, r, l, out float ur, out float ul, out bool us) && ur < MaxOffArm && ul < MaxOffArm && us;
                    if (shotOf == null && !shotTaken && t > 3f && (up || t > 45f)) shotOf = c;
                }
                if (shotOf != null) { yield return SideShot("remote_dual", shotOf.transform); Line($"screenshot remote_dual of {shotOf.name}"); shotOf = null; shotTaken = true; t += 1f; }
                t += 0.5f; yield return new WaitForSecondsRealtime(0.5f);
            }
            int holders = seen.Count, ok = 0;
            float worstGap = 0f;
            int aimOk = 0;
            foreach (var kv in seen)
            {
                int g = good.TryGetValue(kv.Key, out int x) ? x : 0;
                Line($"{kv.Key.name}: held the P226 Dual in {kv.Value} looks, the left pistol too in {g}" + (leftSeen.TryGetValue(kv.Key, out string ls) ? "; left hand otherwise: " + ls : ""));
                if (g >= kv.Value - 1) ok++;   // one look may fall between the switch and the left hand's item
                if (bestAim.TryGetValue(kv.Key, out var aim))
                {
                    Line($"  {kv.Key.name}: best look: barrels off the forearm by right {aim.right:F0} deg, left {aim.left:F0} deg; side by side and parallel: {aim.sides}");
                    if (aim.right < MaxOffArm && aim.left < MaxOffArm && aim.sides) aimOk++;
                }
                if (gap.TryGetValue(kv.Key, out float d)) { Line($"  {kv.Key.name}: the left pistol sits {d:F2} m further from its hand than the right one does"); worstGap = Mathf.Max(worstGap, d); }
            }
            Check(holders > 0, $"another character held the P226 Dual ({holders})");
            Check(ok == holders, $"each of them had the left pistol in the left hand ({ok} of {holders})");
            Check(aimOk == holders, $"each of them held both pistols along the arms, side by side and parallel ({aimOk} of {holders})");
            if (gap.Count > 0) Check(worstGap < 0.12f, $"the left pistol sits in the left hand as the right one does in the right (worst difference {worstGap:F2} m)");
        }
    }
}
