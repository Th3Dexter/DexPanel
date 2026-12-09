using DexPanel.Contracts;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Storage.Streams;

namespace DexPanel.Companion;

/// <summary>
/// Paired Bluetooth devices (classic and Low Energy) for the phone's Devices page: name, kind,
/// connected or not, battery and signal where Windows knows them.
/// Battery comes from what Windows itself shows in Settings (a device property, mostly headphones
/// and headsets) or, for Low Energy devices such as mice and keyboards, from their standard battery
/// service (read at most every few minutes, only while connected).
/// Devices on a vendor's USB receiver (2.4 GHz dongles) don't appear here: Windows only sees the
/// receiver, and their battery is only available through the vendor's own software.
/// </summary>
internal sealed class DeviceSource : IDisposable
{
    private const string IsConnectedKey = "System.Devices.Aep.IsConnected";
    private const string SignalKey = "System.Devices.Aep.SignalStrength";
    private const string ContainerKey = "System.Devices.Aep.ContainerId";
    /// <summary>The battery level Windows shows in Settings → Bluetooth & devices (a byte, 0–100).</summary>
    private const string BatteryKey = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";

    private static readonly TimeSpan GattInterval = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan GattTimeout = TimeSpan.FromSeconds(6);

    private readonly Dictionary<string, string> _kinds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (int? Pct, DateTime At)> _gatt = new(StringComparer.Ordinal);

    // AirPods / Beats: battery and signal from their broadcast (see AppleProximity).
    private static readonly TimeSpan AppleFresh = TimeSpan.FromMinutes(2);
    private const short AppleMinRssi = -75; // closer than this: the ones on your head, not a neighbour's
    private readonly BluetoothLEAdvertisementWatcher _watcher = new() { ScanningMode = BluetoothLEScanningMode.Passive };
    private readonly Lock _appleGate = new();
    private (AppleProximity.Reading Reading, short Rssi, DateTime At)? _apple;

