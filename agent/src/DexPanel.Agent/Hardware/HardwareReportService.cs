using System.Globalization;
using DexPanel.Contracts;
using DexPanel.Monitoring.Inventory;

namespace DexPanel.Agent.Hardware;

/// <summary>
/// Remembers what the summary needs from the live sensors: the highest CPU and GPU power seen
/// (kept on disk, so the estimate grows over days of use) and which GPU the panel shows.
/// A different GPU starts the peaks over.
/// </summary>
public sealed class PowerPeaks(string? path)
{
    private const double MaxPlausibleW = 1500;
    private const double SaveStepW = 5;

    private readonly Lock _gate = new();
    private bool _loaded;
    private double? _cpu, _gpu;
    private double _savedCpu, _savedGpu;
    private string? _gpuName;
    private double? _vramMB;

    public (double? CpuW, double? GpuW, string? GpuName, double? VramMB) Current
    {
        get
        {
            lock (_gate)
            {
                Load();
                return (_cpu, _gpu, _gpuName, _vramMB);
            }
        }
    }

    /// <summary>Called with every telemetry frame.</summary>
    public void Observe(CpuTelemetry? cpu, GpuTelemetry? gpu)
    {
        bool save;
        lock (_gate)
        {
            Load();
            if (gpu?.Name is { Length: > 0 } name && !string.Equals(name, _gpuName, StringComparison.Ordinal))
            {
                if (_gpuName is not null) _gpu = null; // new graphics card: its own peak
                _gpuName = name;
                _savedGpu = 0;
            }
            if (gpu?.VramTotalMB is > 0) _vramMB = gpu.VramTotalMB;
            if (cpu?.PowerW is > 0 and < MaxPlausibleW && cpu.PowerW > (_cpu ?? 0)) _cpu = cpu.PowerW;
            if (gpu?.PowerW is > 0 and < MaxPlausibleW && gpu.PowerW > (_gpu ?? 0)) _gpu = gpu.PowerW;
            save = (_cpu ?? 0) - _savedCpu >= SaveStepW || (_gpu ?? 0) - _savedGpu >= SaveStepW;
            if (save)
            {
                _savedCpu = _cpu ?? 0;
                _savedGpu = _gpu ?? 0;
            }
        }
        if (save) Save();
    }

    private void Load()
    {
        if (_loaded) return;
        _loaded = true;
        if (path is null) return;
        try
        {
            if (!File.Exists(path)) return;
            foreach (var line in File.ReadAllLines(path))
            {
                var i = line.IndexOf('=', StringComparison.Ordinal);
                if (i <= 0) continue;
                var (key, value) = (line[..i], line[(i + 1)..]);
                var number = double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && d is > 0 and < MaxPlausibleW ? d : (double?)null;
                switch (key)
                {
                    case "cpu": _cpu = number; _savedCpu = number ?? 0; break;
                    case "gpu": _gpu = number; _savedGpu = number ?? 0; break;
                    case "gpuName": _gpuName = value.Length is > 0 and <= 200 ? value : null; break;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private void Save()
    {
        if (path is null) return;
        string text;
        lock (_gate)
            text = string.Create(CultureInfo.InvariantCulture, $"cpu={_cpu ?? 0:0.#}\ngpu={_gpu ?? 0:0.#}\ngpuName={_gpuName}\n");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>
/// Builds the hardware summary on request. Reading Windows takes a second or two, so a report is
/// reused for a short while; saving the power supply's wattage rebuilds only the judgement.
/// </summary>
public sealed class HardwareReportService(PowerPeaks peaks, GameTracker games, string? psuPath, ILogger<HardwareReportService> logger) : IDisposable
{
    // The parts rarely change; "Check again" (refresh) reads them at once.
    private static readonly TimeSpan InventoryMaxAge = TimeSpan.FromMinutes(10);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private HardwareInventory? _inventory;
    private long _inventoryAt;

    public async Task<HardwareReport> GetAsync(CancellationToken ct, bool refresh = false)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var (cpuW, gpuW, gpuName, vram) = peaks.Current;
            if (refresh || _inventory is null || Environment.TickCount64 - _inventoryAt > InventoryMaxAge.TotalMilliseconds)
            {
                _inventory = await Task.Run(() => Read(gpuName, vram), ct).ConfigureAwait(false);
                _inventoryAt = Environment.TickCount64;
            }
            return HardwareAdvisor.Build(_inventory, cpuW, gpuW, ReadPsu(), DateTimeOffset.UtcNow, games.Games()) with { GameTesting = games.Enabled };
        }
        finally { _gate.Release(); }
    }

    /// <summary>Saves the power supply's wattage (null clears it). False when out of range.</summary>
    public bool SetPsu(int? watts)
    {
        if (watts is { } w && (w < HwProtocol.MinPsuWatts || w > HwProtocol.MaxPsuWatts)) return false;
        if (psuPath is null) return true;
        try
        {
            if (watts is null) File.Delete(psuPath);
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(psuPath)!);
                File.WriteAllText(psuPath, watts.Value.ToString(CultureInfo.InvariantCulture));
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.HardwareReportPart(logger, "power supply", ex.Message);
            return false;
        }
    }

    private int? ReadPsu()
    {
        try
        {
            return psuPath is not null && File.Exists(psuPath)
                && int.TryParse(File.ReadAllText(psuPath).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var w)
                && w is >= HwProtocol.MinPsuWatts and <= HwProtocol.MaxPsuWatts ? w : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    public void Dispose() => _gate.Dispose();

    private HardwareInventory Read(string? gpuName, double? vram)
    {
        if (!OperatingSystem.IsWindows())
            return new HardwareInventory(new HwSystem(System.Runtime.InteropServices.RuntimeInformation.OSDescription, null, null, null, null, false, null, null),
                null, [], null, null, []);
        return WindowsInventoryReader.Read(gpuName, vram, (part, ex) => Log.HardwareReportPart(logger, part, $"{ex.GetType().Name}: {ex.Message}"));
    }
}
