using UnityEngine;

namespace Railbound.Gameplay
{
    /// <summary>
    /// An armor plate lying in the world. Walking over it puts it on (one plate of <see cref="BodyArmor.PlateValue"/>) unless the
    /// armor is full: then it stays where it is, and the marker over it says so. Made in code (the match map is not in the repository):
    /// <see cref="Create"/> builds the plate from simple shapes with the material of another piece of loot.
    /// </summary>
    public class ArmorPlatePickup : MonoBehaviour
    {
        public static readonly Color Accent = new Color(0.45f, 0.72f, 1f, 1f);   // armor is blue in the HUD too

        /// <summary>Its id in the match loot (BRLootSync), -1 offline.</summary>
        public int LootId = -1;
        public bool IsPickedUp { get; private set; }
        /// <summary>The local player stands on it with full armor (the marker shows ARMOR FULL).</summary>
        public bool BlockedByFullArmor => Time.time - blockedAt < 0.5f;

        private float blockedAt = -9f, nextTry;

        /// <summary>The first material found on these loot prefabs (an HDRP material that is in the build), to tint for the plate.</summary>
        public static Material LookFrom(params GameObject[] prefabs)
        {
            foreach (var prefab in prefabs)
            {
                var r = prefab != null ? prefab.GetComponentInChildren<MeshRenderer>(true) : null;
                if (r != null && r.sharedMaterial != null) return r.sharedMaterial;
            }
            return null;
        }

        public static ArmorPlatePickup Create(Vector3 at, Quaternion rotation, Transform parent, Material look)
        {
            var go = new GameObject("Armor Plate");
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(at, rotation);

            var rb = go.AddComponent<Rigidbody>();
            rb.mass = 2.5f;
            rb.centerOfMass = new Vector3(0f, -0.02f, 0f);
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            var body = go.AddComponent<BoxCollider>();
            body.size = new Vector3(0.3f, 0.05f, 0.38f);

            // the plate: a slab with chamfered top corners, a darker trim band and a coloured strap across it
            Part(go.transform, "Slab", new Vector3(0f, 0f, -0.015f), new Vector3(0.28f, 0.035f, 0.33f), look, new Color(0.22f, 0.24f, 0.25f));
            Part(go.transform, "Top", new Vector3(0f, 0f, 0.165f), new Vector3(0.2f, 0.035f, 0.04f), look, new Color(0.22f, 0.24f, 0.25f));
            var cornerL = Part(go.transform, "CornerL", new Vector3(-0.105f, 0f, 0.15f), new Vector3(0.06f, 0.035f, 0.06f), look, new Color(0.22f, 0.24f, 0.25f));
            cornerL.localRotation = Quaternion.Euler(0f, 45f, 0f);
            var cornerR = Part(go.transform, "CornerR", new Vector3(0.105f, 0f, 0.15f), new Vector3(0.06f, 0.035f, 0.06f), look, new Color(0.22f, 0.24f, 0.25f));
            cornerR.localRotation = Quaternion.Euler(0f, 45f, 0f);
            Part(go.transform, "Trim", new Vector3(0f, 0.019f, -0.13f), new Vector3(0.285f, 0.006f, 0.05f), look, new Color(0.12f, 0.13f, 0.14f));
            Part(go.transform, "Strap", new Vector3(0f, 0.02f, 0.03f), new Vector3(0.29f, 0.008f, 0.045f), look, Accent * 0.85f);

            // walking over it (the pickup radius of the other loot)
            var trigger = new GameObject("Pickup Zone");
            trigger.transform.SetParent(go.transform, false);
            var zone = trigger.AddComponent<SphereCollider>();
            zone.isTrigger = true;
            zone.radius = 0.9f;
            trigger.AddComponent<PickupZone>().Owner = go.AddComponent<ArmorPlatePickup>();
            return go.GetComponent<ArmorPlatePickup>();
        }

        private static Transform Part(Transform parent, string name, Vector3 at, Vector3 size, Material look, Color tint)
        {
            var p = GameObject.CreatePrimitive(PrimitiveType.Cube);
            p.name = name;
            Object.Destroy(p.GetComponent<Collider>());
            p.transform.SetParent(parent, false);
            p.transform.localPosition = at;
            p.transform.localScale = size;
            var r = p.GetComponent<MeshRenderer>();
            if (look != null) r.sharedMaterial = look;
            var block = new MaterialPropertyBlock();
            block.SetColor("_BaseColor", tint);
            block.SetColor("_Color", tint);
            // a plain colour: the borrowed material's own picture would show through the tint
            block.SetTexture("_BaseColorMap", Texture2D.whiteTexture);
            block.SetTexture("_MainTex", Texture2D.whiteTexture);
            r.SetPropertyBlock(block);
            return p.transform;
        }

        /// <summary>Lies on the ground; shown by the loot markers.</summary>
        public void Settle()
        {
            Railbound.UI.LootMarkersHUD.Track(gameObject, Railbound.UI.LootMarkersHUD.Kind.Armor);
        }

        private void Touched(Collider other)
        {
            if (IsPickedUp || Time.time < nextTry) return;
            if (TryBot(other)) return;
            if (!PickupAuthority.TryGetLocalCollector(other, out var collector)) return;
            nextTry = Time.time + 0.25f;

            var armor = BodyArmor.GetOrAdd(collector.gameObject);
            if (armor.IsFull) { blockedAt = Time.time; return; }
            var net = collector.GetComponent<Railbound.BR.BRNetHealth>();
            bool on = net != null ? net.RequestPlate(LootId) : armor.AddPlate();
            if (!on) { blockedAt = Time.time; return; }
            IsPickedUp = true;
            Railbound.Audio.PickupSound.Play(collector.gameObject);
            Destroy(gameObject, 0.05f);
        }

        // a bot walking over a plate puts it on too (where health is decided: the server, or offline play)
        private bool TryBot(Collider other)
        {
            var character = other != null ? other.GetComponentInParent<JUTPS.JUCharacterController>() : null;
            if (character == null || character.IsDead) return false;
            bool networkBot = character.GetComponent<Railbound.BR.BRNetBot>() != null;
            bool offlineBot = !networkBot && !character.IsRemotePuppet && character != JUTPS.JUGameManager.PlayerController && character.GetComponent<JUNetworkPlayer>() == null
                              && (Unity.Netcode.NetworkManager.Singleton == null || !Unity.Netcode.NetworkManager.Singleton.IsListening);
            if (!networkBot && !offlineBot) return false;
            nextTry = Time.time + 0.25f;
            if (!BodyArmor.Authoritative) return true;   // a bot's copy on a client: the server decides
            var armor = BodyArmor.GetOrAdd(character.gameObject);
            if (!armor.AddPlate()) return true;
            IsPickedUp = true;
            Destroy(gameObject, 0.05f);   // the loot sync tells every client it is gone
            return true;
        }

        /// <summary>The trigger sits on a child, so it forwards to the plate.</summary>
        private class PickupZone : MonoBehaviour
        {
            public ArmorPlatePickup Owner;
            private void OnTriggerEnter(Collider other) { if (Owner != null) Owner.Touched(other); }
            private void OnTriggerStay(Collider other) { if (Owner != null) Owner.Touched(other); }
        }
    }
}
