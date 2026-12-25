namespace KotoText.Unicode;

/// <summary>
/// Bit layout masks for packed <see cref="LineBreakTable"/> entries:
/// bits 0..5 = LB1-resolved <see cref="LineBreakClass"/>, bit 6 = East Asian Width (F/W/H), bit 7 = unassigned <c>Extended_Pictographic</c> (<c>Cn</c>).
/// </summary>
internal static class LineBreakEntry {
    public const byte ClassMask = 0x3F;
    public const byte EastAsianBit = 0x40;
    public const byte ExtPictCnBit = 0x80;
}
