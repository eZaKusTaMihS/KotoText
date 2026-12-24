namespace KotoText;

/// <summary>
/// Disambiguates caret placement when a logical UTF-16 index maps to two visual positions (e.g., at a soft wrap).
/// </summary>
public enum CaretAffinity : byte {
    /// <summary>Associates the caret with the character following the index (start of the next line at a soft wrap).</summary>
    Downstream,

    /// <summary>Associates the caret with the character preceding the index (end of the previous line at a soft wrap).</summary>
    Upstream
}
