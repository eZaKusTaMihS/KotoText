namespace KotoText;

/// <summary>
/// Layout constraints, line spacing, alignment, wrapping, and overflow behavior for <see cref="TextLayout"/>.
/// </summary>
/// <remarks>
/// Use <see cref="Default"/> or <c>new TextLayoutOptions()</c> instead of <see langword="default"/>; a zero-initialized
/// value sets <see cref="MaxWidth"/> and <see cref="MaxHeight"/> to <c>0</c>.
/// </remarks>
/// <param name="MaxWidth">
/// Maximum line width; <see cref="float.PositiveInfinity"/> or <see cref="float.NaN"/> means unconstrained,
/// and negative values are clamped to <c>0</c>.
/// </param>
/// <param name="MaxHeight">
/// Maximum block height; <see cref="float.PositiveInfinity"/> or <see cref="float.NaN"/> means unconstrained,
/// and negative values are clamped to <c>0</c>.
/// </param>
/// <param name="MaxLines">Maximum visible line count; values <c>&lt;= 0</c> mean unconstrained.</param>
/// <param name="LineHeightMultiplier">
/// Multiplier applied to each line's base height with half-leading around the baseline; values <c>&lt;= 0</c> or
/// non-finite default to <c>1</c>.
/// </param>
/// <param name="LineSpacing">
/// Additional fixed vertical spacing inserted between consecutive lines;
/// non-finite values default to <c>0</c>, and negative spacing clamps each line advance to at least <c>1</c>.
/// </param>
/// <param name="HorizontalAlignment">Per-line horizontal alignment based on trimmed visible width.</param>
/// <param name="VerticalAlignment">Vertical alignment within <paramref name="MaxHeight"/> when finite.</param>
/// <param name="Wrapping">Line-wrapping strategy.</param>
/// <param name="Overflow">Overflow handling strategy when content exceeds constraints.</param>
/// <param name="EllipsisText">
/// Synthesized ellipsis text appended when <paramref name="Overflow"/> is <see cref="TextOverflow.Ellipsis"/>;
/// <see langword="null"/> or empty disables ellipsis synthesis.
/// </param>
public readonly record struct TextLayoutOptions(
    float MaxWidth = float.PositiveInfinity,
    float MaxHeight = float.PositiveInfinity,
    int MaxLines = 0,
    float LineHeightMultiplier = 1f,
    float LineSpacing = 0f,
    TextHorizontalAlignment HorizontalAlignment = TextHorizontalAlignment.Left,
    TextVerticalAlignment VerticalAlignment = TextVerticalAlignment.Top,
    TextWrapping Wrapping = TextWrapping.WrapWithOverflow,
    TextOverflow Overflow = TextOverflow.Clip,
    string? EllipsisText = "…"
) {
    /// <summary>Default unconstrained layout options.</summary>
    public static readonly TextLayoutOptions Default = new();

    /// <summary>Initializes a new instance with all default unconstrained layout options.</summary>
    public TextLayoutOptions() : this(MaxWidth: float.PositiveInfinity) { }
}
