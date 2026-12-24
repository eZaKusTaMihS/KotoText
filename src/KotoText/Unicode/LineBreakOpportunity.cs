namespace KotoText.Unicode;

/// <summary>
/// A line break opportunity located immediately before UTF-16 code-unit index <paramref name="CharIndex"/>.
/// </summary>
/// <param name="CharIndex">Zero-based UTF-16 offset into the scanned span where a new line may or must begin; equals <c>text.Length</c> for the final end-of-text break.</param>
/// <param name="Kind">Whether the break is optional (<see cref="LineBreakKind.Allowed"/>) or required (<see cref="LineBreakKind.Mandatory"/>).</param>
public readonly record struct LineBreakOpportunity(int CharIndex, LineBreakKind Kind);
