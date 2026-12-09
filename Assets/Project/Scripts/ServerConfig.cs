/// <summary>
/// Single source of truth for the default backend endpoints. Scene and prefab values still override these
/// where a component serializes its own address; scripts that used to hardcode an address read from here instead.
/// </summary>
public static class ServerConfig
{
    // Nakama API through the Cloudflare tunnel (restapinakama.kushanherath.me -> nakama:7350 in the k3s cluster).
    // The realtime socket (matchmaker) uses WebSocket over the same address.
    public const string NakamaScheme = "https";
    public const string NakamaHost = "restapinakama.kushanherath.me";
    public const int NakamaPort = 443;
    public const string NakamaServerKey = "defaultkey";

    // OneEngine Store Platform API (accounts, launch tickets) for the in-game "SIGN IN WITH ONEENGINE". Empty until the Platform API
    // is deployed: the login screen then offers only the guest sign-in, as before. Starting from the OneEngine launcher (--oe-ticket)
    // does not need it (Nakama redeems the ticket itself). Test builds can point at a Platform API on this machine with -test-store.
    public const string StoreApiUrl = "https://store.kushanherath.me";
    public const string StoreProductId = "railbound";

    // Fallback address of a game server when no server was allocated (direct join). Normally Nakama's "railbound_allocate"
    // returns the real host and UDP port (Agones range 7000-8000). This is the AWS k3s master's Elastic IP (infra-railbound, eip.tf),
    // which no longer changes when the cluster is stopped and started.
    public const string GameServerAddress = "13.204.24.15";
    public const ushort GameServerPort = 7777;

    // Is a standing game server running on GameServerAddress:GameServerPort (a fixed server for direct join)? In production the
    // fleet allocates a server per match and nothing listens there, so a failed allocation must not fall back to it.
    public static readonly bool DefaultGameServerRunning = false;

    // The allocation RPC returns the host and UDP port of the node the game server runs on (the fleet spreads servers over
    // all nodes, each with its own public address), so the client uses that host. GameServerAddress only replaces it when
    // Nakama sends nothing or a private address (10.x / 172.16-31.x / 192.168.x) that a player cannot reach.
    // Turn this on only when ALL game servers are reachable through the single GameServerAddress (one public relay / elastic IP).
    public static readonly bool UseConfiguredGameServerHost = false;
}
