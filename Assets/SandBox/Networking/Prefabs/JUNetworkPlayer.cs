using System;
using Unity.Netcode;
using UnityEngine;
using JUTPS;
using JUTPS.CameraSystems;
using JUTPS.JUInputSystem;
using JUTPS.InventorySystem;
using JUTPS.InventorySystem.UI;
using Railbound.Gameplay;
using Project.Character;

public class JUNetworkPlayer : NetworkBehaviour
{
    private JUCharacterController characterController;
    private Rigidbody rb;
    private JUHealth health;
    private JUInventory inventory;
    private PlayerSonarSkill sonarSkill;
    private CharacterSkinRetargeter skinRetargeter;
    private Animator anim;

    private static GameObject s_deactivatedOfflinePlayer;

    // Item held in the right hand (JUInventory switch ID, -1 = bare hands). Written by the owner,
    // applied on every other peer so remote players show the weapon that player is really holding.
    private readonly NetworkVariable<int> rightHandItem = new NetworkVariable<int>(
        -1, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);

    // Aim state of the owner (firing mode, reloading, the point it looks at): remote copies use it to put the hands on the weapon,
    // turn the spine and the head to the target and point the weapon where the owner aims.
    // the squad (set by the server from Nakama's ticket check; -1 = a team of one) and the place in it
    private readonly NetworkVariable<int> teamId = new NetworkVariable<int>(-1, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    private readonly NetworkVariable<int> teamSlot = new NetworkVariable<int>(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    public int TeamId => IsSpawned ? teamId.Value : -1;
    // the player's account name, written by its owner (squadmate markers show it; display only)
    private readonly NetworkVariable<Unity.Collections.FixedString64Bytes> playerName = new NetworkVariable<Unity.Collections.FixedString64Bytes>(
        default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
    public string PlayerName => IsSpawned ? playerName.Value.ToString() : "";
    public int TeamSlot => IsSpawned ? teamSlot.Value : 0;

    private readonly NetworkVariable<Railbound.BR.PuppetPose> pose = new NetworkVariable<Railbound.BR.PuppetPose>(
        default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
    private float nextPosePublish;
    /// <summary>The pose the owner publishes (aim, reload, ammunition in the hand).</summary>
    public Railbound.BR.PuppetPose PoseValue => pose.Value;
    private bool isPuppet;

    // where the player is in the match's opening drop (Railbound.Drop.DropPhase), written by its owner, who flies the drop
    private readonly NetworkVariable<byte> dropPhase = new NetworkVariable<byte>(
        0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
    public byte DropPhaseValue
    {
        get => IsSpawned ? dropPhase.Value : (byte)0;
        set { if (IsSpawned && IsOwner && dropPhase.Value != value) dropPhase.Value = value; }
    }

    private void Awake()
    {
        characterController = GetComponent<JUCharacterController>();
        rb = GetComponent<Rigidbody>();
        // saved with "Cull Update Transforms": with the rig's own mesh hidden by the skin (and always on the headless server) the bones froze
        Project.Character.CharacterSkinApplier.KeepAnimating(gameObject);
        health = GetComponent<JUHealth>();
        inventory = GetComponent<JUInventory>();
        sonarSkill = GetComponent<PlayerSonarSkill>();
        skinRetargeter = GetComponent<CharacterSkinRetargeter>();
        anim = GetComponent<Animator>();

        SuppressDummyMannequinMeshes();
    }

    // The prefab's AudioSource is 2D, which suits the player's own character only: another player's footsteps and hits were
    // heard at full volume from anywhere on the map. A copy's body sounds come from where it stands and fade out by 40 m.
    private void MakeBodyAudioPositional()
    {
        foreach (var source in GetComponents<AudioSource>())
        {
            source.spatialBlend = 1f;
            source.dopplerLevel = 0f;
            source.rolloffMode = AudioRolloffMode.Linear;
            source.minDistance = 2f;
            source.maxDistance = 40f;
        }
    }

    public override void OnNetworkSpawn()
    {
        if (IsServer && Railbound.Networking.ServerMatchSession.TryGetTeam(OwnerClientId, out int squad, out int squadSlot))
        {
            teamId.Value = squad; teamSlot.Value = squadSlot;
            Debug.Log($"[JUNetworkPlayer] Client {OwnerClientId} is in squad {squad} (slot {squadSlot}).");
        }
        SuppressDummyMannequinMeshes();

        // the owner's rolls, reloads, punches... are animator triggers, which the (owner-authoritative) network animator does not
        // replicate on its own: forward them, or other players see this character slide instead of rolling
        if (IsOwner && characterController != null)
        {
            ownerNetAnimator = GetComponent<Unity.Netcode.Components.NetworkAnimator>();
            characterController.AnimatorTriggerSet += ForwardOwnerTrigger;
        }

        if (!IsOwner)
        {
            MakeBodyAudioPositional();
            rightHandItem.OnValueChanged += OnRightHandItemChanged;
            ApplyRemoteItem(rightHandItem.Value);
        }

        if (IsOwner)
        {
            // 1. Position on spawn platform or map spawn location
            JUCharacterController offlineChar = FindOfflinePlayer();
            if (Railbound.BR.BRMatchSetup.Instance != null &&
                Railbound.BR.BRMatchSetup.Instance.TryGetPlayerSpawn(SpawnIndex(), out Vector3 randomSpawn, out Quaternion randomRotation))
            {
                // Random terrain spawn from the match setup (never on the train or inside buildings); a squad shares its team's spot
                transform.SetPositionAndRotation(Railbound.BR.BRTeams.SquadOffset(randomSpawn, randomRotation, TeamSlot), randomRotation);
                if (rb != null)
                {
                    rb.velocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                }
            }
            else if (transform.position == Vector3.zero || transform.position.magnitude < 1f)
            {
                if (offlineChar != null)
                {
                    // Offset each client slightly so players don't spawn inside each other
                    float offsetX = (OwnerClientId % 4) * 2.0f;
                    float offsetZ = (OwnerClientId / 4) * 2.0f;
                    transform.position = offlineChar.transform.position + new Vector3(offsetX, 0.2f, offsetZ);
                    transform.rotation = offlineChar.transform.rotation;
                }
                else
                {
                    transform.position = new Vector3(0f, 0.5f, 0f);
                    transform.rotation = Quaternion.identity;
                }
            }

            // Test helper: "-spawnat x,y,z" places this client at exact world coordinates (to put two test clients side by side).
            if (TryGetSpawnOverride(out Vector3 testSpawn, out float testYaw))
            {
                transform.position = testSpawn;
                if (!float.IsNaN(testYaw)) transform.rotation = Quaternion.Euler(0f, testYaw, 0f);
                if (rb != null) { rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
            }

            // 2. Disable offline player placeholder so this networked player is primary
            CleanupOfflineSceneCharacters();

            // 3. LOCAL PLAYER: Enable physics, JU TPS controller and input logic
            if (characterController != null)
            {
                characterController.enabled = true;
                characterController.UseDefaultControllerInput = true;
                characterController.DisableAllMove = false;
                characterController.CanMove = true;
                characterController.CanRotate = true;
                characterController.IsArtificialIntelligence = false;
            }
            if (rb != null)
            {
                rb.isKinematic = false;
                rb.useGravity = true;
                // Keep interpolation OFF: JU TPS turns the character by writing transform.rotation every frame, and Rigidbody
                // interpolation overwrites that with the last physics pose, which breaks strafe / backwards (A, S, D) movement.
                rb.interpolation = RigidbodyInterpolation.None;
            }
            if (anim != null) anim.enabled = true;
            if (sonarSkill != null) sonarSkill.enabled = true;

            // Set global player reference so all subsystems recognize this active character
            JUGameManager.PlayerController = characterController;
            if (JUInput.Instance() != null)
            {
                JUInput.Instance().enabled = true;
            }

            // 4. Initialize Character Skin Retargeter for visual soldier model
            if (skinRetargeter != null)
            {
                skinRetargeter.enabled = true;
                skinRetargeter.AutoRebindAllBones();
                skinRetargeter.UpdateSkinPose();
            }

            // 5. Bind TPS Camera Controller
            TPSCameraController tpsCamera = FindFirstObjectByType<TPSCameraController>(FindObjectsInactive.Include);
            if (tpsCamera != null && characterController != null)
            {
                tpsCamera.characterTarget = characterController;
                tpsCamera.TargetToFollow = characterController.HumanoidSpine != null ? characterController.HumanoidSpine : transform;
                tpsCamera.enabled = true;

                // Explicitly assign camera references back to character controller for input orientation
                characterController.MyPivotCamera = tpsCamera;
                var camField = typeof(JUCharacterController).GetField("MyCamera", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                camField?.SetValue(characterController, tpsCamera.mCamera != null ? tpsCamera.mCamera : Camera.main);
            }

            // 6. Bind Inventory UI to this player
            var invUI = FindFirstObjectByType<InventoryUIManager>(FindObjectsInactive.Include);
            if (invUI != null)
            {
                if (inventory != null) invUI.TargetInventory = inventory;
                invUI.Player = transform;
            }

            // 6b. HUD/camera scripts cached the offline scene player at scene load: move them to this player
            if (offlineChar != null)
            {
                int rebound = Railbound.Networking.PlayerReferenceRebinder.Rebind(offlineChar.transform, transform);
                Debug.Log($"[JUNetworkPlayer] Rebound {rebound} HUD/system reference(s) from the offline player to the network player.");
            }

            // 6c. The battle royale loadout and ability upgrades of the player's profile (sidearm, melee, lethal, Sonar, Medkit)
            if (characterController != null) Railbound.Gameplay.LoadoutApplier.ApplyWhenReady(this, characterController);

            // 6d. Squads: our name for the squad's markers, markers over the teammates, and the squad's spawn spot when the team arrives late
            var auth = AuthenticationService.Instance;
            if (auth != null && auth.IsAuthenticated && auth.Session != null && !string.IsNullOrEmpty(auth.Session.Username))
            {
                string n = auth.Session.Username;
                playerName.Value = new Unity.Collections.FixedString64Bytes(n.Length > 30 ? n.Substring(0, 30) : n);
            }
            Railbound.BR.TeammateMarkers.Ensure();
            teamId.OnValueChanged += OnOwnTeamChanged;

            // 7. Lock cursor for gameplay
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;

            // 8. Register with Map1DeathRestartController for auto-restart on death
            if (Railbound.Gameplay.Map1DeathRestartController.Instance != null)
            {
                Railbound.Gameplay.Map1DeathRestartController.Instance.RegisterPlayer(gameObject);
            }

            Debug.Log($"[JUNetworkPlayer] Local player (ClientId: {OwnerClientId}) successfully spawned at {transform.position} yaw={transform.eulerAngles.y:F1} with camera and controls linked.");
        }
        else
        {
            // REMOTE CLONE: Hard-disable local input and controllers to prevent input leaking
            if (characterController != null)
            {
                characterController.UseDefaultControllerInput = false;
                // the controller stays on as a "puppet" (no input, movement, physics or damage) so the hands, spine and head are posed
                isPuppet = Railbound.BR.PuppetPoseSync.MakePuppet(characterController);
                if (!isPuppet) characterController.enabled = false;
                else ApplyRemoteItem(rightHandItem.Value);   // again, now through the controller
            }
            if (rb != null) { rb.isKinematic = true; rb.interpolation = RigidbodyInterpolation.None; }   // NetworkTransform interpolates remote players
            if (sonarSkill != null) sonarSkill.enabled = false;

            // Keep visual retargeter active so remote soldier animates smoothly with networked bones
            if (skinRetargeter != null)
            {
                skinRetargeter.enabled = true;
                skinRetargeter.AutoRebindAllBones();
            }
        }
    }

    // a squad shares its team's spawn spot; a player without a team uses its client id as before
    private int SpawnIndex() { return TeamId >= 0 ? TeamId : (int)OwnerClientId; }

    private void OnOwnTeamChanged(int previous, int current)
    {
        // only before the battle: once it runs, nobody is moved
        var c = Railbound.BR.BRMatchCoordinator.Instance;
        if (current < 0 || (c != null && c.State >= Railbound.BR.BRMatchState.ActiveBattle)) return;
        if (Railbound.BR.BRMatchSetup.Instance == null || !Railbound.BR.BRMatchSetup.Instance.TryGetPlayerSpawn(current, out Vector3 spawn, out Quaternion rot)) return;
        transform.SetPositionAndRotation(Railbound.BR.BRTeams.SquadOffset(spawn, rot, TeamSlot), rot);
        if (rb != null) { rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
        Debug.Log($"[JUNetworkPlayer] Moved to squad {current}'s spawn (slot {TeamSlot}).");
    }

    private static bool TryGetSpawnOverride(out Vector3 position, out float yaw)
    {
        position = default;
        yaw = float.NaN;
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (!string.Equals(args[i], "-spawnat", StringComparison.OrdinalIgnoreCase)) continue;
            string[] parts = args[i + 1].Split(',');
            if (parts.Length != 3 && parts.Length != 4) return false;
            if (parts.Length == 4)
                float.TryParse(parts[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out yaw);
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            if (float.TryParse(parts[0], System.Globalization.NumberStyles.Float, ci, out float x) &&
                float.TryParse(parts[1], System.Globalization.NumberStyles.Float, ci, out float y) &&
                float.TryParse(parts[2], System.Globalization.NumberStyles.Float, ci, out float z))
            {
                position = new Vector3(x, y, z);
                return true;
            }
        }
        return false;
    }

    private void SuppressDummyMannequinMeshes()
    {
        string[] dummyNames = new string[] {
            "Left Foot Armor", "Left Pant Amor", "Left Upper Pant Armor",
            "Right Foot Armor", "Right Pant Amor", "Right Upper Pant Armor",
            "Helmet Armor", "Chest Armor", "Leg Armor", "Foot Armor",
            "Arms", "Body", "HeadGlass", "Torso"
        };
        foreach (var name in dummyNames)
        {
            Transform t = FindDeepChild(transform, name);
            if (t != null)
            {
                var r = t.GetComponent<Renderer>();
                if (r != null) r.enabled = false;
                if (t.name == "Arms" || t.name == "Body" || t.name == "HeadGlass" || t.name == "Torso")
                {
                    t.gameObject.SetActive(false);
                }
            }
        }
    }

    private static Transform FindDeepChild(Transform parent, string childName)
    {
        if (parent == null) return null;
        Transform direct = parent.Find(childName);
        if (direct != null) return direct;
        for (int i = 0; i < parent.childCount; i++)
        {
            Transform res = FindDeepChild(parent.GetChild(i), childName);
            if (res != null) return res;
        }
        return null;
    }

    private void OnRightHandItemChanged(int previous, int current)
    {
        ApplyRemoteItem(current);
    }

    private void ApplyRemoteItem(int id)
    {
        if (inventory == null || inventory.HoldableItensRightHand == null) return;
        if (id >= 0)
        {
            foreach (var item in inventory.HoldableItensRightHand)
            {
                if (item != null && item.ItemSwitchID == id)
                {
                    item.Unlocked = true;
                    if (item.ItemQuantity <= 0) item.ItemQuantity = 1;
                    break;
                }
            }
        }
        Railbound.BR.PuppetPoseSync.SwitchItem(characterController, inventory, id);
    }

    // ---- ground guard (owner): a player that fell through the world, or hangs far above it, is put back on the ground
    private float nextGroundCheck, airborneSince = -1f;
    private void GroundGuard()
    {
        if (Time.unscaledTime < nextGroundCheck || rb == null) return;
        nextGroundCheck = Time.unscaledTime + 0.5f;
        var terrain = Terrain.activeTerrain;
        if (terrain == null || (health != null && health.IsDead) || Railbound.Drop.DropRider.IsDropping(gameObject)) { airborneSince = -1f; return; }

        Vector3 p = transform.position;
        float ground = terrain.SampleHeight(p) + terrain.transform.position.y;
        float above = p.y - ground;
        bool fell = above < -25f;
        bool inAir = characterController != null && !characterController.IsGrounded && !characterController.IsDriving && above > 30f;
        if (inAir) { if (airborneSince < 0f) airborneSince = Time.unscaledTime; } else airborneSince = -1f;
        bool stuckHigh = airborneSince >= 0f && Time.unscaledTime - airborneSince > 4f;
        if (!fell && !stuckHigh) return;

        // find a solid spot straight above the terrain surface and teleport there (a teleport, so other players do not see a slide)
        Vector3 target = new Vector3(p.x, ground + 1.2f, p.z);
        Debug.LogWarning($"[JUNetworkPlayer] Ground guard: player {OwnerClientId} was {above:F0} m {(fell ? "below" : "above")} the ground at {p}; placing it at {target}.");
        rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero;
        var nt = GetComponent<Unity.Netcode.Components.NetworkTransform>();
        if (nt != null && nt.CanCommitToTransform) nt.Teleport(target, transform.rotation, transform.localScale);
        else transform.position = target;
        rb.position = target;
        airborneSince = -1f;
    }

    private float nextItemRetry, nextItemWarn;
    private void Update()
    {
        if (IsSpawned && IsOwner) GroundGuard();
        if (IsSpawned && IsOwner) Railbound.BR.PuppetPoseSync.Publish(characterController, pose, ref nextPosePublish);
        if (isPuppet && IsSpawned && !IsOwner) characterController.PuppetUpdate(pose.Value.Firing, pose.Value.Reloading, pose.Value.Look);
        // the held item: the change event fires once, and the copy's switch is refused while it is (still) flagged reloading, driving,
        // ragdolled... so other players kept seeing bare hands. Retry until this copy holds what the owner holds.
        if (IsSpawned && !IsOwner && inventory != null && Time.unscaledTime >= nextItemRetry && inventory.CurrentRightHandItemID != rightHandItem.Value)
        {
            nextItemRetry = Time.unscaledTime + 0.25f;
            // JUInventory.SwitchToItem returns early when its 'item in use' already is that item, without setting the id: clear it first
            if (inventory.CurrentRightHandItemID != rightHandItem.Value) inventory.HoldableItemInUseInRightHand = null;
            ApplyRemoteItem(rightHandItem.Value);
            if (inventory.CurrentRightHandItemID != rightHandItem.Value && Time.unscaledTime >= nextItemWarn && characterController != null)
            {
                nextItemWarn = Time.unscaledTime + 10f;
                var ids = new System.Text.StringBuilder();
                foreach (var it in inventory.HoldableItensRightHand) if (it != null) ids.Append(' ').Append(it.ItemSwitchID).Append(':').Append(it.name).Append(it.Unlocked ? "" : "(locked)");
                Debug.LogWarning($"[JUNetworkPlayer] copy items:{ids} inUse={(inventory.HoldableItemInUseInRightHand != null ? inventory.HoldableItemInUseInRightHand.name : "none")} invEnabled={inventory.enabled} ccEnabled={characterController.enabled}");
                Debug.LogWarning($"[JUNetworkPlayer] copy of player {OwnerClientId} cannot take item {rightHandItem.Value} (holds {inventory.CurrentRightHandItemID}): reloading={characterController.IsReloading} driving={characterController.IsDriving} ragdolled={characterController.IsRagdolled} dead={characterController.IsDead}");
            }
        }

        if (IsOwner && IsSpawned && inventory != null && rightHandItem.Value != inventory.CurrentRightHandItemID)
        {
            rightHandItem.Value = inventory.CurrentRightHandItemID;
        }

        if (IsOwner)
        {
            // Restore locked cursor on left click if user alt-tabbed or clicked outside
            // (not while a menu/pause screen is open, or it swallows the first click on its buttons)
            if (Input.GetMouseButtonDown(0) && Cursor.lockState != CursorLockMode.Locked
                && !JUTPS.JUPauseGame.IsPaused && Time.timeScale > 0f)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }
    }

    private Unity.Netcode.Components.NetworkAnimator ownerNetAnimator;

    private void ForwardOwnerTrigger(string trigger)
    {
        if (!IsOwner || !IsSpawned || ownerNetAnimator == null || string.IsNullOrEmpty(trigger)) return;
        ownerNetAnimator.SetTrigger(trigger);
    }

    public override void OnNetworkDespawn()
    {
        teamId.OnValueChanged -= OnOwnTeamChanged;
        if (characterController != null) characterController.AnimatorTriggerSet -= ForwardOwnerTrigger;
        rightHandItem.OnValueChanged -= OnRightHandItemChanged;
        if (IsOwner && s_deactivatedOfflinePlayer != null)
        {
            s_deactivatedOfflinePlayer.SetActive(true);
            s_deactivatedOfflinePlayer = null;
        }
    }

    private JUCharacterController FindOfflinePlayer()
    {
        var allCharacters = FindObjectsByType<JUCharacterController>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (var ch in allCharacters)
        {
            if (ch.gameObject != this.gameObject)
            {
                var netObj = ch.GetComponent<NetworkObject>();
                if (netObj == null || !netObj.IsSpawned)
                {
                    if (ch.CompareTag("Player") || ch.gameObject.name.Equals("TPS Character", StringComparison.OrdinalIgnoreCase))
                    {
                        return ch;
                    }
                }
            }
        }
        return null;
    }

    private void CleanupOfflineSceneCharacters()
    {
        var allCharacters = FindObjectsByType<JUCharacterController>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (var ch in allCharacters)
        {
            if (ch.gameObject != this.gameObject)
            {
                var netObj = ch.GetComponent<NetworkObject>();
                if (netObj == null || !netObj.IsSpawned)
                {
                    // Only deactivate offline player placeholder, preserve enemy AI combatants!
                    if (ch.CompareTag("Player") || ch.gameObject.name.Equals("TPS Character", StringComparison.OrdinalIgnoreCase))
                    {
                        Debug.Log($"[JUNetworkPlayer] Deactivating offline placeholder character: {ch.gameObject.name}");
                        s_deactivatedOfflinePlayer = ch.gameObject;
                        ch.gameObject.SetActive(false);
                    }
                }
            }
        }
    }
}
