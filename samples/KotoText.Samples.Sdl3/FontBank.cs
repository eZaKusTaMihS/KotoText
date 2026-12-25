using System.Runtime.CompilerServices;
using StbTrueTypeNext;

namespace KotoText.Samples.Sdl3;

internal sealed class FontBank {
    private readonly FontFace[] _faces;

    public int Count => _faces.Length;

    private FontBank(FontFace[] faces) => _faces = faces;

    public static FontBank LoadFonts(ReadOnlySpan<string> customPaths) {
        var faces = new List<FontFace>(3);
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in customPaths) {
            if (string.IsNullOrWhiteSpace(path))
                continue;
            var full = Path.GetFullPath(path);
            if (!paths.Add(full))
                continue;
            if (!TryLoadFace(full, out var face))
                throw new FileNotFoundException($"Failed to load specified font at {path}", path);
            faces.Add(face);
        }

        var (latin, cjk, symbol) = GetPlatformCandidates();
        TryAdd(latin);
        TryAdd(cjk);
        TryAdd(symbol);
        if (faces.Count == 0)
            throw new InvalidOperationException(
                "No usable system TrueType/OpenType font found. Pass --font <path> to specify one."
            );
        return new FontBank([.. faces]);

        void TryAdd(string[] candidates) {
            foreach (var path in candidates) {
                if (!File.Exists(path))
                    continue;
                var full = Path.GetFullPath(path);
                if (!paths.Add(full))
                    continue;
                if (TryLoadFace(full, out var face)) {
                    faces.Add(face);
                    return;
                }
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int ClampSlot(int slot) => (uint)slot < (uint)Count ? slot : 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public FontFace GetFace(int slot) => _faces[ClampSlot(slot)];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int QuantizePixelSize(float pxSize) =>
        float.IsFinite(pxSize) ? Math.Clamp((int)MathF.Round(pxSize), 1, 1024) : 16;

    private static (string[] Latin, string[] Cjk, string[] Symbol) GetPlatformCandidates() {
        if (OperatingSystem.IsWindows()) {
            var dir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            return (
                [
                    Path.Combine(dir, "segoeui.ttf"),
                    Path.Combine(dir, "arial.ttf"),
                    Path.Combine(dir, "calibri.ttf")
                ],
                [
                    Path.Combine(dir, "msyh.ttc"),
                    Path.Combine(dir, "meiryo.ttc"),
                    Path.Combine(dir, "simhei.ttf")
                ],
                [
                    Path.Combine(dir, "seguiemj.ttf"),
                    Path.Combine(dir, "seguisym.ttf")
                ]
            );
        }

        if (OperatingSystem.IsMacOS()) {
            return (
                [
                    "/System/Library/Fonts/SFNS.ttf",
                    "/System/Library/Fonts/Helvetica.ttc",
                    "/Library/Fonts/Arial.ttf"
                ],
                [
                    "/System/Library/Fonts/PingFang.ttc",
                    "/System/Library/Fonts/Hiragino Sans GB.ttc",
                    "/System/Library/Fonts/STHeiti Medium.ttc"
                ],
                ["/System/Library/Fonts/Apple Symbols.ttf"]
            );
        }

        return (
            [
                "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf",
                "/usr/share/fonts/TTF/DejaVuSans.ttf",
                "/usr/share/fonts/noto/NotoSans-Regular.ttf",
                "/usr/share/fonts/truetype/liberation/LiberationSans-Regular.ttf"
            ],
            [
                "/usr/share/fonts/opentype/noto/NotoSansCJK-Regular.ttc",
                "/usr/share/fonts/noto-cjk/NotoSansCJK-Regular.ttc",
                "/usr/share/fonts/truetype/wqy/wqy-zenhei.ttc",
                "/usr/share/fonts/truetype/droid/DroidSansFallbackFull.ttf"
            ],
            [
                "/usr/share/fonts/truetype/noto/NotoEmoji-Regular.ttf",
                "/usr/share/fonts/truetype/ancient-scripts/Symbola_hint.ttf"
            ]
        );
    }

    private static bool TryLoadFace(string path, out FontFace face) {
        face = null!;
        try {
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length > 0 && STBFontCollection.GetFontOffsetForIndex(bytes, 0) is >= 0 and var offset) {
                face = new FontFace(path, new STBFont(bytes, offset));
                return true;
            }
        } catch {
            // Skip unreadable or unsupported font files
        }

        return false;
    }

    internal sealed class FontFace {
        public readonly string Path;
        public readonly STBFont Font;
        public readonly int Ascent;
        public readonly int Descent;
        public readonly int LineGap;
        public readonly int SpaceAdvance;
        public readonly int NotDefAdvance;

        public FontFace(string path, STBFont stbFont) {
            Path = path;
            Font = stbFont;
            Font.GetFontVMetrics(out Ascent, out Descent, out LineGap);
            Font.GetGlyphHMetrics(0, out NotDefAdvance, out _);
            if (stbFont.FindGlyphIndex(' ') is not 0 and var spaceIdx)
                Font.GetGlyphHMetrics(spaceIdx, out SpaceAdvance, out _);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public float GetScale(int pxSize) => Font.ScaleForMappingEmToPixels(pxSize);

        public bool TryResolveGlyph(
            FontId font,
            int pxSize,
            int codepoint,
            FontId prevFont,
            uint prevGlyphIndex,
            out Glyph glyph
        ) {
            glyph = default;
            var glyphIdx = Font.FindGlyphIndex(codepoint);
            if (glyphIdx == 0)
                return false;
            var scale = GetScale(pxSize);
            Font.GetGlyphHMetrics(glyphIdx, out var advance, out _);
            var kern = prevFont == font && prevGlyphIndex is > 0u and <= int.MaxValue
                ? Font.GetGlyphKernAdvance((int)prevGlyphIndex, glyphIdx) * scale
                : 0f;
            glyph = new Glyph(font, (uint)glyphIdx, advance * scale, kern);
            return true;
        }
    }
}
