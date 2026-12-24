using System.Numerics;

namespace KotoText;

/// <summary>
/// A 2D extent in the caller-defined coordinate space, with implicit conversion to and from <see cref="Vector2"/>.
/// </summary>
/// <param name="Width">Horizontal extent.</param>
/// <param name="Height">Vertical extent.</param>
public readonly record struct TextSize(float Width, float Height) {
    /// <summary>Converts a <see cref="Vector2"/> to a <see cref="TextSize"/>.</summary>
    /// <param name="v">Vector whose <see cref="Vector2.X"/> maps to <see cref="Width"/> and <see cref="Vector2.Y"/> maps to <see cref="Height"/>.</param>
    /// <returns>The corresponding <see cref="TextSize"/>.</returns>
    public static implicit operator TextSize(Vector2 v) => new(v.X, v.Y);

    /// <summary>Converts a <see cref="TextSize"/> to a <see cref="Vector2"/>.</summary>
    /// <param name="size">Extent whose <see cref="Width"/> maps to <see cref="Vector2.X"/> and <see cref="Height"/> maps to <see cref="Vector2.Y"/>.</param>
    /// <returns>The corresponding <see cref="Vector2"/>.</returns>
    public static implicit operator Vector2(TextSize size) => new(size.Width, size.Height);
}
