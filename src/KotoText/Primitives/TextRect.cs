namespace KotoText;

/// <summary>
/// An axis-aligned rectangle in a top-down Y coordinate system.
/// </summary>
/// <param name="X">Left edge coordinate.</param>
/// <param name="Y">Top edge coordinate.</param>
/// <param name="Width">Horizontal extent.</param>
/// <param name="Height">Vertical extent.</param>
public readonly record struct TextRect(float X, float Y, float Width, float Height);
