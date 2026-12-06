using System;
using Unity.Netcode;

namespace Railbound.Weather
{
    /// <summary>
    /// The match's weather, as the server decides it: a seed and the server time the timeline starts at. That is all that crosses
    /// the network (about 20 bytes, once per match and to late joiners); every peer computes the weather from it with
    /// <see cref="WeatherTimeline"/>, so all players see the same sky, fog, rain and lightning at the same moment.
    /// </summary>
    public struct WeatherPlanData : INetworkSerializable, IEquatable<WeatherPlanData>
    {
        public int Seed;
        public double Start;   // server time (DropDirector.Now) the timeline starts at
        public float Rate;     // timeline seconds per real second (1; QA runs a faster sky with -weatherrate)
        public uint Id;        // 1, 2, ... per plan; 0 = none
        public byte Valid;

        public bool IsValid => Valid != 0 && Id != 0;

        /// <summary>Timeline seconds at server time <paramref name="now"/>.</summary>
        public double SecondsAt(double now) => (now - Start) * (Rate > 0f ? Rate : 1f);

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref Seed); s.SerializeValue(ref Start); s.SerializeValue(ref Rate); s.SerializeValue(ref Id); s.SerializeValue(ref Valid);
        }

        public bool Equals(WeatherPlanData o) => Seed == o.Seed && Start == o.Start && Rate == o.Rate && Id == o.Id && Valid == o.Valid;
        public override bool Equals(object obj) => obj is WeatherPlanData d && Equals(d);
        public override int GetHashCode() => (int)Id ^ Seed;
        public override string ToString() => IsValid ? $"plan#{Id} seed={Seed} start={Start:F2} rate={Rate:0.##}" : "no plan";
    }
}
