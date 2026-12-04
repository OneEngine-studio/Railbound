using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace Railbound.UI.Kit
{
    /// <summary>
    /// The look of every Railbound HUD and lobby screen in one place ("RB UI Kit", docs/aaa-ui-plan.md). Railway signal: charcoal ink
    /// panels, off-white text, thin rules, and one warm accent (signal amber) for you, your selection and the main action. Semantic
    /// colours (armor, heal, danger, rarity) mean one thing each and are not used for decoration.
    ///
    /// Sizes are on the 1920 x 1080 reference canvas every screen uses (<see cref="ReferenceResolution"/>).
    /// </summary>
    public static class RBTheme
    {
        public static readonly Vector2 ReferenceResolution = new Vector2(1920f, 1080f);

        // ------------------------------------------------------------------ colour
        public static readonly Color Ink = Hex(0x0B0D10, 0.86f);            // panels
        public static readonly Color InkSolid = Hex(0x0B0D10, 0.96f);       // modals, full screens
        public static readonly Color InkRaised = Hex(0x14181D, 0.92f);      // cards and rows inside a panel
        public static readonly Color InkHover = Hex(0x1D232A, 0.95f);
        public static readonly Color Line = new Color(1f, 1f, 1f, 0.14f);   // rules and outlines
        public static readonly Color LineStrong = new Color(1f, 1f, 1f, 0.32f);
        public static readonly Color Text = Hex(0xF2F2EE);
        public static readonly Color TextDim = Hex(0xF2F2EE, 0.6f);
        public static readonly Color TextFaint = Hex(0xF2F2EE, 0.35f);
        public static readonly Color OnSignal = Hex(0x15110A);              // text on an amber fill

        public static readonly Color Signal = Hex(0xFFB547);                // the one accent
        public static readonly Color SignalHover = Hex(0xFFC870);
        public static readonly Color SignalPress = Hex(0xE89A2C);
        public static readonly Color SignalSoft = Hex(0xFFB547, 0.16f);     // selected row wash, glows

        public static readonly Color Armor = Hex(0x73B8FF);
        public static readonly Color Heal = Hex(0x7CFF9B);
        public static readonly Color Danger = Hex(0xFF4D4D);

        public enum Rarity { Common, Rare, Epic, Legendary }
        public static Color RarityColor(Rarity r)
        {
            switch (r)
            {
                case Rarity.Rare: return Hex(0x4FA3FF);
                case Rarity.Epic: return Hex(0xB26BFF);
                case Rarity.Legendary: return Signal;
                default: return Hex(0xB9C0C7);
            }
        }

        // ------------------------------------------------------------------ type
        public const float SizeTitle = 72f, SizeBigNumber = 40f, SizeHeading = 28f, SizeBody = 20f, SizeLabel = 15f, SizeCaption = 13f;
        /// <summary>Letter spacing (TMP units) for labels and captions: small capitals read better spaced out.</summary>
        public const float TrackLabel = 8f, TrackHeading = 4f, TrackTitle = 10f;

        public enum Weight { Bold, SemiBold, Medium }

        private static readonly Dictionary<Weight, TMP_FontAsset> fonts = new Dictionary<Weight, TMP_FontAsset>();

        /// <summary>Rajdhani in the weight asked for (falls back to any Rajdhani, then TMP's default).</summary>
        public static TMP_FontAsset Font(Weight w)
        {
            if (fonts.TryGetValue(w, out var f) && f != null) return f;
            string want = w == Weight.Bold ? "Rajdhani-Bold" : w == Weight.SemiBold ? "Rajdhani-SemiBold" : "Rajdhani-Medium";
            f = FindFont(want) ?? FindFont("Rajdhani") ?? TMP_Settings.defaultFontAsset;
            fonts[w] = f;
            return f;
        }

        private static TMP_FontAsset FindFont(string namePart)
        {
            foreach (var f in Resources.FindObjectsOfTypeAll<TMP_FontAsset>()) if (f != null && f.name.StartsWith(namePart)) return f;
            return null;
        }

        /// <summary>Digits at a fixed width, so a counting number (ammo, timer, coins) does not jitter as it changes.</summary>
        public static string Tabular(string s) => "<mspace=0.56em>" + s + "</mspace>";

        // ------------------------------------------------------------------ space and motion
        public const float SafeArea = 32f;
        public const float Gap1 = 4f, Gap2 = 8f, Gap3 = 12f, Gap4 = 16f, Gap6 = 24f, Gap8 = 32f;
        public const float EdgeAccent = 2f;   // the amber edge of a selected panel

        public const float FastSeconds = 0.12f, PanelSeconds = 0.22f, SlowSeconds = 0.3f;
        // the INTERFACE settings (PlayerSettingsWiring): saved as the settings menu saves its switches and sliders
        public const string ReduceMotionPref = "RB_ReduceMotion", HudScalePref = "RB_HudScale";
        public const float HudScaleMin = 0.8f, HudScaleMax = 1.2f;
        /// <summary>The player asked for less motion: panels and numbers change at once, nothing pulses, the camera barely shakes.</summary>
        public static bool ReduceMotion => PlayerPrefs.GetString("Switch_" + ReduceMotionPref, "false") == "true";
        /// <summary>How large the match HUD is drawn (1 = the reference size).</summary>
        public static float HudScale => Mathf.Clamp(PlayerPrefs.GetFloat("Slider_" + HudScalePref, 1f), HudScaleMin, HudScaleMax);

        // ------------------------------------------------------------------ shared sprites
        private static Sprite pixel, fadeDown, fadeRight;
        /// <summary>A plain white sprite: every flat fill and rule.</summary>
        public static Sprite Pixel => pixel != null ? pixel : (pixel = MakeGradient("RB Pixel", 4, 4, (x, y) => 1f));
        /// <summary>Solid at the top, clear at the bottom (headers, the HUD's top shade).</summary>
        public static Sprite FadeDown => fadeDown != null ? fadeDown : (fadeDown = MakeGradient("RB Fade Down", 2, 64, (x, y) => Mathf.SmoothStep(0f, 1f, y / 63f)));
        /// <summary>Solid on the left, clear on the right (row washes, the selected tab's glow).</summary>
        public static Sprite FadeRight => fadeRight != null ? fadeRight : (fadeRight = MakeGradient("RB Fade Right", 64, 2, (x, y) => Mathf.SmoothStep(1f, 0f, x / 63f)));

        private static Sprite MakeGradient(string name, int w, int h, System.Func<int, int, float> alpha)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) px[y * w + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(alpha(x, y)) * 255f));
            tex.SetPixels32(px); tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f);
        }

        // ------------------------------------------------------------------ helpers
        public static Color Hex(int rgb, float a = 1f) => new Color(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, a);
        public static string Rich(Color c) => "#" + ColorUtility.ToHtmlStringRGBA(c);
        public static Color WithAlpha(Color c, float a) { c.a = a; return c; }
    }
}
