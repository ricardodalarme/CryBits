using CryBits.Contracts.Movement;
using CryBits.Core.Math;
using CryBits.Contracts.Movement.Collision;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Server.Combat;

/// <summary>
/// Integer tests for what an attack reaches. Distances are measured between body edges.
/// </summary>
public static class AttackGeometry
{
    /// <summary>The radius of a character as a target, in world units.</summary>
    public const int BodyRadius = 320;

    /// <summary>Determines whether two bodies are no farther apart than a reach.</summary>
    /// <param name="attacker">The attacker's centre.</param>
    /// <param name="target">The target's centre.</param>
    /// <param name="reach">The gap the attack crosses, in world units.</param>
    /// <returns><see langword="true"/> when the target is within reach.</returns>
    public static bool InReach(WorldPosition attacker, WorldPosition target, int reach)
    {
        var limit = (long)reach + (2 * BodyRadius);
        var dx = (long)target.X - attacker.X;
        var dy = (long)target.Y - attacker.Y;
        return Math.Abs(dx) <= limit && Math.Abs(dy) <= limit && (dx * dx) + (dy * dy) <= limit * limit;
    }

    /// <summary>
    /// Determines whether a target is inside a swing: within reach and at most 60 degrees from the facing.
    /// </summary>
    /// <param name="attacker">The attacker's centre.</param>
    /// <param name="facing">The direction of the swing.</param>
    /// <param name="target">The target's centre.</param>
    /// <param name="reach">The gap the swing crosses, in world units.</param>
    /// <returns><see langword="true"/> when the swing hits.</returns>
    public static bool InArc(WorldPosition attacker, Direction facing, WorldPosition target, int reach)
    {
        if (!InReach(attacker, target, reach))
        {
            return false;
        }

        var dx = (long)target.X - attacker.X;
        var dy = (long)target.Y - attacker.Y;
        if (dx == 0 && dy == 0)
        {
            return true;
        }

        var delta = facing.Delta();
        var forward = (dx * delta.X) + (dy * delta.Y);
        var side = (dx * delta.Y) - (dy * delta.X);
        return forward > 0 && side * side <= 3 * forward * forward;
    }

    /// <summary>
    /// Determines whether a target is inside a thrust: ahead of the attacker, within reach and no
    /// farther from the straight line than a body is wide.
    /// </summary>
    /// <param name="attacker">The attacker's centre.</param>
    /// <param name="facing">The direction of the thrust.</param>
    /// <param name="target">The target's centre.</param>
    /// <param name="reach">The gap the thrust crosses, in world units.</param>
    /// <returns><see langword="true"/> when the thrust hits.</returns>
    public static bool InLine(WorldPosition attacker, Direction facing, WorldPosition target, int reach)
    {
        var dx = (long)target.X - attacker.X;
        var dy = (long)target.Y - attacker.Y;
        var delta = facing.Delta();
        var forward = (dx * delta.X) + (dy * delta.Y);
        var side = (dx * delta.Y) - (dy * delta.X);
        return forward > 0 && forward <= (long)reach + (2 * BodyRadius) && Math.Abs(side) <= BodyRadius * 3 / 2;
    }

    /// <summary>
    /// Determines whether two places see each other: close enough in height (<see cref="Floors.Meet"/>), and no
    /// wall of the ground between them. Nothing of the ground stands in the way of a bridge.
    /// </summary>
    /// <param name="collision">The walls.</param>
    /// <param name="from">One end.</param>
    /// <param name="to">The other end.</param>
    /// <returns><see langword="true"/> when the line is open.</returns>
    public static bool HasLineOfSight(MapCatalogCollision collision, in Position from, in Position to)
    {
        ArgumentNullException.ThrowIfNull(collision);
        if (!Floors.Meet(collision.Maps, from, to))
        {
            return false;
        }

        if (from.Floor != Floors.Ground || to.Floor != Floors.Ground)
        {
            return true;
        }

        const int Spacing = WorldUnits.PerTile / 8;
        var span = Math.Max(Math.Abs((long)to.World.X - from.World.X), Math.Abs((long)to.World.Y - from.World.Y));
        var samples = (int)Math.Min(256, (span / Spacing) + 1);
        for (var sample = 1; sample < samples; sample++)
        {
            if (collision.IsBlocked(from.Map, WorldPosition.Lerp(from.World, to.World, sample, samples).ToTile()))
            {
                return false;
            }
        }

        return true;
    }
}
