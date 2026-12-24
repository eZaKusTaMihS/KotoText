using System.Diagnostics;
using static KotoText.Unicode.GraphemeBreakClass;

namespace KotoText.Unicode;

/// <summary>
/// Unicode 18.0 UAX #29 extended grapheme cluster boundary utilities.
/// </summary>
/// <remarks>
/// Stateless, thread-safe, and allocation-free. Advances monotonically on malformed UTF-16 lone surrogates.
/// </remarks>
public static class GraphemeUtils {
    /// <summary>
    /// Returns the UTF-16 length of the extended grapheme cluster starting at <paramref name="index"/>.
    /// </summary>
    /// <param name="text">UTF-16 text to inspect.</param>
    /// <param name="index">Zero-based UTF-16 offset where the cluster starts.</param>
    /// <returns>
    /// Cluster length in UTF-16 code units (at least <c>1</c>, including for lone surrogates),
    /// or <c>0</c> if <paramref name="index"/> is outside <c>[0, text.Length)</c>.
    /// </returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int GetNextClusterLength(ReadOnlySpan<char> text, int index) {
        if ((uint)index >= (uint)text.Length)
            return 0;

        // Fast paths for common printable ASCII and line-break characters.
        var c0 = text[index];
        if (IsPrintableAscii(c0)) {
            if (index + 1 >= text.Length || IsPrintableAscii(text[index + 1]))
                return 1;
        } else if (c0 == '\n') {
            return 1;
        } else if (c0 == '\r') {
            return index + 1 < text.Length && text[index + 1] == '\n' ? 2 : 1;
        }

        // GB1: sot ÷ Any — consume the first code point and initialize per-call stack state.
        var firstCp = Utf16Utils.DecodeCodepoint(text, index, out var firstLen);
        var pos = index + firstLen;
        if (pos >= text.Length)
            return firstLen;

        var state = new ScanState(Token.FromCodepoint(firstCp));
        while (pos < text.Length) {
            var next = Utf16Utils.DecodeCodepoint(text, pos, out var nextLen);
            var cur = Token.FromCodepoint(next);
            if (state.ShouldBreak(cur))
                return pos - index;
            state.Advance(cur);
            pos += nextLen;
        }

