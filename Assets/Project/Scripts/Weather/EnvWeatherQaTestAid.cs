using System.Collections;
using System.IO;
using System.Linq;
using System.Text;
using Railbound.EnvProps;
using Railbound.Weather;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Test aid: <c>-envqa DIR</c> on the server and on clients. Compares what each peer computes, so the logs of all peers can be diffed.
/// <list type="bullet">
/// <item><b>Physics</b> (every peer): for each placed prop, bullet rays (against the prop's own colliders) and player-sized capsule casts
/// from four sides and from above must stop on the prop; the hit points are hashed (equal hashes = identical collision on the two peers). Buildings must have carved
/// the NavMesh (bots path around them).</item>
/// <item><b>Weather</b> (every peer): every 10 server-seconds the plan and the timeline sample at that exact server time, plus the live
/// sample and the clock: lines with the same key must match across peers.</item>
/// <item><b>Pictures</b> (clients, once landed): a tour of the prop sites, then the same viewpoint every 15 s while the weather changes.
/// <c>-envqa-gallery</c> instead holds each weather kind still and photographs it towards the sun, away from it and over a site.</item>
/// </list>
/// </summary>
public class EnvWeatherQaTestAid : MonoBehaviour
{
    private string dir;
    private float weatherSeconds = 240f;
    private bool gallery;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Boot()
    {
        string[] a = System.Environment.GetCommandLineArgs();
        for (int i = 0; i < a.Length - 1; i++)
        {
            if (a[i] != "-envqa") continue;
            var go = new GameObject("[Test] Env + weather QA");
            DontDestroyOnLoad(go);
            var aid = go.AddComponent<EnvWeatherQaTestAid>();
            aid.dir = a[i + 1];
            for (int j = 0; j < a.Length - 1; j++)
                if (a[j] == "-envqa-seconds" && float.TryParse(a[j + 1], out float s)) aid.weatherSeconds = s;
            aid.gallery = System.Array.IndexOf(a, "-envqa-gallery") >= 0;
            return;
        }
    }

    private static bool Headless => Application.isBatchMode || SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null;

    private IEnumerator Start()
    {
        Directory.CreateDirectory(dir);
        float waited = 0f;
        while (waited < 300f && (MapEnvProps.LastPlacedCount == 0 || GameObject.Find(MapEnvProps.RootName) == null))
        { waited += 0.5f; yield return new WaitForSecondsRealtime(0.5f); }
        yield return new WaitForSecondsRealtime(8f);   // NavMesh carving settles over a few frames
        Probe();
        StartCoroutine(WeatherLog());
        if (!Headless) yield return Pictures();
    }

