using KotoText.Tests.TestSupport;

namespace KotoText.Tests.Layout;

public sealed class RichTextLayoutTests {
    private static readonly TextColor White = new(255, 255, 255, 255);
    private static readonly TextColor Red = new(255, 0, 0, 255);
    private static readonly TextColor Blue = new(0, 128, 255, 255);

    private static readonly TextStyle White16 = new(FontId.Default, 16f, White);
    private static readonly TextStyle Red16 = White16 with { Color = Red };
    private static readonly TextStyle Red32 = new(FontId.Default, 32f, Red);
    private static readonly TextStyle Link16 = White16 with { Color = Blue, Decorations = TextDecorations.Underline, UserTag = 42 };

    [Fact]
    public void MultiStyleRuns_Coalescing() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var underlinedWhite = White16 with { Decorations = TextDecorations.Underline };
        var builder = new TextLayoutBuilder()
            .Append("ab", in White16)
            .Append("cd", in underlinedWhite)
            .Append("ef", in Link16);
        var layout = new TextLayout();

        layout.Build(builder, in TextLayoutOptions.Default, in provider);

        Assert.Equal(1, layout.Lines.Length);
        // "ab" + "cd" share Font/FontSize/Color/UserTag/HasLetterSpacing -> coalesce into 1 text run
        Assert.Equal(2, layout.Runs.Length);
        Assert.Equal("abcd", layout.GetRunText(in layout.Runs[0]).ToString());
        Assert.Equal(White, layout.Runs[0].Color);
        Assert.Equal(0, layout.Runs[0].UserTag);
        Assert.Equal("ef", layout.GetRunText(in layout.Runs[1]).ToString());
        Assert.Equal(Blue, layout.Runs[1].Color);
        Assert.Equal(42, layout.Runs[1].UserTag);

