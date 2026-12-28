using CryBits.Content.Definitions;
using CryBits.Contracts.Movement;
using CryBits.Core.Math;

namespace CryBits.Gameplay.Shared.Areas;

/// <summary>
/// Integer tests for which characters stand inside a ground area. The server and the game window use
/// the same tests, so both draw and hit the same shape.
/// </summary>
public static class AreaGeometry
{
    /// <summary>The half-angle of a cone, in degrees: a target at most this far from the facing is inside.</summary>
    public const int ConeHalfAngleDegrees = 60;

    /// <summary>Determines whether a target is inside an area shape anchored at a position.</summary>
    /// <param name="shape">The area shape.</param>
    /// <param name="anchor">The area's anchor position and facing.</param>
    /// <param name="radiusTiles">Circle radius in tiles.</param>
    /// <param name="lengthTiles">Line and cone length in tiles.</param>
    /// <param name="widthTiles">Line and rectangle width in tiles.</param>
    /// <param name="heightTiles">Rectangle height in tiles.</param>
    /// <param name="target">The target's centre.</param>
    /// <returns><see langword="true"/> when the target is inside the shape.</returns>
    public static bool Contains(
        AreaShape shape,
        in Position anchor,
        int radiusTiles,
        int lengthTiles,
        int widthTiles,
        int heightTiles,
        WorldPosition target
    ) =>
        shape switch
        {
            AreaShape.Circle => InCircle(anchor.World, target, radiusTiles),
            AreaShape.Line => InLine(anchor.World, anchor.Facing, target, lengthTiles, widthTiles),
            AreaShape.Cone => InCone(anchor.World, anchor.Facing, target, lengthTiles),
            AreaShape.Rectangle => InRectangle(anchor.World, target, widthTiles, heightTiles),
            _ => false,
        };

    /// <summary>Determines whether a target is inside a circle, including its edge.</summary>
    /// <param name="anchor">The circle centre.</param>
    /// <param name="target">The target centre.</param>
    /// <param name="radiusTiles">The radius in tiles.</param>
    /// <returns><see langword="true"/> when the target is inside.</returns>
    public static bool InCircle(WorldPosition anchor, WorldPosition target, int radiusTiles)
    {
        var radius = (long)radiusTiles * WorldUnits.PerTile;
        var dx = (long)target.X - anchor.X;
        var dy = (long)target.Y - anchor.Y;
        return (dx * dx) + (dy * dy) <= radius * radius;
    }

    /// <summary>Determines whether a target is inside a straight strip starting at the anchor.</summary>
    /// <param name="anchor">The strip start.</param>
    /// <param name="facing">The direction the strip runs; a non-cardinal direction has no strip.</param>
    /// <param name="target">The target centre.</param>
    /// <param name="lengthTiles">The strip length in tiles.</param>
    /// <param name="widthTiles">The strip width in tiles.</param>
    /// <returns><see langword="true"/> when the target is inside, including its edges.</returns>
    public static bool InLine(
        WorldPosition anchor,
        Direction facing,
        WorldPosition target,
        int lengthTiles,
        int widthTiles
    )
    {
        if (!facing.IsCardinal())
        {
            return false;
        }

        var delta = facing.Delta();
        var dx = (long)target.X - anchor.X;
        var dy = (long)target.Y - anchor.Y;
        var forward = (dx * delta.X) + (dy * delta.Y);
        var side = (dx * delta.Y) - (dy * delta.X);
        var length = (long)lengthTiles * WorldUnits.PerTile;
        var width = (long)widthTiles * WorldUnits.PerTile;
        return forward >= 0 && forward <= length && Math.Abs(side) * 2 <= width;
    }

    /// <summary>Determines whether a target is inside a cone starting at the anchor.</summary>
    /// <param name="anchor">The cone start.</param>
    /// <param name="facing">The direction the cone opens; a non-cardinal direction has no cone.</param>
    /// <param name="target">The target centre.</param>
    /// <param name="lengthTiles">The cone length in tiles.</param>
    /// <returns><see langword="true"/> when the target is inside, including its edges.</returns>
    public static bool InCone(WorldPosition anchor, Direction facing, WorldPosition target, int lengthTiles)
    {
        if (!facing.IsCardinal())
        {
            return false;
        }

        var delta = facing.Delta();
        var dx = (long)target.X - anchor.X;
        var dy = (long)target.Y - anchor.Y;
        var forward = (dx * delta.X) + (dy * delta.Y);
        var side = (dx * delta.Y) - (dy * delta.X);
        var length = (long)lengthTiles * WorldUnits.PerTile;
        return forward >= 0 && (dx * dx) + (dy * dy) <= length * length && side * side <= 3 * forward * forward;
    }

    /// <summary>Determines whether a target is inside an axis-aligned rectangle centred on the anchor.</summary>
    /// <param name="anchor">The rectangle centre.</param>
    /// <param name="target">The target centre.</param>
    /// <param name="widthTiles">The rectangle width in tiles.</param>
    /// <param name="heightTiles">The rectangle height in tiles.</param>
    /// <returns><see langword="true"/> when the target is inside, including its edges.</returns>
    public static bool InRectangle(WorldPosition anchor, WorldPosition target, int widthTiles, int heightTiles)
    {
        var dx = Math.Abs((long)target.X - anchor.X);
        var dy = Math.Abs((long)target.Y - anchor.Y);
        return dx * 2 <= (long)widthTiles * WorldUnits.PerTile && dy * 2 <= (long)heightTiles * WorldUnits.PerTile;
    }
}
