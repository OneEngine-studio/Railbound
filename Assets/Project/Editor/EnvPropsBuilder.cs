#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;

namespace Railbound.Editor
{
    /// <summary>
    /// Turns the env_model packs in Assets/Project/Art/EnvProps into game-ready prefabs:
    /// <list type="bullet">
    /// <item>texture import settings (budgets, normal maps, linear mask maps) and HDRP/Lit materials (mask map: R metal, G AO, A smoothness);</item>
    /// <item>one prefab per usable piece, pivot at the base centre, real-world scale;</item>
    /// <item>LODGroup with decimated LODs for heavy meshes (the project's own MeshDecimator) and a cull distance;</item>
    /// <item>static colliders: a MeshCollider per part (a welded, decimated copy when the part is heavy) or a BoxCollider for box-like props;</item>
    /// <item>a carving NavMeshObstacle so bots path around the piece on the baked NavMesh.</item>
    /// </list>
    /// Idempotent: rebuilds every generated asset. Batchmode: -executeMethod Railbound.Editor.EnvPropsBuilder.BuildAll
    /// </summary>
    public static class EnvPropsBuilder
    {
        public const string Root = "Assets/Project/Art/EnvProps";
        public const string PrefabDir = Root + "/Prefabs";
        private const string MaterialDir = Root + "/Materials";
        private const string MeshDir = Root + "/Meshes";

        private enum ColliderMode { Mesh, Box }

        private sealed class Piece
        {
            public string Id, Model;
            public string[] Keep;            // child names to keep (null = all except Drop)
            public string[] Drop = Array.Empty<string>();
            public float Scale = 1f;
            public ColliderMode Collider = ColliderMode.Mesh;
            public int ColliderBudget = 4000;   // triangles per collision mesh
            public float[] Lods = Array.Empty<float>();   // decimation ratios for LOD1, LOD2, ... (LOD0 = source)
            public float CullScreen = 0.012f;
            public string[] NoCollider = Array.Empty<string>();   // parts that do not block (glass)
            public float Yaw;                // turns the model so its front faces +Z
        }

        private static readonly List<Piece> Pieces = BuildPieceList();

        private static List<Piece> BuildPieceList()
        {
            var list = new List<Piece>
            {
                new Piece { Id = "Shop", Model = "AbandonedShop/AbandonedShop.fbx", Drop = new[] { "Plane" }, NoCollider = new[] { "Glass" }, CullScreen = 0.008f },
                new Piece { Id = "Hut", Model = "Hut/Hut.fbx", Lods = new[] { 0.4f, 0.12f }, ColliderBudget = 3000 },
                new Piece { Id = "Watchtower", Model = "Watchtower/Watchtower.fbx", Scale = 2.8f, CullScreen = 0.006f },
                new Piece { Id = "RustyHouseA", Model = "RustyHouseA/RustyHouseA.obj", Scale = 10f, Lods = new[] { 0.3f, 0.08f }, ColliderBudget = 5000, CullScreen = 0.008f },
                new Piece { Id = "RustyHouseB", Model = "RustyHouseB/RustyHouseB.obj", Scale = 10f, Lods = new[] { 0.3f, 0.08f }, ColliderBudget = 5000, CullScreen = 0.008f },
                new Piece { Id = "RustyStiltHouse", Model = "RustyStiltHouse/RustyStiltHouse.obj", Scale = 11f, Lods = new[] { 0.3f, 0.08f }, ColliderBudget = 5000, CullScreen = 0.008f },
                new Piece { Id = "BrokenPillars", Model = "BrokenPillars/BrokenPillars.obj", Lods = new[] { 0.35f, 0.1f }, ColliderBudget = 2500 },
                new Piece { Id = "Crate", Model = "Crate/Crate.fbx", Scale = 10f, Collider = ColliderMode.Box, Lods = new[] { 0.3f }, CullScreen = 0.02f },
            };
            for (int i = 1; i <= 5; i++)
                list.Add(new Piece { Id = "Fence" + i, Model = "DesertFences/DesertFences.fbx", Keep = new[] { "fence_" + i }, CullScreen = 0.02f });
            for (int i = 1; i <= 14; i++)
                list.Add(new Piece { Id = "Barrier" + i, Model = "ConcreteBarriers/ConcreteBarriers.fbx", Keep = new[] { "var" + i }, CullScreen = 0.015f });
            return list;
        }

