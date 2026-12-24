using KotoText.Tests.TestSupport;

namespace KotoText.Tests.Layout;

public sealed class TextLayoutQueryTests {
    private static readonly TextStyle White16 = new(FontId.Default, 16f, new TextColor(255, 255, 255, 255));
    private static readonly TextStyle Link16 = White16 with { UserTag = 77, Decorations = TextDecorations.Underline };
    private static readonly TextStyle Big32 = White16 with { FontSize = 32f };

    [Fact]
    public void HitTest_EmptyLayout_ReturnsSentinelOutsideResult() {
        var layout = new TextLayout();
        Assert.Equal(new HitTestResult(0, -1, 0, CaretAffinity.Downstream, false), layout.HitTest(10f, 10f));

        var provider = new MockFontProvider();
        layout.Build(ReadOnlySpan<char>.Empty, in White16, in TextLayoutOptions.Default, in provider);
        Assert.Equal(new HitTestResult(0, -1, 0, CaretAffinity.Downstream, false), layout.HitTest(0f, 0f));
    }

    [Fact]
    public void HitTest_VerticalClampingAndVariableLineHeights_SelectCorrectLine() {
        var provider = new MockFontProvider(defaultAdvance: 10f, scaleWithFontSize: true);
        // Line 0: 16px (Y: 0..18), Line 1: 32px (Y: 18..54)
        var builder = new TextLayoutBuilder()
            .Append("ab\n", in White16)
            .Append("cd", in Big32);
        var layout = new TextLayout();
        layout.Build(builder, in TextLayoutOptions.Default, in provider);

        var above = layout.HitTest(5f, -10f);
        Assert.Equal(0, above.LineIndex);
        Assert.False(above.IsInsideText);

        var onLine0 = layout.HitTest(5f, 10f);
        Assert.Equal(0, onLine0.LineIndex);
        Assert.True(onLine0.IsInsideText);

        var onLine1 = layout.HitTest(5f, 40f);
        Assert.Equal(1, onLine1.LineIndex);
        Assert.True(onLine1.IsInsideText);

        var below = layout.HitTest(5f, 100f);
        Assert.Equal(1, below.LineIndex);
        Assert.False(below.IsInsideText);
    }

    [Fact]
    public void HitTest_MidpointSnapping_AndHardBreakEndDoesNotJumpToNextLine() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var layout = new TextLayout();
        layout.Build("abc\ndef", in White16, in TextLayoutOptions.Default, in provider);

        // Left half of 'a' (0..10) -> index 0; right half -> index 1
        Assert.Equal(0, layout.HitTest(4.9f, 5f).CharIndex);
        Assert.Equal(1, layout.HitTest(5.0f, 5f).CharIndex);
        Assert.Equal(2, layout.HitTest(19.9f, 5f).CharIndex);

        // Clicking far right on line 0 must stop before '\n' (index 3), NOT jump to line 1 (index 4)
        var rightOfLine0 = layout.HitTest(100f, 5f);
        Assert.Equal(3, rightOfLine0.CharIndex);
        Assert.Equal(0, rightOfLine0.LineIndex);
        Assert.Equal(CaretAffinity.Downstream, rightOfLine0.Affinity);
        Assert.False(rightOfLine0.IsInsideText);

