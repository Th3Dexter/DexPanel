using System.Diagnostics;
using System.ComponentModel;
using DexPanel.Contracts;

namespace DexPanel.Companion;

/// <summary>
/// Stream Deck: keeps %LOCALAPPDATA%\DexPanel\deck.json loaded (creates it with defaults the first time,
/// reloads it when saved), publishes the buttons, and runs a button when the phone presses it.
/// The phone sends only a button id, so it can do nothing that isn't written in this file.
/// </summary>
internal sealed class DeckSource : IDisposable
{
    /// <summary>Pictures are sent at this size (px, square) at most: plenty for a phone button.</summary>
    private const int PictureSize = 128;

    private readonly FileSystemWatcher? _watcher;
    private volatile bool _dirty = true;
    private IReadOnlyList<DeckFile.Button> _buttons = [];
    private readonly Dictionary<string, string> _iconSource = new(StringComparer.Ordinal); // button id → icon file
    private readonly Dictionary<string, string> _iconsSent = new(StringComparer.Ordinal); // id → picture key
    private readonly Dictionary<string, DateTime> _iconsTried = new(StringComparer.Ordinal); // id → last attempt
    private static readonly TimeSpan IconRetry = TimeSpan.FromSeconds(30);
    private static string CacheFolder { get; } = Path.Combine(CompanionLog.Folder, "icons");

    public static string FilePath { get; } = Path.Combine(CompanionLog.Folder, "deck.json");

