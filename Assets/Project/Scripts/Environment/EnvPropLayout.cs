using System;
using System.Collections.Generic;
using UnityEngine;

namespace Railbound.EnvProps
{
    /// <summary>
    /// Where the environment props (houses, shop, watchtowers, fences, barriers, crates, ruins) stand on one map.
    /// Written once by the editor planner (Railbound/Map/Plan Env Props) and read at runtime by <see cref="MapEnvProps"/>.
    /// Fixed data, so every peer (dedicated server and all clients) builds the very same world: no random numbers at runtime
    /// and nothing to replicate.
    /// </summary>
    [CreateAssetMenu(menuName = "Railbound/Env Prop Layout", fileName = "EnvPropLayout")]
    public class EnvPropLayout : ScriptableObject
    {
        [Serializable]
        public struct Item
        {
            public GameObject prefab;
            public Vector3 position;
            public float yaw;
            public string site;
        }

        [Serializable]
        public struct Site
        {
            public string name;
            public Vector3 center;
            public float radius;
        }

        public string sceneName = "MAP-2";
        public List<Site> sites = new List<Site>();
        public List<Item> items = new List<Item>();
    }
}
