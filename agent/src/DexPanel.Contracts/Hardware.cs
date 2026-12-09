using System.Collections.Frozen;

namespace DexPanel.Contracts;

/// <summary>
/// The PC's hardware summary with a check of how it is set up ("hwReport"). Built by the agent on
/// request (the DexPanel app's Overview page today; the phone later), never streamed.
/// </summary>
/// <param name="GameTesting">Whether games are being tested (the owner turns it on; off by default).</param>
public sealed record HardwareReport(
    int V,
    string Type,
    long GeneratedAt,
    HwSystem System,
    HwCpu? Cpu,
    IReadOnlyList<HwGpu> Gpus,
    HwBoard? Board,
    HwMemory? Memory,
    IReadOnlyList<HwDisk> Disks,
    HwPower Power,
    IReadOnlyList<HwFinding> Findings,
    int Score,
    IReadOnlyList<HwGame>? Games = null,
    bool GameTesting = false);

/// <param name="IsLaptop">Laptops skip checks they can't act on (XMP, one memory module).</param>
/// <param name="PowerPlan">"powerSaver", "balanced", "highPerformance", "ultimate", "custom" or null.</param>
public sealed record HwSystem(
    string? Os,
    string? Version,
    int? Build,
    string? Manufacturer,
    string? Model,
    bool IsLaptop,
    string? PowerPlan,
    double? UptimeHours);

public sealed record HwCpu(string? Name, int? Cores, int? Threads, int? MaxClockMHz, string? Socket);

/// <param name="DriverDate">yyyy-MM-dd.</param>
/// <param name="PcieWidth">Lanes in use now; <paramref name="PcieMaxWidth"/> what the card supports.</param>
/// <param name="Primary">The GPU the panel shows (the one with the most memory).</param>
public sealed record HwGpu(
    string Name,
    double? VramMB,
    string? DriverVersion,
    string? DriverDate,
    int? PcieWidth,
    int? PcieMaxWidth,
    bool Primary);

/// <param name="BiosDate">yyyy-MM-dd.</param>
public sealed record HwBoard(string? Manufacturer, string? Product, string? BiosVersion, string? BiosDate);

/// <param name="Kind">"DDR3", "DDR4", "DDR5", "LPDDR5" … or null.</param>
/// <param name="Channels">"single", "dual", "multi" or "unknown".</param>
public sealed record HwMemory(double TotalMB, string? Kind, int? Slots, string Channels, IReadOnlyList<HwMemoryModule> Modules);

/// <param name="RatedMTs">What the module reports as its top speed (MT/s); <paramref name="ConfiguredMTs"/> what it runs at.</param>
public sealed record HwMemoryModule(string? Slot, double CapacityMB, int? RatedMTs, int? ConfiguredMTs, string? Manufacturer, string? PartNumber);

/// <param name="Kind">"nvme", "ssd", "hdd", "usb" or "unknown".</param>
/// <param name="Health">"ok", "warning", "failing" or "unknown" (Windows' own verdict).</param>
/// <param name="System">Holds the Windows volume.</param>
/// <param name="WearPct">Share of the SSD's rated writes used up (0 = new), when the drive reports it.</param>
public sealed record HwDisk(string Model, string Kind, double SizeGB, string Health, int? WearPct, double? TempC, bool System, IReadOnlyList<HwVolume> Volumes);

/// <param name="System">The volume Windows is installed on.</param>
public sealed record HwVolume(string Letter, double TotalGB, double FreeGB, bool System);

/// <summary>
/// The power supply can't be read, so the owner enters it (<paramref name="PsuW"/>). The need is
/// estimated from the highest CPU and GPU draw the panel has measured.
/// </summary>
public sealed record HwPower(double? PeakCpuW, double? PeakGpuW, int? EstimatedLoadW, int? RecommendedW, int? PsuW);

