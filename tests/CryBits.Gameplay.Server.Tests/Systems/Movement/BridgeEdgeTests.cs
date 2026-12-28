using CryBits.Content.Maps;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Movement.Free;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Movement;

namespace CryBits.Gameplay.Server.Tests.Systems.Movement;

/// <summary>Nobody gets off a bridge through its side, however they walk onto it.</summary>
public sealed class BridgeEdgeTests
{
    /// <summary>A deck on columns 3 to 7 of rows 4 and 5 over walls, with stairs at both ends.</summary>
    private sealed class Deck : IWallGrid
    {
        public bool IsSolid(TilePosition tile) =>
            tile is { X: < 0 } or { Y: < 0 } or { X: > 10 } or { Y: > 9 } or { X: 5 };

        public FloorTiles FloorsAt(TilePosition tile) =>
            tile switch
            {
                { Y: 4 or 5, X: 2 or 8 } => FloorTiles.Stairs,
                { Y: 4 or 5, X: >= 3 and <= 7 } => FloorTiles.Bridge,
                _ => FloorTiles.None,
            };
    }

    private static Position At(int x, int y) => new(MapId.Empty, new WorldPosition(x, y), Direction.Down);

    private static Position Step(IWallGrid walls, Position from, byte heading, int speed) =>
        WalkStep.Move(walls, from, new Heading(heading), speed, default);

    [Fact]
    public void Climbing_off_centre_and_pressing_outward_stays_on_the_deck()
    {
        var walls = new Deck();
        // On the west stairs, the body hanging well over the south side.
        var walker = At((2 * WorldUnits.PerTile) + 600, (6 * WorldUnits.PerTile) - 10);

        for (var tick = 0; tick < 12; tick++)
        {
            walker = Step(walls, walker, Heading.Right.Value, 64);
        }

        Assert.Equal(Floors.Raised, walker.Floor);
        for (var tick = 0; tick < 60; tick++)
        {
            walker = Step(walls, walker, (byte)((Heading.Right.Value + Heading.Down.Value) / 2), 64);
            Assert.Equal(Floors.Raised, walker.Floor);
            Assert.True(walker.World.Y + CharacterBody.Box.HalfHeight <= 6 * WorldUnits.PerTile);
        }
    }

    [Fact]
    public void Random_walking_leaves_the_deck_only_by_its_stairs()
    {
        var walls = new Deck();
        var random = new Random(26);
        var walker = At((2 * WorldUnits.PerTile) + 512, (5 * WorldUnits.PerTile) + 100);
        var raised = 0;
        byte heading = 0;
        var speed = 64;

        for (var tick = 0; tick < 200_000; tick++)
        {
            if (random.Next(8) == 0)
            {
                heading = (byte)random.Next(64);
                speed = random.Next(8) == 0 ? random.Next(1, 1025) : random.Next(32, 160);
            }

            var before = walker;
            walker = Step(walls, walker, heading, speed);
            var standing = walls.FloorsAt(walker.Tile);

            Assert.True(
                FreeMovementKernel.Fits(
                    new FloorWalls<IWallGrid>(walls, walker.Floor, standing),
                    walker.World,
                    CharacterBody.Box
                ),
                $"Tick {tick}: from {before.World} floor {before.Floor} to {walker.World} floor {walker.Floor}."
            );
            if (before.Floor == Floors.Raised)
            {
                raised++;
                // Down only onto the stairs. A long move may go on from there within the same tick.
                Assert.True(
                    walker.Floor == Floors.Raised || standing == FloorTiles.Stairs || speed > WorldUnits.PerTile / 4,
                    $"Tick {tick}: left the deck at {walker.World}."
                );
            }
        }

        Assert.True(raised > 5_000, $"Only {raised} ticks on the deck.");
    }
}
