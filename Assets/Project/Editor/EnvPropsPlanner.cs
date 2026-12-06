#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Railbound.EnvProps;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;

namespace Railbound.Editor
{
    /// <summary>
    /// Finds where the env prop sites go on MAP-2 and writes Resources/EnvProps/MAP-2.asset (read by <see cref="MapEnvProps"/>).
    /// <para>Every piece must stand on flat, walkable ground (NavMesh) inside the playable circle, clear of terrain trees and rocks
    /// and of every existing collider (rails, depot, bunkers, vehicles, water edges) with a margin; building floors sit at the lowest
    /// terrain point under them so nothing floats. Sites are kept apart so they become separate points of interest.</para>
    /// Deterministic (fixed candidate order, no randomness): running it again on the same map gives the same layout.
    /// Batchmode: -executeMethod Railbound.Editor.EnvPropsPlanner.PlanMap2
    /// </summary>
    public static class EnvPropsPlanner
    {
        private const string ScenePath = "Assets/TerrainDemoScene_HDRP/Scenes/MAP-2.unity";
        private const string LayoutPath = "Assets/Project/Resources/EnvProps/MAP-2.asset";

        private static readonly Vector3 PlayCenter = new Vector3(0f, 0f, 15f);   // BRZoneManager start centre
        private const float PlayRadius = 470f;                                    // zone starts at 550: keep sites well inside

        private struct E   // one element of a site template
        {
            public string id; public float x, z, yaw; public bool required;
            public E(string id, float x, float z, float yaw, bool required = false) { this.id = id; this.x = x; this.z = z; this.yaw = yaw; this.required = required; }
        }

        private sealed class Template { public string Name; public float Radius; public float Separation; public E[] Elements; }

        private static readonly Template[] Templates =
        {
            new Template { Name = "Rust Hollow", Radius = 42f, Separation = 170f, Elements = new[]
            {
                new E("Shop", 0, 0, 0, true),
                new E("RustyHouseA", -27, 10, 95, true), new E("RustyHouseB", 26, 12, -95, true), new E("RustyStiltHouse", 2, 33, 180, true),
                new E("Watchtower", -29, -22, 40, true),
                new E("Fence4", -18, -22, 0), new E("Fence1", -15, -22, 0), new E("Fence2", -12, -22, 0),
                new E("Fence5", 12, -22, 0), new E("Fence3", 15, -22, 0), new E("Fence4", 18, -22, 0),
                new E("Barrier7", 6, -16, 25), new E("Barrier9", -6, -17, -15), new E("Barrier6", 14, 28, 90), new E("Barrier10", -15, 30, 70),
                new E("Crate", 9, -12, 10), new E("Crate", 9.6f, -10.8f, 80), new E("Crate", -11, 22, 35), new E("Crate", 20, -3, 0),
                new E("Crate", -20, -4, 60), new E("Crate", -19.4f, -2.8f, 150),
            }},
            new Template { Name = "Old Pillars", Radius = 20f, Separation = 150f, Elements = new[]
            {
                new E("BrokenPillars", 0, 0, 0, true), new E("BrokenPillars", 10, 7, 72, true), new E("BrokenPillars", -9, 8, 200, true),
                new E("Barrier11", 0, -11, 0), new E("Barrier4", 12, -6, 60), new E("Barrier13", -12, -5, -60),
                new E("Crate", 3, 12, 20), new E("Crate", -3, -6, 75), new E("Barrier5", 6, 16, 10),
            }},
            new Template { Name = "Hut Camp", Radius = 22f, Separation = 150f, Elements = new[]
            {
                new E("Hut", 0, 0, 0, true), new E("Watchtower", 13, -11, 20, true),
                new E("Fence4", -9, -9, 45), new E("Fence1", -11, -6.8f, 45), new E("Fence5", 9, 9, 225), new E("Fence2", 11, 6.8f, 225),
                new E("Crate", 6, 3, 15), new E("Crate", 6.4f, 4.4f, 105), new E("Barrier13", -6, 9, 110), new E("Barrier8", 0, -10, 0),
            }},
            new Template { Name = "Stilt Hut Camp", Radius = 22f, Separation = 150f, Elements = new[]
            {
                new E("RustyStiltHouse", 0, 0, 30, true), new E("Hut", -14, -8, 160, true),
                new E("Fence3", 10, -10, 0), new E("Fence5", 13, -10, 0), new E("Crate", 8, 6, 40), new E("Crate", -6, 10, 0),
                new E("Barrier9", 2, -14, 15),
            }},
            new Template { Name = "Checkpoint", Radius = 20f, Separation = 150f, Elements = new[]
            {
                new E("Barrier1", -7, 0, 90, true), new E("Barrier2", 7, 0, 90, true), new E("Barrier12", -12, 6, 0), new E("Barrier3", 12, 6, 0),
                new E("Barrier6", -2, -6, 0), new E("Barrier8", 2.5f, -6, 0), new E("Barrier7", 0, 8, 90),
                new E("Watchtower", 15, -9, 0, true), new E("Crate", -10, -7, 10), new E("Crate", -9.4f, -5.8f, 95), new E("Barrier14", 5, 12, 90),
            }},
        };

