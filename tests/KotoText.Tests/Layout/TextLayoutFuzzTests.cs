using System.Text;
using KotoText.Tests.TestSupport;

namespace KotoText.Tests.Layout;

public sealed class TextLayoutFuzzTests {
    private const float Eps = 1e-3f;

    private static readonly float[] LetterSpacings = [-12f, -6f, -2f, 0f, 0f, 0f, 1f, 4f, float.NaN];
    private static readonly float[] MaxWidths = [0f, 5f, 15f, 35f, 65f, 110f, float.PositiveInfinity, -5f, float.NaN];
    private static readonly float[] MaxHeights = [0f, 10f, 18f, 36f, 72f, float.PositiveInfinity, float.NaN];
    private static readonly float[] LineHeightMultipliers = [-1f, 0f, 0.5f, 1f, 1f, 1f, 1.5f, float.NaN, float.PositiveInfinity];
    private static readonly float[] LineSpacings = [-20f, -4f, 0f, 0f, 0f, 4f, float.NaN, float.NegativeInfinity];
    private static readonly float[] InlineDims = [0f, 12f, 26f, -5f, float.NaN, float.PositiveInfinity];
    private static readonly float[] CaretWidths = [-2f, 0f, 1f, 2.5f, float.NaN, float.PositiveInfinity];
    private static readonly int[] MaxLineLimits = [0, 0, 1, 2, 4];
    private static readonly string?[] Ellipses = ["…", "...", "e\u0301.", "", null];
    private static readonly TextWrapping[] Wrappings = [TextWrapping.Wrap, TextWrapping.WrapWithOverflow, TextWrapping.NoWrap];
    private static readonly TextOverflow[] Overflows = [TextOverflow.Clip, TextOverflow.Ellipsis];
    private static readonly TextHorizontalAlignment[] HAligns = [TextHorizontalAlignment.Left, TextHorizontalAlignment.Center, TextHorizontalAlignment.Right];
    private static readonly TextVerticalAlignment[] VAligns = [TextVerticalAlignment.Top, TextVerticalAlignment.Center, TextVerticalAlignment.Bottom];

    [Fact]
    public void SingleStyle_RandomLayoutAndQueries() {
        // Fuzzes single-style wrapping, truncation, alignment, and geometry queries.
        var iterations = FuzzSupport.GetIterations(250);
        var rng = FuzzSupport.CreateRandom(salt: 201);
        var kerning = new Dictionary<(uint, int), float> { [('A', 'V')] = -3f, [('W', 'a')] = -4f, [('T', '.')] = -4f };
        var provider = new MockFontProvider(
            defaultAdvance: 10f,
            wideAdvance: 20f,
            spaceAdvance: 8f,
            tabAdvance: 32f,
            customAdvances: new Dictionary<int, float> { ['.'] = 3f },
            kerningPairs: kerning,
            enableCjkEmojiFallback: true,
            scaleWithFontSize: true
        );
        var layout = new TextLayout();
        Span<TextRect> selBuf = stackalloc TextRect[32];
        Span<TextRect> revSelBuf = stackalloc TextRect[32];

        for (var iter = 0; iter < iterations; iter++) {
            var text = FuzzSupport.NextLayoutText(rng, 0, 26);
            var style = new TextStyle(
                Font: FontId.Default,
                FontSize: rng.Next(3) switch { 0 => 12f, 1 => 16f, _ => 24f },
                Color: new TextColor(255, 255, 255, 255),
                Decorations: (TextDecorations)rng.Next(4),
                LetterSpacing: LetterSpacings[rng.Next(LetterSpacings.Length)],
                UserTag: rng.Next(3)
            );
            var options = NextOptions(rng);
            var ctx = $"seed={FuzzSupport.BaseSeed} iter={iter} wrap={options.Wrapping} ovf={options.Overflow} maxW={options.MaxWidth} maxH={options.MaxHeight} maxL={options.MaxLines} ls={style.LetterSpacing} text=\"{FuzzSupport.EscapeForMessage(text)}\"";

            var prevVersion = layout.Version;
            layout.Build(text, in style, in options, in provider);
            Assert.Equal(prevVersion + 1, layout.Version);
            AssertLayoutInvariants(layout, in options, inlineIndices: [], rng, selBuf, revSelBuf, ctx);
        }
    }

