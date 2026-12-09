using DexPanel.Contracts;
using DexPanel.Monitoring.Hardware;
using DexPanel.Monitoring.Pipeline;
using DexPanel.Monitoring.Sensors;
using DexPanel.Monitoring.SystemInfo;

namespace DexPanel.Monitoring.Tests;

public class TelemetryBuilderTests
{
    [Fact]
    public void Builds_cpu_with_averaged_thread_loads_and_ignores_parked_cores()
    {
        var sensors = CpuSensorMapperTests.Ryzen7900X();
        var map = CpuSensorMapper.Resolve(sensors);
        var values = new float?[sensors.Count];

        values[map.TotalLoad] = 23.456f;
        values[map.Temperature] = 61.24f;
        values[map.Power] = 78.55f;
        var core1 = map.Cores[0];
        values[core1.ThreadLoads[0]] = 40f;
        values[core1.ThreadLoads[1]] = 20f;
        values[core1.Clock] = 5400f;
        values[map.Cores[1].Clock] = 4600f;
        values[map.Cores[2].Clock] = 0f; // parked

        var cpu = TelemetryBuilder.BuildCpu("AMD Ryzen 9 7900X", map, values);

        Assert.Equal(23.5, cpu.LoadPct);
        Assert.Equal(61.2, cpu.TempC);
        Assert.Equal(78.6, cpu.PowerW);
        Assert.Equal(30, cpu.Cores[0].LoadPct);
        Assert.Equal(5000, cpu.ClockMHz); // (5400 + 4600) / 2 — the parked core is excluded
        Assert.Equal(5400, cpu.MaxClockMHz);
        Assert.Null(cpu.Cores[3].LoadPct); // no value → null, never 0
    }

    [Fact]
    public void Missing_or_non_finite_values_become_null()
    {
        var sensors = CpuSensorMapperTests.Ryzen7900X();
        var map = CpuSensorMapper.Resolve(sensors);
        var values = new float?[sensors.Count];
        values[map.Temperature] = float.NaN;

        var cpu = TelemetryBuilder.BuildCpu(null, map, values);

        Assert.Null(cpu.TempC);
        Assert.Null(cpu.LoadPct);
        Assert.Null(cpu.ClockMHz);
        Assert.Null(cpu.PowerW);
    }

    [Fact]
    public void Zero_temperature_power_and_clock_without_admin_become_null()
    {
        // What the user's 7900X reported without elevation: Tctl 0, Package 0 W, clocks null/0.
        var sensors = CpuSensorMapperTests.Ryzen7900XActual();
        var map = CpuSensorMapper.Resolve(sensors);
        var values = new float?[sensors.Count];
        values[map.TotalLoad] = 12.62f;
        values[map.Temperature] = 0f;
        values[map.Power] = 0f;
        values[map.AverageClock] = 0f;

        var cpu = TelemetryBuilder.BuildCpu("AMD Ryzen 9 7900X", map, values);

        Assert.Equal(12.6, cpu.LoadPct);
        Assert.Null(cpu.TempC);
        Assert.Null(cpu.PowerW);
        Assert.Null(cpu.ClockMHz);
        Assert.Equal(12, cpu.Cores.Count);
    }

    [Fact]
    public void Average_clock_sensor_is_used_only_when_no_core_clock_is_readable()
    {
        var sensors = CpuSensorMapperTests.Ryzen7900XActual();
        var map = CpuSensorMapper.Resolve(sensors);
        var values = new float?[sensors.Count];
        values[map.AverageClock] = 4321f;

        Assert.Equal(4321, TelemetryBuilder.BuildCpu(null, map, values).ClockMHz);

        values[map.Cores[0].Clock] = 5000f;
        Assert.Equal(5000, TelemetryBuilder.BuildCpu(null, map, values).ClockMHz);
    }

