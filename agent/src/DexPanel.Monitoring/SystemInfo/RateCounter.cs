namespace DexPanel.Monitoring.SystemInfo;

/// <summary>
/// Turns a monotonically increasing byte counter into bytes/second.
/// Returns null (not 0) when no honest rate exists: the first sample, a counter reset, or a
/// gap so long (no client was connected) that the result would be a misleading long-term average.
/// </summary>
public sealed class RateCounter(int maxGapMs)
{
    private ulong _lastValue;
    private long _lastMs;
    private bool _hasBaseline;

    public double? Update(ulong value, long nowMs)
    {
        var had = _hasBaseline;
        var prevValue = _lastValue;
        var prevMs = _lastMs;

        _lastValue = value;
        _lastMs = nowMs;
        _hasBaseline = true;

        if (!had) return null;
        var elapsedMs = nowMs - prevMs;
        if (elapsedMs <= 0 || elapsedMs > maxGapMs) return null;
        if (value < prevValue) return null; // counter reset (adapter restarted, wrap)

        return (value - prevValue) * 1000.0 / elapsedMs;
    }

    public void Reset() => _hasBaseline = false;
}
