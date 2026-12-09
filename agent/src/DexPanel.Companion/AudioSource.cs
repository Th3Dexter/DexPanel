using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using DexPanel.Contracts;
using NAudio.CoreAudioApi;

namespace DexPanel.Companion;

/// <summary>
/// Default output device and its per-application audio sessions (Core Audio): volume, mute,
/// whether the app is playing, and live peak levels. Several sessions of one app (e.g. browser
/// tabs) are combined into one entry. Not thread-safe: the caller serialises access.
/// </summary>
internal sealed class AudioSource : IDisposable
{
    private const int MaxApps = 24;

    private readonly MMDeviceEnumerator _enumerator = new();
    private MMDevice? _device;
    private string? _deviceId;
    private readonly List<(string AppId, AudioSessionControl Session)> _sessions = [];
    private readonly Dictionary<uint, ProcessInfo> _processes = [];
    private readonly HashSet<string> _iconsTried = new(StringComparer.Ordinal);
    private readonly HashSet<string> _iconsSent = new(StringComparer.Ordinal);

    private sealed record ProcessInfo(string AppId, string Name, string? Path);

    public sealed record Snapshot(AudioMessage Message, IReadOnlyList<PipeImage> NewIcons);

    /// <summary>Forget which icons were sent (new agent connection).</summary>
    public void ResetIcons()
    {
        _iconsTried.Clear();
        _iconsSent.Clear();
    }

    public Snapshot Read()
    {
        var device = EnsureDevice();
        if (device is null)
            return new Snapshot(new AudioMessage(Protocol.SchemaVersion, MediaProtocol.Audio, null, []), []);

        RefreshSessions(device);

        var apps = new Dictionary<string, (string Name, float Volume, bool AllMuted, bool Active, string? Path)>(StringComparer.Ordinal);
        foreach (var (appId, s) in _sessions)
        {
            float volume;
            bool muted, active;
            try
            {
                volume = s.SimpleAudioVolume.Volume;
                muted = s.SimpleAudioVolume.Mute;
                active = s.State == NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateActive;
            }
            catch (COMException) { continue; }

            var info = Describe(s);
            if (apps.TryGetValue(appId, out var a))
                apps[appId] = (a.Name, Math.Max(a.Volume, volume), a.AllMuted && muted, a.Active || active, a.Path ?? info.Path);
            else
                apps[appId] = (info.Name, volume, muted, active, info.Path);
        }

        var list = apps
            .OrderByDescending(kv => kv.Value.Active)
            .ThenBy(kv => kv.Value.Name, StringComparer.OrdinalIgnoreCase)
            .Take(MaxApps)
            .ToList();

        var icons = new List<PipeImage>();
        foreach (var (id, a) in list)
        {
            if (a.Path is null || !_iconsTried.Add(id)) continue; // try once per connection
            if (ExtractIcon(id, a.Path) is { } icon)
            {
                icons.Add(icon);
                _iconsSent.Add(id);
            }
        }

        AudioMaster? master = null;
        try
        {
            var ev = device.AudioEndpointVolume;
            master = new AudioMaster(device.FriendlyName, (int)MathF.Round(ev.MasterVolumeLevelScalar * 100), ev.Mute);
        }
        catch (COMException) { }

        var message = new AudioMessage(
            Protocol.SchemaVersion, MediaProtocol.Audio, master,
            list.Select(kv => new AudioApp(kv.Key, kv.Value.Name, (int)MathF.Round(kv.Value.Volume * 100), kv.Value.AllMuted, kv.Value.Active, _iconsSent.Contains(kv.Key)))
                .ToArray());
        return new Snapshot(message, icons);
    }

