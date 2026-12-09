using DexPanel.Agent.Media;
using DexPanel.Companion;
using DexPanel.Contracts;

namespace DexPanel.Agent.Tests;

public class DeviceTests
{
    [Theory]
    [InlineData(0x240404u, "headset")]     // audio/video: wearable headset
    [InlineData(0x240418u, "headphones")]  // audio/video: headphones
    [InlineData(0x240414u, "speaker")]     // audio/video: loudspeaker
    [InlineData(0x002580u, "mouse")]       // peripheral: pointing device
    [InlineData(0x002540u, "keyboard")]    // peripheral: keyboard
    [InlineData(0x0025C0u, "mouse")]       // peripheral: combo keyboard + pointing
    [InlineData(0x002508u, "gamepad")]     // peripheral: gamepad
    [InlineData(0x5A020Cu, "phone")]       // phone: smartphone
    [InlineData(0x000704u, "watch")]       // wearable: wristwatch
    public void Class_of_device_gives_the_kind(uint raw, string kind) =>
        Assert.Equal(kind, DeviceKinds.FromClassOfDevice(raw));

    [Theory]
    [InlineData((ushort)15, (ushort)2, "mouse")]
    [InlineData((ushort)15, (ushort)1, "keyboard")]
    [InlineData((ushort)15, (ushort)4, "gamepad")]
    [InlineData((ushort)0x25, (ushort)1, "headphones")]
    [InlineData((ushort)3, (ushort)0, "watch")]
    public void Le_appearance_gives_the_kind(ushort category, ushort sub, string kind) =>
        Assert.Equal(kind, DeviceKinds.FromAppearance(category, sub));

    [Theory]
    [InlineData("MX Master 3S", "mouse")]
    [InlineData("Xbox Wireless Controller", "gamepad")]
    [InlineData("WH-1000XM4", "headphones")]
    [InlineData("Galaxy Buds2 Pro", "headphones")]
    [InlineData("Something", "other")]
    public void Name_is_the_fallback(string name, string kind) => Assert.Equal(kind, DeviceKinds.FromName(name));

    [Theory]
    [InlineData(-30, 100)]
    [InlineData(-50, 100)]
    [InlineData(-70, 50)]
    [InlineData(-90, 0)]
    [InlineData(-100, 0)]
    public void Signal_maps_to_percent(int dbm, int pct) => Assert.Equal(pct, DeviceKinds.SignalPct(dbm));

    [Fact]
    public void Devices_from_the_companion_are_sanitized()
    {
        var m = MediaHub.SanitizeDevices(new DevicesMessage(1, "devices",
        [
            new PeripheralDevice("3f2504e0-4f89-11d3-9a0c-0305e82c3301", "  WH-1000XM4\u0007 ", "headphones", "bluetooth", true, 140, -5),
            new PeripheralDevice("3f2504e0-4f89-11d3-9a0c-0305e82c3301", "Duplicate", "mouse", "bluetooth", true, 50, null),
            new PeripheralDevice("BAD ID", "Bad", "mouse", "bluetooth", true, 50, null),
            new PeripheralDevice("a1", "", "toaster", "usb", false, null, null),
        ]));
        Assert.Equal("devices", m.Type);
        Assert.Equal(2, m.Devices.Count);
        var d = m.Devices[0];
        Assert.Equal("WH-1000XM4", d.Name);
        Assert.Equal(100, d.BatteryPct);
        Assert.Equal(0, d.SignalPct);
        var e = m.Devices[1];
        Assert.Equal("Device", e.Name);
        Assert.Equal("other", e.Kind);
        Assert.Equal("bluetooth", e.Connection);
    }

    [Fact]
    public void Reads_airpods_battery_from_their_broadcast()
    {
        // 07 19 01 | model 0E 20 (AirPods Pro) | status 55 | buds 8 / 7 | flags 0, case 5 | …
        byte[] data = [0x07, 0x19, 0x01, 0x0E, 0x20, 0x55, 0x87, 0x05, 0x00, 0x00, 0x00];
        var r = AppleProximity.Parse(data)!;
        Assert.Equal(80, r.Bud1);
        Assert.Equal(70, r.Bud2);
        Assert.Equal(50, r.Case);
        Assert.Equal(70, r.Buds); // the emptier bud
    }

    [Fact]
    public void Unknown_bud_levels_are_ignored()
    {
        byte[] oneBud = [0x07, 0x19, 0x01, 0x0E, 0x20, 0x55, 0xF6, 0x0F, 0x00];
        var r = AppleProximity.Parse(oneBud)!;
        Assert.Null(r.Bud1);
        Assert.Equal(60, r.Buds);
        Assert.Null(r.Case);
        Assert.Null(AppleProximity.Parse([0x07, 0x19, 0x01, 0x0E, 0x20, 0x55, 0xFF, 0x0F, 0x00])); // nothing known
        Assert.Null(AppleProximity.Parse([0x10, 0x05, 0x01, 0x18, 0x44, 0x00, 0x00, 0x00, 0x00])); // other Apple message
        Assert.Null(AppleProximity.Parse([0x07, 0x19, 0x01]));                                       // too short
    }
}
