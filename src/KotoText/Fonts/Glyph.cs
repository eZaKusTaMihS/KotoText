namespace KotoText;

/// <summary>
/// Resolved glyph identity and horizontal metrics for a single Unicode scalar value after font fallback.
/// </summary>
/// <param name="Font">
/// Actual font face that matched the code point; may differ from the requested font when fallback occurs.
/// </param>
/// <param name="Index">
/// Host-specific glyph index within <paramref name="Font"/>;
/// <c>0</c> denotes the missing glyph (<c>.notdef</c>).
/// </param>
/// <param name="Advance">
/// Horizontal pen advance width for this glyph.
/// </param>
/// <param name="Kerning">
/// Horizontal kerning adjustment relative to the preceding glyph;
/// must be <c>0</c> across font changes or after glyph index <c>0</c>.
/// </param>
public readonly record struct Glyph(
    FontId Font,
    uint Index,
    float Advance,
    float Kerning
);