        public static IEnumerable<string> PieceIds => Pieces.Select(p => p.Id);

        [MenuItem("Railbound/Map/Build Env Prop Prefabs")]
        public static void BuildAll()
        {
            var sb = new StringBuilder();
            try
            {
                AssetDatabase.StartAssetEditing();
                ConfigureTextures(sb);
                ConfigureModels(true, sb);
            }
            finally { AssetDatabase.StopAssetEditing(); }
            AssetDatabase.Refresh();

            foreach (var dir in new[] { PrefabDir, MaterialDir, MeshDir }) EnsureFolder(dir);
            var materials = BuildMaterials(sb);
            foreach (var piece in Pieces)
            {
                try { sb.AppendLine(BuildPiece(piece, materials)); }
                catch (Exception e) { sb.AppendLine($"FAILED {piece.Id}: {e}"); }
            }

            // meshes stay non-readable in the game (no CPU copy); the decimated copies were made while they were readable
            try { AssetDatabase.StartAssetEditing(); ConfigureModels(false, sb); }
            finally { AssetDatabase.StopAssetEditing(); }
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            string report = sb.ToString();
            File.WriteAllText(Path.Combine(Application.dataPath, "..", "Logs", "EnvPropsBuilder.txt"), report);
            Debug.Log("[EnvPropsBuilder]\n" + report);
        }

        // ------------------------------------------------------------------ import settings
        private static void ConfigureTextures(StringBuilder sb)
        {
            int n = 0;
            foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { Root }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!(AssetImporter.GetAtPath(path) is TextureImporter imp)) continue;
                string file = Path.GetFileNameWithoutExtension(path);
                bool normal = file.EndsWith("_Normal", StringComparison.OrdinalIgnoreCase);
                bool mask = file.EndsWith("_Mask", StringComparison.OrdinalIgnoreCase);
                bool small = path.Contains("/Crate/") || path.Contains("/DesertFences/") || path.Contains("/ConcreteBarriers/");
                int max = small ? 1024 : 2048;

