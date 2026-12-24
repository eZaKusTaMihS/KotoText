using KotoText.Tests.TestSupport;

namespace KotoText.Tests.Layout;

public sealed class TextLayoutBuilderTests {
    private static readonly TextStyle White16 = new(FontId.Default, 16f, new TextColor(255, 255, 255, 255));
    private static readonly TextStyle Red16 = White16 with { Color = new TextColor(255, 0, 0, 255) };

    [Fact]
    public void Append_EmptySpan_IsIgnored() {
        var builder = new TextLayoutBuilder();
        builder.Append(ReadOnlySpan<char>.Empty, in White16);

        Assert.True(builder.IsEmpty);
        Assert.Equal(0, builder.Length);
        Assert.True(builder.Text.IsEmpty);
        Assert.True(builder.Runs.IsEmpty);
    }

    [Fact]
    public void Append_AdjacentIdenticalStyles_CoalesceIntoSingleRun() {
        var builder = new TextLayoutBuilder()
            .Append("Hello", in White16)
            .Append(" ", in White16)
            .Append("world", in White16);

        Assert.False(builder.IsEmpty);
        Assert.Equal("Hello world", builder.Text.ToString());
        Assert.Equal(11, builder.Length);
        Assert.Equal(1, builder.Runs.Length);
        Assert.Equal(new TextRun(0, 11, White16), builder.Runs[0]);
    }

    [Fact]
    public void Append_DifferentStyles_CreateContiguousRuns() {
        var builder = new TextLayoutBuilder()
            .Append("Hi ", in White16)
            .Append("there", in Red16)
            .Append("!", in White16);

        Assert.Equal("Hi there!", builder.Text.ToString());
        Assert.Equal(3, builder.Runs.Length);
        Assert.Equal(new TextRun(0, 3, White16), builder.Runs[0]);
        Assert.Equal(new TextRun(3, 5, Red16), builder.Runs[1]);
        Assert.Equal(new TextRun(8, 1, White16), builder.Runs[2]);
    }

    [Fact]
    public void AppendInline_WritesSingleUfffcAndNeverCoalescesAdjacentInlines() {
        var iconA = new InlineObject(1, 16f, 16f);
        var iconB = new InlineObject(2, new TextSize(20f, 12f), baselineOffset: 2f, InlineVerticalAlignment.Center);

        var builder = new TextLayoutBuilder()
            .Append("A", in White16)
            .AppendInline(in iconA, in White16)
            .AppendInline(in iconB, in White16)
            .Append("B", in White16);

        Assert.Equal("A\uFFFC\uFFFCB", builder.Text.ToString());
        Assert.Equal(4, builder.Runs.Length);
        Assert.Equal(new TextRun(0, 1, White16), builder.Runs[0]);
        Assert.Equal(new TextRun(1, 1, White16, iconA, IsInlineObject: true), builder.Runs[1]);
        Assert.Equal(new TextRun(2, 1, White16, iconB, IsInlineObject: true), builder.Runs[2]);
        Assert.Equal(new TextRun(3, 1, White16), builder.Runs[3]);
    }

    [Fact]
    public void AppendInline_NegativeOrNonFiniteDimensions_AreSanitizedToZero() {
        var negative = new InlineObject(9, -20f, -10f);
        var nonFinite = new InlineObject(10, float.NaN, float.PositiveInfinity, float.NaN);
        var builder = new TextLayoutBuilder()
            .AppendInline(in negative, in White16)
            .AppendInline(in nonFinite, in White16);

        Assert.Equal(2, builder.Runs.Length);
        Assert.Equal(0f, builder.Runs[0].InlineObject.Width);
        Assert.Equal(0f, builder.Runs[0].InlineObject.Height);
        Assert.Equal(0f, builder.Runs[1].InlineObject.Width);
        Assert.Equal(0f, builder.Runs[1].InlineObject.Height);
        Assert.Equal(0f, builder.Runs[1].InlineObject.BaselineOffset);

        var provider = new MockFontProvider(defaultAdvance: 10f);
        var layout = new TextLayout();
        layout.Build(builder, in TextLayoutOptions.Default, in provider);
        Assert.True(float.IsFinite(layout.Bounds.Width));
        Assert.True(float.IsFinite(layout.Bounds.Height));
        Assert.True(float.IsFinite(layout.Lines[0].Baseline));
        Assert.True(float.IsFinite(layout.Runs[1].Top));
    }

    [Fact]
    public void ClearAndReuse_DoesNotAffectMirroredTextLayoutViews() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var builder = new TextLayoutBuilder()
            .Append("First ", in White16)
            .Append("segment", in Red16);
        var layout = new TextLayout();

        layout.Build(builder, in TextLayoutOptions.Default, in provider);

        builder.Clear();
        builder.Append("Completely overwritten", in Red16);

