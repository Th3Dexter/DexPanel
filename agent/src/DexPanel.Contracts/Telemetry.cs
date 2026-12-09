namespace DexPanel.Contracts;

/// <summary>
/// One telemetry frame. A module that is disabled is null. Inside a module, every metric the
/// agent could not read is null — values are never estimated or invented.
/// </summary>
public sealed record TelemetryMessage(
    int V,
    string Type,
    long Seq,
    long Ts,
    long SystemUptimeSeconds,
    CpuTelemetry? Cpu,
    GpuTelemetry? Gpu,
    RamTelemetry? Ram,
    StorageTelemetry? Storage,
    NetworkTelemetry? Network,
    ProcessesTelemetry? Processes)
{
    public static TelemetryMessage Create(
        long seq, long ts, long uptime,
        CpuTelemetry? cpu, GpuTelemetry? gpu, RamTelemetry? ram,
        StorageTelemetry? storage, NetworkTelemetry? network, ProcessesTelemetry? processes) =>
        new(Protocol.SchemaVersion, Protocol.MessageTypes.Telemetry, seq, ts, uptime, cpu, gpu, ram, storage, network, processes);
}

public sealed record CpuTelemetry(
    string? Name,
    double? LoadPct,
    double? TempC,
    double? ClockMHz,
    double? MaxClockMHz,
    double? PowerW,
    IReadOnlyList<CoreTelemetry> Cores,
    double? FanRpm = null,
    string? FanState = null);

/// <summary>Why <see cref="CpuTelemetry.FanRpm"/> is missing.</summary>
public static class FanStates
{
    /// <summary>Still finding out which fan is the CPU fan (it speeds up as the CPU heats up).</summary>
    public const string Learning = "learning";
    /// <summary>No fan speeds can be read on this PC.</summary>
    public const string None = "none";
    /// <summary>The CPU has warmed up and cooled down, yet no readable fan changed speed: the CPU
    /// cooler is on a header with a fixed speed, on a hub, or not readable at all. Learning goes on
    /// in case that changes.</summary>
    public const string Unreported = "unreported";
}

/// <summary>Per physical core. LoadPct is the average of its hardware threads.</summary>
public sealed record CoreTelemetry(int Index, double? LoadPct, double? ClockMHz);

public sealed record GpuTelemetry(
    string? Name,
    double? LoadPct,
    double? TempC,
    double? HotspotC,
    double? VramUsedMB,
    double? VramTotalMB,
    double? CoreClockMHz,
    double? MemoryClockMHz,
    double? PowerW);

public sealed record RamTelemetry(
    double? TotalMB,
    double? UsedMB,
    double? AvailableMB,
    double? LoadPct);

public sealed record StorageTelemetry(IReadOnlyList<DriveTelemetry> Drives);

/// <param name="Name">Volume root such as "C:".</param>
/// <param name="ReadBps">Bytes per second; null on the first sample or when counters are unavailable.</param>
/// <param name="ActivePct">Percent of time the volume was busy (100 − idle time).</param>
public sealed record DriveTelemetry(
    string Name,
    string? Label,
    string? FileSystem,
    double? TotalGB,
    double? UsedGB,
    double? FreeGB,
    double? UsedPct,
    double? ReadBps,
    double? WriteBps,
    double? ActivePct);

/// <param name="Adapters">Names of the adapters summed (those with a default gateway).</param>
/// <param name="TotalReceivedBytes">Since the adapters came up (usually since boot).</param>
public sealed record NetworkTelemetry(
    IReadOnlyList<string> Adapters,
    double? DownloadBps,
    double? UploadBps,
    double? TotalReceivedBytes,
    double? TotalSentBytes,
    double? PingMs = null,
    double? JitterMs = null,
    double? LossPct = null,
    double? GatewayPingMs = null,
    string? PingTarget = null);

/// <param name="ByCpu">Null on the first sample (CPU usage needs two samples).</param>
public sealed record ProcessesTelemetry(
    int Count,
    IReadOnlyList<ProcessEntry>? ByCpu,
    IReadOnlyList<ProcessEntry> ByMemory);

/// <param name="Name">Executable name without ".exe". Same-named processes are summed.</param>
/// <param name="Instances">How many processes were summed.</param>
/// <param name="CpuPct">Share of total CPU capacity (all cores = 100 %), like Task Manager.</param>
/// <param name="MemoryMB">Working set.</param>
public sealed record ProcessEntry(string Name, int Instances, double? CpuPct, double MemoryMB);

/// <summary>
/// Why a metric is or is not available, so the dashboard can explain a missing value.
/// Keys are "module.metric", e.g. "cpu.tempC".
/// </summary>
public static class SensorStatus
{
    public const string Ok = "ok";
    /// <summary>The hardware does not expose this sensor.</summary>
    public const string Unavailable = "unavailable";
    /// <summary>Readable only when the agent runs as administrator.</summary>
    public const string RequiresAdmin = "requiresAdmin";
    /// <summary>Needs the PawnIO kernel driver, which is not installed.</summary>
    public const string DriverMissing = "driverMissing";
    /// <summary>Module turned off in agent.json.</summary>
    public const string Disabled = "disabled";
    /// <summary>This platform has no implementation (agent running outside Windows).</summary>
    public const string Unsupported = "unsupported";
}

public sealed record SensorEnvironment(bool IsWindows, bool IsElevated, bool PawnIoInstalled, string? PawnIoVersion);
