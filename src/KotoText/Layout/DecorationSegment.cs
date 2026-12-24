namespace KotoText;

/// <summary>
/// A coalesced horizontal decoration rectangle (underline or strikethrough) produced by <see cref="TextLayout"/>.
/// </summary>
/// <param name="Kind">Single decoration kind (<see cref="TextDecorations.Underline"/> or <see cref="TextDecorations.Strikethrough"/>).</param>
/// <param name="Color">Stroke color copied from the source <see cref="TextStyle"/>.</param>
/// <param name="X">Left edge X coordinate relative to the layout origin (after alignment).</param>
/// <param name="Y">Top edge Y coordinate relative to the layout origin (after alignment).</param>
/// <param name="Width">Horizontal length of the decoration segment.</param>
/// <param name="Thickness">Vertical stroke thickness of the decoration rectangle.</param>
public readonly record struct DecorationSegment(
    TextDecorations Kind,
    TextColor Color,
    float X,
    float Y,
    float Width,
    float Thickness
);
