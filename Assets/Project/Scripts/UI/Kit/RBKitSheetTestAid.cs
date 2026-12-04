using System.Collections;
using System.IO;
using TMPro;
using UnityEngine;

namespace Railbound.UI.Kit
{
    /// <summary>
    /// Test aid: <c>-uikit DIR</c> draws every RB UI Kit widget on one sheet, over whatever is behind it (the lobby, or a match's bright
    /// sky and grass, which is where contrast is tested), and saves DIR/uikit_sheet.png and DIR/uikit_modal.png. The values on the
    /// sheet are samples of each widget, not game data; the sheet only exists in this test.
    /// </summary>
    public class RBKitSheetTestAid : MonoBehaviour
    {
        private string dir;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            string[] a = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++)
            {
                if (a[i] != "-uikit" || Application.isBatchMode) continue;
                var go = new GameObject("[Test] UI Kit Sheet");
                DontDestroyOnLoad(go);
                go.AddComponent<RBKitSheetTestAid>().dir = a[i + 1];
                return;
            }
        }

        private static bool SceneReady()
        {
            if (RailboundYellowHUDController.Instance != null) return true;
            var c = BR.BRMatchCoordinator.Instance;
            return c != null && c.IsMatchLive;
        }

        private IEnumerator Start()
        {
            Directory.CreateDirectory(dir);
            float t = 0f;
            while (t < 150f && !SceneReady()) { t += 0.5f; yield return new WaitForSecondsRealtime(0.5f); }
            yield return new WaitForSecondsRealtime(5f);

            var canvas = RBWidgets.OverlayCanvas("[Test] UI Kit", 30000, transform);
            var root = (RectTransform)canvas.transform;
            Build(root);
            yield return new WaitForSecondsRealtime(1.2f);
            ScreenCapture.CaptureScreenshot(Path.Combine(dir, "uikit_sheet.png"));
            yield return new WaitForSecondsRealtime(0.8f);

            RBWidgets.Modal(root, "Leave the match?", "You will be out of this match and lose what you carry. Your XP and coins so far are kept.",
                            ("Leave", null), ("Stay", null));
            yield return new WaitForSecondsRealtime(0.8f);
            ScreenCapture.CaptureScreenshot(Path.Combine(dir, "uikit_modal.png"));
            yield return new WaitForSecondsRealtime(0.8f);
            Debug.Log("[UIKit] DONE");
        }

        private static RectTransform Section(RectTransform root, string title, float x, float y, float w, float h)
        {
            var p = RBWidgets.Panel(title, root);
            RBWidgets.Place(p.rectTransform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(x, -y), new Vector2(w, h));
            var head = RBWidgets.Label("Head", p.transform, title);
            RBWidgets.Place(head.rectTransform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(20f, -14f), new Vector2(w - 40f, 20f));
            var body = RBWidgets.Rect("Body", p.transform);
            body.anchorMin = Vector2.zero; body.anchorMax = Vector2.one; body.offsetMin = new Vector2(20f, 16f); body.offsetMax = new Vector2(-20f, -48f);
            return body;
        }

        private static void Build(RectTransform root)
        {
            // ---- colours
            var col = Section(root, "Colour", 32f, 32f, 560f, 300f);
            var grid = RBWidgets.Rect("Grid", col); RBWidgets.Stretch(grid);
            var g = grid.gameObject.AddComponent<UnityEngine.UI.GridLayoutGroup>(); g.cellSize = new Vector2(124f, 70f); g.spacing = new Vector2(8f, 8f);
            (string, Color)[] swatches = {
                ("Ink", RBTheme.Ink), ("Raised", RBTheme.InkRaised), ("Text", RBTheme.Text), ("Signal", RBTheme.Signal),
                ("Armor", RBTheme.Armor), ("Heal", RBTheme.Heal), ("Danger", RBTheme.Danger), ("Rare", RBTheme.RarityColor(RBTheme.Rarity.Rare)),
                ("Epic", RBTheme.RarityColor(RBTheme.Rarity.Epic)), ("Common", RBTheme.RarityColor(RBTheme.Rarity.Common)), ("Line", RBTheme.LineStrong), ("Dim", RBTheme.TextDim) };
            foreach (var (n, c) in swatches)
            {
                var s = RBWidgets.Fill(n, grid, c);
                RBWidgets.Outline(s.transform, RBTheme.Line);
                bool dark = c.r * 0.3f + c.g * 0.59f + c.b * 0.11f > 0.55f;
                var l = RBWidgets.Text("Name", s.transform, n.ToUpperInvariant(), RBTheme.SizeCaption, RBTheme.Weight.Bold, dark ? RBTheme.OnSignal : RBTheme.Text, TextAlignmentOptions.BottomLeft, 4f);
                RBWidgets.Stretch(l.rectTransform, 8f);
            }

            // ---- type
            var type = Section(root, "Type  (Rajdhani)", 32f, 348f, 560f, 400f);
            RBWidgets.Column(type, 2f);
            RBWidgets.Text("Title", type, "LAST TRAIN", RBTheme.SizeTitle, RBTheme.Weight.Bold, RBTheme.Text, TextAlignmentOptions.Left, RBTheme.TrackTitle);
            RBWidgets.Text("Number", type, RBTheme.Tabular("12,614") + "  <size=60%><color=" + RBTheme.Rich(RBTheme.TextDim) + ">COINS</color></size>", RBTheme.SizeBigNumber, RBTheme.Weight.Bold);
            RBWidgets.Text("Heading", type, "DAILY CHALLENGES", RBTheme.SizeHeading, RBTheme.Weight.Bold, RBTheme.Text, TextAlignmentOptions.Left, RBTheme.TrackHeading);
            RBWidgets.Text("Body", type, "Eliminate 3 players in one match.", RBTheme.SizeBody, RBTheme.Weight.Medium);
            RBWidgets.Label("Label", type, "Next zone in");
            RBWidgets.Text("Caption", type, "RESETS AT MIDNIGHT UTC", RBTheme.SizeCaption, RBTheme.Weight.SemiBold, RBTheme.TextFaint, TextAlignmentOptions.Left, RBTheme.TrackLabel);
            RBWidgets.Text("Shadow", type, "HUD TEXT WITH SHADOW  16 / 64", 24f, RBTheme.Weight.Bold, RBTheme.Text, TextAlignmentOptions.Left, 2f, shadow: true);

            // ---- key hints
            var keys = Section(root, "Key caps  (follow the player's bindings)", 32f, 764f, 560f, 132f);
            RBWidgets.Row(keys, RBTheme.Gap6);
            RBWidgets.KeyHint(keys, "ESC", "Back");
            RBWidgets.KeyHint(keys, "SPACE", "Deploy");
            RBWidgets.KeyHint(keys, PlayerKeys.Label(PlayerKeys.Map), "Map");
            RBWidgets.KeyHint(keys, "ENTER", "Chat");

            // ---- buttons
            var btn = Section(root, "Buttons", 616f, 32f, 640f, 260f);
            var bgrid = RBWidgets.Rect("Grid", btn); RBWidgets.Stretch(bgrid);
            var bg = bgrid.gameObject.AddComponent<UnityEngine.UI.GridLayoutGroup>(); bg.cellSize = new Vector2(190f, 52f); bg.spacing = new Vector2(15f, 14f);
            RBWidgets.Button(bgrid, "Deploy", RBButton.Kind.Primary, null, "SPACE");
            RBWidgets.Button(bgrid, "Claim all", RBButton.Kind.Primary, null).ForceHover = true;
            RBWidgets.Button(bgrid, "Buy 3,000", RBButton.Kind.Primary, null).Interactable = false;
            RBWidgets.Button(bgrid, "Preview", RBButton.Kind.Secondary, null);
            RBWidgets.Button(bgrid, "Equip", RBButton.Kind.Secondary, null).ForceHover = true;
            RBWidgets.Button(bgrid, "Locked", RBButton.Kind.Secondary, null).Interactable = false;
            RBWidgets.Button(bgrid, "Back", RBButton.Kind.Ghost, null, "ESC");
            RBWidgets.Button(bgrid, "Settings", RBButton.Kind.Ghost, null).ForceHover = true;
            RBWidgets.Label("Note", bgrid, "normal / hover / disabled");

            // ---- tabs
            var tabs = Section(root, "Tabs", 616f, 308f, 640f, 120f);
            var bar = RBWidgets.Tabs(tabs, new[] { "Daily", "Weekly", "Season" }, null);
            RBWidgets.Stretch((RectTransform)bar.transform);
            bar.Select(1, false);

            // ---- bars
            var bars = Section(root, "Bars  (health trail after a hit, armor, progress)", 616f, 444f, 640f, 200f);
            RBWidgets.Column(bars, RBTheme.Gap4);
            var hp = RBWidgets.Bar(bars, RBTheme.Text, 10f, trail: true); hp.Set(1f, true);
            var ar = RBWidgets.Bar(bars, RBTheme.Armor, 6f, trail: true); ar.Set(1f, true);
            var pr = RBWidgets.Bar(bars, RBTheme.Signal, 6f); pr.Set(0.58f, true);
            RBWidgets.StatRow(bars, "Season XP", "582 / 1,000");
            hp.StartCoroutine(Hit(hp, 0.55f)); ar.StartCoroutine(Hit(ar, 0.3f));

            // ---- list rows
            var list = Section(root, "List rows", 616f, 660f, 640f, 236f);
            RBWidgets.Column(list, RBTheme.Gap1);
            float[] w = { 380f, 80f, 80f };
            RBWidgets.ListRow(list, new[] { "#1   IRONVALKYRIE83", "3", "12" }, w);
            RBWidgets.ListRow(list, new[] { "#2   YOU", "2", "11" }, w, selected: true);
            RBWidgets.ListRow(list, new[] { "#3   LONEWOLF_7", "0", "9" }, w);

            // ---- rewards
            var rew = Section(root, "Reward tiles", 1280f, 32f, 608f, 300f);
            RBWidgets.Row(rew, RBTheme.Gap3);
            RBWidgets.RewardTile(rew, "Coins x250", RBTheme.Rarity.Common, null, "Claim", 132f, 220f);
            RBWidgets.RewardTile(rew, "Calling Card", RBTheme.Rarity.Rare, null, "Tier 23", 132f, 220f);
            RBWidgets.RewardTile(rew, "Weapon Charm", RBTheme.Rarity.Epic, null, "Tier 25", 132f, 220f);
            RBWidgets.RewardTile(rew, "Operator Look", RBTheme.Rarity.Legendary, null, "Tier 40", 132f, 220f);

            // ---- toast and tooltip
            var msg = Section(root, "Toast and tooltip", 1280f, 348f, 608f, 300f);
            var toast = RBWidgets.Toast(msg, "Armor plate", "Armor 50 / 100", RBTheme.Armor);
            toast.Pinned = true;
            RBWidgets.Place((RectTransform)toast.transform, new Vector2(0, 1), new Vector2(0, 1), Vector2.zero, new Vector2(380f, 72f));
            toast.Show();
            var tip = RBWidgets.Tooltip(msg, "Tactical cloak", "Turn almost invisible for 4 seconds. Firing ends it.");
            RBWidgets.Place(tip, new Vector2(0, 1), new Vector2(0, 1), new Vector2(0f, -96f), new Vector2(320f, 90f));

            // ---- spacing note
            var note = Section(root, "Spacing and motion", 1280f, 664f, 608f, 232f);
            RBWidgets.Column(note, RBTheme.Gap2);
            RBWidgets.StatRow(note, "Safe area", "32 px");
            RBWidgets.StatRow(note, "Gaps", "4 8 12 16 24 32");
            RBWidgets.StatRow(note, "Hover / panel / slow", "120 / 220 / 300 ms");
            RBWidgets.StatRow(note, "Reduce motion", RBTheme.ReduceMotion ? "ON" : "OFF");
        }

        private static IEnumerator Hit(RBBar bar, float to)
        {
            yield return new WaitForSecondsRealtime(0.6f);
            bar.Set(to);   // the screenshot comes while the white trail still shows the chunk the hit took
        }
    }
}
