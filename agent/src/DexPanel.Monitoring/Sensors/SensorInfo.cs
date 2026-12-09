namespace DexPanel.Monitoring.Sensors;

/// <summary>Library-independent sensor kinds, so mapping logic is testable on any OS.</summary>
public enum SensorKind { Other, Load, Temperature, Clock, Power, SmallData, Data }

/// <summary>Description of one hardware sensor as seen during resolution (not per tick).</summary>
public readonly record struct SensorInfo(string Name, SensorKind Kind);

internal static class SensorRounding
{
    public static double? Round1(float? v) =>
        v is { } f && float.IsFinite(f) ? Math.Round(f, 1) : null;

    public static double? Round1(double? v) =>
        v is { } d && double.IsFinite(d) ? Math.Round(d, 1) : null;
}

internal static class SensorLookup
{
    /// <summary>Index of the first sensor matching one of the names (in priority order), or -1.</summary>
    public static int Find(IReadOnlyList<SensorInfo> sensors, SensorKind kind, params ReadOnlySpan<string> namesByPriority)
    {
        foreach (var name in namesByPriority)
        {
            for (var i = 0; i < sensors.Count; i++)
            {
                if (sensors[i].Kind == kind && string.Equals(sensors[i].Name, name, StringComparison.OrdinalIgnoreCase))
                    return i;
            }
        }
        return -1;
    }
}
