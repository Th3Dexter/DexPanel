namespace DexPanel.Agent;

/// <summary>Source-generated log messages: no boxing or formatting when a level is disabled.</summary>
internal static partial class Log
{
    [LoggerMessage(1, LogLevel.Information, "DexPanel Agent {Version} listening on https://{Address}:{Port}")]
    public static partial void Listening(ILogger logger, string version, string address, int port);

    [LoggerMessage(2, LogLevel.Critical, "Could not listen on {Address}:{Port}: {Message}")]
    public static partial void ListenFailed(ILogger logger, string address, int port, string message);

    [LoggerMessage(10, LogLevel.Information, "Client {ClientId} connected from {Remote} (session {SessionId}, {Count} active)")]
    public static partial void ClientConnected(ILogger logger, string clientId, string remote, string sessionId, int count);

    [LoggerMessage(11, LogLevel.Information, "Client {ClientId} disconnected (session {SessionId}, {Count} active)")]
    public static partial void ClientDisconnected(ILogger logger, string clientId, string sessionId, int count);

    [LoggerMessage(12, LogLevel.Information, "Client {ClientId} reconnected; closing previous session {OldSessionId}")]
    public static partial void ClientReplaced(ILogger logger, string clientId, string oldSessionId);

    [LoggerMessage(13, LogLevel.Information, "Client {ClientId} timed out (no heartbeat for {Ms} ms)")]
    public static partial void HeartbeatTimeout(ILogger logger, string clientId, long ms);

    [LoggerMessage(20, LogLevel.Warning, "Rejected WebSocket from {Remote}: cross-origin request ({Origin})")]
    public static partial void CrossOriginRejected(ILogger logger, string remote, string origin);

    [LoggerMessage(21, LogLevel.Warning, "Authentication failed from {Remote}")]
    public static partial void AuthFailed(ILogger logger, string remote);

    [LoggerMessage(22, LogLevel.Warning, "Invalid message from {ClientId}: {Error}")]
    public static partial void InvalidMessage(ILogger logger, string clientId, string error);

    [LoggerMessage(40, LogLevel.Information, "Sensor access: elevated={Elevated}, PawnIO driver installed={PawnIo}")]
    public static partial void SensorEnvironment(ILogger logger, bool elevated, bool pawnIo);

    [LoggerMessage(41, LogLevel.Warning, "Some sensors are not available: {Missing}")]
    public static partial void SensorsMissing(ILogger logger, string missing);

    [LoggerMessage(42, LogLevel.Information, "All enabled sensors are available")]
    public static partial void AllSensorsOk(ILogger logger);

    [LoggerMessage(43, LogLevel.Error, "Hardware monitoring could not start: {Message}")]
    public static partial void HardwareOpenFailed(ILogger logger, string message);

    [LoggerMessage(44, LogLevel.Warning, "Sensor sample failed: {Message}")]
    public static partial void SampleFailed(ILogger logger, string message);

    [LoggerMessage(45, LogLevel.Warning, "Reading {Source} failed ({ExceptionType}): {Message}. Its values are sent as null.")]
    public static partial void SourceFailed(ILogger logger, string source, string exceptionType, string message);

    [LoggerMessage(50, LogLevel.Warning, "Ignoring {Path}: {Error}")]
    public static partial void DashboardConfigInvalid(ILogger logger, string path, string error);

    [LoggerMessage(51, LogLevel.Error, "The address the agent listens on ({Address}) is no longer assigned to this PC (network change). Stopping so it can be restarted on the new address.")]
    public static partial void BindAddressLost(ILogger logger, string address);

    [LoggerMessage(30, LogLevel.Debug, "WebSocket {Remote} ended abruptly: {Message}")]
    public static partial void SocketEnded(ILogger logger, string remote, string message);

    [LoggerMessage(60, LogLevel.Information, "DexPanel Companion connected (media and audio available)")]
    public static partial void CompanionConnected(ILogger logger);

    [LoggerMessage(61, LogLevel.Information, "DexPanel Companion disconnected")]
    public static partial void CompanionDisconnected(ILogger logger);

    [LoggerMessage(62, LogLevel.Warning, "Companion pipe: {Message}")]
    public static partial void CompanionError(ILogger logger, string message);

    [LoggerMessage(63, LogLevel.Debug, "Ignored a companion message: {Reason}")]
    public static partial void CompanionBadMessage(ILogger logger, string reason);

    [LoggerMessage(70, LogLevel.Warning, "Hardware summary: could not read {Part}: {Message}")]
    public static partial void HardwareReportPart(ILogger logger, string part, string message);
}
