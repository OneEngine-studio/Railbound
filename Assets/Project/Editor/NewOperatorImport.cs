using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Railbound.Editor
{
    /// <summary>
    /// The operators added from the December 2026 character packs (docs/characters-and-store-plan.md, part 1):
    ///   ranger / ranger_urban  "Male Military Soldier" (Mixamo rig, one texture atlas in two colourways)
    ///   vector / vector_...    "Sci-Fi Character 08" (Unreal mannequin rig; one outfit of the many in the file, its body lightened)
    /// Two steps, both runnable in batchmode (-executeMethod Railbound.Editor.NewOperatorImport.Batch -step textures|bake):
    ///   textures  reads the pack's source textures from Assets/_Staging (not in git), writes the 2K PNGs and mask maps the game ships
    ///   bake      makes the HDRP materials, bakes the skins onto the MIL-R5 skeleton and refreshes the catalog
    /// </summary>
    public static class NewOperatorImport
    {
        private const string Staging = "Assets/_Staging";
        public const string RangerDir = "Assets/Project/character/male-military-soldier";
        public const string VectorDir = "Assets/Project/character/scifi-character-08";
        public const string RangerFbx = RangerDir + "/source/Militry.fbx";
        public const string VectorFbx = VectorDir + "/source/Sci_Fi_Character_08.fbx";
        private const string PreviewDir = "C:/r/preview";

        /// <summary>Sci-Fi 08 colourways shipped as skins: id -> albedo variant number of body, details and head.</summary>
        public static readonly (string id, int body, int details, int head)[] VectorLooks =
        {
            ("vector", 1, 1, 1),
            ("vector_shadow", 2, 2, 2),
            ("vector_arctic", 3, 3, 3),
        };

        /// <summary>The one outfit of Sci-Fi 08 that is worn (the file also holds a second head, two hats and four bags).</summary>
        public static readonly string[] VectorParts =
        {
            "Sci_Fi_Character_08_Body", "Sci_Fi_Character_08_Head_02", "Sci_Fi_Character_08_Head_02_Details", "Sci_Fi_Character_08_Shoes_Details_01"
        };

        public static void Batch()
        {
            string step = "";
            var args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++) if (args[i] == "-step") step = args[i + 1];
            string report;
            int code = 0;
            try
            {
                report = step == "textures" ? PrepareTextures() : step == "bake" ? BakeAll() : "unknown step '" + step + "'";
                if (step != "textures" && step != "bake") code = 2;
            }
            catch (System.Exception e) { report = "FAILED: " + e; code = 1; }
            Debug.Log("[NewOperators] report\n" + report);
            File.WriteAllText("C:/r/newoperators-" + step + ".txt", report);
            EditorApplication.Exit(code);
        }

        // ------------------------------------------------------------------ step 1: textures

        public static string PrepareTextures()
        {
            var sb = new StringBuilder();
            string rs = Staging + "/ranger", vs = Staging + "/vector";
            string rt = RangerDir + "/textures", vt = VectorDir + "/textures";

            if (AssetDatabase.IsValidFolder(rs))
            {
                CharacterTextureTools.Convert(rs + "/Character_Diffuse.png", rt + "/ranger_desert_albedo.png", 2048, false, PreviewDir + "/ranger_desert.jpg");
                // the pack calls this file "Opacity", but it is the same atlas in a second colourway (white shirt, grey digital camo)
                CharacterTextureTools.Convert(rs + "/Character_Opacity.png", rt + "/ranger_urban_albedo.png", 2048, false, PreviewDir + "/ranger_urban.jpg");
                CharacterTextureTools.Convert(rs + "/Character_Bump.png", rt + "/ranger_normal.png", 2048);
                sb.AppendLine(CharacterTextureTools.Mask(rs + "/Character_Metallic.png", rs + "/Character_AO.png", rt + "/ranger_mask.png", 2048, "0.32"));
                sb.AppendLine("ranger textures written");
            }
            else sb.AppendLine("no ranger staging folder");

            if (AssetDatabase.IsValidFolder(vs))
            {
                foreach (var part in new[] { "Body", "Details", "Head" })
                {
                    string pre = part == "Head" ? "Sci_FI_Character_08_Head" : "Sci_Fi_Character_08_" + part;
                    string low = part.ToLowerInvariant();
                    int variants = part == "Head" ? 6 : 3;
                    for (int v = 1; v <= variants; v++)
                    {
                        string src = vs + "/" + pre + "_Albedo_0" + v + ".tga";
                        if (!File.Exists(src)) continue;
                        CharacterTextureTools.Convert(src, vt + "/vector_" + low + "_albedo_0" + v + ".png", 2048, false, PreviewDir + "/vector_" + low + "_0" + v + ".jpg");
                    }
                    CharacterTextureTools.Convert(vs + "/" + pre + "_Normals.tga", vt + "/vector_" + low + "_normal.png", 2048, false, null, true);
                    CharacterTextureTools.Convert(vs + "/" + pre + "_Emissive.tga", vt + "/vector_" + low + "_emissive.png", 2048, false, PreviewDir + "/vector_" + low + "_emissive.jpg");
                    sb.AppendLine(CharacterTextureTools.Mask(vs + "/" + pre + "_Metallic.tga", vs + "/" + pre + "_Ao.tga", vt + "/vector_" + low + "_mask.png", 2048, "alpha"));
                }
                sb.AppendLine("vector textures written");
            }
            else sb.AppendLine("no vector staging folder");

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            foreach (var dir in new[] { rt, vt })
            {
                if (!AssetDatabase.IsValidFolder(dir)) continue;
                foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { dir }))
                {
                    string p = AssetDatabase.GUIDToAssetPath(guid);
                    CharacterTextureTools.Setup(p, p.EndsWith("_normal.png"), p.EndsWith("_mask.png"));
                }
            }
            if (AssetDatabase.IsValidFolder(Staging)) AssetDatabase.DeleteAsset(Staging);
            SetupModel(RangerFbx); SetupModel(VectorFbx);
            return sb.ToString();
        }

        private static void SetupModel(string path)
        {
            var imp = AssetImporter.GetAtPath(path) as ModelImporter;
            if (imp == null) return;
            imp.importBlendShapes = false;   // the soldier carries 121 face shapes the game never plays
            imp.importAnimation = false;
            imp.importCameras = false;
            imp.importLights = false;
            imp.animationType = ModelImporterAnimationType.Generic;
            imp.SaveAndReimport();
        }

        // ------------------------------------------------------------------ step 2: materials and skins

        private static Texture2D Tex(string path)
        {
            var t = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (t == null) throw new FileNotFoundException("missing texture " + path);
            return t;
        }

        private static Material Lit(string name, Texture2D albedo, Texture2D normal, Texture2D mask, Texture2D emissive, float emissiveNits, float smoothMax)
        {
            string dir = CharacterSkinBaker.OutputDir + "/Materials";
            if (!AssetDatabase.IsValidFolder(dir)) AssetDatabase.CreateFolder(CharacterSkinBaker.OutputDir, "Materials");
            string path = dir + "/" + name + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(Shader.Find("HDRP/Lit")); AssetDatabase.CreateAsset(m, path); }
            m.name = name;
            m.SetTexture("_BaseColorMap", albedo);
            m.SetColor("_BaseColor", Color.white);
            m.SetTexture("_NormalMap", normal);
            m.SetFloat("_NormalScale", 1f);
            m.SetTexture("_MaskMap", mask);
            m.SetFloat("_MetallicRemapMin", 0f); m.SetFloat("_MetallicRemapMax", 1f);
            m.SetFloat("_AORemapMin", 0f); m.SetFloat("_AORemapMax", 1f);
            m.SetFloat("_SmoothnessRemapMin", 0f); m.SetFloat("_SmoothnessRemapMax", smoothMax);
            if (emissive != null)
            {
                m.SetTexture("_EmissiveColorMap", emissive);
                m.SetColor("_EmissiveColorLDR", Color.white);
                m.SetColor("_EmissiveColor", Color.white * emissiveNits);
                m.SetFloat("_EmissiveIntensity", emissiveNits);
                m.SetFloat("_UseEmissiveIntensity", 1f);
                m.SetFloat("_EmissiveExposureWeight", 1f);
            }
            UnityEditor.Rendering.HighDefinition.HDShaderUtils.ResetMaterialKeywords(m);
            EditorUtility.SetDirty(m);
            return m;
        }

        public static string BakeAll()
        {
            var sb = new StringBuilder();
            string rt = RangerDir + "/textures", vt = VectorDir + "/textures";

            // ---- ranger: one material in two colourways
            var rNormal = Tex(rt + "/ranger_normal.png"); var rMask = Tex(rt + "/ranger_mask.png");
            foreach (var (id, file) in new[] { ("ranger", "ranger_desert_albedo"), ("ranger_urban", "ranger_urban_albedo") })
            {
                var mat = Lit(id + "_body", Tex(rt + "/" + file + ".png"), rNormal, rMask, null, 0f, 1f);
                sb.AppendLine("== " + id);
                sb.AppendLine(CharacterSkinBaker.Bake(id, RangerFbx, new Dictionary<string, Material> { { "DefaultMaterial.001", mat } }));
            }

            // ---- vector: body, details and head materials in three colourways; one outfit; body lightened to the skins' budget
            var opts = new CharacterSkinBaker.Options();
            foreach (var p in VectorParts) opts.keepRenderers.Add(p);
            opts.reduce["Sci_Fi_Character_08_Body"] = 0.4f;
            foreach (var look in VectorLooks)
            {
                var mats = new Dictionary<string, Material>
                {
                    { "Body", Lit(look.id + "_body", Tex(vt + "/vector_body_albedo_0" + look.body + ".png"), Tex(vt + "/vector_body_normal.png"), Tex(vt + "/vector_body_mask.png"), Tex(vt + "/vector_body_emissive.png"), 6f, 1f) },
                    { "Details", Lit(look.id + "_details", Tex(vt + "/vector_details_albedo_0" + look.details + ".png"), Tex(vt + "/vector_details_normal.png"), Tex(vt + "/vector_details_mask.png"), Tex(vt + "/vector_details_emissive.png"), 6f, 1f) },
                    { "Head", Lit(look.id + "_head", Tex(vt + "/vector_head_albedo_0" + look.head + ".png"), Tex(vt + "/vector_head_normal.png"), Tex(vt + "/vector_head_mask.png"), Tex(vt + "/vector_head_emissive.png"), 6f, 1f) },
                };
                sb.AppendLine("== " + look.id);
                sb.AppendLine(CharacterSkinBaker.Bake(look.id, VectorFbx, mats, opts));
            }
            AssetDatabase.SaveAssets();
            sb.AppendLine(CharacterSkinSetup.CreateOrRefreshCatalog());
            return sb.ToString();
        }
    }
}
