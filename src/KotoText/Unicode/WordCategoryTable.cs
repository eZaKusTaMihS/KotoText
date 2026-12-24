namespace KotoText.Unicode;

/// <summary>
/// Two-stage nibble-packed Unicode 18.0 word-boundary category lookup table.
/// </summary>
internal static partial class WordCategoryTable {
    private const int MaxCodePoint = 0x10FFFF;

    /// <summary>
    /// Looks up the <see cref="WordCategory"/> for <paramref name="codepoint"/>;
    /// out-of-range values resolve to <see cref="WordCategory.Punctuation"/>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static WordCategory Lookup(int codepoint) {
        if ((uint)codepoint > MaxCodePoint)
            return WordCategory.Punctuation;
        int blockIndex = Stage1[codepoint >> BlockShift];
        var offset = codepoint & BlockMask;
        var packed = Stage2[(blockIndex << PackedBlockShift) | (offset >> 1)];
        return (WordCategory)((packed >> ((offset & 1) << 2)) & NibbleMask);
    }

    /// <summary>
    /// Returns whether <paramref name="codepoint"/> is horizontal whitespace
    /// (<c>'\t'</c> or Unicode <c>General_Category=Zs</c>).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsWhitespace(int codepoint) => Lookup(codepoint) is WordCategory.Whitespace;
}
