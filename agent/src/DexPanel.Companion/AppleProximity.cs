namespace DexPanel.Companion;

/// <summary>
/// AirPods (and Beats) don't report their battery to Windows. They broadcast it instead in Apple's
/// "proximity pairing" Bluetooth LE advertisement (manufacturer 0x004C, message type 0x07), which
/// anyone nearby can read without connecting: each bud and the case in steps of 10 %.
/// Layout after the company id: 07 len 01 model(2) status buds(L/R nibbles) flags|case …
/// A nibble of 15 means unknown (e.g. the bud isn't out of the case). Pure code, also tested.
/// </summary>
internal static class AppleProximity
{
    public const ushort CompanyId = 0x004C;

    public sealed record Reading(int? Bud1, int? Bud2, int? Case)
    {
        /// <summary>The headphones' level: the emptier bud (that's the one that will die first).</summary>
        public int? Buds => (Bud1, Bud2) switch
        {
            ({ } a, { } b) => Math.Min(a, b),
            ({ } a, null) => a,
            (null, { } b) => b,
            _ => null,
        };
    }

    /// <param name="data">Manufacturer data without the company id.</param>
    public static Reading? Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length < 9 || data[0] != 0x07 || data[1] < 0x07 || data[2] != 0x01) return null;
        var buds = data[6];
        var reading = new Reading(Nibble(buds >> 4), Nibble(buds & 0x0F), Nibble(data[7] & 0x0F));
        return reading.Bud1 is null && reading.Bud2 is null && reading.Case is null ? null : reading;
    }

    private static int? Nibble(int n) => n <= 10 ? n * 10 : null;
}
