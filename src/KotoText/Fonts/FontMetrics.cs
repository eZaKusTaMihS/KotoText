namespace KotoText;

/// <summary>
/// Vertical typographic metrics for a font face at a specific pixel size, expressed relative to the text baseline.
/// </summary>
/// <remarks>
/// Uses the OpenType/FreeType Y-up sign convention (positive above the baseline, negative below), opposite to
/// Y-down layout coordinates. Each decoration field falls back to a layout-derived default on its own: a thickness
/// when non-positive or non-finite, a position when <c>0</c> or non-finite.
/// </remarks>
/// <param name="Ascent">Distance above the baseline (typically positive).</param>
/// <param name="Descent">Distance below the baseline (typically negative).</param>
/// <param name="LineGap">Additional recommended spacing between lines (typically non-negative).</param>
/// <param name="LineHeight">Recommended baseline-to-baseline line height; must be greater than <c>0</c>.</param>
/// <param name="UnderlinePosition">Underline center offset relative to the baseline (typically negative, below the baseline).</param>
/// <param name="UnderlineThickness">Recommended stroke thickness for underlines.</param>
/// <param name="StrikethroughPosition">Strikethrough center offset relative to the baseline (typically positive, above the baseline).</param>
/// <param name="StrikethroughThickness">Recommended stroke thickness for strikethrough lines.</param>
public readonly record struct FontMetrics(
    float Ascent,
    float Descent,
    float LineGap,
    float LineHeight,
    float UnderlinePosition = 0f,
    float UnderlineThickness = 0f,
    float StrikethroughPosition = 0f,
    float StrikethroughThickness = 0f
);
