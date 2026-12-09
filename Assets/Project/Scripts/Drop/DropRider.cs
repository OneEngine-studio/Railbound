using System.Collections.Generic;
using JUTPS;
using JUTPS.JUInputSystem;
using Railbound.BR;
using Unity.Netcode;
using UnityEngine;

namespace Railbound.Drop
{
    /// <summary>
    /// One character's part in the drop. Added to every character by the <see cref="DropDirector"/>, on every machine.
    ///
    /// The machine that controls the character (its owner for a player, the server for a bot, the game itself offline) flies it:
    /// boards the plane when the battle starts, jumps (the player's jump key, a bot's chosen moment, or automatically as the plane
    /// leaves the map), falls, opens the parachute (by hand, or at <see cref="DropTuning.AutoDeployHeight"/> m) and lands. Its phase is
    /// replicated (<see cref="Phase"/>); position and rotation travel with the character's network transform as always.
    ///
    /// Every machine with a screen shows it: hidden aboard, the pack on the back, the canopy above, the falling pose, the hands on the
    /// risers, the sounds. While the drop has the character, JU's own locomotion, physics, fall damage and weapons are off, as in a
    /// vehicle seat (<see cref="Railbound.Vehicles.VehicleOccupant"/>), and come back on landing.
    /// </summary>
    [DefaultExecutionOrder(110)]   // after JU's controller and the network transform
    [DisallowMultipleComponent]
    public class DropRider : MonoBehaviour
    {
        public static readonly List<DropRider> All = new List<DropRider>();
        /// <summary>The local player's rider (null on a server).</summary>
        public static DropRider Local { get; private set; }

        // test aid hooks (DropTestAid): pressed this frame / held
        public static bool TestJump, TestDeploy;
        public static Vector2? TestMove;

        private JUCharacterController cc;
        private Rigidbody rb;
        private Animator anim;
        private JUHealth health;
        private JUNetworkPlayer netPlayer;
        private BRNetBot netBot;
        private BRParticipant participant;
        private Unity.Netcode.Components.NetworkTransform netTransform;

        private DropPhase localPhase;
        private DropPhase shownPhase;
        private uint routeId;                 // the route this character boarded (one drop per route)
        private Vector3 velocity;
        private float yaw, roll, pitch;
        private double boardedAt, jumpedAt, chuteAt, landedAt;
        private Vector3 groundSpot;           // where it stood before boarding: a bot's landing target, everyone's last resort
        private double botJumpAt;
        private float botChuteHeight;
        private bool physicsTaken, autoEjected, chuteAuto;
        private int itemBefore = -1;
        private Behaviour fallDamage;
        private readonly List<Behaviour> heldBrains = new List<Behaviour>();
        private static readonly string[] BotBrainTypes = { "PatrolAI", "JUCharacterRLAgent", "DecisionRequester" };

        // ---- what tests and the HUD read
        public float HeightAboveGround { get; private set; }
        public Vector3 Velocity => velocity;
        public double JumpedAt => jumpedAt;
        public double ChuteAt => chuteAt;
        public double LandedAt => landedAt;
        public float ChuteOpenedHeight { get; private set; }
        public bool ChuteWasAuto => chuteAuto;
        public bool WasAutoEjected => autoEjected;
        public string LastNote { get; private set; } = "";
        public bool IsBot => participant != null && participant.IsBot;
        public bool IsLocalPlayer => Railbound.Vehicles.VehicleOccupant.IsLocalCharacter(gameObject);

        public static bool IsAboard(GameObject go)
        {
            var r = go != null ? go.GetComponentInParent<DropRider>() : null;
            return r != null && r.Phase == DropPhase.Aboard;
        }

        /// <summary>The character is in the plane or in the air on its way down (ground guards and the like leave it alone).</summary>
        public static bool IsDropping(GameObject go)
        {
            var r = go != null ? go.GetComponent<DropRider>() : null;
            return r != null && r.Dropping;
        }

        public bool InAir => Phase == DropPhase.Freefall || Phase == DropPhase.Parachute;
        public bool Dropping => Phase == DropPhase.Aboard || InAir;

        // ------------------------------------------------------------------ phase (replicated)
        public DropPhase Phase
        {
            get
            {
                if (netPlayer != null && netPlayer.IsSpawned) return (DropPhase)netPlayer.DropPhaseValue;
                if (netBot != null && netBot.IsSpawned) return (DropPhase)netBot.DropPhaseValue;
                return localPhase;
            }
        }

        private void SetPhase(DropPhase p)
        {
            localPhase = p;
            if (netPlayer != null && netPlayer.IsSpawned && netPlayer.IsOwner) netPlayer.DropPhaseValue = (byte)p;
            else if (netBot != null && netBot.IsSpawned && NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer) netBot.DropPhaseValue = (byte)p;
        }

        /// <summary>This machine flies the character.</summary>
        public bool IsAuthority
        {
            get
            {
                if (netPlayer != null && netPlayer.IsSpawned) return netPlayer.IsOwner;
                if (netBot != null && netBot.IsSpawned) return NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer;
                var nm = NetworkManager.Singleton;
                if (nm != null && nm.IsListening)
                {
                    var no = GetComponent<NetworkObject>();
                    if (no != null && no.IsSpawned) return nm.IsServer && IsBot;   // a server-owned character that is a bot
                    return false;
                }
                return IsBot || (JUGameManager.PlayerController != null && JUGameManager.PlayerController == cc);
            }
        }

        private void Awake()
        {
            cc = GetComponent<JUCharacterController>();
            rb = GetComponent<Rigidbody>();
            anim = GetComponent<Animator>();
            health = GetComponent<JUHealth>();
            netPlayer = GetComponent<JUNetworkPlayer>();
            netBot = GetComponent<BRNetBot>();
            participant = GetComponent<BRParticipant>();
            netTransform = GetComponent<Unity.Netcode.Components.NetworkTransform>();
            foreach (var b in GetComponents<Behaviour>()) if (b != null && b.GetType().Name == "FallDamage") fallDamage = b;
        }

