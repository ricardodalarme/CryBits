namespace CryBits.Rendering.DrawLists;

/// <summary>
/// The border widths of a nine-slice sprite, in draw-list units.
/// </summary>
/// <remarks>
/// The borders are the regions that keep their size when a sprite is stretched; the center and the
/// edges repeat or stretch. All four values must be non-negative, and a zero border collapses the
/// corresponding slice.
/// </remarks>
/// <param name="Left">The left border width.</param>
/// <param name="Top">The top border height.</param>
/// <param name="Right">The right border width.</param>
/// <param name="Bottom">The bottom border height.</param>
public readonly record struct Thickness(float Left, float Top, float Right, float Bottom)
{
    /// <summary>A border of zero on every edge.</summary>
    public static readonly Thickness Zero = new(0f, 0f, 0f, 0f);

    /// <summary>Creates a border with the same width on every edge.</summary>
    /// <param name="all">The width applied to every edge.</param>
    /// <returns>The uniform border.</returns>
    public static Thickness Uniform(float all) => new(all, all, all, all);

    /// <summary>The sum of the horizontal borders.</summary>
    public float Horizontal => Left + Right;

    /// <summary>The sum of the vertical borders.</summary>
    public float Vertical => Top + Bottom;

    /// <summary>Returns whether every edge is zero.</summary>
    public bool IsZero => Left == 0f && Top == 0f && Right == 0f && Bottom == 0f;
}
