namespace KotoText;

/// <summary>
/// Result of hit-testing a 2D point against a <see cref="TextLayout"/>.
/// </summary>
/// <param name="CharIndex">Nearest logical UTF-16 grapheme-cluster boundary in <c>[0, LogicalText.Length]</c>.</param>
/// <param name="LineIndex">Zero-based index of the clamped visual line in <see cref="TextLayout.Lines"/>, or <c>-1</c> when the layout has no lines.</param>
/// <param name="UserTag">Opaque <see cref="TextStyle.UserTag"/> of the hit run when <paramref name="IsInsideText"/> is <see langword="true"/>; otherwise <c>0</c>.</param>
/// <param name="Affinity">Which line the caret is drawn on when <paramref name="CharIndex"/> sits at a soft wrap.</param>
/// <param name="IsInsideText"><see langword="true"/> when the point lies within a line's vertical bounds and visible horizontal content span.</param>
public readonly record struct HitTestResult(
    int CharIndex,
    int LineIndex,
    int UserTag,
    CaretAffinity Affinity,
    bool IsInsideText
);
