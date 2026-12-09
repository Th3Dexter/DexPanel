using System.ComponentModel;
using System.ServiceProcess;

namespace DexPanel.Companion;

/// <summary>
/// Turns the DexPanel service on and off from the DexPanel app, without an admin prompt: install.ps1
/// allows signed-in users to start and stop this one service (not to change its configuration).
/// "Off" is remembered (a flag file in the user's profile) and enforced, so the panel stays off
/// after a restart until it is turned on again.
/// </summary>
internal static class PanelControl
{
    private const string ServiceName = "DexPanel";
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(20);

    private static string OffFlag { get; } = Path.Combine(CompanionLog.Folder, "panel-off");

    public enum State { Running, Stopped, Starting, Stopping, Missing }

    public static bool WantedOff => File.Exists(OffFlag);

    public static State Current()
    {
        try
        {
            using var sc = new ServiceController(ServiceName);
            return sc.Status switch
            {
                ServiceControllerStatus.Running => State.Running,
                ServiceControllerStatus.StartPending or ServiceControllerStatus.ContinuePending => State.Starting,
                ServiceControllerStatus.StopPending or ServiceControllerStatus.PausePending => State.Stopping,
                _ => State.Stopped,
            };
        }
        catch (InvalidOperationException) { return State.Missing; } // not installed
    }

    /// <summary>Null on success, otherwise a message for the user.</summary>
    public static string? TurnOff()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(OffFlag)!);
            File.WriteAllText(OffFlag, "DexPanel was turned off in the DexPanel app. Delete this file or use Turn on there.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { CompanionLog.Write("Off flag", ex); }
        CompanionLog.Write("Panel turned off in the app.");
        return Stop();
    }

    public static string? TurnOn()
    {
        try { File.Delete(OffFlag); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { CompanionLog.Write("Off flag", ex); }
        CompanionLog.Write("Panel turned on in the app.");
        return Start();
    }

    public static string? Restart()
    {
        var error = Stop();
        return error ?? Start();
    }

    private static DateTime _lastRevive = DateTime.MinValue;

    /// <summary>
    /// Called every 20 s: the panel is on or off as the user chose in the app. Turned off there, it
    /// stays off (also after a reboot). Otherwise a panel that stopped by itself is started again,
    /// e.g. when Windows didn't (Fast Startup, waking up without network). Only for an automatic
    /// service, so the install scripts (which set it to manual while they work) aren't disturbed.
    /// </summary>
    public static void Enforce()
    {
        var state = Current();
        if (WantedOff)
        {
            if (state is State.Running or State.Starting) Stop();
            return;
        }
        if (state != State.Stopped || DateTime.UtcNow - _lastRevive < TimeSpan.FromMinutes(1) || !IsAutomatic()) return;
        _lastRevive = DateTime.UtcNow;
        CompanionLog.Write("The panel was not running (and not turned off in the app): starting it.");
        if (Start() is { } error) CompanionLog.Write($"Starting the panel failed: {error}");
    }

    private static bool IsAutomatic()
    {
        try
        {
            using var sc = new ServiceController(ServiceName);
            return sc.StartType == ServiceStartMode.Automatic;
        }
        catch (InvalidOperationException) { return false; }
    }

    private static string? Start() => Control(sc =>
    {
        if (sc.Status is ServiceControllerStatus.Running or ServiceControllerStatus.StartPending) return;
        sc.Start();
        sc.WaitForStatus(ServiceControllerStatus.Running, Wait);
    });

    private static string? Stop() => Control(sc =>
    {
        if (sc.Status is ServiceControllerStatus.Stopped or ServiceControllerStatus.StopPending) return;
        sc.Stop();
        sc.WaitForStatus(ServiceControllerStatus.Stopped, Wait);
    });

    private static string? Control(Action<ServiceController> action)
    {
        try
        {
            using var sc = new ServiceController(ServiceName);
            action(sc);
            return null;
        }
        catch (InvalidOperationException ex) when (ex.InnerException is Win32Exception { NativeErrorCode: 5 })
        {
            return "Windows didn't allow it. Run scripts\\install.ps1 once more (as administrator) to allow turning the panel on and off from here.";
        }
        catch (InvalidOperationException ex)
        {
            CompanionLog.Write("Panel control", ex);
            return ex.InnerException?.Message ?? ex.Message;
        }
        catch (System.ServiceProcess.TimeoutException)
        {
            return "The panel didn't respond in time; check again in a moment.";
        }
    }
}
