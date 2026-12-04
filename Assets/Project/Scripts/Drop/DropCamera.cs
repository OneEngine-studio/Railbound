using JUTPS;
using JUTPS.CameraSystems;
using JUTPS.JUInputSystem;
using UnityEngine;

namespace Railbound.Drop
{
    /// <summary>
    /// The local player's camera during the drop. JU's third-person camera is switched off (as in a vehicle) and this drives the camera:
    ///  * aboard: an orbit around the plane, mouse to look around, wheel to zoom (25-60 m);
    ///  * freefall: behind and above the body, steering with the mouse; the view widens and trembles a little in a dive;
    ///  * parachute: further back, under and behind the canopy.
    /// Phase changes blend over 0.7 s between the live positions (no jump cut from the plane to the body). On landing JU's camera
    /// gets the same direction back. REDUCE MOTION takes the field-of-view kick and the tremble down to a third.
    /// </summary>
    [DefaultExecutionOrder(200)]
    public class DropCamera : MonoBehaviour
    {
        private static DropCamera inst;

        private DropRider rider;
        private DropPhase phase, fromPhase;
        private bool active;
        private TPSCameraController tps;
        private Camera cam;
        private float yaw, pitch = 14f, zoom = 42f, fovBase = 60f, fov, dist;
        private float blend = 1f;
        private readonly RaycastHit[] hits = new RaycastHit[12];

        /// <summary>Where the player is looking (the drop steers toward it); <paramref name="fallback"/> when the camera is not driving.</summary>
        public static float Yaw(float fallback) => inst != null && inst.active ? inst.yaw : fallback;
        public static bool Active => inst != null && inst.active;

        public static void Follow(DropRider r, DropPhase p)
        {
            if (r == null) return;
            bool flying = p == DropPhase.Aboard || p == DropPhase.Freefall || p == DropPhase.Parachute;
            if (inst == null)
            {
                if (!flying) return;
                inst = new GameObject("[Drop] Camera").AddComponent<DropCamera>();
            }
            inst.Set(r, p, flying);
        }

        public static void Release(DropRider r)
        {
            if (inst != null && inst.rider == r) inst.End();
        }

        private void Set(DropRider r, DropPhase p, bool flying)
        {
            rider = r;
            if (!flying) { End(); return; }
            if (!active) Begin();
            if (p != phase) { fromPhase = phase; phase = p; blend = fromPhase == DropPhase.None ? 1f : 0f; }
        }

        private void Begin()
        {
            tps = FindFirstObjectByType<TPSCameraController>();
            cam = tps != null && tps.mCamera != null ? tps.mCamera : Camera.main;
            if (cam == null) { Debug.LogWarning("[Drop] No camera to drive."); return; }
            fovBase = tps != null && tps.NormalCameraState != null && tps.NormalCameraState.CameraFieldOfView > 1f ? tps.NormalCameraState.CameraFieldOfView : cam.fieldOfView;
            fov = fovBase;
            yaw = cam.transform.eulerAngles.y;
            pitch = 14f;
            dist = zoom;
            if (tps != null) tps.enabled = false;
            active = true;
            phase = DropPhase.None;
        }

        private void End()
        {
            if (!active) return;
            active = false;
            phase = DropPhase.None;
            if (cam != null) cam.fieldOfView = fovBase;
            if (tps != null)
            {
                tps.rotytarget = yaw;
                tps.rotxtarget = Mathf.Clamp(pitch, -30f, 45f);
                if (tps.TargetToFollow != null) tps.transform.position = tps.TargetToFollow.position;
                tps.enabled = true;
            }
        }

        private void OnDestroy()
        {
            End();
            if (inst == this) inst = null;
        }

        private Vector3 Pivot(DropPhase p)
        {
            var d = DropDirector.Instance;
            if (p == DropPhase.Aboard && d != null && d.Route.IsValid) return d.Route.PlaneAt(DropDirector.Now) + Vector3.up * 3f;
            if (rider == null) return cam.transform.position;
            Vector3 root = rider.transform.position;
            return p == DropPhase.Parachute ? root + Vector3.up * 2.6f : root + Vector3.up * 0.9f;
        }

