using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Railbound.Store
{
    /// <summary>
    /// The player's achievements as the server keeps them (RPC railbound_achievements). Unlocks are decided only on the server, from
    /// match reports and the profile; asking also unlocks anything already earned. This class only reads and shows.
    /// </summary>
    public static class AchievementService
    {
        public sealed class Item
        {
            public string id, name, description, icon;
            public bool hidden, unlocked;
            public long goal, progress, coins, unlockedAt;
        }

        public sealed class Result
        {
            public bool ok;
            public string error;
            public List<Item> items = new List<Item>();
            public int unlocked, total;
            public bool storeAccount;
            public List<string> newlyUnlocked = new List<string>();
        }

        public static Result Last { get; private set; }
        public static event Action Changed;

        public static async Task<Result> LoadAsync()
        {
            var res = new Result();
            var auth = AuthenticationService.Instance;
            if (auth == null || !auth.IsAuthenticated) { res.error = "offline"; return res; }
            try
            {
                await auth.EnsureFreshSessionAsync();
                var r = await auth.Client.RpcAsync(auth.Session, "railbound_achievements", "{}");
                var j = JObject.Parse(r.Payload);
                if ((string)j["status"] != "ok") { res.error = (string)j["status"]; return res; }
                foreach (var a in (JArray)j["achievements"])
                {
                    res.items.Add(new Item
                    {
                        id = (string)a["id"], name = (string)a["name"], description = (string)a["description"], icon = (string)a["icon"] ?? "",
                        hidden = (bool?)a["hidden"] ?? false, unlocked = (bool?)a["unlocked"] ?? false,
                        goal = (long?)a["goal"] ?? 1, progress = (long?)a["progress"] ?? 0, coins = (long?)a["coins"] ?? 0,
                        unlockedAt = a["unlockedAt"] != null && a["unlockedAt"].Type != JTokenType.Null ? (long)a["unlockedAt"] : 0,
                    });
                }
                res.unlocked = (int?)j["unlocked"] ?? 0;
                res.total = (int?)j["total"] ?? res.items.Count;
                res.storeAccount = (bool?)j["store"] ?? false;
                if (j["newlyUnlocked"] is JArray fresh) foreach (var f in fresh) res.newlyUnlocked.Add((string)f["name"]);
                res.ok = true;
                Last = res;
                Changed?.Invoke();
                // a retroactive unlock pays coins: let the coin counter follow
                if (res.newlyUnlocked.Count > 0) _ = PlayerProgression.LoadAsync();
            }
            catch (Exception ex) { res.error = ex.Message; Debug.LogWarning("[Achievements] " + ex.Message); }
            return res;
        }
    }
}
