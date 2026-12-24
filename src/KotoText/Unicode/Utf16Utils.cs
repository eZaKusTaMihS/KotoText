namespace KotoText.Unicode;

/// <summary>
/// UTF-16 scalar decoding helpers shared by UAX #14 and UAX #29 scanners.
/// </summary>
internal static class Utf16Utils {
    public const int MaxCodepoint = 0x10FFFF;
    public const int ReplacementCodepoint = 0xFFFD;

    /// <summary>
    /// Decodes one Unicode scalar value starting at <paramref name="offset"/> (which must be within <paramref name="text"/>).
    /// Malformed lone surrogates resolve to <see cref="ReplacementCodepoint"/> (<c>U+FFFD</c>) with <paramref name="charLen"/> = <c>1</c>
    /// so callers always make monotonic progress.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int DecodeCodepoint(ReadOnlySpan<char> text, int offset, out int charLen) {
        var c0 = text[offset];
        charLen = 1;
        if (!char.IsSurrogate(c0))
            return c0;

        if (++offset < text.Length && text[offset] is var c1 && char.IsSurrogatePair(c0, c1)) {
            charLen = 2;
            return char.ConvertToUtf32(c0, c1);
        }

        return ReplacementCodepoint;
    }
}
