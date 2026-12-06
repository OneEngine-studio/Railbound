#if UNITY_EDITOR
using System.IO;
using Railbound.Weather;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Railbound.Editor
{
    /// <summary>
    /// Builds the match weather's assets: Resources/Weather/MatchWeatherConfig (the Dynamic Weather System's ambient loops and an
    /// HDRP rain material with editor-validated keywords) and sets the loops' import settings (Vorbis, streamed: the three loops
    /// are 43 MB of WAV). Batchmode: -executeMethod Railbound.Editor.WeatherAssetsBuilder.Build
    /// Railbound.Editor.WeatherAssetsBuilder.BuildEverything also rebuilds the env props and their MAP-2 layout.
    /// </summary>
    public static class WeatherAssetsBuilder
    {
        private const string ArtDir = "Assets/Project/Art/Weather";
        private const string ConfigPath = "Assets/Project/Resources/Weather/MatchWeatherConfig.asset";
        private const string AudioDir = "Assets/DynamicWeatherSystem/Audio";

        [MenuItem("Railbound/Weather/Build Weather Assets")]
        public static void Build()
        {
            Directory.CreateDirectory(ArtDir);
            Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath));

            foreach (var clip in new[] { "low_rain_loop", "wind_loop", "storm-wind-loop" })
            {
                var imp = AssetImporter.GetAtPath($"{AudioDir}/{clip}.wav") as AudioImporter;
                if (imp == null) { Debug.LogWarning("[WeatherAssets] missing " + clip); continue; }
                imp.forceToMono = false;
                imp.loadInBackground = true;
                imp.defaultSampleSettings = new AudioImporterSampleSettings
                {
                    loadType = AudioClipLoadType.Streaming,
                    compressionFormat = AudioCompressionFormat.Vorbis,
                    quality = 0.55f,
                    sampleRateSetting = AudioSampleRateSetting.OptimizeSampleRate,
                };
                imp.SaveAndReimport();
            }

            // rain streak: a soft vertical line, bright in the middle (stretched along the drop's velocity by the renderer)
            string texPath = ArtDir + "/RainStreak.png";
            var tex = new Texture2D(16, 64, TextureFormat.RGBA32, false);
            for (int y = 0; y < 64; y++)
                for (int x = 0; x < 16; x++)
                {
                    float u = Mathf.Abs((x + 0.5f) / 16f - 0.5f) * 2f;
                    float v = Mathf.Abs((y + 0.5f) / 64f - 0.5f) * 2f;
                    float a = Mathf.Clamp01(1f - u) * Mathf.Clamp01(1f - v * v);
                    a = a * a * (3f - 2f * a);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            File.WriteAllBytes(texPath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(texPath);
            var ti = (TextureImporter)AssetImporter.GetAtPath(texPath);
            ti.textureType = TextureImporterType.Default;
            ti.alphaSource = TextureImporterAlphaSource.FromInput;
            ti.alphaIsTransparency = true;
            ti.wrapMode = TextureWrapMode.Clamp;
            ti.mipmapEnabled = true;
            ti.SaveAndReimport();
            var streak = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);

            string matPath = ArtDir + "/Weather_Rain.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null) { mat = new Material(Shader.Find("HDRP/Unlit")); AssetDatabase.CreateAsset(mat, matPath); }
            mat.shader = Shader.Find("HDRP/Unlit");
            mat.SetTexture("_UnlitColorMap", streak);
            mat.SetColor("_UnlitColor", new Color(0.72f, 0.78f, 0.86f, 0.28f));
            mat.SetFloat("_SurfaceType", 1f);          // transparent
            mat.SetFloat("_BlendMode", 0f);            // alpha
            mat.SetFloat("_DoubleSidedEnable", 1f);
            mat.SetFloat("_ZWrite", 0f);
            mat.SetFloat("_TransparentZWrite", 0f);
            mat.SetFloat("_EnableFogOnTransparent", 1f);   // far rain fades into the fog like everything else
            mat.renderQueue = (int)RenderQueue.Transparent;
            UnityEditor.Rendering.HighDefinition.HDShaderUtils.ResetMaterialKeywords(mat);
            EditorUtility.SetDirty(mat);

            var cfg = AssetDatabase.LoadAssetAtPath<MatchWeatherConfig>(ConfigPath);
            if (cfg == null) { cfg = ScriptableObject.CreateInstance<MatchWeatherConfig>(); AssetDatabase.CreateAsset(cfg, ConfigPath); }
            cfg.rainLoop = AssetDatabase.LoadAssetAtPath<AudioClip>($"{AudioDir}/low_rain_loop.wav");
            cfg.windLoop = AssetDatabase.LoadAssetAtPath<AudioClip>($"{AudioDir}/wind_loop.wav");
            cfg.stormLoop = AssetDatabase.LoadAssetAtPath<AudioClip>($"{AudioDir}/storm-wind-loop.wav");
            cfg.rainMaterial = mat;
            EditorUtility.SetDirty(cfg);
            AssetDatabase.SaveAssets();
            Debug.Log($"[WeatherAssets] config: rain={(cfg.rainLoop != null)} wind={(cfg.windLoop != null)} storm={(cfg.stormLoop != null)} material={mat.shader.name}");
        }

        /// <summary>Weather assets, env prop prefabs and the MAP-2 prop layout, in that order (batchmode entry point).</summary>
        public static void BuildEverything()
        {
            Build();
            EnvPropsBuilder.BuildAll();
            EnvPropsPlanner.PlanMap2();
        }
    }
}
#endif
