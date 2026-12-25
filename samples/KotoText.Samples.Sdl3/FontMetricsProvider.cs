using System.Runtime.CompilerServices;

namespace KotoText.Samples.Sdl3;

internal readonly struct FontMetricsProvider(FontBank fonts) : IFontMetricsProvider {
    private const int TabSpaces = 4;

    public FontMetrics GetFontMetrics(FontId font, float pxSize) {
        var face = fonts.GetFace(font.Value);
        var scale = face.GetScale(FontBank.QuantizePixelSize(pxSize));
        var ascent = face.Ascent * scale;
        var descent = face.Descent * scale;
        var lineGap = face.LineGap * scale;
        var lineHeight = MathF.Max(1f, MathF.Ceiling((face.Ascent - face.Descent + face.LineGap) * scale));
        return new FontMetrics(ascent, descent, lineGap, lineHeight);
    }

    public float GetTabAdvance(FontId font, float pxSize) {
        var face = fonts.GetFace(font.Value);
        var pixelSize = FontBank.QuantizePixelSize(pxSize);
        var scale = face.GetScale(pixelSize);
        var spacePx = face.SpaceAdvance > 0 ? face.SpaceAdvance * scale : pixelSize * 0.5f;
        return spacePx * TabSpaces;
    }

    public Glyph ResolveGlyph(FontId font, float pxSize, int codepoint, FontId prevFont, uint prevGlyphIndex) {
        if (IsDefaultIgnorable(codepoint))
            return new Glyph(font, 0u, 0f, 0f);

        var pixelSize = FontBank.QuantizePixelSize(pxSize);
        var primarySlot = fonts.ClampSlot(font.Value);
        var primaryFace = fonts.GetFace(primarySlot);
        var primaryId = new FontId(primarySlot);
        if (primaryFace.TryResolveGlyph(primaryId, pixelSize, codepoint, prevFont, prevGlyphIndex, out var resolved))
            return resolved;

        for (var slot = 0; slot < fonts.Count; slot++) {
            if (slot == primarySlot)
                continue;
            var face = fonts.GetFace(slot);
            if (face.TryResolveGlyph(new FontId(slot), pixelSize, codepoint, prevFont, prevGlyphIndex, out var fallback))
                return fallback;
        }

        // Fall back to primary face's .notdef glyph when no slot maps the codepoint.
        return new Glyph(primaryId, 0u, primaryFace.NotDefAdvance * primaryFace.GetScale(pixelSize), 0f);
    }

    /// <summary>
    /// Without GSUB, fonts map variation selectors (e.g. the <c>U+FE0F</c> in emoji-picker output) to standalone
    /// glyphs that add a visible gap, and unmapped format characters fall back to a <c>.notdef</c> box.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsDefaultIgnorable(int codepoint) =>
        codepoint is < 0x20
            or >= 0x7F and <= 0x9F
            or >= 0x180B and <= 0x180F
            or >= 0x200B and <= 0x200F
            or >= 0x202A and <= 0x202E
            or >= 0x2060 and <= 0x206F
            or >= 0xFE00 and <= 0xFE0F
            or 0xFEFF
            or >= 0xE0000 and <= 0xE0FFF;
}
