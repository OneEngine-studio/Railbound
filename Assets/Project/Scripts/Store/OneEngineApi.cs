using System;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

namespace Railbound.Store
{
    /// <summary>
    /// The game's client of the OneEngine Store Platform API (one_engine_store/services/platform-api): store accounts and launch
    /// tickets. The game never sends a store token or password to Nakama: it asks the store for a single-use launch ticket and signs in
    /// to Nakama with it; Nakama redeems the ticket with the store itself (docs/characters-and-store-plan.md, 2.2).
    /// The address comes from <see cref="ServerConfig.StoreApiUrl"/>; a test build may use "-test-store http://127.0.0.1:PORT" (this
    /// machine only).
    /// </summary>
    public static class OneEngineApi
    {
        /// <summary>The store account the player signed in to in the game (kept in memory only, never saved).</summary>
        public sealed class Account
        {
            public string accessToken, refreshToken, userId, email, displayName;
            public bool emailVerified;
        }

        /// <summary>A reply: ok, or the store's error code and its message (written for players).</summary>
        public struct Reply
        {
            public bool ok;
            public int status;
            public string code, message;
            public JObject body;
            public static Reply Fail(int status, string code, string message) => new Reply { ok = false, status = status, code = code, message = message };
        }

        private static string baseUrl;
        private static bool read;

        /// <summary>The Platform API address, or "" when this build has none (no in-game store sign-in then).</summary>
        public static string BaseUrl
        {
            get
            {
                if (read) return baseUrl;
                read = true;
                baseUrl = (ServerConfig.StoreApiUrl ?? "").TrimEnd('/');
                string test = ArgValue("-test-store");
                if (!string.IsNullOrEmpty(test))
                {
                    if (Uri.TryCreate(test, UriKind.Absolute, out var uri) && uri.IsLoopback) baseUrl = test.TrimEnd('/');
                    else Debug.LogWarning("[Store] -test-store ignored: only a Platform API on this machine (127.0.0.1 / localhost) can be used for tests.");
                }
                return baseUrl;
            }
        }

        public static bool Available => !string.IsNullOrEmpty(BaseUrl);

        // ------------------------------------------------------------------ accounts
        public static async Task<(Reply reply, Account account)> SignInAsync(string email, string password)
        {
            var r = await SendAsync("POST", "/v1/auth/login", new { email, password });
            return (r, r.ok ? ReadAccount(r.body) : null);
        }

        public static async Task<(Reply reply, Account account)> RegisterAsync(string email, string password, string displayName)
        {
            var r = await SendAsync("POST", "/v1/auth/register", new { email, password, displayName });
            return (r, r.ok ? ReadAccount(r.body) : null);
        }

        public static Task<Reply> VerifyEmailAsync(Account a, string code) => SendAsync("POST", "/v1/auth/verify-email", new { code }, a.accessToken);
        public static Task<Reply> ResendCodeAsync(Account a) => SendAsync("POST", "/v1/auth/resend-verification", new { }, a.accessToken);
        public static Task<Reply> ForgotPasswordAsync(string email) => SendAsync("POST", "/v1/auth/forgot-password", new { email });
        public static Task<Reply> ResetPasswordAsync(string email, string code, string newPassword) => SendAsync("POST", "/v1/auth/reset-password", new { email, code, newPassword });

        /// <summary>The Google client id when the store offers Google sign-in, else null.</summary>
        public static async Task<string> GoogleClientIdAsync()
        {
            var r = await SendAsync("GET", "/v1/auth/providers", null, null, 4);
            if (!r.ok || r.body == null || r.body["google"] == null || r.body["google"].Type == JTokenType.Null) return null;
            return (string)r.body["google"]["clientId"];
        }

        public static async Task<(Reply reply, Account account)> GoogleAsync(string code, string codeVerifier, string nonce, string redirectUri)
        {
            var r = await SendAsync("POST", "/v1/auth/google", new { code, codeVerifier, nonce, redirectUri });
            return (r, r.ok ? ReadAccount(r.body) : null);
        }

        // ------------------------------------------------------------------ the game
        /// <summary>
        /// A single-use launch ticket for Nakama. Claims the free game first when the account does not own it yet. The build id is
        /// the game version: a version the store has blocked gets "build_blocked".
        /// </summary>
        public static async Task<(Reply reply, string ticket)> LaunchTicketAsync(Account a, string deviceId)
        {
            var body = new { productId = ServerConfig.StoreProductId, buildId = Application.version, platform = "win64", deviceId };
            var r = await SendAsync("POST", "/v1/launch-tickets", body, a.accessToken);
            if (!r.ok && r.code == "not_entitled")
            {
                var claim = await SendAsync("POST", "/v1/library/" + ServerConfig.StoreProductId + "/claim", new { }, a.accessToken);
                if (!claim.ok) return (claim, null);
                r = await SendAsync("POST", "/v1/launch-tickets", body, a.accessToken);
            }
            return (r, r.ok ? (string)r.body["ticket"] : null);
        }

        // ------------------------------------------------------------------ transport
        private static Account ReadAccount(JObject b)
        {
            if (b == null) return null;
            var u = b["user"] as JObject;
            return new Account
            {
                accessToken = (string)b["accessToken"], refreshToken = (string)b["refreshToken"],
                userId = u != null ? (string)u["userId"] : null, email = u != null ? (string)u["email"] : null,
                displayName = u != null ? (string)u["displayName"] : null,
                emailVerified = u != null && u["emailVerified"] != null && u["emailVerified"].Type == JTokenType.Boolean && (bool)u["emailVerified"],
            };
        }

        private static async Task<Reply> SendAsync(string method, string path, object body, string token = null, int timeout = 15)
        {
            if (!Available) return Reply.Fail(0, "unavailable", "OneEngine sign-in is not available in this version.");
            using (var req = new UnityWebRequest(BaseUrl + path, method))
            {
                if (body != null)
                {
                    req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(body)));
                    req.SetRequestHeader("Content-Type", "application/json");
                }
                req.downloadHandler = new DownloadHandlerBuffer();
                if (!string.IsNullOrEmpty(token)) req.SetRequestHeader("Authorization", "Bearer " + token);
                req.timeout = timeout;
                var op = req.SendWebRequest();
                while (!op.isDone) await Task.Yield();

                int status = (int)req.responseCode;
                JObject json = null;
                try { if (!string.IsNullOrEmpty(req.downloadHandler.text)) json = JObject.Parse(req.downloadHandler.text); } catch (Exception) { json = null; }
                if (req.result == UnityWebRequest.Result.ConnectionError || status == 0)
                    return Reply.Fail(0, "offline", "The OneEngine Store cannot be reached. Check your connection and try again.");
                if (status >= 200 && status < 300) return new Reply { ok = true, status = status, body = json };
                var err = json != null ? json["error"] as JObject : null;
                string code = err != null ? (string)err["code"] : "http_" + status;
                string message = err != null ? (string)err["message"] : "The OneEngine Store answered with an error (" + status + ").";
                return Reply.Fail(status, code, message);
            }
        }

        private static string ArgValue(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++) if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            return "";
        }
    }
}
