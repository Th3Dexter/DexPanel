using System.Management;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using DexPanel.Contracts;
using Microsoft.Win32;

namespace DexPanel.Monitoring.Inventory;

/// <summary>
/// Reads the PC's parts from Windows (WMI and the registry). Every part is read on its own: one that
/// can't be read is left out, it never stops the rest. Takes a second or two; call it off the hot path.
/// </summary>
[SupportedOSPlatform("windows")]
public static class WindowsInventoryReader
{
    private static readonly System.Management.EnumerationOptions Options = new() { Timeout = TimeSpan.FromSeconds(10), ReturnImmediately = true };

    /// <param name="primaryGpu">Name of the GPU the panel shows (from the sensors) and its memory, to mark it.</param>
    public static HardwareInventory Read(string? primaryGpu, double? primaryVramMB, Action<string, Exception>? onError = null)
    {
        T Try<T>(string part, Func<T> read, T fallback)
        {
            try { return read(); }
            catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException or InvalidOperationException or FormatException or IOException)
            {
                onError?.Invoke(part, ex);
                return fallback;
            }
        }

        var system = Try("system", ReadSystem, new HwSystem(null, null, null, null, null, false, null, null));
        return new HardwareInventory(
            system,
            Try("cpu", ReadCpu, null),
            Try("gpu", () => ReadGpus(primaryGpu, primaryVramMB), []),
            Try("board", ReadBoard, null),
            Try("memory", ReadMemory, null),
            Try("disks", () => ReadDisks(onError), []));
    }

    // ── System ──

    private static HwSystem ReadSystem()
    {
        string? os = null, manufacturer = null, model = null;
        int? build = null;
        double? uptime = null;
        var laptop = false;

        foreach (var o in Query(@"root\cimv2", "SELECT Caption, BuildNumber, LastBootUpTime FROM Win32_OperatingSystem"))
        {
            os = Text(o["Caption"])?.Replace("Microsoft ", "", StringComparison.Ordinal);
            build = int.TryParse(Text(o["BuildNumber"]), out var b) ? b : null;
            if (Text(o["LastBootUpTime"]) is { } boot)
                uptime = Math.Round((DateTime.Now - ManagementDateTimeConverter.ToDateTime(boot)).TotalHours, 1);
        }
        foreach (var o in Query(@"root\cimv2", "SELECT Manufacturer, Model, PCSystemType FROM Win32_ComputerSystem"))
        {
            manufacturer = Text(o["Manufacturer"]);
            model = Text(o["Model"]);
            laptop |= Number(o["PCSystemType"]) == 2; // Mobile
        }
        foreach (var o in Query(@"root\cimv2", "SELECT ChassisTypes FROM Win32_SystemEnclosure"))
        {
            // Portable, Laptop, Notebook, Sub Notebook, Tablet, Convertible, Detachable
            if (o["ChassisTypes"] is ushort[] types) laptop |= types.Any(t => t is 8 or 9 or 10 or 14 or 30 or 31 or 32);
        }

        using var nt = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        var version = nt?.GetValue("DisplayVersion") as string;
        // Windows 11 still says "Windows 10" in some places; the build tells them apart.
        if (os is not null && build >= 22000) os = os.Replace("Windows 10", "Windows 11", StringComparison.Ordinal);

        return new HwSystem(os, version, build, Generic(manufacturer), Generic(model), laptop, PowerPlan(), uptime);
    }

    private static string? PowerPlan()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes");
        return (key?.GetValue("ActivePowerScheme") as string)?.ToLowerInvariant() switch
        {
            null => null,
            "a1841308-3541-4fab-bc81-f71556f20b4a" => "powerSaver",
            "381b4222-f694-41f0-9685-ff5bb260df2e" => "balanced",
            "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c" => "highPerformance",
            "e9a42b02-d5df-448d-aa00-03f14749eb61" => "ultimate",
            _ => "custom",
        };
    }

    // ── CPU ──

    private static HwCpu? ReadCpu()
    {
        string? name = null, socket = null;
        int cores = 0, threads = 0, mhz = 0;
        foreach (var o in Query(@"root\cimv2", "SELECT Name, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed, SocketDesignation FROM Win32_Processor"))
        {
            name ??= Text(o["Name"]);
            socket ??= Text(o["SocketDesignation"]);
            cores += (int)(Number(o["NumberOfCores"]) ?? 0);
            threads += (int)(Number(o["NumberOfLogicalProcessors"]) ?? 0);
            mhz = Math.Max(mhz, (int)(Number(o["MaxClockSpeed"]) ?? 0));
        }
        return name is null ? null : new HwCpu(name, Positive(cores), Positive(threads), Positive(mhz), socket);
    }

    // ── GPU ──

    private static List<HwGpu> ReadGpus(string? primaryName, double? primaryVramMB)
    {
        var gpus = new List<HwGpu>();
        foreach (var o in Query(@"root\cimv2", "SELECT Name, DriverVersion, DriverDate, PNPDeviceID, AdapterRAM FROM Win32_VideoController"))
        {
            var name = Text(o["Name"]);
            var pnp = Text(o["PNPDeviceID"]);
            // Only real graphics cards: skips remote-desktop and virtual display adapters.
            if (name is null || pnp is null || !pnp.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase)) continue;

            var primary = primaryName is not null && name.Equals(primaryName.Trim(), StringComparison.OrdinalIgnoreCase);
            // AdapterRAM is 32-bit (wrong above 4 GB); the sensors know the real size of the main GPU.
            var vram = primary ? primaryVramMB : Number(o["AdapterRAM"]) is { } ram and > 0 and < uint.MaxValue ? Math.Round(ram / 1048576) : null;
            var (width, maxWidth) = PcieLinkWidth(pnp);
            gpus.Add(new HwGpu(name, vram, Text(o["DriverVersion"]), CimDate(o["DriverDate"]), width, maxWidth, primary));
        }
        if (gpus.Count > 0 && !gpus.Any(g => g.Primary)) gpus[0] = gpus[0] with { Primary = true };
        return [.. gpus.OrderByDescending(g => g.Primary)];
    }

    /// <summary>PCI Express lanes in use and supported, from the device's own properties.</summary>
    private static (int? Width, int? Max) PcieLinkWidth(string pnpDeviceId)
    {
        try
        {
            var path = $"Win32_PnPEntity.DeviceID=\"{pnpDeviceId.Replace(@"\", @"\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)}\"";
            using var entity = new ManagementObject(@"root\cimv2", path, null);
            using var input = entity.GetMethodParameters("GetDeviceProperties");
            input["devicePropertyKeys"] = new[] { "DEVPKEY_PciDevice_CurrentLinkWidth", "DEVPKEY_PciDevice_MaxLinkWidth" };
            using var output = entity.InvokeMethod("GetDeviceProperties", input, null);
            int? width = null, max = null;
            if (output?["deviceProperties"] is ManagementBaseObject[] props)
            {
                foreach (var p in props)
                {
                    using (p)
                    {
                        var key = Text(p["KeyName"]);
                        var value = Number(p["Data"]) is { } v and > 0 and <= 32 ? (int?)v : null;
                        if (key == "DEVPKEY_PciDevice_CurrentLinkWidth") width = value;
                        else if (key == "DEVPKEY_PciDevice_MaxLinkWidth") max = value;
                    }
                }
            }
            return (width, max);
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException or InvalidCastException)
        {
            return (null, null);
        }
    }

    // ── Board ──

    private static HwBoard? ReadBoard()
    {
        string? manufacturer = null, product = null, bios = null, biosDate = null;
        foreach (var o in Query(@"root\cimv2", "SELECT Manufacturer, Product FROM Win32_BaseBoard"))
        {
            manufacturer = Text(o["Manufacturer"]);
            product = Text(o["Product"]);
        }
        foreach (var o in Query(@"root\cimv2", "SELECT SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS"))
        {
            bios = Text(o["SMBIOSBIOSVersion"]);
            biosDate = CimDate(o["ReleaseDate"]);
        }
        return manufacturer is null && product is null && bios is null ? null
            : new HwBoard(Generic(manufacturer), Generic(product), bios, biosDate);
    }

    // ── Memory ──

    private static HwMemory? ReadMemory()
    {
        var modules = new List<HwMemoryModule>();
        var slots = new List<(string? Locator, string? Bank)>();
        string? kind = null;
        foreach (var o in Query(@"root\cimv2",
            "SELECT Capacity, Speed, ConfiguredClockSpeed, Manufacturer, PartNumber, DeviceLocator, BankLabel, SMBIOSMemoryType FROM Win32_PhysicalMemory"))
        {
            var capacity = Number(o["Capacity"]) ?? 0;
            if (capacity <= 0) continue;
            var locator = Text(o["DeviceLocator"]);
            var bank = Text(o["BankLabel"]);
            slots.Add((locator, bank));
            kind ??= (Number(o["SMBIOSMemoryType"]) ?? 0) switch
            {
                24 => "DDR3",
                26 => "DDR4",
                29 => "LPDDR3",
                30 => "LPDDR4",
                34 => "DDR5",
                35 => "LPDDR5",
                _ => null,
            };
            modules.Add(new HwMemoryModule(locator, Math.Round(capacity / 1048576), Positive((int)(Number(o["Speed"]) ?? 0)),
                Positive((int)(Number(o["ConfiguredClockSpeed"]) ?? 0)), Generic(Text(o["Manufacturer"])), Generic(Text(o["PartNumber"]))));
        }
        if (modules.Count == 0) return null;

        var slotCount = 0;
        foreach (var o in Query(@"root\cimv2", "SELECT MemoryDevices, Use FROM Win32_PhysicalMemoryArray"))
        {
            if (Number(o["Use"]) == 3) slotCount += (int)(Number(o["MemoryDevices"]) ?? 0); // system memory
        }

        return new HwMemory(modules.Sum(m => m.CapacityMB), kind, Positive(Math.Max(slotCount, modules.Count)), MemoryLayout.Channels(slots), modules);
    }

    // ── Disks ──

    private static List<HwDisk> ReadDisks(Action<string, Exception>? onError)
    {
        const string storage = @"root\Microsoft\Windows\Storage";
        var systemLetter = char.ToUpperInvariant(Environment.SystemDirectory[0]);

        // Wear and temperature need administrator rights (the agent has them); optional.
        var reliability = new Dictionary<string, (int? Wear, double? Temp)>(StringComparer.Ordinal);
        try
        {
            foreach (var o in Query(storage, "SELECT DeviceId, Wear, Temperature FROM MSFT_StorageReliabilityCounter"))
            {
                if (Text(o["DeviceId"]) is not { } id) continue;
                var wear = Number(o["Wear"]) is { } w and >= 0 and <= 255 ? (int?)w : null;
                var temp = Number(o["Temperature"]) is { } t and > 0 and < 120 ? (double?)t : null;
                reliability[id] = (wear, temp);
            }
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException)
        {
            onError?.Invoke("disk wear", ex);
        }

        var letters = new Dictionary<string, List<char>>(StringComparer.Ordinal);
        foreach (var o in Query(storage, "SELECT DiskNumber, DriveLetter FROM MSFT_Partition"))
        {
            var letter = o["DriveLetter"] switch
            {
                char c => c,
                ushort u => (char)u,
                _ => '\0',
            };
            if (!char.IsAsciiLetter(letter) || Number(o["DiskNumber"]) is not { } disk) continue;
            var key = ((long)disk).ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!letters.TryGetValue(key, out var list)) letters[key] = list = [];
            list.Add(char.ToUpperInvariant(letter));
        }

        var disks = new List<HwDisk>();
        foreach (var o in Query(storage, "SELECT DeviceId, FriendlyName, MediaType, BusType, Size, HealthStatus FROM MSFT_PhysicalDisk"))
        {
            var id = Text(o["DeviceId"]) ?? "";
            var bus = Number(o["BusType"]);
            var kind = bus switch
            {
                7 => "usb",
                17 => "nvme",
                _ => Number(o["MediaType"]) switch { 3 => "hdd", 4 => "ssd", _ => "unknown" },
            };
            var health = Number(o["HealthStatus"]) switch { 0 => "ok", 1 => "warning", 2 => "failing", _ => "unknown" };
            var volumes = (letters.TryGetValue(id, out var ls) ? ls : []).Order().Select(l => Volume(l, l == systemLetter)).OfType<HwVolume>().ToList();
            reliability.TryGetValue(id, out var r);
            disks.Add(new HwDisk(Text(o["FriendlyName"]) ?? "Drive", kind, Math.Round((Number(o["Size"]) ?? 0) / 1e9), health,
                r.Wear, r.Temp, volumes.Any(v => v.System), volumes));
        }
        return [.. disks.OrderByDescending(d => d.System).ThenBy(d => (d.Volumes.Count > 0 ? d.Volumes[0].Letter : "~"), StringComparer.Ordinal)];
    }

    private static HwVolume? Volume(char letter, bool system)
    {
        try
        {
            var d = new DriveInfo($"{letter}:\\");
            return d.IsReady ? new HwVolume($"{letter}:", Math.Round(d.TotalSize / 1e9, 1), Math.Round(d.AvailableFreeSpace / 1e9, 1), system) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    // ── helpers ──

    private static List<ManagementBaseObject> Query(string scope, string wql)
    {
        using var searcher = new ManagementObjectSearcher(new ManagementScope(scope), new ObjectQuery(wql), Options);
        using var results = searcher.Get();
        return [.. results.Cast<ManagementBaseObject>()];
    }

    private static string? Text(object? o) => o?.ToString()?.Trim() is { Length: > 0 } s ? s : null;

    private static double? Number(object? o) => o switch
    {
        null => null,
        string s => double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : null,
        IConvertible c => c.ToDouble(System.Globalization.CultureInfo.InvariantCulture),
        _ => null,
    };

    private static int? Positive(int v) => v > 0 ? v : null;

    private static string? CimDate(object? o) =>
        Text(o) is { Length: >= 8 } s && DateTime.TryParseExact(s[..8], "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var d) ? d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) : null;

    /// <summary>Drops the placeholders boards and modules often report instead of a real value.</summary>
    private static string? Generic(string? s) =>
        s is null || s.Equals("To be filled by O.E.M.", StringComparison.OrdinalIgnoreCase) || s.Equals("Default string", StringComparison.OrdinalIgnoreCase)
            || s.Equals("System Product Name", StringComparison.OrdinalIgnoreCase) || s.Equals("Unknown", StringComparison.OrdinalIgnoreCase)
            || s.Equals("Undefined", StringComparison.OrdinalIgnoreCase) || s.All(c => c is '0' or ' ')
            ? null
            : s;
}
