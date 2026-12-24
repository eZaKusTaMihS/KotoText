namespace KotoText;

/// <summary>
/// An immutable contiguous style or embedded <see cref="KotoText.InlineObject"/> segment produced by <see cref="TextLayoutBuilder"/>.
/// </summary>
/// <param name="TextStart">Zero-based UTF-16 start offset of the run within <see cref="TextLayoutBuilder.Text"/>.</param>
/// <param name="TextLength">UTF-16 code-unit length of the run (always <c>1</c> when <paramref name="IsInlineObject"/> is <see langword="true"/>).</param>
/// <param name="Style">Text style associated with the run.</param>
/// <param name="IsInlineObject"><see langword="true"/> if this run represents an atomic embedded <see cref="KotoText.InlineObject"/>; otherwise <see langword="false"/>.</param>
/// <param name="InlineObject">Embedded object metrics when <paramref name="IsInlineObject"/> is <see langword="true"/>; otherwise <see langword="default"/>.</param>
public readonly record struct TextRun(
    int TextStart,
    int TextLength,
    TextStyle Style,
    InlineObject InlineObject = default,
    bool IsInlineObject = false
);