/// <param name="Id">Stable identifier of the check, e.g. "memory.channels".</param>
/// <param name="Severity">"good", "info", "warn" or "bad".</param>
/// <param name="Area">"cpu", "gpu", "board", "memory", "disk", "power" or "system".</param>
/// <summary>
/// A game's test: measured during the first <paramref name="TestMinutes"/> minutes of real play,
/// then kept as it is (until the owner tests again). No benchmark: only what the game itself did.
/// </summary>
/// <param name="Id">The game's executable name, lowercase.</param>
/// <param name="State">"testing" (still measuring) or "done".</param>
/// <param name="Minutes">Play time measured so far (loading screens and idle time don't count).</param>
/// <param name="LastPlayed">Unix ms.</param>
/// <param name="Score">0–100 from FPS (against the monitor's refresh rate) and smoothness; null without FPS.</param>
/// <param name="Rating">"excellent", "good", "ok" or "poor"; null without a score.</param>
/// <param name="AvgFps">Average frames per second; null when they couldn't be counted (e.g. Vulkan/OpenGL).</param>
/// <param name="LowFps">"1 % low": the frame rate the slowest 1 % of frames fall below; shows stutter.</param>
/// <param name="RefreshHz">The refresh rate of the monitor the game ran on.</param>
/// <param name="Gpu">GPU load in % (average and highest).</param>
/// <param name="Cpu">CPU load in %, whole processor (average and highest).</param>
/// <param name="CoreMax">Highest load of a single core (games lean on one main thread).</param>
/// <param name="Ram">Memory in use, % of the total.</param>
/// <param name="GpuPct">Share of the time the graphics card was at its limit; <paramref name="CpuPct"/> the
/// processor; <paramref name="OtherPct"/> neither (FPS cap, V-Sync, menus).</param>
/// <param name="Verdict">Once done: "gpu", "cpu", "headroom" or "mixed".</param>
public sealed record HwGame(
    string Id,
    string Name,
    string State,
    double Minutes,
    double TestMinutes,
    long LastPlayed,
    int? Score,
    string? Rating,
    double? AvgFps,
    double? LowFps,
    int? RefreshHz,
    HwLoad Gpu,
    HwLoad Cpu,
    double? CoreMax,
    HwLoad Ram,
    double? GpuTempMax,
    double? CpuTempMax,
    int GpuPct,
    int CpuPct,
    int OtherPct,
    string? Verdict);

public sealed record HwLoad(double? Avg, double? Max);

/// <summary>
/// Full-screen apps that are certainly not games: browsers and video players, screenshot tools and
/// overlays (they cover the screen over a running game), Windows itself and everyday apps.
/// By executable name, lowercase, without ".exe".
/// </summary>
public static class NonGames
{
    private static readonly FrozenSet<string> Names = new[]
    {
        // browsers and video players (full-screen video is not a game)
        "chrome", "msedge", "firefox", "opera", "opera_gx", "brave", "vivaldi", "iexplore", "arc",
        "vlc", "mpc-hc", "mpc-hc64", "mpc-be", "mpc-be64", "potplayer", "potplayermini", "potplayermini64", "wmplayer",
        "video.ui", "microsoft.media.player", "mpv", "kodi", "plex", "netflix",
        // screenshots, recording and overlays drawn over a game
        "snippingtool", "screenclippinghost", "screensketch", "sharex", "lightshot", "greenshot", "flameshot", "picpick",
        "gamebar", "gamebarftserver", "gamebarpresencewriter", "nvidia overlay", "nvidia share", "radeonsoftware", "amdrsserv",
        "obs64", "obs32", "streamlabs obs", "medal", "outplayed", "overwolf", "rtss", "msiafterburner",
        // Windows itself and everyday apps
        "explorer", "applicationframehost", "lockapp", "logonui", "searchhost", "searchapp", "startmenuexperiencehost",
        "shellexperiencehost", "textinputhost", "systemsettings", "taskmgr", "mstsc", "vmconnect", "magnify", "consent",
        "powerpnt", "winword", "excel", "acrobat", "acrord32", "discord", "spotify", "steam", "steamwebhelper",
        "epicgameslauncher", "battle.net", "ubisoftconnect", "eadesktop", "galaxyclient",
        "dexpanel.companion", "dexpanel.agent",
    }.ToFrozenSet(StringComparer.Ordinal);

    public static bool Contains(string id) => Names.Contains(id);
}

/// <summary>Companion → agent: the app in front, if it fills its screen (a game, most likely); null when none.</summary>
/// <param name="Id">Executable name, lowercase, without ".exe".</param>
/// <param name="Pid">Its process, whose frames are counted.</param>
/// <param name="RefreshHz">Refresh rate of the monitor it is on.</param>
public sealed record ForegroundApp(string Id, string Name, int? Pid = null, int? RefreshHz = null);

public sealed record HwFinding(string Id, string Severity, string Area, string Title, string Detail);

public static class HwSeverity
{
    public const string Good = "good";
    public const string Info = "info";
    public const string Warn = "warn";
    public const string Bad = "bad";
}

public static class HwProtocol
{
    public const string Report = "hwReport";
    /// <summary>Phone → agent: send the summary (optional: "gameTesting" on/off, "target" a game to test again).</summary>
    public const string Request = "hwRequest";
    public const int MinPsuWatts = 150;
    public const int MaxPsuWatts = 3000;
}
