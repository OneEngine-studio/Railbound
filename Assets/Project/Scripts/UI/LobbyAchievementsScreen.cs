using System;
using System.Collections.Generic;
using Railbound.Store;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Railbound.UI
{
    /// <summary>
    /// ACHIEVEMENTS: what the server has unlocked for this account (RPC railbound_achievements), with the real progress toward the rest.
    /// Left: the count and its bar, coins earned, server-counted play time and the account (a OneEngine account shows them in the
    /// launcher; a guest can link one here). Right: a tile per achievement, hidden ones masked until unlocked. Nothing here can unlock
    /// anything: unlocks come from match reports and the profile on the server.
    /// </summary>
    public class LobbyAchievementsScreen : LobbyMenuScreen
    {
        protected override string Title => "ACHIEVEMENTS";
        protected override string Subtitle => "UNLOCKED BY THE SERVER FROM YOUR MATCHES AND PROGRESS";
        protected override int NavIndex => -1;
        protected override string Hints => "R  REFRESH      MOUSE WHEEL  SCROLL      ESC  BACK";

        private const int Cols = 3;
        private const float TileW = 356f, TileH = 156f, Gap = 14f;

        private static readonly Dictionary<string, string> Icons = new Dictionary<string, string>
        {
            { "boot", "UI/Lobby/Icon_TaskClipboard" }, { "crosshair", "UI/Lobby/Icon_DiamondCrosshair" }, { "crown", "UI/Icons/Icon_Emblem" },
            { "podium", "UI/Lobby/Icon_TabLeaderboard" }, { "flame", "UI/Lobby/Icon_TabStrikers" }, { "skull", "UI/Lobby/Icon_TabStrikers" },
            { "shield", "UI/Icons/Icon_Shield" }, { "ticket", "UI/Lobby/Icon_TaskClipboard" }, { "medal", "UI/Icons/Icon_CheckHex" },
            { "chevrons", "UI/Lobby/Icon_TabRanked" }, { "users", "UI/Lobby/Icon_SquadPeople" }, { "pass", "UI/Icons/Icon_CallingCard" },
            { "gun", "UI/Lobby/Icon_TabLoadout" }, { "clock", "UI/Icons/Icon_Timer" }, { "ghost", "UI/Icons/Icon_Sticker" },
        };

        private TextMeshProUGUI countText, totalText, coinsText, playText, accountTitle, accountBody, stateText;
        private Image countFill;
        private RectTransform grid, view, stateBox, spinner, linkButton;
        private ScrollRect scroll;
        private bool loading;
        private int request;

        protected override void BuildContent(RectTransform c)
        {
            // ---- left: the summary
            var sum = Img("Summary", c, Panel); Place(sum.rectTransform, new Vector2(-580f, -30f), new Vector2(600f, 720f));
            var sr = sum.rectTransform;
            TopEdge(sr, Accent);
            LabelL(sr, "UNLOCKED", 13, true, Faint, -260f, 316f, 300f).characterSpacing = 6f;
            countText = LabelL(sr, "-", 96, true, Color.white, -264f, 236f, 300f, 110f);
            totalText = LabelL(sr, "", 30, true, Dim, -264f + 0f, 236f, 520f, 110f);
            totalText.alignment = TextAlignmentOptions.BottomLeft;
            countFill = Bar(sr, new Vector2(0f, 160f), new Vector2(520f, 6f), 0f, Accent);

            var r1 = Img("Rule", sr, Line); Place(r1.rectTransform, new Vector2(0f, 110f), new Vector2(520f, 1f));
            Icon(sr, "UI/Lobby/Icon_GameMoney_G", new Vector2(-246f, 64f), new Vector2(26f, 26f), Dim);
            LabelL(sr, "COINS FROM ACHIEVEMENTS", 13, true, Faint, -220f, 76f, 400f).characterSpacing = 5f;
            coinsText = LabelL(sr, "-", 26, true, Color.white, -220f, 48f, 400f, 34f);
            Icon(sr, "UI/Icons/Icon_Timer", new Vector2(-246f, -6f), new Vector2(26f, 26f), Dim);
            LabelL(sr, "PLAY TIME (COUNTED BY THE SERVER)", 13, true, Faint, -220f, 6f, 440f).characterSpacing = 5f;
            playText = LabelL(sr, "-", 26, true, Color.white, -220f, -22f, 400f, 34f);

            var r2 = Img("Rule", sr, Line); Place(r2.rectTransform, new Vector2(0f, -70f), new Vector2(520f, 1f));
            LabelL(sr, "ACCOUNT", 13, true, Faint, -260f, -102f, 300f).characterSpacing = 6f;
            accountTitle = LabelL(sr, "", 22, true, Color.white, -260f, -136f, 520f, 30f);
            accountBody = LabelL(sr, "", 16, false, Dim, -260f, -196f, 520f, 80f);
            accountBody.enableWordWrapping = true; accountBody.alignment = TextAlignmentOptions.TopLeft; accountBody.characterSpacing = 1f;
            linkButton = (RectTransform)MakeButton(sr, "LINK ONEENGINE ACCOUNT", new Vector2(0f, -300f), new Vector2(520f, 52f), true, OpenLink).transform;
            StaggerIn(sr, 0.08f);

            // ---- right: the tiles
            var list = Img("List", c, Panel); Place(list.rectTransform, new Vector2(320f, -30f), new Vector2(1120f, 720f));
            var lr = list.rectTransform;
            TopEdge(lr, new Color(1f, 1f, 1f, 0.5f));
            view = NewRect("View", lr, new Vector2(0.5f, 0.5f), new Vector2(1100f, 690f), new Vector2(0f, -6f));
            var hit = Img("Hit", view, new Color(0f, 0f, 0f, 0f)); Stretch(hit.rectTransform); hit.raycastTarget = true;
            view.gameObject.AddComponent<RectMask2D>();
            grid = NewRect("Tiles", view, new Vector2(0.5f, 1f), new Vector2(1100f, 0f), Vector2.zero);
            grid.pivot = new Vector2(0.5f, 1f); grid.anchoredPosition = Vector2.zero;
            scroll = view.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = view; scroll.content = grid; scroll.horizontal = false; scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped; scroll.scrollSensitivity = 36f;
            stateBox = NewRect("State", lr, new Vector2(0.5f, 0.5f), new Vector2(900f, 140f), new Vector2(0f, 20f));
            spinner = Spinner(stateBox, new Vector2(0f, 30f), 40f);
            stateText = LabelC(stateBox, "", 16, true, Dim, new Vector2(0f, -24f), new Vector2(880f, 50f));
            stateText.enableWordWrapping = true; stateText.characterSpacing = 3f;
            StaggerIn(lr, 0.12f);
        }

        private void TopEdge(RectTransform r, Color c)
        {
            var e = Img("Edge", r, c);
            var er = e.rectTransform; er.anchorMin = new Vector2(0f, 1f); er.anchorMax = new Vector2(1f, 1f); er.pivot = new Vector2(0.5f, 1f); er.anchoredPosition = Vector2.zero; er.sizeDelta = new Vector2(0f, 3f);
        }

        protected override void OnOpened()
        {
            if (AuthenticationService.Instance != null)
            {
                AuthenticationService.Instance.AccountInfoChanged -= ShowAccount;
                AuthenticationService.Instance.AccountInfoChanged += ShowAccount;
            }
            ShowAccount();
            ShowPlaytime();
            PlaytimeHeartbeat.Updated -= ShowPlaytime; PlaytimeHeartbeat.Updated += ShowPlaytime;
            Load();
        }

        protected override void OnClosing()
        {
            PlaytimeHeartbeat.Updated -= ShowPlaytime;
            if (AuthenticationService.Instance != null) AuthenticationService.Instance.AccountInfoChanged -= ShowAccount;
        }

        protected override void OnKeys()
        {
            if (Input.GetKeyDown(KeyCode.R) && !loading) { UISfx.Play(UISfx.Kind.Click); Load(); }
        }

        private async void Load()
        {
            int id = ++request;
            loading = true;
            if (AchievementService.Last == null) ShowState("LOADING ACHIEVEMENTS", true);
            else Fill(AchievementService.Last);
            var r = await AchievementService.LoadAsync();
            if (this == null || id != request) return;
            loading = false;
            if (!r.ok)
            {
                if (AchievementService.Last == null) ShowState(r.error == "offline" ? "OFFLINE  -  SIGN IN TO SEE YOUR ACHIEVEMENTS" : "ACHIEVEMENTS COULD NOT BE LOADED  -  PRESS R TO TRY AGAIN", false);
                else Toast("COULD NOT REFRESH ACHIEVEMENTS", true);
                return;
            }
            Fill(r);
            if (r.newlyUnlocked.Count > 0) Toast("UNLOCKED: " + string.Join(", ", r.newlyUnlocked).ToUpperInvariant(), false, UISfx.Kind.Reward);
        }

        private void ShowState(string text, bool busy)
        {
            stateBox.gameObject.SetActive(true);
            spinner.gameObject.SetActive(busy);
            stateText.text = text;
        }

        private void Fill(AchievementService.Result r)
        {
            stateBox.gameObject.SetActive(false);
            countText.text = r.unlocked.ToString();
            float w = countText.GetPreferredValues(countText.text).x;
            totalText.text = "/ " + r.total;
            totalText.rectTransform.anchoredPosition = new Vector2(-264f + w + 14f + 260f, 222f);
            countFill.rectTransform.anchorMax = new Vector2(r.total > 0 ? r.unlocked / (float)r.total : 0f, 1f);
            long coins = 0;
            foreach (var a in r.items) if (a.unlocked) coins += a.coins;
            coinsText.text = N(coins);

            for (int i = grid.childCount - 1; i >= 0; i--) Destroy(grid.GetChild(i).gameObject);
            // unlocked first (newest first), then the rest by how close they are
            var items = new List<AchievementService.Item>(r.items);
            items.Sort((a, b) =>
            {
                if (a.unlocked != b.unlocked) return a.unlocked ? -1 : 1;
                if (a.unlocked) return b.unlockedAt.CompareTo(a.unlockedAt);
                if (a.hidden != b.hidden) return a.hidden ? 1 : -1;
                return (b.progress / (float)Math.Max(1, b.goal)).CompareTo(a.progress / (float)Math.Max(1, a.goal));
            });
            int rows = (items.Count + Cols - 1) / Cols;
            grid.sizeDelta = new Vector2(1100f, rows * (TileH + Gap) + Gap);
            float x0 = -(Cols * TileW + (Cols - 1) * Gap) * 0.5f + TileW * 0.5f;
            for (int i = 0; i < items.Count; i++)
            {
                var tile = Tile(items[i]);
                tile.anchorMin = tile.anchorMax = new Vector2(0.5f, 1f);
                tile.anchoredPosition = new Vector2(x0 + (i % Cols) * (TileW + Gap), -Gap - TileH * 0.5f - (i / Cols) * (TileH + Gap));
            }
        }

        private RectTransform Tile(AchievementService.Item a)
        {
            bool locked = !a.unlocked;
            bool masked = locked && a.hidden;
            var bg = Img(a.id, grid, locked ? new Color(1f, 1f, 1f, 0.035f) : PanelHi);
            var r = bg.rectTransform; r.sizeDelta = new Vector2(TileW, TileH);
            if (!locked)
            {
                var wash = Img("Wash", r, Kit.RBTheme.SignalSoft); wash.sprite = Kit.RBTheme.FadeRight; Stretch(wash.rectTransform);
                var edge = Img("Edge", r, Accent);
                var er = edge.rectTransform; er.anchorMin = new Vector2(0f, 0f); er.anchorMax = new Vector2(0f, 1f); er.pivot = new Vector2(0f, 0.5f); er.sizeDelta = new Vector2(3f, 0f); er.anchoredPosition = Vector2.zero;
            }
            else Outline(r, Line, 1f);

            // the emblem: a square plate with the icon, amber when unlocked
            var plate = Img("Plate", r, locked ? new Color(1f, 1f, 1f, 0.06f) : Kit.RBTheme.WithAlpha(Accent, 0.18f));
            Place(plate.rectTransform, new Vector2(-TileW * 0.5f + 50f, 22f), new Vector2(68f, 68f));
            string icon = masked ? "UI/Icons/Icon_Locked" : (Icons.TryGetValue(a.icon ?? "", out var p) ? p : "UI/Icons/Icon_Emblem");
            Icon(plate.rectTransform, icon, Vector2.zero, new Vector2(38f, 38f), locked ? Faint : Accent);

            float left = -TileW * 0.5f + 100f, width = TileW - 116f;
            var name = LabelL(r, (a.name ?? "").ToUpperInvariant(), 17, true, locked ? Dim : Color.white, left, 48f, width, 24f);
            name.characterSpacing = 3f; name.overflowMode = TextOverflowModes.Ellipsis;
            var desc = LabelL(r, a.description ?? "", 14, false, locked ? Faint : Dim, left, 12f, width, 40f);
            desc.enableWordWrapping = true; desc.alignment = TextAlignmentOptions.TopLeft; desc.characterSpacing = 0.5f;
            desc.rectTransform.anchoredPosition = new Vector2(left + width * 0.5f, 6f);

            if (a.unlocked)
            {
                string when = a.unlockedAt > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(a.unlockedAt).ToLocalTime().ToString("d MMM yyyy").ToUpperInvariant() : "";
                LabelL(r, "UNLOCKED  " + when, 12, true, Accent, -TileW * 0.5f + 20f, -52f, 240f).characterSpacing = 4f;
            }
            else if (!masked)
            {
                Bar(r, new Vector2(-TileW * 0.5f + 20f + 120f, -46f), new Vector2(240f, 4f), a.goal > 0 ? a.progress / (float)a.goal : 0f, Color.white);
                LabelL(r, Progress(a), 12, true, Dim, -TileW * 0.5f + 20f, -62f, 240f).characterSpacing = 3f;
            }
            else LabelL(r, "KEEP PLAYING", 12, true, Faint, -TileW * 0.5f + 20f, -52f, 240f).characterSpacing = 4f;
            if (a.coins > 0)
            {
                var c = LabelR(r, "+" + N(a.coins), 15, true, locked ? Faint : Color.white, TileW * 0.5f - 18f, -52f, 90f);
                c.characterSpacing = 2f;
                Icon(r, "UI/Lobby/Icon_GameMoney_G", new Vector2(TileW * 0.5f - 18f - c.GetPreferredValues().x - 14f, -52f), new Vector2(18f, 18f), locked ? Faint : Dim);
            }
            return r;
        }

        private static string Progress(AchievementService.Item a)
        {
            if (a.id == "playtime_10h") return (a.progress / 3600) + "H / " + (a.goal / 3600) + "H";
            if (a.id == "survive_15") return (a.progress / 60) + " / " + (a.goal / 60) + " MIN";
            return N(a.progress) + " / " + N(a.goal);
        }

        private void ShowPlaytime()
        {
            if (playText == null) return;
            long s = PlaytimeHeartbeat.TotalSeconds;
            playText.text = s < 0 ? "-" : (s / 3600) + "H " + ((s % 3600) / 60).ToString("00") + "M";
        }

        private void ShowAccount()
        {
            var auth = AuthenticationService.Instance;
            if (accountTitle == null || auth == null) return;
            bool store = auth.IsStoreAccount;
            accountTitle.text = store ? "ONEENGINE  |  " + (auth.DisplayName ?? "").ToUpperInvariant() : "GUEST ON THIS PC";
            accountTitle.color = store ? Accent : Color.white;
            accountBody.text = store
                ? "Your achievements and play time also show in the OneEngine launcher."
                : OneEngineApi.Available
                    ? "Link a OneEngine account to keep this profile on any PC and see your achievements in the OneEngine launcher."
                    : "Start Railbound from the OneEngine launcher to play with a OneEngine account.";
            linkButton.gameObject.SetActive(!store && OneEngineApi.Available);
        }

        /// <summary>Test aid (StoreShotAid): what the LINK ONEENGINE ACCOUNT button does.</summary>
        public void TestOpenLink() => OpenLink();

        private void OpenLink()
        {
            var p = OneEngineSignInPanel.CreateForLink();
            p.Finished += linked =>
            {
                if (!linked) return;
                Toast("ONEENGINE ACCOUNT LINKED", false, UISfx.Kind.Reward);
                ShowAccount();
                Load();
            };
            p.ShowChoice();
        }
    }
}
