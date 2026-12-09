namespace DexPanel.Companion;

/// <summary>
/// Parses key combinations like "Ctrl+Shift+M", "Win+Shift+S", "Alt+F4", "F13", "MediaPlayPause"
/// into Windows virtual-key codes (modifiers first). Pure logic, unit-tested on any OS.
/// </summary>
internal static class KeyChord
{
    public readonly record struct Key(ushort Vk, bool Extended);

    private static readonly Dictionary<string, Key> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ctrl"] = new(0x11, false), ["control"] = new(0x11, false),
        ["shift"] = new(0x10, false),
        ["alt"] = new(0x12, false),
        ["win"] = new(0x5B, true), ["windows"] = new(0x5B, true),
        ["space"] = new(0x20, false), ["enter"] = new(0x0D, false), ["esc"] = new(0x1B, false), ["escape"] = new(0x1B, false),
        ["tab"] = new(0x09, false), ["backspace"] = new(0x08, false),
        ["delete"] = new(0x2E, true), ["del"] = new(0x2E, true), ["insert"] = new(0x2D, true),
        ["home"] = new(0x24, true), ["end"] = new(0x23, true), ["pageup"] = new(0x21, true), ["pagedown"] = new(0x22, true),
        ["up"] = new(0x26, true), ["down"] = new(0x28, true), ["left"] = new(0x25, true), ["right"] = new(0x27, true),
        ["printscreen"] = new(0x2C, true),
        ["volumeup"] = new(0xAF, true), ["volumedown"] = new(0xAE, true), ["volumemute"] = new(0xAD, true),
        ["medianext"] = new(0xB0, true), ["mediaprevious"] = new(0xB1, true), ["mediastop"] = new(0xB2, true), ["mediaplaypause"] = new(0xB3, true),
    };

    private static readonly HashSet<ushort> Modifiers = [0x11, 0x10, 0x12, 0x5B];

    /// <summary>Keys in press order (modifiers first, at most one non-modifier), or null if invalid.</summary>
    public static IReadOnlyList<Key>? Parse(string? chord)
    {
        if (string.IsNullOrWhiteSpace(chord) || chord.Length > 64) return null;
        var parts = chord.Split('+', StringSplitOptions.TrimEntries);
        var mods = new List<Key>();
        Key? main = null;
        foreach (var part in parts)
        {
            if (Resolve(part) is not { } key) return null;
            if (Modifiers.Contains(key.Vk))
            {
                if (mods.Any(m => m.Vk == key.Vk)) return null;
                mods.Add(key);
            }
            else
            {
                if (main is not null) return null; // one main key per chord
                main = key;
            }
        }
        if (main is null && mods.Count == 0) return null;
        if (main is { } m2) mods.Add(m2);
        return mods;
    }

    private static Key? Resolve(string name)
    {
        if (name.Length == 0) return null;
        if (Named.TryGetValue(name, out var k)) return k;
        if (name.Length == 1)
        {
            var c = char.ToUpperInvariant(name[0]);
            if (c is >= 'A' and <= 'Z' or >= '0' and <= '9') return new Key(c, false);
        }
        if (name.Length is 2 or 3 && (name[0] is 'F' or 'f') && int.TryParse(name.AsSpan(1), out var f) && f is >= 1 and <= 24)
            return new Key((ushort)(0x6F + f), false);
        return null;
    }
}
