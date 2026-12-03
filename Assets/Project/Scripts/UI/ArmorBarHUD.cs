using JUTPS;
using Railbound.Gameplay;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Railbound.UI
{
    /// <summary>
    /// The armor plates the local player wears: one segment per plate, in a row just above the vitals card (health), as wide as the
    /// health segments. Empty plates stay visible as dark slots, so the player knows armor exists before finding any. A plate that
    /// takes a hit flashes white; a plate that breaks flashes and the player hears it crack.
    /// </summary>
    public class ArmorBarHUD : MonoBehaviour
    {
        public static ArmorBarHUD Instance { get; private set; }

        private RectTransform row;
        private CanvasGroup group;
        private readonly Image[] fills = new Image[BodyArmor.MaxPlates];
        private readonly Image[] flashes = new Image[BodyArmor.MaxPlates];
        private readonly float[] flashAt = { -9f, -9f };
        private RectTransform card, slots;
        private Canvas cardCanvas;
        private BodyArmor watched;
        private float shown;   // the armor the bar shows (it eases down to the real value)

        /// <summary>Test aid: the armor the bar shows, and whether the row is on screen.</summary>
        public float Shown => shown;
        public bool Visible => group != null && group.alpha > 0.5f && row.gameObject.activeInHierarchy;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (Application.isBatchMode) return;
            SceneManager.sceneLoaded += (s, m) => Ensure();
            Ensure();
        }

        private static void Ensure()
        {
            if (Instance != null || Object.FindFirstObjectByType<SegmentedHealthBarUI>() == null) return;
            new GameObject("[HUD] Armor").AddComponent<ArmorBarHUD>();
        }

        private void Awake()
        {
            Instance = this;
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 30;
            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;

            row = new GameObject("Plates", typeof(RectTransform)).GetComponent<RectTransform>();
            row.SetParent(transform, false);
            row.anchorMin = row.anchorMax = Vector2.zero;
            row.pivot = new Vector2(0f, 0f);
            group = row.gameObject.AddComponent<CanvasGroup>();
            group.blocksRaycasts = false; group.interactable = false; group.alpha = 0f;
            for (int i = 0; i < BodyArmor.MaxPlates; i++)
            {
                var slot = NewImage("Plate " + (i + 1), row, new Color(0f, 0f, 0f, 0.5f));
                var edge = NewImage("Edge", slot.rectTransform, new Color(ArmorPlatePickup.Accent.r, ArmorPlatePickup.Accent.g, ArmorPlatePickup.Accent.b, 0.35f));
                Inset(edge.rectTransform, 0f);
                var inner = NewImage("Inner", slot.rectTransform, new Color(0.03f, 0.04f, 0.05f, 0.9f));
                Inset(inner.rectTransform, 1f);
                fills[i] = NewImage("Fill", slot.rectTransform, ArmorPlatePickup.Accent);
                var fr = fills[i].rectTransform; fr.anchorMin = new Vector2(0f, 0f); fr.anchorMax = new Vector2(0f, 1f); fr.pivot = new Vector2(0f, 0.5f);
                fr.offsetMin = new Vector2(1f, 1f); fr.offsetMax = new Vector2(1f, -1f);
                flashes[i] = NewImage("Flash", slot.rectTransform, new Color(1f, 1f, 1f, 0f));
                Inset(flashes[i].rectTransform, 0f);
            }
        }

        private void OnDestroy() { if (Instance == this) Instance = null; }

        private static Image NewImage(string name, RectTransform parent, Color c)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>(); img.color = c; img.raycastTarget = false;
            return img;
        }

        private static void Inset(RectTransform r, float by)
        {
            r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one; r.offsetMin = new Vector2(by, by); r.offsetMax = new Vector2(-by, -by);
        }

        private void FindCard()
        {
            var bar = Object.FindFirstObjectByType<SegmentedHealthBarUI>();
            if (bar == null) return;
            var vitals = Object.FindFirstObjectByType<HudVitalsReadout>();
            card = vitals != null ? (RectTransform)vitals.transform : (RectTransform)bar.transform.parent;
            var s = bar.transform.Find("HealthAndMedkit_Row/Slots_Group");
            slots = s != null ? (RectTransform)s : (RectTransform)bar.transform;
            cardCanvas = card != null ? card.GetComponentInParent<Canvas>() : null;
        }

        private void LateUpdate()
        {
            if (Hud.RBHudVitals.Active) { if (group != null) group.alpha = 0f; return; }   // the new vitals panel shows the plates
            if (card == null || slots == null) FindCard();
            var pc = JUGameManager.PlayerController;
            var armor = pc != null ? pc.GetComponent<BodyArmor>() : null;
            if (armor != watched)
            {
                if (watched != null) watched.Changed -= OnChanged;
                watched = armor;
                if (watched != null) { watched.Changed += OnChanged; shown = watched.Armor; }
            }

            // on screen while the vitals card is (it hides with the HUD: death screen, results, inventory)
            float cardAlpha = 0f;
            if (card != null && card.gameObject.activeInHierarchy && cardCanvas != null && cardCanvas.enabled)
            {
                cardAlpha = 1f;
                foreach (var g in card.GetComponentsInParent<CanvasGroup>()) { cardAlpha *= g.alpha; if (g.ignoreParentGroups) break; }
            }
            bool alive = pc != null && !pc.IsDead;
            group.alpha = alive ? cardAlpha : 0f;
            if (group.alpha <= 0.01f) return;

            Place();

            float real = watched != null ? watched.Armor : 0f;
            shown = real >= shown ? real : Mathf.MoveTowards(shown, real, Time.unscaledDeltaTime * 160f);
            for (int i = 0; i < fills.Length; i++)
            {
                float part = Mathf.Clamp01((shown - i * BodyArmor.PlateValue) / BodyArmor.PlateValue);
                var slot = (RectTransform)fills[i].transform.parent;
                fills[i].rectTransform.sizeDelta = new Vector2(Mathf.Max(0f, (slot.rect.width - 2f) * part), fills[i].rectTransform.sizeDelta.y);
                fills[i].enabled = part > 0.001f;
                float f = 1f - (Time.unscaledTime - flashAt[i]) / 0.3f;
                flashes[i].color = new Color(1f, 1f, 1f, Mathf.Clamp01(f) * 0.85f);
            }
        }

        // the row sits on top of the card, as wide as the health segments
        private void Place()
        {
            var corners = new Vector3[4];
            Camera cam = cardCanvas != null && cardCanvas.renderMode != RenderMode.ScreenSpaceOverlay ? cardCanvas.worldCamera : null;
            slots.GetWorldCorners(corners);
            Vector2 left = RectTransformUtility.WorldToScreenPoint(cam, corners[0]);
            Vector2 right = RectTransformUtility.WorldToScreenPoint(cam, corners[3]);
            card.GetWorldCorners(corners);
            Vector2 top = RectTransformUtility.WorldToScreenPoint(cam, corners[1]);
            var me = (RectTransform)transform;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(me, new Vector2(left.x, top.y), null, out Vector2 a);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(me, new Vector2(right.x, top.y), null, out Vector2 b);
            Vector2 origin = a + me.rect.size * me.pivot;   // from the pivot to the bottom left corner
            row.anchoredPosition = origin + new Vector2(0f, 6f);
            float width = Mathf.Max(60f, b.x - a.x);
            row.sizeDelta = new Vector2(width, 8f);
            float gap = 4f, each = (width - gap * (fills.Length - 1)) / fills.Length;
            for (int i = 0; i < fills.Length; i++)
            {
                var slot = (RectTransform)fills[i].transform.parent;
                slot.anchorMin = slot.anchorMax = Vector2.zero; slot.pivot = Vector2.zero;
                slot.anchoredPosition = new Vector2(i * (each + gap), 0f);
                slot.sizeDelta = new Vector2(each, 8f);
            }
        }

        private void OnChanged(float before, float after)
        {
            if (after >= before) return;
            // the plates the hit reached flash; a plate that emptied cracks
            for (int i = 0; i < fills.Length; i++)
            {
                float lo = i * BodyArmor.PlateValue, hi = lo + BodyArmor.PlateValue;
                if (before > lo && after < hi) flashAt[i] = Time.unscaledTime;
            }
            if (after <= 0f || Mathf.FloorToInt((before - 0.01f) / BodyArmor.PlateValue) > Mathf.FloorToInt(after / BodyArmor.PlateValue))
            {
                Railbound.Audio.GameSfx.Play2D("metal_hit_1", after <= 0f ? 0.75f : 0.5f);
                Railbound.Feel.CameraFeel.Kick(after <= 0f ? 1.2f : 0.7f);
            }
        }
    }
}
