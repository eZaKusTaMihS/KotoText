using KotoText.Tests.TestSupport;

namespace KotoText.Tests.Layout;

public sealed class TextLayoutTests {
    private static readonly TextStyle DefaultStyle = new(
        Font: FontId.Default,
        FontSize: 16f,
        Color: new TextColor(255, 255, 255, 255),
        Decorations: TextDecorations.None
    );

    [Fact]
    public void TextLayoutOptions_DefaultAndParameterlessCtor_PopulateDefaults() {
        var fromDefault = TextLayoutOptions.Default;
        var fromNew = new TextLayoutOptions();

        Assert.Equal(fromDefault, fromNew);
        Assert.True(float.IsPositiveInfinity(fromDefault.MaxWidth));
        Assert.True(float.IsPositiveInfinity(fromDefault.MaxHeight));
        Assert.Equal(0, fromDefault.MaxLines);
        Assert.Equal(1f, fromDefault.LineHeightMultiplier);
        Assert.Equal(0f, fromDefault.LineSpacing);
        Assert.Equal(TextHorizontalAlignment.Left, fromDefault.HorizontalAlignment);
        Assert.Equal(TextVerticalAlignment.Top, fromDefault.VerticalAlignment);
        Assert.Equal(TextWrapping.WrapWithOverflow, fromDefault.Wrapping);
        Assert.Equal(TextWrapping.WrapWithOverflow, default);
        Assert.Equal(TextOverflow.Clip, fromDefault.Overflow);
        Assert.Equal("…", fromDefault.EllipsisText);
    }

    [Fact]
    public void Build_EmptyText_ResetsStateAndIncrementsVersion() {
        var layout = new TextLayout();
        var provider = new MockFontProvider();

        layout.Build("Hello", in DefaultStyle, in TextLayoutOptions.Default, in provider);
        Assert.Equal(1UL, layout.Version);
        Assert.Equal(1, layout.Lines.Length);
        Assert.Equal(1, layout.Runs.Length);

        layout.Build(ReadOnlySpan<char>.Empty, in DefaultStyle, in TextLayoutOptions.Default, in provider);
        Assert.Equal(2UL, layout.Version);
        Assert.Equal(default, layout.Bounds);
        Assert.False(layout.IsTruncated);
        Assert.True(layout.LogicalText.IsEmpty);
        Assert.True(layout.Lines.IsEmpty);
        Assert.True(layout.Runs.IsEmpty);
        Assert.True(layout.Glyphs.IsEmpty);
        Assert.True(layout.Clusters.IsEmpty);
    }

    [Fact]
    public void Build_MirrorsInputText_IndependentOfCallerBufferMutation() {
        var layout = new TextLayout();
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var source = "Hello world".ToCharArray();
        var options = new TextLayoutOptions(MaxWidth: 60f, MaxLines: 1, Overflow: TextOverflow.Ellipsis);

        layout.Build(source, in DefaultStyle, in options, in provider);
        Array.Fill(source, 'X');

        Assert.Equal("Hello world", layout.LogicalText.ToString());
        Assert.Equal(2, layout.Runs.Length);
        Assert.Equal("Hello", layout.GetRunText(in layout.Runs[0]).ToString());
        Assert.Equal("…", layout.GetRunText(in layout.Runs[1]).ToString());
        Assert.False(layout.Runs[0].IsSynthesized);
        Assert.True(layout.Runs[1].IsSynthesized);
    }

    [Fact]
    public void Build_WrappingModes_BehaveDistinctlyOnLongWord() {
        var layout = new TextLayout();
        var provider = new MockFontProvider(defaultAdvance: 10f);

        // WrapWithOverflow breaks inside unbreakable word at cluster boundaries
        var wrapWithOverflow = new TextLayoutOptions(MaxWidth: 40f, Wrapping: TextWrapping.WrapWithOverflow);
        layout.Build("abcdefghij", in DefaultStyle, in wrapWithOverflow, in provider);
        Assert.Equal(["abcd", "efgh", "ij"], GetLineTexts(layout));
        Assert.Equal(new TextSize(40f, 54f), layout.Bounds);

        // Wrap allows unbreakable word to overflow without splitting it
        var wrapOnly = new TextLayoutOptions(MaxWidth: 40f, Wrapping: TextWrapping.Wrap);
        layout.Build("abcdefghij", in DefaultStyle, in wrapOnly, in provider);
        Assert.Equal(["abcdefghij"], GetLineTexts(layout));
        Assert.Equal(100f, layout.Lines[0].Width);
        Assert.False(layout.IsTruncated);

        // NoWrap keeps single line and marks IsTruncated when exceeding MaxWidth
        var noWrap = new TextLayoutOptions(MaxWidth: 40f, Wrapping: TextWrapping.NoWrap);
        layout.Build("abcdefghij", in DefaultStyle, in noWrap, in provider);
        Assert.Equal(["abcdefghij"], GetLineTexts(layout));
        Assert.True(layout.IsTruncated);
    }

    [Fact]
    public void Build_Uax14PunctuationAndNumbers_KeepForbiddenBreaksIntact() {
        var layout = new TextLayout();
        var provider = new MockFontProvider(defaultAdvance: 10f, wideAdvance: 20f);

        // CJK closing punctuation '。' (CL) must not start a new line: pulls '好' down with it.
        // "你好。" = 20 + 20 + 20 = 60; MaxWidth = 40 -> "你" (20) / "好。" (40)
        var cjkOpts = new TextLayoutOptions(MaxWidth: 40f);
        layout.Build("你好。", in DefaultStyle, in cjkOpts, in provider);
        Assert.Equal(["你", "好。"], GetLineTexts(layout));

        // Numeric expressions "$-1,234.56" (PR × HY NU) and "-50%" (HY × NU × PO) must wrap as intact units
        var numOpts = new TextLayoutOptions(MaxWidth: 110f);
        layout.Build("Pay $-1,234.56", in DefaultStyle, in numOpts, in provider);
        Assert.Equal(["Pay", "$-1,234.56"], GetTrimmedLineTexts(layout));

        var pctOpts = new TextLayoutOptions(MaxWidth: 60f);
        layout.Build("Off -50%", in DefaultStyle, in pctOpts, in provider);
        Assert.Equal(["Off", "-50%"], GetTrimmedLineTexts(layout));

        // NBSP (U+00A0) prevents breaking between "foo" and "bar"
        var nbspOpts = new TextLayoutOptions(MaxWidth: 50f, Wrapping: TextWrapping.Wrap);
        layout.Build("foo\u00A0bar", in DefaultStyle, in nbspOpts, in provider);
        Assert.Equal(["foo\u00A0bar"], GetLineTexts(layout));

        // ZWSP (U+200B) allows breaking between "abcd" and "efgh"
        var zwspOpts = new TextLayoutOptions(MaxWidth: 50f);
        layout.Build("abcd\u200Befgh", in DefaultStyle, in zwspOpts, in provider);
        Assert.Equal(["abcd\u200B", "efgh"], GetLineTexts(layout));
    }

    [Fact]
    public void Build_ClusterDominance_NeverSplitsGraphemeClusters() {
        var layout = new TextLayout();
        var provider = new MockFontProvider(defaultAdvance: 10f, wideAdvance: 20f);

        // Combining acute accent ("e\u0301"), ZWJ family emoji, and flag regional indicator pair
        const string input = "e\u0301👨‍👩‍👧‍👦🇯🇵";
        var narrowOpts = new TextLayoutOptions(MaxWidth: 1f, Wrapping: TextWrapping.WrapWithOverflow);
        layout.Build(input, in DefaultStyle, in narrowOpts, in provider);

        Assert.Equal(["e\u0301", "👨‍👩‍👧‍👦", "🇯🇵"], GetLineTexts(layout));
        Assert.Equal(3, layout.Clusters.Length);
        Assert.Equal(0, layout.Clusters[0].CharIndex);
        Assert.Equal(2, layout.Clusters[0].CharLength);
        Assert.Equal(2, layout.Clusters[1].CharIndex);
        Assert.Equal(11, layout.Clusters[1].CharLength);
        Assert.Equal(13, layout.Clusters[2].CharIndex);
        Assert.Equal(4, layout.Clusters[2].CharLength);
    }

