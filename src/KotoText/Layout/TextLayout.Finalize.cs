using KotoText.Unicode;
using KotoText.Utils;

namespace KotoText;

public sealed partial class TextLayout {
    /// <summary>
    /// Split out as a non-generic ref struct so Stage 4 code is not duplicated per <c>TProvider</c> under NativeAOT.
    /// </summary>
    private ref struct LineFinalizer(
        TextLayout layout,
        ReadOnlySpan<TextRun> inputRuns,
        bool hasDecorations,
        int ellipsisRunIndex,
        in TextLayoutOptions options
    ) {
        private readonly ReadOnlySpan<TextRun> _inputRuns = inputRuns;
        private readonly ref readonly TextLayoutOptions _options = ref options;
        private readonly float _maxWidth = SanitizeLimit(options.MaxWidth);
        private readonly float _maxHeight = SanitizeLimit(options.MaxHeight);
        private int _glyphCursor;
        private int _inlineCursor;
        private int _decoRunIdx;

        private ref ValueBuffer<ClusterMetrics> Clusters => ref layout._clusters;
        private ref ValueBuffer<DecorationSegment> Decorations => ref layout._decorations;
        private ref ValueBuffer<PositionedGlyph> Glyphs => ref layout._glyphs;
        private ref ValueBuffer<GlyphSpan> GlyphSpans => ref layout._glyphSpans;
        private ref ValueBuffer<InlinePlacement> Inlines => ref layout._inlines;
        private ref ValueBuffer<TextLine> Lines => ref layout._lines;
        private ref ValueBuffer<int> LineGlyphEnds => ref layout._lineGlyphEnds;
        private ref ValueBuffer<int> LineInlineEnds => ref layout._lineInlineEnds;
        private ref ValueBuffer<ResolvedRunMetrics> RunMetrics => ref layout._runMetrics;
        private ref ValueBuffer<PositionedRun> Runs => ref layout._runs;

        public void Execute() {
            if (Lines.IsEmpty) {
                layout.Bounds = default;
                return;
            }

            var maxLineWidth = 0f;
            var totalHeight = 0f;
            foreach (ref readonly var line in Lines) {
                maxLineWidth = MathF.Max(maxLineWidth, line.Width);
                totalHeight = MathF.Max(totalHeight, line.Top + line.Height);
            }

            layout.Bounds = new TextSize(maxLineWidth, totalHeight);
            var offsetY = ComputeVerticalOffset(totalHeight);
            var alignWidth = float.IsFinite(_maxWidth) ? _maxWidth : maxLineWidth;
            for (var i = 0; i < Lines.Count; i++) {
                ref var line = ref Lines[i];
                var offsetX = _options.HorizontalAlignment switch {
                    TextHorizontalAlignment.Center => (alignWidth - line.Width) * 0.5f,
                    TextHorizontalAlignment.Right => alignWidth - line.Width,
                    _ => 0f
                };
                var aligned = line with {
                    X = offsetX,
                    Top = line.Top + offsetY,
                    Baseline = line.Baseline + offsetY
                };
                var runStart = Runs.Count;
                EmitLineRuns(LineGlyphEnds[i], LineInlineEnds[i], runStart, in aligned);
                if (offsetX != 0f) {
                    foreach (ref var cluster in Clusters.Slice(line.ClusterStart, line.ClusterCount))
                        cluster = cluster with { X = cluster.X + offsetX };
                }

                line = aligned with {
                    RunStart = runStart,
                    RunCount = Runs.Count - runStart
                };
                if (hasDecorations)
                    EmitLineDecorations(isLastLine: i == Lines.Count - 1, in line);
            }
        }

        private void AddInlineRun(in InlinePlacement placement, int lineRunStart, in TextLine line) {
            ref readonly var run = ref _inputRuns[placement.InputRunIndex];
            var style = run.Style;
            var obj = run.InlineObject;
            var inlineTop = obj.Alignment switch {
                InlineVerticalAlignment.Center => line.Top + (line.Height - obj.Size.Height) * 0.5f,
                InlineVerticalAlignment.Bottom => line.Top + (line.Height - obj.Size.Height),
                InlineVerticalAlignment.Top => line.Top,
                _ => line.Baseline - obj.Size.Height + obj.BaselineOffset
            };

            AppendRun(lineRunStart, new PositionedRun(
                TextStart: placement.CharIndex,
                TextLength: 1,
                GlyphStart: _glyphCursor,
                GlyphCount: 0,
                Font: style.Font,
                FontSize: style.FontSize,
                Color: style.Color,
                UserTag: style.UserTag,
                InlineObjectId: obj.Id,
                X: placement.X + line.X,
                Top: inlineTop,
                BaselineY: line.Baseline,
                Width: obj.Size.Width,
                Height: obj.Size.Height,
                Flags: PositionedRunFlags.InlineObject
            ));
        }

        private void AppendRun(int lineRunStart, in PositionedRun run) {
            if (Runs.Count > lineRunStart && run.X < Runs.Last.X)
                layout._hasNonMonotonicRuns = true;
            Runs.Add(in run);
        }

        /// <summary>
        /// Decoration-only style differences still coalesce into one text run; gaps across tabs or soft hyphens split
        /// via <see cref="GlyphSpan.TextStart"/>.
        /// </summary>
        private bool CanCoalesce(in TextRunBatch batch, in PositionedGlyph glyph, in GlyphSpan span) {
            if (glyph.ResolvedFont != batch.Font
                || span.IsSynthesized != batch.IsSynthesized
                || batch.TextStart + batch.TextLength != span.TextStart)
                return false;
            int ia = batch.InputRunIndex, ib = span.InputRunIndex;
            if (ia == ib)
                return true;
            TextStyle a = _inputRuns[ia].Style, b = _inputRuns[ib].Style;
            return a.FontSize.Equals(b.FontSize)
                   && a.Color == b.Color
                   && a.UserTag == b.UserTag
                   && (float.IsFinite(a.LetterSpacing) && a.LetterSpacing != 0f)
                   == (float.IsFinite(b.LetterSpacing) && b.LetterSpacing != 0f);
        }

        private float ComputeVerticalOffset(float totalHeight) {
            if (!float.IsFinite(_maxHeight))
                return 0f;
            return _options.VerticalAlignment switch {
                TextVerticalAlignment.Center => (_maxHeight - totalHeight) * 0.5f,
                TextVerticalAlignment.Bottom => _maxHeight - totalHeight,
                _ => 0f
            };
        }

        private void EmitLineDecorations(bool isLastLine, in TextLine line) {
            var underline = new DecorationBand(TextDecorations.Underline, ref Decorations);
            var strike = new DecorationBand(TextDecorations.Strikethrough, ref Decorations);
            var visibleEnd = line.TextStart + line.TrimmedTextLength;
            var text = layout.LogicalText;
            foreach (ref readonly var cm in Clusters.Slice(line.ClusterStart, line.ClusterCount)) {
                var idx = cm.CharIndex;
                if (idx >= visibleEnd)
                    break;
                var ch = text[idx];
                if (cm is { Width: <= 0f, CharLength: 1 } && ch == SoftHyphen || LineBreakTable.IsMandatoryBreak(ch))
                    continue;
                _decoRunIdx = AdvanceRunIndex(_inputRuns, _decoRunIdx, idx);
                var style = _inputRuns[_decoRunIdx].Style;
                ref readonly var rm = ref RunMetrics[_decoRunIdx];
                underline.Feed(cm.X, cm.X + cm.Width, line.Baseline, in style, in rm);
                strike.Feed(cm.X, cm.X + cm.Width, line.Baseline, in style, in rm);
            }

            if (isLastLine && ellipsisRunIndex >= 0 && line.RunCount > 0) {
                var runs = Runs.Slice(line.RunStart, line.RunCount);
                var firstSynth = runs.Length;
                while (firstSynth > 0 && runs[firstSynth - 1].IsSynthesized)
                    firstSynth--;
                if (firstSynth < runs.Length) {
                    var style = _inputRuns[ellipsisRunIndex].Style;
                    ref readonly var rm = ref RunMetrics[ellipsisRunIndex];
                    foreach (ref readonly var run in runs[firstSynth..]) {
                        underline.Feed(run.X, run.X + run.Width, line.Baseline, in style, in rm);
                        strike.Feed(run.X, run.X + run.Width, line.Baseline, in style, in rm);
                    }
                }
            }

            underline.Flush();
            strike.Flush();
        }

        private void EmitLineRuns(int glyphEnd, int inlineEnd, int lineRunStart, in TextLine line) {
            var batch = default(TextRunBatch);
            while (_glyphCursor < glyphEnd || _inlineCursor < inlineEnd) {
                var emit = _inlineCursor < inlineEnd
                           && (_glyphCursor >= glyphEnd
                               || Inlines[_inlineCursor].CharIndex < Glyphs[_glyphCursor].CharIndex);
                if (emit) {
                    FlushBatch(lineRunStart, in line, ref batch);
                    AddInlineRun(in Inlines[_inlineCursor], lineRunStart, in line);
                    _inlineCursor++;
                    continue;
                }

                ref var glyph = ref Glyphs[_glyphCursor];
                var span = GlyphSpans[_glyphCursor];
                var gx = glyph.X + line.X;
                glyph = glyph with { X = gx, BaselineY = line.Baseline };
                if (batch.IsActive && CanCoalesce(in batch, in glyph, in span)) {
                    batch.TextLength += span.TextLength;
                    batch.StartX = MathF.Min(batch.StartX, gx);
                    batch.EndX = MathF.Max(batch.EndX, gx + glyph.Advance);
                } else {
                    FlushBatch(lineRunStart, in line, ref batch);
                    batch = new TextRunBatch {
                        IsActive = true,
                        GlyphStart = _glyphCursor,
                        InputRunIndex = span.InputRunIndex,
                        Font = glyph.ResolvedFont,
                        IsSynthesized = span.IsSynthesized,
                        TextStart = span.TextStart,
                        TextLength = span.TextLength,
                        StartX = gx,
                        EndX = gx + glyph.Advance
                    };
                }

                batch.GlyphCount++;
                _glyphCursor++;
            }

            FlushBatch(lineRunStart, in line, ref batch);
        }

        private void FlushBatch(int lineRunStart, in TextLine line, ref TextRunBatch batch) {
            if (!batch.IsActive)
                return;
            var style = _inputRuns[batch.InputRunIndex].Style;
            var flags = float.IsFinite(style.LetterSpacing) && style.LetterSpacing != 0f
                ? PositionedRunFlags.HasLetterSpacing
                : PositionedRunFlags.None;
            if (batch.IsSynthesized)
                flags |= PositionedRunFlags.Synthesized;
            AppendRun(lineRunStart, new PositionedRun(
                TextStart: batch.TextStart,
                TextLength: batch.TextLength,
                GlyphStart: batch.GlyphStart,
                GlyphCount: batch.GlyphCount,
                Font: batch.Font,
                FontSize: style.FontSize,
                Color: style.Color,
                UserTag: style.UserTag,
                InlineObjectId: 0,
                X: batch.StartX,
                Top: line.Top,
                BaselineY: line.Baseline,
                Width: batch.EndX - batch.StartX,
                Height: line.Height,
                Flags: flags
            ));
            batch.IsActive = false;
        }
    }

