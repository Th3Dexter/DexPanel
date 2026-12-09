using DexPanel.Contracts;

namespace DexPanel.Monitoring.Sensors;

/// <summary>
/// Explains every metric: available, or why not. Evaluated from the first real reading, so a
/// sensor that exists but never reports a value is not claimed to be available.
/// </summary>
public static class SensorStatusEvaluator
{
    public sealed record Input(
        SensorEnvironment Env,
        bool CpuEnabled, bool GpuEnabled, bool RamEnabled,
        CpuTelemetry? Cpu, GpuTelemetry? Gpu, RamTelemetry? Ram,
        bool GpuFound,
        bool StorageEnabled = false, bool NetworkEnabled = false, bool ProcessesEnabled = false,
        StorageTelemetry? Storage = null, NetworkTelemetry? Network = null, ProcessesTelemetry? Processes = null);

    public static Dictionary<string, string> Evaluate(Input i)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);

        // CPU: total/per-core load come from the OS; temperature, clocks and power need
        // low-level access (administrator + PawnIO driver) on Ryzen.
        Put(d, "cpu.loadPct", i.CpuEnabled, i.Env, i.Cpu?.LoadPct, driverBacked: false);
        Put(d, "cpu.coreLoads", i.CpuEnabled, i.Env, i.Cpu?.Cores.Any(c => c.LoadPct is not null) == true ? 1 : null, driverBacked: false);
        Put(d, "cpu.tempC", i.CpuEnabled, i.Env, i.Cpu?.TempC, driverBacked: true);
        Put(d, "cpu.clockMHz", i.CpuEnabled, i.Env, i.Cpu?.ClockMHz, driverBacked: true);
        Put(d, "cpu.powerW", i.CpuEnabled, i.Env, i.Cpu?.PowerW, driverBacked: true);
        Put(d, "cpu.fanRpm", i.CpuEnabled, i.Env, i.Cpu?.FanRpm, driverBacked: true);

        // GPU: NVIDIA sensors come from the vendor driver (NVAPI/NVML) and need no elevation.
        var g = i.GpuFound ? i.Gpu : null;
        Put(d, "gpu.loadPct", i.GpuEnabled, i.Env, g?.LoadPct, driverBacked: false);
        Put(d, "gpu.tempC", i.GpuEnabled, i.Env, g?.TempC, driverBacked: false);
        Put(d, "gpu.hotspotC", i.GpuEnabled, i.Env, g?.HotspotC, driverBacked: false);
        Put(d, "gpu.vram", i.GpuEnabled, i.Env, g?.VramUsedMB is not null && g.VramTotalMB is not null ? 1 : null, driverBacked: false);
        Put(d, "gpu.coreClockMHz", i.GpuEnabled, i.Env, g?.CoreClockMHz, driverBacked: false);
        Put(d, "gpu.memoryClockMHz", i.GpuEnabled, i.Env, g?.MemoryClockMHz, driverBacked: false);
        Put(d, "gpu.powerW", i.GpuEnabled, i.Env, g?.PowerW, driverBacked: false);

        Put(d, "ram.usage", i.RamEnabled, i.Env, i.Ram?.TotalMB, driverBacked: false);

        // Storage capacity, network and processes use portable .NET APIs; disk throughput and
        // active time come from Windows performance counters.
        var drives = i.Storage?.Drives ?? [];
        Put(d, "storage.capacity", i.StorageEnabled, i.Env, drives.Any(x => x.TotalGB is not null) ? 1 : null, false, windowsOnly: false);
        Put(d, "storage.throughput", i.StorageEnabled, i.Env, drives.Any(x => x.ReadBps is not null) ? 1 : null, false);
        Put(d, "storage.activeTime", i.StorageEnabled, i.Env, drives.Any(x => x.ActivePct is not null) ? 1 : null, false);
        Put(d, "network.throughput", i.NetworkEnabled, i.Env, i.Network?.DownloadBps, false, windowsOnly: false);
        Put(d, "processes.memory", i.ProcessesEnabled, i.Env, i.Processes?.ByMemory.Count > 0 ? 1 : null, false, windowsOnly: false);
        Put(d, "processes.cpu", i.ProcessesEnabled, i.Env, i.Processes?.ByCpu?.Count > 0 ? 1 : null, false, windowsOnly: false);
        return d;
    }

    private static void Put(Dictionary<string, string> d, string key, bool enabled, SensorEnvironment env, double? value, bool driverBacked, bool windowsOnly = true)
    {
        d[key] =
            !enabled ? SensorStatus.Disabled
            : windowsOnly && !env.IsWindows ? SensorStatus.Unsupported
            : value is not null ? SensorStatus.Ok
            : driverBacked && !env.IsElevated ? SensorStatus.RequiresAdmin
            : driverBacked && !env.PawnIoInstalled ? SensorStatus.DriverMissing
            : SensorStatus.Unavailable;
    }
}
