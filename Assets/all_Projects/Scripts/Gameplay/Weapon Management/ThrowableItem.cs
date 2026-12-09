using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using JUTPSEditor.JUHeader;

namespace JUTPS.ItemSystem
{

    public class ThrowableItem : JUHoldableItem
    {
        [JUHeader("Throw Settings")]
        public string AnimationTriggerParameterName = "Throw";
        public float ThrowForce = 10, ThrowUpForce = 10, RotationForce = 10;
        //public float ItemMass;
        public float SecondsToDestroy = 5;
        public Vector3 PositionToThrow = new Vector3(0, 1, 0.8f);
        public Vector3 DirectionToThrow = Vector3.forward;

        [HideInInspector] public bool IsThrowed = false;
        /// <summary>Railbound: a copy shown for another machine's throw (no damage, no vehicle hit, no credit).</summary>
        [System.NonSerialized] public bool Replica;
        /// <summary>Railbound: a throw on this machine (the item, the thrown copy, the impulse and torque given to it).</summary>
        public static event System.Action<ThrowableItem, GameObject, Vector3, Vector3> Thrown;
        public override void UseItem()
        {
            if (ItemQuantity <= 0 || CanUseItem == false || IsThrowed == true) return;

            ThrowThis(ThrowForce, ThrowUpForce, PositionToThrow, DirectionToThrow, RotationForce);


            base.UseItem();

        }
        public virtual GameObject ThrowThis(float forceToThrow, float ThrowUpForce, Vector3 positionToThrow, Vector3 directionToThrow, float angularForce = 0)
        {
            RemoveItem();

            Vector3 throwPosition = Owner.transform.TransformPoint(positionToThrow);
            Vector3 throwDirection = Owner.transform.rotation * directionToThrow;
            Vector3 throwedScale = transform.lossyScale;

            Railbound.Audio.GameSfx.PlayAt("grenade_pin", throwPosition, 0.8f, 20f);   // Railbound
            GameObject throwedGameobject = Instantiate(gameObject, throwPosition, transform.rotation);
            throwedGameobject.transform.localScale = throwedScale;

            throwedGameobject.GetComponent<ThrowableItem>().IsThrowed = true;

            if (SecondsToDestroy > 0) Destroy(throwedGameobject, SecondsToDestroy);

            Vector3 impulse = throwDirection * forceToThrow + ((Owner != null) ? Owner.transform.up : Vector3.up) * ThrowUpForce;
            Vector3 torque = new Vector3(Random.Range(-angularForce, angularForce), Random.Range(-angularForce, angularForce), Random.Range(-angularForce, angularForce));
            if (throwedGameobject.TryGetComponent(out Rigidbody rb))
            {
                rb.isKinematic = false;
                rb.AddForce(impulse, ForceMode.Impulse);
                rb.AddTorque(torque, ForceMode.Impulse);
            }

            if (throwedGameobject.TryGetComponent(out Collider col))
            {
                col.enabled = true;
                col.isTrigger = false;
            }

            Thrown?.Invoke(this, throwedGameobject, impulse, torque);
            return throwedGameobject;
        }

        /// <summary>Railbound: shows another machine's throw here: the same item, from the same point, with the same push. It only looks
        /// and sounds like the real one; the thrower's machine does the damage.</summary>
        public GameObject ThrowReplica(Vector3 position, Quaternion rotation, Vector3 impulse, Vector3 torque)
        {
            GameObject copy = Instantiate(gameObject, position, rotation);
            copy.transform.localScale = transform.lossyScale;
            var item = copy.GetComponent<ThrowableItem>();
            item.IsThrowed = true;
            item.Replica = true;
            if (SecondsToDestroy > 0) Destroy(copy, SecondsToDestroy);
            if (copy.TryGetComponent(out Rigidbody rb)) { rb.isKinematic = false; rb.AddForce(impulse, ForceMode.Impulse); rb.AddTorque(torque, ForceMode.Impulse); }
            if (copy.TryGetComponent(out Collider col)) { col.enabled = true; col.isTrigger = false; }
            copy.SetActive(true);
            return copy;
        }

        private void OnDrawGizmos()
        {
            if (Owner == null) { RefreshItemDependencies(); return; }

            Vector3 throwPosition = Owner.transform.TransformPoint(PositionToThrow);
            Vector3 throwDirection = Owner.transform.rotation * DirectionToThrow;


            Gizmos.DrawSphere(throwPosition, 0.05f);
            Gizmos.DrawRay(throwPosition, throwDirection);
        }
    }

}