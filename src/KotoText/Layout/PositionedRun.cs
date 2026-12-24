namespace KotoText;

/// <summary>
/// Packed boolean attributes for a <see cref="PositionedRun"/>.
/// </summary>
[Flags]
public enum PositionedRunFlags : byte {
    /// <summary>Regular logical text run with zero letter spacing.</summary>
    None = 0,

    /// <summary>The run represents an embedded <see cref="InlineObject"/> rather than text glyphs.</summary>
    InlineObject = 1 << 0,

    /// <summary>The run text was synthesized during layout (such as an overflow ellipsis).</summary>
    Synthesized = 1 << 1,

    /// <summary>Non-zero letter spacing was applied to the run's glyphs; whole-string texture caches should fall back to glyph-level positioning.</summary>
    HasLetterSpacing = 1 << 2
}

/// <summary>
/// A drawable run sharing a resolved <see cref="FontId"/> and style, backed by a slice of <see cref="TextLayout.Glyphs"/>.
/// </summary>
/// <param name="TextStart">Start offset of the run's text slice within the owning <see cref="TextLayout"/>; retrieve the characters via <see cref="TextLayout.GetRunText"/>.</param>
/// <param name="TextLength">UTF-16 length of the text slice backing this run.</param>
/// <param name="GlyphStart">Start index into <see cref="TextLayout.Glyphs"/>.</param>
/// <param name="GlyphCount">Number of consecutive glyphs in <see cref="TextLayout.Glyphs"/> belonging to this run.</param>
/// <param name="Font">Actual font face matched after host fallback.</param>
/// <param name="FontSize">Font size in caller-defined units.</param>
/// <param name="Color">Foreground text color.</param>
/// <param name="UserTag">Opaque host-defined metadata tag copied from the source <see cref="TextStyle"/>.</param>
/// <param name="InlineObjectId">Host-assigned identifier when <see cref="IsInlineObject"/> is <see langword="true"/>; <c>0</c> for text runs.</param>
/// <param name="X">Left edge X coordinate relative to the layout origin.</param>
/// <param name="Top">Top Y coordinate relative to the layout origin (containing line top for text runs, or aligned object top for inline objects).</param>
/// <param name="BaselineY">Baseline Y coordinate relative to the layout origin.</param>
/// <param name="Width">Total horizontal advance width of the run.</param>
/// <param name="Height">Vertical extent of the run (containing line height for text runs, or object height for inline objects).</param>
/// <param name="Flags">Packed attributes indicating inline-object, synthesized, and letter-spacing status.</param>
public readonly record struct PositionedRun(
    int TextStart,
    int TextLength,
    int GlyphStart,
    int GlyphCount,
    FontId Font,
    float FontSize,
    TextColor Color,
    int UserTag,
    int InlineObjectId,
    float X,
    float Top,
    float BaselineY,
    float Width,
    float Height,
    PositionedRunFlags Flags
) {
    /// <summary>Whether this run represents an embedded <see cref="InlineObject"/> rather than text glyphs.</summary>
    public bool IsInlineObject => (Flags & PositionedRunFlags.InlineObject) != 0;

    /// <summary>Whether the text backing this run was synthesized during layout (such as an overflow ellipsis).</summary>
    public bool IsSynthesized => (Flags & PositionedRunFlags.Synthesized) != 0;

    /// <summary>Whether non-zero letter spacing was applied to this run's glyphs.</summary>
    public bool HasLetterSpacing => (Flags & PositionedRunFlags.HasLetterSpacing) != 0;
}
