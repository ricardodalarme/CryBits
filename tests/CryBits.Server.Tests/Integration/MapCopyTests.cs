using CryBits.Content.Catalogs;
using CryBits.Content.Maps;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Server.Sessions;
using CryBits.Simulation.Zones;

namespace CryBits.Server.Tests.Integration;

/// <summary>Covers the limits and the life of a private copy of a map in the tick host.</summary>
public sealed class MapCopyTests
{
    private const int ResetSeconds = 2;

    // The harness server ticks at 30 Hz.
    private const int ResetTicks = ResetSeconds * 30;

    private static readonly MapId Cave = new(Guid.Parse("a5000000-0000-4000-8000-000000000001"));
    private static readonly TilePosition Door = new(6, 6);
    private static readonly TilePosition Inside = new(2, 2);
    private static readonly TilePosition Outside = new(4, 5);

    [Fact]
    public async Task A_copy_waits_for_its_reset_time_and_then_closes()
    {
        await using var harness = new OnlineServerHarness(contentSnapshot: BuildContent());
        SessionActor actor = await harness.CompleteHandshakeAsync(TestContext.Current.CancellationToken);
        harness.Tick();
        EntityKey key = harness.Zone.World.Entities.Key(actor.SpawnHandle);

        ZoneId copy = Travel(harness, actor, key, Door, Cave, Inside);
        Assert.NotEqual(TestData.Zone, copy);
        Assert.Equal(1, harness.Host.Copies.MapCopyCount);

        // Out and back in before the wait is over: the same copy, as it was left.
        Assert.Equal(TestData.Zone, Travel(harness, actor, key, Inside, TestData.Map, Outside));
        for (var tick = 0; tick < ResetTicks - 2; tick++)
        {
            harness.Tick();
        }

        Assert.Equal(1, harness.Host.Copies.MapCopyCount);
        Assert.Equal(copy, Travel(harness, actor, key, Door, Cave, Inside));

        _ = Travel(harness, actor, key, Inside, TestData.Map, Outside);
        for (var tick = 0; tick <= ResetTicks; tick++)
        {
            harness.Tick();
        }

        Assert.Equal(0, harness.Host.Copies.MapCopyCount);
        Assert.Null(harness.World.FindZone(copy));
        Assert.NotEqual(copy, Travel(harness, actor, key, Door, Cave, Inside));
    }

    [Fact]
    public async Task A_warp_is_refused_while_every_copy_is_in_use()
    {
        await using var harness = new OnlineServerHarness(contentSnapshot: BuildContent(), maxMapCopies: 0);
        SessionActor actor = await harness.CompleteHandshakeAsync(TestContext.Current.CancellationToken);
        harness.Tick();
        EntityKey key = harness.Zone.World.Entities.Key(actor.SpawnHandle);

        Assert.Equal(TestData.Zone, Travel(harness, actor, key, Door, Cave, Inside));
        Assert.Equal(0, harness.Host.Copies.MapCopyCount);
        Assert.Equal(TestData.Map, Read(harness.Zone, key).Map);
        Assert.False(harness.Zone.World.Read<ZoneTransfer>(Find(harness.Zone, key)).HasTarget);
    }

    /// <summary>Stands the character on a warp, asks for it as the movement system does, and ticks once.</summary>
    private static ZoneId Travel(
        OnlineServerHarness harness,
        SessionActor actor,
        EntityKey key,
        TilePosition from,
        MapId map,
        TilePosition to)
    {
        ZoneState zone = harness.World.FindZone(actor.Observer.Zone)!;
        EntityHandle handle = Find(zone, key);
        Position previous = zone.World.Read<Position>(handle);
        Position standing = previous with { World = from.ToWorldCenter() };
        zone.Spatial.Move(handle, previous, standing, collidable: false);
        using (var write = zone.World.Write<Position>(handle))
        {
            write.Value = standing;
        }

        using (var write = zone.World.Write<ZoneTransfer>(handle))
        {
            write.Value = new ZoneTransfer(TestData.Zone, map, to, TransferState.Requested);
        }

        harness.Tick();
        return actor.Observer.Zone;
    }

    private static EntityHandle Find(ZoneState zone, EntityKey key)
    {
        foreach (var handle in zone.World.Entities.Alive())
        {
            if (zone.World.Entities.Key(handle).Equals(key))
            {
                return handle;
            }
        }

        return EntityHandle.None;
    }

    private static Position Read(ZoneState zone, EntityKey key) => zone.World.Read<Position>(Find(zone, key));

    private static ContentSnapshot BuildContent()
    {
        ContentSnapshot basic = OnlineServerHarness.BuildContent();
        MapContent source = basic.Maps.Get(TestData.Map);
        MapDefinition village = source.Definition with
        {
            Warps = [new WarpEdge(Door, new WarpTarget(Cave, Inside, Direction.Right))],
        };
        MapDefinition cave = source.Definition with
        {
            Id = Cave,
            Copy = new MapCopyRule(MapCopies.Party, ResetSeconds),
            Warps = [new WarpEdge(Inside, new WarpTarget(TestData.Map, Outside, Direction.Down))],
        };

        return new ContentSnapshot(
            basic.Revision,
            basic.SchemaVersion,
            basic.Definitions,
            new MapCatalog([new MapContent(village, source.Chunks), new MapContent(cave, source.Chunks)]),
            basic.Assets,
            basic.Rules,
            basic.Localization);
    }
}