        // small cover clusters spread over the playable area
        private static readonly E[][] Clusters =
        {
            new[] { new E("Barrier10", 0, 0, 0, true), new E("Crate", 1.6f, 1.2f, 20), new E("Crate", 1.9f, -1.3f, 80) },
            new[] { new E("Barrier4", 0, 0, 0, true), new E("Barrier13", 3.2f, 2.6f, 90) },
            new[] { new E("Fence2", 0, 0, 0, true), new E("Fence4", 3f, 0, 0), new E("Crate", 1.5f, -2f, 35) },
            new[] { new E("Barrier9", 0, 0, 0, true), new E("Barrier6", 2.4f, 2.4f, 90), new E("Crate", -1.5f, 2f, 10) },
            new[] { new E("BrokenPillars", 0, 0, 0, true), new E("Crate", 3f, -3f, 45) },
        };
        private const int ClusterCount = 18;

        private sealed class Footprint { public GameObject Prefab; public Vector3 Center, Size; public bool Building; }

        [MenuItem("Railbound/Map/Plan Env Props (MAP-2)")]
        public static void PlanMap2()
        {
            var sb = new StringBuilder();
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Physics.SyncTransforms();

            var prefabs = new Dictionary<string, Footprint>();
            foreach (var id in EnvPropsBuilder.PieceIds)
            {
                var go = AssetDatabase.LoadAssetAtPath<GameObject>($"{EnvPropsBuilder.PrefabDir}/Env_{id}.prefab");
                if (go == null) { sb.AppendLine("missing prefab " + id); continue; }
                var obs = go.GetComponent<NavMeshObstacle>();
                prefabs[id] = new Footprint
                {
                    Prefab = go, Center = obs.center, Size = obs.size,
                    Building = obs.size.x * obs.size.z > 30f,
                };
            }

            var terrains = UnityEngine.Object.FindObjectsByType<Terrain>(FindObjectsSortMode.None)
                .Where(t => t.isActiveAndEnabled && t.GetComponent<TerrainCollider>() != null && t.terrainData != null).ToArray();
            var trees = new List<Vector3>();
            foreach (var t in terrains)
            {
                var d = t.terrainData;
                foreach (var ti in d.treeInstances)
                    trees.Add(Vector3.Scale(ti.position, d.size) + t.transform.position);
            }
            var treeGrid = new SpatialGrid(trees, 8f);
            sb.AppendLine($"terrains={terrains.Length} treesAndRocks={trees.Count}");

            var layout = AssetDatabase.LoadAssetAtPath<EnvPropLayout>(LayoutPath);
            if (layout == null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LayoutPath));
                layout = ScriptableObject.CreateInstance<EnvPropLayout>();
                AssetDatabase.CreateAsset(layout, LayoutPath);
            }
            layout.sceneName = scene.name;
            layout.sites.Clear();
            layout.items.Clear();

            var taken = new List<(Vector3 c, float r)>();

            // ---- sites: candidates on a 16 m grid, the flattest valid one (8 rotations) wins, greedy, kept apart
            var candidates = new List<Vector3>();
            for (float x = -PlayRadius; x <= PlayRadius; x += 16f)
                for (float z = -PlayRadius; z <= PlayRadius; z += 16f)
                {
                    var p = PlayCenter + new Vector3(x, 0f, z);
                    if (new Vector2(x, z).magnitude <= PlayRadius - 30f) candidates.Add(p);
                }

            foreach (var tpl in Templates)
            {
                Placement best = null;
                foreach (var c in candidates)
                {
                    if (taken.Any(t => Flat(t.c, c) < Mathf.Max(tpl.Separation, t.r + tpl.Radius + 40f))) continue;
                    for (int rot = 0; rot < 8; rot++)
                    {
                        var pl = TryPlace(tpl.Elements, c, rot * 45f, prefabs, terrains, treeGrid, tpl.Radius);
                        if (pl == null) continue;
                        if (best == null || pl.Score < best.Score) best = pl;
                    }
                }
                if (best == null) { sb.AppendLine($"SITE {tpl.Name}: no valid spot"); continue; }
                Commit(layout, tpl.Name, tpl.Radius, best);
                taken.Add((best.Center, tpl.Radius));
                sb.AppendLine($"SITE {tpl.Name}: center={best.Center.ToString("F1")} yaw={best.Yaw} pieces={best.Items.Count}/{tpl.Elements.Length} flatness={best.Score:F2}");
            }

