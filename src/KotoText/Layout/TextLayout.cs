using KotoText.Unicode;
using KotoText.Utils;

namespace KotoText;

/// <summary>
/// Laid-out text geometry (lines, runs, glyphs, clusters, and decorations) with hit-testing and caret/selection queries.
/// </summary>
/// <remarks>
/// Single-threaded and mutable: reuse one instance across frames with zero steady-state heap allocations on rebuild
/// and queries. Input text is mirrored internally, so caller spans and <see cref="TextLayoutBuilder"/> instances can be
/// released or reused right after <c>Build</c> returns. All returned <c>ReadOnlySpan&lt;T&gt;</c> views remain valid
/// until the next <c>Build</c> call. Coordinates use caller-defined units with no implicit DPI scaling.
/// </remarks>
public sealed partial class TextLayout {
    private const float Eps = 1e-4f;
    private const float NewlineSelectionWidthRatio = 0.25f;
    private const char SoftHyphen = '\u00AD';

    private ValueBuffer<char> _textBuffer;
    private int _logicalTextLength;
    private bool _hasNonMonotonicRuns;
    private TextRect _emptyCaretAnchor;

    private ValueBuffer<LineBreakOpportunity> _breaks;
    private ValueBuffer<ClusterMetrics> _clusters;
    private ValueBuffer<DecorationSegment> _decorations;
    private ValueBuffer<PositionedGlyph> _glyphs;
    private ValueBuffer<GlyphSpan> _glyphSpans;
    private ValueBuffer<InlinePlacement> _inlines;
    private ValueBuffer<TextLine> _lines;
    private ValueBuffer<int> _lineGlyphEnds, _lineInlineEnds;
    private ValueBuffer<PositionedRun> _runs;
    private ValueBuffer<ResolvedRunMetrics> _runMetrics;

    /// <summary>
    /// Incremented on every <c>Build</c> call.
    /// </summary>
    public ulong Version { get; private set; }

    /// <summary>
    /// Visible bounding size across all laid-out lines.
    /// </summary>
    public TextSize Bounds { get; private set; }

    /// <summary>
    /// Whether content exceeded height or line-count limits, overflowed <see cref="TextLayoutOptions.MaxWidth"/> under
    /// <see cref="TextWrapping.NoWrap"/>, or had its final line ellipsized.
    /// </summary>
    public bool IsTruncated { get; private set; }

    /// <summary>
    /// Mirrored logical UTF-16 input text.
    /// </summary>
    public ReadOnlySpan<char> LogicalText => _textBuffer.AsReadOnlySpan()[.._logicalTextLength];

    /// <summary>
    /// Grapheme-cluster horizontal bounds in visual order.
    /// </summary>
    public ReadOnlySpan<ClusterMetrics> Clusters => _clusters.AsReadOnlySpan();

    /// <summary>
    /// Underline and strikethrough rectangles in visual line order.
    /// </summary>
    public ReadOnlySpan<DecorationSegment> Decorations => _decorations.AsReadOnlySpan();

    /// <summary>
    /// Positioned glyphs indexed by each <see cref="PositionedRun"/>.
    /// </summary>
    public ReadOnlySpan<PositionedGlyph> Glyphs => _glyphs.AsReadOnlySpan();

    /// <summary>
    /// Laid-out lines in top-to-bottom visual order.
    /// </summary>
    public ReadOnlySpan<TextLine> Lines => _lines.AsReadOnlySpan();

    /// <summary>
    /// Drawable runs grouped from <see cref="Glyphs"/>.
    /// </summary>
    public ReadOnlySpan<PositionedRun> Runs => _runs.AsReadOnlySpan();

    /// <summary>
    /// Lays out single-style <paramref name="text"/> into this instance.
    /// </summary>
    /// <remarks>
    /// Lone UTF-16 surrogates and narrow widths advance monotonically. Negative width or height limits clamp to
    /// <c>0</c>, and <see cref="float.NaN"/> limits mean unconstrained. Soft hyphens (<c>U+00AD</c>) act as invisible
    /// zero-width break opportunities.
    /// </remarks>
    /// <typeparam name="TProvider">Font metrics provider; prefer a <see langword="readonly struct"/> to avoid boxing.</typeparam>
    /// <param name="text">Logical UTF-16 input text.</param>
    /// <param name="style">Style applied to the entire text.</param>
    /// <param name="options">Constraints, spacing, alignment, wrapping, and overflow settings.</param>
    /// <param name="provider">Host font measurement and fallback provider.</param>
    public void Build<TProvider>(
        ReadOnlySpan<char> text,
        in TextStyle style,
        in TextLayoutOptions options,
        in TProvider provider
    ) where TProvider : IFontMetricsProvider {
        ResetForBuild(text, in options);
        if (text.IsEmpty) {
            SetEmptyCaretAnchor(in style, in options, in provider);
            return;
        }

        var singleRun = new TextRun(0, text.Length, style);
        new LayoutPass<TProvider>(this, new ReadOnlySpan<TextRun>(in singleRun), in options, in provider).Execute();
    }

