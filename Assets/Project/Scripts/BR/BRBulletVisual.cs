using UnityEngine;
using JUTPS.FX;
using JUTPS.WeaponSystem;

namespace Railbound.BR
{
    /// <summary>
    /// A bullet that only LOOKS like one: the tracer (trail, mesh, light) of the weapon's real bullet prefab flies from the
    /// muzzle to the point where the server's bullet hit, then the impact effect is spawned. It has no collider, no rigidbody
    /// and no damage: the real bullet of a bot exists on the server only, and the damage comes from there.
    /// </summary>
    public sealed class BRBulletVisual : MonoBehaviour
    {
        private const float DefaultSpeed = 260f;
        private const float MaxLife = 3f;
        private const float FreeFlightDistance = 220f;

        private Vector3 target;
        private Vector3 normal;
        private float speed;
        private float life;
        private SurfaceFX[] impactFx;
        private Quaternion impactRotation;

        public static void Spawn(GameObject bulletPrefab, Vector3 start, Vector3 end, Quaternion rotation, Vector3 hitNormal)
        {
            if (bulletPrefab == null) return;
            var proto = bulletPrefab.GetComponent<Bullet>();

            var go = Instantiate(bulletPrefab, start, rotation);

            // strip everything that acts: logic first (Bullet requires a Rigidbody), then physics
            var bullet = go.GetComponent<Bullet>();
            if (bullet != null) DestroyImmediate(bullet);
            var rb = go.GetComponent<Rigidbody>();
            if (rb != null) DestroyImmediate(rb);
            foreach (var c in go.GetComponentsInChildren<Collider>(true)) Destroy(c);

            var visual = go.AddComponent<BRBulletVisual>();
            visual.speed = proto != null && proto.BulletVelocity > 1f ? proto.BulletVelocity : DefaultSpeed;
            visual.impactFx = proto != null ? proto.ImpactFX : null;
            visual.normal = hitNormal;
            bool hasEnd = end != Vector3.zero;
            visual.target = hasEnd ? end : start + (rotation * Vector3.forward) * FreeFlightDistance;
            visual.impactRotation = hasEnd && hitNormal != Vector3.zero ? Quaternion.LookRotation(hitNormal) : rotation;
            if (!hasEnd) visual.impactFx = null;   // it hit nothing: no impact
            Destroy(go, MaxLife + 1f);
        }

        // The server only reports where the bullet ended. The surface is looked up here, so a hit on a body shows and sounds as one.
        private static string SurfaceAt(Vector3 point)
        {
            foreach (var c in Physics.OverlapSphere(point, 0.15f, ~0, QueryTriggerInteraction.Collide))
                // ("Bones" was checked here too, but that tag is not defined in the project: CompareTag logged an error on every remote
                // bullet's impact, hundreds per match, and the development console opened over the game)
                if (c.CompareTag("Skin") || c.CompareTag("Player") || c.CompareTag("Enemy")) return c.tag;
            return "Untagged";
        }

        private static bool HitVehicle(Vector3 point)
        {
            foreach (var c in Physics.OverlapSphere(point, 0.15f, ~0, QueryTriggerInteraction.Ignore))
                if (c.GetComponentInParent<Railbound.Vehicles.RailboundVehicle>() != null) return true;
            return false;
        }

        private const float FlybyRadius = 2.5f;
        private bool passed;

        // someone else's bullet going past the player: not one that ends on him (that is a hit, which has its own feedback)
        private void CheckFlyby(Vector3 from, Vector3 to)
        {
            var cam = Camera.main;
            if (passed || cam == null) return;
            Vector3 ear = cam.transform.position, seg = to - from;
            float k = seg.sqrMagnitude > 0.0001f ? Mathf.Clamp01(Vector3.Dot(ear - from, seg) / seg.sqrMagnitude) : 0f;
            Vector3 closest = from + seg * k;
            if ((closest - ear).sqrMagnitude > FlybyRadius * FlybyRadius) return;
            var me = JUTPS.JUGameManager.PlayerController;
            if (me != null && (target - (me.transform.position + Vector3.up)).sqrMagnitude < 4f) return;
            if ((from - ear).sqrMagnitude < 36f && life < 0.05f) return;   // fired from beside the player
            passed = true;
            Railbound.Feel.CameraFeel.Flyby();
            Railbound.Audio.GameSfx.PlayAt("bullet_whiz", closest, 0.9f, 25f);
        }

        private void Update()
        {
            life += Time.deltaTime;
            Vector3 to = target - transform.position;
            float step = speed * Time.deltaTime;
            if (to.magnitude <= step || life > MaxLife)
            {
                transform.position = target;
                if (impactFx != null && impactFx.Length > 0)
                    SurfaceFX.InstantiateParticleFX(impactFx, SurfaceAt(target), target, impactRotation, null);
                if (impactFx != null && HitVehicle(target)) Railbound.Audio.GameSfx.PlayAt("metal_hit", target, 0.7f, 60f);
                Destroy(gameObject);
                return;
            }
            CheckFlyby(transform.position, transform.position + to.normalized * step);
            transform.position += to.normalized * step;
            transform.rotation = Quaternion.LookRotation(to.normalized);
        }
    }
}
