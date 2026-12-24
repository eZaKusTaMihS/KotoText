namespace KotoText.Unicode;

/// <summary>
/// Bit layout helpers for packed <see cref="GraphemeBreakTable"/> entries:
/// bits 0..3 = <see cref="GraphemeBreakClass"/>, bits 4..5 = <see cref="IndicConjunctBreak"/>, bit 6 = <c>Extended_Pictographic</c>.
/// </summary>
internal static class GraphemeBreakEntry {
    public const byte ClassMask = 0x0F;
    public const int InCbShift = 4;
    public const byte InCbMask = 0x30;
    public const byte ExtPictBit = 0x40;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static GraphemeBreakClass GetClass(byte raw) => (GraphemeBreakClass)(raw & ClassMask);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IndicConjunctBreak GetIndicConjunctBreak(byte raw) => (IndicConjunctBreak)((raw & InCbMask) >> InCbShift);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsExtendedPictographic(byte raw) => (raw & ExtPictBit) != 0;
}