    [Fact]
    public void Average_uses_effective_clocks_and_peak_uses_core_clocks()
    {
        // Values from the user's elevated dump: cores report 5450 MHz but are mostly asleep.
        var sensors = CpuSensorMapperTests.Ryzen7900XActual();
        var map = CpuSensorMapper.Resolve(sensors);
        var values = new float?[sensors.Count];
        float[] nominal = [5450, 5450, 3114, 5450, 5450, 5450, 3575, 3486, 3545, 3600, 3128, 3128];
        float[] effective = [254.5f, 779, 280, 2875, 867.5f, 417.5f, 85.5f, 64.5f, 68.5f, 66, 147.5f, 221.5f];
        for (var i = 0; i < 12; i++)
        {
            values[map.Cores[i].Clock] = nominal[i];
            values[map.Cores[i].EffectiveClock] = effective[i];
        }

        var cpu = TelemetryBuilder.BuildCpu(null, map, values);

        Assert.Equal(Math.Round(effective.Average(), 1), cpu.ClockMHz); // ≈ 510 MHz, like "Cores (Average Effective)" = 511
        Assert.Equal(5450, cpu.MaxClockMHz);
        Assert.Equal(2875, cpu.Cores[3].ClockMHz);
    }

    [Fact]
    public void Gpu_zero_load_is_real_but_zero_power_is_not()
    {
        var gpu = TelemetryBuilder.BuildGpu("RTX", new GpuSensorMap(0, 1, -1, -1, -1, -1, -1, 2), [0f, 47f, 0f]);
        Assert.Equal(0, gpu.LoadPct);
        Assert.Equal(47, gpu.TempC);
        Assert.Null(gpu.PowerW);
    }

    [Fact]
    public void Gpu_load_is_the_drivers_figure_with_windows_engines_as_fallback()
    {
        SensorInfo[] sensors =
        [
            new("GPU Core", SensorKind.Load),
            new("D3D 3D", SensorKind.Load),
            new("D3D Copy", SensorKind.Load),
            new("D3D Video Decode", SensorKind.Load),
            new("D3D Dedicated Memory Used", SensorKind.SmallData),
            new("GPU Core", SensorKind.Temperature),
        ];
        var map = GpuSensorMapper.Resolve(sensors);
        Assert.Equal(0, map.Load);
        Assert.Equal([1, 2, 3], map.EngineLoads);

        // In a game Windows' 3D engine may read 0 between bursts; the driver's figure is what counts.
        Assert.Equal(87, TelemetryBuilder.BuildGpu("RTX", map, [87f, 0f, 0f, 0f, 900f, 50f]).LoadPct);
        // No driver figure (some integrated GPUs): the busiest Windows engine.
        Assert.Equal(31, TelemetryBuilder.BuildGpu("RTX", map, [null, 4f, 0f, 31f, 900f, 50f]).LoadPct);
    }

    [Fact]
    public void Gpu_engine_bursts_are_averaged_instead_of_dropping_to_zero()
    {
        SensorInfo[] sensors = [new("D3D 3D", SensorKind.Load), new("D3D Copy", SensorKind.Load)];
        var map = GpuSensorMapper.Resolve(sensors);
        var engines = new GpuEngineSmoother();

        // In a game Windows books the 3D engine's busy time in bursts: 0 %, 190 %, 0 %, 170 % …
        // Without a driver figure, the averaging is what keeps it from showing 0 %.
        float[] reads = [0f, 190f, 0f, 170f, 180f];
        var shown = new double?[reads.Length];
        for (var k = 0; k < reads.Length; k++)
            shown[k] = TelemetryBuilder.BuildGpu("Arc", map, [reads[k], 1f], engines).LoadPct;
        Assert.Equal(1, shown[0]); // first read: nothing to average with yet (the copy engine at 1 %)
        Assert.All(shown.Skip(1), v => Assert.InRange(v!.Value, 60, 100));
        Assert.Equal(100, shown[^1]); // (0 + 170 + 180) / 3 capped at 100
    }

    [Fact]
    public void Ram_is_derived_from_total_and_available_bytes()
    {
        const ulong gib = 1024UL * 1024 * 1024;
        var ram = MemoryReader.FromBytes(32 * gib, 20 * gib);
        Assert.Equal(32768, ram.TotalMB);
        Assert.Equal(12288, ram.UsedMB);
        Assert.Equal(20480, ram.AvailableMB);
        Assert.Equal(37.5, ram.LoadPct);
    }

    [Fact]
    public void Sampler_reads_each_source_only_when_its_interval_is_due()
    {
        var hw = new CountingHardware();
        var ramReads = 0;
        var procs = new CountingProcesses();
        var sampler = new TelemetrySampler(hw,
            new SamplerOptions(true, true, true, HardwareMs: 1000, SystemMs: 2000, Processes: true, ProcessesMs: 2000),
            new SystemSources(() => { ramReads++; return new RamTelemetry(1, 1, 0, 100); }, null, null, procs));

        Assert.Equal(1000, sampler.BaseTickMs);
        for (var t = 0; t <= 4000; t += 1000) sampler.Sample(t, 0, 0);

        Assert.Equal(5, hw.CpuReads);
        Assert.Equal(3, ramReads); // t = 0, 2000, 4000
        Assert.Equal(3, procs.Reads);
    }

