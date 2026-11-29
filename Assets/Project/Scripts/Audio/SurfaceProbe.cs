using UnityEngine;

namespace Railbound.Audio
{
    /// <summary>
    /// The footstep surface under a foot. The map's terrain is untagged, so every step used to play the concrete set: on terrain the
    /// surface now comes from the strongest terrain texture there. Anything else keeps its collider's tag.
    /// </summary>
    public static class SurfaceProbe
    {
        public static string TagFor(Collider ground, Vector3 position)
        {
            if (ground == null) return "Untagged";
            if (!(ground is TerrainCollider) || !ground.TryGetComponent(out Terrain terrain) || terrain.terrainData == null) return ground.tag;

            TerrainData data = terrain.terrainData;
            TerrainLayer[] layers = data.terrainLayers;
            if (layers == null || layers.Length == 0 || data.alphamapWidth < 1) return ground.tag;

            Vector3 local = position - terrain.transform.position;
            int x = Mathf.Clamp(Mathf.FloorToInt(local.x / data.size.x * data.alphamapWidth), 0, data.alphamapWidth - 1);
            int z = Mathf.Clamp(Mathf.FloorToInt(local.z / data.size.z * data.alphamapHeight), 0, data.alphamapHeight - 1);
            float[,,] weights = data.GetAlphamaps(x, z, 1, 1);

            int best = 0;
            for (int i = 1; i < weights.GetLength(2); i++)
                if (weights[0, 0, i] > weights[0, 0, best]) best = i;
            return best < layers.Length && layers[best] != null ? TagForLayer(layers[best].name) : ground.tag;
        }

        // the footstep sets the characters have: "Stone", "Grass", "Tiles" and concrete ("Untagged")
        private static string TagForLayer(string layerName)
        {
            string n = layerName.ToLowerInvariant();
            if (n.Contains("rock") || n.Contains("cliff") || n.Contains("pebble") || n.Contains("stone") || n.Contains("tidal")) return "Stone";
            return "Grass";   // grass, heather and soft sand
        }
    }
}
