using KotoText.Unicode;
using KotoText.Utils;

namespace KotoText;

public sealed partial class TextLayout {
    private ref partial struct LayoutPass<TProvider> where TProvider : IFontMetricsProvider {
        private readonly TextLayout _layout;
        private readonly TProvider _provider;
        private readonly ReadOnlySpan<TextRun> _inputRuns;
        private readonly ref readonly TextLayoutOptions _options;
        private readonly float _maxWidth;
        private readonly float _maxHeight;
        private readonly bool _canWrap;
        private bool _hasAnyDecorations;
        private bool _hasAnyLetterSpacing;
        private bool _stoppedEarly;
        private bool _breaksExhausted;
        private float _currentY;
        private float _maxLineBottom;
        private int _ellipsisRunIndex; // Valid only when last line ends with synthesized ellipsis
        private int _pos;
        private int _breakIdx;
        private int _runIdx;
        private LineBreakEnumerator _breakEnum;
        private LineCursorState _line;
        private LineBreakSnapshot _softBreak;

        private ReadOnlySpan<char> LogicalText => _layout.LogicalText;
        private ref ValueBuffer<char> TextBuffer => ref _layout._textBuffer;
        private ref ValueBuffer<LineBreakOpportunity> Breaks => ref _layout._breaks;
        private ref ValueBuffer<ClusterMetrics> Clusters => ref _layout._clusters;
        private ref ValueBuffer<PositionedGlyph> Glyphs => ref _layout._glyphs;
        private ref ValueBuffer<GlyphSpan> GlyphSpans => ref _layout._glyphSpans;
        private ref ValueBuffer<InlinePlacement> Inlines => ref _layout._inlines;
        private ref ValueBuffer<TextLine> Lines => ref _layout._lines;
        private ref ValueBuffer<int> LineGlyphEnds => ref _layout._lineGlyphEnds;
        private ref ValueBuffer<int> LineInlineEnds => ref _layout._lineInlineEnds;
        private ref ValueBuffer<ResolvedRunMetrics> RunMetrics => ref _layout._runMetrics;

        public LayoutPass(
            TextLayout layout,
            ReadOnlySpan<TextRun> inputRuns,
            in TextLayoutOptions options,
            in TProvider provider
        ) {
            _layout = layout;
            _provider = provider;
            _inputRuns = inputRuns;
            _options = ref options;
            _maxWidth = SanitizeLimit(options.MaxWidth);
            _maxHeight = SanitizeLimit(options.MaxHeight);
            _canWrap = options.Wrapping is not TextWrapping.NoWrap && float.IsFinite(_maxWidth);
            _hasAnyDecorations = false;
            _hasAnyLetterSpacing = false;
            _stoppedEarly = false;
            _breaksExhausted = !_canWrap;
            _currentY = 0f;
            _maxLineBottom = 0f;
            _ellipsisRunIndex = -1;
        }

        public void Execute() {
            if (_options.MaxLines <= 0 && !float.IsFinite(_maxHeight)) {
                var textLen = LogicalText.Length;
                var glyphCap = textLen + (_options is
                    { Overflow: TextOverflow.Ellipsis, EllipsisText: { Length: > 0 } e }
                    ? e.Length
                    : 0);
                Clusters.EnsureCapacity(textLen);
                Glyphs.EnsureCapacity(glyphCap);
                GlyphSpans.EnsureCapacity(glyphCap);
            }

            RunMetrics.EnsureCapacity(_inputRuns.Length);
            ResolveRunMetrics();
            ScanAndWrapLines();
            ApplyOverflow();
            new LineFinalizer(_layout, _inputRuns, _hasAnyDecorations, _ellipsisRunIndex, in _options).Execute();
        }

        private void ResolveRunMetrics() {
            var hasTabs = LogicalText.Contains('\t');
            for (var i = 0; i < _inputRuns.Length; i++) {
                var style = _inputRuns[i].Style;
                if (style.Decorations is not TextDecorations.None)
                    _hasAnyDecorations = true;
                if (SanitizeSpacing(style.LetterSpacing) != 0f)
                    _hasAnyLetterSpacing = true;
                if (i > 0) {
                    var prev = _inputRuns[i - 1].Style;
                    if (style.Font == prev.Font && style.FontSize.Equals(prev.FontSize)) {
                        RunMetrics.Add(RunMetrics[i - 1]);
                        continue;
                    }
                }

                var metrics = _provider.GetFontMetrics(style.Font, style.FontSize);
                var tabAdvance = 0f;
                if (hasTabs) {
                    var rawTab = _provider.GetTabAdvance(style.Font, style.FontSize);
                    if (rawTab.IsFiniteAndPositive())
                        tabAdvance = rawTab;
                }

                RunMetrics.Add(ResolveMetrics(in metrics, style.FontSize, tabAdvance));
            }
        }

        private void ScanAndWrapLines() {
            var text = LogicalText;
            _pos = _breakIdx = _runIdx = 0;
            if (_canWrap)
                _breakEnum = new LineBreakEnumerator(text);
            _line = LineCursorState.StartNewLine(0, Clusters.Count);
            _softBreak = default;

            while (_pos < text.Length && !_stoppedEarly) {
                int breakIdxBefore = _breakIdx, runIdxBefore = _runIdx;
                var isInline = _inputRuns[_runIdx].IsInlineObject;
                var clusterLen = ResolveClusterLength(text, _pos, _runIdx);
                var hasSoftBreak = _canWrap && AdvanceSoftBreak(_pos + clusterLen);

                if (!isInline && LineBreakTable.IsMandatoryBreak(text[_pos])) {
                    ConsumeHardBreak(clusterLen);
                    continue;
                }

                if (isInline) {
                    ConsumeInlineCluster(hasSoftBreak, breakIdxBefore, runIdxBefore);
                } else if (!TryConsumeZeroGlyphCluster(clusterLen, hasSoftBreak)) {
                    ConsumeTextCluster(clusterLen, hasSoftBreak, breakIdxBefore, runIdxBefore);
                }
            }

            if (_line.HasClusterOnLine)
                CommitLine();
        }

        private void AdvanceAndRecordBreak(int nextPos, bool hasSoftBreak) {
            _pos = nextPos;
            _runIdx = AdvanceRunIndex(_inputRuns, _runIdx, nextPos);
            if (hasSoftBreak)
                _softBreak = CaptureSnapshot(_pos, _breakIdx, _runIdx);
        }

        /// <summary>
        /// Enforces cluster dominance: skips any UAX #14 break inside a grapheme cluster and returns
        /// <see langword="true"/> only for a <see cref="LineBreakKind.Allowed"/> break at <paramref name="clusterEnd"/>.
        /// </summary>
        private bool AdvanceSoftBreak(int clusterEnd) {
            while (true) {
                if (_breakIdx == Breaks.Count) {
                    if (_breaksExhausted)
                        return false;
                    if (!_breakEnum.MoveNext()) {
                        _breaksExhausted = true;
                        return false;
                    }

                    Breaks.Add(_breakEnum.Current);
                }

                ref readonly var opp = ref Breaks[_breakIdx];
                if (opp.CharIndex >= clusterEnd)
                    return opp.CharIndex == clusterEnd && opp.Kind is LineBreakKind.Allowed;
                _breakIdx++;
            }
        }

        private LineBreakSnapshot CaptureSnapshot(int charPos, int breakIdx, int runIdx) => new(
            CharPos: charPos,
            BreakIndex: breakIdx,
            RunIndex: runIdx,
            TrimmedTextEnd: _line.TrimmedTextEnd,
            GlyphCount: Glyphs.Count,
            InlineCount: Inlines.Count,
            ClusterCount: Clusters.Count,
            TrimmedWidth: _line.TrimmedWidth,
            FullWidth: _line.FullWidth,
            Vertical: _line.Vertical,
            HasNegativeShift: _line.HasNegativeShift,
            Valid: true
        );

        private void ClampZeroWidthCluster(
            ref ClusterMetrics cluster,
            float targetX,
            int lineGlyphStart,
            ref int glyphIdx,
            int lineInlineStart,
            ref int inlineIdx
        ) {
            cluster = cluster with { X = targetX };
            while (inlineIdx >= lineInlineStart && Inlines[inlineIdx].CharIndex > cluster.CharIndex)
                inlineIdx--;
            if (inlineIdx >= lineInlineStart && Inlines[inlineIdx].CharIndex == cluster.CharIndex)
                Inlines[inlineIdx] = Inlines[inlineIdx] with { X = targetX };
            while (glyphIdx >= lineGlyphStart && Glyphs[glyphIdx].CharIndex > cluster.CharIndex)
                glyphIdx--;
            while (glyphIdx >= lineGlyphStart && Glyphs[glyphIdx].CharIndex == cluster.CharIndex) {
                ref var g = ref Glyphs[glyphIdx];
                if (g.X > targetX)
                    g = g with { X = targetX };
                glyphIdx--;
            }
        }

        private void CommitLine() {
            if (_line.HasNegativeShift)
                NormalizeLineZeroWidthClusters();
            var lineHeight = _line.Vertical.ComputeLineHeight(in _options, out var halfLeading);
            var top = _currentY;
            var bottom = top + lineHeight;
            if (bottom > _maxLineBottom)
                _maxLineBottom = bottom;
            _currentY += ComputeLineAdvance(lineHeight, in _options);
            LineGlyphEnds.Add(Glyphs.Count);
            LineInlineEnds.Add(Inlines.Count);
            Lines.Add(new TextLine(
                TextStart: _line.LineTextStart,
                TextLength: _line.LineTextEnd - _line.LineTextStart,
                TrimmedTextLength: _line.TrimmedTextEnd - _line.LineTextStart,
                RunStart: 0,
                RunCount: 0,
                ClusterStart: _line.LineClusterStart,
                ClusterCount: Clusters.Count - _line.LineClusterStart,
                X: 0f,
                Top: top,
                Baseline: top + _line.Vertical.MaxAscent + halfLeading,
                Height: lineHeight,
                Width: _line.TrimmedWidth,
                FullWidth: _line.FullWidth
            ));
        }

        private void ConsumeHardBreak(int clusterLen) {
            var clusterEnd = _pos + clusterLen;
            Clusters.Add(new ClusterMetrics(_pos, clusterLen, Lines.Count, _line.Pen.X, 0f));
            _line.LineTextEnd = clusterEnd;
            _line.AddFontOnce(_runIdx, in RunMetrics[_runIdx]);
            CommitLine();
            _line = LineCursorState.StartNewLine(clusterEnd, Clusters.Count);
            _softBreak = default;
            // Emit a trailing empty line when input ends with a hard break so carets can land on it.
            if (clusterEnd == LogicalText.Length) {
                _line.AddFontOnce(_runIdx, in RunMetrics[_runIdx]);
                CommitLine();
            }

            AdvanceRunIndex(_inputRuns, _pos = clusterEnd, ref _runIdx);
            if (ShouldStopEarly())
                _stoppedEarly = true;
        }

        private void ConsumeInlineCluster(bool hasSoftBreak, int breakIdxBefore, int runIdxBefore) {
            var clusterEnd = _pos + 1;
            ref readonly var run = ref _inputRuns[_runIdx];
            var obj = run.InlineObject;
            var hadClusterBefore = _line.HasClusterOnLine;
            int glyphCountBefore = Glyphs.Count, inlineCountBefore = Inlines.Count, clusterCountBefore = Clusters.Count;
            var width = obj.Width;
            var penBeforeSpacing = _line.Pen.X;
            if (width > 0f)
                _line.Pen.ApplyLetterSpacing();
            var startX = _line.Pen.X;
            _line.Pen.X += width;
            _line.Pen.ResetKerning();
            Clusters.Add(new ClusterMetrics(_pos, 1, Lines.Count, startX, width));
            Inlines.Add(new InlinePlacement(_pos, _runIdx, startX));
            if (width > 0f)
                _line.Pen.MarkCluster(startX, run.Style.LetterSpacing);

            var newWidth = MathF.Max(_line.FullWidth, _line.Pen.X);
            if (_canWrap
                && ExceedsLimit(newWidth, _maxWidth)
                && TryRewindOnOverflow(
                    hadClusterBefore,
                    breakIdxBefore,
                    runIdxBefore,
                    glyphCountBefore,
                    inlineCountBefore,
                    clusterCountBefore
                )) {
                return;
            }

            _line.AddFontOnce(_runIdx, in RunMetrics[_runIdx]);
            _line.Vertical.AddInline(in obj);
            _line.HasClusterOnLine = true;
            FinishVisibleCluster(clusterEnd, newWidth, hasSoftBreak, width > 0f && startX < penBeforeSpacing);
        }

        private void ConsumeTextCluster(int clusterLen, bool hasSoftBreak, int breakIdxBefore, int runIdxBefore) {
            var text = LogicalText;
            var clusterEnd = _pos + clusterLen;
            var isSpace = clusterLen == 1 && text[_pos] == ' ';
            var hadClusterBefore = _line.HasClusterOnLine;
            int glyphCountBefore = Glyphs.Count, clusterCountBefore = Clusters.Count;
            EmitSpacedCluster(
                text.Slice(_pos, clusterLen),
                _pos,
                _pos,
                _runIdx,
                synthesized: false,
                ref _line.Pen,
                out var startX,
                out var shiftedLeft
            );

            var clusterWidth = _line.Pen.X - startX;
            Clusters.Add(new ClusterMetrics(_pos, clusterLen, Lines.Count, startX, clusterWidth));

            // Pre-wrap semantics: trailing breakable spaces hang past maxWidth without affecting trimmed width or wrapping.
            if (isSpace) {
                _line.AddFontOnce(_runIdx, in RunMetrics[_runIdx]);
                _line.HasClusterOnLine = true;
                if (shiftedLeft)
                    _line.HasNegativeShift = true;
                _line.FullWidth = MathF.Max(_line.FullWidth, _line.Pen.X);
                _line.LineTextEnd = clusterEnd;
                AdvanceAndRecordBreak(clusterEnd, hasSoftBreak);
                return;
            }

            var newWidth = MathF.Max(_line.FullWidth, _line.Pen.X);
            if (_canWrap
                && ExceedsLimit(newWidth, _maxWidth)
                && TryRewindOnOverflow(
                    hadClusterBefore,
                    breakIdxBefore,
                    runIdxBefore,
                    glyphCountBefore,
                    Inlines.Count,
                    clusterCountBefore
                )) {
                return;
            }

            _line.AddFontOnce(_runIdx, in RunMetrics[_runIdx]);
            _line.HasClusterOnLine = true;
            FinishVisibleCluster(clusterEnd, newWidth, hasSoftBreak, shiftedLeft);
        }

        private bool EmitClusterGlyphs(
            ReadOnlySpan<char> cluster,
            int bufferStart,
            int logicalIndex,
            int runIdx,
            bool synthesized,
            float minGlyphX,
            ref GlyphPen pen
        ) {
            var style = _inputRuns[runIdx].Style;
            if (!pen.PrevFontSize.Equals(style.FontSize))
                pen.PrevGlyph = 0;
            var hasAdvance = false;
            var maxX = pen.X;
            var offset = 0;
            while (offset < cluster.Length) {
                var cp = Utf16Utils.DecodeCodepoint(cluster, offset, out var cpLen);
                var g = _provider.ResolveGlyph(style.Font, style.FontSize, cp, pen.PrevFont, pen.PrevGlyph);
                if (g.Advance > 0f)
                    hasAdvance = true;
                pen.X = g.Kerning < 0f ? MathF.Max(minGlyphX, pen.X + g.Kerning) : pen.X + g.Kerning;
                Glyphs.Add(new PositionedGlyph(logicalIndex, g.Font, g.Index, pen.X, 0f, g.Advance));
                GlyphSpans.Add(new GlyphSpan(bufferStart + offset, runIdx, (byte)cpLen, synthesized));
                pen.X += g.Advance;
                if (pen.X > maxX)
                    maxX = pen.X;
                pen.PrevFont = g.Font;
                pen.PrevGlyph = g.Index;
                offset += cpLen;
            }

            if (pen.X < maxX)
                pen.X = maxX;
            pen.PrevFontSize = style.FontSize;
            return hasAdvance;
        }

        private bool EmitSpacedCluster(
            ReadOnlySpan<char> cluster,
            int bufferStart,
            int logicalIndex,
            int runIdx,
            bool synthesized,
            ref GlyphPen pen,
            out float startX,
            out bool shiftedLeft
        ) {
            var penBeforeSpacing = pen.X;
            var glyphStart = Glyphs.Count;
            pen.ApplyLetterSpacing();
            startX = pen.X;
            var hasAdvance = EmitClusterGlyphs(
                cluster,
                bufferStart,
                logicalIndex,
                runIdx,
                synthesized,
                pen.PrevClusterX,
                ref pen
            );
            var isZeroWidthMark = !hasAdvance && startX.Equals(pen.X);
            if (isZeroWidthMark) {
                if (!startX.Equals(penBeforeSpacing)) {
                    // Zero-width clusters (e.g. ZWSP, ZWNJ, standalone marks) neither consume nor duplicate letter spacing.
                    var delta = penBeforeSpacing - startX;
                    for (var g = glyphStart; g < Glyphs.Count; g++)
                        Glyphs[g] = Glyphs[g] with { X = MathF.Max(pen.PrevClusterX, Glyphs[g].X + delta) };
                    startX = penBeforeSpacing;
                    pen.X = penBeforeSpacing;
                }

                shiftedLeft = false;
                return false;
            }

            pen.MarkCluster(startX, _inputRuns[runIdx].Style.LetterSpacing);
            shiftedLeft = startX < penBeforeSpacing;
            return true;
        }

        private void FinishVisibleCluster(
            int clusterEnd,
            float newWidth,
            bool hasSoftBreak,
            bool shiftedLeft
        ) {
            if (shiftedLeft)
                _line.HasNegativeShift = true;
            _line.TrimmedWidth = newWidth;
            _line.FullWidth = newWidth;
            _line.TrimmedTextEnd = clusterEnd;
            _line.LineTextEnd = clusterEnd;
            AdvanceAndRecordBreak(clusterEnd, hasSoftBreak);
        }

        /// <summary>
        /// Runs at commit time (never before a soft-break rewind) to pull zero-width clusters left under negative
        /// letter spacing so <see cref="ClusterMetrics.X"/> stays non-decreasing.
        /// </summary>
        private void NormalizeLineZeroWidthClusters() {
            var lineClusterStart = _line.LineClusterStart;
            if (Clusters.Count - lineClusterStart < 2)
                return;
            var lineGlyphStart = Lines.IsEmpty ? 0 : LineGlyphEnds.Last;
            var lineInlineStart = Lines.IsEmpty ? 0 : LineInlineEnds.Last;
            var glyphIdx = Glyphs.Count - 1;
            var inlineIdx = Inlines.Count - 1;
            var minRightX = Clusters.Last.X;
            for (var i = Clusters.Count - 2; i >= lineClusterStart; i--) {
                ref var cl = ref Clusters[i];
                if (cl.Width == 0f && cl.X > minRightX) {
                    ClampZeroWidthCluster(
                        ref cl,
                        minRightX,
                        lineGlyphStart,
                        ref glyphIdx,
                        lineInlineStart,
                        ref inlineIdx
                    );
                } else if (cl.X < minRightX) {
                    minRightX = cl.X;
                }
            }
        }

        /// <summary>
        /// Enforces inline atomicity and cluster dominance: text clusters may span adjacent text runs, but stop
        /// before an inline object.
        /// </summary>
        private int ResolveClusterLength(ReadOnlySpan<char> text, int pos, int runIdx) {
            ref readonly var run = ref _inputRuns[runIdx++];
            if (run.IsInlineObject)
                return 1;
            var len = GraphemeUtils.GetNextClusterLength(text, pos);
            var end = pos + len;
            if (len == 1 || end <= run.TextStart + run.TextLength)
                return len;
            while (runIdx < _inputRuns.Length) {
                ref readonly var nextRun = ref _inputRuns[runIdx++];
                if (nextRun.TextStart >= end)
                    break;
                if (nextRun.IsInlineObject)
                    return nextRun.TextStart - pos;
            }

            return len;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool ShouldStopEarly() =>
            _pos < LogicalText.Length
            && ((_options.MaxLines > 0 && Lines.Count >= _options.MaxLines)
                || (float.IsFinite(_maxHeight) && (_currentY >= _maxHeight || ExceedsLimit(_maxLineBottom, _maxHeight))));

        /// <summary>
        /// Emits no glyphs for <c>'\t'</c> and <c>U+00AD</c> so Stage 4 splits runs across them.
        /// </summary>
        private bool TryConsumeZeroGlyphCluster(int clusterLen, bool hasSoftBreak) {
            if (clusterLen != 1)
                return false;
            var clusterEnd = _pos + 1;
            switch (LogicalText[_pos]) {
                case '\t': {
                    var tabAdvance = RunMetrics[_runIdx].TabAdvance;
                    var nextX = tabAdvance > 0f
                        ? (MathF.Floor(_line.Pen.X / tabAdvance + Eps) + 1f) * tabAdvance
                        : _line.Pen.X;
                    Clusters.Add(new ClusterMetrics(_pos, 1, Lines.Count, _line.Pen.X, nextX - _line.Pen.X));
                    _line.AddFontOnce(_runIdx, in RunMetrics[_runIdx]);
                    _line.Pen.ResetAtTabStop(nextX);
                    _line.FullWidth = MathF.Max(_line.FullWidth, nextX);
                    _line.HasClusterOnLine = true;
                    _line.LineTextEnd = clusterEnd;
                    AdvanceAndRecordBreak(clusterEnd, hasSoftBreak);
                    return true;
                }
                case SoftHyphen:
                    Clusters.Add(new ClusterMetrics(_pos, 1, Lines.Count, _line.Pen.X, 0f));
                    _line.AddFontOnce(_runIdx, in RunMetrics[_runIdx]);
                    _line.HasClusterOnLine = true;
                    _line.LineTextEnd = clusterEnd;
                    AdvanceAndRecordBreak(clusterEnd, hasSoftBreak);
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Rewinds to the last soft break, or before the current cluster under <see cref="TextWrapping.WrapWithOverflow"/>
        /// when the line already has a cluster (keeps a single oversized cluster moving forward).
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool TryRewindOnOverflow(
            bool hadClusterBefore,
            int breakIdxBefore,
            int runIdxBefore,
            int glyphCountBefore,
            int inlineCountBefore,
            int clusterCountBefore
        ) {
            if (_softBreak.Valid) {
                Clusters.Truncate(_softBreak.ClusterCount);
                Glyphs.Truncate(_softBreak.GlyphCount);
                GlyphSpans.Truncate(_softBreak.GlyphCount);
                Inlines.Truncate(_softBreak.InlineCount);
                _line.RestoreFrom(in _softBreak);
                CommitLine();

                _pos = _softBreak.CharPos;
                _breakIdx = _softBreak.BreakIndex;
                _runIdx = _softBreak.RunIndex;
            } else if (_options.Wrapping is TextWrapping.WrapWithOverflow && hadClusterBefore) {
                Clusters.Truncate(clusterCountBefore);
                Glyphs.Truncate(glyphCountBefore);
                GlyphSpans.Truncate(glyphCountBefore);
                Inlines.Truncate(inlineCountBefore);
                _line.LineTextEnd = _pos;
                CommitLine();

                _breakIdx = breakIdxBefore;
                _runIdx = runIdxBefore;
            } else {
                return false;
            }

            _line = LineCursorState.StartNewLine(_pos, Clusters.Count);
            _softBreak = default;
            if (ShouldStopEarly())
                _stoppedEarly = true;
            return true;
        }

        private static ResolvedRunMetrics ResolveMetrics(in FontMetrics m, float fontSize, float tabAdvance) {
            var safeFontSize = fontSize.IsFiniteAndNonNegative() ? fontSize : 0f;
            var baseLineHeight = m.LineHeight.IsFiniteAndPositive() ? m.LineHeight : m.Ascent - m.Descent + m.LineGap;
            var defaultThickness = MathF.Max(1f, safeFontSize * 0.0625f);
            var underlineThickness = m.UnderlineThickness.IsFiniteAndPositive()
                ? m.UnderlineThickness
                : defaultThickness;
            var underlinePos = float.IsFinite(m.UnderlinePosition) && m.UnderlinePosition != 0f
                ? m.UnderlinePosition
                : m.Descent < 0f ? m.Descent * 0.5f : -underlineThickness;
            var strikeThickness = m.StrikethroughThickness.IsFiniteAndPositive()
                ? m.StrikethroughThickness
                : defaultThickness;
            var strikePos = float.IsFinite(m.StrikethroughPosition) && m.StrikethroughPosition != 0f
                ? m.StrikethroughPosition
                : m.Ascent * 0.35f;
            return new ResolvedRunMetrics(
                Ascent: m.Ascent,
                Descent: m.Descent,
                LineGap: m.LineGap,
                BaseLineHeight: baseLineHeight,
                TabAdvance: tabAdvance,
                UnderlinePos: underlinePos,
                UnderlineThickness: underlineThickness,
                StrikethroughPos: strikePos,
                StrikethroughThickness: strikeThickness
            );
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float SanitizeSpacing(float letterSpacing) => float.IsFinite(letterSpacing) ? letterSpacing : 0f;
    }
}
