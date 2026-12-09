namespace DexPanel.Monitoring.Sensors;

/// <summary>
/// Steadies Windows' per-engine GPU loads ("D3D 3D", "D3D Copy" …).
/// </summary>
/// <remarks>
/// Each engine load is "GPU busy time since the last read ÷ time since the last read". Windows does
/// not update the busy time continuously: in games (especially with hardware-accelerated GPU
/// scheduling) it is booked in bursts, so one read sees 0 % and the next 150–200 %. Clamping each
/// read to 100 % would show those 0 % reads and lose the excess. Averaging the raw reads over a few
/// seconds first gives back the real load, the way Task Manager's smoother graph does.
/// </remarks>
public sealed class GpuEngineSmoother(int window = 3)
{
    // Busy time can't exceed elapsed time by more than a burst; anything wilder is a glitch.
    private const double MaxRaw = 400;

    private readonly int _window = Math.Max(1, window);
    private Queue<double>[] _history = [];

    /// <summary>Busiest engine, averaged over the last reads; null when no engine is readable.</summary>
    public double? Busiest(IReadOnlyList<int> engines, ReadOnlySpan<float?> values)
    {
        if (_history.Length != engines.Count)
            _history = [.. Enumerable.Range(0, engines.Count).Select(_ => new Queue<double>(_window + 1))];

        double? busiest = null;
        for (var e = 0; e < engines.Count; e++)
        {
            var i = engines[e];
            var h = _history[e];
            if (i >= 0 && i < values.Length && values[i] is { } v && float.IsFinite(v))
            {
                h.Enqueue(Math.Clamp(v, 0, MaxRaw));
                while (h.Count > _window) h.Dequeue();
            }
            if (h.Count > 0) busiest = Math.Max(busiest ?? 0, Math.Min(h.Average(), 100));
        }
        return busiest;
    }
}
