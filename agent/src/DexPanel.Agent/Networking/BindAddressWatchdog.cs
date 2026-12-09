using System.Net;
using System.Net.NetworkInformation;
using DexPanel.Agent.Configuration;
using Microsoft.Extensions.Hosting.WindowsServices;

namespace DexPanel.Agent.Networking;

/// <summary>
/// If the PC's LAN address changes (new DHCP lease, cable unplugged for long, other network),
/// the agent would keep listening on an address nobody can reach. After a grace period the process
/// exits with code 3; the Windows Service recovery settings restart it, and on restart it binds to
/// the new address. It must exit WITHOUT the normal service stop: a service that reports "stopped"
/// to Windows (even with an error code) is treated as stopped on purpose and is not restarted. That
/// was why the panel stayed off after waking the PC (the address is briefly gone then).
/// </summary>
public sealed class BindAddressWatchdog(
    IPAddress bound,
    IHostApplicationLifetime lifetime,
    ILogger<BindAddressWatchdog> logger) : BackgroundService
{
    public const int ExitCodeAddressLost = 3;
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan Poll = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (IPAddress.IsLoopback(bound)) return; // nothing to watch

        DateTimeOffset? missingSince = null;
        using var timer = new PeriodicTimer(Poll);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                if (IsAssigned(bound))
                {
                    missingSince = null;
                    continue;
                }

                missingSince ??= DateTimeOffset.UtcNow;
                if (DateTimeOffset.UtcNow - missingSince >= Grace)
                {
                    Log.BindAddressLost(logger, bound.ToString());
                    Environment.ExitCode = ExitCodeAddressLost;
                    if (WindowsServiceHelpers.IsWindowsService())
                    {
                        // Own thread: Exit runs shutdown handlers that may wait for this service.
                        new Thread(() => Environment.Exit(ExitCodeAddressLost)) { IsBackground = false }.Start();
                        return;
                    }
                    lifetime.StopApplication(); // console run: just stop
                    return;
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    public static bool IsAssigned(IPAddress address)
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Any(u => u.Address.Equals(address));
        }
        catch (NetworkInformationException)
        {
            return true; // can't tell: don't restart on a hiccup
        }
    }
}
