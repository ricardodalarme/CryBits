using CryBits.Content.Maps.Areas;
using CryBits.Content.Rules;
using CryBits.Contracts.Movement;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Tests.Registration;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Tests.Death;

/// <summary>What a death takes and where it leads.</summary>
public sealed class DeathCostTests
{
    [Theory]
    [InlineData(10, 60, 50)]
    [InlineData(50, 3, 0)]
    [InlineData(0, 60, 60)]
    public void Death_takes_a_share_of_the_level_and_never_drops_below_its_start(
        int percent,
        long experience,
        long left
    )
    {
        var zone = Zone(new DeathRules { ExperiencePercent = percent });

        Assert.Equal(left, DieWith(zone, experience));
    }

    [Theory]
    [InlineData(0, 0, 60)]
    [InlineData(20, 0, 40)]
    [InlineData(20, 2, 60)]
    public void A_map_and_a_low_level_change_what_is_lost(int mapPercent, int protectedBelowLevel, long left)
    {
        var zone = Zone(
            new DeathRules { ExperiencePercent = 10, ProtectedBelowLevel = protectedBelowLevel },
            new MapDeathRule(mapPercent)
        );

        Assert.Equal(left, DieWith(zone, 60));
    }

    [Fact]
    public void A_map_with_a_return_place_brings_the_player_back_there()
    {
        var back = new WarpTarget(CoreSystemTestKit.WarpMap, new TilePosition(5, 6), Direction.Left);
        var zone = Zone(new DeathRules { RespawnSeconds = 3 }, new MapDeathRule(Respawn: back));
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(4, 4), hp: 0);

        zone.RunPhase(SystemPhase.PostSimulation, 10);
        zone.RunPhase(SystemPhase.PostSimulation, 99);
        Assert.True(zone.World.Read<VitalPools>(player).IsDead);

        zone.RunPhase(SystemPhase.PostSimulation, 100);

        var position = zone.World.Read<Position>(player);
        Assert.Equal(back.Map, position.Map);
        Assert.Equal(back.Position, position.Tile);
        Assert.Equal(back.Facing, position.Facing);
    }

    // Level one needs 100 experience for level two, so a percent is also an amount.
    private static long DieWith(CoreZone zone, long experience)
    {
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(4, 4), hp: 0, experience: experience);

        zone.RunPhase(SystemPhase.PostSimulation, 10);
        zone.RunPhase(SystemPhase.PostSimulation, 11);

        return zone.World.Read<ProgressionState>(player).Experience;
    }

    private static CoreZone Zone(DeathRules death, MapDeathRule map = default)
    {
        var rules = CoreSystemTestKit.Rules(
            vitals: new VitalsRules(0, 0, 0),
            progression: new ProgressionRules(100, 0, 10, 0, 0)
        ) with
        {
            Death = death,
        };
        return CoreSystemTestKit.NewZone(CoreSystemTestKit.NewContent(rules, includeWarpMap: true, death: map));
    }
}
