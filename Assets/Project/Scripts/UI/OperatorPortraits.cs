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
        private readonly List<(HDAdditionalLightData light, float lumens)> lights = new List<(HDAdditionalLightData, float)>();
        private Exposure exposure;
        // brightness found by measuring the first renders (kept for the next ones): light scale and exposure
        private static float lightScale = 1f, exposureEv = 7f;
        private const float TargetBright = 0.55f;   // the bright end of the subject (85th percentile of luminance in the frame's middle)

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
            exposure = profile.Add<Exposure>(true);
            exposure.mode.Override(ExposureMode.Fixed);
            exposure.fixedExposure.Override(exposureEv);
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
            hd.SetIntensity(lumens * lightScale, LightUnit.Lumen);
            hd.range = 6f;
            lights.Add((hd, lumens));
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
                // render, measure how bright the operator came out, correct the lights (and exposure past their limit), again
                for (int pass = 0; pass < 6; pass++)
                {
                    ApplyBrightness();
                    cam.Render();
                    float bright = Measure(rt);
                    float ratio = TargetBright / Mathf.Max(bright, 0.004f);
                    Debug.Log($"[Portraits] operator {index} pass {pass}: brightness {bright:0.000} (light x{lightScale:0.##}, EV {exposureEv:0.#})");
                    if (ratio > 0.85f && ratio < 1.18f) break;
                    float want = lightScale * Mathf.Clamp(ratio, 0.05f, 40f);
                    if (want > 400f) { exposureEv -= Mathf.Log(want / 400f, 2f); want = 400f; }
                    lightScale = Mathf.Max(0.01f, want);
                    yield return null;
                }
                cam.targetTexture = null;
                Rendered++;
                Destroy(model);
                yield return null;
            }
            working = false;
        }

        private void ApplyBrightness()
        {
            foreach (var (light, lumens) in lights) if (light != null) light.SetIntensity(lumens * lightScale, LightUnit.Lumen);
            if (exposure != null) exposure.fixedExposure.Override(exposureEv);
        }

        // the bright end of the middle of the frame (the operator; the corners are background)
        private static float Measure(RenderTexture rt)
        {
            var was = RenderTexture.active;
            RenderTexture.active = rt;
            var area = new Rect(rt.width * 0.3f, rt.height * 0.1f, rt.width * 0.4f, rt.height * 0.8f);
            var tex = new Texture2D(Mathf.Max(1, (int)area.width), Mathf.Max(1, (int)area.height), TextureFormat.RGBA32, false);
            tex.ReadPixels(area, 0, 0);
            tex.Apply(false);
            RenderTexture.active = was;
            var px = tex.GetPixels32();
            Destroy(tex);
            var lum = new float[px.Length];
            for (int i = 0; i < px.Length; i++) lum[i] = (0.2126f * px[i].r + 0.7152f * px[i].g + 0.0722f * px[i].b) / 255f;
            System.Array.Sort(lum);
            return lum.Length > 0 ? lum[(int)(lum.Length * 0.85f)] : 0f;
        }

        // head and shoulders, framed on the head bone (the model's bounds are not reliable); a wide card shows less of the body
        private void Frame(GameObject model, float aspect)
        {
            var anim = model.GetComponentInChildren<Animator>();
            var head = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.Head) : null;
            if (head != null)
            {
                float span = aspect >= 2.2f ? 0.55f : 0.95f;             // metres of the body the portrait shows, top to bottom
                float headTop = head.position.y + 0.14f;
                float cy = headTop + 0.04f - span * 0.5f;
                float d = span * 0.5f / Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
                cam.transform.position = new Vector3(head.position.x, cy, head.position.z - d);
                cam.transform.rotation = Quaternion.LookRotation(Vector3.forward);
                return;
            }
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
