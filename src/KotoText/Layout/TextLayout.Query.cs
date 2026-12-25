using KotoText.Unicode;
using KotoText.Utils;

namespace KotoText;

public sealed partial class TextLayout {
    /// <summary>
    /// Finds the nearest grapheme-cluster boundary and run metadata at <c>(x, y)</c> in layout coordinates.
    /// </summary>
    /// <remarks>
    /// Vertical coordinates outside the text block clamp to the first or last line, positions in inter-line gaps snap
    /// to the nearer line with <see cref="HitTestResult.IsInsideText"/> set to <see langword="false"/>, and horizontal
    /// positions snap to the nearest cluster midpoint. <see cref="HitTestResult.IsInsideText"/> is
    /// <see langword="true"/> when <paramref name="y"/> lies in <c>[Top, Top + Height)</c> and <paramref name="x"/>
    /// lies in <c>[X, X + Width]</c> of a non-empty line; otherwise <see cref="HitTestResult.UserTag"/> is <c>0</c>.
    /// When runs on a line overlap horizontally, the later run in <see cref="Runs"/> order supplies
    /// <see cref="HitTestResult.UserTag"/>.
    /// </remarks>
    /// <param name="x">Horizontal coordinate relative to the layout origin.</param>
    /// <param name="y">Vertical coordinate relative to the layout origin.</param>
    /// <returns>Hit-test result with logical cluster boundary, affinity, line index, user tag, and containment flag.</returns>
    public HitTestResult HitTest(float x, float y) {
        if (_lines.IsEmpty)
            return new HitTestResult(0, -1, 0, CaretAffinity.Downstream, false);
        var hasNaN = SanitizeNaN(ref x) | SanitizeNaN(ref y);
        var lineIdx = FindLineByY(y, out var verticallyInside);
        ref readonly var line = ref _lines[lineIdx];
        var inside = !hasNaN && verticallyInside && line.Width > 0f && x >= line.X && x <= line.X + line.Width;
        var userTag = inside ? FindRunUserTag(in line, x) : 0;
        var (charIndex, affinity) = HitTestLine(lineIdx, x);
        return new HitTestResult(charIndex, lineIdx, userTag, affinity, inside);

        static bool SanitizeNaN(ref float val) {
            if (float.IsNaN(val)) {
                val = 0f;
                return true;
            }

            return false;
        }
    }

    /// <summary>
    /// Returns the caret rectangle for logical UTF-16 index <paramref name="charIndex"/>.
    /// </summary>
    /// <remarks>
    /// Out-of-range indices clamp to <c>[0, LogicalText.Length]</c>, and indices inside a multi-code-unit cluster snap
    /// to a cluster boundary. On an empty layout, returns the anchor computed during the last <c>Build</c> (height
    /// <c>0</c> if built from an empty <see cref="TextLayoutBuilder"/> without <c>emptyStyle</c>).
    /// </remarks>
    /// <param name="charIndex">Zero-based logical UTF-16 offset.</param>
    /// <param name="affinity">Which line the caret is drawn on when <paramref name="charIndex"/> sits at a soft wrap.</param>
    /// <param name="caretWidth">Desired caret width; negative values clamp to <c>0</c>, non-finite values default to <c>1</c>.</param>
    /// <returns>Caret rectangle in layout coordinates.</returns>
    public TextRect GetCaretRect(
        int charIndex,
        CaretAffinity affinity = CaretAffinity.Downstream,
        float caretWidth = 1f
    ) {
        var width = float.IsFinite(caretWidth) ? MathF.Max(0f, caretWidth) : 1f;
        if (_lines.IsEmpty)
            return _emptyCaretAnchor with { Width = width };
        charIndex = Math.Clamp(charIndex, 0, _logicalTextLength);
        var lineIdx = FindLineByCharIndex(charIndex);
        if (lineIdx > 0
            && affinity == CaretAffinity.Upstream
            && charIndex == _lines[lineIdx].TextStart
            && IsSoftWrapBoundary(lineIdx - 1)
        ) {
            ref readonly var prevLine = ref _lines[lineIdx - 1];
            var endX = GetLineEndX(in prevLine);
            return new TextRect(endX, prevLine.Top, width, prevLine.Height);
        }

        ref readonly var line = ref _lines[lineIdx];
        var caretX = ResolveCaretXOnLine(in line, charIndex, affinity);
        return new TextRect(caretX, line.Top, width, line.Height);
    }