    // ------------------------------------------------------------------ physics
    private void Probe()
    {
        var root = GameObject.Find(MapEnvProps.RootName);
        if (root == null) { Debug.Log("[EnvQA] no props"); return; }
        int sideRays = 0, sideHits = 0, capsules = 0, capsuleHits = 0, tops = 0, topHits = 0, buildings = 0, carved = 0;
        uint hash = 2166136261u;
        var misses = new StringBuilder();
        foreach (Transform prop in root.transform)
        {
            var cols = prop.GetComponentsInChildren<Collider>();
            if (cols.Length == 0) { misses.Append(prop.name + ":nocollider "); continue; }
            var b = cols.Select(c => c.bounds).Aggregate((x, y) => { x.Encapsulate(y); return x; });
            // from the prop's own ground (its pivot): a few collision triangles can reach below the terrain
            float baseY = Mathf.Max(b.min.y, prop.position.y);
            float probeY = Mathf.Min(baseY + 1.0f, (baseY + b.max.y) * 0.5f);
            for (int k = 0; k < 4; k++)
            {
                var dir = Quaternion.Euler(0f, prop.eulerAngles.y + k * 90f, 0f) * Vector3.forward;
                float reach = b.extents.magnitude + 3f;
                var target = new Vector3(b.center.x, probeY, b.center.z);
                var from = target - dir * reach;
                sideRays++;
                if (RayOwn(cols, new Ray(from, dir), reach, out var hit))
                {
                    sideHits++;
                    hash = Mix(hash, hit.point);
                }
                else misses.Append($"{prop.name}:ray{k} ");
                // a standing player (capsule 0.35 m, 1.8 m tall) walking at the prop must be stopped by it
                capsules++;
                var feet = new Vector3(from.x, baseY, from.z);
                var p1 = feet + Vector3.up * 0.4f; var p2 = feet + Vector3.up * 1.5f;
                if (b.size.y < 1.2f) { p1 = feet + Vector3.up * 0.3f; p2 = p1; }   // low cover: the legs meet it
                if (Physics.CapsuleCastAll(p1, p2, 0.35f, dir, reach, ~0, QueryTriggerInteraction.Ignore).Any(ch => ch.collider.transform.IsChildOf(prop)))
                    capsuleHits++;
            }
            tops++;
            var top = new Vector3(b.center.x, b.max.y + 20f, b.center.z);
            if (RayOwn(cols, new Ray(top, Vector3.down), 40f + b.size.y, out var th))
            { topHits++; hash = Mix(hash, th.point); }
            else misses.Append($"{prop.name}:top ");
            if (b.size.x * b.size.z > 30f)
            {
                buildings++;
                var groundCenter = new Vector3(b.center.x, b.min.y, b.center.z);
                if (!NavMesh.SamplePosition(groundCenter, out var nh, 0.6f, NavMesh.AllAreas)) carved++;
            }
        }
        Debug.Log($"[EnvQA] physics props={root.transform.childCount} layoutHash={MapEnvProps.LastLayoutHash:X8} rays={sideHits}/{sideRays} " +
                  $"capsules={capsuleHits}/{capsules} tops={topHits}/{tops} hitHash={hash:X8} buildingsCarved={carved}/{buildings}");
        if (misses.Length > 0) Debug.Log("[EnvQA] misses: " + misses);
    }

    // the prop's own colliders only: whatever stands in front of it (terrain, the next prop of the site) is not its fault
    private static bool RayOwn(Collider[] cols, Ray ray, float reach, out RaycastHit best)
    {
        best = default; bool any = false;
        foreach (var c in cols)
            if (c.enabled && !c.isTrigger && c.Raycast(ray, out var h, reach) && (!any || h.distance < best.distance)) { best = h; any = true; }
        return any;
    }

    private static uint Mix(uint h, Vector3 p)
    {
        unchecked
        {
            foreach (int v in new[] { Mathf.RoundToInt(p.x * 20f), Mathf.RoundToInt(p.y * 20f), Mathf.RoundToInt(p.z * 20f) })
            { h ^= (uint)v; h *= 16777619u; }
            return h;
        }
    }

    // ------------------------------------------------------------------ weather
    private IEnumerator WeatherLog()
    {
        long lastKey = long.MinValue;
        while (true)
        {
            yield return null;
            var w = MatchWeather.Instance;
            if (w == null || !w.Plan.IsValid) continue;
            double now = Railbound.Drop.DropDirector.Now;
            long key = (long)System.Math.Floor(now / 10.0) * 10;
            if (key == lastKey) continue;
            lastKey = key;
            var plan = w.Plan;
            var at = WeatherTimeline.Sample(plan.Seed, plan.SecondsAt(key));
            var live = w.Current;
            Debug.Log($"[EnvQA] w@{key} {plan} sample={at.From}>{at.To}:{at.Blend:F3} seg={at.Segment} | live={live} now={now:F2}");
        }
    }

    // ------------------------------------------------------------------ pictures
    // The player's own camera (its exposure history, volumes and HDRP settings) is posed just before it renders, after every rig
    // and the drop camera have moved it this frame. A second camera of our own rendered with no history (blue, washed out).
    private Camera posed;
    private Vector3 posePos; private Quaternion poseRot;

