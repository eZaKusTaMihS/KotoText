using System.Buffers;

namespace KotoText.Unicode;

/// <summary>
/// Two-stage compressed UAX #14 line-breaking property table
/// with offline LB1 resolution and packed East Asian width flags.
/// </summary>
internal static partial class LineBreakTable {
    private const int MaxCodePoint = 0x10FFFF;

    /// <summary>
    /// Vectorized <see cref="SearchValues{T}"/> matching all Unicode UAX #14 mandatory line-break characters
    /// (<c>\n</c>, <c>\v</c>, <c>\f</c>, <c>\r</c>, <c>U+0085</c>, <c>U+2028</c>, <c>U+2029</c>).
    /// </summary>
    public static readonly SearchValues<char> MandatoryBreaks = SearchValues.Create("\n\v\f\r\u0085\u2028\u2029");

    /// <summary>
    /// Looks up the packed raw byte
    /// (<see cref="LineBreakEntry.ClassMask"/> | <see cref="LineBreakEntry.EastAsianBit"/> | <see cref="LineBreakEntry.ExtPictCnBit"/>)
    /// for <paramref name="codepoint"/>; out-of-range values resolve to <see cref="LineBreakClass.AL"/>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte LookupRaw(int codepoint) {
        if ((uint)codepoint > MaxCodePoint)
            return (byte)LineBreakClass.AL;
        int blockIndex = Stage1[codepoint >> BlockShift];
        return Stage2[(blockIndex << BlockShift) | (codepoint & BlockMask)];
    }

    /// <summary>
    /// Looks up the LB1-resolved <see cref="LineBreakClass"/> for <paramref name="codepoint"/>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static LineBreakClass LookupClass(int codepoint) => LineBreakEntry.GetClass(LookupRaw(codepoint));

    /// <summary>
    /// Returns whether <paramref name="codepoint"/> has East Asian Width F, W, or H (used by LB19a and LB30).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsEastAsian(int codepoint) => LineBreakEntry.IsEastAsian(LookupRaw(codepoint));

    /// <summary>
    /// Returns whether <paramref name="codepoint"/> is unassigned (<c>General_Category=Cn</c>) and <c>Extended_Pictographic</c> (used by LB30b).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsExtPictCn(int codepoint) => LineBreakEntry.IsExtPictCn(LookupRaw(codepoint));

    /// <summary>
    /// Returns whether <paramref name="codepoint"/> is a Unicode UAX #14 mandatory line break
    /// (<see cref="LineBreakClass.BK"/>, <see cref="LineBreakClass.CR"/>, <see cref="LineBreakClass.LF"/>, or <see cref="LineBreakClass.NL"/>).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsMandatoryBreak(int codepoint) =>
        (uint)(codepoint - '\n') <= '\r' - '\n'
        || codepoint == '\u0085'
        || (uint)(codepoint - '\u2028') <= 1;
}
