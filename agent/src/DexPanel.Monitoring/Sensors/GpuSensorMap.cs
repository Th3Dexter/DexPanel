namespace DexPanel.Monitoring.Sensors;

public enum GpuVendor { Nvidia, Amd, Intel }

public sealed record GpuSensorMap(
    int Load,
    int Temperature,
    int Hotspot,
    int VramUsed,
    int VramTotal,
    int CoreClock,
    int MemoryClock,
    int Power,
    IReadOnlyList<int>? EngineLoads = null);

public sealed record GpuCandidate(GpuVendor Vendor, string Name, double? VramTotalMB);

public static class GpuSensorMapper
{
    /// <summary>
    /// GPU load is the driver's "GPU Core" figure (as Afterburner, GPU-Z and HWiNFO show it). Windows'
    /// per-engine utilisation ("D3D 3D", "D3D Copy", "D3D Video Decode" …, what Task Manager shows)
    /// is kept only as the fallback for GPUs whose driver reports no load.
    /// </summary>
    public static GpuSensorMap Resolve(IReadOnlyList<SensorInfo> s) => new(
        EngineLoads: EngineLoadSensors(s),
        Load: SensorLookup.Find(s, SensorKind.Load, "GPU Core"),
        Temperature: SensorLookup.Find(s, SensorKind.Temperature, "GPU Core"),
        Hotspot: SensorLookup.Find(s, SensorKind.Temperature, "GPU Hot Spot", "GPU Hotspot"),
        VramUsed: SensorLookup.Find(s, SensorKind.SmallData, "GPU Memory Used", "D3D Dedicated Memory Used"),
        VramTotal: SensorLookup.Find(s, SensorKind.SmallData, "GPU Memory Total", "D3D Dedicated Memory Total"),
        CoreClock: SensorLookup.Find(s, SensorKind.Clock, "GPU Core"),
        MemoryClock: SensorLookup.Find(s, SensorKind.Clock, "GPU Memory"),
        Power: SensorLookup.Find(s, SensorKind.Power, "GPU Package", "GPU Power", "GPU Board Power"));

    private static int[] EngineLoadSensors(IReadOnlyList<SensorInfo> s)
    {
        var list = new List<int>();
        for (var i = 0; i < s.Count; i++)
        {
            if (s[i].Kind == SensorKind.Load && s[i].Name.StartsWith("D3D ", StringComparison.OrdinalIgnoreCase)
                && !s[i].Name.Contains("Memory", StringComparison.OrdinalIgnoreCase))
                list.Add(i);
        }
        return [.. list];
    }

    /// <summary>
    /// Picks the GPU to show. Many CPUs (Ryzen 7000/9000, most Intel) have a small integrated GPU
    /// besides the graphics card, so prefer NVIDIA, then the GPU with the most dedicated memory.
    /// </summary>
    public static int SelectPrimary(IReadOnlyList<GpuCandidate> gpus)
    {
        if (gpus.Count == 0) return -1;
        var best = 0;
        for (var i = 1; i < gpus.Count; i++)
        {
            if (Score(gpus[i]) > Score(gpus[best])) best = i;
        }
        return best;

        static double Score(GpuCandidate g) =>
            (g.Vendor == GpuVendor.Nvidia ? 1_000_000 : 0) + (g.VramTotalMB ?? 0);
    }
}
