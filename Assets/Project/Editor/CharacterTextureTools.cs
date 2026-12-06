using System.IO;
using UnityEditor;
using UnityEngine;

namespace Railbound.Editor
{
    /// <summary>
    /// Turns a character pack's source textures (4K TGA / PNG, separate metallic and AO maps) into what the skins ship:
    /// 2K PNGs and an HDRP mask map (R metallic, G ambient occlusion, B detail mask = 0, A smoothness).
    /// Sources are read through Unity's importer (resized on import), so any format Unity reads works.
    /// </summary>
    public static class CharacterTextureTools
    {
        /// <summary>Pixels of a texture asset, at most <paramref name="size"/> on a side. Leaves the source importer readable.</summary>
        public static Color32[] Read(string assetPath, int size, out int width, out int height)
        {
            var imp = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (imp == null) throw new FileNotFoundException("no texture at " + assetPath);
            imp.textureType = TextureImporterType.Default;
            imp.isReadable = true;
            imp.mipmapEnabled = false;
            imp.textureCompression = TextureImporterCompression.Uncompressed;
            imp.maxTextureSize = size;
            imp.npotScale = TextureImporterNPOTScale.None;
            imp.SaveAndReimport();
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
            width = tex.width; height = tex.height;
            return tex.GetPixels32();
        }

        public static void WritePng(string assetPath, Color32[] px, int w, int h, bool alpha)
        {
            var t = new Texture2D(w, h, alpha ? TextureFormat.RGBA32 : TextureFormat.RGB24, false);
            t.SetPixels32(px);
            t.Apply();
            Directory.CreateDirectory(Path.GetDirectoryName(assetPath));
            File.WriteAllBytes(assetPath, t.EncodeToPNG());
            Object.DestroyImmediate(t);
        }

        /// <summary>A small JPG of a texture outside the project, to look at while choosing variants.</summary>
        public static void WritePreview(string file, Color32[] px, int w, int h)
        {
            int s = Mathf.Max(1, w / 512);
            int pw = w / s, ph = h / s;
            var small = new Color32[pw * ph];
            for (int y = 0; y < ph; y++) for (int x = 0; x < pw; x++) small[y * pw + x] = px[(y * s) * w + x * s];
            var t = new Texture2D(pw, ph, TextureFormat.RGB24, false);
            t.SetPixels32(small); t.Apply();
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllBytes(file, t.EncodeToJPG(85));
            Object.DestroyImmediate(t);
        }

        /// <summary>Copies a source texture to <paramref name="dst"/> as a PNG of at most <paramref name="size"/> pixels.</summary>
        public static void Convert(string src, string dst, int size, bool alpha = false, string previewFile = null, bool flipGreen = false)
        {
            var px = Read(src, size, out int w, out int h);
            // Unreal (DirectX) normal maps point green the other way from Unity's (OpenGL) convention
            if (flipGreen) for (int i = 0; i < px.Length; i++) px[i].g = (byte)(255 - px[i].g);
            WritePng(dst, px, w, h, alpha);
            if (previewFile != null) WritePreview(previewFile, px, w, h);
        }

        /// <summary>
        /// Packs an HDRP mask map. <paramref name="smoothSource"/>: "alpha" = the metallic map's alpha is smoothness,
        /// "invalpha" = it is roughness, a number = constant smoothness. AO may be null (white).
        /// Returns a line with the statistics the choice was based on.
        /// </summary>
        public static string Mask(string metallic, string ao, string dst, int size, string smoothSource)
        {
            var m = Read(metallic, size, out int w, out int h);
            Color32[] o = null;
            if (ao != null) { o = Read(ao, size, out int aw, out int ah); if (aw != w || ah != h) throw new System.Exception("AO and metallic sizes differ: " + ao); }
            bool constant = float.TryParse(smoothSource, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float smoothConst);
            var px = new Color32[m.Length];
            double metalSum = 0, aSum = 0, aMetal = 0, aNon = 0; long nMetal = 0, nNon = 0;
            for (int i = 0; i < m.Length; i++)
            {
                byte a = m[i].a;
                byte s = constant ? (byte)Mathf.RoundToInt(smoothConst * 255f) : smoothSource == "invalpha" ? (byte)(255 - a) : a;
                px[i] = new Color32(m[i].r, o != null ? o[i].r : (byte)255, 0, s);
                metalSum += m[i].r; aSum += a;
                if (m[i].r > 160) { aMetal += a; nMetal++; } else if (m[i].r < 40) { aNon += a; nNon++; }
            }
            WritePng(dst, px, w, h, true);
            return $"mask {Path.GetFileName(dst)}: metallic mean {metalSum / m.Length:F0}, source alpha mean {aSum / m.Length:F0}, alpha on metal {(nMetal > 0 ? aMetal / nMetal : -1):F0}, alpha on non-metal {(nNon > 0 ? aNon / nNon : -1):F0}, smoothness from {smoothSource}";
        }

        /// <summary>Import settings for a texture the game uses.</summary>
        public static void Setup(string assetPath, bool normalMap = false, bool linear = false)
        {
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
            var imp = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (imp == null) return;
            imp.textureType = normalMap ? TextureImporterType.NormalMap : TextureImporterType.Default;
            imp.sRGBTexture = !(normalMap || linear);
            imp.isReadable = false;
            imp.mipmapEnabled = true;
            imp.maxTextureSize = 2048;
            imp.textureCompression = TextureImporterCompression.CompressedHQ;
            imp.SaveAndReimport();
        }
    }
}
