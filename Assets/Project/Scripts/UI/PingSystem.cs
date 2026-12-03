using System.Collections.Generic;
using JUTPS;
using JUTPS.ItemSystem;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Railbound.UI
{
    /// <summary>
    /// Pings: aim and press the ping key (Z by default, on the Controls page) to mark what is under the crosshair.
    ///  * a character: ENEMY, in red, following it for a few seconds;
    ///  * a weapon or other loot: its name, in yellow;
    ///  * a vehicle: its name;
    ///  * anything else: a spot on the ground.
    /// A ping shows on screen (held to the edge when out of view) with its distance, and on both maps. At most three at a time;
    /// pinging the same thing again removes it. They are this player's own for now: squads are not playable yet, so there is no
    /// one to send them to (a ping is a plain record, ready to be sent once there is).
    /// </summary>
    public sealed class PingSystem : MonoBehaviour
    {
        public enum Kind { Location, Enemy, Loot, Vehicle }

        public sealed class Ping
        {
            public int Id;
            public Kind Kind;
            public string Label;
            public Vector3 Point;          // where, when not following something
            public Transform Follow;       // a character or vehicle it stays on
            public Vector3 FollowOffset;
            public float Born, Life;
            public Vector3 Position => Follow != null ? Follow.position + FollowOffset : Point;
        }

        private const int MaxPings = 3;
        private const float Range = 400f;
        private static readonly Color EnemyColor = new Color(1f, 0.32f, 0.27f, 1f);
        private static readonly Color LootColor = new Color(1f, 0.82f, 0.3f, 1f);
        private static readonly Color PlainColor = new Color(1f, 1f, 1f, 0.95f);

        public static PingSystem Instance { get; private set; }
        public const string KeyPref = "Player_Ping_Key";
        public static KeyCode Key => System.Enum.TryParse(PlayerPrefs.GetString(KeyPref, ""), true, out KeyCode k) ? k : KeyCode.Z;

        public readonly List<Ping> Pings = new List<Ping>();
        private readonly Dictionary<int, (RectTransform root, Image icon, TextMeshProUGUI text, CanvasGroup group)> views = new Dictionary<int, (RectTransform, Image, TextMeshProUGUI, CanvasGroup)>();
        private RectTransform canvasRoot;
        private Canvas canvas;
        private int nextId = 1;
        private static Sprite diamond;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            SceneManager.sceneLoaded -= OnScene;
            SceneManager.sceneLoaded += OnScene;
            OnScene(SceneManager.GetActiveScene(), LoadSceneMode.Single);
        }

        private static void OnScene(Scene scene, LoadSceneMode mode)
        {
            if (Application.isBatchMode || Instance != null) return;
            if (FindFirstObjectByType<BR.BRMatchSetup>() == null && BR.BRMatchCoordinator.Instance == null) return;
            new GameObject("[HUD] Pings").AddComponent<PingSystem>();
        }

        private void Awake()
        {
            Instance = this;
            var go = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler));
            go.transform.SetParent(transform, false);
            canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 38;
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            canvasRoot = (RectTransform)go.transform;
        }

        private void OnDestroy() { if (Instance == this) Instance = null; }

        private void Update()
        {
            var pc = Gameplay.LocalPlayer.Controller;
            bool canPing = pc != null && !JUPauseGame.IsPaused && Cursor.lockState == CursorLockMode.Locked
                           && (InventoryScreen.Instance == null || !InventoryScreen.Instance.IsOpen);
            if (canPing && PlayerKeys.Pressed(Key))
            {
                var cam = Camera.main;
                if (cam != null) PingRay(cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f)));
            }
            Refresh();
        }

        /// <summary>Pings what <paramref name="ray"/> hits first (not the player's own character). Returns the ping, or null.</summary>
        public Ping PingRay(Ray ray)
        {
            var me = Gameplay.LocalPlayer.Controller;
            var hits = Physics.RaycastAll(ray, Range, ~0, QueryTriggerInteraction.Collide);
            System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            foreach (var hit in hits)
            {
                var c = hit.collider;
                if (me != null && c.transform.IsChildOf(me.transform)) continue;
                var health = c.GetComponentInParent<JUHealth>();
                if (health != null)
                {
                    if (health.IsDead) continue;
                    return Add(Kind.Enemy, "ENEMY", health.transform, Vector3.up * 2.1f, hit.point, 6f);
                }
                var item = c.GetComponentInParent<JUItem>();
                if (item != null && item.GetComponentInParent<JUTPS.InventorySystem.JUInventory>() == null)
                    return Add(Kind.Loot, (string.IsNullOrEmpty(item.ItemName) ? "LOOT" : item.ItemName).ToUpperInvariant(), null, Vector3.zero, item.transform.position + Vector3.up * 0.5f, 25f);
                if (c.GetComponentInParent<Gameplay.MedkitPickup>() != null) return Add(Kind.Loot, "MEDKIT", null, Vector3.zero, hit.point + Vector3.up * 0.5f, 25f);
                if (c.GetComponentInParent<Gameplay.ArmorPlatePickup>() != null) return Add(Kind.Loot, "ARMOR PLATE", null, Vector3.zero, hit.point + Vector3.up * 0.5f, 25f);
                if (c.GetComponentInParent<Gameplay.AmmoBoxPickup>() != null) return Add(Kind.Loot, "AMMO", null, Vector3.zero, hit.point + Vector3.up * 0.5f, 25f);
                var vehicle = c.GetComponentInParent<Vehicles.RailboundVehicle>();
                if (vehicle != null) return Add(Kind.Vehicle, vehicle.DisplayName.ToUpperInvariant(), vehicle.transform, Vector3.up * 2.4f, hit.point, 25f);
                if (c.isTrigger) continue;
                return Add(Kind.Location, "", null, Vector3.zero, hit.point, 25f);
            }
            return null;
        }

        private Ping Add(Kind kind, string label, Transform follow, Vector3 offset, Vector3 point, float life)
        {
            // the same thing pinged again: off
            foreach (var p in Pings)
                if ((follow != null && p.Follow == follow) || (follow == null && p.Follow == null && (p.Point - point).sqrMagnitude < 4f))
                {
                    Remove(p);
                    UISfx.Play(UISfx.Kind.Back);
                    return null;
                }
            if (Pings.Count >= MaxPings) Remove(Pings[0]);
            var ping = new Ping { Id = nextId++, Kind = kind, Label = label, Follow = follow, FollowOffset = offset, Point = point, Born = Time.time, Life = life };
            Pings.Add(ping);
            UISfx.Play(UISfx.Kind.Confirm);
            return ping;
        }

        private void Remove(Ping p)
        {
            Pings.Remove(p);
            if (views.TryGetValue(p.Id, out var v)) { Destroy(v.root.gameObject); views.Remove(p.Id); }
            if (Map1MiniMapController.Instance != null) Map1MiniMapController.Instance.RemoveMarker(1000 + p.Id);
        }

        public static Color ColorOf(Kind k) => k == Kind.Enemy ? EnemyColor : k == Kind.Loot ? LootColor : PlainColor;

        private void Refresh()
        {
            var cam = Camera.main;
            var me = Gameplay.LocalPlayer.Controller;
            var map = Map1MiniMapController.Instance;
            for (int i = Pings.Count - 1; i >= 0; i--)
            {
                var p = Pings[i];
                bool gone = Time.time - p.Born > p.Life || (p.Kind != Kind.Location && p.Kind != Kind.Loot && p.Follow == null);
                if (!gone && p.Kind == Kind.Enemy && p.Follow != null)
                {
                    var h = p.Follow.GetComponent<JUHealth>();
                    gone = h != null && h.IsDead;
                }
                if (gone) { Remove(p); continue; }
                if (map != null) map.SetMarker(1000 + p.Id, p.Position, ColorOf(p.Kind));
                if (cam != null) Draw(p, cam, me != null ? me.transform.position : cam.transform.position);
            }
            Unstack();
            // the full map shows them itself: the on-screen markers wait
            bool mapOpen = map != null && map.IsFullMapOpen;
            canvas.enabled = !mapOpen && !DeathScreenUI.IsShowing;
        }

        // two markers at about the same place (most often both held to one screen edge): the later one moves aside
        /// <summary>Test aid: each ping's marker position on the 1920 x 1080 canvas.</summary>
        public string MarkerPositions()
        {
            var parts = new List<string>();
            foreach (var p in Pings) if (views.TryGetValue(p.Id, out var v)) parts.Add($"{p.Kind}@{v.root.anchoredPosition.ToString("F0")}");
            return string.Join(" ", parts) + $" (stack moves {StackMoves}, canvas scale {canvas.scaleFactor:0.00}, screen {Screen.width}x{Screen.height})";
        }

        public int StackMoves { get; private set; }   // test aid

        private void Unstack()
        {
            const float gap = 66f;   // the icon and a two-line label
            var placed = new List<Vector2>();
            int moves = 0;
            foreach (var p in Pings)
            {
                if (!views.TryGetValue(p.Id, out var v)) continue;
                Vector2 at = v.root.anchoredPosition;
                float step = at.y > 540f ? -gap : gap;   // towards the middle of the screen
                for (int guard = 0; guard < 8; guard++)
                {
                    bool clash = false;
                    foreach (var other in placed)
                        if (Mathf.Abs(other.x - at.x) < 200f && Mathf.Abs(other.y - at.y) < gap) { clash = true; break; }
                    if (!clash) break;
                    at.y += step;
                    moves++;
                }
                v.root.anchoredPosition = at;
                placed.Add(at);
            }
            StackMoves = moves;
        }

        private void Draw(Ping p, Camera cam, Vector3 from)
        {
            if (!views.TryGetValue(p.Id, out var v))
            {
                var root = new GameObject("Ping " + p.Id, typeof(RectTransform)).GetComponent<RectTransform>();
                root.SetParent(canvasRoot, false);
                root.anchorMin = root.anchorMax = Vector2.zero;
                var group = root.gameObject.AddComponent<CanvasGroup>();
                group.blocksRaycasts = false;
                var icon = new GameObject("Icon", typeof(RectTransform)).AddComponent<Image>();
                icon.transform.SetParent(root, false);
                icon.sprite = diamond ??= MakeDiamond();
                icon.rectTransform.sizeDelta = new Vector2(18f, 18f);
                icon.raycastTarget = false;
                icon.gameObject.AddComponent<Shadow>().effectColor = new Color(0f, 0f, 0f, 0.7f);
                var text = new GameObject("Text", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
                text.transform.SetParent(root, false);
                if (text.font == null) text.font = TMP_Settings.defaultFontAsset;
                text.fontSize = 16f; text.fontStyle = FontStyles.Bold; text.alignment = TextAlignmentOptions.Center;
                text.rectTransform.sizeDelta = new Vector2(220f, 40f);
                text.rectTransform.anchoredPosition = new Vector2(0f, -28f);
                text.raycastTarget = false;
                text.enableWordWrapping = false;
                var shade = text.gameObject.AddComponent<Shadow>();
                shade.effectColor = new Color(0f, 0f, 0f, 0.85f); shade.effectDistance = new Vector2(1.5f, -1.5f);
                v = (root, icon, text, group);
                views[p.Id] = v;
            }
            Color c = ColorOf(p.Kind);
            v.icon.color = c;
            v.text.color = c;
            int metres = Mathf.RoundToInt(Vector3.Distance(from, p.Position));
            v.text.text = string.IsNullOrEmpty(p.Label) ? metres + " M" : p.Label + "\n<size=85%>" + metres + " M</size>";

            // above the spot; held to the screen edge when off screen or behind
            Vector3 sp = cam.WorldToScreenPoint(p.Position + (p.Follow == null ? Vector3.up * 1.2f : Vector3.zero));
            bool behind = sp.z < 0f;
            Vector2 s = new Vector2(sp.x, sp.y);
            if (behind) s = new Vector2(Screen.width, Screen.height) - s;
            // kept far enough from the sides that the whole name shows (and clear of the side markers of the HUD)
            float mx = 150f * canvas.scaleFactor, my = 60f * canvas.scaleFactor;
            Vector2 centre = new Vector2(Screen.width, Screen.height) * 0.5f;
            if (behind || s.x < mx || s.x > Screen.width - mx || s.y < my || s.y > Screen.height - my)
            {
                Vector2 d = s - centre;
                if (behind && d.sqrMagnitude < 1f) d = Vector2.down;
                float k = Mathf.Min((Screen.width * 0.5f - mx) / Mathf.Max(0.01f, Mathf.Abs(d.x)), (Screen.height * 0.5f - my) / Mathf.Max(0.01f, Mathf.Abs(d.y)));
                s = centre + d * Mathf.Min(1f, k);
            }
            v.root.anchoredPosition = s / Mathf.Max(0.01f, canvas.scaleFactor);
            // a short pop when placed, a fade at the end
            float age = Time.time - p.Born, left = p.Life - age;
            float pop = age < 0.2f ? Mathf.Lerp(1.6f, 1f, age / 0.2f) : 1f;
            v.icon.rectTransform.localScale = new Vector3(pop, pop, 1f);
            v.group.alpha = left < 1f ? Mathf.Clamp01(left) : 1f;
        }

        private static Sprite MakeDiamond()
        {
            const int n = 32;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            float c = (n - 1) * 0.5f, r = n * 0.5f - 1.5f;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float d = Mathf.Abs(x - c) + Mathf.Abs(y - c);
                    float a = Mathf.Clamp01(r - d + 0.5f) - Mathf.Clamp01(r - 4f - d + 0.5f) * 0.55f;   // a ring with a softer middle
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
            tex.SetPixels32(px); tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f);
        }
    }
}
