using DexPanel.Contracts;

namespace DexPanel.Companion;

/// <summary>What kind of device it is, from what Bluetooth reports (pure code, also tested).</summary>
internal static class DeviceKinds
{
    /// <summary>Bluetooth classic "class of device": major class bits 8–12, minor bits 2–7.</summary>
    internal static string? FromClassOfDevice(uint raw)
    {
        var major = (raw >> 8) & 0x1F;
        var minor = (raw >> 2) & 0x3F;
        return major switch
        {
            1 => PeripheralKinds.Computer,
            2 => PeripheralKinds.Phone,
            4 => minor switch
            {
                1 or 2 => PeripheralKinds.Headset,      // wearable headset, hands-free
                5 or 7 => PeripheralKinds.Speaker,      // loudspeaker, portable audio
                6 => PeripheralKinds.Headphones,
                _ => null,
            },
            5 => (minor & 0x0F) is 1 or 2 ? PeripheralKinds.Gamepad    // joystick, gamepad
                : (minor & 0x20) != 0 ? PeripheralKinds.Mouse          // pointing device (also combo)
                : (minor & 0x10) != 0 ? PeripheralKinds.Keyboard
                : null,
            7 => minor == 1 ? PeripheralKinds.Watch : null,
            _ => null,
        };
    }

    /// <summary>Bluetooth LE "appearance": category (10 bits) and subcategory (6 bits).</summary>
    internal static string? FromAppearance(ushort category, ushort sub) => category switch
    {
        1 => PeripheralKinds.Phone,
        2 => PeripheralKinds.Computer,
        3 => PeripheralKinds.Watch,
        15 => sub switch // human interface device
        {
            1 => PeripheralKinds.Keyboard,
            2 => PeripheralKinds.Mouse,
            3 or 4 => PeripheralKinds.Gamepad,
            _ => null,
        },
        0x21 => PeripheralKinds.Speaker,   // audio sink
        0x25 => PeripheralKinds.Headphones, // wearable audio device: earbuds, headset, headphones
        _ => null,
    };

    internal static string FromName(string name)
    {
        var n = name.ToLowerInvariant();
        if (n.Contains("mouse", StringComparison.Ordinal) || n.Contains("mx ", StringComparison.Ordinal)) return PeripheralKinds.Mouse;
        if (n.Contains("keyboard", StringComparison.Ordinal) || n.Contains("keys", StringComparison.Ordinal)) return PeripheralKinds.Keyboard;
        if (n.Contains("controller", StringComparison.Ordinal) || n.Contains("gamepad", StringComparison.Ordinal) || n.Contains("xbox", StringComparison.Ordinal) || n.Contains("dualsense", StringComparison.Ordinal))
            return PeripheralKinds.Gamepad;
        if (n.Contains("buds", StringComparison.Ordinal) || n.Contains("airpods", StringComparison.Ordinal) || n.Contains("headphone", StringComparison.Ordinal)
            || n.Contains("wh-", StringComparison.Ordinal) || n.Contains("wf-", StringComparison.Ordinal))
            return PeripheralKinds.Headphones;
        if (n.Contains("headset", StringComparison.Ordinal)) return PeripheralKinds.Headset;
        if (n.Contains("speaker", StringComparison.Ordinal) || n.Contains("soundbar", StringComparison.Ordinal)) return PeripheralKinds.Speaker;
        if (n.Contains("watch", StringComparison.Ordinal)) return PeripheralKinds.Watch;
        if (n.Contains("phone", StringComparison.Ordinal)) return PeripheralKinds.Phone;
        return PeripheralKinds.Other;
    }

    /// <summary>−90 dBm or weaker = 0 %, −50 dBm or stronger = 100 %.</summary>
    internal static int SignalPct(int dbm) => Math.Clamp((dbm + 90) * 100 / 40, 0, 100);
}
