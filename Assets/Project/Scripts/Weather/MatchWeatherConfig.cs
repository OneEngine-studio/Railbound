using UnityEngine;

namespace Railbound.Weather
{
    /// <summary>
    /// Assets the match weather uses (Resources/Weather/MatchWeatherConfig): the Dynamic Weather System's ambient loops and the
    /// HDRP rain material. Built by Railbound/Weather/Build Weather Assets so the material's HDRP keywords are validated in the
    /// editor (a material made at runtime could miss its shader variant in a build).
    /// </summary>
    public class MatchWeatherConfig : ScriptableObject
    {
        [Header("Ambient loops (Assets/DynamicWeatherSystem/Audio)")]
        public AudioClip rainLoop;
        public AudioClip windLoop;
        public AudioClip stormLoop;

        [Header("Precipitation")]
        public Material rainMaterial;
    }
}
