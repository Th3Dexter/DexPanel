using System.Globalization;
using DexPanel.Contracts;

namespace DexPanel.Monitoring.Inventory;

/// <summary>What was read from the PC, before it is judged.</summary>
public sealed record HardwareInventory(
    HwSystem System,
    HwCpu? Cpu,
    IReadOnlyList<HwGpu> Gpus,
    HwBoard? Board,
    HwMemory? Memory,
    IReadOnlyList<HwDisk> Disks);

/// <summary>
/// Checks how the PC is set up: plain rules, each with the reason and what to do, so the result is
/// the same on every run and can be explained. Missing data skips a check rather than guessing.
/// </summary>
public static class HardwareAdvisor
{
    /// <summary>Headroom a power supply should have over the measured peak (GPUs spike above it).</summary>
    public const double PsuHeadroom = 1.4;

    /// <summary>Motherboard, memory, disks and fans, on top of the CPU and GPU.</summary>
    public const int RestOfSystemW = 50;

    // JEDEC (no XMP/EXPO) speeds that boards fall back to; anything at or below is likely "XMP off".
    private const int Ddr4Base = 2666;
    private const int Ddr5Base = 4800;

    public static HardwareReport Build(HardwareInventory inv, double? peakCpuW, double? peakGpuW, int? psuW, DateTimeOffset now,
        IReadOnlyList<HwGame>? games = null)
    {
        var findings = new List<HwFinding>();
        var power = Power(peakCpuW, peakGpuW, psuW);

        CheckMemory(inv, findings);
        CheckDisks(inv, findings);
        CheckGpu(inv, findings, now);
        CheckBoard(inv, findings, now);
        CheckSystem(inv, findings);
        CheckPower(power, findings);
        CheckGames(games ?? [], findings);

        var ordered = findings.OrderBy(f => Rank(f.Severity)).ToList();
        return new HardwareReport(Protocol.SchemaVersion, HwProtocol.Report, now.ToUnixTimeMilliseconds(),
            inv.System, inv.Cpu, inv.Gpus, inv.Board, inv.Memory, inv.Disks, power, ordered, Score(ordered), games ?? []);
    }

    /// <summary>100, minus 25 for each problem and 10 for each thing worth fixing; tips cost nothing.</summary>
    public static int Score(IEnumerable<HwFinding> findings) =>
        Math.Clamp(100 - findings.Sum(f => f.Severity switch { HwSeverity.Bad => 25, HwSeverity.Warn => 10, _ => 0 }), 0, 100);

    public static HwPower Power(double? peakCpuW, double? peakGpuW, int? psuW)
    {
        int? load = null, recommended = null;
        if (peakCpuW is > 0 || peakGpuW is > 0)
        {
            load = (int)Math.Round((peakCpuW ?? 0) + (peakGpuW ?? 0) + RestOfSystemW);
            recommended = Math.Max(450, (int)Math.Ceiling(load.Value * PsuHeadroom / 50) * 50);
        }
        return new HwPower(Round(peakCpuW), Round(peakGpuW), load, recommended, psuW is > 0 ? psuW : null);

        static double? Round(double? w) => w is > 0 ? Math.Round(w.Value) : null;
    }

    // ── Memory ──

    private static void CheckMemory(HardwareInventory inv, List<HwFinding> f)
    {
        if (inv.Memory is not { } m) return;
        var gb = m.TotalMB / 1024;

        if (gb < 7.5) f.Add(new("memory.size", HwSeverity.Bad, "memory", $"Only {Gb(gb)} of memory",
            "Windows alone uses about 4 GB; games and browsers will run out and slow down. 16 GB is the usual minimum today."));
        else if (gb < 15.5) f.Add(new("memory.size", HwSeverity.Warn, "memory", $"{Gb(gb)} of memory",
            "Enough for everyday use, but many current games want 16 GB, especially with a browser or Discord open."));
        else f.Add(new("memory.size", HwSeverity.Good, "memory", $"{Gb(gb)} of memory", "Plenty for games and apps."));

        switch (m.Channels)
        {
            case "single":
                f.Add(new("memory.channels", inv.System.IsLaptop ? HwSeverity.Info : HwSeverity.Warn, "memory", "Memory runs in single channel",
                    m.Modules.Count <= 1
                        ? "With one module the CPU gets half the memory bandwidth, which costs FPS in many games. A second, identical module fixes it."
                        : "The modules share one channel, which halves memory bandwidth. Move them to the slots the motherboard manual recommends for two modules (usually A2 and B2)."));
                break;
            case "dual" or "multi":
                f.Add(new("memory.channels", HwSeverity.Good, "memory", m.Channels == "dual" ? "Dual-channel memory" : "Multi-channel memory",
                    "The modules are spread over the memory channels, so the CPU gets full bandwidth."));
                break;
        }

        var speeds = m.Modules.Where(x => x.ConfiguredMTs is > 0).ToList();
        if (speeds.Count > 0 && !inv.System.IsLaptop)
        {
            var running = speeds.Min(x => x.ConfiguredMTs!.Value);
            var rated = speeds.Where(x => x.RatedMTs is > 0).Select(x => x.RatedMTs!.Value).DefaultIfEmpty(0).Min();
            var baseSpeed = m.Kind switch { "DDR4" => Ddr4Base, "DDR5" => Ddr5Base, _ => 0 };
            if (rated > running + 50)
                f.Add(new("memory.speed", HwSeverity.Warn, "memory", $"Memory runs at {running} of {rated} MT/s",
                    "The modules can run faster than they do. Turn on XMP (Intel) or EXPO (AMD) in the BIOS; it is a single switch and usually gives a few % more FPS."));
            else if (baseSpeed > 0 && running <= baseSpeed)
                f.Add(new("memory.speed", HwSeverity.Info, "memory", $"Memory runs at the standard {running} MT/s",
                    "That is the speed without XMP/EXPO. If your kit is rated faster (see its label or part number), turn on XMP or EXPO in the BIOS."));
            else
                f.Add(new("memory.speed", HwSeverity.Good, "memory", $"Memory runs at {running} MT/s", "The modules run at their rated speed."));
        }

        if (m.Modules.Count > 1 && m.Modules.Select(x => (x.CapacityMB, Part: x.PartNumber ?? "")).Distinct().Count() > 1)
            f.Add(new("memory.mixed", HwSeverity.Info, "memory", "The memory modules differ",
                "Different sizes or models run at the speed of the slowest and sometimes can't use XMP/EXPO or dual channel fully. Matching modules are best."));
    }