        private float Distance(DropPhase p, float speed)
        {
            if (p == DropPhase.Aboard) return zoom;
            if (p == DropPhase.Parachute) return 10.5f;
            return 6.5f + 2.5f * Mathf.InverseLerp(30f, 58f, speed);
        }

        private void LateUpdate()
        {
            if (!active || cam == null) return;
            if (rider == null) { End(); return; }
            if (tps != null && tps.enabled) tps.enabled = false;
            float dt = Time.unscaledDeltaTime;

            bool look = !JUPauseGame.IsPaused && Cursor.lockState == CursorLockMode.Locked && !Railbound.UI.Map1MiniMapController.FullMapOpen;
            float mx = look ? JUInput.GetAxis(JUInput.Axis.RotateHorizontal) : 0f;
            float my = look ? JUInput.GetAxis(JUInput.Axis.RotateVertical) : 0f;
            float sens = (tps != null && tps.NormalCameraState != null ? tps.NormalCameraState.RotationSensibility : 1f) * (tps != null ? tps.GeneralSensibility : 1f);
            float vsens = (tps != null && tps.NormalCameraState != null ? tps.NormalCameraState.RotationSensibility : 1f) * (tps != null ? tps.GeneralVerticalSensibility : 1f);
            yaw += mx * sens * Railbound.UI.LookSettings.Sensitivity;
            pitch -= my * vsens * Railbound.UI.LookSettings.VerticalScale;
            pitch = phase == DropPhase.Aboard ? Mathf.Clamp(pitch, -15f, 70f) : Mathf.Clamp(pitch, -35f, 80f);
            if (phase == DropPhase.Aboard && look)
            {
                var mouse = UnityEngine.InputSystem.Mouse.current;
                float wheel = mouse != null ? mouse.scroll.ReadValue().y : 0f;
                if (Mathf.Abs(wheel) > 0.01f) zoom = Mathf.Clamp(zoom - Mathf.Sign(wheel) * 4f, 25f, 60f);
            }

            float speed = rider.Velocity.magnitude;
            blend = Mathf.MoveTowards(blend, 1f, dt / 0.7f);
            float b = blend * blend * (3f - 2f * blend);
            Vector3 pivot = b >= 1f ? Pivot(phase) : Vector3.Lerp(Pivot(fromPhase), Pivot(phase), b);
            dist = Mathf.Lerp(dist, Distance(phase, speed), 1f - Mathf.Exp(-4f * dt));

            Quaternion rot = Quaternion.Euler(pitch, yaw, 0f);
            float motion = Railbound.UI.Kit.RBTheme.ReduceMotion ? 0.3f : 1f;
            if (phase == DropPhase.Freefall)
            {
                float dive = Mathf.InverseLerp(36f, 56f, speed);
                float n = Time.time * 9f;
                rot *= Quaternion.Euler((Mathf.PerlinNoise(n, 0.3f) - 0.5f) * 0.8f * dive * motion, (Mathf.PerlinNoise(0.7f, n) - 0.5f) * 0.8f * dive * motion, 0f);
            }
            Vector3 back = rot * Vector3.back;
            float d = dist;
            int hitCount = Physics.SphereCastNonAlloc(pivot, 0.3f, back, hits, dist, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hitCount; i++)
            {
                var h = hits[i];
                if (h.collider == null || h.collider.GetComponentInParent<JUCharacterController>() != null) continue;
                if (h.distance > 0f && h.distance - 0.2f < d) d = Mathf.Max(1.5f, h.distance - 0.2f);
            }
            cam.transform.SetPositionAndRotation(pivot + back * d, rot);

            float fovTarget = fovBase + (phase == DropPhase.Freefall ? 10f * Mathf.InverseLerp(30f, 58f, speed) * motion : 0f);
            fov = Mathf.Lerp(fov, fovTarget, 1f - Mathf.Exp(-3f * dt));
            cam.fieldOfView = fov;
        }
    }
}
