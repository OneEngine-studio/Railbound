using System.Collections.Generic;
using JUTPS.InventorySystem;
using Railbound.BR;
using Railbound.Gameplay;
using UnityEngine;

namespace Railbound.Feel
{
    /// <summary>
    /// A thin beam of light rising from each piece of loot on the ground, so a gun lying in waist high grass can be found. Colour
    /// says what it is, in the HUD's colours: weapons warm white, armor plates blue, medkits green, ammo boxes yellow.
    ///
    /// The beam fades out when the player is right on top of the item (the loot card takes over there) and fades out again with
    /// distance (none past 85 m), and pulses slowly. Additive, unlit, no shadows; one shared mesh, per-beam colour through a
    /// property block. Clients only.
    /// </summary>
    public class LootBeams : MonoBehaviour
    {
        private const float Height = 1.9f, Width = 0.11f, NearFadeFrom = 1.1f, NearFadeTo = 3.5f, FarFadeFrom = 55f, FarFadeTo = 85f;
        private const float Intensity = 0.32f;   // additive and unlit under daylight exposure: 1 is already white

        public static readonly Color WeaponColor = new Color(1f, 0.9f, 0.7f, 1f);
        public static readonly Color MedkitColor = new Color(0.49f, 1f, 0.61f, 1f);
        public static readonly Color AmmoColor = new Color(1f, 0.84f, 0.31f, 1f);

        private static LootBeams instance;
        /// <summary>Test aid: beams in the world, and how many are drawn now.</summary>
        public static int Count => instance != null ? instance.beams.Count : 0;
        public static int Drawn;

        private sealed class Beam
        {
            public GameObject Item;
            public Transform Root;
            public MeshRenderer Shaft, Spot;
            public Vector3 Offset;
            public Color Color;
            public float Phase;
            public bool Seen;
        }

        private readonly Dictionary<GameObject, Beam> beams = new Dictionary<GameObject, Beam>();
        private readonly List<GameObject> drop = new List<GameObject>();
        private Mesh shaftMesh, spotMesh;
        private Material shaftMaterial, spotMaterial;
        private MaterialPropertyBlock block;
        private float nextScan;
        private static readonly int ColorId = Shader.PropertyToID("_UnlitColor");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (Application.isBatchMode || SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return;
            var go = new GameObject("[FX] Loot Beams");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<LootBeams>();
        }

        private void Awake()
        {
            block = new MaterialPropertyBlock();
            shaftMesh = BuildShaft();
            spotMesh = BuildSpot();
        }

        private bool EnsureMaterials()
        {
            if (shaftMaterial != null) return true;
            if (GroundFx.Source == null) return false;
            shaftMaterial = GroundFx.MakeMaterial("Loot Beam (runtime)", true, EdgeTexture());
            spotMaterial = GroundFx.MakeMaterial("Loot Spot (runtime)", true, GroundFx.SoftTexture);
            return shaftMaterial != null;
        }

