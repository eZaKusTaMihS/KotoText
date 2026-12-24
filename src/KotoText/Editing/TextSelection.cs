namespace KotoText;

/// <summary>
/// Caret position or directed UTF-16 selection range.
/// </summary>
/// <param name="Anchor">The end that stays fixed while extending a selection.</param>
/// <param name="Active">The moving end, where the caret is drawn.</param>
/// <param name="Affinity">Which line the caret is drawn on when <paramref name="Active"/> sits at a soft wrap.</param>
public readonly record struct TextSelection(
    int Anchor,
    int Active,
    CaretAffinity Affinity = CaretAffinity.Downstream
) {
    /// <summary>Smaller UTF-16 boundary of the selection.</summary>
    public int Start => Math.Min(Anchor, Active);

    /// <summary>Larger UTF-16 boundary of the selection.</summary>
    public int End => Math.Max(Anchor, Active);

    /// <summary>UTF-16 length of the selection.</summary>
    public int Length => End - Start;

    /// <summary>Whether the selection is collapsed to a caret.</summary>
    public bool IsEmpty => Anchor == Active;

    /// <summary>
    /// Creates a collapsed caret at <paramref name="index"/>.
    /// </summary>
    /// <param name="index">Zero-based UTF-16 caret offset.</param>
    /// <param name="affinity">Which line the caret is drawn on at a soft wrap.</param>
    /// <returns>A selection with <see cref="Anchor"/> and <see cref="Active"/> both set to <paramref name="index"/>.</returns>
    public static TextSelection Collapsed(int index, CaretAffinity affinity = CaretAffinity.Downstream) =>
        new(index, index, affinity);
}
