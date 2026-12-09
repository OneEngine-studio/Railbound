using System.Collections;
using System.IO;
using UnityEngine;

namespace Railbound.EnvProps
{
    /// <summary>
    /// Test aid: <c>-townshots DIR</c> saves pictures of MAP-2's towns (<see cref="MapTowns"/>) once the match is running:
    /// each town from the air, then the view from inside the first building's door. Never on a server.
    /// </summary>
    public class TownShotAid : MonoBehaviour
    {
        private string dir;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (Application.isBatchMode) return;
            var a = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++)
            {
                if (a[i] != "-townshots") continue;
                var go = new GameObject("[Test] Town shots");
                DontDestroyOnLoad(go);
                go.AddComponent<TownShotAid>().dir = a[i + 1];
                return;
            }
        }

        private IEnumerator Start()
        {
            Directory.CreateDirectory(dir);
            var root = (GameObject)null;
            for (float t = 0f; root == null && t < 240f; t += 1f) { root = GameObject.Find(MapTowns.RootName); yield return new WaitForSecondsRealtime(1f); }
            if (root == null) { Debug.Log("[TownShots] no towns"); yield break; }
            yield return new WaitForSecondsRealtime(6f);   // let the world stream in

            var camGo = new GameObject("TownShotCamera");
            var cam = camGo.AddComponent<Camera>();
            cam.depth = 100f; cam.fieldOfView = 55f; cam.farClipPlane = 3000f;
            int n = 0;
            foreach (Transform town in root.transform)
            {
                if (town.childCount == 0 || town.GetComponent<Railbound.BR.BRLootPoint>() != null) continue;
                var b = new Bounds(town.GetChild(0).position, Vector3.one);
                foreach (Transform c in town) b.Encapsulate(c.position);
                camGo.transform.position = b.center + new Vector3(-45f, 32f, -45f);
                camGo.transform.LookAt(b.center + Vector3.up * 2f);
                yield return Shot($"town_{n++}_{town.name.Replace(' ', '_')}");
            }
            // street level: in front of each town's houses, at eye height
            n = 0;
            foreach (Transform town in root.transform)
            {
                if (town.childCount < 3 || town.GetComponent<Railbound.BR.BRLootPoint>() != null) continue;
                var house = town.GetChild(1);
                camGo.transform.position = house.TransformPoint(new Vector3(-6f, 1.7f, -16f));
                camGo.transform.LookAt(house.TransformPoint(new Vector3(0f, 3f, 0f)));
                yield return Shot($"street_{n++}_{town.name.Replace(' ', '_')}");
            }
            // inside: just behind the first building's front wall, looking in
            var first = root.transform.GetChild(0).childCount > 0 ? root.transform.GetChild(0).GetChild(0) : null;
            if (first != null)
            {
                camGo.transform.position = first.TransformPoint(new Vector3(0f, 1.7f, -3.5f));
                camGo.transform.rotation = first.rotation;
                yield return Shot("inside_" + first.name);
            }
            // every ground-floor door: walk a line from outside to inside, as a character would (clear at chest height, no rise > 0.45 m)
            int walkable = 0;
            foreach (var (outside, inside) in MapTowns.Doors)
            {
                if (DoorWalkable(outside, inside, out string why)) walkable++;
                else Debug.Log($"[TownShots] door at {outside:F1} not walkable: {why}");
            }
            Debug.Log($"[TownShots] doors walkable {walkable}/{MapTowns.Doors.Count}");
            Debug.Log($"[TownShots] DONE {n} towns, loot points {MapTowns.IndoorSpots.Count}");
            Destroy(camGo);
        }

        private static bool DoorWalkable(Vector3 from, Vector3 to, out string why)
        {
            why = "";
            float? last = null;
            var flat = new Vector3(to.x - from.x, 0f, to.z - from.z);
            int steps = Mathf.CeilToInt(flat.magnitude / 0.15f);
            for (int i = 0; i <= steps; i++)
            {
                var p = Vector3.Lerp(from, to, i / (float)steps);
                if (!Physics.Raycast(new Vector3(p.x, to.y + 2f, p.z), Vector3.down, out var hit, 6f, ~0, QueryTriggerInteraction.Ignore)) { why = $"no ground at {i}"; return false; }
                if (last.HasValue && hit.point.y - last.Value > 0.45f) { why = $"rise {hit.point.y - last.Value:F2} m at {i}"; return false; }
                if (hit.point.y > to.y + 0.45f) { why = $"blocked at {i} (top {hit.point.y - to.y:F2} m above the floor)"; return false; }   // higher than a step down into the room
                if (last.HasValue && Physics.Raycast(new Vector3(p.x, hit.point.y + 1.0f, p.z), flat.normalized, 0.2f, ~0, QueryTriggerInteraction.Ignore)) { why = $"wall at {i}"; return false; }
                last = hit.point.y;
            }
            return true;
        }

        private IEnumerator Shot(string name)
        {
            yield return new WaitForSecondsRealtime(1.5f);
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(dir, name + ".png"));
            Debug.Log("[TownShots] " + name);
            yield return new WaitForSecondsRealtime(0.5f);
        }
    }
}
