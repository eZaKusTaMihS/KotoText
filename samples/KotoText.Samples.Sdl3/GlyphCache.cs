using SDL;

namespace KotoText.Samples.Sdl3;

internal sealed unsafe class GlyphCache(SDL_Renderer* renderer, FontBank fonts) : IDisposable {
    private static readonly SDL_PixelFormat RgbaFormat = BitConverter.IsLittleEndian
        ? SDL_PixelFormat.SDL_PIXELFORMAT_ABGR8888
        : SDL_PixelFormat.SDL_PIXELFORMAT_RGBA8888;
    private static readonly int AlphaShift = BitConverter.IsLittleEndian ? 24 : 0;
    private static readonly uint TransparentWhite = BitConverter.IsLittleEndian ? 0x00FFFFFFu : 0xFFFFFF00u;
    private static readonly byte[] AlphaGammaLut = BuildGammaLut();

    private readonly Dictionary<GlyphKey, CachedGlyph> _entries = new(512);
    private byte[] _alphaScratch = new byte[4096];
    private uint[] _rgbaScratch = new uint[4096];
    private bool _disposed;

    public int CachedCount => _entries.Count;

    public CachedGlyph GetOrCreate(FontId font, uint glyphIndex, float pxSize) {
        var pixelSize = FontBank.QuantizePixelSize(pxSize);
        var key = new GlyphKey(font.Value, glyphIndex, pixelSize);
        if (_entries.TryGetValue(key, out var cached))
            return cached;
        cached = Rasterize(font, glyphIndex, pixelSize);
        _entries.Add(key, cached);
        return cached;
    }

    public void Dispose() {
        if (_disposed)
            return;
        _disposed = true;
        foreach (var entry in _entries.Values) {
            if (entry.Texture is not null)
                SDL3.SDL_DestroyTexture(entry.Texture);
        }

        _entries.Clear();
    }

    private CachedGlyph Rasterize(FontId font, uint glyphIndex, int pixelSize) {
        if (glyphIndex > int.MaxValue)
            return default;
        var face = fonts.GetFace(font.Value);
        var scale = face.GetScale(pixelSize);
        var box = face.Font.GetGlyphBoxInPixels((int)glyphIndex, scale, scale);
        if (box is not { Width: > 0, Height: > 0 } b)
            return default;
        var pixelCount = b.Width * b.Height;
        EnsureScratch(pixelCount);
        Array.Clear(_alphaScratch, 0, pixelCount);
        var bmp = face.Font.DrawGlyphOnBitmap(
            (int)glyphIndex,
            _alphaScratch,
            offset: 0,
            out_stride: b.Width,
            scale_x: scale,
            scale_y: scale
        );
        if (bmp is not { Width: > 0, Height: > 0 })
            return default;
        var src = _alphaScratch.AsSpan(bmp.BitmapOffset, pixelCount);
        for (var i = 0; i < pixelCount; i++) {
            var a = AlphaGammaLut[src[i]];
            _rgbaScratch[i] = TransparentWhite | ((uint)a << AlphaShift);
        }

        var tex = SDL3.SDL_CreateTexture(renderer, RgbaFormat, SDL_TextureAccess.SDL_TEXTUREACCESS_STATIC, b.Width, b.Height);
        if (tex is null)
            return default;
        fixed (uint* pixels = _rgbaScratch)
            SDL3.SDL_UpdateTexture(tex, null, (nint)pixels, b.Width * sizeof(uint));
        SDL3.SDL_SetTextureBlendMode(tex, SDL_BlendMode.SDL_BLENDMODE_BLEND);
        SDL3.SDL_SetTextureScaleMode(tex, SDL_ScaleMode.SDL_SCALEMODE_NEAREST);
        return new CachedGlyph(tex, bmp.XOffset, bmp.YOffset, b.Width, b.Height);
    }

    private void EnsureScratch(int pixelCount) {
        if (_alphaScratch.Length < pixelCount)
            _alphaScratch = new byte[Math.Max(pixelCount, _alphaScratch.Length * 2)];
        if (_rgbaScratch.Length < pixelCount)
            _rgbaScratch = new uint[Math.Max(pixelCount, _rgbaScratch.Length * 2)];
    }

    private static byte[] BuildGammaLut() {
        var lut = new byte[256];
        for (var i = 0; i < 256; i++)
            lut[i] = (byte)Math.Clamp((int)MathF.Round(MathF.Pow(i / 255f, 1f / 1.4f) * 255f), 0, 255);
        return lut;
    }

    private readonly record struct GlyphKey(int FontId, uint GlyphIndex, int PixelSize);
}

internal readonly unsafe struct CachedGlyph(SDL_Texture* texture, int offsetX, int offsetY, int width, int height) {
    public readonly SDL_Texture* Texture = texture;
    public readonly int OffsetX = offsetX;
    public readonly int OffsetY = offsetY;
    public readonly int Width = width;
    public readonly int Height = height;
}
