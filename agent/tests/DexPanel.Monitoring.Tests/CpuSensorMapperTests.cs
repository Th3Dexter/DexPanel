using DexPanel.Monitoring.Sensors;

namespace DexPanel.Monitoring.Tests;

public class CpuSensorMapperTests
{
    /// <summary>Sensor layout LibreHardwareMonitor reports for a 12-core Zen 4 CPU (subset, realistic names).</summary>
    internal static List<SensorInfo> Ryzen7900X()
    {
        var s = new List<SensorInfo> { new("CPU Total", SensorKind.Load), new("CPU Core Max", SensorKind.Load) };
        for (var c = 1; c <= 12; c++)
        {
            s.Add(new($"CPU Core #{c} Thread #1", SensorKind.Load));
            s.Add(new($"CPU Core #{c} Thread #2", SensorKind.Load));
        }
        s.Add(new("Bus Speed", SensorKind.Clock));
        for (var c = 1; c <= 12; c++) s.Add(new($"Core #{c}", SensorKind.Clock));
        for (var c = 1; c <= 12; c++) s.Add(new($"Core #{c} (SMU)", SensorKind.Power));
        s.Add(new("Package", SensorKind.Power));
        s.Add(new("Core (Tctl/Tdie)", SensorKind.Temperature));
        s.Add(new("CCD1 (Tdie)", SensorKind.Temperature));
        s.Add(new("CCD2 (Tdie)", SensorKind.Temperature));
        return s;
    }

    /// <summary>
    /// Exact layout from the user's 7900X (LibreHardwareMonitor 0.9.6 --dump-sensors): one load
    /// sensor per logical CPU, per-core + effective clocks, SMU power per core.
    /// </summary>
    internal static List<SensorInfo> Ryzen7900XActual()
    {
        var s = new List<SensorInfo>();
        for (var c = 1; c <= 12; c++) s.Add(new($"Core #{c} VID", SensorKind.Other));
        s.Add(new("Package", SensorKind.Power));
        for (var c = 1; c <= 12; c++) s.Add(new($"Core #{c} (SMU)", SensorKind.Power));
        s.Add(new("Cores (Average)", SensorKind.Clock));
        s.Add(new("Cores (Average Effective)", SensorKind.Clock));
        for (var c = 1; c <= 12; c++)
        {
            s.Add(new($"Core #{c}", SensorKind.Clock));
            s.Add(new($"Core #{c} (Effective)", SensorKind.Clock));
        }
        s.Add(new("Core (Tctl/Tdie)", SensorKind.Temperature));
        s.Add(new("CPU Total", SensorKind.Load));
        s.Add(new("CPU Core Max", SensorKind.Load));
        for (var t = 1; t <= 24; t++) s.Add(new($"CPU Core #{t}", SensorKind.Load));
        return s;
    }

    [Fact]
    public void Groups_24_logical_load_sensors_into_12_physical_cores()
    {
        var sensors = Ryzen7900XActual();
        var map = CpuSensorMapper.Resolve(sensors);

        Assert.Equal(12, map.Cores.Count);
        Assert.Equal(["CPU Core #1", "CPU Core #2"], map.Cores[0].ThreadLoads.Select(i => sensors[i].Name));
        Assert.Equal(["CPU Core #23", "CPU Core #24"], map.Cores[11].ThreadLoads.Select(i => sensors[i].Name));
        Assert.Equal("Core #12", sensors[map.Cores[11].Clock].Name);
        Assert.Equal("Core #12 (Effective)", sensors[map.Cores[11].EffectiveClock].Name);
        Assert.Equal("Cores (Average Effective)", sensors[map.AverageClock].Name);
        Assert.Equal("CPU Total", sensors[map.TotalLoad].Name);
    }

    [Fact]
    public void Logical_loads_stay_ungrouped_when_core_count_is_unknown()
    {
        var sensors = Ryzen7900XActual().Where(s => s.Kind == SensorKind.Load).ToList();
        Assert.Equal(24, CpuSensorMapper.Resolve(sensors).Cores.Count);
    }

    [Fact]
    public void Resolves_ryzen_7900x_layout()
    {
        var sensors = Ryzen7900X();
        var map = CpuSensorMapper.Resolve(sensors);

        Assert.Equal("CPU Total", sensors[map.TotalLoad].Name);
        Assert.Equal("Core (Tctl/Tdie)", sensors[map.Temperature].Name);
        Assert.Equal("Package", sensors[map.Power].Name);
        Assert.Equal(12, map.Cores.Count);
        Assert.All(map.Cores, c => Assert.Equal(2, c.ThreadLoads.Length));
        Assert.All(map.Cores, c => Assert.Equal(SensorKind.Clock, sensors[c.Clock].Kind));
        Assert.Equal(Enumerable.Range(1, 12), map.Cores.Select(c => c.Index));
    }