    /// <summary>
    /// Lays out styled runs and inline objects from <paramref name="builder"/> into this instance.
    /// </summary>
    /// <remarks>
    /// A grapheme cluster spanning multiple text runs takes the style of its leading code unit; inline objects stay
    /// single-<c>U+FFFC</c> clusters. When <paramref name="builder"/> is empty, <see cref="GetCaretRect"/> returns
    /// height <c>0</c>; use the overload taking <c>emptyStyle</c> for editable views that need a valid empty caret.
    /// </remarks>
    /// <typeparam name="TProvider">Font metrics provider; prefer a <see langword="readonly struct"/> to avoid boxing.</typeparam>
    /// <param name="builder">Builder containing the runs and inline objects to lay out.</param>
    /// <param name="options">Constraints, spacing, alignment, wrapping, and overflow settings.</param>
    /// <param name="provider">Host font measurement and fallback provider.</param>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is <see langword="null"/>.</exception>
    public void Build<TProvider>(
        TextLayoutBuilder builder,
        in TextLayoutOptions options,
        in TProvider provider
    ) where TProvider : IFontMetricsProvider {
        ArgumentNullException.ThrowIfNull(builder);
        var text = builder.Text;
        ResetForBuild(text, in options);
        if (text.IsEmpty || builder.Runs.IsEmpty)
            return;
        new LayoutPass<TProvider>(this, builder.Runs, in options, in provider).Execute();
    }

    /// <summary>
    /// Lays out styled runs and inline objects from <paramref name="builder"/>, using <paramref name="emptyStyle"/>
    /// for the caret anchor when empty.
    /// </summary>
    /// <remarks>
    /// <paramref name="emptyStyle"/> is consulted only when <paramref name="builder"/> has no text or runs, so
    /// <see cref="GetCaretRect"/> and IME anchor queries keep a valid line height and alignment in editable views.
    /// </remarks>
    /// <typeparam name="TProvider">Font metrics provider; prefer a <see langword="readonly struct"/> to avoid boxing.</typeparam>
    /// <param name="builder">Builder containing the runs and inline objects to lay out.</param>
    /// <param name="emptyStyle">Style used for the empty-state caret anchor when <paramref name="builder"/> is empty.</param>
    /// <param name="options">Constraints, spacing, alignment, wrapping, and overflow settings.</param>
    /// <param name="provider">Host font measurement and fallback provider.</param>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is <see langword="null"/>.</exception>
    public void Build<TProvider>(
        TextLayoutBuilder builder,
        in TextStyle emptyStyle,
        in TextLayoutOptions options,
        in TProvider provider
    ) where TProvider : IFontMetricsProvider {
        ArgumentNullException.ThrowIfNull(builder);
        var text = builder.Text;
        ResetForBuild(text, in options);
        if (text.IsEmpty || builder.Runs.IsEmpty) {
            SetEmptyCaretAnchor(in emptyStyle, in options, in provider);
            return;
        }

        new LayoutPass<TProvider>(this, builder.Runs, in options, in provider).Execute();
    }

    /// <summary>
    /// Returns the UTF-16 text slice backing <paramref name="run"/>, including synthesized runs such as overflow ellipses.
    /// </summary>
    /// <param name="run">Run from the most recent <c>Build</c> on this instance.</param>
    /// <returns>Backing UTF-16 slice, or <see cref="ReadOnlySpan{T}.Empty"/> for inline objects or empty runs.</returns>
    public ReadOnlySpan<char> GetRunText(in PositionedRun run) {
        if (run.IsInlineObject || run.TextLength <= 0)
            return ReadOnlySpan<char>.Empty;
        return _textBuffer.AsReadOnlySpan().Slice(run.TextStart, run.TextLength);
    }