        private void OnEnable() { All.Add(this); }

        private void OnDisable()
        {
            All.Remove(this);
            if (Local == this) Local = null;
            if (physicsTaken) GiveBack(false);
            DestroyVisuals(true);
            DropCamera.Release(this);
        }

        // ================================================================== authority: flying
        private void Update()
        {
            if (participant == null) participant = GetComponent<BRParticipant>();
            if (IsLocalPlayer) Local = this; else if (Local == this) Local = null;

            if (IsAuthority)
            {
                try { Fly(Time.deltaTime); }
                catch (System.Exception e) { Fail("an error while flying: " + e.Message); Debug.LogException(e); }
            }
            ShowPhase();
            AnimateBody();
            if (remoteDamageBackAt > 0f && Time.time >= remoteDamageBackAt && !remoteTaken)
            {
                remoteDamageBackAt = -1f;
                if (fallDamage != null) fallDamage.enabled = true;
            }
        }

        private void LateUpdate()
        {
            if (IsAuthority && physicsTaken) Pin();
            PlaceAttachments();
            ShowOwnBody(!(IsLocalPlayer && DropCamera.FirstPerson));
        }

        // First-person drop: the camera sits in the head, so looking down showed the inside of the own body and the pack straps.
        // While it lasts, the local player's body and pack only cast shadows; every other screen still sees them.
        private readonly List<(Renderer r, UnityEngine.Rendering.ShadowCastingMode mode)> fpHidden = new List<(Renderer, UnityEngine.Rendering.ShadowCastingMode)>();
        private bool fpBodyHidden;
        /// <summary>Test aid: the local player's body is drawn as shadow only right now.</summary>
        public static bool OwnBodyHidden;
        private void ShowOwnBody(bool show)
        {
            if (show == !fpBodyHidden) return;
            fpBodyHidden = !show;
            OwnBodyHidden = fpBodyHidden;
            if (!show)
            {
                fpHidden.Clear();
                var all = new List<Renderer>(GetComponentsInChildren<Renderer>(true));
                if (pack != null) all.AddRange(pack.GetComponentsInChildren<Renderer>(true));
                foreach (var r in all)
                {
                    if (r == null || r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
                    fpHidden.Add((r, r.shadowCastingMode));
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
                }
            }
            else
            {
                foreach (var (r, mode) in fpHidden) if (r != null) r.shadowCastingMode = mode;
                fpHidden.Clear();
            }
        }

        private void Fly(float dt)
        {
            var dir = DropDirector.Instance;
            var coord = BRMatchCoordinator.Instance;
            if (dir == null || coord == null || dt <= 0f) return;
            DropRouteData r = dir.Route;
            double now = DropDirector.Now;
            bool dead = health != null && health.IsDead;
            DropPhase p = Phase;

            if (dead && Dropping) { Abort("died"); return; }

            switch (p)
            {
                case DropPhase.None:
                case DropPhase.Landed:
                    // board a new route once: the battle has started, the plane has not left yet, alive, not in a vehicle
                    if (r.IsValid && r.Id != routeId && r.Boardable(now) && coord.State >= BRMatchState.ActiveBattle && !dead
                        && !InVehicle())
                        Board(r, now);
                    else if (p == DropPhase.Landed && now - landedAt > 2.5 && fallDamage != null && !fallDamage.enabled && !physicsTaken)
                        fallDamage.enabled = true;
                    break;

                case DropPhase.Aboard:
                    if (!r.IsValid || r.Id != routeId) { Abort("the route was withdrawn"); return; }
                    HoldBrains();
                    float t = r.Elapsed(now);
                    bool open = r.DoorsAreOpen(now);
                    bool wantJump = IsBot ? now >= botJumpAt : (JumpPressed() && open);
                    if ((open && wantJump) || t >= r.DoorsClose)
                    {
                        autoEjected = t >= r.DoorsClose && !wantJump;
                        Jump(r, now);
                    }
                    break;

                case DropPhase.Freefall:
                    HoldBrains();
                    Freefall(r, now, dt);
                    break;

                case DropPhase.Parachute:
                    HoldBrains();
                    Chute(r, now, dt);
                    break;
            }
        }

        // ------------------------------------------------------------------ boarding
        private void Board(DropRouteData r, double now)
        {
            routeId = r.Id;
            boardedAt = now;
            jumpedAt = chuteAt = landedAt = 0;
            autoEjected = chuteAuto = false;
            ChuteOpenedHeight = 0f;
            groundSpot = transform.position;
            yaw = Mathf.Atan2(r.Dir.x, r.Dir.z) * Mathf.Rad2Deg;
            TakePhysics();
            if (IsBot) PlanBotJump(r);
            SetPhase(DropPhase.Aboard);
            Teleport(CabinPoint(r, now), Quaternion.Euler(0f, yaw, 0f));
            LastNote = "boarded";
            if (IsBot) Debug.Log($"[Drop] Bot {name} boards; jumps at {botJumpAt - r.Depart:F1} s toward {groundSpot:F0}.");
            else Debug.Log($"[Drop] {name} boards the plane ({r}).");
        }

        private bool InVehicle()
        {
            var occ = GetComponent<Railbound.Vehicles.VehicleOccupant>();
            return occ != null && occ.Vehicle != null;
        }

        private static Vector3 CabinPoint(DropRouteData r, double now) => r.PlaneAt(now) - r.Dir * 6f - Vector3.up * 2.5f;
        private static Vector3 ExitPoint(DropRouteData r, double now) => r.PlaneAt(now) - r.Dir * 32f - Vector3.up * 6f;

        // a bot jumps when the plane is closest to its landing spot, give or take two seconds
        private void PlanBotJump(DropRouteData r)
        {
            Vector3 flat = groundSpot - new Vector3(r.Start.x, groundSpot.y, r.Start.z);
            float along = Vector3.Dot(flat, r.Dir) / r.Speed;
            float jitter = Random.Range(-2f, 2f);
            float open = r.DoorsOpen + 0.4f + Random.Range(0f, 1.2f);
            float t = Mathf.Clamp(along + jitter, open, r.DoorsClose - 0.6f);
            botJumpAt = r.Depart + t;
            Vector3 at = r.Start + r.Dir * r.Speed * t;
            float lateral = Vector3.Distance(new Vector3(at.x, 0f, at.z), new Vector3(groundSpot.x, 0f, groundSpot.z));
            // farther from the route: open earlier for a longer glide
            botChuteHeight = Mathf.Clamp(DropTuning.AutoDeployHeight + Mathf.Max(0f, lateral - 120f) * 0.6f, DropTuning.AutoDeployHeight, 220f);
        }

        // ------------------------------------------------------------------ jump
        private void Jump(DropRouteData r, double now)
        {
            jumpedAt = now;
            velocity = r.Dir * (r.Speed * 0.45f) + Vector3.down * 3f;
            yaw = Mathf.Atan2(r.Dir.x, r.Dir.z) * Mathf.Rad2Deg;
            pitch = 50f;
            Teleport(ExitPoint(r, now), Quaternion.Euler(pitch, yaw, 0f));
            SetPhase(DropPhase.Freefall);
            LastNote = autoEjected ? "dropped at the map edge" : "jumped";
            Debug.Log($"[Drop] {name} {(autoEjected ? "is dropped at the map edge" : "jumps")} at {r.Elapsed(now):F1} s, {transform.position:F0}.");
        }

        // ------------------------------------------------------------------ freefall
        private void Freefall(DropRouteData r, double now, float dt)
        {
            Vector2 input = MoveInput();
            float targetYaw = SteerYaw(r, out float lateralNeed);
            yaw = Mathf.MoveTowardsAngle(yaw, targetYaw, (IsBot ? 120f : 220f) * dt);

            float y = input.y;
            float fall = y >= 0f ? Mathf.Lerp(DropTuning.FallNeutral, DropTuning.FallDive, y) : Mathf.Lerp(DropTuning.FallNeutral, DropTuning.FallBrake, -y);
            float fwd = y >= 0f ? Mathf.Lerp(DropTuning.ForwardNeutral, DropTuning.ForwardDive, y) : Mathf.Lerp(DropTuning.ForwardNeutral, DropTuning.ForwardBrake, -y);
            if (IsBot) fwd = Mathf.Clamp(lateralNeed, 0f, 30f);
            Quaternion heading = Quaternion.Euler(0f, yaw, 0f);
            Vector3 want = heading * new Vector3(input.x * DropTuning.Strafe, 0f, fwd) + Vector3.down * fall;
            want = KeepInside(r, want);
            velocity = Vector3.MoveTowards(velocity, want, DropTuning.AirAccel * dt);

            float targetPitch = 70f + 18f * Mathf.Max(0f, y) - 25f * Mathf.Max(0f, -y);   // belly to the ground; head down in a dive
            pitch = Mathf.MoveTowards(pitch, targetPitch, 90f * dt);
            roll = Mathf.MoveTowards(roll, -input.x * 20f, 80f * dt);

            Vector3 pos = transform.position;
            if (Sweep(pos, velocity * dt, out RaycastHit hit))
            {
                if (hit.normal.y > 0.55f && Phase == DropPhase.Freefall && HeightAboveGround < 3f) { Land(hit.point, "touched down in freefall"); return; }
                // a cliff, a tree or a wall: slide along it and open the parachute
                velocity = Vector3.ProjectOnPlane(velocity, hit.normal);
                DeployChute(now, true, "an obstacle ahead");
                return;
            }
            pos += velocity * dt;
            transform.SetPositionAndRotation(pos, Quaternion.Euler(pitch, yaw, roll));

            HeightAboveGround = GroundBelow(pos, out _);
            float freefor = (float)(now - jumpedAt);
            bool manual = !IsBot && freefor >= DropTuning.MinFreefallBeforeChute && DeployPressed();
            float autoAt = (IsBot ? botChuteHeight : DropTuning.AutoDeployHeight) + Mathf.Max(0f, -velocity.y - DropTuning.FallNeutral) * 1.5f;
            if (manual) DeployChute(now, false, "by hand");
            else if (HeightAboveGround <= autoAt) DeployChute(now, true, "at " + autoAt.ToString("F0") + " m");
            else if (freefor > DropTuning.StuckSeconds) Fail("still falling after " + DropTuning.StuckSeconds + " s");
        }

        private void DeployChute(double now, bool auto, string why)
        {
            if (Phase != DropPhase.Freefall) return;
            chuteAt = now;
            chuteAuto = auto;
            ChuteOpenedHeight = HeightAboveGround;
            SetPhase(DropPhase.Parachute);
            LastNote = "parachute " + why;
            Debug.Log($"[Drop] {name} opens the parachute {why}, {HeightAboveGround:F0} m above the ground.");
        }

        // ------------------------------------------------------------------ parachute
        private void Chute(DropRouteData r, double now, float dt)
        {
            Vector2 input = MoveInput();
            float targetYaw = SteerYaw(r, out float lateralNeed);
            float before = yaw;
            float rate = DropTuning.ChuteTurnRate * (1f + Mathf.Abs(input.x));
            yaw = Mathf.MoveTowardsAngle(yaw, targetYaw + input.x * 45f, rate * dt);
            float turn = Mathf.DeltaAngle(before, yaw) / Mathf.Max(dt, 1e-4f);

            float y = input.y;
            float fall = y >= 0f ? Mathf.Lerp(DropTuning.ChuteFall, DropTuning.ChuteFallForward, y) : Mathf.Lerp(DropTuning.ChuteFall, DropTuning.ChuteFallFlare, -y);
            float fwd = y >= 0f ? Mathf.Lerp(DropTuning.ChuteForward, DropTuning.ChuteForwardPull, y) : Mathf.Lerp(DropTuning.ChuteForward, DropTuning.ChuteForwardFlare, -y);
            if (IsBot)
            {
                fwd = Mathf.Clamp(lateralNeed, 0f, 16f);
                if (HeightAboveGround < 25f && lateralNeed < 3f) fwd = lateralNeed;
            }
            Vector3 want = Quaternion.Euler(0f, yaw, 0f) * new Vector3(0f, 0f, fwd) + Vector3.down * fall;
            want = KeepInside(r, want);
            velocity = Vector3.MoveTowards(velocity, want, DropTuning.ChuteDecel * dt);

            pitch = Mathf.MoveTowards(pitch, 0f, 160f * dt);
            roll = Mathf.Lerp(roll, Mathf.Clamp(-turn / DropTuning.ChuteTurnRate * 15f, -18f, 18f), 4f * dt);

            Vector3 pos = transform.position;
            if (Sweep(pos, velocity * dt, out RaycastHit hit))
            {
                if (hit.normal.y > 0.55f) { Land(hit.point, "landed on a slope or roof"); return; }
                velocity = Vector3.ProjectOnPlane(velocity, hit.normal);
            }
            pos += velocity * dt;
            HeightAboveGround = GroundBelow(pos, out Vector3 ground);
            if (HeightAboveGround <= DropTuning.LandHeight) { Land(ground, "landed"); return; }
            transform.SetPositionAndRotation(pos, Quaternion.Euler(pitch, yaw, roll));
            if (now - jumpedAt > DropTuning.StuckSeconds) Fail("still in the air after " + DropTuning.StuckSeconds + " s");
        }

        // ------------------------------------------------------------------ landing
        private void Land(Vector3 at, string how)
        {
            landedAt = DropDirector.Now;
            Quaternion upright = Quaternion.Euler(0f, yaw, 0f);
            Teleport(at + Vector3.up * 0.02f, upright);
            GiveBack(true);
            velocity = Vector3.zero;
            pitch = roll = 0f;
            HeightAboveGround = 0f;
            SetPhase(DropPhase.Landed);
            LastNote = how;
            var r = DropDirector.Instance != null ? DropDirector.Instance.Route : default;
            float fromCenter = r.IsValid ? Vector2.Distance(new Vector2(at.x, at.z), new Vector2(r.MapCenter.x, r.MapCenter.z)) : -1f;
            Debug.Log($"[Drop] {name} {how} at {at:F1} ({fromCenter:F0} m from the map centre), {(float)(landedAt - jumpedAt):F1} s after jumping.");
        }

        /// <summary>Out of the drop at once: the stuck, error and death cases. Alive: placed on the ground below (or where it stood).</summary>
        private void Abort(string why)
        {
            bool dead = health != null && health.IsDead;
            LastNote = "abort: " + why;
            Debug.LogWarning($"[Drop] {name}: {why} ({Phase}); out of the drop.");
            if (dead)
            {
                GiveBack(false);
                if (rb != null) { rb.isKinematic = false; rb.useGravity = true; }
                landedAt = DropDirector.Now;
                SetPhase(DropPhase.Landed);
                return;
            }
            Vector3 at = transform.position;
            if (Phase == DropPhase.Aboard || !(GroundBelow(at, out Vector3 g) < 2000f)) g = groundSpot;
            Land(g, "placed on the ground (" + why + ")");
        }

        private void Fail(string why) => Abort(why);

        // ------------------------------------------------------------------ JU on / off
        private void TakePhysics()
        {
            if (physicsTaken) return;
            physicsTaken = true;
            if (rb != null)
            {
                if (!rb.isKinematic) { rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
                rb.isKinematic = true;
                rb.useGravity = false;
            }
            if (cc != null)
            {
                if (IsLocalPlayer || !IsBot)
                {
                    itemBefore = cc.Inventory != null ? cc.Inventory.CurrentRightHandItemID : -1;
                    if (cc.IsItemEquiped) cc.SwitchToItem(-1);
                }
                cc.DisableLocomotion();
                cc.IsJumping = false; cc.IsRunning = false; cc.IsCrouched = false;
                cc.DisablePhysicalDamage();
            }
            if (fallDamage != null) fallDamage.enabled = false;
        }

        private void GiveBack(bool alive)
        {
            if (!physicsTaken) return;
            physicsTaken = false;
            bool remotePuppet = cc != null && cc.IsRemotePuppet;
            if (rb != null && !remotePuppet)
            {
                rb.isKinematic = false;
                rb.useGravity = true;
                rb.velocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }
            if (cc != null && alive)
            {
                cc.DisableAllMove = false;
                cc.enableMove();
                cc.EnableMove();
                cc.CanRotate = true;
                cc.IsGrounded = true;
                cc.IsJumping = false;
                cc.DisablePhysicalDamageForSeconds(3f);
                cc.EnablePhysicalDamage();
                cc.DisablePhysicalDamageForSeconds(3f);
                if (itemBefore >= 0) cc.SwitchToItem(itemBefore);
                if (anim != null) anim.SetBool(cc.AnimatorParameters.Grounded, true);
            }
            itemBefore = -1;
            ReleaseBrains();
        }

        // a bot's AI stays asleep until it is on the ground (the coordinator wakes all of them when the battle starts)
        private void HoldBrains()
        {
            if (!IsBot) return;
            foreach (var b in GetComponents<Behaviour>())
            {
                if (b == null || !b.enabled) continue;
                if (System.Array.IndexOf(BotBrainTypes, b.GetType().Name) < 0) continue;
                b.enabled = false;
                if (!heldBrains.Contains(b)) heldBrains.Add(b);
            }
        }

        private void ReleaseBrains()
        {
            var coord = BRMatchCoordinator.Instance;
            bool matchHolds = coord == null || coord.State < BRMatchState.ActiveBattle;
            foreach (var b in heldBrains) if (b != null && !matchHolds) b.enabled = true;
            heldBrains.Clear();
        }

        // ------------------------------------------------------------------ helpers (authority)
        private void Pin()
        {
            var dir = DropDirector.Instance;
            DropPhase p = Phase;
            if (p == DropPhase.Aboard && dir != null && dir.Route.IsValid)
                transform.SetPositionAndRotation(CabinPoint(dir.Route, DropDirector.Now), Quaternion.Euler(0f, yaw, 0f));
            else if (p == DropPhase.Freefall || p == DropPhase.Parachute)
                transform.rotation = Quaternion.Euler(pitch, yaw, roll);   // JU straightens the body up every frame
            if (rb != null && rb.isKinematic) { rb.position = transform.position; rb.rotation = transform.rotation; }
            if (cc != null)
            {
                cc.IsGrounded = false;
                if (cc.IsItemEquiped && !IsBot) cc.SwitchToItem(-1);   // a loadout arriving mid-air: away again
            }
        }

        private void Teleport(Vector3 position, Quaternion rotation)
        {
            if (netTransform != null && netTransform.IsSpawned && netTransform.CanCommitToTransform) netTransform.Teleport(position, rotation, transform.localScale);
            else transform.SetPositionAndRotation(position, rotation);
            if (rb != null) { rb.position = position; rb.rotation = rotation; }
        }

        private float SteerYaw(DropRouteData r, out float lateralNeed)
        {
            lateralNeed = 0f;
            if (IsBot)
            {
                Vector3 to = groundSpot - transform.position; to.y = 0f;
                float dist = to.magnitude;
                float timeLeft = Phase == DropPhase.Freefall
                    ? Mathf.Max(0.5f, (HeightAboveGround - botChuteHeight) / DropTuning.FallNeutral + botChuteHeight / DropTuning.ChuteFall)
                    : Mathf.Max(0.5f, HeightAboveGround / DropTuning.ChuteFall);
                lateralNeed = dist / timeLeft;
                return dist > 0.5f ? Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg : yaw;
            }
            if (IsLocalPlayer && TestMove == null) return DropCamera.Yaw(yaw);
            return yaw;
        }

        // the drop ends inside the storm's starting circle: steering out past the margin is cancelled
        private Vector3 KeepInside(DropRouteData r, Vector3 want)
        {
            if (!r.IsValid) return want;
            Vector3 off = transform.position - r.MapCenter; off.y = 0f;
            float limit = r.MapRadius - DropTuning.BoundaryMargin;
            if (off.magnitude < limit) return want;
            Vector3 outward = off.normalized;
            float o = Vector3.Dot(new Vector3(want.x, 0f, want.z), outward);
            if (o > 0f) want -= outward * (o + 4f);   // and a gentle push back in
            return want;
        }

        private Vector2 MoveInput()
        {
            if (IsBot || !IsLocalPlayer) return Vector2.zero;
            if (TestMove.HasValue) return TestMove.Value;
            if (!InputAllowed) return Vector2.zero;
            return new Vector2(Mathf.Clamp(JUInput.GetAxis(JUInput.Axis.MoveHorizontal), -1f, 1f), Mathf.Clamp(JUInput.GetAxis(JUInput.Axis.MoveVertical), -1f, 1f));
        }

        private static bool InputAllowed => !JUPauseGame.IsPaused && !Railbound.UI.Map1MiniMapController.FullMapOpen && Cursor.lockState == CursorLockMode.Locked;

        private bool JumpPressed()
        {
            if (!IsLocalPlayer) return false;
            if (TestJump) { TestJump = false; return true; }
            if (!InputAllowed) return false;
            var kb = UnityEngine.InputSystem.Keyboard.current;
            return JUInput.GetButtonDown(JUInput.Buttons.JumpButton) || (kb != null && kb.spaceKey.wasPressedThisFrame);
        }

        private bool DeployPressed()
        {
            if (!IsLocalPlayer) return false;
            if (TestDeploy) { TestDeploy = false; return true; }
            return JumpPressed();
        }

        private readonly RaycastHit[] hits = new RaycastHit[16];

        /// <summary>Metres from the feet to the ground (or a roof) below; the terrain height when no collider is found.</summary>
        public float GroundBelow(Vector3 feet, out Vector3 point)
        {
            Vector3 from = feet + Vector3.up * 1.0f;
            int n = Physics.RaycastNonAlloc(from, Vector3.down, hits, 3000f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue; point = feet;
            for (int i = 0; i < n; i++)
            {
                var h = hits[i];
                if (h.collider == null || Ignore(h.collider)) continue;
                if (h.distance < best) { best = h.distance; point = h.point; }
            }
            if (best < float.MaxValue) return Mathf.Max(0f, best - 1.0f);
            if (DropDirector.TerrainHeight(feet, out float th)) { point = new Vector3(feet.x, th, feet.z); return Mathf.Max(0f, feet.y - th); }
            point = new Vector3(feet.x, groundSpot.y, feet.z);
            return Mathf.Max(0f, feet.y - groundSpot.y);
        }

        private bool Sweep(Vector3 feet, Vector3 move, out RaycastHit hit)
        {
            hit = default;
            float d = move.magnitude;
            if (d < 1e-4f) return false;
            int n = Physics.SphereCastNonAlloc(feet + Vector3.up * 0.9f, 0.4f, move / d, hits, d + 0.05f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                var h = hits[i];
                if (h.collider == null || Ignore(h.collider) || h.distance <= 0f) continue;
                if (h.distance < best) { best = h.distance; hit = h; }
            }
            return best < float.MaxValue;
        }

        // its own body, other characters, and the canopies
        private bool Ignore(Collider c)
        {
            if (c.transform.IsChildOf(transform)) return true;
            if (c.GetComponentInParent<JUCharacterController>() != null) return true;
            if (c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic && c.attachedRigidbody.mass < 50f) return true;   // loose props
            return false;
        }

        // ================================================================== every screen: showing it
        private GameObject pack, canopy;
        /// <summary>Test aid: this screen shows the canopy over this character.</summary>
        public bool CanopyShown => canopy != null;
        private float canopyOpen;
        private Renderer[] hiddenRenderers = new Renderer[0];
        private float nextHide;
        private AudioSource wind, flutter;
        private static GameObject packPrefab, chutePrefab;
        private static Material ownCanopy;
        private static bool warnedMissing;

        private void ShowPhase()
        {
            DropPhase p = Phase;
            if (p != shownPhase)
            {
                var was = shownPhase;
                shownPhase = p;
                OnPhaseShown(was, p);
            }
            if (p == DropPhase.Aboard && Time.unscaledTime >= nextHide) { nextHide = Time.unscaledTime + 0.5f; Hide(true); }
            UpdateAudio(p);
        }

        private void OnPhaseShown(DropPhase was, DropPhase now)
        {
            bool screen = !DropDirector.Headless;
            if (!IsAuthority && (now == DropPhase.Aboard || now == DropPhase.Freefall || now == DropPhase.Parachute)) TakeRemote();
            if (!IsAuthority && (now == DropPhase.Landed || now == DropPhase.None)) GiveRemote();
            Hide(now == DropPhase.Aboard);
            if (!screen) return;

            bool local = IsLocalPlayer;
            if (now == DropPhase.Aboard || now == DropPhase.Freefall || now == DropPhase.Parachute) EnsurePack();
            if (now == DropPhase.Freefall && was == DropPhase.Aboard && local) Railbound.Audio.GameSfx.Play2D("drop_jump", 0.8f);
            if (now == DropPhase.Parachute)
            {
                EnsureCanopy(local);
                if (local) Railbound.Audio.GameSfx.Play2D("chute_open", 0.9f);
                else Railbound.Audio.GameSfx.PlayAt("chute_open", transform.position + Vector3.up * 4f, 0.8f, 140f);
                if (local) Railbound.Feel.CameraFeel.Kick(1.2f);
            }
            if (now == DropPhase.Landed || now == DropPhase.None)
            {
                CollapseCanopy();
                if (pack != null) { Destroy(pack); pack = null; }
                if (now == DropPhase.Landed && was == DropPhase.Parachute)
                {
                    var land = Resources.Load<AudioClip>("Audio/Movement/Player_Land");
                    if (land != null && local) Railbound.Audio.GameSfx.PlayClip2D(land, 0.8f);
                }
            }
            if (local) DropCamera.Follow(this, now);
        }

        // a remote copy (puppet) has no physics of its own; it just must not fall or collide while its owner flies it
        // and no fall or collision damage either: the server's copy of a player is the one whose health counts
        private bool remoteTaken, remoteKinematicWas, remoteGravityWas;
        private float remoteDamageBackAt = -1f;
        private void TakeRemote()
        {
            if (remoteTaken) return;
            remoteTaken = true;
            remoteDamageBackAt = -1f;
            if (rb != null)
            {
                remoteKinematicWas = rb.isKinematic; remoteGravityWas = rb.useGravity;
                rb.isKinematic = true; rb.useGravity = false;
            }
            if (fallDamage != null) fallDamage.enabled = false;
            if (cc != null) cc.DisablePhysicalDamage();
        }
        private void GiveRemote()
        {
            if (!remoteTaken) return;
            remoteTaken = false;
            if (rb != null) { rb.isKinematic = remoteKinematicWas; rb.useGravity = remoteGravityWas; }
            if (cc != null) { cc.EnablePhysicalDamage(); cc.DisablePhysicalDamageForSeconds(3f); }
            remoteDamageBackAt = Time.time + 2.5f;   // the landing itself must not count as a fall
        }

        private void Hide(bool hidden)
        {
            if (hidden)
            {
                hiddenRenderers = GetComponentsInChildren<Renderer>(true);
                foreach (var r in hiddenRenderers) if (r != null) r.forceRenderingOff = true;
                if (pack != null) foreach (var r in pack.GetComponentsInChildren<Renderer>(true)) r.forceRenderingOff = true;
            }
            else
            {
                foreach (var r in GetComponentsInChildren<Renderer>(true)) if (r != null) r.forceRenderingOff = false;
                if (pack != null) foreach (var r in pack.GetComponentsInChildren<Renderer>(true)) r.forceRenderingOff = false;
                hiddenRenderers = new Renderer[0];
            }
        }

        private void EnsurePack()
        {
            if (pack != null) return;
            if (packPrefab == null) packPrefab = Resources.Load<GameObject>("Drop/ParachutePack");
            if (packPrefab == null) { WarnMissing("Drop/ParachutePack"); return; }
            pack = Instantiate(packPrefab);
            pack.name = "[Drop] Pack " + name;
            foreach (var c in pack.GetComponentsInChildren<Collider>(true)) Destroy(c);
        }

        private void EnsureCanopy(bool own)
        {
            if (canopy != null) Destroy(canopy);
            if (chutePrefab == null) chutePrefab = Resources.Load<GameObject>("Drop/Parachute");
            if (chutePrefab == null) { WarnMissing("Drop/Parachute"); return; }
            canopy = Instantiate(chutePrefab);
            canopy.name = "[Drop] Canopy " + name;
            foreach (var c in canopy.GetComponentsInChildren<Collider>(true)) Destroy(c);
            if (own)
            {
                if (ownCanopy == null)
                {
                    // the player's own canopy: plain signal amber (the camo texture under an amber tint came out almost black)
                    var src = Resources.Load<Material>("Drop/Parachute_Own");
                    if (src != null)
                    {
                        ownCanopy = new Material(src) { name = "Parachute_Own (amber)" };
                        if (ownCanopy.HasProperty("_BaseColorMap")) ownCanopy.SetTexture("_BaseColorMap", null);
                        if (ownCanopy.HasProperty("_BaseColor")) ownCanopy.SetColor("_BaseColor", new Color(1f, 0.62f, 0.2f));
                    }
                }
                if (ownCanopy != null) foreach (var r in canopy.GetComponentsInChildren<Renderer>(true)) r.sharedMaterial = ownCanopy;
            }
            canopyOpen = 0f;
            canopy.transform.localScale = new Vector3(0.15f, 0.05f, 0.15f);
        }

        private static void WarnMissing(string what)
        {
            if (warnedMissing) return;
            warnedMissing = true;
            Debug.LogWarning("[Drop] Missing model Resources/" + what + ": the drop works without it.");
        }

        private void CollapseCanopy()
        {
            if (canopy == null) return;
            var c = canopy;
            canopy = null;
            var fold = c.AddComponent<DropCanopyCollapse>();
            fold.Begin(Quaternion.Euler(0f, yaw, 0f) * Vector3.forward);
        }

        private void DestroyVisuals(bool immediate)
        {
            if (pack != null) Destroy(pack);
            if (canopy != null) Destroy(canopy);
            pack = canopy = null;
            if (wind != null) Destroy(wind.gameObject);
            if (flutter != null) Destroy(flutter.gameObject);
            if (hiddenRenderers.Length > 0) Hide(false);
        }

        private Transform Chest()
        {
            if (anim == null || !anim.isHuman) return null;
            Transform t = anim.GetBoneTransform(HumanBodyBones.UpperChest);
            if (t == null) t = anim.GetBoneTransform(HumanBodyBones.Chest);
            if (t == null) t = anim.GetBoneTransform(HumanBodyBones.Spine);
            return t;
        }

        // the pack sits on the back; the canopy's lines meet just above the shoulders
        public static Vector3 PackOffset = new Vector3(0f, 0.02f, -0.2f);
        public static Vector3 PackEuler = new Vector3(0f, 180f, 0f);
        public static float HarnessHeight = 0.35f;

        private void PlaceAttachments()
        {
            if (pack == null && canopy == null) return;
            Transform chest = Chest();
            Vector3 c = chest != null ? chest.position : transform.position + transform.up * 1.35f;
            Quaternion body = transform.rotation;
            if (pack != null)
            {
                pack.transform.SetPositionAndRotation(c + body * PackOffset, body * Quaternion.Euler(PackEuler));
            }
            if (canopy != null)
            {
                canopyOpen = Mathf.MoveTowards(canopyOpen, 1f, Time.deltaTime / DropTuning.ChuteOpenSeconds);
                float k = EaseOutBack(canopyOpen);
                canopy.transform.localScale = new Vector3(Mathf.Lerp(0.15f, 1f, k), Mathf.Lerp(0.05f, 1f, Mathf.Clamp01(canopyOpen * 1.4f)), Mathf.Lerp(0.15f, 1f, k));
                Vector3 harness = c + Vector3.up * HarnessHeight;
                Quaternion upright = Quaternion.Euler(0f, transform.eulerAngles.y, -transform.eulerAngles.z * 0.6f);
                canopy.transform.SetPositionAndRotation(harness, upright);
            }
        }

        private static float EaseOutBack(float x)
        {
            const float c1 = 1.70158f, c3 = c1 + 1f;
            return 1f + c3 * Mathf.Pow(x - 1f, 3f) + c1 * Mathf.Pow(x - 1f, 2f);
        }

        // the falling pose: JU's in-air animation, on every machine
        private void AnimateBody()
        {
            if (anim == null || cc == null) return;
            DropPhase p = Phase;
            if (p == DropPhase.Freefall || p == DropPhase.Parachute || p == DropPhase.Aboard)
            {
                var ap = cc.AnimatorParameters;
                anim.SetBool(ap.Grounded, false);
                anim.SetBool(ap.Jumping, false);
                anim.SetFloat(ap.Speed, 0f);
                if (!string.IsNullOrEmpty(ap.FireMode)) anim.SetBool(ap.FireMode, false);
            }
        }

        // hands up on the risers under the canopy
        private void OnAnimatorIK(int layerIndex)
        {
            if (anim == null || canopy == null || Phase != DropPhase.Parachute) return;
            float w = Mathf.Clamp01(canopyOpen * 1.5f);
            Transform chest = Chest();
            Vector3 c = chest != null ? chest.position : transform.position + Vector3.up * 1.35f;
            Vector3 right = transform.right;
            Vector3 up = Vector3.up * (HarnessHeight + 0.35f);
            anim.SetIKPositionWeight(AvatarIKGoal.LeftHand, w);
            anim.SetIKPositionWeight(AvatarIKGoal.RightHand, w);
            anim.SetIKPosition(AvatarIKGoal.LeftHand, c + up - right * 0.24f);
            anim.SetIKPosition(AvatarIKGoal.RightHand, c + up + right * 0.24f);
            anim.SetIKHintPositionWeight(AvatarIKHint.LeftElbow, w * 0.7f);
            anim.SetIKHintPositionWeight(AvatarIKHint.RightElbow, w * 0.7f);
            anim.SetIKHintPosition(AvatarIKHint.LeftElbow, c - right * 0.55f + Vector3.up * 0.1f);
            anim.SetIKHintPosition(AvatarIKHint.RightElbow, c + right * 0.55f + Vector3.up * 0.1f);
        }

        // ------------------------------------------------------------------ the player's own wind and canopy sound
        private void UpdateAudio(DropPhase p)
        {
            if (DropDirector.Headless || !IsLocalPlayer)
            {
                if (wind != null) { Destroy(wind.gameObject); wind = null; }
                if (flutter != null) { Destroy(flutter.gameObject); flutter = null; }
                return;
            }
            float speed = velocity.magnitude;
            if (!IsAuthority) speed = 0f;
            float windTarget = p == DropPhase.Freefall ? Mathf.Lerp(0.35f, 0.9f, Mathf.InverseLerp(15f, DropTuning.FallDive + 10f, speed))
                             : p == DropPhase.Parachute ? 0.16f : 0f;
            float flutterTarget = p == DropPhase.Parachute ? 0.32f * Mathf.Clamp01(canopyOpen * 2f) : 0f;
            if (windTarget > 0f && wind == null) wind = Loop("drop_wind");
            if (flutterTarget > 0f && flutter == null) flutter = Loop("chute_flutter");
            Fade(wind, windTarget, 1.5f);
            Fade(flutter, flutterTarget, 1.0f);
            if (wind != null)
            {
                var lp = wind.GetComponent<AudioLowPassFilter>();
                if (lp != null) lp.cutoffFrequency = Mathf.Lerp(lp.cutoffFrequency, p == DropPhase.Freefall ? Mathf.Lerp(1800f, 9000f, Mathf.InverseLerp(15f, 58f, speed)) : 900f, 3f * Time.deltaTime);
            }
        }

        private AudioSource Loop(string clip)
        {
            var c = Railbound.Audio.GameSfx.Clip(clip);
            if (c == null) return null;
            var go = new GameObject("[Drop] " + clip);
            go.transform.SetParent(transform, false);
            var s = go.AddComponent<AudioSource>();
            s.clip = c; s.loop = true; s.playOnAwake = false; s.spatialBlend = 0f; s.volume = 0f;
            s.time = Random.Range(0f, c.length * 0.9f);
            Railbound.Audio.AudioRouter.RouteEffect(s);
            if (clip == "drop_wind") go.AddComponent<AudioLowPassFilter>().cutoffFrequency = 3000f;
            s.Play();
            return s;
        }

        private static void Fade(AudioSource s, float target, float perSecond)
        {
            if (s == null) return;
            s.volume = Mathf.MoveTowards(s.volume, target, perSecond * Time.unscaledDeltaTime);
            if (s.volume <= 0f && target <= 0f && s.isPlaying) s.Stop();
            else if (s.volume > 0f && !s.isPlaying) s.Play();
        }
    }

    /// <summary>
    /// A canopy after landing: it falls forward, ahead of the jumper, onto the ground, lies flat for a moment and sinks away.
    /// It used to sag only a metre and drift a little, so for about three seconds it hung over the player's head, across the view
    /// of anyone who aimed straight after landing.
    /// </summary>
    public class DropCanopyCollapse : MonoBehaviour
    {
        private Vector3 startScale, startPos, endPos;
        private Quaternion startRot, endRot;
        private float t;
        private const float FallSeconds = 1.1f, LieSeconds = 0.5f, SinkSeconds = 0.45f;

        public void Begin(Vector3 forward)
        {
            forward = Vector3.ProjectOnPlane(forward, Vector3.up).normalized;
            startScale = transform.localScale;
            startPos = transform.position;
            startRot = transform.rotation;
            // where it comes down: 5 m ahead, unless that ground is higher than where the jumper landed (uphill, a rock, a tree):
            // then to the side or behind, so it never ends up lying above the jumper's head
            float landed = GroundUnder(startPos);
            Vector3 right = Vector3.Cross(Vector3.up, forward);
            Vector3 best = forward; float bestY = float.MaxValue;
            foreach (var dir in new[] { forward, right, -right, -forward })
            {
                float g = GroundUnder(startPos + dir * 5f);
                if (g <= landed + 0.3f) { best = dir; bestY = g; break; }
                if (g < bestY) { best = dir; bestY = g; }
            }
            forward = best;
            Vector3 ahead = startPos + forward * 5f;
            endPos = new Vector3(ahead.x, bestY + 0.15f, ahead.z);
            endRot = Quaternion.LookRotation(forward, Vector3.up) * Quaternion.Euler(10f, 0f, 0f) * Quaternion.Inverse(Quaternion.LookRotation(forward, Vector3.up)) * startRot;
        }

        // the highest solid thing under a point (not the jumper, not the canopy itself, not loose props)
        private float GroundUnder(Vector3 p)
        {
            float y = startPos.y - 40f;
            foreach (var h in Physics.RaycastAll(new Vector3(p.x, startPos.y + 2f, p.z), Vector3.down, 60f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (h.collider == null || h.collider.transform.IsChildOf(transform) || h.collider.attachedRigidbody != null) continue;
                if (h.collider.GetComponentInParent<JUCharacterController>() != null) continue;
                if (h.point.y > y) y = h.point.y;
            }
            return y;
        }

        private void Update()
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / FallSeconds);
            float fall = k * k;                                   // speeds up as it comes down
            float flat = k * k * (3f - 2f * k);
            Vector3 pos = Vector3.Lerp(startPos, endPos, flat);
            pos.y = Mathf.Lerp(startPos.y, endPos.y, fall);
            transform.position = pos;
            transform.rotation = Quaternion.Slerp(startRot, endRot, flat);
            float sink = Mathf.Clamp01((t - FallSeconds - LieSeconds) / SinkSeconds);
            float keep = 1f - sink * sink;
            transform.localScale = new Vector3(startScale.x * (1f + 0.2f * flat) * keep, startScale.y * Mathf.Lerp(1f, 0.1f, flat) * keep, startScale.z * (1f + 0.2f * flat) * keep);
            if (t >= FallSeconds + LieSeconds + SinkSeconds) Destroy(gameObject);
        }
    }
}