    /// <summary>Intel Core i5-13600K (hybrid: 6 P-cores with 2 threads + 8 single-thread E-cores).</summary>
    private static List<SensorInfo> Intel13600K(bool perLogical)
    {
        var s = new List<SensorInfo> { new("CPU Total", SensorKind.Load), new("CPU Core Max", SensorKind.Load) };
        if (perLogical)
        {
            for (var t = 1; t <= 20; t++) s.Add(new($"CPU Core #{t}", SensorKind.Load));
        }
        else
        {
            for (var c = 1; c <= 6; c++)
            {
                s.Add(new($"CPU Core #{c} Thread #1", SensorKind.Load));
                s.Add(new($"CPU Core #{c} Thread #2", SensorKind.Load));
            }
            for (var c = 7; c <= 14; c++) s.Add(new($"CPU Core #{c}", SensorKind.Load));
        }
        for (var c = 1; c <= 6; c++) s.Add(new($"P-Core #{c}", SensorKind.Clock));
        for (var c = 1; c <= 8; c++) s.Add(new($"E-Core #{c}", SensorKind.Clock));
        for (var c = 1; c <= 6; c++) s.Add(new($"P-Core #{c}", SensorKind.Temperature));
        s.Add(new("CPU Package", SensorKind.Temperature));
        s.Add(new("Core Max", SensorKind.Temperature));
        s.Add(new("CPU Package", SensorKind.Power));
        return s;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Resolves_intel_hybrid_layout(bool perLogical)
    {
        var sensors = Intel13600K(perLogical);
        var map = CpuSensorMapper.Resolve(sensors);

        Assert.Equal("CPU Package", sensors[map.Temperature].Name);
        Assert.Equal(SensorKind.Temperature, sensors[map.Temperature].Kind);
        Assert.Equal("CPU Package", sensors[map.Power].Name);
        Assert.Equal(Enumerable.Range(1, 14), map.Cores.Select(c => c.Index));
        Assert.All(map.Cores.Take(6), c => Assert.Equal(2, c.ThreadLoads.Length));
        Assert.All(map.Cores.Skip(6), c => Assert.Single(c.ThreadLoads));
        Assert.Equal("P-Core #1", sensors[map.Cores[0].Clock].Name);
        Assert.Equal("E-Core #1", sensors[map.Cores[6].Clock].Name);
        Assert.Equal("E-Core #8", sensors[map.Cores[13].Clock].Name);
        Assert.Equal(20, map.Cores.Sum(c => c.ThreadLoads.Length));
    }

    [Fact]
    public void Intel_without_hyper_threading_has_one_thread_per_core()
    {
        var s = new List<SensorInfo> { new("CPU Total", SensorKind.Load) };
        for (var c = 1; c <= 6; c++) s.Add(new($"CPU Core #{c}", SensorKind.Load));
        for (var c = 1; c <= 6; c++) s.Add(new($"Core #{c}", SensorKind.Clock));
        s.Add(new("CPU Package", SensorKind.Temperature));
        var map = CpuSensorMapper.Resolve(s);
        Assert.Equal(6, map.Cores.Count);
        Assert.All(map.Cores, c => Assert.Single(c.ThreadLoads));
    }

    [Fact]
    public void Per_core_power_is_not_mistaken_for_a_clock()
    {
        var sensors = Ryzen7900X();
        var map = CpuSensorMapper.Resolve(sensors);
        Assert.All(map.Cores, c => Assert.DoesNotContain("SMU", sensors[c.Clock].Name, StringComparison.Ordinal));
    }

    [Fact]
    public void Missing_driver_sensors_resolve_to_minus_one()
    {
        // Without administrator rights / PawnIO, only OS load counters exist.
        var sensors = Ryzen7900X().Where(s => s.Kind == SensorKind.Load).ToList();
        var map = CpuSensorMapper.Resolve(sensors);

        Assert.True(map.TotalLoad >= 0);
        Assert.Equal(-1, map.Temperature);
        Assert.Equal(-1, map.Power);
        Assert.DoesNotContain(map.Cores, c => c.Clock >= 0);
        Assert.Contains(map.Cores, c => c.ThreadLoads.Length > 0);
    }

    [Fact]
    public void Temperature_falls_back_in_priority_order()
    {
        var sensors = new List<SensorInfo> { new("Core Max", SensorKind.Temperature), new("CPU Package", SensorKind.Temperature) };
        var map = CpuSensorMapper.Resolve(sensors);
        Assert.Equal("CPU Package", sensors[map.Temperature].Name);
    }
}
