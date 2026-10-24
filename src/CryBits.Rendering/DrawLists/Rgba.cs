namespace CryBits.Rendering.DrawLists;

/// <summary>
/// A renderer-agnostic 32-bit color, stored as unpremultiplied RGBA channels.
/// </summary>
/// <remarks>
/// The layout is deliberately independent of every backend: MonoGame maps it to
/// <c>Microsoft.Xna.Framework.Color</c> and Skia to <c>SKColor</c> at the edge. Channel order is
/// red, green, blue, alpha in the record and RGBA in the packed form, so diagnostics and tests read
/// the same value a painter would.
/// </remarks>
/// <param name="R">The red channel.</param>
/// <param name="G">The green channel.</param>
/// <param name="B">The blue channel.</param>
/// <param name="A">The alpha channel; zero is fully transparent.</param>
public readonly record struct Rgba(byte R, byte G, byte B, byte A)
{
    /// <summary>Opaque white.</summary>
    public static readonly Rgba White = new(255, 255, 255, 255);

    /// <summary>Fully transparent black.</summary>
    public static readonly Rgba Transparent = new(0, 0, 0, 0);

    /// <summary>Opaque black.</summary>
    public static readonly Rgba Black = new(0, 0, 0, 255);

    /// <summary>Creates an opaque color from its RGB channels.</summary>
    /// <param name="r">The red channel.</param>
    /// <param name="g">The green channel.</param>
    /// <param name="b">The blue channel.</param>
    /// <returns>The opaque color.</returns>
    public static Rgba FromRgb(byte r, byte g, byte b) => new(r, g, b, 255);

    /// <summary>Creates a color from a packed <c>0xRRGGBBAA</c> value.</summary>
    /// <param name="value">The packed color.</param>
    /// <returns>The unpacked color.</returns>
    public static Rgba FromRgba(uint value) =>
        new((byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value);

    /// <summary>Packs the color into a <c>0xRRGGBBAA</c> value.</summary>
    /// <returns>The packed color.</returns>
    public uint ToRgba() => ((uint)R << 24) | ((uint)G << 16) | ((uint)B << 8) | A;

    /// <summary>Returns the color with a different alpha channel.</summary>
    /// <param name="alpha">The new alpha channel.</param>
    /// <returns>The color with the requested opacity.</returns>
    public Rgba WithAlpha(byte alpha) => new(R, G, B, alpha);

    /// <summary>Multiplies two colors channel by channel, including alpha.</summary>
    /// <param name="other">The color to multiply by, typically a tint.</param>
    /// <returns>The product of the two colors.</returns>
    /// <remarks>
    /// The product is the natural tint operation for a renderer-agnostic draw list: a white tint is
    /// the identity, and a transparent tint makes the result transparent.
    /// </remarks>
    public Rgba Multiply(Rgba other) =>
        new(
            (byte)((R * other.R) / 255),
            (byte)((G * other.G) / 255),
            (byte)((B * other.B) / 255),
            (byte)((A * other.A) / 255));
}
