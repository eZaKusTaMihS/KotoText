namespace KotoText;

/// <summary>
/// Active IME pre-edit range inside <see cref="TextEditorState.DisplayText"/>.
/// </summary>
/// <param name="Start">Zero-based UTF-16 start offset in <see cref="TextEditorState.DisplayText"/>.</param>
/// <param name="Length">UTF-16 length of the pre-edit text; <c>0</c> when idle.</param>
/// <param name="CursorOffset">IME caret offset relative to <paramref name="Start"/>.</param>
/// <param name="TargetStart">Highlighted conversion clause start relative to <paramref name="Start"/>.</param>
/// <param name="TargetLength">UTF-16 length of the highlighted conversion clause.</param>
public readonly record struct TextComposition(
    int Start,
    int Length,
    int CursorOffset = 0,
    int TargetStart = 0,
    int TargetLength = 0
) {
    /// <summary>Exclusive UTF-16 end offset of the pre-edit text.</summary>
    public int End => Start + Length;

    /// <summary>Whether an IME composition session is active.</summary>
    public bool IsActive => Length > 0;
}
