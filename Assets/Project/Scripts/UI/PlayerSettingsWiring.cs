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
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == "Layout Group" && t.Find("Reverse Look") != null && t.Find("Crosshair Header") == null) AddCrosshairRows(t);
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

        // ---------------- crosshair rows: copies of the page's own rows, set up before they first wake
        private static void AddCrosshairRows(Transform list)
        {
            var header = list.Find("Camera & Player Header");
            var selector = list.Find("Sprint Mode");
            var slider = list.Find("Camera Sensitivity");
            var toggle = list.Find("Reverse Look");
            if (header == null || selector == null || slider == null || toggle == null) return;
            int at = toggle.GetSiblingIndex() + 1;

            Place(Copy(header, "Crosshair Header", "CROSSHAIR", null, null), ref at);
            Place(Copy(selector, "Crosshair Colour", "CROSSHAIR COLOUR", "The colour of the crosshair. It still turns red over an enemy.",
                row => Selector(row, CrosshairSettings.ColorKey, CrosshairSettings.ColorNames, 0)), ref at);
            Place(Copy(selector, "Crosshair Size", "CROSSHAIR SIZE", "How large the crosshair is drawn.",
                row => Selector(row, CrosshairSettings.SizeKey, CrosshairSettings.SizeNames, 1)), ref at);
            Place(Copy(slider, "Crosshair Opacity", "CROSSHAIR OPACITY", "How solid the crosshair is, from faint to fully opaque.",
                row => Slider(row, CrosshairSettings.OpacityKey, 0.3f, 1f, 0.92f)), ref at);
            Place(Copy(toggle, "Crosshair Dot", "CENTRE DOT", "A dot at the centre of the crosshair. The sniper always shows it.",
                row => Switch(row, CrosshairSettings.DotKey, true)), ref at);
            Place(Copy(toggle, "Damage Numbers", "DAMAGE NUMBERS", "Show how much damage each of your hits does, where it lands. Gold for a headshot.",
                row => Switch(row, CrosshairSettings.NumbersKey, false)), ref at);

            // interface: the match HUD's size, and less motion for players who want it (docs/aaa-ui-plan.md, phase 6)
            Place(Copy(header, "Interface Header", "INTERFACE", null, null), ref at);
            Place(Copy(slider, "HUD Scale", "HUD SCALE", "How large the match HUD is drawn, from 80% to 120%.",
                row => Slider(row, Kit.RBTheme.HudScalePref, Kit.RBTheme.HudScaleMin, Kit.RBTheme.HudScaleMax, 1f)), ref at);
            Place(Copy(toggle, "Reduce Motion", "REDUCE MOTION", "Less camera shake, no landing dip or sprint zoom, and menus that change without sliding.",
                row => Switch(row, Kit.RBTheme.ReduceMotionPref, false)), ref at);
            Debug.Log("[Settings] Crosshair and interface rows added (HUD SCALE, REDUCE MOTION).");
        }

        private static void Place(Transform row, ref int at) { if (row != null) row.SetSiblingIndex(at++); }

        private static Transform Copy(Transform source, string name, string label, string description, System.Action<Transform> setup)
        {
            bool was = source.gameObject.activeSelf;
            source.gameObject.SetActive(false);
            var row = Object.Instantiate(source.gameObject, source.parent).transform;
            source.gameObject.SetActive(was);
            row.name = name;
            foreach (var loc in row.GetComponentsInChildren<LocalizedObject>(true)) loc.enabled = false;
            foreach (var b in row.GetComponentsInChildren<UnityEngine.UI.Button>(true))
                if (b.transition == UnityEngine.UI.Selectable.Transition.None) Object.DestroyImmediate(b);   // the controls add their own
            var text = row.Find("Text");
            var tmp = text != null ? text.GetComponent<TMPro.TextMeshProUGUI>() : row.GetComponentInChildren<TMPro.TextMeshProUGUI>(true);
            if (tmp != null) tmp.text = label;
            foreach (var d in row.GetComponentsInChildren<SettingsDescription>(true))   // the hover panel: this row's own words
                if (description != null) d.SetContent(System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(label.ToLowerInvariant()), description);
                else Object.Destroy(d);
            setup?.Invoke(row);
            row.gameObject.SetActive(true);
            return row;
        }

        private static void Selector(Transform row, string key, string[] names, int fallback)
        {
            var s = row.GetComponentInChildren<HorizontalSelector>(true);
            if (s == null) return;
            s.useLocalization = false;
            s.saveSelected = true;
            s.saveKey = key;
            s.defaultIndex = PlayerPrefs.GetInt("HorizontalSelector_" + key, fallback);
            s.items.Clear();
            foreach (var n in names) s.items.Add(new HorizontalSelector.Item { itemTitle = n });
            s.onValueChanged = new HorizontalSelector.HorizontalSelectorEvent();
            s.onValueChanged.AddListener(i => { PlayerPrefs.SetInt("HorizontalSelector_" + key, i); CrosshairSettings.Reload(); });
        }

        private static void Slider(Transform row, string key, float min, float max, float fallback)
        {
            var s = row.GetComponentInChildren<SliderManager>(true);
            if (s == null || s.mainSlider == null) return;
            s.saveKey = key;
            s.saveValue = true;
            s.usePercent = false;
            s.useRoundValue = false;
            s.onValueChanged = new SliderManager.SliderEvent();
            s.mainSlider.onValueChanged.RemoveAllListeners();
            s.mainSlider.wholeNumbers = false;
            s.mainSlider.minValue = min;
            s.mainSlider.maxValue = max;
            s.mainSlider.value = PlayerPrefs.GetFloat("Slider_" + key, fallback);
            s.mainSlider.onValueChanged.AddListener(v => { PlayerPrefs.SetFloat("Slider_" + key, v); CrosshairSettings.Reload(); });
        }

        private static void Switch(Transform row, string key, bool fallback)
        {
            var s = row.GetComponentInChildren<SwitchManager>(true);
            if (s == null) return;
            s.saveKey = key;
            s.saveValue = true;
            s.isOn = PlayerPrefs.HasKey("Switch_" + key) ? PlayerPrefs.GetString("Switch_" + key) == "true" : fallback;
            if (!PlayerPrefs.HasKey("Switch_" + key)) PlayerPrefs.SetString("Switch_" + key, fallback ? "true" : "false");
            s.onValueChanged = new SwitchManager.SwitchEvent();
            s.onEvents = new UnityEngine.Events.UnityEvent();
            s.offEvents = new UnityEngine.Events.UnityEvent();
            s.onValueChanged.AddListener(on => { PlayerPrefs.SetString("Switch_" + key, on ? "true" : "false"); CrosshairSettings.Reload(); });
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
