using System;
using JUTPS.JUInputSystem;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace Railbound.UI
{
    /// <summary>
    /// The player's own keys for what used to be fixed in code: the map and the vehicle seat (saved like the heal key), and the
    /// inventory and interact keys, which follow the Controls page's bindings.
    /// </summary>
    public static class PlayerKeys
    {
        public const string MapPref = "Player_Map_Key";
        public const string SeatPref = "Player_Seat_Key";

        public static KeyCode Map => Saved(MapPref, KeyCode.M);
        public static KeyCode Seat => Saved(SeatPref, KeyCode.C);

        public static bool Pressed(KeyCode key) => Input.GetKeyDown(key);

        public static string Label(KeyCode key)
        {
            string s = key.ToString();
            return (s.StartsWith("Alpha") ? s.Substring(5) : s).ToUpperInvariant();
        }

        /// <summary>True on the frame the keyboard key bound to an input action goes down (also while that action is switched off).</summary>
        public static bool ActionKeyPressed(string actionName, Key fallback)
        {
            var keyboard = Keyboard.current;
            if (keyboard == null) return false;
            var key = BoundKey(actionName);
            return key != null ? key.wasPressedThisFrame : keyboard[fallback].wasPressedThisFrame;
        }

        public static string ActionKeyLabel(string actionName, string fallback)
        {
            var key = BoundKey(actionName);
            return key != null ? key.displayName.ToUpperInvariant() : fallback;
        }

        private static JUInputManager inputManager;

        private static KeyControl BoundKey(string actionName)
        {
            if (inputManager == null) inputManager = UnityEngine.Object.FindFirstObjectByType<JUInputManager>();
            var action = inputManager != null && inputManager.InputActions != null ? inputManager.InputActions.asset.FindAction(actionName) : null;
            if (action == null) return null;
            foreach (var binding in action.bindings)
            {
                string path = binding.effectivePath;
                if (string.IsNullOrEmpty(path) || !path.StartsWith("<Keyboard>", StringComparison.OrdinalIgnoreCase)) continue;
                return InputControlPath.TryFindControl(Keyboard.current, path) as KeyControl;
            }
            return null;
        }

        private static KeyCode Saved(string pref, KeyCode fallback) =>
            Enum.TryParse(PlayerPrefs.GetString(pref, string.Empty), true, out KeyCode key) ? key : fallback;
    }
}