    private void ResetForBuild(ReadOnlySpan<char> text, in TextLayoutOptions options) {
        Version++;
        Bounds = default;
        IsTruncated = false;
        _hasNonMonotonicRuns = false;
        _emptyCaretAnchor = default;
        _textBuffer.Clear();
        _breaks.Clear();
        _clusters.Clear();
        _decorations.Clear();
        _glyphs.Clear();
        _glyphSpans.Clear();
        _inlines.Clear();
        _lines.Clear();
        _lineGlyphEnds.Clear();
        _lineInlineEnds.Clear();
        _runMetrics.Clear();
        _runs.Clear();
        if (!text.IsEmpty && options is { Overflow: TextOverflow.Ellipsis, EllipsisText: { Length: > 0 } ellipsis })
            _textBuffer.EnsureCapacity(text.Length + ellipsis.Length);
        _textBuffer.Append(text);
        _logicalTextLength = text.Length;
    }

    private void SetEmptyCaretAnchor<TProvider>(
        in TextStyle style,
        in TextLayoutOptions options,
        in TProvider provider
    ) where TProvider : IFontMetricsProvider {
        var metrics = provider.GetFontMetrics(style.Font, style.FontSize);
        var lineHeight = ComputeEmptyLineHeight(in metrics, in options);
        _emptyCaretAnchor = ComputeEmptyCaretAnchor(lineHeight, in options);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int AdvanceRunIndex(ReadOnlySpan<TextRun> runs, int runIdx, int pos) {
        if ((uint)runIdx < (uint)runs.Length && runs[runIdx].TextStart + runs[runIdx].TextLength > pos)
            return runIdx;
        return AdvanceRunIndexSlow(runs, runIdx, pos);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void AdvanceRunIndex(ReadOnlySpan<TextRun> runs, int pos, ref int runIdx) =>
        runIdx = AdvanceRunIndex(runs, runIdx, pos);

    private static int AdvanceRunIndexSlow(ReadOnlySpan<TextRun> runs, int runIdx, int pos) {
        while (runIdx < runs.Length) {
            ref readonly var run = ref runs[runIdx];
            if (run.TextStart + run.TextLength > pos)
                break;
            runIdx++;
        }

        return runIdx;
    }

    private static float ApplyLineHeightOptions(float baseHeight, in TextLayoutOptions options) {
        baseHeight = float.IsFinite(baseHeight) ? MathF.Max(1f, baseHeight) : 1f;
        var multiplier = options.LineHeightMultiplier.IsFiniteAndPositive() ? options.LineHeightMultiplier : 1f;
        return MathF.Max(1f, baseHeight * multiplier);
    }

    private static TextRect ComputeEmptyCaretAnchor(float lineHeight, in TextLayoutOptions options) {
        var maxWidth = SanitizeLimit(options.MaxWidth);
        var maxHeight = SanitizeLimit(options.MaxHeight);
        var x = float.IsFinite(maxWidth)
            ? options.HorizontalAlignment switch {
                TextHorizontalAlignment.Center => maxWidth * 0.5f,
                TextHorizontalAlignment.Right => maxWidth,
                _ => 0f
            }
            : 0f;
        var y = float.IsFinite(maxHeight)
            ? options.VerticalAlignment switch {
                TextVerticalAlignment.Center => (maxHeight - lineHeight) * 0.5f,
                TextVerticalAlignment.Bottom => maxHeight - lineHeight,
                _ => 0f
            }
            : 0f;
        return new TextRect(x, y, 0f, lineHeight);
    }

    private static float ComputeEmptyLineHeight(in FontMetrics metrics, in TextLayoutOptions options) {
        var naturalHeight = metrics.Ascent - metrics.Descent + metrics.LineGap;
        var baseHeight = metrics.LineHeight.IsFiniteAndPositive()
            ? ExceedsLimit(naturalHeight, metrics.LineHeight) ? naturalHeight : metrics.LineHeight
            : naturalHeight;
        return ApplyLineHeightOptions(baseHeight, in options);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float ComputeLineAdvance(float lineHeight, in TextLayoutOptions options) {
        var spacing = float.IsFinite(options.LineSpacing) ? options.LineSpacing : 0f;
        return MathF.Max(1f, lineHeight + spacing);
    }

    /// <summary>
    /// Absorbs tiny float32 round-trip drift on positive limits without relaxing explicit zero bounds.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool ExceedsLimit(float value, float limit) =>
        value > (limit > 0f ? limit + MathF.Max(Eps, limit * 1e-6f) : limit);

    private static bool IsTrimmedBeforeEllipsis(ReadOnlySpan<char> text, int pos, int len) {
        var ch = text[pos];
        if (LineBreakTable.IsMandatoryBreak(ch))
            return true;
        return len == 1 && ch is ' ' or '\t' or SoftHyphen;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool NearlyEquals(float a, float b, float epsilon = Eps) => Math.Abs(a - b) < epsilon;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float SanitizeLimit(float val) => float.IsNaN(val) ? float.PositiveInfinity : MathF.Max(0f, val);
}