    /// <summary>
    /// Writes selection highlight rectangles for the logical UTF-16 range between <paramref name="start"/> and
    /// <paramref name="end"/> into <paramref name="destination"/>.
    /// </summary>
    /// <remarks>
    /// Reversed bounds (<paramref name="start"/> &gt; <paramref name="end"/>) are swapped and out-of-range values clamp
    /// to <c>[0, LogicalText.Length]</c>. Emits at most one rectangle per visual line; lines whose trailing line break
    /// is selected get a proportional newline indicator width.
    /// </remarks>
    /// <param name="start">One UTF-16 endpoint of the selection.</param>
    /// <param name="end">The other UTF-16 endpoint of the selection.</param>
    /// <param name="destination">Output buffer; length equal to <see cref="Lines"/> is always enough.</param>
    /// <returns>Number of rectangles written to <paramref name="destination"/>.</returns>
    public int GetSelectionRects(int start, int end, Span<TextRect> destination) {
        if (start > end)
            (start, end) = (end, start);
        start = Math.Clamp(start, 0, _logicalTextLength);
        end = Math.Clamp(end, 0, _logicalTextLength);
        if (start == end || _lines.IsEmpty || destination.IsEmpty)
            return 0;
        ref readonly var lastLine = ref _lines.Last;
        if (start >= lastLine.TextStart + lastLine.TextLength)
            return 0;
        var lineIdx = FindLineByCharIndex(start);
        var written = 0;
        foreach (ref readonly var line in _lines[lineIdx..]) {
            if (written >= destination.Length || line.TextStart >= end)
                break;
            var lineEnd = line.TextStart + line.TextLength;
            var selStart = Math.Max(start, line.TextStart);
            var selEnd = Math.Min(end, lineEnd);
            if (selEnd > selStart) {
                var leftX = ResolveSelectionBoundaryX(in line, selStart, snapMidClusterToEnd: false);
                var rightX = ResolveSelectionEndX(in line, selEnd, lineEnd);
                destination[written++] = new TextRect(leftX, line.Top, MathF.Max(0f, rightX - leftX), line.Height);
            }
        }

        return written;
    }

    /// <summary>
    /// Returns the last line with <see cref="TextLine.TextStart"/> &lt;= <paramref name="charIndex"/>; requires non-empty <see cref="Lines"/>.
    /// </summary>
    internal int FindLineByCharIndex(int charIndex) =>
        _lines.AsReadOnlySpan().FindLastAtMost(charIndex, default(LineTextStartKey));

    /// <summary>
    /// Resolves the nearest cluster boundary and affinity on visual line <paramref name="lineIndex"/> at <paramref name="x"/>;
    /// requires <paramref name="lineIndex"/> to be a valid index into <see cref="Lines"/>.
    /// </summary>
    internal (int CharIndex, CaretAffinity Affinity) HitTestLine(int lineIndex, float x) {
        ref readonly var line = ref _lines[lineIndex];
        var editableCount = GetEditableClusterCount(in line);
        if (editableCount == 0)
            return (line.TextStart, CaretAffinity.Downstream);
        var clusters = _clusters.Slice(line.ClusterStart, editableCount);
        return ResolveHitCluster(clusters, lineIndex, x);
    }

