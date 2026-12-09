using JUTPS;
using JUTPS.CameraSystems;
using JUTPS.JUInputSystem;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace Railbound.Drop
{
    /// <summary>
    /// The local player's camera during the drop. JU's third-person camera is switched off (as in a vehicle) and this drives the camera:
    ///  * aboard: an orbit around the plane, mouse to look around, wheel to zoom (25-60 m);
    ///  * the jump: the camera swoops from the orbit into the player's eyes (0.9 s), tipping the view down toward the ground;
    ///  * freefall and parachute: first person, from the eyes (the own head is hidden, <see cref="Railbound.Gameplay.FirstPersonHead"/>),
    ///    mouse to look around and steer; the view widens and trembles a little in a dive and banks with the body;
    ///  * landing: a landing dip, then the camera pulls back out of the head in a short arc into JU's third-person camera (1.3 s), which
    ///    already runs again (the player can move and look at once; raising the sights ends the pull-out).
    /// Depth of field is off on the camera while it drives (in the air everything is far away, and the match's focus blurred the whole
    /// view); it comes back when JU's camera has the view again.
    /// REDUCE MOTION takes the field-of-view kick, the tremble, the bank and the arc down to a third.
    /// </summary>
    [DefaultExecutionOrder(200)]
    public class DropCamera : MonoBehaviour
    {
        public const float JumpBlendSeconds = 0.9f;
        public const float LandingSeconds = 1.3f;
        public const float FirstPersonFovBoost = 8f;

        private static DropCamera inst;

        private DropRider rider;
        private DropPhase phase, fromPhase;
        private bool active;
        private TPSCameraController tps;
        private Camera cam;
        private JUCharacterController body;
        private Transform head;
        /// <summary>Test aid: look this many degrees down (set, read once, cleared).</summary>
        public static float TestPitch = float.NaN;
        private float yaw, pitch = 14f, zoom = 42f, fovBase = 60f, fov, dist, blendSeconds = 0.7f;
        private float blend = 1f;
        private Quaternion camLocal = Quaternion.identity;
        private readonly RaycastHit[] hits = new RaycastHit[12];

        // the pull-out after landing
        private bool landing;
        private float landT, landFov;
        private Quaternion landRot;

        /// <summary>Where the player is looking (the drop steers toward it); <paramref name="fallback"/> when the camera is not driving.</summary>
        public static float Yaw(float fallback) => inst != null && inst.active ? inst.yaw : fallback;
        public static bool Active => inst != null && inst.active;
        /// <summary>The camera is in first person (freefall or parachute, after the swoop from the plane).</summary>
        public static bool FirstPerson => inst != null && inst.active && (inst.phase == DropPhase.Freefall || inst.phase == DropPhase.Parachute);
        /// <summary>The camera is pulling back into the third-person view after the landing.</summary>
        public static bool Landing => inst != null && inst.landing;
        /// <summary>Depth of field is switched off on the camera right now (test aid).</summary>
        public static bool DepthOfFieldOff => inst != null && inst.dofOff;

        private HDAdditionalCameraData hd;
        private bool dofOff;

        private void NoDepthOfField(bool off)
        {
            if (off == dofOff || cam == null) return;
            if (hd == null) hd = cam.GetComponent<HDAdditionalCameraData>();
            if (hd == null) return;
            dofOff = off;
            hd.customRenderingSettings = true;
            var mask = hd.renderingPathCustomFrameSettingsOverrideMask;
            mask.mask[(uint)FrameSettingsField.DepthOfField] = off;
            hd.renderingPathCustomFrameSettingsOverrideMask = mask;
            var frame = hd.renderingPathCustomFrameSettings;
            frame.SetEnabled(FrameSettingsField.DepthOfField, !off);
            hd.renderingPathCustomFrameSettings = frame;
        }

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
            if (rider != r) { body = null; head = null; }
            rider = r;
            if (!flying)
            {
                // a landing from the air pulls back into third person; anything else (an abort, the end of the match) cuts straight back
                if (active && p == DropPhase.Landed && (phase == DropPhase.Parachute || phase == DropPhase.Freefall)) StartLanding();
                else End();
                return;
            }
            if (landing) EndLanding();
            if (!active) Begin();
            if (p != phase)
            {
                fromPhase = phase; phase = p;
                blend = fromPhase == DropPhase.None ? 1f : 0f;
                blendSeconds = fromPhase == DropPhase.Aboard ? JumpBlendSeconds : 0.5f;
            }
        }

        private void Begin()
        {
            tps = FindFirstObjectByType<TPSCameraController>();
            cam = tps != null && tps.mCamera != null ? tps.mCamera : Camera.main;
            if (cam == null) { Debug.LogWarning("[Drop] No camera to drive."); return; }
            camLocal = cam.transform.localRotation;
            // the player's Field Of View setting counts here too, as in JU's camera
            fovBase = tps != null && tps.NormalCameraState != null && tps.NormalCameraState.CameraFieldOfView > 1f
                ? Mathf.Clamp(tps.NormalCameraState.CameraFieldOfView + JUCameraController.PlayerFovOffset, 20f, 130f) : cam.fieldOfView;
            fov = fovBase;
            yaw = cam.transform.eulerAngles.y;
            pitch = 14f;
            dist = zoom;
            if (tps != null) tps.enabled = false;
            NoDepthOfField(true);
            active = true;
            phase = DropPhase.None;
        }

        private void HandBackToJU()
        {
            if (cam != null) cam.transform.localRotation = camLocal;
            if (tps == null) return;
            // the smoothed angles too: JU eases them toward the targets, and from its pre-drop angles that swung the view around
            tps.rotytarget = tps.rotY = yaw;
            tps.rotxtarget = tps.rotX = Mathf.Clamp(pitch, -30f, 45f);
            if (tps.TargetToFollow != null) tps.transform.position = tps.TargetToFollow.position;
            tps.enabled = true;
        }

        private void End()
        {
            if (landing) EndLanding();
            if (!active) return;
            active = false;
            phase = DropPhase.None;
            if (cam != null) cam.fieldOfView = fovBase;
            HandBackToJU();
            NoDepthOfField(false);
        }

        private void StartLanding()
        {
            active = false;
            phase = DropPhase.None;
            landing = true;
            landT = 0f;
            landRot = cam != null ? cam.transform.rotation : Quaternion.Euler(pitch, yaw, 0f);
            landFov = cam != null ? cam.fieldOfView : fovBase;
            HandBackToJU();
            Railbound.Feel.CameraFeel.Land(0.7f);
        }

        private void EndLanding()
        {
            landing = false;
            if (cam != null) { cam.transform.localRotation = camLocal; cam.fieldOfView = fovBase; }
            NoDepthOfField(false);
        }

        private void OnDestroy()
        {
            End();
            if (inst == this) inst = null;
        }

        private Transform Head()
        {
            if (rider == null) return null;
            if (head == null)
            {
                if (body == null) body = rider.GetComponent<JUCharacterController>();
                var anim = body != null && body.anim != null ? body.anim : rider.GetComponent<Animator>();
                if (anim != null && anim.isHuman) head = anim.GetBoneTransform(HumanBodyBones.Head);
            }
            return head;
        }

        /// <summary>Between the eyes, following the body's own tilt (the dive pose leans the whole body forward).</summary>
        private Vector3 Eye()
        {
            var h = Head();
            Transform t = rider.transform;
            if (h == null) return t.position + t.up * 1.65f;
            return h.position + t.up * 0.1f + t.forward * 0.1f;
        }

        private Vector3 Pivot(DropPhase p)
        {
            var d = DropDirector.Instance;
            if (p == DropPhase.Aboard && d != null && d.Route.IsValid) return d.Route.PlaneAt(DropDirector.Now) + Vector3.up * 3f;
            if (rider == null) return cam.transform.position;
            if (p == DropPhase.Freefall || p == DropPhase.Parachute) return Eye();
            return rider.transform.position + Vector3.up * 0.9f;
        }

        private float Distance(DropPhase p) => p == DropPhase.Aboard ? zoom : 0f;

        private void Update()
        {
            // JU places its camera from the camera's own facing: give it back its own rotation before it runs (the pull-out turns it after)
            if (landing && cam != null) cam.transform.localRotation = camLocal;
        }

        private void LateUpdate()
        {
            if (landing) { PullOut(); return; }
            if (!active || cam == null) return;
            if (rider == null) { End(); return; }
            if (tps != null && tps.enabled) tps.enabled = false;
            float dt = Time.unscaledDeltaTime;
            bool fps = phase == DropPhase.Freefall || phase == DropPhase.Parachute;

            bool look = !JUPauseGame.IsPaused && Cursor.lockState == CursorLockMode.Locked && !Railbound.UI.Map1MiniMapController.FullMapOpen;
            float mx = look ? JUInput.GetAxis(JUInput.Axis.RotateHorizontal) : 0f;
            float my = look ? JUInput.GetAxis(JUInput.Axis.RotateVertical) : 0f;
            float sens = (tps != null && tps.NormalCameraState != null ? tps.NormalCameraState.RotationSensibility : 1f) * (tps != null ? tps.GeneralSensibility : 1f);
            float vsens = (tps != null && tps.NormalCameraState != null ? tps.NormalCameraState.RotationSensibility : 1f) * (tps != null ? tps.GeneralVerticalSensibility : 1f);
            yaw += mx * sens * Railbound.UI.LookSettings.Sensitivity;
            pitch -= my * vsens * Railbound.UI.LookSettings.VerticalScale;
            // leaving the plane the view tips down toward the ground (the player can still look anywhere)
            if (fps && fromPhase == DropPhase.Aboard && blend < 1f && pitch < 22f) pitch = Mathf.MoveTowards(pitch, 22f, 45f * dt);
            if (!float.IsNaN(TestPitch)) { pitch = TestPitch; TestPitch = float.NaN; }
            pitch = phase == DropPhase.Aboard ? Mathf.Clamp(pitch, -15f, 70f) : Mathf.Clamp(pitch, -60f, 85f);
            if (phase == DropPhase.Aboard && look)
            {
                var mouse = UnityEngine.InputSystem.Mouse.current;
                float wheel = mouse != null ? mouse.scroll.ReadValue().y : 0f;
                if (Mathf.Abs(wheel) > 0.01f) zoom = Mathf.Clamp(zoom - Mathf.Sign(wheel) * 4f, 25f, 60f);
            }

            float speed = rider.Velocity.magnitude;
            blend = Mathf.MoveTowards(blend, 1f, dt / blendSeconds);
            float b = blend * blend * (3f - 2f * blend);
            Vector3 pivot = b >= 1f ? Pivot(phase) : Vector3.Lerp(Pivot(fromPhase), Pivot(phase), b);
            // into the eyes the distance follows the swoop exactly (it must be zero when the swoop ends); around the plane it eases
            if (fps) dist = Mathf.Min(dist, Mathf.Lerp(Distance(fromPhase), 0f, b));
            else dist = Mathf.Lerp(dist, Distance(phase), 1f - Mathf.Exp(-4f * dt));

            float motion = Railbound.UI.Kit.RBTheme.ReduceMotion ? 0.3f : 1f;
            float roll = 0f;
            if (fps)
            {
                // bank a little with the body (steering), as a head would
                float bodyRoll = Mathf.DeltaAngle(0f, rider.transform.eulerAngles.z);
                roll = Mathf.Clamp(bodyRoll, -30f, 30f) * 0.35f * motion;
            }
            Quaternion rot = Quaternion.Euler(pitch, yaw, roll);
            if (phase == DropPhase.Freefall)
            {
                float dive = Mathf.InverseLerp(36f, 56f, speed);
                float n = Time.time * 9f;
                rot *= Quaternion.Euler((Mathf.PerlinNoise(n, 0.3f) - 0.5f) * 0.8f * dive * motion, (Mathf.PerlinNoise(0.7f, n) - 0.5f) * 0.8f * dive * motion, 0f);
            }
            Vector3 back = rot * Vector3.back;
            float d = dist;
            if (dist > 0.5f)
            {
                int hitCount = Physics.SphereCastNonAlloc(pivot, 0.3f, back, hits, dist, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < hitCount; i++)
                {
                    var h = hits[i];
                    if (h.collider == null || h.collider.GetComponentInParent<JUCharacterController>() != null) continue;
                    if (h.distance > 0f && h.distance - 0.2f < d) d = Mathf.Max(Mathf.Min(1.5f, dist), h.distance - 0.2f);
                }
            }
            cam.transform.SetPositionAndRotation(pivot + back * d, rot);

            float fovTarget = fovBase + (fps ? FirstPersonFovBoost * b : 0f) + (phase == DropPhase.Freefall ? 10f * Mathf.InverseLerp(30f, 58f, speed) * motion : 0f);
            fov = Mathf.Lerp(fov, fovTarget, 1f - Mathf.Exp(-3f * dt));
            cam.fieldOfView = fov;
        }

        // after JU has placed its camera for this frame: from the eyes back along a short arc into JU's place for it
        private void PullOut()
        {
            if (cam == null || rider == null || (body != null && (body.IsDead || body.IsDriving)) || (tps != null && tps.ScopeActive)) { EndLanding(); return; }
            landT = Mathf.MoveTowards(landT, 1f, Time.unscaledDeltaTime / LandingSeconds);
            float e = landT * landT * landT * (landT * (landT * 6f - 15f) + 10f);   // smootherstep
            Vector3 toPos = cam.transform.position;
            Quaternion toRot = cam.transform.rotation;
            float toFov = cam.fieldOfView;
            float motion = Railbound.UI.Kit.RBTheme.ReduceMotion ? 0.3f : 1f;
            Vector3 pos = Vector3.Lerp(Eye(), toPos, e) + Vector3.up * (Mathf.Sin(Mathf.PI * e) * 0.6f * motion);
            cam.transform.SetPositionAndRotation(pos, Quaternion.Slerp(landRot, toRot, e));
            cam.fieldOfView = Mathf.Lerp(landFov, toFov, e);
            if (landT >= 1f) { landing = false; cam.transform.SetPositionAndRotation(toPos, toRot); cam.fieldOfView = toFov; NoDepthOfField(false); }
        }
    }
}
