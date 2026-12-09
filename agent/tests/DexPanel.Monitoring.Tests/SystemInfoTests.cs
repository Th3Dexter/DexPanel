using System.Net.NetworkInformation;
using DexPanel.Monitoring.SystemInfo;

namespace DexPanel.Monitoring.Tests;

public class RateCounterTests
{
    [Fact]
    public void First_sample_has_no_rate_then_bytes_per_second()
    {
        var r = new RateCounter(maxGapMs: 3000);
        Assert.Null(r.Update(1_000, 0));
        Assert.Equal(2_000, r.Update(3_000, 1000));
        Assert.Equal(1_000, r.Update(3_500, 1500));
    }

    [Fact]
    public void Counter_reset_and_long_gaps_give_null_not_a_wrong_number()
    {
        var r = new RateCounter(maxGapMs: 3000);
        r.Update(10_000, 0);
        Assert.Null(r.Update(500, 1000));           // adapter restarted
        Assert.Null(r.Update(900_000, 60_000));     // a minute with no client connected
        Assert.Equal(100, r.Update(900_100, 61_000)); // back to normal
    }
}

public class NetworkAdapterSelectionTests
{
    [Fact]
    public void Only_up_adapters_with_a_gateway_count()
    {
        var selected = NetworkReader.SelectAdapters([
            new("eth", "Ethernet", NetworkInterfaceType.Ethernet, IsUp: true, HasIPv4Gateway: true),
            new("wsl", "vEthernet (WSL)", NetworkInterfaceType.Ethernet, IsUp: true, HasIPv4Gateway: false),
            new("wifi", "Wi-Fi", NetworkInterfaceType.Wireless80211, IsUp: false, HasIPv4Gateway: true),
            new("lo", "Loopback", NetworkInterfaceType.Loopback, IsUp: true, HasIPv4Gateway: true),
            new("vpn", "VPN", NetworkInterfaceType.Tunnel, IsUp: true, HasIPv4Gateway: true),
        ]);
        Assert.Equal(["eth"], selected);
    }
}

public class ProcessAggregatorTests
{
    private const long Second = TimeSpan.TicksPerSecond;

    [Fact]
    public void First_sample_has_memory_ranking_but_no_cpu_ranking()
    {
        var r = ProcessAggregator.Aggregate([new(1, "chrome", 10 * Second, 100 << 20)], null, 2000, 24, 5);
        Assert.Null(r.ByCpu);
        Assert.Equal("chrome", Assert.Single(r.ByMemory).Name);
    }

    [Fact]
    public void Same_named_processes_are_summed_and_cpu_is_normalised_to_all_cores()
    {
        var previous = new Dictionary<int, long> { [1] = 0, [2] = 0, [3] = 0 };
        // Over 2 s on 4 logical CPUs (8 CPU-seconds of capacity):
        ProcessSample[] now =
        [
            new(1, "chrome", 1 * Second, 300L << 20),
            new(2, "chrome", 1 * Second, 200L << 20), // chrome total 2 s  → 25 %
            new(3, "game", 4 * Second, 2048L << 20),  // game 4 s          → 50 %
            new(4, "new", 1 * Second, 10L << 20),     // started this interval → counted next time
        ];

        var r = ProcessAggregator.Aggregate(now, previous, 2000, 4, 5);

        Assert.NotNull(r.ByCpu);
        Assert.Equal(["game", "chrome", "new"], r.ByCpu!.Select(p => p.Name));
        Assert.Equal(50, r.ByCpu![0].CpuPct);
        Assert.Equal(25, r.ByCpu![1].CpuPct);
        Assert.Equal(2, r.ByCpu![1].Instances);
        Assert.Equal(500, r.ByCpu![1].MemoryMB);
        Assert.Equal(0, r.ByCpu![2].CpuPct);
        Assert.Equal("game", r.ByMemory[0].Name);
        Assert.Equal(4, r.Count);
    }

    [Fact]
    public void Processes_without_cpu_access_are_left_out_of_the_cpu_ranking()
    {
        var r = ProcessAggregator.Aggregate(
            [new(9, "protected", null, 50L << 20), new(1, "app", 1 * Second, 10L << 20)],
            new Dictionary<int, long> { [1] = 0 }, 1000, 1, 5);

        Assert.Equal(["app"], r.ByCpu!.Select(p => p.Name));
        Assert.Contains(r.ByMemory, p => p.Name == "protected");
    }

    [Fact]
    public void Lists_are_capped_at_top_n()
    {
        var samples = Enumerable.Range(1, 20).Select(i => new ProcessSample(i, $"p{i}", i * Second, i << 20)).ToList();
        var r = ProcessAggregator.Aggregate(samples, samples.ToDictionary(s => s.Pid, _ => 0L), 1000, 24, 5);
        Assert.Equal(5, r.ByCpu!.Count);
        Assert.Equal(5, r.ByMemory.Count);
        Assert.Equal("p20", r.ByCpu![0].Name);
    }

    [Fact]
    public void Real_readers_produce_honest_values_on_this_machine()
    {
        // Portable APIs: runs anywhere. First read has no CPU baseline; the second does.
        var reader = new ProcessReader(maxGapMs: 10_000);
        var first = reader.Read(0);
        Thread.Sleep(300);
        var second = reader.Read(300);

        Assert.Null(first.ByCpu);
        Assert.NotNull(second.ByCpu);
        Assert.True(second.Count > 0);
        Assert.All(second.ByMemory, p => Assert.True(p.MemoryMB >= 0));
        Assert.All(second.ByCpu!, p => Assert.InRange(p.CpuPct!.Value, 0, 100));
    }
}