        // GB2: Any ÷ eot
        return text.Length - index;
    }

    /// <summary>
    /// Returns the UTF-16 start offset of the extended grapheme cluster before <paramref name="index"/>.
    /// </summary>
    /// <param name="text">UTF-16 text to inspect.</param>
    /// <param name="index">UTF-16 offset to step backward from; clamped to <c>[0, text.Length]</c>.</param>
    /// <returns>Start offset of the preceding cluster, or <c>0</c> when <paramref name="text"/> is empty or <paramref name="index"/> &lt;= <c>0</c>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int GetPrevClusterStart(ReadOnlySpan<char> text, int index) {
        if (text.IsEmpty || index <= 0)
            return 0;
        if (index > text.Length)
            index = text.Length;
        if (index == 1)
            return 0;
        if (IsPrintableAscii(text[index - 1]) && IsPrintableAscii(text[index - 2]))
            return index - 1;

        return FindPrevClusterStartSlow(text, index);
    }

    /// <summary>
    /// Returns whether <paramref name="index"/> is a UAX #29 cluster boundary that needs no backward rescan.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool IsGuaranteedBoundary(ReadOnlySpan<char> text, int index) {
        if (index <= 0 || index >= text.Length)
            return true;
        if (IsPrintableAscii(text[index - 1]) && IsPrintableAscii(text[index]))
            return true;
        return IsGuaranteedBoundarySlow(text, index);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Token DecodePrevToken(ReadOnlySpan<char> text, ref int pos) {
        pos--;
        if (pos > 0 && char.IsLowSurrogate(text[pos]) && char.IsHighSurrogate(text[pos - 1]))
            pos--;
        return Token.FromCodepoint(Utf16Utils.DecodeCodepoint(text, pos, out _));
    }

    /// <summary>
    /// Walks backward to a break that cannot be altered by earlier context, then scans forward from there so
    /// stateful rules (GB9c, GB11, GB12/13) match forward segmentation without rescanning from index <c>0</c>.
    /// </summary>
    private static int FindPrevClusterStartSlow(ReadOnlySpan<char> text, int index) {
        // Align to the start of the code point covering index - 1 so mid-surrogate-pair queries inspect the full scalar.
        var curStart = index;
        var cur = DecodePrevToken(text, ref curStart);
        if (curStart == 0)
            return 0;

        var scanStart = curStart;
        var anchor = 0;
        while (scanStart > 0) {
            var prevStart = scanStart;
            var prev = DecodePrevToken(text, ref prevStart);
            if (IsGuaranteedBreak(text, prevStart, prev, cur)) {
                if (scanStart == curStart)
                    return curStart;
                anchor = scanStart;
                break;
            }

            cur = prev;
            scanStart = prevStart;
        }

        var pos = anchor;
        var prevCluster = pos;
        while (pos < index) {
            prevCluster = pos;
            pos += GetNextClusterLength(text, pos);
        }

        return prevCluster;
    }

    private static bool HasPrecedingExtPict(ReadOnlySpan<char> text, int zwjStart) {
        var pos = zwjStart;
        while (pos > 0) {
            var tok = DecodePrevToken(text, ref pos);
            if (tok.IsExtPict)
                return true;
            if (tok.Class != Extend)
                return false;
        }

        return false;
    }

    private static bool HasPrecedingInCbLinker(ReadOnlySpan<char> text, int extendStart) {
        var pos = extendStart;
        while (pos > 0) {
            var tok = DecodePrevToken(text, ref pos);
            if (tok.InCb == IndicConjunctBreak.Linker)
                return true;
            if (tok.InCb != IndicConjunctBreak.Extend)
                return false;
        }

        return false;
    }

    private static bool IsGuaranteedBoundarySlow(ReadOnlySpan<char> text, int index) {
        if (char.IsLowSurrogate(text[index]) && char.IsHighSurrogate(text[index - 1]))
            return false;
        var prevStart = index;
        var prev = DecodePrevToken(text, ref prevStart);
        var cur = Token.FromCodepoint(Utf16Utils.DecodeCodepoint(text, index, out _));
        return IsGuaranteedBreak(text, prevStart, prev, cur);
    }

    /// <summary>
    /// Conservative break test: returns <see langword="true"/> only when no earlier context can suppress a break
    /// between <paramref name="prev"/> and <paramref name="cur"/>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsGuaranteedBreak(ReadOnlySpan<char> text, int prevStart, Token prev, Token cur) {
        var prevCls = prev.Class;
        var curCls = cur.Class;
        // GB3: CR × LF
        if (prevCls == CR && curCls == LF)
            return false;
        // GB4 / GB5: (Control | CR | LF) ÷  and  ÷ (Control | CR | LF)
        if (prevCls is >= CR and <= Control || curCls is >= CR and <= Control)
            return true;
        // GB6: L × (L | V | LV | LVT)
        if (prevCls == L && curCls is >= L and <= LVT)
            return false;
        // GB7: (LV | V) × (V | T)
        if (prevCls is LV or V && curCls is V or T)
            return false;
        // GB8: (LVT | T) × T
        if (prevCls is LVT or T && curCls == T)
            return false;
        // GB9 / GB9a: × (Extend | ZWJ | SpacingMark)
        if (curCls is >= Extend and <= SpacingMark)
            return false;
        // GB9b: Prepend ×
        if (prevCls == Prepend)
            return false;
        // GB9c (Unicode 18.0): \p{InCB=Linker} \p{InCB=Extend}* × \p{InCB=Consonant}
        if (cur.InCb == IndicConjunctBreak.Consonant
            && (prev.InCb == IndicConjunctBreak.Linker
                || (prev.InCb == IndicConjunctBreak.Extend && HasPrecedingInCbLinker(text, prevStart))))
            return false;
        // GB11: \p{Extended_Pictographic} Extend* ZWJ × \p{Extended_Pictographic}
        if (prevCls == ZWJ && cur.IsExtPict && HasPrecedingExtPict(text, prevStart))
            return false;
        // GB12 / GB13: RI × RI (parity depends on preceding RIs)
        if (prevCls == RI && curCls == RI)
            return false;
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsPrintableAscii(char c) => c is >= ' ' and <= '~';

    private enum ExtPictState : byte { None, SeenExtPict, SeenZwj }

    private ref struct ScanState {
        private GraphemeBreakClass _prevClass;
        private ExtPictState _extPictState;
        private bool _afterInCbLinker, _riOdd;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ScanState(Token first) {
            _prevClass = first.Class;
            _riOdd = _prevClass is RI;
            _extPictState = first.IsExtPict ? ExtPictState.SeenExtPict : ExtPictState.None;
            _afterInCbLinker = first.InCb is IndicConjunctBreak.Linker;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public readonly bool ShouldBreak(Token cur) {
            var cls = cur.Class;
            // GB3: CR × LF
            if (_prevClass == CR && cls == LF)
                return false;

            // GB4 / GB5: (Control | CR | LF) ÷  and  ÷ (Control | CR | LF)
            if (_prevClass is >= CR and <= Control || cls is >= CR and <= Control)
                return true;

            // GB6: L × (L | V | LV | LVT)
            if (_prevClass == L && cls is >= L and <= LVT)
                return false;

            // GB7: (LV | V) × (V | T)
            if (_prevClass is LV or V && cls is V or T)
                return false;

            // GB8: (LVT | T) × T
            if (_prevClass is LVT or T && cls == T)
                return false;

            // GB9 / GB9a: × (Extend | ZWJ | SpacingMark)
            if (cls is >= Extend and <= SpacingMark)
                return false;

            // GB9b: Prepend ×
            if (_prevClass == Prepend)
                return false;

            // GB9c (Unicode 18.0): \p{InCB=Linker} \p{InCB=Extend}* × \p{InCB=Consonant}
            if (_afterInCbLinker && cur.InCb == IndicConjunctBreak.Consonant)
                return false;

            // GB11: \p{Extended_Pictographic} Extend* ZWJ × \p{Extended_Pictographic}
            if (_extPictState == ExtPictState.SeenZwj && cur.IsExtPict)
                return false;

            // GB12 / GB13: sot (RI RI)* RI × RI  /  [^RI] (RI RI)* RI × RI
            if (cls == RI && _riOdd)
                return false;

            // GB999: Any ÷ Any
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Advance(Token cur) {
            _prevClass = cur.Class;
            // GB12 / GB13: reset parity on any non-RI (including Extend) so RI Extend ÷ RI breaks.
            _riOdd = cur.Class is RI && !_riOdd;

            // GB11: Extended_Pictographic is disjoint from Extend/ZWJ in Unicode 18.0.
            if (cur.IsExtPict) {
                _extPictState = ExtPictState.SeenExtPict;
            } else {
                _extPictState = cur.Class switch {
                    Extend => _extPictState is ExtPictState.SeenExtPict ? ExtPictState.SeenExtPict : ExtPictState.None,
                    ZWJ => _extPictState is ExtPictState.SeenExtPict ? ExtPictState.SeenZwj : ExtPictState.None,
                    _ => ExtPictState.None,
                };
            }

            // GB9c: U+200D (ZWJ) has InCB=Extend while U+200C (ZWNJ) has InCB=None.
            if (cur.InCb is IndicConjunctBreak.Linker) {
                _afterInCbLinker = true;
            } else if (cur.InCb is not IndicConjunctBreak.Extend) {
                _afterInCbLinker = false;
            }
        }
    }

    [DebuggerDisplay("{Class} InCb={InCb} IsExtPict={IsExtPict}")]
    private readonly struct Token(byte raw) {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Token FromCodepoint(int codepoint) => new(GraphemeBreakTable.LookupRaw(codepoint));

        public GraphemeBreakClass Class => GraphemeBreakEntry.GetClass(raw);
        public IndicConjunctBreak InCb => GraphemeBreakEntry.GetIndicConjunctBreak(raw);
        public bool IsExtPict => GraphemeBreakEntry.IsExtendedPictographic(raw);
    }
}
