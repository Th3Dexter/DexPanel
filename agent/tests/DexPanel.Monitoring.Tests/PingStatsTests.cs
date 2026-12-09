using DexPanel.Monitoring.SystemInfo;

namespace DexPanel.Monitoring.Tests;

public class PingStatsTests
{
    private static PingStats With(params double?[] results)
    {
        var s = new PingStats();
        foreach (var r in results) s.Add(r);
        return s;
    }

    [Fact]
    public void Empty_until_replies_arrive()
    {
        var s = new PingStats();
        Assert.Null(s.Latency);
        Assert.Null(s.Jitter);
        Assert.Null(s.LossPct);
    }

    [Fact]
    public void Latency_is_the_median_of_the_last_five_replies()
    {
        // One 90 ms spike doesn't move the number.
        Assert.Equal(15, With(40, 40, 14, 15, 90, 16, 13).Latency);
        Assert.Equal(12.5, With(10, 15).Latency);
    }

    [Fact]
    public void Jitter_is_the_mean_difference_between_consecutive_replies()
    {
        Assert.Equal(0, With(20, 20, 20).Jitter);
        Assert.Equal(10, With(10, 20, 10, null, 20).Jitter); // the lost ping is skipped
    }

    [Fact]
    public void Loss_counts_pings_without_a_reply()
    {
        Assert.Null(With(10, null, 10).LossPct); // too few to say
        Assert.Equal(20, With(10, null, 10, 10, 10).LossPct);
        Assert.Null(With(null, null, null, null, null).Latency);
        Assert.Equal(100, With(null, null, null, null, null).LossPct);
    }

    [Fact]
    public void Keeps_only_the_last_thirty()
    {
        var s = new PingStats();
        for (var i = 0; i < 30; i++) s.Add(null);
        for (var i = 0; i < 30; i++) s.Add(12);
        Assert.Equal(0, s.LossPct);
        s.Clear();
        Assert.Null(s.Latency);
    }
}
