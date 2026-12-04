using System.Collections;
using System.IO;
using System.Text;
using TMPro;
using UnityEngine;

namespace Railbound.UI
{
    /// <summary>
    /// Test aid, full client: <c>-lobbytour DIR</c> screenshots every lobby screen for a UI review, and only looks: it switches the top
    /// tabs (PLAY, OPERATORS, WEAPONS, BATTLE PASS, CHALLENGES, STORE), opens the inbox and the leaderboards, and never presses a button
    /// that changes the account (no equip, buy, claim, chat or settings save). DIR/lobby_*.png and DIR/lobby.txt (the texts on screen).
    /// </summary>
    public class LobbyTourTestAid : MonoBehaviour
    {
        private string dir;
        private readonly StringBuilder r = new StringBuilder();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            string[] a = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++)
            {
                if (a[i] != "-lobbytour" || Application.isBatchMode) continue;
                var go = new GameObject("[Test] Lobby Tour");
                DontDestroyOnLoad(go);
                go.AddComponent<LobbyTourTestAid>().dir = a[i + 1];
                return;
            }
        }

        private IEnumerator Shot(string name)
        {
            yield return new WaitForSecondsRealtime(2.2f);   // screens animate in
            ScreenCapture.CaptureScreenshot(Path.Combine(dir, "lobby_" + name + ".png"));
            r.AppendLine("== " + name);
            int n = 0;
            foreach (var t in FindObjectsByType<TMP_Text>(FindObjectsSortMode.None))
            {
                if (t == null || !t.isActiveAndEnabled || string.IsNullOrWhiteSpace(t.text) || t.color.a < 0.05f) continue;
                string s = t.text.Replace("\n", " / ");
                if (s.Length > 80) s = s.Substring(0, 80) + "...";
                r.AppendLine($"  {t.fontSize,4:0} {s}");
                if (++n >= 120) break;
            }
            yield return new WaitForSecondsRealtime(0.5f);
        }

        private IEnumerator Start()
        {
            Directory.CreateDirectory(dir);
            float t = 0f;
            while (t < 120f && RailboundYellowHUDController.Instance == null) { t += Time.unscaledDeltaTime; yield return null; }
            var hud = RailboundYellowHUDController.Instance;
            if (hud == null) { Debug.LogError("[LobbyTour] The lobby never loaded."); yield break; }
            yield return new WaitForSecondsRealtime(6f);   // characters and profile data load

            if (hud.SocialHub != null && hud.SocialHub.InboxOpen) hud.SocialHub.SetInbox(false);
            yield return Shot("00_play");
            if (hud.SocialHub != null) { hud.SocialHub.SetInbox(true); yield return Shot("01_play_inbox"); hud.SocialHub.SetInbox(false); }
            string[] names = { "", "02_operators", "03_weapons", "04_battlepass", "05_challenges", "06_store" };
            for (int i = 1; i < names.Length; i++)
            {
                hud.SelectNavTab(i);
                if (i == 5)   // the Store's portraits render a few at a time: wait for them (at most 12 s)
                {
                    float w = 0f;
                    while (w < 12f && OperatorPortraits.Rendered < 8) { w += 0.25f; yield return new WaitForSecondsRealtime(0.25f); }
                    r.AppendLine("portraits rendered " + OperatorPortraits.Rendered + " after " + w.ToString("0.0") + " s");
                }
                yield return Shot(names[i]);
            }
            hud.SelectNavTab(0);
            hud.OpenLeaderboards();
            yield return Shot("07_leaderboards");
            hud.SelectNavTab(0);
            yield return Shot("08_back_to_play");

            File.WriteAllText(Path.Combine(dir, "lobby.txt"), r.ToString());
            Debug.Log("[LobbyTour] DONE");
        }
    }
}
