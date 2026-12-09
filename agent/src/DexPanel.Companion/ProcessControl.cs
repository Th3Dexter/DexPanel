using System.ComponentModel;
using System.Diagnostics;
using DexPanel.Contracts;

namespace DexPanel.Companion;

/// <summary>
/// Ending apps from the phone, and spotting apps that don't respond. This runs as the signed-in
/// user, without administrator rights, so it can only end that user's own programs; Windows
/// itself refuses the rest. Windows' own processes are never touched, and the whole feature can be
/// turned off in the DexPanel app.
/// </summary>
internal static class ProcessControl
{
    private static readonly string OffFlag = Path.Combine(CompanionLog.Folder, "no-end-process");

    /// <summary>Allowed unless turned off in the DexPanel app (Panel page).</summary>
    public static bool AllowEnd
    {
        get => !File.Exists(OffFlag);
        set
        {
            try
            {
                if (value) File.Delete(OffFlag);
                else
                {
                    Directory.CreateDirectory(CompanionLog.Folder);
                    File.WriteAllText(OffFlag, "Ending apps from the phone is turned off in the DexPanel app.");
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { CompanionLog.Write("End-process setting", ex); }
        }
    }


    /// <summary>Ends every process of that name in this user's session.</summary>
    public static EndProcessResultMessage End(string name)
    {
        EndProcessResultMessage Result(int ended, string? error) =>
            new(Protocol.SchemaVersion, MediaProtocol.EndProcessResult, name, ended, error);

        if (!AllowEnd) return Result(0, "Ending apps from the phone is turned off in the DexPanel app.");
        if (ProcessRules.IsProtected(name)) return Result(0, $"{name} is part of Windows or DexPanel and can't be ended from the phone.");

        var session = Process.GetCurrentProcess().SessionId;
        var me = Environment.ProcessId;
        int ended = 0, denied = 0, found = 0;
        foreach (var p in Process.GetProcessesByName(name))
        {
            using (p)
            {
                try
                {
                    if (p.Id == me || p.SessionId != session) continue;
                    found++;
                    p.Kill();
                    ended++;
                }
                catch (Win32Exception) { denied++; }
                catch (InvalidOperationException) { ended++; } // already gone
                catch (NotSupportedException) { denied++; }
            }
        }
        CompanionLog.Write($"Phone asked to end {name}: {ended} ended, {denied} refused, {found} found.");
        if (found == 0) return Result(0, $"{name} isn't running in your session (it may belong to Windows or another user).");
        return Result(ended, denied > 0 ? $"{denied} of {found} couldn't be ended (they run as administrator)." : null);
    }

    private static readonly Dictionary<string, long> HungSince = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Apps with a window that doesn't respond, longest first.</summary>
    public static HungMessage Hung()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var apps = new List<HungApp>();
        foreach (var (pid, title) in NativeMethods.HungWindows())
        {
            string? name = null;
            try
            {
                using var p = Process.GetProcessById((int)pid);
                name = p.ProcessName;
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            if (name is null || apps.Any(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase))) continue;
            if (!HungSince.TryGetValue(name, out var since)) HungSince[name] = since = now;
            apps.Add(new HungApp(name, title.Replace(" (Not Responding)", "", StringComparison.OrdinalIgnoreCase).Trim(), since));
        }
        foreach (var gone in HungSince.Keys.Where(k => !apps.Any(a => string.Equals(a.Name, k, StringComparison.OrdinalIgnoreCase))).ToList())
            HungSince.Remove(gone);
        return new HungMessage(Protocol.SchemaVersion, MediaProtocol.Hung, [.. apps.OrderBy(a => a.Since)]);
    }
}
