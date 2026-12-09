namespace DexPanel.Contracts;

/// <summary>Constants shared by every message on the wire.</summary>
public static class Protocol
{
    /// <summary>Telemetry schema version. Bump on any breaking change to message shapes.</summary>
    public const int SchemaVersion = 1;

    /// <summary>Largest client→server message the agent accepts, in bytes.</summary>
    public const int MaxClientMessageBytes = 4 * 1024;

    public static class MessageTypes
    {
        // server → client
        public const string Hello = "hello";
        public const string Ping = "ping";
        public const string Error = "error";
        public const string Telemetry = "telemetry";

        // client → server
        public const string Auth = "auth";
        public const string Pong = "pong";
    }

    public static class ErrorCodes
    {
        public const string AuthRequired = "auth_required";
        public const string AuthFailed = "auth_failed";
        public const string AuthTimeout = "auth_timeout";
        public const string RateLimited = "rate_limited";
        public const string InvalidMessage = "invalid_message";
        public const string UnsupportedVersion = "unsupported_version";
        public const string Replaced = "replaced";
        public const string ServerFull = "server_full";
        public const string HeartbeatTimeout = "heartbeat_timeout";
    }
}
