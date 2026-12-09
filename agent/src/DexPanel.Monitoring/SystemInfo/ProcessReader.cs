using System.ComponentModel;
using System.Diagnostics;
using DexPanel.Contracts;
using DexPanel.Monitoring.Sensors;

namespace DexPanel.Monitoring.SystemInfo;

public interface IProcessSource
{
    ProcessesTelemetry Read(long nowMs);
}

/// <param name="CpuTicks">Total processor time in 100 ns ticks; null when access is denied.</param>
public readonly record struct ProcessSample(int Pid, string Name, long? CpuTicks, long WorkingSetBytes);

/// <summary>
/// Top processes by CPU and memory. CPU usage is the processor-time delta between two samples,
/// normalised to all logical CPUs (100 % = every core busy), the same scale Task Manager uses.
/// </summary>
public sealed class ProcessReader(int maxGapMs, int topN = 5) : IProcessSource
{
    private Dictionary<int, long> _previous = [];
    private long _previousMs = long.MinValue / 2;

    public ProcessesTelemetry Read(long nowMs)
    {
        var samples = Snapshot();
        var elapsed = nowMs - _previousMs;
        var hasBaseline = _previous.Count > 0 && elapsed > 0 && elapsed <= maxGapMs;

        var result = ProcessAggregator.Aggregate(samples, hasBaseline ? _previous : null, elapsed, Environment.ProcessorCount, topN);

        var next = new Dictionary<int, long>(samples.Count);
        foreach (var s in samples)
        {
            if (s.CpuTicks is { } t) next[s.Pid] = t;
        }
        _previous = next;
        _previousMs = nowMs;
        return result;
    }

    private static List<ProcessSample> Snapshot()
    {
        var processes = Process.GetProcesses();
        var list = new List<ProcessSample>(processes.Length);
        foreach (var p in processes)
        {
            try
            {
                if (p.Id == 0) continue; // "Idle" pseudo-process
                long? cpu;
                try { cpu = p.TotalProcessorTime.Ticks; }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException) { cpu = null; }

                list.Add(new ProcessSample(p.Id, p.ProcessName, cpu, p.WorkingSet64));
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
            {
                // Exited while we were looking at it.
            }
            finally
            {
                p.Dispose();
            }
        }
        return list;
    }
}

public static class ProcessAggregator
{
    private const double BytesPerMB = 1024 * 1024;

    /// <param name="previousCpuTicks">CPU ticks per PID from the last sample, or null for "no baseline".</param>
    public static ProcessesTelemetry Aggregate(
        IReadOnlyList<ProcessSample> samples,
        IReadOnlyDictionary<int, long>? previousCpuTicks,
        long elapsedMs,
        int processorCount,
        int topN)
    {
        var groups = new Dictionary<string, (int Count, double CpuTicks, bool CpuKnown, long Memory)>(StringComparer.OrdinalIgnoreCase);
        // Only meaningful with a baseline; clamp so a huge first-sample gap can't overflow.
        var capacityTicks = Math.Clamp(elapsedMs, 1, 3_600_000) * (double)TimeSpan.TicksPerMillisecond * Math.Max(1, processorCount);

        foreach (var s in samples)
        {
            double delta = 0;
            var known = false;
            if (previousCpuTicks is not null && s.CpuTicks is { } now)
            {
                known = true;
                // A process that started since the last sample contributes from the next interval on.
                if (previousCpuTicks.TryGetValue(s.Pid, out var before) && now >= before) delta = now - before;
            }

            groups.TryGetValue(s.Name, out var g);
            groups[s.Name] = (g.Count + 1, g.CpuTicks + delta, g.CpuKnown || known, g.Memory + s.WorkingSetBytes);
        }

        var entries = groups.Select(kv => new ProcessEntry(
                kv.Key,
                kv.Value.Count,
                kv.Value.CpuKnown ? SensorRounding.Round1(Math.Min(100, kv.Value.CpuTicks * 100.0 / capacityTicks)) : null,
                SensorRounding.Round1(kv.Value.Memory / BytesPerMB) ?? 0))
            .ToList();

        IReadOnlyList<ProcessEntry>? byCpu = previousCpuTicks is null
            ? null
            : [.. entries.Where(e => e.CpuPct is not null)
                .OrderByDescending(e => e.CpuPct).ThenByDescending(e => e.MemoryMB).Take(topN)];

        IReadOnlyList<ProcessEntry> byMemory = [.. entries.OrderByDescending(e => e.MemoryMB).Take(topN)];

        return new ProcessesTelemetry(samples.Count, byCpu, byMemory);
    }
}
