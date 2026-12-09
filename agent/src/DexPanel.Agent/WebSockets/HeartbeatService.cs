using System.Net.WebSockets;
using System.Text.Json;
using DexPanel.Agent.Configuration;
using DexPanel.Contracts;

namespace DexPanel.Agent.WebSockets;

/// <summary>
/// Single timer for all clients: sends "ping" every heartbeat interval and closes sessions that
/// have not sent anything for three intervals (e.g. the phone dropped off Wi-Fi without a close frame).
/// </summary>
public sealed class HeartbeatService(ConnectionManager connections, AgentOptions options, ILogger<HeartbeatService> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromSeconds(options.HeartbeatIntervalSeconds);
        var timeoutMs = (long)interval.TotalMilliseconds * 3;
        var timeoutMessage = JsonSerializer.SerializeToUtf8Bytes(
            ErrorMessage.Create(Protocol.ErrorCodes.HeartbeatTimeout, "No heartbeat received."),
            ContractsJsonContext.Default.ErrorMessage);

        using var timer = new PeriodicTimer(interval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                var sessions = connections.Sessions;
                if (sessions.Count == 0) continue;

                // Serialized once per tick, shared by every client.
                var ping = JsonSerializer.SerializeToUtf8Bytes(
                    PingMessage.Create(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()),
                    ContractsJsonContext.Default.PingMessage);

                foreach (var s in sessions)
                {
                    if (s.MillisecondsSinceLastReceive > timeoutMs)
                    {
                        Log.HeartbeatTimeout(logger, s.ClientId, s.MillisecondsSinceLastReceive);
                        s.RequestClose(WebSocketCloseStatus.PolicyViolation, Protocol.ErrorCodes.HeartbeatTimeout, timeoutMessage);
                    }
                    else
                    {
                        s.TryEnqueue(ping);
                    }
                }
            }
        }
        catch (OperationCanceledException) { }
    }
}