        Assert.Equal("First segment", layout.LogicalText.ToString());
        Assert.Equal(2, layout.Runs.Length);
        Assert.Equal("First ", layout.GetRunText(in layout.Runs[0]).ToString());
        Assert.Equal("segment", layout.GetRunText(in layout.Runs[1]).ToString());
    }

    [Fact]
    public void Build_NullBuilder_ThrowsArgumentNullException() {
        var layout = new TextLayout();
        var provider = new MockFontProvider();

        Assert.Throws<ArgumentNullException>(() =>
            layout.Build((TextLayoutBuilder)null!, in TextLayoutOptions.Default, in provider));
        Assert.Throws<ArgumentNullException>(() =>
            layout.Build((TextLayoutBuilder)null!, in White16, in TextLayoutOptions.Default, in provider));
    }

    [Fact]
    public void Build_EmptyBuilder_ResetsLayoutAndEmptyCaretAnchor() {
        var provider = new MockFontProvider(scaleWithFontSize: true);
        var layout = new TextLayout();
        var style32 = White16 with { FontSize = 32f };

        layout.Build(ReadOnlySpan<char>.Empty, in style32, in TextLayoutOptions.Default, in provider);
        Assert.Equal(36f, layout.GetCaretRect(0).Height);

        var emptyBuilder = new TextLayoutBuilder();
        layout.Build(emptyBuilder, in TextLayoutOptions.Default, in provider);

        Assert.Equal(2UL, layout.Version);
        Assert.Equal(default, layout.Bounds);
        Assert.False(layout.IsTruncated);
        Assert.True(layout.LogicalText.IsEmpty);
        Assert.True(layout.Lines.IsEmpty);
        Assert.True(layout.Runs.IsEmpty);
        Assert.True(layout.Decorations.IsEmpty);
        Assert.Equal(0f, layout.GetCaretRect(0).Height);
    }

    [Fact]
    public void Build_EmptyBuilderWithEmptyStyle_MatchesSingleStyleEmptyCaretAndImeAnchor() {
        var provider = new MockFontProvider(scaleWithFontSize: true);
        var style32 = White16 with { FontSize = 32f };
        var options = new TextLayoutOptions(
            MaxWidth: 200f,
            MaxHeight: 100f,
            HorizontalAlignment: TextHorizontalAlignment.Center,
            VerticalAlignment: TextVerticalAlignment.Center
        );

        var singleLayout = new TextLayout();
        singleLayout.Build(ReadOnlySpan<char>.Empty, in style32, in options, in provider);

        var builderLayout = new TextLayout();
        var builder = new TextLayoutBuilder();
        builderLayout.Build(builder, in style32, in options, in provider);

        var expectedCaret = singleLayout.GetCaretRect(0, caretWidth: 2f);
        Assert.Equal(expectedCaret, builderLayout.GetCaretRect(0, caretWidth: 2f));
        Assert.Equal(36f, expectedCaret.Height);
        Assert.Equal(100f, expectedCaret.X);
        Assert.Equal(32f, expectedCaret.Y);
        Assert.Equal(default, builderLayout.Bounds);
        Assert.True(builderLayout.Lines.IsEmpty);

        var editor = new TextEditorState();
        Assert.Equal(expectedCaret, editor.GetImeTargetRect(builderLayout, caretWidth: 2f));

        // When non-empty, builder runs govern layout and emptyStyle is ignored.
        builder.Append("Hi", in White16);
        builderLayout.Build(builder, in style32, in options, in provider);
        Assert.Single(builderLayout.Lines.ToArray());
        Assert.Equal(16f, builderLayout.Runs[0].FontSize);
        Assert.Equal(18f, builderLayout.GetCaretRect(0).Height);
    }

    [Fact]
    public void SteadyStateReuse_AllocatesZeroBytes() {
        var builder = new TextLayoutBuilder();
        var layout = new TextLayout();
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var icon = new InlineObject(1, 16f, 16f);

        for (var i = 0; i < 4; i++) {
            builder.Clear();
            layout.Build(builder, in White16, in TextLayoutOptions.Default, in provider);
            builder.Append("Hello ", in White16).AppendInline(in icon, in White16).Append("world", in Red16);
            layout.Build(builder, in White16, in TextLayoutOptions.Default, in provider);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        var totalLen = 0;
        for (var i = 0; i < 64; i++) {
            builder.Clear();
            layout.Build(builder, in White16, in TextLayoutOptions.Default, in provider);
            builder.Append("Hello ", in White16).AppendInline(in icon, in White16).Append("world", in Red16);
            layout.Build(builder, in White16, in TextLayoutOptions.Default, in provider);
            totalLen += builder.Length + builder.Runs.Length + layout.Runs.Length;
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(totalLen > 0);
        Assert.Equal(0L, allocated);
    }
}
