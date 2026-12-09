using System.Runtime.Versioning;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;

namespace DexPanel.Agent.Hardware;

/// <summary>Frame times of one process, for a game's FPS.</summary>
public interface IFrameSource : IDisposable
{
    /// <summary>Count the frames of this process (null: stop counting).</summary>
    void Track(int? pid);

    /// <summary>Frame times (ms) since the last call.</summary>
    IReadOnlyList<double> Drain();
}

public sealed class NoFrames : IFrameSource
{
    public void Track(int? pid) { }
    public IReadOnlyList<double> Drain() => [];
    public void Dispose() { }
}

/// <summary>
/// Counts a game's frames the way PresentMon does, without touching the game: Windows' graphics
/// runtime reports every Present call (DXGI: Direct3D 10–12; D3D9) as an ETW event, and the time
/// between two of them is a frame. Needs administrator rights (the agent runs as SYSTEM). Vulkan and
/// OpenGL games that don't present through DXGI give no frames. The trace runs only while a game
/// is being tested, filtered to its process.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class FrameCounter(Action<string> onError, string sessionName = "DexPanel-FrameCounter") : IFrameSource
{
    private static readonly Guid Dxgi = new("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");
    private static readonly Guid D3D9 = new("783ACA0A-790E-4D7F-8451-AA850511C6B9");
    private const int DxgiPresentStart = 42;
    private const int DxgiPresentMultiplaneOverlayStart = 55;
    private const int D3D9PresentStart = 1;
    private const int MaxPending = 20_000; // ~ a minute at 300 FPS if nobody drains

    private readonly Lock _gate = new();        // session start/stop
    private readonly Lock _framesGate = new();  // frames (taken on the trace thread; never with _gate inside)
    private TraceEventSession? _session;
    private int _pid;                           // 0: none
    private double _last = -1;
    private List<double> _frames = [];
    private bool _failedOnce;

    public void Track(int? pid)
    {
        var target = pid is > 0 ? pid.Value : 0;
        TraceEventSession? old;
        lock (_gate)
        {
            if (target == Volatile.Read(ref _pid)) return;
            old = _session;
            _session = null;
            Volatile.Write(ref _pid, target);
            lock (_framesGate)
            {
                _last = -1;
                _frames = [];
            }
            if (target > 0) Start(target);
        }
        Stop(old); // outside the lock: the trace thread may be delivering a last event
    }

    public IReadOnlyList<double> Drain()
    {
        lock (_framesGate)
        {
            var frames = _frames;
            _frames = [];
            return frames;
        }
    }

    private void Start(int pid)
    {
        TraceEventSession? session = null;
        try
        {
            session = new TraceEventSession(sessionName) { StopOnDispose = true }; // replaces a stale one
            var filter = new TraceEventProviderOptions { ProcessIDFilter = [pid] };
            session.EnableProvider(Dxgi, TraceEventLevel.Informational, ulong.MaxValue, filter);
            session.EnableProvider(D3D9, TraceEventLevel.Informational, ulong.MaxValue, filter);
            session.Source.AllEvents += OnEvent;
            _session = session;
            new Thread(() =>
            {
                try { session.Source.Process(); }
                catch (Exception ex) when (ex is not OutOfMemoryException) { Report($"frame counting stopped: {ex.Message}"); }
            })
            { IsBackground = true, Name = "DexPanel frame counter" }.Start();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception or System.Runtime.InteropServices.COMException)
        {
            Report($"can't count frames: {ex.Message}");
            session?.Dispose();
            _session = null;
        }
    }

    private static void Stop(TraceEventSession? session)
    {
        try { session?.Dispose(); } // ends Process() on its thread
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException) { }
    }

    private void OnEvent(TraceEvent e)
    {
        var id = (int)e.ID;
        var present = e.ProviderGuid == Dxgi ? id is DxgiPresentStart or DxgiPresentMultiplaneOverlayStart
            : e.ProviderGuid == D3D9 && id == D3D9PresentStart;
        if (!present) return;
        if (e.ProcessID != Volatile.Read(ref _pid)) return;
        lock (_framesGate)
        {
            var t = e.TimeStampRelativeMSec;
            if (_last >= 0 && t > _last && _frames.Count < MaxPending) _frames.Add(t - _last);
            _last = t;
        }
    }

    private void Report(string message)
    {
        if (_failedOnce) return;
        _failedOnce = true;
        onError(message);
    }

    public void Dispose() => Track(null);

    /// <summary>For <c>--fps</c>: counts a process's frames for a few seconds and prints the rate.</summary>
    public static int Measure(int pid, int seconds, TextWriter output)
    {
        string? error = null;
        using var counter = new FrameCounter(m => error = m, "DexPanel-FrameCounter-Check"); // never the service's session
        counter.Track(pid);
        for (var s = 0; s < seconds; s++)
        {
            Thread.Sleep(1000);
            var frames = counter.Drain();
            var ms = frames.Sum();
            output.WriteLine(error ?? (frames.Count == 0
                ? "no frames (not a DirectX game, minimized, or not this process)"
                : $"{1000 * frames.Count / ms,6:0.0} FPS   ({frames.Count} frames, slowest {frames.Max():0.0} ms)"));
        }
        return error is null ? 0 : 1;
    }
}