    // ── Disks ──

    private static void CheckDisks(HardwareInventory inv, List<HwFinding> f)
    {
        var system = inv.Disks.FirstOrDefault(d => d.System);
        if (system is not null)
        {
            if (system.Kind == "hdd")
                f.Add(new("disk.system", HwSeverity.Bad, "disk", "Windows is on a hard disk",
                    "Start-up, loading and updates are many times slower than on an SSD. Moving Windows to an SSD is the biggest upgrade for the money."));
            else if (system.Kind is "nvme" or "ssd")
                f.Add(new("disk.system", HwSeverity.Good, "disk", system.Kind == "nvme" ? "Windows is on an NVMe SSD" : "Windows is on an SSD",
                    "Fast start-up and loading."));
        }

        foreach (var d in inv.Disks)
        {
            if (d.Health == "failing")
                f.Add(new("disk.health", HwSeverity.Bad, "disk", $"{d.Model} reports it is failing",
                    "Windows marks this drive as unhealthy. Back up what's on it now and plan to replace it."));
            else if (d.Health == "warning")
                f.Add(new("disk.health", HwSeverity.Warn, "disk", $"{d.Model} reports a problem",
                    "Windows shows a warning for this drive. Back up important files and keep an eye on it."));

            if (d.WearPct is >= 100)
                f.Add(new("disk.wear", HwSeverity.Bad, "disk", $"{d.Model} is past its rated life",
                    $"It has used {d.WearPct} % of the writes it is rated for. It can keep working, but back it up and plan a replacement."));
            else if (d.WearPct is >= 80)
                f.Add(new("disk.wear", HwSeverity.Warn, "disk", $"{d.Model} is {d.WearPct} % worn",
                    "Most of its rated writes are used up. Keep backups and plan a replacement."));
        }
        if (inv.Disks.Count > 0 && inv.Disks.All(d => d.Health is "ok" or "unknown") && inv.Disks.Any(d => d.Health == "ok"))
            f.Add(new("disk.health", HwSeverity.Good, "disk", "Drives are healthy", "Windows reports no problems with any drive."));

        var volumes = inv.Disks.SelectMany(d => d.Volumes).ToList();
        var systemLow = volumes.FirstOrDefault(v => v.System && v.FreeGB < 15);
        if (systemLow is not null)
            f.Add(new("disk.space", HwSeverity.Bad, "disk", $"Only {systemLow.FreeGB:0} GB free on {systemLow.Letter}",
                "Windows needs room for updates and its page file; below about 15 GB it slows down and updates fail. Free up space or move games to another drive."));
        var full = volumes.Where(v => v.TotalGB > 0 && v.FreeGB / v.TotalGB < 0.1 && v != systemLow).ToList();
        if (full.Count > 0)
            f.Add(new("disk.space", HwSeverity.Warn, "disk", $"{string.Join(", ", full.Select(v => v.Letter))} {(full.Count == 1 ? "is" : "are")} almost full",
                "Less than 10 % free. SSDs get slower when nearly full and games can't update. Free up some space."));
    }

    // ── GPU ──