                imp.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
                imp.sRGBTexture = !(normal || mask);
                imp.mipmapEnabled = true;
                imp.streamingMipmaps = true;
                imp.maxTextureSize = max;
                imp.anisoLevel = 4;
                imp.alphaSource = mask || imp.DoesSourceTextureHaveAlpha() ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
                imp.alphaIsTransparency = false;
                imp.textureCompression = TextureImporterCompression.CompressedHQ;   // BC7 colour/mask, BC5 normals
                imp.crunchedCompression = false;
                imp.SaveAndReimport();
                n++;
            }
            sb.AppendLine($"textures configured: {n}");
        }

        private static void ConfigureModels(bool readable, StringBuilder sb)
        {
            foreach (var model in Pieces.Select(p => p.Model).Distinct())
            {
                var imp = AssetImporter.GetAtPath(Root + "/" + model) as ModelImporter;
                if (imp == null) { sb.AppendLine("missing model " + model); continue; }
                imp.materialImportMode = ModelImporterMaterialImportMode.None;
                imp.importAnimation = false;
                imp.animationType = ModelImporterAnimationType.None;
                imp.importCameras = false;
                imp.importLights = false;
                imp.addCollider = false;
                imp.isReadable = readable;
                imp.meshCompression = ModelImporterMeshCompression.Off;
                imp.indexFormat = ModelImporterIndexFormat.Auto;
                imp.importNormals = ModelImporterNormals.Import;
                imp.importTangents = ModelImporterTangents.CalculateMikk;
                imp.SaveAndReimport();
            }
        }

        // ------------------------------------------------------------------ materials
        private static Dictionary<string, Material> BuildMaterials(StringBuilder sb)
        {
            var mats = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);
            void Add(string key, string texDir, string texName, bool transparent = false, bool cutout = false, float metallicScale = 1f)
            {
                var color = Tex(texDir, texName + "_BaseColor");
                var normal = Tex(texDir, texName + "_Normal");
                var mask = Tex(texDir, texName + "_Mask");
                string path = $"{MaterialDir}/Env_{key}.mat";
                var m = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (m == null) { m = new Material(Shader.Find("HDRP/Lit")); AssetDatabase.CreateAsset(m, path); }
                m.shader = Shader.Find("HDRP/Lit");
                m.SetColor("_BaseColor", Color.white);
                m.SetTexture("_BaseColorMap", color);
                m.SetTexture("_NormalMap", normal);
                m.SetFloat("_NormalScale", 1f);
                m.SetTexture("_MaskMap", mask);
                m.SetFloat("_MetallicRemapMin", 0f); m.SetFloat("_MetallicRemapMax", metallicScale);
                m.SetFloat("_SmoothnessRemapMin", 0f); m.SetFloat("_SmoothnessRemapMax", 1f);
                m.SetFloat("_AORemapMin", 0f); m.SetFloat("_AORemapMax", 1f);
                m.SetFloat("_SurfaceType", transparent ? 1f : 0f);
                m.SetFloat("_BlendMode", 0f);
                m.SetFloat("_AlphaCutoffEnable", cutout ? 1f : 0f);
                m.SetFloat("_AlphaCutoff", 0.5f);
                m.SetFloat("_DoubleSidedEnable", transparent || cutout ? 1f : 0f);
                m.enableInstancing = true;
                UnityEditor.Rendering.HighDefinition.HDShaderUtils.ResetMaterialKeywords(m);
                EditorUtility.SetDirty(m);
                mats[key] = m;
                if (color == null) sb.AppendLine($"material {key}: no base colour map ({texDir}/{texName})");
            }

            foreach (var s in new[] { "environments", "irons", "roof", "wall", "woods" }) Add("Shop_" + s, "AbandonedShop", s);
            Add("Shop_tiles", "AbandonedShop", "tiles", cutout: true);
            Add("Shop_glass", "AbandonedShop", "glass", transparent: true);
            Add("Hut", "Hut", "Hut");
            Add("Watchtower", "Watchtower", "Watchtower");
            Add("RustyHouseA", "RustyHouseA", "RustyHouseA");
            Add("RustyHouseB", "RustyHouseB", "RustyHouseB");
            Add("RustyStiltHouse", "RustyStiltHouse", "RustyStiltHouse");
            Add("BrokenPillars", "BrokenPillars", "BrokenPillars");
            Add("Crate", "Crate", "Crate");
            for (int i = 1; i <= 5; i++) Add("Fence" + i, "DesertFences", "fence" + i);
            for (int i = 1; i <= 14; i++) Add("Barrier" + i, "ConcreteBarriers", "var" + i);
            AssetDatabase.SaveAssets();
            sb.AppendLine($"materials: {mats.Count}");
            return mats;
        }

        private static Texture2D Tex(string dir, string name)
        {
            foreach (var ext in new[] { ".png", ".jpg" })
            {
                var t = AssetDatabase.LoadAssetAtPath<Texture2D>($"{Root}/{dir}/Textures/{name}{ext}");
                if (t != null) return t;
            }
            return null;
        }

        private static Material MaterialFor(Piece p, Renderer r, Dictionary<string, Material> mats)
        {
            if (p.Id == "Shop")
            {
                string part = r.name.ToLowerInvariant();
                string key = part.StartsWith("wood") ? "Shop_woods" : "Shop_" + part;
                return mats.TryGetValue(key, out var m) ? m : mats["Shop_environments"];
            }
            if (p.Id.StartsWith("Fence") || p.Id.StartsWith("Barrier")) return mats[p.Id];
            return mats[p.Id];
        }

        // ------------------------------------------------------------------ pieces
        private static string BuildPiece(Piece p, Dictionary<string, Material> mats)
        {
            var modelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(Root + "/" + p.Model);
            if (modelAsset == null) return $"FAILED {p.Id}: model {p.Model} not found";

            var model = UnityEngine.Object.Instantiate(modelAsset);
            model.name = "Model";
            try
            {
                // keep only this piece's parts
                foreach (var mf in model.GetComponentsInChildren<MeshFilter>(true).ToArray())
                {
                    string n = mf.name;
                    bool keep = p.Keep != null ? p.Keep.Contains(n) : !p.Drop.Contains(n);
                    if (!keep) UnityEngine.Object.DestroyImmediate(mf.gameObject);
                }
                model.transform.localScale = model.transform.localScale * p.Scale;   // multiply: some models carry their unit scale on the root
                model.transform.rotation = Quaternion.Euler(0f, p.Yaw, 0f) * model.transform.rotation;

                var renderers = model.GetComponentsInChildren<MeshRenderer>(true);
                if (renderers.Length == 0) return $"FAILED {p.Id}: no parts left";
                var bounds = VertexBounds(renderers);

                var root = new GameObject(p.Id);
                model.transform.SetParent(root.transform, true);
                // pivot at the base centre
                model.transform.position -= new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
                bounds.center -= new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);

                foreach (var r in renderers)
                {
                    var mat = MaterialFor(p, r, mats);
                    r.sharedMaterials = Enumerable.Repeat(mat, r.sharedMaterials.Length).ToArray();
                    r.shadowCastingMode = r.name == "Glass" ? ShadowCastingMode.Off : ShadowCastingMode.On;
                    r.receiveShadows = true;
                }

                int lod0Tris = renderers.Sum(r => r.GetComponent<MeshFilter>().sharedMesh.triangles.Length / 3);
                var lodReport = BuildLods(p, root, model, renderers);
                int colTris = BuildColliders(p, root, model, bounds);

                var obstacle = root.AddComponent<NavMeshObstacle>();
                obstacle.shape = NavMeshObstacleShape.Box;
                obstacle.center = bounds.center;
                obstacle.size = new Vector3(bounds.size.x, Mathf.Max(1f, bounds.size.y), bounds.size.z);
                obstacle.carving = true;
                obstacle.carveOnlyStationary = true;

                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                    GameObjectUtility.SetStaticEditorFlags(t.gameObject, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccluderStatic |
                        StaticEditorFlags.OccludeeStatic | StaticEditorFlags.ReflectionProbeStatic);

                string path = $"{PrefabDir}/Env_{p.Id}.prefab";
                PrefabUtility.SaveAsPrefabAsset(root, path);
                UnityEngine.Object.DestroyImmediate(root);
                return $"{p.Id}: size={bounds.size.ToString("F2")} lod0={lod0Tris} {lodReport} collider={(p.Collider == ColliderMode.Box ? "box" : colTris + " tris")}";
            }
            finally
            {
                if (model != null) UnityEngine.Object.DestroyImmediate(model.transform.root.gameObject);
            }
        }

        private static string BuildLods(Piece p, GameObject root, GameObject model, MeshRenderer[] lod0)
        {
            var group = root.AddComponent<LODGroup>();
            var lods = new List<LOD>();
            float[] heights = { 0.25f, 0.07f, 0.03f };
            var report = new StringBuilder();
            lods.Add(new LOD(p.Lods.Length > 0 ? heights[0] : p.CullScreen, lod0));
            for (int li = 0; li < p.Lods.Length; li++)
            {
                var lodRoot = new GameObject("LOD" + (li + 1));
                lodRoot.transform.SetParent(model.transform, false);
                var list = new List<Renderer>();
                int tris = 0;
                foreach (var r in lod0)
                {
                    var src = r.GetComponent<MeshFilter>().sharedMesh;
                    int srcTris = src.triangles.Length / 3;
                    var dec = MeshDecimator.Decimate(src, p.Lods[li], out _);
                    // UV seams are open edges the decimator never moves: fragmented atlases (scanned / AI meshes) stop far above
                    // the target. Then weld the seams (one UV per position) and decimate that; the small texture smear along a
                    // seam does not show at the distances this LOD is drawn.
                    if (dec.triangles.Length / 3 > srcTris * p.Lods[li] * 1.4f)
                    {
                        var welded = Weld(src, true);
                        dec = MeshDecimator.Decimate(welded, p.Lods[li] * srcTris / Mathf.Max(1f, welded.triangles.Length / 3f), out _);
                    }
                    var mesh = SaveMesh(dec, $"{p.Id}_{r.name}_LOD{li + 1}");
                    var go = new GameObject(r.name + "_LOD" + (li + 1));
                    go.transform.SetParent(r.transform.parent, false);
                    go.transform.localPosition = r.transform.localPosition;
                    go.transform.localRotation = r.transform.localRotation;
                    go.transform.localScale = r.transform.localScale;
                    go.transform.SetParent(lodRoot.transform, true);
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var mr = go.AddComponent<MeshRenderer>();
                    mr.sharedMaterials = r.sharedMaterials;
                    mr.shadowCastingMode = li == p.Lods.Length - 1 ? ShadowCastingMode.Off : r.shadowCastingMode;
                    list.Add(mr);
                    tris += mesh.triangles.Length / 3;
                }
                float h = li == p.Lods.Length - 1 ? p.CullScreen : heights[Mathf.Min(li + 1, heights.Length - 1)];
                lods.Add(new LOD(Mathf.Min(h, lods[lods.Count - 1].screenRelativeTransitionHeight * 0.9f), list.ToArray()));
                report.Append($"lod{li + 1}={tris} ");
            }
            group.SetLODs(lods.ToArray());
            group.fadeMode = LODFadeMode.CrossFade;
            group.animateCrossFading = true;
            group.RecalculateBounds();
            return report.ToString().Trim();
        }

        /// <summary>
        /// Bounds of the triangles actually drawn. The imported mesh bounds cannot be trusted: the shop's roof mesh reports
        /// 0-17.4 m while its triangles span 2.5-12 m, which put the pivot under the building (it floated) and inflated its
        /// footprint and NavMesh hole.
        /// </summary>
        private static Bounds VertexBounds(IEnumerable<MeshRenderer> renderers)
        {
            bool any = false; var b = new Bounds();
            foreach (var r in renderers)
            {
                var mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                var v = mf.sharedMesh.vertices; var t = mf.sharedMesh.triangles; var m = mf.transform.localToWorldMatrix;
                foreach (int i in t)
                {
                    var w = m.MultiplyPoint3x4(v[i]);
                    if (!any) { b = new Bounds(w, Vector3.zero); any = true; } else b.Encapsulate(w);
                }
            }
            return any ? b : renderers.First().bounds;
        }

        private static int BuildColliders(Piece p, GameObject root, GameObject model, Bounds bounds)
        {
            var holder = new GameObject("Collision");
            holder.transform.SetParent(root.transform, false);
            if (p.Collider == ColliderMode.Box)
            {
                var box = holder.AddComponent<BoxCollider>();
                box.center = bounds.center;
                box.size = bounds.size;
                return 12;
            }
            int total = 0;
            foreach (var mf in model.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.transform.parent != null && mf.transform.parent.name.StartsWith("LOD")) continue;
                if (p.NoCollider.Contains(mf.name)) continue;
                var src = mf.sharedMesh;
                Mesh col = Weld(src, false);
                int tris = col.triangles.Length / 3;
                if (tris > p.ColliderBudget)
                    col = MeshDecimator.Decimate(col, p.ColliderBudget / (float)tris, out _);
                col = DoubleSided(col);
                col = SaveMesh(col, $"{p.Id}_{mf.name}_Collision");
                var go = new GameObject(mf.name + "_Collision");
                go.transform.SetParent(mf.transform.parent, false);
                go.transform.localPosition = mf.transform.localPosition;
                go.transform.localRotation = mf.transform.localRotation;
                go.transform.localScale = mf.transform.localScale;
                go.transform.SetParent(holder.transform, true);
                var mc = go.AddComponent<MeshCollider>();
                mc.sharedMesh = col;
                mc.convex = false;
                // no mesh cleaning: it may drop the reversed copy of each triangle (the mesh is welded and free of degenerates already)
                mc.cookingOptions = MeshColliderCookingOptions.CookForFasterSimulation | MeshColliderCookingOptions.UseFastMidphase;
                total += col.triangles.Length / 3;
            }
            return total;
        }

        /// <summary>
        /// Every triangle twice, once per winding. The project does not let queries hit backfaces (Physics.queriesHitBackfaces off),
        /// and these models are partly single shells (wall panels, fence sheets, roofs seen from inside): with one winding a bullet
        /// fired from the back of a panel would pass through it. Degenerate triangles are dropped on the way.
        /// </summary>
        private static Mesh DoubleSided(Mesh src)
        {
            var v = src.vertices;
            var t = src.triangles;
            var o = new List<int>(t.Length * 2);
            float d2 = src.bounds.size.sqrMagnitude;
            float minArea2 = d2 * d2 * 1e-16f;   // relative: some models are authored in centimetres and scaled up by their node
            for (int i = 0; i + 2 < t.Length; i += 3)
            {
                int a = t[i], b = t[i + 1], c = t[i + 2];
                if (a == b || b == c || a == c) continue;
                if (Vector3.Cross(v[b] - v[a], v[c] - v[a]).sqrMagnitude <= minArea2) continue;
                o.Add(a); o.Add(b); o.Add(c);
                o.Add(a); o.Add(c); o.Add(b);
            }
            // only the vertices the triangles use: stray points would inflate the collider's bounds
            var remap = new Dictionary<int, int>(); var used = new List<Vector3>();
            for (int i = 0; i < o.Count; i++)
            {
                if (!remap.TryGetValue(o[i], out int n)) { n = used.Count; remap[o[i]] = n; used.Add(v[o[i]]); }
                o[i] = n;
            }
            var m = new Mesh { name = src.name, indexFormat = used.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
            m.SetVertices(used);
            m.SetTriangles(o, 0);
            m.RecalculateBounds();
            return m;
        }

        /// <summary>
        /// Copy with co-located vertices merged, so UV seams do not stop the decimator. Without attributes it is a watertight
        /// position-only collision mesh; with them each merged vertex keeps the UV, normal and tangent of its first source vertex.
        /// </summary>
        private static Mesh Weld(Mesh src, bool keepAttributes)
        {
            var v = src.vertices;
            var uv = keepAttributes ? src.uv : null;
            var nrm = keepAttributes ? src.normals : null;
            var tan = keepAttributes ? src.tangents : null;
            var map = new int[v.Length];
            var index = new Dictionary<Vector3Int, int>();
            var outV = new List<Vector3>(); var outUv = new List<Vector2>(); var outN = new List<Vector3>(); var outT = new List<Vector4>();
            // tolerance relative to the mesh size: models carry very different unit scales (the hut is 0.02 units across)
            float inv = 1f / Mathf.Max(1e-7f, src.bounds.size.magnitude * 2e-5f);
            for (int i = 0; i < v.Length; i++)
            {
                var k = new Vector3Int(Mathf.RoundToInt(v[i].x * inv), Mathf.RoundToInt(v[i].y * inv), Mathf.RoundToInt(v[i].z * inv));
                if (!index.TryGetValue(k, out int at))
                {
                    at = outV.Count; index[k] = at; outV.Add(v[i]);
                    if (keepAttributes)
                    {
                        outUv.Add(uv.Length == v.Length ? uv[i] : Vector2.zero);
                        outN.Add(nrm.Length == v.Length ? nrm[i] : Vector3.up);
                        outT.Add(tan.Length == v.Length ? tan[i] : new Vector4(1, 0, 0, 1));
                    }
                }
                map[i] = at;
            }
            var m = new Mesh { indexFormat = outV.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            m.SetVertices(outV);
            if (keepAttributes) { m.SetUVs(0, outUv); m.SetNormals(outN); m.SetTangents(outT); }
            m.subMeshCount = keepAttributes ? src.subMeshCount : 1;
            var all = new List<int>();
            for (int s = 0; s < src.subMeshCount; s++)
            {
                var t = src.GetTriangles(s);
                var tris = keepAttributes ? new List<int>() : all;
                for (int i = 0; i + 2 < t.Length; i += 3)
                {
                    int a = map[t[i]], b = map[t[i + 1]], c = map[t[i + 2]];
                    if (a == b || b == c || a == c) continue;
                    tris.Add(a); tris.Add(b); tris.Add(c);
                }
                if (keepAttributes) m.SetTriangles(tris, s);
            }
            if (!keepAttributes) { m.SetTriangles(all, 0); m.RecalculateNormals(); }
            m.RecalculateBounds();
            return m;
        }

        private static Mesh SaveMesh(Mesh mesh, string name)
        {
            mesh.name = name;
            string path = $"{MeshDir}/{name.Replace(' ', '_')}.asset";
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing != null)
            {
                EditorUtility.CopySerialized(mesh, existing);
                existing.name = name;
                EditorUtility.SetDirty(existing);
                return existing;
            }
            AssetDatabase.CreateAsset(mesh, path);
            return mesh;
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
#endif
