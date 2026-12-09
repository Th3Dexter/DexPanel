using DexPanel.Contracts;
using DexPanel.Monitoring.Hardware;
using DexPanel.Monitoring.Sensors;
using DexPanel.Monitoring.SystemInfo;

namespace DexPanel.Monitoring.Pipeline;

public sealed record SamplerOptions(
    bool Cpu, bool Gpu, bool Ram, int HardwareMs, int SystemMs,
    bool Storage = false, bool Network = false, bool Processes = false,
    int StorageNetworkMs = 1000, int ProcessesMs = 2000,
    string? PingTarget = null);

/// <summary>Non-hardware data sources. Defaults are the real readers; tests inject fakes.</summary>
public sealed record SystemSources(
    Func<RamTelemetry> ReadRam,
    IStorageSource? Storage,
    INetworkSource? Network,
    IProcessSource? Processes);

/// <summary>
/// Produces telemetry frames on a single base tick. Each source is read only when its own
/// interval is due; otherwise its last value is reused, so no sensor is polled more often than configured.
/// </summary>
public sealed class TelemetrySampler : IDisposable
{
    private readonly IHardwareSensors _hardware;
    private readonly SamplerOptions _o;
    private readonly SystemSources _sources;
    private readonly Action<string, Exception>? _onSourceError;

    private CpuTelemetry? _cpu;
    private GpuTelemetry? _gpu;
    private RamTelemetry? _ram;
    private StorageTelemetry? _storage;
    private NetworkTelemetry? _network;
    private ProcessesTelemetry? _processes;

    private long _lastHardwareMs = long.MinValue / 2;
    private long _lastSystemMs = long.MinValue / 2;
    private long _lastIoMs = long.MinValue / 2;
    private long _lastProcessesMs = long.MinValue / 2;
    private long _seq;

    /// <param name="onSourceError">Called when one source throws; that source's values become null
    /// for this sample while every other source still reports.</param>
    public TelemetrySampler(IHardwareSensors hardware, SamplerOptions options, SystemSources? sources = null,
        Action<string, Exception>? onSourceError = null)
    {
        _hardware = hardware;
        _o = options;
        _onSourceError = onSourceError;
        _sources = sources ?? new SystemSources(
            MemoryReader.Read,
            options.Storage ? new StorageReader(MaxGap(options.StorageNetworkMs)) : null,
            options.Network ? new NetworkReader(MaxGap(options.StorageNetworkMs), options.PingTarget) : null,
            options.Processes ? new ProcessReader(MaxGap(options.ProcessesMs), topN: 15) : null);
    }

    /// <summary>Greatest common divisor of the active intervals (minimum 250 ms).</summary>
    public int BaseTickMs
    {
        get
        {
            var g = 0;
            if (_o.Cpu || _o.Gpu) g = Gcd(g, _o.HardwareMs);
            if (_o.Ram) g = Gcd(g, _o.SystemMs);
            if (_o.Storage || _o.Network) g = Gcd(g, _o.StorageNetworkMs);
            if (_o.Processes) g = Gcd(g, _o.ProcessesMs);
            return Math.Max(250, g == 0 ? 1000 : g);
        }
    }

    /// <summary>Reads whatever is due at <paramref name="nowMs"/> (monotonic) and returns a full frame.</summary>
    public TelemetryMessage Sample(long nowMs, long unixTimeMs, long systemUptimeSeconds)
    {
        if ((_o.Cpu || _o.Gpu) && IsDue(ref _lastHardwareMs, nowMs, _o.HardwareMs))
        {
            if (_o.Cpu) _cpu = Safe("cpu", _hardware.ReadCpu);
            if (_o.Gpu) _gpu = Safe("gpu", _hardware.ReadGpu);
        }

        if (_o.Ram && IsDue(ref _lastSystemMs, nowMs, _o.SystemMs))
            _ram = Safe("ram", _sources.ReadRam);

        if ((_o.Storage || _o.Network) && IsDue(ref _lastIoMs, nowMs, _o.StorageNetworkMs))
        {
            if (_o.Storage) _storage = Safe("storage", () => _sources.Storage?.Read(nowMs));
            if (_o.Network) _network = Safe("network", () => _sources.Network?.Read(nowMs));
        }

        if (_o.Processes && IsDue(ref _lastProcessesMs, nowMs, _o.ProcessesMs))
            _processes = Safe("processes", () => _sources.Processes?.Read(nowMs));

        return TelemetryMessage.Create(++_seq, unixTimeMs, systemUptimeSeconds,
            _o.Cpu ? _cpu : null,
            _o.Gpu ? _gpu : null,
            _o.Ram ? _ram : null,
            _o.Storage ? _storage : null,
            _o.Network ? _network : null,
            _o.Processes ? _processes : null);
    }

    /// <summary>Availability of each metric, based on real samples.</summary>
    public Dictionary<string, string> EvaluateStatus(SensorEnvironment env) =>
        SensorStatusEvaluator.Evaluate(new SensorStatusEvaluator.Input(
            env, _o.Cpu, _o.Gpu, _o.Ram, _cpu, _gpu, _ram, _hardware.GpuFound,
            _o.Storage, _o.Network, _o.Processes, _storage, _network, _processes));

    public void Dispose()
    {
        _sources.Storage?.Dispose();
        _sources.Network?.Dispose();
    }

    private T? Safe<T>(string source, Func<T?> read) where T : class
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _onSourceError?.Invoke(source, ex);
            return null;
        }
    }

    /// <summary>A sample older than three intervals is too stale to compute a rate from.</summary>
    private static int MaxGap(int intervalMs) => intervalMs * 3;

    // Allow a small early margin so timer jitter doesn't skip a whole interval.
    private static bool IsDue(ref long last, long now, int intervalMs)
    {
        if (now - last < intervalMs - 50) return false;
        last = now;
        return true;
    }

    private static int Gcd(int a, int b)
    {
        while (b != 0) (a, b) = (b, a % b);
        return a;
    }
}
