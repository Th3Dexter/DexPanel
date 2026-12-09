using DexPanel.Contracts;
using DexPanel.Monitoring.Inventory;

namespace DexPanel.Agent.Hardware;

/// <summary>
/// Tests the games that are played: while a full-screen app is in front (reported by the DexPanel
/// app) and its test isn't finished, every telemetry sample and the frames it presented are booked
/// to it. After 20 minutes of play the result is frozen and nothing more is measured for that game.
/// Kept on disk; saved at most once a minute, when a test finishes and when the game leaves the front.
/// Off until the owner turns it on (<see cref="Enabled"/>, remembered by a marker file).
/// </summary>
public sealed class GameTracker(string? path, IFrameSource frames, string? switchPath = null) : IDisposable
{
    private static readonly TimeSpan SaveEvery = TimeSpan.FromMinutes(1);
    private const double MaxGapSeconds = 3; // a longer gap (sleep, no samples) is not play time

    private readonly Lock _gate = new();
    private GameTests? _tests;
    private ForegroundApp? _foreground;
    private volatile bool _measuring;
    private long _lastSampleMs, _lastSaveMs;
    private bool _dirty;

    /// <summary>A game is being tested: sample even with no phone connected.</summary>
    public bool Active => _measuring;

    private bool? _enabled;

    /// <summary>Game testing is on. Off by default: nothing is measured until the owner starts it.</summary>
    public bool Enabled
    {
        get
        {
            lock (_gate) return _enabled ??= switchPath is not null && File.Exists(switchPath);
        }
    }

    public void SetEnabled(bool on)
    {
        lock (_gate)
        {
            _enabled = on;
            _lastSampleMs = 0;
            if (switchPath is not null)
            {
                try
                {
                    if (on)
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(switchPath)!);
                        File.WriteAllText(switchPath, "Game testing is on. Delete this file to turn it off.\n");
                    }
                    else File.Delete(switchPath);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            Update();
        }
        if (!on && _dirty) Save();
    }

    public void SetForeground(ForegroundApp? app)
    {
        if (app is not null)
            app = GameTests.IsValidId(app.Id) && !NonGames.Contains(app.Id) && GameTests.CleanName(app.Name) is { } name ? app with { Name = name } : null;
        bool save;
        lock (_gate)
        {
            save = _dirty && _foreground is not null && _foreground.Id != app?.Id;
            _foreground = app;
            _lastSampleMs = 0;
            Update();
        }
        if (save) Save();
    }

    /// <summary>Called with every telemetry frame.</summary>
    public void Observe(TelemetryMessage frame, long nowMs)
    {
        bool save;
        lock (_gate)
        {
            if (!_measuring || _foreground is not { } app) return;
            var presented = frames.Drain();
            var seconds = _lastSampleMs == 0 ? 0 : (nowMs - _lastSampleMs) / 1000.0;
            _lastSampleMs = nowMs;
            if (seconds is <= 0 or > MaxGapSeconds) return;

            var sample = new GameSample(frame.Gpu?.LoadPct, frame.Cpu?.LoadPct, [.. frame.Cpu?.Cores.Select(c => c.LoadPct) ?? []],
                frame.Ram?.LoadPct, frame.Gpu?.TempC, frame.Cpu?.TempC);
            var finished = Load().Add(app.Id, app.Name, app.RefreshHz, sample, seconds, presented, DateTimeOffset.UtcNow);
            _dirty = true;
            if (finished) Update();
            save = finished || nowMs - _lastSaveMs >= SaveEvery.TotalMilliseconds;
        }
        if (save) Save();
    }

    public IReadOnlyList<HwGame> Games()
    {
        lock (_gate) return Load().Results();
    }

    /// <summary>"Test again": drops the result; the game is tested the next time it is played (or now, if it's in front).</summary>
    public void Reset(string id)
    {
        lock (_gate)
        {
            if (!Load().Remove(id)) return;
            _dirty = true;
            _lastSampleMs = 0;
            Update();
        }
        Save();
    }

    /// <summary>Measures only a game whose test is still open; counts frames only then.</summary>
    private void Update()
    {
        var app = _foreground;
        _enabled ??= switchPath is not null && File.Exists(switchPath);
        _measuring = _enabled == true && app is not null && Load().NeedsMeasuring(app.Id);
        frames.Track(_measuring ? app!.Pid : null);
    }

    private GameTests Load()
    {
        if (_tests is not null) return _tests;
        try
        {
            _tests = path is not null && File.Exists(path) ? GameTests.Parse(File.ReadAllText(path)) : new GameTests();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _tests = new GameTests();
        }
        return _tests;
    }

    private void Save()
    {
        string text;
        lock (_gate)
        {
            text = Load().Serialize();
            _dirty = false;
            _lastSaveMs = Environment.TickCount64;
        }
        if (path is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public void Dispose()
    {
        if (_dirty) Save();
        frames.Dispose();
    }
}
