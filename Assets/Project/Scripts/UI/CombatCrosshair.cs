using JUTPS;
using JUTPS.WeaponSystem;
using Railbound.Gameplay;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Railbound.UI
{
    /// <summary>
    /// The match crosshair and hit markers, in place of JU's stock ones (hidden, though the stock crosshair keeps running for the
    /// systems that read it).
    ///  * Crosshair: four bars and a dot. The gap is the weapon's real shot error (it grows with each shot and settles, as the
    ///    bullets do) plus movement, and closes when aiming. The sniper shows a dot only and nothing while scoped; the shotgun a
    ///    ring the size of its spread. Red over a living character. Hidden without a gun, in a vehicle, dead or in the inventory.
    ///  * Hit markers: the local player's bullets landing on a character (the stock hit check), a white X for a body hit and a
    ///    larger gold X for the head. The kill is MatchEventHUD's red X, shown when the server confirms it.
    ///  * Reload ring round the crosshair, filling with the reload animation up to the moment the magazine goes in.
    /// </summary>
    public sealed class CombatCrosshair : MonoBehaviour
    {
        private static readonly Color White = new Color(1f, 1f, 1f, 0.92f);
        private static readonly Color Enemy = new Color(1f, 0.28f, 0.22f, 0.95f);
        private static readonly Color Head = new Color(1f, 0.8f, 0.25f, 1f);
        private static readonly Color Shadow = new Color(0f, 0f, 0f, 0.55f);

        private const float BarLength = 9f, BarWidth = 2f, MinGap = 5f, MaxGap = 70f;
        private const float SpreadPixels = 300f;   // per unit of the weapon's shot error
        private const float MoveGap = 9f, RunGap = 16f, AimScale = 0.5f;
        private const float MarkerSeconds = 0.26f;

        public static CombatCrosshair Instance { get; private set; }
        /// <summary>Test aid: the gap now (px at 1080p), whether it shows, and hit markers shown (body, head).</summary>
        public static float GapNow => Instance != null ? Instance.gap : 0f;
        public static bool Shown => Instance != null && Instance.group != null && Instance.group.alpha > 0.5f;
        public static string StyleNow => Instance != null ? Instance.style.ToString() : "-";
        public static int BodyMarkers { get; private set; }
        public static int HeadMarkers { get; private set; }
        /// <summary>Test aid: hit markers on armor, and armor breaks shown.</summary>
        public static int ArmorMarkers { get; private set; }
        public static int ArmorBreaks { get; private set; }
        /// <summary>Test aid: the reload ring's fill (0..1) and whether it shows.</summary>
        public static float ReloadNow => Instance != null && Instance.reloadImage != null ? Instance.reloadImage.fillAmount : 0f;
        public static bool ReloadShown => Instance != null && Instance.reloadGroup != null && Instance.reloadGroup.alpha > 0.5f;

        private enum Style { Bars, Dot, Ring }

        private CanvasGroup group;
        private RectTransform root, ring;
        private readonly RectTransform[] bars = new RectTransform[4];
        private readonly Image[] barImages = new Image[4];
        private Image dot, ringImage, reloadImage, reloadTrack;
        private CanvasGroup reloadGroup;
        private float reloadStart = -1f, reloadShown;
        private RectTransform marker;
        private readonly Image[] markerArms = new Image[4];
        private CanvasGroup markerGroup;
        private float gap = MinGap, markerBorn = -9f;
        private bool markerHead, markerArmor, markerBreak;
        private Style style;
        private Vector3 lastPos;
        private static Sprite pixel, ringSprite, thickRing;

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
            if (FindFirstObjectByType<BR.BRMatchSetup>() == null && BR.BRMatchCoordinator.Instance == null) return;   // the match only
            var go = new GameObject("[HUD] Combat Crosshair");
            go.AddComponent<CombatCrosshair>();
        }

        /// <summary>The stock hit check reported a hit by the local player on something with this tag.</summary>
        public static void ReportHit(string tag, float damage, Vector3 at = default)
        {
            if (Instance == null || !IsCharacterTag(tag)) return;
            bool head = JUHealth.LastHitAnyWasHead && Time.time - JUHealth.LastHitAnyTime < 0.1f;
            Instance.ShowMarker(head);
            // the target still wears armor: the marker is armor blue (a headshot stays gold)
            var victim = Railbound.Gameplay.BodyArmor.LastVictimOfLocalPlayer;
            if (!head && victim != null && victim.Armor > 0f) { Instance.markerArmor = true; ArmorMarkers++; }
            if (CrosshairSettings.DamageNumbers && damage > 0f && at != Vector3.zero) Instance.ShowNumber(damage, at, head);
        }

        /// <summary>The local player broke somebody's armor: a large blue marker and the crack of the plate.</summary>
        public static void ShowArmorBreak()
        {
            if (Instance == null) return;
            Instance.markerBorn = Time.unscaledTime;
            Instance.markerHead = Instance.markerArmor = false;
            Instance.markerBreak = true;
            ArmorBreaks++;
            Railbound.Audio.GameSfx.Play2D("metal_hit_1", 0.7f);
        }

        // ------------------------------------------------------------------ damage numbers
        private sealed class Number { public TMPro.TextMeshProUGUI text; public Vector3 at; public float born = -9f; }
        private readonly Number[] numbers = new Number[8];
        private int nextNumber;
        private RectTransform canvasRect;
        private const float NumberSeconds = 0.85f;

        /// <summary>Test aid: damage numbers shown since start.</summary>
        public static int NumbersShown { get; private set; }

        private void ShowNumber(float damage, Vector3 at, bool head)
        {
            var n = numbers[nextNumber];
            nextNumber = (nextNumber + 1) % numbers.Length;
            n.at = at + Random.insideUnitSphere * 0.15f;
            n.born = Time.unscaledTime;
            n.text.text = Mathf.CeilToInt(damage).ToString();
            n.text.color = head ? Head : Color.white;
            n.text.fontSize = head ? 30f : 24f;
            NumbersShown++;
        }

        private void UpdateNumbers()
        {
            var cam = Camera.main;
            foreach (var n in numbers)
            {
                float age = (Time.unscaledTime - n.born) / NumberSeconds;
                bool live = age >= 0f && age < 1f && cam != null;
                Vector3 screen = live ? cam.WorldToScreenPoint(n.at) : Vector3.zero;
                if (live && screen.z <= 0f) live = false;
                n.text.enabled = live;
                if (!live) continue;
                RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, screen, null, out Vector2 local);
                n.text.rectTransform.anchoredPosition = local + new Vector2(0f, 26f + age * 46f);
                var c = n.text.color; c.a = age < 0.6f ? 1f : 1f - (age - 0.6f) / 0.4f; n.text.color = c;
                float pop = Mathf.Lerp(1.3f, 1f, Mathf.Clamp01(age * 6f));
                n.text.rectTransform.localScale = new Vector3(pop, pop, 1f);
            }
        }

        private static bool IsCharacterTag(string tag) => tag == "Skin" || tag == "Enemy" || tag == "Player" || tag == "Bones";

        private void Awake()
        {
            Instance = this;
            Build();
        }

        private void OnDestroy() { if (Instance == this) Instance = null; }

        private void ShowMarker(bool head)
        {
            markerBorn = Time.unscaledTime;
            markerHead = head;
            markerArmor = markerBreak = false;
            if (head) HeadMarkers++; else BodyMarkers++;
            var stock = JUTPS.FX.HitMarkerEffect.instance;
            if (stock != null)
            {
                var clip = head && stock.CriticalDamageAudioClip != null ? stock.CriticalDamageAudioClip : stock.HitAudioClip;
                var source = stock.GetComponent<AudioSource>();
                if (clip != null && source != null) source.PlayOneShot(clip);
            }
        }

        private void LateUpdate()
        {
            HideStock();
            var pc = LocalPlayer.Controller;
            var weapon = pc != null ? (pc.WeaponInUseLeftHand != null ? pc.WeaponInUseLeftHand : pc.WeaponInUseRightHand) : null;
            var health = pc != null ? pc.GetComponent<JUHealth>() : null;
            bool inventory = InventoryScreen.Instance != null && InventoryScreen.Instance.IsOpen;
            style = weapon == null ? Style.Bars : weapon.ItemName == "M82" ? Style.Dot : weapon.ItemName == "Benelli M4" ? Style.Ring : Style.Bars;
            bool scoped = style == Style.Dot && pc != null && pc.IsAiming;
            bool show = weapon != null && !pc.IsDriving && (health == null || !health.IsDead) && !inventory && !scoped && !JUPauseGame.IsPaused;
            group.alpha = Mathf.MoveTowards(group.alpha, show ? 1f : 0f, Time.unscaledDeltaTime * 10f);

            if (pc != null)
            {
                float dt = Mathf.Max(0.0001f, Time.deltaTime);
                Vector3 step = pc.transform.position - lastPos;
                lastPos = pc.transform.position;
                float speed = new Vector2(step.x, step.z).magnitude / dt;
                float move = speed > 5.5f ? RunGap : speed > 0.6f ? MoveGap * Mathf.Clamp01(speed / 3f) : 0f;
                float target = MinGap + (weapon != null ? weapon.ShotErrorProbability * SpreadPixels : 0f) + move + (pc.IsGrounded ? 0f : RunGap);
                if (pc.IsAiming) target *= AimScale;
                gap = Mathf.Lerp(gap, Mathf.Clamp(target, MinGap * AimScale, MaxGap), 1f - Mathf.Exp(-14f * Time.unscaledDeltaTime));
            }

            Color own = CrosshairSettings.Color; own.a = CrosshairSettings.Opacity;
            Color c = OnEnemy(pc) ? new Color(Enemy.r, Enemy.g, Enemy.b, own.a) : own;
            float scale = CrosshairSettings.Size;
            root.localScale = new Vector3(scale, scale, 1f);
            for (int i = 0; i < 4; i++)
            {
                bars[i].gameObject.SetActive(style == Style.Bars);
                barImages[i].color = c;
            }
            bars[0].anchoredPosition = new Vector2(0f, gap + BarLength * 0.5f);
            bars[1].anchoredPosition = new Vector2(0f, -gap - BarLength * 0.5f);
            bars[2].anchoredPosition = new Vector2(-gap - BarLength * 0.5f, 0f);
            bars[3].anchoredPosition = new Vector2(gap + BarLength * 0.5f, 0f);
            dot.color = c;
            dot.enabled = style == Style.Dot || CrosshairSettings.Dot;
            float dotSize = style == Style.Dot ? 4f : 2f;   // the sniper's only mark: big enough to find against the sky
            dot.rectTransform.sizeDelta = new Vector2(dotSize, dotSize);
            ring.gameObject.SetActive(style == Style.Ring);
            float ringSize = Mathf.Max(24f, gap * 2f + 18f);
            ring.sizeDelta = new Vector2(ringSize, ringSize);
            ringImage.color = c;

            UpdateReload(pc, show);
            UpdateNumbers();

            // the hit marker: snaps in a little large, settles, fades
            float age = (Time.unscaledTime - markerBorn) / MarkerSeconds;
            if (age >= 0f && age < 1f)
            {
                float size = (markerHead || markerBreak ? 1.35f : 1f) * Mathf.Lerp(markerBreak ? 1.8f : 1.35f, 1f, Mathf.Clamp01(age * 4f));
                marker.localScale = new Vector3(size, size, 1f);
                markerGroup.alpha = age < 0.55f ? 1f : 1f - (age - 0.55f) / 0.45f;
                Color markColor = markerHead ? Head : markerArmor || markerBreak ? Railbound.Gameplay.ArmorPlatePickup.Accent : Color.white;
                foreach (var arm in markerArms) arm.color = markColor;
            }
            else markerGroup.alpha = 0f;
        }

        private const float ReloadGuessSeconds = 2f;   // until the animation is found

        // the reload ring fills as the reload animation reaches the moment the magazine goes in (its animation event)
        private void UpdateReload(JUCharacterController pc, bool crosshairShown)
        {
            bool reloading = pc != null && pc.IsReloading && crosshairShown;
            if (reloading && reloadStart < 0f) reloadStart = Time.time;
            if (!reloading) reloadStart = -1f;
            float progress = reloading ? AnimationProgress(pc.GetComponent<Animator>()) : 1f;
            if (reloading && progress < 0f) progress = Mathf.Clamp01((Time.time - reloadStart) / ReloadGuessSeconds);
            // never runs backwards; when the magazine is in, it shows full and fades
            if (reloading) reloadShown = Mathf.Max(reloadShown, progress);
            else if (reloadShown > 0f) { reloadShown = 1f; if (reloadGroup.alpha <= 0.01f) reloadShown = 0f; }
            reloadImage.fillAmount = reloadShown;
            reloadGroup.alpha = Mathf.MoveTowards(reloadGroup.alpha, reloading ? 1f : 0f, Time.unscaledDeltaTime * (reloading ? 8f : 4f));
            float size = Mathf.Max(44f, gap * 2f + 30f);
            reloadImage.rectTransform.sizeDelta = reloadTrack.rectTransform.sizeDelta = new Vector2(size, size);
        }

        private static float AnimationProgress(Animator anim)
        {
            if (anim == null) return -1f;
            for (int layer = 0; layer < anim.layerCount; layer++)
            {
                foreach (var info in anim.GetCurrentAnimatorClipInfo(layer))
                {
                    var clip = info.clip;
                    if (clip == null || clip.name.IndexOf("reload", System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                    float end = 1f;
                    foreach (var e in clip.events)
                        if (e.functionName.StartsWith("reload", System.StringComparison.OrdinalIgnoreCase) && clip.length > 0f) { end = Mathf.Clamp(e.time / clip.length, 0.05f, 1f); break; }
                    float t = anim.GetCurrentAnimatorStateInfo(layer).normalizedTime % 1f;
                    return Mathf.Clamp01(t / end);
                }
            }
            return -1f;
        }

        private static bool OnEnemy(JUCharacterController pc)
        {
            var cam = Camera.main;
            if (pc == null || cam == null) return false;
            var ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            if (!Physics.Raycast(ray, out var hit, 350f, ~0, QueryTriggerInteraction.Ignore)) return false;
            var h = hit.collider.GetComponentInParent<JUHealth>();
            return h != null && !h.IsDead && !hit.collider.transform.IsChildOf(pc.transform);
        }

        // the stock crosshair and hit marker images stay off (the components keep running)
        private static void HideStock()
        {
            var stock = JUTPS.UI.Crosshair.Instance;
            if (stock != null)
            {
                if (stock.Crosshairs != null) foreach (var img in stock.Crosshairs) if (img != null) img.enabled = false;
                var centre = stock.GetComponent<Image>();
                if (centre != null) centre.enabled = false;
            }
            var hit = JUTPS.FX.HitMarkerEffect.instance;
            if (hit != null)
            {
                hit.EnableHitEffect = false;
                var img = hit.GetComponent<Image>();
                if (img != null) img.enabled = false;
            }
        }

        // ------------------------------------------------------------------ building
        private void Build()
        {
            var canvasGo = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler));
            canvasGo.transform.SetParent(transform, false);
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 46;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            canvasRect = (RectTransform)canvasGo.transform;
            var font = FindFont("Rajdhani-Bold");
            for (int i = 0; i < numbers.Length; i++)
            {
                var t = new GameObject("Damage" + i, typeof(RectTransform)).AddComponent<TMPro.TextMeshProUGUI>();
                t.transform.SetParent(canvasGo.transform, false);
                if (font != null) t.font = font;
                t.alignment = TMPro.TextAlignmentOptions.Center;
                t.raycastTarget = false;
                t.enabled = false;
                t.outlineWidth = 0.18f; t.outlineColor = new Color32(0, 0, 0, 200);
                t.rectTransform.sizeDelta = new Vector2(120f, 40f);
                numbers[i] = new Number { text = t };
            }

            root = Rect("Crosshair", canvasGo.transform, Vector2.zero);
            group = root.gameObject.AddComponent<CanvasGroup>();
            group.alpha = 0f; group.blocksRaycasts = false; group.interactable = false;
            for (int i = 0; i < 4; i++)
            {
                bool vertical = i < 2;
                bars[i] = Rect("Bar" + i, root, vertical ? new Vector2(BarWidth, BarLength) : new Vector2(BarLength, BarWidth));
                barImages[i] = Img(bars[i], pixel ??= MakePixel(), White);
            }
            dot = Img(Rect("Dot", root, new Vector2(2f, 2f)), pixel, White);
            var outline = dot.gameObject.AddComponent<Outline>();   // a dark rim all round, so the dot reads on any background
            outline.effectColor = Shadow;
            outline.effectDistance = new Vector2(1f, 1f);
            ring = Rect("Ring", root, new Vector2(40f, 40f));
            ringImage = Img(ring, ringSprite ??= MakeRing(), White);

            var reload = Rect("Reload", canvasGo.transform, Vector2.zero);
            reloadGroup = reload.gameObject.AddComponent<CanvasGroup>();
            reloadGroup.alpha = 0f; reloadGroup.blocksRaycasts = false;
            thickRing ??= MakeRing(6f);
            reloadTrack = Img(Rect("Track", reload, new Vector2(44f, 44f)), thickRing, new Color(0f, 0f, 0f, 0.4f));
            reloadImage = Img(Rect("Fill", reload, new Vector2(44f, 44f)), thickRing, White);
            reloadImage.type = Image.Type.Filled;
            reloadImage.fillMethod = Image.FillMethod.Radial360;
            reloadImage.fillOrigin = (int)Image.Origin360.Top;
            reloadImage.fillClockwise = true;

            marker = Rect("HitMarker", canvasGo.transform, Vector2.zero);
            markerGroup = marker.gameObject.AddComponent<CanvasGroup>();
            markerGroup.alpha = 0f; markerGroup.blocksRaycasts = false;
            for (int i = 0; i < 4; i++)
            {
                var arm = Rect("Arm" + i, marker, new Vector2(2f, 9f));
                float a = 45f + 90f * i;
                Vector2 dir = Quaternion.Euler(0f, 0f, a) * Vector2.up;
                arm.anchoredPosition = dir * 9f;
                arm.localRotation = Quaternion.Euler(0f, 0f, a);
                markerArms[i] = Img(arm, pixel, Color.white);
            }
        }

        private static TMPro.TMP_FontAsset FindFont(string name)
        {
            foreach (var f in Resources.FindObjectsOfTypeAll<TMPro.TMP_FontAsset>()) if (f != null && f.name.Contains(name)) return f;
            return TMPro.TMP_Settings.defaultFontAsset;
        }

        private static RectTransform Rect(string name, Transform parent, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = size;
            return rt;
        }

        // a white mark with a soft dark edge, readable on bright sky and dark ground alike
        private static Image Img(RectTransform rt, Sprite sprite, Color color)
        {
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = sprite;
            img.color = color;
            img.raycastTarget = false;
            var shadow = rt.gameObject.AddComponent<Shadow>();
            shadow.effectColor = Shadow;
            shadow.effectDistance = new Vector2(1f, -1f);
            return img;
        }

        private static Sprite MakePixel()
        {
            var t = new Texture2D(4, 4) { filterMode = FilterMode.Point };
            var px = new Color[16];
            for (int i = 0; i < 16; i++) px[i] = Color.white;
            t.SetPixels(px); t.Apply();
            return Sprite.Create(t, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 100f);
        }

        private static Sprite MakeRing(float width = 1.6f)
        {
            const int n = 128;
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var px = new Color[n * n];
            float r = n * 0.5f - 2f - width * 0.5f, w = width;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float d = Mathf.Abs(Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(n * 0.5f, n * 0.5f)) - r);
                    px[y * n + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(w - d));
                }
            t.SetPixels(px); t.Apply();
            return Sprite.Create(t, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f);
        }
    }
}
