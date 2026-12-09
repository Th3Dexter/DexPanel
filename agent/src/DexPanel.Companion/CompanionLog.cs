namespace DexPanel.Companion;

/// <summary>
/// Tiny append-only log in %LOCALAPPDATA%\DexPanel\companion.log (problems only, a few lines a day
/// at most). Kept under 256 KB; never throws.
/// </summary>
internal static class CompanionLog
{
    private const long MaxBytes = 256 * 1024;
    private static readonly Lock Gate = new();
    private static string? _lastMessage;

    public static string Folder { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DexPanel");
    public static string FilePath { get; } = Path.Combine(Folder, "companion.log");

    public static void Write(string message)
    {
        lock (Gate)
        {
            if (message == _lastMessage) return; // the same problem every 3 s is one line, not thousands
            _lastMessage = message;
            try
            {
                Directory.CreateDirectory(Folder);
                if (File.Exists(FilePath) && new FileInfo(FilePath).Length > MaxBytes) File.Delete(FilePath);
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public static void Write(string context, Exception ex) => Write($"{context}: {ex.GetType().Name}: {ex.Message}");
}
