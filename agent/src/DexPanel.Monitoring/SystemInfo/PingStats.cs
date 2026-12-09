namespace DexPanel.Monitoring.SystemInfo;

/// <summary>
/// The last <see cref="Capacity"/> ping results to one host (null = no reply) and what they say:
/// the typical round trip (median of the last few replies, so one slow reply doesn't jump the
/// number), jitter (how much consecutive replies differ, what makes games feel uneven) and loss.
/// Not thread-safe; <see cref="PingMonitor"/> locks around it.
/// </summary>
public sealed class PingStats
{
    public const int Capacity = 30;
    private const int MedianOf = 5;
    private const int MinForLoss = 5;

    private readonly double?[] _results = new double?[Capacity];
    private int _head, _count;

    public void Add(double? rttMs)
    {
        _results[_head] = rttMs is { } v && double.IsFinite(v) && v >= 0 ? v : null;
        _head = (_head + 1) % Capacity;
        _count = Math.Min(_count + 1, Capacity);
    }

    public void Clear() => _head = _count = 0;

    /// <summary>Oldest → newest.</summary>
    private IEnumerable<double?> Ordered()
    {
        for (var i = 0; i < _count; i++) yield return _results[(_head - _count + i + Capacity) % Capacity];
    }

    /// <summary>Median of the last few replies, ms; null without any.</summary>
    public double? Latency
    {
        get
        {
            var last = Ordered().Where(r => r is not null).Select(r => r!.Value).TakeLast(MedianOf).Order().ToArray();
            if (last.Length == 0) return null;
            var m = last.Length / 2;
            return Math.Round(last.Length % 2 == 1 ? last[m] : (last[m - 1] + last[m]) / 2, 1);
        }
    }

    /// <summary>Mean difference between consecutive replies, ms; null with fewer than two.</summary>
    public double? Jitter
    {
        get
        {
            double? prev = null;
            double sum = 0;
            var n = 0;
            foreach (var r in Ordered())
            {
                if (r is not { } v) continue;
                if (prev is { } p) { sum += Math.Abs(v - p); n++; }
                prev = v;
            }
            return n == 0 ? null : Math.Round(sum / n, 1);
        }
    }

    /// <summary>Share of pings without a reply, %; null until a few were sent.</summary>
    public double? LossPct => _count < MinForLoss ? null : Math.Round(100.0 * Ordered().Count(r => r is null) / _count, 1);
}
