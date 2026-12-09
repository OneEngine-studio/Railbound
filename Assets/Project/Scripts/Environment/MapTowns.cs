using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace Railbound.EnvProps
{
    /// <summary>
    /// MAP-2's towns: enterable buildings built in code when the map loads (the map scene is not in git; same idea as <see cref="MapEnvProps"/>).
    /// <para>
    /// Four towns are placed on the flattest open ground inside the play circle, each a street of houses (one and two storeys, with
    /// stairs and an upper floor), a warehouse, garages and a water tower to spot from the plane. Walls have door and window openings
    /// and solid colliders; each wall piece that stands on the ground carves the baked NavMesh, so bots walk in through doors.
    /// </para>
    /// <para>
    /// Everything is decided from the terrain and the colliders already in the scene (after the env props), with a fixed seed, so
    /// the dedicated server and every client build the same towns (compare the logged hash) and nothing has to cross the network.
    /// A headless server keeps colliders and obstacles and builds no meshes. <c>-notowns</c> switches it off.
    /// </para>
    /// <see cref="IndoorSpots"/> are ground-floor spots inside buildings, for loot.
    /// </summary>
    public static class MapTowns
    {
        public const string RootName = "[Towns]";
        public const string SceneName = "MAP-2";

        public static readonly List<Vector3> IndoorSpots = new List<Vector3>();
        public static int LastBuildingCount { get; private set; }
        public static uint LastHash { get; private set; }
        public static readonly List<string> TownNames = new List<string>();
        /// <summary>Each ground-floor door: a point 2.5 m outside it and one 1.5 m inside, at floor height (for tests).</summary>
        public static readonly List<(Vector3 outside, Vector3 inside)> Doors = new List<(Vector3, Vector3)>();
        private static readonly List<(Vector3 pos, Vector2 size, float yaw)> Footprints = new List<(Vector3, Vector2, float)>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            Build(SceneManager.GetActiveScene());
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => Build(scene);

        private static bool Disabled()
        {
            foreach (var a in System.Environment.GetCommandLineArgs())
                if (string.Equals(a, "-notowns", System.StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static bool Headless =>
            Application.isBatchMode || SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null;

        // ------------------------------------------------------------------ layout
        private static readonly string[] Names = { "DEPOT TOWN", "QUARRY WORKS", "RADAR BASE", "FARMSTEAD" };
        private static readonly Vector3 MapCenter = new Vector3(-20f, 0f, -30f);
        private const float SearchRadius = 290f, TownSpacing = 150f, TownRadius = 34f;

        private enum Kind { House, TallHouse, Warehouse, Garage, WaterTower }
        // footprint (x = width along the street, z = depth), in metres
        private static Vector2 Footprint(Kind k) => k switch
        {
            Kind.House => new Vector2(8f, 10f),
            Kind.TallHouse => new Vector2(10f, 12f),
            Kind.Warehouse => new Vector2(18f, 24f),
            Kind.Garage => new Vector2(8f, 7f),
            _ => new Vector2(6f, 6f),
        };
        private static readonly Kind[] TownPlan = { Kind.Warehouse, Kind.TallHouse, Kind.House, Kind.TallHouse, Kind.Garage, Kind.House, Kind.WaterTower, Kind.Garage };

        public static int Build(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded || scene.name != SceneName || Disabled()) return 0;
            foreach (var root in scene.GetRootGameObjects()) if (root.name == RootName) return 0;   // already built
            MapEnvProps.Build(scene);   // the towns keep clear of the props, so those must stand first (no-op when built)
            if (Terrain.activeTerrains.Length == 0) { Debug.LogWarning("[Towns] no terrain: no towns"); return 0; }

            float started = Time.realtimeSinceStartup;
            var holder = new GameObject(RootName);
            SceneManager.MoveGameObjectToScene(holder, scene);
            holder.isStatic = true;
            IndoorSpots.Clear();
            TownNames.Clear();
            Footprints.Clear();
            Doors.Clear();
            var kit = new Kit(Headless);

            uint hash = 2166136261u;
            int buildings = 0;
            var centres = PickTownCentres(Names.Length);
            for (int t = 0; t < centres.Count; t++)
            {
                var town = new GameObject(Names[t]);
                town.transform.SetParent(holder.transform, false);
                TownNames.Add(Names[t]);
                // the street runs along the slope's level line, buildings face it from both sides
                float streetYaw = (t * 67f + 20f) % 180f;
                var rng = new System.Random(9173 + t * 101);
                int slot = 0;
                foreach (var kind in TownPlan)
                {
                    if (!PlaceOne(kit, town.transform, kind, centres[t], streetYaw, ref slot, rng, out Vector3 pos, out float yaw)) continue;
                    hash = Mix(hash, (int)kind);
                    hash = Mix(hash, Mathf.RoundToInt(pos.x * 10f));
                    hash = Mix(hash, Mathf.RoundToInt(pos.y * 10f));
                    hash = Mix(hash, Mathf.RoundToInt(pos.z * 10f));
                    hash = Mix(hash, Mathf.RoundToInt(yaw));
                    buildings++;
                }
            }

            if (!kit.Headless) ClearVegetation();
            Physics.SyncTransforms();
            PlaceLootPoints(holder.transform);
            LastBuildingCount = buildings;
            LastHash = hash;
            string where = "";
            for (int i = 0; i < centres.Count; i++) where += $" {Names[i]} {centres[i]:F0}";
            Debug.Log($"[Towns] {scene.name}: {buildings} buildings in {centres.Count} towns:{where}; indoor spots {IndoorSpots.Count} hash={hash:X8} " +
                      $"colliders={holder.GetComponentsInChildren<Collider>(true).Length} headless={kit.Headless} in {(Time.realtimeSinceStartup - started) * 1000f:F0} ms");
            return buildings;
        }

        // the flattest open places inside the play circle, far enough apart (a fixed grid: the same answer on every peer)
        private static List<Vector3> PickTownCentres(int count)
        {
            var scored = new List<(float score, Vector3 p)>();
            for (float x = -SearchRadius; x <= SearchRadius; x += 20f)
                for (float z = -SearchRadius; z <= SearchRadius; z += 20f)
                {
                    if (x * x + z * z > SearchRadius * SearchRadius) continue;
                    var c = MapCenter + new Vector3(x, 0f, z);
                    if (!Ground(c, out float h)) continue;
                    float lo = h, hi = h;
                    bool ok = true;
                    for (int i = 0; i < 16 && ok; i++)
                    {
                        float a = i * Mathf.PI / 8f, r = i % 2 == 0 ? TownRadius : TownRadius * 0.5f;
                        if (!Ground(c + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r), out float g)) ok = false;
                        lo = Mathf.Min(lo, g); hi = Mathf.Max(hi, g);
                    }
                    if (!ok || hi - lo > 6f) continue;
                    int blocked = Physics.OverlapBox(new Vector3(c.x, h + 4f, c.z), new Vector3(TownRadius * 0.6f, 3f, TownRadius * 0.6f), Quaternion.identity, ~0, QueryTriggerInteraction.Ignore).Length
                                  - TerrainHits(new Vector3(c.x, h + 4f, c.z), TownRadius * 0.6f);
                    scored.Add((hi - lo + blocked * 2f + (x * x + z * z) * 0.00002f, new Vector3(c.x, h, c.z)));
                }
            scored.Sort((a, b) => a.score != b.score ? a.score.CompareTo(b.score) : a.p.x != b.p.x ? a.p.x.CompareTo(b.p.x) : a.p.z.CompareTo(b.p.z));
            var picked = new List<Vector3>();
            foreach (var s in scored)
            {
                bool far = true;
                foreach (var p in picked) if (Vector2.Distance(new Vector2(p.x, p.z), new Vector2(s.p.x, s.p.z)) < TownSpacing) { far = false; break; }
                if (!far) continue;
                picked.Add(s.p);
                if (picked.Count == count) break;
            }
            return picked;
        }

        private static int TerrainHits(Vector3 c, float half)
        {
            int n = 0;
            foreach (var col in Physics.OverlapBox(c, new Vector3(half, 3f, half), Quaternion.identity, ~0, QueryTriggerInteraction.Ignore)) if (col is TerrainCollider) n++;
            return n;
        }


        // trees and grass must not grow through floors: drop the terrain's trees and grass under every footprint (drawn only, so the
        // server skips it). In the editor this would change the map's terrain asset itself, so there it is only reported.
        private static void ClearVegetation()
        {
#if UNITY_EDITOR
            Debug.Log("[Towns] editor: trees and grass under the buildings are kept (clearing them would edit the terrain asset)");
#else
            foreach (var t in Terrain.activeTerrains)
            {
                var data = t.terrainData; var o = t.transform.position; var size = data.size;
                var trees = new List<TreeInstance>(data.treeInstances);
                int before = trees.Count;
                trees.RemoveAll(tr => Inside(new Vector3(o.x + tr.position.x * size.x, 0f, o.z + tr.position.z * size.z), 2f));
                if (trees.Count != before) data.SetTreeInstances(trees.ToArray(), true);
                int res = data.detailResolution;
                if (res <= 0 || data.detailPrototypes.Length == 0) continue;
                foreach (var f in Footprints)
                {
                    float r = Mathf.Max(f.size.x, f.size.y) * 0.75f;
                    int x0 = Mathf.Clamp(Mathf.FloorToInt((f.pos.x - r - o.x) / size.x * res), 0, res - 1), x1 = Mathf.Clamp(Mathf.CeilToInt((f.pos.x + r - o.x) / size.x * res), 0, res - 1);
                    int z0 = Mathf.Clamp(Mathf.FloorToInt((f.pos.z - r - o.z) / size.z * res), 0, res - 1), z1 = Mathf.Clamp(Mathf.CeilToInt((f.pos.z + r - o.z) / size.z * res), 0, res - 1);
                    if (x1 <= x0 || z1 <= z0) continue;
                    for (int layer = 0; layer < data.detailPrototypes.Length; layer++)
                    {
                        var map = data.GetDetailLayer(x0, z0, x1 - x0, z1 - z0, layer);
                        for (int z = 0; z < z1 - z0; z++)
                            for (int x = 0; x < x1 - x0; x++)
                                if (Inside(new Vector3(o.x + (x0 + x + 0.5f) * size.x / res, 0f, o.z + (z0 + z + 0.5f) * size.z / res), 0.5f)) map[z, x] = 0;
                        data.SetDetailLayer(x0, z0, layer, map);
                    }
                }
            }
#endif
        }

        // each indoor spot onto the floor under it (terrain, or the upper floor's slab), as a loot point BRMatchSetup uses
        private static void PlaceLootPoints(Transform holder)
        {
            var raw = new List<Vector3>(IndoorSpots);
            IndoorSpots.Clear();
            foreach (var p in raw)
            {
                if (!Physics.Raycast(p + Vector3.up * 1.2f, Vector3.down, out var hit, 4f, ~0, QueryTriggerInteraction.Ignore)) continue;
                var go = new GameObject("TownLoot");
                go.transform.SetParent(holder, false);
                go.transform.position = hit.point + Vector3.up * 0.05f;
                go.AddComponent<Railbound.BR.BRLootPoint>();
                IndoorSpots.Add(go.transform.position);
            }
        }

        private static bool Inside(Vector3 p, float margin)
        {
            foreach (var f in Footprints)
            {
                var local = Quaternion.Euler(0f, -f.yaw, 0f) * new Vector3(p.x - f.pos.x, 0f, p.z - f.pos.z);
                if (Mathf.Abs(local.x) <= f.size.x * 0.5f + margin && Mathf.Abs(local.z) <= f.size.y * 0.5f + margin) return true;
            }
            return false;
        }

        // lots along both sides of the street, tried in a fixed order until one is flat and free
        private static bool PlaceOne(Kit kit, Transform town, Kind kind, Vector3 centre, float streetYaw, ref int slot, System.Random rng, out Vector3 pos, out float yaw)
        {
            pos = Vector3.zero; yaw = 0f;
            Vector2 fp = Footprint(kind);
            var along = Quaternion.Euler(0f, streetYaw, 0f) * Vector3.right;
            var across = Quaternion.Euler(0f, streetYaw, 0f) * Vector3.forward;
            for (int attempt = 0; attempt < 14; attempt++, slot++)
            {
                int side = slot % 2 == 0 ? 1 : -1;
                float offset = ((slot / 2) - 1.5f) * 15f + (float)(rng.NextDouble() - 0.5) * 2f;
                float setback = 7f + fp.y * 0.5f;   // a 10 m street with a pavement
                var c = centre + along * offset + across * side * setback;
                yaw = streetYaw + (side > 0 ? 180f : 0f);   // the front faces the street
                var rot = Quaternion.Euler(0f, yaw, 0f);
                if (!Lot(c, fp, rot, out float lo, out float hi)) continue;
                if (hi - lo > (kind == Kind.Warehouse ? 0.8f : 0.6f)) continue;   // the floor sits on the highest ground: steps stay short
                var box = new Vector3(fp.x * 0.5f + 1.5f, 2.4f, fp.y * 0.5f + 1.5f);
                bool clear = true;
                foreach (var col in Physics.OverlapBox(new Vector3(c.x, hi + 2.6f, c.z), box, rot, ~0, QueryTriggerInteraction.Ignore))
                    if (!(col is TerrainCollider)) { clear = false; break; }
                if (!clear) continue;
                pos = new Vector3(c.x, lo, c.z);
                var b = new GameObject(kind.ToString());
                b.transform.SetParent(town, false);
                b.transform.SetPositionAndRotation(pos, rot);
                b.isStatic = true;
                kit.Begin(b.transform, hi - lo);
                Footprints.Add((pos, fp + new Vector2(1f, 1f), yaw));
                switch (kind)
                {
                    case Kind.House: House(kit, fp, 1, rng); break;
                    case Kind.TallHouse: House(kit, fp, 2, rng); break;
                    case Kind.Warehouse: Warehouse(kit, fp); break;
                    case Kind.Garage: Garage(kit, fp); break;
                    default: WaterTower(kit); break;
                }
                kit.End();
                Physics.SyncTransforms();   // the next lot must see this building
                slot++;
                return true;
            }
            return false;
        }

        // the terrain under a footprint (and its foundation): lowest and highest, sampled every 2 m or less so no bump comes up through the floor
        private static bool Lot(Vector3 c, Vector2 fp, Quaternion rot, out float lo, out float hi)
        {
            lo = float.MaxValue; hi = float.MinValue;
            int nx = Mathf.CeilToInt(fp.x / 2f), nz = Mathf.CeilToInt(fp.y / 2f);
            for (int i = 0; i <= nx; i++)
                for (int j = 0; j <= nz; j++)
                {
                    var p = c + rot * new Vector3((i / (float)nx - 0.5f) * (fp.x + 0.3f), 0f, (j / (float)nz - 0.5f) * (fp.y + 0.3f));
                    if (!Ground(p, out float h)) return false;
                    lo = Mathf.Min(lo, h); hi = Mathf.Max(hi, h);
                }
            return true;
        }

        private static bool Ground(Vector3 p, out float h)
        {
            foreach (var t in Terrain.activeTerrains)
            {
                var o = t.transform.position; var s = t.terrainData.size;
                if (p.x < o.x || p.z < o.z || p.x > o.x + s.x || p.z > o.z + s.z) continue;
                h = t.SampleHeight(p) + o.y;
                return true;
            }
            h = 0f;
            return false;
        }

        // ------------------------------------------------------------------ buildings (local space: x across the front, z depth, y up, origin at the lowest ground)
        private const float Storey = 3.3f, WallT = 0.25f, Slab = 0.25f;

        private static void House(Kit k, Vector2 fp, int storeys, System.Random rng)
        {
            float w = fp.x, d = fp.y, top = k.Base + Storey * storeys;
            int plaster = rng.Next(3);
            k.Mat = Mat.Plinth;
            k.Box(new Vector3(0f, k.Base * 0.5f - 0.15f, 0f), new Vector3(w + 0.3f, k.Base + 0.3f, d + 0.3f));   // foundation: its top is the ground floor
            k.Mat = plaster == 0 ? Mat.Plaster : plaster == 1 ? Mat.PlasterWarm : Mat.Brick;
            for (int s = 0; s < storeys; s++)
            {
                float y0 = k.Base + s * Storey;
                bool ground = s == 0;
                // front: a door on the ground floor, windows above; back: a back door and a window; sides: two windows
                k.WallX(-d * 0.5f, w, y0, Storey, ground ? new[] { Door(-w * 0.18f), Win(w * 0.25f) } : new[] { Win(-w * 0.25f), Win(w * 0.25f) }, ground);
                k.WallX(d * 0.5f, w, y0, Storey, ground ? new[] { Door(w * 0.2f), Win(-w * 0.22f) } : new[] { Win(0f) }, ground);
                k.WallZ(-w * 0.5f, d, y0, Storey, new[] { Win(-d * 0.22f), Win(d * 0.22f) }, ground);
                k.WallZ(w * 0.5f, d, y0, Storey, new[] { Win(-d * 0.22f), Win(d * 0.22f) }, ground);
                if (ground) k.Indoor(new Vector3(w * 0.1f, k.Base, d * 0.1f));
            }
            if (storeys > 1)
            {
                // upper floor with a stair well at the back left; a straight stair runs up along the left wall
                float sw = 1.2f, run = 5.6f, y1 = k.Base + Storey;   // about 33 degrees
                float wellX0 = -w * 0.5f + WallT, wellX1 = wellX0 + sw, wellZ0 = d * 0.5f - WallT - run, wellZ1 = d * 0.5f - WallT;
                k.Mat = Mat.Wood;
                k.Floor(-w * 0.5f + WallT, w * 0.5f - WallT, -d * 0.5f + WallT, d * 0.5f - WallT, y1, wellX0, wellX1, wellZ0, wellZ1);
                k.Stair(new Vector3((wellX0 + wellX1) * 0.5f, k.Base, wellZ0), new Vector3((wellX0 + wellX1) * 0.5f, y1, wellZ1), sw);
                k.Indoor(new Vector3(w * 0.15f, y1 + Slab, -d * 0.15f));
            }
            Roof(k, w, d, top);
        }

        private static void Warehouse(Kit k, Vector2 fp)
        {
            float w = fp.x, d = fp.y, h = 7f;
            k.Mat = Mat.Plinth;
            k.Box(new Vector3(0f, k.Base * 0.5f - 0.15f, 0f), new Vector3(w + 0.3f, k.Base + 0.3f, d + 0.3f));
            k.Mat = Mat.Metal;
            k.WallX(-d * 0.5f, w, k.Base, h, new[] { new Opening(0f, 6f, 0f, 5f), Door(w * 0.36f) }, true);
            k.WallX(d * 0.5f, w, k.Base, h, new[] { Door(-w * 0.3f), new Opening(w * 0.2f, 4f, 3.6f, 5.2f) }, true);
            k.WallZ(-w * 0.5f, d, k.Base, h, new[] { new Opening(-d * 0.25f, 3f, 3.6f, 5.2f), Door(0f), new Opening(d * 0.25f, 3f, 3.6f, 5.2f) }, true);
            k.WallZ(w * 0.5f, d, k.Base, h, new[] { new Opening(-d * 0.25f, 3f, 3.6f, 5.2f), new Opening(d * 0.25f, 3f, 3.6f, 5.2f) }, true);
            // a mezzanine along the back with a stair: a high spot inside
            k.Mat = Mat.Concrete;
            float my = k.Base + 3.4f;
            k.Floor(-w * 0.5f + WallT, w * 0.5f - WallT, d * 0.5f - 6f, d * 0.5f - WallT, my, 0f, 0f, 0f, 0f);
            k.Stair(new Vector3(-w * 0.5f + 1.2f, k.Base, d * 0.5f - 6f - 5.6f), new Vector3(-w * 0.5f + 1.2f, my, d * 0.5f - 6f), 1.4f);
            for (int i = -1; i <= 1; i += 2) k.Box(new Vector3(i * w * 0.25f, k.Base + 3.4f * 0.5f, d * 0.5f - 6f), new Vector3(0.35f, 3.4f, 0.35f));
            k.Indoor(new Vector3(-w * 0.2f, k.Base, -d * 0.2f));
            k.Indoor(new Vector3(w * 0.2f, k.Base, 0f));
            k.Indoor(new Vector3(0f, my + Slab, d * 0.5f - 3f));
            k.Mat = Mat.Roof;
            k.Box(new Vector3(0f, k.Base + h + Slab * 0.5f, 0f), new Vector3(w + 0.6f, Slab, d + 0.6f));
        }

        private static void Garage(Kit k, Vector2 fp)
        {
            float w = fp.x, d = fp.y, h = 3.6f;
            k.Mat = Mat.Plinth;
            k.Box(new Vector3(0f, k.Base * 0.5f - 0.15f, 0f), new Vector3(w + 0.3f, k.Base + 0.3f, d + 0.3f));
            k.Mat = Mat.Brick;
            k.WallX(-d * 0.5f, w, k.Base, h, new[] { new Opening(0f, 5.2f, 0f, 3f) }, true);
            k.WallX(d * 0.5f, w, k.Base, h, new[] { Win(w * 0.25f) }, true);
            k.WallZ(-w * 0.5f, d, k.Base, h, new[] { Door(d * 0.2f) }, true);
            k.WallZ(w * 0.5f, d, k.Base, h, new Opening[0], true);
            k.Indoor(new Vector3(0f, k.Base, d * 0.1f));
            k.Mat = Mat.Roof;
            k.Box(new Vector3(0f, k.Base + h + Slab * 0.5f, 0f), new Vector3(w + 0.5f, Slab, d + 0.5f));
        }

        // a landmark seen from the plane: four legs with braces and a tank 16 m up
        private static void WaterTower(Kit k)
        {
            float h = 16f, s = 2.4f;
            k.Mat = Mat.Roof;
            for (int i = 0; i < 4; i++)
            {
                float x = (i & 1) == 0 ? -s : s, z = (i & 2) == 0 ? -s : s;
                k.Box(new Vector3(x, k.Base + h * 0.5f - 0.5f, z), new Vector3(0.4f, h + k.Base + 1f, 0.4f));
            }
            for (float y = 4f; y < h; y += 5f)
            {
                k.Box(new Vector3(0f, k.Base + y, -s), new Vector3(s * 2f, 0.2f, 0.2f), collide: false);
                k.Box(new Vector3(0f, k.Base + y, s), new Vector3(s * 2f, 0.2f, 0.2f), collide: false);
                k.Box(new Vector3(-s, k.Base + y, 0f), new Vector3(0.2f, 0.2f, s * 2f), collide: false);
                k.Box(new Vector3(s, k.Base + y, 0f), new Vector3(0.2f, 0.2f, s * 2f), collide: false);
            }
            k.Mat = Mat.Rust;
            k.Box(new Vector3(0f, k.Base + h + 2.5f, 0f), new Vector3(s * 2.6f, 5f, s * 2.6f));
            k.Mat = Mat.Roof;
            k.Box(new Vector3(0f, k.Base + h + 5.2f, 0f), new Vector3(s * 2.2f, 0.4f, s * 2.2f));
        }

        private static void Roof(Kit k, float w, float d, float top)
        {
            k.Mat = Mat.Roof;
            k.Box(new Vector3(0f, top + Slab * 0.5f, 0f), new Vector3(w + 0.4f, Slab, d + 0.4f));
            k.Mat = Mat.Concrete;   // a low parapet: the roof line reads as a building from far away
            k.Box(new Vector3(0f, top + Slab + 0.35f, -d * 0.5f), new Vector3(w + 0.4f, 0.7f, 0.25f));
            k.Box(new Vector3(0f, top + Slab + 0.35f, d * 0.5f), new Vector3(w + 0.4f, 0.7f, 0.25f));
            k.Box(new Vector3(-w * 0.5f, top + Slab + 0.35f, 0f), new Vector3(0.25f, 0.7f, d + 0.4f));
            k.Box(new Vector3(w * 0.5f, top + Slab + 0.35f, 0f), new Vector3(0.25f, 0.7f, d + 0.4f));
        }

        private struct Opening
        {
            public float centre, width, bottom, top;
            public Opening(float c, float w, float b, float t) { centre = c; width = w; bottom = b; top = t; }
        }
        private static Opening Door(float c) => new Opening(c, 1.3f, 0f, 2.3f);
        private static Opening Win(float c) => new Opening(c, 1.3f, 1.0f, 2.2f);

        private static uint Mix(uint h, int v) { unchecked { h ^= (uint)v; h *= 16777619u; return h; } }

        // ------------------------------------------------------------------ geometry
        private enum Mat { Plaster, PlasterWarm, Brick, Concrete, Plinth, Metal, Roof, Rust, Wood, Trim }

        /// <summary>Collects one building's boxes: colliders (and NavMesh carving for ground pieces) at once, one mesh per material at the end.</summary>
        private class Kit
        {
            public readonly bool Headless;
            public Mat Mat;
            public float Base;   // height of the floor above the lowest ground under the footprint
            private Transform building;
            private readonly Dictionary<Mat, MeshData> meshes = new Dictionary<Mat, MeshData>();
            private static Material[] materials;

            private class MeshData { public readonly List<Vector3> v = new List<Vector3>(); public readonly List<Vector3> n = new List<Vector3>(); public readonly List<Vector2> uv = new List<Vector2>(); public readonly List<int> t = new List<int>(); }

            public Kit(bool headless) { Headless = headless; }

            public void Begin(Transform b, float rise) { building = b; Base = rise + 0.18f; meshes.Clear(); }   // the floor clears the highest ground under the footprint

            public void Indoor(Vector3 local) => IndoorSpots.Add(building.TransformPoint(local + Vector3.up * 0.2f));

            public void Box(Vector3 centre, Vector3 size, bool collide = true, bool carve = false)
            {
                if (collide)
                {
                    var go = new GameObject("Wall");
                    go.isStatic = true;
                    go.transform.SetParent(building, false);
                    go.transform.localPosition = centre;
                    var bc = go.AddComponent<BoxCollider>();
                    bc.size = size;
                    if (carve)
                    {
                        var ob = go.AddComponent<NavMeshObstacle>();
                        ob.shape = NavMeshObstacleShape.Box;
                        ob.size = size + new Vector3(0.1f, 0f, 0.1f);
                        ob.carving = true;
                        ob.carveOnlyStationary = true;
                    }
                }
                if (Headless) return;
                if (!meshes.TryGetValue(Mat, out var m)) meshes[Mat] = m = new MeshData();
                AddBoxMesh(m, centre, size);
            }

            // a wall along x at depth z (front/back), with openings; pieces that touch the ground carve the NavMesh
            public void WallX(float z, float length, float y0, float h, Opening[] openings, bool ground) => Wall(true, z, length, y0, h, openings, ground);
            public void WallZ(float x, float length, float y0, float h, Opening[] openings, bool ground) => Wall(false, x, length, y0, h, openings, ground);

            private void Wall(bool alongX, float at, float length, float y0, float h, Opening[] openings, bool ground)
            {
                var ops = new List<Opening>(openings);
                ops.Sort((a, b) => a.centre.CompareTo(b.centre));
                float from = -length * 0.5f;
                float bottom = ground ? -Base : 0f;   // ground-floor walls reach down to the lowest ground
                foreach (var o in ops)
                {
                    float l = o.centre - o.width * 0.5f, r = o.centre + o.width * 0.5f;
                    Piece(alongX, at, from, l, y0 + bottom, y0 + h, ground);
                    if (o.bottom > 0.01f) Piece(alongX, at, l, r, y0 + bottom, y0 + o.bottom, ground);   // sill
                    if (o.top < h - 0.01f) Piece(alongX, at, l, r, y0 + o.top, y0 + h, false);           // lintel
                    from = r;
                }
                Piece(alongX, at, from, length * 0.5f, y0 + bottom, y0 + h, ground);
                if (ground)
                    foreach (var o in ops)
                    {
                        if (o.bottom > 0.01f) continue;
                        Steps(alongX, at, o.centre, o.width);
                        var outward = alongX ? new Vector3(0f, 0f, Mathf.Sign(at)) : new Vector3(Mathf.Sign(at), 0f, 0f);
                        var door = alongX ? new Vector3(o.centre, Base, at) : new Vector3(at, Base, o.centre);
                        Doors.Add((building.TransformPoint(door + outward * 2.5f), building.TransformPoint(door - outward * 1.5f)));
                    }
                if (Headless) return;
                var wallMat = Mat;
                Mat = Mat.Trim;   // frames and sills, proud of both faces: the openings read as doors and windows
                foreach (var o in ops)
                {
                    float l = o.centre - o.width * 0.5f, r = o.centre + o.width * 0.5f, t = WallT + 0.08f, f = 0.12f;
                    float top = Mathf.Min(o.top, h);
                    Frame(alongX, at, l - f, l, y0 + o.bottom, y0 + top + f, t);
                    Frame(alongX, at, r, r + f, y0 + o.bottom, y0 + top + f, t);
                    if (o.top < h - 0.01f) Frame(alongX, at, l - f, r + f, y0 + top, y0 + top + f, t);
                    if (o.bottom > 0.01f) Frame(alongX, at, l - f * 1.5f, r + f * 1.5f, y0 + o.bottom - 0.08f, y0 + o.bottom, WallT + 0.2f);
                }
                Mat = wallMat;
            }

            // steps down from a door to the ground outside it: drawn treads, one ramp collider to walk on
            private void Steps(bool alongX, float at, float centre, float width)
            {
                var outward = alongX ? new Vector3(0f, 0f, Mathf.Sign(at)) : new Vector3(Mathf.Sign(at), 0f, 0f);
                var door = alongX ? new Vector3(centre, Base, at) : new Vector3(at, Base, centre);
                door += outward * (WallT * 0.5f + 0.05f);
                if (!MapTowns.Ground(building.TransformPoint(door + outward * 1f), out float gy)) return;
                gy -= building.position.y;
                float rise = Base - gy;
                if (rise < 0.2f) return;   // the character steps up that much by itself
                int n = Mathf.CeilToInt(rise / 0.17f);
                float tread = 0.3f, run = n * tread, w = width + 0.4f;
                var keep = Mat;
                Mat = Mat.Plinth;
                for (int i = 0; i < n; i++)
                {
                    float top = Base - i * rise / n, bottom = gy - 0.3f;
                    var c = door + outward * (i + 0.5f) * tread;
                    c.y = (top + bottom) * 0.5f;
                    var size = alongX ? new Vector3(w, top - bottom, tread) : new Vector3(tread, top - bottom, w);
                    Box(c, size, collide: false);
                }
                Mat = keep;
                var ramp = new GameObject("Steps");
                ramp.isStatic = true;
                ramp.transform.SetParent(building, false);
                ramp.transform.localPosition = door + outward * run * 0.5f + Vector3.down * (rise * 0.5f);   // door.y is the floor
                ramp.transform.localRotation = Quaternion.LookRotation(outward) * Quaternion.Euler(Mathf.Atan2(rise, run) * Mathf.Rad2Deg, 0f, 0f);
                ramp.AddComponent<BoxCollider>().size = new Vector3(w, 0.1f, Mathf.Sqrt(rise * rise + run * run));
            }

            private void Frame(bool alongX, float at, float a0, float a1, float y0, float y1, float depth)
            {
                float mid = (a0 + a1) * 0.5f, len = a1 - a0;
                var c = alongX ? new Vector3(mid, (y0 + y1) * 0.5f, at) : new Vector3(at, (y0 + y1) * 0.5f, mid);
                var sz = alongX ? new Vector3(len, y1 - y0, depth) : new Vector3(depth, y1 - y0, len);
                Box(c, sz, collide: false);
            }

            private void Piece(bool alongX, float at, float a0, float a1, float y0, float y1, bool carve)
            {
                if (a1 - a0 < 0.02f || y1 - y0 < 0.02f) return;
                float mid = (a0 + a1) * 0.5f, len = a1 - a0;
                var c = alongX ? new Vector3(mid, (y0 + y1) * 0.5f, at) : new Vector3(at, (y0 + y1) * 0.5f, mid);
                var s = alongX ? new Vector3(len, y1 - y0, WallT) : new Vector3(WallT, y1 - y0, len);
                Box(c, s, true, carve);
            }

            // a floor slab with an optional rectangular hole (the stair well)
            public void Floor(float x0, float x1, float z0, float z1, float y, float hx0, float hx1, float hz0, float hz1)
            {
                float cy = y + Slab * 0.5f;
                if (hx1 - hx0 < 0.01f) { Box(new Vector3((x0 + x1) * 0.5f, cy, (z0 + z1) * 0.5f), new Vector3(x1 - x0, Slab, z1 - z0)); return; }
                Slab4(x0, x1, z0, hz0, cy); Slab4(x0, x1, hz1, z1, cy);
                Slab4(x0, hx0, hz0, hz1, cy); Slab4(hx1, x1, hz0, hz1, cy);
            }

            private void Slab4(float x0, float x1, float z0, float z1, float cy)
            {
                if (x1 - x0 < 0.02f || z1 - z0 < 0.02f) return;
                Box(new Vector3((x0 + x1) * 0.5f, cy, (z0 + z1) * 0.5f), new Vector3(x1 - x0, Slab, z1 - z0));
            }

            // a straight stair from a (bottom, front edge) to b (top, back edge) along z: drawn steps, one smooth ramp collider to walk on
            public void Stair(Vector3 a, Vector3 b, float width)
            {
                float rise = b.y - a.y + Slab, run = b.z - a.z;
                int steps = Mathf.Max(2, Mathf.RoundToInt(rise / 0.19f));
                for (int i = 0; i < steps; i++)
                {
                    float h = rise * (i + 1) / steps, z = a.z + run * (i + 0.5f) / steps;
                    Box(new Vector3(a.x, a.y + h * 0.5f, z), new Vector3(width, h, run / steps), collide: false);
                }
                var ramp = new GameObject("Stair");
                ramp.isStatic = true;
                ramp.transform.SetParent(building, false);
                float len = Mathf.Sqrt(rise * rise + run * run);
                ramp.transform.localPosition = new Vector3(a.x, a.y + rise * 0.5f, a.z + run * 0.5f);
                ramp.transform.localRotation = Quaternion.Euler(-Mathf.Atan2(rise, run) * Mathf.Rad2Deg, 0f, 0f);
                var bc = ramp.AddComponent<BoxCollider>();
                bc.size = new Vector3(width, 0.1f, len);
            }

            public void End()
            {
                if (Headless) return;
                if (materials == null) materials = MakeMaterials();
                foreach (var kv in meshes)
                {
                    var go = new GameObject(kv.Key.ToString());
                    go.isStatic = true;
                    go.transform.SetParent(building, false);
                    var mesh = new Mesh { name = building.name + " " + kv.Key, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                    mesh.SetVertices(kv.Value.v); mesh.SetNormals(kv.Value.n); mesh.SetUVs(0, kv.Value.uv); mesh.SetTriangles(kv.Value.t, 0);
                    mesh.RecalculateBounds(); mesh.RecalculateTangents();
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var r = go.AddComponent<MeshRenderer>();
                    r.sharedMaterial = materials[(int)kv.Key];
                }
            }

            // a box with UVs in metres (from the building's own axes), so textures keep one scale on every wall
            private static void AddBoxMesh(MeshData m, Vector3 c, Vector3 s)
            {
                Vector3 h = s * 0.5f;
                Face(m, c, new Vector3(0, 0, -1), new Vector3(1, 0, 0), new Vector3(0, 1, 0), h);
                Face(m, c, new Vector3(0, 0, 1), new Vector3(-1, 0, 0), new Vector3(0, 1, 0), h);
                Face(m, c, new Vector3(-1, 0, 0), new Vector3(0, 0, -1), new Vector3(0, 1, 0), h);
                Face(m, c, new Vector3(1, 0, 0), new Vector3(0, 0, 1), new Vector3(0, 1, 0), h);
                Face(m, c, new Vector3(0, 1, 0), new Vector3(1, 0, 0), new Vector3(0, 0, 1), h);
                Face(m, c, new Vector3(0, -1, 0), new Vector3(1, 0, 0), new Vector3(0, 0, -1), h);
            }

            private static void Face(MeshData m, Vector3 c, Vector3 n, Vector3 u, Vector3 v, Vector3 h)
            {
                Vector3 nc = c + Vector3.Scale(n, h);
                Vector3 du = Vector3.Scale(u, h), dv = Vector3.Scale(v, h);
                int i = m.v.Count;
                var corners = new[] { nc - du - dv, nc + du - dv, nc + du + dv, nc - du + dv };
                const float tile = 0.5f;   // one texture repeat every 2 m
                foreach (var p in corners)
                {
                    m.v.Add(p); m.n.Add(n);
                    m.uv.Add(new Vector2(Vector3.Dot(p, u), Vector3.Dot(p, v)) * tile);
                }
                m.t.Add(i); m.t.Add(i + 2); m.t.Add(i + 1);
                m.t.Add(i); m.t.Add(i + 3); m.t.Add(i + 2);
            }

            // HDRP Lit, copied from a material the game already ships with colour, normal and mask maps (so that shader variant is in
            // every build), with tileable CC0 texture sets from ambientCG (Resources/Towns, 1K, mask: R metal G AO A smoothness)
            private static Material[] MakeMaterials()
            {
                Material src = null;
                var layout = Resources.Load<EnvPropLayout>("EnvProps/" + SceneName);
                if (layout != null && layout.items != null)
                    foreach (var item in layout.items)
                    {
                        if (item.prefab == null || item.prefab.name.IndexOf("Barrier", System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                        var r = item.prefab.GetComponentInChildren<Renderer>(true);
                        if (r != null && r.sharedMaterial != null && r.sharedMaterial.HasProperty("_MaskMap")) { src = r.sharedMaterial; break; }
                    }
                if (src == null) src = Resources.Load<Material>("Drop/Parachute_Own");
                Material Make(string set, Color tint, float metresPerRepeat, float smoothMax = 1f)
                {
                    var mat = new Material(src) { name = "Town " + set };
                    var col = Resources.Load<Texture2D>("Towns/" + set + "_Color");
                    var nrm = Resources.Load<Texture2D>("Towns/" + set + "_Normal");
                    var mask = Resources.Load<Texture2D>("Towns/" + set + "_Mask");
                    if (col == null) Debug.LogWarning("[Towns] missing textures for " + set);
                    mat.SetTexture("_BaseColorMap", col);
                    mat.SetTexture("_NormalMap", nrm);
                    mat.SetTexture("_MaskMap", mask);
                    if (nrm != null) mat.EnableKeyword("_NORMALMAP"); else mat.DisableKeyword("_NORMALMAP");
                    if (mask != null) mat.EnableKeyword("_MASKMAP"); else mat.DisableKeyword("_MASKMAP");
                    mat.SetColor("_BaseColor", tint);
                    mat.SetFloat("_NormalScale", 1f);
                    mat.SetFloat("_MetallicRemapMin", 0f); mat.SetFloat("_MetallicRemapMax", 1f);
                    mat.SetFloat("_SmoothnessRemapMin", 0f); mat.SetFloat("_SmoothnessRemapMax", smoothMax);
                    mat.SetFloat("_AORemapMin", 0f); mat.SetFloat("_AORemapMax", 1f);
                    float tile = 2f / metresPerRepeat;   // the mesh UVs repeat every 2 m
                    mat.SetVector("_BaseColorMap_ST", new Vector4(tile, tile, 0f, 0f));
                    return mat;
                }
                return new[]
                {
                    Make("Plaster007", new Color(1f, 0.98f, 0.95f), 3f),            // Plaster: weathered white render
                    Make("PaintedPlaster017", new Color(0.93f, 0.80f, 0.62f), 2.5f), // PlasterWarm: ochre painted render
                    Make("Bricks105", Color.white, 2f),                              // Brick
                    Make("Concrete042A", Color.white, 3f),                           // Concrete: slabs, parapets
                    Make("Concrete042A", new Color(0.78f, 0.78f, 0.78f), 3f),        // Plinth
                    Make("CorrugatedSteel006A", new Color(0.85f, 0.9f, 0.85f), 2f, 0.6f), // Metal: warehouse cladding
                    Make("CorrugatedSteel005", new Color(0.42f, 0.42f, 0.44f), 2f, 0.45f), // Roof: weathered, not a mirror from the plane: steel sheet, steel legs
                    Make("PaintedMetal006", Color.white, 2.5f),                      // Rust: water tank
                    Make("Planks037A", Color.white, 2f),                             // Wood: upper floors, stairs
                    Make("PaintedPlaster017", new Color(0.97f, 0.97f, 0.95f), 1f),   // Trim: door and window frames, sills
                };
            }
        }
    }
}
