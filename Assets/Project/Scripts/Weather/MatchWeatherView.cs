using System.Collections.Generic;
using DynamicWeatherSystem;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace Railbound.Weather
{
    /// <summary>
    /// Shows the shared weather on a machine with a screen. HDRP-native: the Dynamic Weather System's own Light/Fog/Sky modules are
    /// URP-only (in this HDRP map they would set a 130,000 lux sun to ~1 lux and write fog/sky settings HDRP ignores), so this view
    /// drives HDRP itself and keeps the package for its data model, ambient loops and audio crossfader.
    /// <list type="bullet">
    /// <item><b>Volumes</b>: one runtime VolumeProfile per kind (fog density, height and colour, sky cloud layer, sky saturation,
    /// exposure, white balance). The "from" kind sits at priority 30 with weight 1 and the "to" kind at 31 with the blend as weight, so
    /// the result is exactly lerp(from, to, blend); MatchLook (40) stays on top.</item>
    /// <item><b>Sun</b>: scaled relative to the map's own intensity (never set in absolute units).</item>
    /// <item><b>Wind</b>: the scene WindZones (trees, grass) scaled from their authored values; rain is carried by the same wind.</item>
    /// <item><b>Rain</b>: camera-following particles at terminal velocity (6.5-9 m/s), drifting with the wind, dying on contact with the
    /// world (particle world collision), so it does not rain inside houses.</item>
    /// <item><b>Lightning</b>: an HDRP directional flash (lux, no shadows) when the shared timeline strikes; the thunder arrives after
    /// distance / 343 m/s and is quieter the farther away the strike was.</item>
    /// <item><b>Ambience</b>: the package's AudioModule crossfades the rain/wind/storm loops; muffled under a roof.</item>
    /// </list>
    /// </summary>
    [DefaultExecutionOrder(100)]
    public class MatchWeatherView : MonoBehaviour
    {
        private const float SpeedOfSound = 343f;   // m/s at 20 °C

        [System.Serializable]
        public struct Look
        {
            public float FogMeanFreePath, FogBaseHeight, FogMaxHeight; public Color FogAlbedo, FogTint;
            // the sky's cloud layer (MAP-2 draws its clouds with HDRP's 2D cloud layer: the project's HDRP assets do not support
            // volumetric clouds). Opacity per channel of HDRP's default cloud map: R cumulus, G stratus, B cirrus.
            public float CloudR, CloudG, CloudB, CloudExposure; public Color CloudTint;
            public float SkySaturation;        // physically based sky colour saturation: grey skies under cloud
            public float CloudDensity, CloudShape, CloudErosion, CloudSunDimmer;
            public float ExposureComp, ExposureLimitMin, FixedExposure, WhiteBalance;
            public float Sun;          // x the map's sun
            public float SunVolumetric; // x the sun's volumetric (fog) contribution: overcast fog is lit by the sky, not the sun
            public float SunDisk;       // x the brightness of the sun's disk and flare in the sky: hidden behind storm cloud
            public float Rain;         // 0..1
            public float RainSpeed;    // m/s
            public float Wind;         // 0..1
            public float WindDir;      // degrees, towards
        }

        [System.Serializable] private class LookTable { public Look[] looks; }

        // Clear matches MAP-2's own authored values (Fog 800 m tinted (0.82, 0.90, 0.96), clouds 0.295 / 0.681, exposure +0.35 with
        // a 7 EV floor and 12.6 EV when fixed, white balance -13), so the battle starts exactly as the map looks without the weather.
        // Under cloud the low morning sun must not tint the world: the sky is desaturated and the fog (which takes its colour from
        // the blue sky) is tinted back towards grey,
        // the fog is lit by the sky rather than the sun, and the auto-exposure floor drops so a storm is dark but still readable.
        private static readonly Color MapFogTint = new Color(0.8215557f, 0.899089f, 0.9622642f);
        private static Look[] Looks =
        {
            /* Clear    */ new Look { SunDisk = 1f, FogBaseHeight = -40f, CloudR = 0.03f, CloudG = 0f, CloudB = 0.05f, CloudExposure = 0f, CloudTint = Color.white, FogMeanFreePath = 800f, FogMaxHeight = 300f, FogAlbedo = Color.white, FogTint = MapFogTint, SkySaturation = 1f, CloudDensity = 0.295f, CloudShape = 0.681f, CloudErosion = 1f, CloudSunDimmer = 1f, ExposureComp = 0.35f, ExposureLimitMin = 7f, FixedExposure = 12.604941f, WhiteBalance = -13f, Sun = 1f, SunVolumetric = 1f, Rain = 0f, RainSpeed = 7f, Wind = 0.12f, WindDir = 48f },
            /* Overcast */ new Look { SunDisk = 0.35f, FogBaseHeight = -25f, CloudR = 0.55f, CloudG = 0.95f, CloudB = 0.3f, CloudExposure = -1.1f, CloudTint = new Color(0.8f, 0.82f, 0.85f), FogMeanFreePath = 450f, FogMaxHeight = 300f, FogAlbedo = new Color(0.9f, 0.91f, 0.93f), FogTint = new Color(0.9f, 0.89f, 0.86f), SkySaturation = 0.35f, CloudDensity = 0.55f, CloudShape = 0.45f, CloudErosion = 0.85f, CloudSunDimmer = 0.85f, ExposureComp = 0.4f, ExposureLimitMin = 6.3f, FixedExposure = 11.8f, WhiteBalance = -15f, Sun = 0.38f, SunVolumetric = 0.55f, Rain = 0f, RainSpeed = 7f, Wind = 0.4f, WindDir = 60f },
            /* Fog      */ new Look { SunDisk = 0.25f, FogBaseHeight = 25f, CloudR = 0.25f, CloudG = 0.8f, CloudB = 0.1f, CloudExposure = -0.4f, CloudTint = new Color(0.86f, 0.87f, 0.89f), FogMeanFreePath = 70f, FogMaxHeight = 220f, FogAlbedo = new Color(0.92f, 0.93f, 0.95f), FogTint = new Color(0.88f, 0.9f, 0.93f), SkySaturation = 0.12f, CloudDensity = 0.45f, CloudShape = 0.5f, CloudErosion = 0.9f, CloudSunDimmer = 0.8f, ExposureComp = 0.35f, ExposureLimitMin = 6.3f, FixedExposure = 11.9f, WhiteBalance = -14f, Sun = 0.45f, SunVolumetric = 0.3f, Rain = 0f, RainSpeed = 7f, Wind = 0.08f, WindDir = 30f },
            /* Rain     */ new Look { SunDisk = 0.12f, FogBaseHeight = 0f, CloudR = 0.75f, CloudG = 1f, CloudB = 0.2f, CloudExposure = -2.2f, CloudTint = new Color(0.55f, 0.58f, 0.63f), FogMeanFreePath = 220f, FogMaxHeight = 300f, FogAlbedo = new Color(0.84f, 0.86f, 0.9f), FogTint = new Color(0.92f, 0.84f, 0.72f), SkySaturation = 0.18f, CloudDensity = 0.75f, CloudShape = 0.32f, CloudErosion = 0.8f, CloudSunDimmer = 0.7f, ExposureComp = -0.15f, ExposureLimitMin = 5.8f, FixedExposure = 11.5f, WhiteBalance = -4f, Sun = 0.28f, SunVolumetric = 0.3f, Rain = 0.65f, RainSpeed = 7.5f, Wind = 0.45f, WindDir = 70f },
            /* Storm    */ new Look { SunDisk = 0.03f, FogBaseHeight = 5f, CloudR = 1f, CloudG = 1f, CloudB = 0.1f, CloudExposure = -3.2f, CloudTint = new Color(0.4f, 0.43f, 0.48f), FogMeanFreePath = 150f, FogMaxHeight = 320f, FogAlbedo = new Color(0.78f, 0.8f, 0.84f), FogTint = new Color(0.78f, 0.66f, 0.5f), SkySaturation = 0.12f, CloudDensity = 0.9f, CloudShape = 0.25f, CloudErosion = 0.7f, CloudSunDimmer = 0.55f, ExposureComp = -0.25f, ExposureLimitMin = 5.3f, FixedExposure = 11.1f, WhiteBalance = 0f, Sun = 0.18f, SunVolumetric = 0.2f, Rain = 1f, RainSpeed = 9f, Wind = 0.85f, WindDir = 85f },
        };

        /// <summary>QA only: show this weather instead of the shared one (the look gallery of the env/weather test aid).</summary>
        public static WeatherSample? QaForce;

        /// <summary>QA only: <c>-weatherlooks FILE</c> replaces the look table with a JSON one ({"looks":[5 entries]}), to tune
        /// the looks in a built player without rebuilding it. The file is written back with the active table when it does not exist.</summary>
        private static void LoadLookOverride()
        {
            string[] a = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++)
            {
                if (a[i] != "-weatherlooks") continue;
                string path = a[i + 1];
                try
                {
                    if (!System.IO.File.Exists(path))
                    {
                        System.IO.File.WriteAllText(path, JsonUtility.ToJson(new LookTable { looks = Looks }, true));
                        Debug.Log("[Weather] wrote the look table to " + path);
                        return;
                    }
                    var t = JsonUtility.FromJson<LookTable>(System.IO.File.ReadAllText(path));
                    if (t?.looks != null && t.looks.Length == Looks.Length) { Looks = t.looks; Debug.Log("[Weather] look table from " + path); }
                    else Debug.LogWarning("[Weather] " + path + " needs " + Looks.Length + " looks");
                }
                catch (System.Exception e) { Debug.LogWarning("[Weather] look table " + path + ": " + e.Message); }
                return;
            }
        }

        private MatchWeather weather;
        private MatchWeatherConfig config;

        private Volume fromVolume, toVolume;
        private VolumeProfile[] profiles;

        private Light sun; private float sunBase, sunVolumetricBase; private bool sunFound;
        private HDAdditionalLightData sunData;
        private Color sunTintBase = Color.white, sunFlareBase = Color.white;
        private readonly List<(WindZone zone, float main, float turb, float pulse, float freq)> winds = new List<(WindZone, float, float, float, float)>();

        private ParticleSystem rain;
        private ParticleSystem.EmissionModule rainEmission;
        private ParticleSystem.MainModule rainMain;
        private ParticleSystem.VelocityOverLifetimeModule rainVelocity;
        private Material rainMaterialInstance;
        private const float RainHeight = 16f, RainRadius = 26f, RainMaxRate = 5200f;

        private AudioModule ambience;
        private WeatherStateData[] audioStates;
        private float indoor;            // 0 outside .. 1 under a roof (smoothed)
        private float nextRoofProbe;

        private Light flash;
        private float flashStart = -10f, flashStrength;
        private AudioSource thunderSource;
        private AudioClip thunderClip;
        private readonly List<(float at, float volume, float pitch)> thunders = new List<(float, float, float)>();

        private static readonly Vector2[] Flicker =
        {
            new Vector2(0.00f, 0f), new Vector2(0.03f, 1f), new Vector2(0.10f, 0.15f), new Vector2(0.17f, 0.8f),
            new Vector2(0.26f, 0.1f), new Vector2(0.34f, 0.5f), new Vector2(1f, 0f)
        };

        // ------------------------------------------------------------------ setup
        private void Awake()
        {
            weather = GetComponent<MatchWeather>();
            config = Resources.Load<MatchWeatherConfig>("Weather/MatchWeatherConfig");
            if (config == null) Debug.LogWarning("[Weather] Resources/Weather/MatchWeatherConfig is missing: no rain or ambience.");

            LoadLookOverride();
            profiles = new VolumeProfile[Looks.Length];
            for (int i = 0; i < Looks.Length; i++) profiles[i] = BuildProfile((WeatherKind)i, Looks[i]);
            fromVolume = MakeVolume("[Weather] From", 30f);
            toVolume = MakeVolume("[Weather] To", 31f);

            BuildRain();
            BuildAmbience();
            BuildLightning();
            weather.Strike += OnStrike;
        }

        private void OnDestroy()
        {
            if (weather != null) weather.Strike -= OnStrike;
            if (sunFound && sun != null) sun.intensity = sunBase;
            if (sunFound && sunData != null) { sunData.volumetricDimmer = sunVolumetricBase; sunData.surfaceTint = sunTintBase; sunData.flareTint = sunFlareBase; }
            foreach (var w in winds)
                if (w.zone != null) { w.zone.windMain = w.main; w.zone.windTurbulence = w.turb; w.zone.windPulseMagnitude = w.pulse; w.zone.windPulseFrequency = w.freq; }
            if (profiles != null) foreach (var p in profiles) if (p != null) Destroy(p);
            if (rainMaterialInstance != null) Destroy(rainMaterialInstance);
            if (audioStates != null) foreach (var s in audioStates) if (s != null) Destroy(s);
            if (thunderClip != null) Destroy(thunderClip);
        }

        private Volume MakeVolume(string name, float priority)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var v = go.AddComponent<Volume>();
            v.isGlobal = true;
            v.priority = priority;
            v.weight = 0f;
            return v;
        }

        private static VolumeProfile BuildProfile(WeatherKind kind, Look l)
        {
            var p = ScriptableObject.CreateInstance<VolumeProfile>();
            p.name = "Weather_" + kind;
            var fog = p.Add<Fog>();
            fog.meanFreePath.Override(l.FogMeanFreePath);
            // Bad weather shows fog on every machine, even with the player's Fog setting off: otherwise that setting would see
            // through fog and rain (an unfair advantage). Plain fog costs next to nothing; volumetric fog still follows the setting.
            // Clear leaves the setting alone.
            if (kind != WeatherKind.Clear) fog.enabled.Override(true);
            fog.baseHeight.Override(l.FogBaseHeight);
            fog.maximumHeight.Override(l.FogMaxHeight);
            fog.albedo.Override(l.FogAlbedo);
            fog.tint.Override(l.FogTint);
            var sky = p.Add<PhysicallyBasedSky>();
            sky.colorSaturation.Override(l.SkySaturation);
            var layer = p.Add<CloudLayer>();
            layer.layerA.opacityR.Override(l.CloudR);
            layer.layerA.opacityG.Override(l.CloudG);
            layer.layerA.opacityB.Override(l.CloudB);
            layer.layerA.exposure.Override(l.CloudExposure);
            layer.layerA.tint.Override(l.CloudTint);
            // volumetric clouds too, for a quality level that supports them
            var clouds = p.Add<VolumetricClouds>();
            clouds.densityMultiplier.Override(l.CloudDensity);
            clouds.shapeFactor.Override(l.CloudShape);
            clouds.erosionFactor.Override(l.CloudErosion);
            clouds.sunLightDimmer.Override(l.CloudSunDimmer);
            var exposure = p.Add<Exposure>();
            exposure.compensation.Override(l.ExposureComp);
            exposure.limitMin.Override(l.ExposureLimitMin);
            exposure.fixedExposure.Override(l.FixedExposure);   // used only when the player picked fixed exposure
            var wb = p.Add<WhiteBalance>();
            wb.temperature.Override(l.WhiteBalance);
            return p;
        }

        private void BuildRain()
        {
            var go = new GameObject("[Weather] Rain");
            go.transform.SetParent(transform, false);
            rain = go.AddComponent<ParticleSystem>();
            rain.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            rainMain = rain.main;
            rainMain.loop = true;
            rainMain.playOnAwake = false;
            rainMain.simulationSpace = ParticleSystemSimulationSpace.World;
            rainMain.startSpeed = 0f;
            rainMain.startSize = new ParticleSystem.MinMaxCurve(0.018f, 0.03f);
            rainMain.startColor = new Color(0.75f, 0.8f, 0.88f, 0.35f);
            rainMain.gravityModifier = 0f;   // drops fall at terminal velocity: constant speed, set below
            rainMain.maxParticles = 7000;
            rainMain.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;

            rainEmission = rain.emission;
            rainEmission.rateOverTime = 0f;

            var shape = rain.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(RainRadius * 2f, 0.5f, RainRadius * 2f);

            rainVelocity = rain.velocityOverLifetime;
            rainVelocity.enabled = true;
            rainVelocity.space = ParticleSystemSimulationSpace.World;

            // drops end where they hit the world: roofs, walls, terrain (no rain inside the houses)
            var col = rain.collision;
            col.enabled = true;
            col.type = ParticleSystemCollisionType.World;
            col.mode = ParticleSystemCollisionMode.Collision3D;
            col.quality = ParticleSystemCollisionQuality.Medium;
            col.lifetimeLoss = 1f;
            col.bounce = 0f;
            col.dampen = 1f;
            col.radiusScale = 0.2f;
            col.maxCollisionShapes = 128;
            col.collidesWith = ~LayerMask.GetMask("Ignore Raycast", "UI");

            var r = go.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Stretch;
            r.velocityScale = 0.045f;
            r.lengthScale = 2f;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            if (config != null && config.rainMaterial != null)
            {
                rainMaterialInstance = new Material(config.rainMaterial);
                r.sharedMaterial = rainMaterialInstance;
            }
            else r.enabled = false;   // never draw a wrong (pink) default material
        }

        private void BuildAmbience()
        {
            var go = new GameObject("[Weather] Ambience");
            go.transform.SetParent(transform, false);
            ambience = go.AddComponent<AudioModule>();   // the package's crossfader (two looping 2D sources)
            audioStates = new WeatherStateData[Looks.Length];
            for (int i = 0; i < Looks.Length; i++)
            {
                var s = ScriptableObject.CreateInstance<WeatherStateData>();
                s.name = s.stateName = ((WeatherKind)i).ToString();
                switch ((WeatherKind)i)
                {
                    case WeatherKind.Overcast: s.ambientClip = config ? config.windLoop : null; s.ambientVolume = 0.28f; break;
                    case WeatherKind.Fog: s.ambientClip = config ? config.windLoop : null; s.ambientVolume = 0.12f; break;
                    case WeatherKind.Rain: s.ambientClip = config ? config.rainLoop : null; s.ambientVolume = 0.5f; break;
                    case WeatherKind.Storm: s.ambientClip = config ? config.stormLoop : null; s.ambientVolume = 0.6f; break;
                    default: s.ambientClip = null; s.ambientVolume = 0f; break;
                }
                audioStates[i] = s;
            }
            foreach (var src in go.GetComponentsInChildren<AudioSource>(true)) Railbound.Audio.AudioRouter.RouteEffect(src);
        }

        private void BuildLightning()
        {
            var go = new GameObject("[Weather] Lightning");
            go.transform.SetParent(transform, false);
            flash = go.AddComponent<Light>();
            flash.type = LightType.Directional;
            flash.shadows = LightShadows.None;
            flash.color = new Color(0.8f, 0.87f, 1f);
            flash.intensity = 0f;
            flash.enabled = false;
            go.AddComponent<HDAdditionalLightData>();

            var audioGo = new GameObject("[Weather] Thunder");
            audioGo.transform.SetParent(transform, false);
            thunderSource = audioGo.AddComponent<AudioSource>();
            thunderSource.playOnAwake = false;
            thunderSource.loop = false;
            thunderSource.spatialBlend = 0f;   // a rumble from the whole sky
            Railbound.Audio.AudioRouter.RouteEffect(thunderSource);
            thunderClip = ThunderSynth.Create();
        }

        // ------------------------------------------------------------------ per frame
        private void LateUpdate()
        {
            var s = QaForce ?? weather.Current;
            Look a = Looks[(int)s.From], b = Looks[(int)s.To];
            float t = s.Blend;

            fromVolume.sharedProfile = profiles[(int)s.From];
            fromVolume.weight = 1f;
            toVolume.sharedProfile = profiles[(int)s.To];
            toVolume.weight = s.From == s.To ? 0f : t;

            ApplySun(Mathf.Lerp(a.Sun, b.Sun, t), Mathf.Lerp(a.SunVolumetric, b.SunVolumetric, t), Mathf.Lerp(a.SunDisk, b.SunDisk, t));
            float wind = Mathf.Lerp(a.Wind, b.Wind, t);
            float windDir = Mathf.LerpAngle(a.WindDir, b.WindDir, t);
            ApplyWind(wind);

            var cam = ActiveCamera();
            ProbeRoof(cam);
            ApplyRain(cam, Mathf.Lerp(a.Rain, b.Rain, t), Mathf.Lerp(a.RainSpeed, b.RainSpeed, t), wind, windDir);
            ApplyAmbience(s);
            UpdateFlash(cam);
            UpdateThunder();
        }

        private void ApplySun(float scale, float volumetric, float disk)
        {
            if (!sunFound)
            {
                sun = RenderSettings.sun;
                if (sun == null || sun.type != LightType.Directional)
                    foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None))
                        if (l.type == LightType.Directional && l != flash && l.isActiveAndEnabled) { sun = l; break; }
                if (sun == null) return;
                sunBase = sun.intensity;
                sunData = sun.GetComponent<HDAdditionalLightData>();
                if (sunData != null) { sunVolumetricBase = sunData.volumetricDimmer; sunTintBase = sunData.surfaceTint; sunFlareBase = sunData.flareTint; }
                sunFound = true;
            }
            if (sun == null) return;
            sun.intensity = sunBase * scale;
            if (sunData != null)
            {
                sunData.volumetricDimmer = sunVolumetricBase * volumetric;
                sunData.surfaceTint = sunTintBase * disk;
                sunData.flareTint = sunFlareBase * disk;
            }
        }

        private void ApplyWind(float wind)
        {
            if (winds.Count == 0)
                foreach (var z in FindObjectsByType<WindZone>(FindObjectsSortMode.None))
                    winds.Add((z, z.windMain, z.windTurbulence, z.windPulseMagnitude, z.windPulseFrequency));
            float k = Mathf.Lerp(0.6f, 3.2f, wind);
            foreach (var w in winds)
            {
                if (w.zone == null) continue;
                w.zone.windMain = w.main * k;
                w.zone.windTurbulence = w.turb * Mathf.Lerp(0.6f, 3f, wind);
                w.zone.windPulseMagnitude = w.pulse * Mathf.Lerp(0.8f, 2.5f, wind);
                w.zone.windPulseFrequency = w.freq * Mathf.Lerp(0.8f, 2f, wind);
            }
        }

        private static Camera ActiveCamera()
        {
            var cam = Camera.main;
            if (cam != null && cam.isActiveAndEnabled) return cam;
            foreach (var c in Camera.allCameras) if (c.isActiveAndEnabled && c.targetTexture == null) return c;
            return null;
        }

        private void ApplyRain(Camera cam, float intensity, float speed, float wind, float windDir)
        {
            if (rain == null) return;
            if (intensity <= 0.002f || cam == null)
            {
                rainEmission.rateOverTime = 0f;
                return;
            }
            float rad = windDir * Mathf.Deg2Rad;
            var windVec = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad)) * (wind * 7f);   // horizontal drift of the drops, m/s
            speed = Mathf.Max(3f, speed);
            float fall = RainHeight / speed;
            // spawn upwind so the drops reach the camera, at the height the fall time needs
            rain.transform.position = cam.transform.position - windVec * fall * 0.5f + Vector3.up * RainHeight;
            rainVelocity.x = new ParticleSystem.MinMaxCurve(windVec.x);
            rainVelocity.y = new ParticleSystem.MinMaxCurve(-speed);
            rainVelocity.z = new ParticleSystem.MinMaxCurve(windVec.z);
            rainMain.startLifetime = new ParticleSystem.MinMaxCurve(fall * 1.1f, fall * 1.5f);
            rainEmission.rateOverTime = intensity * RainMaxRate;
            if (rainMaterialInstance != null)
            {
                var c = new Color(0.72f, 0.78f, 0.86f, Mathf.Lerp(0.18f, 0.32f, intensity));
                if (rainMaterialInstance.HasProperty("_UnlitColor")) rainMaterialInstance.SetColor("_UnlitColor", c);
            }
            if (!rain.isPlaying) rain.Play();
        }

        private void ProbeRoof(Camera cam)
        {
            if (cam != null && Time.unscaledTime >= nextRoofProbe)
            {
                nextRoofProbe = Time.unscaledTime + 0.25f;
                bool covered = Physics.Raycast(cam.transform.position + Vector3.up * 0.3f, Vector3.up, 25f, ~LayerMask.GetMask("Ignore Raycast", "UI"), QueryTriggerInteraction.Ignore);
                targetIndoor = covered ? 1f : 0f;
            }
            indoor = Mathf.MoveTowards(indoor, targetIndoor, Time.deltaTime * 2f);
        }
        private float targetIndoor;

        private void ApplyAmbience(WeatherSample s)
        {
            if (ambience == null || audioStates == null) return;
            ambience.Blend(audioStates[(int)s.From], audioStates[(int)s.To], s.Blend);
            // under a roof the rain and wind are heard through it: quieter
            foreach (var src in ambience.GetComponentsInChildren<AudioSource>())
            {
                if (src.outputAudioMixerGroup == null) Railbound.Audio.AudioRouter.RouteEffect(src);
                src.volume *= Mathf.Lerp(1f, 0.45f, indoor);
            }
        }

        // ------------------------------------------------------------------ lightning
        private void OnStrike(Vector3 groundPos, float strength, long second)
        {
            var cam = ActiveCamera();
            Vector3 listener = cam != null ? cam.transform.position : Vector3.zero;
            // the bolt: from the cloud base down to the strike point; the light comes from there
            var sky = groundPos + Vector3.up * 900f;
            flash.transform.rotation = Quaternion.LookRotation((listener - sky).normalized, Vector3.up);
            flashStart = Time.time;
            flashStrength = strength;

            float distance = Vector3.Distance(new Vector3(groundPos.x, listener.y, groundPos.z), listener);
            float delay = distance / SpeedOfSound;                                   // light is instant, sound is not
            float volume = Mathf.Clamp01(1.15f - distance / 3200f) * strength;      // farther = quieter
            float pitch = Mathf.Lerp(1.05f, 0.82f, Mathf.InverseLerp(250f, 2600f, distance));   // far thunder is a low rumble
            thunders.Add((Time.time + delay, volume, pitch));
        }

        private void UpdateFlash(Camera cam)
        {
            if (flash == null) return;
            float u = (Time.time - flashStart) / 0.5f;
            if (u < 0f || u >= 1f)
            {
                if (flash.enabled) { flash.intensity = 0f; flash.enabled = false; }
                return;
            }
            float f = 0f;
            for (int i = 1; i < Flicker.Length; i++)
                if (u <= Flicker[i].x) { f = Mathf.Lerp(Flicker[i - 1].y, Flicker[i].y, Mathf.InverseLerp(Flicker[i - 1].x, Flicker[i].x, u)); break; }
            flash.enabled = true;
            flash.intensity = 70000f * flashStrength * f;   // lux: a near strike outshines the storm-dimmed sun several times over
        }

        private void UpdateThunder()
        {
            for (int i = thunders.Count - 1; i >= 0; i--)
            {
                if (Time.time < thunders[i].at) continue;
                if (thunderSource != null && thunderClip != null && thunders[i].volume > 0.02f)
                {
                    thunderSource.pitch = thunders[i].pitch;
                    thunderSource.PlayOneShot(thunderClip, thunders[i].volume * Mathf.Lerp(1f, 0.7f, indoor));
                }
                thunders.RemoveAt(i);
            }
        }

        /// <summary>Procedural thunder (crack + rolling brown-noise rumble), so no thunder sample has to ship.</summary>
        private static class ThunderSynth
        {
            public static AudioClip Create()
            {
                const int rate = 22050; const float length = 5f;
                int n = Mathf.CeilToInt(rate * length);
                var data = new float[n];
                var rng = new System.Random(4242);
                float brown = 0f, low = 0f, peak = 0f;
                var rollT = new float[5]; var rollA = new float[5];
                for (int r = 0; r < rollT.Length; r++) { rollT[r] = 0.25f + (float)rng.NextDouble() * 3f; rollA[r] = 0.35f + (float)rng.NextDouble() * 0.65f; }
                for (int i = 0; i < n; i++)
                {
                    float time = i / (float)rate;
                    float white = (float)(rng.NextDouble() * 2.0 - 1.0);
                    brown = (brown + white * 0.02f) * 0.998f;
                    low += (brown - low) * 0.07f;
                    float crack = time < 0.15f ? white * (1f - time / 0.15f) * 0.3f : 0f;
                    float env = Mathf.Clamp01(time / 0.06f) * Mathf.Exp(-time * 0.85f);
                    for (int r = 0; r < rollT.Length; r++)
                    {
                        float d = (time - rollT[r]) / 0.5f;
                        env += rollA[r] * Mathf.Exp(-d * d) * Mathf.Exp(-time * 0.45f);
                    }
                    float tail = Mathf.Clamp01((length - time) / 0.7f);
                    float s = (low * 9f * env + crack) * tail;
                    data[i] = s;
                    peak = Mathf.Max(peak, Mathf.Abs(s));
                }
                float gain = peak > 0f ? 0.9f / peak : 1f;
                for (int i = 0; i < n; i++) data[i] *= gain;
                var clip = AudioClip.Create("Weather_Thunder", n, 1, rate, false);
                clip.SetData(data, 0);
                return clip;
            }
        }
    }
}