    [Fact]
    public void Build_UltraNarrowContainerAndLoneSurrogates_TerminateMonotonically() {
        var layout = new TextLayout();
        var provider = new MockFontProvider(defaultAdvance: 10f);

        // Lone high surrogate + 'A' + lone low surrogate at MaxWidth = 0
        var malformed = new string(['\uD800', 'A', '\uDC00']);
        var zeroWidth = new TextLayoutOptions(MaxWidth: 0f, Wrapping: TextWrapping.WrapWithOverflow);
        layout.Build(malformed, in DefaultStyle, in zeroWidth, in provider);

        Assert.Equal(3, layout.Lines.Length);
        Assert.Equal(3, layout.Clusters.Length);
        for (var i = 0; i < 3; i++) {
            Assert.Equal(i, layout.Clusters[i].CharIndex);
            Assert.Equal(1, layout.Clusters[i].CharLength);
            Assert.Equal(i, layout.Clusters[i].LineIndex);
        }
    }

    [Fact]
    public void Build_CursorRewind_ResetsKerningOnNextLine() {
        var kerning = new Dictionary<(uint, int), float> {
            [('A', 'V')] = -3f,
            [(' ', 'A')] = -2f
        };
        var provider = new MockFontProvider(defaultAdvance: 10f, kerningPairs: kerning);
        var layout = new TextLayout();

        // "Hi " = 30, "AV" = 10 + (-3 + 10) = 17; if ' ' + 'A' had kerning -2, total would be 45;
        // MaxWidth = 40 forces rewind to after "Hi ", so "AV" moves to line 1 with 'A' starting cleanly at X = 0.
        var options = new TextLayoutOptions(MaxWidth: 40f);
        layout.Build("Hi AV", in DefaultStyle, in options, in provider);

        Assert.Equal(["Hi", "AV"], GetTrimmedLineTexts(layout));
        Assert.Equal(20f, layout.Lines[0].Width);
        Assert.Equal(17f, layout.Lines[1].Width);

        var line1Run = layout.Runs[layout.Lines[1].RunStart];
        Assert.Equal("AV", layout.GetRunText(in line1Run).ToString());
        Assert.Equal(0f, line1Run.X);
        Assert.Equal(17f, line1Run.Width);
        Assert.Equal(0f, layout.Glyphs[line1Run.GlyphStart].X);
        Assert.Equal(7f, layout.Glyphs[line1Run.GlyphStart + 1].X);
    }

    [Fact]
    public void Build_Tabs_SnapToStopsSplitRunsResetKerningAndRewindAccurately() {
        var kerning = new Dictionary<(uint, int), float> {
            [('A', 'V')] = -4f
        };
        var provider = new MockFontProvider(defaultAdvance: 10f, tabAdvance: 40f, kerningPairs: kerning);
        var styleWithSpacing = DefaultStyle with { LetterSpacing = 2f };
        var layout = new TextLayout();

        // 'A' at X=0..10 -> '\t' jumps 10..40 -> 'V' must start right at X=40 (no kerning, no LetterSpacing after '\t')
        layout.Build("A\tV", in styleWithSpacing, in TextLayoutOptions.Default, in provider);
        Assert.Equal(1, layout.Lines.Length);
        Assert.Equal(50f, layout.Lines[0].Width);
        Assert.Equal(2, layout.Runs.Length);
        Assert.Equal("A", layout.GetRunText(in layout.Runs[0]).ToString());
        Assert.Equal("V", layout.GetRunText(in layout.Runs[1]).ToString());
        Assert.Equal(0f, layout.Runs[0].X);
        Assert.Equal(40f, layout.Runs[1].X);
        Assert.Equal(40f, layout.Glyphs[layout.Runs[1].GlyphStart].X);

        // Cursor rewind across a tab: "a\tbc defg" with MaxWidth = 70
        // Line 0: 'a'(10) + '\t'(->40) + "bc"(->60) + ' '(->70), then "defg" overflows -> rewinds after "bc "
        var wrapOpts = new TextLayoutOptions(MaxWidth: 70f);
        layout.Build("a\tbc defg", in DefaultStyle, in wrapOpts, in provider);
        Assert.Equal(["a\tbc", "defg"], GetTrimmedLineTexts(layout));
        Assert.Equal(60f, layout.Lines[0].Width);
        Assert.Equal(70f, layout.Lines[0].FullWidth);
        Assert.Equal(40f, layout.Lines[1].Width);
        Assert.Equal(0f, layout.Runs[layout.Lines[1].RunStart].X);
    }

    [Fact]
    public void Build_SoftHyphen_IsZeroWidthInvisibleBreakThatSplitsRuns() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var style = DefaultStyle with { LetterSpacing = 2f };
        var layout = new TextLayout();

        // Unbroken: "ab\u00ADcd" -> zero-width split into runs "ab" and "cd", preserving one LetterSpacing between 'b' and 'c'
        // X: 'a'=0, 'b'=12, '\u00AD'=22(w=0), 'c'=24, 'd'=36 -> total width = 46
        layout.Build("ab\u00ADcd", in style, in TextLayoutOptions.Default, in provider);
        Assert.Equal(1, layout.Lines.Length);
        Assert.Equal(46f, layout.Lines[0].Width);
        Assert.Equal(2, layout.Runs.Length);
        Assert.Equal("ab", layout.GetRunText(in layout.Runs[0]).ToString());
        Assert.Equal("cd", layout.GetRunText(in layout.Runs[1]).ToString());
        Assert.Equal(0f, layout.Runs[0].X);
        Assert.Equal(22f, layout.Runs[0].Width);
        Assert.Equal(24f, layout.Runs[1].X);
        Assert.Equal(22f, layout.Runs[1].Width);
        Assert.DoesNotContain('\u00AD', layout.GetRunText(in layout.Runs[0]).ToString());
        Assert.DoesNotContain('\u00AD', layout.GetRunText(in layout.Runs[1]).ToString());

