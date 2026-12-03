using System.Collections.Generic;
using UnityEngine;

namespace Railbound.BR
{
    /// <summary>
    /// The standings of the match on this machine, from what the server announces: every elimination comes with the place the victim
    /// finished in, who got them and with what; the winner comes with the end of the match. Kills are counted from the same
    /// announcements, so bots' kills count too (the participants' own counters on a client follow only human players).
    /// </summary>
    public static class MatchStandings
    {
        public sealed class Row
        {
            public string Name;
            public int Place;            // 0 while still in
            public int Kills;
            public string By = "";       // who eliminated them
            public string Weapon = "";   // with what (a WeaponIds id, "vehicle", or "")
            public bool Headshot, Local, Winner;
        }

        private static readonly Dictionary<string, Row> rows = new Dictionary<string, Row>();
        private static bool hooked;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Hook()
        {
            if (hooked) return;
            hooked = true;
            BRMatchCoordinator.KillOccurred += OnKill;
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += (s, m) => rows.Clear();   // a new match
        }

        private static Row Get(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (!rows.TryGetValue(name, out var r)) rows[name] = r = new Row { Name = name };
            return r;
        }

        private static void OnKill(BRKillInfo k)
        {
            var victim = Get(k.Victim);
            if (victim == null) return;
            victim.Place = k.Placement;
            victim.By = k.Killer ?? "";
            victim.Weapon = k.Weapon ?? "";
            victim.Headshot = k.Headshot;
            victim.Local |= k.VictimIsLocal;
            bool environment = string.IsNullOrEmpty(k.Killer) || k.Killer == "THE STORM" || k.Killer == "ENVIRONMENT" || k.Killer == k.Victim;
            if (!environment)
            {
                var killer = Get(k.Killer);
                killer.Kills++;
                killer.Local |= k.KillerIsLocal;
            }
        }

        /// <summary>Everyone in the match, by place (the winner first, then 2nd, 3rd ...; anyone with no place last).</summary>
        public static List<Row> Table(string winner, string localName)
        {
            var co = BRMatchCoordinator.Instance;
            if (co != null)
                foreach (var p in co.Participants)
                    if (p != null && !string.IsNullOrEmpty(p.DisplayName)) Get(p.DisplayName);
            if (!string.IsNullOrEmpty(winner))
            {
                var w = Get(winner);
                w.Place = 1;
                w.Winner = true;
            }
            if (!string.IsNullOrEmpty(localName) && rows.TryGetValue(localName, out var me)) me.Local = true;
            var list = new List<Row>(rows.Values);
            list.Sort((a, b) =>
            {
                int pa = a.Place > 0 ? a.Place : int.MaxValue, pb = b.Place > 0 ? b.Place : int.MaxValue;
                return pa != pb ? pa.CompareTo(pb) : b.Kills.CompareTo(a.Kills);
            });
            return list;
        }
    }
}
