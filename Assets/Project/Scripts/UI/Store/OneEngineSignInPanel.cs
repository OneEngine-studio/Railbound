using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Railbound.Store;
using Railbound.UI.Kit;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Railbound.UI
{
    /// <summary>
    /// SIGN IN with the OneEngine Store (docs/characters-and-store-plan.md, 2.7), built in code with the RB UI Kit:
    ///   login screen  a column on the left of the key art: SIGN IN WITH ONEENGINE (primary), CONTINUE WITH GOOGLE (only when the store
    ///                 offers it), PLAY AS GUEST (ghost). The email form, account creation, the 6-digit email code and password reset
    ///                 slide into the same panel. Errors stay inline under the form. Started by the launcher: one status line.
    ///   lobby         the same steps in a modal, to add a OneEngine account to a guest ("link"): the guest's progress stays.
    /// The panel only talks to the store for the account and a launch ticket; Nakama redeems the ticket itself.
    /// </summary>
    public sealed class OneEngineSignInPanel : MonoBehaviour
    {
        private enum Mode { Choice, Email, Create, Code, Forgot, Reset, Busy, Launcher }

        /// <summary>Raised in link mode when the account was linked (or the player closed the panel: false).</summary>
        public event Action<bool> Finished;
        /// <summary>Login screen: the guest button (the login screen signs in as a guest as it always did).</summary>
        public Func<Task<AuthResult>> PlayAsGuest;

        private bool linkMode;
        private Mode mode = Mode.Choice, before = Mode.Choice;
        private RectTransform column, body;
        private CanvasGroup bodyGroup;
        private VerticalLayoutGroup bodyLayout;
        private TextMeshProUGUI heading, sub, status;
        private Image statusEdge;
        private RectTransform busyBar, busyTrack;
        private float slide = 1f;
        private string googleClientId;
        private bool googleChecked;
        private OneEngineApi.Account account;
        private string email = "", lastError = "";
        private readonly List<TMP_InputField> fields = new List<TMP_InputField>();
        private RBButton primary;
        private Action back;
        private TMP_InputField codeInput;
        private readonly List<TextMeshProUGUI> codeDigits = new List<TextMeshProUGUI>();
        private readonly List<Image> codeBoxes = new List<Image>();

        // ------------------------------------------------------------------ creation
        /// <summary>The login screen's panel (left column of the login screen).</summary>
        public static OneEngineSignInPanel CreateForLogin()
        {
            var c = RBWidgets.OverlayCanvas("[OneEngine] Sign In", 95);
            var p = c.gameObject.AddComponent<OneEngineSignInPanel>();
            p.Build(false);
            return p;
        }

        /// <summary>The lobby's modal: add a OneEngine account to the guest that is signed in.</summary>
        public static OneEngineSignInPanel CreateForLink()
        {
            var c = RBWidgets.OverlayCanvas("[OneEngine] Link", 120);
            var p = c.gameObject.AddComponent<OneEngineSignInPanel>();
            p.linkMode = true;
            p.Build(true);
            return p;
        }

        private void Build(bool modal)
        {
            EnsureEventSystem();
            var root = (RectTransform)transform;
            if (modal)
            {
                var dim = RBWidgets.Fill("Dim", root, new Color(0f, 0f, 0f, 0.7f)); RBWidgets.Stretch(dim.rectTransform); dim.raycastTarget = true;
            }
            else
            {
                // the key art stays visible on the right; the left fades to ink so the column reads on any frame of it
                var shade = RBWidgets.Fill("Shade", root, RBTheme.WithAlpha(RBTheme.InkSolid, 0.94f), RBTheme.FadeRight);
                shade.rectTransform.anchorMin = Vector2.zero; shade.rectTransform.anchorMax = new Vector2(0.62f, 1f);
                shade.rectTransform.offsetMin = shade.rectTransform.offsetMax = Vector2.zero;
                shade.raycastTarget = true;
            }

            column = RBWidgets.Rect("Column", root);
            if (modal) RBWidgets.Place(column, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(560f, 0f));
            else RBWidgets.Place(column, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(150f, 0f), new Vector2(560f, 0f));
            RBWidgets.Column(column, 0f);
            column.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            if (!modal)
            {
                var eyebrow = RBWidgets.Label("Eyebrow", column, "OneEngine Store", RBTheme.Signal);
                RBWidgets.Size(eyebrow, -1f, 22f);
                var title = RBWidgets.Text("Title", column, "RAILBOUND", RBTheme.SizeTitle, RBTheme.Weight.Bold, RBTheme.Text, TextAlignmentOptions.Left, RBTheme.TrackTitle);
                RBWidgets.Size(title, -1f, 84f);
                RBWidgets.Size(RBWidgets.Rect("Gap", column), -1f, 28f);
            }

            var panel = RBWidgets.Panel("Panel", column, raised: false, accent: RBWidgets.Side.Top);
            // fully opaque: UI blends in linear space, so even 4% see-through lets bright text behind show as a ghost
            panel.color = RBTheme.WithAlpha(RBTheme.InkSolid, 1f);
            var pr = panel.rectTransform;
            RBWidgets.Column(pr, RBTheme.Gap3, TextAnchor.UpperLeft, new RectOffset(36, 36, 32, 32));
            panel.raycastTarget = true;

            heading = RBWidgets.Text("Heading", pr, "SIGN IN", RBTheme.SizeHeading, RBTheme.Weight.Bold, RBTheme.Text, TextAlignmentOptions.Left, RBTheme.TrackHeading);
            RBWidgets.Size(heading, -1f, 34f);
            sub = RBWidgets.Text("Sub", pr, "", 17f, RBTheme.Weight.Medium, RBTheme.TextDim);
            sub.enableWordWrapping = true;

            body = RBWidgets.Rect("Body", pr);
            bodyLayout = RBWidgets.Column(body, RBTheme.Gap3);
            bodyGroup = body.gameObject.AddComponent<CanvasGroup>();

            // the inline status: under the panel on the login screen, inside it in the modal (never loose over a dimmed screen)
            var st = RBWidgets.Rect("Status", modal ? pr : column);
            RBWidgets.Column(st, 6f, TextAnchor.UpperLeft, new RectOffset(0, 0, 14, 0));
            var line = RBWidgets.Rect("Line", st);
            RBWidgets.Row(line, 12f, TextAnchor.UpperLeft);
            statusEdge = RBWidgets.Fill("Edge", line, RBTheme.Danger);
            RBWidgets.Size(statusEdge, 3f, 22f);
            status = RBWidgets.Text("Text", line, "", 17f, RBTheme.Weight.SemiBold, RBTheme.Text);
            status.enableWordWrapping = true;
            RBWidgets.Size(status, modal ? 470f : 520f);
            busyTrack = RBWidgets.Fill("BusyTrack", st, RBTheme.Line).rectTransform;
            RBWidgets.Size(busyTrack, -1f, 2f);
            busyBar = RBWidgets.Fill("Sweep", busyTrack, RBTheme.Signal).rectTransform;
            busyBar.anchorMin = new Vector2(0f, 0f); busyBar.anchorMax = new Vector2(0f, 1f); busyBar.pivot = new Vector2(0f, 0.5f); busyBar.sizeDelta = new Vector2(120f, 0f);
            SetStatus("", false);

            if (!modal)
            {
                var foot = RBWidgets.Text("Version", column, "V" + Application.version + (OneEngineApi.Available ? "" : "   |   OFFLINE ACCOUNTS"), RBTheme.SizeCaption, RBTheme.Weight.SemiBold, RBTheme.TextFaint, TextAlignmentOptions.Left, RBTheme.TrackLabel);
                RBWidgets.Size(foot, -1f, 40f);
                foot.alignment = TextAlignmentOptions.BottomLeft;
            }
        }

        // ------------------------------------------------------------------ public
        /// <summary>The first step: the ways to sign in.</summary>
        public void ShowChoice(string error = null)
        {
            Show(Mode.Choice);
            if (!string.IsNullOrEmpty(error)) SetStatus(error, true);
        }

        /// <summary>Started by the launcher: only what is happening.</summary>
        public void ShowLauncher() => Show(Mode.Launcher);

        /// <summary>Before the ways in are offered: the server check.</summary>
        public void ShowConnecting()
        {
            Show(Mode.Launcher);
            Head("SIGN IN", null);
            SetStatus("CONNECTING TO THE RAILBOUND SERVERS", false, true);
        }

        /// <summary>The Railbound servers did not answer: say so here, with a retry.</summary>
        public void ShowOffline(Action retry)
        {
            Show(Mode.Choice);
            for (int i = body.childCount - 1; i >= 0; i--) Destroy(body.GetChild(i).gameObject);
            primary = null; back = null;
            Head("SERVERS UNREACHABLE", "We could not reach the Railbound servers. Check your internet connection and try again.");
            primary = Btn("TRY AGAIN", RBButton.Kind.Primary, () => { ShowConnecting(); retry?.Invoke(); }, "ENTER");
        }

        public void Close() { Destroy(gameObject); }

        // test aid (StoreShotAid): drive the steps exactly as the buttons and fields do
        public string TestMode => mode.ToString();
        public string TestStatus => status != null ? status.text : "";
        public void TestShow(string m) { if (Enum.TryParse(m, out Mode x)) Show(x); }
        public void TestFill(params string[] values) { for (int i = 0; i < values.Length && i < fields.Count; i++) fields[i].text = values[i]; }
        public void TestPrimary() { if (primary != null) primary.Press(); }
        public void TestGuest() => _ = GuestAsync();
        public void TestCode(string code) { if (codeInput != null) codeInput.text = code; }

        // ------------------------------------------------------------------ steps
        private void Show(Mode m)
        {
            if (m != Mode.Busy) before = m;
            mode = m;
            for (int i = body.childCount - 1; i >= 0; i--) Destroy(body.GetChild(i).gameObject);
            fields.Clear(); codeDigits.Clear(); codeBoxes.Clear(); codeInput = null; primary = null; back = null;
            SetStatus("", false);
            slide = RBTheme.ReduceMotion ? 1f : 0f;
            switch (m)
            {
                case Mode.Choice: BuildChoice(); break;
                case Mode.Email: BuildEmail(); break;
                case Mode.Create: BuildCreate(); break;
                case Mode.Code: BuildCode(); break;
                case Mode.Forgot: BuildForgot(); break;
                case Mode.Reset: BuildReset(); break;
                case Mode.Launcher: Head("SIGNING IN", "Signing in with your OneEngine account."); SetStatus("SIGNING IN WITH ONEENGINE", false, true); break;
            }
            if (fields.Count > 0) Focus(fields[0]);
        }

        private void Head(string h, string s)
        {
            heading.text = h;
            sub.text = s ?? "";
            sub.gameObject.SetActive(!string.IsNullOrEmpty(s));
        }

        private void BuildChoice()
        {
            if (linkMode) Head("LINK ONEENGINE", "Add a OneEngine account to this guest profile. Your level, coins and operators stay, and you can sign in with it on any PC.");
            else Head("SIGN IN", "Your progress follows your OneEngine account to any PC.");
            if (OneEngineApi.Available)
            {
                primary = Btn("SIGN IN WITH ONEENGINE", RBButton.Kind.Primary, () => Show(Mode.Email), "ENTER");
                var g = Btn("CONTINUE WITH GOOGLE", RBButton.Kind.Secondary, () => _ = GoogleAsync());
                g.gameObject.SetActive(googleClientId != null);
                if (!googleChecked) _ = CheckGoogleAsync(g);
            }
            if (linkMode)
            {
                back = () => Finish(false);
                Btn("NOT NOW", RBButton.Kind.Ghost, back, "ESC");
                return;
            }
            if (PlayAsGuest == null)
            {
                Note("Use your OneEngine Store account, the same one as in the launcher.");
                return;
            }
            if (OneEngineApi.Available) Divider("OR");
            var guest = Btn("PLAY AS GUEST", OneEngineApi.Available ? RBButton.Kind.Ghost : RBButton.Kind.Primary, () => _ = GuestAsync());
            if (!OneEngineApi.Available) primary = guest;
            Note(OneEngineApi.Available ? "Guest progress stays on this PC. You can add a OneEngine account to it later." : "Start the game from the OneEngine launcher to play with your OneEngine account.");
        }

        private void BuildEmail()
        {
            Head("SIGN IN WITH ONEENGINE", null);
            var e = Field("Email", "you@example.com", false, 254); e.text = email; e.contentType = TMP_InputField.ContentType.EmailAddress;
            var p = Field("Password", "", true, 128);
            primary = Btn("SIGN IN", RBButton.Kind.Primary, () => _ = SignInAsync(e.text, p.text), "ENTER");
            var row = Row();
            Btn("CREATE ACCOUNT", RBButton.Kind.Ghost, () => { email = e.text; Show(Mode.Create); }, null, row, 236f);
            Btn("FORGOT PASSWORD", RBButton.Kind.Ghost, () => { email = e.text; Show(Mode.Forgot); }, null, row, 236f);
            back = () => Show(Mode.Choice);
            Btn("BACK", RBButton.Kind.Ghost, back, "ESC");
        }

        private void BuildCreate()
        {
            Head("CREATE ONEENGINE ACCOUNT", "One account for the OneEngine Store and Railbound.");
            var n = Field("Callsign", "2 to 32 letters or numbers", false, 32);
            var e = Field("Email", "you@example.com", false, 254); e.text = email; e.contentType = TMP_InputField.ContentType.EmailAddress;
            var p = Field("Password", "at least 10 characters", true, 128);
            primary = Btn("CREATE ACCOUNT", RBButton.Kind.Primary, () => _ = CreateAsync(n.text, e.text, p.text), "ENTER");
            back = () => Show(Mode.Email);
            Btn("BACK", RBButton.Kind.Ghost, back, "ESC");
        }

        private void BuildCode()
        {
            Head("CONFIRM YOUR EMAIL", "We sent a 6 digit code to " + (account != null && !string.IsNullOrEmpty(account.email) ? account.email : "your email") + ".");
            CodeBoxes();
            primary = Btn("CONFIRM", RBButton.Kind.Primary, () => _ = ConfirmCodeAsync(codeInput.text), "ENTER");
            Btn("SEND A NEW CODE", RBButton.Kind.Ghost, () => _ = ResendAsync());
            back = () => Show(Mode.Email);
            Btn("BACK", RBButton.Kind.Ghost, back, "ESC");
            Focus(codeInput);
        }

        private void BuildForgot()
        {
            Head("RESET PASSWORD", "We send a 6 digit code to your email. You choose a new password with it.");
            var e = Field("Email", "you@example.com", false, 254); e.text = email; e.contentType = TMP_InputField.ContentType.EmailAddress;
            primary = Btn("SEND CODE", RBButton.Kind.Primary, () => _ = ForgotAsync(e.text), "ENTER");
            back = () => Show(Mode.Email);
            Btn("BACK", RBButton.Kind.Ghost, back, "ESC");
        }

        private void BuildReset()
        {
            Head("NEW PASSWORD", "Enter the code we sent to " + email + " and your new password.");
            CodeBoxes();
            var p = Field("New password", "at least 10 characters", true, 128);
            primary = Btn("SET PASSWORD", RBButton.Kind.Primary, () => _ = ResetAsync(codeInput.text, p.text), "ENTER");
            back = () => Show(Mode.Forgot);
            Btn("BACK", RBButton.Kind.Ghost, back, "ESC");
            Focus(codeInput);
        }

        // ------------------------------------------------------------------ actions
        private async Task CheckGoogleAsync(RBButton button)
        {
            googleChecked = true;
            googleClientId = await OneEngineApi.GoogleClientIdAsync();
            if (button != null) button.gameObject.SetActive(googleClientId != null);
        }

        private async Task SignInAsync(string mail, string password)
        {
            email = (mail ?? "").Trim();
            if (email.Length == 0 || string.IsNullOrEmpty(password)) { Error("Enter your email and password."); return; }
            Busy("SIGNING IN");
            var (r, acc) = await OneEngineApi.SignInAsync(email, password);
            if (this == null) return;
            if (!r.ok) { Error(r.message); return; }
            await ContinueAsync(acc);
        }

        private async Task CreateAsync(string name, string mail, string password)
        {
            email = (mail ?? "").Trim();
            name = (name ?? "").Trim();
            if (name.Length < 2) { Error("Choose a callsign of 2 to 32 characters."); return; }
            if (email.IndexOf('@') < 1) { Error("Enter a valid email address."); return; }
            Busy("CREATING ACCOUNT");
            var (r, acc) = await OneEngineApi.RegisterAsync(email, password, name);
            if (this == null) return;
            if (!r.ok) { Error(r.message); return; }
            await ContinueAsync(acc);
        }

        private async Task ConfirmCodeAsync(string code)
        {
            if (account == null) { Show(Mode.Email); return; }
            if ((code ?? "").Length != 6) { Error("Enter all 6 digits of the code."); return; }
            Busy("CHECKING CODE");
            var r = await OneEngineApi.VerifyEmailAsync(account, code);
            if (this == null) return;
            if (!r.ok) { Error(r.message); return; }
            account.emailVerified = true;
            await ContinueAsync(account);
        }

        private async Task ResendAsync()
        {
            if (account == null) return;
            var r = await OneEngineApi.ResendCodeAsync(account);
            if (this == null) return;
            if (r.ok) SetStatus("A NEW CODE IS ON ITS WAY", false); else Error(r.message);
        }

        private async Task ForgotAsync(string mail)
        {
            email = (mail ?? "").Trim();
            if (email.IndexOf('@') < 1) { Error("Enter the email address of your account."); return; }
            Busy("SENDING CODE");
            var r = await OneEngineApi.ForgotPasswordAsync(email);
            if (this == null) return;
            if (!r.ok) { Error(r.message); return; }
            Show(Mode.Reset);
        }

        private async Task ResetAsync(string code, string password)
        {
            if ((code ?? "").Length != 6) { Error("Enter all 6 digits of the code."); return; }
            Busy("SETTING PASSWORD");
            var r = await OneEngineApi.ResetPasswordAsync(email, code, password);
            if (this == null) return;
            if (!r.ok) { Error(r.message); return; }
            await SignInAsync(email, password);
        }

        private async Task GoogleAsync()
        {
            if (string.IsNullOrEmpty(googleClientId)) return;
            Busy("CONTINUE IN YOUR BROWSER   -   ESC CANCELS");
            back = () => { OneEngineGoogle.Cancel(); };
            var g = await OneEngineGoogle.AuthorizeAsync(googleClientId);
            if (this == null) return;
            if (!string.IsNullOrEmpty(g.error)) { Error(g.error); return; }
            Busy("SIGNING IN");
            var (r, acc) = await OneEngineApi.GoogleAsync(g.code, g.codeVerifier, g.nonce, g.redirectUri);
            if (this == null) return;
            if (!r.ok) { Error(r.message); return; }
            await ContinueAsync(acc);
        }

        private async Task GuestAsync()
        {
            if (PlayAsGuest == null) return;
            Busy("SIGNING IN AS GUEST");
            var r = await PlayAsGuest();
            if (this == null) return;
            if (!r.IsSuccess) Error(r.Error);
            else SetStatus("ENTERING LOBBY", false, true);
        }

        /// <summary>The store account is known: get a launch ticket and sign in to (or link) the Railbound account with it.</summary>
        private async Task ContinueAsync(OneEngineApi.Account acc)
        {
            account = acc;
            Busy("OPENING YOUR RAILBOUND ACCOUNT");
            var (r, ticket) = await OneEngineApi.LaunchTicketAsync(acc, TicketDeviceId());
            if (this == null) return;
            if (!r.ok)
            {
                if (r.code == "email_not_verified") { Show(Mode.Code); return; }
                Error(r.code == "build_blocked" ? "This version of Railbound is no longer allowed. Update the game in the OneEngine launcher." : r.message);
                return;
            }
            var auth = AuthenticationService.Instance;
            if (auth == null) { Error("The game is not ready to sign in. Restart it."); return; }
            if (linkMode)
            {
                var l = await auth.LinkStoreTicketAsync(ticket, acc.displayName);
                if (this == null) return;
                if (l.IsSuccess) { UISfx.Play(UISfx.Kind.Reward); Finish(true); return; }
                Error(l.Error == "in_use"
                    ? "That OneEngine account already has its own Railbound profile. Sign out, then sign in with OneEngine to play it."
                    : l.Error);
                return;
            }
            var res = await auth.LoginWithStoreTicketAsync(ticket);
            if (this == null) return;
            if (!res.IsSuccess) { Error(res.Error); return; }
            SetStatus("ENTERING LOBBY", false, true);
        }

        private void Finish(bool linked)
        {
            Finished?.Invoke(linked);
            Close();
        }

        private static string TicketDeviceId()
        {
            string id = SystemInfo.deviceUniqueIdentifier;
            if (string.IsNullOrEmpty(id) || id == SystemInfo.unsupportedIdentifier || id.Length < 8)
            {
                id = PlayerPrefs.GetString("oe.device.id", "");
                if (id.Length < 8) { id = Guid.NewGuid().ToString("N"); PlayerPrefs.SetString("oe.device.id", id); }
            }
            return id.Length > 128 ? id.Substring(0, 128) : id;
        }

        // ------------------------------------------------------------------ state
        private void Busy(string what)
        {
            if (mode != Mode.Busy) before = mode;
            mode = Mode.Busy;
            SetInteractable(false);
            SetStatus(what, false, true);
        }

        private void Error(string message)
        {
            lastError = string.IsNullOrEmpty(message) ? "Something went wrong. Try again." : message;
            if (mode == Mode.Busy) mode = before;
            SetInteractable(true);
            SetStatus(lastError, true);
            UISfx.Play(UISfx.Kind.Error);
        }

        private void SetInteractable(bool on)
        {
            bodyGroup.interactable = on;
            foreach (var b in body.GetComponentsInChildren<RBButton>(true)) b.Interactable = on;
            bodyGroup.alpha = on ? 1f : 0.6f;
        }

        private void SetStatus(string text, bool error, bool busy = false)
        {
            status.text = error ? text : text.ToUpperInvariant();
            status.color = error ? RBTheme.Text : RBTheme.TextDim;
            status.characterSpacing = error ? 0f : RBTheme.TrackLabel * 0.5f;
            statusEdge.gameObject.SetActive(error && text.Length > 0);
            status.transform.parent.gameObject.SetActive(text.Length > 0);
            busyTrack.gameObject.SetActive(busy);
            status.transform.parent.parent.gameObject.SetActive(text.Length > 0 || busy);   // no empty gap when there is nothing to say
        }

        // ------------------------------------------------------------------ frame
        private void Update()
        {
            if (slide < 1f)
            {
                slide = Mathf.MoveTowards(slide, 1f, Time.unscaledDeltaTime / RBTheme.PanelSeconds);
                float e = 1f - (1f - slide) * (1f - slide) * (1f - slide);
                bodyGroup.alpha = mode == Mode.Busy ? 0.6f : e;
                // slide in through the layout (the panel's layout group owns the body's position)
                bodyLayout.padding.left = Mathf.RoundToInt(24f * (1f - e));
                LayoutRebuilder.MarkLayoutForRebuild(body);
            }
            if (busyTrack.gameObject.activeSelf)
            {
                float w = busyTrack.rect.width;
                float t = Mathf.Repeat(Time.unscaledTime * 0.8f, 1f);
                busyBar.anchoredPosition = new Vector2(Mathf.Lerp(-120f, w, t), 0f);
            }
            if (codeInput != null) DrawCode();

            if (mode == Mode.Busy || mode == Mode.Launcher) { if (Input.GetKeyDown(KeyCode.Escape) && back != null && before == Mode.Choice) back(); return; }
            if (Input.GetKeyDown(KeyCode.Escape) && back != null) { UISfx.Play(UISfx.Kind.Back); back(); return; }
            if ((Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) && primary != null) { primary.Press(); return; }
            if (Input.GetKeyDown(KeyCode.Tab) && fields.Count > 1)
            {
                int i = fields.FindIndex(f => f.isFocused);
                bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                Focus(fields[(i + (shift ? -1 : 1) + fields.Count) % fields.Count]);
            }
        }

        // ------------------------------------------------------------------ widgets
        private RBButton Btn(string label, RBButton.Kind kind, Action click, string key = null, Transform parent = null, float width = 488f)
        {
            var b = RBWidgets.Button(parent != null ? parent : body, label, kind, click, key, width, kind == RBButton.Kind.Ghost ? 44f : 56f);
            return b;
        }

        private RectTransform Row()
        {
            var r = RBWidgets.Rect("Row", body);
            RBWidgets.Row(r, 16f);
            RBWidgets.Size(r, -1f, 44f);
            return r;
        }

        private void Divider(string text)
        {
            var r = RBWidgets.Rect("Divider", body);
            RBWidgets.Size(r, -1f, 28f);
            var l = RBWidgets.Fill("L", r, RBTheme.Line); RBWidgets.Place(l.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(214f, 1f));
            var rr = RBWidgets.Fill("R", r, RBTheme.Line); RBWidgets.Place(rr.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), Vector2.zero, new Vector2(214f, 1f));
            var t = RBWidgets.Text("T", r, text, RBTheme.SizeCaption, RBTheme.Weight.Bold, RBTheme.TextFaint, TextAlignmentOptions.Center, RBTheme.TrackLabel);
            RBWidgets.Stretch(t.rectTransform);
        }

        private void Note(string text)
        {
            var t = RBWidgets.Text("Note", body, text, 15f, RBTheme.Weight.Medium, RBTheme.TextFaint);
            t.enableWordWrapping = true;
        }

        private TMP_InputField Field(string label, string placeholder, bool password, int limit)
        {
            var wrap = RBWidgets.Rect("Field " + label, body);
            RBWidgets.Column(wrap, 6f);
            RBWidgets.Size(RBWidgets.Label("Label", wrap, label), -1f, 20f);

            var box = RBWidgets.Fill("Box", wrap, RBTheme.InkRaised);
            box.raycastTarget = true;
            RBWidgets.Size(box, -1f, 52f);
            var outline = RBWidgets.Outline(box.transform, RBTheme.LineStrong);
            var edges = outline.GetComponentsInChildren<Image>();
            box.gameObject.SetActive(false);

            var area = RBWidgets.Rect("Text Area", box.transform);
            RBWidgets.Stretch(area); area.offsetMin = new Vector2(16f, 6f); area.offsetMax = new Vector2(-16f, -6f);
            area.gameObject.AddComponent<RectMask2D>();
            var ph = RBWidgets.Text("Placeholder", area, placeholder, RBTheme.SizeBody, RBTheme.Weight.Medium, RBTheme.TextFaint, TextAlignmentOptions.MidlineLeft);
            RBWidgets.Stretch(ph.rectTransform);
            var tx = RBWidgets.Text("Text", area, "", RBTheme.SizeBody, RBTheme.Weight.SemiBold, RBTheme.Text, TextAlignmentOptions.MidlineLeft);
            RBWidgets.Stretch(tx.rectTransform);

            var input = box.gameObject.AddComponent<TMP_InputField>();
            input.textViewport = area; input.textComponent = tx; input.placeholder = ph;
            input.fontAsset = tx.font; input.pointSize = RBTheme.SizeBody;
            input.characterLimit = limit;
            input.caretColor = RBTheme.Signal; input.customCaretColor = true; input.caretWidth = 2;
            input.selectionColor = RBTheme.WithAlpha(RBTheme.Signal, 0.35f);
            input.contentType = password ? TMP_InputField.ContentType.Password : TMP_InputField.ContentType.Standard;
            input.transition = Selectable.Transition.None;
            input.onSelect.AddListener(_ => { foreach (var e in edges) e.color = RBTheme.Signal; });
            input.onDeselect.AddListener(_ => { foreach (var e in edges) e.color = RBTheme.LineStrong; });
            box.gameObject.SetActive(true);
            fields.Add(input);
            return input;
        }

        /// <summary>Six boxes, one digit each, typed into one hidden field (paste works too).</summary>
        private void CodeBoxes()
        {
            var wrap = RBWidgets.Rect("Code", body);
            RBWidgets.Size(wrap, -1f, 72f);
            var row = RBWidgets.Rect("Boxes", wrap); RBWidgets.Stretch(row);
            RBWidgets.Row(row, 12f, TextAnchor.MiddleLeft);
            for (int i = 0; i < 6; i++)
            {
                var b = RBWidgets.Fill("Digit" + i, row, RBTheme.InkRaised);
                RBWidgets.Size(b, 71f, 72f);
                RBWidgets.Outline(b.transform, RBTheme.LineStrong);
                var d = RBWidgets.Text("D", b.transform, "", 36f, RBTheme.Weight.Bold, RBTheme.Text, TextAlignmentOptions.Center);
                RBWidgets.Stretch(d.rectTransform);
                codeBoxes.Add(b); codeDigits.Add(d);
            }
            var hidden = RBWidgets.Fill("Input", wrap, new Color(0f, 0f, 0f, 0.001f));
            RBWidgets.Stretch(hidden.rectTransform); hidden.raycastTarget = true;
            hidden.gameObject.SetActive(false);
            var area = RBWidgets.Rect("Area", hidden.transform); RBWidgets.Stretch(area);
            var tx = RBWidgets.Text("Text", area, "", 10f, RBTheme.Weight.Medium, Color.clear);
            RBWidgets.Stretch(tx.rectTransform);
            codeInput = hidden.gameObject.AddComponent<TMP_InputField>();
            codeInput.textViewport = area; codeInput.textComponent = tx;
            codeInput.characterLimit = 6; codeInput.contentType = TMP_InputField.ContentType.IntegerNumber;
            codeInput.customCaretColor = true; codeInput.caretColor = Color.clear; codeInput.selectionColor = Color.clear;
            codeInput.transition = Selectable.Transition.None;
            hidden.gameObject.SetActive(true);
            fields.Add(codeInput);
        }

        private void DrawCode()
        {
            string c = codeInput.text ?? "";
            bool focused = codeInput.isFocused;
            for (int i = 0; i < codeDigits.Count; i++)
            {
                codeDigits[i].text = i < c.Length ? c[i].ToString() : "";
                bool cur = focused && (i == c.Length || (c.Length == 6 && i == 5));
                var edges = codeBoxes[i].GetComponentsInChildren<Image>();
                for (int k = 1; k < edges.Length; k++) edges[k].color = cur ? RBTheme.Signal : (i < c.Length ? RBTheme.TextDim : RBTheme.LineStrong);
            }
        }

        private void Focus(TMP_InputField f)
        {
            if (f == null) return;
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(f.gameObject);
            f.ActivateInputField();
        }

        private static void EnsureEventSystem()
        {
            if (EventSystem.current != null || FindObjectOfType<EventSystem>() != null) return;
            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
        }
    }
}