    private int FindLineByY(float y, out bool verticallyInside) {
        var lines = _lines.AsReadOnlySpan();
        if (y < lines[0].Top) {
            verticallyInside = false;
            return 0;
        }

        var lastIdx = lines.Length - 1;
        var blockBottom = MathF.Max(lines[0].Top + Bounds.Height, lines[lastIdx].Top + lines[lastIdx].Height);
        if (y >= blockBottom) {
            verticallyInside = false;
            return lastIdx;
        }

        var idx = lines.FindLastAtMost(y, default(LineTopKey));
        var bottom = lines[idx].Top + lines[idx].Height;
        if (y < bottom) {
            verticallyInside = true;
            return idx;
        }

        if (idx < lastIdx) {
            verticallyInside = false;
            return y >= (bottom + lines[idx + 1].Top) * 0.5f ? idx + 1 : idx;
        }

        // Under negative LineSpacing with mixed line heights, an earlier taller line can extend below the last line.
        for (var i = lastIdx - 1; i >= 0; i--) {
            if (y < lines[i].Top + lines[i].Height) {
                verticallyInside = true;
                return i;
            }
        }

        verticallyInside = false;
        return lastIdx;
    }

    private int FindRunUserTag(in TextLine line, float x) {
        if (line.RunCount <= 0)
            return 0;
        var runs = _runs.Slice(line.RunStart, line.RunCount);
        if (_hasNonMonotonicRuns) {
            for (var i = runs.Length - 1; i >= 0; i--) {
                ref readonly var cand = ref runs[i];
                if (x >= cand.X && x <= cand.X + cand.Width)
                    return cand.UserTag;
            }

            return 0;
        }

        if (x < runs[0].X)
            return 0;
        var idx = runs.FindLastAtMost(x, default(RunXKey));
        ref readonly var run = ref runs[idx];
        if (x <= run.X + run.Width)
            return run.UserTag;
        for (var i = idx - 1; i >= 0; i--) {
            ref readonly var prev = ref runs[i];
            if (x <= prev.X + prev.Width)
                return prev.UserTag;
        }

        return 0;
    }

    /// <summary>
    /// Excludes a trailing mandatory break so clicks past a line end stop before the break instead of jumping to the next line.
    /// </summary>
    private int GetEditableClusterCount(in TextLine line) =>
        HasTrailingMandatoryBreak(in line) ? line.ClusterCount - 1 : line.ClusterCount;

    private float GetLineEndX(in TextLine line) {
        var editableCount = GetEditableClusterCount(in line);
        if (editableCount == 0)
            return line.X;
        ref readonly var last = ref _clusters[line.ClusterStart + editableCount - 1];
        return last.X + last.Width;
    }

    private bool HasTrailingMandatoryBreak(in TextLine line) {
        if (line.ClusterCount <= 0)
            return false;
        ref readonly var last = ref _clusters[line.ClusterStart + line.ClusterCount - 1];
        return LineBreakTable.IsMandatoryBreak(_textBuffer[last.CharIndex]);
    }

    private bool IsSoftWrapBoundary(int prevLineIndex) {
        if (prevLineIndex < 0 || prevLineIndex + 1 >= _lines.Count)
            return false;
        ref readonly TextLine prev = ref _lines[prevLineIndex], next = ref _lines[prevLineIndex + 1];
        return prev.TextStart + prev.TextLength == next.TextStart
               && !HasTrailingMandatoryBreak(in prev);
    }

    private bool IsSoftWrapEnd(int lineIndex, int charIndex) =>
        lineIndex + 1 < _lines.Count
        && _lines[lineIndex + 1].TextStart == charIndex
        && !HasTrailingMandatoryBreak(in _lines[lineIndex]);

    private float ResolveCaretXOnLine(in TextLine line, int charIndex, CaretAffinity affinity) {
        if (line.ClusterCount == 0)
            return charIndex > line.TextStart ? line.X + line.Width : line.X;
        var clusters = _clusters.Slice(line.ClusterStart, line.ClusterCount);
        ref readonly var last = ref clusters[^1];
        var lastEnd = last.CharIndex + last.CharLength;
        if (charIndex > lastEnd)
            return MathF.Max(line.X + line.Width, last.X + last.Width);
        if (charIndex == lastEnd)
            return last.X + last.Width;
        return ResolveClusterEdgeX(clusters, charIndex, snapMidClusterToEnd: affinity is CaretAffinity.Upstream);
    }

