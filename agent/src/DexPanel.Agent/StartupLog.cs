using System.Diagnostics;

namespace DexPanel.Agent;

/// <summary>
/// Errors before the host (and its logging) exists. A Windows Service has no console, so these
/// also go to the Event Log (Application, source "DexPanel"), otherwise a failed start would be
/// invisible.
/// </summary>
internal static class StartupLog
{
    public static void Fatal(string message)
    {
        Console.Error.WriteLine(message);
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            var source = EventLog.SourceExists("DexPanel") ? "DexPanel" : "Application";
            EventLog.WriteEntry(source, message, EventLogEntryType.Error, 1000);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // No access to the Event Log: the console message is all we can do.
        }
    }
}
