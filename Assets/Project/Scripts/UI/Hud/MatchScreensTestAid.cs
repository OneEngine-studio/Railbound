using System.Collections;
using System.IO;
using JUTPS;
using Railbound.BR;
using UnityEngine;

namespace Railbound.UI.Hud
{
    /// <summary>
    /// Test aid for the match screens (docs/aaa-ui-plan.md, phase 3). Client: <c>-matchscreens DIR</c> screenshots the full map, the
    /// pause menu, the death screen and the spectator view in one match. Server: <c>-matchscreens-kill SECONDS</c> eliminates every
    /// player (not the bots) that long after the match went live, credited to the nearest bot, so the client sees a real elimination.
    /// DIR/screen_*.png.
    /// </summary>
    public class MatchScreensTestAid : MonoBehaviour
    {
        private string dir;
        private float killAfter = -1f;
        private static bool scaleSet, hadScale;
        private static float oldScale = 1f;

        private static void RestoreScale()
        {
            if (!scaleSet) return;
            string k = "Slider_" + Kit.RBTheme.HudScalePref;
            if (hadScale) PlayerPrefs.SetFloat(k, oldScale); else PlayerPrefs.DeleteKey(k);
            PlayerPrefs.Save();
            scaleSet = false;
        }

        private void OnApplicationQuit() { RestoreScale(); }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            string[] a = System.Environment.GetCommandLineArgs();
            string d = null; float kill = -1f;
            for (int i = 0; i < a.Length - 1; i++)
            {
                if (a[i] == "-matchscreens") d = a[i + 1];
                if (a[i] == "-hudscale" && float.TryParse(a[i + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float hs))
                {
                    // test the HUD SCALE setting; the player's own value is put back at the end (the settings are shared with the game)
                    string k = "Slider_" + Kit.RBTheme.HudScalePref;
                    hadScale = PlayerPrefs.HasKey(k); oldScale = PlayerPrefs.GetFloat(k, 1f);
                    PlayerPrefs.SetFloat(k, hs); scaleSet = true;
                }
                if (a[i] == "-matchscreens-kill") float.TryParse(a[i + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out kill);
            }
            if (d == null && kill < 0f) return;
            if (d != null && Application.isBatchMode) return;
            var go = new GameObject("[Test] Match Screens");
            DontDestroyOnLoad(go);
            var aid = go.AddComponent<MatchScreensTestAid>();
            aid.dir = d; aid.killAfter = kill;
        }

        private IEnumerator Start()
        {
            float t = 0f;
            while (t < 240f && (BRMatchCoordinator.Instance == null || !BRMatchCoordinator.Instance.IsMatchLive)) { t += 0.5f; yield return new WaitForSecondsRealtime(0.5f); }
            if (killAfter >= 0f) { yield return ServerKill(); yield break; }
            yield return ClientShots();
        }

        // ---------------------------------------------------------------- server
        private IEnumerator ServerKill()
        {
            yield return new WaitForSecondsRealtime(killAfter);
            foreach (var np in FindObjectsByType<JUNetworkPlayer>(FindObjectsSortMode.None))
            {
                var hp = np != null ? np.GetComponent<JUHealth>() : null;
                if (hp == null || hp.IsDead) continue;
                GameObject bot = null; float best = float.MaxValue;
                foreach (var b in FindObjectsByType<BRNetBot>(FindObjectsSortMode.None))
                {
                    var bh = b.GetComponent<JUHealth>();
                    if (bh == null || bh.IsDead) continue;
                    float d = (b.transform.position - np.transform.position).sqrMagnitude;
                    if (d < best) { best = d; bot = b.gameObject; }
                }
                JUHealth.PendingAttacker = bot;
                hp.DoDamage(hp.Health + 500f, np.transform.position + Vector3.up);
                JUHealth.PendingAttacker = null;
                Debug.Log("[MatchScreens] Eliminated " + np.name + " (credited to " + (bot != null ? bot.name : "nobody") + ").");
            }
        }

        // ---------------------------------------------------------------- client
        private IEnumerator Shot(string name)
        {
            ScreenCapture.CaptureScreenshot(Path.Combine(dir, "screen_" + name + ".png"));
            yield return new WaitForSecondsRealtime(0.5f);
        }

        private IEnumerator ClientShots()
        {
            Directory.CreateDirectory(dir);
            yield return new WaitForSecondsRealtime(6f);

            var map = Map1MiniMapController.Instance;
            if (map != null)
            {
                map.SetFullMap(true);
                yield return new WaitForSecondsRealtime(1.5f);
                yield return Shot("1_map");
                map.SetFullMap(false);
                yield return new WaitForSecondsRealtime(1f);
            }

            var pause = FindFirstObjectByType<Michsky.UI.Reach.PauseMenuManager>(FindObjectsInactive.Include);
            if (pause != null)
            {
                pause.OpenPauseMenu();
                yield return new WaitForSecondsRealtime(1.5f);
                Debug.Log($"[MatchScreens] pause menu styled {Kit.RBPauseStyle.Styled > 0}; HUD scale {Kit.RBHudScale.Applied:0.00} on {Kit.RBHudScale.Canvases} canvases");
                yield return Shot("2_pause");
                pause.ClosePauseMenu();
                yield return new WaitForSecondsRealtime(1f);
            }

            float t = 0f;
            while (t < 120f && !DeathScreenUI.IsShowing) { t += 0.25f; yield return new WaitForSecondsRealtime(0.25f); }
            Debug.Log("[MatchScreens] death screen " + (DeathScreenUI.IsShowing ? "up" : "never came"));
            if (DeathScreenUI.IsShowing)
            {
                yield return new WaitForSecondsRealtime(2.4f);
                yield return Shot("3_death");
                t = 0f;
                while (t < 30f && BRMatchHUD.Spectated == null) { t += 0.25f; yield return new WaitForSecondsRealtime(0.25f); }
                yield return new WaitForSecondsRealtime(2f);
                Debug.Log("[MatchScreens] spectating " + (BRMatchHUD.Spectated != null ? BRMatchHUD.Spectated.name : "nobody"));
                yield return Shot("4_spectate");
            }
            RestoreScale();
            Debug.Log("[MatchScreens] DONE");
        }
    }
}
