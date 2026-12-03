using System.Collections;
using System.IO;
using System.Text;
using UnityEngine;

namespace Railbound.BR
{
    /// <summary>
    /// Test aid, client only: <c>-standingstest DIR</c>. Waits for the results screen at the end of a real match (run it with
    /// <c>-netkill</c> so the player wins it), then writes the standings as shown and the full table behind them to DIR/standings.txt
    /// and saves DIR/results.png.
    /// </summary>
    public class StandingsTestAid : MonoBehaviour
    {
        private string dir;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            string[] a = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++)
            {
                if (a[i] != "-standingstest" || Application.isBatchMode) continue;
                var go = new GameObject("[Test] Standings");
                DontDestroyOnLoad(go);
                go.AddComponent<StandingsTestAid>().dir = a[i + 1];
                return;
            }
        }

        private IEnumerator Start()
        {
            Directory.CreateDirectory(dir);
            var r = new StringBuilder();
            BRMatchHUD hud = null;
            float waited = 0f;
            while (waited < 900f && (hud == null || !hud.ResultsShown))
            {
                if (hud == null) hud = FindFirstObjectByType<BRMatchHUD>();
                waited += 1f;
                yield return new WaitForSecondsRealtime(1f);
            }
            if (hud == null || !hud.ResultsShown) { r.AppendLine("results never shown"); Finish(r); yield break; }
            var co = BRMatchCoordinator.Instance;
            var lp = co != null ? co.LocalParticipant : null;
            r.AppendLine($"results after {waited:0}s; local player '{(lp != null ? lp.DisplayName : "?")}', coordinator total {(co != null ? co.TotalCount : -1)}");
            r.AppendLine("-- as shown");
            r.Append(hud.StandingsText());
            r.AppendLine("-- full table");
            int placed = 0, kills = 0, eliminations = 0;
            foreach (var row in MatchStandings.Table("", ""))
            {
                r.AppendLine($"{(row.Place > 0 ? "#" + row.Place : "-"),-4} {row.Name,-22} kills {row.Kills,-2} by {row.By} ({row.Weapon}{(row.Headshot ? ", head" : "")}){(row.Winner ? " WINNER" : "")}{(row.Local ? " YOU" : "")}");
                if (row.Place > 0) placed++;
                kills += row.Kills;
                if (!row.Winner && row.Place > 0) eliminations++;
            }
            r.AppendLine($"placed {placed}, kills credited {kills}, eliminations {eliminations}");
            ScreenCapture.CaptureScreenshot(Path.Combine(dir, "results.png"));
            yield return new WaitForSecondsRealtime(0.5f);
            Finish(r);
        }

        private void Finish(StringBuilder r)
        {
            File.WriteAllText(Path.Combine(dir, "standings.txt"), r.ToString());
            Debug.Log("[StandingsTest] DONE\n" + r);
        }
    }
}
