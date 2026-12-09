using System.Diagnostics;
using System.Runtime.Versioning;
using DexPanel.Contracts;
using DexPanel.Monitoring.Sensors;

namespace DexPanel.Monitoring.SystemInfo;

public interface IStorageSource : IDisposable
{
    StorageTelemetry Read(long nowMs);
}

/// <summary>
/// Fixed drives: capacity from the volume itself (refreshed every 10 s), throughput and active
/// time from the Windows "LogicalDisk" performance counters (every tick).
/// </summary>
public sealed class StorageReader(int maxGapMs) : IStorageSource
{
    private const int CapacityRefreshMs = 10_000;
    private const double BytesPerGB = 1024d * 1024 * 1024;

    private readonly Dictionary<string, DiskCounters?> _counters = new(StringComparer.OrdinalIgnoreCase);
    private DriveTelemetry[] _capacity = [];
    private long _lastCapacityMs = long.MinValue / 2;
    private long _lastCounterMs = long.MinValue / 2;

    public StorageTelemetry Read(long nowMs)
    {
        if (nowMs - _lastCapacityMs >= CapacityRefreshMs)
        {
            _capacity = ReadCapacity();
            _lastCapacityMs = nowMs;
            SyncCounters();
        }

        // Performance counters compute rates since their previous read. After a long pause
        // (no client connected) that would be a long-term average, so discard that first read.
        var fresh = nowMs - _lastCounterMs <= maxGapMs;
        _lastCounterMs = nowMs;

        var drives = new DriveTelemetry[_capacity.Length];
        for (var i = 0; i < drives.Length; i++)
        {
            var d = _capacity[i];
            var c = _counters.GetValueOrDefault(d.Name);
            var (read, write, active) = c?.Next() ?? (null, null, null);
            drives[i] = fresh
                ? d with { ReadBps = read, WriteBps = write, ActivePct = active }
                : d;
        }
        return new StorageTelemetry(drives);
    }

    public void Dispose()
    {
        foreach (var c in _counters.Values) c?.Dispose();
        _counters.Clear();
    }

    private static DriveTelemetry[] ReadCapacity()
    {
        var list = new List<DriveTelemetry>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady || drive.TotalSize <= 0) continue;
                var total = drive.TotalSize;
                var free = drive.TotalFreeSpace;
                var name = drive.Name.TrimEnd('\\', '/');
                if (name.Length == 0) name = drive.Name;
                list.Add(new DriveTelemetry(
                    name,
                    string.IsNullOrWhiteSpace(drive.VolumeLabel) ? null : drive.VolumeLabel,
                    drive.DriveFormat,
                    SensorRounding.Round1(total / BytesPerGB),
                    SensorRounding.Round1((total - free) / BytesPerGB),
                    SensorRounding.Round1(free / BytesPerGB),
                    total > 0 ? SensorRounding.Round1((total - free) * 100.0 / total) : null,
                    null, null, null));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Drive disappeared or is locked (e.g. BitLocker): skip it rather than guess.
            }
        }
        return [.. list.OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)];
    }

    private void SyncCounters()
    {
        var names = _capacity.Select(d => d.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var gone in _counters.Keys.Where(k => !names.Contains(k)).ToList())
        {
            _counters[gone]?.Dispose();
            _counters.Remove(gone);
        }
        foreach (var name in names.Where(n => !_counters.ContainsKey(n)))
            _counters[name] = OperatingSystem.IsWindows() ? DiskCounters.TryCreate(name) : null;
    }

    /// <summary>LogicalDisk counters for one volume ("C:"). Null values on the first read.</summary>
    private sealed class DiskCounters : IDisposable
    {
        private readonly PerformanceCounter _read;
        private readonly PerformanceCounter _write;
        private readonly PerformanceCounter _idle;
        private bool _primed;

        [SupportedOSPlatform("windows")]
        private DiskCounters(string instance)
        {
            _read = new PerformanceCounter("LogicalDisk", "Disk Read Bytes/sec", instance, readOnly: true);
            _write = new PerformanceCounter("LogicalDisk", "Disk Write Bytes/sec", instance, readOnly: true);
            _idle = new PerformanceCounter("LogicalDisk", "% Idle Time", instance, readOnly: true);
        }

        [SupportedOSPlatform("windows")]
        public static DiskCounters? TryCreate(string instance)
        {
            try
            {
                var c = new DiskCounters(instance);
                c.Next(); // prime: rate counters need two reads
                return c;
            }
            catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            {
                return null; // counter category missing/disabled: report null, never a fake 0
            }
        }

        public (double? Read, double? Write, double? Active) Next()
        {
            try
            {
                if (!OperatingSystem.IsWindows()) return (null, null, null);
                var r = _read.NextValue();
                var w = _write.NextValue();
                var idle = _idle.NextValue();
                if (!_primed) { _primed = true; return (null, null, null); }
                return (
                    SensorRounding.Round1(Math.Max(0, r)),
                    SensorRounding.Round1(Math.Max(0, w)),
                    SensorRounding.Round1(Math.Clamp(100 - idle, 0, 100)));
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                return (null, null, null);
            }
        }

        public void Dispose()
        {
            _read.Dispose();
            _write.Dispose();
            _idle.Dispose();
        }
    }
}