    private void Pose(Vector3 pos, Quaternion rot) { posePos = pos; poseRot = rot; }

    // after every LateUpdate (rigs, drop camera), before the render pipeline reads the camera
    private void OnBeforeRender()
    {
        if (posed == null) return;
        posed.transform.SetPositionAndRotation(posePos, poseRot);
    }

    private Camera StartPosing(Camera cam)
    {
        posed = cam;
        posePos = cam.transform.position; poseRot = cam.transform.rotation;
        Application.onBeforeRender += OnBeforeRender;
        return cam;
    }

    private void StopPosing()
    {
        Application.onBeforeRender -= OnBeforeRender;
        posed = null;
    }

    private void OnDestroy() => StopPosing();

    private static bool Landed()
    {
        var pc = JUTPS.JUGameManager.PlayerController;
        var co = Railbound.BR.BRMatchCoordinator.Instance;
        return pc != null && co != null && co.IsMatchLive && !Railbound.Drop.DropCamera.Active && !Railbound.Drop.DropRider.IsDropping(pc.gameObject);
    }

    private IEnumerator Pictures()
    {
        float waited = 0f;
        while (waited < 420f && !Landed()) { waited += 0.5f; yield return new WaitForSecondsRealtime(0.5f); }
        Debug.Log($"[EnvQA] landed={Landed()} after {waited:F0}s");
        yield return new WaitForSecondsRealtime(4f);
        var layout = Resources.Load<EnvPropLayout>("EnvProps/MAP-2");
        var main = Camera.main;
        if (layout == null || main == null) { Debug.Log("[EnvQA] no layout or camera for pictures"); yield break; }
        var cam = StartPosing(main);

        if (gallery) yield return Gallery(cam, layout);

        int n = 0;
        foreach (var site in layout.sites.Take(gallery ? 5 : 9))
        {
            for (int view = 0; view < 2; view++)
            {
                float yaw = 35f + view * 150f;
                var d = Quaternion.Euler(0f, yaw, 0f) * Vector3.back;
                float dist = Mathf.Max(14f, site.radius * 1.5f);
                var at = site.center + d * dist + Vector3.up * Mathf.Max(5f, site.radius * 0.45f);
                Pose(at, Quaternion.LookRotation(site.center + Vector3.up * 2f - at));
                yield return new WaitForSecondsRealtime(2.5f);   // LODs, streaming mips, exposure
                ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"site{n:00}_{Safe(site.name)}_{view}.png"));
                yield return new WaitForSecondsRealtime(0.5f);
            }
            n++;
        }
        Debug.Log($"[EnvQA] site pictures: {n}");

        // the weather over the first site, at intervals
        var s0 = layout.sites[0];
        float t0 = Time.realtimeSinceStartup;
        int shot = 0;
        while (!gallery && Time.realtimeSinceStartup - t0 < weatherSeconds)
        {
            var at = s0.center + new Vector3(-38f, 9f, -30f);
            Pose(at, Quaternion.LookRotation(s0.center + Vector3.up * 4f - at));
            yield return new WaitForSecondsRealtime(0.6f);
            var w = MatchWeather.Instance;
            string state = w != null ? w.Current.ToString().Replace(">", "to").Replace("%", "pct").Replace(" ", "_") : "none";
            ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"weather{shot:00}_{state}.png"));
            Debug.Log($"[EnvQA] weather picture {shot}: {state}");
            shot++;
            yield return new WaitForSecondsRealtime(14.4f);
        }
        StopPosing();
        Debug.Log("[EnvQA] DONE");
    }

    // every weather kind held still (MatchWeatherView.QaForce), seen towards the sun, away from it, and over a prop site
    private IEnumerator Gallery(Camera cam, EnvPropLayout layout)
    {
        var sunDir = RenderSettings.sun != null ? RenderSettings.sun.transform.forward : Vector3.down;
        var flat = new Vector3(sunDir.x, 0f, sunDir.z).normalized;
        // where the player landed is inside the zone; the zone wall would tint shots taken from outside it
        var pc = JUTPS.JUGameManager.PlayerController;
        Vector3 here = pc != null ? pc.transform.position : layout.sites[0].center;
        var s0 = layout.sites.OrderBy(x => (x.center - here).sqrMagnitude).First();
        var eye = s0.center + new Vector3(-38f, 9f, -30f);
        var skyEye = here + Vector3.up * 6f;
        for (int k = 0; k < 5; k++)
        {
            var kind = (WeatherKind)k;
            MatchWeatherView.QaForce = new WeatherSample { From = kind, To = kind, Blend = 0f };
            Pose(eye, Quaternion.LookRotation(s0.center + Vector3.up * 4f - eye));
            yield return new WaitForSecondsRealtime(7f);   // clouds, fog history and eye adaptation settle
            ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"look{k}_{kind}_site.png"));
            yield return new WaitForSecondsRealtime(0.5f);
            Pose(skyEye, Quaternion.LookRotation(-flat + Vector3.up * 0.12f));   // towards the sun
            yield return new WaitForSecondsRealtime(3f);
            ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"look{k}_{kind}_sun.png"));
            yield return new WaitForSecondsRealtime(0.5f);
            Pose(skyEye, Quaternion.LookRotation(flat + Vector3.up * 0.12f));    // away from the sun
            yield return new WaitForSecondsRealtime(3f);
            ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"look{k}_{kind}_away.png"));
            yield return new WaitForSecondsRealtime(0.5f);
            Debug.Log($"[EnvQA] look {kind}: {Stack(cam)}");
        }
        MatchWeatherView.QaForce = null;
    }

    // what the volume system resolves for this camera right now
    private static string Stack(Camera cam)
    {
        var hd = cam.GetComponent<UnityEngine.Rendering.HighDefinition.HDAdditionalCameraData>();
        LayerMask mask = hd != null ? hd.volumeLayerMask : (LayerMask)(-1);
        var vm = UnityEngine.Rendering.VolumeManager.instance;
        var st = vm.CreateStack();
        try
        {
            vm.Update(st, cam.transform, mask);
            var fog = st.GetComponent<UnityEngine.Rendering.HighDefinition.Fog>();
            var cl = st.GetComponent<UnityEngine.Rendering.HighDefinition.VolumetricClouds>();
            var ex = st.GetComponent<UnityEngine.Rendering.HighDefinition.Exposure>();
            var sky = st.GetComponent<UnityEngine.Rendering.HighDefinition.PhysicallyBasedSky>();
            var layer = st.GetComponent<UnityEngine.Rendering.HighDefinition.CloudLayer>();
            var vols = string.Join(",", FindObjectsByType<UnityEngine.Rendering.Volume>(FindObjectsSortMode.None)
                .Where(v => v.isActiveAndEnabled && v.isGlobal).OrderBy(v => v.priority)
                .Select(v => $"{v.name}@{v.priority:0}/w{v.weight:0.00}/L{v.gameObject.layer}"));
            return $"mask={mask.value} fog={fog.meanFreePath.value:0} tint={fog.tint.value} clouds={cl.densityMultiplier.value:0.00} " +
                   $"exLimitMin={ex.limitMin.value:0.0} comp={ex.compensation.value:0.00} skySat={sky.colorSaturation.value:0.00} " +
                   $"layer={layer.layerA.opacityR.value:0.00}/{layer.layerA.opacityG.value:0.00}/{layer.layerA.opacityB.value:0.00} ex{layer.layerA.exposure.value:0.0} fogBase={fog.baseHeight.value:0} fogOn={fog.enabled.value} " +
                   $"sun={(RenderSettings.sun != null ? RenderSettings.sun.intensity : -1f):0} vols=[{vols}]";
        }
        finally { vm.DestroyStack(st); }
    }

    private static string Safe(string s) => new string(s.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());
}
