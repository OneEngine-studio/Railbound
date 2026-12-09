using System.Collections;
using System.Collections.Generic;
using JUTPS;
using JUTPS.CameraSystems;
using Railbound.UI;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Railbound.BR
{
    /// <summary>
    /// Everything the player sees of the match itself, built at runtime in the same black-and-white style as the rest of the HUD:
    /// alive and kill counters, the storm timer, the killfeed, the warmup countdown, the elimination screen with placement,
    /// the spectator view and the victory / results screen. It only reads <see cref="BRMatchCoordinator"/> state and events,
    /// so it works the same offline, as a host and as a client.
    /// </summary>
    public class BRMatchHUD : MonoBehaviour
    {
        private static readonly Color Dim = Railbound.UI.Kit.RBTheme.TextDim;   // RB UI Kit
        private static readonly Color Faint = Railbound.UI.Kit.RBTheme.TextFaint;
        private const float FeedLife = 7f;
        private const int FeedMax = 5;
        private const float DeathScreenSeconds = 4.5f;

        // ---- ui
        private Canvas canvas;
        private CanvasGroup rootGroup, hudGroup, centerGroup, spectateGroup, endGroup;
        private TextMeshProUGUI aliveNum, killsNum, centerSmall, centerBig, spectateName, spectateHint, spectatePlace;
        private TextMeshProUGUI endTitle, endWinner, endFooter;
        private TextMeshProUGUI endPlaceVal, endKillsVal, endSurvivedVal, endMatchVal, endRewards;
        // spectator controls: health of the watched player, previous / next, a leave button that asks first
        private Image spectateHealthFill;
        private TextMeshProUGUI spectateLeaveLabel;
        private float leavePromptUntil;       // while it runs, the next leave request really leaves
        private bool spectateUiFreed;         // the mouse is free for the spectator buttons
        private Button endPlayAgain, endReturn;
        // the standings beside the results: everyone by the place they finished in
        private RectTransform endMain, standingsRows;
        private TextMeshProUGUI standingsCount;
        private readonly List<CanvasGroup> standingsFade = new List<CanvasGroup>();
        private const int StandingsShown = 12;
        private static readonly Color Gold = Railbound.UI.Kit.RBTheme.Signal;   // the winner's row and "you"
        private float localSurvived;          // match seconds at which the local player was eliminated
        private RectTransform feedRoot;
        private TMP_FontAsset fontBold, fontSemi;
        private Sprite px;

        private sealed class FeedRow { public RectTransform Rect; public CanvasGroup Group; public float Born; }
        private readonly List<FeedRow> feed = new List<FeedRow>();

        // ---- local match state
        private int localKills;
        private int localPlacement;           // 0 = still alive
        private bool eliminatedLocally, deathSequenceRunning, matchEnded, localWon, endShown;
        private string winnerName = "";
        private float endShownAt;
        private BRParticipant spectateTarget;
        private float nextTargetPick;

        public static BRMatchHUD Instance { get; private set; }

        private void Awake()
        {
            Instance = this;
            fontBold = FindFont("Rajdhani-Bold") ?? TMP_Settings.defaultFontAsset;
            fontSemi = FindFont("Rajdhani-SemiBold") ?? fontBold;
            px = MakePixel();
            Build();
            // kill confirmations, XP popups and the big event banners (own canvas, just above this HUD)
            if (GetComponent<Railbound.UI.MatchEventHUD>() == null) gameObject.AddComponent<Railbound.UI.MatchEventHUD>();
        }

        private void OnEnable()
        {
            BRMatchCoordinator.KillOccurred += OnKill;
            BRMatchCoordinator.LocalEliminated += OnLocalEliminated;
            BRMatchCoordinator.MatchEnded += OnMatchEnded;
        }

        private void OnDisable()
        {
            BRMatchCoordinator.KillOccurred -= OnKill;
            BRMatchCoordinator.LocalEliminated -= OnLocalEliminated;
            BRMatchCoordinator.MatchEnded -= OnMatchEnded;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            Spectated = null;
            if (canvas != null) Destroy(canvas.gameObject);
        }

        // ================================================================= events
        private void OnKill(BRKillInfo k)
        {
            if (k.KillerIsLocal) localKills++;
            AddFeedRow(k);
        }

        private void OnLocalEliminated(BRKillInfo k)
        {
            if (eliminatedLocally) return;
            eliminatedLocally = true;
            localPlacement = k.Placement;
            localSurvived = BRMatchCoordinator.Instance != null ? BRMatchCoordinator.Instance.MatchSeconds : 0f;
            StartCoroutine(EliminationSequence(k));
        }

        private void OnMatchEnded(string winner, bool localIsWinner)
        {
            matchEnded = true;
            winnerName = winner;
            localWon = localIsWinner;
            if (localIsWinner) { localPlacement = 1; StartCoroutine(VictorySlowMotion()); Railbound.Audio.GameSfx.Play2D("announcer_objective", 0.9f); }
        }

        private IEnumerator EliminationSequence(BRKillInfo k)
        {
            deathSequenceRunning = true;
            int total = BRMatchCoordinator.Instance != null ? Mathf.Max(BRMatchCoordinator.Instance.TotalCount, k.Placement) : k.Placement;
            float start = Time.unscaledTime;

            // who got the player: a gamertag, THE STORM or ENVIRONMENT; nothing when the cause is unknown or it was the player
            string by = string.IsNullOrWhiteSpace(k.Killer) || string.Equals(k.Killer, k.Victim, System.StringComparison.OrdinalIgnoreCase)
                ? "" : "   |   ELIMINATED BY  " + k.Killer.ToUpperInvariant();
            DeathScreenUI.Show(DeathScreenSeconds, () => DeathScreenSeconds - (Time.unscaledTime - start), "", "SPECTATING IN", "#" + k.Placement + " OF " + total + by);
            while (Time.unscaledTime - start < DeathScreenSeconds) yield return null;
            DeathScreenUI.Hide();
            deathSequenceRunning = false;
            if (BRMatchCoordinator.Instance != null) PickTarget(BRMatchCoordinator.Instance, 0);
        }

        private IEnumerator VictorySlowMotion()
        {
            Time.timeScale = 0.35f;
            float start = Time.unscaledTime;
            while (Time.unscaledTime - start < 3f) yield return null;
            Time.timeScale = 1f;
        }

        // ================================================================= per frame
        private void Update()
        {
            var c = BRMatchCoordinator.Instance;
            if (c == null) return;

            // the elimination screen owns the whole view while it is up
            // (and the full map: the counters sat on its column letters)
            bool away = DeathScreenUI.IsShowing || endShown || Railbound.UI.Map1MiniMapController.FullMapOpen;
            hudGroup.alpha = Mathf.MoveTowards(hudGroup.alpha, away ? 0f : 1f, Time.unscaledDeltaTime * (away && !endShown && !DeathScreenUI.IsShowing ? 12f : 4f));

            UpdateCounters(c);
            UpdateCenterMessage(c);
            UpdateFeed();
            UpdateSpectator(c);
            UpdateEnd(c);
        }

        private void UpdateCounters(BRMatchCoordinator c)
        {
            aliveNum.text = c.State == BRMatchState.WaitingForPlayers ? "--" : Mathf.Max(0, c.AliveCount).ToString();
            killsNum.text = localKills.ToString();
        }

        private void UpdateCenterMessage(BRMatchCoordinator c)
        {
            // the game server is gone: say so in the middle of the screen, also to a player who was already eliminated
            if (c.ServerConnectionLost)
            {
                centerSmall.text = c.ServerConnectionLostAfterMatch ? "THE MATCH SERVER HAS CLOSED - RETURNING TO THE LOBBY" : "CONNECTION TO THE MATCH WAS LOST - RETURNING TO THE LOBBY";
                centerBig.text = "";
                centerGroup.alpha = Mathf.MoveTowards(centerGroup.alpha, 1f, Time.unscaledDeltaTime * 3f);
                return;
            }

            string small = "", big = "";
            switch (c.State)
            {
                case BRMatchState.WaitingForPlayers: small = "WAITING FOR PLAYERS"; break;
                case BRMatchState.Warmup:
                    small = "MATCH STARTS IN";
                    big = Mathf.Max(1, Mathf.CeilToInt(c.WarmupRemaining)).ToString();
                    break;
                // the start of the battle and the final showdown are MatchEventHUD's banners (they used to show here as well)
            }
            centerSmall.text = small;
            centerBig.text = big;
            float want = small.Length > 0 && !eliminatedLocally ? 1f : 0f;
            centerGroup.alpha = Mathf.MoveTowards(centerGroup.alpha, want, Time.unscaledDeltaTime * 3f);
        }

        // ================================================================= killfeed
        private void AddFeedRow(BRKillInfo k)
        {
            var row = new GameObject("Kill", typeof(RectTransform), typeof(CanvasGroup)).GetComponent<RectTransform>();
            row.SetParent(feedRoot, false);
            row.anchorMin = row.anchorMax = new Vector2(1f, 1f); row.pivot = new Vector2(1f, 1f);
            row.sizeDelta = new Vector2(430f, 34f);

            bool mine = k.KillerIsLocal || k.VictimIsLocal;
            // RB UI Kit: ink rows; your own kills and death carry the amber edge, and your name is amber
            var bg = NewImage("Bg", row, px, mine ? Railbound.UI.Kit.RBTheme.InkSolid : Railbound.UI.Kit.RBTheme.Ink); Stretch(bg.rectTransform);
            var edge = NewImage("Edge", row, px, mine ? Railbound.UI.Kit.RBTheme.Signal : Railbound.UI.Kit.RBTheme.Line); var er = edge.rectTransform;
            er.anchorMin = new Vector2(1f, 0f); er.anchorMax = new Vector2(1f, 1f); er.pivot = new Vector2(1f, 0.5f); er.sizeDelta = new Vector2(3f, 0f);

            // KILLER  [weapon]  HEAD  VICTIM, right aligned: the victim at the edge, what killed it beside the name
            string killer = k.Killer.ToUpperInvariant(), victim = k.Victim.ToUpperInvariant();
            bool storm = k.Killer == "THE STORM" || k.Killer == "ENVIRONMENT";
            Color kc = k.KillerIsLocal ? Railbound.UI.Kit.RBTheme.Signal : Railbound.UI.Kit.RBTheme.Text, vc = k.VictimIsLocal ? Railbound.UI.Kit.RBTheme.Signal : Railbound.UI.Kit.RBTheme.TextDim;
            var line = new GameObject("Line", typeof(RectTransform), typeof(HorizontalLayoutGroup)).GetComponent<RectTransform>();
            line.SetParent(row, false);
            line.anchorMin = Vector2.zero; line.anchorMax = Vector2.one; line.offsetMin = new Vector2(10f, 0f); line.offsetMax = new Vector2(-14f, 0f);
            var layout = line.GetComponent<HorizontalLayoutGroup>();
            layout.childAlignment = TextAnchor.MiddleRight; layout.spacing = 10f;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = layout.childForceExpandHeight = false;

            FeedText(line, storm ? killer : killer, storm ? Dim : kc);
            var icon = storm ? null : FeedIcon(k.Weapon);
            if (icon != null)
            {
                var img = NewImage("Weapon", line, icon, new Color(1f, 1f, 1f, 0.9f));
                img.preserveAspect = true;
                if (feedSilhouette == null) { var sh = Shader.Find("Railbound/UI/Silhouette"); if (sh != null) feedSilhouette = new Material(sh); }
                if (feedSilhouette != null) img.material = feedSilhouette;   // the icon's shape in white, as the weapon card shows it
                var le = img.gameObject.AddComponent<LayoutElement>();
                float aspect = icon.rect.height > 0f ? icon.rect.width / icon.rect.height : 2f;
                le.preferredHeight = 20f; le.preferredWidth = Mathf.Clamp(20f * aspect, 20f, 70f);
            }
            else FeedText(line, storm ? ">" : FeedWeaponLabel(k.Weapon), Faint, 15f);
            if (k.Headshot) FeedText(line, "HEAD", HeadGold, 15f);
            FeedText(line, victim, vc);

            feed.Insert(0, new FeedRow { Rect = row, Group = row.GetComponent<CanvasGroup>(), Born = Time.unscaledTime });
            while (feed.Count > FeedMax) { Destroy(feed[feed.Count - 1].Rect.gameObject); feed.RemoveAt(feed.Count - 1); }
        }

        private static Material feedSilhouette;
        private static readonly Color HeadGold = Railbound.UI.Kit.RBTheme.Danger;   // a headshot reads as damage, not as "you"
        private static readonly System.Collections.Generic.Dictionary<string, Sprite> feedIcons = new System.Collections.Generic.Dictionary<string, Sprite>();

        private void FeedText(Transform parent, string text, Color color, float size = 19f)
        {
            if (string.IsNullOrEmpty(text)) return;
            var t = NewText("T", parent, text, size, fontSemi, color, 3f, TextAlignmentOptions.Right);
            var fit = t.gameObject.AddComponent<ContentSizeFitter>();
            fit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        }

        private static string FeedWeaponLabel(string weapon)
        {
            if (weapon == "vehicle") return "VEHICLE";
            return string.IsNullOrEmpty(weapon) ? ">" : Railbound.Gameplay.WeaponIds.Display(weapon);
        }

        // the weapon's own icon (the one its inventory card shows), from any copy of that weapon in the match
        private static Sprite FeedIcon(string weapon)
        {
            if (string.IsNullOrEmpty(weapon) || weapon == "vehicle") return null;
            if (feedIcons.TryGetValue(weapon, out var known) && known != null) return known;
            foreach (var item in FindObjectsByType<JUTPS.ItemSystem.JUHoldableItem>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (item != null && item.ItemIcon != null && Railbound.Gameplay.WeaponIds.FromItemName(item.ItemName) == weapon)
                    return feedIcons[weapon] = item.ItemIcon;
            return null;
        }

        /// <summary>Test aid: a row as the feed would add it.</summary>
        public static void TestFeedRow(BRKillInfo k) { var hud = FindFirstObjectByType<BRMatchHUD>(); if (hud != null) hud.AddFeedRow(k); }

        private void UpdateFeed()
        {
            for (int i = feed.Count - 1; i >= 0; i--)
            {
                var r = feed[i];
                float age = Time.unscaledTime - r.Born;
                if (age > FeedLife) { Destroy(r.Rect.gameObject); feed.RemoveAt(i); }
            }
            for (int i = 0; i < feed.Count; i++)
            {
                var r = feed[i]; float age = Time.unscaledTime - r.Born;
                Vector2 target = new Vector2(0f, -i * 40f);
                r.Rect.anchoredPosition = Vector2.Lerp(r.Rect.anchoredPosition, target + new Vector2(age < 0.25f ? Mathf.Lerp(120f, 0f, age / 0.25f) : 0f, 0f), Time.unscaledDeltaTime * 14f);
                r.Group.alpha = Mathf.Clamp01(age / 0.15f) * Mathf.Clamp01((FeedLife - age) / 0.8f);
            }
        }

        // ================================================================= spectator
        private void UpdateSpectator(BRMatchCoordinator c)
        {
            bool spectating = eliminatedLocally && !deathSequenceRunning && !endShown;   // the results take over from it
            spectateGroup.alpha = Mathf.MoveTowards(spectateGroup.alpha, spectating ? 1f : 0f, Time.unscaledDeltaTime * 4f);

            // the buttons only take clicks while the bar is visible (the root group blocks everything else)
            bool clickable = spectating && !matchEnded && spectateGroup.alpha > 0.5f;
            spectateGroup.blocksRaycasts = clickable;
            spectateGroup.interactable = clickable;
            if (!spectating) { Spectated = null; return; }

            if (!spectateUiFreed)
            {
                spectateUiFreed = true;
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                EnsureEventSystem();
            }

            if (spectateTarget == null || !spectateTarget.IsAlive)
            {
                if (Time.unscaledTime >= nextTargetPick) { nextTargetPick = Time.unscaledTime + 0.5f; PickTarget(c, 0); }
            }

            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.rightArrowKey.wasPressedThisFrame || kb.dKey.wasPressedThisFrame) PickTarget(c, 1);
                if (kb.leftArrowKey.wasPressedThisFrame || kb.aKey.wasPressedThisFrame) PickTarget(c, -1);
            }

            spectateName.text = spectateTarget != null ? spectateTarget.DisplayName.ToUpperInvariant() : (matchEnded ? "MATCH OVER" : "NOBODY LEFT TO WATCH");
            spectatePlace.text = "PLACED #" + localPlacement + " OF " + Mathf.Max(c.TotalCount, localPlacement) + "   |   KILLS " + localKills;

            // health of the watched player
            var th = spectateTarget != null ? spectateTarget.Health : null;
            float hp = th != null && th.MaxHealth > 0f ? Mathf.Clamp01(th.Health / th.MaxHealth) : 0f;
            spectateHealthFill.rectTransform.anchorMax = new Vector2(hp, 1f);

            // leaving the match from the spectator view is easy to do by accident (Enter): ask once
            bool prompt = Time.unscaledTime < leavePromptUntil;
            spectateLeaveLabel.text = prompt ? "PRESS AGAIN TO LEAVE" : "LEAVE MATCH";
            spectateHint.text = matchEnded ? "ENTER   LEAVE MATCH"
                : "A / D   SWITCH PLAYER      " + (prompt ? "ENTER AGAIN   CONFIRM LEAVE" : "ENTER   LEAVE MATCH");
            if (kb != null && kb.enterKey.wasPressedThisFrame && !matchEnded) RequestLeave();
        }

        /// <summary>First request asks (for 3 seconds), the next one leaves.</summary>
        private void RequestLeave()
        {
            if (Time.unscaledTime < leavePromptUntil) { LeaveToLobby(); return; }
            leavePromptUntil = Time.unscaledTime + 3f;
        }

        private void PickTargetButton(int step)
        {
            var c = BRMatchCoordinator.Instance;
            if (c != null) PickTarget(c, step);
        }

        private void PickTarget(BRMatchCoordinator c, int step)
        {
            var list = new List<BRParticipant>();
            var local = c.LocalParticipant;
            foreach (var p in c.Participants) if (p != null && p != local && p.IsAlive) list.Add(p);
            if (list.Count == 0) { spectateTarget = null; Spectated = null; return; }

            int idx = spectateTarget != null ? list.IndexOf(spectateTarget) : -1;
            idx = step == 0 ? (idx >= 0 ? idx : 0) : (idx + step + list.Count) % list.Count;
            spectateTarget = list[Mathf.Clamp(idx, 0, list.Count - 1)];
            FollowWithCamera(spectateTarget);
        }

        /// <summary>The fighter the spectator view follows right now (null while the local player is alive or nobody is watched).</summary>
        public static JUTPS.JUCharacterController Spectated { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetSpectated() { Spectated = null; }

        private static void FollowWithCamera(BRParticipant p)
        {
            Spectated = p != null ? p.Controller : null;
            if (p == null || p.Controller == null) return;
            var cam = FindFirstObjectByType<TPSCameraController>();
            if (cam == null) return;
            cam.enabled = true;
            // Clear characterTarget so bot IsAiming or dead-player state never freezes FixedUpdate/LateUpdate pivot tracking
            cam.characterTarget = null;
            Transform follow = p.Controller.HumanoidSpine != null ? p.Controller.HumanoidSpine : p.Controller.transform;
            cam.TargetToFollow = follow;
            cam.SetCameraStateTransition(cam.GetCurrentCameraState, cam.NormalCameraState);
            cam.SetPivotCameraPosition(cam.NormalCameraState.GetCameraPivotPosition(follow), false);
        }

        // ================================================================= results
        private void UpdateEnd(BRMatchCoordinator c)
        {
            bool show = matchEnded && !deathSequenceRunning;
            if (show && !endShown)
            {
                endShown = true; endShownAt = Time.unscaledTime;
                bool won = localWon;
                endTitle.text = won ? "LAST TRAIN STANDING" : "MATCH OVER";   // Railbound's own win title
                endWinner.text = won ? "YOU OUTLASTED EVERY OPERATOR" : "WINNER   <color=#FFFFFF>" + winnerName.ToUpperInvariant() + "</color>";
                int place = won ? 1 : (localPlacement > 0 ? localPlacement : 0);
                int total = Mathf.Max(c.TotalCount, place);
                float matchLength = c.MatchSeconds;

                endPlaceVal.text = place > 0 ? "#" + place + "<size=55%><color=#8C8C8C>  /  " + total + "</color></size>" : "--";
                endKillsVal.text = localKills.ToString();
                // a player who was eliminated survived until then; the winner (or someone who never died) the whole match
                endSurvivedVal.text = Mmss(eliminatedLocally && !won ? localSurvived : matchLength);
                endMatchVal.text = Mmss(matchLength);
                int listed = FillStandings(c);
                standingsRows.parent.gameObject.SetActive(listed > 1);
                // the column fills the space left of the standings (panel 390 wide, 70 from the edge), so everything centres in it
                endMain.offsetMin = Vector2.zero;
                endMain.offsetMax = new Vector2(listed > 1 ? -(390f + 70f) : 0f, 0f);
                HideOtherScreens();

                // XP and coins for this match. On a dedicated server the SERVER reports the result to Nakama and Nakama pays it: this screen
                // only waits for that payment and shows it (the lobby plays the level-up popup if it moved the player up a level).
                // A match with no server (offline play) pays only the clearly marked local-only profile of a player who is not signed in.
                float survivedForRewards = eliminatedLocally && !won ? localSurvived : matchLength;
                var summary = new MatchSummary { mode = Railbound.UI.GameModeCatalog.MatchKey, placement = place, totalPlayers = total, kills = localKills, survivedSeconds = survivedForRewards, won = won };
                var net = Unity.Netcode.NetworkManager.Singleton;
                bool ranOnServer = net != null && net.IsConnectedClient && !net.IsHost && !net.IsServer;
                if (PlayerProgression.UsesServer && ranOnServer)
                {
                    endRewards.text = "<color=#8C8C8C>CONFIRMING YOUR REWARDS WITH THE SERVER...</color>";
                    AwaitServerRewardAsync(summary, Railbound.Networking.GameServerConnection.Instance != null ? Railbound.Networking.GameServerConnection.Instance.MatchId : "");
                }
                else if (PlayerProgression.UsesServer)
                {
                    endRewards.text = "<color=#8C8C8C>OFFLINE MATCH - NO REWARDS</color>";
                }
                else
                {
                    PlayerProgression.MatchReward(place, total, localKills, survivedForRewards, won, out int rewardXp, out int rewardCoins);
                    endRewards.text = "<color=#FFFFFF>+ " + rewardXp.ToString("N0") + "</color> XP        <color=#FFFFFF>+ " + rewardCoins.ToString("N0") + "</color> COINS        <color=#FFC040>LOCAL ONLY - NOT SAVED ONLINE</color>";
                    AwardLocalMatchAsync(summary, rewardXp, rewardCoins);
                }

                // the results have buttons: free the mouse and make sure the UI can receive clicks
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                EnsureEventSystem();
            }
            endGroup.alpha = Mathf.MoveTowards(endGroup.alpha, show ? 1f : 0f, Time.unscaledDeltaTime * 2.5f);
            bool clickable = show && endGroup.alpha > 0.5f;
            endGroup.blocksRaycasts = clickable;
            endGroup.interactable = clickable;
            if (!show) return;
            // the rows come in one after another
            for (int i = 0; i < standingsFade.Count; i++)
                standingsFade[i].alpha = Mathf.Clamp01((Time.unscaledTime - endShownAt - 0.5f - i * 0.06f) / 0.25f);

            float left = Mathf.Max(0f, c.ReturnToLobbyDelay - (Time.unscaledTime - endShownAt));
            endFooter.text = "RETURNING TO LOBBY IN  <color=#FFFFFF>" + Mathf.CeilToInt(left) + "</color>      |      SPACE   PLAY AGAIN      |      ENTER   LEAVE NOW";
            var kb = Keyboard.current;
            if (kb != null && kb.spaceKey.wasPressedThisFrame) { PlayAgain(); return; }
            if (left <= 0f || (kb != null && kb.enterKey.wasPressedThisFrame)) LeaveToLobby();
        }

        // the game server reported this player's result to Nakama; wait until Nakama's profile has the payment and show it
        private async void AwaitServerRewardAsync(MatchSummary summary, string matchId)
        {
            try
            {
                var award = await PlayerProgression.WaitForMatchAwardAsync(matchId, 30f);
                if (this == null || endRewards == null) return;
                if (award == null)
                {
                    endRewards.text = "<color=#8C8C8C>REWARDS NOT CONFIRMED YET - THEY WILL APPEAR IN THE LOBBY</color>";
                    return;
                }
                string text = "<color=#FFFFFF>+ " + award.xp.ToString("N0") + "</color> XP        <color=#FFFFFF>+ " + (award.coins + award.levelBonusCoins).ToString("N0") + "</color> COINS";
                if (award.LeveledUp) text += "        <color=#FFFFFF>LEVEL UP  " + award.oldLevel + "  >  " + award.newLevel + "</color>";
                endRewards.text = text;
                PlayerDataService.EnsureStarted();
                PlayerDataService.Instance.RecordMatch(summary, award.xp, award.coins + award.levelBonusCoins);
            }
            catch (System.Exception ex) { Debug.LogWarning("[BRMatchHUD] Could not read the match reward: " + ex.Message); }
        }

        private async void AwardLocalMatchAsync(MatchSummary summary, int xp, int coins)
        {
            try
            {
                // local-only profile: the match counts towards the device's stats, the local challenges and the match history, then pays out
                PlayerDataService.EnsureStarted();
                ChallengeService.OnMatchFinished(summary);
                PlayerDataService.Instance.RecordMatch(summary, xp, coins);
                var award = await PlayerProgression.RecordMatchAsync(summary, xp, coins);
                if (this != null && endRewards != null && award.LeveledUp)
                    endRewards.text += "        <color=#FFFFFF>LEVEL UP  " + award.oldLevel + "  >  " + award.newLevel + "</color>";
            }
            catch (System.Exception ex) { Debug.LogWarning("[BRMatchHUD] Could not record the match reward: " + ex.Message); }
        }

        /// <summary>Back to the lobby, which starts the next deployment by itself.</summary>
        private void PlayAgain()
        {
            Railbound.UI.LobbyAutoDeploy.Request();
            LeaveToLobby();
        }

        private void LeaveToLobby()
        {
            var c = BRMatchCoordinator.Instance;
            if (c == null) return;
            endShown = true; matchEnded = false;
            c.LeaveMatch();
        }

        // the HUD is built at runtime, so a map without an EventSystem still needs one for the results buttons
        private static void EnsureEventSystem()
        {
            if (UnityEngine.EventSystems.EventSystem.current != null) return;
            new GameObject("[HUD] EventSystem", typeof(UnityEngine.EventSystems.EventSystem), typeof(UnityEngine.InputSystem.UI.InputSystemUIInputModule));
        }

        // ================================================================= build
        private void Build()
        {
            var cgo = new GameObject("[HUD] Battle Royale", typeof(Canvas), typeof(CanvasScaler), typeof(CanvasGroup));
            canvas = cgo.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 40;
            var sc = cgo.GetComponent<CanvasScaler>(); sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; sc.referenceResolution = new Vector2(1920, 1080); sc.matchWidthOrHeight = 0.5f;
            rootGroup = cgo.GetComponent<CanvasGroup>(); rootGroup.blocksRaycasts = false; rootGroup.interactable = false;
            var root = (RectTransform)cgo.transform;

            // ---- top centre: compass, then ALIVE / KILLS / ZONE in one strip, then the zone status line (RB UI Kit)
            var hud = NewRect("Hud", root, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(700, 200));
            hudGroup = hud.gameObject.AddComponent<CanvasGroup>();
            var top = Railbound.UI.Hud.RBHudTop.Create(hud);
            aliveNum = top.AliveNumber;
            killsNum = top.KillsNumber;


            // ---- top right: killfeed
            feedRoot = NewRect("Killfeed", hud, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), Vector2.zero, new Vector2(430, 220));
            feedRoot.SetParent(root, false);
            feedRoot.anchorMin = feedRoot.anchorMax = new Vector2(1f, 1f); feedRoot.pivot = new Vector2(1f, 1f); feedRoot.anchoredPosition = new Vector2(-40, -150);

            // ---- centre: waiting / countdown
            var center = NewRect("Center", root, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, 150), new Vector2(900, 240));
            centerGroup = center.gameObject.AddComponent<CanvasGroup>(); centerGroup.alpha = 0f;
            // no box: a soft shadow band behind the words and two hairlines, like the match event banners
            var cplate = NewImage("Shade", center, SoftBand(), new Color(0f, 0f, 0f, 0.55f)); var cpr = cplate.rectTransform;
            cpr.anchorMin = cpr.anchorMax = new Vector2(0.5f, 0.5f); cpr.pivot = new Vector2(0.5f, 0.5f); cpr.anchoredPosition = new Vector2(0, 20); cpr.sizeDelta = new Vector2(900, 260);
            for (int i = 0; i < 2; i++)
            {
                var line = NewImage("Rule", center, px, new Color(1f, 1f, 1f, 0.45f)); var lr = line.rectTransform;
                lr.anchorMin = lr.anchorMax = new Vector2(0.5f, 0.5f); lr.pivot = new Vector2(0.5f, 0.5f);
                lr.anchoredPosition = new Vector2(0, i == 0 ? 104 : 38); lr.sizeDelta = new Vector2(i == 0 ? 360 : 160, 2);
            }
            centerSmall = NewText("Small", center, "", 30, fontSemi, Dim, 14f, TextAlignmentOptions.Center);
            var cs = centerSmall.rectTransform; cs.anchorMin = cs.anchorMax = new Vector2(0.5f, 0.5f); cs.pivot = new Vector2(0.5f, 0.5f); cs.anchoredPosition = new Vector2(0, 70); cs.sizeDelta = new Vector2(900, 50);
            centerBig = NewText("Big", center, "", 150, fontBold, Color.white, 6f, TextAlignmentOptions.Center);
            var cb = centerBig.rectTransform; cb.anchorMin = cb.anchorMax = new Vector2(0.5f, 0.5f); cb.pivot = new Vector2(0.5f, 0.5f); cb.anchoredPosition = new Vector2(0, -30); cb.sizeDelta = new Vector2(500, 180);

            // ---- bottom: spectator bar
            var spec = NewRect("Spectate", root, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0, 46), new Vector2(1100, 150));
            spectateGroup = spec.gameObject.AddComponent<CanvasGroup>(); spectateGroup.alpha = 0f;
            var sbg = NewImage("Shade", spec, MakeGradient(), new Color(0, 0, 0, 0.75f)); Stretch(sbg.rectTransform);
            var sl = NewText("Label", spec, "SPECTATING", 18, fontSemi, Railbound.UI.Kit.RBTheme.Signal, 12f, TextAlignmentOptions.Center);
            var slr = sl.rectTransform; slr.anchorMin = slr.anchorMax = new Vector2(0.5f, 0.5f); slr.pivot = new Vector2(0.5f, 0.5f); slr.anchoredPosition = new Vector2(0, 40); slr.sizeDelta = new Vector2(800, 28);
            spectateName = NewText("Name", spec, "", 46, fontBold, Color.white, 10f, TextAlignmentOptions.Center);
            var snr = spectateName.rectTransform; snr.anchorMin = snr.anchorMax = new Vector2(0.5f, 0.5f); snr.pivot = new Vector2(0.5f, 0.5f); snr.anchoredPosition = new Vector2(0, 2); snr.sizeDelta = new Vector2(1000, 60);
            spectatePlace = NewText("Place", spec, "", 18, fontSemi, Dim, 6f, TextAlignmentOptions.Center);
            var spr = spectatePlace.rectTransform; spr.anchorMin = spr.anchorMax = new Vector2(0.5f, 0.5f); spr.pivot = new Vector2(0.5f, 0.5f); spr.anchoredPosition = new Vector2(0, -34); spr.sizeDelta = new Vector2(900, 26);
            spectateHint = NewText("Hint", spec, "", 16, fontSemi, Faint + new Color(0, 0, 0, 0.3f), 6f, TextAlignmentOptions.Center);
            var shr = spectateHint.rectTransform; shr.anchorMin = shr.anchorMax = new Vector2(0.5f, 0.5f); shr.pivot = new Vector2(0.5f, 0.5f); shr.anchoredPosition = new Vector2(0, -60); shr.sizeDelta = new Vector2(900, 24);

            // health of the watched player: a thin bar under the name
            var hpTrack = NewImage("HealthTrack", spec, px, new Color(1f, 1f, 1f, 0.16f)); var htr = hpTrack.rectTransform;
            htr.anchorMin = htr.anchorMax = new Vector2(0.5f, 0.5f); htr.pivot = new Vector2(0.5f, 0.5f); htr.anchoredPosition = new Vector2(0, -22); htr.sizeDelta = new Vector2(360, 6);
            spectateHealthFill = NewImage("HealthFill", htr, px, Color.white);
            var hfr = spectateHealthFill.rectTransform; hfr.anchorMin = Vector2.zero; hfr.anchorMax = Vector2.one; hfr.pivot = new Vector2(0f, 0.5f); hfr.offsetMin = Vector2.zero; hfr.offsetMax = Vector2.zero;

            // previous / next player and a leave button, for the mouse (A / D and Enter do the same)
            ResultButton(spec, "<", new Vector2(-300, 2), false, () => PickTargetButton(-1), new Vector2(56, 56), 28f);
            ResultButton(spec, ">", new Vector2(300, 2), false, () => PickTargetButton(1), new Vector2(56, 56), 28f);
            // left of the bar and above the health panel: the bottom right belongs to the weapon slots
            var leaveBtn = ResultButton(spec, "LEAVE MATCH", new Vector2(-440, 26), false, RequestLeave, new Vector2(210, 42), 16f);
            spectateLeaveLabel = leaveBtn.GetComponentInChildren<TextMeshProUGUI>();

            // the bar is a pure display until it has buttons: let its own canvas take clicks even though the root canvas group does not
            var specCanvas = spec.gameObject.AddComponent<Canvas>(); specCanvas.overrideSorting = true; specCanvas.sortingOrder = 45;
            spec.gameObject.AddComponent<GraphicRaycaster>();
            spectateGroup.ignoreParentGroups = true;
            spectateGroup.blocksRaycasts = false;
            spectateGroup.interactable = false;

            // ---- results
            var end = NewRect("End", root, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            endGroup = end.gameObject.AddComponent<CanvasGroup>(); endGroup.alpha = 0f;
            var endCanvas = end.gameObject.AddComponent<Canvas>(); endCanvas.overrideSorting = true; endCanvas.sortingOrder = 205;   // above the target indicators
            var dim = NewImage("Dim", end, px, Railbound.UI.Kit.RBTheme.WithAlpha(Railbound.UI.Kit.RBTheme.InkSolid, 0.7f)); Stretch(dim.rectTransform);
            // the title, tiles, rewards and buttons; moved left when the standings are shown beside them
            endMain = NewRect("Main", end, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            endTitle = NewText("Title", endMain, "", 110, fontBold, Color.white, 26f, TextAlignmentOptions.Center);
            // as wide as the column less a margin each side; a long title shrinks to fit instead of running off the screen
            var et = endTitle.rectTransform; et.anchorMin = new Vector2(0f, 0.5f); et.anchorMax = new Vector2(1f, 0.5f); et.pivot = new Vector2(0.5f, 0.5f); et.anchoredPosition = new Vector2(0, 90); et.sizeDelta = new Vector2(-120f, 140);
            endTitle.enableAutoSizing = true; endTitle.fontSizeMin = 48f; endTitle.fontSizeMax = 110f;
            var rule = NewImage("Rule", endMain, px, Railbound.UI.Kit.RBTheme.Signal); var rr = rule.rectTransform;
            rr.anchorMin = rr.anchorMax = new Vector2(0.5f, 0.5f); rr.pivot = new Vector2(0.5f, 0.5f); rr.anchoredPosition = new Vector2(0, 14); rr.sizeDelta = new Vector2(520, 2);
            endWinner = NewText("Winner", endMain, "", 30, fontSemi, Dim, 10f, TextAlignmentOptions.Center); endWinner.richText = true;
            var ew = endWinner.rectTransform; ew.anchorMin = ew.anchorMax = new Vector2(0.5f, 0.5f); ew.pivot = new Vector2(0.5f, 0.5f); ew.anchoredPosition = new Vector2(0, -26); ew.sizeDelta = new Vector2(1200, 44);

            // the stat tiles: placement, kills, how long the player survived, how long the match lasted
            endPlaceVal = ResultTile(endMain, "PLACEMENT", -345f);
            endPlaceVal.richText = true;
            endKillsVal = ResultTile(endMain, "KILLS", -115f);
            endSurvivedVal = ResultTile(endMain, "SURVIVED", 115f);
            endMatchVal = ResultTile(endMain, "MATCH TIME", 345f);

            // what the match earned
            endRewards = NewText("Rewards", endMain, "", 24, fontSemi, Dim, 6f, TextAlignmentOptions.Center); endRewards.richText = true;
            var erw = endRewards.rectTransform; erw.anchorMin = erw.anchorMax = new Vector2(0.5f, 0.5f); erw.pivot = new Vector2(0.5f, 0.5f); erw.anchoredPosition = new Vector2(0, -196); erw.sizeDelta = new Vector2(1500, 36);

            // buttons (mouse); Space and Enter do the same
            endPlayAgain = ResultButton(endMain, "PLAY AGAIN", new Vector2(-170, -250), true, PlayAgain);
            endReturn = ResultButton(endMain, "RETURN TO LOBBY", new Vector2(170, -250), false, LeaveToLobby);

            endFooter = NewText("Footer", endMain, "", 18, fontSemi, Faint + new Color(0, 0, 0, 0.35f), 6f, TextAlignmentOptions.Center); endFooter.richText = true;
            var ef = endFooter.rectTransform; ef.anchorMin = ef.anchorMax = new Vector2(0.5f, 0.5f); ef.pivot = new Vector2(0.5f, 0.5f); ef.anchoredPosition = new Vector2(0, -318); ef.sizeDelta = new Vector2(1500, 30);

            BuildStandings(end);

            // the root group blocks all clicks (it is a pure display); the results are the one part that takes input
            end.gameObject.AddComponent<GraphicRaycaster>();
            endGroup.ignoreParentGroups = true;
            endGroup.blocksRaycasts = false;
            endGroup.interactable = false;
        }

        private void BuildStandings(RectTransform end)
        {
            var panel = NewRect("Standings", end, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-70f, 10f), new Vector2(390f, 34f * (StandingsShown + 2) + 74f));
            var bg = NewImage("Bg", panel, px, Railbound.UI.Kit.RBTheme.Ink); Stretch(bg.rectTransform);
            var edge = NewImage("Edge", panel, px, Railbound.UI.Kit.RBTheme.Signal); var er = edge.rectTransform;
            er.anchorMin = new Vector2(0f, 1f); er.anchorMax = new Vector2(1f, 1f); er.pivot = new Vector2(0.5f, 1f); er.anchoredPosition = Vector2.zero; er.sizeDelta = new Vector2(0f, 2f);
            var title = NewText("Title", panel, "STANDINGS", 24, fontBold, Color.white, 8f, TextAlignmentOptions.Left);
            Place(title.rectTransform, new Vector2(20f, -14f), new Vector2(240f, 30f));
            standingsCount = NewText("Count", panel, "", 15, fontSemi, Dim, 6f, TextAlignmentOptions.Right);
            Place(standingsCount.rectTransform, new Vector2(150f, -20f), new Vector2(220f, 22f));
            // column heads
            var head = NewRect("Head", panel, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -52f), new Vector2(0f, 22f));
            Cell(head, "#", 0f, 50f, Faint, fontSemi, 13, TextAlignmentOptions.Left, 18f);
            Cell(head, "PLAYER", 0f, 200f, Faint, fontSemi, 13, TextAlignmentOptions.Left, 70f);
            Cell(head, "KILLS", 0f, 70f, Faint, fontSemi, 13, TextAlignmentOptions.Right, 300f);
            standingsRows = NewRect("Rows", panel, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -78f), new Vector2(0f, 34f * (StandingsShown + 1)));
        }

        private static void Place(RectTransform r, Vector2 topLeft, Vector2 size)
        {
            r.anchorMin = r.anchorMax = new Vector2(0f, 1f); r.pivot = new Vector2(0f, 1f); r.anchoredPosition = topLeft; r.sizeDelta = size;
        }

        private TextMeshProUGUI Cell(RectTransform row, string text, float y, float width, Color c, TMP_FontAsset font, float size, TextAlignmentOptions al, float x)
        {
            var t = NewText("Cell", row, text, size, font, c, 4f, al);
            var r = t.rectTransform; r.anchorMin = new Vector2(0f, 0f); r.anchorMax = new Vector2(0f, 1f); r.pivot = new Vector2(0f, 0.5f);
            r.anchoredPosition = new Vector2(x, y); r.sizeDelta = new Vector2(width, 0f);
            return t;
        }

        /// <summary>Fills the standings from what this machine saw of the match. Returns how many players are listed.</summary>
        private int FillStandings(BRMatchCoordinator c)
        {
            foreach (Transform t in standingsRows) Destroy(t.gameObject);
            standingsFade.Clear();
            var lp = c.LocalParticipant;
            var table = MatchStandings.Table(winnerName, lp != null ? lp.DisplayName : "");
            int me = table.FindIndex(r => r.Local);
            // the top of the table; when the player finished below it, the last line is theirs (after a gap)
            var shown = new List<int>();
            for (int i = 0; i < table.Count && shown.Count < StandingsShown; i++) shown.Add(i);
            bool cut = me >= StandingsShown;
            if (cut) { shown.RemoveAt(shown.Count - 1); shown.Add(-1); shown.Add(me); }
            float y = 0f;
            foreach (int i in shown)
            {
                var row = NewRect("Row", standingsRows, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, y), new Vector2(0f, i < 0 ? 22f : 32f));
                y -= i < 0 ? 22f : 34f;
                var fade = row.gameObject.AddComponent<CanvasGroup>(); fade.alpha = 0f; standingsFade.Add(fade);
                if (i < 0) { Cell(row, "\u2022  \u2022  \u2022", 0f, 200f, Faint, fontSemi, 12, TextAlignmentOptions.Left, 70f); continue; }
                var r = table[i];
                if (r.Local)
                {
                    var hl = NewImage("Mine", row, Railbound.UI.Kit.RBTheme.FadeRight, Railbound.UI.Kit.RBTheme.SignalSoft); Stretch(hl.rectTransform);   // you: amber edge and wash
                    var bar = NewImage("Bar", row, px, Railbound.UI.Kit.RBTheme.Signal); var br = bar.rectTransform;
                    br.anchorMin = new Vector2(0f, 0f); br.anchorMax = new Vector2(0f, 1f); br.pivot = new Vector2(0f, 0.5f); br.anchoredPosition = Vector2.zero; br.sizeDelta = new Vector2(3f, 0f);
                }
                else if ((i & 1) == 0)
                {
                    var zebra = NewImage("Band", row, px, new Color(1f, 1f, 1f, 0.035f)); Stretch(zebra.rectTransform);
                }
                Color placeColor = r.Winner ? Gold : (r.Local ? Color.white : Dim);
                Cell(row, r.Place > 0 ? "#" + r.Place : "-", 0f, 50f, placeColor, fontBold, 20, TextAlignmentOptions.Left, 18f);
                var name = Cell(row, r.Name.ToUpperInvariant(), 0f, 220f, r.Local || r.Winner ? Color.white : new Color(1f, 1f, 1f, 0.82f), r.Local ? fontBold : fontSemi, 19, TextAlignmentOptions.Left, 70f);
                name.overflowMode = TextOverflowModes.Ellipsis;
                Cell(row, r.Kills.ToString(), 0f, 70f, r.Kills > 0 ? Color.white : Faint, fontBold, 20, TextAlignmentOptions.Right, 300f);
            }
            standingsCount.text = table.Count + " PLAYERS";
            // the panel ends under the last row
            var panel = (RectTransform)standingsRows.parent;
            panel.sizeDelta = new Vector2(panel.sizeDelta.x, 78f - y + 14f);
            return table.Count;
        }

        // the rest of the game's screen UI (weapon and ammo, minimap, zone, objective markers) would show through the results
        private void HideOtherScreens()
        {
            if (feedRoot != null) feedRoot.gameObject.SetActive(false);   // the last kill would stay over the standings
            foreach (var cv in FindObjectsByType<Canvas>(FindObjectsSortMode.None))
            {
                if (cv == null || !cv.enabled || !cv.isRootCanvas || cv == canvas || cv.renderMode == RenderMode.WorldSpace) continue;
                cv.enabled = false;
            }
        }

        /// <summary>Test aid: the results screen is up and the standings have come in.</summary>
        public bool ResultsShown => endShown && endGroup != null && endGroup.alpha > 0.99f && Time.unscaledTime - endShownAt > 0.5f + standingsFade.Count * 0.06f + 0.4f;

        /// <summary>Test aid: the standings as shown, one line per row.</summary>
        public string StandingsText()
        {
            var sb = new System.Text.StringBuilder();
            foreach (Transform row in standingsRows)
            {
                var cells = row.GetComponentsInChildren<TextMeshProUGUI>();
                sb.AppendLine(string.Join(" | ", System.Array.ConvertAll(cells, t => t.text)) + (row.Find("Mine") != null ? "   <- you" : ""));
            }
            return sb.ToString();
        }

        private TextMeshProUGUI ResultTile(RectTransform parent, string label, float x)
        {
            var tile = NewRect(label + " Tile", parent, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(x, -118), new Vector2(210, 100));
            var bg = NewImage("Bg", tile, px, Railbound.UI.Kit.RBTheme.Ink); Stretch(bg.rectTransform);
            var edge = NewImage("Edge", tile, px, Railbound.UI.Kit.RBTheme.LineStrong); var er = edge.rectTransform;
            er.anchorMin = new Vector2(0f, 1f); er.anchorMax = new Vector2(1f, 1f); er.pivot = new Vector2(0.5f, 1f); er.anchoredPosition = Vector2.zero; er.sizeDelta = new Vector2(0f, 2f);
            var value = NewText("Value", tile, "", 48, fontBold, Color.white, 2f, TextAlignmentOptions.Center);
            var vr = value.rectTransform; vr.anchorMin = vr.anchorMax = new Vector2(0.5f, 0.5f); vr.pivot = new Vector2(0.5f, 0.5f); vr.anchoredPosition = new Vector2(0, 12); vr.sizeDelta = new Vector2(200, 60);
            var lab = NewText("Label", tile, label, 14, fontSemi, Dim, 10f, TextAlignmentOptions.Center);
            var lr = lab.rectTransform; lr.anchorMin = lr.anchorMax = new Vector2(0.5f, 0.5f); lr.pivot = new Vector2(0.5f, 0.5f); lr.anchoredPosition = new Vector2(0, -32); lr.sizeDelta = new Vector2(200, 22);
            return value;
        }

        private Button ResultButton(RectTransform parent, string label, Vector2 pos, bool primary, UnityEngine.Events.UnityAction onClick, Vector2? size = null, float fontSize = 22f)
        {
            var r = NewRect(label + " Button", parent, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), pos, size ?? new Vector2(320, 58));
            // RB UI Kit: the primary action is amber with dark text, the others ink
            var bg = NewImage("Bg", r, px, primary ? Railbound.UI.Kit.RBTheme.Signal : Railbound.UI.Kit.RBTheme.InkRaised); Stretch(bg.rectTransform);
            bg.raycastTarget = true;
            var btn = r.gameObject.AddComponent<Button>();
            btn.targetGraphic = bg;
            var colors = btn.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = primary ? new Color(1.12f, 1.1f, 1.06f, 1f) : new Color(1.6f, 1.6f, 1.6f, 1f);
            colors.pressedColor = primary ? new Color(0.88f, 0.84f, 0.78f, 1f) : new Color(2.2f, 2.2f, 2.2f, 1f);
            colors.fadeDuration = 0.08f;
            btn.colors = colors;
            btn.onClick.AddListener(onClick);
            var txt = NewText("Label", r, label, fontSize, fontBold, primary ? Railbound.UI.Kit.RBTheme.OnSignal : Railbound.UI.Kit.RBTheme.Text, 8f, TextAlignmentOptions.Center);
            Stretch(txt.rectTransform);
            return btn;
        }

        private TextMeshProUGUI StatBlock(RectTransform parent, string label, Vector2 pos, out RectTransform rect)
        {
            var num = NewText(label + "Num", parent, "0", 58, fontBold, Color.white, 2f, TextAlignmentOptions.Center);
            rect = num.rectTransform;
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 1f); rect.pivot = new Vector2(0.5f, 1f); rect.anchoredPosition = new Vector2(pos.x, -0); rect.sizeDelta = new Vector2(160, 66);
            var lab = NewText(label + "Label", parent, label, 14, fontSemi, Dim, 10f, TextAlignmentOptions.Center);
            var lr = lab.rectTransform; lr.anchorMin = lr.anchorMax = new Vector2(0.5f, 1f); lr.pivot = new Vector2(0.5f, 1f); lr.anchoredPosition = new Vector2(pos.x, -58); lr.sizeDelta = new Vector2(160, 20);
            return num;
        }

        // ================================================================= helpers
        private static string Mmss(float s)
        {
            int m = Mathf.FloorToInt(s / 60f); int sec = Mathf.FloorToInt(s % 60f);
            return m.ToString("00") + ":" + sec.ToString("00");
        }

        private static TMP_FontAsset FindFont(string namePart)
        {
            foreach (var f in Resources.FindObjectsOfTypeAll<TMP_FontAsset>()) if (f != null && f.name.Contains(namePart)) return f;
            return null;
        }

        private static Sprite MakePixel()
        {
            var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var cols = new Color32[16]; for (int i = 0; i < cols.Length; i++) cols[i] = new Color32(255, 255, 255, 255);
            tex.SetPixels32(cols); tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 100f);
        }

        // vertical fade: transparent at the top, solid at the bottom
        private static Sprite MakeGradient()
        {
            var tex = new Texture2D(2, 64, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var cols = new Color32[2 * 64];
            for (int y = 0; y < 64; y++) { byte a = (byte)Mathf.RoundToInt(Mathf.SmoothStep(0f, 1f, 1f - y / 63f) * 255f); cols[y * 2] = cols[y * 2 + 1] = new Color32(255, 255, 255, a); }
            tex.SetPixels32(cols); tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, 2, 64), new Vector2(0.5f, 0.5f), 100f);
        }

        private static RectTransform NewRect(string name, Transform parent, Vector2 amin, Vector2 amax, Vector2 pivot, Vector2 pos, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform)); go.transform.SetParent(parent, false);
            var r = (RectTransform)go.transform; r.anchorMin = amin; r.anchorMax = amax; r.pivot = pivot; r.anchoredPosition = pos; r.sizeDelta = size;
            return r;
        }

        private static Image NewImage(string name, Transform parent, Sprite s, Color c)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image)); go.transform.SetParent(parent, false);
            var i = go.GetComponent<Image>(); i.sprite = s; i.color = c; i.raycastTarget = false;
            return i;
        }

        private static TextMeshProUGUI NewText(string name, Transform parent, string text, float size, TMP_FontAsset font, Color c, float spacing, TextAlignmentOptions al)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI)); go.transform.SetParent(parent, false);
            var t = go.GetComponent<TextMeshProUGUI>(); t.font = font; t.text = text; t.fontSize = size; t.color = c; t.characterSpacing = spacing; t.alignment = al;
            t.raycastTarget = false; t.enableWordWrapping = false; t.overflowMode = TextOverflowModes.Overflow;
            return t;
        }

        private static void Stretch(RectTransform r) { r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one; r.offsetMin = Vector2.zero; r.offsetMax = Vector2.zero; }

        // a horizontal band that fades out to the sides and to top and bottom (a shadow behind centred words)
        private static Sprite softBand;
        private static Sprite SoftBand()
        {
            if (softBand != null) return softBand;
            const int W = 64, Hh = 32;
            var tex = new Texture2D(W, Hh, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[W * Hh];
            for (int y = 0; y < Hh; y++)
                for (int x = 0; x < W; x++)
                {
                    float u = Mathf.Abs((x + 0.5f) / W * 2f - 1f), v = Mathf.Abs((y + 0.5f) / Hh * 2f - 1f);
                    float a = Mathf.Clamp01(1f - u * u) * Mathf.Clamp01(1f - v * v);
                    px[y * W + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
            tex.SetPixels32(px); tex.Apply();
            softBand = Sprite.Create(tex, new Rect(0, 0, W, Hh), new Vector2(0.5f, 0.5f), 100f);
            return softBand;
        }
    }
}
