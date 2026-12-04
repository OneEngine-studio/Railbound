using JUTPS;
using Railbound.Gameplay;
using Railbound.UI.Kit;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Railbound.UI.Hud
{
    /// <summary>
    /// The local player's vitals, bottom left (docs/aaa-ui-plan.md, phase 2): the armor plates on top (one segment per plate, armor
    /// blue), the health bar under them, and health as a big number. A hit leaves a white trail on the bar that holds a moment and
    /// shrinks, so the player sees how much it took; healing flashes the bar green; low health turns it red.
    ///
    /// Replaces the old segmented health card and the separate armor row (both hidden while this is up). Reads the player's own
    /// <see cref="JUHealth"/> and <see cref="BodyArmor"/>; the medkit count lives on the medkit ability tile.
    /// </summary>
    public class RBHudVitals : MonoBehaviour
    {
        public static RBHudVitals Instance { get; private set; }
        public static bool Active => Instance != null;

        private const float Width = 372f;
        private CanvasGroup group;
        private RBBar health;
        private readonly RBBar[] plates = new RBBar[BodyArmor.MaxPlates];
        private TextMeshProUGUI number, armorText;
        private float lastHealth = -1f, healFlashUntil, lastArmor = -1f;
        private Transform oldCard;

        /// <summary>Test aid: what the panel shows.</summary>
        public string Describe() => $"health {number.text} bar {health.Value:0.00} armor {armorText.text} visible {group.alpha > 0.5f}";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (Application.isBatchMode) return;
            SceneManager.sceneLoaded += (s, m) => Ensure();
            Ensure();
        }

        // only where the match HUD is (the scene with the old health card)
        private static void Ensure()
        {
            if (Instance != null || Object.FindFirstObjectByType<SegmentedHealthBarUI>() == null) return;
            new GameObject("[HUD] RB Vitals").AddComponent<RBHudVitals>();
        }

        private void Awake()
        {
            Instance = this;
            var canvas = RBWidgets.OverlayCanvas("Canvas", 30, transform);
            var root = (RectTransform)canvas.transform;
            canvas.GetComponent<GraphicRaycaster>().enabled = false;

            var panel = RBWidgets.Rect("Vitals", root);
            RBWidgets.Place(panel, Vector2.zero, Vector2.zero, new Vector2(RBTheme.SafeArea, RBTheme.SafeArea), new Vector2(Width, 92f));
            group = panel.gameObject.AddComponent<CanvasGroup>(); group.alpha = 0f; group.blocksRaycasts = false;
            var shade = RBWidgets.Fill("Shade", panel, new Color(0f, 0f, 0f, 0.42f), RBTheme.FadeRight); RBWidgets.Stretch(shade.rectTransform);

            // armor plates
            float gap = 4f, each = (Width - 32f - gap * (plates.Length - 1)) / plates.Length;
            for (int i = 0; i < plates.Length; i++)
            {
                plates[i] = RBWidgets.Bar(panel, RBTheme.Armor, 6f, trail: true);
                RBWidgets.Place((RectTransform)plates[i].transform, Vector2.zero, Vector2.zero, new Vector2(16f + i * (each + gap), 66f), new Vector2(each, 6f));
                plates[i].Set(0f, true);
            }
            // health bar with quarter marks
            health = RBWidgets.Bar(panel, RBTheme.Text, 12f, trail: true);
            var hr = (RectTransform)health.transform;
            RBWidgets.Place(hr, Vector2.zero, Vector2.zero, new Vector2(16f, 48f), new Vector2(Width - 32f, 12f));
            for (int i = 1; i < 4; i++)
            {
                var m = RBWidgets.Fill("Mark", hr, new Color(0f, 0f, 0f, 0.55f));
                RBWidgets.Place(m.rectTransform, new Vector2(i / 4f, 0f), new Vector2(0.5f, 0f), Vector2.zero, new Vector2(2f, 12f));
            }
            // the number and its label
            number = RBWidgets.Text("Health", panel, "100", 34f, RBTheme.Weight.Bold, RBTheme.Text, TextAlignmentOptions.BottomLeft, 0f, shadow: true);
            RBWidgets.Place(number.rectTransform, Vector2.zero, Vector2.zero, new Vector2(16f, 2f), new Vector2(90f, 42f));
            var label = RBWidgets.Text("Label", panel, "HEALTH", 13f, RBTheme.Weight.SemiBold, RBTheme.TextDim, TextAlignmentOptions.BottomLeft, RBTheme.TrackLabel, shadow: true);
            RBWidgets.Place(label.rectTransform, Vector2.zero, Vector2.zero, new Vector2(84f, 9f), new Vector2(120f, 18f));
            armorText = RBWidgets.Text("Armor", panel, "", 13f, RBTheme.Weight.Bold, RBTheme.Armor, TextAlignmentOptions.BottomRight, RBTheme.TrackLabel, shadow: true);
            RBWidgets.Place(armorText.rectTransform, Vector2.zero, Vector2.zero, new Vector2(Width - 16f - 160f, 9f), new Vector2(160f, 18f));
        }

        private void OnDestroy() { if (Instance == this) Instance = null; }

        private void LateUpdate()
        {
            HideOldCard();
            var pc = LocalPlayer.Controller;
            var hp = pc != null ? pc.GetComponent<JUHealth>() : null;
            var match = BR.BRMatchHUD.Instance;
            bool show = hp != null && !hp.IsDead && !DeathScreenUI.IsShowing && !(match != null && match.ResultsShown)
                        && !(InventoryScreen.Instance != null && InventoryScreen.Instance.IsOpen);
            group.alpha = Mathf.MoveTowards(group.alpha, show ? 1f : 0f, Time.unscaledDeltaTime / RBTheme.PanelSeconds);
            if (hp == null) { lastHealth = -1f; return; }

            float max = Mathf.Max(1f, hp.MaxHealth), now = Mathf.Clamp(hp.Health, 0f, max);
            if (lastHealth >= 0f && now > lastHealth + 0.5f) healFlashUntil = Time.unscaledTime + 0.6f;
            if (Mathf.Abs(now - lastHealth) > 0.01f) { health.Set(now / max, lastHealth < 0f); lastHealth = now; }
            bool low = now / max <= 0.3f;
            Color c = Time.unscaledTime < healFlashUntil ? RBTheme.Heal : low ? RBTheme.Danger : RBTheme.Text;
            health.SetColor(c);
            number.text = RBTheme.Tabular(Mathf.CeilToInt(now).ToString());
            number.color = low ? RBTheme.Danger : RBTheme.Text;

            var armor = pc.GetComponent<BodyArmor>();
            float a = armor != null ? armor.Armor : 0f;
            if (Mathf.Abs(a - lastArmor) > 0.01f)
            {
                for (int i = 0; i < plates.Length; i++)
                    plates[i].Set(Mathf.Clamp01((a - i * BodyArmor.PlateValue) / BodyArmor.PlateValue), lastArmor < 0f);
                lastArmor = a;
            }
            armorText.text = a > 0.5f ? "ARMOR  " + Mathf.CeilToInt(a) : "";
        }

        // the old card stays in the scene (its scripts run, the heal key still works): it is only hidden
        private void HideOldCard()
        {
            if (oldCard == null)
            {
                var vitals = Object.FindFirstObjectByType<HudVitalsReadout>();
                var bar = Object.FindFirstObjectByType<SegmentedHealthBarUI>();
                oldCard = vitals != null ? vitals.transform : bar != null ? bar.transform.parent : null;
                if (oldCard == null) return;
            }
            var g = oldCard.GetComponent<CanvasGroup>();
            if (g == null) g = oldCard.gameObject.AddComponent<CanvasGroup>();
            g.alpha = 0f; g.blocksRaycasts = false;
        }
    }
}
