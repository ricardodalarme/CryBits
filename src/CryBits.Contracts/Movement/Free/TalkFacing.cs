using CryBits.Core.Math;

namespace CryBits.Contracts.Movement.Free;

/// <summary>
/// Whether a character faces what it uses with the talk key. The client picks by it and the server
/// checks it, so nobody uses a thing behind their back.
/// </summary>
public static class TalkFacing
{
    /// <summary>
    /// Determines whether the nearest point of a target is ahead: at most 60 degrees from the facing, or
    /// no farther to the side than a body is wide. A target stood on counts whatever the facing.
    /// </summary>
    /// <param name="from">The character's centre.</param>
    /// <param name="facing">The direction the character faces.</param>
    /// <param name="target">The ground the target covers.</param>
    /// <returns><see langword="true"/> when the character faces the target.</returns>
    public static bool Faces(WorldPosition from, Direction facing, WorldRect target)
    {
        var dx = Math.Clamp(from.X, target.X, target.Right - 1) - from.X;
        var dy = Math.Clamp(from.Y, target.Y, target.Bottom - 1) - from.Y;
        if (dx == 0 && dy == 0)
        {
            return true;
        }

        var delta = facing.Delta();
        var forward = (dx * delta.X) + (dy * delta.Y);
        var side = Math.Abs((dx * delta.Y) - (dy * delta.X));
        return forward > 0 && (side <= CharacterBody.Box.HalfWidth || side * side <= 3 * forward * forward);
    }

    /// <summary>Determines whether a character faces another one.</summary>
    /// <param name="from">The character's centre.</param>
    /// <param name="facing">The direction the character faces.</param>
    /// <param name="other">The other character's centre.</param>
    /// <returns><see langword="true"/> when the character faces the other.</returns>
    public static bool Faces(WorldPosition from, Direction facing, WorldPosition other)
    {
        var body = CharacterBody.Box;
        return Faces(
            from,
            facing,
            new WorldRect(other.X - body.HalfWidth, other.Y - body.HalfHeight, 2 * body.HalfWidth, 2 * body.HalfHeight)
        );
    }
}
