using System.Collections.Frozen;
using DexPanel.Contracts;

namespace DexPanel.Agent.Telemetry;

/// <summary>
/// Shared, read-mostly telemetry facts: sensor environment, per-metric availability and the most
/// recent serialized frame (sent to a client right after "hello" so it never starts empty).
/// </summary>
public sealed class TelemetryState
{
    private static readonly TimeSpan MaxFrameAge = TimeSpan.FromSeconds(5);

    private volatile Snapshot _snapshot = new(
        new SensorEnvironment(OperatingSystem.IsWindows(), false, false, null),
        FrozenDictionary<string, string>.Empty);

    private volatile Frame? _lastFrame;

    private sealed record Snapshot(SensorEnvironment Environment, IReadOnlyDictionary<string, string> Sensors);
    private sealed record Frame(ReadOnlyMemory<byte> Bytes, long TakenAtMs);

    public SensorEnvironment Environment => _snapshot.Environment;
    public IReadOnlyDictionary<string, string> Sensors => _snapshot.Sensors;

    public void SetStatus(SensorEnvironment env, IDictionary<string, string> sensors) =>
        _snapshot = new Snapshot(env, sensors.ToFrozenDictionary(StringComparer.Ordinal));

    public void SetLastFrame(ReadOnlyMemory<byte> bytes) => _lastFrame = new Frame(bytes, System.Environment.TickCount64);

    /// <summary>The latest frame if it is fresh, otherwise empty.</summary>
    public ReadOnlyMemory<byte> FreshFrame()
    {
        var f = _lastFrame;
        return f is not null && System.Environment.TickCount64 - f.TakenAtMs <= MaxFrameAge.TotalMilliseconds
            ? f.Bytes
            : ReadOnlyMemory<byte>.Empty;
    }
}
