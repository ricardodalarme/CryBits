using CryBits.Contracts.Movement;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Death;
using CryBits.Gameplay.Server.Progression;
using CryBits.Gameplay.Server.Tests.Registration;
using CryBits.Gameplay.Server.Variables;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Tests.Death;

/// <summary>Where a player died is remembered until they walk back there.</summary>
public sealed class DeathPlaceTests
{
    [Fact]
    public void The_place_is_kept_through_the_respawn_and_forgotten_when_the_player_walks_back()
    {
        var variables = new VariableStore();
        var rules = CoreSystemTestKit.Rules(vitals: new Content.Rules.VitalsRules(0, 0, 0));
        var zone = new CoreZone(
            CoreSystemTestKit.NewContent(rules),
            withSystems: false,
            additional: [new LevelingSystem(), new DeathSystem(variables: variables)]
        );
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(9, 9), hp: 0);
        long respawnAt = 16 + (Content.Rules.DeathRules.DefaultRespawnSeconds * 30);

        zone.RunPhase(SystemPhase.PostSimulation, 16);

        Assert.True(DeathPlace.TryGet(zone.World, player, out var map, out var tile));
        Assert.Equal(CoreZone.Map, map);
        Assert.Equal(new TilePosition(9, 9), tile);

        // Back at the class start, far from where they fell.
        zone.RunPhase(SystemPhase.PostSimulation, respawnAt);
        zone.RunPhase(SystemPhase.PostSimulation, respawnAt + 8);
        Assert.NotEqual(new TilePosition(9, 9), zone.World.Read<Position>(player).Tile);
        Assert.True(DeathPlace.TryGet(zone.World, player, out _, out _));

        using (var write = zone.World.Write<Position>(player))
        {
            write.Value = write.Value with { World = new TilePosition(8, 8).ToWorldCenter() };
        }

        for (var tick = respawnAt + 9; tick <= respawnAt + 24; tick++)
        {
            zone.RunPhase(SystemPhase.PostSimulation, tick);
        }

        Assert.False(DeathPlace.TryGet(zone.World, player, out _, out _));
    }
}
