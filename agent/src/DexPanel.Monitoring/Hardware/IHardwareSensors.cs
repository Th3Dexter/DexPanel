using DexPanel.Contracts;

namespace DexPanel.Monitoring.Hardware;

/// <summary>
/// CPU/GPU sensor access. Not thread-safe: the telemetry pipeline is the only caller.
/// </summary>
public interface IHardwareSensors : IDisposable
{
    /// <summary>Opens the hardware library and resolves which sensors feed which metric.</summary>
    void Open();

    /// <summary>Null when the CPU module is disabled or no CPU hardware was found.</summary>
    CpuTelemetry? ReadCpu();

    /// <summary>Null when the GPU module is disabled or no GPU was found.</summary>
    GpuTelemetry? ReadGpu();

    bool GpuFound { get; }
}

/// <summary>Used when not running on Windows: every hardware metric is reported unavailable.</summary>
public sealed class UnsupportedHardwareSensors : IHardwareSensors
{
    public void Open() { }
    public CpuTelemetry? ReadCpu() => null;
    public GpuTelemetry? ReadGpu() => null;
    public bool GpuFound => false;
    public void Dispose() { }
}
