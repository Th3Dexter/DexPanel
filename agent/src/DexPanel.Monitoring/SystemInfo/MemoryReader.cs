using System.Runtime.InteropServices;
using DexPanel.Contracts;
using DexPanel.Monitoring.Sensors;

namespace DexPanel.Monitoring.SystemInfo;

/// <summary>Physical memory via GlobalMemoryStatusEx: exact, cheap, no elevation needed.</summary>
public static partial class MemoryReader
{
    private const double BytesPerMB = 1024 * 1024;

    public static RamTelemetry Read()
    {
        if (!OperatingSystem.IsWindows()) return new RamTelemetry(null, null, null, null);

        var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (!GlobalMemoryStatusEx(ref status)) return new RamTelemetry(null, null, null, null);

        return FromBytes(status.TotalPhys, status.AvailPhys);
    }

    internal static RamTelemetry FromBytes(ulong total, ulong available)
    {
        if (total == 0) return new RamTelemetry(null, null, null, null);
        var used = total - Math.Min(available, total);
        return new RamTelemetry(
            SensorRounding.Round1(total / BytesPerMB),
            SensorRounding.Round1(used / BytesPerMB),
            SensorRounding.Round1(available / BytesPerMB),
            SensorRounding.Round1(used * 100.0 / total));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);
}
