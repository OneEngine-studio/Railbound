using UnityEngine;

namespace Railbound.Feel
{
    /// <summary>
    /// Dust kicked up from the ground: a dirt puff where a bullet hits the ground, a ring of dust where a character lands from a jump
    /// or a fall, and a trail behind vehicle wheels on dirt and grass. The map is knee to waist high grass, so the stock impact
    /// effects and bullet holes are hidden in it; these puffs rise above the grass and read from a distance.
    ///
    /// One shared particle system draws every puff (particles are emitted into it, nothing is instantiated per shot). The material uses
    /// the project's HDRP particle shader (HDRP/Particles/Unlit: it takes the particles' colour and fade; the bullet hit and vehicle
    /// smoke materials keep it in every build) with a soft round texture made in code.
    /// Clients only: a headless server draws nothing.
    /// </summary>
    public static class GroundFx
    {
        private const float MaxDistance = 140f;   // puffs further than this from the camera are not drawn

        private static ParticleSystem system;
        private static Material dustMaterial, glowMaterial;
        private static Texture2D soft;
        private static bool failed;

        /// <summary>Test aid: puffs emitted since the start (impacts, landings, wheel dust).</summary>
        public static int Impacts, Landings, WheelPuffs;
        public static string UsedShader = "";

        /// <summary>The storm wall's material: only a fallback base, if the particle shader is missing (it is stock HDRP/Unlit, which
        /// ignores vertex colour). Set by the zone manager.</summary>
        public static Material Source;

        private static bool HasScreen => SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null && !Application.isBatchMode;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Hook()
        {
            JUTPS.FX.SurfaceFX.GroundImpact = Impact;
        }

        /// <summary>A soft round spot, white, alpha falling off to the edge.</summary>
        public static Texture2D SoftTexture
        {
            get
            {
                if (soft != null) return soft;
                const int n = 64;
                soft = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "Soft Spot (runtime)", wrapMode = TextureWrapMode.Clamp };
                var px = new Color32[n * n];
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                        float d = Mathf.Sqrt(dx * dx + dy * dy);
                        float a = Mathf.Clamp01(1f - d);
                        a = a * a * (3f - 2f * a);
                        px[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                    }
                soft.SetPixels32(px);
                soft.Apply(false, true);
                return soft;
            }
        }

        /// <summary>A copy of the particle material: alpha blended (dust) or additive (glow).</summary>
        public static Material MakeMaterial(string name, bool additive, Texture texture)
        {
            var shader = Shader.Find("HDRP/Particles/Unlit");
            Material m;
            if (shader != null)
            {
                m = new Material(shader) { name = name, renderQueue = 3000 };
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", 1f);
                if (m.HasProperty("_AlphaSrcBlend")) m.SetFloat("_AlphaSrcBlend", 1f);
                if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
                if (m.HasProperty("_CullMode")) m.SetFloat("_CullMode", 0f);
                if (m.HasProperty("_EnableFogOnTransparent")) m.SetFloat("_EnableFogOnTransparent", 0f);
            }
            else if (Source != null) m = new Material(Source) { name = name };
            else return null;
            UsedShader = m.shader.name;
            if (m.HasProperty("_UseVertexColor")) m.SetFloat("_UseVertexColor", 1f);
            if (m.HasProperty("_UnlitColor")) m.SetColor("_UnlitColor", Color.white);
            if (m.HasProperty("_UnlitColorMap")) m.SetTexture("_UnlitColorMap", texture);
            if (m.HasProperty("_LuminanceToAlpha")) m.SetFloat("_LuminanceToAlpha", 0f);
            if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", additive ? 1f : 10f);   // One : OneMinusSrcAlpha
            if (m.HasProperty("_AlphaDstBlend")) m.SetFloat("_AlphaDstBlend", additive ? 1f : 10f);
            return m;
        }

        public static Material GlowMaterial
        {
            get
            {
                if (glowMaterial == null) glowMaterial = MakeMaterial("Glow (runtime)", true, SoftTexture);
                return glowMaterial;
            }
        }

