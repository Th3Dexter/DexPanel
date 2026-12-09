using System.Globalization;
using System.Text.RegularExpressions;

namespace DexPanel.Monitoring.Sensors;

/// <summary>
/// Which sensor index feeds each CPU metric. Resolved once after the hardware is opened;
/// per-tick reads are then plain array lookups. -1 means "no such sensor".
/// </summary>
public sealed record CpuSensorMap(
    int TotalLoad,
    int Temperature,
    int Power,
    int AverageClock,
    IReadOnlyList<CpuCoreMap> Cores);

/// <param name="Index">1-based physical core number as reported by the hardware.</param>
/// <param name="Clock">"Core #N": the frequency the core is set to run at while active (shows peak boost).</param>
/// <param name="EffectiveClock">"Core #N (Effective)": real average frequency including sleep time.</param>
public sealed record CpuCoreMap(int Index, int[] ThreadLoads, int Clock, int EffectiveClock = -1);

public static partial class CpuSensorMapper
{
    // Ryzen 7000 reports "Core (Tctl/Tdie)"; the rest are fallbacks for other CPUs.
    private static readonly string[] TemperatureNames =
        ["Core (Tctl/Tdie)", "Core (Tdie)", "Core (Tctl)", "CPU Package", "Core Average", "Core Max"];

    private static readonly string[] PowerNames = ["Package", "CPU Package"];

    private static readonly string[] TotalLoadNames = ["CPU Total"];

    [GeneratedRegex(@"^CPU Core #(\d+)(?: Thread #(\d+))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CoreLoadPattern();

    // "Core #3" (AMD, older Intel) or, on Intel hybrid CPUs (12th gen+), "P-Core #3" / "E-Core #3".
    [GeneratedRegex(@"^(?:([PE])-)?Core #(\d+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CoreClockPattern();

    [GeneratedRegex(@"^Core #(\d+) \(Effective\)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CoreEffectiveClockPattern();

    public static CpuSensorMap Resolve(IReadOnlyList<SensorInfo> sensors)
    {
        // "CPU Core #N" load sensors are either per physical core ("CPU Core #3 Thread #2") or,
        // in current LibreHardwareMonitor builds, one per *logical* processor ("CPU Core #1".."#24"
        // on a 12-core/24-thread Ryzen). Collect them first, then group logical ones below.
        var namedThreadLoads = new SortedDictionary<int, List<int>>();
        var logicalLoads = new SortedDictionary<int, int>();
        var clocks = new SortedDictionary<int, int>();
        var eClocks = new SortedDictionary<int, int>();
        var effective = new SortedDictionary<int, int>();

        for (var i = 0; i < sensors.Count; i++)
        {
            var s = sensors[i];
            if (s.Kind == SensorKind.Load && CoreLoadPattern().Match(s.Name) is { Success: true } lm)
            {
                var n = int.Parse(lm.Groups[1].ValueSpan, CultureInfo.InvariantCulture);
                if (lm.Groups[2].Success)
                {
                    if (!namedThreadLoads.TryGetValue(n, out var list)) namedThreadLoads[n] = list = [];
                    list.Add(i);
                }
                else
                {
                    logicalLoads[n] = i;
                }
            }
            else if (s.Kind == SensorKind.Clock && CoreClockPattern().Match(s.Name) is { Success: true } cm)
            {
                var n = int.Parse(cm.Groups[2].ValueSpan, CultureInfo.InvariantCulture);
                if (cm.Groups[1].Value is "E" or "e") eClocks[n] = i;
                else clocks[n] = i;
            }
            else if (s.Kind == SensorKind.Clock && CoreEffectiveClockPattern().Match(s.Name) is { Success: true } em)
            {
                effective[int.Parse(em.Groups[1].ValueSpan, CultureInfo.InvariantCulture)] = i;
            }
        }

        // Hybrid Intel: E-cores are numbered after the P-cores, like their load sensors.
        var pCount = clocks.Count;
        foreach (var (n, index) in eClocks) clocks[pCount + n] = index;

        SortedDictionary<int, List<int>> loads;
        if (namedThreadLoads.Count > 0)
        {
            // Cores with two threads are "CPU Core #N Thread #M", single-thread cores (Intel
            // E-cores) just "CPU Core #N": keep both.
            loads = namedThreadLoads;
            foreach (var (n, index) in logicalLoads)
                if (!loads.ContainsKey(n)) loads[n] = [index];
        }
        else
        {
            loads = GroupLogical(logicalLoads, clocks.Count);
        }

        var coreNumbers = new SortedSet<int>(loads.Keys);
        coreNumbers.UnionWith(clocks.Keys);
        var cores = coreNumbers
            .Select(n => new CpuCoreMap(
                n,
                loads.TryGetValue(n, out var l) ? [.. l] : [],
                clocks.TryGetValue(n, out var c) ? c : -1,
                effective.TryGetValue(n, out var e) ? e : -1))
            .ToArray();

        return new CpuSensorMap(
            SensorLookup.Find(sensors, SensorKind.Load, TotalLoadNames),
            SensorLookup.Find(sensors, SensorKind.Temperature, TemperatureNames),
            SensorLookup.Find(sensors, SensorKind.Power, PowerNames),
            SensorLookup.Find(sensors, SensorKind.Clock, "Cores (Average Effective)", "Cores (Average)"),
            cores);
    }

    /// <summary>
    /// Windows numbers SMT siblings consecutively (logical 1+2 = physical core 1, 3+4 = core 2 …).
    /// The physical core count comes from the per-core clock sensors. Every core with the same
    /// number of threads (AMD, older Intel): fold siblings together. Hybrid Intel (P-cores with two
    /// threads first, then single-thread E-cores; e.g. 20 logical on 14 cores = 6 P + 8 E): fold the
    /// first ones in pairs. Anything else: one entry per logical CPU.
    /// </summary>
    internal static SortedDictionary<int, List<int>> GroupLogical(SortedDictionary<int, int> logical, int physicalCores)
    {
        var result = new SortedDictionary<int, List<int>>();
        var count = logical.Count;
        Func<int, int> coreOf = n => n;
        if (physicalCores > 0 && count > physicalCores)
        {
            if (count % physicalCores == 0)
            {
                var perCore = count / physicalCores;
                coreOf = n => ((n - 1) / perCore) + 1;
            }
            else if (count < physicalCores * 2)
            {
                var smtThreads = (count - physicalCores) * 2; // logical CPUs that belong to 2-thread cores
                coreOf = n => n <= smtThreads ? ((n - 1) / 2) + 1 : n - (smtThreads / 2);
            }
        }

        foreach (var (n, index) in logical)
        {
            var core = coreOf(n);
            if (!result.TryGetValue(core, out var list)) result[core] = list = [];
            list.Add(index);
        }
        return result;
    }
}
