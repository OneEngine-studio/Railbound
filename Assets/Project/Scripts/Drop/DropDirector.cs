using System;
using JUTPS;
using Railbound.BR;
using Unity.Netcode;
using UnityEngine;

namespace Railbound.Drop
{
    /// <summary>
    /// The match's opening drop: one per match, next to the <see cref="BRMatchCoordinator"/> (added by it).
    ///
    ///  * Authority (server or offline): builds the plane's route when the battle starts (<see cref="BuildRoute"/>); the coordinator
    ///    replicates it. "-nodrop" on the server's command line switches the drop off (the match starts on the ground, as before).
    ///  * Every machine: gives each character a <see cref="DropRider"/> (players, bots, the offline player), and keeps the storm's
    ///    first phase waiting until the plane has left the map (<see cref="ZoneMayStart"/>).
    ///  * Machines with a screen: the plane (<see cref="DropPlaneView"/>), the HUD (<see cref="DropHud"/>), the camera
    ///    (<see cref="DropCamera"/>) and the route on the maps.
    /// </summary>
    public class DropDirector : MonoBehaviour
    {
        public static DropDirector Instance { get; private set; }

        /// <summary>The server's clock (seconds), the same on every machine within the network's precision.</summary>
        public static double Now
        {
            get
            {
                var nm = NetworkManager.Singleton;
                if (nm != null && nm.IsListening) return nm.ServerTime.Time;
                return Time.timeAsDouble;
            }
        }

        public static bool Headless => SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null;

        /// <summary>The storm may start: no drop this match, or the plane left the map a little while ago.</summary>
        public static bool ZoneMayStart
        {
            get
            {
                if (Instance == null) return true;
                var r = Instance.Route;
                return !r.IsValid || r.Elapsed(Now) >= r.DoorsClose + DropTuning.ZoneGrace;
            }
        }

        /// <summary>The current route (from the coordinator, which replicates it).</summary>
        public DropRouteData Route => coordinator != null ? coordinator.DropRoute : default;

        /// <summary>Test aid: why the last route could not be built ("" when it was).</summary>
        public static string LastRouteProblem { get; private set; } = "";

        private BRMatchCoordinator coordinator;
        private float nextScan;
        private uint shownRoute;
        private DropPlaneView plane;
        private static uint routeCounter;

        public static DropDirector EnsureExists(BRMatchCoordinator host)
        {
            if (host == null) return null;
            var d = host.GetComponent<DropDirector>();
            if (d == null) d = host.gameObject.AddComponent<DropDirector>();
            return d;
        }

        private void Awake()
        {
            Instance = this;
            coordinator = GetComponent<BRMatchCoordinator>();
            if (!Headless)
            {
                var hud = new GameObject("[Drop] HUD");
                hud.AddComponent<DropHud>();
            }
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (plane != null) Destroy(plane.gameObject);
        }

        /// <summary>The drop is switched off on this server ("-nodrop").</summary>
        public static bool Disabled => Array.Exists(Environment.GetCommandLineArgs(), a => string.Equals(a, "-nodrop", StringComparison.OrdinalIgnoreCase));

        // ------------------------------------------------------------------ route (authority)
        /// <summary>A new route across the playable circle, starting <see cref="DropTuning.BoardingDelay"/> s from now. Invalid (with
        /// <see cref="LastRouteProblem"/> set) when there is nothing to fly over; the match then starts on the ground.</summary>
        public static DropRouteData BuildRoute()
        {
            LastRouteProblem = "";
            if (Disabled) { LastRouteProblem = "switched off (-nodrop)"; Debug.Log("[Drop] The drop is switched off (-nodrop): the match starts on the ground."); return default; }

            Vector3 center; float radius;
            var setup = BRMatchSetup.Instance;
            if (setup != null && setup.MapRadius > 1f) { center = setup.MapCenter; radius = setup.MapRadius; }
            else if (BRZoneManager.Instance != null && BRZoneManager.Instance.InitialRadius > 1f) { center = BRZoneManager.Instance.CurrentCenter; radius = BRZoneManager.Instance.InitialRadius; }
            else { LastRouteProblem = "no map circle (no match setup or zone)"; Debug.LogWarning("[Drop] No route: " + LastRouteProblem + ". The match starts on the ground."); return default; }

            if (!HighestGround(center, radius, out float top))
            {
                LastRouteProblem = "no terrain under the map circle";
                Debug.LogWarning("[Drop] No route: " + LastRouteProblem + ". The match starts on the ground.");
                return default;
            }

            var rng = new System.Random(Environment.TickCount ^ (int)(Time.realtimeSinceStartup * 1000f));
            float angle = (float)(rng.NextDouble() * Math.PI * 2.0);
            var dir = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            var side = new Vector3(-dir.z, 0f, dir.x);
            float offset = radius * DropTuning.RouteOffset * (float)(rng.NextDouble() * 2.0 - 1.0);
            float half = Mathf.Sqrt(Mathf.Max(1f, radius * radius - offset * offset));
            Vector3 mid = new Vector3(center.x, 0f, center.z) + side * offset;
            Vector3 entry = mid - dir * half;
            float altitude = top + DropTuning.PlaneClearance;
            float speed = DropTuning.PlaneSpeed;
            var r = new DropRouteData
            {
                Start = entry - dir * DropTuning.LeadIn + Vector3.up * altitude,
                Dir = dir,
                Speed = speed,
                Depart = Now + DropTuning.BoardingDelay,
                DoorsOpen = DropTuning.LeadIn / speed,
                DoorsClose = (DropTuning.LeadIn + 2f * half) / speed,
                Remove = (DropTuning.LeadIn + 2f * half + DropTuning.FlyOn) / speed,
                MapCenter = new Vector3(center.x, 0f, center.z),
                MapRadius = radius,
                Id = ++routeCounter,
                Valid = 1
            };
            Debug.Log($"[Drop] New {r} (highest ground {top:F0} m, altitude {altitude:F0} m, over the map {r.DoorsClose - r.DoorsOpen:F1} s).");
            return r;
        }

