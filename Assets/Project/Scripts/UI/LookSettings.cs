using UnityEngine;

namespace Railbound.UI
{
    /// <summary>The player's Camera Sensitivity and Reverse Look settings, as the cameras use them.</summary>
    public static class LookSettings
    {
        public const string SensitivityKey = "LookSensitivity";
        public const string InvertKey = "Controls_InvertLook";
        public const float MinSensitivity = 0.2f;
        public const float MaxSensitivity = 3f;

        private static bool read;
        private static float sensitivity = 1f;
        private static bool invert;

        /// <summary>Multiplies looking left and right; 1 when the player never changed it.</summary>
        public static float Sensitivity { get { Read(); return sensitivity; } }

        /// <summary>Multiplies looking up and down: the sensitivity, negated when Reverse Look is on.</summary>
        public static float VerticalScale { get { Read(); return invert ? -sensitivity : sensitivity; } }

        public static void Reload() => read = false;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset() => read = false;

        private static void Read()
        {
            if (read) return;
            read = true;
            sensitivity = Mathf.Clamp(PlayerPrefs.GetFloat("Slider_" + SensitivityKey, 1f), MinSensitivity, MaxSensitivity);
            invert = PlayerPrefs.GetString("Switch_" + InvertKey) == "true";
        }
    }
}
