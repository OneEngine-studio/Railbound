using Railbound.BR;
using UnityEngine;

namespace Railbound.Audio
{
    /// <summary>
    /// The sound of a live match on this machine: the meadow ambience, the hum of the zone wall as the player nears or leaves it,
    /// and the siren when the zone starts to close.
    /// </summary>
    public sealed class MatchSoundscape : MonoBehaviour
    {
        private const float AmbienceVolume = 0.32f;
        private const float HumVolume = 0.55f;
        private const float OutsideVolume = 0.7f;
        private const float HumReach = 40f;
        private const float FadePerSecond = 0.5f;

        private AudioSource ambience, hum;
        private bool wasShrinking;
        private int lastPhase = -1;

        /// <summary>Test aid: how often the siren sounded, and the loops' current volumes.</summary>
        public static int Sirens { get; private set; }
        public static float AmbienceNow { get; private set; }
        public static float HumNow { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Create()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return;   // dedicated server
            var go = new GameObject("[Audio] Match Soundscape");
            DontDestroyOnLoad(go);
            go.AddComponent<MatchSoundscape>();
        }

        private void Awake()
        {
            ambience = Loop("Ambience", "ambience_meadow");
            hum = Loop("Zone Hum", "zone_hum");
        }

        private AudioSource Loop(string label, string clip)
        {
            var go = new GameObject(label);
            go.transform.SetParent(transform, false);
            var s = go.AddComponent<AudioSource>();
            s.clip = GameSfx.Clip(clip);
            s.loop = true;
            s.playOnAwake = false;
            s.spatialBlend = 0f;
            s.volume = 0f;
            AudioRouter.RouteEffect(s);
            return s;
        }

        private void Update()
        {
            var match = BRMatchCoordinator.Instance;
            var cam = Camera.main;
            bool live = match != null && match.IsMatchLive && cam != null;
            var zone = BRZoneManager.Instance;

            float humTarget = 0f;
            if (live && zone != null && zone.CurrentRadius > 0f)
            {
                Vector3 d = cam.transform.position - zone.CurrentCenter;
                float outside = new Vector2(d.x, d.z).magnitude - zone.CurrentRadius;
                humTarget = outside > 0f ? OutsideVolume : HumVolume * Mathf.Clamp01(1f + outside / HumReach);
            }
            // the ground's ambience is far below while the local player is in the plane or falling to it
            var rider = Railbound.Drop.DropRider.Local;
            var dropPhase = rider != null ? rider.Phase : Railbound.Drop.DropPhase.None;
            float height = dropPhase == Railbound.Drop.DropPhase.Aboard ? 0.15f
                         : dropPhase == Railbound.Drop.DropPhase.Freefall ? 0.3f
                         : dropPhase == Railbound.Drop.DropPhase.Parachute ? 0.7f : 1f;
            Fade(ambience, live ? AmbienceVolume * height : 0f);
            Fade(hum, humTarget);
            AmbienceNow = ambience.volume;
            HumNow = hum.volume;

            if (!live || zone == null || zone.PhaseCount <= 0) { wasShrinking = false; lastPhase = -1; return; }
            int phase = zone.CurrentPhaseIndex;
            bool shrinking = zone.IsShrinking;
            if (shrinking && (!wasShrinking || phase != lastPhase) && GameSfx.Play2D("zone_siren", 0.45f)) Sirens++;
            wasShrinking = shrinking;
            lastPhase = phase;
        }

        private static void Fade(AudioSource s, float target)
        {
            if (s.clip == null) return;
            s.volume = Mathf.MoveTowards(s.volume, target, FadePerSecond * Time.unscaledDeltaTime);
            if (s.volume > 0f && !s.isPlaying) s.Play();
            else if (s.volume <= 0f && s.isPlaying) s.Stop();
        }
    }
}
