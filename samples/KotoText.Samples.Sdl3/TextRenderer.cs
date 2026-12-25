using SDL;

namespace KotoText.Samples.Sdl3;

internal static unsafe class TextRenderer {
    public static void DrawLayout(
        SDL_Renderer* renderer,
        GlyphCache cache,
        TextLayout layout,
        float originX,
        float originY,
        ReadOnlySpan<TextRect> highlightRects = default,
        TextColor highlightColor = default,
        TextRect? caretRect = null,
        TextColor caretColor = default
    ) {
        // 1. Selection or IME clause highlight behind text
        if (!highlightRects.IsEmpty && !highlightColor.IsTransparent) {
            SetColor(renderer, highlightColor);
            foreach (ref readonly var r in highlightRects) {
                var rect = new SDL_FRect { x = originX + r.X, y = originY + r.Y, w = r.Width, h = r.Height };
                SDL3.SDL_RenderFillRect(renderer, &rect);
            }
        }

        // 2. Runs: inline badges and positioned glyph quads
        var glyphs = layout.Glyphs;
        foreach (ref readonly var run in layout.Runs) {
            if (run.IsInlineObject) {
                DrawInlineBadge(renderer, run.InlineObjectId, originX + run.X, originY + run.Top, run.Width, run.Height);
                continue;
            }

            var runGlyphs = glyphs.Slice(run.GlyphStart, run.GlyphCount);
            foreach (ref readonly var g in runGlyphs) {
                // Zero-advance .notdef marks an ignorable code point; drawing it would overlay a box on the next glyph.
                if (g is { GlyphIndex: 0u, Advance: 0f })
                    continue;
                var cached = cache.GetOrCreate(g.ResolvedFont, g.GlyphIndex, run.FontSize);
                if (cached.Texture is null)
                    continue;

                SDL3.SDL_SetTextureColorMod(cached.Texture, run.Color.R, run.Color.G, run.Color.B);
                SDL3.SDL_SetTextureAlphaMod(cached.Texture, run.Color.A);
                var dst = new SDL_FRect {
                    x = MathF.Floor(originX + g.X) + cached.OffsetX,
                    y = MathF.Floor(originY + g.BaselineY) + cached.OffsetY,
                    w = cached.Width,
                    h = cached.Height
                };
                SDL3.SDL_RenderTexture(renderer, cached.Texture, null, &dst);
            }
        }

        // 3. Coalesced underline and strikethrough geometry
        foreach (ref readonly var dec in layout.Decorations) {
            SetColor(renderer, dec.Color);
            var rect = new SDL_FRect {
                x = originX + dec.X,
                y = originY + dec.Y,
                w = dec.Width,
                h = MathF.Max(1f, dec.Thickness)
            };
            SDL3.SDL_RenderFillRect(renderer, &rect);
        }

        // 4. Caret
        if (caretRect is { Height: > 0f } caret && !caretColor.IsTransparent) {
            SetColor(renderer, caretColor);
            var rect = new SDL_FRect {
                x = MathF.Floor(originX + caret.X),
                y = originY + caret.Y,
                w = MathF.Max(1.5f, caret.Width),
                h = caret.Height
            };
            SDL3.SDL_RenderFillRect(renderer, &rect);
        }
    }

    public static void FillRect(SDL_Renderer* renderer, float x, float y, float w, float h, TextColor color) {
        SetColor(renderer, color);
        var rect = new SDL_FRect { x = x, y = y, w = w, h = h };
        SDL3.SDL_RenderFillRect(renderer, &rect);
    }

    public static void StrokeRect(SDL_Renderer* renderer, float x, float y, float w, float h, TextColor color) {
        SetColor(renderer, color);
        var rect = new SDL_FRect { x = x, y = y, w = w, h = h };
        SDL3.SDL_RenderRect(renderer, &rect);
    }

    private static void DrawInlineBadge(
        SDL_Renderer* renderer,
        int id,
        float x,
        float y,
        float w,
        float h
    ) {
        // Procedural two-tone badge so the sample needs no external image assets.
        var fill = TextColor.FromRgba32(0x242429FF);
        var border = TextColor.FromRgba32(0x3E3E46FF);
        var inner = id == 1 ? TextColor.FromRgba32(0x60A5FAFF) : TextColor.FromRgba32(0xFBBF24FF);
        FillRect(renderer, x, y, w, h, fill);
        StrokeRect(renderer, x, y, w, h, border);
        var pad = MathF.Max(3f, MathF.Min(w, h) * 0.28f);
        FillRect(renderer, x + pad, y + pad, MathF.Max(2f, w - pad * 2f), MathF.Max(2f, h - pad * 2f), inner);
    }

    private static void SetColor(SDL_Renderer* renderer, TextColor c) =>
        SDL3.SDL_SetRenderDrawColor(renderer, c.R, c.G, c.B, c.A);
}
