using System.Collections;
using System.IO;
using System.Text;
using JUTPS;
using UnityEngine;

namespace Railbound.UI
{
    /// <summary>
    /// Test aid, client only: <c>-maptest DIR</c>. In a live match: opens the full map (place names, cursor free), zooms in on the
    /// player, sets a waypoint 150 m ahead, closes the map (cursor and controls back, marker on screen with its distance), then
    /// carries the player to the waypoint, which clears on arrival. Screenshots and DIR/map.txt.
    /// </summary>
    public class MapTestAid : MonoBehaviour
    {
        private string dir;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            string[] a = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++)
            {
                if (a[i] != "-maptest" || Application.isBatchMode) continue;
                var go = new GameObject("[Test] Map");
                DontDestroyOnLoad(go);
                go.AddComponent<MapTestAid>().dir = a[i + 1];
                return;
            }
        }

        private IEnumerator Start()
        {
            Directory.CreateDirectory(dir);
            var r = new StringBuilder();
            float waited = 0f;
            while (waited < 240f && (Gameplay.LocalPlayer.Controller == null || BR.BRMatchCoordinator.Instance == null || !BR.BRMatchCoordinator.Instance.IsMatchLive || Map1MiniMapController.Instance == null))
            { waited += 0.5f; yield return new WaitForSecondsRealtime(0.5f); }
            yield return new WaitForSecondsRealtime(5f);
            var map = Map1MiniMapController.Instance;
            var pc = Gameplay.LocalPlayer.Controller;
            r.AppendLine($"before: cursor {Cursor.lockState}, input {pc.UseDefaultControllerInput}");

            float pw = 0f;
            while (map.PlacesFound == 0 && pw < 20f) { pw += 0.5f; yield return new WaitForSecondsRealtime(0.5f); }
            map.SetFullMap(true);
            yield return new WaitForSecondsRealtime(1.2f);
            r.AppendLine($"open: cursor {Cursor.lockState} visible {Cursor.visible}, input {pc.UseDefaultControllerInput}, places {map.PlacesFound}, zoom {map.Zoom:0.0}");
            ScreenCapture.CaptureScreenshot(Path.Combine(dir, "map_open.png"));
            yield return new WaitForSecondsRealtime(0.5f);

            map.ZoomAt(pc.transform.position, 3f);
            Vector3 target = pc.transform.position + pc.transform.forward * 150f;
            map.SetWaypoint(target);
            yield return new WaitForSecondsRealtime(0.6f);
            r.AppendLine($"zoomed {map.Zoom:0.0}, waypoint {(map.Waypoint.HasValue ? map.Waypoint.Value.ToString("F0") : "none")}");
            ScreenCapture.CaptureScreenshot(Path.Combine(dir, "map_zoomed_waypoint.png"));
            yield return new WaitForSecondsRealtime(0.5f);

            map.SetFullMap(false);
            yield return new WaitForSecondsRealtime(1.2f);
            r.AppendLine($"closed: cursor {Cursor.lockState}, input {pc.UseDefaultControllerInput}, marker shown {map.WaypointMarkerShown} '{map.WaypointLabel}'");
            ScreenCapture.CaptureScreenshot(Path.Combine(dir, "world_marker.png"));
            yield return new WaitForSecondsRealtime(0.5f);

            // carried to the waypoint in steps (as if walking there): it clears on arrival
            var nt = pc.GetComponent<Unity.Netcode.Components.NetworkTransform>();
            Vector3 goal = map.Waypoint ?? target;
            for (int i = 1; i <= 10; i++)
            {
                Vector3 to = Vector3.Lerp(pc.transform.position, goal + Vector3.up * 1.5f, i / 10f);
                if (nt != null && nt.IsSpawned && nt.CanCommitToTransform) nt.Teleport(to, pc.transform.rotation, pc.transform.localScale); else pc.transform.position = to;
                yield return new WaitForSecondsRealtime(0.15f);
            }
            yield return new WaitForSecondsRealtime(1f);
            r.AppendLine($"after reaching it: waypoint {(map.Waypoint.HasValue ? "still set" : "cleared")}");

            File.WriteAllText(Path.Combine(dir, "map.txt"), r.ToString());
            Debug.Log("[MapTest] DONE\n" + r);
        }
    }
}
