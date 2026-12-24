namespace KotoText;

/// <summary>
/// Horizontal alignment of each laid-out line based on its trimmed visible width.
/// </summary>
public enum TextHorizontalAlignment : byte {
    /// <summary>Aligns lines to the left edge.</summary>
    Left,

    /// <summary>Centers each line horizontally within the layout width.</summary>
    Center,

    /// <summary>Aligns lines to the right edge.</summary>
    Right
}

/// <summary>
/// Vertical alignment of the entire laid-out text block when <see cref="TextLayoutOptions.MaxHeight"/> is finite.
/// </summary>
public enum TextVerticalAlignment : byte {
    /// <summary>Aligns the text block to the top edge.</summary>
    Top,

    /// <summary>Centers the text block vertically within the available height.</summary>
    Center,

    /// <summary>Aligns the text block to the bottom edge.</summary>
    Bottom
}

/// <summary>
/// Line-wrapping policy when content exceeds <see cref="TextLayoutOptions.MaxWidth"/>.
/// </summary>
public enum TextWrapping : byte {
    /// <summary>Prefers legal UAX #14 break opportunities and falls back to grapheme-cluster wrapping when a single word exceeds the line width.</summary>
    WrapWithOverflow = 0,

    /// <summary>Wraps only at legal UAX #14 break opportunities; unbreakable words may overflow the right edge.</summary>
    Wrap = 1,

    /// <summary>Never wraps automatically; only explicit mandatory line breaks start new lines.</summary>
    NoWrap = 2
}

/// <summary>
/// Overflow handling strategy when laid-out content exceeds layout constraints.
/// </summary>
public enum TextOverflow : byte {
    /// <summary>Drops lines exceeding vertical limits without appending an ellipsis; horizontal overflow is left unclipped for host scissor clipping.</summary>
    Clip,

    /// <summary>Trims the final visible line and appends <see cref="TextLayoutOptions.EllipsisText"/> on vertical overflow or when the final line exceeds <see cref="TextLayoutOptions.MaxWidth"/>.</summary>
    Ellipsis
}
