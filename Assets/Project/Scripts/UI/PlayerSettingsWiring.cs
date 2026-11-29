using System.Collections.Generic;
using Michsky.UI.Reach;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Railbound.UI
{
    /// <summary>
    /// Makes the settings menu honest, in every scene that has it (the match's pause menu and the lobby's copy). Camera Sensitivity
    /// and Reverse Look now drive the camera; the rows with no feature behind them (sprint mode, UI scale, language, hints,
    /// subtitles, region, invites, reconnect, player names) are hidden, and so is a tab with nothing left on it. The map scene is
    /// not in the repository, so this is done at runtime.
    /// </summary>
    public static class PlayerSettingsWiring
    {
        private static readonly HashSet<string> NoFeature = new HashSet<string>
        {
            "Sprint Mode", "UI Scale", "Language", "Enable Hints", "Enable Subtitles", "Subtitle Scale",
            "Preferred Region", "Allow Friend Invites", "Auto Reconnect", "Show Player Names"
        };
        private const string EmptyTab = "General";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Hook()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            foreach (var root in scene.GetRootGameObjects()) Wire(root);
        }

        private static void Wire(GameObject root)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t.parent == null || t.parent.name != "Layout Group") continue;
                if (NoFeature.Contains(t.name)) t.gameObject.SetActive(false);
                else if (t.name == "Camera Sensitivity") WireSensitivity(t.GetComponentInChildren<SliderManager>(true));
                else if (t.name == "Reverse Look") WireInvert(t.GetComponentInChildren<SwitchManager>(true));
            }
            foreach (var manager in root.GetComponentsInChildren<PanelManager>(true)) HideTab(manager, EmptyTab);
        }

        private static void WireSensitivity(SliderManager slider)
        {
            if (slider == null || slider.mainSlider == null) return;
            slider.saveKey = LookSettings.SensitivityKey;
            slider.saveValue = true;
            slider.usePercent = false;
            slider.useRoundValue = false;
            var s = slider.mainSlider;
            s.wholeNumbers = false;
            s.minValue = LookSettings.MinSensitivity;
            s.maxValue = LookSettings.MaxSensitivity;
            s.value = PlayerPrefs.GetFloat("Slider_" + LookSettings.SensitivityKey, 1f);
            s.onValueChanged.AddListener(value =>
            {
                PlayerPrefs.SetFloat("Slider_" + LookSettings.SensitivityKey, value);
                LookSettings.Reload();
            });
            slider.UpdateUI();
        }

        private static void WireInvert(SwitchManager toggle)
        {
            if (toggle == null) return;
            bool on = PlayerPrefs.GetString("Switch_" + LookSettings.InvertKey) == "true";
            toggle.saveKey = LookSettings.InvertKey;
            toggle.saveValue = true;
            toggle.isOn = on;
            toggle.onValueChanged.AddListener(value =>
            {
                PlayerPrefs.SetString("Switch_" + LookSettings.InvertKey, value ? "true" : "false");
                LookSettings.Reload();
            });
        }

        private static void HideTab(PanelManager manager, string name)
        {
            if (manager.panels == null) return;
            int index = manager.panels.FindIndex(p => p.panelName == name);
            if (index < 0) return;
            var item = manager.panels[index];
            if (item.panelButton != null) item.panelButton.gameObject.SetActive(false);
            if (manager.currentPanelIndex == index && manager.panels.Count > 1)
            {
                if (item.panelObject != null) item.panelObject.gameObject.SetActive(false);
                manager.currentPanelIndex = index == 0 ? 1 : 0;
            }
        }
    }
}