        // Clicking left of line 1 lands at index 4
        var leftOfLine1 = layout.HitTest(-5f, 20f);
        Assert.Equal(4, leftOfLine1.CharIndex);
        Assert.Equal(1, leftOfLine1.LineIndex);
        Assert.False(leftOfLine1.IsInsideText);
    }

    [Fact]
    public void HitTest_SoftWrapEnd_ReturnsUpstreamAffinity() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var options = new TextLayoutOptions(MaxWidth: 60f);
        var layout = new TextLayout();
        layout.Build("Hello world", in White16, in options, in provider);

        // Line 0: "Hello " (0..6), Line 1: "world" (6..11)
        var endOfLine0 = layout.HitTest(90f, 5f);
        Assert.Equal(6, endOfLine0.CharIndex);
        Assert.Equal(0, endOfLine0.LineIndex);
        Assert.Equal(CaretAffinity.Upstream, endOfLine0.Affinity);
        Assert.False(endOfLine0.IsInsideText);

        // Trailing half of last cluster (' ', X=50..60) on line 0 also snaps to soft-wrap Upstream
        var rightHalfOfTrailingSpace = layout.HitTest(56f, 5f);
        Assert.Equal(6, rightHalfOfTrailingSpace.CharIndex);
        Assert.Equal(CaretAffinity.Upstream, rightHalfOfTrailingSpace.Affinity);

        var startOfLine1 = layout.HitTest(2f, 22f);
        Assert.Equal(6, startOfLine1.CharIndex);
        Assert.Equal(1, startOfLine1.LineIndex);
        Assert.Equal(CaretAffinity.Downstream, startOfLine1.Affinity);
        Assert.True(startOfLine1.IsInsideText);
    }

    [Fact]
    public void HitTest_UserTag_ReturnedInsideTextInlineAndEllipsisAndZeroOutside() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var iconTag = White16 with { UserTag = 99 };
        var builder = new TextLayoutBuilder()
            .Append("go ", in White16)
            .Append("link", in Link16)
            .AppendInline(new InlineObject(1, 20f, 16f), in iconTag);
        var layout = new TextLayout();
        layout.Build(builder, in TextLayoutOptions.Default, in provider);

        Assert.Equal(new HitTestResult(1, 0, 0, CaretAffinity.Downstream, true), layout.HitTest(12f, 5f));

        var hitLink = layout.HitTest(45f, 5f);
        Assert.True(hitLink.IsInsideText);
        Assert.Equal(77, hitLink.UserTag);

        var hitIcon = layout.HitTest(80f, 5f);
        Assert.True(hitIcon.IsInsideText);
        Assert.Equal(99, hitIcon.UserTag);

        // Blank area right of line must NOT trigger link/icon UserTag
        var hitMargin = layout.HitTest(120f, 5f);
        Assert.False(hitMargin.IsInsideText);
        Assert.Equal(0, hitMargin.UserTag);

        // Synthesized ellipsis inherits its run's UserTag when hit inside ellipsis bounds
        var ellipsisBuilder = new TextLayoutBuilder().Append("Hello world", in Link16);
        var ellipsisOpts = new TextLayoutOptions(MaxWidth: 60f, MaxLines: 1, Overflow: TextOverflow.Ellipsis);
        layout.Build(ellipsisBuilder, in ellipsisOpts, in provider);

        var hitEllipsis = layout.HitTest(55f, 5f);
        Assert.True(hitEllipsis.IsInsideText);
        Assert.Equal(5, hitEllipsis.CharIndex);
        Assert.Equal(77, hitEllipsis.UserTag);

        var pastEllipsis = layout.HitTest(75f, 5f);
        Assert.False(pastEllipsis.IsInsideText);
        Assert.Equal(0, pastEllipsis.UserTag);

        // Overlapping narrower run inside a wider run must still resolve the enclosing run's UserTag on exposed area
        var dotProvider = new MockFontProvider(
            defaultAdvance: 10f,
            customAdvances: new Dictionary<int, float> { ['.'] = 3f }
        );
        var overlapBuilder = new TextLayoutBuilder()
            .AppendInline(new InlineObject(1, 23f, 20f), White16 with { LetterSpacing = -15f, UserTag = 42 })
            .Append("\nNext", in White16);
        var overlapOpts = new TextLayoutOptions(MaxLines: 1, Overflow: TextOverflow.Ellipsis, EllipsisText: "...");
        layout.Build(overlapBuilder, in overlapOpts, in dotProvider);

        var hitEnclosing = layout.HitTest(15f, 10f);
        Assert.True(hitEnclosing.IsInsideText);
        Assert.Equal(42, hitEnclosing.UserTag);
    }

    [Fact]
    public void HitTest_UserTag_ResolvesCorrectlyWhenFallbackMarkCreatesNonMonotonicRuns() {
        var provider = new MockFontProvider(
            defaultAdvance: 10f,
            wideAdvance: 20f,
            enableCjkEmojiFallback: true
        );
        // '中' resolves in fallback Font(1) [0..20], '\u0301' stays in Font(0) at X=20 (W=0),
        // and negative LetterSpacing places "LINK" (Tag=77) at [16..56], producing non-monotonic Run.X [0, 20, 16].
        var negPrefix = White16 with { LetterSpacing = -4f, UserTag = 1 };
        var builder = new TextLayoutBuilder()
            .Append("中\u0301", in negPrefix)
            .Append("LINK", in Link16);
        var layout = new TextLayout();
        layout.Build(builder, in TextLayoutOptions.Default, in provider);

        Assert.Equal(3, layout.Runs.Length);
        Assert.Equal([0f, 20f, 16f], layout.Runs.ToArray().Select(static r => r.X).ToArray());

        var hitOverlap = layout.HitTest(18f, 9f);
        Assert.True(hitOverlap.IsInsideText);
        Assert.Equal(77, hitOverlap.UserTag);

        var hitRight = layout.HitTest(25f, 9f);
        Assert.True(hitRight.IsInsideText);
        Assert.Equal(77, hitRight.UserTag);

        var hitPrefix = layout.HitTest(10f, 9f);
        Assert.True(hitPrefix.IsInsideText);
        Assert.Equal(1, hitPrefix.UserTag);
    }

    [Fact]
    public void HitTest_MultiCodeUnitCluster_SnapsToClusterBoundariesOnly() {
        var provider = new MockFontProvider(defaultAdvance: 10f, wideAdvance: 20f);
        var layout = new TextLayout();
        // "e\u0301" (0..2, width 10), "🇯🇵" (2..6, width 40)
        layout.Build("e\u0301🇯🇵", in White16, in TextLayoutOptions.Default, in provider);

        Assert.Equal(0, layout.HitTest(3f, 5f).CharIndex);
        Assert.Equal(2, layout.HitTest(8f, 5f).CharIndex);
        Assert.Equal(2, layout.HitTest(20f, 5f).CharIndex);
        Assert.Equal(6, layout.HitTest(40f, 5f).CharIndex);
    }

    [Fact]
    public void HitTest_NaNCoordinates_ClampDeterministicallyAndNeverReportInside() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var layout = new TextLayout();
        var bottomOpts = new TextLayoutOptions(MaxHeight: 100f, VerticalAlignment: TextVerticalAlignment.Bottom);
        layout.Build("Hello", in Link16, in bottomOpts, in provider);

        var nanY = layout.HitTest(5f, float.NaN);
        Assert.Equal(0, nanY.LineIndex);
        Assert.False(nanY.IsInsideText);
        Assert.Equal(0, nanY.UserTag);

        var nanX = layout.HitTest(float.NaN, 90f);
        Assert.Equal(0, nanX.CharIndex);
        Assert.Equal(0, nanX.LineIndex);
        Assert.False(nanX.IsInsideText);
        Assert.Equal(0, nanX.UserTag);

        layout.Build("Hello", in Link16, in TextLayoutOptions.Default, in provider);
        var nanXAtOrigin = layout.HitTest(float.NaN, 5f);
        Assert.Equal(0, nanXAtOrigin.CharIndex);
        Assert.False(nanXAtOrigin.IsInsideText);
        Assert.Equal(0, nanXAtOrigin.UserTag);

        var nanYAtOrigin = layout.HitTest(5f, float.NaN);
        Assert.False(nanYAtOrigin.IsInsideText);
        Assert.Equal(0, nanYAtOrigin.UserTag);
    }

    [Fact]
    public void HitTestAndCaret_EllipsisOnlyLine_HitSynthesizedRunAndClampTruncatedIndex() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var options = new TextLayoutOptions(MaxWidth: 15f, MaxLines: 1, Overflow: TextOverflow.Ellipsis);
        var layout = new TextLayout();
        layout.Build("Hello world", in Link16, in options, in provider);

        Assert.Equal(0, layout.Lines[0].ClusterCount);
        Assert.Equal(10f, layout.Lines[0].Width);
        Assert.Equal(1, layout.Runs.Length);
        Assert.Equal("…", layout.GetRunText(in layout.Runs[0]).ToString());
        Assert.Equal(77, layout.Runs[0].UserTag);

        Assert.Equal(new HitTestResult(0, 0, 77, CaretAffinity.Downstream, true), layout.HitTest(5f, 5f));

        var outside = layout.HitTest(15f, 5f);
        Assert.False(outside.IsInsideText);
        Assert.Equal(0, outside.UserTag);

        Assert.Equal(0f, layout.GetCaretRect(0).X);
        Assert.Equal(10f, layout.GetCaretRect(5).X);
    }

    [Fact]
    public void GetCaretRect_EmptyText_RespectsLineHeightAndAlignmentAnchor() {
        var provider = new MockFontProvider(metrics: new FontMetrics(12f, -4f, 2f, 20f));
        var options = new TextLayoutOptions(
            MaxWidth: 100f,
            MaxHeight: 100f,
            HorizontalAlignment: TextHorizontalAlignment.Center,
            VerticalAlignment: TextVerticalAlignment.Center
        );
        var layout = new TextLayout();
        layout.Build(ReadOnlySpan<char>.Empty, in White16, in options, in provider);

        var caret = layout.GetCaretRect(0, CaretAffinity.Downstream, caretWidth: 2f);
        Assert.Equal(new TextRect(50f, 40f, 2f, 20f), caret);
    }

    [Fact]
    public void GetCaretRect_EmptyTextWithTightFontLineHeight_MatchesNonEmptyLineHeightAndAlignment() {
        var provider = new MockFontProvider(metrics: new FontMetrics(14f, -4f, 2f, 16f));
        var options = new TextLayoutOptions(
            MaxWidth: 100f,
            MaxHeight: 100f,
            VerticalAlignment: TextVerticalAlignment.Center
        );
        var layout = new TextLayout();

        layout.Build(ReadOnlySpan<char>.Empty, in White16, in options, in provider);
        var emptyCaret = layout.GetCaretRect(0);

        layout.Build("a", in White16, in options, in provider);
        var nonEmptyCaret = layout.GetCaretRect(0);

        Assert.Equal(40f, emptyCaret.Y);
        Assert.Equal(20f, emptyCaret.Height);
        Assert.Equal(emptyCaret.Y, nonEmptyCaret.Y);
        Assert.Equal(emptyCaret.Height, nonEmptyCaret.Height);
    }

    [Fact]
    public void GetCaretRect_SoftWrapVsHardBreak_DisambiguatesAffinityCorrectly() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var layout = new TextLayout();

        // Soft wrap: "Hello " (0..6, FullWidth=60) / "world" (6..11)
        var wrapOpts = new TextLayoutOptions(MaxWidth: 60f);
        layout.Build("Hello world", in White16, in wrapOpts, in provider);

        Assert.Equal(new TextRect(60f, 0f, 1f, 18f), layout.GetCaretRect(6, CaretAffinity.Upstream));
        Assert.Equal(new TextRect(0f, 18f, 1f, 18f), layout.GetCaretRect(6, CaretAffinity.Downstream));

        // Hard break: "ab\ncd\n" -> index 3 is after '\n', so Upstream must STILL stay at start of line 1
        layout.Build("ab\ncd\n", in White16, in TextLayoutOptions.Default, in provider);
        Assert.Equal(new TextRect(20f, 0f, 1f, 18f), layout.GetCaretRect(2, CaretAffinity.Downstream));
        Assert.Equal(new TextRect(0f, 18f, 1f, 18f), layout.GetCaretRect(3, CaretAffinity.Upstream));
        Assert.Equal(new TextRect(0f, 18f, 1f, 18f), layout.GetCaretRect(3, CaretAffinity.Downstream));
        // Trailing empty line after final '\n' at index 6
        Assert.Equal(new TextRect(0f, 36f, 1f, 18f), layout.GetCaretRect(6, CaretAffinity.Downstream));
    }

    [Fact]
    public void GetCaretRect_MidClusterAndOutOfRangeAndTruncatedIndices_ClampDeterministically() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var layout = new TextLayout();

        // Multi-code-unit cluster "e\u0301" (0..2, width 10)
        layout.Build("e\u0301a", in White16, in TextLayoutOptions.Default, in provider);
        Assert.Equal(0f, layout.GetCaretRect(-5).X);
        Assert.Equal(0f, layout.GetCaretRect(1, CaretAffinity.Downstream).X);
        Assert.Equal(10f, layout.GetCaretRect(1, CaretAffinity.Upstream).X);
        Assert.Equal(20f, layout.GetCaretRect(99).X);

        // Truncated with ellipsis ("Hello…" -> logical clusters end at 5, Width=60)
        var opts = new TextLayoutOptions(MaxWidth: 60f, MaxLines: 1, Overflow: TextOverflow.Ellipsis);
        layout.Build("Hello world", in White16, in opts, in provider);
        Assert.Equal(50f, layout.GetCaretRect(5).X);
        Assert.Equal(60f, layout.GetCaretRect(9).X);
    }

    [Fact]
    public void GetCaretRect_ClippedLineWithTrailingWhitespace_DoesNotJumpBackwards() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var layout = new TextLayout();

        var softWrapClip = new TextLayoutOptions(MaxWidth: 40f, MaxLines: 1, Overflow: TextOverflow.Clip);
        layout.Build("ab   cd", in White16, in softWrapClip, in provider);
        Assert.Equal(40f, layout.GetCaretRect(4).X);
        Assert.Equal(50f, layout.GetCaretRect(5).X);
        Assert.Equal(50f, layout.GetCaretRect(6).X);
        Assert.Equal(50f, layout.GetCaretRect(7).X);

        var hardBreakClip = new TextLayoutOptions(MaxLines: 1, Overflow: TextOverflow.Clip);
        layout.Build("ab   \ncd", in White16, in hardBreakClip, in provider);
        Assert.Equal(50f, layout.GetCaretRect(5).X);
        Assert.Equal(50f, layout.GetCaretRect(6).X);
        Assert.Equal(50f, layout.GetCaretRect(7).X);
        Assert.Equal(50f, layout.GetCaretRect(8).X);

        var rightAlignedClip = new TextLayoutOptions(
            MaxWidth: 100f,
            MaxLines: 1,
            HorizontalAlignment: TextHorizontalAlignment.Right,
            Overflow: TextOverflow.Clip
        );
        layout.Build("ab   \ncd", in White16, in rightAlignedClip, in provider);
        Assert.Equal(130f, layout.GetCaretRect(5).X);
        Assert.Equal(130f, layout.GetCaretRect(7).X);
    }

    [Fact]
    public void GetCaretRect_AlignedNonEmptyText_MatchesAlignedClusterPositions() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var layout = new TextLayout();

        var centerOpts = new TextLayoutOptions(MaxWidth: 100f, HorizontalAlignment: TextHorizontalAlignment.Center);
        layout.Build("ab", in White16, in centerOpts, in provider);
        Assert.Equal(40f, layout.GetCaretRect(0).X);
        Assert.Equal(50f, layout.GetCaretRect(1).X);
        Assert.Equal(60f, layout.GetCaretRect(2).X);

        var rightOpts = new TextLayoutOptions(MaxWidth: 100f, HorizontalAlignment: TextHorizontalAlignment.Right);
        layout.Build("ab", in White16, in rightOpts, in provider);
        Assert.Equal(80f, layout.GetCaretRect(0).X);
        Assert.Equal(90f, layout.GetCaretRect(1).X);
        Assert.Equal(100f, layout.GetCaretRect(2).X);
    }

    [Fact]
    public void GetSelectionRects_SingleLineAndReversedRange_NormalizeAndClamp() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var layout = new TextLayout();
        layout.Build("abcdef", in White16, in TextLayoutOptions.Default, in provider);

        Span<TextRect> forward = stackalloc TextRect[4];
        Span<TextRect> backward = stackalloc TextRect[4];

        var n1 = layout.GetSelectionRects(1, 4, forward);
        var n2 = layout.GetSelectionRects(4, 1, backward);

        Assert.Equal(1, n1);
        Assert.Equal(1, n2);
        Assert.Equal(new TextRect(10f, 0f, 30f, 18f), forward[0]);
        Assert.Equal(forward[0], backward[0]);

        // Empty selection returns 0
        Assert.Equal(0, layout.GetSelectionRects(2, 2, forward));
    }

    [Fact]
    public void GetSelectionRects_MultiLineHardBreaksAndEmptyLines_IncludeProportionalNewlineWidth() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var layout = new TextLayout();
        // Line 0: "ab\n" (0..3), Line 1: "\n" (3..4), Line 2: "cd" (4..6)
        layout.Build("ab\n\ncd", in White16, in TextLayoutOptions.Default, in provider);

        Span<TextRect> rects = stackalloc TextRect[4];
        var count = layout.GetSelectionRects(1, 5, rects);

        Assert.Equal(3, count);
        var nlWidth = 18f * 0.25f;
        Assert.Equal(new TextRect(10f, 0f, 10f + nlWidth, 18f), rects[0]);
        Assert.Equal(new TextRect(0f, 18f, nlWidth, 18f), rects[1]);
        Assert.Equal(new TextRect(0f, 36f, 10f, 18f), rects[2]);

        // Mid-\r\n end index snaps to include the trailing newline indicator width
        layout.Build("ab\r\ncd", in White16, in TextLayoutOptions.Default, in provider);
        Assert.Equal(1, layout.GetSelectionRects(0, 3, rects));
        Assert.Equal(new TextRect(0f, 0f, 20f + nlWidth, 18f), rects[0]);
    }

    [Fact]
    public void GetSelectionRects_SoftWrappedLines_DoNotAddFakeNewlineWidth() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var options = new TextLayoutOptions(MaxWidth: 40f);
        var layout = new TextLayout();
        // "abcd efgh" wraps into "abcd " (0..5, FullWidth=50) / "efgh" (5..9)
        layout.Build("abcd efgh", in White16, in options, in provider);

        Span<TextRect> rects = stackalloc TextRect[4];
        var count = layout.GetSelectionRects(2, 7, rects);

        Assert.Equal(2, count);
        Assert.Equal(new TextRect(20f, 0f, 30f, 18f), rects[0]); // "cd " = 30px, no extra newline width
        Assert.Equal(new TextRect(0f, 18f, 20f, 18f), rects[1]); // "ef" = 20px
    }

    [Fact]
    public void GetSelectionRects_SmallDestinationAndTruncatedRange_BehaveSafely() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var layout = new TextLayout();
        layout.Build("a\nb\nc", in White16, in TextLayoutOptions.Default, in provider);

        // Destination capacity 1 writes only first line without throwing
        Span<TextRect> tiny = stackalloc TextRect[1];
        Assert.Equal(1, layout.GetSelectionRects(0, 5, tiny));
        Assert.Equal(0f, tiny[0].Y);
        Assert.Equal(0, layout.GetSelectionRects(0, 5, Span<TextRect>.Empty));

        // Selection entirely inside truncated tail returns 0
        var truncOpts = new TextLayoutOptions(MaxLines: 1, Overflow: TextOverflow.Clip);
        layout.Build("abc\ndef", in White16, in truncOpts, in provider);
        Span<TextRect> buf = stackalloc TextRect[4];
        Assert.Equal(0, layout.GetSelectionRects(4, 7, buf));
    }

    [Fact]
    public void GetSelectionRects_EllipsisOnlyLastLine_DoesNotEmitZeroWidthRect() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var options = new TextLayoutOptions(MaxWidth: 15f, MaxLines: 2, Overflow: TextOverflow.Ellipsis);
        var layout = new TextLayout();
        layout.Build("a\nHello", in White16, in options, in provider);

        Span<TextRect> rects = stackalloc TextRect[4];
        var count = layout.GetSelectionRects(0, 7, rects);

        Assert.Equal(1, count);
        Assert.Equal(new TextRect(0f, 0f, 10f + 18f * 0.25f, 18f), rects[0]);
    }

    [Fact]
    public void Queries_SteadyState_AllocateZeroBytes() {
        var provider = new MockFontProvider(defaultAdvance: 10f, scaleWithFontSize: true);
        var builder = new TextLayoutBuilder()
            .Append("Hello ", in White16)
            .Append("world\n", in Link16)
            .Append("Big line", in Big32);
        var options = new TextLayoutOptions(MaxWidth: 80f, HorizontalAlignment: TextHorizontalAlignment.Center);
        var layout = new TextLayout();
        layout.Build(builder, in options, in provider);

        Span<TextRect> rects = stackalloc TextRect[8];
        for (var i = 0; i < 4; i++) {
            _ = layout.HitTest(30f, 10f);
            _ = layout.GetCaretRect(6, CaretAffinity.Upstream);
            _ = layout.GetSelectionRects(2, 16, rects);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        var acc = 0;
        for (var i = 0; i < 64; i++) {
            var hit = layout.HitTest(30f, 10f);
            var caret = layout.GetCaretRect(hit.CharIndex, hit.Affinity);
            var selCount = layout.GetSelectionRects(2, 16, rects);
            acc += hit.UserTag + selCount + (caret.Height > 0f ? 1 : 0);
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(acc > 0);
        Assert.Equal(0L, allocated);
    }

    [Fact]
    public void HitTest_InterLineGap_ReportsOutsideTextAndSnapsToNearestLine() {
        var provider = new MockFontProvider(
            defaultAdvance: 10f,
            metrics: new FontMetrics(Ascent: 12f, Descent: -4f, LineGap: 2f, LineHeight: 20f)
        );
        // Line 0: Y [0, 20), Gap: [20, 30), Line 1: Y [30, 50)
        var options = new TextLayoutOptions(LineSpacing: 10f);
        var layout = new TextLayout();
        layout.Build("ab\ncd", in White16, in options, in provider);

        var onLine0 = layout.HitTest(5f, 19f);
        Assert.Equal(0, onLine0.LineIndex);
        Assert.True(onLine0.IsInsideText);

        var upperGap = layout.HitTest(5f, 22f);
        Assert.Equal(0, upperGap.LineIndex);
        Assert.False(upperGap.IsInsideText);

        var lowerGap = layout.HitTest(5f, 27f);
        Assert.Equal(1, lowerGap.LineIndex);
        Assert.False(lowerGap.IsInsideText);

        var onLine1 = layout.HitTest(5f, 30f);
        Assert.Equal(1, onLine1.LineIndex);
        Assert.True(onLine1.IsInsideText);
    }

    [Fact]
    public void HitTest_NegativeLineSpacingMixedHeights_HitsOverhangingEarlierLine() {
        var provider = new MockFontProvider(defaultAdvance: 10f, scaleWithFontSize: true);
        var layout = new TextLayout();
        var bigTagged = Big32 with { UserTag = 42 };
        var hugeTagged = White16 with { FontSize = 48f, UserTag = 99 };

        // 2 lines: Line 0 (32px, H=36) [0, 36), Line 1 (16px, H=18) Top=11 [11, 29), Bounds.Height=36
        var twoLines = new TextLayoutBuilder()
            .Append("BIG\n", in bigTagged)
            .Append("small", in Link16);
        var neg25 = new TextLayoutOptions(LineSpacing: -25f);
        layout.Build(twoLines, in neg25, in provider);
        Assert.Equal(36f, layout.Bounds.Height);

        var inOverlap = layout.HitTest(10f, 20f);
        Assert.Equal(1, inOverlap.LineIndex);
        Assert.True(inOverlap.IsInsideText);
        Assert.Equal(77, inOverlap.UserTag);

        var inOverhang = layout.HitTest(10f, 32f);
        Assert.Equal(0, inOverhang.LineIndex);
        Assert.True(inOverhang.IsInsideText);
        Assert.Equal(42, inOverhang.UserTag);

        var belowBlock = layout.HitTest(10f, 36f);
        Assert.Equal(1, belowBlock.LineIndex);
        Assert.False(belowBlock.IsInsideText);
        Assert.Equal(0, belowBlock.UserTag);

        // 3 lines cascading overhang under LineSpacing=-45:
        // Line 0 (48px, H=54): [0, 54), Line 1 (32px, H=36): [9, 45), Line 2 (16px, H=18): [10, 28)
        var threeLines = new TextLayoutBuilder()
            .Append("HUGE\n", in hugeTagged)
            .Append("BIG\n", in bigTagged)
            .Append("small", in Link16);
        var neg45 = new TextLayoutOptions(LineSpacing: -45f);
        layout.Build(threeLines, in neg45, in provider);

        var hitMiddleOverhang = layout.HitTest(10f, 35f);
        Assert.Equal(1, hitMiddleOverhang.LineIndex);
        Assert.True(hitMiddleOverhang.IsInsideText);
        Assert.Equal(42, hitMiddleOverhang.UserTag);

        var hitTopOverhang = layout.HitTest(10f, 48f);
        Assert.Equal(0, hitTopOverhang.LineIndex);
        Assert.True(hitTopOverhang.IsInsideText);
        Assert.Equal(99, hitTopOverhang.UserTag);

        var belowAll = layout.HitTest(10f, 54f);
        Assert.Equal(2, belowAll.LineIndex);
        Assert.False(belowAll.IsInsideText);
    }
}
