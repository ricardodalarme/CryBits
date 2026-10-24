namespace CryBits.Rendering.DrawLists;

/// <summary>
/// A position in draw-list space.
/// </summary>
/// <remarks>
/// Draw lists carry sub-tile world units for moving entities, so the coordinate is a float even though
/// the authoritative simulation is integer-only. The value is derived by the scene builder from an
/// integer <see cref="CryBits.Core.Math.WorldPosition"/>; no simulation state is ever stored here.
/// </remarks>
/// <param name="X">The horizontal coordinate.</param>
/// <param name="Y">The vertical coordinate.</param>
public readonly record struct PointF(float X, float Y)
{
    /// <summary>The origin of draw-list space.</summary>
    public static readonly PointF Zero = new(0f, 0f);
}
