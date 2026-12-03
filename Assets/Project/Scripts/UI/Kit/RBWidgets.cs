using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Railbound.UI.Kit
{
    /// <summary>
    /// Builders for the RB UI Kit's widgets, made in code on any canvas (no prefabs or scene edits): panels, text, buttons, tab bars,
    /// key caps, progress bars, stat and list rows, reward tiles, toasts, modals and tooltips. Each returns the object it made so the
    /// screen can keep a reference; layout is left to the caller (<see cref="Place"/> and the layout groups).
    /// </summary>
    public static class RBWidgets
    {
        // ------------------------------------------------------------------ canvas and layout
        /// <summary>An overlay canvas at the reference resolution, scaled with the screen (and the player's UI scale, later).</summary>
        public static Canvas OverlayCanvas(string name, int sortingOrder, Transform parent = null)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            if (parent != null) go.transform.SetParent(parent, false);
            var c = go.GetComponent<Canvas>();
            c.renderMode = RenderMode.ScreenSpaceOverlay;
            c.sortingOrder = sortingOrder;
            var s = go.GetComponent<CanvasScaler>();
            s.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            s.referenceResolution = RBTheme.ReferenceResolution;
            s.matchWidthOrHeight = 0.5f;
            return c;
        }

        public static RectTransform Rect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            if (parent != null) go.layer = parent.gameObject.layer;
            return (RectTransform)go.transform;
        }

        /// <summary>Anchor, pivot, position and size in one call (anchor and pivot as 0..1 points).</summary>
        public static RectTransform Place(RectTransform r, Vector2 anchor, Vector2 pivot, Vector2 position, Vector2 size)
        {
            r.anchorMin = r.anchorMax = anchor; r.pivot = pivot; r.anchoredPosition = position; r.sizeDelta = size;
            return r;
        }

        public static RectTransform Stretch(RectTransform r, float inset = 0f)
        {
            r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one; r.pivot = new Vector2(0.5f, 0.5f);
            r.offsetMin = new Vector2(inset, inset); r.offsetMax = new Vector2(-inset, -inset);
            return r;
        }

        public static LayoutElement Size(Component c, float width = -1f, float height = -1f, float flexibleWidth = -1f)
        {
            var le = c.GetComponent<LayoutElement>();
            if (le == null) le = c.gameObject.AddComponent<LayoutElement>();
            if (width >= 0f) le.preferredWidth = le.minWidth = width;
            if (height >= 0f) le.preferredHeight = le.minHeight = height;
            if (flexibleWidth >= 0f) le.flexibleWidth = flexibleWidth;
            return le;
        }

        public static HorizontalLayoutGroup Row(RectTransform r, float spacing, TextAnchor align = TextAnchor.MiddleLeft, RectOffset padding = null)
        {
            var h = r.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = spacing; h.childAlignment = align; h.padding = padding ?? new RectOffset();
            h.childControlWidth = h.childControlHeight = true; h.childForceExpandWidth = h.childForceExpandHeight = false;
            return h;
        }

        public static VerticalLayoutGroup Column(RectTransform r, float spacing, TextAnchor align = TextAnchor.UpperLeft, RectOffset padding = null)
        {
            var v = r.gameObject.AddComponent<VerticalLayoutGroup>();
            v.spacing = spacing; v.childAlignment = align; v.padding = padding ?? new RectOffset();
            v.childControlWidth = v.childControlHeight = true; v.childForceExpandWidth = true; v.childForceExpandHeight = false;
            return v;
        }

        // ------------------------------------------------------------------ primitives
        public static Image Fill(string name, Transform parent, Color color, Sprite sprite = null)
        {
            var r = Rect(name, parent);
            var img = r.gameObject.AddComponent<Image>();
            img.sprite = sprite != null ? sprite : RBTheme.Pixel;
            img.color = color; img.raycastTarget = false;
            return img;
        }

        /// <summary>A 1 px outline drawn inside the rect (four thin fills, so it stays crisp at any size).</summary>
        public static RectTransform Outline(Transform parent, Color color, float width = 1f)
        {
            var root = Stretch(Rect("Outline", parent));
            root.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;   // a decoration, never a row of a layout
            Edge(root, "Top", new Vector2(0, 1), new Vector2(1, 1), new Vector2(0, -width), Vector2.zero, color);
            Edge(root, "Bottom", new Vector2(0, 0), new Vector2(1, 0), Vector2.zero, new Vector2(0, width), color);
            Edge(root, "Left", new Vector2(0, 0), new Vector2(0, 1), Vector2.zero, new Vector2(width, 0), color);
            Edge(root, "Right", new Vector2(1, 0), new Vector2(1, 1), new Vector2(-width, 0), Vector2.zero, color);
            return root;
        }

        private static Image Edge(RectTransform parent, string name, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax, Color c)
        {
            var img = Fill(name, parent, c);
            var r = img.rectTransform; r.anchorMin = aMin; r.anchorMax = aMax; r.offsetMin = oMin; r.offsetMax = oMax;
            return img;
        }

        public enum Side { None, Left, Top, Bottom }

        /// <summary>A panel: ink fill, a hairline outline, and (optionally) the 2 px amber edge that marks it as selected or primary.</summary>
        public static Image Panel(string name, Transform parent, bool raised = false, Side accent = Side.None, bool outline = true)
        {
            var img = Fill(name, parent, raised ? RBTheme.InkRaised : RBTheme.Ink);
            if (outline) Outline(img.transform, RBTheme.Line);
            if (accent != Side.None) AccentEdge(img.transform, accent, RBTheme.Signal);
            return img;
        }

        public static Image AccentEdge(Transform parent, Side side, Color color, float width = RBTheme.EdgeAccent)
        {
            var root = (RectTransform)parent;
            Image img;
            switch (side)
            {
                case Side.Left: img = Edge(root, "Accent", new Vector2(0, 0), new Vector2(0, 1), Vector2.zero, new Vector2(width, 0), color); break;
                case Side.Top: img = Edge(root, "Accent", new Vector2(0, 1), new Vector2(1, 1), new Vector2(0, -width), Vector2.zero, color); break;
                default: img = Edge(root, "Accent", new Vector2(0, 0), new Vector2(1, 0), Vector2.zero, new Vector2(0, width), color); break;
            }
            img.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            return img;
        }

        private static readonly Dictionary<TMP_FontAsset, Material> shadowMaterials = new Dictionary<TMP_FontAsset, Material>();

        /// <summary>The font's material with a soft dark underlay: HUD text stays readable over bright sky and grass.</summary>
        public static Material ShadowMaterial(TMP_FontAsset font)
        {
            if (font == null) return null;
            if (shadowMaterials.TryGetValue(font, out var m) && m != null) return m;
            m = new Material(font.material) { name = font.name + " (RB shadow)" };
            m.EnableKeyword("UNDERLAY_ON");
            m.SetColor("_UnderlayColor", new Color(0f, 0f, 0f, 0.65f));
            m.SetFloat("_UnderlayOffsetX", 0.5f);
            m.SetFloat("_UnderlayOffsetY", -0.5f);
            m.SetFloat("_UnderlaySoftness", 0.45f);
            m.SetFloat("_UnderlayDilate", 0.15f);
            shadowMaterials[font] = m;
            return m;
        }

        public static TextMeshProUGUI Text(string name, Transform parent, string text, float size, RBTheme.Weight weight = RBTheme.Weight.SemiBold,
                                           Color? color = null, TextAlignmentOptions align = TextAlignmentOptions.Left, float tracking = 0f, bool shadow = false)
        {
            var r = Rect(name, parent);
            var t = r.gameObject.AddComponent<TextMeshProUGUI>();
            t.font = RBTheme.Font(weight);
            if (shadow) t.fontSharedMaterial = ShadowMaterial(t.font);
            t.text = text; t.fontSize = size; t.color = color ?? RBTheme.Text; t.alignment = align;
            t.characterSpacing = tracking; t.enableWordWrapping = false; t.overflowMode = TextOverflowModes.Overflow;
            t.raycastTarget = false;
            return t;
        }

        /// <summary>A small capitals label: dim, spaced out (the words above a value).</summary>
        public static TextMeshProUGUI Label(string name, Transform parent, string text, Color? color = null, TextAlignmentOptions align = TextAlignmentOptions.Left)
            => Text(name, parent, text.ToUpperInvariant(), RBTheme.SizeLabel, RBTheme.Weight.SemiBold, color ?? RBTheme.TextDim, align, RBTheme.TrackLabel);

        // ------------------------------------------------------------------ key caps
        /// <summary>A key drawn as a key: raised ink, hairline outline, the key's name. Wider for long names (SPACE, ENTER).</summary>
        public static RectTransform KeyCap(Transform parent, string key, float height = 26f)
        {
            key = string.IsNullOrEmpty(key) ? "?" : key.ToUpperInvariant();
            var img = Fill("Key " + key, parent, RBTheme.InkRaised);
            Outline(img.transform, RBTheme.LineStrong);
            Fill("Base", img.transform, new Color(1f, 1f, 1f, 0.22f)).rectTransform.SetBottomEdge(2f);   // the key's lower lip
            var t = Text("Label", img.transform, key, key.Length > 2 ? 12f : 14f, RBTheme.Weight.Bold, RBTheme.Text, TextAlignmentOptions.Center, 2f);
            Stretch(t.rectTransform);
            t.margin = new Vector4(0, 0, 0, 2f);
            float w = Mathf.Max(height, t.GetPreferredValues(key, 999f, height).x + 16f);
            Size(img, w, height);
            img.rectTransform.sizeDelta = new Vector2(w, height);
            return img.rectTransform;
        }

        /// <summary>The key bound to an input action (follows the player's rebinding), or the fallback.</summary>
        public static RectTransform KeyCapFor(Transform parent, string actionName, string fallback, float height = 26f)
            => KeyCap(parent, PlayerKeys.ActionKeyLabel(actionName, fallback), height);

        /// <summary>A key cap and what it does, side by side ("[ESC] BACK").</summary>
        public static RectTransform KeyHint(Transform parent, string key, string action)
        {
            var r = Rect("Hint " + action, parent);
            Row(r, RBTheme.Gap2);
            KeyCap(r, key);
            Label("Action", r, action, RBTheme.Text);   // sizes itself in the row (measuring it here came out too short)
            return r;
        }

        // ------------------------------------------------------------------ controls
        public static RBButton Button(Transform parent, string label, RBButton.Kind kind, Action onClick, string key = null, float width = 240f, float height = 52f)
        {
            var img = Fill("Button " + label, parent, Color.clear);
            img.raycastTarget = true;
            Size(img, width, height);
            img.rectTransform.sizeDelta = new Vector2(width, height);
            var b = img.gameObject.AddComponent<RBButton>();
            b.Build(label, kind, key);
            if (onClick != null) b.Clicked += onClick;
            return b;
        }

        public static RBTabBar Tabs(Transform parent, string[] labels, Action<int> onSelect, string prevKey = "Q", string nextKey = "E", float tabWidth = 0f)
        {
            var r = Rect("Tabs", parent);
            var bar = r.gameObject.AddComponent<RBTabBar>();
            bar.Build(labels, prevKey, nextKey, tabWidth);
            if (onSelect != null) bar.Selected += onSelect;
            return bar;
        }

        public static RBBar Bar(Transform parent, Color color, float height = 6f, bool trail = false)
        {
            var r = Rect("Bar", parent);
            Size(r, -1f, height);
            r.sizeDelta = new Vector2(r.sizeDelta.x, height);
            var bar = r.gameObject.AddComponent<RBBar>();
            bar.Build(color, trail);
            return bar;
        }

        /// <summary>A label on the left and a value on the right (tabular digits).</summary>
        public static TextMeshProUGUI StatRow(Transform parent, string label, string value, float height = 34f, Color? valueColor = null)
        {
            var r = Rect("Stat " + label, parent);
            Size(r, -1f, height);
            var l = Label("Label", r, label); Stretch(l.rectTransform); l.alignment = TextAlignmentOptions.MidlineLeft;
            var v = Text("Value", r, RBTheme.Tabular(value), RBTheme.SizeBody, RBTheme.Weight.Bold, valueColor ?? RBTheme.Text, TextAlignmentOptions.MidlineRight);
            Stretch(v.rectTransform);
            Fill("Rule", r, RBTheme.Line).rectTransform.SetBottomEdge(1f);
            return v;
        }

        /// <summary>A list row: raised ink, columns left to right (the first one flexible); selected rows get the amber edge and wash.</summary>
        public static Image ListRow(Transform parent, string[] columns, float[] widths, bool selected = false, float height = 44f)
        {
            var img = Fill("Row", parent, selected ? RBTheme.InkHover : RBTheme.InkRaised);
            Size(img, -1f, height);
            if (selected)
            {
                var wash = Fill("Wash", img.transform, RBTheme.SignalSoft, RBTheme.FadeRight); Stretch(wash.rectTransform);
                AccentEdge(img.transform, Side.Left, RBTheme.Signal);
            }
            var row = Rect("Columns", img.transform); Stretch(row);
            Row(row, RBTheme.Gap4, TextAnchor.MiddleLeft, new RectOffset(16, 16, 0, 0));
            for (int i = 0; i < columns.Length; i++)
            {
                bool first = i == 0;
                var t = Text("Col" + i, row, first ? columns[i] : RBTheme.Tabular(columns[i]), RBTheme.SizeBody,
                             first ? RBTheme.Weight.SemiBold : RBTheme.Weight.Bold, selected && first ? RBTheme.Signal : RBTheme.Text,
                             first ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.MidlineRight);
                Size(t, widths != null && i < widths.Length ? widths[i] : 100f, height, first ? 1f : 0f);
            }
            return img;
        }

        /// <summary>A reward: raised ink, a rarity edge on top, an icon (or the item's initials), its name and rarity.</summary>
        public static Image RewardTile(Transform parent, string title, RBTheme.Rarity rarity, Sprite icon = null, string footer = null, float width = 160f, float height = 210f)
        {
            Color rc = RBTheme.RarityColor(rarity);
            var img = Panel("Reward " + title, parent, raised: true);
            Size(img, width, height);
            img.rectTransform.sizeDelta = new Vector2(width, height);
            var glow = Fill("Glow", img.transform, RBTheme.WithAlpha(rc, 0.22f), RBTheme.FadeDown);
            glow.rectTransform.anchorMin = new Vector2(0, 0.45f); glow.rectTransform.anchorMax = Vector2.one;
            glow.rectTransform.offsetMin = glow.rectTransform.offsetMax = Vector2.zero;
            AccentEdge(img.transform, Side.Top, rc, 3f);
            if (icon != null)
            {
                var i = Fill("Icon", img.transform, RBTheme.Text, icon); i.preserveAspect = true;
                Place(i.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0, -24f), new Vector2(72f, 72f));
            }
            else
            {
                var i = Text("Initials", img.transform, Initials(title), 44f, RBTheme.Weight.Bold, RBTheme.WithAlpha(rc, 0.9f), TextAlignmentOptions.Center, 4f);
                Place(i.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0, -24f), new Vector2(width, 72f));
            }
            var name = Text("Name", img.transform, title.ToUpperInvariant(), 17f, RBTheme.Weight.Bold, RBTheme.Text, TextAlignmentOptions.Center, 3f);
            Place(name.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0, footer != null ? 66f : 40f), new Vector2(width - 16f, 24f));
            var rar = Text("Rarity", img.transform, rarity.ToString().ToUpperInvariant(), RBTheme.SizeCaption, RBTheme.Weight.Bold, rc, TextAlignmentOptions.Center, RBTheme.TrackLabel);
            Place(rar.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0, footer != null ? 46f : 20f), new Vector2(width - 16f, 18f));
            if (footer != null)
            {
                var f = Fill("Footer", img.transform, new Color(0f, 0f, 0f, 0.35f));
                f.rectTransform.anchorMin = Vector2.zero; f.rectTransform.anchorMax = new Vector2(1f, 0f); f.rectTransform.offsetMin = new Vector2(8f, 8f); f.rectTransform.offsetMax = new Vector2(-8f, 36f);
                var ft = Text("Text", f.transform, footer.ToUpperInvariant(), RBTheme.SizeCaption, RBTheme.Weight.Bold, RBTheme.TextDim, TextAlignmentOptions.Center, RBTheme.TrackLabel);
                Stretch(ft.rectTransform);
            }
            return img;
        }

        public static string Initials(string name)
        {
            // words with a digit ("x250", "9") are amounts or model numbers, not names
            var parts = Array.FindAll(name.Split(new[] { ' ', '-', '_' }, StringSplitOptions.RemoveEmptyEntries), w => w.IndexOfAny("0123456789".ToCharArray()) < 0);
            if (parts.Length == 0) return "?";
            return parts.Length == 1 ? parts[0].Substring(0, Mathf.Min(2, parts[0].Length)).ToUpperInvariant() : (parts[0].Substring(0, 1) + parts[1].Substring(0, 1)).ToUpperInvariant();
        }

        // ------------------------------------------------------------------ messages
        public static RBToast Toast(Transform parent, string title, string body, Color accent)
        {
            var img = Panel("Toast", parent, raised: false);
            Size(img, 380f, 72f);
            img.rectTransform.sizeDelta = new Vector2(380f, 72f);
            var toast = img.gameObject.AddComponent<RBToast>();
            toast.Build(title, body, accent);
            return toast;
        }

        /// <summary>A modal: the screen dims, a solid panel with a title, a message and its buttons (the first one primary).</summary>
        public static RectTransform Modal(Transform parent, string title, string body, params (string label, Action onClick)[] buttons)
        {
            var dim = Fill("Modal", parent, new Color(0f, 0f, 0f, 0.62f)); Stretch(dim.rectTransform); dim.raycastTarget = true;
            var box = Fill("Box", dim.transform, RBTheme.InkSolid);
            Outline(box.transform, RBTheme.Line);
            AccentEdge(box.transform, Side.Top, RBTheme.Signal);
            Place(box.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(620f, 280f));
            var t = Text("Title", box.transform, title.ToUpperInvariant(), RBTheme.SizeHeading, RBTheme.Weight.Bold, RBTheme.Text, TextAlignmentOptions.TopLeft, RBTheme.TrackHeading);
            Place(t.rectTransform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(36f, -32f), new Vector2(548f, 36f));
            var b = Text("Body", box.transform, body, RBTheme.SizeBody, RBTheme.Weight.Medium, RBTheme.TextDim, TextAlignmentOptions.TopLeft);
            b.enableWordWrapping = true;
            Place(b.rectTransform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(36f, -82f), new Vector2(548f, 90f));
            var row = Rect("Buttons", box.transform);
            Place(row, new Vector2(1, 0), new Vector2(1, 0), new Vector2(-36f, 32f), new Vector2(548f, 52f));
            Row(row, RBTheme.Gap3, TextAnchor.MiddleRight);
            for (int i = 0; i < buttons.Length; i++)
                Button(row, buttons[i].label, i == 0 ? RBButton.Kind.Primary : RBButton.Kind.Secondary, buttons[i].onClick, width: 200f);
            return dim.rectTransform;
        }

        public static RectTransform Tooltip(Transform parent, string title, string body, float width = 320f)
        {
            var img = Fill("Tooltip", parent, RBTheme.InkSolid);
            Outline(img.transform, RBTheme.LineStrong);
            var col = img.rectTransform; Column(col, RBTheme.Gap1, TextAnchor.UpperLeft, new RectOffset(16, 16, 12, 14));
            var fit = img.gameObject.AddComponent<ContentSizeFitter>(); fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            Size(img, width);
            var t = Text("Title", col, title.ToUpperInvariant(), 17f, RBTheme.Weight.Bold, RBTheme.Text, TextAlignmentOptions.Left, RBTheme.TrackHeading);
            var b = Text("Body", col, body, 16f, RBTheme.Weight.Medium, RBTheme.TextDim); b.enableWordWrapping = true;
            Size(t, width - 32f); Size(b, width - 32f);
            return img.rectTransform;
        }
    }

    public static class RBRectExtensions
    {
        /// <summary>Pins the rect to its parent's bottom edge, this many pixels tall.</summary>
        public static void SetBottomEdge(this RectTransform r, float height)
        {
            r.anchorMin = new Vector2(0, 0); r.anchorMax = new Vector2(1, 0); r.pivot = new Vector2(0.5f, 0f);
            r.offsetMin = Vector2.zero; r.offsetMax = new Vector2(0, height);
        }
    }
}
