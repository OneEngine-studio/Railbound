using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Railbound.UI.Kit
{
    /// <summary>
    /// The pause menu (the Reach UI pack's, in the match scene) in the RB UI Kit's look (docs/aaa-ui-plan.md, phase 6): the PAUSED tag is
    /// amber with dark text, and the highlighted menu entry glows amber. Applied in code while the menu is open, because the menu lives
    /// in the map scene (not in git) and the pack's own theme colouring is switched off on just those pieces so it does not put them back.
    /// </summary>
    public class RBPauseStyle : MonoBehaviour
    {
        /// <summary>Test aid: pause menus restyled.</summary>
        public static int Styled { get; private set; }
        private float next;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (Application.isBatchMode) return;
            var go = new GameObject("[UI] Pause Style");
            DontDestroyOnLoad(go);
            go.AddComponent<RBPauseStyle>();
        }

        private void LateUpdate()
        {
            if (Time.unscaledTime < next) return;
            next = Time.unscaledTime + 0.2f;
            // the pack's controller can sit on an inactive object while its panel shows: go by the visible "Paused" panel
            foreach (var menu in FindObjectsByType<Michsky.UI.Reach.PauseMenuManager>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (menu == null) continue;
                var paused = (menu.pauseMenuCanvas != null ? Find(menu.pauseMenuCanvas.transform, "Paused") : null) ?? Find(menu.transform, "Paused");
                if (paused == null || !paused.gameObject.activeInHierarchy) continue;
                Style(paused);
            }
        }

        private static void Style(Transform paused)
        {
            var label = Find(paused, "Paused Label");
            if (label != null)
            {
                Paint(Find(label, "Background"), RBTheme.Signal);
                Paint(Find(label, "Text"), RBTheme.OnSignal);
            }
            var list = Find(paused, "Menu List");
            if (list != null)
                foreach (Transform entry in list)
                {
                    var hi = Find(entry, "Highlighted");
                    if (hi == null) continue;
                    Paint(Find(hi, "Glow"), RBTheme.WithAlpha(RBTheme.Signal, 0.3f));
                    Paint(Find(hi, "Text"), RBTheme.Signal);
                }
            Styled++;
        }

        private static void Paint(Transform t, Color c)
        {
            if (t == null) return;
            foreach (var comp in t.GetComponents<MonoBehaviour>())
                if (comp != null && comp.GetType().Name.StartsWith("UIManager")) comp.enabled = false;   // the pack's theme colour
            var g = t.GetComponent<Graphic>();
            if (g != null && g.color != c) g.color = c;
        }

        private static Transform Find(Transform t, string name)
        {
            if (t.name == name) return t;
            foreach (Transform c in t) { var f = Find(c, name); if (f != null) return f; }
            return null;
        }
    }
}
