using DexPanel.Monitoring.Sensors;

namespace DexPanel.Monitoring.Tests;

public class FanLearnerTests
{
    private static FanInfo F(string name, string chip = "Nuvoton NCT6799D") => new(name, chip, null);

    /// <summary>CPU warms from 45 to 75 °C and back, once per <paramref name="period"/> seconds.</summary>
    private static double Temp(int s, int period = 200) => 60 - 15 * Math.Cos(2 * Math.PI * s / period);

    private static int Run(FanLearner l, int seconds, Func<int, double, double?[]> rpms, Func<int, double>? temp = null)
    {
        for (var s = 0; s < seconds; s++)
        {
            var t = (temp ?? (x => Temp(x)))(s);
            if (l.Add(t, rpms(s, t))) return s;
        }
        return -1;
    }

    [Fact]
    public void Finds_the_fan_that_speeds_up_with_the_cpu()
    {
        var l = new FanLearner([F("Fan #1"), F("Fan #2"), F("Fan #3")]);
        // Fan #1 stopped (0 RPM), Fan #2 constant, Fan #3 follows the CPU.
        var at = Run(l, 600, (s, t) => [0, 800 + (s % 3), 600 + (t - 45) * 40]);
        Assert.True(at > 0);
        Assert.Equal(2, l.Found);
    }

    [Fact]
    public void Waits_while_the_cpu_temperature_barely_moves()
    {
        var l = new FanLearner([F("Fan #1"), F("Fan #2")]);
        Assert.Equal(-1, Run(l, 600, (s, t) => [700, 900 + (t - 50) * 40], s => 50 + (s % 20) / 10.0));
        Assert.Equal(-1, l.Found);
    }

    [Fact]
    public void Ignores_fans_that_never_change_speed_and_missing_temperatures()
    {
        var l = new FanLearner([F("Fan #1")]);
        Assert.Equal(-1, Run(l, 600, (s, t) => [1200]));
        Assert.False(l.Add(null, [1200]));
    }

    [Fact]
    public void Among_several_followers_the_cpu_header_wins()
    {
        // Case fans on the CPU temperature curve follow too; "CPU Fan" is preferred over a closer follower.
        var l = new FanLearner([F("System Fan #1"), F("CPU Fan")]);
        Run(l, 600, (s, t) => [500 + (t - 45) * 30, 700 + (t - 45) * 30 + (s % 7) * 30]);
        Assert.Equal(1, l.Found);
    }

    [Fact]
    public void Among_generic_followers_the_chips_usual_header_wins()
    {
        var l = new FanLearner([F("Fan #1"), F("Fan #2"), F("Fan #4")]);
        Run(l, 600, (s, t) => [500 + (t - 45) * 30, 700 + (t - 45) * 30 + (s % 7) * 40, 0]);
        Assert.Equal(1, l.Found);
    }

    [Fact]
    public void Says_when_no_fan_moves_although_the_cpu_heats_up()
    {
        // MSI board, AIO cooler on its own controller: CPU Fan and Pump read 0, case fans fixed at 60 %.
        var l = new FanLearner([F("CPU Fan"), F("Pump Fan"), F("System Fan #1"), F("System Fan #6")]);
        Assert.Equal(-1, Run(l, 600, (s, t) => [0, 0, 990 - (s % 5), 900 + (s % 4)]));
        Assert.True(l.NoneFollows);
        Assert.Equal(-1, l.Found);
    }
}
