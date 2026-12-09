namespace DexPanel.Monitoring.Sensors;

/// <summary>One fan header on the motherboard's monitoring chip.</summary>
/// <param name="Name">The library's name: "CPU Fan" on boards it knows, otherwise "Fan #2".</param>
/// <param name="Chip">The monitoring chip ("Nuvoton NCT6799D", "ITE IT8689E").</param>
/// <param name="Rpm">Current reading, if any.</param>
public sealed record FanInfo(string Name, string Chip, double? Rpm);

public static class FanSensorMapper
{
    /// <summary>
    /// Which fan is the CPU fan. Order: the name set in the agent config ("cpuFanSensor"); a header
    /// the library names after the CPU ("CPU Fan", then "CPU OPT"); the chip's usual CPU header
    /// (Nuvoton: "Fan #2" = CPUFANIN; ITE and Fintek: "Fan #1"); finally the first spinning fan.
    /// </summary>
    public static int SelectCpuFan(IReadOnlyList<FanInfo> fans, string? configured)
    {
        if (fans.Count == 0) return -1;
        if (!string.IsNullOrWhiteSpace(configured) && !configured.Equals("auto", StringComparison.OrdinalIgnoreCase))
            return Index(fans, f => f.Name.Equals(configured.Trim(), StringComparison.OrdinalIgnoreCase));

        var named = Index(fans, f => f.Name.Contains("CPU", StringComparison.OrdinalIgnoreCase) && !f.Name.Contains("OPT", StringComparison.OrdinalIgnoreCase)
                                     && !f.Name.Contains("Pump", StringComparison.OrdinalIgnoreCase));
        if (named < 0) named = Index(fans, f => f.Name.Contains("CPU", StringComparison.OrdinalIgnoreCase));
        if (named >= 0) return named;

        static bool Is(FanInfo f, string chip) => f.Chip.Contains(chip, StringComparison.OrdinalIgnoreCase);
        var usual = Index(fans, f =>
            (Is(f, "Nuvoton") || Is(f, "NCT")) ? f.Name.Equals("Fan #2", StringComparison.OrdinalIgnoreCase)
            : (Is(f, "ITE") || Is(f, "IT8") || Is(f, "Fintek") || Is(f, "F718")) && f.Name.Equals("Fan #1", StringComparison.OrdinalIgnoreCase));
        if (usual >= 0 && fans[usual].Rpm is > 0) return usual;

        var spinning = Index(fans, f => f.Rpm is > 0);
        return spinning >= 0 ? spinning : usual;
    }

    private static int Index(IReadOnlyList<FanInfo> fans, Func<FanInfo, bool> match)
    {
        for (var i = 0; i < fans.Count; i++) if (match(fans[i])) return i;
        return -1;
    }
}
