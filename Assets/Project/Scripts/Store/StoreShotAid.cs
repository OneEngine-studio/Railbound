using System;
using System.Collections;
using System.IO;
using Railbound.Store;
using Railbound.UI.Kit;
using UnityEngine;

namespace Railbound.UI
{
    /// <summary>
    /// Test aid for builds: "-storeshot DIR -storeflow login|launcher|guest|offline" walks the OneEngine sign-in, guest adoption,
    /// account linking and achievements screens with the real buttons' handlers against a local Nakama and Platform API, saves a
    /// screenshot of each step into DIR and quits. Accounts come from -qa-email / -qa-pass / -qa-name (and -qa-taken-email for an
    /// account that already has its own Railbound profile). Does nothing without the arguments.
    /// </summary>
    public sealed class StoreShotAid : MonoBehaviour
    {
        private string dir, flow;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            string d = Arg("-storeshot");
            if (string.IsNullOrEmpty(d) || Application.isBatchMode) return;
            var go = new GameObject("[Test] Store Shots");
            DontDestroyOnLoad(go);
            var aid = go.AddComponent<StoreShotAid>();
            aid.dir = d;
            aid.flow = Arg("-storeflow");
        }

        private static string Arg(string name)
        {
            string[] a = Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++) if (string.Equals(a[i], name, StringComparison.OrdinalIgnoreCase)) return a[i + 1];
            return "";
        }

        private static void Log(string m) => Debug.Log("[StoreShot] " + m);

        private IEnumerator Start()
        {
            Directory.CreateDirectory(dir);
            Log("flow " + flow + ", store api " + (OneEngineApi.Available ? OneEngineApi.BaseUrl : "none"));
            switch (flow)
            {
                case "login": yield return LoginFlow(); break;
                case "launcher": yield return LauncherFlow(); break;
                case "guest": yield return GuestFlow(); break;
                case "offline": yield return OfflineFlow(); break;
                case "coins": yield return CoinsFlow(); break;
                default: Debug.LogError("[StoreShot] unknown -storeflow " + flow); break;
            }
            Log("done");
            yield return new WaitForSecondsRealtime(0.5f);
            Application.Quit(0);
        }

        // ------------------------------------------------------------------ flows
        // the login screen: every step of the panel, a real wrong password, then a real new account into the lobby
        private IEnumerator LoginFlow()
        {
            OneEngineSignInPanel p = null;
            yield return Until(() => (p = LoginPanel()) != null && p.TestMode == "Choice", 90f, "the login panel never offered the ways in");
            if (p == null) yield break;
            yield return new WaitForSecondsRealtime(2.5f);
            yield return Shot("60_login_choice");

            p.TestShow("Email");
            yield return new WaitForSecondsRealtime(0.8f);
            yield return Shot("61_login_email");
            p.TestFill(Arg("-qa-email"), "not-the-password-1");
            p.TestPrimary();
            yield return Until(() => p.TestMode != "Busy", 20f, "sign in never answered");
            yield return new WaitForSecondsRealtime(0.6f);
            Log("wrong password -> mode " + p.TestMode + ", status '" + p.TestStatus + "'");
            yield return Shot("62_login_wrong_password");

            p.TestShow("Forgot");
            yield return new WaitForSecondsRealtime(0.8f);
            yield return Shot("63_login_forgot");
            p.TestShow("Code");
            yield return new WaitForSecondsRealtime(0.8f);
            yield return Shot("64_login_code");

            p.TestShow("Create");
            p.TestFill(Arg("-qa-name"), Arg("-qa-email"), Arg("-qa-pass"));
            yield return new WaitForSecondsRealtime(0.8f);
            yield return Shot("65_login_create");
            p.TestPrimary();
            yield return new WaitForSecondsRealtime(0.15f);
            yield return Shot("66_login_creating");
            yield return ConfirmByMail(p, "66b_login_code_real");
            yield return Lobby();
            if (Hud() == null) { Log("create -> status '" + (p != null ? p.TestStatus : "panel gone") + "'"); yield break; }
            yield return LobbyShots("67", true);
        }

        // started by the launcher with a ticket on a PC that has a guest profile: the adoption offer, then the lobby
        private IEnumerator LauncherFlow()
        {
            OneEngineSignInPanel p = null;
            yield return Until(() => (p = LoginPanel()) != null, 60f, "no login panel");
            if (p != null) { yield return new WaitForSecondsRealtime(0.4f); yield return Shot("70_launcher_signing_in"); }

            GameObject modal = null;
            yield return Until(() => (modal = GameObject.Find("[OneEngine] Guest Progress")) != null || Hud() != null, 60f, "neither the guest offer nor the lobby came");
            if (modal != null)
            {
                yield return new WaitForSecondsRealtime(1.2f);
                yield return Shot("71_guest_progress_offer");
                var move = ButtonIn(modal, "MOVE PROGRESS");
                Log("pressing MOVE PROGRESS (" + (move != null) + ")");
                if (move != null) move.Press();
            }
            else Log("no guest offer (the lobby came first)");
            yield return Lobby();
            if (Hud() == null) yield break;
            Log("account: store=" + AuthenticationService.Instance.IsStoreAccount + " name=" + AuthenticationService.Instance.DisplayName + " coins=" + PlayerProgression.Current.coins + " level=" + PlayerProgression.Current.level);
            yield return LobbyShots("72", true);

            var hud = Hud();
            hud.SelectNavTab(5);
            yield return new WaitForSecondsRealtime(2.5f);
            yield return Shot("76_store_page1");
            var store = FindFirstObjectByType<LobbyStoreScreen>(FindObjectsInactive.Include);
            if (store != null)
            {
                store.TestTurnPage(1);
                yield return new WaitForSecondsRealtime(1.5f);
                yield return Shot("77_store_page2");
            }
        }

        // launcher sign-in, then a coin pack bought in the in-game store: the checkout is real (the Platform API asks Stripe), the
        // payment is a signed test webhook from outside (qa: it waits for DIR/checkout.txt and answers with DIR/paid.flag)
        private IEnumerator CoinsFlow()
        {
            yield return Lobby();
            if (Hud() == null) yield break;
            var auth = AuthenticationService.Instance;
            Log("account: store=" + auth.IsStoreAccount + " name='" + auth.PlayerName + "' display='" + auth.DisplayName + "' coins=" + PlayerProgression.Current.coins);
            yield return new WaitForSecondsRealtime(8f);
            yield return Shot("80_lobby_store_name");
            Hud().SelectNavTab(5);
            yield return new WaitForSecondsRealtime(1.5f);
            var store = FindFirstObjectByType<LobbyStoreScreen>(FindObjectsInactive.Include);
            if (store == null) { Debug.LogError("[StoreShot] no store screen"); yield break; }
            store.TestSetTab(3);
            yield return new WaitForSecondsRealtime(3f);
            yield return Shot("81_store_currency");

            int before = PlayerProgression.Current.coins;
            var checkout = PlayerProgression.CoinCheckoutAsync("coins_2200");
            yield return new WaitUntil(() => checkout.IsCompleted);
            var (status, url, message) = checkout.Result;
            Log("checkout: " + status + " " + url + " " + message);
            if (status != "ok") yield break;
            File.WriteAllText(Path.Combine(dir, "checkout.txt"), url);
            yield return Until(() => File.Exists(Path.Combine(dir, "paid.flag")), 60f, "nobody paid");
            int got = 0;
            for (float t = 0f; t < 20f && got == 0; t += 2f)
            {
                var claim = PlayerProgression.ClaimPurchasesAsync();
                yield return new WaitUntil(() => claim.IsCompleted);
                got = claim.Result;
                if (got == 0) yield return new WaitForSecondsRealtime(2f);
            }
            Log("claimed " + got + " coins: " + before + " -> " + PlayerProgression.Current.coins);
            store.TestSetTab(0);
            store.TestSetTab(3);
            yield return new WaitForSecondsRealtime(2f);
            yield return Shot("82_store_after_purchase");
        }

        // a guest links a OneEngine account from the achievements screen: one that already has a profile (refused), then a new one
        private IEnumerator GuestFlow()
        {
            OneEngineSignInPanel p = null;
            yield return Until(() => (p = LoginPanel()) != null && p.TestMode == "Choice", 90f, "the login panel never offered the ways in");
            if (p == null) yield break;
            p.TestGuest();
            yield return Lobby();
            if (Hud() == null) yield break;
            yield return LobbyShots("80", false);

            var ach = FindFirstObjectByType<LobbyAchievementsScreen>(FindObjectsInactive.Include);
            ach.TestOpenLink();
            OneEngineSignInPanel link = null;
            yield return Until(() => (link = LinkPanel()) != null, 10f, "no link panel");
            if (link == null) yield break;
            yield return new WaitForSecondsRealtime(1.2f);
            yield return Shot("83_link_choice");

            link.TestShow("Email");
            link.TestFill(Arg("-qa-taken-email"), Arg("-qa-pass"));
            link.TestPrimary();
            yield return Until(() => link == null || link.TestMode != "Busy", 30f, "link sign in never answered");
            yield return new WaitForSecondsRealtime(0.6f);
            Log("taken account -> status '" + (link != null ? link.TestStatus : "panel closed") + "'");
            yield return Shot("84_link_in_use");

            if (link == null) yield break;
            link.TestShow("Create");
            link.TestFill(Arg("-qa-name"), Arg("-qa-email"), Arg("-qa-pass"));
            link.TestPrimary();
            yield return ConfirmByMail(link, "84b_link_code_real", false);
            yield return Until(() => link == null, 30f, "the new account was not linked");
            Log("linked: store=" + AuthenticationService.Instance.IsStoreAccount + " name=" + AuthenticationService.Instance.DisplayName);
            yield return new WaitForSecondsRealtime(3f);
            yield return Shot("85_achievements_after_link");
        }

        // With email confirmation on (production), a new account goes to the code step. -qa-mail-dir is the local mail catcher's
        // folder (rb-local-stack/mail): the code really sent to -qa-email is read from it, typed in and confirmed.
        private IEnumerator ConfirmByMail(OneEngineSignInPanel p, string shot, bool lobbyEnds = true)
        {
            string dir = Arg("-qa-mail-dir");
            yield return Until(() => p == null || p.TestMode == "Code" || (lobbyEnds && Hud() != null) || (!lobbyEnds && p.TestMode != "Busy" && p.TestStatus.Length > 0), 30f, "neither the code step nor the lobby came");
            if (p == null || p.TestMode != "Code") { Log("no code step (email confirmation is off)"); yield break; }
            yield return new WaitForSecondsRealtime(0.8f);
            yield return Shot(shot);
            if (string.IsNullOrEmpty(dir)) { Log("code step, but no -qa-mail-dir to read the code from"); yield break; }
            string file = System.IO.Path.Combine(dir, Arg("-qa-email").Trim().ToLowerInvariant() + ".txt");
            string code = null;
            for (float t = 0; t < 30f && code == null; t += 0.5f)
            {
                if (System.IO.File.Exists(file))
                {
                    var m = System.Text.RegularExpressions.Regex.Match(System.IO.File.ReadAllText(file), "\"code\":\"(\\d{6})\"");
                    if (m.Success) code = m.Groups[1].Value;
                }
                if (code == null) yield return new WaitForSecondsRealtime(0.5f);
            }
            Log("code from the mail catcher: " + (code != null ? "found" : "MISSING"));
            if (code == null) yield break;
            p.TestCode(code);
            p.TestPrimary();
            yield return Until(() => p == null || p.TestMode != "Busy", 30f, "the code was never checked");
            Log("code confirmed -> " + (p == null ? "panel closed" : "mode " + p.TestMode + ", status '" + p.TestStatus + "'"));
        }

        // the servers do not answer: the panel says so, with a retry
        private IEnumerator OfflineFlow()
        {
            OneEngineSignInPanel p = null;
            yield return Until(() => (p = LoginPanel()) != null && p.TestStatus == "" && p.TestMode == "Choice" && Heading(p) == "SERVERS UNREACHABLE", 120f, "no offline state");
            yield return new WaitForSecondsRealtime(1f);
            yield return Shot("90_login_offline");
        }

        // ------------------------------------------------------------------ lobby
        private IEnumerator LobbyShots(string n, bool expectToast)
        {
            yield return new WaitForSecondsRealtime(8f);   // characters and the social layer finish loading
            yield return Shot(n + "_lobby_account");
            if (expectToast)
            {
                // a watcher outside the game (qa-prep.js play) reports a match for this account once it sees this file
                File.WriteAllText(Path.Combine(dir, "lobby.flag"), DateTime.UtcNow.ToString("o"));
                float t = 0f;
                while (t < 45f && !ToastVisible()) { t += 0.25f; yield return new WaitForSecondsRealtime(0.25f); }
                bool seen = ToastVisible();
                Log("achievement toast seen: " + seen);
                if (seen) { yield return new WaitForSecondsRealtime(0.6f); yield return Shot(n + "_achievement_toast"); }
            }
            var hud = Hud();
            hud.OpenAchievements();
            yield return new WaitForSecondsRealtime(3f);
            int k = int.Parse(n);
            yield return Shot((k + 1) + "_achievements");
            var last = AchievementService.Last;
            Log("achievements: " + (last != null ? last.unlocked + "/" + last.total + " store=" + last.storeAccount : "none") + ", playtime " + PlaytimeHeartbeat.TotalSeconds + " s");
        }

        private static bool ToastVisible()
        {
            foreach (var t in FindObjectsByType<TMPro.TextMeshProUGUI>(FindObjectsSortMode.None))
                if (t.isActiveAndEnabled && t.text == "ACHIEVEMENT UNLOCKED") return true;
            return false;
        }

        private IEnumerator Lobby() => Until(() => Hud() != null, 120f, "the lobby never loaded");

        // ------------------------------------------------------------------ helpers
        private static RailboundYellowHUDController Hud() => RailboundYellowHUDController.Instance;

        private static OneEngineSignInPanel LoginPanel()
        {
            var go = GameObject.Find("[OneEngine] Sign In");
            return go != null ? go.GetComponent<OneEngineSignInPanel>() : null;
        }

        private static OneEngineSignInPanel LinkPanel()
        {
            var go = GameObject.Find("[OneEngine] Link");
            return go != null ? go.GetComponent<OneEngineSignInPanel>() : null;
        }

        private static string Heading(OneEngineSignInPanel p)
        {
            var h = p.transform.Find("Column/Panel/Heading");
            return h != null ? h.GetComponent<TMPro.TextMeshProUGUI>().text : "";
        }

        private static RBButton ButtonIn(GameObject root, string label)
        {
            foreach (var b in root.GetComponentsInChildren<RBButton>(true))
                if (b.LabelText != null && b.LabelText.text == label) return b;
            return null;
        }

        private static IEnumerator Until(Func<bool> done, float seconds, string failure)
        {
            float t = 0f;
            while (t < seconds && !done()) { t += 0.25f; yield return new WaitForSecondsRealtime(0.25f); }
            if (!done()) Debug.LogError("[StoreShot] " + failure);
        }

        private IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            string path = Path.Combine(dir, name + ".png");
            ScreenCapture.CaptureScreenshot(path);
            yield return null; yield return null;
            Log(path);
        }
    }
}
