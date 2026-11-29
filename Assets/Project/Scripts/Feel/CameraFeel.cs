using UnityEngine;
using UnityEngine.Rendering;

namespace Railbound.Feel
{
    /// <summary>
    /// Small camera reactions on top of whichever camera controller runs: a dip when the player lands, a wider view while sprinting
    /// and a shake for an explosion nearby. The dip and shake move the camera only while it renders and are undone right after, so
    /// the camera controllers and aiming never see them.
    /// </summary>
    public static class CameraFeel
    {
        private const float MaxDipDegrees = 2.2f;
        private const float MaxDipMetres = 0.12f;
        private const float DipSeconds = 0.45f;
        private const float ShakeSeconds = 0.7f;
        private const float MaxShakeDegrees = 2.5f;
        private const float SprintFov = 5f;
        private const float FovSmoothing = 7f;

        private static float dipStart = -10f, dipStrength, shakeStart = -10f, shakeStrength;
        private static float sprintFov, sprintTarget, fovTime;
        private static Camera moved;
        private static Vector3 savedPosition;
        private static Quaternion savedRotation;

        /// <summary>Degrees the on-foot field of view is widened by right now (0 when not sprinting).</summary>
        public static float SprintFovOffset
        {
            get
            {
                float now = Time.unscaledTime;
                sprintFov = Mathf.Lerp(sprintFov, sprintTarget, 1f - Mathf.Exp(-FovSmoothing * Mathf.Min(0.1f, now - fovTime)));
                fovTime = now;
                return sprintFov;
            }
        }

        public static void SetSprinting(bool sprinting) => sprintTarget = sprinting ? SprintFov : 0f;

        /// <summary>The player landed; <paramref name="strength"/> 0..1 by how hard.</summary>
        public static void Land(float strength)
        {
            dipStart = Time.unscaledTime;
            dipStrength = Mathf.Clamp01(strength);
        }

        /// <summary>Something went off at <paramref name="position"/>; felt within <paramref name="radius"/> metres of the camera.</summary>
        public static void Shake(Vector3 position, float radius)
        {
            var cam = Camera.main;
            if (cam == null || radius <= 0f) return;
            float s = 1f - Vector3.Distance(cam.transform.position, position) / radius;
            if (s <= 0f) return;
            shakeStart = Time.unscaledTime;
            shakeStrength = Mathf.Clamp01(s * s + 0.15f);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Hook()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) return;
            RenderPipelineManager.beginCameraRendering -= Begin;
            RenderPipelineManager.beginCameraRendering += Begin;
            RenderPipelineManager.endCameraRendering -= End;
            RenderPipelineManager.endCameraRendering += End;
        }

        private static void Begin(ScriptableRenderContext context, Camera cam)
        {
            if (cam == null || cam != Camera.main) return;
            float now = Time.unscaledTime;
            float dip = (now - dipStart) / DipSeconds, shake = (now - shakeStart) / ShakeSeconds;
            bool dipping = dip >= 0f && dip < 1f, shaking = shake >= 0f && shake < 1f;
            if (!dipping && !shaking) return;

            var t = cam.transform;
            moved = cam;
            savedPosition = t.position;
            savedRotation = t.rotation;
            if (dipping)
            {
                float k = Mathf.Sin(dip * Mathf.PI) * (1f - dip * 0.5f) * dipStrength;
                t.position += Vector3.down * (MaxDipMetres * k);
                t.rotation *= Quaternion.Euler(MaxDipDegrees * k, 0f, 0f);
            }
            if (shaking)
            {
                float k = (1f - shake) * (1f - shake) * shakeStrength * MaxShakeDegrees;
                float n = now * 28f;
                t.rotation *= Quaternion.Euler((Mathf.PerlinNoise(n, 0.3f) - 0.5f) * 2f * k, (Mathf.PerlinNoise(0.7f, n) - 0.5f) * 2f * k, (Mathf.PerlinNoise(n, n) - 0.5f) * k);
            }
        }

        private static void End(ScriptableRenderContext context, Camera cam)
        {
            if (moved == null || cam != moved) return;
            moved.transform.SetPositionAndRotation(savedPosition, savedRotation);
            moved = null;
        }
    }
}
