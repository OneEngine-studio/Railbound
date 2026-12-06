using UnityEngine;

namespace Railbound.Weather
{
    public enum WeatherKind { Clear = 0, Overcast = 1, Fog = 2, Rain = 3, Storm = 4 }

    /// <summary>One moment of the weather: blending from <see cref="From"/> to <see cref="To"/> by <see cref="Blend"/> (0..1, eased).</summary>
    public struct WeatherSample
    {
        public WeatherKind From, To;
        public float Blend;
        public int Segment;
        public float SegmentTime;   // seconds into the current segment
        public WeatherKind Dominant => Blend < 0.5f ? From : To;
        public override string ToString() => Blend <= 0f || From == To ? From.ToString() : $"{From}->{To} {Blend:P0}";
    }

    /// <summary>
    /// The match weather as pure functions of (seed, seconds since the plan started). Each value comes from a hash of
    /// (seed, index), never from a running random generator, so any peer at any moment (late join, reconnect) gets the very same
    /// answer without replaying history.
    /// <list type="bullet">
    /// <item>The drop starts clear (players need to see where they land) for <see cref="ClearLead"/> seconds.</item>
    /// <item>Then every segment holds 150-270 s and blends into the next over <see cref="BlendSeconds"/>. Kinds are drawn by weight,
    /// never the same twice in a row, and a storm only follows rain or overcast (a storm does not appear out of a clear sky).</item>
    /// <item>Lightning: one Bernoulli trial per second at the blended rate (a Poisson process at 1 s resolution), so every peer
    /// gets the same strikes at the same server second and the same place.</item>
    /// </list>
    /// </summary>
    public static class WeatherTimeline
    {
        public const float ClearLead = 150f;
        public const float BlendSeconds = 45f;
        public const float MinHold = 150f, MaxHold = 270f;
        private const int MaxSegments = 64;

        //                                       Clear Overcast Fog  Rain Storm
        private static readonly float[] Weights = { 2f, 2f, 1f, 2f, 1.2f };

        /// <summary>Lightning strikes per minute in each kind.</summary>
        public static float LightningPerMinute(WeatherKind k) => k == WeatherKind.Storm ? 7f : k == WeatherKind.Rain ? 0.6f : 0f;

        public static WeatherKind KindOf(int seed, int segment)
        {
            if (segment <= 0) return WeatherKind.Clear;
            var prev = KindOf(seed, segment - 1);
            float total = 0f;
            for (int i = 0; i < Weights.Length; i++) if (Allowed(prev, (WeatherKind)i)) total += Weights[i];
            float roll = Hash01(seed, segment, 11) * total;
            for (int i = 0; i < Weights.Length; i++)
            {
                if (!Allowed(prev, (WeatherKind)i)) continue;
                roll -= Weights[i];
                if (roll <= 0f) return (WeatherKind)i;
            }
            return prev == WeatherKind.Clear ? WeatherKind.Overcast : WeatherKind.Clear;
        }

        private static bool Allowed(WeatherKind prev, WeatherKind next)
        {
            if (next == prev) return false;
            if (next == WeatherKind.Storm) return prev == WeatherKind.Rain || prev == WeatherKind.Overcast;
            return true;
        }

        /// <summary>How long segment <paramref name="segment"/> holds before it starts blending into the next one.</summary>
        public static float HoldOf(int seed, int segment) =>
            segment <= 0 ? ClearLead : Mathf.Lerp(MinHold, MaxHold, Hash01(seed, segment, 23));

        public static WeatherSample Sample(int seed, double seconds)
        {
            var s = new WeatherSample { From = WeatherKind.Clear, To = WeatherKind.Clear };
            if (seconds <= 0) return s;
            double t = seconds;
            for (int seg = 0; seg < MaxSegments; seg++)
            {
                float hold = HoldOf(seed, seg);
                var kind = KindOf(seed, seg);
                if (t < hold)
                {
                    s.From = s.To = kind; s.Blend = 0f; s.Segment = seg; s.SegmentTime = (float)t;
                    return s;
                }
                t -= hold;
                if (t < BlendSeconds)
                {
                    s.From = kind; s.To = KindOf(seed, seg + 1); s.Segment = seg; s.SegmentTime = hold + (float)t;
                    float x = (float)(t / BlendSeconds);
                    s.Blend = x * x * (3f - 2f * x);   // smoothstep: weather eases in and out
                    return s;
                }
                t -= BlendSeconds;
            }
            s.From = s.To = KindOf(seed, MaxSegments); s.Segment = MaxSegments;
            return s;
        }

        /// <summary>Lightning rate (strikes per minute) at a moment, blended like everything else.</summary>
        public static float LightningRate(WeatherSample s) =>
            Mathf.Lerp(LightningPerMinute(s.From), LightningPerMinute(s.To), s.Blend);

        /// <summary>Is there a strike in second <paramref name="second"/> of the plan? Out: where (world XZ around the map centre) and how strong.</summary>
        public static bool StrikeAt(int seed, long second, out Vector3 position, out float strength)
        {
            position = default; strength = 0f;
            if (second < 0) return false;
            var s = Sample(seed, second);
            float perSecond = LightningRate(s) / 60f;
            if (perSecond <= 0f) return false;
            if (Hash01(seed, (int)second, 101) >= perSecond) return false;
            float angle = Hash01(seed, (int)second, 102) * Mathf.PI * 2f;
            float dist = Mathf.Lerp(250f, 2600f, Mathf.Sqrt(Hash01(seed, (int)second, 103)));
            position = new Vector3(Mathf.Cos(angle) * dist, 0f, 15f + Mathf.Sin(angle) * dist);
            strength = Mathf.Lerp(0.55f, 1f, Hash01(seed, (int)second, 104));
            return true;
        }

        /// <summary>Uniform 0..1 from (seed, index, salt): a 32-bit integer hash (no state, identical on every platform).</summary>
        public static float Hash01(int seed, int index, int salt)
        {
            unchecked
            {
                uint h = (uint)seed * 0x9E3779B1u ^ (uint)index * 0x85EBCA77u ^ (uint)salt * 0xC2B2AE3Du;
                h ^= h >> 16; h *= 0x7FEB352Du;
                h ^= h >> 15; h *= 0x846CA68Bu;
                h ^= h >> 16;
                return (h & 0xFFFFFF) / 16777216f;
            }
        }
    }
}
