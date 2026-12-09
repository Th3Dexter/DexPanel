using DexPanel.Contracts;
using DexPanel.Monitoring.Inventory;
using Xunit;

namespace DexPanel.Monitoring.Tests;

public sealed class HardwareAdvisorTests
{
    internal static readonly DateTimeOffset Now = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    private static HwMemoryModule Module(string slot, int rated = 6000, int running = 6000, double gb = 16, string part = "KF560C30-16") =>
        new(slot, gb * 1024, rated, running, "Kingston", part);

    internal static HardwareInventory Pc(
        HwMemory? memory = null, IReadOnlyList<HwDisk>? disks = null, IReadOnlyList<HwGpu>? gpus = null,
        bool laptop = false, string? plan = "balanced", string? biosDate = "2026-05-01") => new(
        new HwSystem("Windows 11 Pro", "24H2", 26100, "Micro-Star", "MS-7E26", laptop, plan, 5),
        new HwCpu("AMD Ryzen 7 7800X3D", 8, 16, 4200, "AM5"),
        gpus ?? [new HwGpu("NVIDIA GeForce RTX 4070", 12282, "32.0.15.6614", "2026-10-01", 16, 16, true)],
        new HwBoard("Micro-Star", "MAG B650 TOMAHAWK", "7D75v1E", biosDate),
        memory ?? new HwMemory(32768, "DDR5", 4, "dual", [Module("DIMM_A2"), Module("DIMM_B2")]),
        disks ?? [new HwDisk("Samsung 990 PRO", "nvme", 2000, "ok", 3, 40, true, [new HwVolume("C:", 1999, 900, true)])]);

    private static HwFinding Find(HardwareReport r, string id) => Assert.Single(r.Findings, f => f.Id == id);

    [Fact]
    public void A_well_set_up_pc_scores_100_with_only_good_findings()
    {
        var r = HardwareAdvisor.Build(Pc(), 120, 220, 850, Now);
        Assert.Equal(100, r.Score);
        Assert.All(r.Findings, f => Assert.Equal(HwSeverity.Good, f.Severity));
        Assert.Contains(r.Findings, f => f.Id == "power.psu");
        Assert.Equal((HwProtocol.Report, 390, 550), (r.Type, r.Power.EstimatedLoadW, r.Power.RecommendedW));
    }

    [Fact]
    public void Memory_problems_are_found_and_explained()
    {
        var single = HardwareAdvisor.Build(Pc(new HwMemory(16384, "DDR5", 4, "single", [Module("DIMM_A2")])), null, null, null, Now);
        Assert.Equal(HwSeverity.Warn, Find(single, "memory.channels").Severity);

        var slow = HardwareAdvisor.Build(Pc(new HwMemory(32768, "DDR5", 4, "dual", [Module("A2", running: 4800), Module("B2", running: 4800)])), null, null, null, Now);
        Assert.Equal((HwSeverity.Warn, "Memory runs at 4800 of 6000 MT/s"), (Find(slow, "memory.speed").Severity, Find(slow, "memory.speed").Title));

        // Rated speed unknown but at the JEDEC fallback: a tip, not a fault.
        var jedec = HardwareAdvisor.Build(Pc(new HwMemory(32768, "DDR4", 4, "dual", [Module("A2", 2133, 2133), Module("B2", 2133, 2133)])), null, null, null, Now);
        Assert.Equal(HwSeverity.Info, Find(jedec, "memory.speed").Severity);

        var small = HardwareAdvisor.Build(Pc(new HwMemory(8192, "DDR4", 2, "dual", [Module("A1", gb: 4), Module("B1", gb: 4, part: "OTHER")])), null, null, null, Now);
        Assert.Equal(HwSeverity.Warn, Find(small, "memory.size").Severity);
        Assert.Equal(HwSeverity.Info, Find(small, "memory.mixed").Severity);
    }

    [Fact]
    public void Laptops_get_no_xmp_advice_and_a_milder_channel_note()
    {
        var r = HardwareAdvisor.Build(Pc(new HwMemory(16384, "LPDDR5", 1, "single", [Module("Controller0-ChannelA", 6400, 4800)]), laptop: true), null, null, null, Now);
        Assert.Equal(HwSeverity.Info, Find(r, "memory.channels").Severity);
        Assert.DoesNotContain(r.Findings, f => f.Id == "memory.speed");
    }