    private static void CheckGpu(HardwareInventory inv, List<HwFinding> f, DateTimeOffset now)
    {
        var gpu = inv.Gpus.FirstOrDefault(g => g.Primary) ?? (inv.Gpus.Count > 0 ? inv.Gpus[0] : null);
        if (gpu is null) return;

        if (gpu.PcieWidth is { } w && gpu.PcieMaxWidth is { } max && w > 0 && max > 0)
        {
            if (w < max)
                f.Add(new("gpu.pcie", HwSeverity.Warn, "gpu", $"Graphics card runs at PCIe x{w} instead of x{max}",
                    "It is probably in the wrong slot or a slot that shares lanes (with an M.2 drive, for example). Use the top long slot; the motherboard manual shows which slots share lanes."));
            else
                f.Add(new("gpu.pcie", HwSeverity.Good, "gpu", $"Graphics card uses all x{max} PCIe lanes", "It sits in a full-speed slot."));
        }

        if (ParseDate(gpu.DriverDate) is { } driver && (now - driver).TotalDays > 365)
            f.Add(new("gpu.driver", HwSeverity.Info, "gpu", $"Graphics driver is from {Month(driver)}",
                "Newer drivers often bring performance fixes for recent games. Update it from the GPU maker's app or website."));
    }

    // ── Board ──

    private static void CheckBoard(HardwareInventory inv, List<HwFinding> f, DateTimeOffset now)
    {
        if (ParseDate(inv.Board?.BiosDate) is { } bios && (now - bios).TotalDays > 2 * 365)
            f.Add(new("board.bios", HwSeverity.Info, "board", $"BIOS is from {Month(bios)}",
                "BIOS updates often improve memory compatibility, stability and security. Check the motherboard maker's support page."));
    }

    // ── System ──

    private static void CheckSystem(HardwareInventory inv, List<HwFinding> f)
    {
        if (inv.System.PowerPlan == "powerSaver")
            f.Add(new("system.power", inv.System.IsLaptop ? HwSeverity.Info : HwSeverity.Warn, "system", "Windows is set to Power saver",
                "It holds the CPU back. Choose Balanced or Best performance in Settings → System → Power."));
    }

    // ── Power supply ──

    private static void CheckPower(HwPower p, List<HwFinding> f)
    {
        if (p.EstimatedLoadW is not { } load || p.RecommendedW is not { } recommended) return;
        var measured = $"The highest draw measured so far is about {load} W (CPU {p.PeakCpuW ?? 0:0} W + graphics {p.PeakGpuW ?? 0:0} W + {RestOfSystemW} W for the rest).";

        if (p.PsuW is not { } psu)
        {
            f.Add(new("power.psu", HwSeverity.Info, "power", $"A {recommended} W power supply is recommended",
                $"{measured} Enter your power supply's wattage to check it. Play a demanding game with the panel open for a more accurate peak."));
            return;
        }
        if (psu < load * 1.15)
            f.Add(new("power.psu", HwSeverity.Bad, "power", $"The {psu} W power supply is too small",
                $"{measured} Graphics cards briefly spike above that, which can shut the PC down under load. {recommended} W or more is recommended."));
        else if (psu < recommended)
            f.Add(new("power.psu", HwSeverity.Warn, "power", $"The {psu} W power supply has little headroom",
                $"{measured} It works, but runs close to its limit, louder and hotter. {recommended} W is recommended."));
        else
            f.Add(new("power.psu", HwSeverity.Good, "power", $"The {psu} W power supply has enough headroom", measured));
    }

    // ── Games: what really limits them ──

    /// <summary>
    /// Advice, not faults (no points): a game held back by the CPU is not a wrong setting, but it
    /// tells which upgrade would help. Only finished game tests, the 5 most recent.
    /// </summary>
    private static void CheckGames(IReadOnlyList<HwGame> games, List<HwFinding> f)
    {
        foreach (var g in games.Where(g => g.Verdict is not null).Take(5))
        {
            if (g.Verdict == "cpu")
                f.Add(new("game.limit", HwSeverity.Info, "cpu", $"The processor holds back {g.Name}",
                    $"For {g.CpuPct} % of the tested play time the graphics card waited while the processor was at its limit. " +
                    "A faster CPU would raise FPS here; a faster graphics card would not. Higher graphics settings or resolution cost little FPS in this game."));
            else if (g.Verdict == "gpu")
                f.Add(new("game.limit", HwSeverity.Good, "gpu", $"{g.Name} uses the graphics card fully",
                    $"The graphics card was the limit {g.GpuPct} % of the time, as it should be in games."));
            else if (g.Verdict == "headroom")
                f.Add(new("game.limit", HwSeverity.Info, "gpu", $"{g.Name} runs below what the PC can do",
                    $"For {g.OtherPct} % of the time neither the processor nor the graphics card was at its limit: an FPS cap, V-Sync or menus. There is room for higher settings."));
        }
    }

    // ── helpers ──

    private static int Rank(string severity) => severity switch
    {
        HwSeverity.Bad => 0,
        HwSeverity.Warn => 1,
        HwSeverity.Info => 2,
        _ => 3,
    };

    private static string Gb(double gb) => $"{Math.Round(gb).ToString(CultureInfo.InvariantCulture)} GB";

    private static string Month(DateTimeOffset d) => d.ToString("MMMM yyyy", CultureInfo.InvariantCulture);

    private static DateTimeOffset? ParseDate(string? s) =>
        DateTimeOffset.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) ? d : null;
}
