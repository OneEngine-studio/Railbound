using System;
using Unity.Netcode;
using UnityEngine;

namespace Railbound.Drop
{
    /// <summary>Where a character is in the match's opening drop. Replicated per character (one byte).</summary>
    public enum DropPhase : byte
    {
        None = 0,        // not part of a drop (before it, joined after it, or the drop is switched off)
        Aboard = 1,      // in the plane: hidden, cannot be hurt, cannot shoot
        Freefall = 2,
        Parachute = 3,
        Landed = 4       // on the ground after a drop; the rest of the match is normal
    }

    /// <summary>The numbers of the drop (docs/drop-plan.md). Speeds in m/s, heights in m above the ground below.</summary>
    public static class DropTuning
    {
        public const float PlaneSpeed = 26f;
        public const float PlaneClearance = 320f;     // above the highest terrain in the map circle
        public const float LeadIn = 150f;             // the route starts this far outside the playable circle
        public const float FlyOn = 600f;              // and the plane keeps flying this far after it, then is removed
        public const float RouteOffset = 0.35f;       // the route passes within this fraction of the radius of the centre
        public const float BoardingDelay = 1.5f;      // from the battle starting to the plane passing the route start
        public const float LastCallSeconds = 6f;
        public const float ZoneGrace = 20f;           // the storm's first phase waits until the doors closed plus this

        // freefall
        public const float FallNeutral = 32f, FallDive = 48f, FallBrake = 22f;
        public const float ForwardNeutral = 14f, ForwardDive = 22f, ForwardBrake = 6f, Strafe = 10f;
        public const float AirAccel = 26f;
        public const float MinFreefallBeforeChute = 1f;

        // parachute
        public const float AutoDeployHeight = 55f;
        public const float ChuteFall = 7f, ChuteFallForward = 9f, ChuteFallFlare = 5f;
        public const float ChuteForward = 10f, ChuteForwardPull = 13f, ChuteForwardFlare = 4f;
        public const float ChuteTurnRate = 60f;
        public const float ChuteOpenSeconds = 0.8f;
        public const float ChuteDecel = 40f;

        // safety
        public const float StuckSeconds = 90f;
        public const float BoundaryMargin = 15f;      // steering out is turned back this far inside the playable circle
        public const float LandHeight = 0.12f;
    }

    /// <summary>
    /// The plane's route for this match, replicated by the match coordinator. Every machine computes the plane's position from the
    /// server clock: <c>Start + Dir * Speed * (now - Depart)</c>. Times are seconds after <see cref="Depart"/>.
    /// </summary>
    public struct DropRouteData : INetworkSerializable, IEquatable<DropRouteData>
    {
        public Vector3 Start;       // where the plane is at Depart (altitude included)
        public Vector3 Dir;         // horizontal, unit length
        public float Speed;
        public double Depart;       // server time
        public float DoorsOpen;     // the plane is over the map (crosses the playable circle)
        public float DoorsClose;    // the plane leaves the map: anyone still aboard is dropped
        public float Remove;        // the plane is removed
        public Vector3 MapCenter;
        public float MapRadius;
        public uint Id;             // changes with every route (1, 2, ...); 0 = no route
        public byte Valid;

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref Start); s.SerializeValue(ref Dir); s.SerializeValue(ref Speed); s.SerializeValue(ref Depart);
            s.SerializeValue(ref DoorsOpen); s.SerializeValue(ref DoorsClose); s.SerializeValue(ref Remove);
            s.SerializeValue(ref MapCenter); s.SerializeValue(ref MapRadius); s.SerializeValue(ref Id); s.SerializeValue(ref Valid);
        }

        public bool Equals(DropRouteData o) => Id == o.Id && Valid == o.Valid && Depart == o.Depart && Start == o.Start && Dir == o.Dir;
        public override bool Equals(object obj) => obj is DropRouteData d && Equals(d);
        public override int GetHashCode() => (int)Id;

        public bool IsValid => Valid != 0 && Id != 0 && Speed > 0.1f && MapRadius > 1f;
        public float Elapsed(double now) => (float)(now - Depart);
        public Vector3 PlaneAt(double now) => Start + Dir * (Speed * Elapsed(now));
        public bool DoorsAreOpen(double now) { float t = Elapsed(now); return t >= DoorsOpen && t < DoorsClose; }
        public bool Boardable(double now) => IsValid && Elapsed(now) < DoorsClose - 0.5f;
        public float Length => Speed * Remove;
        public override string ToString() =>
            IsValid ? $"route {Id}: start {Start:F0} dir {Dir:F2} speed {Speed:F0} doors {DoorsOpen:F1}-{DoorsClose:F1} s, removed {Remove:F0} s, map {MapCenter:F0} r {MapRadius:F0}" : "no route";
    }
}
