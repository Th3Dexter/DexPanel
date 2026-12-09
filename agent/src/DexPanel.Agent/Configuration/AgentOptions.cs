using System.Text.Json.Serialization;
using DexPanel.Contracts;

namespace DexPanel.Agent.Configuration;

/// <summary>Agent configuration, persisted as JSON (see docs/CONFIG.md).</summary>
public sealed class AgentOptions
{
    /// <summary>
    /// "auto" picks the private IPv4 address of the active LAN adapter.
    /// Otherwise an explicit IPv4 address that must be loopback or RFC 1918 private.
    /// Wildcards (0.0.0.0, ::) and public addresses are rejected.
    /// </summary>
    public string BindAddress { get; set; } = "auto";

    /// <summary>Plain HTTP port. With RequireHttps it only serves the setup page and the CA certificate.</summary>
    public int Port { get; set; } = 8420;

    /// <summary>HTTPS/WSS port for the dashboard (certificate created automatically).</summary>
    public int HttpsPort { get; set; } = 8443;

    /// <summary>
    /// true (default): the dashboard, API and WebSocket are HTTPS-only; HTTP redirects there.
    /// false: everything also works over plain HTTP (development, or before the iPhone trusts the CA).
    /// </summary>
    public bool RequireHttps { get; set; } = true;

    /// <summary>Generated automatically on first run when empty.</summary>
    public string PairingToken { get; set; } = "";

    public IntervalOptions Intervals { get; set; } = new();

    public ModuleOptions Modules { get; set; } = new();

    /// <summary>
    /// Which motherboard fan is the CPU fan. "auto" (default): learned by watching which fan
    /// speeds up as the CPU heats up, then remembered in cpu-fan.txt next to this file. Or a
    /// sensor name from "DexPanel.Agent --dump-sensors" (for example "Fan #2").
    /// </summary>
    public string CpuFanSensor { get; set; } = "auto";

    /// <summary>
    /// Internet host for ping, jitter and loss on the System page (once a second while a phone is
    /// connected). "" = ping only the router.
    /// </summary>
    public string PingTarget { get; set; } = "1.1.1.1";

    public int HeartbeatIntervalSeconds { get; set; } = 10;

    public int MaxClients { get; set; } = 4;

    /// <summary>Trace, Debug, Information, Warning, Error, Critical, None.</summary>
    public string LogLevel { get; set; } = "Information";

    public MonitoringIntervals ToContract() =>
        new(Intervals.HardwareMs, Intervals.SystemMs, Intervals.StorageNetworkMs, Intervals.ProcessesMs);
}

public sealed class IntervalOptions
{
    public int HardwareMs { get; set; } = 1000;
    public int SystemMs { get; set; } = 1000;
    public int StorageNetworkMs { get; set; } = 1000;
    public int ProcessesMs { get; set; } = 2000;
}

public sealed class ModuleOptions
{
    public bool Cpu { get; set; } = true;
    public bool Gpu { get; set; } = true;
    public bool Ram { get; set; } = true;
    public bool Storage { get; set; } = true;
    public bool Network { get; set; } = true;
    public bool Processes { get; set; } = true;

    public IReadOnlyList<string> EnabledNames()
    {
        var list = new List<string>(6);
        if (Cpu) list.Add("cpu");
        if (Gpu) list.Add("gpu");
        if (Ram) list.Add("ram");
        if (Storage) list.Add("storage");
        if (Network) list.Add("network");
        if (Processes) list.Add("processes");
        return list;
    }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    ReadCommentHandling = System.Text.Json.JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    PropertyNameCaseInsensitive = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(AgentOptions))]
internal sealed partial class AgentOptionsJsonContext : JsonSerializerContext;
