namespace KotoText.Unicode;

/// <summary>
/// Classification of a UAX #14 line break opportunity reported by <see cref="LineBreakEnumerator"/>.
/// </summary>
public enum LineBreakKind : byte {
    /// <summary>A soft break opportunity where wrapping may occur if needed.</summary>
    Allowed,

    /// <summary>A mandatory break required after explicit line-break characters (<c>BK</c>, <c>CR</c>, <c>LF</c>, <c>NL</c>) or at end of text (LB3).</summary>
    Mandatory
}
