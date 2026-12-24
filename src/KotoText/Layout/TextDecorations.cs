namespace KotoText;

/// <summary>
/// Bit flags specifying text line decorations.
/// </summary>
[Flags]
public enum TextDecorations : byte {
    /// <summary>No text decorations.</summary>
    None = 0,

    /// <summary>Draws an underline below the baseline.</summary>
    Underline = 1 << 0,

    /// <summary>Draws a strikethrough line across the text.</summary>
    Strikethrough = 1 << 1
}
