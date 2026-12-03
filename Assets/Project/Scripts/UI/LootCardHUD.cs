using JUTPS;
using JUTPS.InventorySystem;
using JUTPS.ItemSystem;
using JUTPS.WeaponSystem;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Railbound.UI
{
    /// <summary>
    /// The card beside the crosshair while the player stands at a weapon (or a grenade) they can pick up: what it is, its stats from the
    /// weapon catalog compared with the weapon in hand (a tick on each bar where the held weapon sits, and the difference), the ammunition
    /// that comes with it, and the key. A weapon already carried says so: picking it up adds its ammunition. Replaces the stock
    /// "[HOLD] TO PICK UP" message while it shows.
    /// </summary>
    public class LootCardHUD : MonoBehaviour
    {
        public static LootCardHUD Instance { get; private set; }
        /// <summary>The card is on screen (the stock pickup message stays hidden meanwhile).</summary>
        public static bool Showing => Instance != null && Instance.item != null && Instance.group.alpha > 0.05f;

        private static readonly Color Dim = new Color(1f, 1f, 1f, 0.55f);
        private static readonly Color Faint = new Color(1f, 1f, 1f, 0.22f);
        private static readonly Color Better = new Color(0.55f, 0.95f, 0.6f, 1f);
        private static readonly Color Worse = new Color(1f, 0.42f, 0.36f, 1f);

        private sealed class StatRow { public GameObject root; public TextMeshProUGUI label, value, delta; public RectTransform fill, tick; public Image tickImage; }

        private CanvasGroup group;
        private RectTransform card;
        private TextMeshProUGUI cls, title, chip, ammo, key, action;
        private Image chipBg;
        private readonly StatRow[] rows = new StatRow[4];
        private TMP_FontAsset bold, semi;
        private Sprite px;
        private WeaponCatalogAsset catalog;
        private JUItem item;
        private float shownAt;

        // the catalog's best value of each stat, so a bar is the weapon's share of the best
        private float maxDamage = 1f, maxRpm = 1f, maxMag = 1f, maxRecoil = 1f;

        /// <summary>Test aid: the card's lines as shown.</summary>
        public string Describe()
        {
            if (!Showing) return "(hidden)";
            var sb = new System.Text.StringBuilder();
            sb.Append(cls.text).Append(" | ").Append(title.text).Append(" | ").Append(chip.text);
            foreach (var r in rows) if (r.root.activeSelf) sb.Append(" | ").Append(r.label.text).Append(' ').Append(r.value.text).Append(' ').Append(r.delta.text);
            sb.Append(" | ").Append(ammo.text).Append(" | ").Append(key.text).Append(' ').Append(action.text);
            return System.Text.RegularExpressions.Regex.Replace(sb.ToString(), "<.*?>", "");
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (Application.isBatchMode) return;
            SceneManager.sceneLoaded += (s, m) => Ensure();
            Ensure();
        }

        private static void Ensure()
        {
            if (Instance != null || Object.FindFirstObjectByType<JUInventory>() == null) return;
            new GameObject("[HUD] Loot Card").AddComponent<LootCardHUD>();
        }

        private void Awake()
        {
            Instance = this;
            bold = FindFont("Rajdhani-Bold") ?? TMP_Settings.defaultFontAsset;
            semi = FindFont("Rajdhani-SemiBold") ?? bold;
            px = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f));
            catalog = WeaponCatalogAsset.Load();
            if (catalog != null)
                foreach (var e in catalog.weapons)
                {
                    if (e == null || e.isMelee) continue;
                    maxDamage = Mathf.Max(maxDamage, e.damage);
                    maxRpm = Mathf.Max(maxRpm, e.roundsPerMinute);
                    maxMag = Mathf.Max(maxMag, e.magazine);
                    maxRecoil = Mathf.Max(maxRecoil, e.recoil);
                }
            Build();
        }

        private void OnDestroy() { if (Instance == this) Instance = null; }

        private static TMP_FontAsset FindFont(string part)
        {
            foreach (var f in Resources.FindObjectsOfTypeAll<TMP_FontAsset>()) if (f != null && f.name.Contains(part)) return f;
            return null;
        }

        // ------------------------------------------------------------------ build
        private void Build()
        {
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 35;
            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;

            card = Rect("Card", transform, new Vector2(0.5f, 0.5f), new Vector2(0f, 0.5f), new Vector2(150f, -20f), new Vector2(320f, 262f));
            group = card.gameObject.AddComponent<CanvasGroup>();
            group.alpha = 0f; group.blocksRaycasts = false; group.interactable = false;
            Fill(Img("Bg", card, new Color(0.02f, 0.025f, 0.03f, 0.78f)).rectTransform);
            var edge = Img("Edge", card, new Color(1f, 1f, 1f, 0.5f)).rectTransform;
            edge.anchorMin = new Vector2(0f, 1f); edge.anchorMax = new Vector2(1f, 1f); edge.pivot = new Vector2(0.5f, 1f); edge.sizeDelta = new Vector2(0f, 2f); edge.anchoredPosition = Vector2.zero;

            cls = Text("Class", card, 14, semi, Dim, 6f, TextAlignmentOptions.Left, new Vector2(18f, -14f), new Vector2(200f, 18f));
            title = Text("Name", card, 30, bold, Color.white, 4f, TextAlignmentOptions.Left, new Vector2(18f, -30f), new Vector2(230f, 42f));
            var chipRect = Rect("Chip", card, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-16f, -18f), new Vector2(66f, 20f));
            chipBg = Img("Bg", chipRect, Color.white); Fill(chipBg.rectTransform);
            chip = Text("Text", chipRect, 12, bold, Color.black, 5f, TextAlignmentOptions.Center, Vector2.zero, Vector2.zero);
            Fill(chip.rectTransform);

            var rule = Img("Rule", card, new Color(1f, 1f, 1f, 0.12f)).rectTransform;
            rule.anchorMin = rule.anchorMax = new Vector2(0f, 1f); rule.pivot = new Vector2(0f, 1f); rule.anchoredPosition = new Vector2(18f, -74f); rule.sizeDelta = new Vector2(284f, 1f);

            string[] names = { "DAMAGE", "FIRE RATE", "MAGAZINE", "CONTROL" };
            for (int i = 0; i < rows.Length; i++) rows[i] = Row(names[i], -86f - i * 30f);

            ammo = Text("Ammo", card, 16, semi, Dim, 4f, TextAlignmentOptions.MidlineLeft, new Vector2(18f, -208f), new Vector2(284f, 20f));
            ammo.richText = true;
            var keyRect = Rect("Key", card, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(18f, -234f), new Vector2(30f, 22f));
            Fill(Img("Bg", keyRect, new Color(1f, 1f, 1f, 0.9f)).rectTransform);
            key = Text("Text", keyRect, 14, bold, Color.black, 0f, TextAlignmentOptions.Center, Vector2.zero, Vector2.zero);
            Fill(key.rectTransform);
            action = Text("Action", card, 16, bold, Color.white, 6f, TextAlignmentOptions.MidlineLeft, new Vector2(58f, -234f), new Vector2(240f, 22f));
        }

        private StatRow Row(string name, float y)
        {
            var r = new StatRow();
            var root = Rect(name, card, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(18f, y), new Vector2(284f, 24f));
            r.root = root.gameObject;
            r.label = Text("Label", root, 14, semi, Dim, 5f, TextAlignmentOptions.MidlineLeft, new Vector2(0f, 0f), new Vector2(90f, 24f));
            var track = Rect("Track", root, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(92f, -9f), new Vector2(120f, 6f));
            Fill(Img("Bg", track, new Color(1f, 1f, 1f, 0.12f)).rectTransform);
            r.fill = Img("Fill", track, Color.white).rectTransform;
            r.fill.anchorMin = new Vector2(0f, 0f); r.fill.anchorMax = new Vector2(0f, 1f); r.fill.pivot = new Vector2(0f, 0.5f); r.fill.anchoredPosition = Vector2.zero; r.fill.sizeDelta = new Vector2(0f, 0f);
            r.tickImage = Img("Held", track, new Color(1f, 0.75f, 0.25f, 1f));
            r.tick = r.tickImage.rectTransform;
            r.tick.anchorMin = r.tick.anchorMax = new Vector2(0f, 0.5f); r.tick.pivot = new Vector2(0.5f, 0.5f); r.tick.sizeDelta = new Vector2(2f, 14f);
            r.value = Text("Value", root, 17, bold, Color.white, 2f, TextAlignmentOptions.MidlineRight, new Vector2(214f, 0f), new Vector2(36f, 24f));
            r.delta = Text("Delta", root, 14, bold, Better, 2f, TextAlignmentOptions.MidlineRight, new Vector2(250f, 0f), new Vector2(34f, 24f));
            return r;
        }

        // ------------------------------------------------------------------ update
        private void LateUpdate()
        {
            var pc = JUGameManager.PlayerController;
            var inv = pc != null ? pc.Inventory : null;
            JUItem now = inv != null ? inv.ItemToPickUp : null;
            bool blocked = pc == null || pc.IsDead || pc.IsDriving || (InventoryScreen.Instance != null && InventoryScreen.Instance.IsOpen) || JUPauseGame.IsPaused
                           || Map1MiniMapController.FullMapOpen;
            if (now != null && (!now.gameObject.activeInHierarchy || now.GetComponentInParent<JUInventory>() != null)) now = null;
            if (blocked) now = null;

            if (now != item)
            {
                item = now;
                if (item != null) { Fill(pc, inv, item); shownAt = Time.unscaledTime; }
            }
            float target = item != null ? 1f : 0f;
            group.alpha = Mathf.MoveTowards(group.alpha, target, Time.unscaledDeltaTime * (target > 0f ? 8f : 6f));
            float age = Mathf.Clamp01((Time.unscaledTime - shownAt) / 0.18f);
            card.anchoredPosition = new Vector2(150f + (1f - Mathf.SmoothStep(0f, 1f, age)) * 18f, -20f);
        }

        private WeaponCatalogAsset.Entry EntryOf(JUItem it)
        {
            if (catalog == null || it == null) return null;
            string id = Railbound.Gameplay.WeaponIds.FromItemName(it.ItemName);
            foreach (var e in catalog.weapons) if (e != null && e.id == id) return e;
            return null;
        }

        private void Fill(JUCharacterController pc, JUInventory inv, JUItem it)
        {
            var entry = EntryOf(it);
            var heldItem = pc.WeaponInUseRightHand != null ? (JUItem)pc.WeaponInUseRightHand : pc.HoldableItemInUseRightHand;
            var held = heldItem != null && heldItem != it && heldItem.ItemName != it.ItemName ? EntryOf(heldItem) : null;   // no comparison with the same gun
            bool owned = false;
            if (inv.AllHoldableItems != null)
                foreach (var h in inv.AllHoldableItems) if (h != null && h.Unlocked && h.ItemName == it.ItemName) { owned = true; break; }

            title.text = (entry != null ? entry.displayName : it.ItemName).ToUpperInvariant();
            bool throwable = it is ThrowableItem;
            cls.text = entry != null ? ClassName(entry.category) : throwable ? "THROWABLE" : "ITEM";
            chip.text = owned ? "CARRIED" : "NEW";
            chipBg.color = owned ? new Color(1f, 1f, 1f, 0.25f) : Color.white;
            chip.color = owned ? Color.white : Color.black;

            bool gun = entry != null && !entry.isMelee;
            SetRow(rows[0], entry != null, "DAMAGE", entry != null ? entry.damage : 0f, maxDamage, held != null ? held.damage : -1f, "0", true);
            SetRow(rows[1], gun, "FIRE RATE", gun ? entry.roundsPerMinute : 0f, maxRpm, held != null && !held.isMelee ? held.roundsPerMinute : -1f, "0", true);
            SetRow(rows[2], gun, "MAGAZINE", gun ? entry.magazine : 0f, maxMag, held != null && !held.isMelee ? held.magazine : -1f, "0", true);
            // control: less recoil is better; shown on the same 0..100 scale as the rest
            float Control(float recoil) => Mathf.Round(100f * (1f - recoil / (maxRecoil * 1.15f)));
            SetRow(rows[3], gun, "CONTROL", gun ? Control(entry.recoil) : 0f, 100f, held != null && !held.isMelee ? Control(held.recoil) : -1f, "0", true);

            if (it is Weapon w)
            {
                int rounds = Mathf.Max(0, w.BulletsAmounts) + Mathf.Max(0, w.TotalBullets);
                ammo.text = owned && rounds == 0 ? "EMPTY: NO ROUNDS IN IT"
                          : owned ? "<color=#FFFFFF>+" + rounds + "</color>  ROUNDS FOR YOUR " + title.text
                                  : "LOADED <color=#FFFFFF>" + w.BulletsAmounts + "</color>   SPARE <color=#FFFFFF>" + w.TotalBullets + "</color>";
            }
            else if (throwable) ammo.text = "x <color=#FFFFFF>" + Mathf.Max(1, it.ItemQuantity) + "</color>";
            else ammo.text = entry != null && entry.isMelee ? "CLOSE QUARTERS" : "";

            key.text = PlayerKeys.ActionKeyLabel("Pickup", "F");
            bool empty = it is Weapon ew && ew.BulletsAmounts + ew.TotalBullets <= 0;
            action.text = owned && it is Weapon ? (empty ? "PICK UP" : "TAKE THE AMMO") : "PICK UP";
            // rows that do not apply collapse: the card is as tall as its content
            int shown = 0; foreach (var r in rows) if (r.root.activeSelf) shown++;
            float shift = (rows.Length - shown) * 30f;
            ammo.rectTransform.anchoredPosition = new Vector2(18f, -208f + shift);
            key.transform.parent.GetComponent<RectTransform>().anchoredPosition = new Vector2(18f, -234f + shift);
            action.rectTransform.anchoredPosition = new Vector2(58f, -234f + shift);
            card.sizeDelta = new Vector2(320f, 262f - shift);
        }

        private static string ClassName(WeaponCategory c)
        {
            switch (c)
            {
                case WeaponCategory.Pistol: return "PISTOL";
                case WeaponCategory.Smg: return "SUBMACHINE GUN";
                case WeaponCategory.Shotgun: return "SHOTGUN";
                case WeaponCategory.Sniper: return "SNIPER RIFLE";
                default: return "MELEE";
            }
        }

        private void SetRow(StatRow r, bool on, string name, float value, float max, float heldValue, string fmt, bool higherIsBetter)
        {
            r.root.SetActive(on);
            if (!on) return;
            r.label.text = name;
            r.value.text = value.ToString(fmt);
            float track = ((RectTransform)r.fill.parent).sizeDelta.x;
            r.fill.sizeDelta = new Vector2(track * Mathf.Clamp01(value / Mathf.Max(0.001f, max)), 0f);
            bool compare = heldValue >= 0f;
            r.tickImage.enabled = compare;
            if (compare) r.tick.anchoredPosition = new Vector2(track * Mathf.Clamp01(heldValue / Mathf.Max(0.001f, max)), 0f);
            float d = compare ? value - heldValue : 0f;
            if (!compare || Mathf.Abs(d) < 0.5f) { r.delta.text = ""; return; }
            bool better = higherIsBetter ? d > 0f : d < 0f;
            r.delta.text = (d > 0f ? "+" : "") + d.ToString(fmt);
            r.delta.color = better ? Better : Worse;
        }

        // ------------------------------------------------------------------ helpers
        private static RectTransform Rect(string name, Transform parent, Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size)
        {
            var r = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            r.SetParent(parent, false);
            r.anchorMin = r.anchorMax = anchor; r.pivot = pivot; r.anchoredPosition = pos; r.sizeDelta = size;
            return r;
        }

        private Image Img(string name, Transform parent, Color c)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var i = go.GetComponent<Image>(); i.sprite = px; i.color = c; i.raycastTarget = false;
            return i;
        }

        private static void Fill(RectTransform r) { r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one; r.offsetMin = r.offsetMax = Vector2.zero; }

        private static TextMeshProUGUI Text(string name, Transform parent, float size, TMP_FontAsset font, Color c, float spacing, TextAlignmentOptions al, Vector2 topLeft, Vector2 box)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            var t = go.GetComponent<TextMeshProUGUI>();
            t.font = font; t.fontSize = size; t.color = c; t.characterSpacing = spacing; t.alignment = al;
            t.raycastTarget = false; t.enableWordWrapping = false; t.overflowMode = TextOverflowModes.Overflow;
            var r = t.rectTransform; r.anchorMin = r.anchorMax = new Vector2(0f, 1f); r.pivot = new Vector2(0f, 1f); r.anchoredPosition = topLeft; r.sizeDelta = box;
            return t;
        }
    }
}