    private (int CharIndex, CaretAffinity Affinity) ResolveHitCluster(
        ReadOnlySpan<ClusterMetrics> clusters, int lineIdx, float x
    ) {
        ref readonly var first = ref clusters[0];
        if (x <= first.X)
            return (first.CharIndex, CaretAffinity.Downstream);
        CaretAffinity affinity;
        ref readonly var last = ref clusters[^1];
        if (x >= last.X + last.Width) {
            var endIdx = last.CharIndex + last.CharLength;
            affinity = IsSoftWrapEnd(lineIdx, endIdx) ? CaretAffinity.Upstream : CaretAffinity.Downstream;
            return (endIdx, affinity);
        }
        var idx = clusters.FindLastAtMost(x, default(ClusterXKey));
        ref readonly var hit = ref clusters[idx];
        if (x < hit.X + hit.Width * 0.5f)
            return (hit.CharIndex, CaretAffinity.Downstream);
        var nextChar = hit.CharIndex + hit.CharLength;
        affinity = idx == clusters.Length - 1 && IsSoftWrapEnd(lineIdx, nextChar)
            ? CaretAffinity.Upstream
            : CaretAffinity.Downstream;
        return (nextChar, affinity);
    }

    private float ResolveSelectionBoundaryX(in TextLine line, int charIndex, bool snapMidClusterToEnd) {
        if (line.ClusterCount == 0)
            return line.X;
        var clusters = _clusters.Slice(line.ClusterStart, line.ClusterCount);
        ref readonly var last = ref clusters[^1];
        if (charIndex >= last.CharIndex + last.CharLength)
            return last.X + last.Width;
        return ResolveClusterEdgeX(clusters, charIndex, snapMidClusterToEnd);
    }

    private float ResolveSelectionEndX(in TextLine line, int selEnd, int lineEnd) {
        var hasHardBreak = HasTrailingMandatoryBreak(in line);
        if (hasHardBreak && selEnd > _clusters[line.ClusterStart + line.ClusterCount - 1].CharIndex)
            return GetLineEndX(in line) + line.Height * NewlineSelectionWidthRatio;
        if (selEnd == lineEnd)
            return GetLineEndX(in line);

        return ResolveSelectionBoundaryX(in line, selEnd, snapMidClusterToEnd: true);
    }

    /// <summary>
    /// Snaps mid-cluster indices to a boundary so carets and selections never split a grapheme cluster.
    /// </summary>
    private static float ResolveClusterEdgeX(
        ReadOnlySpan<ClusterMetrics> clusters,
        int charIndex,
        bool snapMidClusterToEnd
    ) {
        if (charIndex <= clusters[0].CharIndex)
            return clusters[0].X;
        var idx = clusters.FindLastAtMost(charIndex, default(ClusterCharIndexKey));
        ref readonly var cluster = ref clusters[idx];
        if (charIndex == cluster.CharIndex)
            return cluster.X;
        if (charIndex >= cluster.CharIndex + cluster.CharLength)
            return cluster.X + cluster.Width;
        return cluster.X + (snapMidClusterToEnd ? cluster.Width : 0);
    }

    private readonly struct ClusterCharIndexKey : IKeySelector<ClusterMetrics, int> {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int GetKey(in ClusterMetrics item) => item.CharIndex;
    }

    private readonly struct ClusterXKey : IKeySelector<ClusterMetrics, float> {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float GetKey(in ClusterMetrics item) => item.X;
    }

    private readonly struct LineTextStartKey : IKeySelector<TextLine, int> {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int GetKey(in TextLine item) => item.TextStart;
    }

    private readonly struct LineTopKey : IKeySelector<TextLine, float> {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float GetKey(in TextLine item) => item.Top;
    }

    private readonly struct RunXKey : IKeySelector<PositionedRun, float> {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float GetKey(in PositionedRun item) => item.X;
    }
}
