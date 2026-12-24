namespace KotoText;

/// <summary>
/// Immutable typographic style applied to a text span during layout.
/// </summary>
/// <param name="Font">Requested host font handle.</param>
/// <param name="FontSize">Font size in caller-defined units passed to <see cref="IFontMetricsProvider"/>.</param>
/// <param name="Color">Foreground text color.</param>
/// <param name="Decorations">Underline/strikethrough decoration flags.</param>
/// <param name="LetterSpacing">
/// Additional horizontal spacing inserted once between adjacent grapheme clusters; non-finite values default to
/// <c>0</c>, and negative spacing clamps each cluster so it does not move left of the preceding cluster.
/// </param>
/// <param name="UserTag">Opaque host-defined metadata tag preserved on output runs for interaction or hit-testing.</param>
public readonly record struct TextStyle(
    FontId Font,
    float FontSize,
    TextColor Color,
    TextDecorations Decorations = TextDecorations.None,
    float LetterSpacing = 0f,
    int UserTag = 0
);
