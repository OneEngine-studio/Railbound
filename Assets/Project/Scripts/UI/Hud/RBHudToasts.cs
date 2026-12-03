using System.Collections.Generic;
using JUTPS;
using Railbound.Gameplay;
using Railbound.UI.Kit;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Railbound.UI.Hud
{
    /// <summary>
    /// One place for pickup and status messages in a match (docs/aaa-ui-plan.md, phase 2): kit toasts stacked above the vitals,
    /// newest at the bottom, at most three. Armor and medkit pickups are noticed here from the player's own values (armor or medkit
    /// count going up), so every pickup path shows them the same way; other code calls <see cref="Show"/>.
    /// </summary>
    public class RBHudToasts : MonoBehaviour
    {
        private static RBHudToasts instance;
        private const int MaxToasts = 3;
        private const float ToastHeight = 72f, Gap = 8f;
        private static readonly Vector2 Origin = new Vector2(RBTheme.SafeArea, RBTheme.SafeArea + 92f + 16f);   // above the vitals

        private RectTransform root;
        private readonly List<RBToast> toasts = new List<RBToast>();
        private float lastArmor = -1f;
        private int lastMedkits = -1;
        private Object lastPlayer;

        /// <summary>Test aid: the toasts on screen, oldest first.</summary>
        public static int Count => instance != null ? instance.toasts.Count : 0;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (Application.isBatchMode) return;
            SceneManager.sceneLoaded += (s, m) => Ensure();
            Ensure();
        }

        private static void Ensure()
        {
            if (instance != null || Object.FindFirstObjectByType<SegmentedHealthBarUI>() == null) return;   // match scenes only
            new GameObject("[HUD] RB Toasts").AddComponent<RBHudToasts>();
        }

        private void Awake()
        {
            instance = this;
            var canvas = RBWidgets.OverlayCanvas("Canvas", 31, transform);
            canvas.GetComponent<UnityEngine.UI.GraphicRaycaster>().enabled = false;
            root = (RectTransform)canvas.transform;
        }

        private void OnDestroy() { if (instance == this) instance = null; }

        /// <summary>A message for the local player: a title in the accent colour and one line under it.</summary>
        public static void Show(string title, string body, Color accent, float seconds = 3f)
        {
            Ensure();
            if (instance == null) return;
            Debug.Log("[RBHudToasts] " + title + " | " + body);   // tests read toasts from the log (they last 3 s, screenshots miss them)
            instance.Add(title, body, accent, seconds);
        }

        private void Add(string title, string body, Color accent, float seconds)
        {
            var t = RBWidgets.Toast(root, title, body, accent);
            var r = (RectTransform)t.transform;
            r.anchorMin = r.anchorMax = Vector2.zero; r.pivot = Vector2.zero;
            t.Show(seconds);   // (Show takes the current place as home: the stack's layout sets the real one after it)
            toasts.Add(t);
            while (toasts.Count > MaxToasts) { if (toasts[0] != null) Destroy(toasts[0].gameObject); toasts.RemoveAt(0); }
            Layout();
        }

        // newest at the bottom; the older ones step up
        private void Layout()
        {
            toasts.RemoveAll(x => x == null);
            for (int i = 0; i < toasts.Count; i++)
            {
                int fromBottom = toasts.Count - 1 - i;
                toasts[i].Home = Origin + new Vector2(0f, fromBottom * (ToastHeight + Gap));
            }
        }

        private void LateUpdate()
        {
            int before = toasts.Count;
            Layout();
            if (toasts.Count != before) Layout();
            WatchPlayer();
        }

        private void WatchPlayer()
        {
            var pc = LocalPlayer.Controller;
            if (pc == null) return;
            if (pc != lastPlayer) { lastPlayer = pc; lastArmor = -1f; lastMedkits = -1; }
            var armor = pc.GetComponent<BodyArmor>();
            float a = armor != null ? armor.Armor : 0f;
            if (lastArmor >= 0f && a > lastArmor + 0.5f)
                Show("Armor plate", "Armor  " + Mathf.CeilToInt(a) + " / " + Mathf.CeilToInt(BodyArmor.Max), RBTheme.Armor);
            lastArmor = a;
            var med = pc.GetComponent<PlayerMedkitSystem>();
            int m = med != null ? med.CurrentMedkits : -1;
            if (lastMedkits >= 0 && m > lastMedkits)
                Show("+" + (m - lastMedkits) + " Medkit", "You carry " + m, RBTheme.Heal);
            lastMedkits = m;
        }
    }
}