    [Fact]
    public void RichTextAndInline_RandomLayoutAndQueries() {
        // Fuzzes multi-run rich text, inline objects, decorations, and geometry queries.
        var iterations = FuzzSupport.GetIterations(200);
        var rng = FuzzSupport.CreateRandom(salt: 202);
        var kerning = new Dictionary<(uint, int), float> { [('A', 'V')] = -3f, [('T', '.')] = -4f };
        var provider = new MockFontProvider(
            defaultAdvance: 10f,
            wideAdvance: 20f,
            spaceAdvance: 8f,
            tabAdvance: 32f,
            customAdvances: new Dictionary<int, float> { ['.'] = 3f },
            kerningPairs: kerning,
            enableCjkEmojiFallback: true,
            scaleWithFontSize: true
        );
        var builder = new TextLayoutBuilder();
        var layout = new TextLayout();
        var inlineIndices = new List<int>();
        Span<TextRect> selBuf = stackalloc TextRect[32];
        Span<TextRect> revSelBuf = stackalloc TextRect[32];

        for (var iter = 0; iter < iterations; iter++) {
            builder.Clear();
            inlineIndices.Clear();
            var segCount = rng.Next(0, 8);
            for (var s = 0; s < segCount; s++) {
                var style = new TextStyle(
                    Font: FontId.Default,
                    FontSize: rng.Next(3) switch { 0 => 12f, 1 => 16f, _ => 28f },
                    Color: new TextColor((byte)(100 + s * 20), 200, 255, 255),
                    Decorations: (TextDecorations)rng.Next(4),
                    LetterSpacing: LetterSpacings[rng.Next(LetterSpacings.Length)],
                    UserTag: s + 1
                );
                if (rng.Next(4) == 0) {
                    var w = InlineDims[rng.Next(InlineDims.Length)];
                    var h = InlineDims[rng.Next(InlineDims.Length)];
                    var baseline = rng.Next(6) == 0 ? float.NaN : rng.Next(-4, 8);
                    var align = (InlineVerticalAlignment)rng.Next(4);
                    inlineIndices.Add(builder.Length);
                    builder.AppendInline(
                        new InlineObject(Id: s + 1, Width: w, Height: h, BaselineOffset: baseline, Alignment: align),
                        in style
                    );
                } else {
                    builder.Append(FuzzSupport.NextLayoutText(rng, 1, 6), in style);
                }
            }

            var options = NextOptions(rng);
            var ctx = $"seed={FuzzSupport.BaseSeed} iter={iter} wrap={options.Wrapping} ovf={options.Overflow} maxW={options.MaxWidth} maxH={options.MaxHeight} maxL={options.MaxLines} text=\"{FuzzSupport.EscapeForMessage(builder.Text)}\"";

            var prevVersion = layout.Version;
            layout.Build(builder, in options, in provider);
            Assert.Equal(prevVersion + 1, layout.Version);
            AssertLayoutInvariants(layout, in options, inlineIndices, rng, selBuf, revSelBuf, ctx);
        }
    }

    private static TextLayoutOptions NextOptions(Random rng) => new(
        MaxWidth: MaxWidths[rng.Next(MaxWidths.Length)],
        MaxHeight: MaxHeights[rng.Next(MaxHeights.Length)],
        MaxLines: MaxLineLimits[rng.Next(MaxLineLimits.Length)],
        LineHeightMultiplier: LineHeightMultipliers[rng.Next(LineHeightMultipliers.Length)],
        LineSpacing: LineSpacings[rng.Next(LineSpacings.Length)],
        HorizontalAlignment: HAligns[rng.Next(HAligns.Length)],
        VerticalAlignment: VAligns[rng.Next(VAligns.Length)],
        Wrapping: Wrappings[rng.Next(Wrappings.Length)],
        Overflow: Overflows[rng.Next(Overflows.Length)],
        EllipsisText: Ellipses[rng.Next(Ellipses.Length)]
    );

    private static void AssertLayoutInvariants(
        TextLayout layout,
        in TextLayoutOptions options,
        IReadOnlyList<int> inlineIndices,
        Random rng,
        Span<TextRect> selBuf,
        Span<TextRect> revSelBuf,
        string ctx
    ) {
        var boundaries = FuzzSupport.CollectClusterBoundaries(layout.LogicalText, inlineIndices);
        var checker = new LayoutInvariantChecker(layout, options, boundaries, ctx);
        checker.Verify(rng, selBuf, revSelBuf);
    }