            // ---- cover clusters: fixed pseudo-random candidate order (seeded), spread out
            var rng = new System.Random(20261206);
            var order = candidates.OrderBy(_ => rng.Next()).ToList();
            int clusters = 0;
            foreach (var c in order)
            {
                if (clusters >= ClusterCount) break;
                if (taken.Any(t => Flat(t.c, c) < t.r + 55f)) continue;
                var tpl = Clusters[clusters % Clusters.Length];
                var pl = TryPlace(tpl, c, (clusters * 67) % 360, prefabs, terrains, treeGrid, 6f);
                if (pl == null) continue;
                string name = "Cover " + (clusters + 1);
                Commit(layout, name, 6f, pl);
                taken.Add((pl.Center, 6f));
                clusters++;
            }
            sb.AppendLine($"cover clusters: {clusters}/{ClusterCount}");
            sb.AppendLine($"total items: {layout.items.Count}");

            EditorUtility.SetDirty(layout);
            AssetDatabase.SaveAssets();
            string report = sb.ToString();
            File.WriteAllText(Path.Combine(Application.dataPath, "..", "Logs", "EnvPropsPlanner.txt"), report);
            Debug.Log("[EnvPropsPlanner]\n" + report);
        }

        private sealed class Placement
        {
            public Vector3 Center; public float Yaw; public float Score;
            public List<EnvPropLayout.Item> Items = new List<EnvPropLayout.Item>();
        }

        private static void Commit(EnvPropLayout layout, string site, float radius, Placement pl)
        {
            layout.sites.Add(new EnvPropLayout.Site { name = site, center = pl.Center, radius = radius });
            foreach (var it in pl.Items) { var i = it; i.site = site; layout.items.Add(i); }
        }

        private static Placement TryPlace(E[] elements, Vector3 center, float yaw, Dictionary<string, Footprint> prefabs,
            Terrain[] terrains, SpatialGrid trees, float radius)
        {
            var pl = new Placement { Center = center, Yaw = yaw };
            var rot = Quaternion.Euler(0f, yaw, 0f);
            var placedBoxes = new List<(Vector3 c, Vector3 half, Quaternion r)>();
            float flatSum = 0f;
            foreach (var e in elements)
            {
                if (!prefabs.TryGetValue(e.id, out var fp)) { if (e.required) return null; continue; }
                var pos = center + rot * new Vector3(e.x, 0f, e.z);
                var r = rot * Quaternion.Euler(0f, e.yaw, 0f);
                if (!Check(fp, pos, r, terrains, trees, placedBoxes, out float groundY, out float spread))
                {
                    if (e.required) return null;
                    continue;
                }
                pos.y = groundY;
                var half = fp.Size * 0.5f;
                placedBoxes.Add((pos + r * fp.Center, half, r));
                pl.Items.Add(new EnvPropLayout.Item { prefab = fp.Prefab, position = pos, yaw = r.eulerAngles.y });
                flatSum += spread * (fp.Building ? 3f : 1f);
            }
            // the site centre must be reachable on foot
            if (!NavMesh.SamplePosition(center + Vector3.up * Height(terrains, center), out _, 6f, NavMesh.AllAreas)) return null;
            pl.Center.y = Height(terrains, center);
            pl.Score = flatSum - pl.Items.Count * 0.05f;   // flatter and more complete is better
            return pl;
        }

        /// <summary>Flat, walkable, clear ground under the rotated footprint (plus a margin); outputs the floor height.</summary>
        private static bool Check(Footprint fp, Vector3 pos, Quaternion r, Terrain[] terrains, SpatialGrid trees,
            List<(Vector3 c, Vector3 half, Quaternion r)> siteBoxes, out float groundY, out float spread)
        {
            groundY = 0f; spread = 0f;
            if (Flat(pos, PlayCenter) > PlayRadius) return false;

            float margin = fp.Building ? 2.5f : 0.8f;
            var half = new Vector3(fp.Size.x * 0.5f + margin, 0f, fp.Size.z * 0.5f + margin);
            var c = pos + r * new Vector3(fp.Center.x, 0f, fp.Center.z);

            // terrain heights over the footprint (corners, edge midpoints, centre)
            float lo = float.MaxValue, hi = float.MinValue;
            for (int ix = -2; ix <= 2; ix++)
                for (int iz = -2; iz <= 2; iz++)
                {
                    var p = c + r * new Vector3(half.x * ix / 2f, 0f, half.z * iz / 2f);
                    var t = TerrainAt(terrains, p);
                    if (t == null) return false;
                    float h = t.SampleHeight(p) + t.transform.position.y;
                    lo = Mathf.Min(lo, h); hi = Mathf.Max(hi, h);
                }
            spread = hi - lo;
            if (spread > (fp.Building ? 1.4f : 0.7f)) return false;
            groundY = lo - (fp.Building ? 0.08f : 0.03f);   // sit a hair into the ground: never a gap on the low side

            // terrain trees and rocks inside the footprint
            float reach = Mathf.Max(half.x, half.z) * 1.42f;
            foreach (var tp in trees.Near(c, reach))
            {
                var local = Quaternion.Inverse(r) * (tp - c);
                if (Mathf.Abs(local.x) < half.x + 0.6f && Mathf.Abs(local.z) < half.z + 0.6f) return false;
            }

            // existing colliders of the map (rails, depot, bunkers, water volumes, vehicles ...), terrain excluded
            var boxCenter = new Vector3(c.x, groundY + fp.Size.y * 0.5f + 0.4f, c.z);
            var boxHalf = new Vector3(half.x, Mathf.Max(0.5f, fp.Size.y * 0.5f), half.z);
            foreach (var col in Physics.OverlapBox(boxCenter, boxHalf, r, ~0, QueryTriggerInteraction.Ignore))
            {
                if (col is TerrainCollider) continue;
                return false;
            }

            // the other pieces of this site
            foreach (var b in siteBoxes)
                if (BoxesOverlap(boxCenter, new Vector3(fp.Size.x * 0.5f + 0.3f, boxHalf.y, fp.Size.z * 0.5f + 0.3f), r, b.c, b.half, b.r)) return false;

            // the piece's centre must be on the walkable NavMesh (not water, not cliffs)
            if (!NavMesh.SamplePosition(new Vector3(c.x, lo, c.z), out var hit, 3f, NavMesh.AllAreas)) return false;
            if (Mathf.Abs(hit.position.y - lo) > 2.5f) return false;
            return true;
        }

        private static bool BoxesOverlap(Vector3 ca, Vector3 ha, Quaternion ra, Vector3 cb, Vector3 hb, Quaternion rb)
        {
            // separating axis test in the horizontal plane (both boxes are yaw-only)
            var axes = new[] { ra * Vector3.right, ra * Vector3.forward, rb * Vector3.right, rb * Vector3.forward };
            var d = cb - ca; d.y = 0f;
            foreach (var ax in axes)
            {
                float pa = Mathf.Abs(Vector3.Dot(ra * Vector3.right, ax)) * ha.x + Mathf.Abs(Vector3.Dot(ra * Vector3.forward, ax)) * ha.z;
                float pb = Mathf.Abs(Vector3.Dot(rb * Vector3.right, ax)) * hb.x + Mathf.Abs(Vector3.Dot(rb * Vector3.forward, ax)) * hb.z;
                if (Mathf.Abs(Vector3.Dot(d, ax)) > pa + pb) return false;
            }
            return true;
        }

        private static Terrain TerrainAt(Terrain[] terrains, Vector3 p)
        {
            foreach (var t in terrains)
            {
                var o = t.transform.position; var s = t.terrainData.size;
                if (p.x >= o.x && p.x <= o.x + s.x && p.z >= o.z && p.z <= o.z + s.z && t.terrainData.heightmapResolution > 1000) return t;
            }
            foreach (var t in terrains)
            {
                var o = t.transform.position; var s = t.terrainData.size;
                if (p.x >= o.x && p.x <= o.x + s.x && p.z >= o.z && p.z <= o.z + s.z) return t;
            }
            return null;
        }

        private static float Height(Terrain[] terrains, Vector3 p)
        {
            var t = TerrainAt(terrains, p);
            return t == null ? 0f : t.SampleHeight(p) + t.transform.position.y;
        }

        private static float Flat(Vector3 a, Vector3 b) { a.y = 0f; b.y = 0f; return Vector3.Distance(a, b); }

        private sealed class SpatialGrid
        {
            private readonly float cell;
            private readonly Dictionary<Vector2Int, List<Vector3>> cells = new Dictionary<Vector2Int, List<Vector3>>();
            public SpatialGrid(IEnumerable<Vector3> pts, float cell)
            {
                this.cell = cell;
                foreach (var p in pts)
                {
                    var k = Key(p);
                    if (!cells.TryGetValue(k, out var l)) cells[k] = l = new List<Vector3>();
                    l.Add(p);
                }
            }
            private Vector2Int Key(Vector3 p) => new Vector2Int(Mathf.FloorToInt(p.x / cell), Mathf.FloorToInt(p.z / cell));
            public IEnumerable<Vector3> Near(Vector3 p, float r)
            {
                int n = Mathf.CeilToInt(r / cell);
                var k = Key(p);
                for (int x = -n; x <= n; x++)
                    for (int z = -n; z <= n; z++)
                        if (cells.TryGetValue(new Vector2Int(k.x + x, k.y + z), out var l))
                            foreach (var q in l) yield return q;
            }
        }
    }
}
#endif
