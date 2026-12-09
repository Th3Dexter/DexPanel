using System.Runtime.Versioning;
using System.Security.Principal;
using DexPanel.Contracts;

namespace DexPanel.Monitoring.Hardware;

public static class SensorEnvironmentProbe
{
    public static SensorEnvironment Detect()
    {
        if (!OperatingSystem.IsWindows()) return new SensorEnvironment(false, false, false, null);
        var (installed, version) = PawnIoStatus();
        return new SensorEnvironment(true, IsElevated(), installed, version);
    }

    [SupportedOSPlatform("windows")]
    private static bool IsElevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    [SupportedOSPlatform("windows")]
    private static (bool Installed, string? Version) PawnIoStatus()
    {
        try
        {
            return (LibreHardwareMonitor.PawnIo.PawnIo.IsInstalled, LibreHardwareMonitor.PawnIo.PawnIo.Version?.ToString());
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return (false, null);
        }
    }
}
