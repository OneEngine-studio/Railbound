using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Railbound.Editor
{
    /// <summary>
    /// Builds the drop's models (cargo plane, parachute, parachute pack) into ready prefabs under Resources/Drop.
    ///
    /// Batch mode: <c>-executeMethod Railbound.Editor.DropAssetsBuilder.BuildBatch</c>. Steps:
    ///  1. texture import settings (normal maps, linear mask maps, size limits) and model import settings (no materials, readable);
    ///  2. HDRP Lit materials from the packed textures (mask map: R metal, G occlusion, A smoothness);
    ///  3. the pack: its source FBX (27 parts, five materials, 70 MB, only present while building at Art/Drop/Pack/_src) is merged
    ///     into one mesh with five submeshes and saved as a mesh asset; the source is then deleted;
    ///  4. prefabs, each normalised so the game needs no per-model numbers: the plane faces +Z (nose), is 53 m long (a C-17) and has
    ///     "RampHinge" (the rear door), "Exit", "WingL"/"WingR" and "JumpLight" points; the parachute's origin is where the lines
    ///     meet (the harness) with the canopy 8.5 m wide above it; the pack is 0.45 m tall and centred.
    /// </summary>
    public static class DropAssetsBuilder
    {
        private const string Art = "Assets/Project/Art/Drop";
        private const string Out = "Assets/Project/Resources/Drop";
        private const string PlaneFbx = Art + "/Plane/C17Plane.fbx";
        private const string ChuteFbx = Art + "/Parachute/Parachute.fbx";
        private const string PackSrcDir = Art + "/Pack/_src";
        private const string PackMeshPath = Art + "/Pack/ParachutePack.asset";
        private static readonly string[] PackParts = { "Flap_back", "Longstrap", "littlepouch", "pouches", "straps" };
        private static readonly StringBuilder log = new StringBuilder();

        public static void BuildBatch()
        {
            bool ok = false;
            try { ok = Build(); }
            catch (System.Exception e) { Debug.LogError("[DropAssets] FAILED: " + e); }
            Debug.Log("[DropAssets] report\n" + log);
            EditorApplication.Exit(ok ? 0 : 1);
        }

        [MenuItem("Railbound/Drop/Build Drop Assets")]
        public static bool Build()
        {
            log.Clear();
            Directory.CreateDirectory(Out);
            Directory.CreateDirectory(Art + "/Materials");
            AssetDatabase.Refresh();

            ConfigureTextures();
            ConfigureModel(PlaneFbx);
            ConfigureModel(ChuteFbx);

            var planeMat = MakeMaterial(Art + "/Materials/C17Plane.mat", Art + "/Plane/C17_BaseColor.jpg", Art + "/Plane/C17_Normal.jpg", Art + "/Plane/C17_Mask.png", Color.white);
            var chuteMat = MakeMaterial(Art + "/Materials/Parachute.mat", Art + "/Parachute/Parachute_BaseColor.png", Art + "/Parachute/Parachute_Normal.png", null, Color.white);
            chuteMat.SetFloat("_Smoothness", 0.25f);
            chuteMat.SetFloat("_DoubleSidedEnable", 1f);   // the canopy is seen from below
            chuteMat.SetFloat("_CullMode", 0f);
            chuteMat.SetFloat("_CullModeForward", 0f);
            UnityEditor.Rendering.HighDefinition.HDShaderUtils.ResetMaterialKeywords(chuteMat);
            // the player's own canopy: the same fabric, warmed towards the HUD's amber so it is easy to find among the others
            var ownMat = MakeMaterial(Out + "/Parachute_Own.mat", Art + "/Parachute/Parachute_BaseColor.png", Art + "/Parachute/Parachute_Normal.png", null, new Color(1f, 0.72f, 0.32f));
            ownMat.SetFloat("_Smoothness", 0.25f);
            ownMat.SetFloat("_DoubleSidedEnable", 1f);
            ownMat.SetFloat("_CullMode", 0f);
            ownMat.SetFloat("_CullModeForward", 0f);
            UnityEditor.Rendering.HighDefinition.HDShaderUtils.ResetMaterialKeywords(ownMat);
            var packMats = PackParts.Select(p => MakeMaterial(Art + "/Materials/Pack_" + p + ".mat",
                Art + "/Pack/Pack_" + p + "_BaseColor.png", Art + "/Pack/Pack_" + p + "_Normal.png", Art + "/Pack/Pack_" + p + "_Mask.png", Color.white)).ToArray();

            Mesh packMesh = BuildPackMesh();
            bool ok = BuildPlanePrefab(planeMat) & BuildChutePrefab(chuteMat) & BuildPackPrefab(packMesh, packMats);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            log.AppendLine(ok ? "OK" : "SOME PARTS FAILED");
            return ok;
        }

        // ------------------------------------------------------------------ import settings
        private static void ConfigureTextures()
        {
            foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { Art }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (path.Contains("/_src/")) continue;
                var imp = AssetImporter.GetAtPath(path) as TextureImporter;
                if (imp == null) continue;
                string n = Path.GetFileNameWithoutExtension(path);
                bool normal = n.EndsWith("_Normal"), mask = n.EndsWith("_Mask");
                bool changed = false;
                var type = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
                if (imp.textureType != type) { imp.textureType = type; changed = true; }
                bool srgb = !normal && !mask;
                if (imp.sRGBTexture != srgb) { imp.sRGBTexture = srgb; changed = true; }
                int max = path.Contains("/Plane/") ? 2048 : 1024;
                if (imp.maxTextureSize != max) { imp.maxTextureSize = max; changed = true; }
                if (imp.textureCompression != TextureImporterCompression.CompressedHQ) { imp.textureCompression = TextureImporterCompression.CompressedHQ; changed = true; }
                if (changed) imp.SaveAndReimport();
            }
        }

        private static void ConfigureModel(string path)
        {
            var imp = AssetImporter.GetAtPath(path) as ModelImporter;
            if (imp == null) { log.AppendLine("missing model " + path); return; }
            bool changed = false;
            if (imp.materialImportMode != ModelImporterMaterialImportMode.None) { imp.materialImportMode = ModelImporterMaterialImportMode.None; changed = true; }
            if (imp.importAnimation) { imp.importAnimation = false; changed = true; }
            if (imp.animationType != ModelImporterAnimationType.None) { imp.animationType = ModelImporterAnimationType.None; changed = true; }
            if (!imp.isReadable) { imp.isReadable = true; changed = true; }
            if (imp.importCameras || imp.importLights) { imp.importCameras = false; imp.importLights = false; changed = true; }
            if (changed) imp.SaveAndReimport();
        }

        private static Material MakeMaterial(string path, string baseMap, string normalMap, string maskMap, Color color)
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(Shader.Find("HDRP/Lit")); AssetDatabase.CreateAsset(m, path); }
            var b = baseMap != null ? AssetDatabase.LoadAssetAtPath<Texture2D>(baseMap) : null;
            var n = normalMap != null ? AssetDatabase.LoadAssetAtPath<Texture2D>(normalMap) : null;
            var k = maskMap != null ? AssetDatabase.LoadAssetAtPath<Texture2D>(maskMap) : null;
            if (b == null) log.AppendLine("missing texture " + baseMap);
            m.SetTexture("_BaseColorMap", b);
            m.SetColor("_BaseColor", color);
            m.SetTexture("_NormalMap", n);
            m.SetFloat("_NormalScale", 1f);
            m.SetTexture("_MaskMap", k);
            m.SetFloat("_Metallic", k != null ? 1f : 0f);
            m.SetFloat("_Smoothness", k != null ? 1f : 0.35f);
            m.SetFloat("_MetallicRemapMax", 1f);
            m.SetFloat("_SmoothnessRemapMin", 0f);
            m.SetFloat("_SmoothnessRemapMax", 1f);
            m.SetFloat("_AORemapMin", 0.35f);   // the baked occlusion is strong; keep crevices from going black
            m.SetFloat("_AORemapMax", 1f);
            m.enableInstancing = true;
            UnityEditor.Rendering.HighDefinition.HDShaderUtils.ResetMaterialKeywords(m);
            EditorUtility.SetDirty(m);
            log.AppendLine($"material {Path.GetFileName(path)}: base {(b != null)} normal {(n != null)} mask {(k != null)}");
            return m;
        }

        // ------------------------------------------------------------------ pack mesh
        private static Mesh BuildPackMesh()
        {
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(PackMeshPath);
            string src = AssetDatabase.FindAssets("t:Model", new[] { PackSrcDir }).Select(AssetDatabase.GUIDToAssetPath).FirstOrDefault();
            if (src == null)
            {
                log.AppendLine(existing != null ? "pack mesh: kept (no source present)" : "pack mesh: MISSING (no source at " + PackSrcDir + ")");
                return existing;
            }
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(src);
            var root = model.transform;
            var groups = new List<CombineInstance>[PackParts.Length];
            for (int i = 0; i < groups.Length; i++) groups[i] = new List<CombineInstance>();
            int unmatched = 0;
            foreach (var r in model.GetComponentsInChildren<Renderer>(true))
            {
                Mesh mesh = r is SkinnedMeshRenderer smr ? smr.sharedMesh : r.GetComponent<MeshFilter>() != null ? r.GetComponent<MeshFilter>().sharedMesh : null;
                if (mesh == null) continue;
                var mats = r.sharedMaterials;
                Matrix4x4 m = root.worldToLocalMatrix * r.transform.localToWorldMatrix;
                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    string mn = s < mats.Length && mats[s] != null ? mats[s].name : "";
                    int part = System.Array.FindIndex(PackParts, p => mn.StartsWith(p, System.StringComparison.OrdinalIgnoreCase));
                    if (part < 0) { unmatched++; part = 3; }
                    groups[part].Add(new CombineInstance { mesh = mesh, subMeshIndex = s, transform = m });
                }
            }
            var parts = new List<CombineInstance>();
            for (int i = 0; i < groups.Length; i++)
            {
                var pm = new Mesh { indexFormat = IndexFormat.UInt32 };
                if (groups[i].Count > 0) pm.CombineMeshes(groups[i].ToArray(), true, true);
                parts.Add(new CombineInstance { mesh = pm, transform = Matrix4x4.identity });
            }
            var combined = new Mesh { name = "ParachutePack", indexFormat = IndexFormat.UInt32 };
            combined.CombineMeshes(parts.ToArray(), false, false);
            if (combined.vertexCount < 65000) combined.indexFormat = IndexFormat.UInt16;
            combined.RecalculateBounds();
            combined.RecalculateTangents();
            combined.UploadMeshData(false);
            if (existing != null) AssetDatabase.DeleteAsset(PackMeshPath);
            AssetDatabase.CreateAsset(combined, PackMeshPath);
            log.AppendLine($"pack mesh: {combined.vertexCount} vertices, {combined.triangles.Length / 3} triangles, {combined.subMeshCount} submeshes, bounds {combined.bounds.size:F3}, unmatched submeshes {unmatched}");
            AssetDatabase.DeleteAsset(PackSrcDir);   // the 70 MB source is not kept in the project
            return AssetDatabase.LoadAssetAtPath<Mesh>(PackMeshPath);
        }

        // ------------------------------------------------------------------ prefabs
        private static bool BuildPlanePrefab(Material mat)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(PlaneFbx);
            if (model == null) { log.AppendLine("plane: model missing"); return false; }
            var root = new GameObject("DropPlane");
            try
            {
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(model);
                PrefabUtility.UnpackPrefabInstance(inst, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);   // parts can be moved
                inst.name = "Model";
                inst.transform.SetParent(root.transform, false);
                foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
                {
                    r.sharedMaterials = Enumerable.Repeat(mat, Mathf.Max(1, r.sharedMaterials.Length)).ToArray();
                    r.shadowCastingMode = ShadowCastingMode.On;
                }

                // which way the fuselage runs and where the nose is: the tail fin is the highest part, at one end of the fuselage
                var verts = WorldVertices(inst);
                Bounds b = BoundsOf(verts);
                float topY = b.min.y + b.size.y * 0.82f;
                Vector3 fin = Vector3.zero; int nf = 0;
                foreach (var v in verts) if (v.y >= topY) { fin += v; nf++; }
                fin = nf > 0 ? fin / nf - b.center : Vector3.zero;
                bool alongX = Mathf.Abs(fin.x) / Mathf.Max(0.01f, b.size.x) > Mathf.Abs(fin.z) / Mathf.Max(0.01f, b.size.z);
                float tailSign = alongX ? Mathf.Sign(fin.x) : Mathf.Sign(fin.z);
                // rotate so the nose points to +Z: tail along +X -> nose along -X -> yaw +90 turns -X to +Z
                float yaw = alongX ? (tailSign > 0 ? 90f : -90f) : (tailSign > 0 ? 180f : 0f);
                inst.transform.localRotation = Quaternion.Euler(0f, yaw, 0f) * inst.transform.localRotation;
                verts = WorldVertices(inst);
                b = BoundsOf(verts);
                float length = b.size.z;
                float scale = length > 0.01f ? 53f / length : 1f;
                inst.transform.localScale *= scale;
                verts = WorldVertices(inst);
                b = BoundsOf(verts);
                inst.transform.localPosition -= b.center;
                verts = WorldVertices(inst);
                b = BoundsOf(verts);
                log.AppendLine($"plane: fin centroid {fin:F2} along {(alongX ? "X" : "Z")} tail {tailSign}, yaw {yaw}, scale {scale:F4}, size {b.size:F1} (length 53 m), up-size check {(b.size.y < b.size.x && b.size.y < b.size.z ? "ok" : "SUSPICIOUS")}");

                // wing tips: the vertices furthest out to each side
                Vector3 wl = Vector3.zero, wr = Vector3.zero; int nl = 0, nr = 0;
                foreach (var v in verts)
                {
                    if (v.x <= b.min.x + b.size.x * 0.02f) { wl += v; nl++; }
                    if (v.x >= b.max.x - b.size.x * 0.02f) { wr += v; nr++; }
                }
                Point(root, "WingL", nl > 0 ? wl / nl : new Vector3(b.min.x, 0f, 0f));
                Point(root, "WingR", nr > 0 ? wr / nr : new Vector3(b.max.x, 0f, 0f));

                // the rear door (a separate part in the model): hinged at its front edge, low, so it lowers like a ramp
                Transform door = inst.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name.IndexOf("DropDoor", System.StringComparison.OrdinalIgnoreCase) >= 0);
                Vector3 exit = new Vector3(0f, b.min.y + b.size.y * 0.25f, b.min.z + 1.5f);
                if (door != null && door.GetComponent<Renderer>() != null)
                {
                    var dv = WorldVertices(door.gameObject, false);
                    Bounds db = BoundsOf(dv);
                    var hinge = Point(root, "RampHinge", new Vector3(db.center.x, db.max.y, db.max.z));
                    door.SetParent(hinge, true);
                    exit = new Vector3(db.center.x, db.min.y - 0.5f, db.min.z - 1.0f);
                    Point(root, "JumpLight", new Vector3(db.center.x, db.max.y - 0.3f, db.max.z + 0.5f));
                    log.AppendLine($"plane: door bounds {db.center:F2} size {db.size:F2}, hinge {hinge.localPosition:F2}");
                }
                else
                {
                    log.AppendLine("plane: no DropDoor part found (the ramp will not open)");
                    Point(root, "JumpLight", new Vector3(0f, b.min.y + b.size.y * 0.4f, b.min.z + 4f));
                }
                Point(root, "Exit", exit);

                string path = Out + "/DropPlane.prefab";
                PrefabUtility.SaveAsPrefabAsset(root, path);
                log.AppendLine("plane prefab: " + path);
                return true;
            }
            finally { Object.DestroyImmediate(root); }
        }

        private static bool BuildChutePrefab(Material mat)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(ChuteFbx);
            if (model == null) { log.AppendLine("parachute: model missing"); return false; }
            var root = new GameObject("Parachute");
            try
            {
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(model);
                PrefabUtility.UnpackPrefabInstance(inst, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);   // parts can be moved
                inst.name = "Canopy";
                inst.transform.SetParent(root.transform, false);
                foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
                {
                    r.sharedMaterials = Enumerable.Repeat(mat, Mathf.Max(1, r.sharedMaterials.Length)).ToArray();
                    r.shadowCastingMode = ShadowCastingMode.On;
                }
                var verts = WorldVertices(inst);
                Bounds b = BoundsOf(verts);
                log.AppendLine($"parachute raw size {b.size:F3} center {b.center:F3}");
                float width = Mathf.Max(b.size.x, b.size.z);
                float scale = width > 0.001f ? 8.5f / width : 1f;
                inst.transform.localScale *= scale;
                b = BoundsOf(WorldVertices(inst));
                // origin where the lines meet: the lowest point, centred
                inst.transform.localPosition -= new Vector3(b.center.x, b.min.y, b.center.z);
                b = BoundsOf(WorldVertices(inst));
                log.AppendLine($"parachute: scale {scale:F4}, size {b.size:F2}, lines-to-top height {b.max.y:F2}");
                string path = Out + "/Parachute.prefab";
                PrefabUtility.SaveAsPrefabAsset(root, path);
                log.AppendLine("parachute prefab: " + path);
                return true;
            }
            finally { Object.DestroyImmediate(root); }
        }

        private static bool BuildPackPrefab(Mesh mesh, Material[] mats)
        {
            if (mesh == null) { log.AppendLine("pack prefab: no mesh"); return false; }
            var root = new GameObject("ParachutePack");
            try
            {
                var go = new GameObject("Model");
                go.transform.SetParent(root.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterials = mats;
                mr.shadowCastingMode = ShadowCastingMode.On;
                Bounds b = mesh.bounds;
                float scale = b.size.y > 0.001f ? 0.45f / b.size.y : 1f;
                go.transform.localScale = Vector3.one * scale;
                go.transform.localPosition = -b.center * scale;
                log.AppendLine($"pack: scale {scale:F4}, size {(b.size * scale):F3} (x across, y up, z depth)");
                string path = Out + "/ParachutePack.prefab";
                PrefabUtility.SaveAsPrefabAsset(root, path);
                log.AppendLine("pack prefab: " + path);
                return true;
            }
            finally { Object.DestroyImmediate(root); }
        }

        // ------------------------------------------------------------------ helpers
        private static Transform Point(GameObject root, string name, Vector3 local)
        {
            var t = new GameObject(name).transform;
            t.SetParent(root.transform, false);
            t.localPosition = local;
            return t;
        }

        private static List<Vector3> WorldVertices(GameObject go, bool children = true)
        {
            var list = new List<Vector3>();
            var filters = children ? go.GetComponentsInChildren<MeshFilter>(true) : go.GetComponents<MeshFilter>();
            foreach (var f in filters)
            {
                if (f.sharedMesh == null) continue;
                var m = f.transform.localToWorldMatrix;
                foreach (var v in f.sharedMesh.vertices) list.Add(m.MultiplyPoint3x4(v));
            }
            return list;
        }

        private static Bounds BoundsOf(List<Vector3> pts)
        {
            if (pts.Count == 0) return new Bounds();
            var b = new Bounds(pts[0], Vector3.zero);
            foreach (var p in pts) b.Encapsulate(p);
            return b;
        }
    }
}