    [Fact]
    public void A_failing_source_becomes_null_without_breaking_the_others()
    {
        var errors = new List<string>();
        var sampler = new TelemetrySampler(new CountingHardware(),
            new SamplerOptions(true, false, true, 1000, 1000, Processes: true),
            new SystemSources(() => throw new InvalidOperationException("boom"), null, null, new CountingProcesses()),
            (source, _) => errors.Add(source));

        var frame = sampler.Sample(0, 0, 0);

        Assert.NotNull(frame.Cpu);
        Assert.Null(frame.Ram);
        Assert.NotNull(frame.Processes);
        Assert.Equal(["ram"], errors);
    }

    [Fact]
    public void Base_tick_is_the_gcd_of_enabled_intervals()
    {
        var sampler = new TelemetrySampler(new CountingHardware(),
            new SamplerOptions(true, false, false, 1500, 1000, Network: true, StorageNetworkMs: 1000, Processes: true, ProcessesMs: 2500),
            new SystemSources(() => new RamTelemetry(null, null, null, null), null, null, null));
        Assert.Equal(500, sampler.BaseTickMs);
    }

    private sealed class CountingProcesses : SystemInfo.IProcessSource
    {
        public int Reads;
        public ProcessesTelemetry Read(long nowMs) { Reads++; return new ProcessesTelemetry(0, null, []); }
    }

    [Fact]
    public void Disabled_modules_are_null_and_never_read()
    {
        var hw = new CountingHardware();
        var sampler = new TelemetrySampler(hw, new SamplerOptions(Cpu: true, Gpu: false, Ram: false, 1000, 1000),
            new SystemSources(() => throw new InvalidOperationException("RAM must not be read"), null, null, null));

        var frame = sampler.Sample(0, 0, 0);

        Assert.NotNull(frame.Cpu);
        Assert.Null(frame.Gpu);
        Assert.Null(frame.Ram);
        Assert.Null(frame.Storage);
        Assert.Null(frame.Network);
        Assert.Null(frame.Processes);
        Assert.Equal(0, hw.GpuReads);
    }

    [Fact]
    public void Status_explains_why_driver_sensors_are_missing()
    {
        var notElevated = new SensorEnvironment(true, IsElevated: false, PawnIoInstalled: true, "2.0");
        var noDriver = notElevated with { IsElevated = true, PawnIoInstalled = false };
        var cpu = new CpuTelemetry("x", 10, null, null, null, null, []);

        var a = SensorStatusEvaluator.Evaluate(new(notElevated, true, true, true, cpu, null, null, false));
        var b = SensorStatusEvaluator.Evaluate(new(noDriver, true, false, true, cpu, null, null, false));

        Assert.Equal(SensorStatus.Ok, a["cpu.loadPct"]);
        Assert.Equal(SensorStatus.RequiresAdmin, a["cpu.tempC"]);
        Assert.Equal(SensorStatus.DriverMissing, b["cpu.tempC"]);
        Assert.Equal(SensorStatus.Unavailable, a["gpu.loadPct"]);
        Assert.Equal(SensorStatus.Disabled, b["gpu.loadPct"]);
        Assert.Equal(SensorStatus.Unavailable, a["ram.usage"]);
    }

    [Fact]
    public void Prefers_the_nvidia_gpu_over_the_ryzen_igpu()
    {
        var index = GpuSensorMapper.SelectPrimary([
            new GpuCandidate(GpuVendor.Amd, "AMD Radeon(TM) Graphics", 512),
            new GpuCandidate(GpuVendor.Nvidia, "NVIDIA GeForce RTX 4070", 12282),
        ]);
        Assert.Equal(1, index);
    }

    private sealed class CountingHardware : IHardwareSensors
    {
        public int CpuReads, GpuReads;
        public void Open() { }
        public CpuTelemetry? ReadCpu() { CpuReads++; return new CpuTelemetry("cpu", 1, null, null, null, null, []); }
        public GpuTelemetry? ReadGpu() { GpuReads++; return null; }
        public bool GpuFound => false;
        public void Dispose() { }
    }
}
