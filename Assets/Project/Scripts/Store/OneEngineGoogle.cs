using System;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace Railbound.Store
{
    /// <summary>
    /// "Continue with Google" through the OneEngine Store, as the launcher does it (one_engine_store/electron/google.cjs): OAuth 2.0
    /// authorization code with PKCE, received on 127.0.0.1 (RFC 8252). The player signs in to Google in their own browser, never in the
    /// game. This class only obtains the authorization code; the store redeems it with Google and decides who the player is.
    /// </summary>
    public static class OneEngineGoogle
    {
        private const string AuthUrl = "https://accounts.google.com/o/oauth2/v2/auth";
        private static CancellationTokenSource active;

        public struct Code { public string code, codeVerifier, nonce, redirectUri, error; }

        public static void Cancel() { try { active?.Cancel(); } catch (ObjectDisposedException) { } }

        /// <summary>Opens Google in the browser and waits (at most 3 minutes) for it to call back.</summary>
        public static async Task<Code> AuthorizeAsync(string clientId)
        {
            Cancel();
            var cts = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            active = cts;
            string verifier = B64(Random(48));
            string challenge;
            using (var sha = SHA256.Create()) challenge = B64(sha.ComputeHash(Encoding.ASCII.GetBytes(verifier)));
            string state = B64(Random(24)), nonce = B64(Random(24));

            int port = FreePort();
            string redirect = "http://127.0.0.1:" + port + "/callback";
            var listener = new HttpListener();
            listener.Prefixes.Add("http://127.0.0.1:" + port + "/");
            try { listener.Start(); }
            catch (Exception e) { return new Code { error = "Could not start the sign-in listener: " + e.Message }; }

            string url = AuthUrl + "?client_id=" + Uri.EscapeDataString(clientId) + "&redirect_uri=" + Uri.EscapeDataString(redirect) +
                         "&response_type=code&scope=" + Uri.EscapeDataString("openid email profile") + "&code_challenge=" + challenge +
                         "&code_challenge_method=S256&state=" + state + "&nonce=" + nonce + "&prompt=select_account";
            Application.OpenURL(url);

            try
            {
                using (cts.Token.Register(() => { try { listener.Stop(); } catch (Exception) { } }))
                {
                    while (true)
                    {
                        HttpListenerContext ctx;
                        try { ctx = await listener.GetContextAsync(); }
                        catch (Exception) { return new Code { error = cts.IsCancellationRequested ? "Google sign-in was cancelled or took too long." : "The sign-in listener stopped." }; }

                        // only our own loopback address may talk to this listener (guards against DNS rebinding)
                        if (ctx.Request.Headers["Host"] != "127.0.0.1:" + port) { Page(ctx, 400, "Not available", "This address is only for Railbound."); continue; }
                        if (ctx.Request.HttpMethod != "GET" || ctx.Request.Url.AbsolutePath != "/callback") { Page(ctx, 404, "Not found", "Nothing here."); continue; }
                        var q = ctx.Request.QueryString;
                        if (q["state"] != state) { Page(ctx, 400, "Sign-in could not be checked", "Go back to Railbound and try again."); continue; }
                        if (!string.IsNullOrEmpty(q["error"]))
                        {
                            Page(ctx, 200, "Sign-in cancelled", "You can close this tab and return to Railbound.");
                            return new Code { error = q["error"] == "access_denied" ? "Google sign-in was cancelled." : "Google reported an error." };
                        }
                        if (string.IsNullOrEmpty(q["code"])) { Page(ctx, 400, "Sign-in incomplete", "Go back to Railbound and try again."); continue; }
                        Page(ctx, 200, "You are signed in", "You can close this tab and return to Railbound.");
                        return new Code { code = q["code"], codeVerifier = verifier, nonce = nonce, redirectUri = redirect };
                    }
                }
            }
            finally
            {
                try { listener.Close(); } catch (Exception) { }
                if (active == cts) active = null;
                cts.Dispose();
            }
        }

        private static void Page(HttpListenerContext ctx, int status, string title, string message)
        {
            try
            {
                string html = "<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>" + title + "</title><style>" +
                              "body{margin:0;min-height:100vh;display:grid;place-items:center;background:#0B0D10;color:#F2F2EE;font:16px/1.5 system-ui,sans-serif}" +
                              "main{max-width:26rem;padding:2rem;text-align:center;border-top:2px solid #FFB547}h1{font-size:1.25rem;margin:0 0 .5rem;letter-spacing:.08em;text-transform:uppercase}" +
                              "p{margin:0;color:#9AA0A6}</style></head><body><main><h1>" + title + "</h1><p>" + message + "</p></main></body></html>";
                var buf = Encoding.UTF8.GetBytes(html);
                ctx.Response.StatusCode = status;
                ctx.Response.ContentType = "text/html; charset=utf-8";
                ctx.Response.Headers["Cache-Control"] = "no-store";
                ctx.Response.ContentLength64 = buf.Length;
                ctx.Response.OutputStream.Write(buf, 0, buf.Length);
                ctx.Response.Close();
            }
            catch (Exception) { }
        }

        private static int FreePort()
        {
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            int port = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return port;
        }

        private static byte[] Random(int n) { var b = new byte[n]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(b); return b; }
        private static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
