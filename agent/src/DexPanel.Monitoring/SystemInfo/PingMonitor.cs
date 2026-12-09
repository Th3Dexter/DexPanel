using System.Net;
using System.Net.NetworkInformation;

namespace DexPanel.Monitoring.SystemInfo;

/// <summary>
/// Pings the router (the LAN's default gateway) and one internet host once a second, in the
/// background, while telemetry is being read. It stops by itself when nobody has asked for
/// numbers for a while (no phone connected) and starts again on the next read.
/// </summary>
public sealed class PingMonitor(string? target) : IDisposable
{
    private const int TimeoutMs = 1000;
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan IdleStop = TimeSpan.FromSeconds(15);

    private readonly Lock _gate = new();
    private readonly PingStats _internet = new();
    private readonly PingStats _gateway = new();
    private IPAddress? _gatewayAddress;
    private long _lastTouch;
    private CancellationTokenSource? _cts;

    /// <summary>The internet host pinged ("1.1.1.1"), or null when internet ping is off.</summary>
    public string? Target { get; } = string.IsNullOrWhiteSpace(target) ? null : target.Trim();

    /// <summary>The router to ping; changes when the active adapter does.</summary>
    public void SetGateway(IPAddress? gateway)
    {
        lock (_gate)
        {
            if (Equals(gateway, _gatewayAddress)) return;
            _gatewayAddress = gateway;
            _gateway.Clear();
        }
    }

    /// <summary>Current numbers; also keeps the background pinging alive.</summary>
    public (double? PingMs, double? JitterMs, double? LossPct, double? GatewayMs) Read()
    {
        lock (_gate)
        {
            _lastTouch = Environment.TickCount64;
            if (_cts is null)
            {
                _cts = new CancellationTokenSource();
                var token = _cts.Token;
                _ = Task.Run(() => LoopAsync(token), CancellationToken.None);
            }
            return (_internet.Latency, _internet.Jitter, _internet.LossPct, _gateway.Latency);
        }
    }

    private async Task LoopAsync(CancellationToken token)
    {
        using var internetPing = new Ping();
        using var gatewayPing = new Ping();
        try
        {
            while (!token.IsCancellationRequested)
            {
                IPAddress? gateway;
                lock (_gate)
                {
                    if (Environment.TickCount64 - _lastTouch > IdleStop.TotalMilliseconds)
                    {
                        // Nobody is watching: stop, and start fresh next time.
                        _cts?.Dispose();
                        _cts = null;
                        _internet.Clear();
                        _gateway.Clear();
                        return;
                    }
                    gateway = _gatewayAddress;
                }

                var started = Environment.TickCount64;
                var a = Target is null ? Task.FromResult<double?>(null) : SendAsync(internetPing, Target);
                var b = gateway is null ? Task.FromResult<double?>(null) : SendAsync(gatewayPing, gateway.ToString());
                var results = await Task.WhenAll(a, b).ConfigureAwait(false);
                lock (_gate)
                {
                    if (Target is not null) _internet.Add(results[0]);
                    if (gateway is not null) _gateway.Add(results[1]);
                }

                var wait = Interval.TotalMilliseconds - (Environment.TickCount64 - started);
                if (wait > 0) await Task.Delay(TimeSpan.FromMilliseconds(wait), token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
    }

    private static async Task<double?> SendAsync(Ping ping, string host)
    {
        try
        {
            var reply = await ping.SendPingAsync(host, TimeoutMs).ConfigureAwait(false);
            return reply.Status == IPStatus.Success ? reply.RoundtripTime : null;
        }
        catch (PingException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = null;
        }
    }
}
