namespace KotoText;

/// <summary>
/// A single positioned glyph ready for glyph-atlas or SDF/MSDF rendering without re-decoding UTF-16 or re-querying fallback/kerning.
/// </summary>
/// <param name="CharIndex">Zero-based UTF-16 logical cluster index in <see cref="TextLayout.LogicalText"/> (synthesized glyphs point to the truncation index).</param>
/// <param name="ResolvedFont">Actual font face resolved by <see cref="IFontMetricsProvider"/> after fallback.</param>
/// <param name="GlyphIndex">Host-specific glyph index within <paramref name="ResolvedFont"/>; <c>0</c> denotes <c>.notdef</c>.</param>
/// <param name="X">Glyph origin X coordinate relative to the layout origin (including alignment, kerning, and letter spacing).</param>
/// <param name="BaselineY">Baseline Y coordinate relative to the layout origin.</param>
/// <param name="Advance">Horizontal advance width of the glyph.</param>
public readonly record struct PositionedGlyph(
    int CharIndex,
    FontId ResolvedFont,
    uint GlyphIndex,
    float X,
    float BaselineY,
    float Advance
);
