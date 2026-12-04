using UnityEngine;

namespace Railbound.UI
{
    /// <summary>
    /// The player's crosshair and damage number settings (Controls page), under the keys the settings menu's own controls save to.
    /// </summary>
    public static class CrosshairSettings
    {
        public const string ColorKey = "CrosshairColor", SizeKey = "CrosshairSize", OpacityKey = "CrosshairOpacity", DotKey = "CrosshairDot", NumbersKey = "DamageNumbers";

        public static readonly string[] ColorNames = { "WHITE", "GREEN", "CYAN", "YELLOW", "MAGENTA" };
        private static readonly Color[] Colors =
        {
            new Color(1f, 1f, 1f), new Color(0.35f, 1f, 0.45f), new Color(0.3f, 0.95f, 1f), new Color(1f, 0.92f, 0.3f), new Color(1f, 0.4f, 0.95f)
        };
        public static readonly string[] SizeNames = { "SMALL", "NORMAL", "LARGE" };
        private static readonly float[] Sizes = { 0.75f, 1f, 1.35f };

        private static bool read;
        private static Color color = Color.white;
        private static float size = 1f, opacity = 0.92f;
        private static bool dot = true, numbers;

        public static Color Color { get { Read(); return color; } }
        public static float Size { get { Read(); return size; } }
        public static float Opacity { get { Read(); return opacity; } }
        public static bool Dot { get { Read(); return dot; } }
        public static bool DamageNumbers { get { Read(); return numbers; } }

        public static void Reload() => read = false;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset() => read = false;

        private static void Read()
        {
            if (read) return;
            read = true;
            color = Colors[Mathf.Clamp(PlayerPrefs.GetInt("HorizontalSelector_" + ColorKey, 0), 0, Colors.Length - 1)];
            size = Sizes[Mathf.Clamp(PlayerPrefs.GetInt("HorizontalSelector_" + SizeKey, 1), 0, Sizes.Length - 1)];
            opacity = Mathf.Clamp(PlayerPrefs.GetFloat("Slider_" + OpacityKey, 0.92f), 0.3f, 1f);
            dot = PlayerPrefs.GetString("Switch_" + DotKey, "true") != "false";
            numbers = PlayerPrefs.GetString("Switch_" + NumbersKey, "false") == "true";
        }
    }
}