        private static ParticleSystem System
        {
            get
            {
                if (system != null) return system;
                if (failed || !HasScreen) return null;
                if (dustMaterial == null) dustMaterial = MakeMaterial("Ground Dust (runtime)", false, SoftTexture);
                if (dustMaterial == null) return null;   // no zone manager yet: try again later

                var go = new GameObject("[FX] Ground Dust");
                Object.DontDestroyOnLoad(go);
                var ps = go.AddComponent<ParticleSystem>();
                ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                var main = ps.main;
                main.loop = false; main.playOnAwake = false;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.maxParticles = 1500;
                main.gravityModifier = 0.12f;
                var emission = ps.emission; emission.enabled = false;
                var shape = ps.shape; shape.enabled = false;
                // dust spreads, slows and thins out
                var size = ps.sizeOverLifetime; size.enabled = true;
                size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.55f), new Keyframe(0.25f, 1f), new Keyframe(1f, 1.9f)));
                var col = ps.colorOverLifetime; col.enabled = true;
                var g = new Gradient();
                g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                          new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.08f), new GradientAlphaKey(0.55f, 0.45f), new GradientAlphaKey(0f, 1f) });
                col.color = g;
                var limit = ps.limitVelocityOverLifetime; limit.enabled = true; limit.limit = 0.4f; limit.dampen = 0.08f;
                var rot = ps.rotationOverLifetime; rot.enabled = true; rot.z = new ParticleSystem.MinMaxCurve(-0.6f, 0.6f);
                var r = go.GetComponent<ParticleSystemRenderer>();
                r.sharedMaterial = dustMaterial;
                r.renderMode = ParticleSystemRenderMode.Billboard;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                r.sortingFudge = 10f;   // behind other transparent effects (muzzle flash, smoke)
                ps.Play();
                system = ps;
                return system;
            }
        }

        private static bool Seen(Vector3 at)
        {
            var cam = Camera.main;
            return cam == null || (at - cam.transform.position).sqrMagnitude < MaxDistance * MaxDistance;
        }

        private static void Emit(ParticleSystem ps, Vector3 at, Vector3 velocity, float size, float life, Color c)
        {
            var e = new ParticleSystem.EmitParams
            {
                position = at,
                velocity = velocity,
                startSize = size,
                startLifetime = life,
                startColor = c,
                rotation = Random.Range(0f, 360f),
                applyShapeToPosition = false,
            };
            ps.Emit(e, 1);
        }

        // ground colours (the shader is unlit: these show about as written)
        // dry dirt is lighter and warmer than the sunlit grass, so a puff stands out from it
        private static readonly Color Dirt = new Color(0.7f, 0.61f, 0.47f, 0.85f);
        private static readonly Color DirtDark = new Color(0.3f, 0.24f, 0.17f, 1f);
        private static readonly Color Stone = new Color(0.66f, 0.65f, 0.62f, 0.7f);

        private static bool OnTerrain(Vector3 at, out Color tint)
        {
            foreach (var c in Physics.OverlapSphere(at, 0.25f, ~0, QueryTriggerInteraction.Ignore))
                if (c is TerrainCollider) { tint = Dirt; return true; }
            tint = Stone;
            return false;
        }

        /// <summary>A bullet hit the ground (or a wall): a puff of dirt above the grass, and a few clods thrown up.</summary>
        public static void Impact(Vector3 at, Vector3 normal)
        {
            if (!HasScreen || !Seen(at)) return;
            var ps = System;
            if (ps == null) return;
            if (normal.sqrMagnitude < 0.01f) normal = Vector3.up;
            normal.Normalize();
            bool dirt = OnTerrain(at, out Color tint);
            float scale = dirt ? 1f : 0.55f;
            for (int i = 0; i < 5; i++)
            {
                Vector3 v = (normal * Random.Range(1.2f, 3.2f) + Random.insideUnitSphere * 0.7f + Vector3.up * 0.9f) * scale;
                Emit(ps, at + normal * 0.08f, v, Random.Range(0.3f, 0.55f) * scale, Random.Range(0.8f, 1.2f), tint);
            }
            if (dirt)
                for (int i = 0; i < 4; i++)
                {
                    Vector3 v = normal * Random.Range(3f, 5.5f) + Random.insideUnitSphere * 1.6f;
                    Emit(ps, at + normal * 0.05f, v, Random.Range(0.07f, 0.13f), Random.Range(0.45f, 0.7f), DirtDark);
                }
            Impacts++;
        }

        /// <summary>A character landed (hard: 0 a hop, 1 a long fall): dust rolls out along the ground.</summary>
        public static void Landing(Vector3 feet, float hard)
        {
            if (!HasScreen || !Seen(feet)) return;
            var ps = System;
            if (ps == null) return;
            OnTerrain(feet, out Color tint);
            int n = Mathf.RoundToInt(Mathf.Lerp(10f, 22f, hard));
            float speed = Mathf.Lerp(1.4f, 3.2f, hard);
            for (int i = 0; i < n; i++)
            {
                float a = (i + Random.value * 0.6f) / n * Mathf.PI * 2f;
                Vector3 dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                Vector3 v = dir * speed * Random.Range(0.7f, 1.15f) + Vector3.up * Random.Range(0.35f, 0.9f);
                Color c = tint; c.a *= Mathf.Lerp(0.6f, 1f, hard);
                Emit(ps, feet + dir * 0.25f + Vector3.up * 0.3f, v, Random.Range(0.5f, 0.85f) * Mathf.Lerp(0.85f, 1.25f, hard), Random.Range(1f, 1.5f), c);
            }
            Landings++;
        }

        /// <summary>A wheel rolling on the ground at this speed (km/h). Called every frame per wheel; emits at a rate that grows with
        /// speed and slip. <paramref name="carry"/> keeps the fraction of a puff between frames.</summary>
        public static void Wheel(Vector3 contact, Vector3 vehicleVelocity, float speedKmh, float slip, float dt, ref float carry)
        {
            if (!HasScreen || speedKmh < 12f || !Seen(contact)) { carry = 0f; return; }
            var ps = System;
            if (ps == null) return;
            float rate = Mathf.Clamp01((speedKmh - 12f) / 60f) * 10f + Mathf.Clamp01(slip) * 14f;   // puffs per second
            carry += rate * dt;
            if (carry < 1f) return;
            Color c = Dirt; c.a = Mathf.Lerp(0.35f, 0.65f, Mathf.Clamp01(speedKmh / 90f + slip * 0.5f));
            while (carry >= 1f)
            {
                carry -= 1f;
                Vector3 v = -vehicleVelocity * 0.12f + Vector3.up * Random.Range(0.6f, 1.4f) + Random.insideUnitSphere * 0.6f;
                Emit(ps, contact + Vector3.up * 0.3f + Random.insideUnitSphere * 0.15f, v, Random.Range(0.8f, 1.4f), Random.Range(1.3f, 2f), c);
                WheelPuffs++;
            }
        }
    }
}
