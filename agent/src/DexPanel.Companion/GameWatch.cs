using System.Collections.Frozen;
using System.Diagnostics;
using DexPanel.Contracts;

namespace DexPanel.Companion;

/// <summary>
/// Which app fills the screen right now, if it could be a game. The agent decides what counts as
/// play (only while the graphics card is busy); this only filters out what is certainly not a game.
/// </summary>
internal static class GameWatch
{
    private static readonly FrozenSet<string> GenericNames = new[]
    {
        "", "game", "unrealgame", "unreal engine", "unity", "launcher", "client", "application", "main", "app",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public static ForegroundApp? Current()
    {
        if (NativeMethods.FullScreenForeground() is not { } fg) return null;
        var path = NativeMethods.ProcessImagePath(fg.Pid);
        if (path is null) return null;
        var id = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        if (NonGames.Contains(id)) return null;
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (path.StartsWith(windows, StringComparison.OrdinalIgnoreCase)) return null;
        return new ForegroundApp(id, DisplayName(path, fg.Title, id), (int)fg.Pid, fg.RefreshHz);
    }

    /// <summary>The game's own name: its file description, else the window title, else the file name.</summary>
    private static string DisplayName(string path, string title, string id)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            foreach (var candidate in new[] { info.FileDescription, info.ProductName })
            {
                var c = candidate?.Trim();
                if (c is { Length: > 0 and <= 60 } && !GenericNames.Contains(c) && !c.Equals(id, StringComparison.OrdinalIgnoreCase)) return c;
            }
        }
        catch (FileNotFoundException) { }
        var t = title.Trim();
        return t.Length is > 0 and <= 60 ? t : id;
    }
}
