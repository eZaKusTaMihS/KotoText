namespace KotoText;

/// <summary>
/// Horizontal layout metrics for a single UAX #29 extended grapheme cluster within a laid-out line.
/// </summary>
/// <param name="CharIndex">Zero-based UTF-16 start offset of the cluster in <see cref="TextLayout.LogicalText"/>.</param>
/// <param name="CharLength">UTF-16 code-unit length of the cluster.</param>
/// <param name="LineIndex">Zero-based index of the containing <see cref="TextLine"/> in <see cref="TextLayout.Lines"/>.</param>
/// <param name="X">Left edge X coordinate of the cluster relative to the layout origin (after horizontal alignment).</param>
/// <param name="Width">Horizontal advance width occupied by the cluster.</param>
public readonly record struct ClusterMetrics(
    int CharIndex,
    int CharLength,
    int LineIndex,
    float X,
    float Width
);
