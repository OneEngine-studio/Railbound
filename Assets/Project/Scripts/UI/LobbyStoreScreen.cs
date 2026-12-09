using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Railbound.UI
{
    /// <summary>
    /// The STORE menu. OPERATORS lists the operators (skins) with their role and skills: buy with coins, EQUIP picks one for the lobby and
    /// the match. CURRENCY sells coin packs for real money: BUY opens Stripe's own payment page in the browser (no card ever reaches the
    /// game), and the coins arrive once the server has Stripe's confirmation (watched here while the page is open, and on every lobby
    /// load). Weapons and Bundles show an honest COMING SOON panel.
    /// </summary>
    public class LobbyStoreScreen : LobbyMenuScreen
    {
        protected override string Title => "STORE";
        protected override string Subtitle => "OPERATORS & ARSENAL";
        protected override int NavIndex => 5;
        protected override string Hints => "A D  CHANGE TAB      ESC  BACK";

        private static readonly string[] TabNames = { "OPERATORS", "WEAPONS", "BUNDLES", "CURRENCY" };
        private static readonly string[] SoonText =
        {
            "",
            "Weapon skins and attachments will appear here when the store opens.",
            "Bundles of operators, looks and weapons will appear here when the store opens.",
            "",
        };

        private readonly List<Image> tabBg = new List<Image>();
        private readonly List<TextMeshProUGUI> tabLabel = new List<TextMeshProUGUI>();
        private RectTransform body;
        private int tab;
        private float fade;
        private bool subscribed;
        private bool buyBusy;
        private string statusMessage = "";
        private int page;
        private const int MaxCols = 7;

        // coin packs
        private List<PlayerProgression.CoinPack> packs;
        private bool packsEnabled, packsLoading, checkoutBusy;
        private string packsStatus = "", coinMessage = "";
        private float watchUntil, nextClaim;

        protected override void BuildContent(RectTransform c)
        {
            BuildTabs(c, TabNames, -880f, 360f, 220f, SetTab, tabBg, tabLabel);
            body = NewRect("Body", c, new Vector2(0.5f, 0.5f), new Vector2(1760f, 780f), new Vector2(0f, -30f));
        }

        protected override void OnOpened()
        {
            tab = 0;
            page = 0;
            statusMessage = "";
            var preview = LobbyCharacterPreviewManager.Instance;
            if (preview != null && !subscribed) { preview.OnOperatorChanged += OnOperatorChanged; subscribed = true; }
            PlayerProgression.Changed -= OnCoinsChanged; PlayerProgression.Changed += OnCoinsChanged;
            Refresh();
        }

        private void OnCoinsChanged() { if (IsOpen && (tab == 0 || tab == 3)) Refresh(false); }

        private void OnDisable() { Unsubscribe(); }
        protected override void OnDestroy() { Unsubscribe(); base.OnDestroy(); }
        private void Unsubscribe()
        {
            var preview = LobbyCharacterPreviewManager.Instance;
            if (preview != null && subscribed) preview.OnOperatorChanged -= OnOperatorChanged;
            subscribed = false;
            PlayerProgression.Changed -= OnCoinsChanged;
        }

        private void OnOperatorChanged(OperatorDefinition op) { if (IsOpen && tab == 0) Refresh(false); }

        protected override void OnKeys()
        {
            if (Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.A) || Input.GetKeyDown(KeyCode.Q)) SetTab(tab - 1);
            else if (Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.D) || Input.GetKeyDown(KeyCode.E)) SetTab(tab + 1);
        }

        protected override void OnTick()
        {
            WatchPurchase();
            if (fade >= 1f) return;
            fade = Mathf.MoveTowards(fade, 1f, Time.unscaledDeltaTime * 4f);
            float e = 1f - (1f - fade) * (1f - fade);
            // staggered entrance that always ends with EVERY card opaque: each card starts `step` later and fades in over 1/1.7
            // of the run; with many cards the step shrinks so the whole entrance keeps the same length
            int n = body.childCount;
            float step = n > 1 ? Mathf.Min(0.082f, 0.5f / (n - 1)) : 0f;
            float run = e * (1f + step * (n - 1));
            for (int i = 0; i < n; i++)
            {
                var item = (RectTransform)body.GetChild(i);
                var g = item.GetComponent<CanvasGroup>();
                if (g != null) g.alpha = Mathf.Clamp01((run - i * step) * 1.7f);
            }
        }

        private void SetTab(int t)
        {
            t = Mathf.Clamp(t, 0, TabNames.Length - 1);
            if (t == tab) return;
            tab = t;
            Refresh();
        }

        private void Refresh(bool animate = true)
        {
            MarkTabs(tabBg, tabLabel, tab);
            for (int i = body.childCount - 1; i >= 0; i--) Destroy(body.GetChild(i).gameObject);
            if (tab == 0) BuildOperators(); else if (tab == 3) BuildCurrency(); else BuildSoon();
            fade = animate ? 0f : 1f;
            if (!animate) for (int i = 0; i < body.childCount; i++) { var g = body.GetChild(i).GetComponent<CanvasGroup>(); if (g != null) g.alpha = 1f; }
        }

        // ---------------- operators (real) ----------------
        private void BuildOperators()
        {
            var preview = LobbyCharacterPreviewManager.Instance;
            int n = preview != null ? preview.TotalOperators : 0;
            if (n == 0) { BuildSoon("NO OPERATORS FOUND"); return; }

            // what the player must know about their money: nothing for a normal online profile, a clear warning for the others
            string mode = PlayerProgression.ModeLabel;
            if (!string.IsNullOrEmpty(mode))
                LabelC(body, mode + (PlayerProgression.IsLocalOnly ? "   -   PURCHASES ARE NOT SAVED ONLINE" : "   -   PURCHASES NEED A CONNECTION"), 14, true, new Color(1f, 0.78f, 0.25f, 1f), new Vector2(0f, 372f), new Vector2(1500f, 24f));
            if (!string.IsNullOrEmpty(statusMessage))
                LabelC(body, statusMessage, 16, true, Color.white, new Vector2(0f, -374f), new Vector2(1500f, 26f));

            // up to 5 operators: one row of tall cards; more: two rows, as many columns as that needs (up to 7), and pages past 14
            const float gap = 20f;
            int cols = n <= 5 ? n : Mathf.Clamp((n + 1) / 2, 5, MaxCols);
            int perPage = n <= 5 ? n : cols * 2;
            int pages = (n + perPage - 1) / perPage;
            page = Mathf.Clamp(page, 0, pages - 1);
            int first = page * perPage, shown = Mathf.Min(perPage, n - first);
            int rows = n <= 5 ? 1 : 2;
            float cardW = Mathf.Min(336f, (body.sizeDelta.x - 120f * (pages > 1 ? 1 : 0) - (cols - 1) * gap) / cols);
            float cardH = rows == 1 ? 640f : 340f;   // two rows must fit between the tab strip and the hint line
            int usedCols = Mathf.Min(shown, cols);
            float totalW = usedCols * cardW + (usedCols - 1) * gap;
            float x0 = -totalW * 0.5f + cardW * 0.5f;
            float top = (rows * cardH + (rows - 1) * gap) * 0.5f;
            if (pages > 1) BuildPager(pages, totalW);

            for (int i = first; i < first + shown; i++)
            {
                var op = preview.GetOperator(i);
                if (op == null) continue;
                int col = (i - first) % cols, row = (i - first) / cols;
                var card = NewRect("Operator " + i, body, new Vector2(0.5f, 0.5f), new Vector2(cardW, cardH), new Vector2(x0 + col * (cardW + gap), top - cardH * 0.5f - row * (cardH + gap)));
                card.gameObject.AddComponent<CanvasGroup>().alpha = 0f;
                bool equipped = i == preview.EquippedOperatorIndex;
                bool owned = preview.IsOperatorOwned(i);
                int price = preview.PriceOf(i);
                int coins = PlayerProgression.Current.coins;
                int index = i;

                var frame = Img("Frame", card, equipped ? Accent : new Color(1f, 1f, 1f, 0.14f)); Stretch(frame.rectTransform);   // your operator: amber frame
                var bg = Img("Bg", card, Panel);
                bg.rectTransform.anchorMin = Vector2.zero; bg.rectTransform.anchorMax = Vector2.one; bg.rectTransform.offsetMin = new Vector2(3, 3); bg.rectTransform.offsetMax = new Vector2(-3, -3);

                float posterH = rows == 1 ? 250f : 100f;
                float posterY = cardH * 0.5f - 3f - posterH * 0.5f;
                var band = Img("Band", card, new Color(1f, 1f, 1f, 0.18f)); band.sprite = gradient;
                Place(band.rectTransform, new Vector2(0f, posterY), new Vector2(cardW - 6f, posterH));
                // the operator's portrait, taken from its own model in its own look (no painted art); initials only without one
                var portrait = OperatorPortraits.Get(i, Mathf.RoundToInt((cardW - 6f) * 2f), Mathf.RoundToInt(posterH * 2f));
                if (portrait == null) LabelC(card, Initials(op.displayName), rows == 1 ? 110 : 52, true, Color.white, new Vector2(0f, posterY), new Vector2(cardW - 20f, posterH));
                else
                {
                    var pr = NewRect("Portrait", card, new Vector2(0.5f, 0.5f), new Vector2(cardW - 6f, posterH), new Vector2(0f, posterY));
                    var raw = pr.gameObject.AddComponent<RawImage>(); raw.texture = portrait; raw.raycastTarget = false;
                    if (!owned) raw.color = new Color(0.55f, 0.55f, 0.55f, 1f);   // a locked operator is shown dimmed
                }
                var rule = Img("Rule", card, equipped ? Accent : new Color(1f, 1f, 1f, 0.5f)); Place(rule.rectTransform, new Vector2(0f, posterY - posterH * 0.5f), new Vector2(cardW - 6f, 3f));

                float y = posterY - posterH * 0.5f - 44f;
                var nm = LabelC(card, (op.displayName ?? "OPERATOR").ToUpperInvariant(), 26, true, Color.white, new Vector2(0f, y), new Vector2(cardW - 30f, 40f)); nm.characterSpacing = 6f;
                nm.enableAutoSizing = true; nm.fontSizeMin = 16f; nm.fontSizeMax = 26f;   // long names (VECTOR-08 SHADOW) on narrow cards
                y -= 32f;
                LabelC(card, (op.roleCategory ?? "").ToUpperInvariant(), 15, false, Dim, new Vector2(0f, y), new Vector2(cardW - 30f, 24f));

                if (rows == 1)
                {
                    y -= 50f;
                    SkillLine(card, "ACTIVE", op.activeSkillName, y); y -= 44f;
                    SkillLine(card, "PASSIVE", op.passiveSkillName, y); y -= 44f;
                    SkillLine(card, "ULTIMATE", op.ultimateSkillName, y);
                }

                var tag = Img("Tag", card, equipped ? Color.white : new Color(1f, 1f, 1f, 0.14f));
                var tg = tag.rectTransform; tg.anchorMin = tg.anchorMax = new Vector2(0f, 1f); tg.pivot = new Vector2(0f, 1f); tg.anchoredPosition = new Vector2(3f, -3f); tg.sizeDelta = new Vector2(equipped ? 130f : 120f, 30f);
                LabelC(tg, equipped ? "EQUIPPED" : owned ? "UNLOCKED" : "LOCKED", 13, true, equipped ? Color.black : Dim, Vector2.zero, new Vector2(116f, 26f));

                if (!owned)
                {
                    // locked: look at it first, then buy it with coins
                    bool onStage = i == preview.CurrentOperatorIndex;
                    var look = MakeButton(card, onStage ? "ON STAGE" : "PREVIEW", new Vector2(0f, -cardH * 0.5f + 122f), new Vector2(cardW - 40f, 36f), false, () => Equip(index), 13f);
                    if (onStage) { look.interactable = false; look.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.1f); look.GetComponentInChildren<TextMeshProUGUI>().color = Dim; }

                    bool canAfford = coins >= price;
                    var buy = MakeButton(card, canAfford ? "BUY   " + price.ToString("N0") + " COINS" : price.ToString("N0") + " COINS", new Vector2(0f, -cardH * 0.5f + 40f), new Vector2(cardW - 40f, 48f), canAfford, () => Buy(index));
                    if (buyBusy) { buy.interactable = false; }
                    if (!canAfford)
                    {
                        buy.interactable = false;
                        buy.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.1f);
                        buy.GetComponentInChildren<TextMeshProUGUI>().color = Dim;
                        LabelC(card, "NEED " + (price - coins).ToString("N0") + " MORE COINS", 12, false, Faint, new Vector2(0f, -cardH * 0.5f + 80f), new Vector2(cardW - 30f, 18f));
                    }
                }
                else
                {
                    var btn = MakeButton(card, equipped ? "EQUIPPED" : "EQUIP", new Vector2(0f, -cardH * 0.5f + 44f), new Vector2(cardW - 40f, 52f), !equipped, () => Equip(index));
                    if (equipped)
                    {
                        btn.interactable = false;
                        btn.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.1f);
                        btn.GetComponentInChildren<TextMeshProUGUI>().color = Dim;
                    }
                }
            }
        }

        // page arrows either side of the grid and "1 / 2" under it
        private void BuildPager(int pages, float gridW)
        {
            float x = gridW * 0.5f + 50f;
            var prev = MakeButton(body, "<", new Vector2(-x, 0f), new Vector2(56f, 120f), false, () => TurnPage(-1), 28f);
            var next = MakeButton(body, ">", new Vector2(x, 0f), new Vector2(56f, 120f), false, () => TurnPage(1), 28f);
            if (page == 0) Disable(prev);
            if (page == pages - 1) Disable(next);
            LabelC(body, (page + 1) + " / " + pages, 14, true, Dim, new Vector2(0f, -352f), new Vector2(200f, 22f));
        }

        private void Disable(Button b)
        {
            b.interactable = false;
            b.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.06f);
            b.GetComponentInChildren<TextMeshProUGUI>().color = Faint;
        }

        private void TurnPage(int delta) { page += delta; Refresh(); }
        /// <summary>Test aid (StoreShotAid): turn the operator grid like the pager does.</summary>
        public void TestTurnPage(int delta) => TurnPage(delta);
        /// <summary>Test aid (StoreShotAid): open a tab like its button does (3 = CURRENCY).</summary>
        public void TestSetTab(int t) => SetTab(t);

        private void SkillLine(RectTransform card, string kind, string skill, float y)
        {
            float x = -150f;
            LabelL(card, kind, 12, false, Faint, x, y + 12f, 300f);
            var s = LabelL(card, string.IsNullOrEmpty(skill) ? "-" : skill.ToUpperInvariant(), 16, true, Color.white, x, y - 8f, 300f);
            s.overflowMode = TextOverflowModes.Ellipsis;
        }

        private static string Initials(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "?";
            var parts = name.Split(new[] { ' ', '-', '_' }, System.StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return "?";
            if (parts.Length == 1) return parts[0].Substring(0, Mathf.Min(2, parts[0].Length)).ToUpperInvariant();
            return (parts[0].Substring(0, 1) + parts[parts.Length - 1].Substring(0, 1)).ToUpperInvariant();
        }

        private void Equip(int index)
        {
            var preview = LobbyCharacterPreviewManager.Instance;
            if (preview != null) preview.SelectOperator(index);   // raises OnOperatorChanged, which redraws the cards
        }

        private async void Buy(int index)
        {
            var preview = LobbyCharacterPreviewManager.Instance;
            if (preview == null || buyBusy) return;
            buyBusy = true;
            statusMessage = "BUYING...";
            Refresh(false);
            BuyResult result = BuyResult.Offline;
            try { result = await preview.BuyOperatorAsync(index); }   // the server decides; bought operators are equipped
            catch (System.Exception ex) { Debug.LogWarning("[Store] Purchase failed: " + ex.Message); }
            finally { buyBusy = false; }
            if (this == null) return;
            switch (result)
            {
                case BuyResult.Bought: statusMessage = "PURCHASED AND EQUIPPED"; break;
                case BuyResult.NotEnoughCoins: statusMessage = "NOT ENOUGH COINS"; break;
                case BuyResult.AlreadyOwned: statusMessage = "ALREADY OWNED"; break;
                case BuyResult.Busy: statusMessage = "ONE PURCHASE AT A TIME"; break;
                case BuyResult.Offline: statusMessage = "CAN'T REACH THE SERVER - NOTHING WAS CHARGED"; break;
                default: statusMessage = "NOT AVAILABLE"; break;
            }
            if (IsOpen && tab == 0) Refresh(false);
        }

        // ---------------- currency (real money) ----------------
        private void BuildCurrency()
        {
            var auth = AuthenticationService.Instance;
            if (auth == null || !auth.IsStoreAccount) { BuildNotice("SIGN IN WITH ONEENGINE", "Coins are bought with your OneEngine Store account. Sign in with it to buy coins."); return; }
            if (packs == null)
            {
                if (!packsLoading) _ = LoadPacksAsync();
                LabelC(body, "LOADING COIN PACKS...", 18, true, Dim, Vector2.zero, new Vector2(1200f, 30f));
                return;
            }
            if (packsStatus == "offline") { BuildNotice("CAN'T REACH THE SERVER", "The coin packs could not be loaded. Check your connection and open the tab again."); packs = null; return; }
            if (!packsEnabled || packs.Count == 0) { BuildNotice("PURCHASES ARE PAUSED", "Buying coins is not available right now. Nothing can be charged."); return; }

            int coins = PlayerProgression.Current.coins;
            var balance = LabelC(body, "YOUR BALANCE   " + coins.ToString("N0") + " COINS", 20, true, Color.white, new Vector2(0f, 340f), new Vector2(1500f, 30f)); balance.characterSpacing = 6f;

            const float gap = 24f, cardW = 380f, cardH = 470f;
            int n = packs.Count;
            float x0 = -(n * cardW + (n - 1) * gap) * 0.5f + cardW * 0.5f;
            for (int i = 0; i < n; i++)
            {
                var pack = packs[i];
                bool best = i == n - 1;
                var card = NewRect("Pack " + pack.id, body, new Vector2(0.5f, 0.5f), new Vector2(cardW, cardH), new Vector2(x0 + i * (cardW + gap), 30f));
                card.gameObject.AddComponent<CanvasGroup>().alpha = 0f;
                var frame = Img("Frame", card, best ? Accent : new Color(1f, 1f, 1f, 0.14f)); Stretch(frame.rectTransform);
                var bg = Img("Bg", card, Panel);
                bg.rectTransform.anchorMin = Vector2.zero; bg.rectTransform.anchorMax = Vector2.one; bg.rectTransform.offsetMin = new Vector2(3, 3); bg.rectTransform.offsetMax = new Vector2(-3, -3);
                var band = Img("Band", card, new Color(1f, 1f, 1f, 0.06f)); Place(band.rectTransform, new Vector2(0f, cardH * 0.5f - 120f), new Vector2(cardW - 6f, 234f));

                var amount = LabelC(card, pack.coins.ToString("N0"), 76, true, Color.white, new Vector2(0f, cardH * 0.5f - 105f), new Vector2(cardW - 30f, 90f)); amount.characterSpacing = 2f;
                LabelC(card, "COINS", 18, true, Dim, new Vector2(0f, cardH * 0.5f - 170f), new Vector2(cardW - 30f, 26f)).characterSpacing = 14f;
                var rule = Img("Rule", card, best ? Accent : new Color(1f, 1f, 1f, 0.5f)); Place(rule.rectTransform, new Vector2(0f, cardH * 0.5f - 237f), new Vector2(cardW - 6f, 3f));

                if (!string.IsNullOrEmpty(pack.bonus))
                {
                    var tag = Img("Bonus", card, best ? Accent : Color.white);
                    var tg = tag.rectTransform; tg.anchorMin = tg.anchorMax = new Vector2(1f, 1f); tg.pivot = new Vector2(1f, 1f); tg.anchoredPosition = new Vector2(-3f, -3f); tg.sizeDelta = new Vector2(110f, 30f);
                    LabelC(tg, pack.bonus + " BONUS", 13, true, Color.black, Vector2.zero, new Vector2(104f, 26f));
                }
                if (best)
                {
                    var tag = Img("Best", card, new Color(1f, 1f, 1f, 0.14f));
                    var tg = tag.rectTransform; tg.anchorMin = tg.anchorMax = new Vector2(0f, 1f); tg.pivot = new Vector2(0f, 1f); tg.anchoredPosition = new Vector2(3f, -3f); tg.sizeDelta = new Vector2(120f, 30f);
                    LabelC(tg, "BEST VALUE", 13, true, Dim, Vector2.zero, new Vector2(116f, 26f));
                }

                var price = LabelC(card, Price(pack), 40, true, Color.white, new Vector2(0f, -40f), new Vector2(cardW - 30f, 56f)); price.characterSpacing = 2f;
                LabelC(card, "ONE-TIME PURCHASE", 13, false, Faint, new Vector2(0f, -84f), new Vector2(cardW - 30f, 20f)).characterSpacing = 6f;
                string id = pack.id;
                var buy = MakeButton(card, checkoutBusy ? "OPENING..." : "BUY", new Vector2(0f, -cardH * 0.5f + 48f), new Vector2(cardW - 40f, 56f), true, () => _ = BuyCoinsAsync(id));
                if (checkoutBusy) buy.interactable = false;
            }

            string note = !string.IsNullOrEmpty(coinMessage) ? coinMessage
                : "Payments are handled by Stripe in your browser. Coins are added to this account after the payment is confirmed.";
            LabelC(body, note, 16, !string.IsNullOrEmpty(coinMessage), !string.IsNullOrEmpty(coinMessage) ? Color.white : Dim, new Vector2(0f, -300f), new Vector2(1500f, 26f));
            LabelC(body, "PRICES IN " + (packs[0].currency ?? "usd").ToUpperInvariant() + ".  COINS UNLOCK OPERATORS IN THE OPERATORS TAB.", 13, false, Faint, new Vector2(0f, -336f), new Vector2(1500f, 20f)).characterSpacing = 4f;
        }

        private static string Price(PlayerProgression.CoinPack p)
        {
            string sym = p.currency == "usd" ? "$" : p.currency == "eur" ? "\u20ac" : p.currency == "gbp" ? "\u00a3" : "";
            string amount = (p.amountCents / 100m).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
            return sym.Length > 0 ? sym + amount : amount + " " + p.currency.ToUpperInvariant();
        }

        private async System.Threading.Tasks.Task LoadPacksAsync()
        {
            packsLoading = true;
            var r = await PlayerProgression.CoinPacksAsync();
            packsLoading = false;
            if (this == null) return;
            packs = r.packs; packsEnabled = r.enabled; packsStatus = r.status;
            if (IsOpen && tab == 3) Refresh();
        }

        private async System.Threading.Tasks.Task BuyCoinsAsync(string packId)
        {
            if (checkoutBusy) return;
            checkoutBusy = true;
            coinMessage = "";
            Refresh(false);
            var r = await PlayerProgression.CoinCheckoutAsync(packId);
            checkoutBusy = false;
            if (this == null) return;
            if (r.status == "ok" && !string.IsNullOrEmpty(r.url) && r.url.StartsWith("https://checkout.stripe.com/", System.StringComparison.Ordinal))
            {
                Application.OpenURL(r.url);
                coinMessage = "COMPLETE THE PAYMENT IN YOUR BROWSER. YOUR COINS APPEAR HERE WHEN IT IS CONFIRMED.";
                watchUntil = Time.unscaledTime + 15f * 60f;
                nextClaim = Time.unscaledTime + 5f;
            }
            else coinMessage = (string.IsNullOrEmpty(r.message) ? "THE PAYMENT PAGE COULD NOT BE OPENED. NOTHING WAS CHARGED." : r.message.ToUpperInvariant());
            if (IsOpen && tab == 3) Refresh(false);
        }

        // while a payment page is open: ask the server every few seconds whether the coins can be delivered
        private void WatchPurchase()
        {
            if (watchUntil <= 0f || Time.unscaledTime < nextClaim) return;
            if (Time.unscaledTime > watchUntil) { watchUntil = 0f; return; }
            nextClaim = Time.unscaledTime + 4f;
            _ = ClaimAsync();
        }

        private async System.Threading.Tasks.Task ClaimAsync()
        {
            int added = await PlayerProgression.ClaimPurchasesAsync();
            if (this == null || added <= 0) return;
            watchUntil = 0f;
            coinMessage = "+" + added.ToString("N0") + " COINS ADDED. THANK YOU!";
            if (IsOpen && tab == 3) Refresh(false);
        }

        private void BuildNotice(string head, string message)
        {
            var box = NewRect("Notice", body, new Vector2(0.5f, 0.5f), new Vector2(1760f, 700f), new Vector2(0f, 0f));
            box.gameObject.AddComponent<CanvasGroup>().alpha = 0f;
            var bg = Img("Bg", box, Panel); Stretch(bg.rectTransform);
            var h = LabelC(box, head, 48, true, Color.white, new Vector2(0f, 40f), new Vector2(1400f, 70f)); h.characterSpacing = 12f;
            var t = LabelC(box, message, 20, false, Dim, new Vector2(0f, -40f), new Vector2(1000f, 80f)); t.enableWordWrapping = true;
        }

        // ---------------- coming soon ----------------
        private void BuildSoon(string message = null)
        {
            var box = NewRect("Soon", body, new Vector2(0.5f, 0.5f), new Vector2(1760f, 700f), new Vector2(0f, 0f));
            box.gameObject.AddComponent<CanvasGroup>().alpha = 0f;
            var bg = Img("Bg", box, Panel); Stretch(bg.rectTransform);
            var edge = Img("Edge", box, new Color(1f, 1f, 1f, 0.5f));
            var er = edge.rectTransform; er.anchorMin = new Vector2(0f, 1f); er.anchorMax = new Vector2(1f, 1f); er.pivot = new Vector2(0.5f, 1f); er.anchoredPosition = Vector2.zero; er.sizeDelta = new Vector2(0f, 3f);

            var mark = LabelC(box, TabNames[tab], 150, true, new Color(1f, 1f, 1f, 0.07f), new Vector2(0f, 190f), new Vector2(1700f, 220f)); mark.characterSpacing = 30f;
            var head = LabelC(box, "COMING SOON", 56, true, Color.white, new Vector2(0f, 40f), new Vector2(1200f, 80f)); head.characterSpacing = 16f;
            var text = LabelC(box, message ?? SoonText[tab], 20, false, Dim, new Vector2(0f, -40f), new Vector2(1000f, 80f));
            text.enableWordWrapping = true;
            LabelC(box, "NOTHING CAN BE BOUGHT YET", 14, true, Faint, new Vector2(0f, -110f), new Vector2(800f, 24f));
        }
    }
}
