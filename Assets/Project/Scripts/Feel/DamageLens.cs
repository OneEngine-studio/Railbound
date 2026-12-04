using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace Railbound.Feel
{
    /// <summary>
    /// The lens reacting to a hit: a short pulse of colour fringing and a slight squeeze of the picture, stronger for harder hits,
    /// gone within half a second. Done with its own post-processing volume, whose weight is zero between hits.
    /// </summary>
    public sealed class DamageLens : MonoBehaviour
    {
        private const float Seconds = 0.5f;
        private const float Aberration = 0.85f;
        private const float Distortion = -0.18f;

        private static DamageLens instance;
        private Volume volume;
        private VolumeProfile profile;
        private float strength;

        /// <summary>Test aid: pulses since start, and the volume's weight now.</summary>
        public static int Pulses { get; private set; }
        public static float WeightNow => instance != null && instance.volume != null ? instance.volume.weight : 0f;

        public static void Pulse(float amount)
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) return;
            if (instance == null)
            {
                var go = new GameObject("[Feel] Damage Lens");
                DontDestroyOnLoad(go);
                instance = go.AddComponent<DamageLens>();
                instance.Build();
            }
            instance.strength = Mathf.Max(instance.strength, Mathf.Clamp01(amount));
            instance.volume.weight = instance.strength;
            Pulses++;
        }

        private void Build()
        {
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.Add<ChromaticAberration>().intensity.Override(Aberration);
            profile.Add<LensDistortion>().intensity.Override(Distortion);
            volume = gameObject.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 200f;
            volume.weight = 0f;
            volume.sharedProfile = profile;
        }

        private void Update()
        {
            if (volume == null || strength <= 0f) return;
            strength = Mathf.MoveTowards(strength, 0f, Time.unscaledDeltaTime / Seconds);
            volume.weight = strength;
        }

        private void OnDestroy() { if (profile != null) Destroy(profile); }
    }
}
