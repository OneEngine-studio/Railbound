using System.Collections.Generic;
using JUTPS.ItemSystem;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace Railbound.BR
{
    /// <summary>
    /// Grenades thrown on one machine were only ever on that machine: nobody else saw the grenade fly or the blast. A throw is now
    /// sent through the server (a player's from its own machine, a bot's from the server) and every other machine throws a replica
    /// of the same item from the same point with the same push (<see cref="ThrowableItem.ThrowReplica"/>). The replica only looks
    /// and sounds like the throw; damage still comes from the thrower's machine, as it did before. Uses a named message, so no
    /// prefab needs a new component.
    /// </summary>
    public class ThrowSync : MonoBehaviour
    {
        private const string Msg = "rb_throw";
        private const float MinInterval = 0.4f;   // per sender: a throw takes longer than this

        /// <summary>Test aid: throws sent from / replicas shown on this machine.</summary>
        public static int Sent, Shown;

        private static ThrowSync inst;
        private CustomMessagingManager hooked;
        private readonly Dictionary<ulong, float> lastFrom = new Dictionary<ulong, float>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (inst != null) return;
            var go = new GameObject("[ThrowSync]");
            DontDestroyOnLoad(go);
            inst = go.AddComponent<ThrowSync>();
            ThrowableItem.Thrown -= OnThrown;
            ThrowableItem.Thrown += OnThrown;
        }

        private void Update()
        {
            // a new session makes a new messaging manager: register again
            var nm = NetworkManager.Singleton;
            var cmm = nm != null && nm.IsListening ? nm.CustomMessagingManager : null;
            if (cmm == null || cmm == hooked) return;
            hooked = cmm;
            cmm.RegisterNamedMessageHandler(Msg, OnMessage);
            lastFrom.Clear();
        }

        private static void OnThrown(ThrowableItem item, GameObject thrown, Vector3 impulse, Vector3 torque)
        {
            var nm = NetworkManager.Singleton;
            if (item == null || item.Replica || thrown == null || item.Owner == null || nm == null || !nm.IsListening) return;
            var no = item.Owner.GetComponentInParent<NetworkObject>();
            if (no == null || !no.IsSpawned) return;
            var t = new Throw { Object = no.NetworkObjectId, Item = item.gameObject.name, Pos = thrown.transform.position, Rot = thrown.transform.rotation, Impulse = impulse, Torque = torque };
            if (nm.IsServer) { Forward(nm, t, no.OwnerClientId); Sent++; }
            else if (no.IsOwner) { Send(nm, t, new[] { NetworkManager.ServerClientId }); Sent++; }
        }

        private void OnMessage(ulong sender, FastBufferReader reader)
        {
            var nm = NetworkManager.Singleton;
            if (nm == null) return;
            Throw t = Throw.Read(reader);
            if (nm.IsServer)
            {
                // only the owner of a character may throw for it, and not faster than a throw takes
                if (!nm.SpawnManager.SpawnedObjects.TryGetValue(t.Object, out var no) || no.OwnerClientId != sender) return;
                if (lastFrom.TryGetValue(sender, out float at) && Time.unscaledTime - at < MinInterval) return;
                lastFrom[sender] = Time.unscaledTime;
                Forward(nm, t, sender);
                return;
            }
            Show(nm, t);
        }

        private static void Forward(NetworkManager nm, Throw t, ulong except)
        {
            var to = new List<ulong>();
            foreach (var id in nm.ConnectedClientsIds) if (id != except && id != NetworkManager.ServerClientId) to.Add(id);
            if (to.Count > 0) Send(nm, t, to);
        }

        private static void Send(NetworkManager nm, Throw t, IReadOnlyList<ulong> to)
        {
            using var w = new FastBufferWriter(256, Allocator.Temp);
            t.Write(w);
            if (to.Count == 1) nm.CustomMessagingManager.SendNamedMessage(Msg, to[0], w, NetworkDelivery.Reliable);   // a client may only send to one
            else nm.CustomMessagingManager.SendNamedMessage(Msg, to, w, NetworkDelivery.Reliable);
        }

        private static void Show(NetworkManager nm, Throw t)
        {
            if (!nm.SpawnManager.SpawnedObjects.TryGetValue(t.Object, out var no) || no == null) return;
            ThrowableItem src = null;
            foreach (var h in no.GetComponentsInChildren<ThrowableItem>(true))
                if (h != null && !h.Replica && h.gameObject.name == t.Item.ToString()) { src = h; break; }
            if (src == null) { Debug.LogWarning($"[ThrowSync] no '{t.Item}' on {no.name} to show its throw"); return; }
            src.ThrowReplica(t.Pos, t.Rot, t.Impulse, t.Torque);
            Shown++;
        }

        private struct Throw
        {
            public ulong Object; public FixedString64Bytes Item;
            public Vector3 Pos, Impulse, Torque; public Quaternion Rot;

            public void Write(FastBufferWriter w)
            {
                w.WriteValueSafe(Object); w.WriteValueSafe(Item);
                w.WriteValueSafe(Pos); w.WriteValueSafe(Rot); w.WriteValueSafe(Impulse); w.WriteValueSafe(Torque);
            }

            public static Throw Read(FastBufferReader r)
            {
                var t = new Throw();
                r.ReadValueSafe(out t.Object); r.ReadValueSafe(out t.Item);
                r.ReadValueSafe(out t.Pos); r.ReadValueSafe(out t.Rot); r.ReadValueSafe(out t.Impulse); r.ReadValueSafe(out t.Torque);
                return t;
            }
        }
    }
}
