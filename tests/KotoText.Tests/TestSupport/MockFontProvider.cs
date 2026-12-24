namespace KotoText.Tests.TestSupport;

/// <summary>
/// Deterministic, zero-allocation <see langword="readonly struct"/> font metrics provider for layout tests.
/// Supports configurable per-codepoint advances, kerning pairs, fallback face routing, and combining-mark zero advances.
/// </summary>
internal readonly struct MockFontProvider : IFontMetricsProvider {
    public static readonly FontId DefaultFont = FontId.Default;
    public static readonly FontId FallbackFontId = new(1);

    private readonly FontMetrics _metrics;
    private readonly float _defaultAdvance;
    private readonly float _wideAdvance;
    private readonly float _spaceAdvance;
    private readonly float _tabAdvance;
    private readonly Dictionary<int, float>? _customAdvances;
    private readonly Dictionary<(uint PrevGlyph, int NextCodepoint), float>? _kerningPairs;
    private readonly bool _enableCjkEmojiFallback;
    private readonly bool _scaleWithFontSize;

    public MockFontProvider(
        float defaultAdvance = 10f,
        float wideAdvance = 20f,
        float spaceAdvance = 10f,
        float tabAdvance = 40f,
        FontMetrics? metrics = null,
        Dictionary<int, float>? customAdvances = null,
        Dictionary<(uint PrevGlyph, int NextCodepoint), float>? kerningPairs = null,
        bool enableCjkEmojiFallback = false,
        bool scaleWithFontSize = false) {
        _defaultAdvance = defaultAdvance;
        _wideAdvance = wideAdvance;
        _spaceAdvance = spaceAdvance;
        _tabAdvance = tabAdvance;
        _metrics = metrics ?? new FontMetrics(Ascent: 12f, Descent: -4f, LineGap: 2f, LineHeight: 18f);
        _customAdvances = customAdvances;
        _kerningPairs = kerningPairs;
        _enableCjkEmojiFallback = enableCjkEmojiFallback;
        _scaleWithFontSize = scaleWithFontSize;
    }

    public FontMetrics GetFontMetrics(FontId font, float pxSize) {
        if (!_scaleWithFontSize)
            return _metrics;
        var s = pxSize / 16f;
        return new FontMetrics(
            Ascent: _metrics.Ascent * s,
            Descent: _metrics.Descent * s,
            LineGap: _metrics.LineGap * s,
            LineHeight: _metrics.LineHeight * s,
            UnderlinePosition: _metrics.UnderlinePosition * s,
            UnderlineThickness: _metrics.UnderlineThickness * s,
            StrikethroughPosition: _metrics.StrikethroughPosition * s,
            StrikethroughThickness: _metrics.StrikethroughThickness * s
        );
    }

    public float GetTabAdvance(FontId font, float pxSize) =>
        _scaleWithFontSize ? _tabAdvance * (pxSize / 16f) : _tabAdvance;

    public Glyph ResolveGlyph(FontId font, float pxSize, int codepoint, FontId prevFont, uint prevGlyphIndex) {
        var resolvedFont = _enableCjkEmojiFallback && IsWideOrEmoji(codepoint)
            ? FallbackFontId
            : font;

        var glyphIndex = codepoint > 0 ? (uint)codepoint : 0u;
        var scale = _scaleWithFontSize ? pxSize / 16f : 1f;

        float advance;
        if (_customAdvances is not null && _customAdvances.TryGetValue(codepoint, out var custom)) {
            advance = custom;
        } else if (IsZeroWidthMark(codepoint)) {
            advance = 0f;
        } else if (codepoint == ' ') {
            advance = _spaceAdvance;
        } else if (IsWideOrEmoji(codepoint)) {
            advance = _wideAdvance;
        } else {
            advance = _defaultAdvance;
        }

        var kerning = 0f;
        if (prevGlyphIndex != 0
            && prevFont == resolvedFont
            && _kerningPairs is not null
            && _kerningPairs.TryGetValue((prevGlyphIndex, codepoint), out var pairKern)) {
            kerning = pairKern;
        }

        return new Glyph(resolvedFont, glyphIndex, advance * scale, kerning * scale);
    }

    private static bool IsWideOrEmoji(int cp) =>
        cp is (>= 0x2E80 and <= 0x9FFF)
            or (>= 0x3000 and <= 0x30FF)
            or (>= 0xAC00 and <= 0xD7AF)
            or (>= 0xFF00 and <= 0xFFEF)
            or >= 0x1F000;

    private static bool IsZeroWidthMark(int cp) =>
        cp is (>= 0x0300 and <= 0x036F) // Combining Diacritical Marks
            or 0x200B                  // ZWSP
            or 0x200C                  // ZWNJ
            or 0x200D                  // ZWJ
            or 0xFE0E                  // VS15
            or 0xFE0F;                 // VS16
}