    /// <summary>Peak levels since the last call, 0–1 (Core Audio's meters).</summary>
    public LevelsMessage ReadLevels()
    {
        var apps = new Dictionary<string, float>(StringComparer.Ordinal);
        float master = 0;
        if (_device is not null)
        {
            try { master = _device.AudioMeterInformation.MasterPeakValue; }
            catch (COMException) { }
        }
        foreach (var (appId, s) in _sessions)
        {
            float peak;
            try { peak = s.AudioMeterInformation.MasterPeakValue; }
            catch (COMException) { continue; }
            apps[appId] = Math.Max(apps.GetValueOrDefault(appId), peak);
        }
        return new LevelsMessage(Protocol.SchemaVersion, MediaProtocol.Levels, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), master, apps);
    }

    /// <summary>
    /// Microphones muted? True only when every active microphone is muted; null when there is
    /// none. All of them count, not just the default one: Windows has separate defaults for calls
    /// and for everything else, and an app (Discord, a game) may use yet another input. A mute
    /// button that leaves one of them open would not be a mute button.
    /// </summary>
    public bool? MicMuted()
    {
        try
        {
            var any = false;
            foreach (var mic in _enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
            {
                using (mic)
                {
                    any = true;
                    if (!mic.AudioEndpointVolume.Mute) return false;
                }
            }
            return any ? true : null;
        }
        catch (COMException) { return null; }
    }

    /// <summary>Mutes every active microphone, or unmutes them all when all are muted; returns the new state.</summary>
    public bool? ToggleMic()
    {
        try
        {
            var mute = MicMuted() != true;
            var names = new List<string>();
            foreach (var mic in _enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
            {
                using (mic)
                {
                    try
                    {
                        mic.AudioEndpointVolume.Mute = mute;
                        names.Add(mic.FriendlyName);
                    }
                    catch (COMException ex) { CompanionLog.Write($"Microphone '{mic.FriendlyName}'", ex); }
                }
            }
            CompanionLog.Write(names.Count == 0
                ? "Microphone button: no microphone found."
                : $"Microphone button: {(mute ? "muted" : "unmuted")} {string.Join(", ", names)}.");
            return names.Count == 0 ? null : mute;
        }
        catch (COMException ex)
        {
            CompanionLog.Write("Microphone button", ex);
            return null;
        }
    }

    public void Execute(PipeCommand c)
    {
        if (c.Action != MediaProtocol.Actions.Volume || c.Target is null) return;
        try
        {
            if (c.Target == MediaProtocol.MasterTarget)
            {
                if (_device is null) return;
                var ev = _device.AudioEndpointVolume;
                if (c.Volume is { } v) ev.MasterVolumeLevelScalar = Math.Clamp(v, 0, 100) / 100f;
                if (c.Muted is { } m) ev.Mute = m;
                return;
            }
            foreach (var (appId, s) in _sessions)
            {
                if (appId != c.Target) continue;
                if (c.Volume is { } v) s.SimpleAudioVolume.Volume = Math.Clamp(v, 0, 100) / 100f;
                if (c.Muted is { } m) s.SimpleAudioVolume.Mute = m;
            }
        }
        catch (COMException) { /* session went away */ }
    }

    private MMDevice? EnsureDevice()
    {
        MMDevice current;
        try { current = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia); }
        catch (COMException) { return null; } // no output device

        if (current.ID == _deviceId)
        {
            current.Dispose();
            return _device;
        }

        DisposeSessions();
        _device?.Dispose();
        _device = current;
        _deviceId = current.ID;
        return _device;
    }

    private void RefreshSessions(MMDevice device)
    {
        DisposeSessions();
        var manager = device.AudioSessionManager;
        manager.RefreshSessions();
        var sessions = manager.Sessions;
        for (var i = 0; i < sessions.Count; i++)
        {
            var s = sessions[i];
            try
            {
                if (s.State == NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateExpired) { s.Dispose(); continue; }
                _sessions.Add((Describe(s).AppId, s));
            }
            catch (COMException) { s.Dispose(); }
        }
    }

    private ProcessInfo Describe(AudioSessionControl s)
    {
        if (s.IsSystemSoundsSession) return new ProcessInfo("system", "System sounds", null);
        var pid = s.GetProcessID;
        if (_processes.TryGetValue(pid, out var cached)) return cached;

        ProcessInfo info;
        try
        {
            using var p = Process.GetProcessById((int)pid);
            // Works for any process we can see, including elevated ones (MainModule does not).
            var path = NativeMethods.ProcessImagePath(pid);
            string? description = null;
            try
            {
                if (path is not null) description = FileVersionInfo.GetVersionInfo(path).FileDescription;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }

            var name = !string.IsNullOrWhiteSpace(description) ? description.Trim()
                : !string.IsNullOrWhiteSpace(s.DisplayName) && !s.DisplayName.StartsWith('@') ? s.DisplayName.Trim()
                : Capitalize(p.ProcessName);
            info = new ProcessInfo(ToAppId(p.ProcessName), name.Length > 60 ? name[..60] : name, path);
        }
        catch (ArgumentException)
        {
            info = new ProcessInfo($"pid-{pid}", "Unknown app", null); // already exited
        }

        if (_processes.Count > 512) _processes.Clear();
        _processes[pid] = info;
        return info;
    }

    /// <summary>Process name → id the protocol accepts: [a-z0-9._-], 1–64 characters.</summary>
    internal static string ToAppId(string name)
    {
        var chars = name.ToLowerInvariant().Select(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '.' or '_' or '-' ? c : '-').ToArray();
        var id = new string(chars).Trim('-');
        if (id.Length > 64) id = id[..64];
        if (id.Length == 0 || id == MediaProtocol.MasterTarget) id = "app-" + id;
        return id;
    }

    private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    internal static PipeImage? ExtractIcon(string appId, string exePath)
    {
        try
        {
            using var icon = Icon.ExtractIcon(exePath, 0, 64) ?? Icon.ExtractAssociatedIcon(exePath);
            if (icon is null) return null;
            using var bitmap = icon.ToBitmap();
            using var ms = new MemoryStream();
            bitmap.Save(ms, ImageFormat.Png);
            return new PipeImage("icon", appId, "image/png", Convert.ToBase64String(ms.ToArray()));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or ExternalException)
        {
            CompanionLog.Write($"Icon for {appId} ({exePath})", ex);
            return null;
        }
    }

    private void DisposeSessions()
    {
        foreach (var (_, s) in _sessions) s.Dispose();
        _sessions.Clear();
    }

    public void Dispose()
    {
        DisposeSessions();
        _device?.Dispose();
        _enumerator.Dispose();
    }
}
