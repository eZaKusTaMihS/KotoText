namespace KotoText;

/// <summary>
/// A 2D point in the caller-defined coordinate space (no implicit DPI scaling is applied).
/// </summary>
/// <param name="X">Horizontal coordinate.</param>
/// <param name="Y">Vertical coordinate (increasing downward in top-down layout space).</param>
public readonly record struct TextPoint(float X, float Y);
