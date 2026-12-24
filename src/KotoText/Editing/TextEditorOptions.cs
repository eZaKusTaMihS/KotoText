namespace KotoText;

/// <summary>
/// Unit counted by <see cref="TextEditorOptions.MaxLength"/>.
/// </summary>
public enum TextLengthLimitMode : byte {
    /// <summary>Limits by Unicode UAX #29 extended grapheme clusters.</summary>
    GraphemeClusters = 0,

    /// <summary>Limits by UTF-16 code units without splitting grapheme clusters.</summary>
    Utf16CodeUnits = 1
}

/// <summary>
/// Configuration for <see cref="TextEditorState"/>.
/// </summary>
/// <remarks>
/// Use <see cref="Default"/>, <see cref="SingleLineDefault"/>, or <c>new TextEditorOptions()</c> instead of
/// <see langword="default"/>; a zero-initialized value sets <see cref="MaxUndoSteps"/> and
/// <see cref="MaxUndoCharBudget"/> to <c>0</c>, disabling undo.
/// </remarks>
/// <param name="SingleLine"><see langword="true"/> to strip mandatory line breaks from all inputs.</param>
/// <param name="MaxLength">Maximum allowed length in <paramref name="MaxLengthMode"/> units; <c>&lt;= 0</c> means unlimited.</param>
/// <param name="MaxLengthMode">Unit counted by <paramref name="MaxLength"/>.</param>
/// <param name="MaxUndoSteps">Maximum stored undo steps; <c>&lt;= 0</c> disables undo history.</param>
/// <param name="MaxUndoCharBudget">Maximum UTF-16 characters retained in the undo pool; <c>&lt;= 0</c> disables undo history.</param>
/// <param name="CoalesceWindowMs">Maximum timestamp gap in milliseconds for merging adjacent edits; <c>&lt;= 0</c> disables coalescing.</param>
public readonly record struct TextEditorOptions(
    bool SingleLine = false,
    int MaxLength = 0,
    TextLengthLimitMode MaxLengthMode = TextLengthLimitMode.GraphemeClusters,
    int MaxUndoSteps = 128,
    int MaxUndoCharBudget = 262_144,
    long CoalesceWindowMs = 800
) {
    /// <summary>Default multi-line options.</summary>
    public static readonly TextEditorOptions Default = new();

    /// <summary>Default single-line options.</summary>
    public static readonly TextEditorOptions SingleLineDefault = new(SingleLine: true);

    /// <summary>Creates default multi-line options.</summary>
    public TextEditorOptions() : this(SingleLine: false) { }
}
