using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Railbound.UI.Kit
{
    /// <summary>
    /// HUD SCALE (settings, 80 % to 120 %): in a match, every screen-size-scaled canvas is drawn that much larger or smaller. Each
    /// canvas keeps its own reference resolution; the scale divides it (a smaller reference means larger elements). Canvases made later
    /// in the match (death screen, results, pings) are picked up within half a second; a change in the settings applies the same way.
    /// The lobby keeps its own size.
    /// </summary>
    public class RBHudScale : MonoBehaviour
    {
        private readonly Dictionary<CanvasScaler, Vector2> baseRes = new Dictionary<CanvasScaler, Vector2>();
        private float next, applied = -1f;

        /// <summary>Test aid: canvases scaled, and the scale.</summary>
        public static int Canvases { get; private set; }
        public static float Applied { get; private set; } = 1f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (Application.isBatchMode) return;
            var go = new GameObject("[UI] HUD Scale");
            DontDestroyOnLoad(go);
            go.AddComponent<RBHudScale>();
        }

        private static bool InMatch => Object.FindFirstObjectByType<SegmentedHealthBarUI>() != null;

        private void Update()
        {
            if (Time.unscaledTime < next) return;
            next = Time.unscaledTime + 0.5f;
            float scale = InMatch ? RBTheme.HudScale : 1f;
            bool changed = Mathf.Abs(scale - applied) > 0.001f;
            applied = scale; Applied = scale;
            int n = 0;
            foreach (var s in FindObjectsByType<CanvasScaler>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (s == null || s.uiScaleMode != CanvasScaler.ScaleMode.ScaleWithScreenSize) continue;
                if (!baseRes.TryGetValue(s, out var b)) { b = s.referenceResolution; baseRes[s] = b; changed = true; }
                if (changed) s.referenceResolution = b / scale;
                n++;
            }
            Canvases = n;
            // forget canvases that are gone (the scene changed)
            if (baseRes.Count > n + 32)
            {
                var dead = new List<CanvasScaler>();
                foreach (var k in baseRes.Keys) if (k == null) dead.Add(k);
                foreach (var k in dead) baseRes.Remove(k);
            }
        }
    }
}
