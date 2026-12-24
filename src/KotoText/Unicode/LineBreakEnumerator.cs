using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using static KotoText.Unicode.LineBreakClass;

namespace KotoText.Unicode;

/// <summary>
/// Unicode 18.0 UAX #14 line break enumerator (rules LB1–LB31) over a UTF-16 <see cref="ReadOnlySpan{T}"/>.
/// </summary>
/// <remarks>
/// Stack-only and allocation-free. Independent instances can run concurrently across threads, and malformed
/// UTF-16 lone surrogates advance monotonically.
/// </remarks>
public ref struct LineBreakEnumerator {
    private static readonly ulong Lb15APrefixMask = BuildMask((BK, ZW), GL, OP, (QU, QU_Pf));
    private static readonly ulong Lb15BFollowerMask = BuildMask((BK, ZW), WJ, GL, (CL, IS), (QU, QU_Pf));
    private static readonly ulong Lb20APrefixMask = BuildMask((BK, ZW), GL, CB);

    private readonly ReadOnlySpan<char> _text;
    private int _pos;
    private bool _done;

    private LineBreakClass _prevRaw;
    private Token _prev, _pprev, _prevNonSpace;
    private bool _lb15AOpen, _riOdd;
    private NumericState _numeric;

    /// <summary>
    /// Current break opportunity after a successful <see cref="MoveNext"/> call.
    /// </summary>
    public LineBreakOpportunity Current { get; private set; }

    /// <summary>
    /// Creates an enumerator over <paramref name="text"/>.
    /// </summary>
    /// <param name="text">UTF-16 text to scan; empty input yields no break opportunities.</param>
    public LineBreakEnumerator(ReadOnlySpan<char> text) {
        _text = text;
        _pos = 0;
        _done = text.IsEmpty;
        Current = default;

        _prevRaw = BK;
        _prev = _pprev = _prevNonSpace = Token.Sot;

        if (!_done) {
            var cp = Utf16Utils.DecodeCodepoint(_text, 0, out var len);
            _pos = len;
            var first = Token.FromCodepoint(cp);
            if (TryResolveBase(first, out var cur))
                AdvanceState(cur, first.Class);
        }
    }

    /// <summary>
    /// Creates an enumerator over <paramref name="text"/>.
    /// </summary>
    /// <param name="text">String to scan; <see langword="null"/> or empty input yields no break opportunities.</param>
    /// <returns>An enumerator positioned before the first break opportunity.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static LineBreakEnumerator New(string? text) => new(text.AsSpan());

    /// <summary>
    /// Enables <see langword="foreach"/> iteration over this enumerator.
    /// </summary>
    /// <returns>A copy of this enumerator in its current state.</returns>
    public readonly LineBreakEnumerator GetEnumerator() => this;

    /// <summary>
    /// Advances to the next break opportunity, ending with a mandatory break at <c>text.Length</c> (LB3) for non-empty input.
    /// </summary>
    /// <returns>Whether another break opportunity was written to <see cref="Current"/>.</returns>
    public bool MoveNext() {
        if (_done)
            return false;
        while (_pos < _text.Length) {
            var idx = _pos;
            var cp = Utf16Utils.DecodeCodepoint(_text, idx, out var len);
            var after = idx + len;
            _pos = after;
            var raw = Token.FromCodepoint(cp);
            if (!TryResolveBase(raw, out var cur)) {
                _prevRaw = raw.Class; // LB9: transparent attachment, no break
                continue;
            }

            var decision = EvaluateBreak(cur, after);
            AdvanceState(cur, raw.Class);
            if (decision is not Decision.NoBreak) {
                Current = new LineBreakOpportunity(
                    idx,
                    decision is Decision.Mandatory ? LineBreakKind.Mandatory : LineBreakKind.Allowed
                );
                return true;
            }
        }

        _done = true;
        Current = new LineBreakOpportunity(_text.Length, LineBreakKind.Mandatory);
        return true;
    }

    /// <summary>
    /// Spaces leave <see cref="_prevNonSpace"/> and <see cref="_lb15AOpen"/> intact so space-skipping rules
    /// (LB8, LB14–LB17) still see the preceding non-space base.
    /// </summary>
    private void AdvanceState(Token cur, LineBreakClass rawClass) {
        if (cur.Class is SP) {
            _riOdd = false;
            _numeric = NumericState.None;
        } else {
            _lb15AOpen = cur.Class is QU_Pi && IsLb15APrefix(_prev.Class);
            _riOdd = cur.Class == RI && !_riOdd;
            _numeric = cur.Class switch {
                NU => NumericState.AfterNu,
                SY or IS when _numeric == NumericState.AfterNu => NumericState.AfterNu,
                CL or CP when _numeric == NumericState.AfterNu => NumericState.AfterClose,
                _ => NumericState.None
            };
            _prevNonSpace = cur;
        }

        _pprev = _prev;
        _prev = cur;
        _prevRaw = rawClass;
    }

    /// <summary>
    /// Assumes LB9–LB10 combining marks have already been filtered or promoted by <see cref="TryResolveBase"/>.
    /// </summary>
    [SuppressMessage("ReSharper", "ConvertIfStatementToSwitchStatement")]
    [SuppressMessage("ReSharper", "CognitiveComplexity")]
    private readonly Decision EvaluateBreak(Token cur, int after) {
        LineBreakClass cls = cur.Class, prev = _prev.Class, prevNonSp = _prevNonSpace.Class;
        // LB4 - LB6
        if (_prevRaw is CR && cls is LF) // LB5a
            return Decision.NoBreak;
        if (_prevRaw <= NL) // LB4, LB5
            return Decision.Mandatory;
        if (cls <= NL) // LB6
            return Decision.NoBreak;
        // LB7 - LB8a (LB9 - LB10 already resolved by TryResolveBase)
        if (cls is SP or ZW) // LB7
            return Decision.NoBreak;
        if (prevNonSp is ZW) // LB8
            return Decision.Allowed;
        if (_prevRaw is ZWJ) // LB8a
            return Decision.NoBreak;
        // LB11 - LB12a
        if (cls is WJ || prev is WJ) // LB11
            return Decision.NoBreak;
        if (prev is GL) // LB12
            return Decision.NoBreak;
        if (cls is GL && prev is not (SP or HY or HH)) // LB12a
            return Decision.NoBreak;
        // LB13 - LB17
        if (cls is CL or CP or EX or SY) // LB13
            return Decision.NoBreak;
        if (prevNonSp is OP) // LB14
            return Decision.NoBreak;
        if (EvaluateLb15(cls, after) is var lb15 && lb15 is not Decision.None) // LB15a - LB15d
            return lb15;
        if (prevNonSp is CL or CP && cls is NS) // LB16
            return Decision.NoBreak;
        if (prevNonSp is B2 && cls is B2) // LB17
            return Decision.NoBreak;
        // LB18: Allow break after space
        if (prev is SP)
            return Decision.Allowed;
        // LB19 - LB19a
        if (MatchQuotation(cur, after))
            return Decision.NoBreak;
        // LB20 - LB24
        if (prev is CB || cls is CB) // LB20
            return Decision.Allowed;
        if (IsLb20APrefix(_pprev.Class) && _prev.IsHyphen && cls is AL or HL) // LB20a
            return Decision.NoBreak;
        if (cls is BA or HY or HH or NS || prev is BB) // LB21
            return Decision.NoBreak;
        if (_pprev.Class is HL && _prev.IsHyphen && cls is not HL) // LB21a
            return Decision.NoBreak;
        if (prev is SY && cls is HL) // LB21b
            return Decision.NoBreak;
        if (cls is IN) // LB22
            return Decision.NoBreak;
        if ((prev is AL or HL && cls is NU) || (prev is NU && cls is AL or HL)) // LB23
            return Decision.NoBreak;
        if ((prev is PR && cls is >= ID and <= EM) || (prev is >= ID and <= EM && cls is PO)) // LB23a
            return Decision.NoBreak;
        if ((prev is PR or PO && cls is AL or HL) || (prev is AL or HL && cls is PR or PO)) // LB24
            return Decision.NoBreak;
        // LB25 - LB28a
        if (MatchNumeric(cls, after)) // LB25
            return Decision.NoBreak;
        if (MatchHangul(cls)) // LB26 - LB27
            return Decision.NoBreak;
        if (prev is AL or HL && cls is AL or HL) // LB28
            return Decision.NoBreak;
        if (MatchAksara(cur, after)) // LB28a
            return Decision.NoBreak;
        // LB29 - LB31
        if (prev is IS && cls is AL or HL) // LB29
            return Decision.NoBreak;
        if ((prev is NU or AL or HL && cls is OP && !cur.IsEastAsian) ||
            (prev is CP && !_prev.IsEastAsian && cls is NU or AL or HL)) // LB30
            return Decision.NoBreak;
        if (prev is RI && cls is RI && _riOdd) // LB30a
            return Decision.NoBreak;
        if ((prev is EB || _prev.IsExtPictCn) && cls is EM) // LB30b
            return Decision.NoBreak;
        return Decision.Allowed; // LB31
    }

    private readonly Decision EvaluateLb15(LineBreakClass cls, int after) {
        // LB15a
        if (_lb15AOpen)
            return Decision.NoBreak;
        // LB15b
        if (cls is QU_Pf && (!PeekNextBase(after, out var next, out _) || IsLb15BFollower(next.Class)))
            return Decision.NoBreak;
        // LB15c (SP ÷ IS NU) & LB15d (× IS)
        if (cls is IS)
            return _prev.Class is SP && PeekNextBase(after, out var afterIs, out _) && afterIs.Class is NU
                ? Decision.Allowed
                : Decision.NoBreak;
        return Decision.None;
    }

    private readonly bool MatchQuotation(Token cur, int after) {
        LineBreakClass prev = _prev.Class, cls = cur.Class;
        // LB19: × [QU - Pi], [QU - Pf] ×
        if (cls is QU or QU_Pf || prev is QU or QU_Pi)
            return true;
        // LB19a: East Asian quotation context
        if (cur.IsQu) {
            if (!_prev.IsEastAsian)
                return true;
            if (!PeekNextBase(after, out var next, out _) || !next.IsEastAsian)
                return true;
        }

        return _prev.IsQu && (!cur.IsEastAsian || !_pprev.IsEastAsian);
    }

    private readonly bool MatchNumeric(LineBreakClass cls, int after) {
        if (_numeric is NumericState.AfterNu && cls is >= SY and <= PO)
            return true;
        if (_numeric is NumericState.AfterClose && cls is PR or PO)
            return true;

        var prev = _prev.Class;
        if (prev is PR or PO) {
            if (cls is NU)
                return true;
            if (cls is HY or OP && PeekNextBase(after, out var n1, out var afterN1)) {
                var nc = n1.Class;
                if (nc is NU)
                    return true;
                if (cls is OP && nc is IS && PeekNextBase(afterN1, out var n2, out _) && n2.Class is NU)
                    return true;
            }
        }

        return prev is HY or IS && cls is NU;
    }

    private readonly bool MatchHangul(LineBreakClass cls) {
        var prev = _prev.Class;
        // LB26
        if (prev is JL && cls is JL or JV or H2 or H3)
            return true;
        if (prev is JV or H2 && cls is JV or JT)
            return true;
        if (prev is JT or H3 && cls is JT)
            return true;
        // LB27
        return (prev is >= JL and <= H3 && cls is PO) || (prev is PR && cls is >= JL and <= H3);
    }

    private readonly bool MatchAksara(Token cur, int after) {
        LineBreakClass prev = _prev.Class, cls = cur.Class;
        if (prev is AP && cur.IsAksara)
            return true;
        if (_prev.IsAksara && cls is VI or VF)
            return true;
        if (_pprev.IsAksara && prev is VI && cur.IsAkOrCircle)
            return true;
        return _prev.IsAksara && cur.IsAksara && PeekNextBase(after, out var next, out _) && next.Class is VF;
    }

    /// <summary>
    /// Implements LB9–LB10: returns <see langword="false"/> when <c>CM</c>/<c>ZWJ</c> attaches transparently to
    /// <see cref="_prev"/>, or promotes unattached marks to <c>AL</c>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private readonly bool TryResolveBase(Token raw, out Token resolved) {
        if (raw.Class is CM or ZWJ) {
            if (CanAttachCm(_prev.Class)) {
                resolved = default;
                return false;
            }

            resolved = Token.Alpha;
            return true;
        }

        resolved = raw;
        return true;
    }

    /// <summary>
    /// Skips transparent <c>CM</c>/<c>ZWJ</c> marks (LB9) to inspect the next base token without mutating enumerator state.
    /// </summary>
    private readonly bool PeekNextBase(int startOffset, out Token token, out int afterOffset) {
        var ptr = startOffset;
        while (ptr < _text.Length) {
            var cp = Utf16Utils.DecodeCodepoint(_text, ptr, out var len);
            ptr += len;
            var t = Token.FromCodepoint(cp);
            if (t.Class is CM or ZWJ)
                continue;
            token = t;
            afterOffset = ptr;
            return true;
        }

        token = default;
        afterOffset = _text.Length;
        return false;
    }

    private static ulong BuildMask(params ReadOnlySpan<ClassRange> ranges) {
        var mask = 0UL;
        foreach (var (start, end) in ranges) {
            Debug.Assert(start <= end && end < 64);
            for (var i = start; i <= end; i++)
                mask |= 1UL << (int)i;
        }

        return mask;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool CanAttachCm(LineBreakClass cls) => cls > ZW;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool InMask(LineBreakClass cls, ulong mask) => (mask & (1UL << (int)cls)) != 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsLb15APrefix(LineBreakClass cls) => InMask(cls, Lb15APrefixMask);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsLb15BFollower(LineBreakClass cls) => InMask(cls, Lb15BFollowerMask);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsLb20APrefix(LineBreakClass cls) => InMask(cls, Lb20APrefixMask);

    private enum Decision : byte { None, NoBreak, Allowed, Mandatory }

    private enum NumericState : byte { None, AfterNu, AfterClose }

    private readonly struct ClassRange(LineBreakClass start, LineBreakClass end) {
        public readonly LineBreakClass Start = start, End = end;

        public void Deconstruct(out uint start, out uint end) {
            start = (uint)Start;
            end = (uint)End;
        }

        public static implicit operator ClassRange(LineBreakClass single) => new(single, single);
        public static implicit operator ClassRange((LineBreakClass Start, LineBreakClass End) range) =>
            new(range.Start, range.End);
    }

    [DebuggerDisplay("{Class} EA={IsEastAsian} U+{Codepoint:X4}")]
    private readonly struct Token(uint packed) {
        public static readonly Token Alpha = new((uint)AL);
        public static readonly Token Sot = new((uint)BK);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Token FromCodepoint(int codepoint) =>
            new(((uint)codepoint << 8) | LineBreakTable.LookupRaw(codepoint));

        public LineBreakClass Class => (LineBreakClass)(packed & LineBreakEntry.ClassMask);
        public bool IsEastAsian => (packed & LineBreakEntry.EastAsianBit) != 0;
        public bool IsExtPictCn => (packed & LineBreakEntry.ExtPictCnBit) != 0;
        public int Codepoint => (int)(packed >> 8);

        public bool IsQu => Class is >= QU and <= QU_Pf;
        public bool IsHyphen => Class is HY or HH;
        public bool IsAkOrCircle => Class is AK || Codepoint == 0x25CC;
        public bool IsAksara => IsAkOrCircle || Class is AS;
    }
}
