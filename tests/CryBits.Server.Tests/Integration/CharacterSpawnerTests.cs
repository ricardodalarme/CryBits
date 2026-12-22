using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Persistence.Models;
using CryBits.Server.Characters;
using CryBits.Server.Tests.Replication;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Zones;
using VitalsComponent = CryBits.Simulation.Contracts.Components.Vitals;

namespace CryBits.Server.Tests.Integration;

/// <summary>
/// Covers the character spawn producer's placement fallback, required component set, spatial index, and
/// explicit failure when the content does not describe the character class.
/// </summary>
public sealed class CharacterSpawnerTests
{
    private static readonly ZoneId OtherZone = new(Guid.Parse("d1000000-0000-4000-8000-000000000001"));
    private static readonly MapId OtherMap = new(Guid.Parse("d1000000-0000-4000-8000-000000000002"));
    private static readonly ContentId<ClassDefinition> MissingClass = new(Guid.Parse("d1000000-0000-4000-8000-000000000003"));

    [Fact]
    public void Spawn_uses_class_start_when_the_saved_zone_differs_and_reconciles_the_index()
    {
        var content = OnlineServerHarness.BuildContent();
        ZoneState zone = ReplicationTestKit.NewZone(content, zoneId: TestData.Zone);
        var spawner = new CharacterSpawner();
        CharacterRecord record = TestData.Character() with
        {
            State = TestData.Character().State with
            {
                Zone = OtherZone,
                Map = OtherMap,
                Tile = new TilePosition(9, 9),
                World = WorldPosition.FromTile(new TilePosition(9, 9)),
                Facing = Direction.Left,
            },
        };
        var spawn = CharacterStateMapper.ToSpawn(record, EntityKey.New(), accessLevel: 0);
        Assert.True(spawn.IsSuccess, spawn.IsFailure ? spawn.Error.Code : string.Empty);

        var result = spawner.Spawn(zone, content, spawn.Value);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Code : string.Empty);
        EntityHandle handle = result.Value;
        Assert.Equal(new TilePosition(4, 5), zone.World.Read<Position>(handle).Tile);
        Assert.Equal(TestData.Map, zone.World.Read<Position>(handle).Map);
        Assert.Equal(Direction.Down, zone.World.Read<Position>(handle).Facing);
        Assert.Equal(new TilePosition(4, 5), zone.World.Read<Movement>(handle).Destination);
        Assert.True(zone.World.Has<Appearance>(handle));
        Assert.True(zone.World.Has<PlayerProfile>(handle));
        Assert.True(zone.World.Has<VitalsComponent>(handle));
        Assert.True(zone.World.Has<Progression>(handle));
        Assert.True(zone.World.Has<InventoryState>(handle));
        Assert.True(zone.World.Has<EquipmentState>(handle));
        Assert.True(zone.World.Has<HotbarState>(handle));
        Assert.Equal(1, zone.Spatial.Count);
    }

    [Fact]
    public void Spawn_fails_loudly_when_the_class_is_missing_from_content()
    {
        var content = OnlineServerHarness.BuildContent();
        ZoneState zone = ReplicationTestKit.NewZone(content, zoneId: TestData.Zone);
        var spawner = new CharacterSpawner();
        CharacterRecord record = TestData.Character() with
        {
            State = TestData.Character().State with { ClassId = MissingClass },
        };
        var spawn = CharacterStateMapper.ToSpawn(record, EntityKey.New(), accessLevel: 0);
        Assert.True(spawn.IsSuccess, spawn.IsFailure ? spawn.Error.Code : string.Empty);

        var result = spawner.Spawn(zone, content, spawn.Value);

        Assert.True(result.IsFailure);
        Assert.Equal(CharacterErrors.ContentNotReady, result.Error.Code);
        Assert.Equal(0, zone.World.Entities.AliveCount);
    }
}
