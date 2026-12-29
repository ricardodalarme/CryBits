using CryBits.Content.Definitions.Combat;
using CryBits.Content.Rules;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Combat;

namespace CryBits.Gameplay.Server.Tests.Combat;

/// <summary>Verifies the integer edges of every attack shape, body-edge reach, and aimed shape checks.</summary>
public sealed class AttackGeometryTests
{
    private static readonly MapId Map = new(Guid.Parse("11111111-1111-4111-8111-111111111111"));

    /// <summary>Reach is measured between body edges, including the exact boundary and a diagonal.</summary>
    [Fact]
    public void Reach_is_measured_between_body_edges()
    {
        const int Reach = 1360;
        const int Limit = Reach + (2 * AttackGeometry.BodyRadius);
        var attacker = new WorldPosition(2000, 2000);

        Assert.True(AttackGeometry.InReach(attacker, attacker.Translate(Limit, 0), Reach));
        Assert.False(AttackGeometry.InReach(attacker, attacker.Translate(Limit + 1, 0), Reach));
        Assert.True(AttackGeometry.InReach(attacker, attacker.Translate(-Limit, 0), Reach));
        Assert.False(AttackGeometry.InReach(attacker, attacker.Translate(0, Limit + 1), Reach));

        // A 3-4-5 diagonal whose centre distance is exactly the body-edge limit.
        Assert.True(AttackGeometry.InReach(attacker, attacker.Translate(Limit * 3 / 5, Limit * 4 / 5), Reach));
        Assert.False(AttackGeometry.InReach(attacker, attacker.Translate((Limit * 3 / 5) + 1, Limit * 4 / 5), Reach));
    }

    /// <summary>The 60-degree arc accepts its last interior integer slope and rejects the next one.</summary>
    [Fact]
    public void Arc_ends_at_sixty_degrees()
    {
        const int Reach = 4000;
        var attacker = new WorldPosition(2000, 2000);

        Assert.True(AttackGeometry.InArc(attacker, Direction.Right, attacker.Translate(1000, -1732), Reach));
        Assert.False(AttackGeometry.InArc(attacker, Direction.Right, attacker.Translate(1000, -1733), Reach));
        Assert.True(AttackGeometry.InArc(attacker, Direction.Right, attacker.Translate(1000, -1000), Reach));
        Assert.False(AttackGeometry.InArc(attacker, Direction.Right, attacker.Translate(-1000, 0), Reach));
        Assert.False(AttackGeometry.InArc(attacker, Direction.Right, attacker.Translate(0, 1000), Reach));
    }

    /// <summary>The arc still enforces the body-edge reach at its boundary.</summary>
    [Fact]
    public void Arc_respects_reach_at_the_boundary()
    {
        const int Reach = 1000;
        var attacker = new WorldPosition(2000, 2000);
        var limit = Reach + (2 * AttackGeometry.BodyRadius);

        Assert.True(AttackGeometry.InArc(attacker, Direction.Right, attacker.Translate(limit, 0), Reach));
        Assert.False(AttackGeometry.InArc(attacker, Direction.Right, attacker.Translate(limit + 1, 0), Reach));
    }

    /// <summary>A line accepts its exact forward and side edges and rejects anything behind or diagonal.</summary>
    [Fact]
    public void Line_ends_at_its_side_and_reach_limits()
    {
        const int Reach = 1000;
        var attacker = new WorldPosition(2000, 2000);
        var limit = Reach + (2 * AttackGeometry.BodyRadius);
        var side = AttackGeometry.BodyRadius * 3 / 2;

        Assert.True(AttackGeometry.InLine(attacker, Direction.Right, attacker.Translate(limit, 0), Reach));
        Assert.False(AttackGeometry.InLine(attacker, Direction.Right, attacker.Translate(limit + 1, 0), Reach));
        Assert.True(AttackGeometry.InLine(attacker, Direction.Right, attacker.Translate(1, side), Reach));
        Assert.False(AttackGeometry.InLine(attacker, Direction.Right, attacker.Translate(1, side + 1), Reach));
        Assert.True(AttackGeometry.InLine(attacker, Direction.Right, attacker.Translate(1, -side), Reach));
        Assert.False(AttackGeometry.InLine(attacker, Direction.Right, attacker.Translate(1, -(side + 1)), Reach));
        Assert.False(AttackGeometry.InLine(attacker, Direction.Right, attacker.Translate(-1, 0), Reach));
        Assert.False(AttackGeometry.InLine(attacker, Direction.Right, attacker.Translate(0, 1), Reach));
        Assert.False(AttackGeometry.InLine(attacker, Direction.Right, attacker.Translate(1000, 1000), Reach));
    }

