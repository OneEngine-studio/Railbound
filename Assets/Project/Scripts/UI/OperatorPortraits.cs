using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace Railbound.UI
{
    /// <summary>
    /// Portraits of the operators for the Store cards (docs/aaa-ui-plan.md, phase 5), rendered from their own 3D models in their own
    /// look: no painted art needed. A small studio far below the lobby: the model on a layer of its own (30), three short-range lights
    /// that reach nothing else, a camera that sees only that layer, and a fixed-exposure volume so every portrait comes out the same.
    /// Each model is dressed like the stage dresses it, left a few frames to settle into its idle pose, rendered once into a texture and
    /// removed. <see cref="Get"/> returns the texture at once (dark until its render lands, a few frames later).
    /// </summary>
    public class OperatorPortraits : MonoBehaviour
    {
        private const int Layer = 30;
        private static readonly Vector3 StudioAt = new Vector3(0f, -900f, 0f);
        private static OperatorPortraits runner;
        private static readonly Dictionary<string, RenderTexture> cache = new Dictionary<string, RenderTexture>();
        private readonly Queue<(int index, RenderTexture rt, float aspect)> queue = new Queue<(int, RenderTexture, float)>();
        private Camera cam;
        private bool working;

        /// <summary>Test aid: portraits rendered so far.</summary>
        public static int Rendered { get; private set; }

        /// <summary>The portrait of operator <paramref name="index"/> at this pixel size, or null when there is no lobby stage.</summary>
        public static Texture Get(int index, int width, int height)
        {
            var preview = LobbyCharacterPreviewManager.Instance;
            if (preview == null || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) return null;
            var op = preview.GetOperator(index);
            if (op == null || op.characterPrefab == null) return null;
            if (runner == null) { cache.Clear(); runner = new GameObject("[Lobby] Portrait Studio").AddComponent<OperatorPortraits>(); }
            string key = index + "@" + width + "x" + height;
            if (cache.TryGetValue(key, out var have) && have != null) return have;
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { name = "Portrait " + key, antiAliasing = 4 };
            rt.Create();
            var was = RenderTexture.active; RenderTexture.active = rt; GL.Clear(true, true, new Color(0.03f, 0.035f, 0.045f, 1f)); RenderTexture.active = was;
            cache[key] = rt;
            runner.queue.Enqueue((index, rt, width / (float)height));
            if (!runner.working) runner.StartCoroutine(runner.Work());
            return rt;
        }

        private void Awake()
        {
            transform.position = StudioAt;
            var cgo = new GameObject("Camera") { layer = Layer };
            cgo.transform.SetParent(transform, false);
            cam = cgo.AddComponent<Camera>();
            cam.enabled = false;
            cam.cullingMask = 1 << Layer;
            cam.fieldOfView = 20f; cam.nearClipPlane = 0.05f; cam.farClipPlane = 30f;
            var hd = cgo.AddComponent<HDAdditionalCameraData>();
            hd.clearColorMode = HDAdditionalCameraData.ClearColorMode.Color;
            hd.backgroundColorHDR = new Color(0.03f, 0.035f, 0.045f, 1f);
            hd.volumeLayerMask = 1 << Layer;

            // fixed exposure: the lobby's own (auto) exposure would make every portrait different
            var vgo = new GameObject("Exposure") { layer = Layer };
            vgo.transform.SetParent(transform, false);
            var vol = vgo.AddComponent<Volume>();
            vol.isGlobal = true; vol.priority = 100f;
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            var exposure = profile.Add<Exposure>(true);
            exposure.mode.Override(ExposureMode.Fixed);
            exposure.fixedExposure.Override(7f);
            vol.sharedProfile = profile;

            // key (front left, warm), fill (front right), rim (behind, cool): short range, so they light the studio only
            Light("Key", new Vector3(-1.1f, 1.8f, -1.3f), 7000f, new Color(1f, 0.93f, 0.85f));
            Light("Fill", new Vector3(1.3f, 1.4f, -1.5f), 2200f, new Color(0.85f, 0.9f, 1f));
            Light("Rim", new Vector3(0.7f, 2.0f, 1.3f), 6000f, new Color(0.75f, 0.85f, 1f));
        }

        private void Light(string name, Vector3 local, float lumens, Color color)
        {
            var go = new GameObject(name) { layer = Layer };
            go.transform.SetParent(transform, false);
            go.transform.localPosition = local;
            var hd = go.AddHDLight(HDLightTypeAndShape.Point);
            hd.SetIntensity(lumens, LightUnit.Lumen);
            hd.range = 6f;
            go.GetComponent<Light>().color = color;
        }

        private void OnDestroy() { if (runner == this) runner = null; }

        private IEnumerator Work()
        {
            working = true;
            while (queue.Count > 0)
            {
                var (index, rt, aspect) = queue.Dequeue();
                var preview = LobbyCharacterPreviewManager.Instance;
                var op = preview != null ? preview.GetOperator(index) : null;
                if (op == null || op.characterPrefab == null || rt == null) continue;

                // the model as the stage shows it: facing the camera, in its look, playing its idle
                var model = Instantiate(op.characterPrefab, transform);
                model.transform.localPosition = new Vector3(-0.18f, 0f, -0.05f);
                model.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                LobbyActorRig.Attach(model, false);
                LobbyCharacterPreviewManager.TintOperator(model, index, 1f, false);
                foreach (var t in model.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = Layer;
                for (int f = 0; f < 6; f++) yield return null;   // the idle settles (the bind pose has the arms out)

                Frame(model, aspect);
                cam.targetTexture = rt;
                cam.aspect = aspect;
                cam.Render();
                cam.targetTexture = null;
                Rendered++;
                Destroy(model);
                yield return null;
            }
            working = false;
        }

        // head and shoulders: a wide card shows less of the body than a tall one
        private void Frame(GameObject model, float aspect)
        {
            bool any = false; Bounds b = default;
            foreach (var r in model.GetComponentsInChildren<Renderer>())
            {
                if (r is ParticleSystemRenderer) continue;
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            float h = any ? b.size.y : 1.8f;
            float top = any ? b.max.y : transform.position.y + 1.8f;
            float view = (aspect >= 2.2f ? 0.30f : 0.52f) * h;   // the height the portrait shows
            float centerY = top - view * 0.5f - h * 0.02f;
            float dist = view * 0.5f / Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            Vector3 c = any ? b.center : transform.position;
            cam.transform.position = new Vector3(c.x, centerY, c.z - dist);
            cam.transform.rotation = Quaternion.LookRotation(Vector3.forward);
        }
    }
}
