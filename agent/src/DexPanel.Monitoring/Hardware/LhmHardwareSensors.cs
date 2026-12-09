using System.Globalization;
using System.Runtime.Versioning;
using System.Text;
using DexPanel.Contracts;
using DexPanel.Monitoring.Sensors;
using LibreHardwareMonitor.Hardware;

namespace DexPanel.Monitoring.Hardware;

/// <summary>
/// LibreHardwareMonitor adapter. Sensors are resolved once; each tick only calls Update() on the
/// two hardware nodes we use and reads the mapped sensor values into a reused buffer.
/// </summary>
[SupportedOSPlatform("windows")]
/// <param name="cpuFanSensor">"auto" (learn it) or a fan name from --dump-sensors.</param>
/// <param name="fanMemoryPath">Where the learned CPU fan is remembered between restarts; null = not remembered.</param>
public sealed class LhmHardwareSensors(bool cpuEnabled, bool gpuEnabled, string? cpuFanSensor = null, string? fanMemoryPath = null) : IHardwareSensors
{
    private Computer? _computer;

    private IHardware? _cpu;
    private ISensor[] _cpuSensors = [];
    private float?[] _cpuValues = [];
    private CpuSensorMap? _cpuMap;

    private IHardware? _gpu;
    private ISensor[] _gpuSensors = [];
    private float?[] _gpuValues = [];
    private GpuSensorMap? _gpuMap;
    private readonly GpuEngineSmoother _gpuEngines = new();

    // CPU fan, from the motherboard's monitoring chip (needs the PawnIO driver, like CPU temperature).
    private IHardware[] _fanHardware = []; // motherboard monitoring chips and liquid coolers (AIO) seen over USB
    private ISensor[] _fanSensors = [];
    private FanInfo[] _fans = [];
    private double?[] _fanValues = [];
    private ISensor? _cpuFan;
    private FanLearner? _learner;

    public bool GpuFound => _gpu is not null;

    public void Open()
    {
        // Controllers: AIO liquid coolers and fan hubs on USB (NZXT Kraken, Corsair, Aquacomputer…),
        // whose fans and pump the motherboard often can't see.
        _computer = new Computer { IsCpuEnabled = cpuEnabled, IsGpuEnabled = gpuEnabled, IsMotherboardEnabled = cpuEnabled, IsControllerEnabled = cpuEnabled };
        _computer.Open();

        _cpu = _computer.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu);
        _gpu = SelectGpu(_computer.Hardware);
        _fanHardware = [.. _computer.Hardware
            .Where(h => h.HardwareType is HardwareType.Motherboard or HardwareType.Cooler or HardwareType.EmbeddedController)
            .SelectMany(h => h.SubHardware.Prepend(h))];

        // Two updates: some sensors (loads, effective clocks) only appear or report after a delta.
        for (var pass = 0; pass < 2; pass++)
        {
            _cpu?.Update();
            _gpu?.Update();
            foreach (var h in _fanHardware) h.Update();
            if (pass == 0) Thread.Sleep(500);
        }

        if (_fanHardware.Length > 0)
        {
            var fans = new List<(ISensor Sensor, FanInfo Info)>();
            foreach (var chip in _fanHardware)
                foreach (var s in chip.Sensors.Where(s => s.SensorType == SensorType.Fan).OrderBy(s => s.Index))
                    fans.Add((s, new FanInfo(s.Name, chip.Name, s.Value is { } v && float.IsFinite(v) ? v : null)));
            _fanSensors = [.. fans.Select(f => f.Sensor)];
            _fans = [.. fans.Select(f => f.Info)];
            _fanValues = new double?[_fans.Length];
            foreach (var s in _fanSensors) s.ValuesTimeWindow = TimeSpan.Zero;

            if (_fans.Length == 0) _fanHardware = []; // nothing to read each tick
            else if (!string.IsNullOrWhiteSpace(cpuFanSensor) && !cpuFanSensor.Equals("auto", StringComparison.OrdinalIgnoreCase))
            {
                var i = FanSensorMapper.SelectCpuFan(_fans, cpuFanSensor);
                _cpuFan = i >= 0 ? _fanSensors[i] : null;
            }
            else
            {
                // Learned before? Otherwise watch which fan follows the CPU temperature.
                var remembered = ReadMemory();
                _cpuFan = _fanSensors.FirstOrDefault(s => s.Identifier.ToString() == remembered);
                if (_cpuFan is null) _learner = new FanLearner(_fans);
            }
        }

        if (_cpu is not null)
        {
            _cpuSensors = Flatten(_cpu);
            _cpuValues = new float?[_cpuSensors.Length];
            _cpuMap = CpuSensorMapper.Resolve(Describe(_cpuSensors));
        }

        if (_gpu is not null)
        {
            _gpuSensors = Flatten(_gpu);
            _gpuValues = new float?[_gpuSensors.Length];
            _gpuMap = GpuSensorMapper.Resolve(Describe(_gpuSensors));
        }

