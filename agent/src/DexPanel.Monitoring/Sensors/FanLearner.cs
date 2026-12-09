namespace DexPanel.Monitoring.Sensors;

/// <summary>
/// Finds the CPU fan by watching which fan follows the CPU: when the processor heats up under load,
/// its fan speeds up. Every fan's speed is compared with the CPU temperature over the last
/// minutes; a fan qualifies once the CPU has warmed and cooled by at least
/// <see cref="MinTempSwingC"/> and the fan's speed moved with it (correlation of at least
/// <see cref="MinCorrelation"/>). Fans that stand still or never change speed never qualify. Until
/// one does, no CPU fan speed is reported.
/// When several qualify (case fans often follow the CPU temperature too), a header named after
/// the CPU wins, then the chip's usual CPU header, then the closest follower.
/// </summary>
public sealed class FanLearner
{
    public const double MinTempSwingC = 8;
    public const double MinCorrelation = 0.6;
    public const double MinRpmSwing = 150;
    private const int MinSamples = 120;
    private const int EvaluateEvery = 15;

    private readonly IReadOnlyList<FanInfo> _fans;
    private readonly double[] _temps;
    private readonly double[][] _rpms; // NaN = no reading
    private int _head, _count, _sinceEval;

    public FanLearner(IReadOnlyList<FanInfo> fans, int window = 600)
    {
        _fans = fans;
        _temps = new double[window];
        _rpms = [.. fans.Select(_ => new double[window])];
    }

    /// <summary>
    /// True once the CPU temperature has moved enough to tell, but no fan changed speed at all:
    /// the CPU cooler's speed probably isn't readable here.
    /// </summary>
    public bool NoneFollows { get; private set; }

    /// <summary>Index of the fan found to be the CPU fan, or -1 while still learning.</summary>
    public int Found { get; private set; } = -1;

    /// <summary>Adds one reading (about once a second). Returns true when the CPU fan was just found.</summary>
    public bool Add(double? cpuTempC, ReadOnlySpan<double?> rpms)
    {
        if (Found >= 0 || cpuTempC is not { } t || !double.IsFinite(t)) return false;
        _temps[_head] = t;
        for (var f = 0; f < _rpms.Length; f++)
            _rpms[f][_head] = f < rpms.Length && rpms[f] is { } r && double.IsFinite(r) ? r : double.NaN;
        _head = (_head + 1) % _temps.Length;
        _count = Math.Min(_count + 1, _temps.Length);
        if (++_sinceEval < EvaluateEvery) return false;
        _sinceEval = 0;
        Found = Evaluate();
        return Found >= 0;
    }

    private int Evaluate()
    {
        if (_count < MinSamples) return -1;
        double tMin = double.MaxValue, tMax = double.MinValue;
        for (var i = 0; i < _count; i++) { tMin = Math.Min(tMin, _temps[i]); tMax = Math.Max(tMax, _temps[i]); }
        if (tMax - tMin < MinTempSwingC) return -1;

        var anyMoves = false;
        for (var f = 0; f < _rpms.Length && !anyMoves; f++)
        {
            double lo = double.MaxValue, hi = double.MinValue;
            for (var i = 0; i < _count; i++) if (!double.IsNaN(_rpms[f][i])) { lo = Math.Min(lo, _rpms[f][i]); hi = Math.Max(hi, _rpms[f][i]); }
            anyMoves = hi > 0 && hi - lo >= MinRpmSwing;
        }
        NoneFollows = !anyMoves;

        var followers = new List<(int Index, double R)>();
        for (var f = 0; f < _rpms.Length; f++)
        {
            if (Correlation(_rpms[f]) is { } r && r >= MinCorrelation) followers.Add((f, r));
        }
        if (followers.Count == 0) return -1;
        if (followers.Count == 1) return followers[0].Index;

        // Several fans follow the CPU: the usual rules decide among them.
        var subset = followers.Select(x => _fans[x.Index]).ToList();
        var byName = FanSensorMapper.SelectCpuFan(subset, null);
        var named = subset[byName].Name.Contains("CPU", StringComparison.OrdinalIgnoreCase) || IsUsualHeader(subset[byName]);
        return named ? followers[byName].Index : followers.MaxBy(x => x.R).Index;
    }

    private static bool IsUsualHeader(FanInfo f)
    {
        static bool Is(FanInfo f, string chip) => f.Chip.Contains(chip, StringComparison.OrdinalIgnoreCase);
        return (Is(f, "Nuvoton") || Is(f, "NCT")) ? f.Name.Equals("Fan #2", StringComparison.OrdinalIgnoreCase)
            : (Is(f, "ITE") || Is(f, "IT8") || Is(f, "Fintek") || Is(f, "F718")) && f.Name.Equals("Fan #1", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Pearson correlation of the fan's speed with the CPU temperature; null if the fan doesn't really move.</summary>
    private double? Correlation(double[] rpm)
    {
        int n = 0;
        double sx = 0, sy = 0, rMin = double.MaxValue, rMax = double.MinValue;
        for (var i = 0; i < _count; i++)
        {
            if (double.IsNaN(rpm[i])) continue;
            n++; sx += _temps[i]; sy += rpm[i];
            rMin = Math.Min(rMin, rpm[i]); rMax = Math.Max(rMax, rpm[i]);
        }
        if (n < MinSamples || rMax <= 0 || rMax - rMin < MinRpmSwing) return null;
        double mx = sx / n, my = sy / n, cov = 0, vx = 0, vy = 0;
        for (var i = 0; i < _count; i++)
        {
            if (double.IsNaN(rpm[i])) continue;
            double dx = _temps[i] - mx, dy = rpm[i] - my;
            cov += dx * dy; vx += dx * dx; vy += dy * dy;
        }
        return vx > 0 && vy > 0 ? cov / Math.Sqrt(vx * vy) : null;
    }
}
