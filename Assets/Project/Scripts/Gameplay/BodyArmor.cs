using System;
using JUTPS;
using Unity.Netcode;
using UnityEngine;

namespace Railbound.Gameplay
{
    /// <summary>
    /// Armor plates worn by a character: up to <see cref="MaxPlates"/> plates of <see cref="PlateValue"/> points each. Hits from another
    /// fighter (bullets, melee, a vehicle driven into you) wear the armor down before health; the storm and falls go straight to health.
    ///
    /// Only the machine that decides health takes armor off (the server in a network match, the game itself offline). Every other
    /// machine shows the value the server publishes (<see cref="Railbound.BR.BRNetHealth"/>).
    /// </summary>
    [DisallowMultipleComponent]
    public class BodyArmor : MonoBehaviour
    {
        public const float PlateValue = 50f;
        public const int MaxPlates = 2;
        public const float Max = PlateValue * MaxPlates;

        public float Armor { get; private set; }
        public bool IsFull => Armor >= Max - 0.01f;

        /// <summary>The armor changed: (before, after).</summary>
        public event Action<float, float> Changed;
        /// <summary>Any character's armor went down to nothing.</summary>
        public static event Action<BodyArmor> AnyBroke;

        public static BodyArmor Of(Component c) => c != null ? c.GetComponentInParent<BodyArmor>() : null;

        public static BodyArmor GetOrAdd(GameObject go)
        {
            if (go == null) return null;
            var a = go.GetComponent<BodyArmor>();
            return a != null ? a : go.AddComponent<BodyArmor>();
        }

        public void Set(float value)
        {
            value = Mathf.Clamp(value, 0f, Max);
            if (Mathf.Abs(value - Armor) < 0.01f) return;
            float before = Armor;
            Armor = value;
            Changed?.Invoke(before, value);
            if (before > 0f && value <= 0f) AnyBroke?.Invoke(this);
        }

        /// <summary>One more plate (up to the maximum). False when the armor is full already.</summary>
        public bool AddPlate()
        {
            if (IsFull) return false;
            Set(Armor + PlateValue);
            return true;
        }

        /// <summary>Whether this machine decides health (and so takes armor off).</summary>
        public static bool Authoritative
        {
            get
            {
                var nm = NetworkManager.Singleton;
                return nm == null || !nm.IsListening || nm.IsServer;
            }
        }

        /// <summary>The armor of the character the local player hit last (in the last second), or null.</summary>
        public static BodyArmor LastVictimOfLocalPlayer => lastVictim != null && Time.time - lastVictimAt < 1f ? lastVictim.GetComponent<BodyArmor>() : null;
        private static JUHealth lastVictim;
        private static float lastVictimAt = -9f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Hook()
        {
            JUHealth.Absorb = Soak;
            JUHealth.OnAnyDamaged -= NoteVictim;
            JUHealth.OnAnyDamaged += NoteVictim;
            AnyBroke -= NoteBreak;
            AnyBroke += NoteBreak;
        }

        // who the local player is hitting: its armor colours the hit marker, and breaking it shows
        private static void NoteVictim(JUHealth victim, float damage, Vector3 at)
        {
            var me = JUGameManager.PlayerController;
            if (me == null || victim == null || victim.gameObject == me.gameObject || JUHealth.PendingAttacker != me.gameObject) return;
            lastVictim = victim;
            lastVictimAt = Time.time;
        }

        private static void NoteBreak(BodyArmor armor)
        {
            if (armor == null || lastVictim == null || armor.gameObject != lastVictim.gameObject || Time.time - lastVictimAt > 1.5f) return;
            Railbound.UI.CombatCrosshair.ShowArmorBreak();
        }

        private static float Soak(JUHealth victim, float damage)
        {
            if (damage <= 0f || victim == null) return damage;
            var attacker = JUHealth.PendingAttacker;
            if (attacker == null || attacker == victim.gameObject) return damage;   // the storm, a fall, a blast nobody threw
            if (!Authoritative) return damage;                                    // a copy: the server decides
            var armor = victim.GetComponent<BodyArmor>();
            if (armor == null || armor.Armor <= 0f) return damage;
            float soaked = Mathf.Min(armor.Armor, damage);
            armor.Set(armor.Armor - soaked);
            return damage - soaked;
        }
    }
}
