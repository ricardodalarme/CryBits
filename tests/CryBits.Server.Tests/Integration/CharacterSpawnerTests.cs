using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Persistence.Models;
using CryBits.Server.Characters;
using CryBits.Server.Tests.Replication;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Domain.Party;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Snapshots;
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

    private static readonly Guid PartyId = Guid.Parse("d1000000-0000-4000-8000-000000000004");
    private static readonly Guid LeaderId = Guid.Parse("d1000000-0000-4000-8000-000000000005");
    private static readonly Guid MemberId = Guid.Parse("d1000000-0000-4000-8000-000000000006");

    [Fact]
    public void Spawn_moves_to_an_adjacent_free_tile_when_the_saved_tile_is_occupied()
    {
        var content = OnlineServerHarness.BuildContent();
        ZoneState zone = ReplicationTestKit.NewZone(content, zoneId: TestData.Zone);
        Occupy(zone, 4, 5);
        var spawner = new CharacterSpawner();
        var spawn = SpawnRequest(TestData.Character("Alice", characterId: Guid.Parse("d2000000-0000-4000-8000-000000000001")));

        var result = spawner.Spawn(zone, content, spawn);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Code : string.Empty);
        Assert.Equal(new TilePosition(4, 4), zone.World.Read<Position>(result.Value).Tile);
        Assert.Equal(2, zone.Spatial.Count);
    }

    [Fact]
    public void Spawn_treats_a_static_blocked_tile_as_occupied()
    {
        var content = OnlineServerHarness.BuildContent([new TilePosition(4, 5)]);
        ZoneState zone = ReplicationTestKit.NewZone(content, zoneId: TestData.Zone);
        var spawner = new CharacterSpawner();
        var spawn = SpawnRequest(TestData.Character("Alice", characterId: Guid.Parse("d2000000-0000-4000-8000-000000000002")));

        var result = spawner.Spawn(zone, content, spawn);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Code : string.Empty);
        Assert.NotEqual(new TilePosition(4, 5), zone.World.Read<Position>(result.Value).Tile);
        Assert.Equal(1, zone.Spatial.Count);
    }

    [Fact]
    public void Two_characters_with_the_same_class_start_do_not_stack()
    {
        var content = OnlineServerHarness.BuildContent();
        ZoneState zone = ReplicationTestKit.NewZone(content, zoneId: TestData.Zone);
        var spawner = new CharacterSpawner();
        var firstRecord = ClassStartRecord("Alice", Guid.Parse("d2000000-0000-4000-8000-000000000003"));
        var secondRecord = ClassStartRecord("Bob", Guid.Parse("d2000000-0000-4000-8000-000000000004"));

        var first = spawner.Spawn(zone, content, SpawnRequest(firstRecord));
        var second = spawner.Spawn(zone, content, SpawnRequest(secondRecord));

        Assert.True(first.IsSuccess, first.IsFailure ? first.Error.Code : string.Empty);
        Assert.True(second.IsSuccess, second.IsFailure ? second.Error.Code : string.Empty);
        Assert.Equal(new TilePosition(4, 5), zone.World.Read<Position>(first.Value).Tile);
        Assert.Equal(new TilePosition(4, 4), zone.World.Read<Position>(second.Value).Tile);
        Assert.Equal(2, zone.Spatial.Count);
    }

    [Fact]
    public void Spawn_fails_cleanly_when_every_preferred_and_adjacent_tile_is_blocked()
    {
        var content = OnlineServerHarness.BuildContent(
        [
            new TilePosition(4, 5),
            new TilePosition(4, 4),
            new TilePosition(5, 5),
            new TilePosition(4, 6),
            new TilePosition(3, 5),
        ]);
        ZoneState zone = ReplicationTestKit.NewZone(content, zoneId: TestData.Zone);
        var spawner = new CharacterSpawner();
        var spawn = SpawnRequest(TestData.Character("Alice", characterId: Guid.Parse("d2000000-0000-4000-8000-000000000005")));

        var result = spawner.Spawn(zone, content, spawn);

        Assert.True(result.IsFailure);
        Assert.Equal(CharacterErrors.NoSpawnTile, result.Error.Code);
        Assert.Equal(0, zone.World.Entities.AliveCount);
        Assert.Equal(0, zone.Spatial.Count);
    }

    [Fact]
    public void Spawn_rolls_back_the_entity_when_component_registration_fails_partway()
    {
        var content = OnlineServerHarness.BuildContent();
        var world = new CryBits.Simulation.Ecs.World();
        world.Components.Register<Position>(ComponentId.Position);
        var zone = new ZoneState(
            TestData.Zone,
            world,
            content,
            new ZoneSpatialIndex(),
            new ReplicationJournal(),
            7);
        var spawner = new CharacterSpawner();
        var spawn = SpawnRequest(TestData.Character("Alice", characterId: Guid.Parse("d2000000-0000-4000-8000-000000000006")));

        var result = spawner.Spawn(zone, content, spawn);

        Assert.True(result.IsFailure);
        Assert.Equal(CharacterErrors.MissingState, result.Error.Code);
        Assert.Equal(0, zone.World.Entities.AliveCount);
        Assert.Equal(0, zone.Spatial.Count);
    }

    [Fact]
    public void Spawn_rejects_content_without_a_map_catalog()
    {
        var content = OnlineServerHarness.BuildContent();
        var withoutMaps = new ContentSnapshot(
            content.Revision,
            content.SchemaVersion,
            content.Definitions,
            MapCatalog.Empty,
            content.Assets,
            content.Rules,
            content.Localization);
        ZoneState zone = ReplicationTestKit.NewZone(withoutMaps, zoneId: TestData.Zone);
        var spawner = new CharacterSpawner();
        var spawn = SpawnRequest(TestData.Character("Alice", characterId: Guid.Parse("d2000000-0000-4000-8000-000000000007")));

        var result = spawner.Spawn(zone, withoutMaps, spawn);

        Assert.True(result.IsFailure);
        Assert.Equal(CharacterErrors.ContentNotReady, result.Error.Code);
        Assert.Equal(0, zone.World.Entities.AliveCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Party_restore_is_deterministic_and_marks_non_entering_members_offline(bool leaderEntersFirst)
    {
        var content = OnlineServerHarness.BuildContent();
        var party = new PartyRecord(
            PartyId,
            LeaderId,
            DateTimeOffset.UnixEpoch,
            ImmutableArray.Create(LeaderId, MemberId),
            Version: 1);
        var leaderRecord = TestData.Character("Alice", characterId: LeaderId).WithParty(party);
        var memberRecord = TestData.Character("Bob", characterId: MemberId).WithParty(party);
        var tick = new Tick(10);

        var registry = new PartyRegistry(PartyRules.Default);
        var spawner = new CharacterSpawner(registry);
        ZoneState firstZone = ReplicationTestKit.NewZone(content, zoneId: TestData.Zone);
        CharacterRecord first = leaderEntersFirst ? leaderRecord : memberRecord;
        var firstSpawn = spawner.Spawn(firstZone, content, SpawnRequest(first, party), tick);
        Assert.True(firstSpawn.IsSuccess, firstSpawn.IsFailure ? firstSpawn.Error.Code : string.Empty);

        Assert.True(registry.TryGetParty(new EntityKey(first.Id), out PartyView view));
        Assert.True(view.Exists);
        Assert.Equal(0UL, view.Id.Value & 0x8000_0000_0000_0000UL);
        Assert.NotEqual(0UL, view.Id.Value);
        Assert.Equal(new EntityKey(LeaderId), view.Leader);
        Assert.Equal(2, view.MemberCount);

        var afterLeaderGrace = new Tick(tick.Value + PartyRules.Default.LeaderOfflineGraceTicks + 1);
        if (leaderEntersFirst)
        {
            Assert.Equal(0, registry.Advance(afterLeaderGrace));
            Assert.True(registry.TryGetParty(new EntityKey(LeaderId), out _));
        }
        else
        {
            Assert.Equal(1, registry.Advance(afterLeaderGrace));
            Assert.False(registry.TryGetParty(new EntityKey(MemberId), out _));
        }

        // A fresh registry restored in the opposite order produces the same party identity.
        var restarted = new PartyRegistry(PartyRules.Default);
        var restartedSpawner = new CharacterSpawner(restarted);
        ZoneState secondZone = ReplicationTestKit.NewZone(content, zoneId: TestData.Zone);
        CharacterRecord other = leaderEntersFirst ? memberRecord : leaderRecord;
        Assert.True(restartedSpawner.Spawn(secondZone, content, SpawnRequest(other, party), tick).IsSuccess);
        Assert.True(restarted.TryGetParty(new EntityKey(other.Id), out PartyView restartedView));
        Assert.Equal(view.Id, restartedView.Id);
    }

    [Fact]
    public void Party_restore_failure_refuses_the_spawn_and_leaves_no_entity()
    {
        var content = OnlineServerHarness.BuildContent();
        var party = new PartyRecord(
            PartyId,
            LeaderId,
            DateTimeOffset.UnixEpoch,
            ImmutableArray.Create(LeaderId, MemberId),
            Version: 1);
        var record = TestData.Character("Alice", characterId: LeaderId).WithParty(party);
        ZoneState zone = ReplicationTestKit.NewZone(content, zoneId: TestData.Zone);
        var spawner = new CharacterSpawner(parties: null);

        var result = spawner.Spawn(zone, content, SpawnRequest(record, party), new Tick(10));

        Assert.True(result.IsFailure);
        Assert.Equal(CharacterErrors.PartyRestoreFailed, result.Error.Code);
        Assert.Equal(0, zone.World.Entities.AliveCount);
        Assert.Equal(0, zone.Spatial.Count);
    }

    private static CharacterRecord ClassStartRecord(string name, Guid characterId)
    {
        var baseRecord = TestData.Character(name, characterId: characterId);
        return baseRecord with
        {
            State = baseRecord.State with
            {
                Zone = OtherZone,
                Map = OtherMap,
                Tile = new TilePosition(9, 9),
                World = WorldPosition.FromTile(new TilePosition(9, 9)),
                Facing = Direction.Left,
            },
        };
    }

    private static CharacterSpawnRequest SpawnRequest(CharacterRecord record, PartyRecord? party = null)
    {
        var spawn = CharacterStateMapper.ToSpawn(record, new EntityKey(record.Id), accessLevel: 0, party);
        Assert.True(spawn.IsSuccess, spawn.IsFailure ? spawn.Error.Code : string.Empty);
        return spawn.Value;
    }

    private static void Occupy(ZoneState zone, int x, int y)
    {
        EntityHandle handle = zone.World.Create(EntityKey.New());
        var position = new Position(
            TestData.Map,
            new TilePosition(x, y),
            new TilePosition(x, y).ToWorldCenter(),
            Direction.Down);
        _ = zone.World.Add(handle, position);
        zone.Spatial.Add(handle, position, collidable: true);
    }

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
