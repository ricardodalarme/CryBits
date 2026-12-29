using CryBits.Content.Definitions.Combat;
using CryBits.Content.Rules;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Movement.Collision;
using CryBits.Contracts.Movement.Free;
using CryBits.Core.Math;

namespace CryBits.Gameplay.Shared.Combat;

/// <summary>
/// Integer tests for what an attack reaches. Distances are measured between body edges, and the
/// game window and the server call the same tests so both agree on what a weapon can hit.
/// </summary>
public static class AttackGeometry
{
    /// <summary>The radius of a character as a target, in world units.</summary>
    public const int BodyRadius = 320;

    /// <summary>The farthest any attack may reach, in tiles.</summary>
    public const int MaxReachTiles = 64;

    /// <summary>Determines the reach of an attack in world units: the weapon's reach, or the rule's when it has none.</summary>
    /// <param name="rules">The game's combat rules.</param>
    /// <param name="weapon">The weapon's attack profile, or <see langword="null"/> for bare hands.</param>
    /// <returns>The reach in world units, capped at <see cref="MaxReachTiles"/>.</returns>
    public static int ReachUnits(in CombatRules rules, WeaponProfile? weapon) =>
        (int)
            Math.Min(
                (weapon?.RangeTiles ?? rules.AttackRangeTiles) * (long)WorldUnits.PerTile,
                MaxReachTiles * (long)WorldUnits.PerTile
            );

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

    /// <summary>Gets the four-way facing from one centre toward another.</summary>
    /// <param name="attacker">The attacker's centre.</param>
    /// <param name="target">The target's centre.</param>
    /// <returns>The facing toward the target, or <see cref="Direction.None"/> when they share a centre.</returns>
    public static Direction FacingToward(WorldPosition attacker, WorldPosition target) =>
        Heading.FromVector(target.X - attacker.X, target.Y - attacker.Y).Facing;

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

    /// <summary>Determines whether a target is inside a shape for the attacker's current position and facing.</summary>
    /// <param name="shape">The attack shape.</param>
    /// <param name="attacker">The attacker's position and facing.</param>
    /// <param name="target">The target's centre.</param>
    /// <param name="reach">The gap the attack crosses, in world units.</param>
    /// <returns><see langword="true"/> when the shape includes the target.</returns>
    public static bool InShape(WeaponShape shape, in Position attacker, WorldPosition target, int reach) =>
        shape switch
        {
            WeaponShape.Arc => InArc(attacker.World, attacker.Facing, target, reach),
            WeaponShape.Line => InLine(attacker.World, attacker.Facing, target, reach),
            WeaponShape.Circle or WeaponShape.Target or WeaponShape.Projectile => InReach(
                attacker.World,
                target,
                reach
            ),
            _ => false,
        };

    /// <summary>
    /// Determines whether an attacker can reach a target when it turns to face it. This is the check
    /// both the server and the game window use to agree on a chosen target.
    /// </summary>
    /// <param name="shape">The attack shape.</param>
    /// <param name="attacker">The attacker's position; its current facing is replaced by the turn.</param>
    /// <param name="target">The target's position.</param>
    /// <param name="reach">The gap the attack crosses, in world units.</param>
    /// <returns><see langword="true"/> when the target is in reach and shape ahead.</returns>
    public static bool CanAim(WeaponShape shape, in Position attacker, in Position target, int reach) =>
        InShape(shape, attacker with { Facing = FacingToward(attacker.World, target.World) }, target.World, reach);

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