        /// <summary>The highest terrain point inside the circle (a 24 x 24 grid of samples), from every terrain.</summary>
        private static bool HighestGround(Vector3 center, float radius, out float top)
        {
            top = float.MinValue;
            var terrains = Terrain.activeTerrains;
            if (terrains == null || terrains.Length == 0) return false;
            const int N = 24;
            int found = 0;
            for (int i = 0; i <= N; i++)
            for (int j = 0; j <= N; j++)
            {
                float x = center.x - radius + 2f * radius * i / N, z = center.z - radius + 2f * radius * j / N;
                if ((x - center.x) * (x - center.x) + (z - center.z) * (z - center.z) > radius * radius) continue;
                if (!TerrainHeight(new Vector3(x, 0f, z), out float h)) continue;
                top = Mathf.Max(top, h); found++;
            }
            return found > 0;
        }

        /// <summary>The terrain's height at a point (x, z), from whichever terrain covers it.</summary>
        public static bool TerrainHeight(Vector3 p, out float height)
        {
            height = 0f;
            var terrains = Terrain.activeTerrains;
            if (terrains == null) return false;
            foreach (var t in terrains)
            {
                if (t == null || t.terrainData == null) continue;
                Vector3 o = t.transform.position, s = t.terrainData.size;
                if (p.x < o.x || p.z < o.z || p.x > o.x + s.x || p.z > o.z + s.z) continue;
                height = o.y + t.SampleHeight(p);
                return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ every machine
        private void Update()
        {
            if (Time.unscaledTime >= nextScan)
            {
                nextScan = Time.unscaledTime + 0.5f;
                foreach (var cc in FindObjectsByType<JUCharacterController>(FindObjectsSortMode.None))
                    if (cc != null && cc.GetComponent<DropRider>() == null) cc.gameObject.AddComponent<DropRider>();
            }
            if (Headless) return;

            var r = Route;
            double now = Now;
            bool flying = r.IsValid && r.Elapsed(now) < r.Remove;
            if (flying && (plane == null || shownRoute != r.Id))
            {
                if (plane != null) Destroy(plane.gameObject);
                plane = DropPlaneView.Create(r);
                shownRoute = r.Id;
            }
            else if (!flying && plane != null)
            {
                Destroy(plane.gameObject);
                plane = null;
            }
            UpdateMaps(r, now);
        }

        private const int PlaneMarker = 7700;
        private bool routeOnMap;

        // the route and the plane on the minimap and the full map, while the local player is aboard or still in the air
        private void UpdateMaps(DropRouteData r, double now)
        {
            var map = Railbound.UI.Map1MiniMapController.Instance;
            if (map == null) return;
            var local = DropRider.Local;
            bool show = r.IsValid && local != null && (local.Phase == DropPhase.Aboard || local.Phase == DropPhase.Freefall || local.Phase == DropPhase.Parachute)
                        && r.Elapsed(now) < r.DoorsClose + 2f;
            if (show)
            {
                Vector3 a = r.Start, b = r.Start + r.Dir * (r.Speed * r.DoorsClose + DropTuning.LeadIn);
                map.SetRoute(a, b, Railbound.UI.Kit.RBTheme.Signal);
                map.SetMarker(PlaneMarker, r.PlaneAt(now), Railbound.UI.Kit.RBTheme.Signal);
                routeOnMap = true;
            }
            else if (routeOnMap)
            {
                map.ClearRoute();
                map.RemoveMarker(PlaneMarker);
                routeOnMap = false;
            }
        }

        /// <summary>The plane on this screen (null on a server, or when there is none).</summary>
        public DropPlaneView Plane => plane;
    }
}
