using System.Collections.Generic;
using Railbound.BR;
using Railbound.UI.Kit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Railbound.UI.Hud
{
    /// <summary>
    /// The top of the match HUD (docs/aaa-ui-plan.md, phase 2): a compass tape with real headings, and pips for the safe zone, the
    /// player's pings and the map waypoint; under it one slim strip with ALIVE, KILLS and the zone timer; under that a status line
    /// that speaks when the zone situation changes (and stays while the player is outside the zone).
    ///
    /// It replaces the big ALIVE / KILLS slab, the top-left objective card and the old compass tape (which had no heading marks).
    /// Everything shown is read from the match: <see cref="BRZoneManager"/>, <see cref="PingSystem"/>, the minimap's waypoint, and the
    /// counters the match HUD passes in.
    /// </summary>
    public class RBHudTop : MonoBehaviour
    {
        /// <summary>The new top HUD is up: the old objective card and compass tape stay hidden.</summary>
        public static bool Active { get; private set; }

        private const float TapeWidth = 660f, TapeHeight = 34f, SpanDegrees = 150f;
        private float PxPerDeg => TapeWidth / SpanDegrees;

        private RectTransform tape;
        private readonly List<Image> ticks = new List<Image>();
        private readonly List<TextMeshProUGUI> tapeLabels = new List<TextMeshProUGUI>();
        private TextMeshProUGUI bearing;
        private readonly List<RectTransform> pips = new List<RectTransform>();
        private readonly List<TextMeshProUGUI> pipLabels = new List<TextMeshProUGUI>();

        public TextMeshProUGUI AliveNumber { get; private set; }
        public TextMeshProUGUI KillsNumber { get; private set; }
        private TextMeshProUGUI zoneLabel, zoneTime;
        private Image zoneEdge;
        private TextMeshProUGUI status;
        private CanvasGroup statusGroup;
        private string lastStatus = "";
        private float statusShownAt = -99f;

        /// <summary>Test aid: the status line's words and the compass heading shown.</summary>
        public string StatusText => statusGroup != null && statusGroup.alpha > 0.5f ? status.text : "";
        public string BearingText => bearing != null ? bearing.text : "";

        public static RBHudTop Create(RectTransform parent)
        {
            var r = RBWidgets.Rect("RB Top", parent);
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 1f); r.pivot = new Vector2(0.5f, 1f);
            r.anchoredPosition = new Vector2(0f, -RBTheme.SafeArea + 12f); r.sizeDelta = new Vector2(TapeWidth, 170f);
            var top = r.gameObject.AddComponent<RBHudTop>();
            top.Build();
            Active = true;
            return top;
        }

        private void OnDestroy() { Active = false; }

        // the old compass tape (Target Indicators) had no heading marks: it showed as an empty grey bar. Its off-screen markers stay.
        private bool oldCompassHidden;
        private float nextOldCompassLook;
        private void HideOldCompass()
        {
            if (oldCompassHidden || Time.unscaledTime < nextOldCompassLook) return;
            nextOldCompassLook = Time.unscaledTime + 1f;
            foreach (var c in FindObjectsByType<Canvas>(FindObjectsSortMode.None))
            {
                if (c == null || !c.isRootCanvas || !c.name.Contains("Target Indicators")) continue;
                foreach (Transform child in c.transform)
                {
                    if (!child.name.Contains("Compass")) continue;
                    var g = child.GetComponent<CanvasGroup>();
                    if (g == null) g = child.gameObject.AddComponent<CanvasGroup>();
                    g.alpha = 0f; g.blocksRaycasts = false;
                    Debug.Log("[RBHudTop] Old compass hidden: " + child.name);
                    oldCompassHidden = true;
                }
            }
        }

        // ------------------------------------------------------------------ build
        private void Build()
        {
            // compass tape: a soft dark band, fading out at both ends
            tape = RBWidgets.Rect("Compass", transform);
            RBWidgets.Place(tape, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(TapeWidth, TapeHeight));
            var band = RBWidgets.Fill("Band", tape, new Color(0f, 0f, 0f, 0.38f)); RBWidgets.Stretch(band.rectTransform);
            var mask = tape.gameObject.AddComponent<RectMask2D>(); mask.softness = new Vector2Int(90, 0);
            for (int i = 0; i < 40; i++) { var t = RBWidgets.Fill("Tick", tape, RBTheme.Text); t.rectTransform.pivot = new Vector2(0.5f, 0f); ticks.Add(t); }
            for (int i = 0; i < 6; i++)
            {
                var l = RBWidgets.Text("Heading", tape, "", 16f, RBTheme.Weight.Bold, RBTheme.Text, TextAlignmentOptions.Center, 2f, shadow: true);
                l.rectTransform.sizeDelta = new Vector2(48f, 20f); tapeLabels.Add(l);
            }
            for (int i = 0; i < 6; i++)
            {
                var p = RBWidgets.Fill("Pip", tape, RBTheme.Text).rectTransform;
                p.sizeDelta = new Vector2(9f, 9f); p.localRotation = Quaternion.Euler(0, 0, 45f);
                pips.Add(p);
                var pl = RBWidgets.Text("PipLabel", transform, "", 12f, RBTheme.Weight.Bold, RBTheme.Text, TextAlignmentOptions.Center, 2f, shadow: true);
                pl.rectTransform.sizeDelta = new Vector2(80f, 14f); pipLabels.Add(pl);
            }
            // centre: an amber notch and the heading in degrees
            var notch = RBWidgets.Fill("Notch", transform, RBTheme.Signal);
            RBWidgets.Place(notch.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, 2f), new Vector2(2f, TapeHeight + 4f));
            var bearingPlate = RBWidgets.Fill("Bearing", transform, RBTheme.Ink);
            RBWidgets.Place(bearingPlate.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -TapeHeight - 2f), new Vector2(52f, 22f));
            bearing = RBWidgets.Text("Degrees", bearingPlate.transform, "000", 15f, RBTheme.Weight.Bold, RBTheme.Signal, TextAlignmentOptions.Center, 2f);
            RBWidgets.Stretch(bearing.rectTransform);

            // strip: ALIVE | KILLS | ZONE
            var strip = RBWidgets.Panel("Strip", transform);
            RBWidgets.Place(strip.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -TapeHeight - 32f), new Vector2(456f, 46f));
            var row = RBWidgets.Rect("Cells", strip.transform); RBWidgets.Stretch(row);
            RBWidgets.Row(row, 0f, TextAnchor.MiddleCenter);
            AliveNumber = Cell(row, "ALIVE", 132f, out _);
            Divider(row);
            KillsNumber = Cell(row, "KILLS", 132f, out _);
            Divider(row);
            zoneTime = Cell(row, "NEXT ZONE", 190f, out zoneLabel);
            zoneEdge = RBWidgets.AccentEdge(strip.transform, RBWidgets.Side.Bottom, RBTheme.Signal);
            zoneEdge.rectTransform.anchorMin = new Vector2(1f - 190f / 456f, 0f);   // under the zone cell only

            // status line
            var s = RBWidgets.Rect("Status", transform);
            RBWidgets.Place(s, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -TapeHeight - 90f), new Vector2(TapeWidth, 28f));
            statusGroup = s.gameObject.AddComponent<CanvasGroup>(); statusGroup.alpha = 0f;
            status = RBWidgets.Text("Text", s, "", 20f, RBTheme.Weight.Bold, RBTheme.Text, TextAlignmentOptions.Center, RBTheme.TrackHeading, shadow: true);
            RBWidgets.Stretch(status.rectTransform);
        }

        private static TextMeshProUGUI Cell(RectTransform row, string label, float width, out TextMeshProUGUI labelText)
        {
            var c = RBWidgets.Rect("Cell " + label, row);
            RBWidgets.Size(c, width, 46f);
            labelText = RBWidgets.Text("Label", c, label, 12f, RBTheme.Weight.SemiBold, RBTheme.TextDim, TextAlignmentOptions.Left, RBTheme.TrackLabel);
            RBWidgets.Place(labelText.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(16f, 0f), new Vector2(width * 0.5f, 20f));
            var n = RBWidgets.Text("Number", c, "--", 26f, RBTheme.Weight.Bold, RBTheme.Text, TextAlignmentOptions.Right, 0f);
            RBWidgets.Place(n.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-16f, 1f), new Vector2(width * 0.6f, 40f));
            return n;
        }

        private static void Divider(RectTransform row)
        {
            var d = RBWidgets.Fill("Divider", row, RBTheme.Line);
            RBWidgets.Size(d, 1f, 26f);
        }

        // ------------------------------------------------------------------ per frame
        private void LateUpdate()
        {
            HideOldCompass();
            var cam = Camera.main;
            if (cam != null) DrawCompass(cam);
            DrawZone();
        }

        private void DrawCompass(Camera cam)
        {
            float yaw = cam.transform.eulerAngles.y;
            bearing.text = Mathf.RoundToInt(Mathf.Repeat(yaw, 360f)).ToString("000");
            float from = Mathf.Ceil((yaw - SpanDegrees * 0.5f) / 5f) * 5f;
            int ti = 0, li = 0;
            for (float d = from; d <= yaw + SpanDegrees * 0.5f && ti < ticks.Count; d += 5f)
            {
                float x = Mathf.DeltaAngle(yaw, d) * PxPerDeg;
                int deg = Mathf.RoundToInt(Mathf.Repeat(d, 360f));
                bool major = deg % 45 == 0, mid = deg % 15 == 0;
                var t = ticks[ti++];
                t.enabled = !major;   // a heading takes the place of its tick
                t.rectTransform.anchorMin = t.rectTransform.anchorMax = new Vector2(0.5f, 0f);
                t.rectTransform.anchoredPosition = new Vector2(x, 3f);
                t.rectTransform.sizeDelta = new Vector2(mid ? 2f : 1f, mid ? 10f : 6f);
                t.color = RBTheme.WithAlpha(RBTheme.Text, mid ? 0.75f : 0.45f);
                if (major && li < tapeLabels.Count)
                {
                    var l = tapeLabels[li++];
                    l.enabled = true;
                    l.text = HeadingName(deg);
                    bool cardinal = deg % 90 == 0;
                    l.fontSize = cardinal ? 18f : 14f;
                    l.color = deg == 0 ? RBTheme.Signal : (cardinal ? RBTheme.Text : RBTheme.TextDim);
                    l.rectTransform.anchorMin = l.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
                    l.rectTransform.anchoredPosition = new Vector2(x, 0f);
                }
            }
            for (; ti < ticks.Count; ti++) ticks[ti].enabled = false;
            for (; li < tapeLabels.Count; li++) tapeLabels[li].enabled = false;

            // pips: zone centre, pings, waypoint
            int pi = 0;
            Vector3 eye = cam.transform.position;
            var zm = BRZoneManager.Instance;
            if (zm != null && zm.PhaseCount > 0)
            {
                bool outside = DistanceOutside(zm, eye) > 0f;
                Pip(ref pi, yaw, eye, zm.CurrentCenter, outside ? RBTheme.Danger : (zm.IsShrinking ? RBTheme.Signal : RBTheme.Text), outside ? Mathf.CeilToInt(DistanceOutside(zm, eye)) + " M" : "ZONE");
            }
            var ps = PingSystem.Instance;
            if (ps != null) foreach (var p in ps.Pings) { if (pi >= pips.Count - 1) break; Pip(ref pi, yaw, eye, p.Position, PingSystem.ColorOf(p.Kind), Mathf.RoundToInt(Flat(p.Position - eye)) + " M"); }
            var map = Map1MiniMapController.Instance;
            if (map != null && map.Waypoint.HasValue) Pip(ref pi, yaw, eye, map.Waypoint.Value, RBTheme.Signal, Mathf.RoundToInt(Flat(map.Waypoint.Value - eye)) + " M");
            for (; pi < pips.Count; pi++) { pips[pi].gameObject.SetActive(false); pipLabels[pi].enabled = false; }
        }

        private void Pip(ref int i, float yaw, Vector3 eye, Vector3 at, Color c, string label)
        {
            if (i >= pips.Count) return;
            Vector3 d = at - eye; d.y = 0f;
            if (d.sqrMagnitude < 1f) return;
            float ang = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
            float off = Mathf.DeltaAngle(yaw, ang);
            bool clamped = Mathf.Abs(off) > SpanDegrees * 0.5f - 4f;
            float x = Mathf.Clamp(off, -SpanDegrees * 0.5f + 4f, SpanDegrees * 0.5f - 4f) * PxPerDeg;
            var p = pips[i]; var l = pipLabels[i];
            p.gameObject.SetActive(true);
            p.GetComponent<Image>().color = RBTheme.WithAlpha(c, clamped ? 0.55f : 1f);
            p.anchorMin = p.anchorMax = new Vector2(0.5f, 1f);
            p.anchoredPosition = new Vector2(x, -7f);
            l.enabled = !clamped && Mathf.Abs(x) > 38f;   // the heading in degrees sits under the centre
            l.text = label; l.color = c;
            l.rectTransform.anchorMin = l.rectTransform.anchorMax = new Vector2(0.5f, 1f);
            l.rectTransform.anchoredPosition = new Vector2(x, -TapeHeight - 9f);
            i++;
        }

        private static float Flat(Vector3 v) { v.y = 0f; return v.magnitude; }

        private static float DistanceOutside(BRZoneManager zm, Vector3 at)
        {
            Vector3 c = zm.CurrentCenter;
            return Vector2.Distance(new Vector2(at.x, at.z), new Vector2(c.x, c.z)) - zm.CurrentRadius;
        }

        private static string HeadingName(int deg)
        {
            switch (deg) { case 0: return "N"; case 45: return "NE"; case 90: return "E"; case 135: return "SE"; case 180: return "S"; case 225: return "SW"; case 270: return "W"; default: return "NW"; }
        }

        private void DrawZone()
        {
            var zm = BRZoneManager.Instance;
            if (zm == null || zm.PhaseCount <= 0)
            {
                zoneLabel.text = "ZONE"; zoneTime.text = "--:--"; zoneTime.color = RBTheme.TextDim; zoneEdge.enabled = false;
                statusGroup.alpha = 0f;
                return;
            }
            var player = Railbound.Gameplay.LocalPlayer.Transform;
            float outside = player != null && !Railbound.Drop.DropRider.IsDropping(player.gameObject) ? DistanceOutside(zm, player.position) : 0f;
            float t = Mathf.Max(0f, zm.TimeRemaining);
            zoneTime.text = RBTheme.Tabular($"{(int)(t / 60f):00}:{(int)(t % 60f):00}");
            zoneLabel.text = zm.IsShrinking ? "CLOSING" : "NEXT ZONE";
            Color accent = outside > 0f ? RBTheme.Danger : zm.IsShrinking ? RBTheme.Signal : RBTheme.Text;
            zoneTime.color = accent;
            zoneEdge.enabled = outside > 0f || zm.IsShrinking;
            zoneEdge.color = accent;

            string s = outside > 0f ? "RETURN TO THE SAFE ZONE  ·  " + Mathf.CeilToInt(outside) + " M"
                     : zm.IsShrinking ? "THE ZONE IS CLOSING"
                     : zm.CurrentPhaseName.ToUpperInvariant() + "  ·  HOLD THE SAFE ZONE";
            string key = outside > 0f ? "out" : zm.IsShrinking ? "shrink" + zm.CurrentPhaseName : "hold" + zm.CurrentPhaseName;
            if (key != lastStatus) { lastStatus = key; statusShownAt = Time.unscaledTime; }
            status.text = s; status.color = outside > 0f ? RBTheme.Danger : zm.IsShrinking ? RBTheme.Signal : RBTheme.Text;
            float age = Time.unscaledTime - statusShownAt;
            float want = outside > 0f || age < 6f ? 1f : 0f;
            statusGroup.alpha = Mathf.MoveTowards(statusGroup.alpha, want, Time.unscaledDeltaTime / (want > 0f ? RBTheme.PanelSeconds : 0.6f));
        }
    }
}
