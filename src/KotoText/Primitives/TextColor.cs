namespace KotoText;

/// <summary>
/// 8-bit-per-channel RGBA color, packable as <c>0xRRGGBBAA</c>.
/// </summary>
/// <param name="R">Red channel (<c>0..255</c>).</param>
/// <param name="G">Green channel (<c>0..255</c>).</param>
/// <param name="B">Blue channel (<c>0..255</c>).</param>
/// <param name="A">Alpha channel (<c>0</c> = transparent, <c>255</c> = opaque).</param>
public readonly record struct TextColor(byte R, byte G, byte B, byte A) {
    /// <summary>
    /// Whether <see cref="A"/> is <c>0</c>.
    /// </summary>
    public bool IsTransparent => A == 0;

    /// <summary>
    /// Packs the color into a big-endian <c>0xRRGGBBAA</c> 32-bit integer.
    /// </summary>
    /// <returns>The packed <c>0xRRGGBBAA</c> representation.</returns>
    public uint ToRgba32() => (uint)(R << 24 | G << 16 | B << 8 | A);

    /// <summary>
    /// Unpacks a color from a big-endian <c>0xRRGGBBAA</c> 32-bit integer.
    /// </summary>
    /// <param name="rgba">Packed <c>0xRRGGBBAA</c> value.</param>
    /// <returns>The unpacked <see cref="TextColor"/>.</returns>
    public static TextColor FromRgba32(uint rgba) =>
        new((byte)(rgba >> 24), (byte)(rgba >> 16), (byte)(rgba >> 8), (byte)rgba);
}