        // LibreHardwareMonitor keeps a value history per sensor unless told not to.
        // We keep history on the phone instead, so switch it off to keep memory flat.
        foreach (var s in _cpuSensors.Concat(_gpuSensors)) s.ValuesTimeWindow = TimeSpan.Zero;
    }

    public CpuTelemetry? ReadCpu()
    {
        if (_cpu is null || _cpuMap is null) return null;
        UpdateTree(_cpu);
        Fill(_cpuSensors, _cpuValues);
        var cpu = TelemetryBuilder.BuildCpu(_cpu.Name, _cpuMap, _cpuValues);
        if (_fanHardware.Length == 0) return cpu with { FanState = FanStates.None };
        foreach (var h in _fanHardware) h.Update();

        if (_cpuFan is null && _learner is not null)
        {
            for (var i = 0; i < _fanSensors.Length; i++)
                _fanValues[i] = _fanSensors[i].Value is { } v && float.IsFinite(v) && v >= 0 ? v : null;
            if (_learner.Add(cpu.TempC, _fanValues))
            {
                _cpuFan = _fanSensors[_learner.Found];
                _learner = null;
                WriteMemory(_cpuFan.Identifier.ToString());
            }
        }
        if (_cpuFan is null)
            return cpu with { FanState = _learner is null ? FanStates.None : _learner.NoneFollows ? FanStates.Unreported : FanStates.Learning };
        return cpu with { FanRpm = _cpuFan.Value is { } rpm && float.IsFinite(rpm) && rpm >= 0 ? Math.Round(rpm) : null };
    }

    public GpuTelemetry? ReadGpu()
    {
        if (_gpu is null || _gpuMap is null) return null;
        UpdateTree(_gpu);
        Fill(_gpuSensors, _gpuValues);
        return TelemetryBuilder.BuildGpu(_gpu.Name, _gpuMap, _gpuValues, _gpuEngines);
    }

    private string? ReadMemory()
    {
        try { return fanMemoryPath is not null && File.Exists(fanMemoryPath) ? File.ReadAllText(fanMemoryPath).Trim() : null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    private void WriteMemory(string identifier)
    {
        if (fanMemoryPath is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(fanMemoryPath)!);
            File.WriteAllText(fanMemoryPath, identifier);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public void Dispose()
    {
        _computer?.Close();
        _computer = null;
    }

    /// <summary>Human-readable report of every sensor and how DexPanel maps it (for --dump-sensors).</summary>
    public static string DumpAll(SensorEnvironment env, string? cpuFanSensor = null)
    {
        var sb = new StringBuilder();
        var inv = CultureInfo.InvariantCulture;
        sb.AppendLine(inv, $"Windows: {env.IsWindows}   Elevated: {env.IsElevated}   PawnIO installed: {env.PawnIoInstalled} {env.PawnIoVersion}");
        sb.AppendLine();

        var computer = new Computer { IsCpuEnabled = true, IsGpuEnabled = true, IsMemoryEnabled = true, IsMotherboardEnabled = true, IsControllerEnabled = true };
        try
        {
            computer.Open();
            for (var pass = 0; pass < 2; pass++)
            {
                foreach (var h in computer.Hardware) UpdateTree(h);
                if (pass == 0) Thread.Sleep(1000);
            }

            foreach (var h in computer.Hardware) DumpHardware(sb, h, 0);
        }
        finally
        {
            computer.Close();
        }

        // Mapping, using the same code path as the running agent.
        using var mapped = new LhmHardwareSensors(true, true, cpuFanSensor,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "DexPanel", "cpu-fan.txt"));
        mapped.Open();
        sb.AppendLine("== DexPanel mapping ==");
        sb.AppendLine(inv, $"CPU hardware: {mapped._cpu?.Name ?? "(none)"}");
        if (mapped._cpuMap is { } cm)
        {
            sb.AppendLine(inv, $"  loadPct      <- {Name(mapped._cpuSensors, cm.TotalLoad)}");
            sb.AppendLine(inv, $"  tempC        <- {Name(mapped._cpuSensors, cm.Temperature)}");
            sb.AppendLine(inv, $"  powerW       <- {Name(mapped._cpuSensors, cm.Power)}");
            sb.AppendLine(inv, $"  avgClock     <- {Name(mapped._cpuSensors, cm.AverageClock)} (fallback)");
            sb.AppendLine(inv, $"  cores        <- {cm.Cores.Count} cores, {cm.Cores.Sum(c => c.ThreadLoads.Length)} thread-load sensors, {cm.Cores.Count(c => c.Clock >= 0)} clock sensors");
            foreach (var core in cm.Cores.Take(2))
                sb.AppendLine(inv, $"    core {core.Index}: load <- {string.Join(" + ", core.ThreadLoads.Select(i => $"\"{mapped._cpuSensors[i].Name}\""))}, clock <- {Name(mapped._cpuSensors, core.EffectiveClock)}, peak <- {Name(mapped._cpuSensors, core.Clock)}");
        }
        sb.AppendLine(inv, $"Fans: {(mapped._fans.Length == 0 ? "(none readable)" : string.Join(", ", mapped._fans.Select(f => $"\"{f.Name}\" ({f.Chip}) = {(f.Rpm is { } r ? $"{r:0} RPM" : "null")}")))}");
        sb.AppendLine(inv, $"  cpuFanRpm    <- {(mapped._cpuFan is { } fan ? $"\"{fan.Name}\" = {Fmt(fan.Value)}" : mapped._learner is not null ? "(learning: the fan that speeds up with CPU temperature)" : "(not found)")}");
        sb.AppendLine(inv, $"GPU hardware: {mapped._gpu?.Name ?? "(none)"}");
        if (mapped._gpuMap is { } gm)
        {
            var loadSource = gm.EngineLoads is { Count: > 0 } engines
                ? $"{Name(mapped._gpuSensors, gm.Load)} (driver), else busiest of {string.Join(", ", engines.Select(e => Name(mapped._gpuSensors, e)))} (Windows, averaged over 3 reads)"
                : Name(mapped._gpuSensors, gm.Load);
            sb.AppendLine(inv, $"  loadPct      <- {loadSource}");
            sb.AppendLine(inv, $"  tempC        <- {Name(mapped._gpuSensors, gm.Temperature)}");
            sb.AppendLine(inv, $"  hotspotC     <- {Name(mapped._gpuSensors, gm.Hotspot)}");
            sb.AppendLine(inv, $"  vramUsedMB   <- {Name(mapped._gpuSensors, gm.VramUsed)}");
            sb.AppendLine(inv, $"  vramTotalMB  <- {Name(mapped._gpuSensors, gm.VramTotal)}");
            sb.AppendLine(inv, $"  coreClockMHz <- {Name(mapped._gpuSensors, gm.CoreClock)}");
            sb.AppendLine(inv, $"  memClockMHz  <- {Name(mapped._gpuSensors, gm.MemoryClock)}");
            sb.AppendLine(inv, $"  powerW       <- {Name(mapped._gpuSensors, gm.Power)}");
        }
        return sb.ToString();

        static string Name(ISensor[] s, int i) =>
            i >= 0 ? $"{s[i].SensorType} \"{s[i].Name}\" = {Fmt(s[i].Value)}" : "(not found)";
    }

    // ── helpers ──

    private static void DumpHardware(StringBuilder sb, IHardware h, int depth)
    {
        var inv = CultureInfo.InvariantCulture;
        var pad = new string(' ', depth * 2);
        sb.AppendLine(inv, $"{pad}[{h.HardwareType}] {h.Name}  ({h.Identifier})");
        foreach (var s in h.Sensors.OrderBy(s => s.SensorType).ThenBy(s => s.Index))
            sb.AppendLine(inv, $"{pad}  {s.SensorType,-12} {s.Name,-34} {Fmt(s.Value),10}   {s.Identifier}");
        foreach (var sub in h.SubHardware) DumpHardware(sb, sub, depth + 1);
        sb.AppendLine();
    }

    private static string Fmt(float? v) => v?.ToString("0.###", CultureInfo.InvariantCulture) ?? "null";

    private static IHardware? SelectGpu(IList<IHardware> hardware)
    {
        var gpus = hardware.Where(h => h.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel).ToList();
        if (gpus.Count == 0) return null;

        var candidates = gpus.Select(g =>
        {
            g.Update();
            var total = g.Sensors.FirstOrDefault(s => s.SensorType == SensorType.SmallData &&
                (s.Name.Equals("GPU Memory Total", StringComparison.OrdinalIgnoreCase) ||
                 s.Name.Equals("D3D Dedicated Memory Total", StringComparison.OrdinalIgnoreCase)))?.Value;
            var vendor = g.HardwareType switch
            {
                HardwareType.GpuNvidia => GpuVendor.Nvidia,
                HardwareType.GpuAmd => GpuVendor.Amd,
                _ => GpuVendor.Intel,
            };
            return new GpuCandidate(vendor, g.Name, total);
        }).ToList();

        var index = GpuSensorMapper.SelectPrimary(candidates);
        return index >= 0 ? gpus[index] : null;
    }

    private static void UpdateTree(IHardware h)
    {
        h.Update();
        foreach (var sub in h.SubHardware) UpdateTree(sub);
    }

    private static ISensor[] Flatten(IHardware h)
    {
        var list = new List<ISensor>(h.Sensors);
        foreach (var sub in h.SubHardware) list.AddRange(Flatten(sub));
        return [.. list];
    }

    private static SensorInfo[] Describe(ISensor[] sensors) =>
        [.. sensors.Select(s => new SensorInfo(s.Name, Kind(s.SensorType)))];

    private static SensorKind Kind(SensorType t) => t switch
    {
        SensorType.Load => SensorKind.Load,
        SensorType.Temperature => SensorKind.Temperature,
        SensorType.Clock => SensorKind.Clock,
        SensorType.Power => SensorKind.Power,
        SensorType.SmallData => SensorKind.SmallData,
        SensorType.Data => SensorKind.Data,
        _ => SensorKind.Other,
    };

    private static void Fill(ISensor[] sensors, float?[] values)
    {
        for (var i = 0; i < sensors.Length; i++) values[i] = sensors[i].Value;
    }
}