    private struct TextRunBatch {
        public int GlyphStart;
        public int GlyphCount;
        public int InputRunIndex;
        public int TextStart;
        public int TextLength;
        public FontId Font;
        public float StartX;
        public float EndX;
        public bool IsActive;
        public bool IsSynthesized;
    }

    /// <summary>
    /// Merges adjacent decoration spans sharing color, Y, and thickness across spaces, tabs, and fallback font switches.
    /// </summary>
    private ref struct DecorationBand(TextDecorations kind, ref ValueBuffer<DecorationSegment> output) {
        private readonly ref ValueBuffer<DecorationSegment> _output = ref output;
        private TextColor _color;
        private float _startX, _endX, _y, _thickness;
        private bool _active;

        public void Feed(float x0, float x1, float baseline, in TextStyle style, in ResolvedRunMetrics rm) {
            if ((style.Decorations & kind) == 0) {
                Flush();
                return;
            }

            var isUnderline = kind == TextDecorations.Underline;
            var thickness = isUnderline ? rm.UnderlineThickness : rm.StrikethroughThickness;
            var pos = isUnderline ? rm.UnderlinePos : rm.StrikethroughPos;
            var y = baseline - pos - thickness * 0.5f;
            if (_active && _color == style.Color && NearlyEquals(_y, y) && NearlyEquals(_thickness, thickness)) {
                _endX = MathF.Max(_endX, x1);
                return;
            }

            Flush();
            _active = true;
            _color = style.Color;
            _startX = x0;
            _endX = x1;
            _y = y;
            _thickness = thickness;
        }

        public void Flush() {
            if (!_active)
                return;
            if (_endX > _startX)
                _output.Add(new DecorationSegment(kind, _color, _startX, _y, _endX - _startX, _thickness));
            _active = false;
        }
    }
}
