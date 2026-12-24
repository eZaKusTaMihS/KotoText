using KotoText.Unicode;
using KotoText.Utils;

namespace KotoText;

public sealed partial class TextLayout {
    private ref partial struct LayoutPass<TProvider> {
        private void ApplyOverflow() {
            var allowedLines = ComputeAllowedLines();
            var verticalOverflow = allowedLines < Lines.Count || _stoppedEarly;
            var horizontalOverflow = HasHorizontalOverflow(allowedLines, out var lastLineNeedsEllipsis);
            if (!verticalOverflow && !horizontalOverflow)
                return;
            _layout.IsTruncated = true;
            if (verticalOverflow) {
                if (allowedLines == 0) {
                    _layout._emptyCaretAnchor = ComputeEmptyCaretAnchor(Lines[0].Height, in _options);
                    ClearGeometryBuffers();
                    return;
                }

                if (allowedLines < Lines.Count)
                    TruncateToLines(allowedLines);
            }

            if (_options.Overflow == TextOverflow.Ellipsis && (verticalOverflow || lastLineNeedsEllipsis))
                ApplyEllipsis();
        }

        private void ApplyEllipsis() {
            var ellipsis = _options.EllipsisText.AsSpan();
            if (ellipsis.IsEmpty || Lines.IsEmpty)
                return;
            var lastLineIdx = Lines.Count - 1;
            var runIdx = FindEllipsisRunIndex(lastLineIdx);
            // Measure through the same emission pipeline into the scratch tail of Glyphs/GlyphSpans, then discard.
            var savedGlyphs = Glyphs.Count;
            var width = EmitEllipsisGlyphs(ellipsis, synthStart: 0, truncateIdx: 0, runIdx, startX: 0f);
            Glyphs.Truncate(savedGlyphs);
            GlyphSpans.Truncate(savedGlyphs);
            if (ExceedsLimit(width, _maxWidth)) {
                // Container is narrower than the ellipsis itself: clear the last line and suppress ellipsis.
                TrimLastLineToWidth(-1f, 0f, out _);
                return;
            }

            var remainingWidth = TrimLastLineToWidth(_maxWidth, width, out var ellipsisStartX);
            var synthStart = TextBuffer.Count;
            TextBuffer.Append(ellipsis);
            ref var lastLine = ref Lines[lastLineIdx];
            var truncateIdx = lastLine.TextStart + lastLine.TrimmedTextLength;
            var lineFirstGlyph = lastLineIdx == 0 ? 0 : LineGlyphEnds[lastLineIdx - 1];
            var lineFirstInline = lastLineIdx == 0 ? 0 : LineInlineEnds[lastLineIdx - 1];
            var glyphIdx = Glyphs.Count - 1;
            var inlineIdx = Inlines.Count - 1;
            for (var i = lastLine.ClusterStart + lastLine.ClusterCount - 1; i >= lastLine.ClusterStart; i--) {
                ref var cl = ref Clusters[i];
                if (cl.Width != 0f || cl.X <= ellipsisStartX)
                    break;
                ClampZeroWidthCluster(
                    ref cl,
                    ellipsisStartX,
                    lineFirstGlyph,
                    ref glyphIdx,
                    lineFirstInline,
                    ref inlineIdx
                );
            }

            var ellipsisMaxX = EmitEllipsisGlyphs(ellipsis, synthStart, truncateIdx, runIdx, ellipsisStartX);
            LineGlyphEnds[lastLineIdx] = Glyphs.Count;
            _ellipsisRunIndex = runIdx;
            var finalWidth = MathF.Max(remainingWidth, ellipsisMaxX);
            lastLine = lastLine with { Width = finalWidth, FullWidth = finalWidth };
        }

        private void ClearGeometryBuffers() {
            Lines.Clear();
            LineGlyphEnds.Clear();
            LineInlineEnds.Clear();
            Glyphs.Clear();
            GlyphSpans.Clear();
            Inlines.Clear();
            Clusters.Clear();
        }

        private int ComputeAllowedLines() {
            var allowed = Lines.Count;
            if (_options.MaxLines > 0 && _options.MaxLines < allowed)
                allowed = _options.MaxLines;
            if (!float.IsFinite(_maxHeight))
                return allowed;
            var heightLimited = 0;
            foreach (ref readonly var line in Lines[..allowed]) {
                if (ExceedsLimit(line.Top + line.Height, _maxHeight))
                    break;
                heightLimited++;
            }

            return heightLimited;
        }

        /// <summary>
        /// Carries the last positive-advance cluster's clamped letter spacing across zero-width clusters and resets at tabs.
        /// </summary>
        private float ComputeNextEllipsisStartX(
            ReadOnlySpan<char> text,
            in ClusterMetrics cl,
            float clRight,
            int lineGlyphEnd,
            ref int glyphIdx,
            ref int runIdx,
            ref float anchorX
        ) {
            if (!_hasAnyLetterSpacing)
                return clRight;
            if (cl.CharLength == 1 && text[cl.CharIndex] == '\t') {
                anchorX = clRight;
            } else if (cl.Width > 0f || HasPositiveAdvanceGlyph(cl.CharIndex, lineGlyphEnd, ref glyphIdx)) {
                runIdx = AdvanceRunIndex(_inputRuns, runIdx, cl.CharIndex);
                var spacing = SanitizeSpacing(_inputRuns[runIdx].Style.LetterSpacing);
                anchorX = MathF.Max(cl.X, clRight + spacing);
            }

            return anchorX;
        }

        private float EmitEllipsisGlyphs(
            ReadOnlySpan<char> ellipsis,
            int synthStart,
            int truncateIdx,
            int runIdx,
            float startX
        ) {
            var trailingZeroGlyphStart = -1;
            var maxX = startX;
            var pen = GlyphPen.At(startX);
            var offset = 0;
            while (offset < ellipsis.Length) {
                var glyphStart = Glyphs.Count;
                var len = GraphemeUtils.GetNextClusterLength(ellipsis, offset);
                if (EmitSpacedCluster(
                    ellipsis.Slice(offset, len),
                    synthStart + offset,
                    truncateIdx,
                    runIdx,
                    synthesized: true,
                    ref pen,
                    out var clusterStartX,
                    out var shiftedLeft
                )) {
                    if (shiftedLeft && trailingZeroGlyphStart >= 0) {
                        for (var g = trailingZeroGlyphStart; g < glyphStart; g++) {
                            if (Glyphs[g].X > clusterStartX)
                                Glyphs[g] = Glyphs[g] with { X = clusterStartX };
                        }
                    }

                    trailingZeroGlyphStart = -1;
                    maxX = MathF.Max(maxX, pen.X);
                } else if (trailingZeroGlyphStart < 0) {
                    trailingZeroGlyphStart = glyphStart;
                }

                offset += len;
            }

            return maxX;
        }

        /// <summary>
        /// Picks the ellipsis style before trimming so ellipsis width stays fixed and truncation converges in one pass
        /// without oscillating.
        /// </summary>
        private int FindEllipsisRunIndex(int lastLineIdx) {
            var text = LogicalText;
            ref readonly var line = ref Lines[lastLineIdx];
            var clusters = Clusters.Slice(line.ClusterStart, line.ClusterCount);
            foreach (ref readonly var cl in clusters.Reversed) {
                if (!IsTrimmedBeforeEllipsis(text, cl.CharIndex, cl.CharLength))
                    return FindRunIndexForChar(cl.CharIndex);
            }

            if (!clusters.IsEmpty)
                return FindRunIndexForChar(clusters[0].CharIndex);
            return _inputRuns.Length - 1;
        }

        private int FindRunIndexForChar(int charIndex) =>
            _inputRuns.FindLastAtMost(charIndex, default(TextRunStartKey));

        private int FindTrimmedClusterCount(
            in TextLine line,
            int lineFirstGlyph,
            int lineGlyphEnd,
            float maxWidth,
            float ellipsisWidth,
            out float remainingWidth,
            out float ellipsisStartX
        ) {
            remainingWidth = 0f;
            ellipsisStartX = 0f;
            if (maxWidth < 0f || line.ClusterCount == 0)
                return 0;

            var text = LogicalText;
            var clusters = Clusters.Slice(line.ClusterStart, line.ClusterCount);
            var runIdx = _hasAnyLetterSpacing ? FindRunIndexForChar(clusters[0].CharIndex) : 0;
            var glyphIdx = lineFirstGlyph;
            var keptClusters = 0;
            var prefixMaxRight = 0f;
            var anchorX = 0f;
            for (var i = 0; i < clusters.Length; i++) {
                ref readonly var cl = ref clusters[i];
                var clRight = cl.X + cl.Width;
                if (ExceedsLimit(clRight, maxWidth))
                    break;
                prefixMaxRight = MathF.Max(prefixMaxRight, clRight);
                var candidateStart = ComputeNextEllipsisStartX(
                    text,
                    in cl,
                    clRight,
                    lineGlyphEnd,
                    ref glyphIdx,
                    ref runIdx,
                    ref anchorX
                );
                if (IsTrimmedBeforeEllipsis(text, cl.CharIndex, cl.CharLength)
                    || ExceedsLimit(candidateStart + ellipsisWidth, maxWidth))
                    continue;
                keptClusters = i + 1;
                remainingWidth = prefixMaxRight;
                ellipsisStartX = candidateStart;
            }

            return keptClusters;
        }

        private bool HasHorizontalOverflow(int allowedLines, out bool lastLineNeedsEllipsis) {
            lastLineNeedsEllipsis = false;
            if (!float.IsFinite(_maxWidth) || allowedLines <= 0)
                return false;
            if (_options.Wrapping is TextWrapping.NoWrap) {
                var anyOverflow = false;
                var lines = Lines[..allowedLines];
                for (var i = 0; i < lines.Length; i++) {
                    if (!ExceedsLimit(lines[i].Width, _maxWidth))
                        continue;
                    anyOverflow = true;
                    if (i == allowedLines - 1)
                        lastLineNeedsEllipsis = true;
                }

                return anyOverflow;
            }

            if (_options.Overflow is TextOverflow.Ellipsis
                && !string.IsNullOrEmpty(_options.EllipsisText)
                && ExceedsLimit(Lines[allowedLines - 1].Width, _maxWidth)) {
                lastLineNeedsEllipsis = true;
                return true;
            }

            return false;
        }

        private bool HasPositiveAdvanceGlyph(int charIndex, int lineGlyphEnd, ref int glyphIdx) {
            while (glyphIdx < lineGlyphEnd && Glyphs[glyphIdx].CharIndex < charIndex)
                glyphIdx++;
            var hasPositive = false;
            while (glyphIdx < lineGlyphEnd && Glyphs[glyphIdx].CharIndex == charIndex) {
                if (Glyphs[glyphIdx].Advance > 0f)
                    hasPositive = true;
                glyphIdx++;
            }

            return hasPositive;
        }

        private float TrimLastLineToWidth(float maxWidth, float ellipsisWidth, out float ellipsisStartX) {
            var lineIdx = Lines.Count - 1;
            ref var line = ref Lines[lineIdx];
            var lineFirstGlyph = lineIdx == 0 ? 0 : LineGlyphEnds[lineIdx - 1];
            var lineFirstInline = lineIdx == 0 ? 0 : LineInlineEnds[lineIdx - 1];
            var keptClusters = FindTrimmedClusterCount(
                in line,
                lineFirstGlyph,
                LineGlyphEnds[lineIdx],
                maxWidth,
                ellipsisWidth,
                out var remainingWidth,
                out ellipsisStartX
            );

            int cutCharIndex, newGlyphCount, newInlineCount;
            if (keptClusters == 0) {
                cutCharIndex = line.TextStart;
                newGlyphCount = lineFirstGlyph;
                newInlineCount = lineFirstInline;
            } else {
                ref readonly var lastKept = ref Clusters[line.ClusterStart + keptClusters - 1];
                cutCharIndex = lastKept.CharIndex + lastKept.CharLength;
                newGlyphCount = Glyphs.Count;
                while (newGlyphCount > lineFirstGlyph && Glyphs[newGlyphCount - 1].CharIndex >= cutCharIndex)
                    newGlyphCount--;
                newInlineCount = Inlines.Count;
                while (newInlineCount > lineFirstInline && Inlines[newInlineCount - 1].CharIndex >= cutCharIndex)
                    newInlineCount--;
            }

            Clusters.Truncate(line.ClusterStart + keptClusters);
            Glyphs.Truncate(newGlyphCount);
            GlyphSpans.Truncate(newGlyphCount);
            Inlines.Truncate(newInlineCount);
            LineGlyphEnds[lineIdx] = newGlyphCount;
            LineInlineEnds[lineIdx] = newInlineCount;
            line = line with {
                TextLength = cutCharIndex - line.TextStart,
                TrimmedTextLength = cutCharIndex - line.TextStart,
                ClusterCount = keptClusters,
                Width = remainingWidth,
                FullWidth = remainingWidth
            };
            return remainingWidth;
        }

        private void TruncateToLines(int allowedLines) {
            Lines.Truncate(allowedLines);
            LineGlyphEnds.Truncate(allowedLines);
            LineInlineEnds.Truncate(allowedLines);

            ref readonly var last = ref Lines.Last;
            var keptGlyphs = LineGlyphEnds.Last;
            Glyphs.Truncate(keptGlyphs);
            GlyphSpans.Truncate(keptGlyphs);
            Inlines.Truncate(LineInlineEnds.Last);
            Clusters.Truncate(last.ClusterStart + last.ClusterCount);
        }
    }

    private readonly struct TextRunStartKey : IKeySelector<TextRun, int> {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int GetKey(in TextRun item) => item.TextStart;
    }
}
