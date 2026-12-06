using UnityEngine;

namespace Railbound.Drop
{
    /// <summary>
    /// The plane on a screen. Placed every frame from the replicated route and the server clock, so it is in the same spot for everyone.
    ///  * The rear ramp lowers two seconds before the doors open; the jump light by the ramp is red, then green, and blinks in the
    ///    last call; an alarm and the ramp's hydraulics sound when it opens.
    ///  * Sound: aboard, the cabin drone (heard inside); everyone else hears the jet from where it flies (3D, out to 900 m).
    ///  * No model (Resources/Drop/DropPlane missing): a plain grey stand-in of the same size, and a warning.
    /// </summary>
    public class DropPlaneView : MonoBehaviour
    {
        public static float RampOpenAngle = -32f;   // degrees about the hinge's X axis

        private DropRouteData route;
        private Transform hinge;
        private Light jumpLight;
        private AudioSource cabin, jet;
        private float ramp;
        private bool alarmed;

        /// <summary>Test aid: the ramp's opening (0 shut, 1 open) and whether the light is green.</summary>
        public float RampOpen => ramp;
        public bool GreenLight { get; private set; }

        public static DropPlaneView Create(DropRouteData r)
        {
            var prefab = Resources.Load<GameObject>("Drop/DropPlane");
            GameObject go;
            if (prefab != null) go = Instantiate(prefab);
            else
            {
                Debug.LogWarning("[Drop] Missing model Resources/Drop/DropPlane: a stand-in is shown.");
                go = new GameObject("DropPlane");
                var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Destroy(body.GetComponent<Collider>());
                body.transform.SetParent(go.transform, false);
                body.transform.localScale = new Vector3(6f, 6f, 50f);
                var wing = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Destroy(wing.GetComponent<Collider>());
                wing.transform.SetParent(go.transform, false);
                wing.transform.localScale = new Vector3(50f, 1f, 8f);
            }
            go.name = "[Drop] Plane";
            foreach (var c in go.GetComponentsInChildren<Collider>(true)) Destroy(c);
            var v = go.AddComponent<DropPlaneView>();
            v.route = r;
            v.hinge = go.transform.Find("RampHinge");
            v.Setup();
            v.Place();
            return v;
        }

        private void Setup()
        {
            var lightPoint = transform.Find("JumpLight");
            var lg = new GameObject("Jump Light");
            lg.transform.SetParent(lightPoint != null ? lightPoint : transform, false);
            jumpLight = lg.AddComponent<Light>();
            jumpLight.type = LightType.Point;
            jumpLight.range = 9f;
            jumpLight.intensity = 0f;
            jumpLight.color = new Color(1f, 0.15f, 0.1f);
            jumpLight.shadows = LightShadows.None;

            cabin = Source("plane_cabin", 0f, 0f);
            jet = Source("plane_jet", 1f, 900f);
        }

        private AudioSource Source(string clip, float spatial, float range)
        {
            var c = Railbound.Audio.GameSfx.Clip(clip);
            if (c == null) return null;
            var go = new GameObject("[Drop] " + clip);
            go.transform.SetParent(transform, false);
            var s = go.AddComponent<AudioSource>();
            s.clip = c; s.loop = true; s.playOnAwake = false; s.volume = 0f;
            s.spatialBlend = spatial;
            if (spatial > 0f)
            {
                s.rolloffMode = AudioRolloffMode.Logarithmic;
                s.minDistance = 60f;
                s.maxDistance = range;
                s.dopplerLevel = 0.4f;
            }
            Railbound.Audio.AudioRouter.RouteEffect(s);
            s.time = Random.Range(0f, c.length * 0.9f);
            s.Play();
            return s;
        }

        private void Place()
        {
            double now = DropDirector.Now;
            transform.SetPositionAndRotation(route.PlaneAt(now), Quaternion.LookRotation(route.Dir, Vector3.up));
        }

        private void LateUpdate()
        {
            var d = DropDirector.Instance;
            if (d != null && d.Route.IsValid && d.Route.Id == route.Id) route = d.Route;   // a late copy of the same route
            Place();
            double now = DropDirector.Now;
            float t = route.Elapsed(now);

            // ramp: down from 2 s before the doors open until the plane is gone
            // from the shared clock (the same on every screen, and no frame hitch can hold it back)
            ramp = Mathf.Clamp01((t - (route.DoorsOpen - 2f)) / 2.5f);
            if (hinge != null) hinge.localRotation = Quaternion.Euler(RampOpenAngle * Mathf.SmoothStep(0f, 1f, ramp), 0f, 0f);

            var local = DropRider.Local;
            bool aboard = local != null && local.Phase == DropPhase.Aboard;
            bool open = route.DoorsAreOpen(now);
            GreenLight = open;
            bool lastCall = open && t >= route.DoorsClose - DropTuning.LastCallSeconds;
            if (jumpLight != null)
            {
                jumpLight.color = open ? new Color(0.2f, 1f, 0.35f) : new Color(1f, 0.15f, 0.1f);
                float blink = lastCall ? (Mathf.Repeat(Time.time * 3f, 1f) < 0.5f ? 1f : 0.2f) : 1f;
                jumpLight.intensity = (t < route.DoorsClose ? 1f : 0f) * 2500f * blink;
            }
            if (t >= route.DoorsOpen - 2f && !alarmed)
            {
                alarmed = true;
                if (aboard) { Railbound.Audio.GameSfx.Play2D("ramp_alarm", 0.55f); Railbound.Audio.GameSfx.Play2D("ramp_open", 0.5f); }
                else Railbound.Audio.GameSfx.PlayAt("ramp_open", transform.position, 0.6f, 300f);
            }

            // engines: inside the cabin while aboard, the jet outside otherwise; both fade as the plane flies off
            float leaving = Mathf.Clamp01((route.Remove - t) / 6f);
            Fade(cabin, aboard ? 0.55f : 0f, 1.2f);
            Fade(jet, (aboard ? 0f : 1f) * leaving, 1.2f);
        }

        private static void Fade(AudioSource s, float target, float perSecond)
        {
            if (s == null) return;
            s.volume = Mathf.MoveTowards(s.volume, target, perSecond * Time.unscaledDeltaTime);
        }
    }
}
