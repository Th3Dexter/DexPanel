using System.Text.Json;
using System.Text.Json.Serialization;
using DexPanel.Contracts;

namespace DexPanel.Monitoring.Inventory;

/// <summary>What held a game back during one sample.</summary>
public enum Limiter
{
    /// <summary>The graphics card ran at its limit: the normal case in games.</summary>
    Gpu,
    /// <summary>The GPU waited while a CPU core (or the whole CPU) was at its limit.</summary>
    Cpu,
    /// <summary>Neither was at its limit: an FPS cap, V-Sync or a menu.</summary>
    Neither,
}

/// <summary>One telemetry sample taken while a game was in front.</summary>
public readonly record struct GameSample(
    double? GpuLoad,
    double? CpuLoad,
    IReadOnlyList<double?> CoreLoads,
    double? RamLoad,
    double? GpuTempC,
    double? CpuTempC);

/// <summary>
/// Game tests: each game is measured during its first <see cref="TestMinutes"/> minutes of real play
/// (samples with the GPU busy), then its result is frozen. Measured, never benchmarked: FPS from
/// the frames the game itself presented, loads and temperatures from the sensors.
/// </summary>
public sealed class GameTests
{
    public const double TestMinutes = 20;
    public const double GpuBound = 90;
    public const double CoreBound = 85;
    public const double CpuBound = 90;
    /// <summary>Below this the game isn't really running (paused, alt-tabbed, loading): not counted.</summary>
    public const double MinGpuForGame = 25;
    public const int MaxGames = 30;
    public const int MaxNameLength = 60;

    // Frame times in 0.25 ms buckets up to 100 ms; slower frames go in the last one. Gaps over
    // 250 ms are a pause or a loading screen, not a frame anyone waited for in play.
    internal const double BucketMs = 0.25;
    internal const int Buckets = 400;
    internal const double MaxFrameMs = 250;

    private readonly Dictionary<string, Test> _tests = new(StringComparer.Ordinal);

    /// <summary>Stored as JSON; public settable properties for the serializer.</summary>
    internal sealed class Test
    {
        public string Name { get; set; } = "";
        public bool Done { get; set; }
        public long LastPlayed { get; set; }
        public int? RefreshHz { get; set; }
        public double Seconds { get; set; }
        public double GpuS { get; set; }
        public double CpuS { get; set; }
        public double NeitherS { get; set; }
        public long Frames { get; set; }
        public double FrameMs { get; set; }
#pragma warning disable CA1819 // a plain array keeps the stored JSON simple
        public int[] Histogram { get; set; } = new int[Buckets];
#pragma warning restore CA1819
        public Acc Gpu { get; set; } = new();
        public Acc Cpu { get; set; } = new();
        public Acc Ram { get; set; } = new();
        public double? CoreMax { get; set; }
        public double? GpuTempMax { get; set; }
        public double? CpuTempMax { get; set; }
    }

    /// <summary>Average and highest of a value.</summary>
    internal sealed class Acc
    {
        public double Sum { get; set; }
        public long Count { get; set; }
        public double? Max { get; set; }

        public void Add(double? v)
        {
            if (v is not { } x || !double.IsFinite(x)) return;
            Sum += x;
            Count++;
            Max = Math.Max(Max ?? x, x);
        }

        public HwLoad ToLoad() => new(Count > 0 ? Math.Round(Sum / Count, MidpointRounding.AwayFromZero) : null, Max is { } m ? Math.Round(m) : null);
    }

    public static Limiter? Classify(double? gpuLoad, double? cpuLoad, IEnumerable<double?> coreLoads)
    {
        if (gpuLoad is not { } gpu || gpu < MinGpuForGame) return null;
        if (gpu >= GpuBound) return Limiter.Gpu;
        var busiestCore = coreLoads.Where(c => c is not null).Select(c => c!.Value).DefaultIfEmpty(0).Max();
        return busiestCore >= CoreBound || cpuLoad >= CpuBound ? Limiter.Cpu : Limiter.Neither;
    }

