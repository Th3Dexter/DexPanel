using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace DexPanel.Agent.Networking;

/// <summary>
/// Resolves the single address Kestrel listens on.
/// The agent never binds to a wildcard or to a public address.
/// </summary>
public static class BindAddressResolver
{
    public static IPAddress Resolve(string configured)
    {
        if (string.Equals(configured, "auto", StringComparison.OrdinalIgnoreCase))
            return FindLanAddress()
                   ?? throw new InvalidOperationException(
                       "No active LAN adapter with a private IPv4 address and a default gateway was found. " +
                       "Connect to your local network or set \"bindAddress\" explicitly.");

        if (!IPAddress.TryParse(configured, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork)
            throw new InvalidOperationException($"bindAddress \"{configured}\" is not a valid IPv4 address.");

        if (!IsAllowed(ip))
            throw new InvalidOperationException(
                $"bindAddress {ip} is not allowed. Use a loopback or private (10.x, 172.16-31.x, 192.168.x) address.");

        return ip;
    }

    public static bool IsAllowed(IPAddress ip) => IPAddress.IsLoopback(ip) || IsPrivateIPv4(ip);

    /// <summary>RFC 1918 ranges only.</summary>
    public static bool IsPrivateIPv4(IPAddress ip)
    {
        if (ip.AddressFamily != AddressFamily.InterNetwork) return false;
        Span<byte> b = stackalloc byte[4];
        ip.TryWriteBytes(b, out _);
        return b[0] == 10
               || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
               || (b[0] == 192 && b[1] == 168);
    }

    /// <summary>
    /// Picks the private IPv4 of an operational, physical-looking adapter that has a default gateway.
    /// Ethernet is preferred over Wi-Fi; virtual adapters (Hyper-V, VPN, WSL) usually lack a gateway and are skipped.
    /// </summary>
    public static IPAddress? FindLanAddress()
    {
        IPAddress? best = null;
        var bestRank = int.MaxValue;

        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up) continue;
            if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;

            IPInterfaceProperties props;
            try { props = nic.GetIPProperties(); }
            catch (NetworkInformationException) { continue; }

            var hasGateway = props.GatewayAddresses.Any(g =>
                g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
            if (!hasGateway) continue;

            var rank = nic.NetworkInterfaceType switch
            {
                NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet => 0,
                NetworkInterfaceType.Wireless80211 => 1,
                _ => 2,
            };
            if (rank >= bestRank) continue;

            foreach (var ua in props.UnicastAddresses)
            {
                if (IsPrivateIPv4(ua.Address))
                {
                    best = ua.Address;
                    bestRank = rank;
                    break;
                }
            }
        }

        return best;
    }
}
