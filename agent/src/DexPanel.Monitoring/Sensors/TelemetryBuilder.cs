using DexPanel.Contracts;

namespace DexPanel.Monitoring.Sensors;

/// <summary>Turns raw sensor values (indexed like the resolved map) into wire telemetry.</summary>
public static class TelemetryBuilder
{
    public static CpuTelemetry BuildCpu(string? name, CpuSensorMap map, ReadOnlySpan<float?> values)
    {
        var cores = new CoreTelemetry[map.Cores.Count];
        double clockSum = 0, peak = double.MinValue;
        var clockCount = 0;

        for (var c = 0; c < cores.Length; c++)
        {
            var core = map.Cores[c];

            double? load = null;
            if (core.ThreadLoads.Length > 0)
            {
                double sum = 0;
                var n = 0;
                foreach (var idx in core.ThreadLoads)
                {
                    if (Get(values, idx) is { } v) { sum += v; n++; }
                }
                if (n > 0) load = sum / n;
            }

            // Zen reports two clocks per core. "Core #N" is the frequency the core runs at while
            // awake (near the boost clock on a mostly idle CPU); "(Effective)" averages in the time the core
            // sleeps, so it reflects real work. Show effective, keep the other only for the peak.
            var nominal = Positive(Get(values, core.Clock));
            var shown = Positive(Get(values, core.EffectiveClock)) ?? nominal;
            if (shown is { } sv) { clockSum += sv; clockCount++; }
            if ((nominal ?? shown) is { } pv) peak = Math.Max(peak, pv);

            cores[c] = new CoreTelemetry(core.Index, SensorRounding.Round1(load), SensorRounding.Round1(shown));
        }

        // Fall back to the library's own average only when no per-core clock was readable.
        var avgClock = clockCount > 0 ? clockSum / clockCount : Positive(Get(values, map.AverageClock));

        return new CpuTelemetry(
            name,
            SensorRounding.Round1(Get(values, map.TotalLoad)),
            SensorRounding.Round1(Positive(Get(values, map.Temperature))),
            SensorRounding.Round1(avgClock),
            peak > 0 ? SensorRounding.Round1(peak) : null,
            SensorRounding.Round1(Positive(Get(values, map.Power))),
            cores);
    }

    public static GpuTelemetry BuildGpu(string? name, GpuSensorMap map, ReadOnlySpan<float?> values, GpuEngineSmoother? engines = null) => new(
        name,
        SensorRounding.Round1(GpuLoad(map, values, engines)),
        SensorRounding.Round1(Positive(Get(values, map.Temperature))),
        SensorRounding.Round1(Positive(Get(values, map.Hotspot))),
        SensorRounding.Round1(Get(values, map.VramUsed)),
        SensorRounding.Round1(Get(values, map.VramTotal)),
        SensorRounding.Round1(Get(values, map.CoreClock)),
        SensorRounding.Round1(Get(values, map.MemoryClock)),
        SensorRounding.Round1(Positive(Get(values, map.Power))));

    /// <summary>
    /// The driver's GPU load (NVAPI / ADL: share of time the chip was executing work). It is what
    /// MSI Afterburner, GPU-Z and HWiNFO show, measured on the GPU itself. Only when the driver
    /// reports none (e.g. some integrated GPUs) the busiest Windows engine stands in, steadied over a
    /// few reads because Windows books engine time in bursts.
    /// </summary>
    private static double? GpuLoad(GpuSensorMap map, ReadOnlySpan<float?> values, GpuEngineSmoother? engines)
    {
        if (Get(values, map.Load) is { } driver) return Math.Clamp(driver, 0, 100);
        if (map.EngineLoads is not { Count: > 0 } list) return null;
        if (engines is not null) return engines.Busiest(list, values);

        double? busiest = null;
        foreach (var i in list)
        {
            if (Get(values, i) is { } v) busiest = Math.Max(busiest ?? 0, Math.Clamp(v, 0, 100));
        }
        return busiest;
    }

    /// <summary>
    /// Temperatures, clocks and power of a running chip are never 0. Without administrator rights
    /// LibreHardwareMonitor reports exactly 0 for these instead of "no value", so 0 (or less)
    /// means "not readable" and must not be shown as a real 0 °C / 0 W.
    /// </summary>
    private static double? Positive(double? v) => v is > 0 ? v : null;

    private static double? Get(ReadOnlySpan<float?> values, int index) =>
        index >= 0 && index < values.Length && values[index] is { } f && float.IsFinite(f) ? f : null;
}
