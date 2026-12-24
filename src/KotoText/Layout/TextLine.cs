namespace KotoText;

/// <summary>
/// Layout geometry and index ranges for a single visual line produced by <see cref="TextLayout"/>.
/// </summary>
/// <param name="TextStart">Zero-based UTF-16 start offset of the line in <see cref="TextLayout.LogicalText"/>.</param>
/// <param name="TextLength">Total UTF-16 length covered by this line, including trailing whitespace and explicit line breaks.</param>
/// <param name="TrimmedTextLength">UTF-16 length excluding trailing breakable whitespace and explicit line breaks.</param>
/// <param name="RunStart">Start index into <see cref="TextLayout.Runs"/>.</param>
/// <param name="RunCount">Number of <see cref="PositionedRun"/> entries on this line.</param>
/// <param name="ClusterStart">Start index into <see cref="TextLayout.Clusters"/>.</param>
/// <param name="ClusterCount">Number of <see cref="ClusterMetrics"/> entries on this line.</param>
/// <param name="X">Left edge X coordinate of the line after horizontal alignment.</param>
/// <param name="Top">Top Y coordinate of the line relative to the layout origin.</param>
/// <param name="Baseline">Baseline Y coordinate of the line relative to the layout origin.</param>
/// <param name="Height">Total vertical height of the line.</param>
/// <param name="Width">Trimmed visible width of the line (including any synthesized ellipsis, excluding trailing breakable whitespace).</param>
/// <param name="FullWidth">Full width of the line including trailing whitespace.</param>
public readonly record struct TextLine(
    int TextStart,
    int TextLength,
    int TrimmedTextLength,
    int RunStart,
    int RunCount,
    int ClusterStart,
    int ClusterCount,
    float X,
    float Top,
    float Baseline,
    float Height,
    float Width,
    float FullWidth
);