    public DeckSource()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            if (!File.Exists(FilePath)) File.WriteAllText(FilePath, DeckFile.Default);
            _watcher = new FileSystemWatcher(Path.GetDirectoryName(FilePath)!, Path.GetFileName(FilePath))
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                EnableRaisingEvents = true,
            };
            _watcher.Changed += (_, _) => _dirty = true;
            _watcher.Created += (_, _) => _dirty = true;
            _watcher.Renamed += (_, _) => _dirty = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            CompanionLog.Write("Deck file", ex);
        }
    }

    /// <summary>Forget which pictures were sent (new agent connection).</summary>
    public void ResetIcons()
    {
        _iconsSent.Clear();
        _iconsTried.Clear();
    }

    public sealed record Snapshot(DeckMessage Message, IReadOnlyList<PipeImage> NewImages);

    /// <param name="micMuted">Current microphone state, for "micMute" buttons.</param>
    public Snapshot Read(bool? micMuted)
    {
        if (_dirty) Reload();

        var images = new List<PipeImage>();
        var list = new List<DeckButton>(_buttons.Count);
        foreach (var b in _buttons)
        {
            if (WantsPicture(b) && !_iconsSent.ContainsKey(b.Id) && DueForAttempt(b.Id) && FindPicture(b) is { } img)
            {
                images.Add(img);
                _iconsSent[b.Id] = Hash(img.Base64);
            }
            var hasImage = _iconsSent.TryGetValue(b.Id, out var key);
            var builtin = !hasImage ? (DeckFile.IsFileIcon(b.Icon) || b.Icon is null ? DeckFile.FallbackIcon(b) : b.Icon) : null;
            list.Add(new DeckButton(b.Id, b.Label, builtin, hasImage, b.Color, b.Action.Type == "micMute" ? micMuted : null, key));
        }
        return new Snapshot(new DeckMessage(Protocol.SchemaVersion, MediaProtocol.Deck, list), images);
    }

    /// <summary>Runs a button. Returns true for micMute (the caller toggles the microphone).</summary>
    public bool Press(string id)
    {
        var b = _buttons.FirstOrDefault(x => x.Id == id);
        if (b is null) return false;
        try
        {
            switch (b.Action.Type)
            {
                case "open":
                    var psi = new ProcessStartInfo(Environment.ExpandEnvironmentVariables(b.Action.Target!)) { UseShellExecute = true };
                    if (!string.IsNullOrWhiteSpace(b.Action.Args)) psi.Arguments = Environment.ExpandEnvironmentVariables(b.Action.Args);
                    using (Process.Start(psi)) { }
                    break;
                case "keys":
                    if (KeyChord.Parse(b.Action.Keys) is { } keys && !NativeMethods.SendChord(keys))
                        CompanionLog.Write($"Button '{id}': Windows refused the key press (an admin window may be in front)");
                    break;
                case "media":
                    var key = b.Action.Key switch
                    {
                        "next" => "MediaNext", "previous" => "MediaPrevious", "volumeUp" => "VolumeUp",
                        "volumeDown" => "VolumeDown", "mute" => "VolumeMute", _ => "MediaPlayPause",
                    };
                    NativeMethods.SendChord(KeyChord.Parse(key)!);
                    break;
                case "micMute":
                    return true;
                case "display":
                    if (NativeMethods.SetDisplayTopology(b.Action.Key!) is { } error)
                        CompanionLog.Write($"Button '{id}': Windows did not switch the displays (error {error}; is a second screen connected?)");
                    break;
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            CompanionLog.Write($"Button '{id}'", ex);
        }
        return false;
    }

    private static bool WantsPicture(DeckFile.Button b) =>
        DeckFile.IsFileIcon(b.Icon) || (b.Icon is null && b.Action.Type == "open");

    private bool DueForAttempt(string id)
    {
        var now = DateTime.UtcNow;
        if (_iconsTried.TryGetValue(id, out var last) && now - last < IconRetry) return false;
        _iconsTried[id] = now;
        return true;
    }

    /// <summary>
    /// The button's picture, from (1) the icon file in deck.json, (2) the program the button opens,
    /// (3) the running program of the same name (Store apps such as Spotify live in a protected
    /// folder, but their running process tells where), (4) the copy saved the last time it worked.
    /// A found picture is saved, so it also shows when the app isn't running next time.
    /// </summary>
    private PipeImage? FindPicture(DeckFile.Button b)
    {
        var id = "deck-" + b.Id;
        var cache = Path.Combine(CacheFolder, $"{b.Id}-{Hash(b.Icon + "|" + b.Action.Target)}.png");

        var candidates = new List<string>();
        if (_iconSource.TryGetValue(b.Id, out var file)) candidates.Add(file);
        if (b.Action.Type == "open" && b.Action.Target is { } target)
        {
            var t = Environment.ExpandEnvironmentVariables(target);
            if (t.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && Path.IsPathRooted(t)) candidates.Add(t);
        }
        foreach (var name in new[] { b.Id, b.Label.Replace(" ", "", StringComparison.Ordinal) }.Distinct(StringComparer.OrdinalIgnoreCase))
            if (RunningExe(name) is { } exe) candidates.Add(exe);

        foreach (var path in candidates)
        {
            if (LoadPicture(id, path) is not { } img) continue;
            try
            {
                Directory.CreateDirectory(CacheFolder);
                File.WriteAllBytes(cache, Convert.FromBase64String(img.Base64));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return img;
        }
        return File.Exists(cache) ? LoadPicture(id, cache) : null;
    }

    private static string? RunningExe(string processName)
    {
        if (processName.Length == 0) return null;
        Process[] processes;
        try { processes = Process.GetProcessesByName(processName); }
        catch (InvalidOperationException) { return null; }
        try
        {
            foreach (var p in processes)
                if (NativeMethods.ProcessImagePath((uint)p.Id) is { } path) return path;
            return null;
        }
        finally
        {
            foreach (var p in processes) p.Dispose();
        }
    }

    private static string Hash(string s) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(s)).AsSpan(0, 4));

    private void Reload()
    {
        _dirty = false;
        string text;
        try { text = File.ReadAllText(FilePath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _dirty = true; // probably still being written; try again next second
            return;
        }

        var parsed = DeckFile.Parse(text);
        foreach (var problem in parsed.Problems) CompanionLog.Write("deck.json: " + problem);
        _buttons = parsed.Buttons;

        _iconSource.Clear();
        foreach (var b in _buttons)
            if (DeckFile.IsFileIcon(b.Icon)) _iconSource[b.Id] = Environment.ExpandEnvironmentVariables(b.Icon!);
        ResetIcons(); // pictures may have changed
    }

    private static readonly string[] PictureExtensions = [".png", ".jpg", ".jpeg", ".bmp", ".gif"];

    /// <summary>
    /// A picture file (any size: scaled down to fit <see cref="PictureSize"/>, transparency kept),
    /// an .ico, or the icon of a program.
    /// </summary>
    internal static PipeImage? LoadPicture(string id, string path)
    {
        if (!File.Exists(path)) return null; // e.g. the app isn't installed: built-in icon instead
        var ext = Path.GetExtension(path).ToLowerInvariant();
        try
        {
            if (PictureExtensions.Contains(ext))
            {
                using var source = System.Drawing.Image.FromFile(path);
                return ToPng(id, source);
            }
            if (ext == ".ico")
            {
                using var icon = new System.Drawing.Icon(path, PictureSize, PictureSize);
                using var bitmap = icon.ToBitmap();
                return ToPng(id, bitmap);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or OutOfMemoryException or System.Runtime.InteropServices.ExternalException)
        {
            CompanionLog.Write($"Button picture {path}", ex); // not a picture Windows can read
            return null;
        }
        return AudioSource.ExtractIcon(id, path);
    }

    private static PipeImage ToPng(string id, System.Drawing.Image source)
    {
        var scale = Math.Min(1.0, (double)PictureSize / Math.Max(source.Width, source.Height));
        var w = Math.Max(1, (int)Math.Round(source.Width * scale));
        var h = Math.Max(1, (int)Math.Round(source.Height * scale));
        using var bitmap = new System.Drawing.Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = System.Drawing.Graphics.FromImage(bitmap))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            g.Clear(System.Drawing.Color.Transparent);
            g.DrawImage(source, 0, 0, w, h);
        }
        using var ms = new MemoryStream();
        bitmap.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
        return new PipeImage("icon", id, "image/png", Convert.ToBase64String(ms.ToArray()));
    }

    public void Dispose() => _watcher?.Dispose();
}
