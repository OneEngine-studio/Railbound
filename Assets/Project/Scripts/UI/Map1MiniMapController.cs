using System.Collections;
using System.Collections.Generic;
using JUTPS;
using Railbound.BR;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace Railbound.UI
{
    /// <summary>
    /// Clean grid-based automap for MAP-2.
    ///  - A small widescreen minimap (top-left) that follows the camera and rotates with the view.
    ///  - Press <see cref="mapKey"/> (M) for a large north-up map with the 200 m grid, grid references and a details panel.
    /// The map base is a RenderTexture baked from the terrain heightmap (see <see cref="MapTerrainBaker"/>) and shown
    /// through RawImages on UI canvases. The safe-zone boundary, the next zone and the safe path to it are drawn with dots.
    /// Enemies stay hidden (fog of war) and only appear through <see cref="PingEnemy"/> (sonar).
    /// </summary>
    public class Map1MiniMapController : MonoBehaviour
    {
        public static Map1MiniMapController Instance { get; private set; }

        [Header("Input")]
        public KeyCode mapKey = KeyCode.M;

        [Header("Map data")]
        [Tooltip("Terrain below this height (metres) is tinted as water on the map. Leave at -999 to disable.")]
        [System.NonSerialized] public float waterLevel = -999f;

        // ---- layout (kept out of the scene so a stale scene value can never override these) ----
        [System.NonSerialized] private Vector2 miniSize = new Vector2(300f, 176f);
        [System.NonSerialized] private Vector2 miniPosition = new Vector2(20f, -20f);
        [System.NonSerialized] private float miniViewMeters = 300f;     // metres visible across the minimap width
        [System.NonSerialized] private float fullMapPixels = 820f;      // square size of the big map (canvas units)
        [System.NonSerialized] private int textureSize = 1536;

        private static readonly Color White = Color.white;
        // the RB UI Kit's colours: ink panels, danger red, amber for you and your waypoint
        private static readonly Color Danger = Kit.RBTheme.Danger;
        private static readonly Color Amber = Kit.RBTheme.Signal;
        private static readonly Color Panel = Kit.RBTheme.Ink;

        // ---- map space ----
        private Terrain _terrain;
        private bool _multiTile;         // true when the map is made of several terrain tiles (region comes from MiniMapBounds)
        private Vector2 _mapCenter;      // world XZ of the map centre
        private float _mapSize = 1600f;  // metres (square)
        private Vector2 _mapOrigin;      // world XZ of the south-west corner
        private RenderTexture _mapRT;
        private bool _baked;

        // ---- scene refs ----
        private Transform _player;
        public Transform TrackedPlayer => _player;   // test aid (BRNetDebug)
        private Camera _cam;
        private float _nextResolve;

        // ---- views ----
        private class MapView
        {
            public RectTransform viewport, world;
            public RawImage image;
            public RectTransform playerArrow;
            public float ppm;                 // UI pixels per metre
            public bool isFull;
            public readonly List<Image> zoneDots = new List<Image>();
            public readonly List<Image> nextDots = new List<Image>();
            public readonly List<Image> pathDots = new List<Image>();
        }
        private MapView _mini, _full;

        private class PingData { public Transform Target; public float End; public Image MiniIcon, FullIcon; }
        private readonly Dictionary<Transform, PingData> _pings = new Dictionary<Transform, PingData>();

        // mini extras
        private CanvasGroup _miniGroup;
        private TextMeshProUGUI _miniGrid, _miniNorth;

        // full-map overlay
        private RectTransform _overlay, _overlayContent;
        private CanvasGroup _overlayGroup;
        private TextMeshProUGUI _tTitle, _tGrid, _tZoneState, _tTimer, _tDist;
        private float _openT;                 // 0..1 animated
        private bool _wantOpen;
        private float _nextTextUpdate, _nextRingUpdate;

        // sprites
        private static Sprite _dot, _arrow;

        public bool IsFullMapOpen => _wantOpen;
        /// <summary>The full map is open: it owns the screen, and the world HUD (counters, loot markers, loot card) steps aside.</summary>
        public static bool FullMapOpen => Instance != null && Instance.IsFullMapOpen;

        // ---- full map: zoom, pan, waypoint ----
        private const float MaxZoom = 4f, ArriveMetres = 12f;
        private float _zoom = 1f;
        private Vector2 _pan;                  // map units (ui px at zoom 1) the view centre is moved by
        private Vector3? _waypoint;
        private Image _wpMini, _wpFull;
        private RectTransform _wpScreen;
        private TextMeshProUGUI _wpDistance;
        private CanvasGroup _wpScreenGroup;
        private bool _dragging, _pressed;
        private Vector2 _pressAt, _lastMouse;
        private CursorLockMode _cursorBefore;
        private bool _cursorVisibleBefore, _inputBefore = true, _cursorTaken;

        /// <summary>The player's waypoint, if one is set.</summary>
        public Vector3? Waypoint => _waypoint;
        /// <summary>Test aid: the full map's zoom.</summary>
        public float Zoom => _zoom;

        public void SetWaypoint(Vector3 world)
        {
            world.y = GroundAt(world);
            _waypoint = world;
            Railbound.UI.UISfx.Play(Railbound.UI.UISfx.Kind.Confirm);
        }

        public void ClearWaypoint() { _waypoint = null; }

        // ---- other markers (pings): a dot on both maps, kept their size, until removed ----
        private class Marker { public Image Mini, Full; public Vector3 At; }
        private readonly Dictionary<int, Marker> _markers = new Dictionary<int, Marker>();

        public void SetMarker(int id, Vector3 world, Color color)
        {
            if (_mini == null || _full == null) return;
            if (!_markers.TryGetValue(id, out var m))
            {
                m = new Marker { Mini = NewImage("Marker", _mini.world, GetDiamond(), color), Full = NewImage("Marker", _full.world, GetDiamond(), color) };
                m.Mini.rectTransform.sizeDelta = new Vector2(11f, 11f);
                m.Full.rectTransform.sizeDelta = new Vector2(15f, 15f);
                _markers[id] = m;
            }
            m.At = world;
            m.Mini.color = m.Full.color = color;
        }

        public void RemoveMarker(int id)
        {
            if (!_markers.TryGetValue(id, out var m)) return;
            if (m.Mini != null) Destroy(m.Mini.gameObject);
            if (m.Full != null) Destroy(m.Full.gameObject);
            _markers.Remove(id);
        }

        // ---- the drop plane's route: a line across both maps (just above the map image, under every marker) ----
        private Image _routeMini, _routeFull;
        private Vector3 _routeA, _routeB;
        private bool _routeShown;

        /// <summary>Test aid: the drop route is drawn.</summary>
        public bool RouteShown => _routeShown;

        public void SetRoute(Vector3 a, Vector3 b, Color color)
        {
            if (_mini == null || _full == null) return;
            if (_routeMini == null)
            {
                _routeMini = NewImage("Route", _mini.world, null, color);
                _routeFull = NewImage("Route", _full.world, null, color);
                _routeMini.transform.SetSiblingIndex(1);   // after the map image
                _routeFull.transform.SetSiblingIndex(1);
            }
            color.a = 0.85f;
            _routeMini.color = _routeFull.color = color;
            _routeA = a; _routeB = b;
            if (!_routeShown) { _routeMini.gameObject.SetActive(true); _routeFull.gameObject.SetActive(true); _routeShown = true; }
        }

        public void ClearRoute()
        {
            _routeShown = false;
            if (_routeMini != null) _routeMini.gameObject.SetActive(false);
            if (_routeFull != null) _routeFull.gameObject.SetActive(false);
        }

        private void PlaceRoute(Image img, float ppm, float width, float keep)
        {
            Vector2 p = ToMap(_routeA, ppm), q = ToMap(_routeB, ppm), d = q - p;
            var rt = img.rectTransform;
            rt.anchoredPosition = (p + q) * 0.5f;
            rt.sizeDelta = new Vector2(d.magnitude, width);
            rt.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
            rt.localScale = new Vector3(1f, keep, 1f);
        }

        private void UpdateMarkers()
        {
            float keep = 1f / Mathf.Max(1f, _zoom);
            if (_routeShown && _routeMini != null && _routeFull != null)
            {
                PlaceRoute(_routeMini, _mini.ppm, 3f, 1f);
                PlaceRoute(_routeFull, _full.ppm, 4f, keep);
            }
            foreach (var m in _markers.Values)
            {
                m.Mini.rectTransform.anchoredPosition = ToMap(m.At, _mini.ppm);
                m.Mini.rectTransform.localRotation = Quaternion.Inverse(_mini.world.localRotation);
                m.Full.rectTransform.anchoredPosition = ToMap(m.At, _full.ppm);
                m.Full.rectTransform.localScale = new Vector3(keep, keep, 1f);
            }
        }

        /// <summary>Zooms the full map in on a world position (test aid; the player uses the wheel).</summary>
        public void ZoomAt(Vector3 world, float zoom) { if (_full != null) SetZoom(zoom, ToMap(world, _full.ppm)); }

        /// <summary>Test aid: the on-screen waypoint distance text and whether the marker shows.</summary>
        public string WaypointLabel => _wpDistance != null ? _wpDistance.text : "";
        public bool WaypointMarkerShown => _wpScreenGroup != null && _wpScreenGroup.alpha > 0.5f;

        /// <summary>Zooms the full map to <paramref name="zoom"/> keeping the map point under <paramref name="focus"/> (map units) in place.</summary>
        public void SetZoom(float zoom, Vector2 focus)
        {
            float z = Mathf.Clamp(zoom, 1f, MaxZoom);
            // the point under the cursor stays put: viewport = (focus + offset) * zoom
            Vector2 offset = -_pan;
            Vector2 view = (focus + offset) * _zoom;
            _zoom = z;
            _pan = -(view / _zoom - focus);
            ClampPan();
        }

        // ------------------------------------------------------------------------------------------------ lifecycle
        private void Awake()
        {
            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (_overlay != null) Destroy(_overlay.gameObject);
            if (_mapRT != null) { _mapRT.Release(); Destroy(_mapRT); }
        }

        private void Start()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) { enabled = false; return; }

            FindMapData();
            Resolve(true);

            var rt = (RectTransform)transform;
            // wipe the previous (MiniMapView based) hierarchy
            for (int i = rt.childCount - 1; i >= 0; i--) Destroy(rt.GetChild(i).gameObject);
            var oldView = GetComponent("MiniMapView");
            if (oldView != null) Destroy(oldView);

            _mapRT = MapTerrainBaker.CreateTarget(textureSize);
            BuildMini(rt);
            BuildFull(rt);

            if (_multiTile)
            {
                var s = MapTerrainBaker.Settings.Default;
                s.textureSize = textureSize;
                s.waterLevel = waterLevel;
                StartCoroutine(MapTerrainBaker.BakeRegion(_mapOrigin, _mapSize, _mapRT, s, () => _baked = true));
            }
            else if (_terrain != null)
            {
                var s = MapTerrainBaker.Settings.Default;
                s.textureSize = textureSize;
                s.waterLevel = waterLevel;
                StartCoroutine(MapTerrainBaker.Bake(_terrain, _mapRT, s, () => _baked = true));
            }
        }

        private void FindMapData()
        {
            _terrain = Terrain.activeTerrain != null ? Terrain.activeTerrain : FindObjectOfType<Terrain>();
            _multiTile = false;

            // Maps built from several terrain tiles (MAP-2): the playable region comes from the MiniMapBounds corners.
            if (Terrain.activeTerrains.Length > 1)
            {
                var bounds = FindObjectOfType<Arikan.MiniMapBounds>();
                if (bounds != null && bounds.topRight != null && bounds.bottomLeft != null)
                {
                    Vector3 bl = bounds.bottomLeft.position, tr = bounds.topRight.position;
                    _mapOrigin = new Vector2(Mathf.Min(bl.x, tr.x), Mathf.Min(bl.z, tr.z));
                    _mapSize = Mathf.Max(Mathf.Abs(tr.x - bl.x), Mathf.Abs(tr.z - bl.z));
                    _mapCenter = _mapOrigin + Vector2.one * (_mapSize * 0.5f);
                    _multiTile = true;
                    return;
                }
            }

            if (_terrain != null && _terrain.terrainData != null)
            {
                Vector3 p = _terrain.transform.position;
                Vector3 sz = _terrain.terrainData.size;
                _mapSize = Mathf.Max(sz.x, sz.z);
                _mapOrigin = new Vector2(p.x, p.z);
            }
            else
            {
                _mapSize = 1600f;
                _mapOrigin = new Vector2(-800f, -800f);
            }
            _mapCenter = _mapOrigin + Vector2.one * (_mapSize * 0.5f);
        }

        private void Resolve(bool force = false)
        {
            if (!force && Time.unscaledTime < _nextResolve) return;
            _nextResolve = Time.unscaledTime + 0.5f;
            // the character this machine controls, checked again every half second: the offline placeholder is replaced by the network
            // player when that spawns, and a lookup by the "Player" tag returned any player of the match (the arrow followed somebody else)
            var local = Railbound.Gameplay.LocalPlayer.Transform;
            if (local != null) _player = local;
            else if (_player != null && !_player.gameObject.activeInHierarchy) _player = null;
            if (_cam == null || !_cam.isActiveAndEnabled) _cam = Camera.main;
        }

        // ------------------------------------------------------------------------------------------------ build: minimap
        private void BuildMini(RectTransform root)
        {
            if (root.parent != null) root.gameObject.layer = root.parent.gameObject.layer;   // UI layer (setup tool created it on Default)
            root.anchorMin = root.anchorMax = new Vector2(0f, 1f);
            root.pivot = new Vector2(0f, 1f);
            root.anchoredPosition = miniPosition;
            root.sizeDelta = miniSize;
            root.localScale = Vector3.one;

            // own canvas: the minimap re-batches every frame and must not dirty the rest of the HUD
            if (root.GetComponent<Canvas>() == null) root.gameObject.AddComponent<Canvas>();
            _miniGroup = root.GetComponent<CanvasGroup>();
            if (_miniGroup == null) _miniGroup = root.gameObject.AddComponent<CanvasGroup>();
            _miniGroup.blocksRaycasts = false; _miniGroup.interactable = false;

            var back = NewImage("Back", root, null, Panel);
            Stretch(back.rectTransform, 0f);

            _mini = new MapView { ppm = miniSize.x / miniViewMeters };
            BuildView(_mini, root, "Viewport", new Vector2(miniSize.x - 6f, miniSize.y - 6f), false);

            // player arrow, fixed at the centre (the map rotates under it)
            _mini.playerArrow = NewImage("Player", _mini.viewport, GetArrow(), White).rectTransform;
            _mini.playerArrow.sizeDelta = new Vector2(18f, 18f);

            AddBorder(root, 1f, Kit.RBTheme.LineStrong);

            _miniNorth = NewText("North", root, "N", 17f, TextAlignmentOptions.Center, White, true);
            _miniNorth.rectTransform.sizeDelta = new Vector2(22f, 22f);

            _miniGrid = NewText("Grid", root, "", 15f, TextAlignmentOptions.BottomLeft, new Color(1f, 1f, 1f, 0.85f), true);
            var gr = _miniGrid.rectTransform;
            gr.anchorMin = gr.anchorMax = new Vector2(0f, 0f);
            gr.pivot = new Vector2(0f, 0f);
            gr.sizeDelta = new Vector2(120f, 24f);
            gr.anchoredPosition = new Vector2(9f, 6f);
        }

        // ------------------------------------------------------------------------------------------------ build: full map
        private void BuildFull(RectTransform miniRoot)
        {
            var canvas = miniRoot.GetComponentInParent<Canvas>();
            Transform canvasRoot = canvas != null ? canvas.rootCanvas.transform : miniRoot.root;

            _overlay = new GameObject("MapOverlay", typeof(RectTransform)).GetComponent<RectTransform>();
            _overlay.gameObject.layer = canvasRoot.gameObject.layer;
            _overlay.SetParent(canvasRoot, false);
            Stretch(_overlay, 0f);
            // sit just under the pause / settings screens
            int idx = canvasRoot.childCount - 1;
            for (int i = 0; i < canvasRoot.childCount; i++)
            {
                string childName = canvasRoot.GetChild(i).name;
                if (childName == "Pause Screen" || childName == "Settings Screen") { idx = i; break; }
            }
            _overlay.SetSiblingIndex(idx);

            var oc = _overlay.gameObject.AddComponent<Canvas>();
            oc.overrideSorting = false;
            _overlayGroup = _overlay.gameObject.AddComponent<CanvasGroup>();
            _overlayGroup.alpha = 0f; _overlayGroup.blocksRaycasts = false; _overlayGroup.interactable = false;

            var dim = NewImage("Dim", _overlay, null, new Color(0f, 0f, 0f, 0.8f));
            Stretch(dim.rectTransform, 0f);
            dim.raycastTarget = false;

            const float pad = 34f, gap = 26f, infoW = 400f;
            float mapPx = fullMapPixels;
            float totalW = mapPx + pad * 2f + gap + infoW;
            float totalH = mapPx + pad * 2f;

            _overlayContent = NewRect("Content", _overlay);
            _overlayContent.sizeDelta = new Vector2(totalW, totalH);

            // --- map frame (with grid labels) ---
            var frame = NewImage("Frame", _overlayContent, null, Panel);
            frame.rectTransform.anchorMin = frame.rectTransform.anchorMax = new Vector2(0f, 0.5f);
            frame.rectTransform.pivot = new Vector2(0f, 0.5f);
            frame.rectTransform.anchoredPosition = Vector2.zero;
            frame.rectTransform.sizeDelta = new Vector2(mapPx + pad * 2f, totalH);

            _full = new MapView { isFull = true, ppm = mapPx / _mapSize };
            BuildView(_full, frame.rectTransform, "Viewport", new Vector2(mapPx, mapPx), true);

            _full.playerArrow = NewImage("Player", _full.world, GetArrow(), White).rectTransform;
            _full.playerArrow.sizeDelta = new Vector2(26f, 26f);

            AddBorder(_full.viewport.parent as RectTransform, 1.5f, new Color(1f, 1f, 1f, 0.6f), _full.viewport, 0f);

            // grid labels: A..H along the top, 1..8 down the left side (cells are 200 m)
            int cells = Mathf.Max(1, Mathf.RoundToInt(_mapSize / 200f));
            float cellPx = mapPx / cells;
            for (int i = 0; i < cells; i++)
            {
                var col = NewText("Col" + i, frame.rectTransform, ((char)('A' + i)).ToString(), 18f, TextAlignmentOptions.Center, new Color(1f, 1f, 1f, 0.85f), true);
                col.rectTransform.sizeDelta = new Vector2(cellPx, 26f);
                col.rectTransform.anchoredPosition = new Vector2(-mapPx * 0.5f + cellPx * (i + 0.5f), mapPx * 0.5f + pad * 0.5f);
                var row = NewText("Row" + i, frame.rectTransform, (i + 1).ToString(), 18f, TextAlignmentOptions.Center, new Color(1f, 1f, 1f, 0.85f), true);
                row.rectTransform.sizeDelta = new Vector2(26f, cellPx);
                row.rectTransform.anchoredPosition = new Vector2(-mapPx * 0.5f - pad * 0.5f, mapPx * 0.5f - cellPx * (i + 0.5f));
            }

            // --- info panel (kept deliberately short) ---
            const float infoH = 500f;
            var info = NewImage("Info", _overlayContent, null, Panel);
            var ir = info.rectTransform;
            ir.anchorMin = ir.anchorMax = new Vector2(1f, 1f);
            ir.pivot = new Vector2(1f, 1f);
            ir.anchoredPosition = Vector2.zero;
            ir.sizeDelta = new Vector2(infoW, infoH);
            AddBorder(ir, 1.5f, new Color(1f, 1f, 1f, 0.35f));

            float y = -26f;
            _tTitle = InfoText(ir, UnityEngine.SceneManagement.SceneManager.GetActiveScene().name.ToUpperInvariant(), 38f, ref y, 48f, White, true);
            _tGrid = InfoText(ir, "GRID --", 22f, ref y, 34f, new Color(1f, 1f, 1f, 0.8f), true);
            Divider(ir, ref y);
            _tZoneState = InfoText(ir, "", 17f, ref y, 26f, new Color(1f, 1f, 1f, 0.6f), true);
            _tTimer = InfoText(ir, "--:--", 46f, ref y, 58f, White, true);
            _tDist = InfoText(ir, "", 20f, ref y, 30f, White, true);
            Divider(ir, ref y);

            // legend
            LegendRow(ir, ref y, "YOU", LegendKind.Arrow, White);
            LegendRow(ir, ref y, "SAFE ZONE", LegendKind.Dots, White);
            LegendRow(ir, ref y, "SAFE PATH", LegendKind.Path, Amber);
            LegendRow(ir, ref y, "HOSTILE", LegendKind.Dot, Danger);
            LegendRow(ir, ref y, "WAYPOINT", LegendKind.Diamond, Amber);

            var close = NewText("Close", ir, "CLICK  WAYPOINT     RIGHT CLICK  CLEAR\nWHEEL  ZOOM     DRAG  MOVE     [" + Railbound.UI.PlayerKeys.Label(Railbound.UI.PlayerKeys.Map) + "]  CLOSE", 15f, TextAlignmentOptions.BottomRight, new Color(1f, 1f, 1f, 0.7f), true);
            close.rectTransform.anchorMin = close.rectTransform.anchorMax = new Vector2(1f, 0f);
            close.rectTransform.pivot = new Vector2(1f, 0f);
            close.rectTransform.sizeDelta = new Vector2(360f, 44f);
            close.rectTransform.anchoredPosition = new Vector2(-18f, 14f);

            // north label on the frame
            var n = NewText("N", frame.rectTransform, "N", 18f, TextAlignmentOptions.Center, White, true);
            n.rectTransform.sizeDelta = new Vector2(26f, 26f);
            n.rectTransform.anchoredPosition = new Vector2(-mapPx * 0.5f - pad * 0.5f, mapPx * 0.5f + pad * 0.5f);

            _overlay.gameObject.SetActive(false);
        }

        private enum LegendKind { Arrow, Dots, DotsSmall, Path, Dot, Diamond }

        private void LegendRow(RectTransform parent, ref float y, string label, LegendKind kind, Color col)
        {
            var row = NewRect("Legend " + label, parent);
            row.anchorMin = row.anchorMax = new Vector2(0f, 1f);
            row.pivot = new Vector2(0f, 1f);
            row.sizeDelta = new Vector2(360f, 26f);
            row.anchoredPosition = new Vector2(20f, y);

            switch (kind)
            {
                case LegendKind.Arrow:
                    Icon(row, new Vector2(30f, -13f), GetArrow(), col, 18f);
                    break;
                case LegendKind.Dot:
                    Icon(row, new Vector2(30f, -13f), GetDot(), col, 10f);
                    break;
                case LegendKind.Diamond:
                    Icon(row, new Vector2(30f, -13f), GetDiamond(), col, 14f);
                    break;
                case LegendKind.Dots:
                case LegendKind.DotsSmall:
                    for (int i = 0; i < 4; i++) Icon(row, new Vector2(10f + i * 14f, -13f), GetDot(), col, kind == LegendKind.Dots ? 7f : 5f);
                    break;
                case LegendKind.Path:
                    for (int i = 0; i < 4; i++) Icon(row, new Vector2(10f + i * 14f, -13f), GetDot(), col, 6f);
                    break;
            }

            var t = NewText("Label", row, label, 17f, TextAlignmentOptions.MidlineLeft, new Color(1f, 1f, 1f, 0.9f), true);
            t.rectTransform.anchorMin = t.rectTransform.anchorMax = new Vector2(0f, 0.5f);
            t.rectTransform.pivot = new Vector2(0f, 0.5f);
            t.rectTransform.sizeDelta = new Vector2(280f, 26f);
            t.rectTransform.anchoredPosition = new Vector2(76f, 0f);
            y -= 30f;
        }

        private static void Icon(RectTransform row, Vector2 pos, Sprite sp, Color col, float size)
        {
            var img = NewImage("Icon", row, sp, col);
            img.rectTransform.anchorMin = img.rectTransform.anchorMax = new Vector2(0f, 1f);
            img.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            img.rectTransform.anchoredPosition = pos;
            img.rectTransform.sizeDelta = new Vector2(size, size);
        }

        private static TextMeshProUGUI InfoText(RectTransform parent, string text, float size, ref float y, float h, Color col, bool bold)
        {
            var t = NewText("Text", parent, text, size, TextAlignmentOptions.MidlineLeft, col, bold);
            t.rectTransform.anchorMin = t.rectTransform.anchorMax = new Vector2(0f, 1f);
            t.rectTransform.pivot = new Vector2(0f, 1f);
            t.rectTransform.sizeDelta = new Vector2(360f, h);
            t.rectTransform.anchoredPosition = new Vector2(20f, y);
            y -= h + 2f;
            return t;
        }

        private static void Divider(RectTransform parent, ref float y)
        {
            y -= 8f;
            var d = NewImage("Divider", parent, null, new Color(1f, 1f, 1f, 0.2f));
            d.rectTransform.anchorMin = d.rectTransform.anchorMax = new Vector2(0f, 1f);
            d.rectTransform.pivot = new Vector2(0f, 1f);
            d.rectTransform.sizeDelta = new Vector2(360f, 1.5f);
            d.rectTransform.anchoredPosition = new Vector2(20f, y);
            y -= 14f;
        }

        // ------------------------------------------------------------------------------------------------ shared view builder
        private void BuildView(MapView v, RectTransform parent, string name, Vector2 size, bool centered)
        {
            v.viewport = NewRect(name, parent);
            v.viewport.sizeDelta = size;
            v.viewport.gameObject.AddComponent<RectMask2D>();

            float worldPx = _mapSize * v.ppm;
            v.world = NewRect("World", v.viewport);
            v.world.sizeDelta = new Vector2(worldPx, worldPx);

            v.image = new GameObject("Map", typeof(RectTransform)).AddComponent<RawImage>();
            v.image.gameObject.layer = v.world.gameObject.layer;
            v.image.rectTransform.SetParent(v.world, false);
            Stretch(v.image.rectTransform, 0f);
            v.image.texture = _mapRT;
            v.image.color = Color.white;
            v.image.raycastTarget = false;
        }

        // ------------------------------------------------------------------------------------------------ public API
        public void ToggleFullMap() { SetFullMap(!_wantOpen); }

        public void SetFullMap(bool open)
        {
            if (open == _wantOpen) { if (open && _overlay != null) _overlay.gameObject.SetActive(true); return; }
            _wantOpen = open;
            if (open && _overlay != null) _overlay.gameObject.SetActive(true);
            var pc = Railbound.Gameplay.LocalPlayer.Controller;
            if (open)
            {
                _cursorBefore = Cursor.lockState; _cursorVisibleBefore = Cursor.visible;
                _inputBefore = pc == null || pc.UseDefaultControllerInput;
                Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
                if (pc != null) pc.UseDefaultControllerInput = false;
                _cursorTaken = true;
                _zoom = 1f; _pan = Vector2.zero;
            }
            else if (_cursorTaken)
            {
                _cursorTaken = false;
                Cursor.lockState = _cursorBefore; Cursor.visible = _cursorVisibleBefore;
                if (pc != null) pc.UseDefaultControllerInput = _inputBefore;
                _dragging = _pressed = false;
            }
        }

        /// <summary>
        /// Reveals an enemy on both maps with a pulsing red marker for <paramref name="duration"/> seconds,
        /// then it fades back into fog of war.
        /// </summary>
        public void PingEnemy(Transform enemy, float duration = 12f)
        {
            if (enemy == null || _mini == null) return;
            if (!_pings.TryGetValue(enemy, out var p))
            {
                p = new PingData { Target = enemy };
                p.MiniIcon = NewImage("Ping", _mini.world, GetDot(), Danger);
                p.FullIcon = NewImage("Ping", _full.world, GetDot(), Danger);
                _pings[enemy] = p;
            }
            p.End = Mathf.Max(p.End, Time.time + duration);
            p.MiniIcon.gameObject.SetActive(true);
            p.FullIcon.gameObject.SetActive(true);
        }

        // ------------------------------------------------------------------------------------------------ update
        private void Update()
        {
            if (_mini == null) return;
            Resolve();

            HandleInput();

            if (JUPauseGame.IsPaused && _wantOpen) SetFullMap(false);

            // open / close animation (unscaled so it also works with a frozen timeScale)
            _openT = Mathf.MoveTowards(_openT, _wantOpen ? 1f : 0f, Time.unscaledDeltaTime * 6.5f);
            float ease = 1f - (1f - _openT) * (1f - _openT);
            if (_overlay != null)
            {
                _overlayGroup.alpha = ease;
                _overlayContent.localScale = Vector3.one * Mathf.Lerp(0.95f, 1f, ease);
                if (_openT <= 0f && _overlay.gameObject.activeSelf) _overlay.gameObject.SetActive(false);
            }
            _miniGroup.alpha = DeathScreenUI.IsShowing ? 0f : 1f - ease;   // the elimination screen owns the view

            bool ringsDue = Time.unscaledTime >= _nextRingUpdate;
            if (ringsDue) _nextRingUpdate = Time.unscaledTime + 0.15f;

            UpdateZoneData(out bool hasZone, out Vector3 zc, out float zr, out Vector3 tc, out float tr, out bool outside);

            Vector3 pp = _player != null ? _player.position : Vector3.zero;
            float yaw = ViewYaw();

            // ---- minimap ----
            if (_miniGroup.alpha > 0.01f)
            {
                PositionMini(pp, yaw);
                if (ringsDue) UpdateRings(_mini, hasZone, zc, zr, tc, tr);
                UpdatePath(_mini, hasZone, pp, tc, tr, outside);
                UpdateNorth(yaw);
                if (_miniGrid != null && ringsDue) _miniGrid.text = _player != null ? GridRef(pp) : "";
            }

            // ---- full map ----
            if (_openT > 0f)
            {
                PositionFull(pp, yaw);
                if (ringsDue) UpdateRings(_full, hasZone, zc, zr, tc, tr);
                UpdatePath(_full, hasZone, pp, tc, tr, outside);
                if (ringsDue) _full.playerArrow.SetAsLastSibling();   // keep the player arrow above the dots
                if (Time.unscaledTime >= _nextTextUpdate)
                {
                    _nextTextUpdate = Time.unscaledTime + 0.25f;
                    UpdateInfo(hasZone, pp, zc, zr, tc, tr, outside);
                }
            }

            UpdatePings();
            UpdateWaypoint(pp);
            UpdateMarkers();
        }

        // ---------------- waypoint
        private void UpdateWaypoint(Vector3 pp)
        {
            if (_wpMini == null)
            {
                _wpMini = NewImage("Waypoint", _mini.world, GetDiamond(), Amber);
                _wpMini.rectTransform.sizeDelta = new Vector2(14f, 14f);
                _wpFull = NewImage("Waypoint", _full.world, GetDiamond(), Amber);
                _wpFull.rectTransform.sizeDelta = new Vector2(20f, 20f);
                BuildWaypointMarker();
            }
            if (_waypoint.HasValue && _player != null && Vector2.Distance(new Vector2(pp.x, pp.z), new Vector2(_waypoint.Value.x, _waypoint.Value.z)) < ArriveMetres)
                _waypoint = null;   // arrived
            bool on = _waypoint.HasValue;
            _wpMini.gameObject.SetActive(on);
            _wpFull.gameObject.SetActive(on);
            _wpScreenGroup.alpha = Mathf.MoveTowards(_wpScreenGroup.alpha, on && !_wantOpen ? 1f : 0f, Time.unscaledDeltaTime * 6f);
            if (!on) return;
            Vector3 w = _waypoint.Value;
            _wpMini.rectTransform.anchoredPosition = ToMap(w, _mini.ppm);
            _wpMini.rectTransform.localRotation = Quaternion.Inverse(_mini.world.localRotation);
            _wpFull.rectTransform.anchoredPosition = ToMap(w, _full.ppm);
            _wpFull.rectTransform.SetAsLastSibling();

            // on screen: above the spot, held to the screen edge when it is off screen or behind
            var cam = _cam != null ? _cam : Camera.main;
            if (cam == null) return;
            Vector3 sp = cam.WorldToScreenPoint(w + Vector3.up * 2.5f);
            bool behind = sp.z < 0f;
            Vector2 s = new Vector2(sp.x, sp.y);
            if (behind) s = new Vector2(Screen.width, Screen.height) - s;
            float m = 40f;
            Vector2 centre = new Vector2(Screen.width, Screen.height) * 0.5f;
            if (behind || s.x < m || s.x > Screen.width - m || s.y < m || s.y > Screen.height - m)
            {
                Vector2 d = s - centre;
                if (behind && d.sqrMagnitude < 1f) d = Vector2.down;
                float k = Mathf.Min((Screen.width * 0.5f - m) / Mathf.Max(0.01f, Mathf.Abs(d.x)), (Screen.height * 0.5f - m) / Mathf.Max(0.01f, Mathf.Abs(d.y)));
                s = centre + d * Mathf.Min(1f, k);
            }
            var canvas = _wpScreen.GetComponentInParent<Canvas>();
            float scale = canvas != null ? canvas.scaleFactor : 1f;
            _wpScreen.anchoredPosition = s / Mathf.Max(0.01f, scale);
            int metres = _player != null ? Mathf.RoundToInt(Vector3.Distance(pp, w)) : 0;
            _wpDistance.text = metres + " M";
        }

        private void BuildWaypointMarker()
        {
            var go = new GameObject("[HUD] Waypoint", typeof(Canvas), typeof(CanvasScaler));   // its own top-level canvas
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 39;
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            _wpScreen = NewRect("Marker", go.transform);
            _wpScreen.anchorMin = _wpScreen.anchorMax = Vector2.zero;
            _wpScreenGroup = _wpScreen.gameObject.AddComponent<CanvasGroup>();
            _wpScreenGroup.alpha = 0f; _wpScreenGroup.blocksRaycasts = false;
            var icon = NewImage("Icon", _wpScreen, GetDiamond(), Amber);
            icon.rectTransform.sizeDelta = new Vector2(20f, 20f);
            icon.gameObject.AddComponent<Shadow>().effectColor = new Color(0f, 0f, 0f, 0.6f);
            _wpDistance = NewText("Distance", _wpScreen, "", 17f, TextAlignmentOptions.Center, Amber, true);
            _wpDistance.rectTransform.sizeDelta = new Vector2(120f, 22f);
            _wpDistance.rectTransform.anchoredPosition = new Vector2(0f, -22f);
            var shadow = _wpDistance.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.8f); shadow.effectDistance = new Vector2(1.5f, -1.5f);
        }

        private static Sprite _diamond;

        private static Sprite GetDiamond()
        {
            if (_diamond != null) return _diamond;
            const int n = 32;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "MapDiamond" };
            var px = new Color32[n * n];
            float c = (n - 1) * 0.5f, r = n * 0.5f - 1.5f;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float d = Mathf.Abs(x - c) + Mathf.Abs(y - c);
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(r - d + 0.5f) * 255f));
                }
            tex.SetPixels32(px); tex.Apply(true);
            _diamond = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f);
            return _diamond;
        }

        private void HandleInput()
        {
            if (JUPauseGame.IsPaused) return;
            mapKey = Railbound.UI.PlayerKeys.Map;
            if (Railbound.UI.PlayerKeys.Pressed(mapKey)) ToggleFullMap();
            if (_wantOpen) MapMouse();
        }

        // wheel zooms toward the cursor, a drag pans, a click sets the waypoint, a right click clears it; WASD still walks
        private void MapMouse()
        {
            var mouse = UnityEngine.InputSystem.Mouse.current;
            var kb = UnityEngine.InputSystem.Keyboard.current;
            var pc = Railbound.Gameplay.LocalPlayer.Controller;
            if (kb != null && pc != null)
            {
                float x = (kb.dKey.isPressed ? 1f : 0f) - (kb.aKey.isPressed ? 1f : 0f);
                float z = (kb.wKey.isPressed ? 1f : 0f) - (kb.sKey.isPressed ? 1f : 0f);
                pc._Move(x, z, kb.leftShiftKey.isPressed);
            }
            if (mouse == null || _full == null) return;
            Vector2 screen = mouse.position.ReadValue();
            bool overMap = MouseOnMap(screen, out Vector2 mapPoint);

            float wheel = mouse.scroll.ReadValue().y;
            if (overMap && Mathf.Abs(wheel) > 0.01f) SetZoom(_zoom * (wheel > 0f ? 1.25f : 0.8f), mapPoint);

            if (mouse.leftButton.wasPressedThisFrame && overMap) { _pressed = true; _dragging = false; _pressAt = _lastMouse = screen; }
            if (_pressed && mouse.leftButton.isPressed)
            {
                if (!_dragging && (screen - _pressAt).sqrMagnitude > 36f) _dragging = true;
                if (_dragging && _zoom > 1.001f)
                {
                    _pan -= (screen - _lastMouse) / CanvasScale() / _zoom;
                    ClampPan();
                }
                _lastMouse = screen;
            }
            if (_pressed && mouse.leftButton.wasReleasedThisFrame)
            {
                if (!_dragging && overMap)
                {
                    Vector3 world = new Vector3(mapPoint.x / _full.ppm + _mapCenter.x, 0f, mapPoint.y / _full.ppm + _mapCenter.y);
                    if (_waypoint.HasValue && Vector2.Distance(ToMap(_waypoint.Value, _full.ppm), mapPoint) * _zoom < 14f) ClearWaypoint();
                    else SetWaypoint(world);
                }
                _pressed = _dragging = false;
            }
            if (mouse.rightButton.wasPressedThisFrame && overMap) ClearWaypoint();
        }

        private Camera CanvasCamera()
        {
            var c = _full.viewport.GetComponentInParent<Canvas>();
            c = c != null ? c.rootCanvas : null;
            return c == null || c.renderMode == RenderMode.ScreenSpaceOverlay ? null : c.worldCamera;
        }

        private float CanvasScale()
        {
            var c = _full.viewport.GetComponentInParent<Canvas>();
            return c != null ? Mathf.Max(0.01f, c.rootCanvas.scaleFactor) : 1f;
        }

        // the map point (map units at zoom 1, from the map centre) under a screen point
        private bool MouseOnMap(Vector2 screen, out Vector2 mapPoint)
        {
            mapPoint = Vector2.zero;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_full.viewport, screen, CanvasCamera(), out Vector2 local)) return false;
            mapPoint = local / _zoom + _pan;
            Vector2 half = _full.viewport.sizeDelta * 0.5f;
            return Mathf.Abs(local.x) <= half.x && Mathf.Abs(local.y) <= half.y;
        }

        private void ClampPan()
        {
            float limit = _full != null ? _full.viewport.sizeDelta.x * 0.5f * (1f - 1f / _zoom) : 0f;
            _pan = new Vector2(Mathf.Clamp(_pan.x, -limit, limit), Mathf.Clamp(_pan.y, -limit, limit));
        }

        private static float GroundAt(Vector3 world)
        {
            foreach (var t in Terrain.activeTerrains)
            {
                if (t == null || t.terrainData == null) continue;
                Vector3 o = t.transform.position, s = t.terrainData.size;
                if (world.x >= o.x && world.x <= o.x + s.x && world.z >= o.z && world.z <= o.z + s.z) return t.SampleHeight(world) + o.y;
            }
            return Physics.Raycast(new Vector3(world.x, 1000f, world.z), Vector3.down, out var hit, 2000f, ~0, QueryTriggerInteraction.Ignore) ? hit.point.y : world.y;
        }

        private float ViewYaw()
        {
            if (_cam != null) return _cam.transform.eulerAngles.y;
            if (_player != null) return _player.eulerAngles.y;
            return 0f;
        }

        private Vector2 ToMap(Vector3 w, float ppm) => new Vector2((w.x - _mapCenter.x) * ppm, (w.z - _mapCenter.y) * ppm);

        private void PositionMini(Vector3 pp, float yaw)
        {
            _mini.world.localRotation = Quaternion.Euler(0f, 0f, yaw);
            Vector2 local = ToMap(pp, _mini.ppm);
            float a = yaw * Mathf.Deg2Rad, c = Mathf.Cos(a), s = Mathf.Sin(a);
            Vector2 rotated = new Vector2(local.x * c - local.y * s, local.x * s + local.y * c);
            _mini.world.anchoredPosition = -rotated;
            _mini.playerArrow.anchoredPosition = Vector2.zero;
            _mini.playerArrow.localRotation = Quaternion.identity;
        }

        private void PositionFull(Vector3 pp, float yaw)
        {
            _full.world.localRotation = Quaternion.identity;
            _full.world.localScale = new Vector3(_zoom, _zoom, 1f);
            _full.world.anchoredPosition = -_pan * _zoom;
            _full.playerArrow.anchoredPosition = ToMap(pp, _full.ppm);
            _full.playerArrow.localRotation = Quaternion.Euler(0f, 0f, -yaw);
            float keep = 1f / _zoom;   // icons and names stay their size while the map grows
            _full.playerArrow.localScale = new Vector3(keep, keep, 1f);
            if (_wpFull != null) _wpFull.rectTransform.localScale = new Vector3(keep, keep, 1f);
        }

        private void UpdateNorth(float yaw)
        {
            float a = yaw * Mathf.Deg2Rad;
            Vector2 dir = new Vector2(-Mathf.Sin(a), Mathf.Cos(a));          // where north points on the minimap
            float hw = miniSize.x * 0.5f - 14f, hh = miniSize.y * 0.5f - 14f;
            float t = Mathf.Min(Mathf.Abs(dir.x) < 0.0001f ? 9999f : hw / Mathf.Abs(dir.x), Mathf.Abs(dir.y) < 0.0001f ? 9999f : hh / Mathf.Abs(dir.y));
            var r = _miniNorth.rectTransform;
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.5f);
            r.anchoredPosition = dir * t;
        }

        // ------------------------------------------------------------------------------------------------ zone dots / path
        private void UpdateZoneData(out bool hasZone, out Vector3 zc, out float zr, out Vector3 tc, out float tr, out bool outside)
        {
            var zm = BRZoneManager.Instance;
            hasZone = zm != null && zm.PhaseCount > 0;
            zc = tc = Vector3.zero; zr = tr = 0f; outside = false;
            if (!hasZone) return;
            zc = zm.CurrentCenter; zr = zm.CurrentRadius;
            tc = zm.TargetCenter; tr = zm.TargetRadius;
            if (_player != null && !Railbound.Drop.DropRider.IsDropping(_player.gameObject)) outside = !zm.IsPositionInSafeZone(_player.position);
        }

        private void UpdateRings(MapView v, bool hasZone, Vector3 zc, float zr, Vector3 tc, float tr)
        {
            float spacing = v.isFull ? 16f : 15f;
            DrawRing(v, v.zoneDots, hasZone ? zc : Vector3.zero, hasZone ? zr : 0f, spacing, v.isFull ? 6f : 7f, new Color(1f, 1f, 1f, 0.95f));
            // next zone only when it differs from the current one
            bool showNext = hasZone && (Mathf.Abs(tr - zr) > 1f || (tc - zc).sqrMagnitude > 1f);
            DrawRing(v, v.nextDots, showNext ? tc : Vector3.zero, showNext ? tr : 0f, spacing * 0.85f, v.isFull ? 4.5f : 5f, new Color(1f, 1f, 1f, 0.5f));
        }

        private void DrawRing(MapView v, List<Image> pool, Vector3 center, float radius, float spacingPx, float size, Color col)
        {
            int n = radius > 1f ? Mathf.Clamp(Mathf.RoundToInt(2f * Mathf.PI * radius * v.ppm / spacingPx), 12, 320) : 0;
            while (pool.Count < n) pool.Add(NewImage("Dot", v.world, GetDot(), col));
            Vector2 c = ToMap(center, v.ppm);
            float rp = radius * v.ppm;
            for (int i = 0; i < pool.Count; i++)
            {
                var d = pool[i];
                if (i >= n) { if (d.gameObject.activeSelf) d.gameObject.SetActive(false); continue; }
                if (!d.gameObject.activeSelf) d.gameObject.SetActive(true);
                float a = (i / (float)n) * Mathf.PI * 2f;
                d.rectTransform.anchoredPosition = c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * rp;
                d.rectTransform.sizeDelta = new Vector2(size, size);
                d.color = col;
            }
        }

        /// <summary>Marching dotted route from the player toward the safe zone (only while the player is not safe).</summary>
        private void UpdatePath(MapView v, bool hasZone, Vector3 pp, Vector3 tc, float tr, bool outsideCurrent)
        {
            const float spacingM = 20f;
            int count = 0;
            Vector2 p2 = new Vector2(pp.x, pp.z), t2 = new Vector2(tc.x, tc.z);
            float dist = Vector2.Distance(p2, t2);
            bool needPath = hasZone && _player != null && (outsideCurrent || dist > tr);
            if (needPath)
            {
                float len = Mathf.Max(0f, dist - tr * 0.85f);       // stop just inside the next safe circle
                Vector2 dir = dist > 0.01f ? (t2 - p2) / dist : Vector2.up;
                float offset = (Time.unscaledTime * 16f) % spacingM;
                Color col = outsideCurrent ? Danger : Amber;
                float size = v.isFull ? 6f : 6.5f;
                count = Mathf.Min(90, Mathf.CeilToInt(len / spacingM));
                for (int i = 0; i < count; i++)
                {
                    float along = offset + i * spacingM;
                    if (along > len) { count = i; break; }
                    while (v.pathDots.Count <= i) v.pathDots.Add(NewImage("Path", v.world, GetDot(), col));
                    var d = v.pathDots[i];
                    if (!d.gameObject.activeSelf) d.gameObject.SetActive(true);
                    Vector2 w = p2 + dir * along;
                    d.rectTransform.anchoredPosition = new Vector2((w.x - _mapCenter.x) * v.ppm, (w.y - _mapCenter.y) * v.ppm);
                    d.rectTransform.sizeDelta = new Vector2(size, size);
                    d.color = col;
                }
            }
            for (int i = count; i < v.pathDots.Count; i++)
                if (v.pathDots[i].gameObject.activeSelf) v.pathDots[i].gameObject.SetActive(false);
        }

        // ------------------------------------------------------------------------------------------------ pings
        private readonly List<Transform> _scratch = new List<Transform>();

        private void UpdatePings()
        {
            if (_pings.Count == 0) return;
            float time = Time.time;
            _scratch.Clear();
            foreach (var kv in _pings)
            {
                var p = kv.Value;
                float remaining = p.End - time;
                if (p.Target == null || remaining <= 0f)
                {
                    if (p.MiniIcon != null) Destroy(p.MiniIcon.gameObject);
                    if (p.FullIcon != null) Destroy(p.FullIcon.gameObject);
                    _scratch.Add(kv.Key);
                    continue;
                }
                var h = p.Target.GetComponent<JUHealth>();
                if (h != null && h.IsDead) { p.End = 0f; continue; }

                float pulse = 1f + 0.28f * Mathf.Sin(time * 9f);
                float alpha = remaining < 1.5f ? remaining / 1.5f : 1f;
                var col = new Color(Danger.r, Danger.g, Danger.b, alpha);

                p.MiniIcon.rectTransform.anchoredPosition = ToMap(p.Target.position, _mini.ppm);
                p.MiniIcon.rectTransform.sizeDelta = Vector2.one * (11f * pulse);
                p.MiniIcon.color = col;
                p.FullIcon.rectTransform.anchoredPosition = ToMap(p.Target.position, _full.ppm);
                p.FullIcon.rectTransform.sizeDelta = Vector2.one * (13f * pulse);
                p.FullIcon.color = col;
            }
            foreach (var k in _scratch) _pings.Remove(k);
        }

        // ------------------------------------------------------------------------------------------------ info panel
        private string GridRef(Vector3 w)
        {
            int cells = Mathf.Max(1, Mathf.RoundToInt(_mapSize / 200f));
            int col = Mathf.Clamp(Mathf.FloorToInt((w.x - _mapOrigin.x) / 200f), 0, cells - 1);
            int row = Mathf.Clamp(Mathf.FloorToInt((_mapOrigin.y + _mapSize - w.z) / 200f), 0, cells - 1);
            return ((char)('A' + col)).ToString() + (row + 1);
        }

        private void UpdateInfo(bool hasZone, Vector3 pp, Vector3 zc, float zr, Vector3 tc, float tr, bool outside)
        {
            _tGrid.text = _player != null ? "GRID  " + GridRef(pp) : "GRID  --";

            var zm = BRZoneManager.Instance;
            if (!hasZone || zm == null)
            {
                _tZoneState.text = "";
                _tTimer.text = "--:--";
                _tDist.text = "";
                return;
            }

            _tZoneState.text = zm.IsShrinking ? "ZONE CLOSING" : "NEXT ZONE IN";
            int secs = Mathf.Max(0, Mathf.CeilToInt(zm.TimeRemaining));
            _tTimer.text = $"{secs / 60:00}:{secs % 60:00}";

            if (_player != null)
            {
                _tDist.text = outside ? "OUTSIDE ZONE" : "INSIDE ZONE";
                _tDist.color = outside ? Danger : White;
            }
        }

        // ------------------------------------------------------------------------------------------------ ui helpers
        private static RectTransform NewRect(string name, Transform parent)
        {
            var rt = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.gameObject.layer = parent.gameObject.layer;     // UI layer, so camera-space canvases render it too
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            return rt;
        }

        private static Image NewImage(string name, Transform parent, Sprite sprite, Color color)
        {
            var rt = NewRect(name, parent);
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = sprite; img.color = color; img.raycastTarget = false;
            return img;
        }

        private static TextMeshProUGUI NewText(string name, Transform parent, string text, float size, TextAlignmentOptions align, Color col, bool bold)
        {
            var rt = NewRect(name, parent);
            var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            if (t.font == null) t.font = TMP_Settings.defaultFontAsset;   // an outline needs the font's material
            t.text = text; t.fontSize = size; t.alignment = align; t.color = col;
            t.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
            t.enableWordWrapping = false; t.overflowMode = TextOverflowModes.Overflow;
            t.raycastTarget = false;
            return t;
        }

        private static void Stretch(RectTransform rt, float inset)
        {
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(inset, inset); rt.offsetMax = new Vector2(-inset, -inset);
        }

        /// <summary>Thin rectangular outline (four strips) around <paramref name="parent"/>, or around <paramref name="around"/>'s rect.</summary>
        private static void AddBorder(RectTransform parent, float thickness, Color col, RectTransform around = null, float outset = 0f)
        {
            Vector2 size = around != null ? around.rect.size : parent.rect.size;
            if (around != null) size = around.sizeDelta;
            if (size.x < 1f) size = parent.sizeDelta;
            Vector2 center = around != null ? around.anchoredPosition : Vector2.zero;
            float w = size.x + outset * 2f, h = size.y + outset * 2f;
            MakeStrip(parent, "BT", center + new Vector2(0f, h * 0.5f - thickness * 0.5f), new Vector2(w, thickness), col);
            MakeStrip(parent, "BB", center + new Vector2(0f, -h * 0.5f + thickness * 0.5f), new Vector2(w, thickness), col);
            MakeStrip(parent, "BL", center + new Vector2(-w * 0.5f + thickness * 0.5f, 0f), new Vector2(thickness, h), col);
            MakeStrip(parent, "BR", center + new Vector2(w * 0.5f - thickness * 0.5f, 0f), new Vector2(thickness, h), col);
        }

        private static void MakeStrip(RectTransform parent, string name, Vector2 pos, Vector2 size, Color col)
        {
            var img = NewImage(name, parent, null, col);
            img.rectTransform.anchoredPosition = pos;
            img.rectTransform.sizeDelta = size;
        }

        // ------------------------------------------------------------------------------------------------ procedural sprites
        private static Sprite GetDot()
        {
            if (_dot != null) return _dot;
            const int n = 32;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "MapDot" };
            var px = new Color32[n * n];
            float c = (n - 1) * 0.5f, r = n * 0.5f - 1.5f;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float d = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c));
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(r - d + 0.5f) * 255f));
                }
            tex.SetPixels32(px); tex.Apply(true);
            _dot = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f);
            return _dot;
        }

        private static Sprite GetArrow()
        {
            if (_arrow != null) return _arrow;
            const int n = 64;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "MapArrow" };
            var poly = new Vector2[] { new Vector2(32f, 60f), new Vector2(55f, 6f), new Vector2(32f, 19f), new Vector2(9f, 6f) };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    int hit = 0;
                    for (int sy = 0; sy < 4; sy++)
                        for (int sx = 0; sx < 4; sx++)
                            if (Inside(poly, x + (sx + 0.5f) / 4f, y + (sy + 0.5f) / 4f)) hit++;
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(hit * 255 / 16));
                }
            tex.SetPixels32(px); tex.Apply(true);
            _arrow = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f);
            return _arrow;
        }

        private static bool Inside(Vector2[] poly, float x, float y)
        {
            bool inside = false;
            for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
            {
                if (((poly[i].y > y) != (poly[j].y > y)) &&
                    (x < (poly[j].x - poly[i].x) * (y - poly[i].y) / (poly[j].y - poly[i].y) + poly[i].x))
                    inside = !inside;
            }
            return inside;
        }
    }
}