    private ref struct LayoutInvariantChecker(
        TextLayout layout,
        TextLayoutOptions options,
        HashSet<int> clusterBoundaries,
        string ctx
    ) {
        private readonly float _safeMaxW = float.IsNaN(options.MaxWidth) ? float.PositiveInfinity : MathF.Max(0f, options.MaxWidth);
        private readonly float _safeMaxH = float.IsNaN(options.MaxHeight) ? float.PositiveInfinity : MathF.Max(0f, options.MaxHeight);
        private readonly float _safeLineSpacing = float.IsFinite(options.LineSpacing) ? options.LineSpacing : 0f;
        private int _prevClusterEnd;
        private int _prevRunEnd;
        private int _prevGlyphEnd;

        public void Verify(Random rng, Span<TextRect> selBuf, Span<TextRect> revSelBuf) {
            Assert.True(float.IsFinite(layout.Bounds.Width) && layout.Bounds.Width >= 0f, $"Invalid Bounds.Width ({ctx})");
            Assert.True(float.IsFinite(layout.Bounds.Height) && layout.Bounds.Height >= 0f, $"Invalid Bounds.Height ({ctx})");

            AssertTopLevelLimits();

            var lines = layout.Lines;
            var maxLineWidth = 0f;
            var maxLineBottom = float.NegativeInfinity;
            for (var li = 0; li < lines.Length; li++) {
                ref readonly var line = ref lines[li];
                AssertLineMetrics(in line, li);
                maxLineWidth = MathF.Max(maxLineWidth, line.Width);
                maxLineBottom = MathF.Max(maxLineBottom, line.Top + line.Height);

                AssertClusterInvariants(in line, li);
                AssertLineRuns(in line, li);
            }

            Assert.Equal(layout.Clusters.Length, _prevClusterEnd);
            Assert.Equal(layout.Runs.Length, _prevRunEnd);
            Assert.Equal(layout.Glyphs.Length, _prevGlyphEnd);
            AssertBlockBounds(maxLineWidth, maxLineBottom);
            AssertDecorations();
            AssertQueryInvariants(rng, selBuf, revSelBuf);
        }

        private readonly void AssertBlockBounds(float maxLineWidth, float maxLineBottom) {
            var lines = layout.Lines;
            if (lines.IsEmpty)
                return;
            Assert.True(MathF.Abs(layout.Bounds.Width - maxLineWidth) <= Eps, $"Bounds.Width {layout.Bounds.Width} != max line width {maxLineWidth} ({ctx})");
            var expectedBlockHeight = maxLineBottom - lines[0].Top;
            Assert.True(MathF.Abs(layout.Bounds.Height - expectedBlockHeight) <= Eps, $"Bounds.Height {layout.Bounds.Height} != block height {expectedBlockHeight} ({ctx})");
            if (!layout.IsTruncated) {
                ref readonly var lastLine = ref lines[^1];
                Assert.Equal(layout.LogicalText.Length, lastLine.TextStart + lastLine.TextLength);
            }
        }

        private void AssertClusterInvariants(in TextLine line, int lineIndex) {
            var clusters = layout.Clusters;
            Assert.True(
                line.ClusterStart == _prevClusterEnd && line.ClusterStart + line.ClusterCount <= clusters.Length,
                $"Invalid cluster slice on line {lineIndex} ({ctx})"
            );
            _prevClusterEnd = line.ClusterStart + line.ClusterCount;
            var expectedChar = line.TextStart;
            var prevClusterX = float.NegativeInfinity;
            for (var ci = 0; ci < line.ClusterCount; ci++) {
                ref readonly var cl = ref clusters[line.ClusterStart + ci];
                Assert.True(cl.LineIndex == lineIndex, $"Cluster LineIndex {cl.LineIndex} != {lineIndex} ({ctx})");
                Assert.True(float.IsFinite(cl.X) && float.IsFinite(cl.Width) && cl.Width >= -Eps, $"Invalid cluster metrics ({ctx})");
                Assert.True(cl.X >= prevClusterX - Eps, $"Non-monotonic Cluster.X on line {lineIndex}: {cl.X} < {prevClusterX} ({ctx})");
                Assert.True(
                    cl.CharIndex == expectedChar && cl.CharLength > 0 && cl.CharIndex + cl.CharLength <= line.TextStart + line.TextLength,
                    $"Non-contiguous or out-of-range cluster char span [{cl.CharIndex}..{cl.CharIndex + cl.CharLength}) expected {expectedChar} ({ctx})"
                );
                Assert.True(
                    clusterBoundaries.Contains(cl.CharIndex) && clusterBoundaries.Contains(cl.CharIndex + cl.CharLength),
                    $"Cluster [{cl.CharIndex}..{cl.CharIndex + cl.CharLength}) split grapheme cluster ({ctx})"
                );

                expectedChar += cl.CharLength;
                prevClusterX = cl.X;
            }

            Assert.True(
                expectedChar == line.TextStart + line.TextLength,
                $"Line {lineIndex} clusters ended at {expectedChar} != line end {line.TextStart + line.TextLength} ({ctx})"
            );
        }

        private readonly void AssertDecorations() {
            foreach (ref readonly var d in layout.Decorations) {
                Assert.True(
                    float.IsFinite(d.X) && float.IsFinite(d.Y) && float.IsFinite(d.Width) && float.IsFinite(d.Thickness)
                    && d is { Width: > 0f, Thickness: > 0f },
                    $"Invalid decoration segment ({ctx})"
                );
            }
        }

        private readonly void AssertLineMetrics(in TextLine line, int lineIndex) {
            var lines = layout.Lines;
            var text = layout.LogicalText;
            Assert.True(
                float.IsFinite(line.X) && float.IsFinite(line.Top) && float.IsFinite(line.Baseline)
                && float.IsFinite(line.Height) && line.Height >= 1f - Eps
                && float.IsFinite(line.Width) && line.Width >= -Eps
                && float.IsFinite(line.FullWidth) && line.FullWidth >= line.Width - Eps,
                $"Invalid line[{lineIndex}] metrics ({ctx})"
            );
            Assert.True(
                line is { TextStart: >= 0, TextLength: >= 0, TrimmedTextLength: >= 0 }
                && line.TrimmedTextLength <= line.TextLength
                && line.TextStart + line.TextLength <= text.Length,
                $"Invalid line[{lineIndex}] text slice ({ctx})"
            );
            if (lineIndex == 0) {
                Assert.Equal(0, line.TextStart);
            } else {
                ref readonly var prevLine = ref lines[lineIndex - 1];
                Assert.True(
                    line.TextStart == prevLine.TextStart + prevLine.TextLength,
                    $"Non-contiguous line text range between line {lineIndex - 1} and {lineIndex} ({ctx})"
                );
                var expectedTop = prevLine.Top + MathF.Max(1f, prevLine.Height + _safeLineSpacing);
                Assert.True(
                    MathF.Abs(line.Top - expectedTop) <= Eps,
                    $"Unexpected line vertical step between line {lineIndex - 1} and {lineIndex}: {line.Top} != {expectedTop} ({ctx})"
                );
            }

            if (lineIndex == lines.Length - 1
                && layout.IsTruncated
                && options.Overflow == TextOverflow.Ellipsis
                && !string.IsNullOrEmpty(options.EllipsisText)
                && float.IsFinite(_safeMaxW)) {
                Assert.True(line.Width <= _safeMaxW + Eps, $"Ellipsized last line width {line.Width} > MaxWidth {_safeMaxW} ({ctx})");
            }
        }

        private void AssertLineRuns(in TextLine line, int lineIndex) {
            var runs = layout.Runs;
            var glyphs = layout.Glyphs;
            var text = layout.LogicalText;

            Assert.True(
                line.RunStart == _prevRunEnd && line.RunStart + line.RunCount <= runs.Length,
                $"Invalid run slice on line {lineIndex} ({ctx})"
            );
            _prevRunEnd = line.RunStart + line.RunCount;
            var seenSynthesized = false;
            StringBuilder? synthText = null;
            for (var ri = 0; ri < line.RunCount; ri++) {
                ref readonly var run = ref runs[line.RunStart + ri];
                Assert.True(
                    float.IsFinite(run.X) && float.IsFinite(run.Top) && float.IsFinite(run.BaselineY)
                    && float.IsFinite(run.Width) && run.Width >= -Eps
                    && float.IsFinite(run.Height) && run.Height >= -Eps
                    && MathF.Abs(run.BaselineY - line.Baseline) <= Eps
                    && run.X >= line.X - Eps
                    && run.X + run.Width <= line.X + line.FullWidth + Eps,
                    $"Invalid run metrics on line {lineIndex} ({ctx})"
                );
                if (run.IsInlineObject) {
                    Assert.False(seenSynthesized, $"Inline run appeared after synthesized ellipsis on line {lineIndex} ({ctx})");
                    Assert.True(
                        run.GlyphStart >= 0 && run.GlyphStart <= glyphs.Length,
                        $"Inline run GlyphStart {run.GlyphStart} out of range [0..{glyphs.Length}] on line {lineIndex} ({ctx})"
                    );
                    Assert.Equal(0, run.GlyphCount);
                    Assert.Equal(1, run.TextLength);
                    Assert.NotEqual(0, run.InlineObjectId);
                    Assert.Equal('\uFFFC', text[run.TextStart]);
                    Assert.True(layout.GetRunText(in run).IsEmpty, $"Inline run returned non-empty GetRunText ({ctx})");
                } else {
                    AssertTextRunInvariants(in line, lineIndex, in run, ref seenSynthesized, ref synthText);
                }
            }

            if (synthText is not null)
                Assert.Equal(options.EllipsisText, synthText.ToString());
        }

        private readonly void AssertQueryInvariants(Random rng, Span<TextRect> selBuf, Span<TextRect> revSelBuf) {
            var text = layout.LogicalText;
            var lines = layout.Lines;

            ReadOnlySpan<(float X, float Y)> probePoints = [
                (-50f, -50f),
                (0f, 0f),
                (layout.Bounds.Width * 0.5f, layout.Bounds.Height * 0.5f),
                (layout.Bounds.Width + 50f, layout.Bounds.Height + 50f),
                (float.NaN, 0f),
                (0f, float.NaN)
            ];
            foreach (var (px, py) in probePoints) {
                var hit = layout.HitTest(px, py);
                Assert.True(hit.CharIndex >= 0 && hit.CharIndex <= text.Length, $"HitTest CharIndex out of range ({ctx})");
                if (lines.IsEmpty)
                    Assert.Equal(-1, hit.LineIndex);
                else
                    Assert.True(hit.LineIndex >= 0 && hit.LineIndex < lines.Length, $"HitTest LineIndex out of range ({ctx})");
                Assert.True(clusterBoundaries.Contains(hit.CharIndex), $"HitTest split grapheme cluster at {hit.CharIndex} ({ctx})");
            }

            for (var k = 0; k < 6; k++) {
                var idx = k switch { 0 => -3, 1 => 0, 2 => text.Length, 3 => text.Length + 3, _ => rng.Next(0, text.Length + 1) };
                var caretWidth = CaretWidths[rng.Next(CaretWidths.Length)];
                var caret = layout.GetCaretRect(idx, k % 2 == 0 ? CaretAffinity.Downstream : CaretAffinity.Upstream, caretWidth);
                Assert.True(
                    float.IsFinite(caret.X) && float.IsFinite(caret.Y)
                    && float.IsFinite(caret.Width) && caret.Width >= 0f
                    && float.IsFinite(caret.Height) && caret.Height >= 0f,
                    $"Invalid caret rect for idx={idx} caretWidth={caretWidth} ({ctx})"
                );
            }

            Span<TextRect> tiny = stackalloc TextRect[1];
            for (var k = 0; k < 4; k++) {
                var a = rng.Next(-2, text.Length + 3);
                var b = rng.Next(-2, text.Length + 3);
                var written = layout.GetSelectionRects(a, b, selBuf);
                var revWritten = layout.GetSelectionRects(b, a, revSelBuf);
                Assert.Equal(written, revWritten);
                Assert.True(written >= 0 && written <= Math.Min(lines.Length, selBuf.Length), $"Invalid selection rect count {written} ({ctx})");
                for (var r = 0; r < written; r++) {
                    var rect = selBuf[r];
                    Assert.Equal(rect, revSelBuf[r]);
                    Assert.True(
                        float.IsFinite(rect.X) && float.IsFinite(rect.Y)
                        && float.IsFinite(rect.Width) && rect.Width >= 0f
                        && float.IsFinite(rect.Height) && rect.Height >= 0f,
                        $"Invalid selection rect[{r}] ({ctx})"
                    );
                }

                Assert.Equal(0, layout.GetSelectionRects(a, b, Span<TextRect>.Empty));
                var tinyWritten = layout.GetSelectionRects(a, b, tiny);
                Assert.Equal(Math.Min(written, 1), tinyWritten);
                if (tinyWritten == 1)
                    Assert.Equal(selBuf[0], tiny[0]);
            }
        }

        private void AssertTextRunInvariants(
            in TextLine line,
            int lineIndex,
            in PositionedRun run,
            ref bool seenSynthesized,
            ref StringBuilder? synthText
        ) {
            var glyphs = layout.Glyphs;
            var text = layout.LogicalText;

            Assert.True(
                run.GlyphStart == _prevGlyphEnd && run.GlyphCount > 0
                && run.GlyphStart + run.GlyphCount <= glyphs.Length && run.TextLength > 0,
                $"Invalid text run glyph slice on line {lineIndex} ({ctx})"
            );
            Assert.True(
                MathF.Abs(run.Top - line.Top) <= Eps && MathF.Abs(run.Height - line.Height) <= Eps,
                $"Text run vertical bounds mismatch line {lineIndex} ({ctx})"
            );
            var runText = layout.GetRunText(in run);
            Assert.Equal(run.TextLength, runText.Length);
            if (run.IsSynthesized) {
                seenSynthesized = true;
                Assert.True(
                    lineIndex == layout.Lines.Length - 1 && layout.IsTruncated && options.Overflow is TextOverflow.Ellipsis,
                    $"Unexpected synthesized run on line {lineIndex} ({ctx})"
                );
                synthText ??= new StringBuilder();
                synthText.Append(runText);
            } else {
                Assert.False(seenSynthesized, $"Logical run appeared after synthesized ellipsis on line {lineIndex} ({ctx})");
                Assert.True(
                    run.TextStart >= line.TextStart && run.TextStart + run.TextLength <= line.TextStart + line.TextLength,
                    $"Logical run text range [{run.TextStart}..{run.TextStart + run.TextLength}) outside line {lineIndex} ({ctx})"
                );
                Assert.True(runText.SequenceEqual(text.Slice(run.TextStart, run.TextLength)), $"GetRunText mismatch LogicalText ({ctx})");
            }

            foreach (ref readonly var g in glyphs.Slice(run.GlyphStart, run.GlyphCount)) {
                Assert.True(
                    float.IsFinite(g.X) && float.IsFinite(g.BaselineY) && float.IsFinite(g.Advance) && g.Advance >= -Eps,
                    $"Invalid glyph metrics on line {lineIndex} ({ctx})"
                );
                Assert.True(g.ResolvedFont == run.Font, $"Glyph font mismatch run font on line {lineIndex} ({ctx})");
                Assert.True(MathF.Abs(g.BaselineY - run.BaselineY) <= Eps, $"Glyph baseline mismatch run on line {lineIndex} ({ctx})");
                Assert.True(
                    g.X >= run.X - Eps && g.X + g.Advance <= run.X + run.Width + Eps,
                    $"Glyph [{g.X}..{g.X + g.Advance}] outside run [{run.X}..{run.X + run.Width}] on line {lineIndex} ({ctx})"
                );
                if (run.IsSynthesized) {
                    Assert.True(
                        g.CharIndex == line.TextStart + line.TrimmedTextLength,
                        $"Synthesized glyph CharIndex {g.CharIndex} != truncate index ({ctx})"
                    );
                } else {
                    Assert.True(
                        g.CharIndex >= line.TextStart && g.CharIndex < line.TextStart + line.TextLength
                        && clusterBoundaries.Contains(g.CharIndex),
                        $"Logical glyph CharIndex {g.CharIndex} invalid or off cluster boundary ({ctx})"
                    );
                }
            }

            _prevGlyphEnd += run.GlyphCount;
        }

        private readonly void AssertTopLevelLimits() {
            var lines = layout.Lines;
            if (options.MaxLines > 0)
                Assert.True(lines.Length <= options.MaxLines, $"Line count {lines.Length} > MaxLines {options.MaxLines} ({ctx})");
            if (float.IsFinite(_safeMaxH) && lines.Length > 0)
                Assert.True(layout.Bounds.Height <= _safeMaxH + Eps, $"Bounds.Height {layout.Bounds.Height} > MaxHeight {_safeMaxH} ({ctx})");
            if (!float.IsFinite(_safeMaxW) && !float.IsFinite(_safeMaxH) && options.MaxLines <= 0)
                Assert.False(layout.IsTruncated, $"Unconstrained layout unexpectedly marked truncated ({ctx})");

            if (lines.IsEmpty) {
                Assert.Equal(default, layout.Bounds);
                Assert.True(
                    layout.Clusters.IsEmpty && layout.Runs.IsEmpty && layout.Glyphs.IsEmpty && layout.Decorations.IsEmpty,
                    $"Non-empty geometry on 0-line layout ({ctx})"
                );
                if (!layout.LogicalText.IsEmpty)
                    Assert.True(layout.IsTruncated, $"Non-empty text produced 0 lines without IsTruncated ({ctx})");
            }
        }
    }
}
