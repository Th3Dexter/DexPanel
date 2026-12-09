using System.Net.NetworkInformation;
using System.Net.Sockets;
using DexPanel.Contracts;

namespace DexPanel.Monitoring.SystemInfo;

public interface INetworkSource : IDisposable
{
    NetworkTelemetry Read(long nowMs);
}

/// <summary>What the adapter filter needs to know about one interface.</summary>
public readonly record struct AdapterInfo(string Id, string Name, NetworkInterfaceType Type, bool IsUp, bool HasIPv4Gateway);

/// <summary>
/// Download/upload across the adapters that actually reach the network. Only adapters with a
/// default gateway count: virtual switches (Hyper-V, WSL, VPN taps) mirror the same traffic and
/// would double it.
/// </summary>
/// <param name="pingTarget">Internet host for ping, jitter and loss; null or empty = no internet ping.</param>
public sealed class NetworkReader(int maxGapMs, string? pingTarget = null) : INetworkSource
{
    private readonly PingMonitor _ping = new(pingTarget);

    private const int AdapterRefreshMs = 10_000;

    private readonly RateCounter _rx = new(maxGapMs);
    private readonly RateCounter _tx = new(maxGapMs);
    private NetworkInterface[] _adapters = [];
    private string[] _names = [];
    private string _signature = "";
    private long _lastRefreshMs = long.MinValue / 2;

    public NetworkTelemetry Read(long nowMs)
    {
        if (nowMs - _lastRefreshMs >= AdapterRefreshMs) RefreshAdapters(nowMs);
        if (_adapters.Length == 0) return new NetworkTelemetry([], null, null, null, null, PingTarget: _ping.Target);
        var (ping, jitter, loss, gateway) = _ping.Read();

        ulong rx = 0, tx = 0;
        try
        {
            foreach (var nic in _adapters)
            {
                var stats = nic.GetIPStatistics();
                rx += (ulong)Math.Max(0, stats.BytesReceived);
                tx += (ulong)Math.Max(0, stats.BytesSent);
            }
        }
        catch (NetworkInformationException)
        {
            // Adapter vanished between refreshes: rebuild the list next time, report no rate now.
            _lastRefreshMs = long.MinValue / 2;
            return new NetworkTelemetry(_names, null, null, null, null, ping, jitter, loss, gateway, _ping.Target);
        }

        return new NetworkTelemetry(_names, _rx.Update(rx, nowMs), _tx.Update(tx, nowMs), rx, tx, ping, jitter, loss, gateway, _ping.Target);
    }

    private void RefreshAdapters(long nowMs)
    {
        _lastRefreshMs = nowMs;
        NetworkInterface[] all;
        try { all = NetworkInterface.GetAllNetworkInterfaces(); }
        catch (NetworkInformationException) { all = []; }

        var infos = all.Select(Describe).ToArray();
        var selected = SelectAdapters(infos);
        _adapters = [.. all.Where(n => selected.Contains(n.Id))];
        _names = [.. _adapters.Select(n => n.Name)];
        _ping.SetGateway(_adapters.Select(Gateway).FirstOrDefault(g => g is not null));

        // A different adapter set makes the summed counters jump: start a fresh baseline.
        var signature = string.Join('|', selected.Order(StringComparer.Ordinal));
        if (signature != _signature)
        {
            _signature = signature;
            _rx.Reset();
            _tx.Reset();
        }
    }

    public void Dispose() => _ping.Dispose();

    private static System.Net.IPAddress? Gateway(NetworkInterface nic)
    {
        try
        {
            return nic.GetIPProperties().GatewayAddresses
                .Select(g => g.Address)
                .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(System.Net.IPAddress.Any));
        }
        catch (NetworkInformationException) { return null; }
    }

    public static HashSet<string> SelectAdapters(IEnumerable<AdapterInfo> adapters) =>
        [.. adapters
            .Where(a => a.IsUp && a.HasIPv4Gateway && a.Type is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
            .Select(a => a.Id)];

    private static AdapterInfo Describe(NetworkInterface nic)
    {
        var hasGateway = false;
        try
        {
            hasGateway = nic.GetIPProperties().GatewayAddresses.Any(g =>
                g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(System.Net.IPAddress.Any));
        }
        catch (NetworkInformationException) { }
        return new AdapterInfo(nic.Id, nic.Name, nic.NetworkInterfaceType, nic.OperationalStatus == OperationalStatus.Up, hasGateway);
    }
}
