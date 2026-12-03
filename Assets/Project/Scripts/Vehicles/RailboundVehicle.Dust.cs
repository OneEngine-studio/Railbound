using UnityEngine;

namespace Railbound.Vehicles
{
    /// <summary>
    /// Dust behind the wheels on dirt and grass: more with speed, more again when the tyres slip (spinning up, sliding in a turn).
    /// Drawn on every client, also for vehicles another player drives (their wheels are found by a ray down, as a copy's wheel
    /// physics does not run).
    /// </summary>
    public partial class RailboundVehicle
    {
        private float[] dustCarry;
        private static bool DrawsFx => SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null && !Application.isBatchMode;

        private void UpdateWheelDust()
        {
            if (!DrawsFx || vc == null || !initialized || vc.powertrain == null || vc.powertrain.wheels == null) return;
            var wheels = vc.powertrain.wheels;
            if (dustCarry == null || dustCarry.Length != wheels.Count) dustCarry = new float[wheels.Count];
            float speed = SpeedKmh;
            float dt = Time.deltaTime;
            Vector3 vel = IsSimulating && body != null ? body.velocity : observedVelocity;
            for (int i = 0; i < wheels.Count; i++)
            {
                var u = wheels[i] != null ? wheels[i].wheelUAPI : null;
                if (u == null) continue;
                Vector3 contact; float slip = 0f; Collider ground;
                if (IsSimulating)
                {
                    if (!u.IsGrounded) { dustCarry[i] = 0f; continue; }
                    contact = u.HitPoint; ground = u.HitCollider;
                    slip = Mathf.Abs(u.LongitudinalSlip) * 0.6f + Mathf.Abs(u.LateralSlip);
                }
                else
                {
                    Vector3 from = u.transform.position;
                    if (!Physics.Raycast(from, -transform.up, out var hit, u.Radius + 0.5f, ~0, QueryTriggerInteraction.Ignore)) { dustCarry[i] = 0f; continue; }
                    contact = hit.point; ground = hit.collider;
                }
                if (!(ground is TerrainCollider)) { dustCarry[i] = 0f; continue; }
                Railbound.Feel.GroundFx.Wheel(contact, vel, speed, slip, dt, ref dustCarry[i]);
            }
        }
    }
}
