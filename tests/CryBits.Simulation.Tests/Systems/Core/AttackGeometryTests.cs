using CryBits.Core.Math;
using CryBits.Contracts.Components;
using CryBits.Simulation.Systems.Combat;

namespace CryBits.Simulation.Tests.Systems.Core;

/// <summary>Verifies the integer edge, body-edge reach, and arc boundaries of attack geometry.</summary>
public sealed class AttackGeometryTests
{
    /// <summary>Reach is measured between body edges, including the exact boundary and a diagonal.</summary>
    [Fact]
    public void Reach_is_measured_between_body_edges()
    {
        const int reach = 1360;
        const int limit = reach + (2 * AttackGeometry.BodyRadius);
        var attacker = new WorldPosition(2000, 2000);

        Assert.True(AttackGeometry.InReach(attacker, attacker.Translate(limit, 0), reach));
        Assert.False(AttackGeometry.InReach(attacker, attacker.Translate(limit + 1, 0), reach));
        Assert.True(AttackGeometry.InReach(attacker, attacker.Translate(-limit, 0), reach));
        Assert.False(AttackGeometry.InReach(attacker, attacker.Translate(0, limit + 1), reach));

        // A 3-4-5 diagonal whose centre distance is exactly the body-edge limit.
        Assert.True(AttackGeometry.InReach(attacker, attacker.Translate((limit * 3) / 5, (limit * 4) / 5), reach));
        Assert.False(AttackGeometry.InReach(attacker, attacker.Translate(((limit * 3) / 5) + 1, (limit * 4) / 5), reach));
    }

    /// <summary>The 60-degree arc accepts its last interior integer slope and rejects the next one.</summary>
    [Fact]
    public void Arc_ends_at_sixty_degrees()
    {
        const int reach = 4000;
        var attacker = new WorldPosition(2000, 2000);

        Assert.True(AttackGeometry.InArc(attacker, Direction.Right, attacker.Translate(1000, -1732), reach));
        Assert.False(AttackGeometry.InArc(attacker, Direction.Right, attacker.Translate(1000, -1733), reach));
        Assert.True(AttackGeometry.InArc(attacker, Direction.Right, attacker.Translate(1000, -1000), reach));
        Assert.False(AttackGeometry.InArc(attacker, Direction.Right, attacker.Translate(-1000, 0), reach));
        Assert.False(AttackGeometry.InArc(attacker, Direction.Right, attacker.Translate(0, 1000), reach));
    }

    /// <summary>The arc still enforces the body-edge reach at its boundary.</summary>
    [Fact]
    public void Arc_respects_reach_at_the_boundary()
    {
        const int reach = 1000;
        var attacker = new WorldPosition(2000, 2000);
        var limit = reach + (2 * AttackGeometry.BodyRadius);

        Assert.True(AttackGeometry.InArc(attacker, Direction.Right, attacker.Translate(limit, 0), reach));
        Assert.False(AttackGeometry.InArc(attacker, Direction.Right, attacker.Translate(limit + 1, 0), reach));
    }
}
