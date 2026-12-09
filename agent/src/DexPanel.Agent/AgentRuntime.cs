using System.Diagnostics;
using System.Reflection;

namespace DexPanel.Agent;

/// <summary>Static facts about the running agent process.</summary>
public sealed class AgentRuntime
{
    private readonly Stopwatch _uptime = Stopwatch.StartNew();

    public string Version { get; } =
        typeof(AgentRuntime).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? "0.0.0";

    public string Hostname { get; } = Environment.MachineName;

    public DateTimeOffset StartedAt { get; } = DateTimeOffset.UtcNow;

    public long UptimeSeconds => (long)_uptime.Elapsed.TotalSeconds;

    /// <summary>Time since the operating system booted.</summary>
    public static long SystemUptimeSeconds => Environment.TickCount64 / 1000;
}
