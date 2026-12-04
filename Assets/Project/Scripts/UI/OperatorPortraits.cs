using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Railbound.UI
{
    /// <summary>
    /// Portraits of the operators for the Store cards (docs/aaa-ui-plan.md, phase 5), taken from their own 3D models in their own look
    /// and in the lobby stage's own light: no painted art. While the Store covers the screen, each operator in turn stands on the stage
    /// for a few frames (the stage's own operator steps aside), the stage camera moves in for one head-and-shoulders shot into a
    /// texture, and everything goes back. The stage's lights, volumes and exposure are the ones the lobby already uses, so a portrait
    /// looks like the operator on PLAY. <see cref="Get"/> returns the texture at once (dark until its shot lands).
    /// </summary>
    public class OperatorPortraits : MonoBehaviour
    {
        private static OperatorPortraits runner;
        private static readonly Dictionary<string, RenderTexture> cache = new Dictionary<string, RenderTexture>();
        private readonly Queue<(int index, RenderTexture rt, float aspect)> queue = new Queue<(int, RenderTexture, float)>();
        private bool working;

        /// <summary>Test aid: portraits taken so far.</summary>
        public static int Rendered { get; private set; }

        /// <summary>The portrait of operator <paramref name="index"/> at this pixel size, or null when there is no lobby stage.</summary>
        public static Texture Get(int index, int width, int height)
        {
            var preview = LobbyCharacterPreviewManager.Instance;
            if (preview == null || preview.SpawnAnchor == null || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) return null;
            var op = preview.GetOperator(index);
            if (op == null || op.characterPrefab == null) return null;
            if (runner == null) { cache.Clear(); runner = new GameObject("[Lobby] Portraits").AddComponent<OperatorPortraits>(); }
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

        private void OnDestroy() { if (runner == this) runner = null; }

        private IEnumerator Work()
        {
            working = true;
            while (queue.Count > 0)
            {
                var (index, rt, aspect) = queue.Dequeue();
                var preview = LobbyCharacterPreviewManager.Instance;
                var op = preview != null ? preview.GetOperator(index) : null;
                var cam = Camera.main;
                if (op == null || op.characterPrefab == null || rt == null || cam == null || preview.SpawnAnchor == null) continue;

                // the stage's operator steps aside; this one stands where it stood, dressed in its look, playing its idle
                var current = preview.CurrentModel;
                bool currentWasActive = current != null && current.activeSelf;
                if (current != null) current.SetActive(false);
                var model = Instantiate(op.characterPrefab, preview.SpawnAnchor);
                model.transform.localPosition = new Vector3(-0.18f, 0f, -0.05f);
                model.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                model.transform.localScale = Vector3.one;
                LobbyActorRig.Attach(model, false);
                LobbyCharacterPreviewManager.TintOperator(model, index, 1f, false);
                for (int f = 0; f < 6; f++) yield return null;   // the idle settles (the bind pose has the arms out)

                if (cam != null && model != null)
                {
                    // a copy of the stage camera (its settings and volumes) takes the shot: the live camera is never touched, and the
                    // copy renders several frames at this size so its exposure history settles (a single render came out black)
                    var shot = ShotCamera(cam);
                    Frame(model, aspect, out Vector3 shotPos, out Quaternion shotRot, out string how);
                    shot.transform.SetPositionAndRotation(shotPos, shotRot);
                    shot.fieldOfView = 22f;
                    shot.targetTexture = rt;
                    shot.aspect = aspect;
                    for (int k = 0; k < 8; k++) { shot.Render(); yield return null; if (model == null) break; }
                    shot.targetTexture = null;
                    Rendered++;
                    Debug.Log($"[Portraits] operator {index} ({op.displayName}): {how}, mean {Mean(rt):0.000}");
                }
                if (model != null) Destroy(model);
                if (current != null) current.SetActive(currentWasActive);
                yield return null;
            }
            working = false;
        }

        private Camera shotCam;
        private Camera ShotCamera(Camera stage)
        {
            if (shotCam != null) return shotCam;
            var go = Instantiate(stage.gameObject, transform);
            go.name = "Portrait Camera";
            go.tag = "Untagged";   // not a second MainCamera
            foreach (Transform c in go.transform) Destroy(c.gameObject);
            foreach (var comp in go.GetComponents<Component>())
                if (!(comp is Transform) && !(comp is Camera) && comp.GetType().Name != "HDAdditionalCameraData") Destroy(comp);
            shotCam = go.GetComponent<Camera>();
            shotCam.enabled = false;
            return shotCam;
        }

        // average brightness of the shot, for the log (0 = black)
        private static float Mean(RenderTexture rt)
        {
            var was = RenderTexture.active; RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0); tex.Apply(false);
            RenderTexture.active = was;
            float sum = 0f; var px = tex.GetPixels32();
            for (int i = 0; i < px.Length; i += 7) sum += (px[i].r + px[i].g + px[i].b) / (3f * 255f);
            Destroy(tex);
            return sum / Mathf.Max(1, px.Length / 7);
        }

        // head and shoulders, from in front of the model: framed on the head bone when there is one, on the body's bounds otherwise
        private static void Frame(GameObject model, float aspect, out Vector3 pos, out Quaternion rot, out string how)
        {
            bool wide = aspect >= 2.2f;
            float span = wide ? 0.62f : 0.95f;   // metres of the body the portrait shows, top to bottom
            Vector3 focus;
            var anim = model.GetComponentInChildren<Animator>();
            var head = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.Head) : null;
            bool any = false; Bounds b = default;
            foreach (var r in model.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            if (head != null && (!any || Mathf.Abs(head.position.y - (b.max.y - 0.15f)) < 0.6f))
            {
                // the head bone sits at the base of the skull: a wide card centres on the face, a tall one shows the shoulders too
                float topOfHead = head.position.y + 0.24f;
                focus = new Vector3(head.position.x, wide ? head.position.y + 0.05f : topOfHead + 0.05f - span * 0.5f, head.position.z);
                how = $"head bone at {head.position:F2}";
            }
            else if (any)
            {
                float top = Mathf.Min(b.max.y, b.min.y + 1.95f);
                focus = new Vector3(b.center.x, top - span * 0.5f, b.center.z);
                how = $"bounds {b.min:F2}..{b.max:F2}";
            }
            else { focus = model.transform.position + Vector3.up * 1.4f; how = "no renderers"; }
            float d = span * 0.5f / Mathf.Tan(22f * 0.5f * Mathf.Deg2Rad);
            Vector3 front = model.transform.forward; front.y = 0f; front.Normalize();   // the model faces its own forward
            pos = focus + front * d;
            rot = Quaternion.LookRotation(-front);
            how += $", camera {d:F2} m in front";
        }
    }
}
