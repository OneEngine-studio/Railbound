using UnityEngine;
using UnityEngine.SceneManagement;

namespace Railbound.EnvProps
{
    /// <summary>
    /// Places the environment props of <see cref="EnvPropLayout"/> (Resources/EnvProps/&lt;scene&gt;) when that map loads.
    /// <para>
    /// The map scenes are not in git, so the props are added in code, like <c>TerrainRockColliders</c>. The same code and the same
    /// fixed layout run on the dedicated server and on every client, so all peers have identical static colliders: bullets, players,
    /// grenades and vehicles meet the same walls everywhere and nothing about the props has to cross the network.
    /// </para>
    /// <para>
    /// It runs from <c>sceneLoaded</c>, before any Start, so <c>BRMatchSetup</c> already sees the props when it picks spawn and loot spots
    /// (its ground probe rejects anything that is not terrain, so nothing spawns inside a house). Each prop carries a carving
    /// NavMeshObstacle: the baked NavMesh gets holes and bots path around the new buildings.
    /// A headless server keeps the colliders and obstacles and drops the renderers.
    /// </para>
    /// </summary>
    public static class MapEnvProps
    {
        public const string RootName = "[EnvProps]";

        public static int LastPlacedCount { get; private set; }
        /// <summary>Order-dependent hash of what was placed (prefab names, positions, yaw): equal on two peers = same world.</summary>
        public static uint LastLayoutHash { get; private set; }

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
                if (string.Equals(a, "-noenvprops", System.StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static bool Headless =>
            Application.isBatchMode || SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null;

        public static int Build(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded || Disabled()) return 0;
            foreach (var root in scene.GetRootGameObjects()) if (root.name == RootName) return 0;   // already built

            var layout = Resources.Load<EnvPropLayout>("EnvProps/" + scene.name);
            if (layout == null || layout.items == null || layout.items.Count == 0) return 0;

            float started = Time.realtimeSinceStartup;
            var holder = new GameObject(RootName);
            SceneManager.MoveGameObjectToScene(holder, scene);
            holder.isStatic = true;

            uint hash = 2166136261u;
            int placed = 0, missing = 0;
            bool headless = Headless;
            foreach (var item in layout.items)
            {
                if (item.prefab == null) { missing++; continue; }
                var go = Object.Instantiate(item.prefab, item.position, Quaternion.Euler(0f, item.yaw, 0f), holder.transform);
                go.name = item.prefab.name;
                if (headless)
                {
                    // the server needs the collision and the NavMesh holes, never the visuals
                    foreach (var lod in go.GetComponentsInChildren<LODGroup>(true)) lod.enabled = false;
                    foreach (var r in go.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
                }
                foreach (char c in item.prefab.name) hash = Mix(hash, c);   // own hash: string.GetHashCode is not guaranteed equal across runtimes
                hash = Mix(hash, Mathf.RoundToInt(item.position.x * 100f));
                hash = Mix(hash, Mathf.RoundToInt(item.position.y * 100f));
                hash = Mix(hash, Mathf.RoundToInt(item.position.z * 100f));
                hash = Mix(hash, Mathf.RoundToInt(item.yaw * 10f));
                placed++;
            }

            // queries made this frame (spawn and loot probes) must already see the new colliders
            Physics.SyncTransforms();

            LastPlacedCount = placed;
            LastLayoutHash = hash;
            Debug.Log($"[EnvProps] {scene.name}: placed {placed} props in {layout.sites.Count} sites (missing {missing}) " +
                      $"hash={hash:X8} colliders={holder.GetComponentsInChildren<Collider>(true).Length} headless={headless} " +
                      $"in {(Time.realtimeSinceStartup - started) * 1000f:F0} ms");
            return placed;
        }

        private static uint Mix(uint h, int v)
        {
            unchecked
            {
                h ^= (uint)v;
                h *= 16777619u;
                return h;
            }
        }
    }
}
