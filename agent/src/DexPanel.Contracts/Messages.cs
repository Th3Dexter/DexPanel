namespace DexPanel.Contracts;

// ───────────── HTTP responses ─────────────

/// <summary>GET /api/health — unauthenticated, intentionally minimal.</summary>
public sealed record HealthResponse(
    string Status,
    int SchemaVersion,
    string AgentVersion,
    long AgentUptimeSeconds);

/// <summary>GET /api/info — authenticated.</summary>
public sealed record InfoResponse(
    int SchemaVersion,
    string AgentVersion,
    string Hostname,
    string OsDescription,
    int LogicalProcessors,
    long SystemUptimeSeconds,
    DateTimeOffset AgentStartedAt,
    IReadOnlyList<string> EnabledModules,
    MonitoringIntervals Intervals,
    int HeartbeatIntervalSeconds,
    int ConnectedClients,
    SensorEnvironment Environment,
    IReadOnlyDictionary<string, string> Sensors);

public sealed record MonitoringIntervals(
    int HardwareMs,
    int SystemMs,
    int StorageNetworkMs,
    int ProcessesMs);

// ───────────── WebSocket: server → client ─────────────

public sealed record HelloMessage(
    int V,
    string Type,
    string AgentVersion,
    string Hostname,
    string SessionId,
    int HeartbeatIntervalSeconds,
    IReadOnlyList<string> EnabledModules,
    MonitoringIntervals Intervals,
    SensorEnvironment Environment,
    IReadOnlyDictionary<string, string> Sensors)
{
    public static HelloMessage Create(
        string agentVersion, string hostname, string sessionId, int heartbeatSeconds,
        IReadOnlyList<string> modules, MonitoringIntervals intervals,
        SensorEnvironment environment, IReadOnlyDictionary<string, string> sensors) =>
        new(Protocol.SchemaVersion, Protocol.MessageTypes.Hello, agentVersion, hostname,
            sessionId, heartbeatSeconds, modules, intervals, environment, sensors);
}

public sealed record PingMessage(int V, string Type, long Ts)
{
    public static PingMessage Create(long unixMs) => new(Protocol.SchemaVersion, Protocol.MessageTypes.Ping, unixMs);
}

public sealed record ErrorMessage(int V, string Type, string Code, string Message)
{
    public static ErrorMessage Create(string code, string message) =>
        new(Protocol.SchemaVersion, Protocol.MessageTypes.Error, code, message);
}
