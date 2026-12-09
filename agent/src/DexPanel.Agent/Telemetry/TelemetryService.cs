using System.Text.Json;
using DexPanel.Agent.Configuration;
using DexPanel.Agent.WebSockets;
using DexPanel.Contracts;
using DexPanel.Monitoring.Hardware;
using DexPanel.Monitoring.Pipeline;

namespace DexPanel.Agent.Telemetry;

/// <summary>
/// The single monitoring pipeline. One timer, one sampler, one serialization per tick shared
/// by every client. While no client is connected, no sensors are polled at all.
/// </summary>
public sealed class TelemetryService(
    AgentOptions options,
    ConnectionManager connections,
    TelemetryState state,
    DexPanel.Agent.Hardware.PowerPeaks peaks,
    DexPanel.Agent.Hardware.GameTracker games,
    ILogger<TelemetryService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var env = SensorEnvironmentProbe.Detect();
        var m = options.Modules;
        var iv = options.Intervals;
        var samplerOptions = new SamplerOptions(
            m.Cpu, m.Gpu, m.Ram, iv.HardwareMs, iv.SystemMs,
            m.Storage, m.Network, m.Processes, iv.StorageNetworkMs, iv.ProcessesMs, options.PingTarget);

        using var hardware = await Task.Run(() => OpenHardware(m.Cpu, m.Gpu), stoppingToken).ConfigureAwait(false);
        var reportedErrors = new HashSet<string>(StringComparer.Ordinal);
        using var sampler = new TelemetrySampler(hardware, samplerOptions, sources: null, onSourceError: (source, ex) =>
        {
            // One log line per failing source, not one per second.
            if (reportedErrors.Add(source)) Log.SourceFailed(logger, source, ex.GetType().Name, ex.Message);
        });

        // Warm up at the normal pace: speeds and process CPU need two samples close together.
        // (The very first sample can take seconds on Windows — creating performance counters is
        // slow — which would make the second one look like a stale gap.)
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(sampler.BaseTickMs));
        var warmupUntil = System.Environment.TickCount64 + 2 * Math.Min(5_000,
            new[] { iv.HardwareMs, iv.SystemMs, iv.StorageNetworkMs, iv.ProcessesMs }.Max()) + 500;
        Sample(sampler, broadcast: false);
        while (System.Environment.TickCount64 < warmupUntil && await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            Sample(sampler, broadcast: false);

        var status = sampler.EvaluateStatus(env);
        state.SetStatus(env, status);
        LogStatus(env, status);

        var ticks = 0;
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                // Idle: nothing to show, nothing to poll — unless a game is being tested (for the
                // DexPanel app's Overview, with or without a phone).
                var phones = connections.Count > 0;
                if (!phones && !games.Active) continue;
                Sample(sampler, broadcast: phones);

                // Sensors can appear later (adapter connects, drive mounted): re-check now and then.
                if (++ticks % 30 == 0)
                {
                    var next = sampler.EvaluateStatus(env);
                    if (!SameStatus(status, next))
                    {
                        status = next;
                        state.SetStatus(env, status);
                        LogStatus(env, status);
                    }
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    private static bool SameStatus(Dictionary<string, string> a, Dictionary<string, string> b) =>
        a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var v) && v == kv.Value);

    private void Sample(TelemetrySampler sampler, bool broadcast)
    {
        try
        {
            var frame = sampler.Sample(
                System.Environment.TickCount64,
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                AgentRuntime.SystemUptimeSeconds);

            var bytes = JsonSerializer.SerializeToUtf8Bytes(frame, ContractsJsonContext.Default.TelemetryMessage);
            state.SetLastFrame(bytes);
            peaks.Observe(frame.Cpu, frame.Gpu);
            games.Observe(frame, System.Environment.TickCount64);
            if (broadcast) connections.Broadcast(bytes);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A failing sensor read must never take the agent down; log and try again next tick.
            Log.SampleFailed(logger, ex.Message);
        }
    }

    private IHardwareSensors OpenHardware(bool cpu, bool gpu)
    {
        if (!OperatingSystem.IsWindows() || !(cpu || gpu))
            return new UnsupportedHardwareSensors();

        var hw = new LhmHardwareSensors(cpu, gpu, options.CpuFanSensor,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "DexPanel", "cpu-fan.txt"));
        try
        {
            hw.Open();
            return hw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.HardwareOpenFailed(logger, ex.Message);
            hw.Dispose();
            return new UnsupportedHardwareSensors();
        }
    }

    private void LogStatus(SensorEnvironment env, Dictionary<string, string> status)
    {
        Log.SensorEnvironment(logger, env.IsElevated, env.PawnIoInstalled);
        var missing = status.Where(kv => kv.Value is not (SensorStatus.Ok or SensorStatus.Disabled))
            .Select(kv => $"{kv.Key}={kv.Value}").ToArray();
        if (missing.Length > 0) Log.SensorsMissing(logger, string.Join(", ", missing));
        else Log.AllSensorsOk(logger);
    }
}
