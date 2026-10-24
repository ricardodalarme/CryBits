namespace CryBits.UI.Theme;

/// <summary>
/// A straight, non-premultiplied RGBA color used by the UI model and the theme tokens.
/// </summary>
/// <remarks>
/// The UI model never references a toolkit color type. A view adapter converts this value to its own
/// brush, which keeps the theme data and the layout testable headless.
/// </remarks>
/// <param name="R">The red channel.</param>
/// <param name="G">The green channel.</param>
/// <param name="B">The blue channel.</param>
/// <param name="A">The alpha channel; 255 is opaque.</param>
public readonly record struct UiColor(byte R, byte G, byte B, byte A = byte.MaxValue)
{
    /// <summary>A fully transparent color.</summary>
    public static readonly UiColor Transparent = new(0, 0, 0, 0);

    /// <summary>Packs the color as <c>0xAARRGGBB</c>.</summary>
    /// <returns>The packed ARGB value.</returns>
    public uint ToArgb() =>
        ((uint)A << 24) | ((uint)R << 16) | ((uint)G << 8) | B;

    /// <summary>Returns whether the color is fully opaque.</summary>
    public bool IsOpaque => A == byte.MaxValue;

    /// <summary>Computes the WCAG 2.1 relative luminance of the color.</summary>
    /// <returns>The luminance in <c>0..1</c>, ignoring the alpha channel.</returns>
    public double RelativeLuminance()
    {
        static double Channel(byte value)
        {
            var normalized = value / 255.0;
            return normalized <= 0.04045
                ? normalized / 12.92
                : Math.Pow((normalized + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Channel(R)) + (0.7152 * Channel(G)) + (0.0722 * Channel(B));
    }

    /// <summary>Computes the WCAG 2.1 contrast ratio against another color.</summary>
    /// <param name="other">The color to compare against.</param>
    /// <returns>The contrast ratio in <c>1..21</c>.</returns>
    public double ContrastRatio(UiColor other)
    {
        double first = RelativeLuminance();
        double second = other.RelativeLuminance();
        double lighter = Math.Max(first, second);
        double darker = Math.Min(first, second);

        return (lighter + 0.05) / (darker + 0.05);
    }
}
