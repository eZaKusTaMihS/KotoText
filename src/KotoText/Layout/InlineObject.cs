namespace KotoText;

/// <summary>
/// Vertical alignment strategy for an <see cref="InlineObject"/> within its containing text line.
/// </summary>
public enum InlineVerticalAlignment : byte {
    /// <summary>
    /// Aligns the object's bottom edge to the line baseline, shifted by <see cref="InlineObject.BaselineOffset"/>.
    /// </summary>
    Baseline = 0,

    /// <summary>
    /// Centers the object vertically within the line's height.
    /// </summary>
    Center = 1,

    /// <summary>
    /// Aligns the object's bottom edge to the bottom of the line.
    /// </summary>
    Bottom = 2,

    /// <summary>
    /// Aligns the object's top edge to the top of the line.
    /// </summary>
    Top = 3
}

/// <summary>
/// Non-text placeholder embedded in the text stream (such as an inline icon, emoji sprite, or custom badge).
/// Each object occupies one <c>U+FFFC</c> UTF-16 code unit in logical text.
/// </summary>
/// <param name="Id">Opaque host-assigned identifier used during rendering and hit-testing.</param>
/// <param name="Width">Occupied width in layout coordinates.</param>
/// <param name="Height">Occupied height in layout coordinates.</param>
/// <param name="BaselineOffset">
/// Additional vertical offset (positive downward) applied when <paramref name="Alignment"/> is <see cref="InlineVerticalAlignment.Baseline"/>.
/// </param>
/// <param name="Alignment">Vertical positioning mode relative to the containing line.</param>
public readonly record struct InlineObject(
    int Id,
    float Width,
    float Height,
    float BaselineOffset = 0f,
    InlineVerticalAlignment Alignment = InlineVerticalAlignment.Baseline
) {
    /// <summary>
    /// Occupied width and height as a <see cref="TextSize"/>.
    /// </summary>
    public TextSize Size {
        get => new(Width, Height);
        init => (Width, Height) = value;
    }

    /// <summary>
    /// Creates an <see cref="InlineObject"/> from a <see cref="TextSize"/>.
    /// </summary>
    /// <param name="id">Opaque host-assigned identifier used during rendering and hit-testing.</param>
    /// <param name="size">Occupied width and height in layout coordinates.</param>
    /// <param name="baselineOffset">Additional vertical offset (positive downward) applied when <paramref name="alignment"/> is <see cref="InlineVerticalAlignment.Baseline"/>.</param>
    /// <param name="alignment">Vertical positioning mode relative to the containing line.</param>
    public InlineObject(
        int id,
        TextSize size,
        float baselineOffset = 0f,
        InlineVerticalAlignment alignment = InlineVerticalAlignment.Baseline
    ) : this(id, size.Width, size.Height, baselineOffset, alignment) { }
}
