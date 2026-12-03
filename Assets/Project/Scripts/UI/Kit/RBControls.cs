using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Railbound.UI.Kit
{
    /// <summary>
    /// A kit button. Primary: amber fill, dark text (the one main action of a screen). Secondary: clear with a hairline that turns amber
    /// on hover. Ghost: text only. Hover brightens in 120 ms, press dips, disabled goes faint and plays the error sound when clicked.
    /// An optional key cap on the right shows the key that also presses it. Unscaled time: it also works while the game is paused.
    /// </summary>
    public sealed class RBButton : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler, IPointerClickHandler
    {
        public enum Kind { Primary, Secondary, Ghost }

        public event Action Clicked;
        public Kind ButtonKind { get; private set; }
        public TextMeshProUGUI LabelText { get; private set; }

        private Image fill;
        private RectTransform outline;
        private Image[] outlineEdges;
        private bool hovered, pressed, interactable = true;
        private float hoverT, pressT;
        /// <summary>Test aid and keyboard focus: draw as hovered without the mouse.</summary>
        public bool ForceHover;

        public bool Interactable
        {
            get => interactable;
            set { interactable = value; Apply(true); }
        }

        public void Build(string label, Kind kind, string key)
        {
            ButtonKind = kind;
            fill = GetComponent<Image>();
            fill.sprite = RBTheme.Pixel;
            outline = RBWidgets.Outline(transform, RBTheme.LineStrong);
            outlineEdges = outline.GetComponentsInChildren<Image>();
            outline.gameObject.SetActive(kind == Kind.Secondary);

            LabelText = RBWidgets.Text("Label", transform, label.ToUpperInvariant(), 18f, RBTheme.Weight.Bold, RBTheme.Text, TextAlignmentOptions.Center, 6f);
            RBWidgets.Stretch(LabelText.rectTransform);
            if (!string.IsNullOrEmpty(key))
            {
                var cap = RBWidgets.KeyCap(transform, key, 24f);
                cap.anchorMin = cap.anchorMax = new Vector2(1f, 0.5f); cap.pivot = new Vector2(1f, 0.5f); cap.anchoredPosition = new Vector2(-12f, 0f);
                LabelText.margin = new Vector4(0, 0, cap.sizeDelta.x + 12f, 0);
            }
            Apply(true);
        }

        private void Update()
        {
            float step = Time.unscaledDeltaTime / RBTheme.FastSeconds;
            bool h = (hovered || ForceHover) && interactable;
            float hT = Mathf.MoveTowards(hoverT, h ? 1f : 0f, step);
            float pT = Mathf.MoveTowards(pressT, pressed && interactable ? 1f : 0f, step * 2f);
            if (hT != hoverT || pT != pressT) { hoverT = hT; pressT = pT; Apply(false); }
        }

        private void Apply(bool instant)
        {
            if (fill == null) return;
            if (instant) { hoverT = (hovered || ForceHover) && interactable ? 1f : 0f; pressT = 0f; }
            Color bg, text, line;
            switch (ButtonKind)
            {
                case Kind.Primary:
                    bg = Color.Lerp(Color.Lerp(RBTheme.Signal, RBTheme.SignalHover, hoverT), RBTheme.SignalPress, pressT);
                    text = RBTheme.OnSignal; line = Color.clear;
                    if (!interactable) { bg = RBTheme.WithAlpha(RBTheme.InkRaised, 0.9f); text = RBTheme.TextFaint; }
                    break;
                case Kind.Secondary:
                    bg = Color.Lerp(RBTheme.WithAlpha(RBTheme.Ink, 0.55f), RBTheme.InkHover, hoverT);
                    text = RBTheme.Text; line = Color.Lerp(RBTheme.LineStrong, RBTheme.Signal, hoverT);
                    if (!interactable) { bg = RBTheme.WithAlpha(RBTheme.Ink, 0.4f); text = RBTheme.TextFaint; line = RBTheme.Line; }
                    break;
                default:
                    bg = RBTheme.WithAlpha(RBTheme.InkHover, hoverT * 0.8f);
                    text = Color.Lerp(RBTheme.TextDim, RBTheme.Text, hoverT); line = Color.clear;
                    if (!interactable) text = RBTheme.TextFaint;
                    break;
            }
            fill.color = bg;
            LabelText.color = text;
            if (outlineEdges != null) foreach (var e in outlineEdges) e.color = line;
            transform.localScale = Vector3.one * (1f - 0.02f * pressT);
        }

        public void OnPointerEnter(PointerEventData e) { hovered = true; if (interactable) UISfx.Play(UISfx.Kind.Hover); }
        public void OnPointerExit(PointerEventData e) { hovered = false; pressed = false; }
        public void OnPointerDown(PointerEventData e) { if (e.button == PointerEventData.InputButton.Left) pressed = true; }
        public void OnPointerUp(PointerEventData e) { pressed = false; }
        public void OnPointerClick(PointerEventData e)
        {
            if (e.button != PointerEventData.InputButton.Left) return;
            Press();
        }

        /// <summary>Press it from code or a key: same sound and event as a click.</summary>
        public void Press()
        {
            if (!interactable) { UISfx.Play(UISfx.Kind.Error); return; }
            UISfx.Play(ButtonKind == Kind.Primary ? UISfx.Kind.Confirm : UISfx.Kind.Click);
            Clicked?.Invoke();
        }
    }

    /// <summary>
    /// A row of tabs: dim labels, the selected one bright with an amber bar under it that slides between tabs. Optional key caps at the
    /// ends (Q / E) step through them; the screen decides whether those keys are live (<see cref="Step"/>).
    /// </summary>
    public sealed class RBTabBar : MonoBehaviour, IPointerClickHandler
    {
        public event Action<int> Selected;
        public int Index { get; private set; }
        private readonly List<TextMeshProUGUI> labels = new List<TextMeshProUGUI>();
        private readonly List<RectTransform> tabs = new List<RectTransform>();
        private RectTransform underline;
        private float lineX, lineW;

        public void Build(string[] names, string prevKey, string nextKey, float tabWidth)
        {
            var row = (RectTransform)transform;
            RBWidgets.Row(row, 0f, TextAnchor.MiddleLeft);
            gameObject.AddComponent<Image>().color = Color.clear;   // takes the clicks for the whole row
            if (!string.IsNullOrEmpty(prevKey)) { var k = RBWidgets.KeyCap(row, prevKey); RBWidgets.Size(k, k.sizeDelta.x + 12f, 26f); }
            for (int i = 0; i < names.Length; i++)
            {
                var t = RBWidgets.Text("Tab " + names[i], row, names[i].ToUpperInvariant(), 18f, RBTheme.Weight.Bold, RBTheme.TextDim, TextAlignmentOptions.Center, 6f);
                float w = tabWidth > 0f ? tabWidth : t.GetPreferredValues().x + 48f;
                RBWidgets.Size(t, w, 48f);
                labels.Add(t); tabs.Add(t.rectTransform);
            }
            if (!string.IsNullOrEmpty(nextKey)) { var k = RBWidgets.KeyCap(row, nextKey); RBWidgets.Size(k, k.sizeDelta.x + 12f, 26f); }
            var rule = RBWidgets.Fill("Rule", row, RBTheme.Line);
            rule.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            rule.rectTransform.SetBottomEdge(1f);
            underline = RBWidgets.Fill("Underline", row, RBTheme.Signal).rectTransform;
            underline.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            underline.anchorMin = underline.anchorMax = Vector2.zero; underline.pivot = Vector2.zero;
            Select(0, false);
        }

        public void Select(int i, bool notify = true)
        {
            if (labels.Count == 0) return;
            Index = Mathf.Clamp(i, 0, labels.Count - 1);
            for (int k = 0; k < labels.Count; k++) labels[k].color = k == Index ? RBTheme.Text : RBTheme.TextDim;
            if (notify) { UISfx.Play(UISfx.Kind.Click); Selected?.Invoke(Index); }
        }

        /// <summary>Previous (-1) or next (+1) tab, wrapping.</summary>
        public void Step(int dir) => Select((Index + dir + labels.Count) % labels.Count);

        private void LateUpdate()
        {
            if (underline == null || tabs.Count == 0) return;
            var t = tabs[Index];
            float targetX = t.anchoredPosition.x - t.rect.width * t.pivot.x + 16f, targetW = t.rect.width - 32f;
            float k = RBTheme.ReduceMotion ? 1f : 1f - Mathf.Exp(-Time.unscaledDeltaTime / 0.05f);
            if (lineW <= 0f) k = 1f;
            lineX = Mathf.Lerp(lineX, targetX, k); lineW = Mathf.Lerp(lineW, targetW, k);
            underline.anchoredPosition = new Vector2(lineX, 0f);
            underline.sizeDelta = new Vector2(lineW, 3f);
        }

        public void OnPointerClick(PointerEventData e)
        {
            for (int i = 0; i < tabs.Count; i++)
                if (RectTransformUtility.RectangleContainsScreenPoint(tabs[i], e.position, e.pressEventCamera)) { if (i != Index) Select(i); return; }
        }
    }

    /// <summary>
    /// A progress bar: a dark track and a fill that eases to its value. With a trail, a drop leaves a white chunk that holds for a moment
    /// and then shrinks (the HUD's health and armor: you see how much a hit took).
    /// </summary>
    public sealed class RBBar : MonoBehaviour
    {
        private RectTransform fill, trail;
        private Image fillImage;
        private float value = 1f, shown = 1f, trailValue = 1f, trailHoldUntil;
        public float Value => value;

        public void Build(Color color, bool withTrail)
        {
            var track = RBWidgets.Fill("Track", transform, new Color(1f, 1f, 1f, 0.12f)); RBWidgets.Stretch(track.rectTransform);
            if (withTrail) { trail = RBWidgets.Fill("Trail", transform, new Color(1f, 1f, 1f, 0.85f)).rectTransform; Left(trail); }
            fillImage = RBWidgets.Fill("Fill", transform, color); fill = fillImage.rectTransform; Left(fill);
            Set(1f, true);
        }

        private static void Left(RectTransform r) { r.anchorMin = new Vector2(0, 0); r.anchorMax = new Vector2(0, 1); r.pivot = new Vector2(0, 0.5f); r.offsetMin = r.offsetMax = Vector2.zero; }

        public void SetColor(Color c) { if (fillImage != null) fillImage.color = c; }

        public void Set(float v, bool instant = false)
        {
            v = Mathf.Clamp01(v);
            if (v < value) trailHoldUntil = Time.unscaledTime + 0.45f;
            if (v > trailValue || instant) trailValue = v;
            value = v;
            if (instant || RBTheme.ReduceMotion) { shown = v; trailValue = Mathf.Min(trailValue, v); if (instant) trailValue = v; }
            Draw();
        }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;
            shown = Mathf.MoveTowards(shown, value, dt * 2.5f);
            if (Time.unscaledTime > trailHoldUntil) trailValue = Mathf.MoveTowards(trailValue, value, dt * 0.9f);
            Draw();
        }

        private void Draw()
        {
            float w = ((RectTransform)transform).rect.width;
            if (fill != null) fill.sizeDelta = new Vector2(w * shown, 0f);
            if (trail != null) trail.sizeDelta = new Vector2(w * Mathf.Max(trailValue, shown), 0f);
        }
    }

    /// <summary>A toast: a panel with an accent edge, a title and a line, that slides in from the left, holds and fades.</summary>
    public sealed class RBToast : MonoBehaviour
    {
        private CanvasGroup group;
        private float born, hold = 3f;
        private Vector2 home;
        /// <summary>Where it rests (a stack moves older toasts up).</summary>
        public Vector2 Home { get => home; set => home = value; }

        public void Build(string title, string body, Color accent)
        {
            group = gameObject.AddComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            RBWidgets.AccentEdge(transform, RBWidgets.Side.Left, accent, 3f);
            var t = RBWidgets.Text("Title", transform, title.ToUpperInvariant(), 18f, RBTheme.Weight.Bold, accent, TextAlignmentOptions.TopLeft, RBTheme.TrackHeading);
            RBWidgets.Place(t.rectTransform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(20f, -12f), new Vector2(340f, 24f));
            var b = RBWidgets.Text("Body", transform, body, 16f, RBTheme.Weight.Medium, RBTheme.TextDim, TextAlignmentOptions.TopLeft);
            RBWidgets.Place(b.rectTransform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(20f, -38f), new Vector2(340f, 22f));
            Show();
        }

        public void Show(float seconds = 3f)
        {
            born = Time.unscaledTime; hold = seconds;
            home = ((RectTransform)transform).anchoredPosition;
        }

        /// <summary>Test aid: hold on screen (no fade).</summary>
        public bool Pinned;

        private void Update()
        {
            float age = Time.unscaledTime - born;
            float a = Pinned ? 1f : age < RBTheme.PanelSeconds ? age / RBTheme.PanelSeconds : age < hold ? 1f : 1f - (age - hold) / 0.4f;
            group.alpha = Mathf.Clamp01(a);
            float slide = RBTheme.ReduceMotion || Pinned ? 0f : (1f - Mathf.Clamp01(age / RBTheme.PanelSeconds)) * -24f;
            ((RectTransform)transform).anchoredPosition = home + new Vector2(slide, 0f);
            if (!Pinned && age > hold + 0.4f) Destroy(gameObject);
        }
    }
}
