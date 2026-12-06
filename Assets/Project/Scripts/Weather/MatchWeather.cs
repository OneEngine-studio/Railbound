using System;
using Railbound.BR;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Railbound.Weather
{
    /// <summary>
    /// Runs the match weather on MAP-2, on every peer.
    /// <list type="bullet">
    /// <item>The server picks a <see cref="WeatherPlanData"/> when the battle begins (<c>BRMatchCoordinator.StartWeather</c>) and
    /// replicates it; nobody else ever decides weather.</item>
    /// <item>Every peer evaluates <see cref="WeatherTimeline"/> at the shared server clock (<c>DropDirector.Now</c>), so the server
    /// log and every client agree on the state, the blend and each lightning strike.</item>
    /// <item>Machines with a screen add <see cref="MatchWeatherView"/> (HDRP volumes, sun, wind, rain, lightning, thunder, ambience).
    /// A headless server only keeps the timeline (and logs it for QA).</item>
    /// </list>
    /// Weather is visual and audible only: it changes no damage, movement or hit rule, so it adds no server cost and stays fair.
    /// Off switch: <c>-noweather</c>.
    /// </summary>
    public class MatchWeather : MonoBehaviour
    {
        public const string SceneName = "MAP-2";
        public static MatchWeather Instance { get; private set; }

        public WeatherPlanData Plan { get; private set; }
        public WeatherSample Current { get; private set; }
        public double TimelineSeconds { get; private set; }
        /// <summary>Raised on every peer for each lightning strike: world position (ground level) and strength.</summary>
        public event Action<Vector3, float, long> Strike;

        private long lastStrikeSecond = long.MinValue;
        private int lastLoggedSegment = -1;
        private WeatherKind lastLoggedDominant;
        private float nextLog;

        // ------------------------------------------------------------------ install
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name != SceneName || Disabled || Instance != null) return;
            var go = new GameObject("[Weather] Match Weather");
            SceneManager.MoveGameObjectToScene(go, scene);
            go.AddComponent<MatchWeather>();
        }

        public static bool Disabled => HasArg("-noweather");

        private static bool Headless =>
            Application.isBatchMode || SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null;

        /// <summary>A new plan (server / offline authority). QA: <c>-weatherseed N</c>, <c>-weatherrate X</c> (timeline speed).</summary>
        public static WeatherPlanData NewPlan(uint id)
        {
            int seed = IntArg("-weatherseed", 0);
            if (seed == 0) seed = Mathf.Max(1, (int)((uint)Guid.NewGuid().GetHashCode() & 0x7FFFFFFF));
            float rate = Mathf.Clamp(FloatArg("-weatherrate", 1f), 0.1f, 60f);
            return new WeatherPlanData { Seed = seed, Start = Railbound.Drop.DropDirector.Now, Rate = rate, Id = id, Valid = 1 };
        }

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            if (!Headless) gameObject.AddComponent<MatchWeatherView>();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            var coord = BRMatchCoordinator.Instance;
            var plan = coord != null ? coord.WeatherPlan : default;
            if (!plan.Equals(Plan))
            {
                Plan = plan;
                lastStrikeSecond = long.MinValue;
                lastLoggedSegment = -1;
                if (plan.IsValid) Debug.Log($"[Weather] following {plan} (server now {Railbound.Drop.DropDirector.Now:F2})");
            }

            if (!plan.IsValid)
            {
                Current = new WeatherSample { From = WeatherKind.Clear, To = WeatherKind.Clear };
                TimelineSeconds = 0;
                return;
            }

            TimelineSeconds = plan.SecondsAt(Railbound.Drop.DropDirector.Now);
            Current = WeatherTimeline.Sample(plan.Seed, TimelineSeconds);
            RaiseStrikes(plan);
            LogState();
        }

        /// <summary>Every whole timeline second that passed since the last frame gets its (deterministic) strike check.</summary>
        private void RaiseStrikes(WeatherPlanData plan)
        {
            long now = (long)Math.Floor(TimelineSeconds);
            if (lastStrikeSecond == long.MinValue || now - lastStrikeSecond > 5) lastStrikeSecond = now;   // joined late / hitch: no replay
            while (lastStrikeSecond < now)
            {
                lastStrikeSecond++;
                if (!WeatherTimeline.StrikeAt(plan.Seed, lastStrikeSecond, out var pos, out float strength)) continue;
                Debug.Log($"[Weather] strike s={lastStrikeSecond} at ({pos.x:F0}, {pos.z:F0}) strength={strength:F2}");
                Strike?.Invoke(pos, strength, lastStrikeSecond);
            }
        }

        private void LogState()
        {
            var c = Current;
            bool changed = c.Segment != lastLoggedSegment || c.Dominant != lastLoggedDominant;
            if (!changed && Time.unscaledTime < nextLog) return;
            nextLog = Time.unscaledTime + 30f;
            lastLoggedSegment = c.Segment;
            lastLoggedDominant = c.Dominant;
            Debug.Log($"[Weather] t={TimelineSeconds:F1}s segment={c.Segment} state={c} lightning={WeatherTimeline.LightningRate(c):F1}/min");
        }

        // ------------------------------------------------------------------ args
        private static bool HasArg(string name)
        {
            foreach (var a in System.Environment.GetCommandLineArgs())
                if (string.Equals(a, name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static string ArgValue(string name)
        {
            var args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            return null;
        }

        private static int IntArg(string name, int fallback) => int.TryParse(ArgValue(name), out int v) ? v : fallback;

        private static float FloatArg(string name, float fallback) =>
            float.TryParse(ArgValue(name), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float v) ? v : fallback;
    }
}