    /// <summary>True while the game should be measured (not tested yet, or the test is still running).</summary>
    public bool NeedsMeasuring(string id) => !_tests.TryGetValue(id, out var t) || !t.Done;

    /// <summary>
    /// Books <paramref name="seconds"/> of play and the frames presented in it. Samples where the
    /// game isn't really running are skipped (frames included). True when this finished the test.
    /// </summary>
    public bool Add(string id, string name, int? refreshHz, GameSample s, double seconds, IReadOnlyList<double> frameMs, DateTimeOffset now)
    {
        if (Classify(s.GpuLoad, s.CpuLoad, s.CoreLoads) is not { } limiter || seconds <= 0) return false;
        if (!_tests.TryGetValue(id, out var t))
        {
            if (_tests.Count >= MaxGames) // forget the game played longest ago
                _tests.Remove(_tests.MinBy(kv => kv.Value.LastPlayed).Key);
            _tests[id] = t = new Test();
        }
        if (t.Done) return false;

        t.Name = name;
        t.LastPlayed = now.ToUnixTimeMilliseconds();
        if (refreshHz is > 1 and <= 1000) t.RefreshHz = refreshHz;
        t.Seconds += seconds;
        switch (limiter)
        {
            case Limiter.Gpu: t.GpuS += seconds; break;
            case Limiter.Cpu: t.CpuS += seconds; break;
            default: t.NeitherS += seconds; break;
        }
        foreach (var ms in frameMs)
        {
            if (ms is <= 0 or > MaxFrameMs || !double.IsFinite(ms)) continue;
            t.Frames++;
            t.FrameMs += ms;
            t.Histogram[Math.Min(Buckets - 1, (int)(ms / BucketMs))]++;
        }
        t.Gpu.Add(s.GpuLoad);
        t.Cpu.Add(s.CpuLoad);
        t.Ram.Add(s.RamLoad);
        foreach (var c in s.CoreLoads)
            if (c is { } core) t.CoreMax = Math.Max(t.CoreMax ?? core, core);
        if (s.GpuTempC is > 0 and < 150) t.GpuTempMax = Math.Max(t.GpuTempMax ?? 0, s.GpuTempC.Value);
        if (s.CpuTempC is > 0 and < 150) t.CpuTempMax = Math.Max(t.CpuTempMax ?? 0, s.CpuTempC.Value);

        if (t.Seconds < TestMinutes * 60) return false;
        t.Done = true;
        return true;
    }

    /// <summary>Drops a game's result: it is tested again the next time it is played.</summary>
    public bool Remove(string id) => _tests.Remove(id);

    /// <summary>Most recently played first.</summary>
    public IReadOnlyList<HwGame> Results() =>
        [.. _tests.OrderByDescending(kv => kv.Value.LastPlayed).Select(kv => Result(kv.Key, kv.Value))];

    private static HwGame Result(string id, Test t)
    {
        int Pct(double s) => t.Seconds > 0 ? (int)Math.Round(100 * s / t.Seconds) : 0;
        var (gpu, cpu) = (Pct(t.GpuS), Pct(t.CpuS));
        var other = Math.Max(0, 100 - gpu - cpu);

        // Enough frames for a meaningful average: about 10 s at 30 FPS.
        double? avg = t.Frames >= 300 && t.FrameMs > 0 ? Math.Round(1000 * t.Frames / t.FrameMs, 1) : null;
        double? low = avg is null ? null : Math.Round(1000 / Percentile99(t), 1);
        var (score, rating) = Score(avg, low, t.RefreshHz);
        var verdict = t.Done ? Verdict(gpu, cpu, other) : null;

        return new HwGame(id, t.Name, t.Done ? "done" : "testing", Math.Round(t.Seconds / 60, 1), TestMinutes, t.LastPlayed,
            score, rating, avg, low, t.RefreshHz, t.Gpu.ToLoad(), t.Cpu.ToLoad(), t.CoreMax is { } cm ? Math.Round(cm) : null, t.Ram.ToLoad(),
            t.GpuTempMax is { } gt ? Math.Round(gt) : null, t.CpuTempMax is { } ct ? Math.Round(ct) : null, gpu, cpu, other, verdict);
    }