        // Decorations still separate "cd" (White) and "ef" (Blue)
        Assert.Equal(2, layout.Decorations.Length);
        Assert.Equal(20f, layout.Decorations[0].X);
        Assert.Equal(20f, layout.Decorations[0].Width);
        Assert.Equal(White, layout.Decorations[0].Color);
        Assert.Equal(40f, layout.Decorations[1].X);
        Assert.Equal(20f, layout.Decorations[1].Width);
        Assert.Equal(Blue, layout.Decorations[1].Color);
    }

    [Fact]
    public void CrossRunCluster_Dominance() {
        // A grapheme cluster split across builder runs inherits the leading run's style.
        var provider = new MockFontProvider(defaultAdvance: 10f, scaleWithFontSize: true);
        var builder = new TextLayoutBuilder()
            .Append("e", in White16)
            .Append("\u0301", in Red32);
        var layout = new TextLayout();

        layout.Build(builder, in TextLayoutOptions.Default, in provider);

        Assert.Equal(1, layout.Clusters.Length);
        Assert.Equal(0, layout.Clusters[0].CharIndex);
        Assert.Equal(2, layout.Clusters[0].CharLength);
        Assert.Equal(1, layout.Runs.Length);
        Assert.Equal("e\u0301", layout.GetRunText(in layout.Runs[0]).ToString());
        Assert.Equal(White, layout.Runs[0].Color);
        Assert.Equal(16f, layout.Runs[0].FontSize);
    }

    [Fact]
    public void InlineObject_AtomicBoundaries() {
        // Adjacent UAX #29 Prepend/Extend characters must not merge with an inline object.
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var icon = new InlineObject(7, 20f, 24f);
        var builder = new TextLayoutBuilder()
            .Append("\u0600", in White16) // UAX #29 Prepend
            .AppendInline(in icon, in Link16)
            .Append("\u0301", in White16); // UAX #29 Extend
        var layout = new TextLayout();

        layout.Build(builder, in TextLayoutOptions.Default, in provider);

        Assert.Equal(3, layout.Clusters.Length);
        Assert.Equal(new ClusterMetrics(0, 1, 0, 0f, 10f), layout.Clusters[0]);
        Assert.Equal(new ClusterMetrics(1, 1, 0, 10f, 20f), layout.Clusters[1]);
        Assert.Equal(new ClusterMetrics(2, 1, 0, 30f, 0f), layout.Clusters[2]);

        Assert.Equal(3, layout.Runs.Length);
        Assert.False(layout.Runs[0].IsInlineObject);
        Assert.True(layout.Runs[1].IsInlineObject);
        Assert.Equal(7, layout.Runs[1].InlineObjectId);
        Assert.Equal(42, layout.Runs[1].UserTag);
        Assert.Equal(0, layout.Runs[1].GlyphCount);
        Assert.True(layout.GetRunText(in layout.Runs[1]).IsEmpty);
        Assert.False(layout.Runs[2].IsInlineObject);
    }

    [Fact]
    public void LiteralUfffc_RendersAsGlyph() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var builder = new TextLayoutBuilder().Append("a\uFFFCb", in White16);
        var layout = new TextLayout();

        layout.Build(builder, in TextLayoutOptions.Default, in provider);

        Assert.Equal(1, layout.Runs.Length);
        Assert.False(layout.Runs[0].IsInlineObject);
        Assert.Equal(0, layout.Runs[0].InlineObjectId);
        Assert.Equal(3, layout.Glyphs.Length);
        Assert.Equal("a\uFFFCb", layout.GetRunText(in layout.Runs[0]).ToString());
    }

    [Fact]
    public void MixedFontSizes_BaselineAndHeight() {
        var provider = new MockFontProvider(defaultAdvance: 10f, scaleWithFontSize: true);
        // 16px: Ascent=12, Descent=-4, LineGap=2, LineHeight=18
        // 32px: Ascent=24, Descent=-8, LineGap=4, LineHeight=36
        var builder = new TextLayoutBuilder()
            .Append("small", in White16)
            .Append("BIG", in Red32);
        var layout = new TextLayout();

        layout.Build(builder, in TextLayoutOptions.Default, in provider);

        Assert.Equal(1, layout.Lines.Length);
        var line = layout.Lines[0];
        Assert.Equal(0f, line.Top);
        Assert.Equal(24f, line.Baseline);
        Assert.Equal(36f, line.Height);
        Assert.Equal(110f, line.Width); // 5*10 + 3*20

        Assert.Equal(2, layout.Runs.Length);
        Assert.Equal(24f, layout.Runs[0].BaselineY);
        Assert.Equal(24f, layout.Runs[1].BaselineY);
        foreach (ref readonly var glyph in layout.Glyphs)
            Assert.Equal(24f, glyph.BaselineY);
    }

    [Fact]
    public void MixedFontRewind_LineHeight() {
        var provider = new MockFontProvider(defaultAdvance: 10f, scaleWithFontSize: true);
        // "Hi " (30px, 16px height=18) + "BIG" (3*20=60px, 32px height=36) inside MaxWidth=60 -> wraps cleanly
        var builder = new TextLayoutBuilder()
            .Append("Hi ", in White16)
            .Append("BIG", in Red32);
        var options = new TextLayoutOptions(MaxWidth: 60f);
        var layout = new TextLayout();

        layout.Build(builder, in options, in provider);

        Assert.Equal(2, layout.Lines.Length);
        Assert.Equal(0f, layout.Lines[0].Top);
        Assert.Equal(18f, layout.Lines[0].Height);
        Assert.Equal(12f, layout.Lines[0].Baseline);
        Assert.Equal(18f, layout.Lines[1].Top);
        Assert.Equal(36f, layout.Lines[1].Height);
        Assert.Equal(42f, layout.Lines[1].Baseline);
        Assert.Equal(new TextSize(60f, 54f), layout.Bounds);
    }

    [Fact]
    public void Kerning_StyleAndInlineBoundaries() {
        var kerning = new Dictionary<(uint, int), float> { [('A', 'V')] = -4f };
        var provider = new MockFontProvider(defaultAdvance: 10f, kerningPairs: kerning, scaleWithFontSize: true);
        var layout = new TextLayout();

        // Same Font + FontSize, different Color -> kerning (-4) preserved: total = 10 + (10 - 4) = 16
        var sameSize = new TextLayoutBuilder()
            .Append("A", in White16)
            .Append("V", in Red16);
        layout.Build(sameSize, in TextLayoutOptions.Default, in provider);
        Assert.Equal(16f, layout.Lines[0].Width);
        Assert.Equal(6f, layout.Glyphs[1].X);

        // Same Font, different FontSize (16px -> 32px) -> kerning reset: total = 10 + 20 = 30
        var diffSize = new TextLayoutBuilder()
            .Append("A", in White16)
            .Append("V", in Red32);
        layout.Build(diffSize, in TextLayoutOptions.Default, in provider);
        Assert.Equal(30f, layout.Lines[0].Width);
        Assert.Equal(10f, layout.Glyphs[1].X);

        // Inline object between 'A' and 'V' resets kerning: 10 + 5 + 10 = 25
        var withInline = new TextLayoutBuilder()
            .Append("A", in White16)
            .AppendInline(new InlineObject(1, 5f, 10f), in White16)
            .Append("V", in White16);
        layout.Build(withInline, in TextLayoutOptions.Default, in provider);
        Assert.Equal(25f, layout.Lines[0].Width);
        Assert.Equal(15f, layout.Glyphs[1].X);
    }

    [Fact]
    public void LetterSpacing_AcrossStyleBoundaries() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var spaced = White16 with { LetterSpacing = 4f };
        var layout = new TextLayout();

        // "AB" (ls=0) + "CD" (ls=4): 'A'=0, 'B'=10, 'C'=20 (no premature gap), 'D'=34 -> width=44
        var b1 = new TextLayoutBuilder().Append("AB", in White16).Append("CD", in spaced);
        layout.Build(b1, in TextLayoutOptions.Default, in provider);
        Assert.Equal(44f, layout.Lines[0].Width);
        Assert.Equal(20f, layout.Glyphs[2].X);
        Assert.Equal(34f, layout.Glyphs[3].X);

        // "AB" (ls=4) + "CD" (ls=0): 'A'=0, 'B'=14, 'C'=28, 'D'=38 -> width=48
        var b2 = new TextLayoutBuilder().Append("AB", in spaced).Append("CD", in White16);
        layout.Build(b2, in TextLayoutOptions.Default, in provider);
        Assert.Equal(48f, layout.Lines[0].Width);
        Assert.Equal(14f, layout.Glyphs[1].X);
        Assert.Equal(28f, layout.Glyphs[2].X);
        Assert.Equal(38f, layout.Glyphs[3].X);
    }

    [Fact]
    public void InlineAlignment_AllModes() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        // Base 16px font: Ascent=12, Descent=-4, LineGap=2, LineHeight=18
        var builder = new TextLayoutBuilder()
            .Append("A", in White16)
            .AppendInline(new InlineObject(1, 10f, 30f), in White16)       // above=30, below=0
            .AppendInline(new InlineObject(2, 10f, 20f, 6f), in White16)   // above=14, below=6 -> descent=-6
            .AppendInline(new InlineObject(3, 10f, 10f, -4f), in White16)  // top=30-10-4=16
            .AppendInline(new InlineObject(4, 10f, 10f, 0f, InlineVerticalAlignment.Center), in White16)
            .AppendInline(new InlineObject(5, 10f, 10f, 0f, InlineVerticalAlignment.Top), in White16)
            .AppendInline(new InlineObject(6, 10f, 10f, 0f, InlineVerticalAlignment.Bottom), in White16);
        var layout = new TextLayout();

        layout.Build(builder, in TextLayoutOptions.Default, in provider);

        // MaxAscent=30, MinDescent=-6, MaxLineGap=2 -> LineHeight=38, Baseline=30
        var line = layout.Lines[0];
        Assert.Equal(30f, line.Baseline);
        Assert.Equal(38f, line.Height);
        Assert.Equal(7, layout.Runs.Length);

        Assert.Equal(0f, layout.Runs[1].Top);   // Baseline(0): 30 - 30 + 0
        Assert.Equal(16f, layout.Runs[2].Top);  // Baseline(+6): 30 - 20 + 6
        Assert.Equal(16f, layout.Runs[3].Top);  // Baseline(-4): 30 - 10 - 4
        Assert.Equal(14f, layout.Runs[4].Top);  // Center: (38 - 10) * 0.5
        Assert.Equal(0f, layout.Runs[5].Top);   // Top: 0
        Assert.Equal(28f, layout.Runs[6].Top);  // Bottom: 38 - 10

        // Tall Center-aligned inline expands line box height cleanly
        var tallCenter = new TextLayoutBuilder()
            .AppendInline(new InlineObject(10, 12f, 40f, 0f, InlineVerticalAlignment.Center), in White16);
        layout.Build(tallCenter, in TextLayoutOptions.Default, in provider);
        Assert.Equal(40f, layout.Lines[0].Height);
        Assert.Equal(0f, layout.Runs[0].Top);
    }

    [Fact]
    public void NarrowContainer_WideInlineObject() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var wideIcon = new InlineObject(1, 50f, 16f);
        var builder = new TextLayoutBuilder()
            .Append("A", in White16)
            .AppendInline(in wideIcon, in White16)
            .Append("B", in White16);
        var options = new TextLayoutOptions(MaxWidth: 15f, Wrapping: TextWrapping.WrapWithOverflow);
        var layout = new TextLayout();

        layout.Build(builder, in options, in provider);

        Assert.Equal(3, layout.Lines.Length);
        Assert.Equal(10f, layout.Lines[0].Width);
        Assert.Equal(50f, layout.Lines[1].Width);
        Assert.True(layout.Runs[layout.Lines[1].RunStart].IsInlineObject);
        Assert.Equal(10f, layout.Lines[2].Width);
    }

    [Fact]
    public void Decorations_Coalescing() {
        var provider = new MockFontProvider(
            defaultAdvance: 10f,
            wideAdvance: 20f,
            tabAdvance: 40f,
            enableCjkEmojiFallback: true
        );
        var decorated = Link16 with { LetterSpacing = 2f };
        // "Hi中\t!   " -> 'H'(0..10), 'i'(12..22), '中'(24..44, Fallback), '\t'(44..80), '!'(80..90), trailing spaces skipped
        var builder = new TextLayoutBuilder().Append("Hi中\t!   ", in decorated);
        var layout = new TextLayout();

        layout.Build(builder, in TextLayoutOptions.Default, in provider);

        Assert.Equal(1, layout.Decorations.Length);
        var seg = layout.Decorations[0];
        Assert.Equal(TextDecorations.Underline, seg.Kind);
        Assert.Equal(Blue, seg.Color);
        Assert.Equal(0f, seg.X);
        Assert.Equal(90f, seg.Width);
    }

    [Fact]
    public void Decorations_StyleSplits() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var bothWhite = White16 with { Decorations = TextDecorations.Underline | TextDecorations.Strikethrough };
        var underlineRed = Red16 with { Decorations = TextDecorations.Underline };

        var builder = new TextLayoutBuilder()
            .Append("ab", in bothWhite)
            .Append(" ", in White16)
            .Append("cd", in underlineRed);
        var layout = new TextLayout();

        layout.Build(builder, in TextLayoutOptions.Default, in provider);

        Assert.Equal(3, layout.Decorations.Length);
        DecorationSegment[] decorations = [.. layout.Decorations];
        Assert.Contains(decorations, d => d is { Kind: TextDecorations.Underline, X: 0f, Width: 20f } && d.Color == White);
        Assert.Contains(decorations, d => d is { Kind: TextDecorations.Strikethrough, X: 0f, Width: 20f } && d.Color == White);
        Assert.Contains(decorations, d => d is { Kind: TextDecorations.Underline, X: 30f, Width: 20f } && d.Color == Red);
    }

    [Fact]
    public void Decorations_FontMetricsAndFallback() {
        var bothStyle = White16 with { Decorations = TextDecorations.Underline | TextDecorations.Strikethrough };
        var layout = new TextLayout();

        // Explicit metrics: Baseline=12, UnderlinePos=-3 & Thickness=2 -> Y = 12 - (-3) - 1 = 14
        // StrikethroughPos=+5 & Thickness=2 -> Y = 12 - 5 - 1 = 6
        var explicitProvider = new MockFontProvider(
            defaultAdvance: 10f,
            metrics: new FontMetrics(12f, -4f, 2f, 18f, UnderlinePosition: -3f, UnderlineThickness: 2f, StrikethroughPosition: 5f, StrikethroughThickness: 2f)
        );
        layout.Build("ab", in bothStyle, in TextLayoutOptions.Default, in explicitProvider);
        Assert.Equal(2, layout.Decorations.Length);
        var uExplicit = layout.Decorations[0].Kind == TextDecorations.Underline ? layout.Decorations[0] : layout.Decorations[1];
        var sExplicit = layout.Decorations[0].Kind == TextDecorations.Strikethrough ? layout.Decorations[0] : layout.Decorations[1];
        Assert.Equal(14f, uExplicit.Y);
        Assert.Equal(2f, uExplicit.Thickness);
        Assert.Equal(6f, sExplicit.Y);
        Assert.Equal(2f, sExplicit.Thickness);

        // Fallback when unset (0f): derives positive thickness and positions underline below / strikethrough above baseline
        var fallbackProvider = new MockFontProvider(defaultAdvance: 10f);
        layout.Build("ab", in bothStyle, in TextLayoutOptions.Default, in fallbackProvider);
        var fallbackLine = layout.Lines[0];
        var uFallback = layout.Decorations[0].Kind == TextDecorations.Underline ? layout.Decorations[0] : layout.Decorations[1];
        var sFallback = layout.Decorations[0].Kind == TextDecorations.Strikethrough ? layout.Decorations[0] : layout.Decorations[1];
        Assert.True(uFallback.Thickness > 0f);
        Assert.True(uFallback.Y > fallbackLine.Baseline && uFallback.Y + uFallback.Thickness <= fallbackLine.Top + fallbackLine.Height);
        Assert.True(sFallback.Thickness > 0f);
        Assert.True(sFallback.Y >= fallbackLine.Top && sFallback.Y + sFallback.Thickness <= fallbackLine.Baseline);

        // Explicit thickness alone (position left 0 or non-finite) honors thickness and derives default positions off the baseline
        var thicknessOnlyProvider = new MockFontProvider(
            defaultAdvance: 10f,
            metrics: new FontMetrics(
                12f, -4f, 2f, 18f,
                UnderlinePosition: 0f,
                UnderlineThickness: 2f,
                StrikethroughPosition: float.NaN,
                StrikethroughThickness: 2f
            )
        );
        layout.Build("ab", in bothStyle, in TextLayoutOptions.Default, in thicknessOnlyProvider);
        var thickLine = layout.Lines[0];
        var uThick = layout.Decorations[0].Kind == TextDecorations.Underline ? layout.Decorations[0] : layout.Decorations[1];
        var sThick = layout.Decorations[0].Kind == TextDecorations.Strikethrough ? layout.Decorations[0] : layout.Decorations[1];
        Assert.Equal(2f, uThick.Thickness);
        Assert.True(uThick.Y > thickLine.Baseline && uThick.Y + uThick.Thickness <= thickLine.Top + thickLine.Height);
        Assert.Equal(2f, sThick.Thickness);
        Assert.True(sThick.Y >= thickLine.Top && sThick.Y + sThick.Thickness <= thickLine.Baseline);
    }

    [Fact]
    public void Decorations_EllipsisExtension() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var builder = new TextLayoutBuilder().Append("Hello world", in Link16);
        var options = new TextLayoutOptions(MaxWidth: 60f, MaxLines: 1, Overflow: TextOverflow.Ellipsis);
        var layout = new TextLayout();

        layout.Build(builder, in options, in provider);

        Assert.True(layout.IsTruncated);
        Assert.Equal(1, layout.Decorations.Length);
        Assert.Equal(TextDecorations.Underline, layout.Decorations[0].Kind);
        Assert.Equal(0f, layout.Decorations[0].X);
        Assert.Equal(60f, layout.Decorations[0].Width);
    }

    [Fact]
    public void Decorations_MultiRunFallbackEllipsis() {
        var provider = new MockFontProvider(
            defaultAdvance: 10f,
            wideAdvance: 20f,
            enableCjkEmojiFallback: true
        );
        var builder = new TextLayoutBuilder()
            .Append("ab", in White16)
            .Append("cdefghij", in Link16);
        var options = new TextLayoutOptions(
            MaxWidth: 70f,
            Wrapping: TextWrapping.NoWrap,
            Overflow: TextOverflow.Ellipsis,
            EllipsisText: "...中"
        );
        var layout = new TextLayout();

        layout.Build(builder, in options, in provider);

        Assert.True(layout.IsTruncated);
        Assert.Equal(3, layout.Runs.Length);
        Assert.Equal("ab", layout.GetRunText(in layout.Runs[0]).ToString());
        Assert.Equal("...", layout.GetRunText(in layout.Runs[1]).ToString());
        Assert.True(layout.Runs[1].IsSynthesized);
        Assert.Equal("中", layout.GetRunText(in layout.Runs[2]).ToString());
        Assert.True(layout.Runs[2].IsSynthesized);

        Assert.Equal(1, layout.Decorations.Length);
        Assert.Equal(TextDecorations.Underline, layout.Decorations[0].Kind);
        Assert.Equal(Blue, layout.Decorations[0].Color);
        Assert.Equal(20f, layout.Decorations[0].X);
        Assert.Equal(50f, layout.Decorations[0].Width);
    }

    [Fact]
    public void Ellipsis_StyleAndInlineTrimming() {
        var provider = new MockFontProvider(defaultAdvance: 10f, scaleWithFontSize: true);
        var layout = new TextLayout();

        // "ab" (16px, 20px) + "cd" (32px, 40px) in MaxWidth=50, NoWrap, Ellipsis:
        // Trailing effective style is Red32 (ellipsis width = 20) -> maxRemaining = 30 -> keeps "ab"(20) + "…"(20) = 40
        var styleTest = new TextLayoutBuilder()
            .Append("ab", in White16)
            .Append("cd", in Red32);
        var noWrapEllipsis = new TextLayoutOptions(MaxWidth: 50f, Wrapping: TextWrapping.NoWrap, Overflow: TextOverflow.Ellipsis);
        layout.Build(styleTest, in noWrapEllipsis, in provider);

        Assert.True(layout.IsTruncated);
        Assert.Equal(2, layout.Lines[0].TrimmedTextLength);
        Assert.Equal(40f, layout.Lines[0].Width);
        Assert.Equal(2, layout.Runs.Length);
        Assert.Equal("ab", layout.GetRunText(in layout.Runs[0]).ToString());
        Assert.Equal("…", layout.GetRunText(in layout.Runs[1]).ToString());
        Assert.True(layout.Runs[1].IsSynthesized);
        Assert.Equal(32f, layout.Runs[1].FontSize);
        Assert.Equal(Red, layout.Runs[1].Color);

        // Inline object past cut point is trimmed out cleanly
        var inlineTrim = new TextLayoutBuilder()
            .Append("ab", in White16)
            .AppendInline(new InlineObject(5, 20f, 16f), in White16)
            .Append("cd", in White16);
        var trimOpts = new TextLayoutOptions(MaxWidth: 45f, Wrapping: TextWrapping.NoWrap, Overflow: TextOverflow.Ellipsis);
        layout.Build(inlineTrim, in trimOpts, in provider);

        Assert.True(layout.IsTruncated);
        Assert.Equal(2, layout.Runs.Length);
        Assert.False(layout.Runs[0].IsInlineObject);
        Assert.Equal("ab", layout.GetRunText(in layout.Runs[0]).ToString());
        Assert.True(layout.Runs[1].IsSynthesized);
        Assert.Equal("…", layout.GetRunText(in layout.Runs[1]).ToString());

        // Negative LetterSpacing on wide leading run must not let ellipsized line exceed MaxWidth
        var dotProvider = new MockFontProvider(
            defaultAdvance: 10f,
            customAdvances: new Dictionary<int, float> { ['.'] = 3f },
            scaleWithFontSize: true
        );
        var tightNeg = new TextLayoutBuilder()
            .Append("world", Red32 with { LetterSpacing = -15f })
            .Append("a", in White16);
        var tightNegOpts = new TextLayoutOptions(
            MaxWidth: 15f,
            MaxLines: 1,
            Wrapping: TextWrapping.NoWrap,
            Overflow: TextOverflow.Ellipsis,
            EllipsisText: "..."
        );
        layout.Build(tightNeg, in tightNegOpts, in dotProvider);
        Assert.True(layout.IsTruncated);
        Assert.True(layout.Lines[0].Width <= tightNegOpts.MaxWidth);
        Assert.Equal("...", layout.GetRunText(in layout.Runs[0]).ToString());
    }

    [Fact]
    public void NegativeLetterSpacing_ZeroWidthRuns() {
        var provider = new MockFontProvider(
            defaultAdvance: 10f,
            customAdvances: new Dictionary<int, float> { ['i'] = 3f }
        );
        var layout = new TextLayout();

        // Separate runs across a zero-width cluster preserve non-negative widths, monotonic clusters, and clean UserTag hit-testing
        var s1 = White16 with { LetterSpacing = -2f, UserTag = 1 };
        var s2 = Red16 with { UserTag = 2 };
        var s3 = Link16 with { UserTag = 3 };
        var separated = new TextLayoutBuilder()
            .Append("a", in s1)
            .Append("\u200B", in s2)
            .Append("Hello", in s3);
        layout.Build(separated, in TextLayoutOptions.Default, in provider);

        foreach (ref readonly var run in layout.Runs)
            Assert.True(run.Width >= 0f);
        for (var i = 1; i < layout.Runs.Length; i++)
            Assert.True(layout.Runs[i].X >= layout.Runs[i - 1].X);
        for (var i = 1; i < layout.Clusters.Length; i++)
            Assert.True(layout.Clusters[i].X >= layout.Clusters[i - 1].X);
        Assert.Equal(0f, layout.Runs[0].X);
        Assert.Equal(8f, layout.Runs[^1].X);
        Assert.Equal(3, layout.HitTest(9f, 5f).UserTag);

        // Coalescing a zero-width glyph with a narrow following glyph never produces a negative run width
        var coalesced = new TextLayoutBuilder()
            .Append("a", White16 with { LetterSpacing = -6f, UserTag = 1 })
            .Append("\u200Bi", in Red16);
        layout.Build(coalesced, in TextLayoutOptions.Default, in provider);

        Assert.Equal(2, layout.Runs.Length);
        Assert.Equal(4f, layout.Runs[1].X);
        Assert.Equal(3f, layout.Runs[1].Width);
        Assert.Equal(10f, layout.Lines[0].Width);

        // Zero-width inline object before ellipsis under negative LetterSpacing is retained when "A…" fits MaxWidth=16
        // while preserving ellipsis placement, non-negative run widths, and monotonic clusters.
        var negStyle = White16 with { LetterSpacing = -4f, UserTag = 1 };
        var inlineEllipsis = new TextLayoutBuilder()
            .Append("A", in negStyle)
            .AppendInline(new InlineObject(9, 0f, 16f), in negStyle)
            .Append("\nB", in negStyle);
        var ell16 = new TextLayoutOptions(MaxWidth: 16f, MaxLines: 1, Overflow: TextOverflow.Ellipsis);
        layout.Build(inlineEllipsis, in ell16, in provider);

        Assert.True(layout.IsTruncated);
        Assert.Equal(2, layout.Lines[0].TrimmedTextLength);
        Assert.Equal(16f, layout.Lines[0].Width);
        Assert.Equal(3, layout.Runs.Length);
        Assert.Equal(0f, layout.Runs[0].X);
        Assert.True(layout.Runs[1].IsInlineObject);
        Assert.InRange(layout.Runs[1].X, 0f, 6f);
        Assert.True(layout.Runs[2].IsSynthesized);
        Assert.Equal(6f, layout.Runs[^1].X);
        foreach (ref readonly var run in layout.Runs)
            Assert.True(run.Width >= 0f);
        for (var i = 1; i < layout.Runs.Length; i++)
            Assert.True(layout.Runs[i].X >= layout.Runs[i - 1].X);
        for (var i = 1; i < layout.Clusters.Length; i++)
            Assert.True(layout.Clusters[i].X >= layout.Clusters[i - 1].X);
        Assert.True(layout.Clusters[^1].X <= layout.Runs[^1].X);
        Assert.True(layout.GetCaretRect(2).X <= 6f);

        // Zero-width inline object immediately before a soft-break rewind under negative LetterSpacing
        // must remain at X=10 on line 0 rather than being dragged left to 4 by rewound 'b'.
        var rewindStyle = White16 with { LetterSpacing = -6f };
        var inlineRewind = new TextLayoutBuilder()
            .Append("a", in rewindStyle)
            .AppendInline(new InlineObject(9, 0f, 16f), in rewindStyle)
            .Append("bc", in rewindStyle);
        var wrap15 = new TextLayoutOptions(MaxWidth: 15f);
        layout.Build(inlineRewind, in wrap15, in provider);

        Assert.Equal(2, layout.Lines.Length);
        Assert.Equal([0f, 10f, 0f, 4f], layout.Clusters.ToArray().Select(static c => c.X).ToArray());
        Assert.Equal([0f, 10f, 0f], layout.Runs.ToArray().Select(static r => r.X).ToArray());
        Assert.True(layout.Runs[1].IsInlineObject);
        Assert.Equal(10f, layout.GetCaretRect(2, CaretAffinity.Upstream).X);
    }

    [Fact]
    public void Reuse_ResetsLineAndRichBuffers() {
        var provider = new MockFontProvider(defaultAdvance: 10f, scaleWithFontSize: true);
        var layout = new TextLayout();

        // First build: 32px with inline, decoration, and empty hard break line
        var b1 = new TextLayoutBuilder()
            .Append("\n", in Red32)
            .AppendInline(new InlineObject(1, 16f, 16f), in Link16);
        layout.Build(b1, in TextLayoutOptions.Default, in provider);
        Assert.Equal(2, layout.Lines.Length);
        Assert.Equal(36f, layout.Lines[0].Height);
        Assert.Equal(24f, layout.Lines[0].Baseline);
        Assert.Equal(1, layout.Decorations.Length);

        // Second build on same TextLayout: plain 16px "\n" must NOT inherit 32px RunMetrics, inlines, or decorations
        layout.Build("\n", in White16, in TextLayoutOptions.Default, in provider);
        Assert.Equal(2, layout.Lines.Length);
        Assert.Equal(18f, layout.Lines[0].Height);
        Assert.Equal(12f, layout.Lines[0].Baseline);
        Assert.Equal(18f, layout.Lines[1].Height);
        Assert.True(layout.Decorations.IsEmpty);
        Assert.True(layout.Runs.IsEmpty);
    }

    [Fact]
    public void SteadyState_ZeroAllocations() {
        var kerning = new Dictionary<(uint, int), float> { [('A', 'V')] = -2f };
        var provider = new MockFontProvider(
            defaultAdvance: 10f,
            wideAdvance: 20f,
            tabAdvance: 40f,
            kerningPairs: kerning,
            enableCjkEmojiFallback: true,
            scaleWithFontSize: true
        );
        var builder = new TextLayoutBuilder();
        var layout = new TextLayout();
        var icon = new InlineObject(3, 16f, 16f, 2f);
        var bothStyle = Link16 with { Decorations = TextDecorations.Underline | TextDecorations.Strikethrough, LetterSpacing = 1f };
        var options = new TextLayoutOptions(
            MaxWidth: 110f,
            MaxHeight: 140f,
            MaxLines: 3,
            HorizontalAlignment: TextHorizontalAlignment.Center,
            VerticalAlignment: TextVerticalAlignment.Center,
            Wrapping: TextWrapping.WrapWithOverflow,
            Overflow: TextOverflow.Ellipsis
        );

        for (var i = 0; i < 4; i++)
            BuildRich();

        var before = GC.GetAllocatedBytesForCurrentThread();
        var checksum = 0;
        for (var i = 0; i < 32; i++) {
            BuildRich();
            checksum += layout.Runs.Length + layout.Decorations.Length;
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(checksum > 0);
        Assert.Equal(0L, allocated);
        return;

        void BuildRich() {
            builder.Clear();
            builder.Append("AV\tHello ", in White16)
                .Append("你好", in bothStyle)
                .AppendInline(in icon, in bothStyle)
                .Append("\nSecond line   \nThird BIG overflow", in Red32);
            layout.Build(builder, in options, in provider);
        }
    }
}
