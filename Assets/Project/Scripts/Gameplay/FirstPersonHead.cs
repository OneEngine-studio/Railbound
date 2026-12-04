using JUTPS;
using JUTPS.CameraSystems;
using UnityEngine;

namespace Railbound.Gameplay
{
    /// <summary>
    /// The local player's own head is not drawn while the camera is at it. Looking down the sights puts the camera at the weapon's
    /// sight, which is where the face is: the view was from inside the head (helmet, headset and face filling the screen). The same
    /// happens in the first-person drop. Shooters hide the player's own head in a first-person view, so this does too: while the
    /// camera is within <see cref="NearDistance"/> of the head, or the sights are up, the head bone (and with it the hair, helmet and
    /// headset that hang on it) is shrunk to nothing on this machine only. Every other player still sees the head on their copy.
    /// Runs after every camera has been placed. Not on a headless server.
    /// </summary>
    [DefaultExecutionOrder(31000)]
    public class FirstPersonHead : MonoBehaviour
    {
        /// <summary>How close the camera has to come to the middle of the head before the head is hidden (metres).</summary>
        public const float NearDistance = 0.45f;

        private static FirstPersonHead inst;
        /// <summary>The local player's head is hidden right now (test aid).</summary>
        public static bool Hidden => inst != null && inst.hidden;
        /// <summary>How far the camera is from the middle of the local player's head (test aid; -1 when unknown).</summary>
        public static float CameraDistance => inst != null ? inst.lastDistance : -1f;

        private JUCharacterController owner;
        private Transform head;
        private Vector3 headScale = Vector3.one;
        private bool hidden;
        private float nextLookup, lastDistance = -1f;
        private TPSCameraController tps;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (inst != null || Application.isBatchMode || SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return;
            var go = new GameObject("[FirstPersonHead]");
            DontDestroyOnLoad(go);
            inst = go.AddComponent<FirstPersonHead>();
        }

        private void LateUpdate()
        {
            if (Time.unscaledTime >= nextLookup || owner == null)
            {
                nextLookup = Time.unscaledTime + 0.5f;
                var c = LocalPlayer.Controller;
                if (c != owner) Adopt(c);
                if (tps == null || !tps.isActiveAndEnabled) tps = FindFirstObjectByType<TPSCameraController>();
            }
            if (owner == null || head == null) { lastDistance = -1f; return; }

            var cam = Camera.main;
            bool want = false;
            if (cam != null && !owner.IsDead && owner.gameObject.activeInHierarchy)
            {
                lastDistance = Vector3.Distance(cam.transform.position, HeadMiddle());
                bool sights = tps != null && tps.isActiveAndEnabled && tps.characterTarget == owner && tps.ScopeActive;
                want = lastDistance < NearDistance || sights;
            }
            Apply(want);
        }

        // the head bone sits at the base of the skull; the face is a little above and in front of it
        private Vector3 HeadMiddle() => head.position + owner.transform.up * 0.09f;

        private void Adopt(JUCharacterController c)
        {
            Apply(false);
            owner = c;
            head = null;
            if (c == null) return;
            var anim = c.anim != null ? c.anim : c.GetComponent<Animator>();
            head = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.Head) : null;
            if (head != null) headScale = head.localScale;
        }

        private void Apply(bool hide)
        {
            if (head == null) { hidden = false; return; }
            if (hide) { head.localScale = headScale * 0.001f; hidden = true; }   // set every frame: nothing else may bring it back meanwhile
            else if (hidden) { head.localScale = headScale; hidden = false; }
        }

        private void OnDestroy()
        {
            Apply(false);
            if (inst == this) inst = null;
        }
    }
}