    public DeviceSource()
    {
        _watcher.AdvertisementFilter.Advertisement.ManufacturerData.Add(new BluetoothLEManufacturerData { CompanyId = AppleProximity.CompanyId });
        _watcher.Received += OnAdvertisement;
        try { _watcher.Start(); }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or UnauthorizedAccessException)
        {
            CompanionLog.Write("Bluetooth advertisement watcher", ex); // no Bluetooth adapter, or it's off
        }
    }

    private void OnAdvertisement(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementReceivedEventArgs args)
    {
        if (args.RawSignalStrengthInDBm < AppleMinRssi) return;
        foreach (var m in args.Advertisement.ManufacturerData)
        {
            if (m.CompanyId != AppleProximity.CompanyId || m.Data.Length < 9) continue;
            var bytes = new byte[m.Data.Length];
            using (var reader = DataReader.FromBuffer(m.Data)) reader.ReadBytes(bytes);
            if (AppleProximity.Parse(bytes) is not { } reading) continue;
            lock (_appleGate)
            {
                // Two pairs close by: keep the stronger signal unless it's old.
                if (_apple is { } cur && DateTime.UtcNow - cur.At < TimeSpan.FromSeconds(30) && cur.Rssi > args.RawSignalStrengthInDBm + 6) return;
                _apple = (reading, args.RawSignalStrengthInDBm, DateTime.UtcNow);
            }
        }
    }

    private static bool IsApple(string name) =>
        name.Contains("AirPods", StringComparison.OrdinalIgnoreCase) || name.Contains("Beats", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Powerbeats", StringComparison.OrdinalIgnoreCase);

    public void Dispose()
    {
        _watcher.Received -= OnAdvertisement;
        try { _watcher.Stop(); }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException) { }
    }

    public async Task<DevicesMessage> ReadAsync(CancellationToken ct)
    {
        var props = new[] { IsConnectedKey, SignalKey, ContainerKey };
        var classic = await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true), props, DeviceInformationKind.AssociationEndpoint).AsTask(ct).ConfigureAwait(false);
        var le = await DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true), props, DeviceInformationKind.AssociationEndpoint).AsTask(ct).ConfigureAwait(false);

        // One physical device can be paired both ways (e.g. earbuds): merge by Windows' container.
        var merged = new Dictionary<Guid, Entry>();
        foreach (var (info, isLe) in classic.Select(d => (d, false)).Concat(le.Select(d => (d, true))))
        {
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(info.Name)) continue;
            var container = Get<Guid>(info, ContainerKey) ?? Guid.Empty;
            if (container == Guid.Empty) container = DeterministicGuid(info.Id);
            var connected = Get<bool>(info, IsConnectedKey) ?? false;
            var dbm = Get<int>(info, SignalKey);
            var kind = await KindAsync(info, isLe).ConfigureAwait(false);

            if (!merged.TryGetValue(container, out var e))
                merged[container] = e = new Entry(container, info.Name.Trim());
            e.Connected |= connected;
            if (dbm is { } d && d < 0) e.SignalPct = Math.Max(e.SignalPct ?? 0, DeviceKinds.SignalPct(d));
            if (e.Kind == PeripheralKinds.Other) e.Kind = kind;
            if (!isLe) e.Name = info.Name.Trim(); // the classic name is usually the product name
            e.Classic |= !isLe;
            if (isLe) e.LeIds.Add(info.Id);
        }

        foreach (var e in merged.Values)
        {
            ct.ThrowIfCancellationRequested();
            e.BatteryPct = await PnpBatteryAsync(e.Container, ct).ConfigureAwait(false);
            if (e.BatteryPct is null && e.Connected)
                foreach (var id in e.LeIds)
                    if ((e.BatteryPct = await GattBatteryAsync(id).ConfigureAwait(false)) is not null) break;
            if (e.Connected && IsApple(e.Name))
            {
                lock (_appleGate)
                {
                    if (_apple is { } a && DateTime.UtcNow - a.At < AppleFresh)
                    {
                        e.BatteryPct ??= a.Reading.Buds;
                        e.SignalPct ??= DeviceKinds.SignalPct(a.Rssi);
                        if (e.Kind == PeripheralKinds.Other || e.Kind == PeripheralKinds.Headset) e.Kind = PeripheralKinds.Headphones;
                    }
                }
            }
            if (!e.Connected) e.SignalPct = null;
        }

        var devices = merged.Values
            .OrderByDescending(e => e.Connected)
            .ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(e => new PeripheralDevice(
                e.Container.ToString("D"),
                e.Name,
                e.Kind,
                e.Classic ? "bluetooth" : "bluetoothLE",
                e.Connected,
                e.BatteryPct,
                e.SignalPct))
            .ToArray();
        return new DevicesMessage(Protocol.SchemaVersion, MediaProtocol.Devices, devices);
    }

    private sealed class Entry(Guid container, string name)
    {
        public Guid Container { get; } = container;
        public string Name { get; set; } = name;
        public string Kind { get; set; } = PeripheralKinds.Other;
        public bool Connected { get; set; }
        public bool Classic { get; set; }
        public int? BatteryPct { get; set; }
        public int? SignalPct { get; set; }
        public List<string> LeIds { get; } = [];
    }

    // ── battery ──

    private static async Task<int?> PnpBatteryAsync(Guid container, CancellationToken ct)
    {
        try
        {
            var nodes = await DeviceInformation.FindAllAsync(
                $"System.Devices.ContainerId:=\"{{{container}}}\"", [BatteryKey], DeviceInformationKind.Device).AsTask(ct).ConfigureAwait(false);
            int? best = null;
            foreach (var n in nodes)
                if (n.Properties.TryGetValue(BatteryKey, out var v) && v is byte b && b <= 100)
                    best = Math.Max(best ?? 0, b);
            return best;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>The standard Bluetooth LE battery service (0x180F), cached for a few minutes.</summary>
    private async Task<int?> GattBatteryAsync(string id)
    {
        var now = DateTime.UtcNow;
        if (_gatt.TryGetValue(id, out var cached) && now - cached.At < GattInterval) return cached.Pct;
        int? pct = null;
        try
        {
            using var timeout = new CancellationTokenSource(GattTimeout);
            using var device = await BluetoothLEDevice.FromIdAsync(id).AsTask(timeout.Token).ConfigureAwait(false);
            if (device is not null && device.ConnectionStatus == BluetoothConnectionStatus.Connected)
            {
                var services = await device.GetGattServicesForUuidAsync(GattServiceUuids.Battery, BluetoothCacheMode.Uncached).AsTask(timeout.Token).ConfigureAwait(false);
                try
                {
                    if (services.Status == GattCommunicationStatus.Success && services.Services.Count > 0)
                    {
                        var chars = await services.Services[0].GetCharacteristicsForUuidAsync(GattCharacteristicUuids.BatteryLevel, BluetoothCacheMode.Uncached).AsTask(timeout.Token).ConfigureAwait(false);
                        if (chars.Status == GattCommunicationStatus.Success && chars.Characteristics.Count > 0)
                        {
                            var value = await chars.Characteristics[0].ReadValueAsync(BluetoothCacheMode.Uncached).AsTask(timeout.Token).ConfigureAwait(false);
                            if (value.Status == GattCommunicationStatus.Success && value.Value.Length >= 1)
                            {
                                var b = DataReader.FromBuffer(value.Value).ReadByte();
                                if (b <= 100) pct = b;
                            }
                        }
                    }
                }
                finally
                {
                    foreach (var s in services.Services) s.Dispose();
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or ObjectDisposedException or ArgumentException)
        {
            pct = null; // not readable (asleep, busy, or the device doesn't allow it)
        }
        _gatt[id] = (pct, now);
        return pct;
    }

    // ── kind ──

    private async Task<string> KindAsync(DeviceInformation info, bool isLe)
    {
        if (_kinds.TryGetValue(info.Id, out var known)) return known;
        string? kind = null;
        try
        {
            if (isLe)
            {
                using var d = await BluetoothLEDevice.FromIdAsync(info.Id).AsTask().ConfigureAwait(false);
                if (d?.Appearance is { } a) kind = DeviceKinds.FromAppearance(a.Category, a.SubCategory);
            }
            else
            {
                using var d = await BluetoothDevice.FromIdAsync(info.Id).AsTask().ConfigureAwait(false);
                if (d?.ClassOfDevice is { } c) kind = DeviceKinds.FromClassOfDevice(c.RawValue);
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Runtime.InteropServices.COMException or ArgumentException)
        {
            // fall back to the name
        }
        kind ??= DeviceKinds.FromName(info.Name);
        _kinds[info.Id] = kind;
        return kind;
    }

    private static T? Get<T>(DeviceInformation info, string key) where T : struct =>
        info.Properties.TryGetValue(key, out var v) && v is T t ? t : null;

    private static Guid DeterministicGuid(string s)
    {
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(s));
        return new Guid(hash.AsSpan(0, 16));
    }
}
