using System;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEngine;

/// <summary>
/// Tells Nakama once a minute that the game is running (RPC railbound_playtime). The server counts only the real time between two
/// calls (at most 90 s each, nothing after a gap), so play time cannot be inflated from here; for OneEngine accounts the server
/// forwards it to the store, which shows it in the launcher. Runs in the lobby and in matches, on the player's client only.
/// </summary>
public sealed class PlaytimeHeartbeat : MonoBehaviour
{
    private const float Interval = 60f;
    private static PlaytimeHeartbeat instance;

    /// <summary>Total play time the server has counted for this account (seconds), -1 before the first answer.</summary>
    public static long TotalSeconds { get; private set; } = -1;
    public static event Action Updated;

    private float next;
    private bool sending;

    public static void EnsureRunning()
    {
        if (instance != null || Application.isBatchMode) return;
        var go = new GameObject("[PlaytimeHeartbeat]");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<PlaytimeHeartbeat>();
    }

    private void Update()
    {
        if (Time.unscaledTime < next || sending) return;
        next = Time.unscaledTime + Interval;
        _ = BeatAsync();
    }

    private async Task BeatAsync()
    {
        var auth = AuthenticationService.Instance;
        if (auth == null || !auth.IsAuthenticated) return;
        sending = true;
        try
        {
            await auth.EnsureFreshSessionAsync();
            var r = await auth.Client.RpcAsync(auth.Session, "railbound_playtime", "{}");
            var j = JObject.Parse(r.Payload);
            if ((string)j["status"] == "ok")
            {
                TotalSeconds = (long)j["totalSeconds"];
                Updated?.Invoke();
            }
        }
        catch (Exception ex) { Debug.Log("[Playtime] " + ex.Message); }
        finally { sending = false; }
    }
}
