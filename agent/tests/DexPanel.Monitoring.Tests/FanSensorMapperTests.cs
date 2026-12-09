using DexPanel.Monitoring.Sensors;

namespace DexPanel.Monitoring.Tests;

public class FanSensorMapperTests
{
    private static FanInfo F(string name, string chip = "Nuvoton NCT6799D", double? rpm = 900) => new(name, chip, rpm);

    [Fact]
    public void Prefers_a_header_named_after_the_cpu()
    {
        Assert.Equal(2, FanSensorMapper.SelectCpuFan([F("Chassis Fan #1"), F("CPU OPT"), F("CPU Fan"), F("Pump Fan")], null));
        Assert.Equal(0, FanSensorMapper.SelectCpuFan([F("CPU OPT"), F("System Fan #1")], "auto"));
    }

    [Fact]
    public void Uses_the_chips_usual_cpu_header_for_generic_names()
    {
        Assert.Equal(1, FanSensorMapper.SelectCpuFan([F("Fan #1"), F("Fan #2"), F("Fan #3")], null));
        Assert.Equal(0, FanSensorMapper.SelectCpuFan([F("Fan #1", "ITE IT8689E"), F("Fan #2", "ITE IT8689E")], null));
    }

    [Fact]
    public void Falls_back_to_a_spinning_fan_when_the_usual_header_is_empty()
    {
        Assert.Equal(2, FanSensorMapper.SelectCpuFan([F("Fan #1", rpm: 0), F("Fan #2", rpm: 0), F("Fan #3", rpm: 1100)], null));
    }

    [Fact]
    public void The_config_wins_and_must_match()
    {
        Assert.Equal(2, FanSensorMapper.SelectCpuFan([F("CPU Fan"), F("Fan #2"), F("Fan #3")], "fan #3"));
        Assert.Equal(-1, FanSensorMapper.SelectCpuFan([F("CPU Fan")], "Fan #9"));
        Assert.Equal(-1, FanSensorMapper.SelectCpuFan([], null));
    }
}
