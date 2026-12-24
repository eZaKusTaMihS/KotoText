using System.Runtime.CompilerServices;

namespace KotoText.Benchmarks;

/// <summary>
/// Minimal, allocation-free, hash-free <see langword="readonly struct"/> font metrics provider
/// designed to expose KotoText's own layout overhead without dictionary lookup noise.
/// </summary>
internal readonly struct BenchFontProvider : IFontMetricsProvider {
    public static readonly FontId FallbackFont = new(1);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public FontMetrics GetFontMetrics(FontId font, float pxSize) => new(
        Ascent: pxSize * 0.8f,
        Descent: -pxSize * 0.2f,
        LineGap: pxSize * 0.125f,
        LineHeight: pxSize * 1.125f,
        UnderlinePosition: -pxSize * 0.1f,
        UnderlineThickness: MathF.Max(1f, pxSize * 0.0625f),
        StrikethroughPosition: pxSize * 0.3f,
        StrikethroughThickness: MathF.Max(1f, pxSize * 0.0625f)
    );

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public float GetTabAdvance(FontId font, float pxSize) => pxSize * 2f;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Glyph ResolveGlyph(FontId font, float pxSize, int codepoint, FontId prevFont, uint prevGlyphIndex) {
        var isWide = IsWideOrEmoji(codepoint);
        var resolvedFont = isWide ? FallbackFont : font;
        var glyphIndex = codepoint > 0 ? (uint)codepoint : 0u;

        float advance;
        if (IsZeroWidthMark(codepoint)) {
            advance = 0f;
        } else if (codepoint == ' ') {
            advance = pxSize * 0.35f;
        } else {
            advance = isWide ? pxSize : pxSize * 0.55f;
        }

        var kerning = 0f;
        if (prevGlyphIndex != 0 && prevFont == resolvedFont) {
            if ((prevGlyphIndex == 'A' && codepoint == 'V')
                || (prevGlyphIndex == 'T' && codepoint == 'o')
                || (prevGlyphIndex == 'W' && codepoint == 'a')) {
                kerning = -pxSize * 0.08f;
            }
        }

        return new Glyph(resolvedFont, glyphIndex, advance, kerning);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsWideOrEmoji(int cp) =>
        cp is (>= 0x2E80 and <= 0x9FFF)
            or (>= 0x3000 and <= 0x30FF)
            or (>= 0xAC00 and <= 0xD7AF)
            or (>= 0xFF00 and <= 0xFFEF)
            or >= 0x1F000;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsZeroWidthMark(int cp) =>
        cp is (>= 0x0300 and <= 0x036F)
            or 0x200B
            or 0x200C
            or 0x200D
            or 0xFE0E
            or 0xFE0F;
}

/// <summary>
/// Reference-type wrapper around <see cref="BenchFontProvider"/> used to measure the dispatch difference
/// between <see langword="readonly struct"/> and <see langword="class"/> <see cref="IFontMetricsProvider"/> implementations.
/// </summary>
internal sealed class ClassBenchFontProvider : IFontMetricsProvider {
    private readonly BenchFontProvider _inner = default;

    public FontMetrics GetFontMetrics(FontId font, float pxSize) => _inner.GetFontMetrics(font, pxSize);
    public float GetTabAdvance(FontId font, float pxSize) => _inner.GetTabAdvance(font, pxSize);
    public Glyph ResolveGlyph(FontId font, float pxSize, int codepoint, FontId prevFont, uint prevGlyphIndex) =>
        _inner.ResolveGlyph(font, pxSize, codepoint, prevFont, prevGlyphIndex);
}
