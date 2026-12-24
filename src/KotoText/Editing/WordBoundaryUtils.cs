using KotoText.Unicode;

namespace KotoText;

/// <summary>
/// Word boundary helpers for Ctrl+Arrow navigation, Ctrl+Backspace/Delete, and double-click selection.
/// </summary>
/// <remarks>
/// Stateless, thread-safe, and allocation-free. All boundaries stay on UAX #29 grapheme-cluster edges
/// and advance monotonically on malformed UTF-16 lone surrogates.
/// </remarks>
public static class WordBoundaryUtils {
    /// <summary>
    /// Finds the word boundary before <paramref name="index"/>, e.g. for Ctrl+Left or Ctrl+Backspace.
    /// </summary>
    /// <param name="text">UTF-16 text to inspect.</param>
    /// <param name="index">Starting UTF-16 offset; clamped to <c>[0, text.Length]</c>.</param>
    /// <returns>UTF-16 grapheme-cluster boundary before <paramref name="index"/>.</returns>
    public static int GetPrevWordStart(ReadOnlySpan<char> text, int index) {
        if (text.IsEmpty || index <= 0)
            return 0;
        if (index > text.Length)
            index = text.Length;
        var pos = GraphemeUtils.GetPrevClusterStart(text, index);
        var cat = ClassifyCluster(text, pos);
        if (cat is WordCategory.LineBreak)
            return pos;
        if (cat is WordCategory.Whitespace) {
            pos = SkipCategoryBackward(text, pos, WordCategory.Whitespace);
            if (pos <= 0)
                return 0;
            var prev = GraphemeUtils.GetPrevClusterStart(text, pos);
            var prevCat = ClassifyCluster(text, prev);
            if (prevCat is WordCategory.LineBreak)
                return pos;
            return SkipCategoryBackward(text, prev, prevCat);
        }

        return SkipCategoryBackward(text, pos, cat);
    }

    /// <summary>
    /// Finds the word boundary after <paramref name="index"/>, e.g. for Ctrl+Right or Ctrl+Delete.
    /// </summary>
    /// <param name="text">UTF-16 text to inspect.</param>
    /// <param name="index">Starting UTF-16 offset; clamped to <c>[0, text.Length]</c>.</param>
    /// <returns>UTF-16 grapheme-cluster boundary after <paramref name="index"/>.</returns>
    public static int GetNextWordEnd(ReadOnlySpan<char> text, int index) {
        if (text.IsEmpty || index >= text.Length)
            return text.Length;
        if (index < 0)
            index = 0;
        var pos = AlignToClusterStart(text, index);
        var cat = ClassifyCluster(text, pos);
        var next = pos + GraphemeUtils.GetNextClusterLength(text, pos);
        if (cat is WordCategory.LineBreak)
            return next;
        if (cat is WordCategory.Whitespace) {
            pos = SkipCategoryForward(text, next, WordCategory.Whitespace);
            if (pos >= text.Length)
                return text.Length;
            var nextCat = ClassifyCluster(text, pos);
            if (nextCat is WordCategory.LineBreak)
                return pos;
            return SkipCategoryForward(text, pos + GraphemeUtils.GetNextClusterLength(text, pos), nextCat);
        }

        return SkipCategoryForward(text, next, cat);
    }

    /// <summary>
    /// Returns the word range covering <paramref name="index"/>, e.g. on double-click.
    /// </summary>
    /// <remarks>
    /// When <paramref name="index"/> sits at the end of a non-empty line, selects the preceding word on that line;
    /// empty lines yield an empty range.
    /// </remarks>
    /// <param name="text">UTF-16 text to inspect.</param>
    /// <param name="index">Query UTF-16 offset; clamped to <c>[0, text.Length]</c>.</param>
    /// <returns>Inclusive-start, exclusive-end UTF-16 grapheme-cluster bounds <c>(Start, End)</c>.</returns>
    public static (int Start, int End) GetWordRangeAt(ReadOnlySpan<char> text, int index) {
        if (text.IsEmpty)
            return (0, 0);
        var anchor = index >= text.Length ? text.Length : AlignToClusterStart(text, Math.Max(0, index));
        if (anchor == text.Length || LookupClusterRaw(text, anchor) is WordCategory.LineBreak) {
            if (anchor == 0)
                return (0, 0);
            var prev = GraphemeUtils.GetPrevClusterStart(text, anchor);
            if (LookupClusterRaw(text, prev) is WordCategory.LineBreak)
                return (anchor, anchor);
            anchor = prev;
        }

        var cat = ClassifyCluster(text, anchor);
        var start = SkipCategoryBackward(text, anchor, cat);
        var end = SkipCategoryForward(text, anchor + GraphemeUtils.GetNextClusterLength(text, anchor), cat);
        return (start, end);
    }