    [Fact]
    public void Disk_problems_cost_points()
    {
        HwDisk[] disks =
        [
            new("WDC WD10EZEX", "hdd", 1000, "warning", null, null, true, [new HwVolume("C:", 999, 9, true)]),
            new("Crucial MX500", "ssd", 1000, "ok", 85, 35, false, [new HwVolume("D:", 999, 50, false)]),
        ];
        var r = HardwareAdvisor.Build(Pc(disks: disks), null, null, null, Now);
        Assert.Equal(HwSeverity.Bad, Find(r, "disk.system").Severity);
        Assert.Equal(HwSeverity.Warn, Find(r, "disk.wear").Severity);
        Assert.Contains(r.Findings, f => f is { Id: "disk.health", Severity: HwSeverity.Warn });
        Assert.Contains(r.Findings, f => f is { Id: "disk.space", Severity: HwSeverity.Bad, Title: "Only 9 GB free on C:" });
        Assert.Contains(r.Findings, f => f is { Id: "disk.space", Severity: HwSeverity.Warn, Title: "D: is almost full" });
        Assert.Equal(100 - 25 - 25 - 10 - 10 - 10, r.Score);
        Assert.Equal(HwSeverity.Bad, r.Findings[0].Severity); // worst first
    }

    [Fact]
    public void Gpu_in_a_narrow_slot_and_old_drivers_and_bios_are_flagged()
    {
        var r = HardwareAdvisor.Build(Pc(gpus: [new HwGpu("Radeon RX 7800 XT", 16368, "31.0.24027", "2025-03-01", 4, 16, true)], biosDate: "2022-01-10"), null, null, null, Now);
        Assert.Equal("Graphics card runs at PCIe x4 instead of x16", Find(r, "gpu.pcie").Title);
        Assert.Equal("Graphics driver is from March 2025", Find(r, "gpu.driver").Title);
        Assert.Equal("BIOS is from January 2022", Find(r, "board.bios").Title);
    }

    [Theory]
    [InlineData(null, HwSeverity.Info)]  // unknown: recommend a size
    [InlineData(400, HwSeverity.Bad)]    // below the measured draw (+15 %)
    [InlineData(500, HwSeverity.Warn)]   // above the draw, below the recommendation
    [InlineData(650, HwSeverity.Good)]
    public void Power_supply_is_judged_against_the_measured_peak(int? psu, string severity)
    {
        var r = HardwareAdvisor.Build(Pc(), 150, 220, psu, Now); // 150 + 220 + 50 = 420 W → 600 W recommended
        Assert.Equal((420, 600), (r.Power.EstimatedLoadW, r.Power.RecommendedW));
        Assert.Equal(severity, Find(r, "power.psu").Severity);
    }

    [Fact]
    public void Without_power_readings_there_is_no_power_supply_verdict()
    {
        var r = HardwareAdvisor.Build(Pc(), null, null, 750, Now);
        Assert.DoesNotContain(r.Findings, f => f.Id == "power.psu");
        Assert.Equal((null, null, 750), (r.Power.EstimatedLoadW, r.Power.RecommendedW, r.Power.PsuW));
    }

    [Fact]
    public void Power_saver_on_a_desktop_is_a_warning()
    {
        Assert.Equal(HwSeverity.Warn, Find(HardwareAdvisor.Build(Pc(plan: "powerSaver"), null, null, null, Now), "system.power").Severity);
    }

    [Theory]
    [InlineData("single", "DIMM_A2|BANK 0")]
    [InlineData("dual", "DIMM_A2|BANK 0", "DIMM_B2|BANK 0")]
    [InlineData("dual", "ChannelA-DIMM1|BANK 0", "ChannelB-DIMM1|BANK 1")]
    [InlineData("dual", "Controller0-ChannelA-DIMM0|BANK 0", "Controller1-ChannelA-DIMM0|BANK 0")] // DDR5 boards: one channel per controller
    [InlineData("single", "DIMM_A1|BANK 0", "DIMM_A2|BANK 1")]
    [InlineData("dual", "DIMM 0|P0 CHANNEL A", "DIMM 0|P0 CHANNEL B")]
    [InlineData("dual", "A1|BANK 0", "B1|BANK 1")]
    [InlineData("multi", "DIMM_A1|", "DIMM_B1|", "DIMM_C1|", "DIMM_D1|")]
    [InlineData("unknown", "DIMM 1|BANK 0", "DIMM 2|BANK 1")]                                   // no channel in the names: don't guess
    public void Memory_channels_are_read_from_slot_names(string expected, params string[] slots)
    {
        var modules = slots.Select(s => s.Split('|')).Select(p => ((string?)p[0], (string?)p[1])).ToList();
        Assert.Equal(expected, MemoryLayout.Channels(modules));
    }
}
