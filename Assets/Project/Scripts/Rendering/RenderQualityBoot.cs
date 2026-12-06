using UnityEngine;
using UnityEngine.Rendering;

namespace Railbound.Rendering
{
    /// <summary>
    /// The graphics quality preset, chosen from the hardware at every launch, and a one-time repair of graphics settings that were
    /// left in a bad state.
    ///
    /// Why: the JU TPS kit's settings component applied its own default (quality level 1, "Low") in every match, and Unity saves the
    /// quality level, so every launch after a match started on Low (LOD bias 0.4, no anisotropic filtering, the cheaper HDRP asset).
    /// That component no longer touches graphics (JUGameSettings.ApplySettings); this sets the right level back.
    ///
    /// Preset (Unity's quality levels; the settings menu's own options, such as mesh quality and shadows, still apply on top):
    /// 5.5 GB of video memory or more: Ultra; 3.5 GB: Very High; 2.5 GB: High; less: Medium. (Very High and Ultra use the same HDRP asset
    /// as High; Ultra adds LOD bias 2, more particle raycasts and 4 skin weights, cheap on any card with that much memory.)
    ///
    /// Repair, once per account, after the player's settings came from the cloud (they sync, the newer copy wins, so the repaired copy
    /// is uploaded): DLSS at Ultra Performance (a third of the resolution: the blurriest mode) goes to Quality; FSR is switched off
    /// while DLSS is on (both upscalers stacked); anti-aliasing that is off goes to TAA when DLSS is off. The player can choose any of
    /// these again in the settings menu afterwards. The settings menu's own copies of these values are repaired with them.
    /// </summary>
    public static class RenderQualityBoot
    {
        private const string RepairPref = "RB_GraphicsRepair";
        private const int RepairVersion = 2;   // 2: also the settings menu's own copies (version 1 was undone by them)
        private const int Medium = 2, High = 3, VeryHigh = 4, Ultra = 5;

        /// <summary>Test aid: the preset chosen and what the repair changed.</summary>
        public static string Report = "";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Boot()
        {
            if (Application.isBatchMode || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) return;
            int level = PickLevel();
            if (QualitySettings.GetQualityLevel() != level) QualitySettings.SetQualityLevel(level, true);
            Report = $"quality {QualitySettings.names[QualitySettings.GetQualityLevel()]} (vram {SystemInfo.graphicsMemorySize} MB)";
            Debug.Log("[RenderQuality] " + Report);
            PlayerDataService.Loaded -= RepairOnce;
            PlayerDataService.Loaded += RepairOnce;
        }

        private static int PickLevel()
        {
            int vram = SystemInfo.graphicsMemorySize;
            int max = QualitySettings.names.Length - 1;
            int level = vram >= 5500 ? Ultra : vram >= 3500 ? VeryHigh : vram >= 2500 ? High : Medium;
            return Mathf.Clamp(level, 0, max);
        }

        // after the cloud settings are in (they would otherwise bring the old values back)
        private static void RepairOnce()
        {
            // once per account (settings sync per account, so a flag per PC would skip the next account that signs in on it)
            var auth = AuthenticationService.Instance;
            string account = auth != null && !string.IsNullOrEmpty(auth.CurrentUserId) ? auth.CurrentUserId : "local";
            string flag = RepairPref + "_" + account;
            if (PlayerPrefs.GetInt(flag, 0) >= RepairVersion) return;
            var changes = new System.Collections.Generic.List<string>();
            bool dlss = PlayerPrefs.GetInt("Graphics_DLSS", 0) == 1;
            if (dlss && PlayerPrefs.GetInt("Graphics_DLSSQuality", 3) == 0) { PlayerPrefs.SetInt("Graphics_DLSSQuality", 3); Selector("DLSSQuality", 3); changes.Add("DLSS Ultra Performance -> Quality"); }
            if (dlss && PlayerPrefs.GetInt("Graphics_FSR", 0) == 1) { PlayerPrefs.SetInt("Graphics_FSR", 0); Switch("FSR", false); changes.Add("FSR off (DLSS on)"); }
            if (!dlss && PlayerPrefs.HasKey("Graphics_AntiAliasing") && PlayerPrefs.GetInt("Graphics_AntiAliasing") == 0) { PlayerPrefs.SetInt("Graphics_AntiAliasing", 3); Selector("AntiAliasing", 3); changes.Add("anti-aliasing off -> TAA"); }
            PlayerPrefs.SetInt(flag, RepairVersion);
            PlayerPrefs.Save();
            Report += changes.Count > 0 ? "; repaired: " + string.Join(", ", changes) : "; nothing to repair";
            Debug.Log("[RenderQuality] " + (changes.Count > 0 ? "Repaired: " + string.Join(", ", changes) : "Settings repair: nothing to change"));
            if (changes.Count == 0) return;
            foreach (var gm in Resources.FindObjectsOfTypeAll<Michsky.UI.Reach.GraphicsManager>())
                if (gm != null && gm.gameObject.scene.IsValid()) gm.LoadAndApplyAllSettings();
            if (PlayerDataService.Instance != null) PlayerDataService.Instance.SettingsChanged();   // the repaired copy goes to the cloud
        }

        // The settings menu's selectors and switches keep their own copy of each value ("HorizontalSelector_<key>",
        // "Dropdown_<key>", "Switch_<key>") and push it back into the graphics settings when the menu starts: without these
        // the repair was undone as soon as the lobby's settings menu loaded. Widgets already on screen are refreshed too.
        private static void Selector(string key, int index)
        {
            if (PlayerPrefs.HasKey("HorizontalSelector_" + key)) PlayerPrefs.SetInt("HorizontalSelector_" + key, index);
            if (PlayerPrefs.HasKey("Dropdown_" + key)) PlayerPrefs.SetInt("Dropdown_" + key, index);
            foreach (var s in Resources.FindObjectsOfTypeAll<Michsky.UI.Reach.HorizontalSelector>())
                if (s != null && s.gameObject.scene.IsValid() && s.saveKey == key && s.items.Count > index) { s.defaultIndex = index; s.InitializeSelector(); }
            foreach (var d in Resources.FindObjectsOfTypeAll<Michsky.UI.Reach.Dropdown>())
                if (d != null && d.gameObject.scene.IsValid() && d.saveKey == key && d.items.Count > index) d.SetDropdownIndex(index);
        }

        private static void Switch(string key, bool on)
        {
            if (PlayerPrefs.HasKey("Switch_" + key)) PlayerPrefs.SetString("Switch_" + key, on ? "true" : "false");
            foreach (var w in Resources.FindObjectsOfTypeAll<Michsky.UI.Reach.SwitchManager>())
                if (w != null && w.gameObject.scene.IsValid() && w.saveKey == key) { w.isOn = on; w.UpdateUI(); }
        }
    }
}
