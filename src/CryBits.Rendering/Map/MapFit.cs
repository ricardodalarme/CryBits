using CryBits.Core.Math;
using CryBits.Rendering.DrawLists;

namespace CryBits.Rendering.Map;

/// <summary>How a whole map sits inside a picture, keeping its shape.</summary>
/// <param name="WorldX">The map's left edge, in world units.</param>
/// <param name="WorldY">The map's top edge, in world units.</param>
/// <param name="Scale">Picture pixels per world unit.</param>
/// <param name="Left">Where the map starts across the picture.</param>
/// <param name="Top">Where the map starts down the picture.</param>
/// <param name="Width">How wide the map is drawn.</param>
/// <param name="Height">How tall the map is drawn.</param>
public readonly record struct MapFit(
    float WorldX,
    float WorldY,
    float Scale,
    float Left,
    float Top,
    float Width,
    float Height
)
{
    /// <summary>Where a world position is in the picture.</summary>
    public PointF ToPicture(WorldPosition position) =>
        new(Left + ((position.X - WorldX) * Scale), Top + ((position.Y - WorldY) * Scale));

    /// <summary>The world position under a place in the picture, or <see langword="null"/> off the map.</summary>
    public WorldPosition? ToWorld(float x, float y) =>
        x < Left || y < Top || x >= Left + Width || y >= Top + Height
            ? null
            : new WorldPosition((int)(WorldX + ((x - Left) / Scale)), (int)(WorldY + ((y - Top) / Scale)));
}
