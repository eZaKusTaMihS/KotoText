namespace KotoText.Unicode;

/// <summary>
/// Two-stage compressed UAX #29 extended grapheme cluster property table
/// with packed <see cref="IndicConjunctBreak"/> and <c>Extended_Pictographic</c> flags.
/// </summary>
internal static partial class GraphemeBreakTable {
    private const int MaxCodePoint = 0x10FFFF;

    /// <summary>
    /// Looks up the packed raw byte
    /// (<see cref="GraphemeBreakEntry.ClassMask"/> | <see cref="GraphemeBreakEntry.InCbMask"/> | <see cref="GraphemeBreakEntry.ExtPictBit"/>)
    /// for <paramref name="codepoint"/>; out-of-range values resolve to <see cref="GraphemeBreakClass.Other"/>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte LookupRaw(int codepoint) {
        if ((uint)codepoint > MaxCodePoint)
            return (byte)GraphemeBreakClass.Other;
        int blockIndex = Stage1[codepoint >> BlockShift];
        return Stage2[(blockIndex << BlockShift) | (codepoint & BlockMask)];
    }

    /// <summary>
    /// Looks up the <see cref="GraphemeBreakClass"/> for <paramref name="codepoint"/>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static GraphemeBreakClass LookupClass(int codepoint) =>
        GraphemeBreakEntry.GetClass(LookupRaw(codepoint));
}
