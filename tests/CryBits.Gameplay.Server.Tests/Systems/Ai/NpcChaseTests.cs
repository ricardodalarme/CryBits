using CryBits.Content.Rules;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Movement.Collision;
using CryBits.Contracts.Movement.Free;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Ai;
using CryBits.Gameplay.Server.Tests.Systems.Core;

namespace CryBits.Gameplay.Server.Tests.Systems.Ai;

/// <summary>Verifies free NPC chasing around walls, separate chaser spots, and the path-search budget.</summary>
public sealed class NpcChaseTests
{
    private static readonly TileRect Bounds = new(0, 0, 16, 16);

    private static readonly TilePosition[] Ring = [new(5, 5), new(9, 5), new(9, 9), new(5, 9)];

    private static readonly TilePosition[] Starts =
    [
        new(4, 5),
        new(4, 6),
        new(4, 7),
        new(4, 8),
        new(5, 4),
        new(6, 4),
        new(4, 4),
        new(3, 5),
        new(5, 3),
        new(3, 4),
    ];

    /// <summary>Ten NPCs follow a player all the way around a building without stopping or leaving the floor.</summary>
    [Fact]
    public void Ten_npcs_chase_a_player_around_a_building_without_getting_stuck()
    {
        var zone = CreateZone(new TilePosition(5, 5), out var player, out var npcs);
        var collision = new MapCatalogCollision(zone.Content.Maps);
        var walls = new MapWalls(collision, AiTestKit.Map);
        var waypoint = 0;
        uint sequence = 1;
        var maxSearches = 0;
        var totalSearches = 0;
        var maxStuck = new int[npcs.Length];
        var movedTicks = new int[npcs.Length];
        var last = new WorldPosition[npcs.Length];

        for (var index = 0; index < npcs.Length; index++)
        {
            last[index] = zone.World.Read<Position>(npcs[index]).World;
        }

        const int Ticks = 600;
        for (var tick = 1; tick <= Ticks; tick++)
        {
            var playerPosition = zone.World.Read<Position>(player).World;
            var target = Ring[waypoint].ToWorldCenter();
            while (playerPosition.DistanceSquared(target) <= 32L * 32)
            {
                waypoint = (waypoint + 1) % Ring.Length;
                target = Ring[waypoint].ToWorldCenter();
            }

            var heading = Heading.FromVector(target.X - playerPosition.X, target.Y - playerPosition.Y);
            zone.Boundary.Commands.Add(new MoveCommand(player, sequence++, heading.Value, MovementMode.Walk));
            zone.RunGameplay(tick);

            var searches = zone.Brain.LastSearchCount;
            Assert.InRange(searches, 0, NpcBrainSystem.MaxSearchesPerTick);
            maxSearches = Math.Max(maxSearches, searches);
            totalSearches += searches;

            for (var index = 0; index < npcs.Length; index++)
            {
                var position = zone.World.Read<Position>(npcs[index]).World;
                Assert.True(
                    FreeMovementKernel.Fits(walls, position, CharacterBody.Box),
                    $"NPC {index} left the floor at {position} on tick {tick}."
                );
                if (position == last[index])
                {
                    maxStuck[index]++;
                }
                else
                {
                    last[index] = position;
                    maxStuck[index] = 0;
                    movedTicks[index]++;
                }
            }
        }

        Assert.True(maxSearches > 0, "The building must force at least one grid search.");
        Assert.True(maxSearches <= NpcBrainSystem.MaxSearchesPerTick);
        Assert.True(totalSearches <= Ticks * NpcBrainSystem.MaxSearchesPerTick);

        var playerFinal = zone.World.Read<Position>(player).World;
        var finals = new WorldPosition[npcs.Length];
        for (var index = 0; index < npcs.Length; index++)
        {
            Assert.True(
                maxStuck[index] <= 2 * NpcBrainSystem.ReplanInterval,
                $"NPC {index} stood still for {maxStuck[index]} ticks in a row."
            );
            Assert.True(
                movedTicks[index] > Ticks / 2,
                $"NPC {index} only moved on {movedTicks[index]} of {Ticks} ticks."
            );
            finals[index] = zone.World.Read<Position>(npcs[index]).World;
            Assert.True(
                finals[index].DistanceSquared(playerFinal) <= 1536L * 1536,
                $"NPC {index} ended {finals[index]} far from the player at {playerFinal}."
            );
        }

        Assert.Equal(npcs.Length, finals.Distinct().Count());
    }

    /// <summary>Ten chasers settle on separate spots next to a building, in a deterministic stable order.</summary>
    [Fact]
    public void Ten_chasers_settle_on_separate_spots_and_the_run_is_deterministic()
    {
        RunSettle(300, out var player, out var firstPositions, out var firstHash);
        RunSettle(300, out _, out var secondPositions, out var secondHash);

        Assert.Equal(firstHash, secondHash);
        Assert.Equal(firstPositions, secondPositions);

        for (var index = 0; index < firstPositions.Length; index++)
        {
            Assert.True(firstPositions[index].DistanceSquared(player) <= 1024L * 1024);
        }

        for (var left = 0; left < firstPositions.Length; left++)
        {
            for (var right = left + 1; right < firstPositions.Length; right++)
            {
                Assert.True(
                    firstPositions[left].DistanceSquared(firstPositions[right]) >= 128L * 128,
                    $"Chasers {left} and {right} settled too close: {firstPositions[left]} and {firstPositions[right]}."
                );
            }
        }
    }

    /// <summary>Runs the stationary near-building chase and captures final positions and state hash.</summary>
    private static void RunSettle(
        int ticks,
        out WorldPosition player,
        out WorldPosition[] positions,
        out CryBits.Core.Hashing.ContentHash hash
    )
    {
        var zone = CreateZone(new TilePosition(8, 5), out var playerHandle, out var npcs);
        for (var tick = 1; tick <= ticks; tick++)
        {
            zone.RunGameplay(tick);
        }

        player = zone.World.Read<Position>(playerHandle).World;
        positions = new WorldPosition[npcs.Length];
        for (var index = 0; index < npcs.Length; index++)
        {
            positions[index] = zone.World.Read<Position>(npcs[index]).World;
        }

        hash = TestStateHasher.Hash(zone.World);
    }

    /// <summary>Builds the sixteen-by-sixteen fixture with a three-by-three building in the middle.</summary>
    private static AiZone CreateZone(TilePosition playerTile, out EntityHandle player, out EntityHandle[] npcs)
    {
        static bool building(TilePosition tile) => tile.X is >= 6 and <= 8 && tile.Y is >= 6 and <= 8;
        var content = AiTestKit.NewContent(
            blocked: building,
            bounds: Bounds,
            movement: new MovementRules(32, 32, 3, 2),
            npcSpeed: 64,
            aggroRangeTiles: 8
        );
        var zone = new AiZone(content);
        player = AiTestKit.AddPlayer(zone, 100, playerTile);
        npcs = new EntityHandle[Starts.Length];
        for (var index = 0; index < npcs.Length; index++)
        {
            npcs[index] = AiTestKit.AddNpc(zone, index + 1, Starts[index], AiTestKit.AggressiveNpc);
        }

        return zone;
    }
}