        // soft at both side edges, even along its length
        private static Texture2D EdgeTexture()
        {
            const int w = 32, h = 4;
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = "Beam Edge (runtime)", wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[w * h];
            for (int x = 0; x < w; x++)
            {
                float u = Mathf.Abs((x + 0.5f) / w * 2f - 1f);
                float a = Mathf.Clamp01(1f - u); a = Mathf.Pow(a, 1.6f);
                for (int y = 0; y < h; y++) px[y * w + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
            t.SetPixels32(px); t.Apply(false, true);
            return t;
        }

        // two crossed vertical quads, 1 x 1 (scaled per beam), bright at the foot fading to nothing at the top
        private static Mesh BuildShaft()
        {
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var c = new List<Color>(); var tri = new List<int>();
            for (int q = 0; q < 2; q++)
            {
                Vector3 side = q == 0 ? Vector3.right : Vector3.forward;
                const int rows = 4;
                int b = v.Count;
                for (int r = 0; r <= rows; r++)
                {
                    float y = (float)r / rows;
                    float a = Mathf.Pow(1f - y, 1.5f) * Mathf.Clamp01(y * 12f + 0.25f);   // soft at the very foot too
                    v.Add(-side * 0.5f + Vector3.up * y); uv.Add(new Vector2(0f, y)); c.Add(new Color(1f, 1f, 1f, a));
                    v.Add(side * 0.5f + Vector3.up * y); uv.Add(new Vector2(1f, y)); c.Add(new Color(1f, 1f, 1f, a));
                }
                for (int r = 0; r < rows; r++)
                {
                    int i = b + r * 2;
                    tri.Add(i); tri.Add(i + 2); tri.Add(i + 1);
                    tri.Add(i + 1); tri.Add(i + 2); tri.Add(i + 3);
                }
            }
            var m = new Mesh { name = "Loot Beam" };
            m.SetVertices(v); m.SetUVs(0, uv); m.SetColors(c); m.SetTriangles(tri, 0);
            m.bounds = new Bounds(Vector3.up * 0.5f, new Vector3(1.2f, 1.2f, 1.2f));
            return m;
        }

        // a flat glow on the ground, 1 x 1
        private static Mesh BuildSpot()
        {
            var m = new Mesh { name = "Loot Spot" };
            m.SetVertices(new List<Vector3> { new Vector3(-0.5f, 0f, -0.5f), new Vector3(0.5f, 0f, -0.5f), new Vector3(-0.5f, 0f, 0.5f), new Vector3(0.5f, 0f, 0.5f) });
            m.SetUVs(0, new List<Vector2> { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) });
            m.SetColors(new List<Color> { Color.white, Color.white, Color.white, Color.white });
            m.SetTriangles(new[] { 0, 2, 1, 1, 2, 3 }, 0);
            return m;
        }

        public static Color ColorOf(GameObject item)
        {
            if (item.GetComponent<ArmorPlatePickup>() != null) return ArmorPlatePickup.Accent;
            if (item.GetComponent<MedkitPickup>() != null) return MedkitColor;
            if (item.GetComponent<AmmoBoxPickup>() != null) return AmmoColor;
            return WeaponColor;
        }

        private static bool OnGround(GameObject item)
        {
            if (item == null || !item.activeInHierarchy) return false;
            if (item.GetComponentInParent<JUInventory>() != null) return false;   // carried
            var plate = item.GetComponent<ArmorPlatePickup>();
            return plate == null || !plate.IsPickedUp;
        }

        private void Scan()
        {
            foreach (var b in beams.Values) b.Seen = false;
            foreach (var item in BRLootSync.AllItems())
            {
                if (!OnGround(item)) continue;
                if (!beams.TryGetValue(item, out var b)) { b = Make(item); beams[item] = b; }
                b.Seen = true;
                b.Offset = Foot(item) - item.transform.position;   // drops roll: measure again
            }
            drop.Clear();
            foreach (var kv in beams) if (!kv.Value.Seen) drop.Add(kv.Key);
            foreach (var k in drop) { var b = beams[k]; if (b.Root != null) Destroy(b.Root.gameObject); beams.Remove(k); }
        }

        // the middle of the item's mesh, at its lowest point
        private static Vector3 Foot(GameObject item)
        {
            bool any = false; Bounds bounds = default;
            foreach (var r in item.GetComponentsInChildren<Renderer>())
            {
                if (r is ParticleSystemRenderer || !r.enabled) continue;
                if (!any) { bounds = r.bounds; any = true; } else bounds.Encapsulate(r.bounds);
            }
            return any ? new Vector3(bounds.center.x, bounds.min.y, bounds.center.z) : item.transform.position;
        }

        private Beam Make(GameObject item)
        {
            var root = new GameObject("Beam " + item.name).transform;
            root.SetParent(transform, false);
            var b = new Beam { Item = item, Root = root, Color = ColorOf(item), Phase = Random.value * 6.28f };
            b.Shaft = Part("Shaft", root, shaftMesh, shaftMaterial);
            b.Spot = Part("Spot", root, spotMesh, spotMaterial);
            b.Spot.transform.localPosition = Vector3.up * 0.03f;
            return b;
        }

        private static MeshRenderer Part(string name, Transform parent, Mesh mesh, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            r.allowOcclusionWhenDynamic = false;
            return r;
        }

        private void LateUpdate()
        {
            if (!EnsureMaterials()) return;
            if (Time.unscaledTime >= nextScan) { nextScan = Time.unscaledTime + 0.75f; Scan(); }
            var cam = Camera.main;
            if (cam == null) return;
            Vector3 eye = cam.transform.position;
            float t = Time.time;
            int drawn = 0;
            foreach (var b in beams.Values)
            {
                if (b.Item == null || !b.Item.activeInHierarchy) { b.Root.gameObject.SetActive(false); continue; }
                Vector3 foot = b.Item.transform.position + b.Offset;
                float d = Vector3.Distance(new Vector3(eye.x, foot.y, eye.z), foot);
                float a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(NearFadeFrom, NearFadeTo, d)) * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(FarFadeFrom, FarFadeTo, d)));
                bool on = a > 0.01f;
                if (b.Root.gameObject.activeSelf != on) b.Root.gameObject.SetActive(on);
                if (!on) continue;
                drawn++;
                b.Root.position = foot;
                b.Root.rotation = Quaternion.Euler(0f, Mathf.Atan2(eye.x - foot.x, eye.z - foot.z) * Mathf.Rad2Deg + 45f, 0f);   // the cross faces the camera
                float wide = Width * (1f + d / 30f);   // stays a few pixels wide far away
                b.Shaft.transform.localScale = new Vector3(wide, Height, wide);
                b.Spot.transform.localScale = Vector3.one * 0.9f;
                float pulse = 0.82f + 0.18f * Mathf.Sin(t * 2.1f + b.Phase);
                Color c = b.Color * (Intensity * a * pulse); c.a = 1f;
                block.SetColor(ColorId, c);
                b.Shaft.SetPropertyBlock(block);
                Color s = b.Color * (Intensity * 0.45f * a * pulse); s.a = 1f;
                block.SetColor(ColorId, s);
                b.Spot.SetPropertyBlock(block);
            }
            Drawn = drawn;
        }
    }
}
