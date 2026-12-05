using System;
using System.Threading.Tasks;
using Nakama;
using Newtonsoft.Json.Linq;
using Railbound.UI.Kit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Railbound.UI
{
    /// <summary>
    /// When a NEW OneEngine account signs in on a PC that has a guest profile, this asks whether the guest's progress should move into
    /// it (RPC railbound_adopt_guest, docs/characters-and-store-plan.md 2.2). The numbers come from the server's dry run; nothing moves
    /// until the player says so, and the server refuses whenever either side would lose anything.
    /// </summary>
    public static class GuestProgressModal
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (Application.isBatchMode) return;
            AuthenticationService.GuestAdoptionOffer = OfferAsync;
        }

        private static async Task<bool> OfferAsync(ISession session, string deviceId)
        {
            var auth = AuthenticationService.Instance;
            if (auth == null) return false;
            var dry = await Rpc(auth.Client, session, new JObject { ["deviceId"] = deviceId, ["dryRun"] = true });
            if (dry == null || (string)dry["status"] != "ok") return false;   // no guest here, or nothing worth moving
            var g = (JObject)dry["guest"];

            var choice = new TaskCompletionSource<bool>();
            var canvas = RBWidgets.OverlayCanvas("[OneEngine] Guest Progress", 130);
            Build((RectTransform)canvas.transform, g, choice);
            bool move = await choice.Task;
            if (!move) { UnityEngine.Object.Destroy(canvas.gameObject); return false; }

            var r = await Rpc(auth.Client, session, new JObject { ["deviceId"] = deviceId });
            if (canvas != null) UnityEngine.Object.Destroy(canvas.gameObject);
            string status = r != null ? (string)r["status"] : "failed";
            if (status != "moved") Debug.LogWarning("[OneEngine] Guest progress was not moved: " + status);
            return status == "moved";
        }

        private static async Task<JObject> Rpc(IClient client, ISession session, JObject body)
        {
            try { return JObject.Parse((await client.RpcAsync(session, "railbound_adopt_guest", body.ToString())).Payload); }
            catch (Exception ex) { Debug.LogWarning("[OneEngine] railbound_adopt_guest: " + ex.Message); return null; }
        }

        private static void Build(RectTransform root, JObject g, TaskCompletionSource<bool> choice)
        {
            var dim = RBWidgets.Fill("Dim", root, new Color(0f, 0f, 0f, 0.72f)); RBWidgets.Stretch(dim.rectTransform); dim.raycastTarget = true;
            var box = RBWidgets.Panel("Box", dim.transform, accent: RBWidgets.Side.Top);
            box.color = RBTheme.WithAlpha(RBTheme.InkSolid, 1f); box.raycastTarget = true;   // opaque: linear-space UI blending ghosts anything behind
            RBWidgets.Place(box.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(760f, 0f));
            var col = box.rectTransform;
            RBWidgets.Column(col, RBTheme.Gap4, TextAnchor.UpperLeft, new RectOffset(40, 40, 36, 36));
            box.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            RBWidgets.Size(RBWidgets.Label("Eyebrow", col, "OneEngine account", RBTheme.Signal), -1f, 20f);
            RBWidgets.Size(RBWidgets.Text("Title", col, "GUEST PROGRESS FOUND", RBTheme.SizeHeading, RBTheme.Weight.Bold, RBTheme.Text, TextAlignmentOptions.Left, RBTheme.TrackHeading), -1f, 36f);
            var body = RBWidgets.Text("Body", col, "This PC has a guest profile. Move it into your new OneEngine account to keep playing it on any PC.", RBTheme.SizeBody, RBTheme.Weight.Medium, RBTheme.TextDim);
            body.enableWordWrapping = true;

            var grid = RBWidgets.Rect("Stats", col);
            var gl = grid.gameObject.AddComponent<GridLayoutGroup>();
            gl.cellSize = new Vector2(220f, 84f); gl.spacing = new Vector2(10f, 10f); gl.constraint = GridLayoutGroup.Constraint.FixedColumnCount; gl.constraintCount = 3;
            RBWidgets.Size(grid, -1f, 178f);
            Stat(grid, "Level", N(g, "level"));
            Stat(grid, "Matches", N(g, "matches"));
            Stat(grid, "Wins", N(g, "wins"));
            Stat(grid, "Eliminations", N(g, "kills"));
            Stat(grid, "Operators", N(g, "operators"));
            Stat(grid, "Coins", N(g, "coins"));

            var note = RBWidgets.Text("Note", col, "START FRESH leaves the guest profile on this PC: you can still play it as a guest.", 15f, RBTheme.Weight.Medium, RBTheme.TextFaint);
            note.enableWordWrapping = true;

            var row = RBWidgets.Rect("Buttons", col);
            RBWidgets.Row(row, RBTheme.Gap3, TextAnchor.MiddleRight);
            RBWidgets.Size(row, -1f, 56f);
            bool done = false;
            Action<bool> pick = m => { if (done) return; done = true; choice.TrySetResult(m); };
            var fresh = RBWidgets.Button(row, "START FRESH", RBButton.Kind.Secondary, () => pick(false), "ESC", 250f, 56f);
            var move = RBWidgets.Button(row, "MOVE PROGRESS", RBButton.Kind.Primary, () => { pick(true); }, "ENTER", 270f, 56f);
            var keys = root.gameObject.AddComponent<Keys>();
            keys.enter = move; keys.esc = fresh;
        }

        private static string N(JObject g, string k) => g != null && g[k] != null ? ((long)g[k]).ToString("N0") : "0";

        private static void Stat(RectTransform grid, string label, string value)
        {
            var c = RBWidgets.Panel("Stat " + label, grid, raised: true);
            var v = RBWidgets.Text("Value", c.transform, RBTheme.Tabular(value), RBTheme.SizeBigNumber, RBTheme.Weight.Bold, RBTheme.Text, TextAlignmentOptions.TopLeft);
            RBWidgets.Place(v.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(16f, -8f), new Vector2(190f, 46f));
            var l = RBWidgets.Label("Label", c.transform, label);
            RBWidgets.Place(l.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(16f, 10f), new Vector2(190f, 20f));
        }

        private sealed class Keys : MonoBehaviour
        {
            public RBButton enter, esc;
            private void Update()
            {
                if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) { if (enter != null && enter.Interactable) { enter.Press(); enter.Interactable = false; } }
                else if (Input.GetKeyDown(KeyCode.Escape) && esc != null) esc.Press();
            }
        }
    }
}
