using System.Net.WebSockets;
using DexPanel.Agent.Configuration;
using DexPanel.Contracts;

namespace DexPanel.Agent.WebSockets;

/// <summary>
/// Tracks authenticated sessions. One session per clientId: a reconnecting phone replaces its own
/// stale socket instead of creating a duplicate.
/// </summary>
public sealed class ConnectionManager(AgentOptions options, ILogger<ConnectionManager> logger)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, ClientSession> _sessions = new(StringComparer.Ordinal);
    private ClientSession[] _snapshot = [];
    private int _pending;

    public int Count => Volatile.Read(ref _snapshot).Length;

    /// <summary>Lock-free view for broadcasting and heartbeat.</summary>
    public IReadOnlyList<ClientSession> Sessions => Volatile.Read(ref _snapshot);

    /// <summary>Limits sockets that are open but not yet authenticated.</summary>
    public bool TryBeginPending()
    {
        var limit = options.MaxClients * 2;
        if (Interlocked.Increment(ref _pending) <= limit) return true;
        Interlocked.Decrement(ref _pending);
        return false;
    }

    public void EndPending() => Interlocked.Decrement(ref _pending);

    public enum RegisterResult { Added, Replaced, Full }

    public RegisterResult Register(ClientSession session)
    {
        ClientSession? replaced = null;
        lock (_gate)
        {
            if (_sessions.TryGetValue(session.ClientId, out var existing))
            {
                replaced = existing;
            }
            else if (_sessions.Count >= options.MaxClients)
            {
                return RegisterResult.Full;
            }

            _sessions[session.ClientId] = session;
            _snapshot = [.. _sessions.Values];
        }

        if (replaced is not null)
        {
            Log.ClientReplaced(logger, session.ClientId, replaced.SessionId);
            replaced.RequestClose(WebSocketCloseStatus.NormalClosure, "replaced",
                Serialize(ErrorMessage.Create(Protocol.ErrorCodes.Replaced, "A newer connection from this client replaced this one.")));
            return RegisterResult.Replaced;
        }

        return RegisterResult.Added;
    }

    public void Unregister(ClientSession session)
    {
        lock (_gate)
        {
            // Only remove if this exact session is still the registered one (it may have been replaced).
            if (_sessions.TryGetValue(session.ClientId, out var current) && ReferenceEquals(current, session))
            {
                _sessions.Remove(session.ClientId);
                _snapshot = [.. _sessions.Values];
            }
        }
    }

    /// <summary>
    /// Agent shutdown: tell every client right away (1001 Going Away) so phones start reconnecting
    /// immediately instead of waiting for their heartbeat watchdog.
    /// </summary>
    public void CloseAll()
    {
        foreach (var s in Sessions)
            s.RequestClose(WebSocketCloseStatus.EndpointUnavailable, "agent stopping");
    }

    /// <summary>Sends one pre-serialized frame to every session. Never blocks.</summary>
    public void Broadcast(ReadOnlyMemory<byte> utf8Json)
    {
        foreach (var s in Sessions) s.TryEnqueue(utf8Json);
    }

    private static byte[] Serialize(ErrorMessage m) =>
        System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(m, ContractsJsonContext.Default.ErrorMessage);
}
