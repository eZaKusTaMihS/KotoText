namespace KotoText;

/// <summary>
/// Supplies font metrics, glyph resolution, and tab-stop widths for text layout.
/// </summary>
/// <remarks>
/// Called on the layout hot path: implementations should return consistent results for the same inputs
/// without heap allocations. Prefer a <see langword="readonly struct"/> implementation when calling
/// generic <c>in TProvider</c> layout APIs to avoid boxing. No implicit DPI scaling is applied to <c>pxSize</c>.
/// </remarks>
public interface IFontMetricsProvider {
    /// <summary>
    /// Returns vertical metrics for <paramref name="font"/> at <paramref name="pxSize"/>.
    /// </summary>
    /// <param name="font">Host-defined font handle.</param>
    /// <param name="pxSize">Font size in layout coordinate units.</param>
    /// <returns>Vertical metrics in the same units as <paramref name="pxSize"/>, with <see cref="FontMetrics.LineHeight"/> greater than <c>0</c>.</returns>
    FontMetrics GetFontMetrics(FontId font, float pxSize);

    /// <summary>
    /// Resolves a Unicode scalar value to its matched font face, glyph index, advance, and kerning.
    /// </summary>
    /// <param name="font">Requested font handle; may fall back to another face if this font lacks the glyph.</param>
    /// <param name="pxSize">Font size in layout coordinate units.</param>
    /// <param name="codepoint">Unicode scalar value (<c>0x0000..0x10FFFF</c>) to resolve.</param>
    /// <param name="prevFont">Resolved font handle of the preceding glyph, for kerning lookup.</param>
    /// <param name="prevGlyphIndex">Glyph index of the preceding glyph, or <c>0</c> when there is no predecessor.</param>
    /// <returns>
    /// Resolved glyph metrics; <see cref="Glyph.Kerning"/> should be <c>0</c> when <paramref name="prevGlyphIndex"/> is
    /// <c>0</c> or when <see cref="Glyph.Font"/> differs from <paramref name="prevFont"/>.
    /// </returns>
    Glyph ResolveGlyph(FontId font, float pxSize, int codepoint, FontId prevFont, uint prevGlyphIndex);

    /// <summary>
    /// Returns the tab-stop width used to align horizontal tab (<c>'\t'</c>) characters.
    /// </summary>
    /// <param name="font">Host-defined font handle.</param>
    /// <param name="pxSize">Font size in layout coordinate units.</param>
    /// <returns>Positive tab-stop increment in the same units as <paramref name="pxSize"/>.</returns>
    float GetTabAdvance(FontId font, float pxSize);
}