    /// <summary>A circle accepts every direction up to the body-edge reach and rejects one unit past it.</summary>
    [Fact]
    public void Circle_reaches_every_direction_to_its_edge()
    {
        const int Reach = 1000;
        var attacker = new WorldPosition(2000, 2000);
        var limit = Reach + (2 * AttackGeometry.BodyRadius);
        var position = new Position(Map, attacker, Direction.Right);

        foreach (
            var target in new[]
            {
                attacker.Translate(limit, 0),
                attacker.Translate(-limit, 0),
                attacker.Translate(0, limit),
                attacker.Translate(0, -limit),
                attacker.Translate(limit * 3 / 5, limit * 4 / 5),
            }
        )
        {
            Assert.True(AttackGeometry.InShape(WeaponShape.Circle, position, target, Reach));
        }

        Assert.False(AttackGeometry.InShape(WeaponShape.Circle, position, attacker.Translate(limit + 1, 0), Reach));
        Assert.False(AttackGeometry.InShape(WeaponShape.Circle, position, attacker.Translate(0, limit + 1), Reach));
        Assert.False(
            AttackGeometry.InShape(
                WeaponShape.Circle,
                position,
                attacker.Translate((limit * 3 / 5) + 1, limit * 4 / 5),
                Reach
            )
        );
    }

    /// <summary>A target shape reaches one body in every direction up to its edge, like a circle.</summary>
    [Fact]
    public void Target_shape_reaches_one_body_to_its_edge()
    {
        const int Reach = 1000;
        var attacker = new WorldPosition(2000, 2000);
        var limit = Reach + (2 * AttackGeometry.BodyRadius);
        var position = new Position(Map, attacker, Direction.Right);

        Assert.True(AttackGeometry.InShape(WeaponShape.Target, position, attacker.Translate(limit, 0), Reach));
        Assert.False(AttackGeometry.InShape(WeaponShape.Target, position, attacker.Translate(limit + 1, 0), Reach));
        Assert.True(AttackGeometry.InShape(WeaponShape.Target, position, attacker.Translate(0, -limit), Reach));
        Assert.False(AttackGeometry.InShape(WeaponShape.Target, position, attacker.Translate(0, -limit - 1), Reach));
    }

    /// <summary>Aiming turns the attacker toward the target before checking the shape.</summary>
    [Fact]
    public void Can_aim_turns_toward_the_target_before_checking_shape()
    {
        const int Reach = 2000;
        var attacker = new Position(Map, new WorldPosition(2000, 2000), Direction.Down);
        var straight = new Position(Map, new WorldPosition(3000, 2000), Direction.Down);
        var diagonal = new Position(Map, new WorldPosition(3000, 3000), Direction.Down);

        Assert.True(AttackGeometry.CanAim(WeaponShape.Line, attacker, straight, Reach));
        Assert.False(AttackGeometry.CanAim(WeaponShape.Line, attacker, diagonal, Reach));
        Assert.True(AttackGeometry.CanAim(WeaponShape.Arc, attacker, diagonal, Reach));
        Assert.True(AttackGeometry.CanAim(WeaponShape.Target, attacker, diagonal, Reach));
        Assert.True(AttackGeometry.CanAim(WeaponShape.Circle, attacker, diagonal, Reach));
    }

    /// <summary>Reach comes from the weapon, falls back to the rule, and never exceeds sixty-four tiles.</summary>
    [Fact]
    public void Reach_uses_the_weapon_or_the_rule_up_to_the_cap()
    {
        var rules = new CombatRules(10, 1, 0, 1000, 0, 1, 0, 2);

        Assert.Equal(2 * WorldUnits.PerTile, AttackGeometry.ReachUnits(rules, null));
        Assert.Equal(3 * WorldUnits.PerTile, AttackGeometry.ReachUnits(rules, new WeaponProfile { RangeTiles = 3 }));
        Assert.Equal(
            AttackGeometry.MaxReachTiles * WorldUnits.PerTile,
            AttackGeometry.ReachUnits(rules, new WeaponProfile { RangeTiles = 100 })
        );
    }
}
