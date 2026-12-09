using System.Text.RegularExpressions;

namespace DexPanel.Monitoring.Inventory;

/// <summary>Reads memory channels from the slot names the BIOS gives the modules.</summary>
public static partial class MemoryLayout
{
    /// <summary>
    /// "single", "dual", "multi" or "unknown", from each module's slot ("DIMM_A1", "ChannelB-DIMM0",
    /// "Controller0-ChannelA-DIMM1", "A2") and bank label ("P0 CHANNEL A", "BANK 1").
    /// One module is always single channel; several in one channel are too.
    /// </summary>
    public static string Channels(IReadOnlyList<(string? Locator, string? Bank)> modules)
    {
        if (modules.Count == 0) return "unknown";
        if (modules.Count == 1) return "single";

        var channels = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (locator, bank) in modules)
        {
            if (Channel(locator, bank) is not { } c) return "unknown"; // can't tell for one: don't guess
            channels.Add(c);
        }
        return channels.Count switch
        {
            1 => "single",
            2 => "dual",
            _ => "multi",
        };
    }

    /// <summary>The channel letter (with the memory controller, on boards that have two), or null.</summary>
    internal static string? Channel(string? locator, string? bank)
    {
        var text = $"{locator} {bank}".ToUpperInvariant();
        var controller = ControllerRegex().Match(text) is { Success: true } cm ? cm.Groups[1].Value : "0";
        foreach (var regex in (Regex[])[NamedChannel(), DimmLetter(), BareSlot()])
        {
            var m = regex.Match(text);
            if (m.Success) return $"{controller}{m.Groups[1].Value}";
        }
        return null;
    }

    [GeneratedRegex(@"CONTROLLER\s*(\d)")]
    private static partial Regex ControllerRegex();

    [GeneratedRegex(@"CHANNEL\s*([A-H])\b")]
    private static partial Regex NamedChannel();

    [GeneratedRegex(@"DIMM[\s_-]*([A-H])\d")]
    private static partial Regex DimmLetter();

    [GeneratedRegex(@"(?:^|\s)([A-H])\d(?:\s|$)")]
    private static partial Regex BareSlot();
}
