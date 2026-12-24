namespace KotoText;

/// <summary>
/// Opaque host-assigned font handle (such as a font-family slot or style face index) interpreted solely by <see cref="IFontMetricsProvider"/>.
/// </summary>
/// <param name="Value">Underlying host-defined integer identifier.</param>
public readonly record struct FontId(int Value) {
    /// <summary>
    /// The default sentinel font handle (<c>0</c>).
    /// </summary>
    public static readonly FontId Default = new(0);

    /// <summary>Wraps a raw host integer handle as a <see cref="FontId"/>.</summary>
    /// <param name="value">Host-defined font identifier.</param>
    /// <returns>A <see cref="FontId"/> carrying <paramref name="value"/>.</returns>
    public static implicit operator FontId(int value) => new(value);

    /// <summary>Extracts the underlying host integer handle from a <see cref="FontId"/>.</summary>
    /// <param name="id">Font handle to unwrap.</param>
    /// <returns>The underlying integer <see cref="Value"/>.</returns>
    public static implicit operator int(FontId id) => id.Value;
}
