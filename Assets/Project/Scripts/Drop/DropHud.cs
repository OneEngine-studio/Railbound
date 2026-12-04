using Railbound.UI.Kit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Railbound.Drop
{
    /// <summary>
    /// The drop's HUD (docs/drop-plan.md, section 7), in the RB kit:
    ///  * top centre, under the compass strip: the flight banner (BOARDING, DOORS OPEN IN 3, JUMP [SPACE], LAST CALL 0:06) and
    ///    "14 ABOARD" under it;
    ///  * right edge, in the air: an altitude bar with the parachute's opening height marked, the metres above the ground and the
    ///    fall speed;
    ///  * bottom centre: DEPLOY [SPACE] in freefall, STEER [A] [D] under the canopy.
    /// Groups fade in 0.2 s (at once with REDUCE MOTION). Nothing is shown once landed or when the local player is not dropping.
    /// </summary>
    public class DropHud : MonoBehaviour
    {
        private const float BannerTop = 196f, BarHeight = 280f;
        private static readonly Color LastCallColor = RBTheme.Danger;

        private CanvasGroup bannerGroup, altitudeGroup, promptGroup, steerGroup;
        private TextMeshProUGUI bannerText, aboardText, metresText, speedText, chuteMarkText;
        private RectTransform bannerKey, barFill, chuteMark, bannerPanel;
        private Image barFillImage, bannerEdge;
        private float topHeight = 1f;     // the bar's full height in metres (the height at the jump)
        private string lastBanner = "";

        /// <summary>Test aid: the banner's text ("" hidden) and whether each prompt shows.</summary>
        public static string BannerShown { get; private set; } = "";
        public static bool DeployPromptShown { get; private set; }
        public static bool SteerPromptShown { get; private set; }
        public static bool AltitudeShown { get; private set; }

        private void Awake()
        {
            var canvas = RBWidgets.OverlayCanvas("Canvas", 32, transform);
            canvas.GetComponent<GraphicRaycaster>().enabled = false;
            var root = (RectTransform)canvas.transform;
            BuildBanner(root);
            BuildAltitude(root);
            BuildPrompts(root);
        }

        private static CanvasGroup Group(RectTransform r)
        {
            var g = r.gameObject.AddComponent<CanvasGroup>();
            g.alpha = 0f; g.blocksRaycasts = false; g.interactable = false;
            return g;
        }

        // ------------------------------------------------------------------ build
        private void BuildBanner(RectTransform root)
        {
            var holder = RBWidgets.Rect("Banner", root);
            RBWidgets.Place(holder, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -BannerTop), new Vector2(460f, 86f));
            bannerGroup = Group(holder);

            var panel = RBWidgets.Panel("Plate", holder, false, RBWidgets.Side.None);
            bannerPanel = panel.rectTransform;
            RBWidgets.Place(bannerPanel, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(460f, 52f));
            bannerEdge = RBWidgets.AccentEdge(panel.transform, RBWidgets.Side.Left, RBTheme.Signal, 3f);

            var row = RBWidgets.Rect("Row", panel.transform);
            RBWidgets.Stretch(row);
            var layout = RBWidgets.Row(row, RBTheme.Gap3, TextAnchor.MiddleCenter);
            layout.childForceExpandWidth = false; layout.childControlWidth = true; layout.childControlHeight = false;
            bannerText = RBWidgets.Text("Phase", row, "", 24f, RBTheme.Weight.Bold, RBTheme.Text, TextAlignmentOptions.Center, RBTheme.TrackHeading, true);
            bannerText.rectTransform.sizeDelta = new Vector2(10f, 30f);
            bannerKey = RBWidgets.KeyCapFor(row, "Jump", "SPACE", 28f);

            aboardText = RBWidgets.Text("Aboard", holder, "", RBTheme.SizeLabel, RBTheme.Weight.SemiBold, RBTheme.Text, TextAlignmentOptions.Center, RBTheme.TrackLabel, true);
            RBWidgets.Place(aboardText.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -60f), new Vector2(460f, 22f));
        }

        private void BuildAltitude(RectTransform root)
        {
            var holder = RBWidgets.Rect("Altitude", root);
            RBWidgets.Place(holder, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-RBTheme.SafeArea - 24f, 40f), new Vector2(150f, BarHeight + 80f));
            altitudeGroup = Group(holder);

            // the bar: a hairline track, an amber fill from the bottom, the chute height marked across it
            var track = RBWidgets.Fill("Track", holder, new Color(1f, 1f, 1f, 0.14f));
            RBWidgets.Place(track.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(0f, 40f), new Vector2(6f, BarHeight));
            barFillImage = RBWidgets.Fill("Fill", track.transform, RBTheme.Signal);
            barFill = barFillImage.rectTransform;
            barFill.anchorMin = new Vector2(0f, 0f); barFill.anchorMax = new Vector2(1f, 0f); barFill.pivot = new Vector2(0.5f, 0f);
            barFill.anchoredPosition = Vector2.zero; barFill.sizeDelta = new Vector2(0f, 0f);

            var mark = RBWidgets.Fill("Chute Mark", track.transform, RBTheme.Text);
            chuteMark = mark.rectTransform;
            chuteMark.anchorMin = chuteMark.anchorMax = new Vector2(0.5f, 0f); chuteMark.pivot = new Vector2(0.5f, 0.5f);
            chuteMark.sizeDelta = new Vector2(18f, 2f);
            chuteMarkText = RBWidgets.Text("Chute Label", chuteMark, "CHUTE", RBTheme.SizeCaption, RBTheme.Weight.SemiBold, RBTheme.TextDim, TextAlignmentOptions.Right, RBTheme.TrackLabel * 0.5f, true);
            RBWidgets.Place(chuteMarkText.rectTransform, new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-6f, 0f), new Vector2(80f, 18f));

            // the numbers: metres above the ground, big; the fall speed under it
            metresText = RBWidgets.Text("Metres", holder, "", RBTheme.SizeBigNumber * 0.8f, RBTheme.Weight.Bold, RBTheme.Text, TextAlignmentOptions.Right, 0f, true);
            RBWidgets.Place(metresText.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-16f, 40f + BarHeight + 44f), new Vector2(150f, 40f));
            speedText = RBWidgets.Text("Speed", holder, "", RBTheme.SizeLabel, RBTheme.Weight.SemiBold, RBTheme.TextDim, TextAlignmentOptions.Right, RBTheme.TrackLabel * 0.5f, true);
            RBWidgets.Place(speedText.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-16f, 36f), new Vector2(150f, 20f));
        }

        private void BuildPrompts(RectTransform root)
        {
            var deploy = RBWidgets.Rect("Deploy", root);
            RBWidgets.Place(deploy, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 210f), new Vector2(400f, 44f));
            promptGroup = Group(deploy);
            var plate = RBWidgets.Panel("Plate", deploy, false, RBWidgets.Side.Bottom);
            RBWidgets.Stretch(plate.rectTransform);
            var row = RBWidgets.Rect("Row", plate.transform);
            RBWidgets.Stretch(row);
            var l = RBWidgets.Row(row, RBTheme.Gap2, TextAnchor.MiddleCenter);
            l.childForceExpandWidth = false; l.childControlWidth = true; l.childControlHeight = false;
            RBWidgets.KeyCapFor(row, "Jump", "SPACE");
            RBWidgets.Label("Action", row, "Deploy parachute", RBTheme.Text);

            var steer = RBWidgets.Rect("Steer", root);
            RBWidgets.Place(steer, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 210f), new Vector2(520f, 32f));
            steerGroup = Group(steer);
            var srow = RBWidgets.Rect("Row", steer);
            RBWidgets.Stretch(srow);
            var sl = RBWidgets.Row(srow, RBTheme.Gap6, TextAnchor.MiddleCenter);
            sl.childForceExpandWidth = false; sl.childControlWidth = true; sl.childControlHeight = false;
            var turn = RBWidgets.Rect("Turn", srow);
            var tl = RBWidgets.Row(turn, RBTheme.Gap1, TextAnchor.MiddleCenter);
            tl.childForceExpandWidth = false; tl.childControlWidth = true; tl.childControlHeight = false;
            RBWidgets.KeyCap(turn, "A"); RBWidgets.KeyCap(turn, "D");
            RBWidgets.Label("Action", turn, " Steer", RBTheme.Text);
            RBWidgets.KeyHint(srow, "W", "Faster");
            RBWidgets.KeyHint(srow, "S", "Slow");
        }

        // ------------------------------------------------------------------ update
        private void LateUpdate()
        {
            var rider = DropRider.Local;
            var director = DropDirector.Instance;
            var route = director != null ? director.Route : default;
            DropPhase phase = rider != null ? rider.Phase : DropPhase.None;
            double now = DropDirector.Now;
            bool paused = JUTPS.JUPauseGame.IsPaused || Railbound.UI.Map1MiniMapController.FullMapOpen;

            // ---- banner (aboard) ----
            string banner = "";
            bool key = false, lastCall = false;
            if (phase == DropPhase.Aboard && route.IsValid)
            {
                float t = route.Elapsed(now);
                if (t < 0f) banner = "BOARDING";
                else if (t < route.DoorsOpen) banner = "DOORS OPEN IN " + Mathf.CeilToInt(route.DoorsOpen - t);
                else if (t < route.DoorsClose - DropTuning.LastCallSeconds) { banner = "JUMP"; key = true; }
                else
                {
                    int s = Mathf.Max(0, Mathf.CeilToInt(route.DoorsClose - t));
                    banner = "LAST CALL  " + RBTheme.Tabular("0:" + s.ToString("00"));
                    key = true; lastCall = true;
                }
            }
            if (banner != lastBanner)
            {
                lastBanner = banner;
                if (banner.Length > 0) bannerText.text = banner;
                if (bannerKey.gameObject.activeSelf != key) bannerKey.gameObject.SetActive(key);
            }
            Color accent = lastCall && Mathf.Repeat(Time.unscaledTime * 2f, 1f) < 0.5f ? LastCallColor : RBTheme.Signal;
            bannerEdge.color = lastCall ? accent : RBTheme.Signal;
            bannerText.color = lastCall ? accent : RBTheme.Text;
            BannerShown = banner;
            if (banner.Length > 0)
            {
                int aboard = 0;
                foreach (var r in DropRider.All) if (r != null && r.Phase == DropPhase.Aboard) aboard++;
                aboardText.text = aboard + " ABOARD";
            }
            Fade(bannerGroup, banner.Length > 0 && !paused);

            // ---- altitude (in the air) ----
            bool air = rider != null && rider.InAir;
            AltitudeShown = air;
            if (air)
            {
                float h = Mathf.Max(0f, rider.HeightAboveGround);
                if (altitudeGroup.alpha <= 0.01f || h > topHeight) topHeight = Mathf.Max(h, DropTuning.AutoDeployHeight * 2f);
                float frac = Mathf.Clamp01(h / topHeight);
                barFill.sizeDelta = new Vector2(0f, BarHeight * frac);
                barFillImage.color = phase == DropPhase.Parachute ? RBTheme.Text : RBTheme.Signal;
                bool showMark = phase == DropPhase.Freefall;
                chuteMark.gameObject.SetActive(showMark);
                if (showMark) chuteMark.anchoredPosition = new Vector2(0f, BarHeight * Mathf.Clamp01(DropTuning.AutoDeployHeight / topHeight));
                metresText.text = RBTheme.Tabular(Mathf.RoundToInt(h).ToString()) + "<size=60%> M</size>";
                float fall = Mathf.Max(0f, -rider.Velocity.y);
                speedText.text = RBTheme.Tabular(Mathf.RoundToInt(fall).ToString()) + " M/S";
            }
            Fade(altitudeGroup, air && !paused);

            // ---- prompts ----
            bool deploy = phase == DropPhase.Freefall && rider.JumpedAt > 0 && now - rider.JumpedAt >= DropTuning.MinFreefallBeforeChute;
            bool steer = phase == DropPhase.Parachute;
            DeployPromptShown = deploy; SteerPromptShown = steer;
            Fade(promptGroup, deploy && !paused);
            Fade(steerGroup, steer && !paused);
        }

        private static void Fade(CanvasGroup g, bool on)
        {
            float target = on ? 1f : 0f;
            g.alpha = RBTheme.ReduceMotion ? target : Mathf.MoveTowards(g.alpha, target, Time.unscaledDeltaTime / 0.2f);
        }

        private void OnDestroy()
        {
            BannerShown = ""; DeployPromptShown = SteerPromptShown = AltitudeShown = false;
        }
    }
}