    /// <summary>The frame time (ms) that 99 % of frames were faster than.</summary>
    private static double Percentile99(Test t)
    {
        var slowest = Math.Max(1, (long)Math.Ceiling(t.Frames * 0.01));
        long seen = 0;
        for (var b = Buckets - 1; b >= 0; b--)
        {
            seen += t.Histogram[b];
            if (seen >= slowest) return (b + 1) * BucketMs;
        }
        return BucketMs;
    }

    public static string Verdict(int gpuPct, int cpuPct, int otherPct) =>
        cpuPct >= 40 ? "cpu" : gpuPct >= 60 ? "gpu" : otherPct >= 60 ? "headroom" : "mixed";

    /// <summary>
    /// 70 points for the frame rate, 30 for smoothness. The rate is judged against the monitor
    /// (no gain beyond what it shows; between 60 and 144 Hz counts as the target) on a logarithmic
    /// scale from 30 FPS: 30 FPS = 0, the target = 70. Smoothness: the 1 % low at 70 % of the
    /// average or better is full marks, at 30 % or worse none.
    /// </summary>
    public static (int? Score, string? Rating) Score(double? avgFps, double? lowFps, int? refreshHz)
    {
        if (avgFps is not { } avg || lowFps is not { } low || avg <= 0) return (null, null);
        var target = Math.Clamp(refreshHz ?? 60, 60, 144);
        var rate = avg <= 30 ? 0 : Math.Clamp(Math.Log(avg / 30) / Math.Log(target / 30.0), 0, 1);
        var smooth = Math.Clamp((low / avg - 0.3) / 0.4, 0, 1);
        var score = (int)Math.Round(70 * rate + 30 * smooth);
        var rating = score switch
        {
            >= 85 => "excellent",
            >= 70 => "good",
            >= 50 => "ok",
            _ => "poor",
        };
        return (score, rating);
    }

    // ── storage ──

    public string Serialize() => JsonSerializer.Serialize(_tests, GameTestsJson.Default.DictionaryStringTest);

    public static GameTests Parse(string json)
    {
        var tests = new GameTests();
        Dictionary<string, Test>? stored;
        try { stored = JsonSerializer.Deserialize(json, GameTestsJson.Default.DictionaryStringTest); }
        catch (JsonException) { return tests; }
        foreach (var (id, t) in stored ?? [])
        {
            if (tests._tests.Count >= MaxGames) break;
            if (!IsValidId(id) || NonGames.Contains(id) || CleanName(t.Name) is not { } name || t.Histogram.Length != Buckets) continue;
            t.Name = name;
            tests._tests[id] = t;
        }
        return tests;
    }

    /// <summary>An executable's name: 1–64 lowercase letters, digits and <c>._- +()</c>.</summary>
    public static bool IsValidId(string? id) =>
        id is { Length: > 0 and <= 64 } && id.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '.' or '_' or '-' or ' ' or '+' or '(' or ')');

    /// <summary>A display name without control characters, at most <see cref="MaxNameLength"/> long; null if empty.</summary>
    public static string? CleanName(string? name)
    {
        if (name is null) return null;
        var clean = new string([.. name.Where(c => !char.IsControl(c))]).Trim();
        if (clean.Length > MaxNameLength) clean = clean[..MaxNameLength].TrimEnd();
        return clean.Length > 0 ? clean : null;
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(Dictionary<string, GameTests.Test>))]
internal sealed partial class GameTestsJson : JsonSerializerContext;