    /// <summary>
    /// Returns the start of the grapheme cluster containing <paramref name="index"/>, clamping to <c>[0, text.Length]</c>.
    /// </summary>
    internal static int AlignToClusterStart(ReadOnlySpan<char> text, int index) {
        if (index <= 0 || index >= text.Length)
            return Math.Clamp(index, 0, text.Length);
        if (GraphemeUtils.IsGuaranteedBoundary(text, index))
            return index;
        var prev = GraphemeUtils.GetPrevClusterStart(text, index);
        var prevEnd = prev + GraphemeUtils.GetNextClusterLength(text, prev);
        return prevEnd > index ? prev : index;
    }

    /// <summary>
    /// Returns <paramref name="index"/> if it is a cluster boundary, or the end of the containing cluster.
    /// </summary>
    internal static int AlignToClusterEnd(ReadOnlySpan<char> text, int index) {
        if (index <= 0 || index >= text.Length)
            return Math.Clamp(index, 0, text.Length);
        if (GraphemeUtils.IsGuaranteedBoundary(text, index))
            return index;
        var prev = GraphemeUtils.GetPrevClusterStart(text, index);
        var prevEnd = prev + GraphemeUtils.GetNextClusterLength(text, prev);
        return prevEnd > index ? prevEnd : index;
    }

    /// <summary>
    /// Shared kana extenders (e.g. U+30FC) inherit the preceding Hiragana or Katakana script so prolonged-sound words stay intact.
    /// </summary>
    private static WordCategory ClassifyCluster(ReadOnlySpan<char> text, int index) {
        var cat = LookupClusterRaw(text, index);
        if (cat is not WordCategory.KanaExtend)
            return cat;
        var pos = index;
        while (pos > 0) {
            pos = GraphemeUtils.GetPrevClusterStart(text, pos);
            var prev = LookupClusterRaw(text, pos);
            if (prev is WordCategory.Hiragana or WordCategory.Katakana)
                return prev;
            if (prev is not WordCategory.KanaExtend)
                break;
        }

        return WordCategory.KanaExtend;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static WordCategory LookupClusterRaw(ReadOnlySpan<char> text, int index) =>
        WordCategoryTable.Lookup(Utf16Utils.DecodeCodepoint(text, index, out _));

    /// <summary>
    /// Uses exponentially growing windows scanned forward so context-dependent UAX #29 chains
    /// (Regional Indicator flags, GB9c Indic clusters) do not degrade to O(N^2).
    /// </summary>
    private static int SkipCategoryBackward(ReadOnlySpan<char> text, int pos, WordCategory cat) {
        var isKana = cat is WordCategory.Hiragana or WordCategory.Katakana;
        var confirmedStart = pos;
        var pendingBoundary = pos;
        var step = 4;
        while (pendingBoundary > 0) {
            var low = step >= pendingBoundary
                ? 0
                : GraphemeUtils.GetPrevClusterStart(text, pendingBoundary - step);
            var sawBarrier = false;
            var winRunStart = -1;
            var cur = low;
            while (cur < pendingBoundary) {
                var raw = LookupClusterRaw(text, cur);
                if (raw == cat) {
                    if (winRunStart < 0)
                        winRunStart = cur;
                } else if (!isKana || raw is not WordCategory.KanaExtend) {
                    sawBarrier = true;
                    winRunStart = -1;
                }

                cur += GraphemeUtils.GetNextClusterLength(text, cur);
            }

            if (sawBarrier)
                return winRunStart >= 0 ? winRunStart : confirmedStart;
            if (winRunStart >= 0)
                confirmedStart = winRunStart;
            pendingBoundary = low;
            step = step <= int.MaxValue >> 2 ? step << 2 : int.MaxValue;
        }

        return confirmedStart;
    }

    private static int SkipCategoryForward(ReadOnlySpan<char> text, int pos, WordCategory cat) {
        var isKana = cat is WordCategory.Hiragana or WordCategory.Katakana;
        while (pos < text.Length) {
            var raw = LookupClusterRaw(text, pos);
            if (raw != cat && !(isKana && raw is WordCategory.KanaExtend))
                break;
            pos += GraphemeUtils.GetNextClusterLength(text, pos);
        }

        return pos;
    }
}
