using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Server.Ticking;
using CryBits.Simulation.Game;

namespace CryBits.Server.Tests.Ticking;

public sealed class ZoneStateHashTests
{
    [Fact]
    public void SameStructureAndValuesHashTheSame()
    {
        var first = BuildZoneWithPlayer(new TilePosition(3, 4));
        var second = BuildZoneWithPlayer(new TilePosition(3, 4));

        Assert.Equal(ZoneStateHash.Compute(first), ZoneStateHash.Compute(second));
    }

    [Fact]
    public void SameStructureWithDifferentValuesHashesDifferently()
    {
        var first = BuildZoneWithPlayer(new TilePosition(3, 4));
        var second = BuildZoneWithPlayer(new TilePosition(3, 5));

        // The entity set, keys, and component signatures are identical; only the value bytes differ.
        Assert.Equal(first.World.Entities.AliveCount, second.World.Entities.AliveCount);
        Assert.NotEqual(ZoneStateHash.Compute(first), ZoneStateHash.Compute(second));
    }

    [Fact]
    public void ADifferentComponentValueUnderTheSameSignatureChangesTheHash()
    {
        var first = BuildZoneWithPlayer(new TilePosition(3, 4));
        var second = BuildZoneWithPlayer(new TilePosition(3, 4));

        foreach (var handle in second.World.Query<Position>())
        {
            using var writer = second.World.Write<Position>(handle);
            writer.Value = writer.Value with { Facing = Direction.Up };
        }

        Assert.NotEqual(ZoneStateHash.Compute(first), ZoneStateHash.Compute(second));
    }

    [Fact]
    public void DifferentEntityKeysHashDifferently()
    {
        var first = BuildZoneWithPlayer(new TilePosition(3, 4), keyValue: 1);
        var second = BuildZoneWithPlayer(new TilePosition(3, 4), keyValue: 2);

        Assert.NotEqual(ZoneStateHash.Compute(first), ZoneStateHash.Compute(second));
    }

    [Fact]
    public void ExcludingAZoneMatchesHashingOnlyTheRemainingZones()
    {
        var zoneA = BuildZoneWithPlayer(new TilePosition(3, 4));
        var zoneB = BuildZoneWithPlayer(new TilePosition(9, 9), keyValue: 2, zoneId: TickTestKit.ZoneB);
        var planA = ZoneTickPlan.Create(zoneA, Array.Empty<CryBits.Simulation.Scheduling.SystemDescriptor>());
        var planB = ZoneTickPlan.Create(zoneB, Array.Empty<CryBits.Simulation.Scheduling.SystemDescriptor>());

        Assert.Equal(
            ZoneStateHash.Compute([planA]),
            ZoneStateHash.Compute([planA, planB], [zoneB.Id]));
        Assert.NotEqual(
            ZoneStateHash.Compute([planA]),
            ZoneStateHash.Compute([planA, planB], Array.Empty<ZoneId>()));
    }

    private static Simulation.Zones.ZoneState BuildZoneWithPlayer(
        TilePosition tile,
        int keyValue = 1,
        Guid? zoneId = null)
    {
        var zone = TickTestKit.NewZone(zoneId ?? TickTestKit.ZoneA);
        var handle = zone.World.Create(TickTestKit.Key(keyValue));
        zone.World.Add(handle, new Position(new MapId(TickTestKit.ZoneA), new WorldPosition(tile.X, tile.Y), Direction.Down));
        return zone;
    }
}