        // Broken at soft hyphen: MaxWidth = 25 wraps cleanly after "ab\u00AD" without synthesizing visible '-'
        var wrapOpts = new TextLayoutOptions(MaxWidth: 25f);
        layout.Build("ab\u00ADcd", in DefaultStyle, in wrapOpts, in provider);
        Assert.Equal(2, layout.Lines.Length);
        Assert.Equal(20f, layout.Lines[0].Width);
        Assert.Equal(20f, layout.Lines[1].Width);
        Assert.Equal("ab", layout.GetRunText(in layout.Runs[layout.Lines[0].RunStart]).ToString());
        Assert.Equal("cd", layout.GetRunText(in layout.Runs[layout.Lines[1].RunStart]).ToString());
    }

    [Fact]
    public void Build_FallbackFonts_CoalesceRunsByResolvedFontIncludingAcrossRewind() {
        var provider = new MockFontProvider(defaultAdvance: 10f, wideAdvance: 20f, enableCjkEmojiFallback: true);
        var layout = new TextLayout();

        // "Hi中世界 ok": "Hi"(20, Font0) + "中"(20, Font1) + "世"(20, Font1) + "界"(20, Font1) + " "(10) + "ok"(20)
        // With MaxWidth = 60: line 0 gets "Hi中世" (60), line 1 gets "界 ok" (50)
        var options = new TextLayoutOptions(MaxWidth: 60f);
        layout.Build("Hi中世界 ok", in DefaultStyle, in options, in provider);

        Assert.Equal(["Hi中世", "界 ok"], GetTrimmedLineTexts(layout));

        var line0Runs = layout.Runs.Slice(layout.Lines[0].RunStart, layout.Lines[0].RunCount);
        Assert.Equal(2, line0Runs.Length);
        Assert.Equal("Hi", layout.GetRunText(in line0Runs[0]).ToString());
        Assert.Equal(MockFontProvider.DefaultFont, line0Runs[0].Font);
        Assert.Equal(0f, line0Runs[0].X);
        Assert.Equal(20f, line0Runs[0].Width);
        Assert.Equal("中世", layout.GetRunText(in line0Runs[1]).ToString());
        Assert.Equal(MockFontProvider.FallbackFontId, line0Runs[1].Font);
        Assert.Equal(20f, line0Runs[1].X);
        Assert.Equal(40f, line0Runs[1].Width);

        var line1Runs = layout.Runs.Slice(layout.Lines[1].RunStart, layout.Lines[1].RunCount);
        Assert.Equal(2, line1Runs.Length);
        Assert.Equal("界", layout.GetRunText(in line1Runs[0]).ToString());
        Assert.Equal(MockFontProvider.FallbackFontId, line1Runs[0].Font);
        Assert.Equal(0f, line1Runs[0].X);
        Assert.Equal(" ok", layout.GetRunText(in line1Runs[1]).ToString());
        Assert.Equal(MockFontProvider.DefaultFont, line1Runs[1].Font);
        Assert.Equal(20f, line1Runs[1].X);
    }

    [Fact]
    public void Build_PreWrapSpacesAndHardBreaks_PreserveIndentationAndIgnoreTrailingSpacesInAlignment() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var layout = new TextLayout();

        // Trailing spaces on line 0 exceed MaxWidth (50) without wrapping early;
        // Center alignment uses trimmed width (40 -> offsetX = 5), not FullWidth (80).
        // Leading spaces after '\n' on line 1 are preserved as visible indentation.
        var options = new TextLayoutOptions(
            MaxWidth: 50f,
            HorizontalAlignment: TextHorizontalAlignment.Center
        );
        layout.Build("abcd    \n  xy", in DefaultStyle, in options, in provider);

        Assert.Equal(2, layout.Lines.Length);
        Assert.Equal("abcd", GetTrimmedLineText(layout, 0));
        Assert.Equal(40f, layout.Lines[0].Width);
        Assert.Equal(80f, layout.Lines[0].FullWidth);
        Assert.Equal(5f, layout.Lines[0].X);

        Assert.Equal("  xy", GetTrimmedLineText(layout, 1));
        Assert.Equal(40f, layout.Lines[1].Width);
        Assert.Equal(5f, layout.Lines[1].X);
        Assert.Equal(25f, layout.Glyphs[layout.Runs[layout.Lines[1].RunStart].GlyphStart + 2].X);
    }

    [Fact]
    public void Build_HardBreaks_HandleAllMandatoryBreaksAndTrailingEmptyLine() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var layout = new TextLayout();

        layout.Build("a\r\nb\nc\u2028", in DefaultStyle, in TextLayoutOptions.Default, in provider);
        Assert.Equal(4, layout.Lines.Length);
        Assert.Equal(["a", "b", "c", ""], GetTrimmedLineTexts(layout));
        Assert.Equal(7, layout.Lines[3].TextStart);
        Assert.Equal(0, layout.Lines[3].TextLength);
        Assert.Equal(0f, layout.Lines[3].Width);
    }

    [Fact]
    public void Build_HorizontalAndVerticalAlignment_ShiftLinesRunsGlyphsAndClustersTogether() {
        var provider = new MockFontProvider(
            defaultAdvance: 10f,
            metrics: new FontMetrics(Ascent: 12f, Descent: -4f, LineGap: 2f, LineHeight: 20f)
        );
        var layout = new TextLayout();

        // 2 lines (height = 40) inside MaxWidth = 100, MaxHeight = 100 -> Center Y offset = 30
        // Line 0 "ab" (width 20) Right -> offsetX = 80; Line 1 "abcd" (width 40) Right -> offsetX = 60
        var options = new TextLayoutOptions(
            MaxWidth: 100f,
            MaxHeight: 100f,
            HorizontalAlignment: TextHorizontalAlignment.Right,
            VerticalAlignment: TextVerticalAlignment.Center
        );
        layout.Build("ab\nabcd", in DefaultStyle, in options, in provider);

        Assert.Equal(new TextSize(40f, 40f), layout.Bounds);

        var line0 = layout.Lines[0];
        Assert.Equal(80f, line0.X);
        Assert.Equal(30f, line0.Top);
        Assert.Equal(42f, line0.Baseline);
        var run0 = layout.Runs[line0.RunStart];
        Assert.Equal(80f, run0.X);
        Assert.Equal(30f, run0.Top);
        Assert.Equal(42f, run0.BaselineY);
        Assert.Equal(80f, layout.Glyphs[run0.GlyphStart].X);
        Assert.Equal(42f, layout.Glyphs[run0.GlyphStart].BaselineY);
        Assert.Equal(80f, layout.Clusters[line0.ClusterStart].X);

        var line1 = layout.Lines[1];
        Assert.Equal(60f, line1.X);
        Assert.Equal(50f, line1.Top);
        Assert.Equal(62f, line1.Baseline);
        Assert.Equal(60f, layout.Clusters[line1.ClusterStart].X);
    }

    [Fact]
    public void Build_MaxLinesAndMaxHeight_ClipAndEllipsisBehaveCorrectly() {
        var provider = new MockFontProvider(
            defaultAdvance: 10f,
            metrics: new FontMetrics(Ascent: 12f, Descent: -4f, LineGap: 2f, LineHeight: 20f)
        );
        var layout = new TextLayout();

        // MaxLines = 1 + Ellipsis on multi-line text strips trailing space before appending "…"
        var maxLinesEllipsis = new TextLayoutOptions(MaxWidth: 60f, MaxLines: 1, Overflow: TextOverflow.Ellipsis);
        layout.Build("Hello world", in DefaultStyle, in maxLinesEllipsis, in provider);
        Assert.True(layout.IsTruncated);
        Assert.Equal(1, layout.Lines.Length);
        Assert.Equal(60f, layout.Lines[0].Width);
        Assert.Equal(2, layout.Runs.Length);
        Assert.Equal("Hello", layout.GetRunText(in layout.Runs[0]).ToString());
        Assert.Equal("…", layout.GetRunText(in layout.Runs[1]).ToString());
        Assert.True(layout.Runs[1].IsSynthesized);

        // MaxHeight allows 1 line (20 <= 35 < 40) + Clip
        var maxHeightClip = new TextLayoutOptions(MaxHeight: 35f, Overflow: TextOverflow.Clip);
        layout.Build("L1\nL2\nL3", in DefaultStyle, in maxHeightClip, in provider);
        Assert.True(layout.IsTruncated);
        Assert.Equal(1, layout.Lines.Length);
        Assert.Equal("L1", GetTrimmedLineText(layout, 0));

        // MaxHeight smaller than a single line -> 0 lines, IsTruncated = true
        var tooShort = new TextLayoutOptions(MaxHeight: 10f, Overflow: TextOverflow.Ellipsis);
        layout.Build("L1", in DefaultStyle, in tooShort, in provider);
        Assert.True(layout.IsTruncated);
        Assert.True(layout.Lines.IsEmpty);
        Assert.True(layout.Runs.IsEmpty);
        Assert.True(layout.Glyphs.IsEmpty);
        Assert.True(layout.Clusters.IsEmpty);
        Assert.Equal(default, layout.Bounds);
    }

    [Fact]
    public void Build_NoWrapEllipsis_TrimsAndAlignsAndSuppressesWhenTooNarrow() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var layout = new TextLayout();

        // NoWrap + MaxWidth = 55 + EllipsisText = "..." (30px) -> fits "ab" (20px) + "..." (30px) = 50px, centered at X = 2.5
        var options = new TextLayoutOptions(
            MaxWidth: 55f,
            HorizontalAlignment: TextHorizontalAlignment.Center,
            Wrapping: TextWrapping.NoWrap,
            Overflow: TextOverflow.Ellipsis,
            EllipsisText: "..."
        );
        layout.Build("abcdef", in DefaultStyle, in options, in provider);
        Assert.True(layout.IsTruncated);
        Assert.Equal(1, layout.Lines.Length);
        Assert.Equal(50f, layout.Lines[0].Width);
        Assert.Equal(2.5f, layout.Lines[0].X);
        Assert.Equal(2, layout.Runs.Length);
        Assert.Equal("ab", layout.GetRunText(in layout.Runs[0]).ToString());
        Assert.Equal("...", layout.GetRunText(in layout.Runs[1]).ToString());
        Assert.Equal(2.5f, layout.Runs[0].X);
        Assert.Equal(22.5f, layout.Runs[1].X);

        // Container narrower than ellipsis itself (25 < 30) clears the line and suppresses ellipsis
        var ultraNarrow = options with { MaxWidth = 25f };
        layout.Build("abcdef", in DefaultStyle, in ultraNarrow, in provider);
        Assert.True(layout.IsTruncated);
        Assert.Equal(1, layout.Lines.Length);
        Assert.Equal(0f, layout.Lines[0].Width);
        Assert.True(layout.Runs.IsEmpty);
        Assert.True(layout.Glyphs.IsEmpty);
    }

    [Fact]
    public void Build_LetterSpacing_AppliesOnceBetweenClustersNotInsideCombiningMarks() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var style = DefaultStyle with { LetterSpacing = 4f };
        var layout = new TextLayout();

        // "e\u0301a" has 2 grapheme clusters -> width = 10 + 4 + 10 = 24 (NOT 10 + 4 + 0 + 4 + 10)
        layout.Build("e\u0301a", in style, in TextLayoutOptions.Default, in provider);
        Assert.Equal(1, layout.Lines.Length);
        Assert.Equal(24f, layout.Lines[0].Width);
        Assert.Equal(1, layout.Runs.Length);
        Assert.True(layout.Runs[0].HasLetterSpacing);
        Assert.Equal(24f, layout.Runs[0].Width);
        Assert.Equal(3, layout.Glyphs.Length);
        Assert.Equal(0f, layout.Glyphs[0].X);   // 'e'
        Assert.Equal(10f, layout.Glyphs[1].X);  // '\u0301'
        Assert.Equal(14f, layout.Glyphs[2].X);  // 'a'
    }

    [Fact]
    public void Build_LetterSpacingWithZeroWidthAndNegativeSpacing_PreservesMonotonicClustersAndWidth() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var layout = new TextLayout();

        // Positive LetterSpacing: ZWSP does not add phantom trailing width or duplicate inter-cluster spacing
        var posStyle = DefaultStyle with { LetterSpacing = 4f };
        layout.Build("a\u200B", in posStyle, in TextLayoutOptions.Default, in provider);
        Assert.Equal(10f, layout.Lines[0].Width);

        layout.Build("a\u200Bb", in posStyle, in TextLayoutOptions.Default, in provider);
        Assert.Equal(24f, layout.Lines[0].Width);
        Assert.Equal(14f, layout.Glyphs[2].X);

        // Negative LetterSpacing with soft hyphen / ZWSP preserves monotonic Clusters.X for HitTest and non-negative line width
        var negStyle = DefaultStyle with { LetterSpacing = -2f };
        layout.Build("a\u00ADb", in negStyle, in TextLayoutOptions.Default, in provider);
        Assert.Equal(18f, layout.Lines[0].Width);
        Assert.Equal([0f, 8f, 8f], layout.Clusters.ToArray().Select(static c => c.X).ToArray());
        Assert.Equal(2, layout.HitTest(9f, 5f).CharIndex);

        layout.Build("a\u200Bb", in negStyle, in TextLayoutOptions.Default, in provider);
        Assert.Equal(18f, layout.Lines[0].Width);
        Assert.Equal([0f, 8f, 8f], layout.Clusters.ToArray().Select(static c => c.X).ToArray());

        layout.Build("\u200B\u200B", in negStyle, in TextLayoutOptions.Default, in provider);
        Assert.Equal(0f, layout.Lines[0].Width);
        Assert.Equal(0f, layout.Lines[0].FullWidth);

        // Wrapping at soft hyphen under negative LetterSpacing keeps line 0's soft-hyphen cluster at line 0 end
        var wrapAtShy = new TextLayoutOptions(MaxWidth: 12f);
        layout.Build("a\u00ADb", in negStyle, in wrapAtShy, in provider);
        Assert.Equal(2, layout.Lines.Length);
        Assert.Equal(10f, layout.Clusters[1].X);
        Assert.Equal(0f, layout.Clusters[2].X);

        // Extreme negative or NaN LetterSpacing never produces negative widths or NaN runs
        var extremeNeg = DefaultStyle with { LetterSpacing = -15f };
        layout.Build("abcd", in extremeNeg, in TextLayoutOptions.Default, in provider);
        Assert.True(layout.Lines[0].Width >= 0f);
        for (var i = 1; i < layout.Clusters.Length; i++)
            Assert.True(layout.Clusters[i].X >= layout.Clusters[i - 1].X);

        var nanStyle = DefaultStyle with { LetterSpacing = float.NaN };
        layout.Build("ab", in nanStyle, in TextLayoutOptions.Default, in provider);
        Assert.Equal(20f, layout.Lines[0].Width);
        Assert.False(layout.Runs[0].HasLetterSpacing);
    }

    [Fact]
    public void Build_EllipsisWithLetterSpacing_AppliesLeadingGapAndRespectsMaxWidth() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var style = DefaultStyle with { LetterSpacing = 4f };
        var layout = new TextLayout();

        // 'a'(0..10) + gap(4) + "..."(14..24, 28..38, 42..52) = 52 <= 60
        var fitOpts = new TextLayoutOptions(
            MaxWidth: 60f,
            Wrapping: TextWrapping.NoWrap,
            Overflow: TextOverflow.Ellipsis,
            EllipsisText: "..."
        );
        layout.Build("abcdef", in style, in fitOpts, in provider);
        Assert.True(layout.IsTruncated);
        Assert.Equal(52f, layout.Lines[0].Width);
        Assert.Equal([0f, 14f, 28f, 42f], layout.Glyphs.ToArray().Select(static g => g.X).ToArray());

        // When MaxWidth = 50 cannot fit 'a'(10) + gap(4) + "..."(38) = 52, trims 'a' and emits ellipsis-only (38 <= 50)
        var tightOpts = fitOpts with { MaxWidth = 50f };
        layout.Build("abcdef", in style, in tightOpts, in provider);
        Assert.True(layout.IsTruncated);
        Assert.Equal(38f, layout.Lines[0].Width);
        Assert.Equal([0f, 14f, 28f], layout.Glyphs.ToArray().Select(static g => g.X).ToArray());

        // Negative LetterSpacing never lets an overflowing kept cluster survive MaxWidth during ellipsis trimming
        var narrowDotProvider = new MockFontProvider(
            defaultAdvance: 10f,
            wideAdvance: 20f,
            customAdvances: new Dictionary<int, float> { ['.'] = 3f }
        );
        var negStyle = DefaultStyle with { LetterSpacing = -5f };
        var negEllipsisOpts = fitOpts with { MaxWidth = 19f, EllipsisText = "..." };
        layout.Build("中.abcdef", in negStyle, in negEllipsisOpts, in narrowDotProvider);
        Assert.True(layout.IsTruncated);
        Assert.True(layout.Lines[0].Width <= negEllipsisOpts.MaxWidth);
        Assert.True(layout.Bounds.Width <= negEllipsisOpts.MaxWidth);
    }

    [Fact]
    public void Build_KerningCancelingOrExceedingAdvance_PreservesSpacingAndMonotonicClusters() {
        var equalProvider = new MockFontProvider(
            defaultAdvance: 10f,
            customAdvances: new Dictionary<int, float> { ['.'] = 3f },
            kerningPairs: new Dictionary<(uint, int), float> { [('T', '.')] = -3f }
        );
        var spaced = DefaultStyle with { LetterSpacing = 4f };
        var layout = new TextLayout();

        // 'T'(0..10) +4 -> 14, kerning -3 -> '.'(11..14), +4 -> '!'(18..28): '.' must not be treated as a zero-width mark
        layout.Build("T.!", in spaced, in TextLayoutOptions.Default, in equalProvider);
        Assert.Equal([0f, 11f, 18f], layout.Glyphs.ToArray().Select(static g => g.X).ToArray());
        Assert.Equal(28f, layout.Lines[0].Width);

        // Same kerning-canceled positive-advance cluster before overflow ellipsis must retain its LetterSpacing
        var ellOpts = new TextLayoutOptions(MaxWidth: 100f, MaxLines: 1, Overflow: TextOverflow.Ellipsis);
        layout.Build("T.\nNext", in spaced, in ellOpts, in equalProvider);
        Assert.True(layout.IsTruncated);
        Assert.Equal([0f, 11f, 18f], layout.Glyphs.ToArray().Select(static g => g.X).ToArray());
        Assert.Equal(28f, layout.Lines[0].Width);

        // And when MaxWidth=25 cannot fit "T." + gap(4) + "…"(10) = 28, trims '.' to keep "T…" (24 <= 25)
        layout.Build("T.\nNext", in spaced, ellOpts with { MaxWidth = 25f }, in equalProvider);
        Assert.Equal(2, layout.Runs.Length);
        Assert.Equal("T", layout.GetRunText(in layout.Runs[0]).ToString());
        Assert.Equal("…", layout.GetRunText(in layout.Runs[1]).ToString());
        Assert.Equal(24f, layout.Lines[0].Width);

        // Trailing zero-width cluster after kerning-canceled '.' still inherits '.' spacing before ellipsis
        layout.Build("T.\u200B\nNext", in spaced, in ellOpts, in equalProvider);
        Assert.Equal([0f, 11f, 14f, 18f], layout.Glyphs.ToArray().Select(static g => g.X).ToArray());
        Assert.Equal(28f, layout.Lines[0].Width);

        // Kerning magnitude exceeding advance never produces negative cluster widths or non-monotonic cluster X
        var strongProvider = new MockFontProvider(
            defaultAdvance: 10f,
            customAdvances: new Dictionary<int, float> { ['.'] = 3f },
            kerningPairs: new Dictionary<(uint, int), float> { [('T', '.')] = -4f }
        );
        layout.Build("T.!", in DefaultStyle, in TextLayoutOptions.Default, in strongProvider);
        Assert.Equal(3, layout.Clusters.Length);
        for (var i = 0; i < layout.Clusters.Length; i++) {
            Assert.True(layout.Clusters[i].Width >= 0f);
            if (i > 0)
                Assert.True(layout.Clusters[i].X >= layout.Clusters[i - 1].X);
        }

        // Intra-cluster combining mark with negative kerning repositions the mark over its base
        // without shrinking cluster, line, or bounds width below the base glyph's advance envelope
        var markKernProvider = new MockFontProvider(
            defaultAdvance: 10f,
            kerningPairs: new Dictionary<(uint, int), float> { [('e', '\u0301')] = -5f }
        );
        layout.Build("e\u0301a", in DefaultStyle, in TextLayoutOptions.Default, in markKernProvider);
        Assert.Equal([0f, 5f, 10f], layout.Glyphs.ToArray().Select(static g => g.X).ToArray());
        Assert.Equal(10f, layout.Clusters[0].Width);
        Assert.Equal(10f, layout.Clusters[1].X);
        Assert.Equal(20f, layout.Lines[0].Width);
        Assert.Equal(20f, layout.Runs[0].Width);
        Assert.Equal(20f, layout.Bounds.Width);
        Assert.Equal(10f, layout.GetCaretRect(2).X);
        Assert.True(layout.HitTest(7.5f, 9f).IsInsideText);
    }

    [Fact]
    public void Build_WideFollowedByNarrowUnderNegativeLetterSpacing_PreservesLineAndRunWidthEnvelope() {
        var provider = new MockFontProvider(
            defaultAdvance: 10f,
            wideAdvance: 20f,
            customAdvances: new Dictionary<int, float> { ['.'] = 3f }
        );
        var style = DefaultStyle with { LetterSpacing = -5f, UserTag = 7 };
        var layout = new TextLayout();

        // '中' spans [0, 20], '.' spans [15, 18] -> line, run, and bounds must keep the full [0, 20] envelope
        layout.Build("中.", in style, in TextLayoutOptions.Default, in provider);
        Assert.Equal(20f, layout.Lines[0].Width);
        Assert.Equal(20f, layout.Lines[0].FullWidth);
        Assert.Equal(20f, layout.Bounds.Width);
        Assert.Equal(20f, layout.Runs[0].Width);

        var hit = layout.HitTest(19f, 5f);
        Assert.True(hit.IsInsideText);
        Assert.Equal(7, hit.UserTag);

        // Internal space extending past a narrower following cluster under negative LetterSpacing:
        // 'A' [0, 10], ' ' [2, 12], '.' [4, 7] -> line width, full width, bounds, hit-test, and wrapping must honor [0, 12]
        var negSpaceStyle = DefaultStyle with { LetterSpacing = -8f, Decorations = TextDecorations.Underline, UserTag = 7 };
        layout.Build("A .", in negSpaceStyle, in TextLayoutOptions.Default, in provider);
        Assert.Equal(12f, layout.Runs[0].Width);
        Assert.Equal(12f, layout.Lines[0].Width);
        Assert.Equal(12f, layout.Lines[0].FullWidth);
        Assert.Equal(12f, layout.Bounds.Width);
        Assert.Equal(12f, layout.Decorations[0].Width);
        var hitSpace = layout.HitTest(11f, 5f);
        Assert.True(hitSpace.IsInsideText);
        Assert.Equal(7, hitSpace.UserTag);

        layout.Build("A .", in negSpaceStyle, new TextLayoutOptions(MaxWidth: 11f), in provider);
        Assert.Equal(2, layout.Lines.Length);
        Assert.Equal(10f, layout.Lines[0].Width);
        Assert.Equal(12f, layout.Lines[0].FullWidth);
        Assert.Equal(3f, layout.Lines[1].Width);

        // Trailing wider space followed by narrower space under negative LetterSpacing preserves FullWidth envelope
        var scaledProvider = new MockFontProvider(defaultAdvance: 10f, spaceAdvance: 10f, scaleWithFontSize: true);
        var builder = new TextLayoutBuilder()
            .Append("A", DefaultStyle with { FontSize = 16f, LetterSpacing = -8f })
            .Append(" ", DefaultStyle with { FontSize = 32f, LetterSpacing = -12f })
            .Append(" ", DefaultStyle with { FontSize = 12f });
        layout.Build(builder, in TextLayoutOptions.Default, in scaledProvider);
        Assert.Equal(10f, layout.Lines[0].Width);
        Assert.Equal(22f, layout.Lines[0].FullWidth);
    }

    [Fact]
    public void Build_CombiningMarkUnderNegativeLetterSpacing_PreservesMarkPositionAndSyncsZeroWidthClusters() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var negStyle = DefaultStyle with { LetterSpacing = -4f };
        var layout = new TextLayout();

        // Combining mark '\u0301' belongs to positive-width cluster "e\u0301" and must stay at X=10 (not dragged to 'a'@6)
        layout.Build("e\u0301a", in negStyle, in TextLayoutOptions.Default, in provider);
        Assert.Equal([0f, 10f, 6f], layout.Glyphs.ToArray().Select(static g => g.X).ToArray());

        // Same invariant when followed by a synthesized ellipsis
        var ellOpts = new TextLayoutOptions(MaxWidth: 100f, MaxLines: 1, Overflow: TextOverflow.Ellipsis);
        layout.Build("e\u0301\nNext", in negStyle, in ellOpts, in provider);
        Assert.True(layout.IsTruncated);
        Assert.Equal([0f, 10f, 6f], layout.Glyphs.ToArray().Select(static g => g.X).ToArray());
        Assert.Equal(16f, layout.Lines[0].Width);

        // Standalone zero-width cluster '\u200B' after "e\u0301" syncs to 'a'@6 while '\u0301' stays anchored at 10
        layout.Build("e\u0301\u200Ba", in negStyle, in TextLayoutOptions.Default, in provider);
        Assert.Equal([0f, 10f, 6f, 6f], layout.Glyphs.ToArray().Select(static g => g.X).ToArray());
        Assert.Equal([0f, 6f, 6f], layout.Clusters.ToArray().Select(static c => c.X).ToArray());

        // Combining mark inside EllipsisText itself is also preserved under negative LetterSpacing
        var markEllOpts = ellOpts with { EllipsisText = "e\u0301." };
        layout.Build("A\nNext", in negStyle, in markEllOpts, in provider);
        // 'A'@0, ellipsis 'e'@6 + '\u0301'@16 + '.'@12
        Assert.Equal([0f, 6f, 16f, 12f], layout.Glyphs.ToArray().Select(static g => g.X).ToArray());
    }

    [Fact]
    public void Build_TrailingZeroWidthClusterWithNegativeLetterSpacingAndEllipsis_PreservesNegativeGap() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var negStyle = DefaultStyle with { LetterSpacing = -4f };
        var ellOpts = new TextLayoutOptions(MaxWidth: 100f, MaxLines: 1, Overflow: TextOverflow.Ellipsis);
        var layout = new TextLayout();

        // "A\u200B\nB" must produce the same ellipsis placement (X=6, Width=16) as "A\nB"
        layout.Build("A\u200B\nB", in negStyle, in ellOpts, in provider);
        Assert.True(layout.IsTruncated);
        Assert.Equal(16f, layout.Lines[0].Width);
        Assert.Equal([0f, 6f], layout.Runs.ToArray().Select(static r => r.X).ToArray());
        Assert.Equal([0f, 6f, 6f], layout.Glyphs.ToArray().Select(static g => g.X).ToArray());
        Assert.Equal([0f, 6f], layout.Clusters.ToArray().Select(static c => c.X).ToArray());

        // Trailing space pulled '\u200B' to 6 before being trimmed; ellipsis must still start at 6 (not double-shifted to 2)
        layout.Build("A\u200B \nB", in negStyle, in ellOpts, in provider);
        Assert.True(layout.IsTruncated);
        Assert.Equal(16f, layout.Lines[0].Width);
        Assert.Equal([0f, 6f], layout.Runs.ToArray().Select(static r => r.X).ToArray());
        Assert.Equal([0f, 6f, 6f], layout.Glyphs.ToArray().Select(static g => g.X).ToArray());

        // Tab resets letter-spacing predecessor even when followed by a zero-width cluster before ellipsis
        layout.Build("A\t\u200B\nB", in negStyle, in ellOpts, in provider);
        Assert.True(layout.IsTruncated);
        Assert.Equal(50f, layout.Lines[0].Width);
        Assert.Equal(40f, layout.Runs[^1].X);

        // Long run of trailing zero-width clusters under positive LetterSpacing trims cleanly in linear time
        var posStyle = DefaultStyle with { LetterSpacing = 1f };
        var zwspOverflow = "AAAAAAAAA" + new string('\u200B', 4000) + "\nB";
        var tightEllOpts = new TextLayoutOptions(MaxWidth: 100f, MaxLines: 1, Wrapping: TextWrapping.NoWrap, Overflow: TextOverflow.Ellipsis);
        layout.Build(zwspOverflow, in posStyle, in tightEllOpts, in provider);
        Assert.True(layout.IsTruncated);
        Assert.Equal("AAAAAAAA", GetTrimmedLineText(layout, 0));
        Assert.Equal(98f, layout.Lines[0].Width); // 8*'A' (87) + gap (1) + ellipsis (10)
    }

    [Fact]
    public void Build_ZeroWidthClusterBeforeSoftBreakRewindUnderNegativeLetterSpacing_PreservesGeometry() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var negStyle = DefaultStyle with { LetterSpacing = -6f };
        var wrapOpts = new TextLayoutOptions(MaxWidth: 15f);
        var layout = new TextLayout();

        // Soft hyphen before rewind: 'b' shifts left to 4, then 'c' overflows 15 and rewinds to soft break after '\u00AD'.
        // Line 0's '\u00AD' cluster must remain at X=10 (not corrupted to 4).
        layout.Build("a\u00ADbc", in negStyle, in wrapOpts, in provider);
        Assert.Equal(["a\u00AD", "bc"], GetLineTexts(layout));
        Assert.Equal([0f, 10f, 0f, 4f], layout.Clusters.ToArray().Select(static c => c.X).ToArray());
        Assert.Equal(10f, layout.GetCaretRect(2, CaretAffinity.Upstream).X);
        var hitShy = layout.HitTest(4.5f, 5f);
        Assert.Equal(0, hitShy.CharIndex);
        Assert.Equal(CaretAffinity.Downstream, hitShy.Affinity);
        Span<TextRect> rects = stackalloc TextRect[4];
        Assert.Equal(1, layout.GetSelectionRects(0, 2, rects));
        Assert.Equal(10f, rects[0].Width);

        // Same invariant for ZWSP ('\u200B') which also emits a zero-width glyph on line 0.
        layout.Build("a\u200Bbc", in negStyle, in wrapOpts, in provider);
        Assert.Equal(["a\u200B", "bc"], GetLineTexts(layout));
        Assert.Equal([0f, 10f, 0f, 4f], layout.Clusters.ToArray().Select(static c => c.X).ToArray());
        Assert.Equal([0f, 10f, 0f, 4f], layout.Glyphs.ToArray().Select(static g => g.X).ToArray());
        Assert.Equal(10f, layout.GetCaretRect(2, CaretAffinity.Upstream).X);
    }

    [Fact]
    public void Build_VerticalLimitEarlyExitAndNoTabFastPath_BoundsProviderCalls() {
        var counters = new ProviderCounters();
        var provider = new CountingFontProvider(new MockFontProvider(defaultAdvance: 10f), counters);
        var layout = new TextLayout();
        var longText = string.Concat(Enumerable.Repeat("Hello world ", 40));

        // MaxLines=1 wraps after the first line and stops without scanning the remaining ~470 characters
        var maxLinesOpts = new TextLayoutOptions(MaxWidth: 120f, MaxLines: 1, Overflow: TextOverflow.Ellipsis);
        layout.Build(longText, in DefaultStyle, in maxLinesOpts, in provider);
        Assert.True(layout.IsTruncated);
        Assert.Equal(1, layout.Lines.Length);
        Assert.Equal(0, counters.TabAdvanceCalls);
        Assert.True(counters.ResolveGlyphCalls < 40, $"Expected early-exit < 40 glyph calls, got {counters.ResolveGlyphCalls}.");

        // Exact-fit MaxHeight (line height 18f): stops immediately after line 0 when more lines remain
        counters.Reset();
        var exactHeightOpts = new TextLayoutOptions(MaxHeight: 18f, Overflow: TextOverflow.Ellipsis);
        layout.Build("Line0\nLine1\nLine2\nLine3", in DefaultStyle, in exactHeightOpts, in provider);
        Assert.True(layout.IsTruncated);
        Assert.Equal(1, layout.Lines.Length);
        Assert.Equal(0, counters.TabAdvanceCalls);
        // 5 chars in "Line0" + 2 ellipsis passes (measure + emit) = 7 glyph calls; never scans Line1..Line3
        Assert.True(counters.ResolveGlyphCalls <= 10, $"Expected <= 10 glyph calls, got {counters.ResolveGlyphCalls}.");

        // Exact-fit MaxHeight with no trailing text must NOT mark truncated
        layout.Build("Line0", in DefaultStyle, in exactHeightOpts, in provider);
        Assert.False(layout.IsTruncated);
        Assert.Equal(1, layout.Lines.Length);

        // Partial MaxHeight (20f fits line 0 = 18f, overflows on line 1 = 36f): stops before lines 2..19
        counters.Reset();
        var partialHeightOpts = new TextLayoutOptions(MaxHeight: 20f, Overflow: TextOverflow.Clip);
        var twentyLines = string.Join('\n', Enumerable.Range(0, 20).Select(static i => $"Row{i:D2}"));
        layout.Build(twentyLines, in DefaultStyle, in partialHeightOpts, in provider);
        Assert.True(layout.IsTruncated);
        Assert.Equal(1, layout.Lines.Length);
        Assert.Equal("Row00\n", GetLineTexts(layout)[0]);
        Assert.Equal(10, counters.ResolveGlyphCalls); // Row00 (5) + Row01 (5)
    }

    [Fact]
    public void Build_SteadyStateReuse_AllocatesZeroBytes() {
        var kerning = new Dictionary<(uint, int), float> { [('A', 'V')] = -2f };
        var provider = new MockFontProvider(
            defaultAdvance: 10f,
            wideAdvance: 20f,
            tabAdvance: 40f,
            kerningPairs: kerning,
            enableCjkEmojiFallback: true
        );
        var style = DefaultStyle with { LetterSpacing = 1f };
        var options = new TextLayoutOptions(
            MaxWidth: 95f,
            MaxLines: 3,
            HorizontalAlignment: TextHorizontalAlignment.Center,
            VerticalAlignment: TextVerticalAlignment.Center,
            MaxHeight: 120f,
            Wrapping: TextWrapping.WrapWithOverflow,
            Overflow: TextOverflow.Ellipsis
        );
        const string sample = "AV\tHello\u00ADworld 你好世界！\nSecond line with trailing spaces   \nThird line overflows here";

        var layout = new TextLayout();

        // Warm up buffers and JIT
        for (var i = 0; i < 4; i++)
            layout.Build(sample, in style, in options, in provider);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var totalChars = 0;
        for (var i = 0; i < 32; i++) {
            layout.Build(sample, in style, in options, in provider);
            foreach (ref readonly var run in layout.Runs)
                totalChars += layout.GetRunText(in run).Length;
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(totalChars > 0);
        Assert.Equal(0L, allocated);
    }

    [Fact]
    public void Build_LineSpacing_AppliesBetweenLinesOnlyAndRespectsMaxHeight() {
        var provider = new MockFontProvider(
            defaultAdvance: 10f,
            metrics: new FontMetrics(Ascent: 12f, Descent: -4f, LineGap: 2f, LineHeight: 20f)
        );
        var layout = new TextLayout();

        // Single line does not receive trailing positive or negative inter-line spacing.
        var posSpacing = new TextLayoutOptions(LineSpacing: 10f);
        layout.Build("Hello", in DefaultStyle, in posSpacing, in provider);
        Assert.Equal(20f, layout.Bounds.Height);
        Assert.Equal(20f, layout.Lines[0].Height);

        var negSpacing = new TextLayoutOptions(LineSpacing: -12f);
        layout.Build("Hello", in DefaultStyle, in negSpacing, in provider);
        Assert.Equal(20f, layout.Bounds.Height);
        Assert.Equal(20f, layout.Lines[0].Height);

        // Two lines with +10 spacing: Top 0 (H=20), Top 30 (H=20) -> Bounds.Height = 50, fits in MaxHeight = 50.
        var fitTwo = new TextLayoutOptions(MaxHeight: 50f, LineSpacing: 10f, Overflow: TextOverflow.Ellipsis);
        layout.Build("L1\nL2", in DefaultStyle, in fitTwo, in provider);
        Assert.Equal(2, layout.Lines.Length);
        Assert.False(layout.IsTruncated);
        Assert.Equal(0f, layout.Lines[0].Top);
        Assert.Equal(20f, layout.Lines[0].Height);
        Assert.Equal(30f, layout.Lines[1].Top);
        Assert.Equal(20f, layout.Lines[1].Height);
        Assert.Equal(50f, layout.Bounds.Height);

        // Third line starts at Top = 60 > MaxHeight = 50 -> truncates to 2 lines with ellipsis.
        layout.Build("L1\nL2\nL3", in DefaultStyle, in fitTwo, in provider);
        Assert.Equal(2, layout.Lines.Length);
        Assert.True(layout.IsTruncated);

        // Negative spacing tightens advance between lines while clamping advance to at least 1.
        var clampNeg = new TextLayoutOptions(LineSpacing: -100f);
        layout.Build("L1\nL2", in DefaultStyle, in clampNeg, in provider);
        Assert.Equal(0f, layout.Lines[0].Top);
        Assert.Equal(1f, layout.Lines[1].Top);
        Assert.Equal(20f, layout.Lines[1].Height);
        Assert.Equal(21f, layout.Bounds.Height);
    }

    [Fact]
    public void Build_LineHeightMultiplier_AppliesHalfLeadingAndDefaultsNonPositiveToOne() {
        var provider = new MockFontProvider(
            defaultAdvance: 10f,
            metrics: new FontMetrics(Ascent: 12f, Descent: -4f, LineGap: 2f, LineHeight: 20f)
        );
        var layout = new TextLayout();

        // 2x multiplier: base=20 -> height=40, halfLeading=+10 -> baseline=22
        var doubleHeight = new TextLayoutOptions(LineHeightMultiplier: 2f);
        layout.Build("Hi", in DefaultStyle, in doubleHeight, in provider);
        Assert.Equal(40f, layout.Lines[0].Height);
        Assert.Equal(22f, layout.Lines[0].Baseline);
        Assert.Equal(22f, layout.Runs[0].BaselineY);
        Assert.Equal(22f, layout.Glyphs[0].BaselineY);

        // 0.5x multiplier: base=20 -> height=10, halfLeading=-5 -> baseline=7 (stays inside [0, 10))
        var halfHeight = new TextLayoutOptions(LineHeightMultiplier: 0.5f);
        layout.Build("Hi", in DefaultStyle, in halfHeight, in provider);
        Assert.Equal(10f, layout.Lines[0].Height);
        Assert.Equal(7f, layout.Lines[0].Baseline);

        // Non-positive and non-finite multipliers default to 1 (both non-empty and empty caret anchor)
        foreach (var invalid in (ReadOnlySpan<float>)[0f, -2f, float.NaN, float.PositiveInfinity]) {
            var opts = new TextLayoutOptions(LineHeightMultiplier: invalid);
            layout.Build("Hi", in DefaultStyle, in opts, in provider);
            Assert.Equal(20f, layout.Lines[0].Height);
            Assert.Equal(12f, layout.Lines[0].Baseline);

            layout.Build(ReadOnlySpan<char>.Empty, in DefaultStyle, in opts, in provider);
            Assert.Equal(20f, layout.GetCaretRect(0).Height);
        }
    }

    [Fact]
    public void Build_WrapAndWrapWithOverflow_EllipsizeFinalOverflowingLine() {
        var provider = new MockFontProvider(defaultAdvance: 10f, wideAdvance: 20f);
        var layout = new TextLayout();

        // Wrap + Ellipsis trims an overflowing unbreakable word on the final line
        var wrapEllipsis = new TextLayoutOptions(
            MaxWidth: 50f,
            Wrapping: TextWrapping.Wrap,
            Overflow: TextOverflow.Ellipsis
        );
        layout.Build("hi abcdefghij", in DefaultStyle, in wrapEllipsis, in provider);
        Assert.True(layout.IsTruncated);
        Assert.Equal(2, layout.Lines.Length);
        Assert.Equal("hi", GetTrimmedLineText(layout, 0));
        Assert.Equal("abcd", GetTrimmedLineText(layout, 1));
        Assert.Equal(50f, layout.Lines[1].Width);
        Assert.True(layout.Runs[^1].IsSynthesized);
        Assert.Equal("…", layout.GetRunText(in layout.Runs[^1]).ToString());

        // WrapWithOverflow + Ellipsis ellipsizes a single oversized cluster when ellipsis fits
        var narrowEllipsis = new TextLayoutOptions(
            MaxWidth: 15f,
            Wrapping: TextWrapping.WrapWithOverflow,
            Overflow: TextOverflow.Ellipsis
        );
        layout.Build("中", in DefaultStyle, in narrowEllipsis, in provider);
        Assert.True(layout.IsTruncated);
        Assert.Equal(1, layout.Lines.Length);
        Assert.Equal(10f, layout.Lines[0].Width);
        Assert.Single(layout.Runs.ToArray());
        Assert.True(layout.Runs[0].IsSynthesized);
    }

    [Fact]
    public void Build_Float32BoundaryDrift_DoesNotSpuriouslyWrapTruncateOrInflateLineHeight() {
        var provider = new MockFontProvider(
            defaultAdvance: 10f,
            metrics: new FontMetrics(Ascent: 12f, Descent: -3f, LineGap: 0f, LineHeight: 15f)
        );
        var layout = new TextLayout();

        // 1-ULP MaxWidth / MaxHeight underflow (such as HiDPI padding round-trip or 95 * (3f / 19f) = 14.999999f)
        var driftWidth = 50f - 1e-5f;
        var driftHeight = 95f * (3f / 19f);
        Assert.True(driftHeight < 15f);

        var wrapEllipsis = new TextLayoutOptions(
            MaxWidth: driftWidth,
            MaxHeight: driftHeight,
            Wrapping: TextWrapping.Wrap,
            Overflow: TextOverflow.Ellipsis
        );
        layout.Build("ab cd", in DefaultStyle, in wrapEllipsis, in provider);
        Assert.Equal(1, layout.Lines.Length);
        Assert.False(layout.IsTruncated);

        var noWrapEllipsis = new TextLayoutOptions(
            MaxWidth: driftWidth,
            Wrapping: TextWrapping.NoWrap,
            Overflow: TextOverflow.Ellipsis
        );
        layout.Build("abcde", in DefaultStyle, in noWrapEllipsis, in provider);
        Assert.Equal(1, layout.Lines.Length);
        Assert.False(layout.IsTruncated);

        // Ellipsis trimming keeps the final cluster (or the ellipsis itself) when only exceeding MaxWidth by drift
        var ellipsisFit = new TextLayoutOptions(
            MaxWidth: driftWidth,
            MaxLines: 1,
            Wrapping: TextWrapping.Wrap,
            Overflow: TextOverflow.Ellipsis
        );
        layout.Build("abcd\nef", in DefaultStyle, in ellipsisFit, in provider);
        Assert.True(layout.IsTruncated);
        Assert.Equal(1, layout.Lines.Length);
        Assert.Equal("abcd", GetTrimmedLineText(layout, 0));
        Assert.Equal(50f, layout.Lines[0].Width);
        Assert.True(layout.Runs[^1].IsSynthesized);
        Assert.Equal("…", layout.GetRunText(in layout.Runs[^1]).ToString());

        var ellipsisOnlyFit = new TextLayoutOptions(
            MaxWidth: 10f - 1e-5f,
            Wrapping: TextWrapping.NoWrap,
            Overflow: TextOverflow.Ellipsis
        );
        layout.Build("ab", in DefaultStyle, in ellipsisOnlyFit, in provider);
        Assert.True(layout.IsTruncated);
        Assert.Equal(1, layout.Lines.Length);
        Assert.Single(layout.Runs.ToArray());
        Assert.True(layout.Runs[0].IsSynthesized);
        Assert.Equal("…", layout.GetRunText(in layout.Runs[0]).ToString());

        // Explicit zero bounds stay strict
        var zeroHeight = new TextLayoutOptions(MaxHeight: 0f, Overflow: TextOverflow.Ellipsis);
        layout.Build("abcde", in DefaultStyle, in zeroHeight, in provider);
        Assert.Empty(layout.Lines.ToArray());
        Assert.True(layout.IsTruncated);

        var zeroWidth = new TextLayoutOptions(MaxWidth: 0f, Wrapping: TextWrapping.NoWrap, Overflow: TextOverflow.Ellipsis);
        layout.Build("a", in DefaultStyle, in zeroWidth, in provider);
        Assert.True(layout.IsTruncated);

        // 1-ULP Ascent - Descent overshoot above LineHeight does not inflate line height or empty caret anchor
        var overshootProvider = new MockFontProvider(
            defaultAdvance: 10f,
            metrics: new FontMetrics(Ascent: 19.240845f, Descent: -4.759157f, LineGap: 0f, LineHeight: 24f)
        );
        Assert.True(19.240845f - -4.759157f > 24f);
        var exactHeight = new TextLayoutOptions(MaxHeight: 24f, Overflow: TextOverflow.Ellipsis);
        layout.Build("Hi", in DefaultStyle, in exactHeight, in overshootProvider);
        Assert.Equal(1, layout.Lines.Length);
        Assert.False(layout.IsTruncated);
        Assert.Equal(24f, layout.Lines[0].Height);

        layout.Build(ReadOnlySpan<char>.Empty, in DefaultStyle, in exactHeight, in overshootProvider);
        Assert.Equal(24f, layout.GetCaretRect(0).Height);
    }

    private static string[] GetLineTexts(TextLayout layout) {
        var result = new string[layout.Lines.Length];
        for (var i = 0; i < layout.Lines.Length; i++) {
            var line = layout.Lines[i];
            result[i] = layout.LogicalText.Slice(line.TextStart, line.TextLength).ToString();
        }

        return result;
    }

    private static string GetTrimmedLineText(TextLayout layout, int lineIndex) {
        var line = layout.Lines[lineIndex];
        return layout.LogicalText.Slice(line.TextStart, line.TrimmedTextLength).ToString();
    }

    private static string[] GetTrimmedLineTexts(TextLayout layout) {
        var result = new string[layout.Lines.Length];
        for (var i = 0; i < layout.Lines.Length; i++)
            result[i] = GetTrimmedLineText(layout, i);

        return result;
    }

    private sealed class ProviderCounters {
        public int ResolveGlyphCalls;
        public int TabAdvanceCalls;

        public void Reset() {
            ResolveGlyphCalls = 0;
            TabAdvanceCalls = 0;
        }
    }

    private readonly struct CountingFontProvider(MockFontProvider inner, ProviderCounters counters) : IFontMetricsProvider {
        public FontMetrics GetFontMetrics(FontId font, float pxSize) => inner.GetFontMetrics(font, pxSize);

        public float GetTabAdvance(FontId font, float pxSize) {
            counters.TabAdvanceCalls++;
            return inner.GetTabAdvance(font, pxSize);
        }

        public Glyph ResolveGlyph(FontId font, float pxSize, int codepoint, FontId prevFont, uint prevGlyphIndex) {
            counters.ResolveGlyphCalls++;
            return inner.ResolveGlyph(font, pxSize, codepoint, prevFont, prevGlyphIndex);
        }
    }
}
